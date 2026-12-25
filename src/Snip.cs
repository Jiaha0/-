using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuickSnip {
    internal sealed class Snip : Form {
        [StructLayout(LayoutKind.Sequential)]
        struct WinRect { internal int Left, Top, Right, Bottom; }
        delegate bool EnumProc(IntPtr window, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out WinRect rect);
        [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr window, int key);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int kind, out WinRect rect, int size);
        [DllImport("dwmapi.dll", EntryPoint="DwmGetWindowAttribute")] static extern int Cloaked(IntPtr window, int kind, out int value, int size);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

        enum Drag { None, New, Move, Size, Mark }
        const int L=1, R=2, T=4, B=8;
        static readonly Color Green = Color.FromArgb(7, 194, 102);
        readonly Bitmap picture;
        readonly Rectangle desktop, canvas;
        readonly List<Rectangle> windows, monitors;
        readonly float scale;
        readonly Bar bar;
        readonly Font labelFont;
        readonly Timer tooltip = new Timer();
        readonly Marks marks;
        Rectangle box, original, hover, downWindow, monitor;
        Point mouse, origin;
        Drag drag;
        int side;
        TextBox editor;
        Font typing;
        Point insertion;
        string hint = "";
        bool showHint, takingAction, changed, previousDot;

        internal static Snip CaptureNow() {
            Rectangle desktop = SystemInformation.VirtualScreen;
            var monitors = new List<Rectangle>();
            foreach (Screen screen in Screen.AllScreens) {
                Rectangle area = screen.Bounds;
                area.Offset(-desktop.X,-desktop.Y);
                monitors.Add(area);
            }
            Point pointer = Cursor.Position;
            var windows = new List<Rectangle>();
            EnumWindows(delegate(IntPtr win, IntPtr data) {
                if (!IsWindowVisible(win) || IsIconic(win) || (GetWindowLongW(win,-20) & 0x20) != 0) return true;
                int hidden;
                if (Cloaked(win,14,out hidden,4)==0 && hidden!=0) return true;
                WinRect wr;
                if (DwmGetWindowAttribute(win,9,out wr,16)!=0 && !GetWindowRect(win,out wr)) return true;
                Rectangle r = Rectangle.Intersect(desktop,Rectangle.FromLTRB(wr.Left,wr.Top,wr.Right,wr.Bottom));
                if (r.Width<10 || r.Height<10 || (monitors.Count>1 && r==desktop)) return true;
                r.Offset(-desktop.X,-desktop.Y);
                windows.Add(r);
                return true;
            }, IntPtr.Zero);
            var image = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppRgb);
            try {
                using (Graphics g = Graphics.FromImage(image))
                    g.CopyFromScreen(desktop.Location, Point.Empty, desktop.Size, CopyPixelOperation.SourceCopy);
                float dpi = Program.ScaleAt(pointer);
                pointer.Offset(-desktop.X, -desktop.Y);
                return new Snip(image,desktop,monitors,windows,pointer,dpi);
            } catch { image.Dispose(); throw; }
        }
        internal Snip(Bitmap image, Rectangle screen, List<Rectangle> areas, List<Rectangle> views, Point start, float dpi) {
            picture=image; desktop=screen; monitors=areas; windows=views; scale=dpi;
            canvas=new Rectangle(Point.Empty,image.Size);
            marks=new Marks(image,dpi);
            bar=new Bar(dpi);
            labelFont = new Font("Microsoft YaHei UI", P(12), FontStyle.Regular, GraphicsUnit.Pixel);
            Text="截图";
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; AutoScaleMode=AutoScaleMode.None;
            TopMost=true; StartPosition=FormStartPosition.Manual; Bounds=desktop; KeyPreview=true;
            DoubleBuffered=true; Cursor=Cursors.Cross; mouse=start; hover=WindowAt(start); monitor=ScreenAt(start);
            tooltip.Interval=430;
            tooltip.Tick+=delegate { tooltip.Stop(); showHint=hint.Length>0; if(showHint) Invalidate(); };
        }
        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            SetWindowPos(Handle,new IntPtr(-1),desktop.X,desktop.Y,desktop.Width,desktop.Height,0x0040);
            Focus();
        }
        int P(float value) {return (int)Math.Round(value*scale);}
        static int Limit(int x,int low,int high) { return Math.Max(low,Math.Min(x,high)); }
        Rectangle ScreenAt(Point pt) {
            foreach (Rectangle m in monitors) if (m.Contains(pt)) return m;
            return monitors.Count>0 ? monitors[0] : canvas;
        }
        Rectangle WindowAt(Point pt) {
            foreach (Rectangle win in windows) if (win.Contains(pt)) return win;
            return ScreenAt(pt);
        }
        Point InCanvas(Point p) {return new Point(Limit(p.X,0,canvas.Width-1),Limit(p.Y,0,canvas.Height-1));}
        Point InBox(Point p) {return new Point(Limit(p.X,box.Left,box.Right-1),Limit(p.Y,box.Top,box.Bottom-1));}
        static Rectangle Between(Point a,Point b) {
            return Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
        }
        void SetBar() {
            if (!box.IsEmpty) {
                Point corner=new Point(box.Right-1,box.Bottom-1);
                monitor=ScreenAt(corner);
                int largest=0;
                foreach(Rectangle area in monitors) {
                    Rectangle hit=Rectangle.Intersect(area,box);
                    if(hit.Width*hit.Height > largest) { largest=hit.Width*hit.Height; monitor=area; }
                }
            }
            bar.Layout(box,monitor);
        }
        bool InBar(Point p) { return drag==Drag.None && !box.IsEmpty && bar.Contains(p); }
        int Edge(Point p) {
            if(box.IsEmpty) return 0;
            int d=P(5);
            if(!Rectangle.Inflate(box,d+1,d+1).Contains(p)) return 0;
            int h=Math.Abs(p.X-box.Left)<=d?L:Math.Abs(p.X-box.Right)<=d?R:0;
            int v=Math.Abs(p.Y-box.Top)<=d?T:Math.Abs(p.Y-box.Bottom)<=d?B:0;
            if (bar.Active!=Tool.Select && box.Contains(p) && h+v!=0 && h*v==0 &&
                Math.Abs(p.X-box.Left-box.Width/2)>d && Math.Abs(p.Y-box.Top-box.Height/2)>d) return 0;
            return h|v;
        }
        void SetPointer() {
            if(InBar(mouse)){Cursor=Cursors.Hand;return;}
            int e=drag==Drag.Size ? side : Edge(mouse);
            if(drag==Drag.New || drag==Drag.Mark) Cursor=Cursors.Cross;
            else if(e==L || e==R) Cursor=Cursors.SizeWE;
            else if(e==T || e==B) Cursor=Cursors.SizeNS;
            else if(e!=0) Cursor=(e==(L|T)||e==(R|B))?Cursors.SizeNWSE:Cursors.SizeNESW;
            else if(!box.IsEmpty && box.Contains(mouse) && bar.Active==Tool.Text) Cursor=Cursors.IBeam;
            else if(!box.IsEmpty && box.Contains(mouse) && bar.Active==Tool.Select && !marks.HasMarks) Cursor=Cursors.SizeAll;
            else Cursor=Cursors.Cross;
        }
        void SetHint(string next) {
            if(next==hint) return;
            hint=next; showHint=false; tooltip.Stop();
            if(hint.Length>0) tooltip.Start();
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(takingAction) return;
            mouse=InCanvas(e.Location);
            SetHint("");
            if(e.Button==MouseButtons.Right) {
                if(editor!=null) { FinishText(false); return; }
                if(drag!=Drag.None) { CancelDrag(); return; }
                if(box.IsEmpty) {Close();return;}
                if(bar.Active!=Tool.Select) bar.Active=Tool.Select;
                else if(marks.CanUndo) marks.Undo();
                else ResetBox();
                SetPointer();Invalidate();return;
            }
            if(e.Button!=MouseButtons.Left || drag!=Drag.None) return;
            bool editing = editor!=null;
            FinishText(true);
            if(InBar(mouse)) { Run(bar.Click(mouse));return; }
            if(editing) bar.Active=Tool.Select;
            if(e.Clicks>=2 && box.Contains(mouse)) {
                // The first click of a double-click may have made an unwanted brush dot.
                if(previousDot) marks.Undo();
                Run(BarAction.Copy);return;
            }
            previousDot=false;
            origin=mouse; original=box; changed=false;
            if(box.IsEmpty) {
                downWindow=WindowAt(mouse); drag=Drag.New;
            } else if((side=Edge(mouse))!=0) drag=Drag.Size;
            else if(box.Contains(mouse)) {
                if(bar.Active==Tool.Text) { BeginText(mouse); return; }
                if(bar.Active==Tool.Select) {
                    if(marks.HasMarks) return;
                    drag=Drag.Move;
                } else {
                    drag=Drag.Mark; marks.Begin(bar.Active,mouse,bar.Ink,bar.Thickness);
                }
            } else if(!marks.HasMarks) {
                drag=Drag.New; downWindow=WindowAt(mouse); hover=downWindow;
            } else return;
            Capture=true; SetPointer(); Invalidate();
        }
        void UpdateDrag(Point point) {
            int dx=point.X-origin.X,dy=point.Y-origin.Y;
            if(Math.Abs(dx)>=2 || Math.Abs(dy)>=2) changed=true;
            if(drag==Drag.New && changed) {
                Point end=point;
                if(end.X==canvas.Right-1)end.X++;
                if(end.Y==canvas.Bottom-1)end.Y++;
                box=Between(origin,end);
            } else if(drag==Drag.Move) {
                box=original;
                box.Offset(Limit(dx,-box.Left,canvas.Width-box.Right),Limit(dy,-box.Top,canvas.Height-box.Bottom));
            } else if(drag==Drag.Size) {
                int x=original.Left,y=original.Top,r=original.Right,b=original.Bottom;
                if((side&L)!=0)x=Limit(original.Left+dx,0,r-1);
                if((side&R)!=0)r=Limit(original.Right+dx,x+1,canvas.Width);
                if((side&T)!=0)y=Limit(original.Top+dy,0,b-1);
                if((side&B)!=0)b=Limit(original.Bottom+dy,y+1,canvas.Height);
                box=Rectangle.FromLTRB(x,y,r,b);
            } else if(drag==Drag.Mark) marks.Move(InBox(point));
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if(takingAction) return;
            Point last=mouse;
            mouse=InCanvas(e.Location);
            if(drag!=Drag.None) UpdateDrag(mouse);
            else if(box.IsEmpty) hover=WindowAt(mouse);
            SetHint(InBar(mouse)?bar.Hint(mouse):"");
            SetPointer();
            if(!box.IsEmpty && drag==Drag.None && !bar.Contains(last) && !bar.Contains(mouse)) return;
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if(e.Button!=MouseButtons.Left || drag==Drag.None) return;
            mouse=InCanvas(e.Location);
            UpdateDrag(mouse);
            if(drag==Drag.Mark) {
                marks.End(InBox(mouse));
                previousDot=!changed && (bar.Active==Tool.Pen || bar.Active==Tool.Mosaic);
            }
            if(drag==Drag.New) {
                if(!changed || box.Width<1 || box.Height<1) box=downWindow;
                bar.Active=Tool.Select;
            }
            drag=Drag.None;Capture=false; SetBar();SetPointer();Invalidate();
        }
        void CancelDrag() {
            if(drag==Drag.Mark) marks.Cancel();
            box=original; drag=Drag.None; Capture=false;
            hover=WindowAt(mouse);SetBar();SetPointer();Invalidate();
        }
        void ResetBox() {
            box=Rectangle.Empty; hover=WindowAt(mouse); bar.Active=Tool.Select; SetBar();
        }
        void BeginText(Point pos) {
            insertion = pos;
            typing=new Font("Microsoft YaHei UI",bar.TextSize,FontStyle.Regular,GraphicsUnit.Pixel);
            editor=new TextBox { Multiline=true, AcceptsReturn=true, WordWrap=false, Font=typing,
                ForeColor=bar.Ink, BackColor=bar.Ink.GetBrightness()>.7?Color.FromArgb(44,49,54):Color.White,
                BorderStyle=BorderStyle.FixedSingle };
            editor.TextChanged+=delegate { ResizeText(); };
            Controls.Add(editor); ResizeText(); editor.Focus();
        }
        void ResizeText() {
            if(editor==null) return;
            Size size=TextRenderer.MeasureText(editor.Text+"中",typing,new Size(30000,30000),TextFormatFlags.NoPrefix);
            int w=Math.Min(canvas.Width-insertion.X, Math.Max(P(97),size.Width+P(9)));
            int h=Math.Min(canvas.Height-insertion.Y,Math.Max(typing.Height+P(7),size.Height+P(7)));
            editor.Bounds=new Rectangle(insertion.X,insertion.Y,w,h);
        }
        void FinishText(bool accept) {
            if(editor==null) return;
            if(accept) marks.AddText(insertion,editor.Text,bar.Ink,bar.TextSize);
            var old=editor; editor=null; Controls.Remove(old);old.Dispose();typing.Dispose();typing=null;
            Focus(); Invalidate();
        }
        void Run(BarAction action) {
            if(takingAction) return;
            SetHint("");
            if(action==BarAction.Cancel){Close();return;}
            if(box.Width<1 || box.Height<1 || drag!=Drag.None) return;
            FinishText(true);
            if(action==BarAction.Undo) marks.Undo();
            else if(action==BarAction.Redo) marks.Redo();
            else if(action==BarAction.Copy || action==BarAction.Save || action==BarAction.Pin) {
                takingAction=true;
                bool done=false;
                Bitmap output=null;
                try {
                    output=marks.Render(box);
                    if(action==BarAction.Copy) done=Images.Copy(this,output);
                    if(action==BarAction.Save) done=Images.Save(this,output);
                    if(action==BarAction.Pin) {
                        var pinned=new Pin(output,new Point(desktop.X+box.X,desktop.Y+box.Y));
                        pinned.Show(); output=null; done=true;
                    }
                } catch(Exception ex) { MessageBox.Show(this,"未能完成操作。"+ex.Message,"截图"); }
                finally { if(output!=null)output.Dispose();takingAction=false; }
                if(done){Close();return;}
            }
            SetPointer(); Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keys) {
            if(takingAction) return base.ProcessCmdKey(ref msg,keys);
            if(editor!=null) {
                if(keys==Keys.Escape || keys==Keys.Enter) {FinishText(keys==Keys.Enter);bar.Active=Tool.Select;return true;}
                if(keys==(Keys.Shift|Keys.Enter)) { editor.SelectedText=Environment.NewLine;return true; }
                if(keys!=(Keys.Control|Keys.S) && keys!=(Keys.Control|Keys.T)) return base.ProcessCmdKey(ref msg,keys);
            }
            if(keys==Keys.Escape) { Close();return true; }
            if(drag!=Drag.None) return true;
            if(keys==(Keys.Control|Keys.A)) { box=canvas; SetBar();Invalidate();return true; }
            if(box.IsEmpty && keys==Keys.Enter) box=hover;
            if(!box.IsEmpty) {
                if(keys==Keys.Enter || keys==(Keys.Control|Keys.C)) Run(BarAction.Copy);
                else if(keys==(Keys.Control|Keys.S)) Run(BarAction.Save);
                else if(keys==(Keys.Control|Keys.T)) Run(BarAction.Pin);
                else if(keys==(Keys.Control|Keys.Z)) Run(BarAction.Undo);
                else if(keys==(Keys.Control|Keys.Y) || keys==(Keys.Control|Keys.Shift|Keys.Z)) Run(BarAction.Redo);
                else if(keys>=Keys.Left && keys<=Keys.Down && !marks.HasMarks) {
                    int dx=keys==Keys.Left?-1:keys==Keys.Right?1:0;
                    int dy=keys==Keys.Up?-1:keys==Keys.Down?1:0;
                    box.Offset(Limit(dx,-box.Left,canvas.Width-box.Right),Limit(dy,-box.Top,canvas.Height-box.Bottom));
                    SetBar();Invalidate();
                } else return base.ProcessCmdKey(ref msg,keys);
                return true;
            }
            return base.ProcessCmdKey(ref msg,keys);
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) {
            Graphics g=e.Graphics;
            g.DrawImageUnscaled(picture,0,0);
            Rectangle rect=box.IsEmpty?hover:box;
            using(var shade=new SolidBrush(Color.FromArgb(98,0,0,0))) {
                var old=g.Save();g.ExcludeClip(rect);g.FillRectangle(shade,canvas);g.Restore(old);
            }
            if(rect.Width<=0 || rect.Height<=0) return;
            if(!box.IsEmpty) marks.Draw(g,box);
            DrawSelection(g,rect);
            if(box.IsEmpty || drag==Drag.New || drag==Drag.Size) DrawZoom(g);
            if(!box.IsEmpty && drag==Drag.None) {
                bar.Draw(g,mouse,marks.CanUndo,marks.CanRedo);
                if(showHint && hint.Length!=0) Badge(g,hint,mouse.X,mouse.Y+P(22),monitor,true);
            }
        }
        void DrawSelection(Graphics g,Rectangle r) {
            using(var outline=new Pen(Green,Math.Max(1,P(1.4f)))) g.DrawRectangle(outline,r.X,r.Y,r.Width-1,r.Height-1);
            if(!box.IsEmpty && drag!=Drag.New) {
                int d=P(4);
                using(var pen=new Pen(Green,Math.Max(1,P(1)))) {
                    int[] xs={r.Left,r.Left+r.Width/2,r.Right-1};
                    int[] ys={r.Top,r.Top+r.Height/2,r.Bottom-1};
                    for(int i=0;i<3;i++) for(int j=0;j<3;j++) if(i!=1 || j!=1) {
                        Rectangle grip=new Rectangle(xs[i]-d,ys[j]-d,2*d,2*d);
                        g.FillRectangle(Brushes.White,grip);g.DrawRectangle(pen,grip);
                    }
                }
            }
            Rectangle m=ScreenAt(r.Location);
            string text=r.Width+" × "+r.Height;
            Badge(g,text,r.X,r.Y-P(31)>=m.Y?r.Y-P(31):r.Y+P(7),m,false);
        }
        void Badge(Graphics g,string text,int x,int y,Rectangle area,bool center) {
            SizeF sz=g.MeasureString(text,labelFont);
            int width=(int)Math.Ceiling(sz.Width)+P(14),height=labelFont.Height+P(8);
            x=Limit(center?x-width/2:x,area.Left,area.Right-width);
            y=Limit(y,area.Top,area.Bottom-height);
            using(var dark=new SolidBrush(Color.FromArgb(225,25,29,34))) g.FillRectangle(dark,x,y,width,height);
            g.DrawString(text,labelFont,Brushes.White,x+P(7),y+P(4));
        }
        void DrawZoom(Graphics g) {
            Rectangle m=ScreenAt(mouse);
            int w=P(135),h=P(90),foot=P(26),gap=P(18);
            int x=mouse.X+gap,y=mouse.Y+gap;
            if(x+w>m.Right)x=mouse.X-gap-w;
            if(y+h+foot>m.Bottom)y=mouse.Y-gap-h-foot;
            x=Math.Max(x,m.Left);y=Math.Max(y,m.Top);
            Rectangle zoom=new Rectangle(x,y,w,h);
            using(var dark=new SolidBrush(Color.FromArgb(35,39,44)))g.FillRectangle(dark,x-1,y-1,w+2,h+foot+2);
            var old=g.Save();
            g.InterpolationMode=InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(picture,zoom,new Rectangle(mouse.X-10,mouse.Y-7,21,15),GraphicsUnit.Pixel);
            g.Restore(old);
            using(var line=new Pen(Color.FromArgb(160,7,194,102),Math.Max(1,P(1)))) {
                g.DrawLine(line,x+w/2,y,x+w/2,y+h);
                g.DrawLine(line,x,y+h/2,x+w,y+h/2);
            }
            Color col=picture.GetPixel(mouse.X,mouse.Y);
            using(var swatch=new SolidBrush(col))g.FillRectangle(swatch,x+P(8),y+h+P(6),P(14),P(14));
            g.DrawString("#"+(col.ToArgb()&0xffffff).ToString("X6"),labelFont,Brushes.White,x+P(30),y+h+(foot-labelFont.Height)/2);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                tooltip.Dispose();marks.Dispose();bar.Dispose();picture.Dispose();labelFont.Dispose();
                if(typing!=null) typing.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
