using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Bulto
{
    // Archivos con exactamente el mismo contenido.
    public class Copies
    {
        public List<Node> Files = new List<Node>();
        public Dictionary<Node, long> Written = new Dictionary<Node, long>();   // fecha de cada uno al compararlo
        public long Extra { get { long s = 0; for (int i = 1; i < Files.Count; i++) s += Files[i].Size; return s; } }
    }

    public class Section
    {
        public string Title, About;
        public bool MarkAll;
        public List<Node> Items = new List<Node>();
        public long Size { get { long s = 0; foreach (Node n in Items) s += n.Size; return s; } }
    }

    // Ideas para liberar espacio. Todo sale de lo ya analizado; lo que no se puede borrar no aparece.
    public static class Find
    {
        public const int Max = 150;
        public const long MinCopy = 1 << 20;

        // Solo archivos del usuario. Los de un juego o programa no se ofrecen sueltos: sacarles uno los rompe.
        static IEnumerable<Node> UserFiles(DirNode root, Guard g)
        {
            var stack = new Stack<DirNode>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                DirNode at = stack.Pop();
                if (at.Zone != Kind.None || ProjectDirs.Contains(at.Name) || g.InAppData(at.FullPath + "\\") || IsProgram(at, g)) continue;
                foreach (Node n in at.Children)
                {
                    var d = n as DirNode;
                    if (d != null) stack.Push(d);
                    else if (n.Kind != Kind.Juegos && (n.Kind != Kind.Programas || Kinds.IsSetup(n.Name))) yield return n;
                }
            }
        }

        static readonly HashSet<string> ProjectDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "node_modules", "site-packages", ".git", ".venv", "venv" };
        static readonly HashSet<string> AppDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "app", "bin", "bin32", "bin64", "x64", "x86", "win32", "win64" };

        // Un programa que anda sin instalarse: un .exe con sus piezas al lado, o en una subcarpeta tipo "app" o "bin".
        // Descargas, el Escritorio o un disco entero nunca cuentan como programa, aunque tengan esas cosas sueltas.
        static bool IsProgram(DirNode d, Guard g)
        {
            bool found = HasParts(d);
            for (int i = 0; i < d.Children.Length && !found; i++)
            {
                var sub = d.Children[i] as DirNode;
                found = sub != null && (AppDirs.Contains(sub.Name) || sub.Name.StartsWith("app-", StringComparison.OrdinalIgnoreCase)) && HasParts(sub);
            }
            return found && g.Check(d.FullPath, false) == null;
        }
        static bool HasParts(DirNode d)
        {
            bool exe = false, part = false;
            foreach (Node n in d.Children)
                if (n.IsDir) part |= n.Name.Equals("Engine", StringComparison.OrdinalIgnoreCase);
                else if (n.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = true;
                else part |= n.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            return exe && part;
        }
        static bool CanGo(Node n, Guard g) { return !n.Has(Mark.Cloud) && !n.Has(Mark.Denied) && g.Check(n.FullPath, n.Has(Mark.System)) == null; }
        static int BySize(Node a, Node b) { int c = b.Size.CompareTo(a.Size); return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name); }

        public static List<Node> Heaviest(DirNode root, Guard g)
        {
            var all = new List<Node>();
            foreach (Node n in UserFiles(root, g)) if (n.Size >= 1 << 20) all.Add(n);
            all.Sort(BySize);
            var top = new List<Node>();
            foreach (Node n in all)
            {
                if (CanGo(n, g)) top.Add(n);
                if (top.Count == Max) break;
            }
            return top;
        }

        public static List<Node> CopyCandidates(DirNode root, Guard g)
        {
            var sizes = new Dictionary<long, List<Node>>();
            foreach (Node n in UserFiles(root, g))
            {
                if (n.Length < MinCopy || n.Has(Mark.Shared) || n.Has(Mark.Cloud)) continue;
                List<Node> same;
                if (!sizes.TryGetValue(n.Length, out same)) sizes[n.Length] = same = new List<Node>();
                same.Add(n);
            }
            var list = new List<Node>();
            foreach (List<Node> same in sizes.Values)
            {
                if (same.Count < 2) continue;
                List<Node> ok = same.FindAll(delegate(Node n) { return CanGo(n, g); });
                if (ok.Count > 1) list.AddRange(ok);
            }
            return list;
        }

        public static Node At(DirNode root, string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string from = root.Name.TrimEnd('\\');
            path = path.TrimEnd('\\');
            if (path.Equals(from, StringComparison.OrdinalIgnoreCase)) return root;
            if (!path.StartsWith(from + "\\", StringComparison.OrdinalIgnoreCase)) return null;
            Node n = root;
            foreach (string part in path.Substring(from.Length + 1).Split('\\'))
            {
                var d = n as DirNode;
                n = d == null ? null : Array.Find(d.Children, delegate(Node x) { return x.Name.Equals(part, StringComparison.OrdinalIgnoreCase); });
                if (n == null) return null;
            }
            return n;
        }

        // Lo ultimo que se toco adentro de una carpeta
        public static int Newest(Node n)
        {
            var d = n as DirNode;
            int max = n.Written;
            if (d != null) foreach (Node c in d.Children) max = Math.Max(max, Newest(c));
            return max;
        }

        public static List<Section> Leftovers(DirNode root, Guard g, string temp, string crashes, string downloads, DateTime now)
        {
            int week = Node.Minutes(now.AddDays(-7)), month = Node.Minutes(now.AddDays(-30));
            var list = new List<Section> {
                new Section { Title = "Temporales de programas", About = "Nadie los tocó en la última semana. Conviene cerrar los programas antes de borrarlos.", MarkAll = true },
                new Section { Title = "Informes de errores", About = "Los guarda Windows cuando un programa se cierra mal. Solo sirven para investigar el problema.", MarkAll = true },
                new Section { Title = "Descargas sin terminar", About = "Pedazos de descargas que nadie tocó en la última semana.", MarkAll = true },
                new Section { Title = "Instaladores en Descargas", About = "Tienen más de un mes. Alguno puede ser un programa que usás desde ahí: fijate antes de marcarlo." } };
            Action<int, string, Predicate<Node>> add = delegate(int i, string path, Predicate<Node> want)
            {
                var d = At(root, path) as DirNode;
                if (d == null) return;
                foreach (Node n in d.Children)
                {
                    var sub = n as DirNode;
                    if (n.Size > 0 && want(n) && (sub == null || (sub.DeniedInside == 0 && sub.CloudBytes == 0)) && CanGo(n, g)) list[i].Items.Add(n);
                }
            };
            add(0, temp, delegate(Node n) { return Newest(n) < week; });
            add(1, crashes, delegate(Node n) { return !n.IsDir && n.Name.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase); });
            add(2, downloads, delegate(Node n) { return !n.IsDir && Kinds.IsPartial(n.Name) && n.Written < week; });
            add(3, downloads, delegate(Node n) { return !n.IsDir && Kinds.IsInstaller(n.Name) && n.Written < month; });
            foreach (Section s in list) { s.Items.Sort(BySize); if (s.Items.Count > Max) s.Items.RemoveRange(Max, s.Items.Count - Max); }
            list.RemoveAll(delegate(Section s) { return s.Items.Count == 0; });
            return list;
        }

        static readonly Guid DownloadsId = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
        public static string Downloads()        // puede estar en otro disco
        {
            IntPtr p;
            if (SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero, out p) < 0) return null;
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }
    }

    // Compara contenidos de a uno y con la prioridad mas baja del disco. Solo lee.
    public class CopyFinder
    {
        const int Edge = 64 * 1024;
        public long Done, Total;
        public volatile bool Reading;       // ya se sabe cuanto hay que leer
        volatile bool cancelled;
        readonly byte[] buffer = new byte[1 << 20];
        public void Cancel() { cancelled = true; }
        public bool Cancelled { get { return cancelled; } }

        public List<Copies> Run(List<Node> files)
        {
            SetThreadPriority(GetCurrentThread(), 0x10000);     // modo de fondo: cede el disco a cualquier otro programa
            try
            {
                // Primero el principio y el final, que descarta casi todo leyendo muy poco
                List<List<Node>> maybe = Split(files, true, null);
                foreach (List<Node> g in maybe) foreach (Node n in g) Total += n.Length;
                Reading = true;
                var result = new List<Copies>();
                foreach (List<Node> g in maybe)
                {
                    var written = new Dictionary<Node, long>();
                    foreach (List<Node> same in Split(g, false, written))
                    {
                        var c = new Copies { Files = same };
                        foreach (Node n in same) c.Written[n] = written[n];
                        result.Add(c);
                    }
                    if (cancelled) return null;
                }
                result.Sort(delegate(Copies a, Copies b) { return b.Extra.CompareTo(a.Extra); });
                return cancelled ? null : result;
            }
            finally { SetThreadPriority(GetCurrentThread(), 0x20000); }
        }

        List<List<Node>> Split(List<Node> files, bool edges, Dictionary<Node, long> written)
        {
            var groups = new Dictionary<string, List<Node>>();
            foreach (Node n in files)
            {
                if (cancelled) break;
                string key = null;
                try { key = Hash(n, edges, written); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (key == null) continue;                      // en uso, sin permiso o cambio: no se ofrece
                List<Node> g;
                if (!groups.TryGetValue(key, out g)) groups[key] = g = new List<Node>();
                g.Add(n);
            }
            var list = new List<List<Node>>();
            foreach (List<Node> g in groups.Values) if (g.Count > 1) list.Add(g);
            return list;
        }

        string Hash(Node n, bool edges, Dictionary<Node, long> written)
        {
            long end = Interlocked.Read(ref Done) + n.Length;
            try
            {
                Disk.Found now;
                using (SafeFileHandle h = Disk.OpenRead(n.FullPath, out now))
                {
                    // Otro archivo, otro tamano, o el mismo con dos nombres: borrarlo no liberaria nada
                    if (h == null || now.Length != n.Length || now.Links != 1 || (n.Id != 0 && now.Id != n.Id)) return null;
                    if (written != null) written[n] = now.Written;
                    using (var f = new FileStream(h, FileAccess.Read, 1))
                    using (var sha = new SHA256Cng())
                    {
                        if (edges)
                        {
                            int a = Fill(f, 0, Edge);
                            f.Position = n.Length - Edge;
                            int b = Fill(f, Edge, Edge);
                            return n.Length + " " + BitConverter.ToString(sha.ComputeHash(buffer, 0, a + b));
                        }
                        while (true)
                        {
                            if (cancelled) return null;
                            int r = f.Read(buffer, 0, buffer.Length);
                            if (r == 0) break;
                            sha.TransformBlock(buffer, 0, r, null, 0);
                            Interlocked.Add(ref Done, r);
                        }
                        sha.TransformFinalBlock(buffer, 0, 0);
                        return BitConverter.ToString(sha.Hash);
                    }
                }
            }
            finally { if (!edges) Interlocked.Exchange(ref Done, end); }
        }
        int Fill(FileStream f, int at, int count)
        {
            int got = 0;
            while (got < count) { int r = f.Read(buffer, at + got, count - got); if (r == 0) break; got += r; }
            return got;
        }

        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] static extern bool SetThreadPriority(IntPtr thread, int priority);
    }
}
