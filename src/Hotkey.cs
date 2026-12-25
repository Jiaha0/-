using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuickSnip
{
    // Construct, start and dispose on the same WinForms thread.
    internal sealed class Hotkey : IDisposable
    {
        private const int Id = 0x51A, WmHotkey = 0x0312;
        private const uint Modifiers = 0x4001; // MOD_NOREPEAT | MOD_ALT
        private const uint Key = 0x41;
        private readonly int session;
        private readonly Timer timer = new Timer();
        private Sink sink;
        private bool disposed;
        private const int BufferBytes = 131072;
        private IntPtr buffer;
        private bool fastCheck = IntPtr.Size == 8;

        internal bool Registered { get; private set; }
        internal bool WeChatRunning { get; private set; }
        internal event Action Pressed;
        internal event Action Changed;

        internal Hotkey()
        {
            using (Process self = Process.GetCurrentProcess()) session = self.SessionId;
            timer.Tick += delegate { Refresh(); };
        }

        internal void Start()
        {
            if (disposed) throw new ObjectDisposedException("Hotkey");
            if (sink != null) return;
            sink = new Sink(this);
            Refresh();
            if (!disposed) timer.Start();
        }

        // Check at both the request and the capture boundary, including tray actions.
        internal bool CanCapture()
        {
            if (disposed || sink == null) return false;
            Refresh();
            return !disposed && !WeChatRunning;
        }

        private void Refresh()
        {
            if (disposed) return;
            bool before = Registered;
            bool wasRunning = WeChatRunning;
            WeChatRunning = FindWeChat();
            if (WeChatRunning)
            {
                if (Registered) UnregisterHotKey(sink.Handle, Id);
                Registered = false;
            }
            else if (!Registered)
            {
                // A failed registration belongs to another app. Never unregister its key.
                Registered = RegisterHotKey(sink.Handle, Id, Modifiers, Key);
            }
            // Check more often while holding Alt+A, so a starting client gets it back quickly.
            timer.Interval = Registered ? (fastCheck ? 32 : 150) : 500;
            if (before != Registered || wasRunning != WeChatRunning)
            {
                Action changed = Changed;
                if (changed != null) changed();
            }
        }

        private bool FindWeChat()
        {
            // Recent x64 Windows 11 builds support a compact snapshot without thread data.
            // On older builds or a layout change, fall back to the standard WTS API.
            if (fastCheck)
            {
                try
                {
                    bool? result = BasicCheck();
                    if (result.HasValue) return result.Value;
                }
                catch (EntryPointNotFoundException) { }
                fastCheck = false;
            }
            IntPtr entries;
            int count;
            if (!WTSEnumerateProcessesW(IntPtr.Zero, 0, 1, out entries, out count))
                return ByName("Weixin") || ByName("WeChat");
            try
            {
                // WTS_PROCESS_INFO contains two DWORDs and two pointers. Avoid allocating
                // copies of all the process names on each check.
                int stride = 8 + 2 * IntPtr.Size;
                for (int index = 0; index < count; index++)
                {
                    int offset = index * stride;
                    if (Marshal.ReadInt32(entries, offset) != session) continue;
                    IntPtr name = Marshal.ReadIntPtr(entries, offset + 8);
                    if (name == IntPtr.Zero) continue;
                    int first = Marshal.ReadInt16(name);
                    if (first != 'W' && first != 'w') continue;
                    string image = Marshal.PtrToStringUni(name);
                    if (String.Equals(image, "Weixin.exe", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(image, "WeChat.exe", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }
            finally { WTSFreeMemory(entries); }
        }

        private bool? BasicCheck()
        {
            const int SystemBasicProcessInformation = 252;
            const int RowBytes = 48; // x64 SYSTEM_BASICPROCESS_INFORMATION
            if (buffer == IntPtr.Zero) buffer = Marshal.AllocHGlobal(BufferBytes);
            int bytes;
            if (NtQuerySystemInformation(SystemBasicProcessInformation, buffer, BufferBytes, out bytes) != 0
                || bytes < RowBytes || bytes > BufferBytes) return null;
            int offset = 0;
            while (offset <= bytes - RowBytes)
            {
                int step = Marshal.ReadInt32(buffer, offset);
                int length = (ushort)Marshal.ReadInt16(buffer, offset + 32);
                if (length != 0)
                {
                    IntPtr chars = Marshal.ReadIntPtr(buffer, offset + 40);
                    long start = chars.ToInt64() - buffer.ToInt64();
                    if (start < 0 || start > bytes - length || (length & 1) != 0) return null;
                    int first = Marshal.ReadInt16(chars);
                    if (first == 'W' || first == 'w')
                    {
                        string image = Marshal.PtrToStringUni(chars, length / 2);
                        if (String.Equals(image, "Weixin.exe", StringComparison.OrdinalIgnoreCase) ||
                            String.Equals(image, "WeChat.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            int id = Marshal.ReadInt32(buffer, offset + 8), sid;
                            if (ProcessIdToSessionId(id, out sid) && sid == session) return true;
                        }
                    }
                }
                if (step == 0) return false;
                if (step < RowBytes || step > bytes - offset) return null;
                offset += step;
            }
            return null;
        }

        private bool ByName(string name)
        {
            try
            {
                Process[] matches = Process.GetProcessesByName(name);
                try
                {
                    foreach (Process p in matches)
                        if (p.SessionId == session) return true;
                }
                finally { foreach (Process p in matches) p.Dispose(); }
                return false;
            }
            catch (InvalidOperationException) { return true; }
            catch (System.ComponentModel.Win32Exception) { return true; }
        }

        private void OnHotkey()
        {
            if (disposed || !Registered) return;
            Refresh(); // Discard any stale or queued message during a handover.
            Action pressed = Pressed;
            if (!disposed && Registered && pressed != null) pressed();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Dispose();
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            if (sink != null)
            {
                if (Registered) UnregisterHotKey(sink.Handle, Id);
                Registered = false;
                sink.DestroyHandle();
                sink = null;
            }
        }

        private sealed class Sink : NativeWindow
        {
            private readonly Hotkey owner;
            internal Sink(Hotkey owner)
            {
                this.owner = owner;
                CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WmHotkey && m.WParam == new IntPtr(Id))
                {
                    owner.OnHotkey();
                    return;
                }
                base.WndProc(ref m);
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("wtsapi32.dll", ExactSpelling = true)]
        private static extern bool WTSEnumerateProcessesW(IntPtr server, int reserved, int version,
            out IntPtr entries, out int count);
        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr entries);
        [DllImport("ntdll.dll", ExactSpelling = true)]
        private static extern int NtQuerySystemInformation(int kind, IntPtr data, int capacity, out int bytes);
        [DllImport("kernel32.dll")]
        private static extern bool ProcessIdToSessionId(int process, out int session);
    }
}
