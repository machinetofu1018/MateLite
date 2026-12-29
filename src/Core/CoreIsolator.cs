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
        public int SessionId;
        public long CreationTimeTicks;
        public string ProcessName = "";
        public string ImagePath = "";
        public bool CpuSetDirty;
        public bool OriginalCpuSetsKnown;
        public uint[] OriginalCpuSetIds = new uint[0];
        public bool PriorityDirty;
        public uint OriginalPriorityClass = 0x20;
        public bool EcoDirty;
        public uint OriginalPowerMask;
        public uint OriginalPowerState;
    }

    public sealed class RecoveryReport {
        public int UnresolvedProcesses;
        public bool LedgerCorrupted;
        public bool JobDisableFailed;
        public bool IsClean { get { return UnresolvedProcesses == 0 && !LedgerCorrupted && !JobDisableFailed; } }
    }

    public sealed class NativeHandle : SafeHandleZeroOrMinusOneIsInvalid {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);

        NativeHandle() : base(true) { }
        public NativeHandle(IntPtr h) : base(true) { SetHandle(h); }
        protected override bool ReleaseHandle() { return CloseHandle(handle); }
    }

    /// <summary>
    /// WAL-backed CPU Core Isolation + Named Recoverable Job Object Rate Control.
    /// Fixes 高-01..高-06, 中-01..中-05:
    /// - Write-Ahead Recovery Ledger persisted BEFORE any process mutation; merges unresolved history without clobbering.
    /// - Mutation immediately registers recovery responsibility even if post-write read-back fails.
    /// - Named session-scoped Job Object allows cross-worker crash recovery of rate cap; tri-state rate tracking.
    /// - Strict directory boundary, session ID, image path, and parent creation time validation.
    /// - Architecture-safe UNICODE_STRING offset (IntPtr.Size) & fully async non-blocking StartAsync/StopAsync/SyncAsync.
    /// </summary>
    public static class CoreIsolator {
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessTimes(SafeHandle h, out long birth, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)] static extern uint WaitForSingleObject(SafeHandle h, uint milliseconds);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(SafeHandle h, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessDefaultCpuSets(SafeHandle process, [Out] uint[] cpuSetIds, uint cpuSetIdCount, out uint requiredIdCount);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessDefaultCpuSets(SafeHandle process, uint[] cpuSetIds, uint cpuSetIdCount);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessInformation(SafeHandle h, int type, ref PowerThrottling state, int len);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessInformation(SafeHandle h, int type, ref PowerThrottling state, int len);
        [DllImport("kernel32.dll", SetLastError = true)] static extern uint GetPriorityClass(SafeHandle h);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetPriorityClass(SafeHandle h, uint priorityClass);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenJobObject(uint desiredAccess, bool inherit, string lpName);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(SafeHandle hJob, SafeHandle hProcess);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(SafeHandle hJob, int infoClass, ref JOBOBJECT_CPU_RATE_CONTROL_INFORMATION info, int length);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryInformationJobObject(SafeHandle hJob, int infoClass, out JOBOBJECT_CPU_RATE_CONTROL_INFORMATION info, int length, out uint returnLength);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(SafeHandle h, int infoClass, IntPtr buf, int size, out int retLen);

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

        enum JobRateState { Disabled, Enabled, Unknown }

        const uint PROCESS_SET_INFORMATION = 0x0200;
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        const uint PROCESS_SET_QUOTA = 0x0100;
        const uint PROCESS_TERMINATE = 0x0001;
        const uint SYNCHRONIZE = 0x00100000;
        const uint WAIT_OBJECT_0 = 0x00000000;
        const uint NORMAL_PRIORITY_CLASS = 0x00000020;
        const uint BELOW_NORMAL_PRIORITY_CLASS = 0x00004000;
        const uint JOB_OBJECT_SET_ATTRIBUTES = 0x0002;
        const uint JOB_OBJECT_QUERY = 0x0004;

        const int JobObjectCpuRateControlInformation = 15;
        const uint JOB_OBJECT_CPU_RATE_CONTROL_ENABLE = 0x1;
        const uint JOB_OBJECT_CPU_RATE_CONTROL_HARD_CAP = 0x4;

        static readonly object LedgerLock = new object();

        sealed class TrackedProcess : IDisposable {
            public int Pid;
            public int SessionId;
            public long CreationTicks;
            public string ProcessName = "";
            public string ImagePath = "";
            public string Role = "";
            public bool IsElectronRenderer;
            public NativeHandle Handle;
            public bool OriginalCpuSetsKnown;
            public uint[] OriginalCpuSetIds = new uint[0];
            // 高-02: Separate Dirty (mutation attempted/succeeded -> MUST restore) from Verified
            public bool CpuSetDirty;
            public bool CpuSetVerified;
            public bool PriorityDirty;
            public bool PriorityVerified;
            public uint OriginalPriorityClass = NORMAL_PRIORITY_CLASS;
            public bool EcoDirty;
            public bool EcoVerified;
            public PowerThrottling SavedPower;
            public bool JobAssigned;

            public bool HasAnyDirty { get { return CpuSetDirty || PriorityDirty || EcoDirty; } }

            public RecoveryRecord ToLedger() {
                return new RecoveryRecord {
                    Pid = Pid,
                    SessionId = SessionId,
                    CreationTimeTicks = CreationTicks,
                    ProcessName = ProcessName,
                    ImagePath = ImagePath,
                    CpuSetDirty = CpuSetDirty,
                    OriginalCpuSetsKnown = OriginalCpuSetsKnown,
                    OriginalCpuSetIds = OriginalCpuSetIds ?? new uint[0],
                    PriorityDirty = PriorityDirty,
                    OriginalPriorityClass = OriginalPriorityClass,
                    EcoDirty = EcoDirty,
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

        public static string SessionJobName(int sessionId) {
            string scopeHash = BackupStore.Sha256Hex(Encoding.UTF8.GetBytes(AppPaths.LocalRoot.ToLowerInvariant())).Substring(0, 10);
            return string.Format(@"Local\MateLiteRendererJob_{0}_{1}", sessionId, scopeHash);
        }

        public static long GetCurrentProcessBirthTicks() {
            using (var h = new NativeHandle(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, Process.GetCurrentProcess().Id))) {
                long b;
                return !h.IsInvalid && TryReadCreationTime(h, out b) ? b : 0;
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
            } finally { foreach (var p in ps) p.Dispose(); }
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

        public static bool TryGetProcessCpuSets(SafeHandle h, out uint[] ids) {
            ids = new uint[0];
            uint req;
            if (!GetProcessDefaultCpuSets(h, null, 0, out req)) {
                int err = Marshal.GetLastWin32Error();
                if (err != 122) return false;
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
        /// Updates Job Object CPU rate control with tri-state result distinguishing write failure vs query failure (fixes 高-06).
        /// </summary>
        static bool ConfigureJobRate(SafeHandle job, bool enable, int capPercent, out bool writeSucceeded, out int winErr) {
            writeSucceeded = false;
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
            writeSucceeded = true;

            JOBOBJECT_CPU_RATE_CONTROL_INFORMATION verify;
            uint retLen;
            if (!QueryInformationJobObject(job, JobObjectCpuRateControlInformation, out verify, Marshal.SizeOf(typeof(JOBOBJECT_CPU_RATE_CONTROL_INFORMATION)), out retLen)) {
                winErr = Marshal.GetLastWin32Error();
                return false;
            }
            if (enable) return (verify.ControlFlags & JOB_OBJECT_CPU_RATE_CONTROL_ENABLE) != 0 && verify.CpuRate == info.CpuRate;
            return (verify.ControlFlags & JOB_OBJECT_CPU_RATE_CONTROL_ENABLE) == 0;
        }

        /// <summary>
        /// Architecture-safe UNICODE_STRING extraction using IntPtr.Size + buffer bounds checks (fixes 中-05).
        /// </summary>
        static string ClassifyMateSubprocess(SafeHandle h) {
            const int BufSize = 32768;
            IntPtr buf = Marshal.AllocHGlobal(BufSize);
            try {
                int retLen;
                if (NtQueryInformationProcess(h, 60, buf, BufSize, out retLen) != 0) return "unknown";
                int ptrOffset = IntPtr.Size; // 4 on x86, 8 on x64
                if (retLen < ptrOffset + IntPtr.Size) return "main";
                ushort byteLen = (ushort)Marshal.ReadInt16(buf, 0);
                IntPtr strPtr = Marshal.ReadIntPtr(buf, ptrOffset);
                if (strPtr == IntPtr.Zero || byteLen == 0) return "main";
                long rel = strPtr.ToInt64() - buf.ToInt64();
                if (rel < ptrOffset + IntPtr.Size || rel + byteLen > BufSize) return "unknown";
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

        /// <summary>
        /// Write-Ahead Recovery Ledger: merges records by (Pid, CreationTicks) without clobbering unresolved entries,
        /// and throws if persistence fails so caller can abort mutation (fixes 高-03).
        /// </summary>
        static void UpsertLedgerStrict(RecoveryRecord rec) {
            lock (LedgerLock) {
                AppPaths.EnsureDirs();
                string file = AppPaths.RecoveryLedgerFile;
                var js = new JavaScriptSerializer();
                var list = new List<RecoveryRecord>();
                if (File.Exists(file)) {
                    var existing = js.Deserialize<List<RecoveryRecord>>(File.ReadAllText(file, Encoding.UTF8));
                    if (existing != null) list = existing;
                }
                list.RemoveAll(r => r.Pid == rec.Pid && r.CreationTimeTicks == rec.CreationTimeTicks);
                if (rec.CpuSetDirty || rec.PriorityDirty || rec.EcoDirty) list.Add(rec);
                if (list.Count == 0) {
                    if (File.Exists(file)) File.Delete(file);
                } else {
                    BackupStore.SameVolumeAtomicReplace(file, new UTF8Encoding(false).GetBytes(js.Serialize(list)));
                }
            }
        }

        static void RemoveFromLedger(int pid, long creationTicks) {
            lock (LedgerLock) {
                string file = AppPaths.RecoveryLedgerFile;
                if (!File.Exists(file)) return;
                try {
                    var js = new JavaScriptSerializer();
                    var list = js.Deserialize<List<RecoveryRecord>>(File.ReadAllText(file, Encoding.UTF8));
                    if (list == null) return;
                    list.RemoveAll(r => r.Pid == pid && r.CreationTimeTicks == creationTicks);
                    if (list.Count == 0) File.Delete(file);
                    else BackupStore.SameVolumeAtomicReplace(file, new UTF8Encoding(false).GetBytes(js.Serialize(list)));
                } catch { }
            }
        }

        /// <summary>
        /// Recovers orphaned isolation records AND disables any lingering named session Job rate cap (fixes 高-03, 高-04, 高-06, 中-01).
        /// Never treats corrupted ledger or query failure as clean restore.
        /// </summary>
        public static RecoveryReport RecoverOrphanedEntries() {
            var report = new RecoveryReport();
            int mySession = Process.GetCurrentProcess().SessionId;

            // 高-06: Attempt to open any lingering named session Job Object and disable its CPU rate cap
            try {
                using (var existingJob = new NativeHandle(OpenJobObject(JOB_OBJECT_SET_ATTRIBUTES | JOB_OBJECT_QUERY, false, SessionJobName(mySession)))) {
                    if (!existingJob.IsInvalid) {
                        bool wrote; int je;
                        if (!ConfigureJobRate(existingJob, false, 0, out wrote, out je)) {
                            report.JobDisableFailed = true;
                        }
                    }
                }
            } catch { report.JobDisableFailed = true; }

            lock (LedgerLock) {
                string file = AppPaths.RecoveryLedgerFile;
                if (!File.Exists(file)) return report;

                List<RecoveryRecord> records;
                try {
                    records = new JavaScriptSerializer().Deserialize<List<RecoveryRecord>>(File.ReadAllText(file, Encoding.UTF8));
                    if (records == null) throw new InvalidDataException("null ledger");
                } catch {
                    // 高-04: Never return 0 for corrupted ledger; preserve file and mark corrupted!
                    report.LedgerCorrupted = true;
                    report.UnresolvedProcesses = 1;
                    return report;
                }

                var remaining = new List<RecoveryRecord>();
                foreach (var rec in records) {
                    if (rec.SessionId != mySession) {
                        remaining.Add(rec); // preserve other session's records (高-03)
                        continue;
                    }
                    using (var h = new NativeHandle(OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, false, rec.Pid))) {
                        if (h.IsInvalid) {
                            int err = Marshal.GetLastWin32Error();
                            if (err == 87) continue; // confirmed PID does not exist
                            remaining.Add(rec);      // access denied or transient -> preserve! (高-04)
                            continue;
                        }
                        if (HasProcessExited(h)) continue;

                        // 高-04: Distinguish TryReadCreationTime failure (preserve!) vs confirmed PID reuse (safe drop)
                        long birth;
                        if (!TryReadCreationTime(h, out birth)) {
                            remaining.Add(rec);
                            continue;
                        }
                        if (birth != rec.CreationTimeTicks) continue; // confirmed PID reused

                        // 中-01: Verify image path matches original record if recorded
                        if (!string.IsNullOrEmpty(rec.ImagePath)) {
                            string curImg = QueryImagePath(h);
                            if (string.IsNullOrEmpty(curImg)) { remaining.Add(rec); continue; }
                            if (!string.Equals(Path.GetFullPath(curImg), Path.GetFullPath(rec.ImagePath), StringComparison.OrdinalIgnoreCase)) continue;
                        }

                        bool ok = true;
                        if (rec.CpuSetDirty) {
                            if (!rec.OriginalCpuSetsKnown) {
                                ok = false;
                            } else {
                                uint[] orig = rec.OriginalCpuSetIds ?? new uint[0];
                                bool setOk = orig.Length == 0
                                    ? SetProcessDefaultCpuSets(h, null, 0)
                                    : SetProcessDefaultCpuSets(h, orig, (uint)orig.Length);
                                uint[] after;
                                if (setOk && TryGetProcessCpuSets(h, out after) && CpuSetsEqual(orig, after)) rec.CpuSetDirty = false;
                                else ok = false;
                            }
                        }
                        if (rec.PriorityDirty) {
                            uint cur = GetPriorityClass(h);
                            if (cur == 0) {
                                ok = false; // 高-04: GetPriorityClass returned failure 0 -> DO NOT clear!
                            } else if (cur == BELOW_NORMAL_PRIORITY_CLASS) {
                                if (SetPriorityClass(h, rec.OriginalPriorityClass) && GetPriorityClass(h) == rec.OriginalPriorityClass)
                                    rec.PriorityDirty = false;
                                else ok = false;
                            } else {
                                rec.PriorityDirty = false; // externally changed away from BelowNormal
                            }
                        }
                        if (rec.EcoDirty) {
                            var cur = new PowerThrottling { Version = 1 };
                            if (!GetProcessInformation(h, 4, ref cur, 12)) {
                                ok = false;
                            } else if (cur.ControlMask == 1 && cur.StateMask == 1) {
                                // 中-03: Only overwrite if still holding our EcoQoS mask
                                var saved = new PowerThrottling { Version = 1, ControlMask = rec.OriginalPowerMask, StateMask = rec.OriginalPowerState };
                                var after = new PowerThrottling { Version = 1 };
                                if (SetProcessInformation(h, 4, ref saved, 12) &&
                                    GetProcessInformation(h, 4, ref after, 12) &&
                                    after.ControlMask == saved.ControlMask && after.StateMask == saved.StateMask)
                                    rec.EcoDirty = false;
                                else ok = false;
                            } else {
                                rec.EcoDirty = false; // externally modified
                            }
                        }
                        if (!ok || rec.CpuSetDirty || rec.PriorityDirty || rec.EcoDirty) remaining.Add(rec);
                    }
                }

                report.UnresolvedProcesses = remaining.Count(r => r.SessionId == mySession);
                if (remaining.Count == 0) {
                    try { File.Delete(file); } catch { }
                } else {
                    try {
                        BackupStore.SameVolumeAtomicReplace(file, new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(remaining)));
                    } catch { }
                }
                return report;
            }
        }

        static bool RestoreTrackedVerified(TrackedProcess tp, bool restoreCpuSets, bool restorePriority, bool restoreEco) {
            if (tp.Handle == null || tp.Handle.IsInvalid) return false;
            if (HasProcessExited(tp.Handle)) {
                tp.CpuSetDirty = tp.CpuSetVerified = false;
                tp.PriorityDirty = tp.PriorityVerified = false;
                tp.EcoDirty = tp.EcoVerified = false;
                RemoveFromLedger(tp.Pid, tp.CreationTicks);
                return true;
            }

            bool allOk = true;
            if (restoreCpuSets && tp.CpuSetDirty) {
                if (!tp.OriginalCpuSetsKnown) {
                    allOk = false;
                } else {
                    uint[] orig = tp.OriginalCpuSetIds ?? new uint[0];
                    bool setOk = orig.Length == 0
                        ? SetProcessDefaultCpuSets(tp.Handle, null, 0)
                        : SetProcessDefaultCpuSets(tp.Handle, orig, (uint)orig.Length);
                    uint[] verify;
                    if (setOk && TryGetProcessCpuSets(tp.Handle, out verify) && CpuSetsEqual(orig, verify)) {
                        tp.CpuSetDirty = false;
                        tp.CpuSetVerified = false;
                    } else {
                        allOk = false;
                    }
                }
            }
            if (restorePriority && tp.PriorityDirty) {
                uint cur = GetPriorityClass(tp.Handle);
                if (cur == 0) {
                    allOk = false; // 高-04: query failed -> keep dirty!
                } else if (cur == BELOW_NORMAL_PRIORITY_CLASS) {
                    if (SetPriorityClass(tp.Handle, tp.OriginalPriorityClass) && GetPriorityClass(tp.Handle) == tp.OriginalPriorityClass) {
                        tp.PriorityDirty = false;
                        tp.PriorityVerified = false;
                    } else {
                        allOk = false;
                    }
                } else {
                    tp.PriorityDirty = false;
                    tp.PriorityVerified = false;
                }
            }
            if (restoreEco && tp.EcoDirty) {
                var cur = new PowerThrottling { Version = 1 };
                if (!GetProcessInformation(tp.Handle, 4, ref cur, 12)) {
                    allOk = false;
                } else if (cur.ControlMask == 1 && cur.StateMask == 1) {
                    var restore = tp.SavedPower;
                    var verify = new PowerThrottling { Version = 1 };
                    if (SetProcessInformation(tp.Handle, 4, ref restore, 12) &&
                        GetProcessInformation(tp.Handle, 4, ref verify, 12) &&
                        verify.ControlMask == restore.ControlMask && verify.StateMask == restore.StateMask) {
                        tp.EcoDirty = false;
                        tp.EcoVerified = false;
                    } else {
                        allOk = false;
                    }
                } else {
                    tp.EcoDirty = false;
                    tp.EcoVerified = false;
                }
            }

            try {
                if (tp.HasAnyDirty) UpsertLedgerStrict(tp.ToLedger());
                else RemoveFromLedger(tp.Pid, tp.CreationTicks);
            } catch { allOk = false; }
            return allOk;
        }

        static bool IsParentStillAlive(int parentPid, long expectedParentBirth) {
            using (var h = new NativeHandle(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, false, parentPid))) {
                if (h.IsInvalid || HasProcessExited(h)) return false;
                if (expectedParentBirth != 0) {
                    long b;
                    if (!TryReadCreationTime(h, out b) || b != expectedParentBirth) return false;
                }
                return true;
            }
        }

        public static int RunWorker(int parentPid, long parentBirth, string pipeName) {
            var startupRecovery = RecoverOrphanedEntries();
            var topo = CpuTopology.Detect();
            int mySession = Process.GetCurrentProcess().SessionId;
            string mateRoot = AppPaths.FindMateInstallRoot();
            string vtsExe = AppPaths.FindVtsExe();
            string vtsDir = string.IsNullOrEmpty(vtsExe) ? "" : Path.GetDirectoryName(vtsExe);

            var policy = new IsolationPolicy();
            var status = new IsolationStatus {
                State = startupRecovery.IsClean ? "等待配置" : "检测到上次未还原残留",
                IsolatedCoresLabel = topo.IsolatedRangeLabel,
                FullyRestored = startupRecovery.IsClean,
                UnrestoredProcesses = startupRecovery.UnresolvedProcesses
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
                    } catch { Thread.Sleep(120); }
                }
            });
            pipeThread.IsBackground = true;
            pipeThread.Start();

            // Named reusable Job Object so crashes can be recovered by next worker/client (fixes 高-06)
            var rendererJob = new NativeHandle(CreateJobObject(IntPtr.Zero, SessionJobName(mySession)));
            JobRateState jobState = JobRateState.Disabled;
            int activeJobCap = 0;
            var jobAssignedKeys = new HashSet<string>();
            var tracked = new Dictionary<int, TrackedProcess>();
            var fgWatch = new Stopwatch();
            long nextScanMs = 0;
            int finalUnrestored = startupRecovery.UnresolvedProcesses;

            Action deactivateAll = delegate() {
                bool jobOffOk = true;
                if (jobState != JobRateState.Disabled && !rendererJob.IsInvalid) {
                    bool wrote; int je;
                    jobOffOk = ConfigureJobRate(rendererJob, false, 0, out wrote, out je);
                    jobState = jobOffOk ? JobRateState.Disabled : JobRateState.Unknown;
                    if (jobOffOk) activeJobCap = 0;
                }

                int unrestored = 0;
                foreach (var kv in tracked.ToArray()) {
                    var tp = kv.Value;
                    bool ok = RestoreTrackedVerified(tp, true, true, true);
                    if (ok && !tp.HasAnyDirty) {
                        tp.Dispose();
                        tracked.Remove(kv.Key);
                    } else {
                        unrestored++;
                    }
                }
                if (!jobOffOk) unrestored++;
                finalUnrestored = unrestored;
            };

            try {
                while (running) {
                    if (!IsParentStillAlive(parentPid, parentBirth)) break;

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
                        if (tracked.Count > 0 || jobState != JobRateState.Disabled) deactivateAll();
                        lock (sync) {
                            status.Active = false;
                            status.WaitingGame = !shouldActivate;
                            status.IsolatedProcesses = tracked.Values.Count(x => x.CpuSetVerified);
                            status.CappedRenderers = jobState == JobRateState.Enabled ? jobAssignedKeys.Count : 0;
                            status.EcoProcesses = tracked.Values.Count(x => x.EcoVerified || x.PriorityVerified);
                            status.JobRateCapActive = jobState == JobRateState.Enabled;
                            status.FullyRestored = finalUnrestored == 0 && jobState == JobRateState.Disabled;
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

                    // 高-05: Electron Job cap is strictly coupled with IsolateMateUi so old & new renderers stay consistent
                    bool wantJobCap = pol.IsolateMateUi && pol.CapElectronCpu;
                    int wantedCap = Math.Max(5, Math.Min(50, pol.ElectronCpuCapPercent));
                    if (wantJobCap && !rendererJob.IsInvalid) {
                        if (jobState != JobRateState.Enabled || activeJobCap != wantedCap) {
                            bool wrote; int je;
                            if (ConfigureJobRate(rendererJob, true, wantedCap, out wrote, out je)) {
                                jobState = JobRateState.Enabled;
                                activeJobCap = wantedCap;
                            } else {
                                if (wrote) jobState = JobRateState.Unknown; // 高-06: write succeeded, query failed -> MUST disable later!
                                errors++;
                                lastErr = je;
                            }
                        }
                    } else if (!wantJobCap && jobState != JobRateState.Disabled && !rendererJob.IsInvalid) {
                        bool wrote; int je;
                        if (ConfigureJobRate(rendererJob, false, 0, out wrote, out je)) {
                            jobState = JobRateState.Disabled;
                            activeJobCap = 0;
                        } else {
                            jobState = JobRateState.Unknown;
                            errors++;
                            lastErr = je;
                        }
                    }

                    // Reconcile existing tracked processes dynamically (fixes 中-03 & 高-05)
                    foreach (var kv in tracked.ToArray()) {
                        var tp = kv.Value;
                        if (tp.Handle == null || tp.Handle.IsInvalid || HasProcessExited(tp.Handle)) {
                            jobAssignedKeys.Remove(tp.Pid + "-" + tp.CreationTicks);
                            RemoveFromLedger(tp.Pid, tp.CreationTicks);
                            tp.Dispose();
                            tracked.Remove(kv.Key);
                            continue;
                        }
                        bool roleWanted = tp.Role == "live2d" ? pol.IsolateLive2D : pol.IsolateMateUi;
                        if (!roleWanted) {
                            if (RestoreTrackedVerified(tp, true, true, true) && !tp.HasAnyDirty) {
                                tp.Dispose();
                                tracked.Remove(kv.Key);
                            } else { errors++; }
                            continue;
                        }
                        if (tp.Role != "live2d") {
                            if (!pol.LowerPriority && (tp.PriorityDirty || tp.EcoDirty)) {
                                if (!RestoreTrackedVerified(tp, false, true, true)) errors++;
                            } else if (pol.LowerPriority) {
                                if (!tp.PriorityVerified) ApplyPriorityVerified(tp, ref errors, ref lastErr);
                                if (!tp.EcoVerified) ApplyEcoVerified(tp, ref errors, ref lastErr);
                            }
                        }
                        if (tp.IsElectronRenderer && wantJobCap && !tp.JobAssigned && !rendererJob.IsInvalid) {
                            string jkey = tp.Pid + "-" + tp.CreationTicks;
                            if (jobAssignedKeys.Contains(jkey)) tp.JobAssigned = true;
                            else if (AssignProcessToJobObject(rendererJob, tp.Handle)) { tp.JobAssigned = true; jobAssignedKeys.Add(jkey); }
                            else { errors++; lastErr = Marshal.GetLastWin32Error(); }
                        }
                    }

                    // Scan for new targets
                    if (fgWatch.ElapsedMilliseconds >= nextScanMs) {
                        nextScanMs = fgWatch.ElapsedMilliseconds + 3000;
                        var procs = Process.GetProcesses();
                        try {
                            foreach (var p in procs) {
                                try {
                                    if (tracked.ContainsKey(p.Id)) continue;
                                    if (p.SessionId != mySession) continue;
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

                                    NativeHandle h = new NativeHandle(OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE | PROCESS_SET_QUOTA | PROCESS_TERMINATE, false, p.Id));
                                    if (h.IsInvalid) {
                                        h.Dispose();
                                        h = new NativeHandle(OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, false, p.Id));
                                    }
                                    if (h.IsInvalid) {
                                        int err = Marshal.GetLastWin32Error();
                                        h.Dispose();
                                        if (err != 87) { errors++; if (lastErr != 5) lastErr = err; }
                                        continue;
                                    }

                                    bool ownershipTaken = false;
                                    TrackedProcess tp = null;
                                    try {
                                        if (HasProcessExited(h)) continue;
                                        long birth;
                                        if (!TryReadCreationTime(h, out birth)) continue;
                                        string imgPath = QueryImagePath(h);
                                        if (string.IsNullOrEmpty(imgPath)) continue;

                                        // 中-01: Strict normalized directory boundary check!
                                        string role = null;
                                        bool isRenderer = false;
                                        if (candidateMate) {
                                            if (string.IsNullOrEmpty(mateRoot) || !AppPaths.IsPathInsideDir(imgPath, mateRoot)) continue;
                                            if (string.Equals(name, "直播伴侣", StringComparison.OrdinalIgnoreCase)) {
                                                string sub = ClassifyMateSubprocess(h);
                                                if (sub == "renderer" || sub == "utility" || sub == "gpu" || sub == "other") {
                                                    role = "mate-" + sub;
                                                    isRenderer = (sub == "renderer");
                                                }
                                            } else { role = "mate-helper"; }
                                        } else if (candidateLive2d) {
                                            // 中-01: Never allow unknown vtsDir to match arbitrary same-name executable!
                                            bool validVts = string.Equals(name, "VTube Studio", StringComparison.OrdinalIgnoreCase) &&
                                                !string.IsNullOrEmpty(vtsDir) && AppPaths.IsPathInsideDir(imgPath, vtsDir);
                                            bool validFace = string.Equals(name, "ExpressionApp", StringComparison.OrdinalIgnoreCase) &&
                                                ((!string.IsNullOrEmpty(vtsDir) && AppPaths.IsPathInsideDir(imgPath, vtsDir)) ||
                                                 AppPaths.IsPathInsideDir(imgPath, @"C:\Program Files\NVIDIA Corporation"));
                                            if (validVts || validFace) role = "live2d";
                                        }
                                        if (role == null) continue;

                                        tp = new TrackedProcess {
                                            Pid = p.Id,
                                            SessionId = mySession,
                                            CreationTicks = birth,
                                            ProcessName = name,
                                            ImagePath = Path.GetFullPath(imgPath),
                                            Role = role,
                                            IsElectronRenderer = isRenderer,
                                            Handle = h
                                        };
                                        ownershipTaken = true;

                                        // Capture original states BEFORE mutating anything
                                        uint[] origSets;
                                        tp.OriginalCpuSetsKnown = TryGetProcessCpuSets(tp.Handle, out origSets);
                                        tp.OriginalCpuSetIds = origSets;
                                        uint origPrio = GetPriorityClass(tp.Handle);
                                        tp.OriginalPriorityClass = origPrio != 0 ? origPrio : NORMAL_PRIORITY_CLASS;
                                        var origPower = new PowerThrottling { Version = 1 };
                                        bool origPowerKnown = GetProcessInformation(tp.Handle, 4, ref origPower, 12);
                                        if (origPowerKnown) tp.SavedPower = origPower;

                                        // 高-02 & 高-03: Write-Ahead Ledger BEFORE mutating CPU Sets
                                        if (tp.OriginalCpuSetsKnown && topo.IsolatedCpuSetIds.Length > 0) {
                                            tp.CpuSetDirty = true;
                                            UpsertLedgerStrict(tp.ToLedger()); // WAL before OS call!
                                            if (SetProcessDefaultCpuSets(tp.Handle, topo.IsolatedCpuSetIds, (uint)topo.IsolatedCpuSetIds.Length)) {
                                                uint[] verify;
                                                if (TryGetProcessCpuSets(tp.Handle, out verify) && CpuSetsEqual(topo.IsolatedCpuSetIds, verify)) {
                                                    tp.CpuSetVerified = true;
                                                } else {
                                                    // 高-02: Read-back failed after write -> attempt immediate rollback, keep Dirty if rollback fails!
                                                    errors++;
                                                    RestoreTrackedVerified(tp, true, false, false);
                                                }
                                            } else {
                                                tp.CpuSetDirty = false;
                                                RemoveFromLedger(tp.Pid, tp.CreationTicks);
                                                errors++;
                                                lastErr = Marshal.GetLastWin32Error();
                                            }
                                        } else if (!tp.OriginalCpuSetsKnown) {
                                            errors++;
                                            lastErr = Marshal.GetLastWin32Error();
                                        }

                                        if (isRenderer && wantJobCap && !rendererJob.IsInvalid) {
                                            string jkey = tp.Pid + "-" + tp.CreationTicks;
                                            if (jobAssignedKeys.Contains(jkey)) tp.JobAssigned = true;
                                            else if (AssignProcessToJobObject(rendererJob, tp.Handle)) { tp.JobAssigned = true; jobAssignedKeys.Add(jkey); }
                                            else { errors++; lastErr = Marshal.GetLastWin32Error(); }
                                        }

                                        if (pol.LowerPriority && role != "live2d") {
                                            ApplyPriorityVerified(tp, ref errors, ref lastErr);
                                            ApplyEcoVerified(tp, ref errors, ref lastErr);
                                        }

                                        if (tp.HasAnyDirty || tp.JobAssigned) {
                                            tracked[p.Id] = tp;
                                            tp = null;
                                        } else {
                                            tp.Dispose();
                                            tp = null;
                                        }
                                    } finally {
                                        if (!ownershipTaken) h.Dispose();
                                        if (tp != null) {
                                            // 中-02: If partial rollback fails, ensure WAL still holds the failed record before disposing!
                                            bool rbOk = RestoreTrackedVerified(tp, true, true, true);
                                            if (!rbOk && tp.HasAnyDirty) {
                                                try { UpsertLedgerStrict(tp.ToLedger()); } catch { }
                                            }
                                            tp.Dispose();
                                        }
                                    }
                                } catch { }
                            }
                        } finally { foreach (var p in procs) p.Dispose(); }
                    }

                    lock (sync) {
                        status.Active = true;
                        status.WaitingGame = false;
                        status.IsolatedProcesses = tracked.Values.Count(x => x.CpuSetVerified);
                        status.CappedRenderers = jobState == JobRateState.Enabled ? tracked.Values.Count(x => x.JobAssigned) : 0;
                        status.EcoProcesses = tracked.Values.Count(x => x.EcoVerified || x.PriorityVerified);
                        status.JobRateCapActive = jobState == JobRateState.Enabled;
                        status.Errors = errors;
                        status.LastErrorCode = lastErr;
                        status.FullyRestored = true;
                        status.UnrestoredProcesses = 0;
                        status.State = errors > 0 && status.IsolatedProcesses == 0 ? "权限不足或应用失败" : "核心隔离生效中";
                        status.Detail = string.Format("已隔离 {0} 个进程至 {1} · 网页限速 {2} 个（{3}）· 保护 MediaSDK 推流",
                            status.IsolatedProcesses, topo.IsolatedRangeLabel, status.CappedRenderers,
                            jobState == JobRateState.Enabled ? activeJobCap + "%" : "未限速");
                    }
                    Thread.Sleep(550);
                }
            } finally {
                running = false;
                for (int attempt = 0; attempt < 4; attempt++) {
                    deactivateAll();
                    if (finalUnrestored == 0 && jobState == JobRateState.Disabled) break;
                    Thread.Sleep(200);
                }
                // 中-02: Dispose ALL remaining native handles cleanly even if restore failed
                foreach (var tp in tracked.Values) tp.Dispose();
                tracked.Clear();
                if (!rendererJob.IsInvalid) rendererJob.Dispose();
            }
            return (finalUnrestored == 0 && jobState == JobRateState.Disabled) ? 0 : 2;
        }

        static void ApplyPriorityVerified(TrackedProcess tp, ref int errors, ref int lastErr) {
            uint curPrio = GetPriorityClass(tp.Handle);
            if (curPrio != NORMAL_PRIORITY_CLASS) return;
            tp.OriginalPriorityClass = curPrio;
            tp.PriorityDirty = true;
            try { UpsertLedgerStrict(tp.ToLedger()); } catch { tp.PriorityDirty = false; errors++; return; }

            if (SetPriorityClass(tp.Handle, BELOW_NORMAL_PRIORITY_CLASS)) {
                if (GetPriorityClass(tp.Handle) == BELOW_NORMAL_PRIORITY_CLASS) {
                    tp.PriorityVerified = true;
                } else {
                    // 高-02: Set succeeded but read-back failed -> rollback immediately, keep dirty if rollback fails
                    errors++;
                    RestoreTrackedVerified(tp, false, true, false);
                }
            } else {
                tp.PriorityDirty = false;
                try { if (tp.HasAnyDirty) UpsertLedgerStrict(tp.ToLedger()); else RemoveFromLedger(tp.Pid, tp.CreationTicks); } catch { }
                errors++;
                lastErr = Marshal.GetLastWin32Error();
            }
        }

        static void ApplyEcoVerified(TrackedProcess tp, ref int errors, ref int lastErr) {
            var saved = new PowerThrottling { Version = 1 };
            if (!GetProcessInformation(tp.Handle, 4, ref saved, 12) || saved.ControlMask != 0) return;
            tp.SavedPower = saved;
            tp.EcoDirty = true;
            try { UpsertLedgerStrict(tp.ToLedger()); } catch { tp.EcoDirty = false; errors++; return; }

            var eco = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = 1 };
            if (SetProcessInformation(tp.Handle, 4, ref eco, 12)) {
                // 中-03: Read back EcoQoS to verify!
                var check = new PowerThrottling { Version = 1 };
                if (GetProcessInformation(tp.Handle, 4, ref check, 12) && check.ControlMask == 1 && check.StateMask == 1) {
                    tp.EcoVerified = true;
                } else {
                    errors++;
                    RestoreTrackedVerified(tp, false, false, true);
                }
            } else {
                tp.EcoDirty = false;
                try { if (tp.HasAnyDirty) UpsertLedgerStrict(tp.ToLedger()); else RemoveFromLedger(tp.Pid, tp.CreationTicks); } catch { }
                errors++;
                lastErr = Marshal.GetLastWin32Error();
            }
        }

        public static string RunSelfTest() {
            var topo = CpuTopology.Detect();
            if (topo.IsolatedCpuSetIds.Length == 0) throw new Exception("No isolated CPU Set IDs available");
            int mySession = Process.GetCurrentProcess().SessionId;

            using (var proc = Process.Start(new ProcessStartInfo(AppPaths.SelfExe, "--sleep-child") {
                UseShellExecute = false,
                CreateNoWindow = true
            })) {
                try {
                    Thread.Sleep(250);
                    using (var h = new NativeHandle(OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_QUOTA | PROCESS_TERMINATE | SYNCHRONIZE, false, proc.Id))) {
                        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());

                        // 1. Empty CPU Sets roundtrip
                        uint[] origEmpty;
                        if (!TryGetProcessCpuSets(h, out origEmpty) || origEmpty.Length != 0) throw new Exception("Expected initial empty CPU sets");
                        if (!SetProcessDefaultCpuSets(h, topo.IsolatedCpuSetIds, (uint)topo.IsolatedCpuSetIds.Length)) throw new Exception("Apply CPU sets failed");
                        uint[] afterApply;
                        if (!TryGetProcessCpuSets(h, out afterApply) || !CpuSetsEqual(topo.IsolatedCpuSetIds, afterApply)) throw new Exception("Verify applied CPU sets failed");
                        if (!SetProcessDefaultCpuSets(h, null, 0)) throw new Exception("Restore empty CPU sets failed");

                        // 2. Non-empty custom CPU Sets preservation
                        uint[] customOrig = new[] { topo.IsolatedCpuSetIds[0] };
                        if (!SetProcessDefaultCpuSets(h, customOrig, (uint)customOrig.Length)) throw new Exception("Seed custom CPU set failed");
                        uint[] readOrig;
                        if (!TryGetProcessCpuSets(h, out readOrig) || !CpuSetsEqual(customOrig, readOrig)) throw new Exception("Read custom CPU set failed");
                        if (!SetProcessDefaultCpuSets(h, topo.IsolatedCpuSetIds, (uint)topo.IsolatedCpuSetIds.Length)) throw new Exception("Override custom CPU set failed");
                        if (!SetProcessDefaultCpuSets(h, readOrig, (uint)readOrig.Length)) throw new Exception("Restore custom CPU set failed");
                        uint[] verifyCustom;
                        if (!TryGetProcessCpuSets(h, out verifyCustom) || !CpuSetsEqual(customOrig, verifyCustom)) throw new Exception("Original custom CPU set was lost!");

                        // 3. 高-04: Corrupted ledger MUST NOT return IsClean==true!
                        File.WriteAllText(AppPaths.RecoveryLedgerFile, "{corrupted_json", Encoding.UTF8);
                        var corruptRep = RecoverOrphanedEntries();
                        if (corruptRep.IsClean || !corruptRep.LedgerCorrupted) throw new Exception("Corrupted ledger must be flagged as unclean!");
                        File.Delete(AppPaths.RecoveryLedgerFile);

                        // 4. WAL Orphan recovery restores custom CPU Set -> empty + verifies image path & session
                        long birth;
                        if (!TryReadCreationTime(h, out birth)) throw new Exception("Read creation time failed");
                        UpsertLedgerStrict(new RecoveryRecord {
                            Pid = proc.Id,
                            SessionId = mySession,
                            CreationTimeTicks = birth,
                            ProcessName = proc.ProcessName,
                            ImagePath = QueryImagePath(h),
                            CpuSetDirty = true,
                            OriginalCpuSetsKnown = true,
                            OriginalCpuSetIds = new uint[0]
                        });
                        var orphanRep = RecoverOrphanedEntries();
                        if (!orphanRep.IsClean) throw new Exception("Orphan recovery failed: unresolved=" + orphanRep.UnresolvedProcesses);
                        uint[] verifyOrphan;
                        if (!TryGetProcessCpuSets(h, out verifyOrphan) || verifyOrphan.Length != 0) throw new Exception("Orphan recovery did not restore CPU sets");

                        // 5. Named reusable Job Object: 100x toggle + cross-handle OpenJobObject disable recovery (高-03 & 高-06)
                        using (var job = new NativeHandle(CreateJobObject(IntPtr.Zero, SessionJobName(mySession)))) {
                            if (job.IsInvalid) throw new Exception("CreateJobObject failed");
                            if (!AssignProcessToJobObject(job, h)) throw new Exception("AssignProcessToJobObject failed");
                            bool wrote; int je;
                            for (int i = 0; i < 100; i++) {
                                if (!ConfigureJobRate(job, true, 15, out wrote, out je)) throw new Exception("Job enable #" + i + " failed err=" + je);
                                if (!ConfigureJobRate(job, false, 0, out wrote, out je)) throw new Exception("Job disable #" + i + " failed err=" + je);
                            }
                            // Enable rate cap and verify RecoverOrphanedEntries disables it via OpenJobObject!
                            if (!ConfigureJobRate(job, true, 15, out wrote, out je)) throw new Exception("Job enable before recovery failed");
                            var jobRec = RecoverOrphanedEntries();
                            if (!jobRec.IsClean) throw new Exception("Named Job recovery failed");
                            JOBOBJECT_CPU_RATE_CONTROL_INFORMATION q; uint rl;
                            if (!QueryInformationJobObject(job, JobObjectCpuRateControlInformation, out q, Marshal.SizeOf(typeof(JOBOBJECT_CPU_RATE_CONTROL_INFORMATION)), out rl) ||
                                (q.ControlFlags & JOB_OBJECT_CPU_RATE_CONTROL_ENABLE) != 0)
                                throw new Exception("Named Job rate cap was not disabled by orphan recovery!");
                        }
                        return string.Format("CPU Sets + Corrupted Ledger Guard + WAL Recovery + 100x Named Job OK ({0})", topo.IsolatedRangeLabel);
                    }
                } finally {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                }
            }
        }
    }

    /// <summary>
    /// Fully async non-blocking Named Pipe client passing --root & --parent-birth (fixes 高-01, 高-04, 中-04).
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

        public Task StartAsync(IsolationPolicy initialPolicy, bool runAsAdmin) {
            return Task.Run(() => StartBlocking(initialPolicy, runAsAdmin));
        }

        void StartBlocking(IsolationPolicy initialPolicy, bool runAsAdmin) {
            StopBlocking();
            pipeName = "MateLiteIso_" + Guid.NewGuid().ToString("N");
            long birth = CoreIsolator.GetCurrentProcessBirthTicks();
            string args = string.Format("--worker {0} {1} --parent-birth {2} --root \"{3}\"",
                Process.GetCurrentProcess().Id, pipeName, birth, AppPaths.LocalRoot);
            var psi = new ProcessStartInfo(AppPaths.SelfExe, args) {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            if (runAsAdmin) psi.Verb = "runas";
            worker = Process.Start(psi);
            IsElevated = runAsAdmin;
            Thread.Sleep(240);
            var st = SyncWithTimeout(initialPolicy, 1500);
            if (!IsRunning) throw new Exception("隔离后台进程未能正常启动或已提前退出。");
            if (st.Errors > 0 && st.State.StartsWith("通信异常")) throw new Exception(st.State);
        }

        public Task<IsolationStatus> SyncAsync(IsolationPolicy policy, int timeoutMs = 1200) {
            return Task.Run(() => SyncWithTimeout(policy, timeoutMs));
        }

        IsolationStatus SyncWithTimeout(IsolationPolicy policy, int timeoutMs) {
            if (!IsRunning) {
                LastStatus = new IsolationStatus { State = "隔离进程已退出", Errors = worker != null ? 1 : 0, FullyRestored = worker == null };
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

        public Task<bool> StopAsync() {
            return Task.Run(() => StopBlocking());
        }

        bool StopBlocking() {
            bool verifiedClean = true;
            if (worker != null) {
                try {
                    if (!worker.HasExited) {
                        SyncWithTimeout(new IsolationPolicy { StopRequested = true }, 1500);
                        if (!worker.WaitForExit(5000)) {
                            verifiedClean = false;
                            try { worker.Kill(); worker.WaitForExit(1000); } catch { }
                        }
                    }
                    // 高-04: ALWAYS check ExitCode even if worker had ALREADY exited before Stop was called!
                    if (worker.HasExited) {
                        try { if (worker.ExitCode != 0) verifiedClean = false; }
                        catch { verifiedClean = false; }
                    } else {
                        verifiedClean = false;
                    }
                } catch { verifiedClean = false; }
                finally {
                    worker.Dispose();
                    worker = null;
                }
            }
            var rec = CoreIsolator.RecoverOrphanedEntries();
            if (!rec.IsClean) verifiedClean = false;

            IsElevated = false;
            LastStatus = new IsolationStatus {
                State = verifiedClean ? "未开启" : "部分还原未确认",
                FullyRestored = verifiedClean,
                UnrestoredProcesses = rec.UnresolvedProcesses
            };
            return verifiedClean;
        }

        public void Dispose() {
            StopBlocking();
        }
    }
}
