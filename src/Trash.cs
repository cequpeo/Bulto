using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Bulto
{
    // Algo marcado, vuelto a medir justo antes de confirmar.
    public class Doomed
    {
        public Node Node;
        public string Path, Caution, Problem;   // con Problem no se borra
        public long Id, Size, Length;
        public bool Shared, Done;
        public Kept Kept;                       // si es una copia repetida, con cual se queda
    }
    public class Kept { public string Path; public long Id, Written, Mine; }

    // Manda cosas a la Papelera. Por aca no hay ningun camino que borre definitivo:
    // se revisa antes si entran y, si Windows igual avisa que no las puede reciclar, se corta.
    public class Trash
    {
        readonly Guard guard;
        public Trash(Guard g) { guard = g; }

        // ---------- revision ----------
        public Doomed Check(Node n, CancelFlag cancel) { return Check(n, cancel, null); }
        public Doomed Check(Node n, CancelFlag cancel, Kept kept)
        {
            string path = n.FullPath;
            var d = new Doomed { Node = n, Path = path, Id = n.Id, Size = n.Size, Length = n.Length, Shared = n.Has(Mark.Shared), Kept = kept };
            d.Problem = Refuse(d, n.Has(Mark.System));
            if (d.Problem != null) return d;

            if (n.IsDir)
            {
                var s = new Scanner(2);
                cancel.Scanner = s;
                if (cancel.Cancelled) return null;
                ScanResult r;
                try { r = s.Run(path); }
                catch (IOException) { d.Problem = "No se pudo leer."; return d; }
                if (r == null) return null;
                d.Size = r.Root.Size;
                d.Length = r.Root.Length;
                if (r.Denied.Count > 0) d.Problem = "Adentro hay carpetas que no se pueden leer.";
                else if (r.CloudFiles > 0 || r.Root.CloudBytes > 0) d.Problem = "Tiene archivos que están solo en la nube. Borralo desde OneDrive.";
            }
            else
            {
                if (n.Has(Mark.Cloud)) d.Problem = "Está solo en la nube: acá no ocupa espacio.";
                try { var f = new FileInfo(Disk.Long(path)); d.Length = f.Length; if (d.Length != n.Length) d.Size = d.Length; }
                catch (Exception) { }       // si no se puede volver a medir, queda lo del analisis
            }
            d.Caution = guard.Caution(n, path);
            return d;
        }

        // Motivo para no tocarlo, o null. Se corre al confirmar y otra vez en el momento de borrar.
        string Refuse(Doomed d, bool system)
        {
            Blocked b = guard.Check(d.Path, system);
            if (b != null) return b.Why;
            Disk.Found f = Disk.Look(d.Path);
            if (f == null) return "Ya no está, o no se puede abrir.";
            if (f.IsLink) return "Es un enlace a otro lugar.";
            if (!string.Equals(f.Path, d.Path, StringComparison.OrdinalIgnoreCase) || (d.Id != 0 && f.Id != d.Id))
                return "Cambió desde el análisis. Volvé a analizar.";
            if ((f.Attr & 4) != 0 && !system) return "Es del sistema.";
            if (d.Kept != null)
            {
                // La copia que queda tiene que seguir ahi, y ninguna de las dos puede haber cambiado desde que se compararon
                Disk.Found k = Disk.Look(d.Kept.Path);
                if (k == null || k.Id != d.Kept.Id || k.Written != d.Kept.Written || f.Written != d.Kept.Mine) return "Alguna de las copias cambió. Buscá repetidos de nuevo.";
            }
            return null;
        }

        // Si lo marcado no entra en la Papelera, Windows lo borraria de verdad, o tiraria lo mas viejo para hacer lugar.
        public static string RoomProblem(Bin bin, long item, long all)
        {
            if (bin == null) return "Este disco no tiene Papelera.";
            if (bin.Off) return "La Papelera está apagada en este disco.";
            if (item > bin.Capacity) return "Es muy grande para la Papelera (entran " + Fmt.Size(bin.Capacity) + ").";
            if (bin.Used + all > bin.Capacity)
                return "La Papelera no tiene lugar: hay " + Fmt.Size(bin.Used) + " de " + Fmt.Size(bin.Capacity) + ". Vaciala primero o marcá menos cosas.";
            return null;
        }
        public static void CheckRoom(List<Doomed> list, Func<string, Bin> binOf)
        {
            var bins = new Dictionary<string, Bin>(StringComparer.OrdinalIgnoreCase);
            var sums = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (Doomed d in list)
            {
                if (d.Problem != null) continue;
                string root = d.Path.Substring(0, 3);
                if (!bins.ContainsKey(root)) { bins[root] = binOf(root); sums[root] = 0; }
                long need = Math.Max(d.Size, d.Length);
                if (bins[root] == null || need <= bins[root].Capacity) sums[root] += need;
            }
            foreach (Doomed d in list)
                if (d.Problem == null)
                {
                    string root = d.Path.Substring(0, 3);
                    d.Problem = RoomProblem(bins[root], Math.Max(d.Size, d.Length), sums[root]);
                }
        }

        // ---------- borrado ----------
        // Cada cosa va por separado: si una falla, las demas siguen.
        public void Send(List<Doomed> list, Func<string, Bin> binOf) { Send(list, binOf, delegate { }); }
        public void Send(List<Doomed> list, Func<string, Bin> binOf, Action<int> progress)
        {
            int at = 0;
            foreach (Doomed d in list)
            {
                progress(++at);
                if (d.Problem != null) continue;
                d.Problem = Refuse(d, false) ?? RoomProblem(binOf(d.Path.Substring(0, 3)), Math.Max(d.Size, d.Length), Math.Max(d.Size, d.Length));
                if (d.Problem != null) continue;
                try { d.Problem = Recycle(d.Path); }
                catch (Exception e) { d.Problem = "Windows no pudo mandarlo a la Papelera. " + Reason(Marshal.GetHRForException(e)); }
                d.Done = d.Problem == null;
            }
        }

        // Las operaciones del Explorador necesitan un hilo STA propio para no trabar la ventana.
        public static void RunSta(Action work, Action<Exception> done)
        {
            var t = new Thread(delegate()
            {
                Exception error = null;
                try { work(); } catch (Exception e) { error = e; }
                done(error);
            }) { IsBackground = false };        // si cierran la ventana, termina lo que estaba haciendo
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        static string Recycle(string path)
        {
            object item = null, op = null;
            try
            {
                Guid id = typeof(IShellItem).GUID;
                SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out item);
                string real;
                ((IShellItem)item).GetDisplayName(0x80058000, out real);
                if (!string.Equals(real, path, StringComparison.OrdinalIgnoreCase)) return "Tiene un nombre raro que la Papelera no maneja bien.";

                op = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09")));
                var file = (IFileOperation)op;
                var sink = new Sink();
                uint cookie;
                file.Advise(sink, out cookie);
                // SILENT | NOCONFIRMATION | ALLOWUNDO | NOERRORUI | WANTNUKEWARNING | RECYCLEONDELETE | EARLYFAILURE
                file.SetOperationFlags(0x4 | 0x10 | 0x40 | 0x400 | 0x4000 | 0x80000 | 0x100000);
                file.DeleteItem((IShellItem)item, null);
                int hr = file.PerformOperations();
                bool aborted;
                file.GetAnyOperationsAborted(out aborted);
                file.Unadvise(cookie);

                if (sink.WouldNuke) return "Windows no puede mandarlo a la Papelera. No lo borré.";
                if (sink.Result < 0) return "Windows no pudo. " + Reason(sink.Result);
                if (hr < 0) return "Windows no pudo. " + Reason(hr);
                if (aborted || !sink.InBin || Disk.Look(path) != null) return "Windows no lo mandó a la Papelera.";
                return null;
            }
            finally
            {
                if (op != null) Marshal.FinalReleaseComObject(op);
                if (item != null) Marshal.FinalReleaseComObject(item);
            }
        }

        static string Reason(int hr)
        {
            switch ((uint)hr)
            {
                case 0x80070005: case 0x80270002: case 0x80270021: case 0x80270022: return "No hay permiso.";
                case 0x80070020: case 0x80070021: case 0x80270027: case 0x80270028: return "Algún programa lo está usando.";
            }
            return "Código " + hr.ToString("X8") + ".";
        }

        public class Sink : IFileOperationProgressSink
        {
            const int Abort = unchecked((int)0x80004004);
            public bool WouldNuke, InBin;
            public int Result;

            // Sin la marca TSF_DELETE_RECYCLE_IF_POSSIBLE, Windows esta por borrar definitivo: se corta ahi.
            public int PreDeleteItem(uint flags, IShellItem item)
            {
                if ((flags & 0x80) != 0) return 0;
                WouldNuke = true;
                return Abort;
            }
            public int PostDeleteItem(uint flags, IShellItem item, int hr, IShellItem created)
            {
                if (hr < 0) Result = hr;
                InBin = hr >= 0 && created != null;
                return 0;
            }
            public int StartOperations() { return 0; }
            public int FinishOperations(int hr) { return 0; }
            public int PreRenameItem(uint f, IShellItem i, string n) { return 0; }
            public int PostRenameItem(uint f, IShellItem i, string n, int hr, IShellItem c) { return 0; }
            public int PreMoveItem(uint f, IShellItem i, IShellItem d, string n) { return 0; }
            public int PostMoveItem(uint f, IShellItem i, IShellItem d, string n, int hr, IShellItem c) { return 0; }
            public int PreCopyItem(uint f, IShellItem i, IShellItem d, string n) { return 0; }
            public int PostCopyItem(uint f, IShellItem i, IShellItem d, string n, int hr, IShellItem c) { return 0; }
            public int PreNewItem(uint f, IShellItem d, string n) { return 0; }
            public int PostNewItem(uint f, IShellItem d, string n, string t, uint a, int hr, IShellItem c) { return 0; }
            public int UpdateProgress(uint total, uint soFar) { return 0; }
            public int ResetTimer() { return 0; }
            public int PauseTimer() { return 0; }
            public int ResumeTimer() { return 0; }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr bind, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object item);
    }

    public class CancelFlag
    {
        public volatile bool Cancelled;
        public volatile Scanner Scanner;
        public void Cancel() { Cancelled = true; Scanner s = Scanner; if (s != null) s.Cancel(); }
    }

    // Cuanto entra en la Papelera de un disco. Solo lee la configuracion de Windows.
    public class Bin
    {
        public long Capacity, Used, Items;
        public bool Off;

        public static Bin Of(string root)
        {
            var drive = new DriveInfo(root);
            if (!drive.IsReady || drive.DriveType != DriveType.Fixed) return null;
            var b = new Bin();
            foreach (RegistryKey hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                using (RegistryKey k = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer"))
                    if (k != null && Convert.ToInt32(k.GetValue("NoRecycleFiles", 0)) == 1) b.Off = true;

            // Lo que usa Windows si nunca se toco: 10% de los primeros 40 GB y 5% del resto.
            long gb40 = 40L << 30;
            b.Capacity = Math.Min(drive.TotalSize, gb40) / 10 + Math.Max(0, drive.TotalSize - gb40) / 20;
            var name = new StringBuilder(100);
            if (GetVolumeNameForVolumeMountPointW(root, name, 100))
            {
                string s = name.ToString();
                int a = s.IndexOf('{'), z = s.IndexOf('}');
                if (a >= 0 && z > a)
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + s.Substring(a, z - a + 1)))
                        if (k != null)
                        {
                            if (Convert.ToInt32(k.GetValue("NukeOnDelete", 0)) == 1) b.Off = true;
                            object max = k.GetValue("MaxCapacity");
                            if (max != null) b.Capacity = (long)(uint)Convert.ToInt32(max) << 20;
                        }
            }
            var info = new BinInfo { Size = Marshal.SizeOf(typeof(BinInfo)) };
            if (SHQueryRecycleBinW(root, ref info) >= 0) { b.Used = info.Bytes; b.Items = info.Items; }
            return b;
        }

        // Lo unico en Bulto que borra para siempre. Se llama solo despues de confirmar.
        public static bool Empty(string[] roots)
        {
            bool ok = true;
            foreach (string r in roots)
            {
                if (r == null || r.Length != 3 || !r.EndsWith(@":\")) { ok = false; continue; }     // sin disco, Windows vaciaria todas
                var info = new BinInfo { Size = Marshal.SizeOf(typeof(BinInfo)) };
                if (SHQueryRecycleBinW(r, ref info) >= 0 && info.Items == 0) continue;      // vacia: Windows daria error
                ok &= SHEmptyRecycleBinW(IntPtr.Zero, r, 0x1 | 0x2 | 0x4) >= 0;             // sin preguntar de nuevo, sin ventana, sin sonido
            }
            return ok;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr owner, string root, uint flags);

        [StructLayout(LayoutKind.Sequential)] struct BinInfo { public int Size; public long Bytes, Items; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref BinInfo info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumeNameForVolumeMountPointW(string mount, StringBuilder name, uint size);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        void BindToHandler(IntPtr bind, ref Guid handler, ref Guid iid, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int hr);
        [PreserveSig] int PreRenameItem(uint f, IShellItem i, [MarshalAs(UnmanagedType.LPWStr)] string n);
        [PreserveSig] int PostRenameItem(uint f, IShellItem i, [MarshalAs(UnmanagedType.LPWStr)] string n, int hr, IShellItem c);
        [PreserveSig] int PreMoveItem(uint f, IShellItem i, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n);
        [PreserveSig] int PostMoveItem(uint f, IShellItem i, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n, int hr, IShellItem c);
        [PreserveSig] int PreCopyItem(uint f, IShellItem i, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n);
        [PreserveSig] int PostCopyItem(uint f, IShellItem i, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n, int hr, IShellItem c);
        [PreserveSig] int PreDeleteItem(uint f, IShellItem i);
        [PreserveSig] int PostDeleteItem(uint f, IShellItem i, int hr, IShellItem c);
        [PreserveSig] int PreNewItem(uint f, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n);
        [PreserveSig] int PostNewItem(uint f, IShellItem d, [MarshalAs(UnmanagedType.LPWStr)] string n, [MarshalAs(UnmanagedType.LPWStr)] string t, uint a, int hr, IShellItem c);
        [PreserveSig] int UpdateProgress(uint total, uint soFar);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(IFileOperationProgressSink sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr owner);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems([MarshalAs(UnmanagedType.IUnknown)] object items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink sink);
        void RenameItems([MarshalAs(UnmanagedType.IUnknown)] object items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        void MoveItem(IShellItem item, IShellItem dest, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink sink);
        void MoveItems([MarshalAs(UnmanagedType.IUnknown)] object items, IShellItem dest);
        void CopyItem(IShellItem item, IShellItem dest, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink sink);
        void CopyItems([MarshalAs(UnmanagedType.IUnknown)] object items, IShellItem dest);
        void DeleteItem(IShellItem item, IFileOperationProgressSink sink);
        void DeleteItems([MarshalAs(UnmanagedType.IUnknown)] object items);
        void NewItem(IShellItem dest, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string template, IFileOperationProgressSink sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
}
