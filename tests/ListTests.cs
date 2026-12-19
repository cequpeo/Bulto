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
            Ui ui = NewUi(dir);
            ui.TempDir = t + @"\temp"; ui.CrashDir = t + @"\errores"; ui.DownloadsDir = t + @"\bajadas";
            ui.Start(t);
            Pump(delegate { return !ui.Busy; });
            Lay(ui, 1180, 760);
            ui.ShowMode(Mode.Heavy);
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

            BitmapSource s = Preview.Get(t + @"\foto.png");
            Ok(s != null && s.PixelWidth > s.PixelHeight && s.PixelWidth >= 200, "miniatura de una foto" + (s == null ? "" : " " + s.PixelWidth + "x" + s.PixelHeight));
            Ok(Preview.Get(t + @"\rota.jpg") == null && Preview.Get(t + @"\no existe.jpg") == null, "foto rota o borrada: sin miniatura y sin error");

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