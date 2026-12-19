using System;
using System.Collections.Generic;
using System.Windows;

namespace Bulto
{
    // Una pantalla del mapa: una carpeta, o el grupo de cosas chicas de una carpeta.
    public class Level
    {
        public string Title;
        public DirNode Dir;
        public IList<Node> Items;       // de mayor a menor
        public bool IsGroup;
        public Level Up;
    }

    public class Tile
    {
        public Node Node;               // null si es un grupo
        public List<Node> Rest;         // lo agrupado
        public Rect Rect;
        public long Size;
        public bool IsRest { get { return Node == null; } }
    }

    public class Map
    {
        public List<Tile> Tiles = new List<Tile>();
        public List<Node> Rest = new List<Node>();  // lo que no tiene cuadrado propio
        public long RestSize, Total;
        public bool Paged;                          // lo de Rest tampoco esta en un cuadrado de grupo
    }

    public static class Treemap
    {
        public const double MinArea = 3000;
        public const int MaxTiles = 140, Page = 80;

        public static Map Build(IList<Node> items, Size area)
        {
            var map = new Map();
            foreach (Node n in items) map.Total += n.Size;
            double space = area.Width * area.Height;
            if (map.Total <= 0 || space <= 0) { map.Rest.AddRange(items); return map; }

            int keep = 0;
            while (keep < items.Count && keep < MaxTiles && (double)items[keep].Size / map.Total * space >= MinArea) keep++;
            if (keep == items.Count - 1 && items[keep].Size > 0) keep++;        // agrupar una sola cosa no aporta

            long kept = 0;
            for (int i = 0; i < keep; i++) kept += items[i].Size;
            // Muchisimas cosas parecidas y chicas: un grupo gigante no diria nada. Se muestran las mas grandes
            // entre si y el resto queda a un click, dicho en pantalla.
            if (keep < 6 && items.Count - keep > 40 && kept < map.Total / 2)
            {
                map.Paged = true;
                keep = Math.Min(Page, items.Count);
                while (keep > 1 && items[keep - 1].Size == 0) keep--;
            }

            for (int i = 0; i < keep; i++) map.Tiles.Add(new Tile { Node = items[i], Size = items[i].Size });
            for (int i = keep; i < items.Count; i++) { map.Rest.Add(items[i]); map.RestSize += items[i].Size; }
            if (!map.Paged && map.RestSize > 0) map.Tiles.Add(new Tile { Rest = map.Rest, Size = map.RestSize });
            map.Tiles.Sort(delegate(Tile a, Tile b)
            {
                int c = b.Size.CompareTo(a.Size);
                return c != 0 ? c : a.IsRest.CompareTo(b.IsRest);
            });

            var sizes = new double[map.Tiles.Count];
            for (int i = 0; i < sizes.Length; i++) sizes[i] = map.Tiles[i].Size;
            Rect[] rects = Squarify(sizes, new Rect(area));
            for (int i = 0; i < sizes.Length; i++) map.Tiles[i].Rect = rects[i];
            return map;
        }

        // Reparte el area en proporcion exacta a los tamanos, buscando formas parecidas a un cuadrado.
        // Los tamanos tienen que venir de mayor a menor.
        public static Rect[] Squarify(double[] sizes, Rect area)
        {
            var result = new Rect[sizes.Length];
            double total = 0;
            foreach (double s in sizes) total += s;
            if (total <= 0 || area.Width <= 0 || area.Height <= 0) return result;
            double scale = area.Width * area.Height / total;
            double x = area.X, y = area.Y, w = area.Width, h = area.Height;
            int i = 0;
            while (i < sizes.Length)
            {
                double side = Math.Min(w, h), sum = 0, worst = double.MaxValue;
                int end = i;
                double first = sizes[i] * scale;
                if (first <= 0) break;
                while (end < sizes.Length)
                {
                    double a = sizes[end] * scale, t = sum + a;
                    double s2 = side * side, now = Math.Max(s2 * first / (t * t), a <= 0 ? double.MaxValue : t * t / (s2 * a));
                    if (end > i && now > worst) break;
                    worst = now;
                    sum = t;
                    end++;
                }
                bool column = w >= h;
                double thick = side > 0 ? sum / side : 0, at = 0;
                for (int k = i; k < end; k++)
                {
                    double len = thick > 0 ? sizes[k] * scale / thick : 0;
                    result[k] = column ? new Rect(x, y + at, thick, len) : new Rect(x + at, y, len, thick);
                    at += len;
                }
                if (column) { x += thick; w = Math.Max(0, w - thick); } else { y += thick; h = Math.Max(0, h - thick); }
                i = end;
            }
            return result;
        }
    }
}
