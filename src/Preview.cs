using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Bulto
{
    public class PhotoJob
    {
        public string Path;
        public bool Logo;
        public Action<BitmapSource> Then;       // se llama desde otro hilo; null si no tiene foto
    }

    // Las fotos chicas de las listas. Se piden solo las que estan a la vista: al moverse, el pedido nuevo reemplaza al anterior.
    public class Photos
    {
        const int Keep = 400;
        readonly object gate = new object();
        readonly Dictionary<string, BitmapSource> known = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        List<PhotoJob> jobs = new List<PhotoJob>();
        bool working;

        public bool Known(string path, out BitmapSource image) { lock (gate) return known.TryGetValue(path, out image); }
        public void Clear() { lock (gate) { known.Clear(); jobs = new List<PhotoJob>(); } }
        public void Want(List<PhotoJob> list)
        {
            lock (gate)
            {
                jobs = list;
                if (working || list.Count == 0) return;
                working = true;
            }
            var t = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
        void Work()
        {
            while (true)
            {
                PhotoJob j;
                lock (gate)
                {
                    if (jobs.Count == 0) { working = false; return; }
                    j = jobs[0];
                    jobs.RemoveAt(0);
                }
                BitmapSource image = null;
                try { image = j.Logo ? Preview.Logo(j.Path) : Preview.Photo(j.Path); } catch (Exception) { }       // archivo roto: queda el dibujo del tipo
                lock (gate) { if (known.Count >= Keep) known.Clear(); known[j.Path] = image; }
                j.Then(image);
            }
        }
    }

    // La misma miniatura que muestra el Explorador. De a una por vez, en un hilo aparte:
    // si llegan varios pedidos mientras trabaja, solo sirve el ultimo.
    public class Preview
    {
        public const int Side = 280;
        readonly object gate = new object();
        string next;
        Action<string, BitmapSource> then;
        bool working;

        public void Ask(string path, Action<string, BitmapSource> done)
        {
            lock (gate)
            {
                next = path;
                then = done;
                if (working) return;
                working = true;
            }
            var t = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
        public void Forget() { lock (gate) { next = null; then = null; } }

        void Work()
        {
            while (true)
            {
                string path;
                Action<string, BitmapSource> done;
                lock (gate)
                {
                    path = next;
                    done = then;
                    next = null;
                    if (path == null) { working = false; return; }
                }
                BitmapSource image = null;
                try { image = Big(path); } catch (Exception) { }        // sin miniatura o archivo roto: no se muestra nada
                done(path, image);
            }
        }

        // Solo la miniatura: si no hay una de verdad, nada de iconos genericos
        public static BitmapSource Photo(string path) { return Get(path, 128, 0x8); }
        public static BitmapSource Big(string path) { return Get(path, Side, 0x1 | 0x8); }
        // El dibujito propio de un programa
        public static BitmapSource Logo(string path) { return Get(path, 64, 0x4); }

        public static BitmapSource Get(string path, int side, int flags)
        {
            object item;
            Guid id = typeof(IImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out item) < 0) return null;
            IntPtr bmp = IntPtr.Zero;
            try
            {
                // 0x1 BIGGERSIZEOK, 0x4 ICONONLY, 0x8 THUMBNAILONLY
                if (((IImageFactory)item).GetImage(new Extent { X = side, Y = side }, flags, out bmp) < 0) return null;
                BitmapSource s = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                s.Freeze();
                return s;
            }
            finally
            {
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                Marshal.FinalReleaseComObject(item);
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct Extent { public int X, Y; }
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IImageFactory { [PreserveSig] int GetImage(Extent size, int flags, out IntPtr bitmap); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr bind, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object item);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    }
}
