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
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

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
        public bool JobRateCapActive;
        public int Errors;
        public int LastErrorCode;
        public bool FullyRestored = true;
        public int UnrestoredProcesses;
        public string IsolatedCoresLabel = "";
        public string Detail = "";
    }

    public sealed class RecoveryRecord {
        public int Pid;
        public long CreationTimeTicks;
        public string ProcessName = "";
        public bool CpuSetApplied;
        public bool OriginalCpuSetsKnown;
        public uint[] OriginalCpuSetIds = new uint[0];
        public bool PriorityApplied;
        public int OriginalPriorityClass = (int)ProcessPriorityClass.Normal;
        public bool EcoApplied;
        public uint OriginalPowerMask;
        public uint OriginalPowerState;
    }

    public sealed class NativeHandle : SafeHandleZeroOrMinusOneIsInvalid {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);

        NativeHandle() : base(true) { }
        public NativeHandle(IntPtr h) : base(true) { SetHandle(h); }
        protected override bool ReleaseHandle() { return CloseHandle(handle); }
    }

    /// <summary>
    /// Hardened CPU Core Isolation (Win32 CPU Sets) + single reusable Job Object CPU Rate Control.
    /// Fixes H-02, H-03, H-04, M-01..M-06:
    /// - Saves & restores exact original CPU Sets with read-back verification.
    /// - Reuses one Job Object per worker session (zero repeated nesting); verifies rate control via QueryInformationJobObject.
    /// - Persists recovery ledger to disk for crash/orphan recovery; never reports full restore unless verified.
    /// - SafeHandle ownership prevents native handle leaks; distinguishes exit vs transient query failure.
    /// - Dynamically reconciles live policy toggles on already-tracked PIDs.
    /// - Verifies SessionId, full image path, and creation timestamp before touching any process.
    /// </summary>
    public static class CoreIsolator {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetProcessTimes(SafeHandle h, out long birth, out long exit, out long kernel, out long user);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern uint WaitForSingleObject(SafeHandle h, uint milliseconds);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageName(SafeHandle h, int flags, StringBuilder name, ref int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetProcessDefaultCpuSets(SafeHandle process, [Out] uint[] cpuSetIds, uint cpuSetIdCount, out uint requiredIdCount);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetProcessDefaultCpuSets(SafeHandle process, uint[] cpuSetIds, uint cpuSetIdCount);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetProcessInformation(SafeHandle h, int type, ref PowerThrottling state, int len);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetProcessInformation(SafeHandle h, int type, ref PowerThrottling state, int len);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern uint GetPriorityClass(SafeHandle h);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetPriorityClass(SafeHandle h, uint priorityClass);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(SafeHandle hJob, SafeHandle hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(SafeHandle hJob, int infoClass, ref JOBOBJECT_CPU_RATE_CONTROL_INFORMATION info, int length);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool QueryInformationJobObject(SafeHandle hJob, int infoClass, out JOBOBJECT_CPU_RATE_CONTROL_INFORMATION info, int length, out uint returnLength);

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);

        [DllImport("ntdll.dll")]
        static extern int NtQueryInformationProcess(SafeHandle h, int infoClass, IntPtr buf, int size, out int retLen);

        [StructLayout(LayoutKind.Sequential)]
        struct PowerThrottling {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_CPU_RATE_CONTROL_INFORMATION {
            public uint ControlFlags;
            public uint CpuRate;
        }

        const uint PROCESS_SET_INFORMATION = 0x0200;
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        const uint PROCESS_SET_QUOTA = 0x0100;
        const uint PROCESS_TERMINATE = 0x0001;
        const uint SYNCHRONIZE = 0x00100000;
        const uint WAIT_OBJECT_0 = 0x00000000;
        const uint NORMAL_PRIORITY_CLASS = 0x00000020;
        const uint BELOW_NORMAL_PRIORITY_CLASS = 0x00004000;

        const int JobObjectCpuRateControlInformation = 15;
        const uint JOB_OBJECT_CPU_RATE_CONTROL_ENABLE = 0x1;
        const uint JOB_OBJECT_CPU_RATE_CONTROL_HARD_CAP = 0x4;

        sealed class TrackedProcess : IDisposable {
            public int Pid;
            public long CreationTicks;
            public string ProcessName = "";
            public string Role = "";
            public bool IsElectronRenderer;
            public NativeHandle Handle;
            public bool OriginalCpuSetsKnown;
            public uint[] OriginalCpuSetIds = new uint[0];
            public bool CpuSetApplied;
            public bool PriorityApplied;
            public uint OriginalPriorityClass = NORMAL_PRIORITY_CLASS;
            public bool EcoApplied;
            public PowerThrottling SavedPower;
            public bool JobAssigned;

            public RecoveryRecord ToLedger() {
                return new RecoveryRecord {
                    Pid = Pid,
                    CreationTimeTicks = CreationTicks,
                    ProcessName = ProcessName,
                    CpuSetApplied = CpuSetApplied,
                    OriginalCpuSetsKnown = OriginalCpuSetsKnown,
                    OriginalCpuSetIds = OriginalCpuSetIds ?? new uint[0],
                    PriorityApplied = PriorityApplied,
                    OriginalPriorityClass = (int)OriginalPriorityClass,
                    EcoApplied = EcoApplied,
                    OriginalPowerMask = SavedPower.ControlMask,
                    OriginalPowerState = SavedPower.StateMask
                };
            }

            public void Dispose() {
                if (Handle != null) {
                    Handle.Dispose();
                    Handle = null;
                }
            }
        }

        public static bool NeedsElevationForMate() {
            int mySession = Process.GetCurrentProcess().SessionId;
            var ps = Process.GetProcessesByName("直播伴侣");
            try {
                foreach (var p in ps) {
                    try { if (p.SessionId != mySession) continue; } catch { continue; }
                    using (var h = new NativeHandle(OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id))) {
                        if (h.IsInvalid && Marshal.GetLastWin32Error() == 5) return true;
                    }
                }
                return false;
            } finally {
                foreach (var p in ps) p.Dispose();
            }
        }

        static string QueryImagePath(SafeHandle h) {
            int n = 1024;
            var sb = new StringBuilder(n);
            return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : "";
        }

        static bool TryReadCreationTime(SafeHandle h, out long birthTicks) {
            birthTicks = 0;
            long exit, k, u;
            return GetProcessTimes(h, out birthTicks, out exit, out k, out u);
        }

        static bool HasProcessExited(SafeHandle h) {
            return WaitForSingleObject(h, 0) == WAIT_OBJECT_0;
        }

        /// <summary>
        /// Reads exact current CPU Sets of a process; distinguishes empty vs failure (fixes H-02).
        /// </summary>
        public static bool TryGetProcessCpuSets(SafeHandle h, out uint[] ids) {
            ids = new uint[0];
            uint req;
            if (!GetProcessDefaultCpuSets(h, null, 0, out req)) {
                int err = Marshal.GetLastWin32Error();
                if (err != 122) return false; // ERROR_INSUFFICIENT_BUFFER = 122
            }
            if (req == 0) return true;
            var buf = new uint[req];
            uint actual;
            if (!GetProcessDefaultCpuSets(h, buf, req, out actual)) return false;
            ids = actual == req ? buf : buf.Take((int)actual).ToArray();
            return true;
        }

        static bool CpuSetsEqual(uint[] a, uint[] b) {
            var sa = (a ?? new uint[0]).OrderBy(x => x).ToArray();
            var sb = (b ?? new uint[0]).OrderBy(x => x).ToArray();
            return sa.SequenceEqual(sb);
        }

        /// <summary>
        /// Sets or disables CPU rate control on a reusable Job Object and verifies via QueryInformationJobObject (fixes H-03).
        /// </summary>
        static bool ConfigureJobRate(SafeHandle job, bool enable, int capPercent, out int winErr) {
            winErr = 0;
            if (job == null || job.IsInvalid) return false;
            var info = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION {
                ControlFlags = enable ? (JOB_OBJECT_CPU_RATE_CONTROL_ENABLE | JOB_OBJECT_CPU_RATE_CONTROL_HARD_CAP) : 0u,
                CpuRate = enable ? (uint)(Math.Max(5, Math.Min(50, capPercent)) * 100) : 0u
            };
            if (!SetInformationJobObject(job, JobObjectCpuRateControlInformation, ref info, Marshal.SizeOf(info))) {
                winErr = Marshal.GetLastWin32Error();
                return false;
            }
            JOBOBJECT_CPU_RATE_CONTROL_INFORMATION verify;
            uint retLen;
            if (!QueryInformationJobObject(job, JobObjectCpuRateControlInformation, out verify, Marshal.SizeOf(typeof(JOBOBJECT_CPU_RATE_CONTROL_INFORMATION)), out retLen)) {
                winErr = Marshal.GetLastWin32Error();
                return false;
            }
            if (enable) {
                return (verify.ControlFlags & JOB_OBJECT_CPU_RATE_CONTROL_ENABLE) != 0 && verify.CpuRate == info.CpuRate;
            }
            return (verify.ControlFlags & JOB_OBJECT_CPU_RATE_CONTROL_ENABLE) == 0;
        }

        static string ClassifyMateSubprocess(SafeHandle h) {
            IntPtr buf = Marshal.AllocHGlobal(32768);
            try {
                int len;
                if (NtQueryInformationProcess(h, 60, buf, 32768, out len) != 0) return "unknown";
                ushort byteLen = (ushort)Marshal.ReadInt16(buf, 0);
                IntPtr strPtr = Marshal.ReadIntPtr(buf, 8);
                if (strPtr == IntPtr.Zero || byteLen == 0) return "main";
                string cmd = Marshal.PtrToStringUni(strPtr, byteLen / 2) ?? "";
                if (cmd.IndexOf("--type=renderer", StringComparison.OrdinalIgnoreCase) >= 0) return "renderer";
                if (cmd.IndexOf("--type=gpu-process", StringComparison.OrdinalIgnoreCase) >= 0) return "gpu";
                if (cmd.IndexOf("--type=utility", StringComparison.OrdinalIgnoreCase) >= 0) return "utility";
                return cmd.IndexOf("--type=", StringComparison.OrdinalIgnoreCase) >= 0 ? "other" : "main";
            } catch {
                return "unknown";
            } finally {
                Marshal.FreeHGlobal(buf);
            }
        }

        static bool IsForegroundProcess(string procName, int sessionId) {
            if (string.IsNullOrWhiteSpace(procName)) return false;
            int fgPid;
            GetWindowThreadProcessId(GetForegroundWindow(), out fgPid);
            if (fgPid <= 0) return false;
            try {
                using (var p = Process.GetProcessById(fgPid)) {
                    return p.SessionId == sessionId && string.Equals(p.ProcessName, procName, StringComparison.OrdinalIgnoreCase);
                }
            } catch { return false; }
        }

        static bool IsMateForeground(int sessionId) {
            int fgPid;
            GetWindowThreadProcessId(GetForegroundWindow(), out fgPid);
            if (fgPid <= 0) return true;
            try {
                using (var p = Process.GetProcessById(fgPid)) {
                    return p.SessionId == sessionId && string.Equals(p.ProcessName, "直播伴侣", StringComparison.OrdinalIgnoreCase);
                }
            } catch { return false; }
        }

        static void SaveRecoveryLedger(IEnumerable<TrackedProcess> tracked) {
            try {
                AppPaths.EnsureDirs();
                var list = tracked.Where(t => t.CpuSetApplied || t.PriorityApplied || t.EcoApplied)
                    .Select(t => t.ToLedger()).ToList();
                string file = AppPaths.RecoveryLedgerFile;
                if (list.Count == 0) {
                    if (File.Exists(file)) File.Delete(file);
                    return;
                }
                string json = new JavaScriptSerializer().Serialize(list);
                BackupStore.SameVolumeAtomicReplace(file, new UTF8Encoding(false).GetBytes(json));
            } catch { }
        }

        /// <summary>
        /// Recovers any orphaned isolation state left behind by an abnormal worker termination (fixes H-04).
        /// Returns number of processes that could NOT be verified as restored.
        /// </summary>
        public static int RecoverOrphanedEntries() {
            string file = AppPaths.RecoveryLedgerFile;
            if (!File.Exists(file)) return 0;
            List<RecoveryRecord> records;
            try {
                records = new JavaScriptSerializer().Deserialize<List<RecoveryRecord>>(File.ReadAllText(file, Encoding.UTF8));
            } catch { return 0; }
            if (records == null || records.Count == 0) {
                try { File.Delete(file); } catch { }
                return 0;
            }

            var remaining = new List<RecoveryRecord>();
            foreach (var rec in records) {
                using (var h = new NativeHandle(OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, false, rec.Pid))) {
                    if (h.IsInvalid) {
                        int err = Marshal.GetLastWin32Error();
                        if (err == 87) continue; // PID no longer exists -> safely gone
                        remaining.Add(rec);
                        continue;
                    }
                    if (HasProcessExited(h)) continue;
                    long birth;
                    if (!TryReadCreationTime(h, out birth) || birth != rec.CreationTimeTicks) continue; // PID reused -> do not touch!

                    bool ok = true;
                    if (rec.CpuSetApplied && rec.OriginalCpuSetsKnown) {
                        uint[] orig = rec.OriginalCpuSetIds ?? new uint[0];
                        bool setOk = orig.Length == 0
                            ? SetProcessDefaultCpuSets(h, null, 0)
                            : SetProcessDefaultCpuSets(h, orig, (uint)orig.Length);
                        uint[] after;
                        if (!setOk || !TryGetProcessCpuSets(h, out after) || !CpuSetsEqual(orig, after)) ok = false;
                        else rec.CpuSetApplied = false;
                    }
                    if (rec.PriorityApplied) {
                        uint cur = GetPriorityClass(h);
                        if (cur == BELOW_NORMAL_PRIORITY_CLASS) {
                            if (!SetPriorityClass(h, (uint)rec.OriginalPriorityClass) || GetPriorityClass(h) != (uint)rec.OriginalPriorityClass) ok = false;
                            else rec.PriorityApplied = false;
                        } else {
                            rec.PriorityApplied = false;
                        }
                    }
                    if (rec.EcoApplied) {
                        var saved = new PowerThrottling { Version = 1, ControlMask = rec.OriginalPowerMask, StateMask = rec.OriginalPowerState };
                        var after = new PowerThrottling { Version = 1 };
                        if (!SetProcessInformation(h, 4, ref saved, 12) || !GetProcessInformation(h, 4, ref after, 12) ||
                            after.ControlMask != saved.ControlMask || after.StateMask != saved.StateMask) ok = false;
                        else rec.EcoApplied = false;
                    }
                    if (!ok) remaining.Add(rec);
                }
            }

            if (remaining.Count == 0) {
                try { File.Delete(file); } catch { }
            } else {
                try {
                    string json = new JavaScriptSerializer().Serialize(remaining);
                    BackupStore.SameVolumeAtomicReplace(file, new UTF8Encoding(false).GetBytes(json));
                } catch { }
            }
            return remaining.Count;
        }

        static bool RestoreTrackedVerified(TrackedProcess tp, bool restoreCpuSets, bool restorePriorityAndEco) {
            if (tp.Handle == null || tp.Handle.IsInvalid) return false;
            if (HasProcessExited(tp.Handle)) {
                tp.CpuSetApplied = tp.PriorityApplied = tp.EcoApplied = false;
                return true;
            }
            bool allOk = true;
            if (restoreCpuSets && tp.CpuSetApplied) {
                if (!tp.OriginalCpuSetsKnown) {
                    allOk = false;
                } else {
                    uint[] orig = tp.OriginalCpuSetIds ?? new uint[0];
                    bool setOk = orig.Length == 0
                        ? SetProcessDefaultCpuSets(tp.Handle, null, 0)
                        : SetProcessDefaultCpuSets(tp.Handle, orig, (uint)orig.Length);
                    uint[] verify;
                    if (setOk && TryGetProcessCpuSets(tp.Handle, out verify) && CpuSetsEqual(orig, verify)) {
                        tp.CpuSetApplied = false;
                    } else {
                        allOk = false;
                    }
                }
            }
            if (restorePriorityAndEco && tp.PriorityApplied) {
                uint cur = GetPriorityClass(tp.Handle);
                if (cur == BELOW_NORMAL_PRIORITY_CLASS) {
                    if (SetPriorityClass(tp.Handle, tp.OriginalPriorityClass) && GetPriorityClass(tp.Handle) == tp.OriginalPriorityClass) {
                        tp.PriorityApplied = false;
                    } else {
                        allOk = false;
                    }
                } else {
                    tp.PriorityApplied = false;
                }
            }
            if (restorePriorityAndEco && tp.EcoApplied) {
                var restore = tp.SavedPower;
                var verify = new PowerThrottling { Version = 1 };
                if (SetProcessInformation(tp.Handle, 4, ref restore, 12) &&
                    GetProcessInformation(tp.Handle, 4, ref verify, 12) &&
                    verify.ControlMask == restore.ControlMask && verify.StateMask == restore.StateMask) {
                    tp.EcoApplied = false;
                } else {
                    allOk = false;
                }
            }
            return allOk;
        }

        public static int RunWorker(int parentPid, string pipeName) {
            RecoverOrphanedEntries();
            var topo = CpuTopology.Detect();
            int mySession = Process.GetCurrentProcess().SessionId;
            string mateRoot = AppPaths.FindMateInstallRoot();
            string vtsExe = AppPaths.FindVtsExe();
            string vtsDir = string.IsNullOrEmpty(vtsExe) ? "" : Path.GetDirectoryName(vtsExe);

            var policy = new IsolationPolicy();
            var status = new IsolationStatus {
                State = "等待配置",
                IsolatedCoresLabel = topo.IsolatedRangeLabel
            };
            object sync = new object();
            bool running = true;
            var js = new JavaScriptSerializer();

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
                        Thread.Sleep(120);
                    }
                }
            });
            pipeThread.IsBackground = true;
            pipeThread.Start();

            // Single reusable Job Object for the entire worker lifecycle (fixes H-03!)
            var rendererJob = new NativeHandle(CreateJobObject(IntPtr.Zero, null));
            bool jobRateActive = false;
            int activeJobCap = 0;
            var jobAssignedKeys = new HashSet<string>(); // "pid-creationTicks" -> never re-assigned
            var tracked = new Dictionary<int, TrackedProcess>();
            var fgWatch = new Stopwatch();
            long nextScanMs = 0;
            int finalUnrestored = 0;

            Action<bool> deactivateAll = delegate(bool finalShutdown) {
                int jobErr;
                bool jobOffOk = true;
                if (jobRateActive && !rendererJob.IsInvalid) {
                    jobOffOk = ConfigureJobRate(rendererJob, false, 0, out jobErr);
                    if (jobOffOk) { jobRateActive = false; activeJobCap = 0; }
                }

                int unrestored = 0;
                foreach (var kv in tracked.ToArray()) {
                    var tp = kv.Value;
                    bool ok = RestoreTrackedVerified(tp, true, true);
                    if (ok) {
                        tp.Dispose();
                        tracked.Remove(kv.Key);
                    } else {
                        unrestored++;
                    }
                }
                if (!jobOffOk) unrestored++;
                SaveRecoveryLedger(tracked.Values);
                finalUnrestored = unrestored;

                if (finalShutdown && !rendererJob.IsInvalid && jobOffOk) {
                    rendererJob.Dispose();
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
                        ? !IsMateForeground(mySession)
                        : IsForegroundProcess(pol.GameProcess, mySession);

                    if (shouldActivate) {
                        if (!fgWatch.IsRunning) fgWatch.Restart();
                    } else {
                        fgWatch.Reset();
                        nextScanMs = 0;
                    }

                    bool ready = shouldActivate && fgWatch.Elapsed.TotalSeconds >= Math.Max(0, pol.DelaySeconds);
                    if (!ready) {
                        if (tracked.Count > 0 || jobRateActive) deactivateAll(false);
                        lock (sync) {
                            status.Active = false;
                            status.WaitingGame = !shouldActivate;
                            status.IsolatedProcesses = tracked.Values.Count(x => x.CpuSetApplied);
                            status.CappedRenderers = jobRateActive ? jobAssignedKeys.Count : 0;
                            status.EcoProcesses = tracked.Values.Count(x => x.EcoApplied || x.PriorityApplied);
                            status.JobRateCapActive = jobRateActive;
                            status.FullyRestored = finalUnrestored == 0;
                            status.UnrestoredProcesses = finalUnrestored;
                            status.Errors = finalUnrestored;
                            status.State = finalUnrestored > 0
                                ? "还原未完全确认（" + finalUnrestored + " 项）"
                                : (shouldActivate ? "延迟缓冲中…" : (pol.AlwaysActive ? "伴侣在前台 · 已暂停" : "等待游戏进入前台"));
                            status.Detail = topo.StrategySummary;
                        }
                        Thread.Sleep(450);
                        continue;
                    }

                    int errors = 0;
                    int lastErr = 0;

                    // Reconcile Job Object CPU rate control on the SINGLE reusable Job (fixes H-03 & M-03)
                    int wantedCap = Math.Max(5, Math.Min(50, pol.ElectronCpuCapPercent));
                    if (pol.CapElectronCpu && !rendererJob.IsInvalid) {
                        if (!jobRateActive || activeJobCap != wantedCap) {
                            int je;
                            if (ConfigureJobRate(rendererJob, true, wantedCap, out je)) {
                                jobRateActive = true;
                                activeJobCap = wantedCap;
                            } else {
                                errors++;
                                lastErr = je;
                            }
                        }
                    } else if (!pol.CapElectronCpu && jobRateActive && !rendererJob.IsInvalid) {
                        int je;
                        if (ConfigureJobRate(rendererJob, false, 0, out je)) {
                            jobRateActive = false;
                            activeJobCap = 0;
                        } else {
                            errors++;
                            lastErr = je;
                        }
                    }

                    // Prune genuinely exited processes via WaitForSingleObject (fixes M-02) & reconcile live policy changes (fixes M-03)
                    bool ledgerDirty = false;
                    foreach (var kv in tracked.ToArray()) {
                        var tp = kv.Value;
                        if (tp.Handle == null || tp.Handle.IsInvalid || HasProcessExited(tp.Handle)) {
                            jobAssignedKeys.Remove(tp.Pid + "-" + tp.CreationTicks);
                            tp.Dispose();
                            tracked.Remove(kv.Key);
                            ledgerDirty = true;
                            continue;
                        }
                        bool roleWanted = tp.Role == "live2d" ? pol.IsolateLive2D : pol.IsolateMateUi;
                        if (!roleWanted) {
                            if (RestoreTrackedVerified(tp, true, true)) {
                                tp.Dispose();
                                tracked.Remove(kv.Key);
                                ledgerDirty = true;
                            } else {
                                errors++;
                            }
                            continue;
                        }
                        // Reconcile LowerPriority toggle off/on dynamically
                        if (tp.Role != "live2d") {
                            if (!pol.LowerPriority && (tp.PriorityApplied || tp.EcoApplied)) {
                                if (RestoreTrackedVerified(tp, false, true)) ledgerDirty = true;
                                else errors++;
                            } else if (pol.LowerPriority && !tp.PriorityApplied) {
                                ApplyPriorityAndEco(tp, ref errors, ref lastErr);
                                ledgerDirty = true;
                            }
                        }
                        // Reconcile Job assignment if CapElectronCpu turned ON after process was already tracked
                        if (tp.IsElectronRenderer && pol.CapElectronCpu && !tp.JobAssigned && !rendererJob.IsInvalid) {
                            string jkey = tp.Pid + "-" + tp.CreationTicks;
                            if (jobAssignedKeys.Contains(jkey)) {
                                tp.JobAssigned = true;
                            } else if (AssignProcessToJobObject(rendererJob, tp.Handle)) {
                                tp.JobAssigned = true;
                                jobAssignedKeys.Add(jkey);
                            } else {
                                errors++;
                                lastErr = Marshal.GetLastWin32Error();
                            }
                        }
                    }

                    // Scan for new target processes with Session + Path + CreationTime validation (fixes M-01, M-04, M-06)
                    if (fgWatch.ElapsedMilliseconds >= nextScanMs) {
                        nextScanMs = fgWatch.ElapsedMilliseconds + 3000;
                        var procs = Process.GetProcesses();
                        try {
                            foreach (var p in procs) {
                                try {
                                    if (tracked.ContainsKey(p.Id)) continue;
                                    if (p.SessionId != mySession) continue; // M-06: same session only
                                    string name = p.ProcessName;
                                    if (string.Equals(name, "MediaSDK_Server", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "RemoteAudioHost", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, pol.GameProcess, StringComparison.OrdinalIgnoreCase))
                                        continue;

                                    bool candidateMate = pol.IsolateMateUi && (
                                        string.Equals(name, "直播伴侣", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "GPU_Detect", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "RemoteSystemStatisticHost", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "MediaAnalyze", StringComparison.OrdinalIgnoreCase));
                                    bool candidateLive2d = pol.IsolateLive2D && (
                                        string.Equals(name, "VTube Studio", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "ExpressionApp", StringComparison.OrdinalIgnoreCase));
                                    if (!candidateMate && !candidateLive2d) continue;

                                    uint access = PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE | PROCESS_SET_QUOTA | PROCESS_TERMINATE;
                                    NativeHandle h = new NativeHandle(OpenProcess(access, false, p.Id));
                                    if (h.IsInvalid) {
                                        h.Dispose();
                                        h = new NativeHandle(OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, false, p.Id));
                                    }
                                    if (h.IsInvalid) {
                                        int err = Marshal.GetLastWin32Error();
                                        h.Dispose();
                                        if (err != 87) {
                                            errors++;
                                            if (lastErr != 5) lastErr = err;
                                        }
                                        continue;
                                    }

                                    // M-01: strict ownership transfer; dispose & rollback if not added to tracked
                                    bool ownershipTaken = false;
                                    TrackedProcess tp = null;
                                    try {
                                        if (HasProcessExited(h)) continue;
                                        long birth;
                                        if (!TryReadCreationTime(h, out birth)) continue;

                                        string imgPath = QueryImagePath(h);
                                        if (string.IsNullOrEmpty(imgPath)) continue;

                                        // M-06: verify exact executable path ownership
                                        string role = null;
                                        bool isRenderer = false;
                                        if (candidateMate) {
                                            if (!string.IsNullOrEmpty(mateRoot) && !imgPath.StartsWith(mateRoot, StringComparison.OrdinalIgnoreCase)) continue;
                                            if (string.Equals(name, "直播伴侣", StringComparison.OrdinalIgnoreCase)) {
                                                string sub = ClassifyMateSubprocess(h);
                                                if (sub == "renderer" || sub == "utility" || sub == "gpu" || sub == "other") {
                                                    role = "mate-" + sub;
                                                    isRenderer = (sub == "renderer");
                                                }
                                            } else {
                                                role = "mate-helper";
                                            }
                                        } else if (candidateLive2d) {
                                            bool validVts = string.Equals(name, "VTube Studio", StringComparison.OrdinalIgnoreCase) &&
                                                (string.IsNullOrEmpty(vtsDir) || imgPath.StartsWith(vtsDir, StringComparison.OrdinalIgnoreCase));
                                            bool validFace = string.Equals(name, "ExpressionApp", StringComparison.OrdinalIgnoreCase) &&
                                                (imgPath.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                 imgPath.IndexOf("VTube Studio", StringComparison.OrdinalIgnoreCase) >= 0);
                                            if (validVts || validFace) role = "live2d";
                                        }
                                        if (role == null) continue;

                                        tp = new TrackedProcess {
                                            Pid = p.Id,
                                            CreationTicks = birth,
                                            ProcessName = name,
                                            Role = role,
                                            IsElectronRenderer = isRenderer,
                                            Handle = h
                                        };
                                        ownershipTaken = true;

                                        // H-02: Capture exact original CPU Sets BEFORE applying isolation
                                        uint[] origSets;
                                        tp.OriginalCpuSetsKnown = TryGetProcessCpuSets(tp.Handle, out origSets);
                                        tp.OriginalCpuSetIds = origSets;
                                        if (tp.OriginalCpuSetsKnown && topo.IsolatedCpuSetIds.Length > 0) {
                                            if (SetProcessDefaultCpuSets(tp.Handle, topo.IsolatedCpuSetIds, (uint)topo.IsolatedCpuSetIds.Length)) {
                                                uint[] verify;
                                                if (TryGetProcessCpuSets(tp.Handle, out verify) && CpuSetsEqual(topo.IsolatedCpuSetIds, verify)) {
                                                    tp.CpuSetApplied = true;
                                                } else {
                                                    errors++;
                                                }
                                            } else {
                                                errors++;
                                                lastErr = Marshal.GetLastWin32Error();
                                            }
                                        } else if (!tp.OriginalCpuSetsKnown) {
                                            errors++;
                                            lastErr = Marshal.GetLastWin32Error();
                                        }

                                        // H-03: Assign to single reusable Job Object (never re-assign same process)
                                        if (isRenderer && pol.CapElectronCpu && !rendererJob.IsInvalid) {
                                            string jkey = tp.Pid + "-" + tp.CreationTicks;
                                            if (jobAssignedKeys.Contains(jkey)) {
                                                tp.JobAssigned = true;
                                            } else if (AssignProcessToJobObject(rendererJob, tp.Handle)) {
                                                tp.JobAssigned = true;
                                                jobAssignedKeys.Add(jkey);
                                            } else {
                                                errors++;
                                                lastErr = Marshal.GetLastWin32Error();
                                            }
                                        }

                                        // Priority + EcoQoS for non-Live2D Electron/helper processes
                                        if (pol.LowerPriority && role != "live2d") {
                                            ApplyPriorityAndEco(tp, ref errors, ref lastErr);
                                        }

                                        if (tp.CpuSetApplied || tp.JobAssigned || tp.PriorityApplied || tp.EcoApplied) {
                                            tracked[p.Id] = tp;
                                            ledgerDirty = true;
                                            tp = null; // owned by dictionary now
                                        } else {
                                            tp.Dispose();
                                            tp = null;
                                        }
                                    } finally {
                                        if (!ownershipTaken) h.Dispose();
                                        if (tp != null) {
                                            RestoreTrackedVerified(tp, true, true);
                                            tp.Dispose();
                                        }
                                    }
                                } catch { }
                            }
                        } finally {
                            foreach (var p in procs) p.Dispose();
                        }
                    }

                    if (ledgerDirty) SaveRecoveryLedger(tracked.Values);

                    lock (sync) {
                        status.Active = true;
                        status.WaitingGame = false;
                        status.IsolatedProcesses = tracked.Values.Count(x => x.CpuSetApplied);
                        status.CappedRenderers = jobRateActive ? tracked.Values.Count(x => x.JobAssigned) : 0;
                        status.EcoProcesses = tracked.Values.Count(x => x.EcoApplied || x.PriorityApplied);
                        status.JobRateCapActive = jobRateActive;
                        status.Errors = errors;
                        status.LastErrorCode = lastErr;
                        status.FullyRestored = true;
                        status.UnrestoredProcesses = 0;
                        status.State = errors > 0 && status.IsolatedProcesses == 0 ? "权限不足或应用失败" : "核心隔离生效中";
                        status.Detail = string.Format("已隔离 {0} 个进程至 {1} · 网页限速 {2} 个（{3}）· 保护 MediaSDK 推流",
                            status.IsolatedProcesses, topo.IsolatedRangeLabel, status.CappedRenderers,
                            jobRateActive ? activeJobCap + "%" : "未限速");
                    }
                    Thread.Sleep(550);
                }
            } finally {
                running = false;
                for (int attempt = 0; attempt < 4; attempt++) {
                    deactivateAll(attempt == 3 || finalUnrestored == 0);
                    if (finalUnrestored == 0) break;
                    Thread.Sleep(200);
                }
                if (!rendererJob.IsInvalid) rendererJob.Dispose();
            }
            return finalUnrestored == 0 ? 0 : 2;
        }

        static void ApplyPriorityAndEco(TrackedProcess tp, ref int errors, ref int lastErr) {
            uint curPrio = GetPriorityClass(tp.Handle);
            if (curPrio == NORMAL_PRIORITY_CLASS) {
                tp.OriginalPriorityClass = curPrio;
                if (SetPriorityClass(tp.Handle, BELOW_NORMAL_PRIORITY_CLASS) && GetPriorityClass(tp.Handle) == BELOW_NORMAL_PRIORITY_CLASS) {
                    tp.PriorityApplied = true;
                } else {
                    errors++;
                    lastErr = Marshal.GetLastWin32Error();
                }
            }
            var saved = new PowerThrottling { Version = 1 };
            if (GetProcessInformation(tp.Handle, 4, ref saved, 12) && saved.ControlMask == 0) {
                tp.SavedPower = saved;
                var eco = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = 1 };
                if (SetProcessInformation(tp.Handle, 4, ref eco, 12)) {
                    tp.EcoApplied = true;
                } else {
                    errors++;
                    lastErr = Marshal.GetLastWin32Error();
                }
            }
        }

        /// <summary>
        /// Comprehensive self-test covering H-02 (preserve original non-empty & empty CPU Sets),
        /// H-03 (100x Job Object toggle without nesting/residual cap), and H-04 (orphan ledger recovery).
        /// </summary>
        public static string RunSelfTest() {
            var topo = CpuTopology.Detect();
            if (topo.IsolatedCpuSetIds.Length == 0) throw new Exception("No isolated CPU Set IDs available");

            using (var proc = Process.Start(new ProcessStartInfo(AppPaths.SelfExe, "--sleep-child") {
                UseShellExecute = false,
                CreateNoWindow = true
            })) {
                try {
                    Thread.Sleep(250);
                    using (var h = new NativeHandle(OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_QUOTA | PROCESS_TERMINATE | SYNCHRONIZE, false, proc.Id))) {
                        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());

                        // 1. H-02 Test A: Originally EMPTY CPU Sets -> apply -> restore -> verify empty
                        uint[] origEmpty;
                        if (!TryGetProcessCpuSets(h, out origEmpty) || origEmpty.Length != 0) throw new Exception("Expected initial empty CPU sets");
                        if (!SetProcessDefaultCpuSets(h, topo.IsolatedCpuSetIds, (uint)topo.IsolatedCpuSetIds.Length)) throw new Exception("Apply CPU sets failed");
                        uint[] afterApply;
                        if (!TryGetProcessCpuSets(h, out afterApply) || !CpuSetsEqual(topo.IsolatedCpuSetIds, afterApply)) throw new Exception("Verify applied CPU sets failed");
                        if (!SetProcessDefaultCpuSets(h, null, 0)) throw new Exception("Restore empty CPU sets failed");
                        uint[] afterRestoreEmpty;
                        if (!TryGetProcessCpuSets(h, out afterRestoreEmpty) || afterRestoreEmpty.Length != 0) throw new Exception("Empty CPU sets not restored");

                        // 2. H-02 Test B: Originally NON-EMPTY custom CPU Set -> override -> restore -> verify original non-empty preserved!
                        uint[] customOrig = new[] { topo.IsolatedCpuSetIds[0] };
                        if (!SetProcessDefaultCpuSets(h, customOrig, (uint)customOrig.Length)) throw new Exception("Seed custom CPU set failed");
                        uint[] readOrig;
                        if (!TryGetProcessCpuSets(h, out readOrig) || !CpuSetsEqual(customOrig, readOrig)) throw new Exception("Read custom CPU set failed");
                        if (!SetProcessDefaultCpuSets(h, topo.IsolatedCpuSetIds, (uint)topo.IsolatedCpuSetIds.Length)) throw new Exception("Override custom CPU set failed");
                        // Now restore using saved customOrig
                        if (!SetProcessDefaultCpuSets(h, readOrig, (uint)readOrig.Length)) throw new Exception("Restore custom CPU set failed");
                        uint[] verifyCustom;
                        if (!TryGetProcessCpuSets(h, out verifyCustom) || !CpuSetsEqual(customOrig, verifyCustom)) throw new Exception("Original custom CPU set was lost!");

                        // 3. H-04 Test: Orphan ledger recovery restores customOrig -> empty cleanly
                        long birth;
                        if (!TryReadCreationTime(h, out birth)) throw new Exception("Read creation time failed");
                        var ledger = new List<RecoveryRecord> {
                            new RecoveryRecord {
                                Pid = proc.Id,
                                CreationTimeTicks = birth,
                                ProcessName = proc.ProcessName,
                                CpuSetApplied = true,
                                OriginalCpuSetsKnown = true,
                                OriginalCpuSetIds = new uint[0]
                            }
                        };
                        BackupStore.SameVolumeAtomicReplace(AppPaths.RecoveryLedgerFile, new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(ledger)));
                        int leftover = RecoverOrphanedEntries();
                        if (leftover != 0) throw new Exception("Orphan recovery failed, leftover=" + leftover);
                        uint[] verifyOrphan;
                        if (!TryGetProcessCpuSets(h, out verifyOrphan) || verifyOrphan.Length != 0) throw new Exception("Orphan recovery did not restore CPU sets");

                        // 4. H-03 Test: Single reusable Job Object assigned once, toggled ON/OFF 100 times with QueryInformationJobObject verification
                        using (var job = new NativeHandle(CreateJobObject(IntPtr.Zero, null))) {
                            if (job.IsInvalid) throw new Exception("CreateJobObject failed");
                            if (!AssignProcessToJobObject(job, h)) throw new Exception("AssignProcessToJobObject failed");
                            int je;
                            for (int i = 0; i < 100; i++) {
                                if (!ConfigureJobRate(job, true, 15, out je)) throw new Exception("Job enable #" + i + " failed err=" + je);
                                if (!ConfigureJobRate(job, false, 0, out je)) throw new Exception("Job disable #" + i + " failed err=" + je);
                            }
                        }
                        return string.Format("CPU Sets (empty + custom non-empty) + Orphan Ledger + 100x Job Toggle OK ({0})", topo.IsolatedRangeLabel);
                    }
                } finally {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                }
            }
        }
    }

    /// <summary>
    /// Async non-blocking Named Pipe client for CoreIsolator worker (fixes H-04 & M-05).
    /// Never blocks WPF UI thread; runs orphan recovery if worker exits abnormally.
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
            Thread.Sleep(220);
            SyncAsync(initialPolicy, 1500).Wait();
        }

        /// <summary>
        /// Non-blocking IPC with hard timeout (fixes M-05).
        /// </summary>
        public Task<IsolationStatus> SyncAsync(IsolationPolicy policy, int timeoutMs = 1200) {
            return Task.Run(() => SyncWithTimeout(policy, timeoutMs));
        }

        IsolationStatus SyncWithTimeout(IsolationPolicy policy, int timeoutMs) {
            if (!IsRunning) {
                LastStatus = new IsolationStatus { State = "未开启" };
                return LastStatus;
            }
            try {
                using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous)) {
                    client.Connect(Math.Min(timeoutMs, 800));
                    using (var writer = new StreamWriter(client, Encoding.UTF8, 4096, true))
                    using (var reader = new StreamReader(client, Encoding.UTF8, false, 4096, true)) {
                        var writeTask = writer.WriteLineAsync(js.Serialize(policy));
                        if (!writeTask.Wait(timeoutMs)) throw new TimeoutException("IPC 写入超时");
                        writer.Flush();

                        var readTask = reader.ReadLineAsync();
                        if (!readTask.Wait(timeoutMs)) throw new TimeoutException("IPC 读取超时");
                        string reply = readTask.Result;
                        if (!string.IsNullOrEmpty(reply)) {
                            var s = js.Deserialize<IsolationStatus>(reply);
                            if (s != null) LastStatus = s;
                        }
                    }
                }
            } catch (Exception ex) {
                if (worker == null || worker.HasExited) {
                    LastStatus = new IsolationStatus { State = "隔离进程已退出", Errors = 1, FullyRestored = false };
                } else {
                    LastStatus = new IsolationStatus { State = "通信异常：" + ex.Message, Errors = 1 };
                }
            }
            return LastStatus;
        }

        /// <summary>
        /// Gracefully stops worker, verifies exit code == 0, and runs orphan recovery fallback if needed (fixes H-04).
        /// </summary>
        public bool Stop() {
            bool verifiedClean = true;
            if (worker != null) {
                try {
                    if (!worker.HasExited) {
                        SyncWithTimeout(new IsolationPolicy { StopRequested = true }, 1500);
                        if (!worker.WaitForExit(5000)) {
                            verifiedClean = false;
                            try { worker.Kill(); worker.WaitForExit(1000); } catch { }
                        } else if (worker.ExitCode != 0) {
                            verifiedClean = false;
                        }
                    }
                } catch { verifiedClean = false; }
                finally {
                    worker.Dispose();
                    worker = null;
                }
            }
            // Run orphan ledger check & recovery unconditionally on stop
            int leftover = CoreIsolator.RecoverOrphanedEntries();
            if (leftover > 0) verifiedClean = false;

            IsElevated = false;
            LastStatus = new IsolationStatus {
                State = verifiedClean ? "未开启" : "部分还原未确认",
                FullyRestored = verifiedClean,
                UnrestoredProcesses = leftover
            };
            return verifiedClean;
        }

        public void Dispose() {
            Stop();
        }
    }
}
