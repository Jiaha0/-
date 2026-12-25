using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("截图")]
[assembly: AssemblyProduct("截图")]
[assembly: AssemblyDescription("微信退出后使用 Alt+A 框选截图")]
[assembly: AssemblyVersion("1.1.1.0")]

namespace QuickSnip {
    internal static class Program {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point pt, uint flags);

        internal static float ScaleAt(Point p) {
            uint x, y;
            try {
                if (GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out x, out y) == 0) return Math.Max(1f, x / 96f);
                return Math.Max(1f, GetDpiForSystem() / 96f);
            } catch { return 1f; }
        }
        [STAThread]
        static void Main(string[] args) {
            bool silent = Array.Exists(args, a => String.Equals(a, "--startup", StringComparison.OrdinalIgnoreCase));
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { SetProcessDPIAware(); }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (var single = new System.Threading.Mutex(false, @"Local\QuickSnip_46F1E0B2", out first)) {
                if (!first) {
                    if (!silent) MessageBox.Show("“截图”已在运行。右击任务栏右下角的绿色图标，可查看快捷键状态或退出。", "截图");
                    return;
                }
                using (var app = new Tray(silent)) Application.Run(app);
            }
        }
    }

    // Only the current account's named entry is managed by the tray menu.
    internal static class AutoStart {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "截图";
        internal static string Command { get { return "\"" + Application.ExecutablePath + "\" --startup"; } }
        internal static bool Enabled {
            get {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Run)) {
                    return k != null && String.Equals(k.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
        internal static void Set(bool enabled) {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Run)) {
                object existing = k.GetValue(Name);
                if (existing != null && !String.Equals(existing as string, Command, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("已有同名启动项，请在原先启动的“截图”程序中管理。");
                if (enabled) k.SetValue(Name, Command, RegistryValueKind.String);
                else k.DeleteValue(Name, false);
            }
        }
    }

    internal sealed class Tray : ApplicationContext {
        readonly NotifyIcon icon = new NotifyIcon();
        readonly Icon graphic = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly ToolStripMenuItem status = new ToolStripMenuItem();
        readonly ToolStripMenuItem snap = new ToolStripMenuItem("立即截图");
        readonly ToolStripMenuItem startup = new ToolStripMenuItem("开机自动启动");
        readonly Hotkey key = new Hotkey();
        readonly Timer delay = new Timer();
        Snip overlay;
        bool started;
        static string HelpText = "微信运行时，本程序会暂停截图，让出 Alt+A。微信完全退出后自动恢复。登录界面和最小化到托盘也算运行中。\r\n\r\n"
            + "勾选“开机自动启动”后，程序会在你登录 Windows 时静默启动。选择“退出截图”只会结束本次运行。\r\n\r\n"
            + "拖动框选，或单击选中窗口。拖动边框上的白点可调整大小。选好后可以画框、画箭头、写字或打马赛克。\r\n\r\n"
            + "双击选区、回车或 Ctrl+C 复制，Ctrl+S 另存为，Ctrl+T 贴图。Ctrl+Z 撤销，Ctrl+Y 重做。Esc 取消。\r\n\r\n"
            + "右击贴图可查看操作。截图仅在本机处理，退出程序不会修改微信设置。";

        internal Tray(bool silent) {
            status.Enabled = false;
            menu.Items.Add(status);
            menu.Items.Add(new ToolStripSeparator());
            snap.Click += delegate { Later(180); };
            menu.Items.Add(snap);
            menu.Items.Add(startup);
            menu.Opening += delegate {
                try { startup.Checked = AutoStart.Enabled; startup.Enabled = true; }
                catch { startup.Enabled = false; }
            };
            startup.Click += delegate {
                try { AutoStart.Set(!AutoStart.Enabled); startup.Checked = AutoStart.Enabled; }
                catch (Exception ex) { MessageBox.Show("无法修改启动项。\r\n" + ex.Message, "截图"); }
            };
            menu.Items.Add("使用说明", null, delegate { MessageBox.Show(HelpText, "截图  ·  使用说明"); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出截图", null, delegate { ExitThread(); });
            icon.Icon = graphic;
            icon.ContextMenuStrip = menu;
            icon.MouseDoubleClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Later(180); };
            key.Changed += UpdateStatus;
            key.Pressed += delegate { Later(1); };
            delay.Tick += delegate { delay.Stop(); Open(); };
            key.Start();
            UpdateStatus();
            icon.Visible = true;
            started = true;
            if (!silent) Notify(key.WeChatRunning ? "微信正在运行，本程序已暂停。微信完全退出后自动恢复。" :
                key.Registered ? "按 Alt+A 开始截图。双击选区复制，Esc 取消。" : "Alt+A 暂不可用。双击托盘图标也能截图。");
        }
        void Later(int ms) {
            if (overlay != null || delay.Enabled || !key.CanCapture()) return;
            delay.Interval = ms;
            delay.Start();
        }
        void Notify(string message) { icon.ShowBalloonTip(2500, "截图", message, ToolTipIcon.Info); }
        void UpdateStatus() {
            snap.Enabled = !key.WeChatRunning;
            if (key.WeChatRunning) delay.Stop();
            string text = key.WeChatRunning ? "微信运行中，已让出 Alt+A" : key.Registered ? "Alt+A 截图已就绪" : "暂时无法使用 Alt+A，正在重试";
            if (status.Text == text) return;
            status.Text = text;
            icon.Text = "截图  ·  " + text;
            if (started && !key.WeChatRunning && !key.Registered) Notify("暂时无法注册 Alt+A。可双击托盘图标截图。");
        }
        void Open() {
            if (overlay != null || !key.CanCapture()) return;
            try {
                overlay = Snip.CaptureNow();
                overlay.FormClosed += delegate { overlay = null; };
                overlay.Show();
                Program.SetForegroundWindow(overlay.Handle);
                overlay.Activate();
            } catch (Exception ex) {
                if (overlay != null) overlay.Dispose();
                overlay = null;
                MessageBox.Show("未能打开截图。请重试，或按 Win+Shift+S 使用系统截图。\r\n" + ex.Message, "截图");
            }
        }
        protected override void Dispose(bool disposing) {
            if (disposing) {
                started = false;
                delay.Dispose();
                key.Dispose();
                if (overlay != null) overlay.Dispose();
                icon.Visible = false;
                icon.Dispose(); menu.Dispose(); graphic.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class Images {
        internal static bool Copy(IWin32Window owner, Bitmap picture) {
            try {
                var data = new DataObject();
                data.SetImage(picture);
                using (var png = new MemoryStream()) {
                    picture.Save(png, ImageFormat.Png);
                    png.Position = 0;
                    data.SetData("PNG", false, png);
                    Clipboard.SetDataObject(data, true, 8, 55);
                }
                return true;
            } catch (Exception ex) {
                MessageBox.Show(owner, "无法复制，请重试或按 Ctrl+S 保存图片。\r\n" + ex.Message, "截图");
                return false;
            }
        }
        internal static bool Save(IWin32Window owner, Bitmap picture) {
            using (var file = new SaveFileDialog()) {
                file.Filter = "PNG 图片|*.png|JPEG 图片|*.jpg;*.jpeg";
                file.FileName = "截图_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                file.AddExtension = true;
                file.RestoreDirectory = true;
                if (file.ShowDialog(owner) != DialogResult.OK) return false;
                try {
                    string ext = Path.GetExtension(file.FileName).ToLowerInvariant();
                    picture.Save(file.FileName, ext == ".jpg" || ext == ".jpeg" ? ImageFormat.Jpeg : ImageFormat.Png);
                    return true;
                } catch (Exception ex) {
                    MessageBox.Show(owner, "未能保存图片。\r\n" + ex.Message, "截图");
                    return false;
                }
            }
        }
    }
}
