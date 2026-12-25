using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace QuickSnip {
    internal enum BarAction { None, ToolChanged, OptionsChanged, Undo, Redo, Pin, Save, Cancel, Copy }

    internal sealed class Bar : IDisposable {
        static readonly Color green = Color.FromArgb(7, 174, 91);
        static readonly Color line = Color.FromArgb(222, 226, 230);
        static readonly Color[] palette = {
            Color.FromArgb(242, 61, 57), Color.FromArgb(255, 138, 24), Color.FromArgb(255, 207, 31),
            Color.FromArgb(34, 187, 91), Color.FromArgb(37, 135, 246), Color.FromArgb(157, 93, 226),
            Color.FromArgb(28, 32, 37), Color.White
        };
        static readonly string[] names = { "矩形", "椭圆", "箭头", "画笔", "马赛克", "文字",
            "撤销 (Ctrl+Z)", "重做 (Ctrl+Y)", "贴图", "另存为 (Ctrl+S)", "取消 (Esc)", "完成并复制 (Enter)" };
        static readonly string[] widths = { "细", "中", "粗" };
        static readonly string[] colors = { "红色", "橙色", "黄色", "绿色", "蓝色", "紫色", "黑色", "白色" };
        static readonly int[] stroke = { 2, 4, 7 };
        static readonly int[] text = { 16, 22, 32 };
        static readonly BarAction[] actions = { BarAction.Undo, BarAction.Redo, BarAction.Pin,
            BarAction.Save, BarAction.Cancel, BarAction.Copy };
        const int W = 412, H = 40, OH = 36, OW = 284;
        readonly float dpi;
        float s;
        Rectangle main, opt, area, screen;
        int ink = 0, size = 0, textSize = 1;
        Tool mode;
        internal Bar(float scale) { s = dpi = Math.Max(.5f, scale); }
        internal Tool Active {
            get { return mode; }
            set { mode = value; Layout(area, screen); }
        }
        internal Color Ink { get { return palette[ink]; } }
        int Size { get { return mode == Tool.Text ? textSize : size; } set { if (mode == Tool.Text) textSize = value; else size = value; } }
        internal int Thickness { get { return Math.Max(1, (int)Math.Round(stroke[size] * dpi)); } }
        internal int TextSize { get { return (int)Math.Round(text[textSize] * dpi); } }
        int P(float n) { return (int)Math.Round(s * n); }
        static int X(int i) { return 22 + i*32 + (i>=6 ? 8 : 0) + (i>=10 ? 8 : 0); }
        static int OX(int i) { return i < 3 ? 18+i*24 : 98+(i-3)*24; }
        static int Clamp(int n, int low, int high) { return Math.Max(low, Math.Min(n, high)); }
        internal void Layout(Rectangle selection, Rectangle monitor) {
            screen = monitor; area = selection; main = opt = Rectangle.Empty;
            if (selection.Width <= 0 || selection.Height <= 0 || monitor.Width < 1 || monitor.Height < 1) return;
            s = Math.Min(dpi, Math.Min(monitor.Width/(W+12f), monitor.Height/104f));
            int pad = P(6), gap = P(10), w = P(W), h = P(H), extra = P(OH) + pad;
            int left = Clamp(selection.Right - w, monitor.Left+pad, monitor.Right-pad-w);
            int top = selection.Bottom + gap;
            bool below = top + h + extra <= monitor.Bottom - pad;
            if (!below) {
                int up = selection.Top-gap-h;
                if (up-extra >= monitor.Top+pad) top = up;
                else top = Clamp(selection.Bottom-gap-h, monitor.Top+pad+extra, monitor.Bottom-h-pad);
            }
            main = new Rectangle(left, top, w, h);
            if (mode == Tool.Select) return;
            int width = P(mode == Tool.Mosaic ? 84 : OW);
            int mid = left+P(X((int)mode-1));
            int x = Clamp(mid-P(42), left, main.Right-width);
            opt = new Rectangle(x, below ? main.Bottom + pad : top-extra, width, P(OH));
        }

        internal bool Contains(Point location) { return main.Contains(location) || opt.Contains(location); }
        int Hit(Point p) {
            if (main.Contains(p) && Math.Abs(p.Y-main.Top-P(20)) <= P(16)) {
                for (int i=0; i<12; i++) if (Math.Abs(p.X-main.Left-P(X(i))) < 16*s) return i;
            }
            if (opt.Contains(p) && Math.Abs(p.Y-opt.Top-P(18)) <= P(14)) {
                for (int i=0; i<(mode == Tool.Mosaic ? 3 : 11); i++) if (Math.Abs(p.X-opt.Left-P(OX(i))) < 12*s) return i+12;
            }
            return -1;
        }
        internal string Hint(Point location) {
            int i = Hit(location);
            if (i < 0) return "";
            if (i < 12) return names[i];
            if (i >= 15) return colors[i-15];
            return mode == Tool.Text ? (text[i-12].ToString()+" px") : widths[i-12];
        }
        internal BarAction Click(Point location) {
            int i = Hit(location);
            if (i < 0) return BarAction.None;
            if (i < 6) {
                Tool next = (Tool)(i + 1);
                Active = mode == next ? Tool.Select : next;
                return BarAction.ToolChanged;
            }
            if (i < 12) return actions[i - 6];
            if (i < 15) Size = i-12; else ink = i-15;
            return BarAction.OptionsChanged;
        }
        static GraphicsPath Round(float x, float y, float w, float h, float r) {
            GraphicsPath path = new GraphicsPath();
            float d = 2*r;
            path.AddArc(x,y,d,d,180,90);
            path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90);
            path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure(); return path;
        }
        static void Fill(Graphics g, Color color, float x, float y, float width, float height, float radius) {
            using (var brush = new SolidBrush(color))
            using (var path = Round(x,y,width,height,radius)) g.FillPath(brush,path);
        }
        static void Panel(Graphics g, int w, int h) {
            for (int i = 5; i>0; i--) {
                Fill(g, Color.FromArgb(3+(5-i)*3, 13, 23, 34), -i, 2-i, w+i*2, h+i*2, 8+i);
            }
            Fill(g, Color.White, 0, 0, w, h, 8);
            using (var path=Round(.25f,.25f,w-.5f,h-.5f,7.75f))
            using (var pen=new Pen(Color.FromArgb(26,0,0,0), .7f)) g.DrawPath(pen,path);
        }
        static void Divider(Graphics g, float x, float y) {
            using (var pen=new Pen(line, 1)) g.DrawLine(pen, x, y-9, x, y+9);
        }
        internal void Draw(Graphics g, Point mouse, bool canUndo, bool canRedo) {
            if (main.IsEmpty) return;
            int hover = Hit(mouse);
            GraphicsState state = g.Save();
            try {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TranslateTransform(main.X, main.Y);
                g.ScaleTransform(s,s);
                Panel(g,W,H);
                Divider(g,202,20); Divider(g,338,20);
                for(int i=0; i<12; i++) {
                    bool off = (i==6 && !canUndo) || (i==7 && !canRedo);
                    bool sel = i < 6 && (int)mode == i+1;
                    bool over = hover==i && !off;
                    Color c = off ? Color.FromArgb(192,197,202) : sel || i==11 ? green :
                        i==10 && over ? palette[0] : Color.FromArgb(49,55,61);
                    if (sel || over) Fill(g, sel || i==11 ? Color.FromArgb(224,247,235) :
                        i==10 ? Color.FromArgb(255,235,235) : Color.FromArgb(238,241,243), X(i)-14,6,28,28,5);
                    GraphicsState icon = g.Save();
                    g.TranslateTransform(X(i),20);
                    Icon(g,i,c);
                    g.Restore(icon);
                }
                if (!opt.IsEmpty) {
                    g.TranslateTransform((opt.Left-main.Left)/s,(opt.Top-main.Top)/s);
                    Panel(g, mode==Tool.Mosaic ? 84 : OW, OH);
                    if (mode!=Tool.Mosaic) Divider(g,82,18);
                    for(int i=0; i<(mode==Tool.Mosaic ? 3 : 11); i++) {
                        int x = OX(i);
                        bool chosen = i<3 ? Size==i : ink==i-3;
                        if (hover==12+i || (chosen && i<3))
                            Fill(g, chosen ? Color.FromArgb(224,247,235) : Color.FromArgb(236,240,242), x-11,7,22,22,5);
                        float r = i<3 ? 2+i*1.65f : 7;
                        using (var brush = new SolidBrush(i<3 ? (chosen ? green : Color.FromArgb(56,61,64)) : palette[i-3]))
                            g.FillEllipse(brush, x-r, 18-r, r*2, r*2);
                        if (i>=3) {
                            using (var strokePen=new Pen(Color.FromArgb(42,0,0,0),.9f)) g.DrawEllipse(strokePen,x-r,18-r,r*2,r*2);
                            if (chosen) using(var ring=new Pen(i==10 ? Color.FromArgb(79,82,86) : palette[i-3],1.5f)) g.DrawEllipse(ring,x-9.5f,8.5f,19,19);
                        }
                    }
                }
            } finally { g.Restore(state); }
        }
        static void Icon(Graphics g, int i, Color c) {
            using(var p=new Pen(c, i==11 ? 2.4f : 1.75f))
            using(var b=new SolidBrush(c)) {
                p.LineJoin = LineJoin.Round; p.StartCap = p.EndCap = LineCap.Round;
                switch(i) {
                    case 0: g.DrawRectangle(p,-8,-6,16,12); break;
                    case 1: g.DrawEllipse(p,-8,-6.8f,16,13.6f); break;
                    case 2:
                        g.FillPolygon(b, new PointF[]{ new PointF(-8,8), new PointF(1,-3.5f), new PointF(-2,-4),
                            new PointF(8,-8),new PointF(4,2), new PointF(3.5f,-1) }); break;
                    case 3:
                        g.RotateTransform(43);
                        using(var body=Round(-2.5f,-9,5,13,1.3f)) g.DrawPath(p,body);
                        g.DrawLine(p,-2.5f,-5.8f,2.5f,-5.8f);
                        g.DrawLines(p,new Point[]{new Point(-2,4),new Point(0,9),new Point(2,4)}); break;
                    case 4:
                        for(int k=0;k<9;k++) {
                            float x = -7.5f+5*(k%3), y = -7.5f+5*(k/3);
                            if(k%2==0) g.FillRectangle(b,x,y,5,5);
                            else using(var light=new SolidBrush(Color.FromArgb(67,c))) g.FillRectangle(light,x,y,5,5);
                        } break;
                    case 5:
                        g.DrawLines(p,new Point[]{new Point(-7,-4),new Point(-7,-7),new Point(7,-7),new Point(7,-4)});
                        g.DrawLine(p,0,-7,0,7); g.DrawLine(p,-3,7,3,7);break;
                    case 6: case 7:
                        if(i==7) g.ScaleTransform(-1,1);
                        g.DrawLines(p,new Point[]{new Point(-3,-8),new Point(-8,-3),new Point(-3,2)});
                        g.DrawLine(p,-8,-3,2,-3); g.DrawArc(p,-3,-3,10,10,-90,180); g.DrawLine(p,-2,7,2,7); break;
                    case 8:
                        g.RotateTransform(40);
                        g.DrawLine(p,-5,-7,5,-7);
                        g.DrawLines(p,new Point[]{new Point(-3,-7),new Point(-3,-1),new Point(-6,2),new Point(6,2),new Point(3,-1),new Point(3,-7)});
                        g.DrawLine(p,0,2,0,9); break;
                    case 9:
                        g.DrawLine(p,0,-8,0,3);
                        g.DrawLines(p,new Point[]{new Point(-4,-1),new Point(0,3),new Point(4,-1)});
                        g.DrawLines(p,new Point[]{new Point(-8,3),new Point(-8,7),new Point(8,7),new Point(8,3)}); break;
                    case 10: g.DrawLine(p,-6,-6,6,6);g.DrawLine(p,-6,6,6,-6); break;
                    case 11: g.DrawLines(p,new Point[]{new Point(-8,0),new Point(-2,6),new Point(8,-6)});break;
                }
            }
        }
        public void Dispose() { }
    }
}
