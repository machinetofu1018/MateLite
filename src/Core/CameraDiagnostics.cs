using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MateLite.Core {
    // VTS has its own log and lifetime. A matching preview size says nothing about the camera.
    public sealed class CameraEvidence {
        public string LogStarted = "";
        public string Requested = "";
        public string Unmatched = "";
        public string FinalInput = "";
        public bool IsCurrentSession;
        public bool Stopped;

        public string Describe() {
            string source = IsCurrentSession ? "本次 VTS" : "VTS 日志 " + LogStarted;
            string result = FinalInput != "" ? "NVIDIA Broadcast " + FinalInput : "尚未确认最终输入";
            return source + " · " + result + (Stopped ? " · 已停止" : "") +
                (Unmatched == "" ? "" : " · 曾未匹配 " + Unmatched);
        }
    }

    internal sealed class CameraDiagnostics {
        static readonly Regex Request = new Regex(
            @"^\[\d\d:\d\d:\d\d\] \[WebcamManager\] Looking for webcam with parameters: .+, (\d{2,5})\s*x\s*(\d{2,5}), (\d{1,3}), ([A-Za-z0-9]{1,12})\s*$");
        static readonly Regex Final = new Regex(
            @"^\[\d\d:\d\d:\d\d\] \[NVIDIA-Broadcast\] \[Remote-Log\]: Final camera configuration: (\d{2,5})x(\d{2,5}) (\d{1,3})\s*$");
        string directory, path;
        long length;
        DateTime modified;
        CameraEvidence last;

        internal CameraEvidence Read() {
            if (AppPaths.IsIsolatedRoot) return null;
            try {
                if (string.IsNullOrEmpty(directory)) {
                    string root = AppPaths.FindVtsStreamingAssets();
                    if (string.IsNullOrEmpty(root)) return null;
                    directory = Path.Combine(root, "Logs");
                }
                var info = new DirectoryInfo(directory).EnumerateFiles("application_log_*.txt")
                    .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0)
                    .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                DateTime started;
                if (info == null || !DateTime.TryParseExact(Path.GetFileNameWithoutExtension(info.Name),
                    "'application_log_'d_M_yyyy-H_m_s", CultureInfo.InvariantCulture, DateTimeStyles.None, out started)) return null;
                if (info.FullName != path || info.LastWriteTimeUtc != modified || info.Length != length) {
                    using (var file = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                        // Read only a bounded tail. Ignore unfinished lines and any leading fragment.
                        int count = (int)Math.Min(file.Length, 512 * 1024);
                        file.Position = file.Length - count;
                        bool partial = file.Position != 0;
                        byte[] buffer = new byte[count];
                        int read = file.Read(buffer, 0, count);
                        if (read != count || read == 0) return null;
                        int end = Array.LastIndexOf(buffer, (byte)10, read - 1, read);
                        int begin = partial ? Array.IndexOf(buffer, (byte)10, 0, read) + 1 : 0;
                        if (end < begin) return null;
                        last = Parse(Encoding.UTF8.GetString(buffer, begin, end - begin));
                    }
                    path = info.FullName;
                    modified = info.LastWriteTimeUtc;
                    length = info.Length;
                }
                if (last == null) return null;
                return new CameraEvidence {
                    LogStarted = started.ToString("MM-dd HH:mm:ss"), IsCurrentSession = CurrentSession(started),
                    Requested = last.Requested, Unmatched = last.Unmatched, FinalInput = last.FinalInput, Stopped = last.Stopped
                };
            } catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        static bool CurrentSession(DateTime started) {
            var processes = Process.GetProcessesByName("VTube Studio");
            try {
                using (var self = Process.GetCurrentProcess()) {
                    return processes.Any(p => p.SessionId == self.SessionId && !p.HasExited &&
                        Math.Abs((started - p.StartTime).TotalSeconds) < 30);
                }
            } catch { return false; }
            finally { foreach (var process in processes) process.Dispose(); }
        }

        internal static CameraEvidence Parse(string text) {
            var state = new CameraEvidence();
            string pending = null;
            using (var reader = new StringReader(text)) {
                string row;
                while ((row = reader.ReadLine()) != null) {
                    if (row.Length > 1024) continue;
                    if (row.Contains("[WebcamManager] Looking for webcam with parameters:")) {
                        var m = Request.Match(row);
                        pending = null;
                        state.FinalInput = "";
                        if (m.Success) {
                            state.Requested = pending = Format(m) + " " + m.Groups[4].Value;
                            state.Stopped = false;
                        }
                    } else if (row.Contains("[WebcamManager] Found webcam:")) {
                        if (pending != null && row.EndsWith("found capability: -1", StringComparison.Ordinal))
                            state.Unmatched = pending;
                        pending = null;
                    } else if (row.Contains("Final camera configuration:")) {
                        var m = Final.Match(row);
                        if (m.Success) { state.FinalInput = Format(m); state.Stopped = false; }
                    } else if (row.Contains("[NVIDIA-Broadcast] Stopping UDP tracking") ||
                               row.Contains("[NVIDIA-Broadcast] Tracker has exited")) state.Stopped = true;
                }
            }
            return state.FinalInput == "" && state.Requested == "" ? null : state;
        }

        static string Format(Match m) {
            return m.Groups[1].Value + "×" + m.Groups[2].Value + " @ " + m.Groups[3].Value + " FPS";
        }
    }
}
