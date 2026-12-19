using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Bulto
{
    static partial class Tests
    {
        static void Pump(Func<bool> until)
        {
            var w = Stopwatch.StartNew();
            while (!until() && w.ElapsedMilliseconds < 60000)
            {
                Application app = Application.Current;
                Dispatcher.CurrentDispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Background);
                Thread.Sleep(2);
            }
            Ok(until(), "termino a tiempo");
            Dispatcher.CurrentDispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Background);
        }

        // Acomoda la ventana sin mostrarla
        static FrameworkElement Lay(Ui ui, double w, double h)
        {
            var root = (FrameworkElement)ui.Win.Content;
            root.Measure(new Size(w, h));
            root.Arrange(new Rect(0, 0, w, h));
            root.UpdateLayout();
            return root;
        }
        static void Shot(Ui ui, string file, double w, double h, double scale)
        {
            FrameworkElement root = Lay(ui, w, h);
            var bmp = new RenderTargetBitmap((int)(w * scale), (int)(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(file)) enc.Save(f);
        }
        static bool Visible(Ui ui, string name) { return ui.Get<UIElement>(name).Visibility == Visibility.Visible; }
        static void Hit(Ui ui, string button) { ui.Get<Button>(button).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        static Point Middle(Tile t) { return new Point(t.Rect.X + t.Rect.Width / 2, t.Rect.Y + t.Rect.Height / 2); }
        static Tile TileOf(Ui ui, string name) { return ui.View.Map.Tiles.Find(delegate(Tile t) { return t.Node != null && t.Node.Name == name; }); }
        static Ui NewUi(string dir) { return NewUi(dir, Guard.ForThisPc()); }
        static Ui NewUi(string dir, Guard g)
        {
            var ui = new Ui(new Store(Path.Combine(dir, "ui.txt")), g);
            ui.View.Animate = false;
            return ui;
        }

        static void Window(string dir)
        {
            string t = Path.Combine(dir, "ventana");
            Make(t + @"\videos\a.mp4", 5 * MB);
            Make(t + @"\videos\b.mp4", 3 * MB);
            Make(t + @"\fotos\viaje\c.jpg", 4 * MB);
            Make(t + @"\suelto.zip", 2 * MB);
            for (int i = 0; i < 30; i++) Make(t + @"\chico " + i + ".txt", 4096);
            Ui ui = NewUi(dir);
            Lay(ui, 1180, 760);
            Ok(Visible(ui, "HomePage") && ui.Get<StackPanel>("Drives").Children.Count > 0, "arranca en el inicio con los discos");

            ui.Start(t);
            Ok(Visible(ui, "ScanPage") && ui.Busy, "muestra que esta analizando");
            Pump(delegate { return !ui.Busy; });
            Lay(ui, 1180, 760);
            Ok(Visible(ui, "MapPage"), "termina en el mapa");
            Eq(14 * MB + 30 * 4096, ui.Result.Root.Size, "total en la ventana");
            Eq(4, ui.View.Map.Tiles.Count, "cuadrados: 3 cosas y un grupo");
            Tile group = ui.View.Map.Tiles.Find(delegate(Tile x) { return x.IsRest; });
            Eq(30, group.Rest.Count, "lo chico va agrupado");
            double all = ui.View.ActualWidth * ui.View.ActualHeight;
            foreach (Tile x in ui.View.Map.Tiles) Ok(Math.Abs(x.Rect.Width * x.Rect.Height / all - (double)x.Size / ui.Result.Root.Size) < 1e-6, "proporcion en la ventana");

            ui.View.Press(Middle(TileOf(ui, "videos")));
            Eq("videos", ui.Level.Title, "click entra a la carpeta");
            Eq(2, ui.View.Map.Tiles.Count, "se ven los dos videos");
            Hit(ui, "BackBtn");
            Ok(ui.Level.Up == null, "volver sube");
            Hit(ui, "RestBtn");
            Ok(ui.Level.IsGroup && ui.Level.Items.Count == 30, "entra a lo chico");
            ui.Back();
            ui.Enter((DirNode)FindNode(ui.Result.Root, "fotos"));
            ui.Enter((DirNode)FindNode(ui.Result.Root, @"fotos\viaje"));
            Lay(ui, 1180, 760);
            ((Button)ui.Get<StackPanel>("Crumbs").Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Ok(ui.Level.Up == null && ui.View.Map.Tiles.Count == 4, "el camino de arriba vuelve de un salto");

            // El evento de mouse de verdad (sin ventana visible, la posicion es la esquina de arriba a la izquierda)
            Tile corner = ui.View.At(new Point(0, 0));
            ui.View.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseUpEvent });
            Ok(corner.Node.IsDir && ui.Level.Dir == corner.Node, "soltar el boton izquierdo entra a la carpeta");
            ui.Back();
            ui.OpenMenu(FindNode(ui.Result.Root, "suelto.zip"));
            Eq(5, ui.Get<StackPanel>("MenuList").Children.Count, "menu de un archivo: nombre, tamano, abrir, abrir ubicacion y marcar");

            // Tarjeta del mouse
            ui.View.PointTo(Middle(TileOf(ui, "videos")));
            Ok(Visible(ui, "Tip") && ui.Get<TextBlock>("TipPath").Text == t + @"\videos" && ui.Get<TextBlock>("TipSize").Text.StartsWith("8 MB"), "tarjeta con nombre, tamano y ruta");

            // Marcar con el circulito, y marcar la carpeta incluye lo de adentro
            ui.Enter((DirNode)FindNode(ui.Result.Root, "videos"));
            Rect spot = MapView.MarkSpot(TileOf(ui, "a.mp4"));
            ui.View.Press(new Point(spot.X + 17, spot.Y + 17));
            Ok(ui.Marked.Count == 1 && Visible(ui, "MarkBar"), "marcar desde el cuadrado");
            ui.Back();
            ui.ToggleMark(FindNode(ui.Result.Root, "videos"));
            Ok(ui.Marked.Count == 1 && ui.Marked[0].Name == "videos", "marcar la carpeta reemplaza lo de adentro");
            ui.ToggleMark(FindNode(ui.Result.Root, @"videos\a.mp4"));
            Eq(0, ui.Marked.Count, "desmarcar desde adentro");

            // Cancelar la confirmacion no borra
            ui.ToggleMark(FindNode(ui.Result.Root, "videos"));
            ui.ToggleMark(FindNode(ui.Result.Root, "suelto.zip"));
            Hit(ui, "TrashBtn");
            Pump(delegate { return !ui.Busy; });
            Ok(ui.Get<TextBlock>("DialogText").Text.StartsWith("Son 10 MB"), "la confirmacion dice cuanto: " + ui.Get<TextBlock>("DialogText").Text);
            Hit(ui, "DialogCancel");
            Ok(!Visible(ui, "Dialog") && Directory.Exists(t + @"\videos") && ui.Marked.Count == 2, "cancelar no borra nada");

            // Confirmar manda a la Papelera y actualiza el mapa
            ui.Enter((DirNode)FindNode(ui.Result.Root, "videos"));
            Hit(ui, "TrashBtn");
            Pump(delegate { return !ui.Busy; });
            Hit(ui, "DialogOk");
            Pump(delegate { return !ui.Busy; });
            Ok(!Directory.Exists(t + @"\videos") && !File.Exists(t + @"\suelto.zip"), "confirmar los saca: " + ui.Get<TextBlock>("DialogTitle").Text);
            Ok(InBin(t + @"\videos").Count == 1 && InBin(t + @"\suelto.zip").Count == 1, "los dos estan en la Papelera");
            Eq(4 * MB + 30 * 4096, ui.Result.Root.Size, "el mapa descuenta lo borrado");
            Ok(ui.Level.Up == null && ui.Marked.Count == 0, "sale de la carpeta que ya no esta");
            CleanBin(t);

            // Cancelar el analisis vuelve al mapa anterior
            ui.Start(@"C:\Windows\System32");
            ui.CancelScan();
            Pump(delegate { return !ui.Busy; });
            Ok(Visible(ui, "MapPage") && ui.Result.Root.Name == t, "cancelar vuelve a lo que estaba");
            ui.Start(Path.Combine(dir, "no existe"));
            Pump(delegate { return !ui.Busy; });
            Ok(Visible(ui, "HomePage") && Visible(ui, "HomeError"), "carpeta que no existe avisa en el inicio");
        }

        // ---------- capturas con datos inventados ----------
        class Maker
        {
            readonly Random rnd = new Random(11);
            public const double G = 1 << 30;
            public DirNode Dir(DirNode up, string name, params Node[] kids)
            {
                var d = new DirNode { Name = name, Parent = up, Children = kids };
                foreach (Node k in kids) k.Parent = d;
                return d;
            }
            public DirNode Fill(string name, double gb, string ext, int n, params string[] subs)
            {
                var kids = new List<Node>();
                var part = new double[n + subs.Length];
                double sum = 0;
                for (int i = 0; i < part.Length; i++) sum += part[i] = Math.Pow(rnd.NextDouble(), 2.2) + 0.02;
                for (int i = 0; i < part.Length; i++)
                {
                    double size = gb * part[i] / sum;
                    if (i < subs.Length) kids.Add(Fill(subs[i], size, ext, 9));
                    else kids.Add(new Node { Name = "archivo " + (i + 1) + "." + ext, Written = Node.Minutes(DateTime.UtcNow.AddDays(-rnd.Next(900))), Size = (long)(size * G), Length = (long)(size * G) });
                }
                return Dir(null, name, kids.ToArray());
            }
            public Node File(string name, double gb) { return new Node { Name = name, Written = Node.Minutes(DateTime.UtcNow.AddDays(-rnd.Next(900))), Size = (long)(gb * G), Length = (long)(gb * G) }; }
            public void Finish(DirNode d)
            {
                d.Zone = d.Parent == null ? Kind.None : Kinds.ZoneOf(d.Parent, d.Name);
                d.KindBytes = new long[Kinds.Count];
                foreach (Node n in d.Children)
                {
                    var sub = n as DirNode;
                    if (sub != null) { Finish(sub); d.Files += sub.Files; for (int i = 0; i < Kinds.Count; i++) d.KindBytes[i] += sub.KindBytes[i]; }
                    else { n.Kind = Kinds.OfFile(d, n.Name); d.KindBytes[(int)n.Kind] += n.Size; d.Files++; }
                    d.Size += n.Size;
                    d.Length += n.Length;
                }
                d.Kind = Tree.MainKind(d);
                Tree.Sort(d);
            }
        }
        static ScanResult Example()
        {
            var m = new Maker();
            var small = new List<Node>();
            for (int i = 0; i < 46; i++) small.Add(m.File("nota " + i + ".txt", 0.004 + i * 0.0004));
            var user = new List<Node> {
                m.Fill("Videos", 64, "mp4", 14, "Clips", "Viajes"), m.Fill("Descargas", 31, "zip", 12), m.Fill("Imágenes", 22, "jpg", 24, "Celular", "Capturas"),
                m.Fill("Música", 12, "flac", 18), m.Fill("Documentos", 5, "pdf", 12), m.Fill("AppData", 17, "bin", 10, "Local", "Roaming"), m.Fill("Escritorio", 3.2, "png", 9) };
            user.AddRange(small);
            DirNode root = m.Dir(null, @"D:\",
                m.Dir(null, "SteamLibrary", m.Dir(null, "steamapps", m.Dir(null, "common", m.Fill("Carreras 5", 98, "pak", 9), m.Fill("Reino Perdido", 61, "pak", 12), m.Fill("Bloques", 14, "dat", 20)))),
                m.Dir(null, "Users", m.Dir(null, "Yo", user.ToArray())),
                m.Fill("Windows", 27, "dll", 8, "System32", "WinSxS", "Installer"), m.Fill("Program Files", 24, "exe", 8, "Editor", "Oficina", "Navegador"), m.Fill("Program Files (x86)", 9, "exe", 8),
                m.File("pagefile.sys", 9), m.File("copia vieja.iso", 6.4), m.File("grabacion larga.mkv", 11), m.Fill("ProgramData", 4, "dat", 8));
            m.Finish(root);
            var r = new ScanResult { Root = root, IsVolume = true, Used = root.Size + (long)(6.3 * Maker.G), Links = 31, SharedFiles = 18204, SharedBytes = (long)(7.1 * Maker.G), CloudFiles = 412, CloudBytes = (long)(3.3 * Maker.G) };
            r.Denied.Add(@"D:\System Volume Information");
            r.Denied.Add(@"D:\Windows\Temp");
            return r;
        }

        static void Shots(string dir, string shots)
        {
            Directory.CreateDirectory(shots);
            Ui ui = NewUi(dir);
            Shot(ui, shots + @"\1-inicio.png", 1180, 760, 1);
            ui.ShowResult(Example());
            Shot(ui, shots + @"\2-mapa.png", 1180, 760, 1);
            Shot(ui, shots + @"\2-mapa-150.png", 1180, 760, 1.5);
            Shot(ui, shots + @"\3-chica.png", 820, 540, 1);
            Lay(ui, 1180, 760);
            ui.View.PointTo(Middle(TileOf(ui, "Users")));
            Shot(ui, shots + @"\4-mouse.png", 1180, 760, 1);
            ui.Enter((DirNode)FindNode(ui.Result.Root, "Users"));
            ui.Enter((DirNode)FindNode(ui.Result.Root, @"Users\Yo"));
            ui.ToggleMark(FindNode(ui.Result.Root, @"Users\Yo\Descargas"));
            Node video = ((DirNode)FindNode(ui.Result.Root, @"Users\Yo\Videos")).Children[1];
            ui.ToggleMark(video);
            Shot(ui, shots + @"\5-marcado.png", 1180, 760, 1);
            var list = new List<Doomed> {
                new Doomed { Node = FindNode(ui.Result.Root, @"Users\Yo\Descargas"), Path = @"D:\Users\Yo\Descargas", Size = (long)(31 * Maker.G) },
                new Doomed { Node = video, Path = video.FullPath, Size = video.Size, Caution = "Está en OneDrive: también se borra de la nube." },
                new Doomed { Node = FindNode(ui.Result.Root, "copia vieja.iso"), Path = @"D:\copia vieja.iso", Size = (long)(6.4 * Maker.G), Problem = "Es muy grande para la Papelera (entran 4 GB)." } };
            ui.Confirm(list);
            Shot(ui, shots + @"\6-confirmar.png", 1180, 760, 1);
            ui.Explain();
            Shot(ui, shots + @"\7-explicacion.png", 1180, 760, 1);
            File.WriteAllBytes(shots + @"\icono-128.png", Ui.RenderIcon(128));
            File.WriteAllBytes(shots + @"\icono-16.png", Ui.RenderIcon(16));

            ui = NewUi(dir);
            ui.ShowResult(Example());
            ui.Enter((DirNode)FindNode(ui.Result.Root, "Users"));
            ui.Enter((DirNode)FindNode(ui.Result.Root, @"Users\Yo"));
            ui.Enter((DirNode)FindNode(ui.Result.Root, @"Users\Yo\Imágenes"));
            Shot(ui, shots + @"\8-archivos.png", 1180, 760, 1);
            ui.ShowMode(Mode.Heavy);
            Shot(ui, shots + @"\9-pesados.png", 1180, 760, 1);
            var found = new List<Copies>();
            foreach (string n in new[] { @"Users\Yo\Videos", @"Users\Yo\Descargas" })
            {
                var c = new Copies();
                foreach (Node x in ((DirNode)FindNode(ui.Result.Root, n)).Children) if (!x.IsDir && c.Files.Count < 3) { x.Size = ((DirNode)x.Parent).Children[1].Size; c.Files.Add(x); c.Written[x] = 0; }
                found.Add(c);
            }
            ui.ShowMode(Mode.Copies);
            Shot(ui, shots + @"\10-repetidos-antes.png", 1180, 760, 1);
            ui.ShowFound(found);
            ui.MarkExtra();
            Shot(ui, shots + @"\11-repetidos.png", 1180, 760, 1);
            ui.TempDir = @"D:\Users\Yo\Descargas"; ui.DownloadsDir = @"D:\Program Files";
            ui.ShowMode(Mode.Leftovers);
            Shot(ui, shots + @"\12-restos.png", 820, 540, 1);
            Ok(new DirectoryInfo(shots).GetFiles("*.png").Length >= 10, "capturas hechas");
        }

        static void WriteIcon(string file)
        {
            int[] sizes = { 16, 20, 24, 32, 48, 64, 128, 256 };
            byte[][] png = Array.ConvertAll(sizes, delegate(int s) { return Ui.RenderIcon(s); });
            using (var w = new BinaryWriter(File.Create(file)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int at = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] & 255)); w.Write((byte)(sizes[i] & 255)); w.Write((short)0);
                    w.Write((short)1); w.Write((short)32); w.Write(png[i].Length); w.Write(at);
                    at += png[i].Length;
                }
                foreach (byte[] p in png) w.Write(p);
            }
        }
    }
}
