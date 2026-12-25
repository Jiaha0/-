using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace QuickSnip {
    internal sealed class Pin : Form {
        readonly Bitmap image;
        readonly ContextMenuStrip popup = new ContextMenuStrip();
        readonly ToolStripMenuItem reset;
        double zoom = 1;
        bool dragging;
        Point grip;

        internal Pin(Bitmap picture, Point screenTopLeft) {
            if (picture == null) throw new ArgumentNullException("picture");
            image = picture;
            Text = "截图 · 贴图";
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.SizeAll;
            SetStyle(ControlStyles.Opaque | ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
            Bounds = new Rectangle(screenTopLeft.X - 1, screenTopLeft.Y - 1, image.Width+2, image.Height+2);

            popup.ShowImageMargin = false;
            popup.Items.Add(new ToolStripMenuItem("复制", null, delegate { Images.Copy(this, image); }, Keys.Control | Keys.C));
            popup.Items.Add(new ToolStripMenuItem("另存为…", null, delegate { Images.Save(this, image); }, Keys.Control | Keys.S));
            popup.Items.Add(new ToolStripSeparator());
            reset = new ToolStripMenuItem("恢复原大小", null, delegate {
                SetZoom(1, new Point(ClientSize.Width/2, ClientSize.Height/2));
            });
            popup.Items.Add(reset);
            popup.Items.Add(new ToolStripSeparator());
            var close = new ToolStripMenuItem("关闭", null, delegate { Close(); });
            close.ShortcutKeyDisplayString = "Esc";
            popup.Items.Add(close);
            popup.Opening += delegate {
                reset.Enabled = Math.Abs(zoom - 1) > .0001;
                reset.Text = "恢复原大小  (" + Math.Round(zoom*100).ToString() + "%)";
            };
            ContextMenuStrip = popup;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
            if (keyData == Keys.Escape) { Close(); return true; }
            if (keyData == (Keys.Control | Keys.C)) { Images.Copy(this, image); return true; }
            if (keyData == (Keys.Control | Keys.S)) { Images.Save(this, image); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics;
            var dest = new Rectangle(1, 1, Math.Max(1,ClientSize.Width-2), Math.Max(1,ClientSize.Height-2));
            if (dest.Size == image.Size) g.DrawImageUnscaled(image, 1, 1);
            else {
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.InterpolationMode = zoom >= 2 ? InterpolationMode.NearestNeighbor :
                    zoom > 1 ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic;
                using (var attr = new ImageAttributes()) {
                    attr.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(image, dest, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attr);
                }
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }
            using (var border = new Pen(Color.FromArgb(97, 110, 117)))
                g.DrawRectangle(border, 0, 0, ClientSize.Width-1, ClientSize.Height-1);
            base.OnPaint(e);
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) {
                grip = e.Location;
                dragging = true;
                Capture = true;
            }
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if (dragging && (e.Button & MouseButtons.Left) != 0)
                Location = new Point(Left + e.X - grip.X, Top + e.Y - grip.Y);
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if (e.Button == MouseButtons.Left) { dragging = false; Capture = false; }
            base.OnMouseUp(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            if (!Capture) dragging = false;
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e) {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left) Close();
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            base.OnMouseWheel(e);
            if (!dragging && e.Delta != 0) SetZoom(zoom * Math.Pow(1.15, e.Delta/120.0), e.Location);
        }
        void SetZoom(double requested, Point anchor) {
            // Keep the pixel under the pointer fixed. Cap large images to avoid huge back buffers.
            double min = Math.Min(1, Math.Max(.04, 28.0 / Math.Max(image.Width, image.Height)));
            double max = Math.Max(1, Math.Min(8, Math.Sqrt(16000000.0 / image.Width / image.Height)));
            zoom = Math.Max(min, Math.Min(max, requested));
            if (Math.Abs(zoom - 1) < .0001) zoom = 1;
            int w = Math.Max(1, (int)Math.Round(image.Width * zoom));
            int h = Math.Max(1, (int)Math.Round(image.Height * zoom));
            int x = Left + (int)Math.Round((anchor.X-1) * (1 - (double)w / Math.Max(1, ClientSize.Width-2)));
            int y = Top + (int)Math.Round((anchor.Y-1) * (1 - (double)h / Math.Max(1, ClientSize.Height-2)));
            Bounds = new Rectangle(x, y, w+2, h+2);
        }
        protected override void Dispose(bool disposing) {
            if (disposing && !IsDisposed) {
                ContextMenuStrip = null;
                popup.Dispose();
                image.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
