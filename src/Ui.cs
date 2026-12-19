using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using IOPath = System.IO.Path;

namespace Bulto
{
    // La ventana. Con un mapa quieto en pantalla no hay ningun reloj corriendo.
    public partial class Ui
    {
        public readonly Window Win;
        public readonly MapView View = new MapView();
        readonly Store store;
        readonly Guard guard;
        readonly Trash trash;
        readonly List<Node> marked = new List<Node>();
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        public Func<string, Bin> BinOf = Bin.Of;
        Scanner scanner;
        CancelFlag checking;
        long scanTotal;
        Action onOk, onCancel;
        bool deleting;

        public ScanResult Result { get; private set; }
        public Level Level { get; private set; }
        public List<Node> Marked { get { return marked; } }
        public bool Busy { get { return scanner != null || checking != null || deleting; } }

        public Ui(Store s, Guard g)
        {
            store = s;
            guard = g;
            trash = new Trash(g);
            Win = (Window)LoadXaml("MainWindow.xaml");
            Win.Icon = BitmapFrame.Create(new MemoryStream(RenderIcon(64)));
            Get<Border>("MarkHost").Child = (UIElement)LoadXaml("Mark.xaml");
            Get<Grid>("MapHost").Children.Insert(0, View);
            View.IsMarked = delegate(Node n) { return MarkedBy(n) != null; };
            View.CanMark = delegate(Node n) { return MarkedBy(n) != null || WhyNot(n) == null; };
            Wire();
            WireLists();
            RestoreWindow();
            ShowHome(null);
        }

        // ---------- utilidades ----------
        static object LoadXaml(string name)
        {
            using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) return XamlReader.Load(st);
        }
        public T Get<T>(string name) where T : class { return (T)Win.FindName(name); }
        Button Btn(string name) { return Get<Button>(name); }
        TextBlock Txt(string name) { return Get<TextBlock>(name); }
        Style Res(string name) { return (Style)Win.FindResource(name); }
        Brush Paint(string name) { return (Brush)Win.FindResource(name); }
        static void Show(UIElement e, bool on) { e.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        static bool Shown(UIElement e) { return e.Visibility == Visibility.Visible; }
        static Brush MakeBrush(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }

        public static byte[] RenderIcon(int size)
        {
            var m = (FrameworkElement)LoadXaml("Mark.xaml");
            m.Width = m.Height = size;
            m.Measure(new Size(size, size));
            m.Arrange(new Rect(0, 0, size, size));
            m.UpdateLayout();
            var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(m);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var ms = new MemoryStream()) { enc.Save(ms); return ms.ToArray(); }
        }

        // ---------- armado ----------
        void Wire()
        {
            Btn("CloseBtn").Click += delegate { Win.Close(); };
            Btn("MinBtn").Click += delegate { Win.WindowState = WindowState.Minimized; };
            Btn("MaxBtn").Click += delegate { Win.WindowState = Win.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };
            Btn("PickBtn").Click += delegate { string p = FolderPicker.Ask(new WindowInteropHelper(Win).Handle); if (p != null) Start(p); };
            Btn("CancelBtn").Click += delegate { CancelScan(); };
            Btn("BackBtn").Click += delegate { Back(); };
            Btn("HomeBtn").Click += delegate { ShowHome(null); };
            Btn("AgainBtn").Click += delegate { if (Result != null) Start(Result.Root.Name); };
            Btn("ExplainBtn").Click += delegate { Explain(); };
            Btn("RestBtn").Click += delegate { EnterRest(); };
            Btn("ClearBtn").Click += delegate { marked.Clear(); MarksChanged(); };
            Btn("TrashBtn").Click += delegate { Review(); };
            Btn("DialogOk").Click += delegate { if (onOk != null) onOk(); };
            Btn("DialogCancel").Click += delegate { if (onCancel != null) onCancel(); };
            foreach (string n in new[] { "BackBtn", "AgainBtn", "CloseBtn", "MaxBtn", "MinBtn" }) AutomationProperties.SetName(Btn(n), (string)Btn(n).ToolTip);

            View.Clicked += Click;
            View.MenuAsked += delegate(Tile t, Point p) { if (t.Node != null) OpenMenu(t.Node); };
            View.MarkClicked += delegate(Tile t) { ToggleMark(t.Node); };
            View.Hovered += Tip;
            View.SizeChanged += delegate { RefreshRest(); };
            tick.Tick += delegate { ShowProgress(); };

            Win.PreviewKeyDown += delegate(object o, KeyEventArgs e)
            {
                Key k = e.Key == Key.System ? e.SystemKey : e.Key;
                if (k == Key.Escape || k == Key.Back || k == Key.BrowserBack || (k == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt)) { GoBackOrClose(); e.Handled = true; }
                else if (k == Key.F5 && Result != null && Shown(Get<Grid>("MapPage")) && !Shown(Get<Grid>("Dialog"))) { Start(Result.Root.Name); e.Handled = true; }
            };
            Win.PreviewMouseDown += delegate(object o, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.XButton1) { GoBackOrClose(); e.Handled = true; } };
            Win.StateChanged += delegate { FitMaximized(); };
            Win.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e)
            {
                SaveWindow();
                if (scanner != null) scanner.Cancel();
                if (checking != null) checking.Cancel();
            };
        }

        void GoBackOrClose()
        {
            if (Get<Popup>("Menu").IsOpen) Get<Popup>("Menu").IsOpen = false;
            else if (Shown(Get<Grid>("Dialog"))) { if (onCancel != null) onCancel(); }
            else if (scanner != null) CancelScan();
            else if (Shown(Get<Grid>("MapPage"))) Back();
        }

        // Maximizada sin borde, Windows la agranda unos pixeles de mas: se compensa con margen.
        void FitMaximized()
        {
            bool max = Win.WindowState == WindowState.Maximized;
            Thickness t = SystemParameters.WindowResizeBorderThickness;
            Get<Grid>("Root").Margin = max ? new Thickness(t.Left + 4, t.Top + 4, t.Right + 4, t.Bottom + 4) : new Thickness(0);
            Btn("MaxBtn").Content = max ? "\uE923" : "\uE922";
            Btn("MaxBtn").ToolTip = max ? "Achicar" : "Agrandar";
            AutomationProperties.SetName(Btn("MaxBtn"), (string)Btn("MaxBtn").ToolTip);
        }

        void RestoreWindow()
        {
            Win.Width = Math.Max(Win.MinWidth, Math.Min(store.Width, SystemParameters.VirtualScreenWidth));
            Win.Height = Math.Max(Win.MinHeight, Math.Min(store.Height, SystemParameters.VirtualScreenHeight));
            if (!double.IsNaN(store.Left) && !double.IsNaN(store.Top))
            {
                // Solo si la barra de arriba sigue cayendo en algun monitor
                var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                if (screen.Contains(new Rect(store.Left + 100, store.Top + 10, 200, 30)))
                {
                    Win.WindowStartupLocation = WindowStartupLocation.Manual;
                    Win.Left = store.Left;
                    Win.Top = store.Top;
                }
            }
            if (store.Maximized) Win.WindowState = WindowState.Maximized;
        }
        void SaveWindow()
        {
            Rect r = Win.RestoreBounds;
            if (!r.IsEmpty) { store.Left = r.Left; store.Top = r.Top; store.Width = r.Width; store.Height = r.Height; }
            store.Maximized = Win.WindowState == WindowState.Maximized;
            store.Save();
        }

        void Page(string name) { foreach (string p in new[] { "HomePage", "ScanPage", "MapPage" }) Show(Get<UIElement>(p), p == name); Show(Get<StackPanel>("Tabs"), name == "MapPage"); HideTip(); }

        // ---------- inicio ----------
        public void ShowHome(string error)
        {
            Txt("HomeError").Text = error ?? "";
            Show(Txt("HomeError"), error != null);
            var drives = Get<StackPanel>("Drives");
            drives.Children.Clear();
            foreach (DriveInfo d in DriveInfo.GetDrives())
                try
                {
                    if (d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable))
                        drives.Children.Add(DriveCard(d.Name, d.VolumeLabel, d.TotalSize, d.TotalFreeSpace));
                }
                catch (IOException) { }                     // lo desenchufaron justo
                catch (UnauthorizedAccessException) { }

            var recent = Get<StackPanel>("RecentList");
            recent.Children.Clear();
            foreach (string r in store.Recent)
            {
                string path = r;
                if (path.Length <= 3) continue;             // los discos ya estan arriba
                var b = new Button { Style = Res("MenuItem"), Content = new TextBlock { Text = path, TextTrimming = TextTrimming.CharacterEllipsis } };
                b.Click += delegate { Start(path); };
                recent.Children.Add(b);
            }
            Show(Get<StackPanel>("RecentBox"), recent.Children.Count > 0);
            RefreshBinButton();
            Page("HomePage");
        }

        Button DriveCard(string name, string label, long total, long free)
        {
            var top = new DockPanel { LastChildFill = false };
            top.Children.Add(new TextBlock { Text = "Disco " + name.Substring(0, 1), FontSize = 17, FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrEmpty(label)) top.Children.Add(new TextBlock { Text = label, Style = Res("Sub"), Margin = new Thickness(10, 0, 0, 1), VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis });
            var left = new TextBlock { Text = Fmt.Size(free) + " libres", VerticalAlignment = VerticalAlignment.Bottom };
            DockPanel.SetDock(left, Dock.Right);
            top.Children.Add(left);

            double used = total > 0 ? (double)(total - free) / total : 0;
            var bar = new Grid { Height = 8, Margin = new Thickness(0, 12, 0, 10) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, used), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - used), GridUnitType.Star) });
            var back = new Border { CornerRadius = new CornerRadius(4), Background = MakeBrush("#2A2652") };
            Grid.SetColumnSpan(back, 2);
            bar.Children.Add(back);
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = Paint("Accent"), MinWidth = 8 });

            var all = new StackPanel();
            all.Children.Add(top);
            all.Children.Add(bar);
            all.Children.Add(new TextBlock { Text = Fmt.Size(total - free) + " usados de " + Fmt.Size(total), Style = Res("Sub") });
            var b = new Button { Style = Res("Card"), Content = all };
            AutomationProperties.SetName(b, "Analizar el disco " + name.Substring(0, 1));
            b.Click += delegate { Start(name); };
            return b;
        }

        // ---------- analisis ----------
        public void Start(string path)
        {
            if (Busy) return;
            var s = new Scanner();
            scanner = s;
            string root = IOPath.GetPathRoot(path);
            bool volume = path.Length <= 3;
            scanTotal = volume ? Disk.UsedBytes(root) : 0;
            Txt("ScanTitle").Text = volume ? "Analizando el disco " + path.Substring(0, 1) : "Analizando " + path;
            Page("ScanPage");
            var bar = Get<Border>("ScanBar");
            bar.BeginAnimation(FrameworkElement.MarginProperty, null);
            bar.Margin = new Thickness(0);
            bar.Width = 0;
            if (scanTotal <= 0)         // en una carpeta no se sabe cuanto falta: la barra va y viene
            {
                bar.Width = 120;
                if (View.Animate) bar.BeginAnimation(FrameworkElement.MarginProperty, new ThicknessAnimation(new Thickness(-120, 0, 0, 0), new Thickness(560, 0, 0, 0), TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever });
            }
            ShowProgress();
            tick.Start();

            var t = new Thread(delegate()
            {
                ScanResult r = null;
                string error = null;
                try { r = s.Run(path); if (r != null) GC.Collect(); }       // suelta lo que se uso para contar
                catch (IOException e) { error = e.Message; }
                catch (OutOfMemoryException) { error = "No alcanzó la memoria para analizar todo. Probá con una carpeta más chica."; }
                catch (Exception e) { error = "No se pudo analizar. " + e.Message; }
                Win.Dispatcher.BeginInvoke(new Action(delegate { Finished(s, r, error); }));
            }) { IsBackground = true };
            t.Start();
        }

        void ShowProgress()
        {
            CopyProgress();
            if (scanner == null) return;
            long bytes = Interlocked.Read(ref scanner.Bytes);
            Txt("ScanBytes").Text = Fmt.Size(bytes);
            Txt("ScanFiles").Text = Fmt.Count(scanner.FileCount, "archivo", "archivos") + " en " + Fmt.Count(scanner.DirCount, "carpeta", "carpetas");
            Txt("ScanPath").Text = scanner.Current;
            if (scanTotal > 0) Get<Border>("ScanBar").Width = 560 * Math.Min(0.99, (double)bytes / scanTotal);
        }

        public void CancelScan() { if (scanner != null) scanner.Cancel(); }

        void Finished(Scanner s, ScanResult r, string error)
        {
            if (s != scanner) return;
            scanner = null;
            if (finder == null) tick.Stop();
            Get<Border>("ScanBar").BeginAnimation(FrameworkElement.MarginProperty, null);
            if (r == null)
            {
                if (error == null && Result != null) Page("MapPage"); else ShowHome(error);
                return;
            }
            store.Remember(r.Root.Name);
            ShowResult(r);
        }

        public void ShowResult(ScanResult r)
        {
            ForgetLists();
            photos.Clear();
            Result = r;
            marked.Clear();
            ShowMode0();
            Page("MapPage");
            Win.UpdateLayout();
            Go(LevelOf(r.Root, null), 0, null);
            MarksChanged();
        }

        void ShowMode0()
        {
            Level = null;
            Mode = Mode.Map;
            Get<RadioButton>("Tab0").IsChecked = true;
            Show(Get<Grid>("MapHost"), true);
            Show(Get<DockPanel>("ListPage"), false);
            Show(Get<WrapPanel>("Legend"), true);
        }

        // ---------- moverse ----------
        static Level LevelOf(DirNode d, Level up) { return new Level { Title = Kinds.Label(d), Dir = d, Items = d.Children, Up = up }; }

        void Go(Level l, int zoom, Func<Tile, bool> through)
        {
            Level = l;
            if (Mode != Mode.Map) ShowMode0();
            Level = l;
            View.Show(l, zoom, through);
            RefreshLevel();
        }

        void Click(Tile t, Point p)
        {
            if (t.IsRest) EnterRest();
            else if (t.Node.IsDir) Enter((DirNode)t.Node);
            else OpenMenu(t.Node);
        }
        public void Enter(DirNode d) { Go(LevelOf(d, Level), 1, delegate(Tile t) { return t.Node == d; }); }
        public void EnterRest()
        {
            Map m = View.Map;
            if (m.Rest.Count == 0) return;
            Go(new Level { Title = m.Paged ? "Los que siguen" : "Más chicos", Dir = Level.Dir, Items = m.Rest, IsGroup = true, Up = Level }, 1, delegate(Tile t) { return t.IsRest; });
        }
        public void Back()
        {
            if (Mode != Mode.Map) { ShowMode(Mode.Map); return; }
            if (Level == null || Level.Up == null) { ShowHome(null); return; }
            Level old = Level;
            Go(old.Up, -1, delegate(Tile t) { return old.IsGroup ? t.IsRest : t.Node == old.Dir; });
        }

        void RefreshLevel()
        {
            var crumbs = Get<StackPanel>("Crumbs");
            crumbs.Children.Clear();
            var path = new List<Level>();
            for (Level l = Level; l != null; l = l.Up) path.Insert(0, l);
            int skip = Math.Max(0, path.Count - 5);         // rutas muy largas: el principio y lo ultimo
            for (int i = 0; i < path.Count; i++)
            {
                if (i > 0 && i <= skip) { if (i == 1) crumbs.Children.Add(Crumb("…", path[skip], false)); continue; }
                crumbs.Children.Add(Crumb(path[i].Title, path[i], i == path.Count - 1));
            }
            long size = 0, count = 0;
            foreach (Node n in Level.Items) { size += n.Size; var d = n as DirNode; count += d == null ? 1 : d.Files; }
            Txt("LevelSize").Text = Fmt.Size(size);
            Txt("LevelSize").ToolTip = Fmt.Count(count, "archivo", "archivos");

            var legend = Get<WrapPanel>("Legend");
            legend.Children.Clear();
            var kinds = new long[Kinds.Count];
            foreach (Node n in Level.Items)
            {
                var d = n as DirNode;
                if (d == null) kinds[(int)n.Kind] += n.Size;
                else for (int i = 0; i < kinds.Length; i++) kinds[i] += d.KindBytes[i];
            }
            for (int i = 0; i < kinds.Length; i++)
            {
                if (kinds[i] <= 0 || kinds[i] < size / 200) continue;       // menos del 0,5% no se llega a ver
                var one = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 3, 16, 3) };
                one.Children.Add(new Rectangle { Width = 11, Height = 11, RadiusX = 3, RadiusY = 3, Fill = MakeBrush(Kinds.Colors[i]), VerticalAlignment = VerticalAlignment.Center });
                one.Children.Add(new TextBlock { Text = Kinds.Names[i], Margin = new Thickness(7, 0, 5, 0), FontSize = 12.5 });
                one.Children.Add(new TextBlock { Text = Fmt.Size(kinds[i]), Style = Res("Sub"), FontSize = 12.5 });
                legend.Children.Add(one);
            }

            Show(Get<StackPanel>("EmptyBox"), size == 0);
            string why = Level.Items.Count == 0 ? "La carpeta está vacía." : Level.Items.Count == 1 ? "Hay una cosa, pero no ocupa lugar en el disco." : "Hay " + Fmt.Num(Level.Items.Count) + " cosas, pero no ocupan lugar en el disco.";
            if (!Level.IsGroup && Level.Dir.Has(Mark.Denied)) why = "Windows no deja leer esta carpeta, así que no se sabe cuánto ocupa.";
            else if (Level.Dir.CloudBytes > 0 || Level.Dir.Has(Mark.Cloud)) why = "Lo de acá está solo en la nube.";
            Txt("EmptyText").Text = why;

            Txt("ExplainText").Text = Result.IsVolume && Result.Used >= 0
                ? "Encontró " + Fmt.Size(Result.Root.Size) + " de " + Fmt.Size(Result.Used) + " usados"
                : Result.Denied.Count > 0 ? "No se pudo leer todo" : "Cómo se contó";
            RefreshRest();
            FillSide();
        }

        Button Crumb(string text, Level to, bool last)
        {
            var b = new Button { Style = Res("Plain"), Padding = new Thickness(8, 0, 8, 0), Foreground = last ? Paint("Cream") : Paint("Muted") };
            b.Content = new TextBlock { Text = last ? text : text + "   ›", FontSize = 14.5, FontWeight = last ? FontWeights.SemiBold : FontWeights.Normal, MaxWidth = last ? 300 : 150, TextTrimming = TextTrimming.CharacterEllipsis };
            if (!last) b.Click += delegate
            {
                Level below = Level;
                while (below.Up != null && below.Up != to) below = below.Up;
                Go(to, -1, delegate(Tile t) { return below.IsGroup ? t.IsRest : t.Node == below.Dir; });
            };
            return b;
        }

        void RefreshRest()
        {
            if (Level == null || Mode != Mode.Map) return;
            Map m = View.Map;
            bool show = m.Total > 0 && m.Rest.Count > 0;
            Show(Btn("RestBtn"), show);
            if (show) Btn("RestBtn").Content = m.Paged ? "Se ven los " + m.Tiles.Count + " más grandes. Ver los que siguen (" + Fmt.Num(m.Rest.Count) + ", " + Fmt.Size(m.RestSize) + ")"
                : "Ver " + Fmt.Num(m.Rest.Count) + " más chicos (" + Fmt.Size(m.RestSize) + ")";
        }

        // ---------- tarjeta del mouse ----------
        void Tip(Tile t, Point p)
        {
            var tip = Get<Border>("Tip");
            if (t == null || Get<Popup>("Menu").IsOpen) { HideTip(); return; }
            if (tip.Tag != t || !Shown(tip))
            {
                tip.Tag = t;
                string part = View.Map.Total > 0 ? Fmt.Percent((double)t.Size / View.Map.Total) + " de lo que se ve" : "";
                string note = null, hint = null;
                if (t.IsRest)
                {
                    Txt("TipName").Text = Fmt.Count(t.Rest.Count, "cosa más chica", "cosas más chicas");
                    Txt("TipSize").Text = Fmt.Size(t.Size) + " entre todas · " + part;
                    Txt("TipPath").Text = "Juntas para que se lea bien.";
                    hint = "Click para verlas";
                }
                else
                {
                    TipAbout(t.Node, part, out note, out hint);
                }
                EndTip(t.Node, note, hint);
                Show(tip, true);
            }
            tipLeft = false;
            tipAt = View.TranslatePoint(p, Get<Canvas>("TipLayer"));
            PlaceTip();
        }
        void TipAbout(Node n, string part, out string note, out string hint)
        {
            var d = n as DirNode;
            note = null;
            Txt("TipName").Text = Kinds.Label(n);
            Txt("TipSize").Text = Fmt.Size(n.Size) + (part == "" ? "" : " · " + part) + (d == null ? " · " + Kinds.Names[(int)n.Kind] : " · " + Fmt.Count(d.Files, "archivo", "archivos"));
            Txt("TipPath").Text = n.FullPath;
            if (d != null && (d.Has(Mark.Denied) || d.DeniedInside > 0)) note = d.Has(Mark.Denied) ? "No se pudo leer entera: puede pesar más." : "Adentro hay carpetas que no se pudieron leer: puede pesar más.";
            else if (n.Has(Mark.Cloud) || (d != null && d.CloudBytes > 0)) note = "Parte está solo en la nube y acá no ocupa.";
            hint = d != null ? "Click para entrar · click derecho para más" : "Click para ver opciones";
        }
        void EndTip(Node n, string note, string hint)
        {
            Txt("TipNote").Text = note ?? "";
            Show(Txt("TipNote"), note != null);
            Txt("TipHint").Text = hint;
            Show(Txt("TipPath"), true);
            AskPreview(n);
        }

        // ---------- menu ----------
        public void OpenMenu(Node n)
        {
            var list = Get<StackPanel>("MenuList");
            list.Children.Clear();
            string path = n.FullPath;
            list.Children.Add(new TextBlock { Text = Kinds.Label(n), FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 8, 12, 0), MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis });
            list.Children.Add(new TextBlock { Text = Fmt.Size(n.Size), Style = Res("Sub"), Margin = new Thickness(12, 1, 12, 6) });
            var d = n as DirNode;
            if (d != null) AddMenu("\uE838", "Entrar", delegate { Enter(d); });
            if (Kinds.CanOpen(n)) AddMenu("\uE768", "Abrir", delegate { OpenFile(n); });
            if (Mode != Mode.Map) AddMenu("\uF0E2", "Ver en el mapa", delegate { ShowInMap(n); });
            AddMenu("\uE8A7", "Abrir ubicación", delegate { OpenLocation(path); });
            Blocked no = WhyNot(n);
            Node by = MarkedBy(n);
            if (by != null) AddMenu("\uE711", by == n ? "Desmarcar" : "Desmarcar " + Kinds.Label(by), delegate { ToggleMark(n); });
            else if (no == null) AddMenu("\uE74D", "Marcar para borrar", delegate { ToggleMark(n); });
            else
            {
                if (no.Uninstall) AddMenu("\uE74D", "Desinstalar desde Windows", delegate { Open("ms-settings:appsfeatures", null); });
                list.Children.Add(new TextBlock { Text = no.Why, Style = Res("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 270, Margin = new Thickness(12, 6, 12, 8), HorizontalAlignment = HorizontalAlignment.Left });
            }
            HideTip();
            if (Win.IsVisible) Get<Popup>("Menu").IsOpen = true;
        }
        void AddMenu(string icon, string text, Action go)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = icon, FontFamily = (FontFamily)Win.FindResource("Icons"), FontSize = 14, Foreground = Paint("Muted"), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = text, Margin = new Thickness(12, 0, 0, 0) });
            var b = new Button { Style = Res("MenuItem"), Content = row };
            b.Click += delegate { Get<Popup>("Menu").IsOpen = false; go(); };
            Get<StackPanel>("MenuList").Children.Add(b);
        }

        void OpenFile(Node n)
        {
            string path = n.FullPath;
            Disk.Found f = Disk.Look(path);
            if (f == null || path.Length >= 260 || (n.Id != 0 && f.Id != n.Id)) { Say("No se pudo abrir", "Ya no está ahí o cambió. Volvé a analizar para actualizar el mapa."); return; }
            Open(path, null);
        }
        // Abre en el mapa la carpeta donde esta
        public void ShowInMap(Node n)
        {
            var path = new List<DirNode>();
            for (DirNode d = n.Parent; d != null; d = d.Parent) path.Insert(0, d);
            Level l = null;
            foreach (DirNode d in path) l = LevelOf(d, l);
            Go(l, 0, null);
        }

        void OpenLocation(string path)
        {
            if (path.Length >= 260 || Disk.Look(path) == null) { Say("No se pudo abrir", path.Length >= 260 ? "La ruta es demasiado larga para el Explorador." : "Ya no está ahí. Volvé a analizar para actualizar el mapa."); return; }
            Open("explorer.exe", "/select,\"" + path + "\"");
        }
        void Open(string what, string args)
        {
            try { using (Process.Start(new ProcessStartInfo(what, args ?? "") { UseShellExecute = true })) { } }
            catch (Exception e) { Say("No se pudo abrir", e.Message); }
        }

        // ---------- marcar ----------
        // Lo marcado que incluye a n: el mismo, o una carpeta que lo contiene
        Node MarkedBy(Node n) { return marked.Find(delegate(Node m) { return Tree.IsInside(n, m); }); }
        Blocked WhyNot(Node n)
        {
            if (n.Parent == null) return new Blocked { Why = "Es lo que estás mirando." };
            if (n.Has(Mark.Denied)) return new Blocked { Why = "No se pudo leer, así que no se borra." };
            return guard.Check(n.FullPath, n.Has(Mark.System));
        }
        public void ToggleMark(Node n)
        {
            Node by = MarkedBy(n);
            if (by != null) marked.Remove(by);
            else
            {
                if (WhyNot(n) != null) return;
                if (IsLastCopy(n)) { Say("Dejá al menos una copia", "Las otras copias de este archivo ya están marcadas. Si querés borrar esta, desmarcá otra."); return; }
                marked.RemoveAll(delegate(Node m) { return Tree.IsInside(m, n); });      // ya van adentro de la carpeta
                marked.Add(n);
            }
            MarksChanged();
        }
        void MarksChanged()
        {
            long size = 0;
            foreach (Node n in marked) size += n.Size;
            Show(Get<Border>("MarkBar"), marked.Count > 0);
            Txt("MarkText").Text = Fmt.Count(marked.Count, "marcado", "marcados") + " · " + Fmt.Size(size);
            View.Redraw();
            RefreshChecks();
        }

        // ---------- ventanitas ----------
        void OpenDialog(string title, string text, string ok, Action okDo, string cancel, Action cancelDo)
        {
            Txt("DialogTitle").Text = title;
            Txt("DialogText").Text = text ?? "";
            Show(Txt("DialogText"), !string.IsNullOrEmpty(text));
            Btn("DialogOk").Content = ok;
            Show(Btn("DialogOk"), ok != null);
            Btn("DialogCancel").Content = cancel;
            Show(Btn("DialogCancel"), cancel != null);
            onOk = okDo;
            onCancel = cancelDo;
            Get<StackPanel>("DialogList").Children.Clear();
            dialogSpots.Clear();
            HideTip();
            Show(Get<Grid>("Dialog"), true);
            if (cancel != null) Btn("DialogCancel").Focus(); else if (ok != null) Btn("DialogOk").Focus();
        }
        void CloseDialog() { Show(Get<Grid>("Dialog"), false); onOk = onCancel = null; }
        void Say(string title, string text) { OpenDialog(title, text, "Entendido", CloseDialog, null, CloseDialog); }

        void Row(string left, string right, bool strong)
        {
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var r = new TextBlock { Text = right, FontWeight = FontWeights.SemiBold, FontSize = strong ? 16 : 13.5 };
            DockPanel.SetDock(r, Dock.Right);
            d.Children.Add(r);
            d.Children.Add(new TextBlock { Text = left, FontSize = strong ? 16 : 13.5 });
            Get<StackPanel>("DialogList").Children.Add(d);
        }
        void Note(string title, string text)
        {
            var s = new StackPanel { Margin = new Thickness(0, 10, 0, 4) };
            s.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            s.Children.Add(new TextBlock { Text = text, Style = Res("Sub"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            Get<StackPanel>("DialogList").Children.Add(s);
        }

        public void Explain()
        {
            ScanResult r = Result;
            OpenDialog(r.IsVolume && r.Used >= 0 ? "¿Por qué no da igual?" : "Cómo se contó", "Se cuenta lo que cada archivo ocupa de verdad en el disco.", "Entendido", CloseDialog, null, CloseDialog);
            if (r.IsVolume && r.Used >= 0)
            {
                long gap = r.Used - r.Root.Size;
                Row("Windows dice que hay usado", Fmt.Size(r.Used), false);
                Row("Bulto encontró", Fmt.Size(r.Root.Size), false);
                if (r.Binned > 0) { gap -= r.Binned; Row("Mandaste a la Papelera desde entonces", Fmt.Size(r.Binned), false); }
                Row(gap >= 0 ? "Sin explicar" : "Bulto contó de más", Fmt.Size(Math.Abs(gap)), true);
                if (gap < 0) Note("Puede pasar por poco", "Si algún archivo cambió durante el análisis, las dos cuentas no coinciden.");
                else Note("Qué suele haber ahí", "Lo que guardan las carpetas que no se pudieron leer y cosas internas de Windows que no son archivos comunes, como el índice del disco y los puntos de restauración. Bulto no puede medirlas por separado.");
            }
            if (r.Denied.Count > 0)
            {
                var names = new List<string>(r.Denied);
                names.Sort(StringComparer.OrdinalIgnoreCase);
                string more = names.Count > 60 ? "\ny " + Fmt.Num(names.Count - 60) + " más" : "";
                Note(Fmt.Count(names.Count, "carpeta no se pudo leer", "carpetas no se pudieron leer"), "Windows no deja entrar, así que no se sabe cuánto pesan. No están sumadas.\n" + string.Join("\n", names.GetRange(0, Math.Min(60, names.Count))) + more);
            }
            if (r.CloudFiles > 0) Note(Fmt.Count(r.CloudFiles, "archivo está en la nube", "archivos están en la nube"), "Pesan " + Fmt.Size(r.CloudBytes) + " en OneDrive o parecidos, pero no ocupan en esta PC. No se suman.");
            if (r.SharedFiles > 0) Note(Fmt.Count(r.SharedFiles, "archivo aparece repetido", "archivos aparecen repetidos"), "Windows los muestra en más de una carpeta, pero ocupan una sola vez. Contarlos de nuevo sumaría " + Fmt.Size(r.SharedBytes) + " que no existen.");
            if (r.SqueezedBytes > 0) Note("Hay archivos comprimidos por Windows", "Ocupan " + Fmt.Size(r.SqueezedBytes) + " menos de lo que dice su tamaño.");
            if (r.Links > 0) Note(Fmt.Count(r.Links, "acceso lleva a otra carpeta", "accesos llevan a otra carpeta"), "No se siguieron, para no contar lo mismo dos veces.");
            if (r.Denied.Count + r.CloudFiles + r.SharedFiles + r.Links == 0 && r.SqueezedBytes == 0 && !r.IsVolume) Note("Se leyó todo", "No hubo carpetas sin permiso ni archivos raros.");
        }

        // ---------- borrar ----------
        // Primero se vuelve a medir lo marcado; recien con esos numeros se pregunta.
        public void Review()
        {
            if (Busy || marked.Count == 0) return;
            var flag = new CancelFlag();
            checking = flag;
            var nodes = new List<Node>(marked);
            List<Kept> kept = nodes.ConvertAll(delegate(Node n) { return KeptFor(n); });
            OpenDialog("Revisando lo marcado…", "Se vuelve a medir antes de preguntarte.", null, null, "Cancelar", delegate { flag.Cancel(); });
            new Thread(delegate()
            {
                var list = new List<Doomed>();
                string error = null;
                try
                {
                    for (int i = 0; i < nodes.Count; i++)
                    {
                        Doomed d = flag.Cancelled ? null : trash.Check(nodes[i], flag, kept[i]);
                        if (d == null) break;
                        list.Add(d);
                    }
                    if (!flag.Cancelled) Trash.CheckRoom(list, BinOf);
                }
                catch (Exception e) { error = e.Message; }
                Win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    checking = null;
                    if (flag.Cancelled) CloseDialog();
                    else if (error != null) Say("No se pudo revisar", error + "\nNo se borró nada.");
                    else Confirm(list);
                }));
            }) { IsBackground = true }.Start();
        }

        public void Confirm(List<Doomed> list)
        {
            List<Doomed> good = list.FindAll(delegate(Doomed d) { return d.Problem == null; });
            long size = 0;
            bool shared = false;
            foreach (Doomed d in good)
            {
                size += d.Size;
                shared |= d.Shared;
                if (HasAllCopies(d.Node)) d.Caution = "Incluye todas las copias de algún archivo repetido: no va a quedar ninguna.";
            }
            if (good.Count == 0) OpenDialog("Esto no se puede borrar desde acá", "No se borró nada.", "Entendido", CloseDialog, null, CloseDialog);
            else OpenDialog("¿Mandar esto a la Papelera?",
                "Son " + Fmt.Size(size) + ". El espacio se libera recién cuando vacíes la Papelera. Hasta entonces lo podés recuperar desde ahí." + (shared ? " Puede liberar un poco menos: hay archivos que también figuran en otra carpeta." : ""),
                good.Count == 1 ? "Mandar a la Papelera" : "Mandar " + Fmt.Num(good.Count) + " a la Papelera", delegate { Send(good); }, "Cancelar", CloseDialog);
            foreach (Doomed d in list) if (d.Problem == null) DoomedRow(d);
            if (good.Count > 0 && good.Count < list.Count) Get<StackPanel>("DialogList").Children.Add(new TextBlock { Text = "Estos no se van a tocar", Style = Res("Sub"), Margin = new Thickness(0, 12, 0, 8) });
            foreach (Doomed d in list) if (d.Problem != null) DoomedRow(d);
        }

        void DoomedRow(Doomed d)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Opacity = d.Problem == null ? 1 : 0.75 };
            var size = new TextBlock { Text = Fmt.Size(d.Size), FontWeight = FontWeights.SemiBold, Margin = new Thickness(14, 0, 0, 0) };
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            Border photo = PhotoBox(d.Node, 40, "DialogScroll", dialogSpots);
            photo.VerticalAlignment = VerticalAlignment.Top;
            row.Children.Add(photo);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = Kinds.Label(d.Node) + (d.Node.IsDir ? "  (carpeta con todo lo de adentro)" : ""), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = d.Path, Style = Res("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
            string say = d.Problem ?? d.Caution;
            if (say != null) text.Children.Add(new TextBlock { Text = say, Foreground = d.Problem != null ? MakeBrush("#F26B50") : Paint("Accent"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(text);
            Get<StackPanel>("DialogList").Children.Add(row);
        }

        void Send(List<Doomed> list)
        {
            if (deleting) return;
            deleting = true;
            OpenDialog("Mandando a la Papelera…", null, null, null, null, null);
            Action<int> progress = delegate(int i) { if (list.Count > 1) Win.Dispatcher.BeginInvoke(new Action(delegate { if (deleting) Txt("DialogTitle").Text = "Mandando a la Papelera… " + i + " de " + list.Count; })); };
            Trash.RunSta(delegate { trash.Send(list, BinOf, progress); }, delegate(Exception error)
            {
                Win.Dispatcher.BeginInvoke(new Action(delegate { deleting = false; Sent(list, error); }));
            });
        }

        void Sent(List<Doomed> list, Exception error)
        {
            long size = 0;
            int done = 0;
            foreach (Doomed d in list)
                if (d.Done)
                {
                    done++;
                    size += d.Size;
                    marked.Remove(d.Node);
                    Tree.Remove(d.Node);
                }
            Result.Binned += size;
            Mode was = Mode;
            RebuildLevels();
            if (was != Mode.Map) ShowMode(was);
            string problem = error == null ? "" : " Hubo un problema: " + error.Message;
            if (done == 0) OpenDialog("No se borró nada", "Todo sigue donde estaba." + problem, "Entendido", CloseDialog, null, CloseDialog);
            else OpenDialog("Listo, " + Fmt.Size(size) + " en la Papelera", "El espacio se libera cuando la vacíes." + problem, "Vaciar la Papelera", delegate { CloseDialog(); AskEmptyBin(); }, "Dejarlo ahí", CloseDialog);
            foreach (Doomed d in list) if (!d.Done) { if (d.Problem == null) d.Problem = "No se llegó a borrar."; DoomedRow(d); }
        }

        // Despues de borrar: se rearma el camino sin lo que ya no esta.
        void RebuildLevels()
        {
            var dirs = new List<DirNode>();
            for (Level l = Level; l != null; l = l.Up) if (!l.IsGroup && Alive(l.Dir)) dirs.Insert(0, l.Dir);
            Level now = null;
            foreach (DirNode d in dirs) now = LevelOf(d, now);
            Go(now, 0, null);
            MarksChanged();
        }
        bool Alive(Node n)
        {
            for (; n.Parent != null; n = n.Parent) if (Array.IndexOf(n.Parent.Children, n) < 0) return false;
            return n == Result.Root;
        }
    }

    // El selector de carpetas comun de Windows
    static class FolderPicker
    {
        public static string Ask(IntPtr owner)
        {
            var d = (IFileOpenDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")));
            try
            {
                d.SetOptions(0x20 | 0x40);          // PICKFOLDERS | FORCEFILESYSTEM
                d.SetTitle("Elegí la carpeta que querés mirar");
                if (d.Show(owner) != 0) return null;
                IShellItem item;
                d.GetResult(out item);
                string path;
                item.GetDisplayName(0x80058000, out path);
                return path;
            }
            catch (COMException) { return null; }
            finally { Marshal.FinalReleaseComObject(d); }
        }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint n, IntPtr types);
            void SetFileTypeIndex(uint i);
            void GetFileTypeIndex(out uint i);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetResult(out IShellItem item);
        }
    }
}
