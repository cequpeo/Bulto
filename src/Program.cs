using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Windows;

[assembly: AssemblyTitle("Bulto")]
[assembly: AssemblyProduct("Bulto")]
[assembly: AssemblyDescription("Muestra qué ocupa espacio en el disco")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace Bulto
{
    static class Program
    {
        // .NET recuerda que necesito la vez anterior y lo prepara en paralelo: abre mas rapido desde la segunda vez.
        static void FastStart(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                System.Runtime.ProfileOptimization.SetProfileRoot(dir);
                System.Runtime.ProfileOptimization.StartProfile("arranque.dat");
            }
            catch (Exception) { }       // solo es una mejora; sin permiso para escribir, abre igual
        }

        [STAThread]
        static void Main()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Bulto");
                FastStart(dir);
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                app.Run(new Ui(new Store(Path.Combine(dir, "config.txt")), Guard.ForThisPc()).Win);
            }
            catch (Exception e) { MessageBox.Show("Bulto tuvo un problema y se cerró.\n" + e.Message, "Bulto"); }
        }
    }
}
