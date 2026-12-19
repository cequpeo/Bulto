using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bulto
{
    static partial class Tests
    {
        static void Age(string path, int days) { File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-days)); }
        static string Names(List<Node> l) { return string.Join(",", l.ConvertAll(delegate(Node n) { return n.Name; })); }

        static void Lists(string dir)
        {
            string t = Path.Combine(dir, "listas");
            Make(t + @"\a\grande.mkv", 9 * MB);
            Make(t + @"\a\b\medio.zip", 5 * MB);
            Make(t + @"\a\protegido\bloqueado.bin", 12 * MB);
            Make(t + @"\a\chico.txt", 2000);
            Make(t + @"\steamapps\common\Juego\datos.pak", 14 * MB);
            Make(t + @"\temp\viejo\x\1.tmp", MB);
            Make(t + @"\temp\vivo\1.tmp", MB);
            Make(t + @"\temp\vivo\nuevo.tmp", 1000);
            Make(t + @"\temp\suelto.tmp", 4096);
            Make(t + @"\errores\app.dmp", MB);
            Make(t + @"\errores\nota.txt", 4096);
            Make(t + @"\bajadas\instalador viejo.exe", 2 * MB);
            Make(t + @"\bajadas\instalador nuevo.msi", 2 * MB);
            Make(t + @"\bajadas\foto vieja.jpg", MB);
            Make(t + @"\bajadas\a medias.crdownload", MB);
            foreach (string f in new[] { @"temp\viejo\x\1.tmp", @"temp\vivo\1.tmp", @"temp\suelto.tmp", @"bajadas\a medias.crdownload" }) Age(t + "\\" + f, 8);
            Age(t + @"\bajadas\instalador viejo.exe", 40);
            Age(t + @"\bajadas\foto vieja.jpg", 400);
            Directory.SetLastWriteTimeUtc(t + @"\temp\viejo\x", DateTime.UtcNow.AddDays(-8));
            Directory.SetLastWriteTimeUtc(t + @"\temp\viejo", DateTime.UtcNow.AddDays(-8));

            ScanResult r = Scan(t);
            var g = new Guard();
            g.ProtectTree(t + @"\a\protegido", "prueba", false);
            Eq("grande.mkv,medio.zip", Names(Find.Heaviest(r.Root, g)).Substring(0, 20), "mas pesados, en orden y sin lo protegido");
            Ok(!Names(Find.Heaviest(r.Root, g)).Contains("bloqueado"), "lo protegido no aparece");
            Ok(FindNode(r.Root, @"steamapps\common\Juego\datos.pak") != null && !Names(Find.Heaviest(r.Root, g)).Contains("datos.pak"), "archivos sueltos de juegos no aparecen en pesados");

            List<Section> s = Find.Leftovers(r.Root, g, t + @"\temp", t + @"\errores", t + @"\bajadas", DateTime.UtcNow);
            Eq(4, s.Count, "cuatro secciones");
            Eq("viejo,suelto.tmp", Names(s[0].Items), "temporales: solo lo que nadie toco en una semana");
            Eq("app.dmp", Names(s[1].Items), "informes de errores");
            Eq("a medias.crdownload", Names(s[2].Items), "descargas sin terminar");
            Eq("instalador viejo.exe", Names(s[3].Items), "instaladores: solo los viejos");
            Ok(!s[3].MarkAll, "los instaladores se eligen de a uno");
            Eq(0, Find.Leftovers(r.Root, g, @"Q:\x", null, @"C:\otra", DateTime.UtcNow).Count, "fuera de lo analizado no hay nada");
            Ok(Find.At(r.Root, t.ToUpper() + @"\A\B") == FindNode(r.Root, @"a\b") && Find.At(r.Root, t) == r.Root, "encuentra por ruta");

            DateTime now = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
            Eq("hoy|hace 1 día|hace 2 meses|hace 1 año|hace 3 años", Fmt.Ago(Node.Minutes(now.AddHours(-3)), now) + "|" + Fmt.Ago(Node.Minutes(now.AddDays(-1.5)), now) + "|" + Fmt.Ago(Node.Minutes(now.AddDays(-70)), now)
                + "|" + Fmt.Ago(Node.Minutes(now.AddDays(-365)), now) + "|" + Fmt.Ago(Node.Minutes(now.AddDays(-1100)), now), "antiguedad");
            foreach (string n in new[] { "a.exe", "a.lnk", "a.bat", "a.js", "a.ps1", "a.scr", "a.jpg.exe", "a.url", "a.hta", "a.docm", "a", "a.reg", "a.svg", "a.html" }) Ok(!Kinds.CanOpen(new Node { Name = n, Size = 1 }), "no ofrece abrir " + n);
            foreach (string n in new[] { "a.JPG", "b.mp4", "c.pdf", "d.txt", "e.zip" }) Ok(Kinds.CanOpen(new Node { Name = n, Size = 1 }), "ofrece abrir " + n);

            // En la ventana
            Ui ui = NewUi(dir, new Guard());        // la carpeta de prueba puede estar en AppData, que normalmente se saltea
            ui.TempDir = t + @"\temp"; ui.CrashDir = t + @"\errores"; ui.DownloadsDir = t + @"\bajadas";
            ui.Start(t);
            Pump(delegate { return !ui.Busy; });
            Lay(ui, 1180, 760);
            ui.Get<RadioButton>("Tab1").IsChecked = true;
            Ok(ui.Mode == Mode.Heavy, "la lista cambia aunque no haya click");
            Ok(Visible(ui, "ListPage") && !Visible(ui, "MapHost") && ui.Get<StackPanel>("ListRows").Children.Count == 10, "lista de pesados: " + ui.Get<StackPanel>("ListRows").Children.Count);
            ((Button)((DockPanel)ui.Get<StackPanel>("ListRows").Children[1]).Children[0]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Ok(ui.Marked.Count == 1 && ui.Marked[0].Name == "grande.mkv", "marcar desde la lista");
            ui.ShowMode(Mode.Leftovers);
            var title = (DockPanel)ui.Get<StackPanel>("ListRows").Children[0];
            ((Button)title.Children[0]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Eq(3, ui.Marked.Count, "marcar todos los temporales");
            Hit(ui, "TrashBtn");
            Pump(delegate { return !ui.Busy; });
            Hit(ui, "DialogOk");
            Pump(delegate { return !ui.Busy; });
            Ok(!Directory.Exists(t + @"\temp\viejo") && !File.Exists(t + @"\a\grande.mkv") && File.Exists(t + @"\temp\vivo\1.tmp"), "borra lo marcado en las listas y nada mas");
            Ok(ui.Mode == Mode.Leftovers && ui.Get<StackPanel>("ListRows").Children.Count == 6, "la lista se actualiza sola: " + ui.Get<StackPanel>("ListRows").Children.Count);
            ui.ShowInMap(FindNode(ui.Result.Root, @"a\b\medio.zip"));
            Ok(ui.Mode == Mode.Map && ui.Level.Title == "b" && ui.Level.Up.Title == "a", "ver en el mapa");
            CleanBin(t);
        }

        static void Copy(string from, string to) { Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(from, to); }

        static void Repeated(string dir)
        {
            string t = Path.Combine(dir, "repetidos");
            Make(t + @"\fotos\viaje.mp4", 4 * MB);
            Copy(t + @"\fotos\viaje.mp4", t + @"\bajadas\viaje (1).mp4");
            Copy(t + @"\fotos\viaje.mp4", t + @"\otro lado mas largo\viaje copia.mp4");
            // Mismo tamano, mismo principio y final, distinto en el medio
            byte[] data = File.ReadAllBytes(t + @"\fotos\viaje.mp4");
            data[2 * MB] ^= 1;
            File.WriteAllBytes(t + @"\fotos\casi igual.mp4", data);
            Make(t + @"\uno.zip", 2 * MB);
            Copy(t + @"\uno.zip", t + @"\steamapps\uno.zip");              // en juegos no se mira
            Make(t + @"\dll\a.dll", 2 * MB + 5);
            Copy(t + @"\dll\a.dll", t + @"\dll2\a.dll");
            Make(t + @"\enlace.zip", 3 * MB);
            Cmd("cmd.exe", "/c mklink /H \"" + t + "\\enlace2.zip\" \"" + t + "\\enlace.zip\"");
            Make(t + @"\chico.txt", 5000);
            Copy(t + @"\chico.txt", t + @"\chico2.txt");
            Make(t + @"\en uso\a.zip", MB + 7);
            Copy(t + @"\en uso\a.zip", t + @"\en uso\b.zip");

            ScanResult r = Scan(t);
            Ok(Find.CopyCandidates(r.Root, new Guard()).Count > 0, "candidatos a repetidos");
            if (Guard.ForThisPc().InAppData(t)) Eq(0, Find.CopyCandidates(r.Root, Guard.ForThisPc()).Count, "los datos de programas no se miran");
            Ui ui = NewUi(dir, new Guard());        // la carpeta de prueba puede estar en AppData, que normalmente se saltea
            ui.DownloadsDir = t + @"\bajadas";
            ui.Start(t);
            Pump(delegate { return !ui.Busy; });
            Lay(ui, 1180, 760);
            ui.ShowMode(Mode.Copies);
            using (new FileStream(t + @"\en uso\a.zip", FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Hit(ui, "ListBtn");
                Pump(delegate { return !ui.Comparing; });
            }
            Ok(ui.Copies != null && ui.Copies.Count == 1 && ui.Copies[0].Files.Count == 3, "un solo grupo de tres iguales");
            Eq(8 * MB, ui.Copies[0].Extra, "lo que sobra");

            ui.MarkExtra();
            Ok(ui.Marked.Count == 2 && !ui.Marked.Exists(delegate(Node n) { return n.Name == "viaje.mp4"; }), "marca las que sobran y deja la que no esta en Descargas");
            ui.ToggleMark(FindNode(ui.Result.Root, @"fotos\viaje.mp4"));
            Ok(ui.Marked.Count == 2 && Visible(ui, "Dialog"), "no deja marcar la ultima copia");
            Hit(ui, "DialogOk");

            // Si la copia que iba a quedar cambia antes de borrar, no se borra ninguna
            Hit(ui, "TrashBtn");
            Pump(delegate { return !ui.Busy; });
            File.SetLastWriteTimeUtc(t + @"\fotos\viaje.mp4", DateTime.UtcNow.AddMinutes(5));
            Hit(ui, "DialogOk");
            Pump(delegate { return !ui.Busy; });
            Ok(File.Exists(t + @"\bajadas\viaje (1).mp4") && File.Exists(t + @"\otro lado mas largo\viaje copia.mp4"), "si cambio la que queda, no borra las otras");
            Hit(ui, "DialogOk");

            ui.FindCopies();
            Pump(delegate { return !ui.Comparing; });
            Eq(2, ui.Marked.Count, "lo marcado sigue marcado");
            Hit(ui, "TrashBtn");
            Pump(delegate { return !ui.Busy; });
            Hit(ui, "DialogOk");
            Pump(delegate { return !ui.Busy; });
            Ok(File.Exists(t + @"\fotos\viaje.mp4") && !File.Exists(t + @"\bajadas\viaje (1).mp4") && !File.Exists(t + @"\otro lado mas largo\viaje copia.mp4") && File.Exists(t + @"\fotos\casi igual.mp4"), "queda una copia y la casi igual no se toca");
            Ok(ui.Copies.Count == 1 && ui.Copies[0].Files[0].Name == "a.zip", "el grupo borrado sale de la lista, y el que estaba en uso ahora aparece");
            CleanBin(t);

            // Cancelar
            var f = new CopyFinder();
            f.Cancel();
            Ok(f.Run(Find.CopyCandidates(ui.Result.Root, new Guard())) == null, "cancelar la comparacion");
        }

        static void Portable(string dir)
        {
            string t = Path.Combine(dir, "portatiles");
            foreach (string c in new[] { "uno", "dos" })
            {
                string p = t + @"\" + c;
                Make(p + @"\Charla\app\charla.exe", 2 * MB);
                Make(p + @"\Charla\app\pieza.dll", MB);
                Make(p + @"\Charla\app\resources\todo.asar", 3 * MB);
                Make(p + @"\Charla\Perfil\datos.bin", 4 * MB);
                Make(p + @"\Motor\juego.exe", MB);
                Make(p + @"\Motor\Engine\x.txt", 10);
                Make(p + @"\Motor\Contenido\intro.mp4", 5 * MB);
                Make(p + @"\web\node_modules\x\motor.bin", 6 * MB);
                Make(p + @"\suelto\programa.exe", 7 * MB);
                Make(p + @"\suelto\nivel.pak", 8 * MB);
                Make(p + @"\suelto\Mi Setup.exe", 9 * MB);
            }
            Make(t + @"\bajadas\algo.exe", MB);
            Make(t + @"\bajadas\algo.dll", MB);
            Make(t + @"\bajadas\foto.zip", 10 * MB);
            ScanResult r = Scan(t);
            var g = new Guard();
            g.ProtectAlone(t + @"\bajadas", "prueba");
            Eq("foto.zip,Mi Setup.exe,Mi Setup.exe", Names(Find.Heaviest(r.Root, g)), "pesados: nada de programas portatiles, juegos ni proyectos");
            Eq("Mi Setup.exe,Mi Setup.exe", Names(Find.CopyCandidates(r.Root, g)), "repetidos: tampoco");
            if (Guard.ForThisPc().InAppData(t)) Eq(0, Find.Heaviest(r.Root, Guard.ForThisPc()).Count, "pesados: nada de AppData");
            Eq(0, Find.Heaviest(Scan(t + @"\uno\Charla").Root, new Guard()).Count, "tampoco si se elige mirar el programa mismo");

            // Con muchos grupos, el boton marca solo los que se ven
            string m = Path.Combine(dir, "muchos");
            for (int i = 0; i < 65; i++) { Make(m + @"\a\" + i + ".zip", 5000); Make(m + @"\b\" + i + ".zip", 5000); }
            Ui ui = NewUi(dir, new Guard());
            ui.Start(m);
            Pump(delegate { return !ui.Busy; });
            Lay(ui, 1180, 760);
            ui.ShowMode(Mode.Copies);
            var groups = new List<Copies>();
            for (int i = 0; i < 65; i++)
            {
                var c = new Copies();
                c.Files.Add(FindNode(ui.Result.Root, @"a\" + i + ".zip"));
                c.Files.Add(FindNode(ui.Result.Root, @"b\" + i + ".zip"));
                groups.Add(c);
            }
            ui.ShowFound(groups);
            ui.MarkExtra();
            Eq(60, ui.Marked.Count, "marca solo los grupos a la vista");
        }

        static void Previews(string dir)
        {
            string t = Path.Combine(dir, "previa");
            Directory.CreateDirectory(t);
            var v = new DrawingVisual();
            using (DrawingContext dc = v.RenderOpen()) dc.DrawRectangle(Brushes.Tomato, null, new Rect(0, 0, 800, 400));
            var bmp = new RenderTargetBitmap(800, 400, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(t + @"\foto.png")) enc.Save(f);
            File.WriteAllText(t + @"\rota.jpg", "esto no es una foto");

            BitmapSource s = Preview.Big(t + @"\foto.png");
            Ok(s != null && s.PixelWidth > s.PixelHeight && s.PixelWidth >= 200, "miniatura de una foto" + (s == null ? "" : " " + s.PixelWidth + "x" + s.PixelHeight));
            Ok(Preview.Big(t + @"\rota.jpg") == null && Preview.Big(t + @"\no existe.jpg") == null, "foto rota o borrada: sin miniatura y sin error");

            Ui ui = NewUi(dir);
            ui.Start(t);
            Pump(delegate { return !ui.Busy; });
            Lay(ui, 1180, 760);
            ui.View.PointTo(Middle(TileOf(ui, "foto.png")));
            Pump(delegate { return Visible(ui, "TipImage"); });
            Ok(Visible(ui, "Tip"), "la tarjeta muestra la foto");
            ui.View.PointTo(new Point(-5, -5));
            Ok(!Visible(ui, "Tip"), "al salir se va la tarjeta");
        }

        // ---------- la lista al lado del mapa y las fotos ----------
        static DockPanel SideRow(Ui ui, string name)
        {
            foreach (DockPanel r in ui.Get<StackPanel>("SideRows").Children) if (System.Windows.Automation.AutomationProperties.GetName(r.Children[1]) == name) return r;
            return null;
        }
        static Border PhotoOf(DockPanel row) { foreach (UIElement e in ((DockPanel)((Button)row.Children[1]).Content).Children) if (e is Border) return (Border)e; return null; }
        static bool HasPhoto(Ui ui, string name) { return PhotoOf(SideRow(ui, name)).Background is ImageBrush; }
        static void Press(Button b) { b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }

        // Un paisaje inventado
        static void Picture(string file, int seed, int w, int h)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var rnd = new Random(seed);
            Func<double, Color> tone = delegate(double light) { double a = seed * 1.7; return Color.FromRgb((byte)(light * (150 + 90 * Math.Sin(a))), (byte)(light * (140 + 70 * Math.Sin(a + 2))), (byte)(light * (160 + 90 * Math.Sin(a + 4)))); };
            var v = new DrawingVisual();
            using (DrawingContext dc = v.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(tone(1), Color.FromRgb(255, 226, 190), 90), null, new Rect(0, 0, w, h));
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 244, 214)), null, new Point(w * (0.25 + rnd.NextDouble() * 0.5), h * 0.42), h * 0.11, h * 0.11);
                for (int i = 0; i < 3; i++)
                {
                    var g = new StreamGeometry();
                    using (StreamGeometryContext c = g.Open())
                    {
                        c.BeginFigure(new Point(0, h), true, true);
                        double top = h * (0.52 + i * 0.14), p = rnd.NextDouble() * 6;
                        for (int x = 0; x <= w; x += 8) c.LineTo(new Point(x, top + Math.Sin(x * 3.2 / w * (1 + i * 0.5) + p) * h * 0.09), true, true);
                        c.LineTo(new Point(w, h), true, true);
                    }
                    dc.DrawGeometry(new SolidColorBrush(tone(0.62 - i * 0.17)), null, g);
                }
            }
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(file)) enc.Save(f);
        }

        static void Side(string dir)
        {
            string t = Path.Combine(dir, "lado");
            for (int i = 0; i < 40; i++) Picture(t + @"\fotos\f" + i.ToString("00") + ".png", i, 320, 200);
            for (int i = 0; i < 150; i++) Make(t + @"\muchos\" + i + ".txt", 5000);
            Make(t + @"\video.zip", 3 * MB);
            File.WriteAllText(t + @"\fotos\rota.jpg", new string('x', 900000));     // la mas pesada: queda primera

            Ui ui = NewUi(dir, new Guard());
            ui.Start(t);
            Pump(delegate { return !ui.Busy; });
            Lay(ui, 1180, 760);
            Ok(ui.Get<StackPanel>("SideRows").Children.Count == 3 && ui.Get<TextBlock>("SideTitle").Text.StartsWith("3 cosas"), "al lado del mapa estan las mismas cosas");
            Ok(ui.Get<DockPanel>("Side").ActualWidth > 240 && ui.View.ActualWidth > 2 * ui.Get<DockPanel>("Side").ActualWidth, "el mapa sigue siendo lo mas grande");
            Press((Button)SideRow(ui, "video.zip").Children[0]);
            Ok(ui.Marked.Count == 1 && (string)((Button)SideRow(ui, "video.zip").Children[0]).Tag == "si", "marcar desde la lista del costado");
            ui.ToggleMark(ui.Marked[0]);
            Ok(((Button)SideRow(ui, "video.zip").Children[0]).Tag == null, "y se desmarca");
            ui.SideTip(FindNode(ui.Result.Root, "video.zip"), (Button)SideRow(ui, "video.zip").Children[1]);
            Ok(Visible(ui, "Tip") && ui.Get<TextBlock>("TipPath").Text == t + @"\video.zip", "la tarjeta de la lista dice donde esta");

            Press((Button)SideRow(ui, "fotos").Children[1]);
            Eq("fotos", ui.Level.Title, "click en la lista entra a la carpeta");
            Lay(ui, 1180, 760);
            var side = ui.Get<StackPanel>("SideRows").Children;
            string second = System.Windows.Automation.AutomationProperties.GetName(((DockPanel)side[1]).Children[1]);
            string last = System.Windows.Automation.AutomationProperties.GetName(((DockPanel)side[side.Count - 1]).Children[1]);
            string lower = System.Windows.Automation.AutomationProperties.GetName(((DockPanel)side[9]).Children[1]);
            Pump(delegate { return HasPhoto(ui, second) && HasPhoto(ui, lower); });      // se cargan en orden: la rota, primera, ya se intento
            Ok(!HasPhoto(ui, "rota.jpg") && PhotoOf(SideRow(ui, "rota.jpg")).Child is TextBlock, "una foto rota queda con el dibujo del tipo");
            Ok(!HasPhoto(ui, last), "las que no se ven no se piden");
            ui.Get<ScrollViewer>("SideScroll").ScrollToEnd();
            Lay(ui, 1180, 760);
            Pump(delegate { return HasPhoto(ui, last); });

            ui.ShowMode(Mode.Heavy);
            ui.ShowMode(Mode.Map);
            Ok(ui.Get<StackPanel>("SideRows").Children.Count == 41, "al volver de otra lista sigue estando");
            ui.Back();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ui.Enter((DirNode)FindNode(ui.Result.Root, "muchos"));
            Console.WriteLine("  entrar a una carpeta con 150 cosas: " + watch.ElapsedMilliseconds + " ms");
            Lay(ui, 1180, 760);
            int first = ui.Get<StackPanel>("SideRows").Children.Count;
            for (int i = 0; i < 6; i++) { ui.Get<ScrollViewer>("SideScroll").ScrollToEnd(); Lay(ui, 1180, 760); }
            Ok(first < 150 && ui.Get<StackPanel>("SideRows").Children.Count == 150, "una carpeta con muchos se arma de a tandas: " + first);

            BitmapSource logo = Preview.Logo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            var corner = new byte[4];
            if (logo != null) new FormatConvertedBitmap(logo, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(0, 0, 1, 1), corner, 4, 0);
            Ok(logo != null && corner[3] == 0, "un programa muestra su dibujo, con fondo transparente");
        }

        // Captura con fotos: paisajes dibujados aca y tamanos inventados
        static void PhotoShots(string dir, string shots)
        {
            string t = Path.Combine(dir, "Vacaciones");
            string[] names = { "Atardecer en la playa", "Cerro al amanecer", "El lago", "Camino al sur", "Ultima noche", "Valle", "Niebla", "Desde el avion", "La cabaña", "Bosque", "Rio", "Mirador" };
            for (int i = 0; i < names.Length; i++) Picture(t + "\\" + names[i] + ".png", i + 3, 480, i % 4 == 1 ? 640 : 320);
            for (int i = 0; i < 14; i++) Picture(t + @"\Celular\foto " + i + ".png", i + 40, 64, 48);
            foreach (string n in new[] { "Video del viaje.mp4", "Canciones.flac", "Pasajes.pdf", "Todas las fotos.zip" }) Make(t + "\\" + n, 4096);
            Ui ui = NewUi(dir, new Guard());
            ui.Start(t);
            Pump(delegate { return !ui.Busy; });
            DirNode root = ui.Result.Root;
            var rnd = new Random(5);
            foreach (Node n in root.Children)
            {
                var d = n as DirNode;
                if (d != null) { foreach (Node x in d.Children) x.Size = (long)((2 + rnd.NextDouble() * 9) * MB); d.Size = d.Files = 0; d.Length = 0; }
                else n.Size = n.Name.EndsWith("mp4") ? 780L * MB : n.Name.EndsWith("zip") ? 310L * MB : (long)((14 + rnd.NextDouble() * 120) * MB);
            }
            root.Size = root.Files = 0;
            new Maker().Finish(root);
            ui.ShowResult(ui.Result);
            Lay(ui, 1180, 760);
            Pump(delegate { return HasPhoto(ui, "Cerro al amanecer.png") && HasPhoto(ui, "El lago.png"); });
            Shot(ui, shots + @"\13-fotos.png", 1180, 760, 1);
            ui.ShowMode(Mode.Heavy);
            Lay(ui, 1180, 760);
            Pump(delegate { return true; });        // las fotos ya se conocen: aparecen enseguida
            Shot(ui, shots + @"\14-pesados-fotos.png", 1180, 760, 1);
        }

        // Nunca vacia la Papelera de verdad: adentro puede haber cosas del usuario.
        static void Emptying(string dir)
        {
            Ui ui = NewUi(dir);
            int calls = 0, items = 3;
            ui.EmptyBin = delegate(string[] drives) { calls++; items = 0; return drives.Length > 0; };
            ui.BinOf = delegate(string root) { return root == @"C:\" ? new Bin { Capacity = 100 * MB, Used = 5 * MB, Items = items } : null; };
            Hit(ui, "BinBtn");
            Pump(delegate { return Visible(ui, "Dialog"); });
            Ok(ui.Get<TextBlock>("DialogText").Text.StartsWith("Hay 3 cosas que pesan 5 MB") && ui.Get<TextBlock>("DialogText").Text.Contains("No se puede deshacer"), "pregunta antes de vaciar");
            Hit(ui, "DialogCancel");
            Ok(calls == 0 && !Visible(ui, "Dialog"), "cancelar no vacia");
            Hit(ui, "BinBtn");
            Pump(delegate { return Visible(ui, "Dialog"); });
            Hit(ui, "DialogOk");
            Pump(delegate { return !ui.Busy; });
            Ok(calls == 1 && ui.Get<TextBlock>("DialogTitle").Text == "Papelera vacía", "confirmar vacia una vez");
            Hit(ui, "DialogOk");
            Hit(ui, "BinBtn");
            Pump(delegate { return Visible(ui, "Dialog"); });
            Ok(calls == 1 && ui.Get<TextBlock>("DialogTitle").Text.Contains("ya está vacía"), "si esta vacia avisa");
            Ok(!Bin.Empty(new[] { null, "", "C:", @"\\x\y" }), "sin un disco concreto no vacia nada");
        }
    }
}