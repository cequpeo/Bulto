using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Bulto
{
    public enum Mode { Map, Heavy, Copies, Leftovers }

    // Las listas para liberar espacio, la vista previa y vaciar la Papelera.
    public partial class Ui
    {
        static readonly string[] TabNames = { "Tab0", "Tab1", "Tab2", "Tab3" };
        readonly Dictionary<Node, Button> checks = new Dictionary<Node, Button>();
        readonly Preview preview = new Preview();
        CopyFinder finder;
        List<Copies> copies;        // null hasta que se busca
        const int ShownGroups = 60;
        Action listAction;
        Node tipNode;
        bool tipLeft;               // la tarjeta va a la izquierda de la lista, para no taparla
        Point tipAt;
        public Func<string[], bool> EmptyBin = Bin.Empty;
        public string TempDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp");
        public string CrashDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps");
        public string DownloadsDir = Find.Downloads();

        public Mode Mode { get; private set; }
        public List<Copies> Copies { get { return copies; } }
        public bool Comparing { get { return finder != null; } }

        void WireLists()
        {
            for (int i = 0; i < TabNames.Length; i++)
            {
                var m = (Mode)i;
                Get<RadioButton>(TabNames[i]).Checked += delegate { if (Mode != m) ShowMode(m); };      // Checked y no Click: un lector de pantalla elige sin hacer click
            }
            Btn("ListBtn").Click += delegate { if (listAction != null) listAction(); };
            Btn("BinBtn").Click += delegate { AskEmptyBin(); };
            Get<ScrollViewer>("ListScroll").ScrollChanged += delegate { HideTip(); AskPhotos(); };
            Get<ScrollViewer>("DialogScroll").ScrollChanged += delegate { AskPhotos(); };
            Get<ScrollViewer>("SideScroll").ScrollChanged += delegate(object o, ScrollChangedEventArgs e)
            {
                HideTip();
                if (e.ViewportHeight > 0 && e.VerticalOffset + e.ViewportHeight > e.ExtentHeight - 300) MoreSide();
                AskPhotos();
            };
        }

        void ForgetLists()
        {
            if (finder != null) finder.Cancel();
            finder = null;
            copies = null;
            checks.Clear();
            spots.Clear();
            Get<StackPanel>("ListRows").Children.Clear();
            Get<StackPanel>("SideRows").Children.Clear();
            sideOf = null;
        }

        public void ShowMode(Mode m)
        {
            Mode = m;
            bool map = m == Mode.Map;
            Get<RadioButton>(TabNames[(int)m]).IsChecked = true;
            Show(Get<Grid>("MapHost"), map);
            Show(Get<DockPanel>("ListPage"), !map);
            Show(Get<WrapPanel>("Legend"), map);
            HideTip();
            checks.Clear();
            spots.Clear();
            Get<StackPanel>("ListRows").Children.Clear();
            Get<ScrollViewer>("ListScroll").ScrollToTop();
            if (map) { RefreshLevel(); View.Redraw(); return; }
            Show(Btn("RestBtn"), false);
            Get<StackPanel>("Crumbs").Children.Clear();
            if (m == Mode.Heavy) ShowHeavy();
            else if (m == Mode.Copies) ShowCopies();
            else ShowLeftovers();
        }

        void Head(string title, long size, string text, string button, Action go)
        {
            Get<StackPanel>("Crumbs").Children.Clear();
            Get<StackPanel>("Crumbs").Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
            Txt("LevelSize").Text = size > 0 ? Fmt.Size(size) : "";
            Txt("ListText").Text = text;
            Btn("ListBtn").Content = button;
            Btn("ListBtn").Style = Res(finder != null ? "Soft" : "Main");
            Show(Btn("ListBtn"), button != null);
            listAction = go;
        }

        void ShowHeavy()
        {
            List<Node> top = Find.Heaviest(Result.Root, guard);
            long sum = 0;
            foreach (Node n in top) sum += n.Size;
            Head("Más pesados", sum, top.Count == 0 ? "No hay archivos de más de 1 MB que se puedan borrar desde acá."
                : "Los " + top.Count + " archivos más grandes que se pueden borrar. Los que Bulto reconoce como de juegos o programas no aparecen: sacarles uno los rompe.", null, null);
            foreach (Node n in top) AddRow(n);
        }

        // ---------- repetidos ----------
        void ShowCopies()
        {
            if (finder != null) { CopyProgress(); return; }
            if (copies == null)
            {
                Head("Repetidos", 0, "Busca archivos de más de 1 MB con el contenido exactamente igual. Lee los que pesan lo mismo, así que puede tardar. No mira los juegos y programas que reconoce, porque repiten archivos a propósito.", "Buscar repetidos", FindCopies);
                return;
            }
            copies.RemoveAll(delegate(Copies c)
            {
                c.Files.RemoveAll(delegate(Node n) { return !Alive(n); });
                return c.Files.Count < 2;
            });
            long extra = 0;
            foreach (Copies c in copies) extra += c.Extra;
            if (copies.Count == 0) { Head("Repetidos", 0, "No encontré archivos repetidos de más de 1 MB.", "Buscar de nuevo", FindCopies); return; }
            Head("Repetidos", extra, "Las copias que sobran suman " + Fmt.Size(extra) + ". Bulto no te deja marcar una por una todas las copias: siempre queda al menos una." + (copies.Count > ShownGroups ? " Se ven los " + ShownGroups + " grupos más grandes." : ""),
                "Marcar las que sobran", MarkExtra);
            for (int i = 0; i < copies.Count && i < ShownGroups; i++)
            {
                Copies c = copies[i];
                AddTitle(c.Files.Count + " iguales de " + Fmt.Size(c.Files[0].Size), "Sobran " + Fmt.Size(c.Extra), null, null);
                foreach (Node n in c.Files) AddRow(n);
            }
        }

        public void FindCopies()
        {
            if (finder != null || Result == null) return;
            var f = new CopyFinder();
            finder = f;
            copies = null;
            DirNode root = Result.Root;
            List<Node> files = Find.CopyCandidates(root, guard);
            if (Mode == Mode.Copies) ShowMode(Mode.Copies);
            tick.Start();
            new Thread(delegate()
            {
                List<Copies> found = null;
                string error = null;
                try { found = f.Run(files); } catch (Exception e) { error = e.Message; }
                Win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (f != finder) return;            // se empezo otro analisis
                    finder = null;
                    if (scanner == null) tick.Stop();
                    ShowFound(found);
                    if (error != null) Say("No se pudo comparar", error);
                }));
            }) { IsBackground = true }.Start();
        }

        public void ShowFound(List<Copies> found) { copies = found; if (Mode == Mode.Copies) ShowMode(Mode.Copies); }

        void CopyProgress()
        {
            if (finder == null || Mode != Mode.Copies) return;
            long total = Interlocked.Read(ref finder.Total), done = Interlocked.Read(ref finder.Done);
            Head("Repetidos", 0, finder.Cancelled ? "Cancelando…" : finder.Reading ? "Comparando " + Fmt.Size(Math.Min(done, total)) + " de " + Fmt.Size(total) + ". Podés seguir usando Bulto mientras tanto." : "Descartando los que no son iguales…", "Cancelar", finder.Cancel);
        }

        // De cada grupo queda uno: mejor si no esta en Descargas, y si no el de ruta mas corta.
        static int KeepRank(Node n, string downloads)
        {
            string p = n.FullPath;
            return p.Length + (downloads != null && p.StartsWith(downloads + "\\", StringComparison.OrdinalIgnoreCase) ? 100000 : 0);
        }
        public void MarkExtra()
        {
            for (int i = 0; i < copies.Count && i < ShownGroups; i++)       // nunca algo que no esta a la vista
            {
                Copies c = copies[i];
                if (c.Files.Exists(delegate(Node n) { return MarkedBy(n) != null; })) continue;      // ya elegiste vos
                Node keep = c.Files[0];
                foreach (Node n in c.Files) if (KeepRank(n, DownloadsDir) < KeepRank(keep, DownloadsDir)) keep = n;
                foreach (Node n in c.Files) if (n != keep && WhyNot(n) == null) marked.Add(n);
            }
            MarksChanged();
        }

        Copies GroupOf(Node n) { return copies == null ? null : copies.Find(delegate(Copies c) { return c.Files.Contains(n); }); }
        bool IsLastCopy(Node n)
        {
            Copies c = GroupOf(n);
            return c != null && c.Files.FindAll(delegate(Node x) { return Alive(x) && x != n && MarkedBy(x) == null; }).Count == 0;
        }
        // Con que copia se queda, para comprobar que siga ahi justo antes de borrar esta
        Kept KeptFor(Node n)
        {
            Copies c = GroupOf(n);
            if (c == null) return null;
            Node other = c.Files.Find(delegate(Node x) { return Alive(x) && MarkedBy(x) == null; });
            return other == null ? null : new Kept { Path = other.FullPath, Id = other.Id, Written = c.Written[other], Mine = c.Written[n] };
        }
        bool HasAllCopies(Node top)
        {
            return copies != null && copies.Exists(delegate(Copies c)
            {
                return c.Files.Exists(delegate(Node n) { return Tree.IsInside(n, top); }) && c.Files.TrueForAll(delegate(Node n) { return !Alive(n) || MarkedBy(n) != null; });
            });
        }

        // ---------- temporales ----------
        void ShowLeftovers()
        {
            List<Section> list = Find.Leftovers(Result.Root, guard, TempDir, CrashDir, DownloadsDir, DateTime.UtcNow);
            long sum = 0;
            foreach (Section s in list) sum += s.Size;
            bool mine = Find.At(Result.Root, TempDir) != null || Find.At(Result.Root, DownloadsDir) != null;
            Head("Temporales y restos", sum, list.Count > 0 ? "Cosas que suelen sobrar. Nada se marca solo." : mine ? "No encontré restos para borrar." : "Los temporales y las Descargas no están en lo que analizaste. Probá con el disco donde está Windows.", null, null);
            foreach (Section s in list)
            {
                List<Node> items = s.Items;
                AddTitle(s.Title + " · " + Fmt.Size(s.Size), s.About, s.MarkAll ? "Marcar todos" : null, delegate
                {
                    foreach (Node n in items)
                    {
                        Node one = n;
                        if (MarkedBy(one) != null || WhyNot(one) != null) continue;
                        marked.RemoveAll(delegate(Node m) { return Tree.IsInside(m, one); });
                        marked.Add(one);
                    }
                    MarksChanged();
                });
                foreach (Node n in items) AddRow(n);
            }
        }

        // ---------- filas ----------
        void AddTitle(string title, string about, string button, Action go)
        {
            var d = new DockPanel { Margin = new Thickness(4, Get<StackPanel>("ListRows").Children.Count == 0 ? 0 : 16, 10, 4) };
            if (button != null)
            {
                var b = new Button { Style = Res("Soft"), Height = 30, FontSize = 12.5, Content = button, Margin = new Thickness(12, 0, 0, 0) };
                b.Click += delegate { go(); };
                AutomationProperties.SetName(b, button + ": " + title);
                DockPanel.SetDock(b, Dock.Right);
                d.Children.Add(b);
            }
            var s = new StackPanel();
            s.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14.5 });
            s.Children.Add(new TextBlock { Text = about, Style = Res("Sub"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
            d.Children.Add(s);
            Get<StackPanel>("ListRows").Children.Add(d);
        }

        void AddRow(Node n) { Get<StackPanel>("ListRows").Children.Add(MakeRow(n, false)); }

        // Al lado del mapa: todo lo que hay en la carpeta, de mayor a menor. Se arma de a tandas a medida que se baja.
        const int Batch = 60;
        DirNode sideOf;
        bool sideGroup;
        int sideCount;
        void FillSide()
        {
            if (Mode != Mode.Map) return;
            bool same = sideOf == Level.Dir && sideGroup == Level.IsGroup;       // despues de borrar, sigue donde estaba
            int want = same ? Math.Max(Batch, sideCount) : Batch;
            sideOf = Level.Dir;
            sideGroup = Level.IsGroup;
            sideCount = 0;
            checks.Clear();
            spots.Clear();
            Get<StackPanel>("SideRows").Children.Clear();
            if (!same) Get<ScrollViewer>("SideScroll").ScrollToTop();
            Txt("SideTitle").Text = Level.Items.Count == 0 ? "Vacía" : Level.Items.Count == 1 ? "1 cosa" : Fmt.Num(Level.Items.Count) + " cosas, de mayor a menor";
            while (sideCount < want && sideCount < Level.Items.Count) MoreSide();
            AskPhotosSoon();
        }
        void MoreSide()
        {
            if (Level == null || Mode != Mode.Map) return;
            for (int end = Math.Min(Level.Items.Count, sideCount + Batch); sideCount < end; sideCount++)
                Get<StackPanel>("SideRows").Children.Add(MakeRow(Level.Items[sideCount], true));
        }

        // ---------- fotos ----------
        class Spot { public Node Node; public Border Box; public string Scroll; }
        readonly Photos photos = new Photos();
        readonly List<Spot> spots = new List<Spot>(), dialogSpots = new List<Spot>();      // las que todavia no tienen su foto

        // Un cuadradito con el dibujo del tipo. Si el archivo tiene foto, la reemplaza cuando llega.
        Border PhotoBox(Node n, double side, string scroll, List<Spot> list)
        {
            var c = (Color)ColorConverter.ConvertFromString(Kinds.Colors[(int)n.Kind]);
            var back = new SolidColorBrush(Color.FromArgb(52, c.R, c.G, c.B));
            back.Freeze();
            var box = new Border { Width = side, Height = side, CornerRadius = new CornerRadius(8), Background = back, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            box.Child = new TextBlock { Text = n.IsDir ? "\uE8B7" : Kinds.Icons[(int)n.Kind], FontFamily = (FontFamily)Win.FindResource("Icons"), FontSize = side * 0.44, Foreground = MakeBrush(Kinds.Colors[(int)n.Kind]), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (!Kinds.HasPreview(n) && !Kinds.HasLogo(n)) return box;
            BitmapSource image;
            var s = new Spot { Node = n, Box = box, Scroll = scroll };
            if (photos.Known(n.FullPath, out image)) PutPhoto(s, image); else list.Add(s);
            return box;
        }
        static void PutPhoto(Spot s, BitmapSource image)
        {
            if (image == null) return;
            if (Kinds.HasLogo(s.Node)) { s.Box.Child = new Image { Source = image, Margin = new Thickness(6) }; return; }
            var b = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            b.Freeze();
            s.Box.Child = null;
            s.Box.Background = b;
        }

        void AskPhotosSoon() { Win.Dispatcher.BeginInvoke(new Action(AskPhotos), System.Windows.Threading.DispatcherPriority.Loaded); }
        void AskPhotos()
        {
            var want = new List<PhotoJob>();
            foreach (List<Spot> list in new[] { dialogSpots, spots })
                foreach (Spot s in list)
                {
                    var scroll = Get<ScrollViewer>(s.Scroll);
                    if (scroll.ActualHeight < 1 || !s.Box.IsDescendantOf(scroll)) continue;
                    double y = s.Box.TranslatePoint(new Point(), scroll).Y;
                    if (y < -60 || y > scroll.ActualHeight + 120) continue;
                    Spot one = s;
                    List<Spot> from = list;
                    want.Add(new PhotoJob { Path = s.Node.FullPath, Logo = Kinds.HasLogo(s.Node), Then = delegate(BitmapSource image)
                    {
                        Win.Dispatcher.BeginInvoke(new Action(delegate { if (from.Remove(one)) PutPhoto(one, image); }));
                    } });
                }
            photos.Want(want);
        }

        DockPanel MakeRow(Node n, bool side)
        {
            var check = new Button { Style = Res("Check") };
            AutomationProperties.SetName(check, "Marcar " + n.Name);
            check.Click += delegate { ToggleMark(n); };
            DockPanel.SetDock(check, Dock.Left);
            if (side) { check.Width = 36; if (MarkedBy(n) == null && WhyNot(n) != null) check.Visibility = Visibility.Hidden; }
            Border photo = PhotoBox(n, 42, side ? "SideScroll" : "ListScroll", spots);
            var line = new DockPanel();
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = side ? Kinds.Label(n) : n.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (side)
            {
                var d = n as DirNode;
                if (d != null)
                {
                    var go = new TextBlock { Text = "\uE76C", FontFamily = (FontFamily)Win.FindResource("Icons"), FontSize = 10, Foreground = Paint("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                    DockPanel.SetDock(go, Dock.Right);
                    line.Children.Add(go);
                }
                string more = d != null ? Fmt.Count(d.Files, "archivo", "archivos") : Fmt.Ago(n.Written, DateTime.UtcNow);
                var about = new TextBlock { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis };
                about.Inlines.Add(new System.Windows.Documents.Run(Fmt.Size(n.Size)));
                about.Inlines.Add(new System.Windows.Documents.Run(more == "" ? "" : "  ·  " + more) { Foreground = Paint("Muted") });
                text.Children.Add(about);
            }
            else
            {
            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            right.Children.Add(new TextBlock { Text = Fmt.Size(n.Size), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right });
            right.Children.Add(new TextBlock { Text = Fmt.Ago(n.IsDir ? Find.Newest(n) : n.Written, DateTime.UtcNow), Style = Res("Sub"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, ToolTip = "Última vez que se modificó" });
            DockPanel.SetDock(right, Dock.Right);
                line.Children.Add(right);
                text.Children.Add(new TextBlock { Text = n.Parent.FullPath, Style = Res("Sub"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            }
            line.Children.Add(photo);
            line.Children.Add(text);
            var open = new Button { Style = Res("Plain"), Height = 56, Padding = side ? new Thickness(7, 0, 10, 0) : new Thickness(8, 0, 14, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = line };
            AutomationProperties.SetName(open, n.Name);
            open.Click += delegate { if (side && n.IsDir) Enter((DirNode)n); else OpenMenu(n); };
            open.MouseRightButtonUp += delegate(object o, MouseButtonEventArgs e) { OpenMenu(n); e.Handled = true; };
            if (side)
            {
                open.MouseEnter += delegate { View.Highlight(n); SideTip(n, open); };
                open.MouseLeave += delegate { View.Highlight(null); HideTip(); };
            }
            else
            {
                open.MouseMove += delegate(object o, MouseEventArgs e) { RowTip(n, e.GetPosition(Get<Canvas>("TipLayer"))); };
                open.MouseLeave += delegate { HideTip(); };
            }

            var row = new DockPanel { Margin = new Thickness(0, 0, side ? 6 : 10, 0) };
            row.Children.Add(check);
            row.Children.Add(open);
            checks[n] = check;
            PaintCheck(n, check);
            return row;
        }
        void PaintCheck(Node n, Button b)
        {
            bool on = MarkedBy(n) != null;
            b.Tag = on ? "si" : null;
            b.Content = on ? "\uE73E" : "";
        }
        void RefreshChecks() { foreach (KeyValuePair<Node, Button> c in checks) PaintCheck(c.Key, c.Value); }

        // ---------- vista previa ----------
        void HideTip() { Show(Get<Border>("Tip"), false); tipNode = null; preview.Forget(); }

        // La tarjeta completa, pegada a la izquierda de la lista
        public void SideTip(Node n, FrameworkElement row)
        {
            if (Get<System.Windows.Controls.Primitives.Popup>("Menu").IsOpen) return;
            string note, hint;
            TipAbout(n, Level.Dir.Size > 0 ? Fmt.Percent((double)n.Size / Level.Dir.Size) + " de esta carpeta" : "", out note, out hint);
            EndTip(n, note, hint);
            tipLeft = true;
            var layer = Get<Canvas>("TipLayer");
            tipAt = new Point(Get<DockPanel>("Side").TranslatePoint(new Point(), layer).X + 4, row.TranslatePoint(new Point(), layer).Y - 20);
            Get<Border>("Tip").Tag = null;
            Show(Get<Border>("Tip"), true);
            PlaceTip();
        }

        public void RowTip(Node n, Point at)
        {
            tipLeft = false;
            if (Get<System.Windows.Controls.Primitives.Popup>("Menu").IsOpen || !Kinds.HasPreview(n)) { HideTip(); return; }
            if (tipNode != n)
            {
                // En la fila ya estan el nombre y el tamano: la tarjeta aparece solo si hay imagen
                Show(Get<Border>("Tip"), false);
                Txt("TipName").Text = n.Name;
                Txt("TipSize").Text = Fmt.Size(n.Size);
                Txt("TipPath").Text = "";
                Show(Txt("TipPath"), false);
                Show(Txt("TipNote"), false);
                Txt("TipHint").Text = "Click para ver opciones";
                AskPreview(n);
            }
            tipAt = at;
            if (Shown(Get<Border>("Tip"))) PlaceTip();
        }

        // Pide la miniatura. La tarjeta no la espera: si llega, se agrega.
        void AskPreview(Node n)
        {
            tipNode = n;
            Get<Image>("TipImage").Source = null;
            Show(Get<Image>("TipImage"), false);
            preview.Forget();
            if (n == null || !Kinds.HasPreview(n)) return;
            preview.Ask(n.FullPath, delegate(string path, BitmapSource image)
            {
                if (image == null) return;
                Win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (tipNode != n) return;
                    Get<Image>("TipImage").Source = image;
                    Show(Get<Image>("TipImage"), true);
                    Show(Get<Border>("Tip"), true);
                    PlaceTip();
                }));
            });
        }

        void PlaceTip()
        {
            var tip = Get<Border>("Tip");
            var layer = Get<Canvas>("TipLayer");
            tip.Measure(new Size(400, double.PositiveInfinity));
            double w = tip.DesiredSize.Width, h = tip.DesiredSize.Height;
            double x = tipAt.X + 18, y = tipAt.Y + 20;
            if (tipLeft || x + w > layer.ActualWidth - 8) x = tipAt.X - w - 12;
            if (y + h > layer.ActualHeight - 8) y = Math.Min(tipAt.Y - h - 12, layer.ActualHeight - 8 - h);
            Canvas.SetLeft(tip, Math.Max(8, x));
            Canvas.SetTop(tip, Math.Max(8, y));
        }

        // ---------- vaciar la Papelera ----------
        static string[] BinDrives()
        {
            var list = new List<string>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
                try { if (d.DriveType == DriveType.Fixed && d.IsReady) list.Add(d.Name); } catch (IOException) { }
            return list.ToArray();
        }
        // Contarla puede tardar si tiene mucho: va aparte
        void CountBin(Action<long, long> then)
        {
            Trash.RunSta(delegate
            {
                long bytes = 0, items = 0;
                foreach (string d in BinDrives()) { Bin b = BinOf(d); if (b != null) { bytes += b.Used; items += b.Items; } }
                Win.Dispatcher.BeginInvoke(new Action(delegate { then(bytes, items); }));
            }, delegate { });
        }
        void RefreshBinButton()
        {
            Show(Btn("BinBtn"), false);
            CountBin(delegate(long bytes, long items)
            {
                Txt("BinText").Text = "Vaciar la Papelera (" + Fmt.Size(bytes) + ")";
                Show(Btn("BinBtn"), items > 0);
            });
        }

        public void AskEmptyBin()
        {
            if (Busy) return;
            CountBin(delegate(long bytes, long items)
            {
                if (Busy) return;
                if (items == 0) { Say("La Papelera ya está vacía", ""); return; }
                OpenDialog("¿Vaciar la Papelera?", "Hay " + Fmt.Count(items, "cosa", "cosas") + " que pesan " + Fmt.Size(bytes) + ". Se borra todo lo que hay en la Papelera de esta PC, también lo que tiraste antes desde otro lado. No se puede deshacer.",
                    "Vaciar para siempre", EmptyNow, "Cancelar", CloseDialog);
                var look = new Button { Style = Res("Soft"), Content = "Ver qué hay", HorizontalAlignment = HorizontalAlignment.Left };
                look.Click += delegate { Open("explorer.exe", "shell:RecycleBinFolder"); };
                Get<StackPanel>("DialogList").Children.Add(look);
            });
        }

        void EmptyNow()
        {
            if (Busy) return;
            deleting = true;
            OpenDialog("Vaciando la Papelera…", null, null, null, null, null);
            string[] drives = BinDrives();
            long before = FreeNow(drives), after = 0, left = 0;
            bool ok = false;
            Trash.RunSta(delegate
            {
                ok = EmptyBin(drives);
                after = FreeNow(drives);
                foreach (string d in drives) { Bin b = BinOf(d); if (b != null) left += b.Items; }
            }, delegate(Exception e)
            {
                Win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    deleting = false;
                    if (Shown(Get<ScrollViewer>("HomePage"))) ShowHome(null);
                    if (Result != null && left == 0) ForgetBin();
                    if (e != null || !ok || left > 0) Say("La Papelera no se vació del todo", "Puede haber algo en uso. Quedan " + Fmt.Count(left, "cosa", "cosas") + ".");
                    else Say("Papelera vacía", "Espacio libre según Windows: antes " + Fmt.Size(before) + ", ahora " + Fmt.Size(after) + ".");
                }));
            });
        }
        static long FreeNow(string[] drives)
        {
            long sum = 0;
            foreach (string d in drives) try { sum += new DriveInfo(d).TotalFreeSpace; } catch (IOException) { }
            return sum;
        }
        // Saca del mapa lo que habia en la Papelera propia
        void ForgetBin()
        {
            if (Result.IsVolume) Result.Used = Disk.UsedBytes(Result.Root.Name);
            Result.Binned = 0;
            string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
            var bin = Find.At(Result.Root, Result.Root.Name.TrimEnd('\\') + @"\$Recycle.Bin\" + sid) as DirNode;
            if (bin != null && Result.IsVolume) foreach (Node n in bin.Children) if (n.Name.StartsWith("$")) Tree.Remove(n);
            if (Level != null) RebuildLevels();
        }
    }
}
