using System;
using System.Collections.Generic;

namespace SynthControl.Core
{
    /// <summary>
    /// Flat shapes and words for a panel, without Unity, so that tools/core-check can make a picture of
    /// it. Units are the page's: y goes down. Shapes of one color and layer become one mesh.
    /// </summary>
    public sealed class Drawing
    {
        public sealed class Area
        {
            public int Color, Layer;
            public readonly List<(float X, float Y)> Corners = new List<(float, float)>();
            public readonly List<int> Triangles = new List<int>(); // clockwise as seen
        }

        public struct Words
        {
            public string Text;
            public float X, Y, W; // the left end, the middle or the right end, by Align; Y is the middle of the line
            public float Size;    // the height of the font, not of a capital
            public int Color, Align; // -1 left, 0 middle, 1 right
            public bool Bold;
        }

        readonly Dictionary<(int, int), Area> _areas = new Dictionary<(int, int), Area>();
        public IEnumerable<Area> Areas => _areas.Values;
        public readonly List<Words> Texts = new List<Words>();

        public void Clear()
        {
            foreach (var a in _areas.Values) { a.Corners.Clear(); a.Triangles.Clear(); }
            Texts.Clear();
        }

        Area For(int color, int layer)
        {
            if (!_areas.TryGetValue((color, layer), out var a)) _areas[(color, layer)] = a = new Area { Color = color, Layer = layer };
            return a;
        }

        /// <summary>Four corners, in either direction round.</summary>
        public void Quad(int color, int layer, float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy)
        {
            var a = For(color, layer);
            int i = a.Corners.Count;
            a.Corners.Add((ax, ay)); a.Corners.Add((bx, by)); a.Corners.Add((cx, cy)); a.Corners.Add((dx, dy));
            Triangle(a, i, i + 1, i + 2);
            Triangle(a, i, i + 2, i + 3);
        }

        static void Triangle(Area a, int i, int j, int k)
        {
            var (p, q, r) = (a.Corners[i], a.Corners[j], a.Corners[k]);
            bool clockwise = (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X) >= 0; // y goes down
            a.Triangles.Add(i);
            a.Triangles.Add(clockwise ? j : k);
            a.Triangles.Add(clockwise ? k : j);
        }

        public void Box(int color, int layer, float x, float y, float w, float h, float round = 0)
        {
            if (round <= 0) { Quad(color, layer, x, y, x + w, y, x + w, y + h, x, y + h); return; }
            var a = For(color, layer);
            int middle = a.Corners.Count;
            a.Corners.Add((x + w / 2, y + h / 2));
            const int steps = 6;
            for (int c = 0; c < 4; c++)
            {
                float cx = c == 0 || c == 3 ? x + w - round : x + round, cy = c < 2 ? y + h - round : y + round;
                for (int s = 0; s <= steps; s++)
                {
                    double t = (c + s / (double)steps) * Math.PI / 2;
                    a.Corners.Add((cx + round * (float)Math.Cos(t), cy + round * (float)Math.Sin(t)));
                }
            }
            int n = 4 * (steps + 1);
            for (int i = 0; i < n; i++) Triangle(a, middle, middle + 1 + i, middle + 1 + (i + 1) % n);
        }

        public void Disc(int color, int layer, float x, float y, float radius, int steps = 32)
        {
            var a = For(color, layer);
            int middle = a.Corners.Count;
            a.Corners.Add((x, y));
            for (int i = 0; i < steps; i++) a.Corners.Add((x + radius * (float)Math.Cos(i * 2 * Math.PI / steps), y + radius * (float)Math.Sin(i * 2 * Math.PI / steps)));
            for (int i = 0; i < steps; i++) Triangle(a, middle, middle + 1 + i, middle + 1 + (i + 1) % steps);
        }

        public void Line(int color, int layer, float x0, float y0, float x1, float y1, float wide)
        {
            float dx = x1 - x0, dy = y1 - y0, n = (float)Math.Sqrt(dx * dx + dy * dy);
            if (n < 0.01f) return;
            dx *= wide / 2 / n;
            dy *= wide / 2 / n;
            Quad(color, layer, x0 - dy, y0 + dx, x1 - dy, y1 + dx, x1 + dy, y1 - dx, x0 + dy, y0 - dx);
        }

        public void Dashes(int color, int layer, float x0, float y0, float x1, float y1, float wide, float dash)
        {
            float n = (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            for (float at = 0; at < n; at += 2 * dash)
            {
                float a = at / n, b = Math.Min(1, (at + dash) / n);
                Line(color, layer, x0 + (x1 - x0) * a, y0 + (y1 - y0) * a, x0 + (x1 - x0) * b, y0 + (y1 - y0) * b, wide);
            }
        }

        /// <summary>A line through all points, round at the joints.</summary>
        public void Path(int color, int layer, List<(float X, float Y)> p, float wide)
        {
            for (int i = 0; i < p.Count; i++)
            {
                Disc(color, layer, p[i].X, p[i].Y, wide / 2, 8);
                if (i > 0) Line(color, layer, p[i - 1].X, p[i - 1].Y, p[i].X, p[i].Y, wide);
            }
        }

        /// <summary>The area between a line and a level. They may cross.</summary>
        public void Fill(int color, int layer, List<(float X, float Y)> p, float level)
        {
            for (int i = 1; i < p.Count; i++)
            {
                var (a, b) = (p[i - 1], p[i]);
                if ((a.Y - level) * (b.Y - level) < 0)
                {
                    float x = a.X + (b.X - a.X) * (level - a.Y) / (b.Y - a.Y);
                    Quad(color, layer, a.X, a.Y, x, level, x, level, a.X, level);
                    Quad(color, layer, x, level, b.X, b.Y, b.X, level, x, level);
                }
                else Quad(color, layer, a.X, a.Y, b.X, b.Y, b.X, level, a.X, level);
            }
        }

        public void Write(string text, float x, float y, float size, int color, int align = -1, bool bold = false, float w = 400)
        {
            if (!string.IsNullOrEmpty(text)) Texts.Add(new Words { Text = text, X = x, Y = y, W = w, Size = size, Color = color, Align = align, Bold = bold });
        }
    }
}
