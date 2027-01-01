using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace MateLite.UI {
    // Window-scoped registration. A hidden or minimized WPF window keeps its HWND.
    internal sealed class BenchmarkHotkey : IDisposable {
        const int Id = 0x4D69, WmHotkey = 0x0312;
        const uint AltCtrl = 0x0001 | 0x0002, NoRepeat = 0x4000, F9 = 0x78;
        internal const string Shortcut = "Ctrl + Alt + F9";
        internal const string Hint = Shortcut + " 开始 / 停止";

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hwnd, int id);

        static int Register(IntPtr hwnd, int id, uint mods, uint key) {
            if (RegisterHotKey(hwnd, id, mods, key)) return 0;
            int error = Marshal.GetLastWin32Error();
            return error == 0 ? -1 : error;
        }

        readonly HwndSource source;
        readonly Action toggle;
        readonly Func<IntPtr, int, bool> release;
        internal bool Active { get; private set; }
        internal string Text { get; private set; }

        internal BenchmarkHotkey(HwndSource source, Action toggle)
            : this(source, toggle, Register, UnregisterHotKey) { }

        // Tests exercise actual message dispatch without acquiring a global shortcut.
        internal BenchmarkHotkey(HwndSource source, Action toggle, Func<IntPtr, int, uint, uint, int> register,
            Func<IntPtr, int, bool> release) {
            this.source = source;
            this.toggle = toggle;
            this.release = release;
            int error = register(source.Handle, Id, AltCtrl | NoRepeat, F9);
            if (error != 0) {
                Text = Shortcut + (error == 1409 ? " 已占用，请用按钮" : " 不可用，请用按钮");
                return;
            }
            try {
                source.AddHook(OnMessage);
                Active = true;
                Text = Hint;
            } finally {
                if (!Active) release(source.Handle, Id);
            }
        }

        internal IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
            if (Active && msg == WmHotkey && hwnd == source.Handle && wParam.ToInt64() == Id &&
                (lParam.ToInt64() & 0xffff000fL) == ((F9 << 16) | AltCtrl)) {
                handled = true;
                toggle();
            }
            return IntPtr.Zero;
        }

        public void Dispose() {
            if (!Active) return;
            Active = false;
            if (source.IsDisposed) return;
            release(source.Handle, Id);
            source.RemoveHook(OnMessage);
        }
    }
}
