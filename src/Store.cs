using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Bulto
{
    // Configuracion en un texto simple. Si el archivo esta roto o no se puede escribir, la app sigue andando.
    public class Store
    {
        public const int MaxRecent = 3;
        readonly string file;
        public double Left = double.NaN, Top = double.NaN, Width = 1180, Height = 760;
        public bool Maximized;
        public readonly List<string> Recent = new List<string>();

        public Store(string path)
        {
            file = path;
            try
            {
                if (!File.Exists(file)) return;
                foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 1) continue;
                    string key = line.Substring(0, eq), value = line.Substring(eq + 1);
                    if (key == "izquierda") Left = Number(value, Left, -100000, 100000);
                    else if (key == "arriba") Top = Number(value, Top, -100000, 100000);
                    else if (key == "ancho") Width = Number(value, Width, 400, 20000);
                    else if (key == "alto") Height = Number(value, Height, 300, 20000);
                    else if (key == "maximizada") Maximized = value == "si";
                    else if (key == "reciente" && value.Length > 2 && Recent.Count < MaxRecent && !Recent.Contains(value)) Recent.Add(value);
                }
            }
            catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; }
        }

        static double Number(string s, double other, double min, double max)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= min && v <= max ? v : other;
        }

        public void Remember(string path)
        {
            Recent.RemoveAll(delegate(string r) { return r.Equals(path, StringComparison.OrdinalIgnoreCase); });
            Recent.Insert(0, path);
            if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
            Save();
        }

        public void Save()
        {
            var c = CultureInfo.InvariantCulture;
            var lines = new List<string>();
            if (!double.IsNaN(Left) && !double.IsNaN(Top)) { lines.Add("izquierda=" + Left.ToString("0", c)); lines.Add("arriba=" + Top.ToString("0", c)); }
            lines.Add("ancho=" + Width.ToString("0", c));
            lines.Add("alto=" + Height.ToString("0", c));
            lines.Add("maximizada=" + (Maximized ? "si" : "no"));
            foreach (string r in Recent) lines.Add("reciente=" + r);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string temp = file + ".nuevo";
                File.WriteAllLines(temp, lines, new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
            }
            catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; }
        }
    }
}
