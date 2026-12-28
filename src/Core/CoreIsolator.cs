using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace MateLite.Core {
    public sealed class IsolationPolicy {
        public string GameProcess = "";
        public bool AlwaysActive = false;
        public bool IsolateMateUi = true;
        public bool IsolateLive2D = true;
        public bool CapElectronCpu = true;
        public int ElectronCpuCapPercent = 15;
        public bool LowerPriority = true;
        public int DelaySeconds = 3;
        public bool StopRequested = false;
    }

    public sealed class IsolationStatus {
        public string State = "未开启";
        public bool Active;
        public bool WaitingGame;
        public int IsolatedProcesses;
        public int CappedRenderers;
        public int EcoProcesses;
        public int Errors;
        public int LastErrorCode;
        public string IsolatedCoresLabel = "";
        public string Detail = "";
    }

    /// <summary>
    /// Real CPU Core Isolation (Win32 CPU Sets) + Job Object CPU Rate Control for Electron UI renderers.
    /// Strictly protects MediaSDK_Server.exe, RemoteAudioHost.exe, and the game process.
    /// </summary>
    public static class CoreIsolator {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetProcessDefaultCpuSets(IntPtr process, uint[] cpuSetIds, uint cpuSetIdCount);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetProcessInformation(IntPtr h, int type, ref PowerThrottling state, int len);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetProcessInformation(IntPtr h, int type, ref PowerThrottling state, int len);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, ref JOBOBJECT_CPU_RATE_CONTROL_INFORMATION info, int length);

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);

        [DllImport("ntdll.dll")]
        static extern int NtQueryInformationProcess(IntPtr h, int infoClass, IntPtr buf, int size, out int retLen);

        [StructLayout(LayoutKind.Sequential)]
        struct PowerThrottling {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_CPU_RATE_CONTROL_INFORMATION {
            public uint ControlFlags;
            public uint CpuRate; // 1..10000 (units of 0.01%)
        }

        const uint PROCESS_SET_INFORMATION = 0x0200;
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        const uint PROCESS_SET_QUOTA = 0x0100;
        const uint PROCESS_TERMINATE = 0x0001;
        const int JobObjectCpuRateControlInformation = 15;
        const uint JOB_OBJECT_CPU_RATE_CONTROL_ENABLE = 0x1;
        const uint JOB_OBJECT_CPU_RATE_CONTROL_HARD_CAP = 0x4;

        sealed class TrackedProcess : IDisposable {
            public int Pid;
            public string Role;
            public IntPtr Handle;
            public bool CpuSetApplied;
            public bool PriorityApplied;
            public bool EcoApplied;
            public bool JobAssigned;
            public PowerThrottling SavedPower;
            public ProcessPriorityClass SavedPriority = ProcessPriorityClass.Normal;

            public void Dispose() {
                if (Handle != IntPtr.Zero) {
                    CloseHandle(Handle);
                    Handle = IntPtr.Zero;
                }
            }
        }

        public static bool NeedsElevationForMate() {
            var ps = Process.GetProcessesByName("直播伴侣");
            try {
                if (ps.Length == 0) return false;
                foreach (var p in ps) {
                    IntPtr h = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                    if (h == IntPtr.Zero) {
                        int err = Marshal.GetLastWin32Error();
                        if (err == 5) return true;
                    } else {
                        CloseHandle(h);
                    }
                }
                return false;
            } finally {
                foreach (var p in ps) p.Dispose();
            }
        }

        public static string ClassifyMateSubprocess(int pid) {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return "unknown";
            IntPtr buf = Marshal.AllocHGlobal(32768);
            try {
                int len;
                if (NtQueryInformationProcess(h, 60, buf, 32768, out len) != 0) return "main";
                ushort byteLen = (ushort)Marshal.ReadInt16(buf, 0);
                IntPtr strPtr = Marshal.ReadIntPtr(buf, 8);
                if (strPtr == IntPtr.Zero || byteLen == 0) return "main";
                string cmd = Marshal.PtrToStringUni(strPtr, byteLen / 2) ?? "";
                if (cmd.IndexOf("--type=renderer", StringComparison.OrdinalIgnoreCase) >= 0) return "renderer";
                if (cmd.IndexOf("--type=gpu-process", StringComparison.OrdinalIgnoreCase) >= 0) return "gpu";
                if (cmd.IndexOf("--type=utility", StringComparison.OrdinalIgnoreCase) >= 0) return "utility";
                return cmd.IndexOf("--type=", StringComparison.OrdinalIgnoreCase) >= 0 ? "other" : "main";
            } catch {
                return "main";
            } finally {
                Marshal.FreeHGlobal(buf);
                CloseHandle(h);
            }
        }

        static bool IsForegroundProcess(string procName) {
            if (string.IsNullOrWhiteSpace(procName)) return false;
            int fgPid;
            GetWindowThreadProcessId(GetForegroundWindow(), out fgPid);
            if (fgPid <= 0) return false;
            try {
                using (var p = Process.GetProcessById(fgPid)) {
                    return string.Equals(p.ProcessName, procName, StringComparison.OrdinalIgnoreCase);
                }
            } catch { return false; }
        }

        static bool IsMateForeground() {
            int fgPid;
            GetWindowThreadProcessId(GetForegroundWindow(), out fgPid);
            if (fgPid <= 0) return true;
            try {
                using (var p = Process.GetProcessById(fgPid)) {
                    return string.Equals(p.ProcessName, "直播伴侣", StringComparison.OrdinalIgnoreCase);
                }
            } catch { return false; }
        }

        public static int RunWorker(int parentPid, string pipeName) {
            var topo = CpuTopology.Detect();
            var policy = new IsolationPolicy();
            var status = new IsolationStatus {
                State = "等待配置",
                IsolatedCoresLabel = topo.IsolatedRangeLabel
            };
            object sync = new object();
            bool running = true;
            var js = new JavaScriptSerializer();

            // Pipe listener thread: receives IsolationPolicy JSON, replies with IsolationStatus JSON
            var pipeThread = new Thread(delegate() {
                while (running) {
                    try {
                        using (var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.None)) {
                            server.WaitForConnection();
                            using (var reader = new StreamReader(server, Encoding.UTF8, false, 4096, true))
                            using (var writer = new StreamWriter(server, Encoding.UTF8, 4096, true)) {
                                string line = reader.ReadLine();
                                if (!string.IsNullOrEmpty(line)) {
                                    var incoming = js.Deserialize<IsolationPolicy>(line);
                                    if (incoming != null) {
                                        lock (sync) {
                                            policy = incoming;
                                            if (policy.StopRequested) running = false;
                                        }
                                    }
                                }
                                string reply;
                                lock (sync) { reply = js.Serialize(status); }
                                writer.WriteLine(reply);
                                writer.Flush();
                            }
                        }
                    } catch {
                        Thread.Sleep(150);
                    }
                }
            });
            pipeThread.IsBackground = true;
            pipeThread.Start();

            var tracked = new Dictionary<int, TrackedProcess>();
            IntPtr rendererJob = IntPtr.Zero;
            int currentJobCap = 0;
            var fgWatch = new Stopwatch();
            long nextScanMs = 0;

            Action releaseAll = delegate() {
                foreach (var kv in tracked.ToArray()) {
                    RestoreTracked(kv.Value);
                    kv.Value.Dispose();
                    tracked.Remove(kv.Key);
                }
                if (rendererJob != IntPtr.Zero) {
                    // Disable rate control before closing job handle
                    var off = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION { ControlFlags = 0, CpuRate = 0 };
                    SetInformationJobObject(rendererJob, JobObjectCpuRateControlInformation, ref off, Marshal.SizeOf(off));
                    CloseHandle(rendererJob);
                    rendererJob = IntPtr.Zero;
                    currentJobCap = 0;
                }
            };

            try {
                while (running) {
                    try {
                        using (var parent = Process.GetProcessById(parentPid)) {
                            if (parent.HasExited) break;
                        }
                    } catch { break; }

                    IsolationPolicy pol;
                    lock (sync) { pol = policy; }
                    if (pol.StopRequested) break;

                    bool shouldActivate = pol.AlwaysActive
                        ? !IsMateForeground()
                        : IsForegroundProcess(pol.GameProcess);

                    if (shouldActivate) {
                        if (!fgWatch.IsRunning) fgWatch.Restart();
                    } else {
                        fgWatch.Reset();
                        nextScanMs = 0;
                    }

                    bool ready = shouldActivate && fgWatch.Elapsed.TotalSeconds >= Math.Max(0, pol.DelaySeconds);

                    if (!ready) {
                        if (tracked.Count > 0 || rendererJob != IntPtr.Zero) {
                            releaseAll();
                        }
                        lock (sync) {
                            status.Active = false;
                            status.WaitingGame = !shouldActivate;
                            status.IsolatedProcesses = 0;
                            status.CappedRenderers = 0;
                            status.EcoProcesses = 0;
                            status.Errors = 0;
                            status.LastErrorCode = 0;
                            status.State = shouldActivate ? "延迟缓冲中…" : (pol.AlwaysActive ? "伴侣在前台 · 已暂停" : "等待游戏进入前台");
                            status.Detail = topo.StrategySummary;
                        }
                        Thread.Sleep(500);
                        continue;
                    }

                    // Ensure Job Object for Electron renderers if enabled
                    if (pol.CapElectronCpu) {
                        int capPct = Math.Max(5, Math.Min(50, pol.ElectronCpuCapPercent));
                        if (rendererJob == IntPtr.Zero) {
                            rendererJob = CreateJobObject(IntPtr.Zero, null);
                            currentJobCap = 0;
                        }
                        if (rendererJob != IntPtr.Zero && currentJobCap != capPct) {
                            var rate = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION {
                                ControlFlags = JOB_OBJECT_CPU_RATE_CONTROL_ENABLE | JOB_OBJECT_CPU_RATE_CONTROL_HARD_CAP,
                                CpuRate = (uint)(capPct * 100)
                            };
                            if (SetInformationJobObject(rendererJob, JobObjectCpuRateControlInformation, ref rate, Marshal.SizeOf(rate))) {
                                currentJobCap = capPct;
                            }
                        }
                    } else if (rendererJob != IntPtr.Zero) {
                        var off = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION { ControlFlags = 0, CpuRate = 0 };
                        SetInformationJobObject(rendererJob, JobObjectCpuRateControlInformation, ref off, Marshal.SizeOf(off));
                        CloseHandle(rendererJob);
                        rendererJob = IntPtr.Zero;
                        currentJobCap = 0;
                    }

                    // Prune exited tracked processes
                    foreach (var kv in tracked.ToArray()) {
                        try {
                            using (var p = Process.GetProcessById(kv.Key)) {
                                if (p.HasExited) {
                                    kv.Value.Dispose();
                                    tracked.Remove(kv.Key);
                                }
                            }
                        } catch {
                            kv.Value.Dispose();
                            tracked.Remove(kv.Key);
                        }
                    }

                    int errors = 0;
                    int lastErr = 0;
                    if (fgWatch.ElapsedMilliseconds >= nextScanMs) {
                        nextScanMs = fgWatch.ElapsedMilliseconds + 3500;
                        var procs = Process.GetProcesses();
                        try {
                            foreach (var p in procs) {
                                try {
                                    if (tracked.ContainsKey(p.Id)) continue;
                                    string name = p.ProcessName;
                                    // NEVER touch protected encoding/audio or target game!
                                    if (string.Equals(name, "MediaSDK_Server", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "RemoteAudioHost", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, pol.GameProcess, StringComparison.OrdinalIgnoreCase))
                                        continue;

                                    string role = null;
                                    bool isElectronRenderer = false;
                                    if (pol.IsolateMateUi && string.Equals(name, "直播伴侣", StringComparison.OrdinalIgnoreCase)) {
                                        string sub = ClassifyMateSubprocess(p.Id);
                                        if (sub == "renderer" || sub == "utility" || sub == "gpu" || sub == "other") {
                                            role = "mate-" + sub;
                                            isElectronRenderer = (sub == "renderer");
                                        }
                                    } else if (pol.IsolateMateUi && (
                                        string.Equals(name, "GPU_Detect", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "RemoteSystemStatisticHost", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "MediaAnalyze", StringComparison.OrdinalIgnoreCase))) {
                                        role = "mate-helper";
                                    } else if (pol.IsolateLive2D && (
                                        string.Equals(name, "VTube Studio", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "ExpressionApp", StringComparison.OrdinalIgnoreCase))) {
                                        role = "live2d";
                                    }

                                    if (role == null) continue;

                                    uint access = PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION;
                                    if (isElectronRenderer && pol.CapElectronCpu) access |= PROCESS_SET_QUOTA | PROCESS_TERMINATE;

                                    IntPtr h = OpenProcess(access, false, p.Id);
                                    if (h == IntPtr.Zero && (access & PROCESS_SET_QUOTA) != 0) {
                                        // Retry without quota/terminate if denied
                                        h = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                                    }
                                    if (h == IntPtr.Zero) {
                                        int err = Marshal.GetLastWin32Error();
                                        if (err != 87) {
                                            errors++;
                                            if (lastErr != 5) lastErr = err;
                                        }
                                        continue;
                                    }

                                    var tp = new TrackedProcess { Pid = p.Id, Role = role, Handle = h };
                                    // 1. CPU Sets Soft Isolation (preferred on Windows 10/11)
                                    if (topo.IsolatedCpuSetIds.Length > 0) {
                                        if (SetProcessDefaultCpuSets(h, topo.IsolatedCpuSetIds, (uint)topo.IsolatedCpuSetIds.Length)) {
                                            tp.CpuSetApplied = true;
                                        }
                                    }
                                    // 2. Job Object CPU Rate Cap for Electron renderer ONLY
                                    if (isElectronRenderer && pol.CapElectronCpu && rendererJob != IntPtr.Zero) {
                                        if (AssignProcessToJobObject(rendererJob, h)) {
                                            tp.JobAssigned = true;
                                        }
                                    }
                                    // 3. Priority + EcoQoS for non-Live2D Electron/helper processes
                                    if (pol.LowerPriority && role != "live2d") {
                                        try {
                                            if (p.PriorityClass == ProcessPriorityClass.Normal) {
                                                tp.SavedPriority = p.PriorityClass;
                                                p.PriorityClass = ProcessPriorityClass.BelowNormal;
                                                tp.PriorityApplied = true;
                                            }
                                            var saved = new PowerThrottling { Version = 1 };
                                            if (GetProcessInformation(h, 4, ref saved, 12) && saved.ControlMask == 0) {
                                                tp.SavedPower = saved;
                                                var eco = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = 1 };
                                                if (SetProcessInformation(h, 4, ref eco, 12)) tp.EcoApplied = true;
                                            }
                                        } catch { }
                                    }

                                    if (tp.CpuSetApplied || tp.JobAssigned || tp.PriorityApplied || tp.EcoApplied) {
                                        tracked[p.Id] = tp;
                                    } else {
                                        tp.Dispose();
                                    }
                                } catch { }
                            }
                        } finally {
                            foreach (var p in procs) p.Dispose();
                        }
                    }

                    lock (sync) {
                        status.Active = true;
                        status.WaitingGame = false;
                        status.IsolatedProcesses = tracked.Values.Count(x => x.CpuSetApplied);
                        status.CappedRenderers = tracked.Values.Count(x => x.JobAssigned);
                        status.EcoProcesses = tracked.Values.Count(x => x.EcoApplied || x.PriorityApplied);
                        status.Errors = errors;
                        status.LastErrorCode = lastErr;
                        status.State = errors > 0 && status.IsolatedProcesses == 0 ? "权限不足（需授权）" : "核心隔离生效中";
                        status.Detail = string.Format("已隔离 {0} 个进程至 {1} · 网页限速 {2} 个 · 保护 MediaSDK 推流",
                            status.IsolatedProcesses, topo.IsolatedRangeLabel, status.CappedRenderers);
                    }
                    Thread.Sleep(600);
                }
            } finally {
                running = false;
                releaseAll();
            }
            return 0;
        }

        static void RestoreTracked(TrackedProcess tp) {
            try {
                if (tp.Handle == IntPtr.Zero) return;
                if (tp.CpuSetApplied) {
                    // Passing null / 0 clears process default CPU sets
                    SetProcessDefaultCpuSets(tp.Handle, null, 0);
                    tp.CpuSetApplied = false;
                }
                if (tp.EcoApplied) {
                    var restore = tp.SavedPower;
                    SetProcessInformation(tp.Handle, 4, ref restore, 12);
                    tp.EcoApplied = false;
                }
                if (tp.PriorityApplied) {
                    using (var p = Process.GetProcessById(tp.Pid)) {
                        if (!p.HasExited && p.PriorityClass == ProcessPriorityClass.BelowNormal) {
                            p.PriorityClass = tp.SavedPriority;
                        }
                    }
                    tp.PriorityApplied = false;
                }
            } catch { }
        }

        /// <summary>
        /// Self-test helper: verifies CPU Set isolation, Job Object CPU cap, and restoration on a dummy child process.
        /// </summary>
        public static string RunSelfTest() {
            var topo = CpuTopology.Detect();
            using (var proc = Process.Start(new ProcessStartInfo(AppPaths.SelfExe, "--sleep-child") {
                UseShellExecute = false,
                CreateNoWindow = true
            })) {
                try {
                    Thread.Sleep(250);
                    IntPtr h = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_QUOTA | PROCESS_TERMINATE, false, proc.Id);
                    if (h == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                    IntPtr job = IntPtr.Zero;
                    try {
                        bool cpuSetOk = topo.IsolatedCpuSetIds.Length > 0 &&
                            SetProcessDefaultCpuSets(h, topo.IsolatedCpuSetIds, (uint)topo.IsolatedCpuSetIds.Length);
                        if (!cpuSetOk) throw new Exception("SetProcessDefaultCpuSets failed");

                        job = CreateJobObject(IntPtr.Zero, null);
                        if (job == IntPtr.Zero) throw new Exception("CreateJobObject failed");
                        var rate = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION {
                            ControlFlags = JOB_OBJECT_CPU_RATE_CONTROL_ENABLE | JOB_OBJECT_CPU_RATE_CONTROL_HARD_CAP,
                            CpuRate = 1500
                        };
                        if (!SetInformationJobObject(job, JobObjectCpuRateControlInformation, ref rate, Marshal.SizeOf(rate)))
                            throw new Exception("SetInformationJobObject failed");
                        if (!AssignProcessToJobObject(job, h))
                            throw new Exception("AssignProcessToJobObject failed");

                        // Restore
                        if (!SetProcessDefaultCpuSets(h, null, 0)) throw new Exception("Restore CPU sets failed");
                        var off = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION { ControlFlags = 0, CpuRate = 0 };
                        SetInformationJobObject(job, JobObjectCpuRateControlInformation, ref off, Marshal.SizeOf(off));
                        return string.Format("CPU Sets ({0}) + Job HardCap (15%) + Restore OK", topo.IsolatedRangeLabel);
                    } finally {
                        if (job != IntPtr.Zero) CloseHandle(job);
                        CloseHandle(h);
                    }
                } finally {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                }
            }
        }
    }

    /// <summary>
    /// Controller hosted by UI to start/stop/communicate with the CoreIsolator worker process.
    /// </summary>
    public sealed class IsolatorClient : IDisposable {
        Process worker;
        string pipeName;
        readonly JavaScriptSerializer js = new JavaScriptSerializer();
        public bool IsRunning { get { return worker != null && !worker.HasExited; } }
        public bool IsElevated { get; private set; }
        public IsolationStatus LastStatus { get; private set; }

        public IsolatorClient() {
            LastStatus = new IsolationStatus();
        }

        public void Start(IsolationPolicy initialPolicy, bool runAsAdmin) {
            Stop();
            pipeName = "MateLiteIso_" + Guid.NewGuid().ToString("N");
            var psi = new ProcessStartInfo(AppPaths.SelfExe,
                string.Format("--worker {0} {1}", Process.GetCurrentProcess().Id, pipeName)) {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            if (runAsAdmin) psi.Verb = "runas";
            worker = Process.Start(psi);
            IsElevated = runAsAdmin;
            Thread.Sleep(250);
            Sync(initialPolicy);
        }

        public IsolationStatus Sync(IsolationPolicy policy) {
            if (!IsRunning) {
                LastStatus = new IsolationStatus { State = "未开启" };
                return LastStatus;
            }
            try {
                using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut)) {
                    client.Connect(900);
                    using (var writer = new StreamWriter(client, Encoding.UTF8, 4096, true))
                    using (var reader = new StreamReader(client, Encoding.UTF8, false, 4096, true)) {
                        writer.WriteLine(js.Serialize(policy));
                        writer.Flush();
                        string reply = reader.ReadLine();
                        if (!string.IsNullOrEmpty(reply)) {
                            var s = js.Deserialize<IsolationStatus>(reply);
                            if (s != null) LastStatus = s;
                        }
                    }
                }
            } catch {
                if (worker == null || worker.HasExited) {
                    LastStatus = new IsolationStatus { State = "隔离进程已退出", Errors = 1 };
                }
            }
            return LastStatus;
        }

        public bool Stop() {
            bool clean = true;
            if (worker != null) {
                try {
                    if (!worker.HasExited) {
                        Sync(new IsolationPolicy { StopRequested = true });
                        if (!worker.WaitForExit(3500)) {
                            clean = false;
                            try { worker.Kill(); } catch { }
                        }
                    }
                } catch { clean = false; }
                finally {
                    worker.Dispose();
                    worker = null;
                }
            }
            IsElevated = false;
            LastStatus = new IsolationStatus { State = "未开启" };
            return clean;
        }

        public void Dispose() {
            Stop();
        }
    }
}
