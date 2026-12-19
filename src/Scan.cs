using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Bulto
{
    [Flags]
    public enum Mark : byte { None = 0, Denied = 1, Cloud = 2, Shared = 4, System = 8 }

    // Un archivo. Las carpetas agregan lo suyo en DirNode.
    public class Node
    {
        public string Name;
        public DirNode Parent;
        public long Size;       // lo que ocupa de verdad en el disco
        public long Length;     // el tamano que dice tener
        public long Id;         // numero de archivo en el disco; 0 si no hay
        public Kind Kind;
        public Mark Flags;
        public int Written;     // ultima modificacion, en minutos desde el 2000

        static readonly DateTime Start = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static int Minutes(DateTime utc) { return (int)Math.Max(-1e9, Math.Min(1e9, (utc - Start).TotalMinutes)); }
        public static int FromFileTime(long t) { return t <= 0 || t > 2650467743999999999 ? 0 : Minutes(DateTime.FromFileTimeUtc(t)); }
        public static DateTime ToDate(int minutes) { return Start.AddMinutes(minutes); }

        public bool Has(Mark m) { return (Flags & m) != 0; }
        public bool IsDir { get { return this is DirNode; } }
        public string FullPath
        {
            get
            {
                var parts = new List<string>();
                for (Node n = this; n != null; n = n.Parent) parts.Add(n.Name);
                var sb = new StringBuilder(parts[parts.Count - 1]);
                for (int i = parts.Count - 2; i >= 0; i--)
                {
                    if (sb[sb.Length - 1] != '\\') sb.Append('\\');
                    sb.Append(parts[i]);
                }
                return sb.ToString();
            }
        }
    }

    public class DirNode : Node
    {
        static readonly Node[] None = new Node[0];
        public Node[] Children = None;      // al terminar quedan de mayor a menor
        public Kind Zone = Kind.None;       // si la carpeta entera es de juegos, programas o Windows
        public int Files;                   // archivos en total, contando subcarpetas
        public int DeniedInside;
        public long CloudBytes;
        public long[] KindBytes;
    }

    public class ScanResult
    {
        public DirNode Root;
        public bool IsVolume;
        public long Used = -1;              // lo que Windows dice que hay usado (solo discos enteros)
        public List<string> Denied = new List<string>();
        public int Links, SharedFiles, CloudFiles;
        public long SharedBytes, CloudBytes, SqueezedBytes;
        public long Binned;                 // lo que se mando a la Papelera desde entonces: sigue ocupando
        public TimeSpan Time;
    }

    // Solo lectura: lista carpetas. No abre el contenido de ningun archivo.
    public class Scanner
    {
        const int BufferSize = 128 * 1024;
        const uint Compressed = 0x800, Sparse = 0x200, Offline = 0x1000, RecallOnOpen = 0x40000, RecallOnData = 0x400000;
        const uint Reparse = 0x400, Directory = 0x10, SystemAttr = 0x4;

        public long Bytes;
        public int FileCount, DirCount;
        public volatile string Current = "";
        volatile bool cancelled;

        readonly object gate = new object();
        readonly Stack<DirNode> todo = new Stack<DirNode>();
        readonly ScanResult result = new ScanResult();
        readonly int workers;
        int active;
        bool sharedIds;

        public Scanner() : this(Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2))) { }
        public Scanner(int threads) { workers = threads; }

        public void Cancel() { cancelled = true; lock (gate) Monitor.PulseAll(gate); }
        public bool Cancelled { get { return cancelled; } }

        // Devuelve null si se cancelo. Tira IOException si la carpeta elegida no se puede abrir.
        public ScanResult Run(string path)
        {
            DateTime start = DateTime.UtcNow;
            string root = Disk.Resolve(path);
            string volume = Disk.VolumeOf(root);
            sharedIds = Disk.SupportsHardLinks(volume);
            result.IsVolume = root.Length <= 3;
            var node = new DirNode { Name = root, Zone = Kinds.ZoneOfPath(root) };
            result.Root = node;
            using (SafeFileHandle h = Disk.OpenDir(root))
                if (h.IsInvalid) throw new IOException("No se pudo abrir " + root + ".", new Win32Exception(Marshal.GetLastWin32Error()));

            todo.Push(node);
            var threads = new Thread[workers];
            for (int i = 0; i < workers; i++)
            {
                threads[i] = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Bulto " + i };
                threads[i].Start();
            }
            foreach (Thread t in threads) t.Join();
            if (cancelled) return null;

            // La suma recorre las carpetas de adentro hacia afuera: pila grande por si hay rutas muy hondas.
            Exception failed = null;
            var sum = new Thread(delegate()
            {
                try { if (sharedIds) CountSharedOnce(node); Sum(node); }
                catch (Exception e) { failed = e; }
            }, 64 * 1024 * 1024) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            sum.Start();
            sum.Join();
            if (failed != null) throw new IOException("No se pudo terminar la cuenta.", failed);
            if (cancelled) return null;

            if (result.IsVolume) result.Used = Disk.UsedBytes(root);
            result.Time = DateTime.UtcNow - start;
            return result;
        }

        void Work()
        {
            IntPtr buffer = Marshal.AllocHGlobal(BufferSize);
            var found = new List<Node>();
            var dirs = new List<DirNode>();
            try
            {
                while (true)
                {
                    DirNode dir;
                    lock (gate)
                    {
                        while (todo.Count == 0 && active > 0 && !cancelled) Monitor.Wait(gate);
                        if (cancelled || todo.Count == 0) { Monitor.PulseAll(gate); return; }
                        dir = todo.Pop();
                        active++;
                    }
                    found.Clear();
                    dirs.Clear();
                    bool complete;
                    try { complete = List(dir, buffer, found, dirs); }
                    catch (Exception) { complete = false; }
                    dir.Children = found.ToArray();
                    if (!complete) dir.Flags |= Mark.Denied;
                    lock (gate)
                    {
                        if (!complete) result.Denied.Add(dir.FullPath);
                        foreach (DirNode d in dirs) todo.Push(d);
                        active--;
                        Monitor.PulseAll(gate);
                    }
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        // Devuelve false si la carpeta no se pudo leer entera.
        bool List(DirNode dir, IntPtr buffer, List<Node> found, List<DirNode> dirs)
        {
            string path = dir.FullPath;
            Current = path;
            Interlocked.Increment(ref DirCount);
            long bytes = 0, cloud = 0, squeezed = 0;
            int files = 0, links = 0, cloudFiles = 0;
            bool complete = true;
            using (SafeFileHandle h = Disk.OpenDir(path))
            {
                if (h.IsInvalid)
                {
                    int e = Marshal.GetLastWin32Error();
                    return e == 2 || e == 3;        // la borraron mientras tanto: no hay nada que contar
                }
                bool withId = true;
                int info = Disk.IdBothRestart;
                while (!cancelled)
                {
                    if (!Disk.GetFileInformationByHandleEx(h, info, buffer, BufferSize))
                    {
                        int e = Marshal.GetLastWin32Error();
                        if (e == 18) break;                                         // no hay mas
                        if (info == Disk.IdBothRestart && (e == 87 || e == 50 || e == 1 || e == 124))
                        {
                            withId = false;                                         // este disco no da numeros de archivo
                            info = Disk.FullRestart;
                            continue;
                        }
                        complete = e == 2 && info != Disk.IdBoth && info != Disk.Full;
                        break;
                    }
                    info = withId ? Disk.IdBoth : Disk.Full;

                    IntPtr p = buffer;
                    while (true)
                    {
                        int next = Marshal.ReadInt32(p);
                        uint attr = (uint)Marshal.ReadInt32(p, 56);
                        int nameBytes = Marshal.ReadInt32(p, 60);
                        string name = Marshal.PtrToStringUni(IntPtr.Add(p, withId ? 104 : 68), nameBytes / 2);
                        if (name != "." && name != "..")
                        {
                            uint tag = (attr & Reparse) != 0 ? (uint)Marshal.ReadInt32(p, 64) : 0;
                            long id = withId ? Marshal.ReadInt64(p, 96) : 0;
                            if (id == -1) id = 0;
                            if ((tag & 0x20000000) != 0) links++;                   // enlace o junction: apunta a otro lado
                            else if ((attr & Directory) != 0)
                            {
                                var d = new DirNode { Name = name, Parent = dir, Id = id, Written = Node.FromFileTime(Marshal.ReadInt64(p, 24)), Zone = Kinds.ZoneOf(dir, name) };
                                if ((attr & SystemAttr) != 0) d.Flags |= Mark.System;
                                found.Add(d);
                                // Carpeta de OneDrive que todavia no bajo: abrirla la descargaria.
                                if ((attr & RecallOnOpen) != 0) d.Flags |= Mark.Cloud;
                                else dirs.Add(d);
                            }
                            else
                            {
                                long length = Marshal.ReadInt64(p, 40), size = Marshal.ReadInt64(p, 48);
                                bool remote = (attr & (Offline | RecallOnOpen | RecallOnData)) != 0;
                                // En comprimidos y parecidos el listado no siempre dice lo que ocupan: se pregunta uno por uno.
                                if (!remote && length > 0 && ((attr & (Compressed | Sparse)) != 0 || (size == 0 && length > 1024)))
                                {
                                    long real = Disk.RealSize(path, name);
                                    if (real >= 0) size = real;
                                    if (size < length) squeezed += length - size;
                                }
                                var f = new Node { Name = name, Parent = dir, Written = Node.FromFileTime(Marshal.ReadInt64(p, 24)), Size = size, Length = length, Id = id };
                                f.Kind = Kinds.OfFile(dir, name);
                                if ((attr & SystemAttr) != 0) f.Flags |= Mark.System;
                                if (remote && size < length) { f.Flags |= Mark.Cloud; cloud += length - size; cloudFiles++; }
                                found.Add(f);
                                bytes += size;
                                files++;
                            }
                        }
                        if (next == 0) break;
                        p = IntPtr.Add(p, next);
                    }
                }
            }
            Interlocked.Add(ref Bytes, bytes);
            Interlocked.Add(ref FileCount, files);
            if (links + cloudFiles > 0 || squeezed > 0)
                lock (gate)
                {
                    result.Links += links;
                    result.CloudFiles += cloudFiles;
                    result.CloudBytes += cloud;
                    result.SqueezedBytes += squeezed;
                }
            return complete;
        }

        // Un mismo archivo puede aparecer en dos carpetas (hardlink) y ocupar una sola vez.
        // Se lo queda el primero en orden de carpeta; los demas figuran con 0.
        void CountSharedOnce(DirNode root)
        {
            var seen = new HashSet<long>();
            var repeated = new Dictionary<long, long>();
            Walk(root, delegate(Node f)
            {
                if (f.Id == 0 || seen.Add(f.Id)) return;
                long max;
                repeated.TryGetValue(f.Id, out max);
                repeated[f.Id] = Math.Max(max, f.Size);
            });
            if (repeated.Count == 0) return;
            seen.Clear();
            Walk(root, delegate(Node f)
            {
                long max;
                if (f.Id == 0 || !repeated.TryGetValue(f.Id, out max)) return;
                f.Flags |= Mark.Shared;
                if (seen.Add(f.Id)) f.Size = Math.Max(f.Size, max);
                else
                {
                    result.SharedFiles++;
                    result.SharedBytes += f.Size;
                    f.Size = 0;
                }
            });
        }

        static void Walk(DirNode root, Action<Node> file)
        {
            var stack = new Stack<DirNode>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                DirNode d = stack.Pop();
                for (int i = d.Children.Length - 1; i >= 0; i--)
                {
                    var sub = d.Children[i] as DirNode;
                    if (sub != null) stack.Push(sub);
                }
                foreach (Node n in d.Children) if (!n.IsDir) file(n);
            }
        }

        void Sum(DirNode d)
        {
            if (cancelled) return;
            d.KindBytes = new long[Kinds.Count];
            foreach (Node n in d.Children)
            {
                var sub = n as DirNode;
                if (sub == null)
                {
                    d.KindBytes[(int)n.Kind] += n.Size;
                    d.Files++;
                    if (n.Has(Mark.Cloud)) d.CloudBytes += n.Length - n.Size;
                }
                else
                {
                    Sum(sub);
                    if (cancelled) return;
                    for (int i = 0; i < Kinds.Count; i++) d.KindBytes[i] += sub.KindBytes[i];
                    d.Files += sub.Files;
                    d.CloudBytes += sub.CloudBytes;
                    d.DeniedInside += sub.DeniedInside + (sub.Has(Mark.Denied) ? 1 : 0);
                }
                d.Size += n.Size;
                d.Length += n.Length;
                if (n.Has(Mark.Shared)) d.Flags |= Mark.Shared;
            }
            d.Kind = Tree.MainKind(d);
            Tree.Sort(d);
        }
    }

    public static class Tree
    {
        public static void Sort(DirNode d)
        {
            Array.Sort(d.Children, delegate(Node a, Node b)
            {
                int c = b.Size.CompareTo(a.Size);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }

        public static Kind MainKind(DirNode d)
        {
            if (d.Zone != Kind.None) return d.Zone;
            int best = (int)Kind.Otros;
            for (int i = 0; i < Kinds.Count; i++) if (d.KindBytes[i] > d.KindBytes[best]) best = i;
            return (Kind)best;
        }

        // Saca del mapa algo que ya se fue a la Papelera y descuenta su peso hacia arriba.
        public static void Remove(Node n)
        {
            var dir = n as DirNode;
            DirNode parent = n.Parent;
            parent.Children = Array.FindAll(parent.Children, delegate(Node x) { return x != n; });
            for (DirNode p = parent; p != null; p = p.Parent)
            {
                p.Size -= n.Size;
                p.Length -= n.Length;
                p.Files -= dir == null ? 1 : dir.Files;
                if (dir == null) p.KindBytes[(int)n.Kind] -= n.Size;
                else
                {
                    for (int i = 0; i < Kinds.Count; i++) p.KindBytes[i] -= dir.KindBytes[i];
                    p.CloudBytes -= dir.CloudBytes;
                    p.DeniedInside -= dir.DeniedInside + (dir.Has(Mark.Denied) ? 1 : 0);
                }
                p.Kind = MainKind(p);
                if (p.Parent != null) Sort(p.Parent);
            }
        }

        public static bool IsInside(Node n, Node maybeParent)
        {
            for (; n != null; n = n.Parent) if (n == maybeParent) return true;
            return false;
        }
    }

    // Lo que se le pregunta a Windows sobre el disco.
    public static class Disk
    {
        public const int IdBoth = 10, IdBothRestart = 11, Full = 14, FullRestart = 15;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int infoClass, IntPtr buffer, int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetCompressedFileSizeW(string name, out uint high);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder path, uint size, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumePathNameW(string path, StringBuilder volume, uint size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumeInformationW(string root, IntPtr name, uint nameSize, IntPtr serial, IntPtr maxLen, out uint flags, IntPtr fs, uint fsSize);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetDiskFreeSpaceExW(string dir, out long freeForMe, out long total, out long free);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle h, out Info info);
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct Info { public uint Attr; public long Created, Accessed, Written; public uint Volume, SizeHigh, SizeLow, Links, IdHigh, IdLow; }

        // Prefijo para que Windows acepte rutas de mas de 260 letras.
        public static string Long(string path)
        {
            if (path.StartsWith(@"\\?\")) return path;
            return path.StartsWith(@"\\") ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
        }
        static string Short(string path)
        {
            if (path.StartsWith(@"\\?\UNC\")) return @"\\" + path.Substring(8);
            return path.StartsWith(@"\\?\") ? path.Substring(4) : path;
        }

        // Para listar. Si justo se convirtio en un enlace, no lo sigue.
        public static SafeFileHandle OpenDir(string path) { return CreateFileW(Long(path), 1, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero); }

        static string FinalPath(SafeFileHandle h)
        {
            var sb = new StringBuilder(33000);
            uint n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
            return n == 0 || n >= sb.Capacity ? null : Short(sb.ToString());
        }

        // La ruta real de la carpeta elegida, aunque se haya llegado por un enlace o una letra inventada.
        public static string Resolve(string path)
        {
            string full = Path.GetFullPath(path);
            using (SafeFileHandle h = CreateFileW(Long(full), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
            {
                string real = h.IsInvalid ? null : FinalPath(h);
                return Trim(real ?? full);
            }
        }
        static string Trim(string p) { return p.Length > 3 ? p.TrimEnd('\\') : p; }

        // Que hay ahora mismo en esa ruta, sin seguir enlaces. Null si no existe o no se puede mirar.
        public class Found { public string Path; public long Id, Length, Written; public uint Attr, Links; public bool IsLink; }
        public static Found Look(string path)
        {
            using (SafeFileHandle h = CreateFileW(Long(path), 0x80, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero)) return Read(h);
        }
        static Found Read(SafeFileHandle h)
        {
            Info i;
            if (h.IsInvalid || !GetFileInformationByHandle(h, out i)) return null;
            return new Found { Path = FinalPath(h), Id = ((long)i.IdHigh << 32) | i.IdLow, Length = ((long)i.SizeHigh << 32) | i.SizeLow, Written = i.Written, Attr = i.Attr, Links = i.Links, IsLink = (i.Attr & 0x400) != 0 };
        }
        // Para leer el contenido, sin bajar nada de la nube. Null si no se puede.
        public static SafeFileHandle OpenRead(string path, out Found now)
        {
            SafeFileHandle h = CreateFileW(Long(path), 0x80000000, 7, IntPtr.Zero, 3, 0x08100000, IntPtr.Zero);
            now = Read(h);
            if (now != null) return h;
            h.Dispose();
            return null;
        }

        public static string VolumeOf(string path)
        {
            var sb = new StringBuilder(1024);
            return GetVolumePathNameW(path, sb, (uint)sb.Capacity) ? sb.ToString() : Path.GetPathRoot(path);
        }
        public static bool SupportsHardLinks(string volume)
        {
            uint flags;
            return GetVolumeInformationW(volume, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, out flags, IntPtr.Zero, 0) && (flags & 0x400000) != 0;
        }
        public static long UsedBytes(string root)
        {
            long mine, total, free;
            return GetDiskFreeSpaceExW(root, out mine, out total, out free) ? total - free : -1;
        }
        public static long RealSize(string dir, string name)
        {
            uint high, low = GetCompressedFileSizeW(Long(dir.EndsWith("\\") ? dir + name : dir + "\\" + name), out high);
            if (low == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0) return -1;
            return ((long)high << 32) | low;
        }
    }
}
