using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace MateLite.Core {
    // PDH reports activity per engine type. These counters can overlap and must never be summed across types.
    public class EngineMetrics {
        public double Gpu3DPercent = -1;
        public double GpuCopyPercent = -1;
        public double GpuComputePercent = -1;
        public double GpuEncodePercent = -1;
        public double GpuDecodePercent = -1;
    }

    public sealed class ComponentMetrics : EngineMetrics {
        public string Key = "";
        public string Name = "";
        public bool Running;
        public int ProcessCount;
        public int ValidCpuProcesses;
        public bool CpuSampleFailed;
        public bool GpuSampleFailed;
        public bool HasValid3DReading; // 高-10: true ONLY when PDH matched instance & produced valid delta
        public double CpuPercent = -1;
        public double MemoryMB = -1;
    }

    public sealed class TelemetrySnapshot {
        public DateTime TimestampUtc = DateTime.UtcNow;
        public double ElapsedDeltaSeconds;
        public string StreamApp = "无直播程序";
        internal int MediaServerPid, ObsPid;
        public string GpuAdapterLuid = "";
        public double SystemCpu = -1;
        public double NvmlGpuActive = -1;
        public double NvmlGpuEncode = -1;
        public double UsedVramMB = -1;
        public double FreeRamMB = -1;
        public double StreamPipelineCpu = -1;
        public double StreamPipelineGpu3D = -1;
        public bool PipelineCpuComplete;
        public bool Pipeline3DComplete;
        public double ToolCpu = -1;
        public double OtherCpu = -1;
        public List<ComponentMetrics> Components = new List<ComponentMetrics>();
    }

    public sealed class BenchSummary {
        public string Id = "";
        public string Timestamp = "";
        public string Mode = "";
        public string Label = "";
        public string Game = "";
        public bool Live2DEnabled;
        public string StreamApp = "未知";
        public bool HadMixedApps;
        public bool HadStreamAppSwitch; // H-R10: detects sequential Companion <-> OBS switch or mid-run exit
        public bool GameRestarted;
        public bool GpuAdapterChanged;
        public double StreamAppPresentRatio = 1.0; // H-R10: excludes VTS-only periods without a streaming app
        public string GpuAdapterLuid = "";
        public bool IsolationOn;
        public double IsolationActiveRatio;
        public bool CancelledByUser;
        public bool EarlyStopped;
        public double DurationSeconds;
        public int Samples;
        public double CpuCoverage;
        public double GpuCoverage;
        public double NvmlGpuCoverage = -1;
        public double SystemCpu = -1;
        public double NvmlGpuActive = -1;
        public double NvmlGpuEncode = -1;
        public double MateUiCpu = -1;
        public double MateUi3D = -1;
        public double MateUiMB = -1;
        public double MediaSdkCpu = -1;
        public double MediaSdk3D = -1;
        public double VtsCpu = -1;
        public double Vts3D = -1;
        public double FaceCpu = -1;
        public double Face3D = -1;
        public double ObsCpu = -1;
        public double Obs3D = -1;
        public int CpuLogicalProcessors;
        public double GameCpu = -1;
        public double Game3D = -1;
        public double GameCpuMsPerFrame = -1;
        public double GameCpuCoverage = -1;
        public double DwmCpu = -1;
        public double Dwm3D = -1;
        public double AudioDgCpu = -1;
        public double SystemProcessCpu = -1;
        public double RtssCpu = -1;
        public double ToolCpu = -1;
        public double OtherCpu = -1;
        public double OtherCpuCoverage = -1;
        public Dictionary<string, EngineMetrics> EngineLoads = new Dictionary<string, EngineMetrics>();
        public PipelineSnapshot PipelineStart;
        public PipelineSnapshot PipelineEnd;
        public string PipelineStartIssue = "", PipelineEndIssue = "", Preflight = "";
        public double StreamCpuTotal = -1;
        public double Stream3DTotal = -1;
        public int FrameCount;
        public double FrameTimeSpanSeconds;
        public int RtssResets;
        public int DroppedAnomalyFrames;
        public double AvgFps = -1;
        public double Low1Fps = -1;
        public double P99FrameMs = -1;
        public int StallsOver33Ms;
    }

    /// <summary>
    /// Honest telemetry sampler (fixes 高-10, 中-12, 中-14, 中-15, L-02):
    /// - Session-scoped process discovery; marks CpuSampleFailed if ANY process in a group fails or restarts.
    /// - Never emits StreamPipelineGpu3D = 0 when running components lack valid PDH 3D deltas (高-10).
    /// - Resets primaryAdapterLuid along with differential baselines (中-15).
    /// </summary>
    public sealed class TelemetryEngine : IDisposable {
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessTimes(IntPtr h, out long birth, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] ulong[] data);

        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlInit_v2();
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlShutdown();
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr dev);
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out ulong rates);
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetEncoderUtilization(IntPtr dev, out uint util, out uint period);
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr dev, out NvmlMemInfo mem);

        [StructLayout(LayoutKind.Sequential)]
        struct NvmlMemInfo { public ulong Total; public ulong Free; public ulong Used; }

        readonly int selfPid = Process.GetCurrentProcess().Id;
        readonly int mySession = Process.GetCurrentProcess().SessionId;
        bool nvmlInitialized;
        bool nvmlDevReady;
        IntPtr nvmlDev;

        readonly Stopwatch clock = Stopwatch.StartNew();
        double lastTime = -1;
        long lastIdle, lastKernel, lastUser;
        bool haveSystemBaseline;
        Dictionary<string, long> lastProcCpu = new Dictionary<string, long>();
        Dictionary<string, long> lastGpuTicks = new Dictionary<string, long>();
        string primaryAdapterLuid;

        public TelemetryEngine() {
            try {
                if (nvmlInit_v2() == 0) {
                    nvmlInitialized = true;
                    if (nvmlDeviceGetHandleByIndex_v2(0, out nvmlDev) == 0 && nvmlDev != IntPtr.Zero) nvmlDevReady = true;
                }
            } catch { nvmlDevReady = false; }
        }

        public void ResetBaselines() {
            lastTime = -1;
            lastIdle = lastKernel = lastUser = 0;
            haveSystemBaseline = false;
            lastProcCpu.Clear();
            lastGpuTicks.Clear();
            primaryAdapterLuid = null; // 中-15
        }

        public void Dispose() {
            if (nvmlInitialized) {
                try { nvmlShutdown(); } catch { }
                nvmlInitialized = false;
                nvmlDevReady = false;
                nvmlDev = IntPtr.Zero;
            }
        }

        public TelemetrySnapshot Sample(string gameProcess, bool includeLive2D, int gamePid = 0) {
            var snap = new TelemetrySnapshot { TimestampUtc = DateTime.UtcNow };
            double now = clock.Elapsed.TotalSeconds;
            double dt = lastTime >= 0 ? now - lastTime : 0;
            snap.ElapsedDeltaSeconds = dt;

            // All CPU shares use the same whole-machine kernel + user delta, in 100 ns ticks.
            long idle, kernel, user, total = 0;
            if (GetSystemTimes(out idle, out kernel, out user)) {
                if (haveSystemBaseline && dt > 0) {
                    total = (kernel - lastKernel) + (user - lastUser);
                    snap.SystemCpu = CpuShare(total - (idle - lastIdle), total);
                    if (snap.SystemCpu < 0) total = 0;
                }
                lastIdle = idle; lastKernel = kernel; lastUser = user;
                haveSystemBaseline = true;
            } else haveSystemBaseline = false;

            var memBuf = new ulong[8]; memBuf[0] = 64;
            if (GlobalMemoryStatusEx(memBuf)) snap.FreeRamMB = memBuf[2] / 1048576.0;

            if (nvmlDevReady && nvmlDev != IntPtr.Zero) {
                try {
                    ulong util;
                    if (nvmlDeviceGetUtilizationRates(nvmlDev, out util) == 0) snap.NvmlGpuActive = (uint)util;
                    uint enc, per;
                    if (nvmlDeviceGetEncoderUtilization(nvmlDev, out enc, out per) == 0) snap.NvmlGpuEncode = enc;
                    NvmlMemInfo mi;
                    if (nvmlDeviceGetMemoryInfo(nvmlDev, out mi) == 0) snap.UsedVramMB = mi.Used / 1048576.0;
                } catch { }
            }

            var groups = new List<ComponentMetrics> {
                new ComponentMetrics { Key = "mate_ui", Name = "伴侣界面 (Electron)" },
                new ComponentMetrics { Key = "media_sdk", Name = "采集合成 (MediaSDK)" },
                new ComponentMetrics { Key = "vts", Name = "Live2D (VTube Studio)" },
                new ComponentMetrics { Key = "face", Name = "面部追踪 (RTX/OpenSeeFace)" },
                new ComponentMetrics { Key = "obs", Name = "OBS Studio" },
                new ComponentMetrics { Key = "game", Name = string.IsNullOrEmpty(gameProcess) ? "目标游戏" : "游戏 (" + gameProcess + ")" },
                new ComponentMetrics { Key = "dwm", Name = "桌面合成 (DWM)" },
                new ComponentMetrics { Key = "audiodg", Name = "系统音频 (audiodg)" },
                new ComponentMetrics { Key = "system", Name = "系统进程 (System)" },
                new ComponentMetrics { Key = "rtss", Name = "帧时间记录 (RTSS)" },
                new ComponentMetrics { Key = "tool", Name = "伴侣轻跑自身" }
            };
            var byKey = groups.ToDictionary(g => g.Key);
            var pidToKey = new Dictionary<int, string>();
            var pidToIdentity = new Dictionary<int, string>();
            var nextProcCpu = new Dictionary<string, long>();
            Dictionary<int, CpuCounter> fallback = null;

            var procs = Process.GetProcesses();
            try {
                foreach (var p in procs) {
                    string key = null;
                    try {
                        key = ComponentKey(p.ProcessName, p.Id, p.SessionId, mySession, selfPid, gameProcess, gamePid, includeLive2D);
                        if (key == null || pidToKey.ContainsKey(p.Id)) continue;

                        var cm = byKey[key];
                        if (key == "media_sdk") snap.MediaServerPid = p.Id;
                        if (key == "obs" && string.Equals(p.ProcessName, "obs64", StringComparison.OrdinalIgnoreCase)) snap.ObsPid = p.Id;
                        cm.Running = true;
                        cm.ProcessCount++;
                        pidToKey[p.Id] = key;

                        try {
                            double mb = p.WorkingSet64 / 1048576.0;
                            cm.MemoryMB = cm.MemoryMB < 0 ? mb : cm.MemoryMB + mb;
                        } catch { } // A protected working set does not invalidate its CPU counter.

                        var counter = ReadProcessCpu(p.Id);
                        if (counter == null) {
                            if (fallback == null) fallback = ReadCpuCounters();
                            fallback.TryGetValue(p.Id, out counter);
                        }
                        if (counter == null) {
                            cm.CpuSampleFailed = true;
                            continue;
                        }
                        nextProcCpu[counter.Identity] = counter.Ticks;
                        pidToIdentity[p.Id] = counter.Identity;
                        long prev;
                        double pct = lastProcCpu.TryGetValue(counter.Identity, out prev) ? CpuShare(counter.Ticks - prev, total) : -1;
                        if (pct >= 0) {
                            cm.CpuPercent = cm.CpuPercent < 0 ? pct : cm.CpuPercent + pct;
                            cm.ValidCpuProcesses++;
                        } else if (dt > 0) {
                            cm.CpuSampleFailed = true;
                        }
                    } catch {
                        // 中-12: Never swallow per-process query exception without marking CpuSampleFailed!
                        if (key != null) byKey[key].CpuSampleFailed = true;
                    }
                }
            } finally { foreach (var p in procs) p.Dispose(); }

            // Never present a partial group as its total.
            foreach (var cm in groups) {
                if (cm.Running && dt > 0 && cm.ValidCpuProcesses != cm.ProcessCount) {
                    cm.CpuSampleFailed = true;
                    cm.CpuPercent = -1;
                }
            }
            snap.OtherCpu = ResidualCpu(snap.SystemCpu, groups);

            // Per-process GPU Engine counters
            var nextGpuTicks = new Dictionary<string, long>();
            bool gpuCategoryOk = false;
            try {
                if (pidToKey.Count > 0) {
                    var data = new PerformanceCounterCategory("GPU Engine").ReadCategory()["Running Time"];
                    if (data != null && data.Count > 0) {
                        gpuCategoryOk = true;
                        var parsed = new List<GpuCounter>();
                        var luidActivity = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

                        foreach (string inst in data.Keys) {
                            if (!inst.StartsWith("pid_", StringComparison.OrdinalIgnoreCase)) continue;
                            int pid; string key, luid, kind, identity;
                            if (!ParseEngine(inst, out pid, out luid, out kind) || !pidToKey.TryGetValue(pid, out key)) continue;
                            pidToIdentity.TryGetValue(pid, out identity);
                            string counterId = inst + "/" + identity;
                            long raw = data[inst].RawValue;
                            nextGpuTicks[counterId] = raw;
                            var counter = new GpuCounter { Key = key, Luid = luid, Kind = kind };
                            parsed.Add(counter);
                            long prev;
                            if (dt > 0 && lastGpuTicks.TryGetValue(counterId, out prev) && raw >= prev) {
                                counter.Load = (raw - prev) / 100000.0 / dt;
                                long curA; luidActivity.TryGetValue(luid, out curA);
                                luidActivity[luid] = curA + (raw - prev);
                            }
                        }

                        if (string.IsNullOrEmpty(primaryAdapterLuid) && luidActivity.Count > 0) {
                            primaryAdapterLuid = luidActivity.OrderByDescending(kv => kv.Value).First().Key;
                        }
                        snap.GpuAdapterLuid = primaryAdapterLuid ?? "";

                        AggregateEngines(parsed, primaryAdapterLuid, byKey);
                    }
                }
            } catch { gpuCategoryOk = false; }

            // 高-10: Mark GpuSampleFailed if GPU category failed OR running component has NO valid 3D delta!
            if (dt > 0) {
                foreach (var cm in groups) {
                    if (cm.Running && (!gpuCategoryOk || !cm.HasValid3DReading)) {
                        cm.GpuSampleFailed = true;
                    }
                }
            }

            lastProcCpu = nextProcCpu;
            lastGpuTicks = nextGpuTicks;
            lastTime = now;

            bool mateRunning = byKey["mate_ui"].Running || byKey["media_sdk"].Running;
            bool obsRunning = byKey["obs"].Running;
            if (mateRunning && obsRunning) snap.StreamApp = "伴侣 + OBS";
            else if (mateRunning) snap.StreamApp = "伴侣";
            else if (obsRunning) snap.StreamApp = "OBS";
            else snap.StreamApp = "无直播程序";

            var activePipelineKeys = new List<string>();
            if (mateRunning) { activePipelineKeys.Add("mate_ui"); activePipelineKeys.Add("media_sdk"); }
            if (obsRunning) activePipelineKeys.Add("obs");
            if (includeLive2D) { activePipelineKeys.Add("vts"); activePipelineKeys.Add("face"); }

            // 高-10 & 中-12: Require EVERY running pipeline component to have a valid reading before emitting sum!
            double pipeCpu = 0, pipe3D = 0;
            bool anyRunning = false;
            bool cpuComplete = dt > 0;
            bool gpuComplete = dt > 0 && gpuCategoryOk;

            foreach (var k in activePipelineKeys) {
                var c = byKey[k];
                if (!c.Running) continue;
                anyRunning = true;

                if (c.CpuSampleFailed || c.CpuPercent < 0) cpuComplete = false;
                else pipeCpu += c.CpuPercent;

                // 高-10: Missing 3D instance/delta MUST mark gpuComplete = false (NEVER fake 0!)
                if (c.GpuSampleFailed || !c.HasValid3DReading || c.Gpu3DPercent < 0) gpuComplete = false;
                else pipe3D += c.Gpu3DPercent;
            }

            snap.PipelineCpuComplete = anyRunning && cpuComplete;
            snap.Pipeline3DComplete = anyRunning && gpuComplete;
            snap.StreamPipelineCpu = snap.PipelineCpuComplete ? pipeCpu : -1;
            snap.StreamPipelineGpu3D = snap.Pipeline3DComplete ? pipe3D : -1;
            snap.ToolCpu = byKey["tool"].CpuSampleFailed ? -1 : byKey["tool"].CpuPercent;

            snap.Components = groups.Where(g => g.Key != "tool" &&
                (g.Running || g.Key == "mate_ui" || g.Key == "media_sdk" || (includeLive2D && (g.Key == "vts" || g.Key == "face")))).ToList();
            return snap;
        }

        internal sealed class GpuCounter {
            public string Luid, Key, Kind;
            public double Load = -1;
        }

        static readonly Regex EnginePattern = new Regex(
            @"^pid_(\d+)_(luid_[^_]+_[^_]+)_.*_engtype_(3d|copy|compute|cuda|videoencode|videodecode)(?:_\d+)?(?:#\d+)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool ParseEngine(string instance, out int pid, out string luid, out string kind) {
            pid = 0;
            luid = kind = "";
            var m = EnginePattern.Match(instance);
            if (!m.Success || !int.TryParse(m.Groups[1].Value, out pid)) return false;
            luid = m.Groups[2].Value.ToLowerInvariant();
            kind = m.Groups[3].Value.ToLowerInvariant();
            if (kind == "cuda") kind = "compute";
            return true;
        }

        internal static void AggregateEngines(IEnumerable<GpuCounter> counters, string adapter, Dictionary<string, ComponentMetrics> groups) {
            // A reset or a new instance invalidates only this component's affected engine type.
            foreach (var g in counters.Where(c => c.Luid == adapter).GroupBy(c => new { c.Key, c.Kind })) {
                var cm = groups[g.Key.Key];
                double load = g.Any(c => c.Load < 0) ? -1 : g.Sum(c => c.Load);
                switch (g.Key.Kind) {
                    case "3d": cm.Gpu3DPercent = load; cm.HasValid3DReading = load >= 0; break;
                    case "copy": cm.GpuCopyPercent = load; break;
                    case "compute": cm.GpuComputePercent = load; break;
                    case "videoencode": cm.GpuEncodePercent = load; break;
                    case "videodecode": cm.GpuDecodePercent = load; break;
                }
            }
        }

        internal static string ComponentKey(string name, int pid, int session, int currentSession, int toolPid,
            string game, int gamePid, bool includeLive2D) {
            string n = name.ToLowerInvariant();
            // These two machine services normally run in session 0. All user apps remain session scoped.
            if (session == 0 && pid == 4 && n == "system") return "system";
            if (n == "audiodg" && (session == 0 || session == currentSession)) return "audiodg";
            if (session != currentSession) return null;
            if (pid == toolPid) return "tool";
            switch (n) {
                case "直播伴侣": return "mate_ui";
                case "mediasdk_server": return "media_sdk";
                case "vtube studio": return includeLive2D ? "vts" : null;
                case "expressionapp": case "facetracker": return includeLive2D ? "face" : null;
                case "obs64": case "obs-browser-page": return "obs";
                case "dwm": return "dwm";
                case "rtss": return "rtss";
            }
            return (gamePid == 0 || pid == gamePid) && string.Equals(n, game, StringComparison.OrdinalIgnoreCase) ? "game" : null;
        }

        internal static double CpuShare(long ticks, long total) {
            return total > 0 && ticks >= 0 && ticks <= total ? 100.0 * ticks / total : -1;
        }

        internal static double ResidualCpu(double total, IEnumerable<ComponentMetrics> components) {
            foreach (var c in components) {
                if (!c.Running) continue;
                if (c.CpuSampleFailed || c.CpuPercent < 0) return -1;
                total -= c.CpuPercent;
            }
            return total >= 0 ? total : -1;
        }

        sealed class CpuCounter {
            public string Identity;
            public long Ticks;
        }

        static CpuCounter ReadProcessCpu(int pid) {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try {
                long birth, exit, k, u;
                if (!GetProcessTimes(h, out birth, out exit, out k, out u)) return null;
                return new CpuCounter { Identity = pid + "-" + birth, Ticks = k + u };
            } finally { CloseHandle(h); }
        }

        // System and some DWM instances cannot be opened by a normal user. Read the raw cumulative
        // 100 ns CPU times once for this sample. A change of provider or process birth resets the delta.
        static Dictionary<int, CpuCounter> ReadCpuCounters() {
            var counters = new Dictionary<int, CpuCounter>();
            try {
                var data = new PerformanceCounterCategory("Process").ReadCategory();
                var ids = data["ID Process"];
                var ticks = data["% Processor Time"];
                var births = data["Elapsed Time"];
                foreach (string inst in ids.Keys) {
                    int pid = (int)ids[inst].RawValue;
                    if (pid <= 0 || births[inst] == null || ticks[inst] == null) continue;
                    long birth = births[inst].RawValue;
                    if (birth <= 0 || ticks[inst].RawValue < 0) continue;
                    counters[pid] = new CpuCounter { Identity = pid + "-perf-" + birth, Ticks = ticks[inst].RawValue };
                }
            } catch { } // Access denied or unavailable counters remain missing.
            return counters;
        }
    }

    /// <summary>
    /// Slice-buffered RTSS reader: frames are written into caller-supplied slice buffer and only committed
    /// when the foreground time slice passes validation (fixes 高-11 & 中-14).
    /// </summary>
    public sealed class OptionalRtssReader : IDisposable {
        MemoryMappedFile map;
        MemoryMappedViewAccessor view;
        int pid;
        long entry = -1;
        int cursor = -1;
        uint lastFrameStamp;
        readonly Stopwatch pollClock = Stopwatch.StartNew();
        double lastPollSec = -1;
        readonly int[] ring = new int[1024];
        const int BufferOffset = 924;
        const int PositionOffset = BufferOffset + 4096;
        public int Resets { get; private set; }

        public OptionalRtssReader(int targetPid) { pid = targetPid; }

        public void SetTargetPid(int newPid) {
            if (newPid != pid) {
                pid = newPid;
                entry = -1;
                cursor = -1;
                lastFrameStamp = 0;
            }
        }

        public void ResetCursor() {
            cursor = -1;
            lastFrameStamp = 0;
        }

        /// <summary>
        /// Polls new frames strictly into sliceFrames (pass null to only prime cursor).
        /// </summary>
        public void PollInto(List<double> sliceFrames, ref int sliceDropped) {
            if (pid <= 0) return;
            try {
                if (view == null) {
                    try {
                        map = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read);
                        view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                    } catch (FileNotFoundException) {
                        return; // RTSS is simply not running — do NOT count as a ring buffer reset!
                    }
                }
                if (view.Capacity < 24) { Dispose(); return; }
                uint magic = view.ReadUInt32(0);
                int version = view.ReadInt32(4);
                int size = view.ReadInt32(8);
                int offset = view.ReadInt32(12);
                int count = view.ReadInt32(16);

                if (magic != 0x52545353 || version < 0x20005 || version >= 0x30000 ||
                    size < PositionOffset + 4 || offset < 20 || count < 1 || count > 4096 ||
                    offset + (long)size * count > view.Capacity) {
                    Dispose();
                    return;
                }

                if (entry < 0 || view.ReadInt32(entry) != pid) {
                    entry = -1; cursor = -1; lastFrameStamp = 0;
                    for (int i = 0; i < count; i++) {
                        long p = offset + (long)i * size;
                        if (view.ReadInt32(p) == pid) { entry = p; break; }
                    }
                    if (entry < 0) return;
                }

                uint curEndStamp = view.ReadUInt32(entry + 272);
                int pos = view.ReadInt32(entry + PositionOffset) & 1023;
                double nowSec = pollClock.Elapsed.TotalSeconds;
                if (cursor < 0) {
                    cursor = pos;
                    lastFrameStamp = curEndStamp;
                    lastPollSec = nowSec;
                    return;
                }
                double pollElapsedMs = lastPollSec >= 0 ? (nowSec - lastPollSec) * 1000.0 : 0;
                lastPollSec = nowSec;

                int n = (pos - cursor) & 1023;
                if (n == 0) {
                    if (lastFrameStamp != 0 && curEndStamp != lastFrameStamp && unchecked(curEndStamp - lastFrameStamp) > 2500) {
                        Resets++;
                        cursor = pos;
                    }
                    lastFrameStamp = curEndStamp;
                    return;
                }
                lastFrameStamp = curEndStamp;

                if (n > 900) {
                    Resets++;
                    cursor = pos;
                    return;
                }

                int first = Math.Min(1024 - cursor, n);
                view.ReadArray(entry + BufferOffset + cursor * 4, ring, 0, first);
                if (first < n) view.ReadArray(entry + BufferOffset, ring, first, n - first);

                if (view.ReadInt32(entry) != pid) {
                    Resets++;
                    entry = -1; cursor = -1;
                    return;
                }
                cursor = pos;

                // 高-10: Cross-check sum of frame durations against wall-clock pollElapsedMs to detect ring wrap/stale frames
                double sumMs = 0;
                for (int i = 0; i < n; i++) if (ring[i] > 0 && ring[i] <= 60000000) sumMs += ring[i] / 1000.0;
                if (pollElapsedMs > 50 && sumMs > pollElapsedMs + 1200.0) {
                    Resets++;
                    return;
                }

                if (sliceFrames == null) return;
                for (int i = 0; i < n; i++) {
                    int us = ring[i];
                    if (us > 0 && us <= 60000000) sliceFrames.Add(us / 1000.0);
                    else sliceDropped++;
                }
            } catch {
                Resets++;
                Dispose();
            }
        }

        public void Dispose() {
            if (view != null) { view.Dispose(); view = null; }
            if (map != null) { map.Dispose(); map = null; }
            entry = -1; cursor = -1; lastFrameStamp = 0;
        }
    }

    public static class BenchStorage {
        internal static double GameCpuPerFrame(BenchSummary s) {
            if (s.CpuLogicalProcessors <= 0 || s.GameCpu < 0 || s.GameCpuCoverage < 0.9999 ||
                s.DurationSeconds <= 0 || s.FrameTimeSpanSeconds < s.DurationSeconds * 0.8 ||
                s.RtssResets != 0 || s.DroppedAnomalyFrames != 0 || s.GameRestarted || s.AvgFps <= 0) return -1;
            return 10.0 * s.CpuLogicalProcessors * s.GameCpu / s.AvgFps;
        }

        static void AppendPipeline(StringBuilder sb, string when, PipelineSnapshot p, string issue) {
            sb.AppendLine();
            sb.AppendLine("伴侣捕获诊断 · " + when);
            if (p == null) {
                sb.AppendLine(string.IsNullOrWhiteSpace(issue) ? "未取得本次运行的日志证据。" : "未采纳快照 · " + issue);
                return;
            }
            sb.AppendLine(p.StatusText);
            sb.AppendLine("  · 素材  " + BenchmarkCheck.Material(p) + " · " + BenchmarkCheck.Output(p));
            sb.AppendLine("  · 游戏捕获  " + p.GameText);
            sb.AppendLine("  · VTS 捕获  " + p.VtsText);
            sb.AppendLine("  · Spout  " + (p.SpoutInputRequested ? "会话曾请求接收，来源和首帧待核对" : "未见接收请求记录"));
            if (p.Camera != null) sb.AppendLine("  · 面捕输入  " + p.Camera.Describe());
            sb.AppendLine("  · 实时预览  " + p.PreviewText);
            if (p.DisplayAverage.HasValue && p.OutputAverage.HasValue)
                sb.AppendLine("  · SDK 原始均值  " + p.ProfileTime + "  OnDisplay " + p.DisplayAverage
                    + " / OnOutput " + p.OutputAverage + "（单位未标注，不能据此推断 GPU 停绘）");
            sb.AppendLine("  · 滤镜创建记录  " + p.StreamText + "（逐帧处理未知）");
            sb.AppendLine("  · 重采样  " + p.AudioText);
        }

        public static void Save(BenchSummary summary) {
            AppPaths.EnsureDirs();
            string dir = Path.Combine(AppPaths.BenchmarkRoot, summary.Id);
            Directory.CreateDirectory(dir);
            var js = new JavaScriptSerializer();
            File.WriteAllText(Path.Combine(dir, "summary.json"), js.Serialize(summary), new UTF8Encoding(false));

            var sb = new StringBuilder();
            sb.AppendLine("伴侣轻跑 MateLite 0.7.0 预览版  ·  60 秒验证报告");
            sb.AppendLine("==============================================");
            sb.AppendLine("编号：" + summary.Id + "  |  模式：" + summary.Mode + "  |  直播程序：" + summary.StreamApp + (summary.HadMixedApps ? "（含混跑）" : (summary.HadStreamAppSwitch ? "（期间有程序切换/退出）" : "")) + "  |  备注：" + (string.IsNullOrEmpty(summary.Label) ? "无" : summary.Label));
            if (!string.IsNullOrEmpty(summary.Preflight)) sb.AppendLine("开测检查  " + summary.Preflight);
            sb.AppendLine(string.Format("时间：{0}  |  有效时长：{1:F1} 秒{2}  |  CPU 覆盖率：{3:F0}%  |  GPU 3D 覆盖率：{4:F0}%",
                summary.Timestamp, summary.DurationSeconds,
                summary.CancelledByUser ? "（用户取消）" : (summary.EarlyStopped ? "（未满 60 秒）" : ""),
                summary.CpuCoverage * 100.0, summary.GpuCoverage * 100.0));
            sb.AppendLine(string.Format("核心隔离：策略{0} · 实际生效占比 {1:F0}%  |  主适配器 LUID：{2}",
                summary.IsolationOn ? "已启动" : "未启动", summary.IsolationActiveRatio * 100.0,
                string.IsNullOrEmpty(summary.GpuAdapterLuid) ? "未匹配" : summary.GpuAdapterLuid));
            sb.AppendLine();
            sb.AppendLine(string.Format("直播链路合计 CPU：{0}   |   直播链路合计 GPU 3D：{1}", Fmt(summary.StreamCpuTotal, "%"), Fmt(summary.Stream3DTotal, "%")));
            sb.AppendLine(string.Format("系统总 CPU：{0}   |   整卡 GPU 活跃率 (NVML Dev 0)：{1}   |   整卡编码器：{2}",
                Fmt(summary.SystemCpu, "%"), Fmt(summary.NvmlGpuActive, "%"), Fmt(summary.NvmlGpuEncode, "%")));
            sb.AppendLine("整卡 GPU 有效采样覆盖  " + Fmt(summary.NvmlGpuCoverage * 100, "%"));
            sb.AppendLine(string.Format("  · 伴侣界面：CPU {0} · 3D {1} · 内存 {2}", Fmt(summary.MateUiCpu, "%"), Fmt(summary.MateUi3D, "%"), Fmt(summary.MateUiMB, " MB")));
            sb.AppendLine(string.Format("  · 采集合成：CPU {0} · 3D {1}", Fmt(summary.MediaSdkCpu, "%"), Fmt(summary.MediaSdk3D, "%")));
            if (summary.ObsCpu >= 0 || summary.Obs3D >= 0) sb.AppendLine(string.Format("  · OBS Studio：CPU {0} · 3D {1}", Fmt(summary.ObsCpu, "%"), Fmt(summary.Obs3D, "%")));
            if (summary.VtsCpu >= 0 || summary.Vts3D >= 0) sb.AppendLine(string.Format("  · VTube Studio：CPU {0} · 3D {1}", Fmt(summary.VtsCpu, "%"), Fmt(summary.Vts3D, "%")));
            if (summary.FaceCpu >= 0 || summary.Face3D >= 0) sb.AppendLine(string.Format("  · 面捕进程  CPU {0} · 3D {1}", Fmt(summary.FaceCpu, "%"), Fmt(summary.Face3D, "%")));
            sb.AppendLine();
            sb.AppendLine("进程 CPU 采用整机时间占比，其他项包含未跟踪进程与采样残差。缺测显示 —。");
            sb.AppendLine(string.Format("  · 游戏（{5}）CPU {0} · 3D {1} · CPU 覆盖 {2} · 每帧累计 CPU {3}（{4} 个逻辑处理器）",
                Fmt(summary.GameCpu, "%"), Fmt(summary.Game3D, "%"), Fmt(summary.GameCpuCoverage * 100, "%"),
                Fmt(summary.GameCpuMsPerFrame, " ms"), summary.CpuLogicalProcessors, summary.Game));
            sb.AppendLine(string.Format("  · DWM CPU {0} · DWM 3D {1} · audiodg CPU {2} · System 进程 CPU {3}",
                Fmt(summary.DwmCpu, "%"), Fmt(summary.Dwm3D, "%"), Fmt(summary.AudioDgCpu, "%"), Fmt(summary.SystemProcessCpu, "%")));
            sb.AppendLine(string.Format("  · RTSS CPU {0} · 伴侣轻跑 CPU {1} · 其他 CPU {2}（覆盖 {3}）",
                Fmt(summary.RtssCpu, "%"), Fmt(summary.ToolCpu, "%"), Fmt(summary.OtherCpu, "%"), Fmt(summary.OtherCpuCoverage * 100, "%")));
            sb.AppendLine();
            sb.AppendLine("主适配器 GPU 引擎（各类型可能并行，按有效样本分别统计）");
            foreach (var pair in summary.EngineLoads) {
                var e = pair.Value;
                sb.AppendLine(string.Format("  · {0}  3D {1} · Copy {2} · Compute {3} · Video Encode {4} · Video Decode {5}",
                    pair.Key, Fmt(e.Gpu3DPercent, "%"), Fmt(e.GpuCopyPercent, "%"), Fmt(e.GpuComputePercent, "%"),
                    Fmt(e.GpuEncodePercent, "%"), Fmt(e.GpuDecodePercent, "%")));
            }
            if (summary.FrameCount > 0) {
                sb.AppendLine();
                sb.AppendLine(string.Format("游戏逐帧（{0} 帧，覆盖 {1:F1} 秒，RTSS 重置 {2} 次，异常丢弃 {3} 帧）：均帧 {4} FPS · 1% Low {5} FPS · P99 (最近秩) {6} ms · >33.3ms 长帧 {7}",
                    summary.FrameCount, summary.FrameTimeSpanSeconds, summary.RtssResets, summary.DroppedAnomalyFrames,
                    Fmt(summary.AvgFps, ""), Fmt(summary.Low1Fps, ""), Fmt(summary.P99FrameMs, ""), summary.StallsOver33Ms));
            }
            if (summary.StreamApp == "伴侣") {
                AppendPipeline(sb, "起点", summary.PipelineStart, summary.PipelineStartIssue);
                AppendPipeline(sb, "终点", summary.PipelineEnd, summary.PipelineEndIssue);
            }
            sb.AppendLine();
            sb.AppendLine("单轮只记录观测值。性能结论需在真实游戏满载下多轮交替复测。");
            var warnings = CheckParityWarnings(summary, summary);
            if (warnings.Count > 0) sb.AppendLine("测试条件提示  " + string.Join("；", warnings));
            File.WriteAllText(Path.Combine(dir, "报告.txt"), sb.ToString(), new UTF8Encoding(false));
        }

        public static List<BenchSummary> LoadAll() {
            AppPaths.EnsureDirs();
            var list = new List<BenchSummary>();
            var js = new JavaScriptSerializer();
            foreach (var dir in Directory.GetDirectories(AppPaths.BenchmarkRoot).OrderByDescending(x => x)) {
                string f = Path.Combine(dir, "summary.json");
                if (!File.Exists(f)) continue;
                try {
                    var item = js.Deserialize<BenchSummary>(File.ReadAllText(f, Encoding.UTF8));
                    if (item != null) list.Add(item);
                } catch { }
            }
            return list;
        }

        static bool OutputChanged(BenchSummary test) {
            var first = test.PipelineStart;
            var last = test.PipelineEnd;
            return first != null && last != null &&
                (first.LiveActive != last.LiveActive || first.RecordingActive != last.RecordingActive ||
                first.LiveProtocol != last.LiveProtocol);
        }

        /// <summary>
        /// Completeness and condition guard. Even two eligible samples are only one observation pair.
        /// </summary>
        public static List<string> CheckParityWarnings(BenchSummary a, BenchSummary b) {
            var w = new List<string>();
            if (a == null || b == null) return w;
            if (a.Mode != "游戏前台 60 秒" || b.Mode != "游戏前台 60 秒") w.Add("需要游戏前台 60 秒记录");
            if (a.NvmlGpuActive < 0 || b.NvmlGpuActive < 0) w.Add("整卡 GPU 活跃率缺测");
            else if (a.NvmlGpuActive < 75 || a.NvmlGpuActive > 90 || b.NvmlGpuActive < 75 || b.NvmlGpuActive > 90)
                w.Add("整卡 GPU 平均活跃率超出 75%–90% 范围");
            if (a.NvmlGpuCoverage < 0 || b.NvmlGpuCoverage < 0) w.Add("缺少整卡 GPU 采样覆盖率，仅供历史对照");
            else if (a.NvmlGpuCoverage < 0.8 || b.NvmlGpuCoverage < 0.8)
                w.Add("整卡 GPU 活跃率覆盖不足 80%");
            if (a.FrameCount < 100 || b.FrameCount < 100 || a.AvgFps <= 0 || b.AvgFps <= 0 ||
                a.Low1Fps <= 0 || b.Low1Fps <= 0 || a.P99FrameMs <= 0 || b.P99FrameMs <= 0)
                w.Add("缺少有效的 RTSS 帧时间或 1% Low");
            if (a.Mode != b.Mode) w.Add("测试模式不同（" + a.Mode + " vs " + b.Mode + "）");
            if (!string.Equals(a.Game, b.Game, StringComparison.OrdinalIgnoreCase)) w.Add("目标游戏不同");
            if (a.Live2DEnabled != b.Live2DEnabled) w.Add("Live2D 开关配置不同");
            if (a.CancelledByUser || b.CancelledByUser || a.EarlyStopped || b.EarlyStopped ||
                a.DurationSeconds < 59.999 || b.DurationSeconds < 59.999) w.Add("包含提前终止或未满 60 秒记录");
            double minD = Math.Min(a.DurationSeconds, b.DurationSeconds);
            double maxD = Math.Max(a.DurationSeconds, b.DurationSeconds);
            if (minD > 0 && maxD > minD * 1.2) w.Add("有效时长相差超过 20%");
            if (a.HadMixedApps || b.HadMixedApps || a.StreamApp == "伴侣 + OBS" || b.StreamApp == "伴侣 + OBS") w.Add("包含伴侣与 OBS 混跑时段");
            if (a.HadStreamAppSwitch || b.HadStreamAppSwitch) w.Add("采样期间直播程序发生切换或中途退出");
            if (OutputChanged(a) || OutputChanged(b)) w.Add("起止快照的推流或录制状态不一致");
            var pa = a.PipelineStart;
            var pb = b.PipelineStart;
            if (pa != null && pb != null) {
                if (pa.LiveActive == true && pb.LiveActive == true && !string.IsNullOrEmpty(pa.LiveProtocol) &&
                    !string.IsNullOrEmpty(pb.LiveProtocol) && pa.LiveProtocol != pb.LiveProtocol)
                    w.Add("两轮推流协议不同");
                if ((pa.LiveActive == true) != (pb.LiveActive == true) ||
                    (pa.RecordingActive == true) != (pb.RecordingActive == true))
                    w.Add("两轮确认的推流或录制条件不同");
            }
            if (a.GameRestarted || b.GameRestarted) w.Add("采样期间游戏进程更换");
            if (a.GpuAdapterChanged || b.GpuAdapterChanged) w.Add("采样期间主 GPU 发生变化");
            if (a.DroppedAnomalyFrames > 0 || b.DroppedAnomalyFrames > 0) w.Add("RTSS 曾丢弃异常帧");
            if (a.StreamAppPresentRatio < 0.8 || b.StreamAppPresentRatio < 0.8) w.Add("直播程序在线覆盖率低于 80%");
            if (!string.IsNullOrEmpty(a.GpuAdapterLuid) && !string.IsNullOrEmpty(b.GpuAdapterLuid) &&
                !string.Equals(a.GpuAdapterLuid, b.GpuAdapterLuid, StringComparison.OrdinalIgnoreCase)) w.Add("两次记录的主 GPU 适配器不同");
            if (a.CpuCoverage < 0.8 || b.CpuCoverage < 0.8) w.Add("链路 CPU 覆盖率低于 80%");
            if (a.GpuCoverage < 0.8 || b.GpuCoverage < 0.8) w.Add("链路 GPU 3D 覆盖率低于 80%");
            if (a.IsolationOn && a.IsolationActiveRatio < 0.8 || b.IsolationOn && b.IsolationActiveRatio < 0.8) w.Add("已开隔离但实际生效占比不足 80%");
            if (a.RtssResets > 0 || b.RtssResets > 0) w.Add("RTSS 帧缓冲曾重置");
            if ((a.FrameCount > 0 && a.DurationSeconds > 0 && a.FrameTimeSpanSeconds < a.DurationSeconds * 0.8) ||
                (b.FrameCount > 0 && b.DurationSeconds > 0 && b.FrameTimeSpanSeconds < b.DurationSeconds * 0.8))
                w.Add("RTSS 逐帧覆盖时长不足有效时长的 80%");
            return w;
        }

        public static string CompareText(BenchSummary before, BenchSummary after) {
            if (before == null || after == null) return "请至少完成两次 60 秒验证，系统将自动计算前后差值。";
            var sb = new StringBuilder();
            sb.AppendLine(string.Format("基线 A：{0} [{1}] ({2:F1}s)   →   对比 B：{3} [{4}] ({5:F1}s)",
                before.Id, before.StreamApp, before.DurationSeconds,
                after.Id, after.StreamApp, after.DurationSeconds));
            var warnings = CheckParityWarnings(before, after);
            sb.AppendLine("单对记录仅列观测差值。请在真实游戏满载下多轮交替复测。");
            if (warnings.Count > 0) sb.AppendLine("⚠ 测试条件提示  " + string.Join("；", warnings));
            sb.AppendLine("----------------------------------------------------------------");
            AppendDiff(sb, "直播链路合计 CPU", before.StreamCpuTotal, after.StreamCpuTotal, "%");
            AppendDiff(sb, "直播链路合计 3D", before.Stream3DTotal, after.Stream3DTotal, "%");
            AppendDiff(sb, "采集合成 3D", before.MediaSdk3D, after.MediaSdk3D, "%");
            AppendDiff(sb, "伴侣界面 CPU", before.MateUiCpu, after.MateUiCpu, "%");
            AppendDiff(sb, "OBS CPU", before.ObsCpu, after.ObsCpu, "%");
            AppendDiff(sb, "OBS 3D", before.Obs3D, after.Obs3D, "%");
            AppendDiff(sb, "VTS CPU", before.VtsCpu, after.VtsCpu, "%");
            AppendDiff(sb, "面捕 CPU", before.FaceCpu, after.FaceCpu, "%");
            AppendDiff(sb, "VTS 3D", before.Vts3D, after.Vts3D, "%");
            AppendDiff(sb, "面捕 3D", before.Face3D, after.Face3D, "%");
            AppendDiff(sb, "系统总 CPU", before.SystemCpu, after.SystemCpu, "%");
            AppendDiff(sb, "整卡 GPU 活跃率", before.NvmlGpuActive, after.NvmlGpuActive, "%");
            AppendDiff(sb, "游戏 CPU", before.GameCpu, after.GameCpu, "%");
            AppendDiff(sb, "每帧累计 CPU", before.GameCpuMsPerFrame, after.GameCpuMsPerFrame, " ms");
            AppendDiff(sb, "游戏 3D", before.Game3D, after.Game3D, "%");
            AppendDiff(sb, "DWM CPU", before.DwmCpu, after.DwmCpu, "%");
            AppendDiff(sb, "DWM 3D", before.Dwm3D, after.Dwm3D, "%");
            AppendDiff(sb, "audiodg CPU", before.AudioDgCpu, after.AudioDgCpu, "%");
            AppendDiff(sb, "System 进程 CPU", before.SystemProcessCpu, after.SystemProcessCpu, "%");
            AppendDiff(sb, "RTSS CPU", before.RtssCpu, after.RtssCpu, "%");
            AppendDiff(sb, "轻跑 CPU", before.ToolCpu, after.ToolCpu, "%");
            AppendDiff(sb, "其他 CPU", before.OtherCpu, after.OtherCpu, "%");
            if (before.AvgFps > 0 && after.AvgFps > 0) {
                AppendDiff(sb, "游戏平均帧率", before.AvgFps, after.AvgFps, " FPS");
                AppendDiff(sb, "游戏 1% Low", before.Low1Fps, after.Low1Fps, " FPS");
                AppendDiff(sb, "P99 帧时间", before.P99FrameMs, after.P99FrameMs, " ms");
            }
            return sb.ToString();
        }

        public static double NearestRankPercentile(double[] sorted, double p) {
            if (sorted == null || sorted.Length == 0) return -1;
            int idx = (int)Math.Ceiling(p * sorted.Length) - 1;
            idx = Math.Max(0, Math.Min(sorted.Length - 1, idx));
            return sorted[idx];
        }

        static void AppendDiff(StringBuilder sb, string label, double a, double b, string unit) {
            if (a < 0 && b < 0) return;
            string delta = "—";
            string verdict = "";
            if (a >= 0 && b >= 0) {
                double d = b - a;
                string du = unit == "%" ? " pp" : unit;
                delta = d.ToString("+0.00;-0.00;0.00") + du;
                verdict = "  [仅观测]";
            }
            sb.AppendLine(string.Format("{0,-14}  A: {1,-10}  B: {2,-10}  变化: {3}{4}",
                label, Fmt(a, unit), Fmt(b, unit), delta, verdict));
        }

        public static string Fmt(double v, string unit) {
            if (v < 0 || double.IsNaN(v)) return "—";
            return v.ToString(unit == " MB" ? "F0" : "F2") + unit;
        }
    }
}
