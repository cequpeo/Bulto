using System;
using System.Collections.Generic;
using System.Globalization;

namespace Bulto
{
    public enum Kind : sbyte { None = -1, Juegos, Videos, Fotos, Musica, Programas, Documentos, Windows, Otros }

    // De que tipo es cada cosa. El color depende solo del tipo, nunca del tamano.
    public static class Kinds
    {
        public const int Count = 8;
        public static readonly string[] Names = { "Juegos", "Videos", "Fotos", "Música", "Programas", "Documentos y ZIP", "Windows", "Otros" };
        public static readonly string[] Colors = { "#A78BFA", "#F26B50", "#38B6E8", "#35C77B", "#F2B01E", "#F295C6", "#56659A", "#8F897F" };
        public static readonly string[] Icons = { "\uE7FC", "\uE714", "\uE91B", "\uEC4F", "\uECAA", "\uE8A5", "\uE770", "\uE7C3" };

        static readonly HashSet<string> GameDirs = Set("steamapps|epic games|riot games|xboxgames|gog games|gog galaxy|ea games|origin games|" +
            "ubisoft game launcher|rockstar games|.minecraft|.tlauncher|roblox|curseforge|modrinthapp|prismlauncher|world of warcraft|battle.net games");
        static readonly HashSet<string> WindowsDirs = Set("windows|windows.old|system volume information|recovery|boot|efi|perflogs|config.msi|$winreagent|$windows.~bt|$windows.~ws|$sysreset|windowsapps|wpsystem|wudownloadcache");
        static readonly HashSet<string> ProgramDirs = Set("program files|program files (x86)|program files (arm)|programdata");
        static readonly HashSet<string> WindowsFiles = Set("pagefile.sys|hiberfil.sys|swapfile.sys|bootmgr|bootnxt|dumpstack.log|dumpstack.log.tmp");
        static readonly Dictionary<string, Kind> Ext = MakeExt();

        static HashSet<string> Set(string s) { return new HashSet<string>(s.Split('|'), StringComparer.OrdinalIgnoreCase); }
        static Dictionary<string, Kind> MakeExt()
        {
            var d = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
            Action<Kind, string> add = delegate(Kind k, string list) { foreach (string e in list.Split(' ')) d[e] = k; };
            add(Kind.Juegos, "pak vpk ucas utoc rpf bsa ba2 wad bsp unity3d assets gcf forge nsp xci nds gba sfc z64 wbfs rvz cso pbp mca");
            add(Kind.Videos, "mp4 mkv avi mov wmv webm m4v flv mpg mpeg ts m2ts vob 3gp ogv mts prproj aep veg");
            add(Kind.Fotos, "jpg jpeg png gif bmp webp heic heif tif tiff raw cr2 cr3 nef arw dng psd svg ico avif kra xcf ai");
            add(Kind.Musica, "mp3 flac wav ogg m4a aac wma opus aiff aif mid midi flp als sf2");
            add(Kind.Programas, "exe msi dll msix appx msixbundle appxbundle sys ocx apk jar node pyd so lib pdb cab");
            add(Kind.Documentos, "pdf doc docx xls xlsx ppt pptx txt rtf odt ods odp csv epub mobi md one pst ost zip rar 7z tar gz bz2 xz iso img vhd vhdx");
            return d;
        }

        static readonly HashSet<string> Installers = Set("exe|msi|msix|msixbundle|appx|appxbundle");
        static readonly HashSet<string> Partials = Set("crdownload|part|partial|download|opdownload");
        // Solo cosas que se miran o escuchan. Nada que se ejecute: ni programas, ni scripts, ni accesos directos.
        static readonly HashSet<string> Openable = Set("jpg|jpeg|png|gif|bmp|webp|heic|heif|tif|tiff|cr2|cr3|nef|arw|dng|avif|psd|" +
            "mp4|mkv|avi|mov|wmv|webm|m4v|flv|mpg|mpeg|m2ts|mts|vob|3gp|ogv|mp3|flac|wav|ogg|m4a|aac|wma|opus|aiff|" +
            "pdf|txt|docx|xlsx|pptx|rtf|odt|ods|odp|csv|epub|zip|rar|7z");
        static string ExtOf(string name) { int dot = name.LastIndexOf('.'); return dot < 0 ? "" : name.Substring(dot + 1); }
        public static bool IsInstaller(string name) { return Installers.Contains(ExtOf(name)); }
        // Un .exe cualquiera puede ser un programa en uso: cuenta como instalador solo si el nombre lo dice.
        public static bool IsSetup(string name)
        {
            return IsInstaller(name) && (!ExtOf(name).Equals("exe", StringComparison.OrdinalIgnoreCase)
                || name.IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("instal", StringComparison.OrdinalIgnoreCase) >= 0);
        }
        public static bool IsPartial(string name) { return Partials.Contains(ExtOf(name)); }
        public static bool CanOpen(Node n) { return !n.IsDir && !n.Has(Mark.Cloud) && Openable.Contains(ExtOf(n.Name)); }
        public static bool HasLogo(Node n) { return !n.IsDir && !n.Has(Mark.Cloud) && ExtOf(n.Name).Equals("exe", StringComparison.OrdinalIgnoreCase); }
        public static bool HasPreview(Node n)
        {
            Kind k;
            return !n.IsDir && !n.Has(Mark.Cloud) && n.Size > 0 && Ext.TryGetValue(ExtOf(n.Name), out k) && (k == Kind.Fotos || k == Kind.Videos || ExtOf(n.Name).Equals("pdf", StringComparison.OrdinalIgnoreCase));
        }

        public static Kind OfFile(DirNode parent, string name)
        {
            if (parent.Zone != Kind.None) return parent.Zone;
            if (IsVolumeRoot(parent) && WindowsFiles.Contains(name)) return Kind.Windows;
            int dot = name.LastIndexOf('.');
            Kind k;
            return dot >= 0 && Ext.TryGetValue(name.Substring(dot + 1), out k) ? k : Kind.Otros;
        }

        public static Kind ZoneOf(DirNode parent, string name) { return Zone(parent.Zone, IsVolumeRoot(parent), parent.Name, name); }

        static Kind Zone(Kind above, bool atRoot, string parentName, string name)
        {
            if (above == Kind.Windows) return above;
            if (GameDirs.Contains(name)) return Kind.Juegos;
            if (atRoot && WindowsDirs.Contains(name)) return Kind.Windows;
            if (atRoot && ProgramDirs.Contains(name)) return Kind.Programas;
            if (name.Equals("Programs", StringComparison.OrdinalIgnoreCase) && parentName.Equals("Local", StringComparison.OrdinalIgnoreCase)) return Kind.Programas;
            return above;
        }

        // Para cuando se elige mirar una carpeta que ya esta adentro de otra conocida.
        public static Kind ZoneOfPath(string path)
        {
            string[] parts = path.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            Kind z = Kind.None;
            for (int i = 1; i < parts.Length; i++) z = Zone(z, i == 1, parts[i - 1], parts[i]);
            return z;
        }

        static bool IsVolumeRoot(DirNode d) { return d.Parent == null && d.Name.Length <= 3; }

        // Nombres que no dicen nada se muestran en criollo. La ruta real se ve igual al pasar el mouse.
        public static string Label(Node n)
        {
            if (n.Parent == null) return n.Name.Length <= 3 ? "Disco " + n.Name.Substring(0, 1) : LastPart(n.Name);
            if (!IsVolumeRoot(n.Parent)) return n.Name;
            switch (n.Name.ToLowerInvariant())
            {
                case "$recycle.bin": return "Papelera";
                case "users": return "Usuarios";
                case "program files": return "Programas";
                case "program files (x86)": return "Programas (x86)";
                case "programdata": return "Datos de programas";
                case "pagefile.sys": return "Memoria virtual";
                case "swapfile.sys": return "Memoria virtual (apps)";
                case "hiberfil.sys": return "Hibernación";
                case "system volume information": return "Restauración";
            }
            return n.Name;
        }
        static string LastPart(string p) { int i = p.LastIndexOf('\\'); return i < 0 || i == p.Length - 1 ? p : p.Substring(i + 1); }
    }

    public static class Fmt
    {
        static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-AR");
        static readonly string[] Units = { "KB", "MB", "GB", "TB" };

        // Cuenta de a 1024, igual que el Explorador.
        public static string Size(long bytes)
        {
            if (bytes < 0) return "-" + Size(-bytes);
            if (bytes < 1024) return bytes.ToString(Es) + " bytes";
            double v = bytes;
            int u = -1;
            do { v /= 1024; u++; } while (v >= 999.5 && u < 3);
            return v.ToString(u == 0 || v >= 99.95 ? "0" : "0.#", Es) + " " + Units[u];
        }
        public static string Ago(int written, DateTime now)
        {
            double days = (now - Node.ToDate(written)).TotalDays;
            if (written == 0) return "";
            if (days < 1) return "hoy";
            if (days < 31) return "hace " + Count((long)days, "día", "días");
            if (days < 365) return "hace " + Count((long)(days / 30.44), "mes", "meses");
            return "hace " + Count((long)(days / 365.25) < 1 ? 1 : (long)(days / 365.25), "año", "años");
        }
        public static string Num(long n) { return n.ToString("N0", Es); }
        public static string Count(long n, string one, string many) { return Num(n) + " " + (n == 1 ? one : many); }
        public static string Percent(double p)
        {
            if (p > 0 && p < 0.01) return "menos del 1%";
            return (p * 100).ToString("0", Es) + "%";
        }
    }
}
