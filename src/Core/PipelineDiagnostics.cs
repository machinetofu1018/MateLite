using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace MateLite.Core {
    // Detached values only. Never write SDK log lines, paths or device identifiers to reports.
    public sealed class PipelineCapture {
        public string Executable = "", VisualId = "", Mode = "Unknown", Size = "", SourceKind = "";
        public int Pid, TimeoutSeconds, TimeoutCount, FallbackCount;
        public string TimeoutTime = "";
        public bool Closed, SharedTexture, StreamHdCreated, BrightEqCreated, ChromaKeyCreated;
        public int? CaptureFpsTarget;
        public bool? UsesCpuBuffer;
        public bool FirstFrameSeen;

        internal PipelineCapture Copy() { return (PipelineCapture)MemberwiseClone(); }

        internal string Describe(bool history) {
            if (Mode == "Uncertain" && !Closed) return "窗口关闭事件未标明来源 · 画面待复核";
            string state = Mode == "Game" ? (SharedTexture ? "游戏捕获 · 共享纹理" : "已切换游戏捕获")
                : Mode == "WGC" ? (Size == "" ? "WGC 会话 · 待确认画面" : "WGC 窗口捕获")
                : Mode == "Window" ? "窗口模式 · 接口待确认"
                : Mode == "Pending" ? "等待捕获结果" : "暂无捕获证据";
            if (TimeoutSeconds > 0) {
                state = (history || Closed ? "曾于 " : "") + TimeoutTime + " 超时 " + TimeoutSeconds + " 秒 · "
                    + (Mode == "WGC" ? (Size == "" ? "WGC 会话已建立" : "仍为 WGC") : "回退方式未知");
            }
            if (Closed && Mode == "Pending") state = "捕获结果未确认";
            return state + (Size == "" ? "" : " " + Size) + (Closed ? " · 已结束" : "")
                + (TimeoutCount > 0 && TimeoutSeconds == 0 ? " · 本会话曾超时 " + TimeoutCount + " 次" : "");
        }
    }

    public sealed class PipelineSnapshot {
        public CameraEvidence Camera;
        public bool HasLog, IsHistorical, IsCatchingUp, GameWarning, AudioWarning;
        public string StatusText = "暂无伴侣日志", LastLogTime = "";
        public int SessionPid;
        public PipelineCapture Game = new PipelineCapture(), Vts = new PipelineCapture();
        public string PreviewSize = "", TransitionSize = "";
        public bool? DisplayShown, DisplayAccepted, RecordingActive, LiveActive;
        public string LiveProtocol = "";
        public bool DisplayCleared, SpoutInputRequested;
        internal int DisplayEventLine;
        public int? DisplayAverage, OutputAverage;
        public string ProfileTime = "";
        public bool BmfInitialized, Audio192To48;
        public string LastResampleTime = "";
        public int OpenResamplingChannels;
        public string GameText = "暂无捕获证据", VtsText = "暂无捕获证据";
        public string PreviewText = "暂无预览记录", StreamText = "暂无滤镜记录", AudioText = "暂无采样率记录";
    }

    /// <summary>
    /// Incremental MediaSDK server log reader. The debug caller owns polling. Each read
    /// closes the file immediately and caps work, even on a large or malformed log.
    /// </summary>
    public sealed class PipelineDiagnostics {
        readonly CameraDiagnostics camera = new CameraDiagnostics();
        readonly string directory;
        readonly Func<int, DateTime, bool> isCurrent;
        readonly byte[] buffer = new byte[32768], line = new byte[8192], checkpoint = new byte[128];
        long offset;
        int used;
        string filename, target;
        DateTime created;
        Session session;

        public PipelineDiagnostics() : this(Path.Combine(AppPaths.IsIsolatedRoot ? AppPaths.LocalRoot : AppPaths.MateAppData, "logs"),
            null) { }

        internal PipelineDiagnostics(string logDirectory, Func<int, DateTime, bool> verifySession) {
            directory = logDirectory;
            isCurrent = verifySession;
        }

        // Process.StartTime and HasExited can request stronger rights than the
        // non-elevated UI has on an elevated MediaSDK. Query a single limited handle.
        const string ServerName = "MediaSDK_Server";
        const string Restricted = "进程查询受限";
        const uint QueryLimitedInformation = 0x1000;
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern SafeProcessHandle OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder name, ref int length);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetProcessTimes(SafeProcessHandle process, out long birth, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ProcessIdToSessionId(int pid, out int session);

        internal static string ProcessProblem(int pid, DateTime firstRecord, string expectedName) {
            try {
                using (var handle = OpenProcess(QueryLimitedInformation, false, pid)) {
                    if (handle.IsInvalid) return Marshal.GetLastWin32Error() == 5 ? Restricted : "进程不存在";
                    int session;
                    if (!ProcessIdToSessionId(pid, out session)) return Restricted;
                    using (var self = Process.GetCurrentProcess())
                        if (session != self.SessionId) return "不同登录会话";
                    var path = new StringBuilder(1024);
                    int length = path.Capacity;
                    if (!QueryFullProcessImageName(handle, 0, path, ref length)) return Restricted;
                    if (!string.Equals(Path.GetFileNameWithoutExtension(path.ToString()), expectedName,
                        StringComparison.OrdinalIgnoreCase)) return "进程名称不符";
                    long birth, exit, kernel, user;
                    uint code;
                    if (!GetProcessTimes(handle, out birth, out exit, out kernel, out user)
                        || !GetExitCodeProcess(handle, out code)) return Restricted;
                    if (code != 259) return "进程已退出";
                    return DateTime.FromFileTime(birth) <= firstRecord.AddSeconds(1) ? null : "进程已重启";
                }
            } catch { return "无法核验进程"; }
        }

        static bool ListedServer(int pid) {
            // No handle request here; the process enumeration contains the session ID.
            try {
                using (var self = Process.GetCurrentProcess()) {
                    var list = Process.GetProcessesByName(ServerName);
                    try { return list.Any(p => p.Id == pid && p.SessionId == self.SessionId); }
                    finally { foreach (var p in list) p.Dispose(); }
                }
            } catch { return false; }
        }

        public PipelineSnapshot Read(string gameProcess) {
            try {
                var info = new DirectoryInfo(directory).EnumerateFiles("*.txt")
                    .Where(f => !f.Name.EndsWith("-client.txt", StringComparison.OrdinalIgnoreCase)
                        && (f.Attributes & FileAttributes.ReparsePoint) == 0)
                    .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name).FirstOrDefault();
                if (info == null) return new PipelineSnapshot();
                string exe = (gameProcess ?? "").Trim();
                if (exe.Length > 0 && !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
                using (var input = new FileStream(info.FullName, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete)) {
                    if (info.FullName != filename || info.CreationTimeUtc != created || exe != target || !Continues(input)) {
                        filename = info.FullName;
                        created = info.CreationTimeUtc;
                        target = exe;
                        offset = used = 0;
                        session = new Session(exe);
                    }
                    input.Position = offset;
                    long limit = Math.Min(input.Length, offset + 8 * 1024 * 1024);
                    while (offset < limit) {
                        int n = input.Read(buffer, 0, (int)Math.Min(limit - offset, buffer.Length));
                        if (n == 0) break;
                        for (int i = 0; i < n; i++) {
                            byte b = buffer[i];
                            if (b == 10) {
                                if (used > 0 && used <= line.Length) {
                                    int length = line[used - 1] == 13 ? used - 1 : used;
                                    string record = Encoding.UTF8.GetString(line, 0, length);
                                    if (record.Length > 0 && record[0] == '\uFEFF') record = record.Substring(1);
                                    if (record.StartsWith("[", StringComparison.Ordinal) && record.EndsWith(" init mediasdk log reporter beg", StringComparison.Ordinal))
                                        session = new Session(target); // Server restart appended to the same file.
                                    session.Parse(record);
                                }
                                used = 0;
                            } else if (used < line.Length) line[used++] = b;
                            else used = line.Length + 1; // Skip oversized JSON, including partial writes.
                        }
                        int keep = Math.Min(n, checkpoint.Length);
                        Buffer.BlockCopy(checkpoint, keep, checkpoint, 0, checkpoint.Length - keep);
                        Buffer.BlockCopy(buffer, n - keep, checkpoint, checkpoint.Length - keep, keep);
                        offset += n;
                    }
                    return session.Snapshot(offset < input.Length, isCurrent);
                }
            } catch (DirectoryNotFoundException) { return new PipelineSnapshot(); }
            catch (IOException) { return new PipelineSnapshot { StatusText = "伴侣日志暂时不可读" }; }
            catch (UnauthorizedAccessException) { return new PipelineSnapshot { StatusText = "无权读取伴侣日志" }; }
        }

        internal PipelineSnapshot ReadWithCamera(string gameProcess, bool live2D) {
            var result = Read(gameProcess);
            // One-off checks cannot rely on a second page poll to finish a long log.
            // Bound the extra reads even when the SDK keeps appending data.
            for (int i = 0; result.IsCatchingUp && i < 7; i++) result = Read(gameProcess);
            if (live2D) {
                try { result.Camera = camera.Read(); }
                catch (Exception) { result.Camera = null; }
            }
            return result;
        }

        // Detect truncate-and-rewrite between polls even if length and filename are unchanged.
        bool Continues(FileStream file) {
            if (file.Length < offset) return false;
            int n = (int)Math.Min(checkpoint.Length, offset);
            file.Position = offset - n;
            if (file.Read(buffer, 0, n) != n) return false;
            for (int i = 0; i < n; i++)
                if (buffer[i] != checkpoint[checkpoint.Length - n + i]) return false;
            return true;
        }

        // Used only if even limited handle queries fail. A recent timestamp alone
        // (e.g. a copied log) never authenticates a session. Require a new record
        // after observing the matching PID, name and Windows session.
        internal sealed class RecentActivity {
            DateTime firstSeen, lastEvidence;
            int seenLines;

            internal bool Confirm(bool listed, DateTime lastRecord, int lines, DateTime now) {
                if (!listed || lastRecord > now.AddSeconds(1)) {
                    firstSeen = lastEvidence = DateTime.MinValue;
                    return false;
                }
                if (firstSeen == DateTime.MinValue) firstSeen = now;
                else if (lines > seenLines && lastRecord > firstSeen) lastEvidence = lastRecord;
                seenLines = lines;
                return lastEvidence >= now.AddSeconds(-20);
            }
        }

        sealed class Session {
            const string Id = @"([0-9a-fA-F-]{36})";
            const string Dimensions = @"([0-9]{1,5})(?:\s*x\s*|\s+)([0-9]{1,5})";
            const string TimeFormat = "yyyy-MM-dd/HH:mm:ss.fff";
            readonly PipelineCapture game, vts;
            sealed class Filter {
                internal string VisualId, Name;
            }
            readonly Dictionary<string, Filter> filters = new Dictionary<string, Filter>(StringComparer.OrdinalIgnoreCase);
            string filterThread, filterHandle;
            int filterLine;
            readonly Dictionary<string, string> liveStreams = new Dictionary<string, string>();
            bool liveStopped;
            readonly HashSet<string> activeWgc = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, string> sourceKinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            readonly RecentActivity activity = new RecentActivity();
            readonly Dictionary<string, string> windowObjects = new Dictionary<string, string>();
            readonly HashSet<string> resampling = new HashSet<string>();
            int serverPid, lineNo, textureLine, windowLine, visualLine;
            string first = "", last = "", preview = "", transition = "", rateTime = "";
            string textureThread, textureSize, windowThread, windowId, visualThread, visualId;
            PipelineCapture reopening;
            string reopenThread;
            int reopenLine;
            bool? display, displayAccepted, recording;
            string createThread, createKind, createdId;
            int createLine;
            bool clearSeen, skipProfile, spoutInput;
            string displayThread, profileTime = "";
            int displayLine;
            DateTime displayStamp;
            int? displayAverage, outputAverage;
            bool ended, bmf, audio48;

            public Session(string exe) {
                game = new PipelineCapture { Executable = exe };
                vts = new PipelineCapture { Executable = "VTube Studio.exe" };
            }

            PipelineCapture ByExe(string exe) {
                return exe.Equals(vts.Executable, StringComparison.OrdinalIgnoreCase) ? vts
                    : exe.Equals(game.Executable, StringComparison.OrdinalIgnoreCase) ? game : null;
            }

            PipelineCapture ById(string id) {
                return id.Equals(vts.VisualId, StringComparison.OrdinalIgnoreCase) ? vts
                    : id.Equals(game.VisualId, StringComparison.OrdinalIgnoreCase) ? game : null;
            }

            static void Start(PipelineCapture c) {
                c.Closed = c.SharedTexture = false;
                c.Mode = "Pending";
                c.Size = c.TimeoutTime = "";
                c.TimeoutSeconds = 0;
            }

            void Bind(PipelineCapture c, string id) {
                if (id.Equals(c.VisualId, StringComparison.OrdinalIgnoreCase)) return;
                Start(c);
                if (c.VisualId != "") {
                    ResetIpc(c, 0);
                    c.TimeoutCount = c.FallbackCount = 0;
                }
                c.VisualId = id;
            }

            static void ResetIpc(PipelineCapture c, int pid) {
                c.Pid = pid;
                c.FirstFrameSeen = false;
                c.CaptureFpsTarget = null;
                c.UsesCpuBuffer = null;
            }

            static string Size(Match match) {
                return match.Groups[1].Value + "×" + match.Groups[2].Value;
            }

            public void Parse(string s) {
                // Only accept timestamped SDK records, never embedded configuration or IPC JSON.
                if (s.Length < 32 || s[0] != '[') return;
                int p = s.IndexOf(':'), t = p < 0 ? -1 : s.IndexOf(':', p + 1);
                if (p < 2 || t < 0 || t > 23 || t + 24 >= s.Length || s[t + 11] != '/' || s[t + 24] != ':') return;
                int pid;
                if (!int.TryParse(s.Substring(1, p - 1), out pid)) return;
                if (serverPid == 0) serverPid = pid;
                if (serverPid != pid) return;
                last = s.Substring(t + 1, 23);
                if (first == "") first = last;
                lineNo++;
                if (s.Contains("[MSApp] ExitLoop") || s.Contains("[Main] exiting")) ended = true;
                if (s.Contains("[MsApi] StartStream[") || s.Contains("[MsApi] StopStream[")) {
                    StreamEvent(s.Substring(s.IndexOf(']', t + 25) + 1).TrimStart());
                    return;
                }
                if (s.Contains("[MSStreamSession][recording_output] ")) {
                    const string prefix = "[MSStreamSession][recording_output] ";
                    string message = s.Substring(s.IndexOf(']', t + 25) + 1).TrimStart();
                    if (!message.StartsWith(prefix, StringComparison.Ordinal)) return;
                    if (message.StartsWith(prefix + "Start(begin,", StringComparison.Ordinal)) recording = null;
                    else if (message.StartsWith(prefix + "Start(end,", StringComparison.Ordinal)) recording = true;
                    else if (message.StartsWith(prefix + "Stop(", StringComparison.Ordinal)
                        || message.StartsWith(prefix + "Dispose(", StringComparison.Ordinal)
                        || message == prefix + "destruct") recording = false;
                } else if (s.Contains("] Profile Report: {") && !recording.HasValue
                    && s.Contains("\"recording_output(FFmuxerStream)\"")) {
                    recording = true; // A rotated log may begin partway through a recording.
                }
                if (s.Contains("[IPC][window.Create.Request]") || s.Contains("[IPC][game.Create.Request]")) {
                    createThread = s.Substring(p + 1, t - p - 1);
                    createKind = s.Contains("[IPC][window.") ? "window" : "game";
                    createLine = lineNo;
                    createdId = null;
                } else if (createThread != null && lineNo - createLine <= 20 &&
                    (s.Contains("[MSVisual][") || s.Contains("[WindowVisual] Create:") || s.Contains("[IPC][")) &&
                    createThread == s.Substring(p + 1, t - p - 1)) {
                    // Both game and standalone window sources create a WindowVisual.
                    // Only the typed creation request and its matching visual identify the source.
                    if (s.Contains("[IPC][")) createThread = null;
                    else if (s.EndsWith("] construct", StringComparison.Ordinal)) {
                        var m = Regex.Match(s, @"\[MSVisual\]\[" + Id + @"\] construct$");
                        if (createdId != null || !m.Success) createThread = null;
                        else {
                            createdId = m.Groups[1].Value;
                            sourceKinds[createdId] = createKind;
                        }
                    } else if (createdId != null && s.Contains("[WindowVisual] Create:")) {
                        var m = Regex.Match(s, @" EXE\[([^\]]+)\]");
                        var c = m.Success ? ByExe(m.Groups[1].Value) : null;
                        if (c != null) Bind(c, createdId);
                        createThread = null;
                    }
                }
                if (s.Contains("[MSVisual][") && s.EndsWith("] destruct", StringComparison.Ordinal)) {
                    var m = Regex.Match(s, @"\[MSVisual\]\[" + Id + @"\] destruct");
                    if (m.Success) {
                        string id = m.Groups[1].Value;
                        activeWgc.Remove(id);
                        foreach (string handle in filters.Where(x => string.Equals(x.Value.VisualId, id,
                            StringComparison.OrdinalIgnoreCase)).Select(x => x.Key).ToArray()) filters.Remove(handle);
                        var c = ById(id);
                        if (c != null) c.Closed = true;
                    }
                } else if (textureThread != null && lineNo == textureLine + 1 && s.Contains("[Visual2D] AsyncReady, msg:")
                    && textureThread == s.Substring(p + 1, t - p - 1)) {
                    // A resize while already in game capture has no second Window -> Game transition.
                    var m = Regex.Match(s, "\"id\"\\s*:\\s*\"" + Id + "\"");
                    var c = m.Success ? ById(m.Groups[1].Value) : null;
                    if (c != null && !c.Closed && c.Mode == "Game" && c.SharedTexture && textureSize != "") {
                        c.Size = textureSize;
                        textureThread = null;
                    }
                } else if (s.Contains("[MSGameCapture]") || s.Contains("[GameVisual]") || s.Contains("[MSWindowCaptureWGC]")
                    || s.Contains("[CAPTURE_WINDOW_WGC_")) {
                    Capture(s, s.Substring(p + 1, t - p - 1));
                } else if (s.Contains("Create Preview Target") || s.Contains("Create Render Target")) {
                    var m = Regex.Match(s, @"\[View 0\] Create Preview Target:\[" + Dimensions + @"\]");
                    if (m.Success) preview = Size(m);
                    if (s.Contains("[MSVisualTransition]")) {
                        m = Regex.Match(s, @"Create Render Target:\[" + Dimensions + @"\]");
                        if (m.Success) transition = Size(m);
                    }
                } else if (s.Contains("[MsApi] SetDisplay ") || s.EndsWith("SUCCEED to clear scene", StringComparison.Ordinal)) {
                    DisplayEvent(s, s.Substring(p + 1, t - p - 1));
                } else if (s.Contains("] Profile Report: {")) {
                    // A report can straddle a window state change. Keep only a subsequent
                    // complete pair. SDK units are unspecified; these are NOT FPS or GPU %.
                    displayAverage = outputAverage = null;
                    profileTime = "";
                    if (skipProfile) { skipProfile = false; return; }
                    int? shown = ProfileAverage(s, "OnDisplay"), output = ProfileAverage(s, "OnOutput");
                    if (shown.HasValue && output.HasValue) {
                        displayAverage = shown;
                        outputAverage = output;
                        profileTime = last.Substring(11, 8);
                    }
                } else if (s.Contains("[IPC][spout.Create.Request]") || s.Contains("[IPC][spout.Select.Request]")) {
                    spoutInput = true; // Session evidence only; no sender, binding or frame inferred.
                } else if (s.Contains("[MSVisualFilter][") || s.Contains("[VideoFilter]")) {
                    FilterEvent(s.Substring(s.IndexOf(']', t + 25) + 1).TrimStart(), s.Substring(p + 1, t - p - 1));
                } else if (s.Contains("hydra bytestreamhd init success")) bmf = true;
                else if (s.Contains("[MSAudioChannel]")) {
                    var m = Regex.Match(s, @"\[MSAudioChannel\]\[([^\]]+)\] (Open Audio Channel|Close Audio Channel|destruct)");
                    if (!m.Success) return;
                    string channel = m.Groups[1].Value;
                    resampling.Remove(channel);
                    if (m.Groups[2].Value != "Open Audio Channel") return;
                    m = Regex.Match(s, @"input sample rate\s+(\d+)\b.*output sample rate\s+48000\b");
                    if (!m.Success) return;
                    if (m.Groups[1].Value == "192000") {
                        resampling.Add(channel);
                        rateTime = last.Substring(11, 8);
                    } else if (m.Groups[1].Value == "48000") audio48 = true;
                }
            }

            void StreamEvent(string message) {
                // The SDK reuses stream index 0 for the auxiliary YUV feed and for recording.
                // Use only successful main-view results, never requests or network counters.
                var m = Regex.Match(message, @"^\[MsApi\] (Start|Stop)Stream\[(\d{1,5})\],?\s*type:\s*STREAM_(LIVE_(RTS|RTMP)|RECORD_FFMPEG),\s*view:\s*0,\s*ret:\s*\(0x0+\)\s*$");
                if (!m.Success) return;
                bool start = m.Groups[1].Value == "Start";
                string slot = m.Groups[2].Value, protocol = m.Groups[4].Value;
                if (m.Groups[3].Value == "RECORD_FFMPEG") {
                    if (slot == "0") recording = start;
                    return;
                }
                string current;
                if (start) {
                    liveStreams[slot] = protocol;
                    liveStopped = false;
                } else if (liveStreams.TryGetValue(slot, out current) && current == protocol) {
                    liveStreams.Remove(slot);
                    liveStopped = liveStreams.Count == 0;
                }
            }

            void FilterEvent(string message, string thread) {
                // Destruction identifies the object, not its visual UUID. Only a nearby
                // creation result on the same thread can connect those two identities.
                var obj = Regex.Match(message, @"^\[MSVisualFilter\]\[([0-9a-fA-F]{1,16})\] (construct|destruct)$");
                if (obj.Success) {
                    string handle = obj.Groups[1].Value;
                    filters.Remove(handle);
                    if (obj.Groups[2].Value == "construct") {
                        filterThread = thread;
                        filterLine = lineNo;
                        filterHandle = handle;
                    } else if (filterHandle == handle) filterHandle = null;
                    return;
                }
                if (!message.StartsWith("[VideoFilter] ", StringComparison.Ordinal)) return;
                var created = Regex.Match(message, @"^\[VideoFilter\] (streamHD|BrightEQ|ChromaKey) filter create success,\s*visual id:\s*" + Id + @"(?:,|$)");
                string key = thread == filterThread && lineNo - filterLine <= 12 ? filterHandle : null;
                if (thread == filterThread) filterHandle = null;
                if (!created.Success) return;
                string name = created.Groups[1].Value, id = created.Groups[2].Value;
                // Older builds may log only the creation of an enhancement. Never infer
                // a lasting keying filter when we cannot follow its object lifetime.
                if (key == null && name == "ChromaKey") return;
                filters[key ?? (id + name)] = new Filter { VisualId = id, Name = name };
            }

            static int? ProfileAverage(string s, string key) {
                string prefix = "\"" + key + "\":\"{\\\"average\\\":";
                int start = s.IndexOf(prefix, StringComparison.Ordinal);
                if (start < 0) return null;
                start += prefix.Length;
                int end = s.IndexOf(',', start), value;
                if (end <= start || end - start > 10 || !int.TryParse(s.Substring(start, end - start),
                    NumberStyles.None, CultureInfo.InvariantCulture, out value)) return null;
                return value;
            }

            void DisplayEvent(string s, string thread) {
                // SetDisplay res has no view index. Match the caller, then allow the render
                // thread to acknowledge clearing within the same short, unambiguous window.
                if (s.Contains("SetDisplay index:")) {
                    displayThread = null;
                    var m = Regex.Match(s, @"SetDisplay index:\s*0\s*,\s*show:\s*([01])\b");
                    if (!m.Success) return;
                    display = m.Groups[1].Value == "1";
                    displayAccepted = null;
                    clearSeen = false;
                    skipProfile = true;
                    displayAverage = outputAverage = null;
                    profileTime = "";
                    if (DateTime.TryParseExact(last, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out displayStamp)) {
                        displayThread = thread;
                        displayLine = lineNo;
                    }
                    return;
                }
                DateTime now;
                if (displayThread == null || lineNo - displayLine > 16 ||
                    !DateTime.TryParseExact(last, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out now)
                    || now < displayStamp || (now - displayStamp).TotalMilliseconds > 500) return;
                if (thread == displayThread && !displayAccepted.HasValue && s.Contains("SetDisplay res:"))
                    displayAccepted = Regex.IsMatch(s, @"SetDisplay res:\s*0\s*$");
                if (display == false && s.EndsWith("SUCCEED to clear scene", StringComparison.Ordinal)) clearSeen = true;
            }

            string FilterLabel(PipelineCapture source, string name) {
                var names = new List<string>();
                if (!source.Closed) foreach (var filter in filters.Values) {
                    if (!string.Equals(source.VisualId, filter.VisualId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (filter.Name == "streamHD") source.StreamHdCreated = true;
                    if (filter.Name == "BrightEQ") source.BrightEqCreated = true;
                    if (filter.Name == "ChromaKey") source.ChromaKeyCreated = true;
                }
                if (source.StreamHdCreated) names.Add("StreamHD");
                if (source.BrightEqCreated) names.Add("BrightEQ");
                if (source.ChromaKeyCreated) names.Add("ChromaKey");
                return name + (names.Count == 0 ? " 未确认" : " " + string.Join(" / ", names));
            }

            void Capture(string s, string thread) {
                Match m;
                PipelineCapture c;
                if (s.Contains("[GameVisual]:")) {
                    m = Regex.Match(s, @"\[GameVisual\]:\s*" + Id + ", ");
                    if (!m.Success) return;
                    string id = m.Groups[1].Value;
                    sourceKinds[id] = "game";
                    if (s.Contains("SetForceValidateExecutable")) {
                        visualThread = thread;
                        visualLine = lineNo;
                        visualId = id;
                    } else if (s.Contains("OnAutoSwitchMode from Window to Game")) {
                        activeWgc.Remove(id);
                        c = ById(id);
                        if (c != null) {
                            Start(c);
                            c.Mode = "Game";
                            // Bare "Load Shared Texture" has no PID. Only pair it with the
                            // adjacent same-thread switch carrying this source's visual ID.
                            if (thread == textureThread && lineNo - textureLine <= 8) {
                                c.SharedTexture = true;
                                c.Size = textureSize;
                            }
                        }
                        textureThread = null;
                    } else if (s.Contains("OnAutoSwitchMode from Game to Window")) {
                        c = ById(id);
                        if (c == null) return;
                        Start(c);
                        c.Mode = activeWgc.Contains(id) ? "WGC" : "Window";
                        c.FallbackCount++;
                    }
                } else if (s.Contains("[MSGameCapture] Select(")) {
                    m = Regex.Match(s, @"Select\((?:[0-9A-Fa-f]{8,16},)?[^,]*,\s*([^)]+)\)");
                    if (!m.Success || (c = ByExe(m.Groups[1].Value)) == null) return;
                    if (thread == visualThread && lineNo == visualLine + 1) Bind(c, visualId);
                    if (c.Mode == "Unknown") Start(c);
                } else if (s.Contains("StartIpc, target pid:")) {
                    m = Regex.Match(s, @"target pid:\s*(\d+).*capture_stacks:.*[\\/]" + Id + @"\.txt");
                    if (!m.Success || (c = ById(m.Groups[2].Value)) == null) return;
                    if (c.Closed || c.Mode == "Game") Start(c);
                    int pid;
                    if (!int.TryParse(m.Groups[1].Value, out pid)) return;
                    ResetIpc(c, pid);
                    m = Regex.Match(s, @"fps:\s*([0-9]{1,4}),\s*used_cpu_buffer:\s*([01])\b");
                    if (m.Success) {
                        c.CaptureFpsTarget = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        c.UsesCpuBuffer = m.Groups[2].Value == "1";
                    }
                } else if (s.Contains("Detected first frame event")) {
                    m = Regex.Match(s, @"Detected first frame event, message:\s*\[(\d+)\]");
                    int pid;
                    if (!int.TryParse(m.Groups[1].Value, out pid) || pid == 0) return;
                    c = game.Pid == pid ? game : vts.Pid == pid ? vts : null;
                    if (c != null && !c.Closed) c.FirstFrameSeen = true;
                } else if (s.Contains("StopIpc, target pid:")) {
                    m = Regex.Match(s, @"target pid:\s*(\d+)");
                    int pid;
                    if (!int.TryParse(m.Groups[1].Value, out pid) || pid == 0) return;
                    c = game.Pid == pid ? game : vts.Pid == pid ? vts : null;
                    if (c != null && c.Mode != "WGC") c.Closed = true;
                } else if (s.Contains("Load Shared Texture Success")) {
                    m = Regex.Match(s, @"size:\s*" + Dimensions);
                    textureThread = thread;
                    textureLine = lineNo;
                    textureSize = m.Success ? Size(m) : "";
                } else if (s.Contains("Failed to capture game")) {
                    m = Regex.Match(s, @"Failed to capture game\[[^\]]*\]\s*\[([^\]]+)\]\s*long than\s*\[([0-9]{1,4})\]");
                    if (!m.Success || (c = ByExe(m.Groups[1].Value)) == null) return;
                    if (c.Mode != "WGC") Start(c);
                    c.TimeoutSeconds = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    c.TimeoutCount++;
                    c.TimeoutTime = last.Substring(11, 8);
                } else if (s.Contains("[MSWindowCaptureWGC] CreateSession(begin")) {
                    reopening = null;
                    windowThread = null;
                    m = Regex.Match(s, @"exe\[([^\]]+)\].*pid\[(\d+)\]");
                    if (!m.Success || (c = ByExe(m.Groups[1].Value)) == null) return;
                    int pid;
                    if (int.TryParse(m.Groups[2].Value, out pid) && (c.Pid != pid || c.Closed)) ResetIpc(c, pid);
                    Start(c);
                    reopening = c;
                    reopenThread = thread;
                    reopenLine = lineNo;
                } else if (s.Contains("[CAPTURE_WINDOW_WGC_")) {
                    reopening = null;
                    // EVENT_RESULT is the outcome. EVENT_STATE (e.g. normal=1 or
                    // invisible=3) describes the window and cannot establish frame delivery.
                    m = Regex.Match(s, @"\[CAPTURE_WINDOW_WGC_" + Id + @"\].*eventRes\s*=\s*(\d+),\s*eventState\s*=\s*\d+,\s*eventError\s*=\s*(0x[0-9A-Fa-f]+),\s*windowExe\s*=\s*([^,]+),");
                    if (!m.Success) return;
                    string id = m.Groups[1].Value;
                    c = ByExe(m.Groups[4].Value);
                    windowThread = null;
                    if ((m.Groups[2].Value != "0" && m.Groups[2].Value != "2")
                        || !Regex.IsMatch(m.Groups[3].Value, @"^0x0+$")) {
                        activeWgc.Remove(id);
                        if (c != null && c.Mode == "WGC" && ById(id) == c) c.Closed = true;
                        return;
                    }
                    activeWgc.Add(id);
                    windowThread = thread;
                    windowId = id;
                    windowLine = lineNo;
                    if (c == null) return;
                    int pid = c.Pid;
                    Bind(c, id);
                    c.Pid = pid;
                    c.Mode = "WGC";
                    c.Closed = c.SharedTexture = false;
                } else if (s.Contains("TryCaptureFrame: CreateTexture2D")) {
                    var obj = Regex.Match(s, @"\[MSWindowCaptureWGC\]\[([a-fA-F0-9]+)\] TryCaptureFrame:");
                    string previous;
                    if (windowThread == thread && lineNo - windowLine <= 24) {
                        c = ById(windowId);
                        if (obj.Success) windowObjects[obj.Groups[1].Value] = windowId;
                    } else if (reopening != null && reopenThread == thread && lineNo - reopenLine <= 24 &&
                        obj.Success && windowObjects.TryGetValue(obj.Groups[1].Value, out previous) &&
                        ById(previous) == reopening && reopening.Mode == "Pending") {
                        // The SDK may reuse a WGC object after a game restart and omit OnWindowEvent.
                        c = reopening;
                        c.Mode = "WGC";
                        activeWgc.Add(previous);
                    } else return;
                    windowThread = null;
                    reopening = null;
                    m = Regex.Match(s, @"CreateTexture2D \[" + Dimensions + @"\]");
                    if (c != null && c.Mode == "WGC" && m.Success) c.Size = Size(m);
                } else if (s.EndsWith("[MSWindowCaptureWGC] OnItemClosed", StringComparison.Ordinal)) {
                    // The SDK omits the source ID. Keep both candidates until a visual-specific
                    // event arrives. A shared-texture source is not part of this ambiguity.
                    windowThread = null;
                    reopening = null;
                    foreach (string id in activeWgc) {
                        c = ById(id);
                        if (c == null || c.Closed || c.Mode == "Game") continue;
                        if (activeWgc.Count == 1) c.Closed = true;
                        else {
                            Start(c);
                            c.Mode = "Uncertain";
                        }
                    }
                    if (activeWgc.Count == 1) activeWgc.Clear();
                }
            }

            string SourceKind(PipelineCapture capture) {
                string kind;
                return sourceKinds.TryGetValue(capture.VisualId, out kind) ? kind : "";
            }

            public PipelineSnapshot Snapshot(bool catchingUp, Func<int, DateTime, bool> verify) {
                DateTime stamp;
                string problem;
                bool byActivity = false;
                if (catchingUp) problem = "仍在读取日志";
                else if (ended) problem = "已结束";
                else if (!DateTime.TryParseExact(first, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp))
                    problem = "日志时间无效";
                else if (verify != null) problem = verify(serverPid, stamp) ? null : "未确认运行";
                else {
                    problem = ProcessProblem(serverPid, stamp, ServerName);
                    if (problem == Restricted) {
                        DateTime latest;
                        if (DateTime.TryParseExact(last, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out latest)
                            && activity.Confirm(ListedServer(serverPid), latest, lineNo, DateTime.Now)) {
                            problem = null;
                            byActivity = true;
                        } else problem = "进程查询受限，等待新日志";
                    }
                }
                bool live = problem == null;
                var snap = new PipelineSnapshot {
                    HasLog = first != "", SessionPid = serverPid, IsHistorical = !live, IsCatchingUp = catchingUp,
                    LastLogTime = last, Game = game.Copy(), Vts = vts.Copy(), PreviewSize = preview,
                    TransitionSize = transition, DisplayShown = display, BmfInitialized = bmf,
                    DisplayAccepted = displayAccepted, DisplayCleared = displayAccepted == true && clearSeen,
                    DisplayEventLine = displayLine,
                    DisplayAverage = displayAverage, OutputAverage = outputAverage, ProfileTime = profileTime,
                    SpoutInputRequested = spoutInput, RecordingActive = live ? recording : null,
                    LiveActive = !live ? null : liveStreams.Count > 0 ? (bool?)true : liveStopped ? (bool?)false : null,
                    LiveProtocol = live && liveStreams.Count == 1 ? liveStreams.Values.First() : "",
                    Audio192To48 = rateTime != "", LastResampleTime = rateTime, OpenResamplingChannels = resampling.Count,
                    AudioWarning = live && resampling.Count > 0,
                    GameWarning = live && game.TimeoutSeconds > 0 && !game.Closed
                };
                snap.StatusText = catchingUp ? "正在读取伴侣日志" : last == "" ? "等待伴侣日志记录"
                    : (live ? (byActivity ? "本次会话 · 新日志确认" : "本次会话") : "历史日志 · " + problem)
                        + " · " + last.Substring(5, 14).Replace('/', ' ');
                snap.Game.SourceKind = SourceKind(game);
                snap.Vts.SourceKind = SourceKind(vts);
                snap.GameText = game.Describe(!live);
                snap.VtsText = vts.Describe(!live);
                if (preview != "" || transition != "" || display.HasValue) {
                    snap.PreviewText = (preview == "" ? "尺寸未知" : preview)
                        + (!display.HasValue ? "" : displayAccepted == false ? " · 显示切换失败"
                            : !displayAccepted.HasValue ? (display.Value ? " · 请求显示" : " · 请求隐藏")
                            : display.Value ? " · 显示" : snap.DisplayCleared ? " · 隐藏并清屏" : " · 隐藏")
                        + (transition == "" ? "" : " · 过渡 " + transition);
                }
                if (live && (filters.Count > 0 || bmf)) {
                    snap.StreamText = FilterLabel(snap.Game, "游戏") + " · " + FilterLabel(snap.Vts, "VTS")
                        + (bmf ? " · 会话 BMF 已初始化" : "");
                    if (snap.Vts.ChromaKeyCreated) snap.VtsText += " · 色键抠图";
                }
                if (rateTime != "") {
                    snap.AudioText = snap.AudioWarning ? "192 → 48 kHz 重采样 · 建议核对共享模式"
                        : "曾于 " + rateTime + " 记录 192 → 48 kHz";
                } else if (audio48) snap.AudioText = "已见 48 → 48 kHz · 未见 192 kHz 重采样";
                return snap;
            }
        }
    }
}
