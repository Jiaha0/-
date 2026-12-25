using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace QuickSnip
{
    // Stand-ins for the dependencies used by Tray. No UI, screen or registry access.
    internal static class AutoStart
    {
        internal static bool Enabled { get { return false; } }
        internal static bool Attempted;
        internal static void Set(bool enabled) { Attempted = true; }
    }

    internal static class Program
    {
        internal static void SetForegroundWindow(IntPtr handle) { }
    }

    internal static class MessageBox
    {
        internal static void Show(string message, string title) { throw new Exception(message); }
    }

    internal sealed class NotifyIcon : IDisposable
    {
        internal Icon Icon { get; set; }
        internal string Text { get; set; }
        internal bool Visible { get; set; }
        internal ContextMenuStrip ContextMenuStrip { get; set; }
        internal event MouseEventHandler MouseDoubleClick;
        internal static int Notifications;
        internal void DoubleClick()
        {
            MouseDoubleClick(this, new MouseEventArgs(MouseButtons.Left, 2, 0, 0, 0));
        }
        internal void ShowBalloonTip(int ms, string title, string text, ToolTipIcon icon) { Notifications++; }
        public void Dispose() { }
    }

    internal sealed class Snip : IDisposable
    {
        internal static int Count;
        internal static Snip CaptureNow() { Count++; return new Snip(); }
        internal event Action FormClosed;
        internal IntPtr Handle { get { return IntPtr.Zero; } }
        internal bool IsDisposed { get; private set; }
        internal void Show() { }
        internal void Activate() { }
        internal void Close() { Dispose(); FormClosed(); }
        public void Dispose() { IsDisposed = true; }
    }

    // Each peer is a copy of this executable, waiting for its own shutdown event.
    internal sealed class Peer : IDisposable
    {
        private readonly EventWaitHandle signal;
        private readonly Process process;
        internal Peer(string image)
        {
            string name = @"Local\QuickSnipPause_" + Guid.NewGuid().ToString("N");
            signal = new EventWaitHandle(false, EventResetMode.ManualReset, name);
            process = Process.Start(new ProcessStartInfo(image, "--peer " + name) {
                UseShellExecute = false, CreateNoWindow = true
            });
        }
        public void Dispose()
        {
            using (signal)
            using (process)
            {
                signal.Set();
                if (!process.WaitForExit(5000) || process.ExitCode != 0)
                    throw new Exception("Test peer did not stop cleanly.");
            }
        }
    }

    internal static class PauseTests
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr win, int id, uint flags, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr win, int id);
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static int passed;

        static T Field<T>(Tray tray, string name)
        {
            return (T)typeof(Tray).GetField(name, Private).GetValue(tray);
        }

        static void Call(object instance, string name, params object[] args)
        {
            instance.GetType().GetMethod(name, Private).Invoke(instance, args);
        }

        static bool Available()
        {
            bool held = RegisterHotKey(IntPtr.Zero, 0x532, 0x4007, 0x86);
            if (held && !UnregisterHotKey(IntPtr.Zero, 0x532))
                throw new Exception("Cannot release test shortcut.");
            return held;
        }

        static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception("FAIL " + label);
            Console.WriteLine("PASS " + (++passed) + " " + label);
        }

        static void Pump(int ms, Func<bool> done = null)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < ms && (done == null || !done()))
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
        }

        static void Wait(Func<bool> done, string label)
        {
            Pump(4500, done);
            Check(done(), label);
        }

        static void CheckPaused(Tray tray, int count)
        {
            var timer = Field<Timer>(tray, "delay");
            var key = Field<Hotkey>(tray, "key");
            var snap = Field<ToolStripMenuItem>(tray, "snap");
            Check(!key.Registered && key.WeChatRunning && Available(), "OS shortcut released");
            Check(!timer.Enabled, "no pending timer");
            Check(!snap.Enabled, "tray capture command disabled");
            snap.PerformClick();
            Field<NotifyIcon>(tray, "icon").DoubleClick();
            Call(tray, "Later", 1);
            Call(key, "OnHotkey");
            Check(!timer.Enabled, "blocked tray actions and stale requests");
            Call(tray, "Open");
            Pump(260);
            Check(Snip.Count == count, "no new capture while paused");
        }

        static void Run(string first, string second)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            Check((uint)typeof(Hotkey).GetField("Modifiers", flags).GetRawConstantValue() == 0x4007 &&
                  (uint)typeof(Hotkey).GetField("Key", flags).GetRawConstantValue() == 0x86,
                  "isolated test shortcut");
            Check(Available(), "Ctrl+Alt+Shift+F23 available");
            using (var tray = new Tray(true))
            {
                var key = Field<Hotkey>(tray, "key");
                var delay = Field<Timer>(tray, "delay");
                var snap = Field<ToolStripMenuItem>(tray, "snap");
                Check(NotifyIcon.Notifications == 0, "silent startup");
                Check(key.Registered && !key.WeChatRunning && !Available(), "shortcut registered");
                Check(snap.Enabled, "tray initially enabled");
                Call(tray, "Later", 1500);
                Check(delay.Enabled, "capture scheduled");
                using (new Peer(first))
                {
                    Wait(() => key.WeChatRunning, "first peer detected");
                    CheckPaused(tray, 0);
                    using (new Peer(second))
                    {
                        Pump(540);
                        CheckPaused(tray, 0);
                    }
                    Pump(540);
                    Check(key.WeChatRunning && !key.Registered, "pause while one peer remains");
                }
                Wait(() => key.Registered && !key.WeChatRunning, "resume after final peer exit");
                Check(snap.Enabled && !Available(), "tray and shortcut restored");
                Check(!delay.Enabled && Snip.Count == 0, "cancelled request did not reappear");

                // Deliberately enter the callback before the next periodic presence check.
                using (new Peer(second))
                {
                    Call(tray, "Open");
                    Check(Snip.Count == 0, "last-moment presence check");
                    Wait(() => key.WeChatRunning, "second peer detected independently");
                    CheckPaused(tray, 0);
                }
                Wait(() => key.Registered, "shortcut restored again");
                Field<NotifyIcon>(tray, "icon").DoubleClick();
                Wait(() => Snip.Count == 1, "resumed double-click reached mock overlay");
                using (new Peer(first))
                {
                    Wait(() => key.WeChatRunning, "peer started while editing");
                    var existing = Field<Snip>(tray, "overlay");
                    Check(existing != null && !existing.IsDisposed, "ongoing edits preserved");
                    existing.Close();
                    CheckPaused(tray, 1);
                }
            }
            using (new Peer(second))
            using (var tray = new Tray(true)) CheckPaused(tray, 1);
            Check(Available(), "shutdown released test shortcut");
            Check(!AutoStart.Attempted, "no attempt to change startup settings");
            Console.WriteLine("All " + passed + " pause checks passed.");
        }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                if (args.Length != 2) throw new ArgumentException("Use Test-Pause.ps1.");
                if (args[0] == "--peer")
                {
                    using (var signal = EventWaitHandle.OpenExisting(args[1]))
                        return signal.WaitOne(30000) ? 0 : 2;
                }
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Run(args[0], args[1]);
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                return 1;
            }
        }
    }
}
