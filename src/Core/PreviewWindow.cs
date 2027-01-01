using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace MateLite.Core {
    // A button action, never a background watcher. Window state alone does not prove
    // that the SDK has hidden/cleared the preview. Check that evidence separately.
    internal sealed class PreviewWindow {
        internal sealed class Target {
            internal int Pid;
            internal long Birth;
            internal IntPtr Window;
            internal bool Minimized;

            internal bool Matches(Target other) {
                return other != null && Pid == other.Pid && Birth == other.Birth && Window == other.Window;
            }
        }

        readonly Func<Target> inspect;
        readonly Func<Target, bool, bool> request;
        readonly Func<Task> settle;
        volatile Target owned;
        int busy;

        internal PreviewWindow() : this(InspectDesktop, RequestWindow, () => Task.Delay(450)) { }

        internal PreviewWindow(Func<Target> inspect, Func<Target, bool, bool> request, Func<Task> settle) {
            this.inspect = inspect;
            this.request = request;
            this.settle = settle;
        }

        internal bool CanRestore { get { return owned != null; } }
        internal bool ChangeConfirmed { get; private set; }
        internal Task<string> MinimizeAsync() { return ChangeAsync(false); }
        internal Task<string> RestoreAsync() { return ChangeAsync(true); }

        async Task<string> ChangeAsync(bool restore) {
            if (Interlocked.Exchange(ref busy, 1) != 0) return "正在核对伴侣窗口，请稍候。";
            ChangeConfirmed = false;
            try {
                if (restore && owned == null) return "没有由轻跑最小化的伴侣窗口。";
                var current = await Task.Run(inspect).ConfigureAwait(false);
                if (current == null || !current.Minimized || !current.Matches(owned)) owned = null;
                if (restore && owned == null) return "原窗口状态已变，请手动查看伴侣。";
                if (current == null) return "无法确认伴侣主窗口，请手动最小化。";
                if (!restore && current.Minimized) return "伴侣已处于最小化状态。";
                if (!request(current, restore)) return "窗口请求未成功，请手动操作伴侣。";
                await settle().ConfigureAwait(false);
                var after = await Task.Run(inspect).ConfigureAwait(false);
                if (!current.Matches(after)) {
                    owned = null;
                    return "无法复核原窗口，请手动查看伴侣。";
                }
                if (after.Minimized == restore) return "窗口状态尚未改变，请手动查看伴侣。";
                owned = restore ? null : after;
                ChangeConfirmed = true;
                return restore ? "已还原伴侣窗口。" : "已最小化伴侣窗口。";
            } catch {
                owned = null;
                return "无法核验窗口状态，请手动操作伴侣。";
            } finally {
                Interlocked.Exchange(ref busy, 0);
            }
        }

        // Several Electron windows have identical titles, classes and even PIDs.
        // Accept only the HWND declared by the desktop client at SDK initialization.
        internal static bool TryReadHeader(string text, out int pid, out IntPtr window, out DateTime time) {
            pid = 0;
            window = IntPtr.Zero;
            time = default(DateTime);
            var match = Regex.Match(text, @"(?m)^\[([0-9]+):[0-9]+:([0-9/:.\-]+):INFO\] Initialize: *\r?\n" +
                @"work_directory: [^\r\n]*\r?\nresource_directory: [^\r\n]*\r?\nhwnd: (\d+) *\r?\n");
            long value;
            if (!match.Success || !text.StartsWith("[" + match.Groups[1].Value + ":", StringComparison.Ordinal) ||
                !int.TryParse(match.Groups[1].Value, out pid) || pid <= 0 ||
                !long.TryParse(match.Groups[3].Value, out value) || value <= 0 || value > uint.MaxValue ||
                !DateTime.TryParseExact(match.Groups[2].Value, "yyyy-MM-dd/HH:mm:ss.fff",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out time)) return false;
            window = new IntPtr(value);
            return true;
        }

        static Target InspectDesktop() {
            if (AppPaths.IsIsolatedRoot) return null;
            var folder = new DirectoryInfo(Path.Combine(AppPaths.MateAppData, "logs"));
            var file = folder.EnumerateFiles("*-client.txt").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (file == null || AppPaths.HasReparsePointInPath(file.FullName)) return null;
            int pid;
            IntPtr window;
            DateTime initialized;
            using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8)) {
                var header = new char[8192];
                int count = reader.ReadBlock(header, 0, header.Length);
                if (!TryReadHeader(new string(header, 0, count), out pid, out window, out initialized)) return null;
            }
            int session;
            using (var self = Process.GetCurrentProcess())
                if (!ProcessIdToSessionId(pid, out session) || session != self.SessionId) return null;
            string exe = AppPaths.FindMateExe();
            if (!string.Equals(Path.GetFileName(exe), "直播伴侣.exe", StringComparison.OrdinalIgnoreCase) ||
                AppPaths.HasReparsePointInPath(exe)) return null;
            const uint QueryLimitedInformation = 0x1000;
            using (var process = OpenProcess(QueryLimitedInformation, false, pid)) {
                long birth, exit, kernel, user;
                uint code;
                var path = new StringBuilder(1024);
                int length = path.Capacity;
                if (process.IsInvalid || !QueryFullProcessImageName(process, 0, path, ref length) ||
                    !string.Equals(path.ToString(), exe, StringComparison.OrdinalIgnoreCase) ||
                    !GetProcessTimes(process, out birth, out exit, out kernel, out user) ||
                    !GetExitCodeProcess(process, out code) || code != 259 ||
                    DateTime.FromFileTime(birth) > initialized || initialized > DateTime.Now ||
                    !IsMainWindow(window, pid)) return null;
                return new Target { Pid = pid, Window = window, Birth = birth, Minimized = IsIconic(window) };
            }
        }

        static bool IsMainWindow(IntPtr window, int pid) {
            const int Owner = 4, Root = 2;
            int actual;
            if (GetWindowThreadProcessId(window, out actual) == 0 || actual != pid || !IsWindowVisible(window) ||
                !IsWindowEnabled(window) || GetAncestor(window, Root) != window || GetWindow(window, Owner) != IntPtr.Zero)
                return false;
            var name = new StringBuilder(128);
            if (GetClassName(window, name, name.Capacity) == 0 || name.ToString() != "Chrome_WidgetWin_1") return false;
            if (GetWindowText(window, name, name.Capacity) == 0) return false;
            return name.ToString() == "直播伴侣" || name.ToString() == "抖音直播伴侣";
        }

        static bool RequestWindow(Target target, bool restore) {
            const int ShowMinNoActive = 7, Restore = 9;
            return !AppPaths.IsIsolatedRoot && IsMainWindow(target.Window, target.Pid) &&
                IsIconic(target.Window) == restore && ShowWindowAsync(target.Window, restore ? Restore : ShowMinNoActive);
        }

        [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
        [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(int pid, out int session);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder name, ref int length);
        [DllImport("kernel32.dll")]
        static extern bool GetProcessTimes(SafeProcessHandle process, out long birth, out long exit, out long kernel, out long user);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, int command);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int length);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
    }
}
