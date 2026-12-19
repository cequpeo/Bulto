using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Bulto
{
    // Dibuja los cuadrados. Cada capa es un solo dibujo: no hay un control por cuadrado.
    public class MapView : Grid
    {
        class Layer : FrameworkElement
        {
            public Action<DrawingContext> Paint;
            public Layer() { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext dc) { if (Paint != null) Paint(dc); }
        }

        const double Gap = 2, HeaderMin = 46;
        static readonly Color Back = Parse("#0B0B17"), Cream = Parse("#F3EFE4"), Ink = Parse("#0B0B17");
        static readonly Brush CreamBrush = Solid(Cream), InkBrush = Solid(Ink), SoftBrush = Solid(Mix(Cream, Back, 0.72)), InkSoft = Solid(Color.FromArgb(200, 11, 11, 23));
        static readonly Brush GroupFill = Solid(Parse("#1A182E")), GroupText = Solid(Parse("#B4B1C2"));
        static readonly Pen HoverPen = MakePen(Cream, 2), MarkPen = MakePen(Cream, 2.5), GroupPen = MakePen(Parse("#37335C"), 1);
        static readonly Typeface Bold = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        static readonly Typeface Regular = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        static readonly Typeface Icons = new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        static readonly Brush[] Solids = new Brush[Kinds.Count], Bodies = new Brush[Kinds.Count], Bits = new Brush[Kinds.Count];
        static readonly Pen[] Edges = new Pen[Kinds.Count];

        static MapView()
        {
            for (int i = 0; i < Kinds.Count; i++)
            {
                Color c = Parse(Kinds.Colors[i]);
                Solids[i] = Solid(c);
                Bodies[i] = Solid(Mix(c, Back, 0.24));
                Bits[i] = Solid(Mix(c, Back, 0.72));
                Edges[i] = MakePen(Mix(c, Back, 0.5), 1);
            }
        }

        Layer current = new Layer(), leaving;
        readonly Layer over = new Layer();
        Tile hover;
        bool hoverMark;
        public Level Level { get; private set; }
        public Map Map { get; private set; }
        public bool Animate = true;
        public Func<Node, bool> IsMarked = delegate { return false; }, CanMark = delegate { return true; };
        public event Action<Tile, Point> Hovered, Clicked, MenuAsked;
        public event Action<Tile> MarkClicked;

        public MapView()
        {
            Background = Brushes.Transparent;
            ClipToBounds = true;
            Map = new Map();
            current.Paint = Paint;
            over.Paint = PaintOver;
            Children.Add(current);
            Children.Add(over);
            SizeChanged += delegate { Rebuild(); };
        }

        // ---------- cambiar de pantalla ----------
        // zoom: 1 entra al cuadrado "through", -1 sale hacia el, 0 aparece sin moverse
        public void Show(Level level, int zoom, Func<Tile, bool> through)
        {
            Rect? from = null;
            if (zoom > 0) from = FindRect(through);
            Map oldMap = Map;
            Level = level;
            SetHover(null, false, new Point());
            Map = Treemap.Build(level.Items, RenderSize);
            if (zoom < 0) from = FindRect(through);

            if (leaving != null) { Children.Remove(leaving); leaving = null; }
            if (!Animate || !SystemParameters.ClientAreaAnimation || ActualWidth < 1) { Still(current); Redraw(); return; }

            leaving = current;
            leaving.Paint = delegate(DrawingContext dc) { PaintMap(dc, oldMap); };
            current = new Layer { Paint = Paint };
            Children.Insert(1, current);

            var full = new Rect(RenderSize);
            Rect r = from ?? new Rect(full.Width * 0.02, full.Height * 0.02, full.Width * 0.96, full.Height * 0.96);
            if (zoom >= 0) { Move(current, r, full, full, true); Move(leaving, full, Inverse(r, full), full, false); }
            else { Move(current, Inverse(r, full), full, full, true); Move(leaving, full, r, full, false); }
            over.InvalidateVisual();
        }

        Rect? FindRect(Func<Tile, bool> match)
        {
            if (match == null) return null;
            Tile t = Map.Tiles.Find(delegate(Tile x) { return match(x); });
            if (t == null || t.Rect.Width < 2 || t.Rect.Height < 2) return null;
            return t.Rect;
        }
        // Donde tendria que estar el mapa entero para que r llene la ventana
        static Rect Inverse(Rect r, Rect full)
        {
            double sx = full.Width / r.Width, sy = full.Height / r.Height;
            return new Rect(-r.X * sx, -r.Y * sy, full.Width * sx, full.Height * sy);
        }
        static void Still(Layer l) { l.RenderTransform = Transform.Identity; l.BeginAnimation(OpacityProperty, null); l.Opacity = 1; }
        void Move(Layer l, Rect from, Rect to, Rect full, bool appear)
        {
            var scale = new ScaleTransform();
            var shift = new TranslateTransform();
            l.RenderTransform = new TransformGroup { Children = { scale, shift } };
            var time = TimeSpan.FromMilliseconds(260);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Func<double, double, DoubleAnimation> go = delegate(double a, double b) { return new DoubleAnimation(a, b, time) { EasingFunction = ease }; };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, go(from.Width / full.Width, to.Width / full.Width));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, go(from.Height / full.Height, to.Height / full.Height));
            shift.BeginAnimation(TranslateTransform.XProperty, go(from.X, to.X));
            shift.BeginAnimation(TranslateTransform.YProperty, go(from.Y, to.Y));
            var fade = new DoubleAnimation(appear ? 0 : 1, appear ? 1 : 0, time);
            if (appear) fade.Completed += delegate
            {
                if (l != current) return;
                Still(l);                   // al terminar no queda ningun reloj corriendo
                if (leaving != null) { Children.Remove(leaving); leaving = null; }
            };
            l.BeginAnimation(OpacityProperty, fade);
        }

        public void Rebuild()
        {
            if (Level == null) return;
            Map = Treemap.Build(Level.Items, RenderSize);
            hover = null;
            Redraw();
        }
        public void Redraw() { current.InvalidateVisual(); over.InvalidateVisual(); }

        // ---------- mouse ----------
        public Tile At(Point p) { return Map.Tiles.Find(delegate(Tile t) { return t.Rect.Contains(p); }); }
        public static Rect MarkSpot(Tile t) { return new Rect(t.Rect.Right - 36, t.Rect.Top + 2, 34, 34); }
        static bool HasSpot(Tile t) { return t.Node != null && t.Rect.Width >= 54 && t.Rect.Height >= 44; }
        bool OnSpot(Tile t, Point p) { return t != null && HasSpot(t) && MarkSpot(t).Contains(p) && CanMark(t.Node); }

        void SetHover(Tile t, bool onMark, Point p)
        {
            if (t != hover || onMark != hoverMark)
            {
                hover = t;
                hoverMark = onMark;
                over.InvalidateVisual();
                Cursor = t == null ? null : Cursors.Hand;
            }
            if (Hovered != null) Hovered(t, p);
        }
        // Marca en el mapa lo que se senala en la lista
        public void Highlight(Node n)
        {
            Tile t = n == null ? null : Map.Tiles.Find(delegate(Tile x) { return x.IsRest ? x.Rest.Contains(n) : x.Node == n; });
            if (t == hover) return;
            hover = t;
            hoverMark = false;
            over.InvalidateVisual();
        }
        public void PointTo(Point p) { Tile t = At(p); SetHover(t, OnSpot(t, p), p); }
        public void Press(Point p)
        {
            Tile t = At(p);
            if (t == null) return;
            if (OnSpot(t, p)) { if (MarkClicked != null) MarkClicked(t); }
            else if (Clicked != null) Clicked(t, p);
        }
        protected override void OnMouseMove(MouseEventArgs e) { PointTo(e.GetPosition(this)); }
        protected override void OnMouseLeave(MouseEventArgs e) { SetHover(null, false, new Point()); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { Press(e.GetPosition(this)); e.Handled = true; }
        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            Tile t = At(e.GetPosition(this));
            if (t != null && MenuAsked != null) MenuAsked(t, e.GetPosition(this));
            e.Handled = true;
        }

        // ---------- dibujo ----------
        void Paint(DrawingContext dc) { PaintMap(dc, Map); }
        void PaintMap(DrawingContext dc, Map map)
        {
            foreach (Tile t in map.Tiles)
            {
                Rect r = Shrink(t.Rect, Gap);
                if (r.IsEmpty) continue;
                double round = Math.Min(10, Math.Min(r.Width, r.Height) / 4);
                if (t.IsRest) PaintGroup(dc, t, r, round);
                else if (t.Node.IsDir) PaintDir(dc, (DirNode)t.Node, r, round);
                else PaintFile(dc, t.Node, r, round);
            }
        }

        void PaintFile(DrawingContext dc, Node n, Rect r, double round)
        {
            int k = (int)n.Kind;
            bool dark = n.Kind != Kind.Windows;         // letras oscuras sobre color; en el azul de Windows van claras
            dc.DrawRoundedRectangle(Solids[k], null, r, round, round);
            Label(dc, r, Kinds.Label(n), Fmt.Size(n.Size), Kinds.Icons[k], dark ? InkBrush : CreamBrush, dark ? InkSoft : CreamBrush);
        }

        void PaintGroup(DrawingContext dc, Tile t, Rect r, double round)
        {
            dc.DrawRoundedRectangle(GroupFill, GroupPen, r, round, round);
            Label(dc, r, Fmt.Num(t.Rest.Count) + " más chicos", Fmt.Size(t.Size), "\uE8A9", GroupText, GroupText);
        }

        void PaintDir(DrawingContext dc, DirNode d, Rect r, double round)
        {
            int k = (int)d.Kind;
            dc.DrawRoundedRectangle(Bodies[k], Edges[k], r, round, round);
            double used = Label(dc, r, Kinds.Label(d), Fmt.Size(d.Size), "\uE8B7", CreamBrush, SoftBrush);

            // Adelanto de lo que hay adentro, tambien en proporcion
            double pad = r.Width > 120 ? 8 : 5, top = used > 0 ? used + 4 : pad;
            if (r.Width < 70 || r.Height - top - pad < 26) return;
            PaintInside(dc, d, new Rect(r.X + pad, r.Y + top, r.Width - 2 * pad, r.Height - top - pad), Edges[k], 0);
        }

        // Las subcarpetas grandes se abren a su vez, asi se ve de que estan hechas
        void PaintInside(DrawingContext dc, DirNode d, Rect area, Pen edge, int depth)
        {
            int n = 0;
            double all = d.Size, space = area.Width * area.Height;
            while (n < d.Children.Length && n < 40 && d.Children[n].Size / all * space >= 90) n++;
            if (n == 0) { dc.DrawRoundedRectangle(Bits[(int)d.Kind], null, Shrink(area, 1), 4, 4); return; }
            long shown = 0;
            for (int i = 0; i < n; i++) shown += d.Children[i].Size;
            long rest = d.Size - shown;
            // Lo que falta se reparte en un hueco al final para que las proporciones sigan siendo ciertas
            int count = n + (rest > 0 ? 1 : 0), at = n;
            var sizes = new double[count];
            for (int i = 0; i < n; i++) sizes[i] = d.Children[i].Size;
            if (rest > 0)
            {
                while (at > 0 && sizes[at - 1] < rest) { sizes[at] = sizes[at - 1]; at--; }
                sizes[at] = rest;
            }
            Rect[] rects = Treemap.Squarify(sizes, area);
            for (int i = 0; i < count; i++)
            {
                Rect b = Shrink(rects[i], 1);
                if (b.IsEmpty) continue;
                double br = Math.Min(4, Math.Min(b.Width, b.Height) / 3);
                if (rest > 0 && i == at) { dc.DrawRoundedRectangle(null, edge, b, br, br); continue; }
                Node c = d.Children[rest > 0 && i > at ? i - 1 : i];
                var sub = c as DirNode;
                if (sub != null && sub.Size > 0 && depth < 6 && rects[i].Width * rects[i].Height > 4000) PaintInside(dc, sub, rects[i], edge, depth + 1);
                else dc.DrawRoundedRectangle(Bits[(int)c.Kind], null, b, br, br);
            }
        }

        // Nombre y tamano arriba a la izquierda, solo si entran. Devuelve el alto usado.
        double Label(DrawingContext dc, Rect r, string name, string size, string icon, Brush main, Brush second)
        {
            if (r.Width < 44 || r.Height < 24) return 0;
            bool big = r.Width > 190 && r.Height > 120;
            double pad = big ? 14 : r.Width > 90 ? 9 : 6, f1 = big ? 15 : r.Width > 90 ? 12.5 : 11, f2 = big ? 22 : r.Width > 90 ? 13.5 : 11;
            double x = r.X + pad, y = r.Y + (big ? 11 : 6), width = r.Width - 2 * pad;
            // Lugar para el tilde de marcar, que va en esa esquina
            double nameWidth = r.Width >= 120 ? width - 24 : width;
            if (big)
            {
                FormattedText i = Text(icon, Icons, 14, main, 30);
                dc.DrawText(i, new Point(x, y + 3));
                FormattedText n = Text(name, Bold, f1, main, nameWidth - 22);
                dc.DrawText(n, new Point(x + 22, y));
                FormattedText s = Text(size, Bold, f2, main, width);
                dc.DrawText(s, new Point(x, y + n.Height + 1));
                return y - r.Y + n.Height + 1 + s.Height;
            }
            FormattedText a = Text(name, Bold, f1, main, nameWidth);
            dc.DrawText(a, new Point(x, y));
            double used = y - r.Y + a.Height;
            if (r.Height < HeaderMin) return used;
            FormattedText b = Text(size, Regular, f2, second, width);
            if (b.WidthIncludingTrailingWhitespace > width + 0.5) return used;
            dc.DrawText(b, new Point(x, r.Y + used));
            return used + b.Height;
        }

        FormattedText Text(string s, Typeface face, double size, Brush brush, double max)
        {
            var t = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            t.MaxTextWidth = Math.Max(8, max);
            t.MaxLineCount = 1;
            t.Trimming = TextTrimming.CharacterEllipsis;
            return t;
        }

        // Capa de arriba: borde del que esta bajo el mouse y tildes de lo marcado
        void PaintOver(DrawingContext dc)
        {
            foreach (Tile t in Map.Tiles)
            {
                bool marked = t.Node != null && IsMarked(t.Node);
                if (!marked && t != hover) continue;
                Rect r = Shrink(t.Rect, Gap);
                if (r.IsEmpty) continue;
                double round = Math.Min(10, Math.Min(r.Width, r.Height) / 4);
                Rect line = Shrink(r, 1);
                if (line.IsEmpty) line = r;
                if (marked)
                {
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(60, 11, 11, 23)), null, r, round, round);
                    dc.DrawRoundedRectangle(null, MarkPen, line, round, round);
                }
                else dc.DrawRoundedRectangle(null, HoverPen, line, round, round);
                if (!HasSpot(t) || (!marked && !CanMark(t.Node))) continue;
                Rect s = MarkSpot(t);
                var c = new Point(s.X + s.Width / 2 - 1, s.Y + s.Height / 2 + 1);
                bool hot = t == hover && hoverMark;
                dc.DrawEllipse(marked || hot ? CreamBrush : InkBrush, MarkPen, c, 10, 10);
                FormattedText tick = Text("\uE73E", Icons, 11, marked || hot ? InkBrush : CreamBrush, 20);
                dc.DrawText(tick, new Point(c.X - tick.Width / 2, c.Y - tick.Height / 2));
            }
        }

        // ---------- utilidades ----------
        static Rect Shrink(Rect r, double by) { return r.Width <= 2 * by || r.Height <= 2 * by ? Rect.Empty : new Rect(r.X + by, r.Y + by, r.Width - 2 * by, r.Height - 2 * by); }
        static Color Parse(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        static Color Mix(Color a, Color b, double k)
        {
            return Color.FromRgb((byte)(a.R * k + b.R * (1 - k)), (byte)(a.G * k + b.G * (1 - k)), (byte)(a.B * k + b.B * (1 - k)));
        }
        static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static Pen MakePen(Color c, double w) { var p = new Pen(Solid(c), w); p.Freeze(); return p; }
    }
}
