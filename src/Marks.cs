using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace QuickSnip
{
    internal enum Tool { Select, Rect, Oval, Arrow, Pen, Mosaic, Text }

    // All geometry stays in the original bitmap's pixel coordinates.
    internal sealed class Marks : IDisposable
    {
        private sealed class Stroke : IDisposable
        {
            internal Tool Kind;
            internal Point Start, Last;
            internal Color Ink;
            internal int Width;
            internal string Label;
            internal GraphicsPath Path;
            internal int Cell;
            internal float Radius;
            internal HashSet<Point> Tiles;

            public void Dispose()
            {
                if (Path != null) { Path.Dispose(); Path = null; }
            }
        }

        private readonly Bitmap background;
        private readonly Rectangle bounds;
        private readonly float scale;
        private readonly List<Stroke> history = new List<Stroke>();
        private readonly Stack<Stroke> future = new Stack<Stroke>();
        private readonly Dictionary<Rectangle, Color> tileColors = new Dictionary<Rectangle, Color>();
        private int[] row = new int[32];
        private Stroke active;

        internal Marks(Bitmap background, float scale)
        {
            if (background == null) throw new ArgumentNullException("background");
            this.background = background;
            this.scale = Math.Max(0.5f, scale);
            bounds = new Rectangle(0, 0, background.Width, background.Height);
        }

        internal bool CanUndo { get { return history.Count > 0; } }
        internal bool CanRedo { get { return future.Count > 0; } }
        internal bool HasMarks { get { return history.Count > 0 || active != null; } }

        internal void Begin(Tool tool, Point start, Color color, int width)
        {
            Cancel();
            if (tool == Tool.Select || tool == Tool.Text) return;
            active = new Stroke { Kind = tool, Start = start, Last = start, Ink = color, Width = Math.Max(1, width) };
            if (tool == Tool.Pen) active.Path = new GraphicsPath();
            if (tool == Tool.Mosaic)
            {
                active.Cell = Math.Max(4, (int)Math.Round(6 * scale + active.Width));
                active.Radius = Math.Max(1.5f * active.Cell, 6 * scale + 3 * active.Width);
                active.Tiles = new HashSet<Point>();
                Dab(active, start.X, start.Y);
            }
        }

        internal void Move(Point point)
        {
            Stroke s = active;
            if (s == null || point == s.Last) return;
            if (s.Kind == Tool.Pen) s.Path.AddLine(s.Last, point);
            if (s.Kind == Tool.Mosaic)
            {
                float dx = point.X - s.Last.X, dy = point.Y - s.Last.Y;
                // Cover even a fast diagonal drag without leaving holes.
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) * 2 / s.Cell));
                for (int i = 1; i <= steps; i++)
                    Dab(s, s.Last.X + dx * i / steps, s.Last.Y + dy * i / steps);
            }
            s.Last = point;
        }

        internal void End(Point point)
        {
            if (active == null) return;
            Move(point);
            Stroke s = active;
            active = null;
            if ((s.Kind == Tool.Arrow && s.Start == point) ||
                ((s.Kind == Tool.Rect || s.Kind == Tool.Oval) && (s.Start.X == point.X || s.Start.Y == point.Y)) ||
                (s.Kind == Tool.Mosaic && s.Tiles.Count == 0))
                s.Dispose();
            else Commit(s);
        }

        internal void Cancel()
        {
            if (active != null) { active.Dispose(); active = null; }
        }

        internal void AddText(Point pos, string text, Color color, int pixelSize)
        {
            if (String.IsNullOrWhiteSpace(text)) return;
            Cancel();
            Commit(new Stroke { Kind = Tool.Text, Start = pos, Ink = color, Width = Math.Max(1, pixelSize), Label = text });
        }

        private void Commit(Stroke stroke)
        {
            while (future.Count > 0) future.Pop().Dispose();
            history.Add(stroke);
        }

        internal void Undo()
        {
            if (active != null) { Cancel(); return; }
            if (!CanUndo) return;
            future.Push(history[history.Count - 1]);
            history.RemoveAt(history.Count - 1);
        }

        internal void Redo()
        {
            if (active == null && CanRedo) history.Add(future.Pop());
        }

        private void Dab(Stroke s, float x, float y)
        {
            int cell = s.Cell;
            int left = Math.Max(0, (int)(x - s.Radius) / cell);
            int top = Math.Max(0, (int)(y - s.Radius) / cell);
            int right = Math.Min((bounds.Width - 1) / cell, (int)(x + s.Radius) / cell);
            int bottom = Math.Min((bounds.Height - 1) / cell, (int)(y + s.Radius) / cell);
            for (int j = top; j <= bottom; j++)
                for (int i = left; i <= right; i++)
                {
                    float dx = (i + 0.5f) * cell - x, dy = (j + 0.5f) * cell - y;
                    if (dx * dx + dy * dy <= s.Radius * s.Radius)
                        s.Tiles.Add(new Point(i * cell, j * cell));
                }
        }

        // Average only the selected part of an edge tile. No colors from outside
        // the crop are sampled or included in the exported image.
        private Color TileColor(Rectangle rect)
        {
            Color cached;
            if (tileColors.TryGetValue(rect, out cached)) return cached;
            if (row.Length < rect.Width) row = new int[rect.Width];
            BitmapData data = background.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            int red = 0, green = 0, blue = 0;
            try
            {
                for (int y = 0; y < rect.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, rect.Width);
                    for (int x = 0; x < rect.Width; x++)
                    {
                        int p = row[x];
                        red += (p >> 16) & 255;
                        green += (p >> 8) & 255;
                        blue += p & 255;
                    }
                }
            }
            finally { background.UnlockBits(data); }
            int count = rect.Width * rect.Height;
            Color average = Color.FromArgb(red / count, green / count, blue / count);
            tileColors.Add(rect, average);
            return average;
        }

        private void DrawArrow(Graphics g, Stroke s)
        {
            float dx = s.Last.X - s.Start.X, dy = s.Last.Y - s.Start.Y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            if (distance < 1) return;
            float ux = dx / distance, uy = dy / distance;
            float length = Math.Min(distance * 0.57f, 4.8f * s.Width + 6 * scale);
            float half = length * 0.45f, shaft = Math.Min(half * 0.40f, s.Width * 0.82f);
            float tail = Math.Min(shaft, Math.Max(0.5f, 0.25f * s.Width));
            float hx = s.Last.X - ux * length, hy = s.Last.Y - uy * length;
            float nx = hx + ux * length * 0.18f, ny = hy + uy * length * 0.18f;
            PointF[] shape = {
                new PointF(s.Start.X - uy * tail, s.Start.Y + ux * tail),
                new PointF(nx - uy * shaft, ny + ux * shaft),
                new PointF(hx - uy * half, hy + ux * half),
                s.Last,
                new PointF(hx + uy * half, hy - ux * half),
                new PointF(nx + uy * shaft, ny - ux * shaft),
                new PointF(s.Start.X + uy * tail, s.Start.Y - ux * tail)
            };
            using (SolidBrush brush = new SolidBrush(s.Ink)) g.FillPolygon(brush, shape);
        }

        private void Paint(Graphics g, Stroke s, Rectangle crop)
        {
            if (s.Kind == Tool.Mosaic)
            {
                g.SmoothingMode = SmoothingMode.None;
                using (SolidBrush brush = new SolidBrush(Color.Black))
                    foreach (Point origin in s.Tiles)
                    {
                        Rectangle r = Rectangle.Intersect(crop, new Rectangle(origin.X, origin.Y, s.Cell, s.Cell));
                        if (r.Width <= 0 || r.Height <= 0) continue;
                        brush.Color = TileColor(r);
                        g.FillRectangle(brush, r);
                    }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                return;
            }
            if (s.Kind == Tool.Text)
            {
                using (Font font = new Font("Microsoft YaHei UI", s.Width, FontStyle.Regular, GraphicsUnit.Pixel))
                using (SolidBrush brush = new SolidBrush(s.Ink))
                using (StringFormat format = StringFormat.GenericTypographic)
                {
                    format.FormatFlags |= StringFormatFlags.NoWrap;
                    g.DrawString(s.Label, font, brush, s.Start, format);
                }
                return;
            }
            if (s.Kind == Tool.Arrow) { DrawArrow(g, s); return; }
            using (Pen pen = new Pen(s.Ink, s.Width))
            {
                if (s.Kind == Tool.Pen)
                {
                    if (s.Path.PointCount == 0)
                    {
                        using (SolidBrush brush = new SolidBrush(s.Ink))
                            g.FillEllipse(brush, s.Start.X - s.Width / 2f, s.Start.Y - s.Width / 2f, s.Width, s.Width);
                    }
                    else
                    {
                        pen.StartCap = pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPath(pen, s.Path);
                    }
                    return;
                }
                Rectangle box = Rectangle.FromLTRB(Math.Min(s.Start.X, s.Last.X), Math.Min(s.Start.Y, s.Last.Y),
                    Math.Max(s.Start.X, s.Last.X), Math.Max(s.Start.Y, s.Last.Y));
                if (box.Width == 0 || box.Height == 0) return;
                if (s.Kind == Tool.Rect) g.DrawRectangle(pen, box);
                else if (s.Kind == Tool.Oval) g.DrawEllipse(pen, box);
            }
        }

        internal void Draw(Graphics g, Rectangle selection)
        {
            Rectangle crop = Rectangle.Intersect(selection, bounds);
            if (crop.Width <= 0 || crop.Height <= 0 || !HasMarks) return;
            GraphicsState state = g.Save();
            try
            {
                g.SetClip(crop, CombineMode.Intersect);
                g.PixelOffsetMode = PixelOffsetMode.Default;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                foreach (Stroke s in history) Paint(g, s, crop);
                if (active != null) Paint(g, active, crop);
            }
            finally { g.Restore(state); }
        }

        internal Bitmap Render(Rectangle selection)
        {
            Rectangle crop = Rectangle.Intersect(selection, bounds);
            if (crop.Width <= 0 || crop.Height <= 0) throw new ArgumentOutOfRangeException("selection");
            Bitmap image = new Bitmap(crop.Width, crop.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (Graphics g = Graphics.FromImage(image))
                {
                    g.DrawImageUnscaled(background, -crop.X, -crop.Y);
                    g.TranslateTransform(-crop.X, -crop.Y);
                    Draw(g, crop);
                }
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public void Dispose()
        {
            Cancel();
            foreach (Stroke s in history) s.Dispose();
            history.Clear();
            while (future.Count > 0) future.Pop().Dispose();
            tileColors.Clear();
        }
    }
}
