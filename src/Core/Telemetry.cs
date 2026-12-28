using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace MateLite.Core {
    public sealed class ComponentMetrics {
        public string Key = "";
        public string Name = "";
        public bool Running;
        public int ProcessCount;
        public double CpuPercent = -1;
        public double Gpu3DPercent = -1;
        public double GpuEncodePercent = -1;
        public double MemoryMB = -1;
    }

    public sealed class TelemetrySnapshot {
        public double SystemCpu = -1;
        public double TotalGpu3D = -1;
        public double TotalGpuEncode = -1;
        public double UsedVramMB = -1;
        public double FreeRamMB = -1;
        public double StreamPipelineCpu = -1;
        public double StreamPipelineGpu3D = -1;
        public double ToolCpu = -1;
        public List<ComponentMetrics> Components = new List<ComponentMetrics>();
    }

    public sealed class BenchSummary {
        public string Id = "";
        public string Timestamp = "";
        public string Mode = ""; // "直播 60 秒" or "游戏前台 60 秒"
        public string Label = "";
        public string Game = "";
        public bool IsolationOn;
        public double DurationSeconds;
        public int Samples;
        public double SystemCpu;
        public double TotalGpu3D;
        public double TotalGpuEncode;
        public double MateUiCpu;
        public double MateUi3D;
        public double MateUiMB;
        public double MediaSdkCpu;
        public double MediaSdk3D;
        public double VtsCpu;
        public double Vts3D;
        public double FaceCpu;
        public double Face3D;
        public double ObsCpu;
        public double Obs3D;
        public double StreamCpuTotal;
        public double Stream3DTotal;
        // Optional RTSS frame stats (-1 if RTSS not used)
        public int FrameCount;
        public double AvgFps = -1;
        public double Low1Fps = -1;
        public double P99FrameMs = -1;
        public int StallsOver33Ms;
    }

    /// <summary>
    /// Low-overhead real-time monitor (NVML + Win32 GetProcessTimes + GPU Engine counters).
    /// Zero game memory/CPU intrusion; RTSS frame polling is strictly optional.
    /// </summary>
    public sealed class TelemetryEngine : IDisposable {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetProcessTimes(IntPtr h, out long birth, out long exit, out long kernel, out long user);

        [DllImport("kernel32.dll")]
        static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx([In, Out] ulong[] data);

        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlInit_v2();
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlShutdown();
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr dev);
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out ulong rates);
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetEncoderUtilization(IntPtr dev, out uint util, out uint period);
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr dev, out NvmlMemInfo mem);

        [StructLayout(LayoutKind.Sequential)]
        struct NvmlMemInfo {
            public ulong Total;
            public ulong Free;
            public ulong Used;
        }

        IntPtr nvmlDev;
        bool nvmlReady;
        readonly Stopwatch clock = Stopwatch.StartNew();
        double lastTime = -1;
        long lastIdle, lastKernel, lastUser;
        Dictionary<string, double> lastProcCpu = new Dictionary<string, double>();
        Dictionary<string, long> lastGpuTicks = new Dictionary<string, long>();

        public TelemetryEngine() {
            try {
                if (nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out nvmlDev) == 0) {
                    nvmlReady = true;
                }
            } catch { nvmlReady = false; }
        }

        public void Dispose() {
            if (nvmlReady) {
                try { nvmlShutdown(); } catch { }
                nvmlReady = false;
                nvmlDev = IntPtr.Zero;
            }
        }

        public TelemetrySnapshot Sample(string gameProcess, bool includeLive2D) {
            var snap = new TelemetrySnapshot();
            double now = clock.Elapsed.TotalSeconds;
            double dt = lastTime >= 0 ? now - lastTime : 0;

            // System CPU
            long idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user)) {
                if (lastTime >= 0) {
                    long total = (kernel - lastKernel) + (user - lastUser);
                    long busy = total - (idle - lastIdle);
                    if (total > 0) snap.SystemCpu = Math.Max(0, Math.Min(100, 100.0 * busy / total));
                }
                lastIdle = idle; lastKernel = kernel; lastUser = user;
            }

            // Free RAM
            var memBuf = new ulong[8];
            memBuf[0] = 64;
            if (GlobalMemoryStatusEx(memBuf)) snap.FreeRamMB = memBuf[2] / 1048576.0;

            // NVML GPU & Encoder & VRAM
            if (nvmlReady && nvmlDev != IntPtr.Zero) {
                try {
                    ulong util;
                    if (nvmlDeviceGetUtilizationRates(nvmlDev, out util) == 0) snap.TotalGpu3D = (uint)util;
                    uint enc, per;
                    if (nvmlDeviceGetEncoderUtilization(nvmlDev, out enc, out per) == 0) snap.TotalGpuEncode = enc;
                    NvmlMemInfo mi;
                    if (nvmlDeviceGetMemoryInfo(nvmlDev, out mi) == 0) snap.UsedVramMB = mi.Used / 1048576.0;
                } catch { }
            }

            var groups = new List<ComponentMetrics> {
                new ComponentMetrics { Key = "mate_ui", Name = "伴侣界面 (Electron)" },
                new ComponentMetrics { Key = "media_sdk", Name = "采集合成 (MediaSDK)" },
                new ComponentMetrics { Key = "vts", Name = "Live2D (VTube Studio)" },
                new ComponentMetrics { Key = "face", Name = "NVIDIA 面捕" },
                new ComponentMetrics { Key = "obs", Name = "OBS Studio" },
                new ComponentMetrics { Key = "game", Name = string.IsNullOrEmpty(gameProcess) ? "目标游戏" : "游戏 (" + gameProcess + ")" },
                new ComponentMetrics { Key = "tool", Name = "伴侣轻跑自身" }
            };
            var byKey = groups.ToDictionary(g => g.Key);
            var pidToKey = new Dictionary<int, string>();
            var nextProcCpu = new Dictionary<string, double>();

            var procs = Process.GetProcesses();
            try {
                foreach (var p in procs) {
                    try {
                        string n = p.ProcessName;
                        string key = null;
                        if (string.Equals(n, "直播伴侣", StringComparison.OrdinalIgnoreCase)) key = "mate_ui";
                        else if (string.Equals(n, "MediaSDK_Server", StringComparison.OrdinalIgnoreCase)) key = "media_sdk";
                        else if (includeLive2D && string.Equals(n, "VTube Studio", StringComparison.OrdinalIgnoreCase)) key = "vts";
                        else if (includeLive2D && string.Equals(n, "ExpressionApp", StringComparison.OrdinalIgnoreCase)) key = "face";
                        else if (string.Equals(n, "obs64", StringComparison.OrdinalIgnoreCase) || string.Equals(n, "obs-browser-page", StringComparison.OrdinalIgnoreCase)) key = "obs";
                        else if (!string.IsNullOrEmpty(gameProcess) && string.Equals(n, gameProcess, StringComparison.OrdinalIgnoreCase)) key = "game";
                        else if (p.Id == Process.GetCurrentProcess().Id) key = "tool";
                        if (key == null) continue;

                        var cm = byKey[key];
                        cm.Running = true;
                        cm.ProcessCount++;
                        pidToKey[p.Id] = key;

                        // For game process: only read GPU engine counters, never touch game memory/times
                        if (key == "game") continue;

                        double mb = p.WorkingSet64 / 1048576.0;
                        cm.MemoryMB = cm.MemoryMB < 0 ? mb : cm.MemoryMB + mb;

                        string id;
                        double cpuSec = ReadProcessCpuSeconds(p.Id, out id);
                        if (id != null && !double.IsNaN(cpuSec)) {
                            nextProcCpu[id] = cpuSec;
                            double prev;
                            if (dt > 0 && lastProcCpu.TryGetValue(id, out prev) && cpuSec >= prev) {
                                double pct = 100.0 * (cpuSec - prev) / dt / Environment.ProcessorCount;
                                cm.CpuPercent = cm.CpuPercent < 0 ? pct : cm.CpuPercent + pct;
                            }
                        }
                    } catch { }
                }
            } finally {
                foreach (var p in procs) p.Dispose();
            }

            // Per-process GPU Engine counters (3D & VideoEncode)
            var nextGpuTicks = new Dictionary<string, long>();
            try {
                if (pidToKey.Count > 0) {
                    var data = new PerformanceCounterCategory("GPU Engine").ReadCategory()["Running Time"];
                    if (data != null) {
                        foreach (string inst in data.Keys) {
                            if (!inst.StartsWith("pid_", StringComparison.OrdinalIgnoreCase)) continue;
                            int cut = inst.IndexOf('_', 4);
                            int pid;
                            string key;
                            if (cut <= 4 || !int.TryParse(inst.Substring(4, cut - 4), out pid) || !pidToKey.TryGetValue(pid, out key)) continue;
                            var m = Regex.Match(inst, @"_engtype_(3d|videoencode)$", RegexOptions.IgnoreCase);
                            if (!m.Success) continue;
                            long raw = data[inst].RawValue;
                            nextGpuTicks[inst] = raw;
                            long prev;
                            if (dt > 0 && lastGpuTicks.TryGetValue(inst, out prev) && raw >= prev) {
                                double load = (raw - prev) / 100000.0 / dt;
                                var cm = byKey[key];
                                if (string.Equals(m.Groups[1].Value, "3d", StringComparison.OrdinalIgnoreCase)) {
                                    cm.Gpu3DPercent = cm.Gpu3DPercent < 0 ? load : cm.Gpu3DPercent + load;
                                } else {
                                    cm.GpuEncodePercent = cm.GpuEncodePercent < 0 ? load : cm.GpuEncodePercent + load;
                                }
                            }
                        }
                    }
                }
            } catch { }

            lastProcCpu = nextProcCpu;
            lastGpuTicks = nextGpuTicks;
            lastTime = now;

            // Aggregate live streaming pipeline load (Companion + MediaSDK + Live2D + Face)
            double pipeCpu = 0, pipe3D = 0;
            bool anyCpu = false, any3D = false;
            foreach (var k in new[] { "mate_ui", "media_sdk", "vts", "face" }) {
                var c = byKey[k];
                if (c.CpuPercent >= 0) { pipeCpu += c.CpuPercent; anyCpu = true; }
                if (c.Gpu3DPercent >= 0) { pipe3D += c.Gpu3DPercent; any3D = true; }
            }
            snap.StreamPipelineCpu = anyCpu ? pipeCpu : -1;
            snap.StreamPipelineGpu3D = any3D ? pipe3D : -1;
            snap.ToolCpu = byKey["tool"].CpuPercent;
            snap.Components = groups.Where(g => g.Key != "tool" && (g.Running || g.Key == "mate_ui" || g.Key == "media_sdk" || (includeLive2D && (g.Key == "vts" || g.Key == "face")))).ToList();
            return snap;
        }

        static double ReadProcessCpuSeconds(int pid, out string identity) {
            identity = null;
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return double.NaN;
            try {
                long birth, exit, k, u;
                if (!GetProcessTimes(h, out birth, out exit, out k, out u)) return double.NaN;
                identity = pid + "-" + birth;
                return (k + u) / 10000000.0;
            } finally { CloseHandle(h); }
        }
    }

    /// <summary>
    /// Strictly optional read-only RTSS shared memory frame-time reader.
    /// Never requires RTSS to be installed; gracefully degrades to pure load benchmark.
    /// </summary>
    public sealed class OptionalRtssReader : IDisposable {
        MemoryMappedFile map;
        MemoryMappedViewAccessor view;
        readonly int pid;
        long entry = -1;
        int cursor = -1;
        readonly int[] ring = new int[1024];
        const int BufferOffset = 924;
        const int PositionOffset = BufferOffset + 4096;
        public readonly List<double> FrameMs = new List<double>();

        public OptionalRtssReader(int targetPid) { pid = targetPid; }

        public void Poll() {
            if (pid <= 0) return;
            try {
                if (view == null) {
                    map = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read);
                    view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                }
                if (view.ReadUInt32(0) != 0x52545353) return;
                int size = view.ReadInt32(8), offset = view.ReadInt32(12), count = view.ReadInt32(16);
                if (entry < 0 || view.ReadInt32(entry) != pid) {
                    entry = -1; cursor = -1;
                    for (int i = 0; i < count; i++) {
                        long p = offset + (long)i * size;
                        if (view.ReadInt32(p) == pid) { entry = p; break; }
                    }
                    if (entry < 0) return;
                }
                int pos = view.ReadInt32(entry + PositionOffset) & 1023;
                if (cursor < 0) { cursor = pos; return; }
                int n = (pos - cursor) & 1023;
                if (n <= 0) return;
                int first = Math.Min(1024 - cursor, n);
                view.ReadArray(entry + BufferOffset + cursor * 4, ring, 0, first);
                if (first < n) view.ReadArray(entry + BufferOffset, ring, first, n - first);
                cursor = pos;
                for (int i = 0; i < n; i++) {
                    if (ring[i] > 0 && ring[i] < 2000000) FrameMs.Add(ring[i] / 1000.0);
                }
            } catch {
                Dispose();
            }
        }

        public void Dispose() {
            if (view != null) { view.Dispose(); view = null; }
            if (map != null) { map.Dispose(); map = null; }
            entry = -1; cursor = -1;
        }
    }

    public static class BenchStorage {
        public static void Save(BenchSummary summary) {
            AppPaths.EnsureDirs();
            string dir = Path.Combine(AppPaths.BenchmarkRoot, summary.Id);
            Directory.CreateDirectory(dir);
            var js = new JavaScriptSerializer();
            File.WriteAllText(Path.Combine(dir, "summary.json"), js.Serialize(summary), Encoding.UTF8);

            var sb = new StringBuilder();
            sb.AppendLine("伴侣轻跑 MateLite 0.6 预览版  ·  60 秒验证报告");
            sb.AppendLine("=========================================");
            sb.AppendLine("编号：" + summary.Id + "  |  模式：" + summary.Mode + "  |  备注：" + (string.IsNullOrEmpty(summary.Label) ? "无" : summary.Label));
            sb.AppendLine("时间：" + summary.Timestamp + "  |  有效时长：" + summary.DurationSeconds.ToString("F1") + " 秒  |  核心隔离：" + (summary.IsolationOn ? "开启" : "关闭"));
            sb.AppendLine();
            sb.AppendLine(string.Format("直播链路合计 CPU：{0}   |   直播链路合计 GPU 3D：{1}", Fmt(summary.StreamCpuTotal, "%"), Fmt(summary.Stream3DTotal, "%")));
            sb.AppendLine(string.Format("系统总 CPU：{0}   |   整卡 GPU：{1}   |   整卡编码器：{2}", Fmt(summary.SystemCpu, "%"), Fmt(summary.TotalGpu3D, "%"), Fmt(summary.TotalGpuEncode, "%")));
            sb.AppendLine(string.Format("  · 伴侣界面：CPU {0} · 3D {1} · 内存 {2}", Fmt(summary.MateUiCpu, "%"), Fmt(summary.MateUi3D, "%"), Fmt(summary.MateUiMB, " MB")));
            sb.AppendLine(string.Format("  · 采集合成：CPU {0} · 3D {1}", Fmt(summary.MediaSdkCpu, "%"), Fmt(summary.MediaSdk3D, "%")));
            if (summary.VtsCpu >= 0 || summary.FaceCpu >= 0) {
                sb.AppendLine(string.Format("  · VTube Studio：CPU {0} · 3D {1}", Fmt(summary.VtsCpu, "%"), Fmt(summary.Vts3D, "%")));
                sb.AppendLine(string.Format("  · NVIDIA 面捕：CPU {0} · 3D {1}", Fmt(summary.FaceCpu, "%"), Fmt(summary.Face3D, "%")));
            }
            if (summary.ObsCpu >= 0) {
                sb.AppendLine(string.Format("  · OBS Studio：CPU {0} · 3D {1}", Fmt(summary.ObsCpu, "%"), Fmt(summary.Obs3D, "%")));
            }
            if (summary.FrameCount >= 100) {
                sb.AppendLine();
                sb.AppendLine(string.Format("游戏逐帧（{0} 帧）：均帧 {1} FPS · 1% Low {2} FPS · P99 {3} ms · >33.3ms 长帧 {4}",
                    summary.FrameCount, summary.AvgFps.ToString("F1"), summary.Low1Fps.ToString("F1"),
                    summary.P99FrameMs.ToString("F2"), summary.StallsOver33Ms));
            }
            File.WriteAllText(Path.Combine(dir, "报告.txt"), sb.ToString(), Encoding.UTF8);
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

        public static string CompareText(BenchSummary before, BenchSummary after) {
            if (before == null || after == null) return "请至少完成两次 60 秒验证（如优化前与优化后），系统将自动计算收益差值。";
            var sb = new StringBuilder();
            sb.AppendLine(string.Format("基线 A：{0} ({1})   →   对比 B：{2} ({3})",
                before.Id, string.IsNullOrEmpty(before.Label) ? before.Mode : before.Label,
                after.Id, string.IsNullOrEmpty(after.Label) ? after.Mode : after.Label));
            sb.AppendLine("----------------------------------------------------------------");
            AppendDiff(sb, "直播链路合计 CPU", before.StreamCpuTotal, after.StreamCpuTotal, "%", false);
            AppendDiff(sb, "直播链路合计 3D", before.Stream3DTotal, after.Stream3DTotal, "%", false);
            AppendDiff(sb, "采集合成 3D", before.MediaSdk3D, after.MediaSdk3D, "%", false);
            AppendDiff(sb, "伴侣界面 CPU", before.MateUiCpu, after.MateUiCpu, "%", false);
            AppendDiff(sb, "VTS + 面捕 CPU", SumPos(before.VtsCpu, before.FaceCpu), SumPos(after.VtsCpu, after.FaceCpu), "%", false);
            AppendDiff(sb, "VTS + 面捕 3D", SumPos(before.Vts3D, before.Face3D), SumPos(after.Vts3D, after.Face3D), "%", false);
            AppendDiff(sb, "系统总 CPU", before.SystemCpu, after.SystemCpu, "%", false);
            AppendDiff(sb, "整卡 GPU 3D", before.TotalGpu3D, after.TotalGpu3D, "%", false);
            if (before.AvgFps > 0 && after.AvgFps > 0) {
                AppendDiff(sb, "游戏平均帧率", before.AvgFps, after.AvgFps, " FPS", true);
                AppendDiff(sb, "游戏 1% Low", before.Low1Fps, after.Low1Fps, " FPS", true);
                AppendDiff(sb, "P99 帧时间", before.P99FrameMs, after.P99FrameMs, " ms", false);
            }
            return sb.ToString();
        }

        static double SumPos(double a, double b) {
            if (a < 0 && b < 0) return -1;
            return Math.Max(0, a) + Math.Max(0, b);
        }

        static void AppendDiff(StringBuilder sb, string label, double a, double b, string unit, bool higherBetter) {
            if (a < 0 && b < 0) return;
            string delta = "—";
            string verdict = "";
            if (a >= 0 && b >= 0) {
                double d = b - a;
                string du = unit == "%" ? " pp" : unit;
                delta = d.ToString("+0.00;-0.00;0.00") + du;
                if (Math.Abs(d) >= (unit == "%" ? 0.3 : 1.0)) {
                    bool good = higherBetter ? d > 0 : d < 0;
                    verdict = good ? "  [改善]" : "  [变差]";
                }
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
