using System;
using System.Windows;
using System.Windows.Interop;
using MateLite.UI;

namespace MateLite.Tests {
    public static class HotkeyTests {
        static void Check(bool ok, string name) {
            if (!ok) throw new Exception("Hotkey: " + name);
        }

        public static string Run(MainWindow win) {
            var source = PresentationSource.FromVisual(win) as HwndSource;
            Check(!win.HasBenchmarkHotkey && source != null && source.Handle != IntPtr.Zero, "no desktop shortcut in --test");
            int id = 0, calls = 0, removals = 0;
            Func<IntPtr, int, uint, uint, int> register = (window, token, mods, vk) => {
                Check(window == source.Handle && mods == 0x4003 && vk == 0x78, "Ctrl + Alt + F9 with MOD_NOREPEAT");
                id = token;
                return 0;
            };
            Func<IntPtr, int, bool> release = (window, token) => {
                Check(window == source.Handle && token == id, "unregister matching window and id");
                removals++;
                return true;
            };
            Action toggle = () => calls++;
            bool handled = false;
            var keys = new IntPtr(0x00780003);
            using (var hk = new BenchmarkHotkey(source, toggle, register, release)) {
                Check(hk.Active && hk.Text == BenchmarkHotkey.Hint, "active hint");
                hk.OnMessage(source.Handle, 0x0312, new IntPtr(id + 1), keys, ref handled);
                hk.OnMessage(source.Handle, 0x0312, new IntPtr(id), IntPtr.Zero, ref handled);
                Check(!handled && calls == 0, "unrelated messages");
                hk.OnMessage(source.Handle, 0x0312, new IntPtr(id), keys, ref handled);
                Check(handled && calls == 1, "start");
                handled = false;
                hk.OnMessage(source.Handle, 0x0312, new IntPtr(id), keys, ref handled);
                Check(handled && calls == 2, "stop");
                hk.Dispose();
                handled = false;
                hk.OnMessage(source.Handle, 0x0312, new IntPtr(id), keys, ref handled);
                Check(!handled && calls == 2 && !hk.Active, "disabled");
            }
            using (var busy = new BenchmarkHotkey(source, toggle, (window, token, mods, vk) => 1409, release))
                Check(!busy.Active && busy.Text.Contains("已占用"), "shortcut conflict");
            Check(removals == 1, "only release a successful registration once");
            return "Benchmark hotkey dispatch, simulated registration, conflict and release OK";
        }
    }
}
