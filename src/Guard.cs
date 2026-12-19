using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace Bulto
{
    public class Blocked
    {
        public string Why;
        public bool Uninstall;      // se saca desinstalando, no borrando
    }

    // Decide que no se puede borrar desde Bulto. Ante la duda, no deja.
    public class Guard
    {
        // Carpetas de la raiz de cualquier disco que son de Windows o de programas.
        static readonly string[] RootDirs = {
            "Windows", "Windows.old", "Program Files", "Program Files (x86)", "Program Files (Arm)", "ProgramData", "WindowsApps",
            "System Volume Information", "Recovery", "Boot", "EFI", "PerfLogs", "Config.Msi", "MSOCache", "WpSystem", "WUDownloadCache", "Documents and Settings" };
        static readonly string[] RootFiles = { "pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "DumpStack.log", "DumpStack.log.tmp" };

        const string WhyWindows = "Es de Windows. Si se borra, la PC puede dejar de andar.";
        const string WhyProgram = "Es de un programa instalado. Se saca desinstalándolo, no borrando la carpeta.";
        const string WhySystem = "Es del sistema.";
        const string WhyPersonal = "Es una carpeta principal de Windows. Podés entrar y borrar lo de adentro.";

        readonly Dictionary<string, Blocked> trees = new Dictionary<string, Blocked>(StringComparer.OrdinalIgnoreCase);    // la carpeta y todo lo de adentro
        readonly Dictionary<string, Blocked> alone = new Dictionary<string, Blocked>(StringComparer.OrdinalIgnoreCase);    // solo la carpeta en si
        readonly HashSet<string> above = new HashSet<string>(StringComparer.OrdinalIgnoreCase);                            // carpetas que contienen algo protegido
        readonly List<string> cloud = new List<string>();
        readonly List<string> appData = new List<string>();

        public void ProtectTree(string path, string why, bool uninstall) { Add(trees, path, why, uninstall); }
        public void ProtectAlone(string path, string why) { Add(alone, path, why, false); }

        void Add(Dictionary<string, Blocked> to, string path, string why, bool uninstall)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string full = Path.GetFullPath(path);
                foreach (string p in new[] { full, Disk.Resolve(full) })      // tambien por si la carpeta es un enlace a otro lado
                {
                    string t = p.TrimEnd('\\');
                    if (t.Length < 3) continue;
                    if (!to.ContainsKey(t)) to[t] = new Blocked { Why = why, Uninstall = uninstall };
                    for (int i = t.LastIndexOf('\\'); i > 2; i = t.LastIndexOf('\\', i - 1)) above.Add(t.Substring(0, i));
                }
            }
            catch (Exception) { }       // rutas mal escritas en el registro
        }

        public static Guard ForThisPc()
        {
            var g = new Guard();
            Func<Environment.SpecialFolder, string> dir = delegate(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); };
            g.ProtectTree(dir(Environment.SpecialFolder.Windows), WhyWindows, false);
            g.ProtectTree(dir(Environment.SpecialFolder.ProgramFiles), WhyProgram, true);
            g.ProtectTree(dir(Environment.SpecialFolder.ProgramFilesX86), WhyProgram, true);
            g.ProtectTree(dir(Environment.SpecialFolder.CommonApplicationData), WhyProgram, false);

            string user = dir(Environment.SpecialFolder.UserProfile), users = Path.GetDirectoryName(user);
            string local = dir(Environment.SpecialFolder.LocalApplicationData), roaming = dir(Environment.SpecialFolder.ApplicationData);
            foreach (string s in new[] { "Default", "Default User", "All Users" }) g.ProtectTree(Path.Combine(users, s), WhySystem, false);
            g.ProtectTree(Path.Combine(local, "Programs"), WhyProgram, true);
            g.ProtectTree(Path.Combine(local, "Packages"), WhyProgram, true);
            g.ProtectTree(Path.Combine(local, "Microsoft"), WhyWindows, false);
            g.ProtectTree(Path.Combine(roaming, "Microsoft"), WhyWindows, false);
            foreach (string s in new[] { user, Path.Combine(user, "AppData"), local, roaming, Path.Combine(user, @"AppData\LocalLow"), Path.Combine(local, "Temp"),
                Path.Combine(user, "Downloads"), Find.Downloads(), Path.Combine(users, "Public"), dir(Environment.SpecialFolder.DesktopDirectory), dir(Environment.SpecialFolder.MyDocuments),
                dir(Environment.SpecialFolder.MyPictures), dir(Environment.SpecialFolder.MyMusic), dir(Environment.SpecialFolder.MyVideos) }) g.ProtectAlone(s, WhyPersonal);
            g.appData.Add(Path.Combine(user, "AppData"));
            g.ProtectAlone(System.Reflection.Assembly.GetExecutingAssembly().Location, "Es Bulto, la app que estás usando.");

            foreach (string v in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            {
                string p = Environment.GetEnvironmentVariable(v);
                if (string.IsNullOrEmpty(p)) continue;
                g.ProtectAlone(p, WhyPersonal);
                g.cloud.Add(p.TrimEnd('\\'));
            }
            g.AddInstalled();
            return g;
        }

        // Donde estan instalados los programas y juegos, segun la lista de "Aplicaciones instaladas" de Windows.
        void AddInstalled()
        {
            const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
            foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    try
                    {
                        using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                        using (RegistryKey list = root.OpenSubKey(key))
                        {
                            if (list == null) continue;
                            foreach (string name in list.GetSubKeyNames())
                                using (RegistryKey app = list.OpenSubKey(name))
                                {
                                    if (app == null) continue;
                                    ProtectInstalled(app.GetValue("InstallLocation") as string);
                                    ProtectInstalled(DirOfIcon(app.GetValue("DisplayIcon") as string));
                                }
                        }
                    }
                    catch (Exception) { }
        }

        static string DirOfIcon(string icon)
        {
            if (string.IsNullOrEmpty(icon)) return null;
            int comma = icon.LastIndexOf(',');
            if (comma > 2) icon = icon.Substring(0, comma);
            icon = icon.Trim(' ', '"');
            try { return icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(icon) : null; }
            catch (ArgumentException) { return null; }
        }

        // Algunos programas dicen estar instalados en "C:\" o en Descargas: eso no puede bloquear todo lo de adentro.
        public void ProtectInstalled(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            path = path.Trim(' ', '"');
            try
            {
                if (!Path.IsPathRooted(path) || path.StartsWith(@"\")) return;
                string t = Path.GetFullPath(path).TrimEnd('\\');
                if (t.Length <= 3 || alone.ContainsKey(t) || above.Contains(t) || InsideTree(t) != null) return;
            }
            catch (Exception) { return; }
            ProtectTree(path, WhyProgram, true);
        }

        Blocked InsideTree(string path)
        {
            for (string p = path; p != null && p.Length > 2; )
            {
                Blocked b;
                if (trees.TryGetValue(p, out b)) return b;
                int i = p.LastIndexOf('\\');
                p = i > 2 ? p.Substring(0, i) : null;
            }
            return null;
        }

        // Null si se puede borrar.
        public Blocked Check(string path, bool systemAttribute)
        {
            if (path.Length < 3 || path[1] != ':' || path[2] != '\\') return new Blocked { Why = "No está en un disco de esta PC." };
            string t = path.TrimEnd('\\');
            if (t.Length < 4) return new Blocked { Why = "Es el disco entero." };

            string[] parts = t.Substring(3).Split('\\');
            string first = parts[0];
            if (first.StartsWith("$")) return new Blocked { Why = first.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ? "Ya está en la Papelera. Se libera cuando la vaciás." : WhySystem };
            foreach (string s in RootDirs)
                if (first.Equals(s, StringComparison.OrdinalIgnoreCase))
                {
                    bool program = s.StartsWith("Program Files");
                    return new Blocked { Why = program ? WhyProgram : s == "ProgramData" ? WhyProgram : WhyWindows, Uninstall = program };
                }
            if (parts.Length == 1)
                foreach (string s in RootFiles) if (first.Equals(s, StringComparison.OrdinalIgnoreCase)) return new Blocked { Why = WhyWindows };

            Blocked b = InsideTree(t);
            if (b != null) return b;
            if (alone.TryGetValue(t, out b)) return b;
            if (above.Contains(t)) return new Blocked { Why = "Adentro tiene cosas de Windows o de programas instalados. Podés entrar y elegir." };
            string last = parts[parts.Length - 1];
            if (systemAttribute || last.StartsWith("ntuser.", StringComparison.OrdinalIgnoreCase)) return new Blocked { Why = WhySystem };

            // Windows "arregla" estas rutas al borrar y podria terminar borrando otra cosa.
            foreach (string s in parts) if (s.EndsWith(".") || s.EndsWith(" ")) return new Blocked { Why = "Tiene un nombre raro que la Papelera no maneja bien." };
            if (t.Length >= 260) return new Blocked { Why = "La ruta es demasiado larga para la Papelera." };
            return null;
        }

        // Cosas que se pueden borrar pero conviene saber antes.
        public string Caution(Node n, string path)
        {
            foreach (string c in cloud) if (Inside(path, c)) return "Está en OneDrive: también se borra de la nube.";
            foreach (string a in appData) if (Inside(path, a + @"\Local\Temp")) return "Son temporales de un programa. Conviene cerrarlo antes.";
            if (InAppData(path)) return "Son datos de un programa: puede perder su configuración.";
            if (n.Kind == Kind.Juegos) return "Parece de un juego: si está instalado, conviene desinstalarlo.";
            return null;
        }
        public bool InAppData(string path) { foreach (string a in appData) if (Inside(path, a)) return true; return false; }
        static bool Inside(string path, string dir) { return path.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase); }
    }
}
