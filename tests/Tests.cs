using System;
using System.IO;
using System.Runtime.Versioning;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace Bulto
{
    static partial class Tests
    {
        static int passed, failed;
        static void Ok(bool ok, string what) { if (ok) passed++; else { failed++; Console.WriteLine("FALLA: " + what); } }
        static void Eq(object want, object got, string what) { Ok(want.ToString() == got.ToString(), what + " | esperaba [" + want + "] y dio [" + got + "]"); }

        [STAThread]
        static int Main(string[] a)
        {
            if (a.Length == 2 && a[0] == "--icon") { WriteIcon(a[1]); return 0; }
            if (a.Length == 1 && a[0] == "--arranque")
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                Guard g = Guard.ForThisPc();
                Console.WriteLine("protecciones {0} ms", w.ElapsedMilliseconds); w.Restart();
                byte[] icon = Ui.RenderIcon(64);
                Console.WriteLine("icono {0} ms", w.ElapsedMilliseconds); w.Restart();
                var ui = new Ui(new Store(Path.Combine(Path.GetTempPath(), "bulto-no-existe.txt")), g);
                Console.WriteLine("armar la ventana {0} ms", w.ElapsedMilliseconds); w.Restart();
                Lay(ui, 1180, 760);
                Console.WriteLine("acomodarla {0} ms", w.ElapsedMilliseconds);
                return 0;
            }
            if (a.Length == 2 && a[0] == "--medir") { Measure(a[1]); return 0; }
            string here = Path.GetDirectoryName(typeof(Tests).Assembly.Location), dir = Path.Combine(here, "prueba");
            new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            dir = Disk.Resolve(dir);
            Console.WriteLine("Carpeta de prueba: " + dir);
            if (Directory.Exists(dir)) Wipe(dir);
            Directory.CreateDirectory(dir);
            try
            {
                Run("tamanos", delegate { Sizes(dir); });
                Run("casos raros", delegate { Tricky(dir); });
                Run("cancelar", delegate { Cancelling(dir); });
                Run("areas", Areas);
                Run("textos", Texts);
                Run("configuracion", delegate { Config(dir); });
                Run("protecciones", delegate { Protections(dir); });
                Run("lugar en la Papelera", Room);
                Run("Papelera", delegate { Recycling(dir); });
                Run("ventana", delegate { Window(dir); });
                Run("listas", delegate { Lists(dir); });
                Run("repetidos", delegate { Repeated(dir); });
            Run("portatiles", delegate { Portable(dir); });
                Run("vista previa", delegate { Previews(dir); });
                Run("lista y fotos", delegate { Side(dir); });
            Run("vaciar (simulado)", delegate { Emptying(dir); });
                Run("capturas", delegate { Shots(dir, Path.Combine(here, "capturas")); PhotoShots(dir, Path.Combine(here, "capturas")); });
            }
            finally { Wipe(dir); }
            Console.WriteLine("{0} bien, {1} mal", passed, failed);
            return failed == 0 ? 0 : 1;
        }

        // Analiza un disco o carpeta (solo lectura) y muestra totales, sin nombres.
        static void Measure(string path)
        {
            ScanResult r = new Scanner().Run(path);
            long peak = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64;
            long kept = GC.GetTotalMemory(true);
            Console.WriteLine("{0}: {1:0.0} s, {2}, {3} sin leer", path, r.Time.TotalSeconds, Fmt.Count(r.Root.Files, "archivo", "archivos"), r.Denied.Count);
            Console.WriteLine("  Bulto {0}, Windows {1}, diferencia {2}", Fmt.Size(r.Root.Size), Fmt.Size(r.Used), Fmt.Size(r.Used - r.Root.Size));
            Console.WriteLine("  repetidos {0} ({1}), nube {2} ({3}), comprimidos {4}, enlaces {5}", r.SharedFiles, Fmt.Size(r.SharedBytes), r.CloudFiles, Fmt.Size(r.CloudBytes), Fmt.Size(r.SqueezedBytes), r.Links);
            Console.WriteLine("  memoria: maximo {0}, al terminar {1}", Fmt.Size(peak), Fmt.Size(kept));
            GC.KeepAlive(r);
        }

        static void Run(string name, Action test)
        {
            int before = failed;
            try { test(); }
            catch (Exception e) { failed++; Console.WriteLine("FALLA: " + name + " se corto: " + e); }
            Console.WriteLine((failed == before ? "bien  " : "MAL   ") + name);
        }

        // Borra la carpeta de prueba sin meterse en los enlaces.
        static void Wipe(string dir)
        {
            foreach (string d in Directory.GetDirectories(dir))
                if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) Directory.Delete(d); else Wipe(d);
            foreach (string f in Directory.GetFiles(dir)) File.Delete(f);
            Directory.Delete(dir);
        }
    }
}
