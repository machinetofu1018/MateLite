using System;
using System.Threading.Tasks;
using MateLite.Core;

namespace MateLite.Tests {
    internal static class PreviewWindowTests {
        static void Check(bool condition, string message) {
            if (!condition) throw new Exception("Preview: " + message);
        }

        internal static string Run() {
            int pid;
            IntPtr window;
            DateTime time;
            const string header = "[123:45:2026-12-30/20:45:34.005:INFO] init mediasdk log reporter beg\r\n" +
                "[123:45:2026-12-30/20:45:34.021:INFO] Initialize: \r\n" +
                "work_directory: \"lib\"\r\nresource_directory: \"resource\"\r\nhwnd: 5678\r\nfps: 60\r\n";
            Check(PreviewWindow.TryReadHeader(header + "hwnd: 9999\r\n", out pid, out window, out time) &&
                pid == 123 && window.ToInt64() == 5678 && time.Millisecond == 21, "only SDK initialize HWND");
            foreach (var invalid in new[] { "hwnd: 1234\n", "[456:45:log]\n" + header, header.Replace("5678", "0"),
                header.Replace("5678", "4294967296"), header.Replace("Initialize:", "EnumWindows:") })
                Check(!PreviewWindow.TryReadHeader(invalid, out pid, out window, out time), "reject unrelated or stale log");

            int reads = 0, requests = 0, processId = 123;
            long birth = 1, hwnd = 5678;
            bool available = false, minimized = false, denied = false, ignored = false;
            var preview = new PreviewWindow(() => {
                reads++;
                return available ? new PreviewWindow.Target {
                    Pid = processId, Birth = birth, Window = new IntPtr(hwnd), Minimized = minimized
                } : null;
            }, (target, restore) => {
                requests++;
                if (denied) return false;
                if (!ignored) minimized = !restore;
                return true;
            }, () => Task.FromResult(0));
            Func<string> hide = () => preview.MinimizeAsync().GetAwaiter().GetResult();
            Func<string> show = () => preview.RestoreAsync().GetAwaiter().GetResult();
            Check(!preview.CanRestore && reads == 0, "no work before click");
            hide();
            available = true;
            minimized = true;
            hide();
            show();
            Check(requests == 0 && !preview.CanRestore, "never own unknown or already minimized windows");
            var old = new PipelineSnapshot { HasLog = true, SessionPid = 222, DisplayEventLine = 12,
                DisplayAccepted = true, DisplayShown = false, DisplayCleared = true };
            minimized = false;
            denied = true;
            hide();
            var failed = CapturePlan.Build(null, old, "r5apex_dx12", false);
            failed.VerifyNewDisplay(old, old, false, preview.ChangeConfirmed);
            Check(!failed.Cleared, "denied minimize cannot reuse a previous clear receipt");
            var concurrent = CapturePlan.Build(null, old, "r5apex_dx12", false);
            concurrent.VerifyNewDisplay(new PipelineSnapshot { SessionPid = 222, DisplayEventLine = 11 },
                old, false, preview.ChangeConfirmed);
            Check(!concurrent.Cleared, "a coincident SDK event cannot override a denied window request");
            denied = false;
            ignored = true;
            hide();
            Check(!preview.CanRestore && requests == 2, "posting alone cannot establish success");
            ignored = false;
            Check(hide().Contains("已最小化") && minimized && preview.CanRestore && preview.ChangeConfirmed, "confirmed minimize");
            hide();
            denied = true;
            show();
            Check(preview.CanRestore && !preview.ChangeConfirmed && requests == 4, "retain ownership on denied restore");
            denied = false;
            Check(show().Contains("已还原") && !minimized && !preview.CanRestore && preview.ChangeConfirmed && requests == 5, "restore once");
            foreach (Action change in new Action[] { () => processId++, () => birth++, () => hwnd++, () => minimized = false }) {
                minimized = false;
                hide();
                change();
                int count = requests;
                show();
                Check(requests == count && !preview.CanRestore, "do not restore a replaced or manually restored window");
            }
            return "Preview window: SDK HWND, click-only minimize, PID/birth checks, restore ownership OK";
        }
    }
}
