using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows;

namespace Bulto
{
    static partial class Tests
    {
        const int MB = 1 << 20;

        static void Make(string path, int bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var data = new byte[bytes];
            new Random(bytes).NextBytes(data);
            File.WriteAllBytes(path, data);
        }
        static int Cmd(string exe, string args)
        {
            using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
            {
                p.OutputDataReceived += delegate { };
                p.ErrorDataReceived += delegate { };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        static ScanResult Scan(string path) { return new Scanner().Run(path); }
        static Node FindNode(DirNode d, string path)
        {
            Node n = d;
            foreach (string part in path.Split('\\'))
                n = Array.Find(((DirNode)n).Children, delegate(Node x) { return x.Name == part; });
            return n;
        }

        static void Sizes(string dir)
        {
            string t = Path.Combine(dir, "tamanos");
            Make(t + @"\a\uno.mp4", 3 * MB);
            Make(t + @"\a\b\dos.jpg", 2 * MB);
            Make(t + @"\a\b\c\tres.exe", 1 * MB);
            Make(t + @"\suelto.zip", 4 * MB);
            Make(t + @"\steamapps\common\Juego\datos.bin", 5 * MB);
            Directory.CreateDirectory(t + @"\vacia");
            File.WriteAllBytes(t + @"\cero.txt", new byte[0]);
            for (int i = 0; i < 500; i++) Make(t + @"\muchos\nombre medio largo " + i + ".dat", 4096);

            ScanResult r = Scan(t);
            Eq(15 * MB + 500 * 4096, r.Root.Size, "total de la carpeta conocida");
            Eq(507 - 1, r.Root.Files, "cantidad de archivos");
            Eq(6 * MB, FindNode(r.Root, "a").Size, "subcarpeta a");
            Eq(3 * MB, FindNode(r.Root, @"a\b").Size, "subcarpeta a\\b");
            Eq(0, FindNode(r.Root, "vacia").Size, "carpeta vacia");
            Eq(500 * 4096, FindNode(r.Root, "muchos").Size, "500 archivos chicos");
            Ok(r.Denied.Count == 0 && r.Links == 0 && !r.IsVolume && r.Used == -1, "carpeta normal sin avisos");
            Ok(FindNode(r.Root, @"steamapps\common\Juego\datos.bin").Kind == Kind.Juegos, "lo de steamapps es de juegos");
            Ok(FindNode(r.Root, "steamapps").Kind == Kind.Juegos && r.Root.Kind == Kind.Juegos, "el color de la carpeta es el de lo que mas pesa");
            Ok(FindNode(r.Root, @"a\uno.mp4").Kind == Kind.Videos && FindNode(r.Root, @"a\b\dos.jpg").Kind == Kind.Fotos, "tipo por extension");
            Eq(t + @"\a\b\c\tres.exe", FindNode(r.Root, @"a\b\c\tres.exe").FullPath, "ruta completa");
            for (int i = 1; i < r.Root.Children.Length; i++) Ok(r.Root.Children[i - 1].Size >= r.Root.Children[i].Size, "ordenado de mayor a menor");

            // Contra lo que dice Windows archivo por archivo
            long windows = 0;
            foreach (string f in Directory.GetFiles(t, "*", SearchOption.AllDirectories)) windows += new FileInfo(f).Length;
            Eq(windows, r.Root.Length, "mismo total que sumando archivo por archivo");
            for (int w = 1; w <= 8; w *= 2) Eq(r.Root.Size, new Scanner(w).Run(t).Root.Size, "mismo total con " + w + " hilos");

            long before = r.Root.Size;
            Tree.Remove(FindNode(r.Root, @"a\b"));
            Eq(before - 3 * MB, r.Root.Size, "sacar del mapa descuenta arriba");
            Eq(3 * MB, FindNode(r.Root, "a").Size, "sacar del mapa descuenta en el medio");
            long kinds = 0;
            foreach (long k in r.Root.KindBytes) kinds += k;
            Eq(r.Root.Size, kinds, "la suma por tipos cierra");
        }

        static void Tricky(string dir)
        {
            string t = Path.Combine(dir, "raros");
            Make(t + @"\real\grande.bin", 6 * MB);
            Eq(0, Cmd("cmd.exe", "/c mklink /J \"" + t + "\\union\" \"" + t + "\\real\""), "crear junction");
            Eq(0, Cmd("cmd.exe", "/c mklink /J \"" + t + "\\real\\bucle\" \"" + t + "\""), "crear junction en bucle");
            Eq(0, Cmd("cmd.exe", "/c mklink /H \"" + t + "\\otro nombre.bin\" \"" + t + "\\real\\grande.bin\""), "crear hardlink");
            ScanResult r = Scan(t);
            Eq(6 * MB, r.Root.Size, "enlaces y hardlinks cuentan una sola vez");
            Eq(2, r.Links, "enlaces salteados");
            Eq(1, r.SharedFiles, "hardlink informado");
            Eq(6 * MB, r.SharedBytes, "bytes repetidos informados");
            Eq(t + @"\real", Scan(t + @"\union").Root.Name, "elegir un enlace mira la carpeta real");

            // Comprimidos: 8 MB de ceros
            string c = Path.Combine(dir, "comprimidos");
            Directory.CreateDirectory(c);
            foreach (string n in new[] { "ntfs.bin", "lzx.bin", "normal.bin" }) File.WriteAllBytes(Path.Combine(c, n), new byte[8 * MB]);
            Cmd("compact.exe", "/c \"" + c + "\\ntfs.bin\"");
            Cmd("compact.exe", "/c /exe:lzx \"" + c + "\\lzx.bin\"");
            r = Scan(c);
            Console.WriteLine("  comprimidos: ntfs {0}, lzx {1}, normal {2}", FindNode(r.Root, "ntfs.bin").Size, FindNode(r.Root, "lzx.bin").Size, FindNode(r.Root, "normal.bin").Size);
            foreach (string n in new[] { "ntfs.bin", "lzx.bin", "normal.bin" })
                Eq(Disk.RealSize(c, n), FindNode(r.Root, n).Size, n + " igual a lo que dice Windows que ocupa");
            Eq(8 * MB, FindNode(r.Root, "normal.bin").Size, "normal ocupa lo que pesa");
            Ok(FindNode(r.Root, "ntfs.bin").Size < MB && r.SqueezedBytes > 7 * MB, "comprimido ocupa menos");
            Eq(24 * MB, r.Root.Length, "tamano dicho de los comprimidos");

            // Sin permiso
            string d = Path.Combine(dir, "permisos");
            Make(d + @"\abierta\a.bin", MB);
            Make(d + @"\cerrada\b.bin", MB);
            string me = "*" + WindowsIdentity.GetCurrent().User.Value;
            Eq(0, Cmd("icacls.exe", "\"" + d + "\\cerrada\" /deny " + me + ":(RD)"), "cerrar carpeta de prueba");
            try
            {
                r = Scan(d);
                Eq(MB, r.Root.Size, "lo que no se lee no suma");
                Ok(r.Denied.Count == 1 && r.Denied[0] == d + @"\cerrada", "carpeta sin permiso informada");
                Ok(FindNode(r.Root, "cerrada").Has(Mark.Denied) && r.Root.DeniedInside == 1, "carpeta marcada como no leida");
            }
            finally { Cmd("icacls.exe", "\"" + d + "\\cerrada\" /remove:d " + me); }

            // Ruta de mas de 260 letras
            string deep = Path.Combine(dir, "hondo"), p = deep;
            for (int i = 0; i < 12; i++) p += @"\carpeta con un nombre bastante largo " + i;
            Directory.CreateDirectory(@"\\?\" + p);
            File.WriteAllBytes(@"\\?\" + p + @"\fin.bin", new byte[MB]);
            r = Scan(deep);
            Eq(MB, r.Root.Size, "ruta larga");
            Directory.Delete(@"\\?\" + deep, true);

            bool threw = false;
            try { Scan(Path.Combine(dir, "no existe")); } catch (IOException) { threw = true; }
            Ok(threw, "carpeta que no existe avisa");
        }

        static void Cancelling(string dir)
        {
            string t = Path.Combine(dir, "cancelar");
            for (int i = 0; i < 60; i++) for (int j = 0; j < 10; j++) Directory.CreateDirectory(t + @"\" + i + @"\" + j);
            var s = new Scanner();
            s.Cancel();
            Ok(s.Run(t) == null, "cancelar antes de empezar");
            s = new Scanner();
            ScanResult r = null;
            var go = new Thread(delegate() { r = s.Run(@"C:\Windows\System32"); });   // solo lectura; se corta enseguida
            go.Start();
            while (Volatile.Read(ref s.DirCount) == 0 && go.IsAlive) Thread.Yield();
            var w = Stopwatch.StartNew();
            s.Cancel();
            go.Join();
            Ok(r == null, "cancelar a mitad no da resultado");
            Ok(w.ElapsedMilliseconds < 1000, "cancela rapido: " + w.ElapsedMilliseconds + " ms");
        }

        static void Areas()
        {
            var rnd = new Random(5);
            foreach (int n in new[] { 1, 2, 3, 7, 40, 300 })
            {
                var items = new List<Node>();
                for (int i = 0; i < n; i++) items.Add(new Node { Name = "n" + i, Size = (long)(Math.Pow(rnd.NextDouble(), 4) * 1e9) + 1 });
                items.Sort(delegate(Node a, Node b) { return b.Size.CompareTo(a.Size); });
                var area = new Size(1100, 560);
                Map m = Treemap.Build(items, area);
                double sum = 0, scale = 1100 * 560 / (double)m.Total;
                long size = 0;
                bool right = true, inside = true, apart = true;
                foreach (Tile t in m.Tiles)
                {
                    double a = t.Rect.Width * t.Rect.Height;
                    sum += a;
                    size += t.Size;
                    if (Math.Abs(a - t.Size * scale) > 0.01) right = false;
                    if (t.Rect.X < -1e-6 || t.Rect.Y < -1e-6 || t.Rect.Right > 1100.0001 || t.Rect.Bottom > 560.0001) inside = false;
                    foreach (Tile u in m.Tiles)
                    {
                        if (u == t) continue;
                        Rect x = Rect.Intersect(t.Rect, u.Rect);
                        if (!x.IsEmpty && x.Width > 1e-6 && x.Height > 1e-6) apart = false;
                    }
                }
                Ok(right, "area proporcional al tamano con " + n);
                Ok(inside && apart, "cuadrados adentro y sin pisarse con " + n);
                Ok(Math.Abs(sum - 1100 * 560) < 0.5, "cubren todo el mapa con " + n);
                Eq(m.Total, size, "no falta nada en el mapa con " + n);
            }
            var same = new List<Node>();
            for (int i = 0; i < 5000; i++) same.Add(new Node { Name = "n" + i, Size = 1000 });
            Map p = Treemap.Build(same, new Size(1000, 500));
            Ok(p.Paged && p.Tiles.Count == Treemap.Page && p.Rest.Count == 5000 - Treemap.Page, "miles de cosas iguales van de a tandas");
            Ok(Treemap.Build(new List<Node>(), new Size(100, 100)).Tiles.Count == 0, "carpeta vacia");
            Ok(Treemap.Build(new List<Node> { new Node { Name = "x" } }, new Size(100, 100)).Tiles.Count == 0, "solo cosas que no ocupan");
        }

        static void Texts()
        {
            Eq("0 bytes", Fmt.Size(0), "0");
            Eq("1 KB", Fmt.Size(1024), "1 KB");
            Eq("1,5 MB", Fmt.Size(1572864), "1,5 MB");
            Eq("12,4 GB", Fmt.Size((long)(12.4 * (1 << 30))), "12,4 GB");
            Eq("1 GB", Fmt.Size((1L << 30) - 1), "casi 1 GB");
            Eq("931 GB", Fmt.Size(931L << 30), "931 GB");
            Eq("menos del 1%", Fmt.Percent(0.001), "porcentaje chico");
        }

        static void Config(string dir)
        {
            string f = Path.Combine(dir, @"cfg\config.txt");
            var s = new Store(f);
            s.Left = -500; s.Top = 20; s.Width = 900; s.Height = 620; s.Maximized = true;
            foreach (string p in new[] { @"C:\", @"E:\", @"D:\fotos ñ", @"c:\" , @"F:\" }) s.Remember(p);
            var t = new Store(f);
            Ok(t.Left == -500 && t.Top == 20 && t.Width == 900 && t.Height == 620 && t.Maximized, "ventana guardada");
            Eq(@"F:\|c:\|D:\fotos ñ", string.Join("|", t.Recent), "recientes guardados");
            File.WriteAllText(f, "ancho=xx\nalto=-5\n===\nreciente=\nizquierda=1e99");
            t = new Store(f);
            Ok(t.Width == 1180 && t.Height == 760 && double.IsNaN(t.Left) && t.Recent.Count == 0, "configuracion rota usa lo normal");
        }

        static void Protections(string dir)
        {
            Guard g = Guard.ForThisPc();
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            foreach (string p in new[] {
                @"C:\", @"E:\", win, win.ToLower(), win.ToUpper() + @"\SYSTEM32", win + @"\Temp\x.txt", win + @"\System32\drivers\a.sys", pf, pf + @"\Algo\x.exe", pf + " (x86)", pf + @" (x86)\Steam",
                @"C:\ProgramData", @"C:\ProgramData\Algo", @"C:\Users", @"C:\System Volume Information", @"C:\$Recycle.Bin", @"C:\$Recycle.Bin\S-1\$R1", @"C:\Recovery\x", @"C:\pagefile.sys", @"C:\hiberfil.sys",
                @"E:\System Volume Information\x", @"E:\$RECYCLE.BIN", @"E:\Windows\x", @"E:\Program Files\x", @"C:\Windows.old\x",
                user, user + @"\AppData", user + @"\AppData\Local", user + @"\AppData\Roaming", user + @"\Desktop", user + @"\Documents", user + @"\Downloads", user + @"\NTUSER.DAT", user + @"\ntuser.dat.LOG1",
                user + @"\AppData\Local\Programs\Algo", user + @"\AppData\Local\Packages\x", user + @"\AppData\Local\Microsoft\x", user + @"\AppData\Roaming\Microsoft\Windows\Start Menu", @"C:\Users\Default\x",
                @"\\servidor\cosa\x", @"E:\foto.", @"E:\raro \x", @"E:\" + new string('a', 260) })
                Ok(g.Check(p, false) != null, "protegido: " + p);
            foreach (string p in new[] { user + @"\Downloads\peli.mp4", user + @"\Desktop\vieja", user + @"\Documents\x.pdf", @"E:\cosas", @"E:\Windowsito", @"C:\WindowsFalso", user + @"\AppData\Local\Temp\x", dir + @"\x" })
            {
                Blocked b = g.Check(p, false);
                Ok(b == null, "se puede borrar: " + p + (b == null ? "" : " | " + b.Why));
            }
            Ok(g.Check(@"E:\cosas\x", true) != null, "lo marcado como del sistema no se borra");
            g = new Guard();
            g.ProtectAlone(@"E:\Descargas", "x");
            g.ProtectInstalled(@"E:\Juegos\Uno");
            g.ProtectInstalled("\"E:\\Descargas\"");
            g.ProtectInstalled(@"E:\");
            g.ProtectInstalled(@"E:\Juegos");
            g.ProtectInstalled("basura|<>");
            Ok(g.Check(@"E:\Juegos\Uno\x", false) != null && g.Check(@"E:\Juegos\Uno", false).Uninstall, "programa instalado protegido");
            Ok(g.Check(@"E:\Juegos", false) != null, "carpeta que contiene un programa protegida");
            Ok(g.Check(@"E:\Juegos\Dos", false) == null && g.Check(@"E:\Descargas\x", false) == null && g.Check(@"E:\otra", false) == null, "no bloquea de mas");
        }

        static void Room()
        {
            const long GB = 1L << 30;
            var b = new Bin { Capacity = 10 * GB, Used = 2 * GB };
            Ok(Trash.RoomProblem(b, GB, 8 * GB) == null, "entra justo");
            Ok(Trash.RoomProblem(b, 11 * GB, 11 * GB).StartsWith("Es muy grande"), "muy grande para la Papelera");
            Ok(Trash.RoomProblem(b, 5 * GB, 9 * GB).StartsWith("La Papelera no tiene lugar"), "desplazaria cosas viejas");
            Ok(Trash.RoomProblem(null, 1, 1) != null && Trash.RoomProblem(new Bin { Off = true, Capacity = GB }, 1, 1) != null, "sin Papelera o apagada");
            var list = new List<Doomed> { new Doomed { Path = @"C:\a", Length = 5 * GB }, new Doomed { Path = @"C:\b", Length = 20 * GB }, new Doomed { Path = @"E:\c", Length = 9 * GB } };
            Trash.CheckRoom(list, delegate(string root) { return root == @"C:\" ? b : new Bin { Capacity = 9 * GB }; });
            Ok(list[0].Problem == null && list[1].Problem != null && list[2].Problem == null, "cada disco con su Papelera");
            var sink = new Trash.Sink();
            Ok(sink.PreDeleteItem(0, null) < 0 && sink.WouldNuke, "si Windows va a borrar definitivo, se corta");
            Ok(new Trash.Sink().PreDeleteItem(0x80, null) == 0, "si va a la Papelera, sigue");
        }

        // Los $I de la Papelera guardan la ruta original. Solo se miran y se limpian los de la carpeta de prueba.
        static List<string> InBin(string prefix)
        {
            var found = new List<string>();
            string bin = Path.GetPathRoot(prefix) + @"$Recycle.Bin\" + WindowsIdentity.GetCurrent().User.Value;
            if (Directory.Exists(bin))
                foreach (string f in Directory.GetFiles(bin, "$I*"))
                    try { if (Encoding.Unicode.GetString(File.ReadAllBytes(f)).IndexOf(prefix, StringComparison.OrdinalIgnoreCase) >= 0) found.Add(f); }
                    catch (IOException) { }
            return found;
        }

        static void Recycling(string dir)
        {
            string t = Path.Combine(dir, "borrar");
            Make(t + @"\archivo.bin", 2 * MB);
            Make(t + @"\carpeta\x\uno.bin", MB);
            Make(t + @"\carpeta\dos.bin", MB);
            Make(t + @"\en uso\abierto.bin", MB);
            Make(t + @"\en uso\otro.bin", MB);
            Make(t + @"\cambia.bin", MB);
            Make(t + @"\queda.bin", MB);
            Make(t + @"\afuera\importante.bin", MB);
            Make(t + @"\con union\y.bin", MB);
            Cmd("cmd.exe", "/c mklink /J \"" + t + "\\con union\\union\" \"" + t + "\\afuera\"");

            ScanResult r = Scan(t);
            var guard = Guard.ForThisPc();
            var trash = new Trash(guard);
            var list = new List<Doomed>();
            foreach (string n in new[] { "archivo.bin", "carpeta", "en uso", "cambia.bin", "con union" }) list.Add(trash.Check(FindNode(r.Root, n), new CancelFlag()));
            foreach (Doomed d in list) Ok(d.Problem == null, "revisado " + d.Path + ": " + d.Problem);
            Eq(2 * MB, list[1].Size, "la revision mide la carpeta");
            Trash.CheckRoom(list, Bin.Of);

            File.Delete(t + @"\cambia.bin");
            Make(t + @"\relleno.bin", 10);
            Make(t + @"\cambia.bin", 3 * MB);        // otro archivo con el mismo nombre
            Exception error = null;
            using (new FileStream(t + @"\en uso\abierto.bin", FileMode.Open, FileAccess.Read, FileShare.None))
            using (var done = new ManualResetEvent(false))
            {
                Trash.RunSta(delegate { trash.Send(list, Bin.Of); }, delegate(Exception e) { error = e; done.Set(); });
                Ok(done.WaitOne(60000), "termino de mandar a la Papelera");
            }
            Ok(error == null, "sin errores: " + error);
            Ok(list[0].Done && !File.Exists(t + @"\archivo.bin"), "archivo a la Papelera: " + list[0].Problem);
            Ok(list[1].Done && !Directory.Exists(t + @"\carpeta"), "carpeta a la Papelera: " + list[1].Problem);
            Eq(1, InBin(t + @"\archivo.bin").Count, "el archivo esta en la Papelera");
            Eq(1, InBin(t + @"\carpeta").Count, "la carpeta esta en la Papelera");
            foreach (string i in InBin(t + @"\carpeta"))
            {
                string data = i.Replace("$I", "$R");
                Ok(new FileInfo(data + @"\x\uno.bin").Length == MB && new FileInfo(data + @"\dos.bin").Length == MB, "la carpeta esta entera en la Papelera");
            }
            Console.WriteLine("  en uso: " + list[2].Problem);
            Ok(!list[2].Done && File.Exists(t + @"\en uso\abierto.bin") && File.Exists(t + @"\en uso\otro.bin"), "carpeta en uso no se toca");
            Ok(!list[3].Done && new FileInfo(t + @"\cambia.bin").Length == 3 * MB, "si cambio desde el analisis no se borra: " + list[3].Problem);
            Ok(list[4].Done && File.Exists(t + @"\afuera\importante.bin"), "borrar una carpeta con un enlace no toca lo que apunta: " + list[4].Problem);
            Ok(File.Exists(t + @"\queda.bin"), "lo no marcado queda");

            // Sin lugar en la Papelera no se borra nada
            r = Scan(t);
            var big = trash.Check(FindNode(r.Root, "queda.bin"), new CancelFlag());
            trash.Send(new List<Doomed> { big }, delegate { return new Bin { Capacity = 1000 }; });
            Ok(!big.Done && File.Exists(t + @"\queda.bin"), "muy grande para la Papelera: no borra");

            // Una carpeta de prueba protegida no se puede borrar ni pidiendolo directo
            guard.ProtectTree(t + @"\afuera", "prueba", false);
            foreach (string n in new[] { @"afuera", @"afuera\importante.bin" })
            {
                var no = new Doomed { Node = FindNode(r.Root, n), Path = t + "\\" + n };
                trash.Send(new List<Doomed> { no }, Bin.Of);
                Ok(!no.Done && no.Problem == "prueba", "protegido no se borra: " + n);
            }
            Ok(File.Exists(t + @"\afuera\importante.bin"), "lo protegido sigue ahi");

            CleanBin(t);
        }

        // Se limpia de la Papelera solo lo que crearon estas pruebas
        static void CleanBin(string t)
        {
            foreach (string i in InBin(t + "\\"))
            {
                string data = i.Replace("$I", "$R");
                if (Directory.Exists(data))
                {
                    if (Directory.Exists(data + @"\union")) Directory.Delete(data + @"\union");
                    Directory.Delete(data, true);
                }
                else File.Delete(data);
                File.Delete(i);
            }
            Eq(0, InBin(t + "\\").Count, "Papelera limpia de pruebas");
        }
    }
}
