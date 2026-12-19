using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Bulto
{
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
                try { image = Get(path); } catch (Exception) { }        // sin miniatura o archivo roto: no se muestra nada
                done(path, image);
            }
        }

        public static BitmapSource Get(string path)
        {
            object item;
            Guid id = typeof(IImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out item) < 0) return null;
            IntPtr bmp = IntPtr.Zero;
            try
            {
                // BIGGERSIZEOK | THUMBNAILONLY: si no hay miniatura de verdad, nada de iconos genericos
                if (((IImageFactory)item).GetImage(new Extent { X = Side, Y = Side }, 0x1 | 0x8, out bmp) < 0) return null;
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
