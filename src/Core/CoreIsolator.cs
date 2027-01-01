using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace MateLite.Core {
    public sealed class IsolationPolicy {
        public string GameProcess = "";
        public bool AlwaysActive = false;
        public bool IsolateMateUi = false;
        public bool IsolateLive2D = false;
        public bool CapElectronCpu = false;
        public int ElectronCpuCapPercent = 15;
        public bool LowerPriority = false;
        public int DelaySeconds = 3;
        public bool StopRequested = false;

        [ScriptIgnore]
        public bool HasTargets { get { return IsolateMateUi || IsolateLive2D; } }

        public static IsolationPolicy FromConfig(AppConfig config, CpuTopologyInfo topology) {
            var policy = new IsolationPolicy {
                GameProcess = config.GameProcess,
                AlwaysActive = config.IsolateAlways,
                IsolateMateUi = config.IsolateMateUi,
                IsolateLive2D = config.UseLive2D && config.IsolateLive2D,
                CapElectronCpu = config.CapElectronCpu,
                ElectronCpuCapPercent = config.ElectronCpuCapPercent,
                LowerPriority = config.LowerBackgroundPriority,
                DelaySeconds = config.DelaySeconds
            };
            policy.RestrictToSupportedTargets(topology);
            return policy;
        }

        internal void RestrictToSupportedTargets(CpuTopologyInfo topology) {
            if (topology == null || topology.IsolatedCpuSetIds.Length == 0) IsolateMateUi = false;
            if (topology == null || !topology.SupportsLive2DExperiment) IsolateLive2D = false;
            if (!IsolateMateUi) CapElectronCpu = LowerPriority = false;
            if (!HasTargets) AlwaysActive = false;
        }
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
        public int ExternalConflicts;
        public int PreservedExternalCount;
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
        public uint[] AppliedCpuSetIds = new uint[0]; // Confirmed last applied CPU Sets
        public uint[] PendingAppliedCpuSetIds = new uint[0]; // 高-08: Target set being written during applying phase
        public string CpuSetApplyPhase = "idle"; // idle | applying | applied
        public bool PriorityDirty;
        public uint OriginalPriorityClass = 0x20;
        public bool EcoDirty;
        public uint OriginalPowerMask;
        public uint OriginalPowerState;
    }

    public sealed class RecoveryReport {
        public int UnresolvedProcesses;
        public bool LedgerCorrupted;
        public bool LedgerWriteFailed;
        public bool JobDisableFailed;
        public bool IsClean { get { return UnresolvedProcesses == 0 && !LedgerCorrupted && !LedgerWriteFailed && !JobDisableFailed; } }
    }

    public sealed class NativeHandle : SafeHandleZeroOrMinusOneIsInvalid {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);

        NativeHandle() : base(true) { }
        public NativeHandle(IntPtr h) : base(true) { SetHandle(h); }
        protected override bool ReleaseHandle() { return CloseHandle(handle); }
    }

    /// <summary>
    /// Inverted Cross-Integrity Pipe + Cross-Process Mutex WAL + Named Recoverable Job Object (0.6.3).
    /// - UI hosts NamedPipeServerStream (Medium Integrity); Admin/Standard Worker connects as client -> eliminates UAC Access Denied!
    /// - Cross-process named Mutex protects WAL ledger reads/writes/recoveries (H-R03).
    /// - Inherits preserved originals from unresolved WAL records instead of overwriting them (H-R02).
    /// - Distinguishes OpenJobObject ERROR_FILE_NOT_FOUND(2) vs ERROR_ACCESS_DENIED(5) and queries initial Job state (H-R04).
    /// - Always validates remaining WAL unresolved count before setting FullyRestored & Worker exit code (H-R05).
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
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern IntPtr CommandLineToArgvW(string commandLine, out int count);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);

        [StructLayout(LayoutKind.Sequential)]
        struct PowerThrottling { public uint Version; public uint ControlMask; public uint StateMask; }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_CPU_RATE_CONTROL_INFORMATION { public uint ControlFlags; public uint CpuRate; }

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
            public uint[] AppliedCpuSetIds = new uint[0];
            public uint[] PendingAppliedCpuSetIds = new uint[0];
            public string CpuSetApplyPhase = "idle";
            public bool ExternalCpuSetConflict;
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
                    AppliedCpuSetIds = AppliedCpuSetIds ?? new uint[0],
                    PendingAppliedCpuSetIds = PendingAppliedCpuSetIds ?? new uint[0],
                    CpuSetApplyPhase = CpuSetApplyPhase ?? "idle",
                    PriorityDirty = PriorityDirty,
                    OriginalPriorityClass = OriginalPriorityClass,
                    EcoDirty = EcoDirty,
                    OriginalPowerMask = SavedPower.ControlMask,
                    OriginalPowerState = SavedPower.StateMask
                };
            }

            public void Dispose() {
                if (Handle != null) { Handle.Dispose(); Handle = null; }
            }
        }

        static string ScopeHash() {
            return BackupStore.Sha256Hex(Encoding.UTF8.GetBytes(AppPaths.LocalRoot.ToLowerInvariant())).Substring(0, 12);
        }

        public static string SessionJobName(int sessionId) {
            return string.Format(@"Local\MateLiteRendererJob_{0}_{1}", sessionId, ScopeHash());
        }

        static string LedgerMutexName() {
            return @"Local\MateLiteLedgerMutex_" + ScopeHash();
        }

        /// <summary>
        /// Cross-process named Mutex protecting all WAL ledger operations (fixes H-R03).
        /// </summary>
        static T WithLedgerMutex<T>(Func<T> action) {
            using (var mutex = new Mutex(false, LedgerMutexName())) {
                bool acquired = false;
                try {
                    try { acquired = mutex.WaitOne(5000); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new TimeoutException("获取恢复账本跨进程锁超时。");
                    return action();
                } finally {
                    if (acquired) { try { mutex.ReleaseMutex(); } catch { } }
                }
            }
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

        static bool HasProcessExited(SafeHandle h) { return WaitForSingleObject(h, 0) == WAIT_OBJECT_0; }

        public static bool TryGetProcessCpuSets(SafeHandle h, out uint[] ids) {
            ids = new uint[0];
            uint req;
            if (!GetProcessDefaultCpuSets(h, null, 0, out req)) {
                if (Marshal.GetLastWin32Error() != 122) return false;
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

        static JobRateState QueryJobRateState(SafeHandle job) {
            if (job == null || job.IsInvalid) return JobRateState.Unknown;
            JOBOBJECT_CPU_RATE_CONTROL_INFORMATION verify;
            uint retLen;
            if (!QueryInformationJobObject(job, JobObjectCpuRateControlInformation, out verify, Marshal.SizeOf(typeof(JOBOBJECT_CPU_RATE_CONTROL_INFORMATION)), out retLen))
                return JobRateState.Unknown;
            return (verify.ControlFlags & JOB_OBJECT_CPU_RATE_CONTROL_ENABLE) != 0 ? JobRateState.Enabled : JobRateState.Disabled;
        }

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

        // Require an unambiguous renderer switch. A substring in a URL, feature
        // value or quoted directory must not opt the browser or GPU process in.
        internal static bool IsRendererCommand(string commandLine) {
            if (string.IsNullOrWhiteSpace(commandLine)) return false;
            int argc;
            IntPtr argv = CommandLineToArgvW(commandLine, out argc);
            if (argv == IntPtr.Zero) return false;
            try {
                bool renderer = false;
                for (int i = 1; i < argc; i++) {
                    string arg = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                    if (arg == "--") break;
                    if (arg == null || !arg.StartsWith("--type=", StringComparison.OrdinalIgnoreCase)) continue;
                    if (renderer || !string.Equals(arg, "--type=renderer", StringComparison.OrdinalIgnoreCase)) return false;
                    renderer = true;
                }
                return renderer;
            } finally { LocalFree(argv); }
        }

        static bool IsMateRenderer(SafeHandle h) {
            const int BufSize = 32768;
            IntPtr buf = Marshal.AllocHGlobal(BufSize);
            try {
                int retLen;
                if (NtQueryInformationProcess(h, 60, buf, BufSize, out retLen) != 0) return false;
                int ptrOffset = IntPtr.Size;
                if (retLen < ptrOffset + IntPtr.Size || retLen > BufSize) return false;
                ushort byteLen = (ushort)Marshal.ReadInt16(buf, 0);
                IntPtr strPtr = Marshal.ReadIntPtr(buf, ptrOffset);
                if (strPtr == IntPtr.Zero || byteLen == 0 || byteLen % 2 != 0) return false;
                long rel = strPtr.ToInt64() - buf.ToInt64();
                if (rel < ptrOffset + IntPtr.Size || rel + byteLen > retLen) return false;
                return IsRendererCommand(Marshal.PtrToStringUni(strPtr, byteLen / 2));
            } catch { return false; }
            finally { Marshal.FreeHGlobal(buf); }
        }

        static bool IsForegroundProcess(string procName, int sessionId) {
            if (string.IsNullOrWhiteSpace(procName)) return false;
            int fgPid; GetWindowThreadProcessId(GetForegroundWindow(), out fgPid);
            if (fgPid <= 0) return false;
            try { using (var p = Process.GetProcessById(fgPid)) return p.SessionId == sessionId && string.Equals(p.ProcessName, procName, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        static bool IsMateForeground(int sessionId) {
            int fgPid; GetWindowThreadProcessId(GetForegroundWindow(), out fgPid);
            if (fgPid <= 0) return true;
            try { using (var p = Process.GetProcessById(fgPid)) return p.SessionId == sessionId && string.Equals(p.ProcessName, "直播伴侣", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        enum LedgerLookupStatus { NotFound, Found, Error }

        /// <summary>
        /// Tri-state WAL lookup: distinguishes NotFound vs Found vs Error so read failures NEVER erase original baselines (fixes A-H02).
        /// </summary>
        static LedgerLookupStatus LookupLedgerRecord(int pid, long birthTicks, out RecoveryRecord record) {
            record = null;
            try {
                RecoveryRecord found = null;
                bool ok = WithLedgerMutex(() => {
                    string file = AppPaths.RecoveryLedgerFile;
                    if (!File.Exists(file)) return true;
                    var list = new JavaScriptSerializer().Deserialize<List<RecoveryRecord>>(File.ReadAllText(file, Encoding.UTF8));
                    if (list == null) throw new InvalidDataException("WAL ledger is null");
                    found = list.FirstOrDefault(r => r.Pid == pid && r.CreationTimeTicks == birthTicks);
                    return true;
                });
                record = found;
                return found != null ? LedgerLookupStatus.Found : (ok ? LedgerLookupStatus.NotFound : LedgerLookupStatus.Error);
            } catch {
                record = null;
                return LedgerLookupStatus.Error;
            }
        }

        static RecoveryRecord TryFindExistingLedgerRecord(int pid, long birthTicks) {
            RecoveryRecord rec;
            return LookupLedgerRecord(pid, birthTicks, out rec) == LedgerLookupStatus.Found ? rec : null;
        }

        static int CountUnresolvedInLedger(int sessionId, out bool corrupted) {
            bool isCorrupt = false;
            int count = WithLedgerMutex(() => {
                string file = AppPaths.RecoveryLedgerFile;
                if (!File.Exists(file)) return 0;
                try {
                    var list = new JavaScriptSerializer().Deserialize<List<RecoveryRecord>>(File.ReadAllText(file, Encoding.UTF8));
                    if (list == null) { isCorrupt = true; return 1; }
                    return list.Count(r => r.SessionId == sessionId && (r.CpuSetDirty || r.PriorityDirty || r.EcoDirty));
                } catch { isCorrupt = true; return 1; }
            });
            corrupted = isCorrupt;
            return count;
        }

        /// <summary>
        /// Cross-process mutex-protected WAL upsert; preserves existing original baselines & dirty flags unless explicitly verified cleared (fixes A-H02).
        /// </summary>
        static void UpsertLedgerStrict(RecoveryRecord rec, bool allowClearDirty = false) {
            WithLedgerMutex(() => {
                AppPaths.EnsureDirs();
                string file = AppPaths.RecoveryLedgerFile;
                var js = new JavaScriptSerializer();
                var list = new List<RecoveryRecord>();
                if (File.Exists(file)) {
                    var existing = js.Deserialize<List<RecoveryRecord>>(File.ReadAllText(file, Encoding.UTF8));
                    if (existing == null) throw new InvalidDataException("恢复账本已损坏");
                    list = existing;
                }
                var prev = list.FirstOrDefault(r => r.Pid == rec.Pid && r.CreationTimeTicks == rec.CreationTimeTicks);
                if (prev != null) {
                    if (prev.OriginalCpuSetsKnown) {
                        rec.OriginalCpuSetsKnown = true;
                        rec.OriginalCpuSetIds = prev.OriginalCpuSetIds;
                    }
                    if (!allowClearDirty) {
                        if (prev.CpuSetDirty && !rec.CpuSetDirty) {
                            rec.CpuSetDirty = true;
                            rec.AppliedCpuSetIds = prev.AppliedCpuSetIds;
                            rec.PendingAppliedCpuSetIds = prev.PendingAppliedCpuSetIds;
                            rec.CpuSetApplyPhase = prev.CpuSetApplyPhase;
                        }
                        if (prev.PriorityDirty) {
                            rec.PriorityDirty = true;
                            rec.OriginalPriorityClass = prev.OriginalPriorityClass;
                        }
                        if (prev.EcoDirty) {
                            rec.EcoDirty = true;
                            rec.OriginalPowerMask = prev.OriginalPowerMask;
                            rec.OriginalPowerState = prev.OriginalPowerState;
                        }
                    } else {
                        if (prev.PriorityDirty && rec.PriorityDirty) rec.OriginalPriorityClass = prev.OriginalPriorityClass;
                        if (prev.EcoDirty && rec.EcoDirty) { rec.OriginalPowerMask = prev.OriginalPowerMask; rec.OriginalPowerState = prev.OriginalPowerState; }
                    }
                    list.Remove(prev);
                }
                if (rec.CpuSetDirty || rec.PriorityDirty || rec.EcoDirty) list.Add(rec);
                if (list.Count == 0) {
                    if (File.Exists(file)) File.Delete(file);
                } else {
                    BackupStore.SameVolumeAtomicReplace(file, new UTF8Encoding(false).GetBytes(js.Serialize(list)));
                }
                return true;
            });
        }

        static bool TryRemoveFromLedger(int pid, long creationTicks) {
            try {
                return WithLedgerMutex(() => {
                    string file = AppPaths.RecoveryLedgerFile;
                    if (!File.Exists(file)) return true;
                    var js = new JavaScriptSerializer();
                    var list = js.Deserialize<List<RecoveryRecord>>(File.ReadAllText(file, Encoding.UTF8));
                    if (list == null) return false;
                    list.RemoveAll(r => r.Pid == pid && r.CreationTimeTicks == creationTicks);
                    if (list.Count == 0) File.Delete(file);
                    else BackupStore.SameVolumeAtomicReplace(file, new UTF8Encoding(false).GetBytes(js.Serialize(list)));
                    return true;
                });
            } catch { return false; }
        }

        /// <summary>
        /// 高-08: Checks whether current CPU Sets match MateLite's confirmed applied set OR in-flight pending set
        /// (so a crash between WAL write and Win32 syscall never mistakenly discards restore responsibility!).
        /// </summary>
        static bool MatchesManagedCpuSet(uint[] curSets, uint[] confirmedApplied, uint[] pendingApplied, string applyPhase) {
            bool hasConfirmed = confirmedApplied != null && confirmedApplied.Length > 0;
            bool hasPending = string.Equals(applyPhase, "applying", StringComparison.OrdinalIgnoreCase) && pendingApplied != null && pendingApplied.Length > 0;
            if (!hasConfirmed && !hasPending) return true;
            if (hasConfirmed && CpuSetsEqual(curSets, confirmedApplied)) return true;
            if (hasPending && CpuSetsEqual(curSets, pendingApplied)) return true;
            return false;
        }

        /// <summary>
        /// Mutex-protected orphan recovery + Win32 error-discriminated named Job recovery (fixes H-R03, H-R04, M-R01, M-R02, 高-08).
        /// </summary>
        public static RecoveryReport RecoverOrphanedEntries() {
            var report = new RecoveryReport();
            int mySession = Process.GetCurrentProcess().SessionId;

            // H-R04: Distinguish ERROR_FILE_NOT_FOUND(2) vs ERROR_ACCESS_DENIED(5)/other errors!
            try {
                using (var existingJob = new NativeHandle(OpenJobObject(JOB_OBJECT_SET_ATTRIBUTES | JOB_OBJECT_QUERY, false, SessionJobName(mySession)))) {
                    if (existingJob.IsInvalid) {
                        int err = Marshal.GetLastWin32Error();
                        if (err != 2) report.JobDisableFailed = true; // Only ERROR_FILE_NOT_FOUND(2) proves no lingering Job exists!
                    } else {
                        bool wrote; int je;
                        if (!ConfigureJobRate(existingJob, false, 0, out wrote, out je)) {
                            report.JobDisableFailed = true;
                        }
                    }
                }
            } catch { report.JobDisableFailed = true; }

            try {
                WithLedgerMutex(() => {
                    string file = AppPaths.RecoveryLedgerFile;
                    if (!File.Exists(file)) return true;

                    List<RecoveryRecord> records;
                    try {
                        records = new JavaScriptSerializer().Deserialize<List<RecoveryRecord>>(File.ReadAllText(file, Encoding.UTF8));
                        if (records == null) throw new InvalidDataException("null ledger");
                    } catch {
                        report.LedgerCorrupted = true;
                        report.UnresolvedProcesses = 1;
                        return false;
                    }

                    var remaining = new List<RecoveryRecord>();
                    foreach (var rec in records) {
                        if (rec.SessionId != mySession) { remaining.Add(rec); continue; }
                        using (var h = new NativeHandle(OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, false, rec.Pid))) {
                            if (h.IsInvalid) {
                                if (Marshal.GetLastWin32Error() == 87) continue;
                                remaining.Add(rec);
                                continue;
                            }
                            if (HasProcessExited(h)) continue;
                            long birth;
                            if (!TryReadCreationTime(h, out birth)) { remaining.Add(rec); continue; }
                            if (birth != rec.CreationTimeTicks) continue;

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
                                    uint[] curSets;
                                    uint[] orig = rec.OriginalCpuSetIds ?? new uint[0];
                                    if (!TryGetProcessCpuSets(h, out curSets)) {
                                        ok = false;
                                    } else if (CpuSetsEqual(curSets, orig)) {
                                        rec.CpuSetDirty = false;
                                    } else if (!MatchesManagedCpuSet(curSets, rec.AppliedCpuSetIds, rec.PendingAppliedCpuSetIds, rec.CpuSetApplyPhase)) {
                                        // M-R01 & 高-08: Matches NEITHER confirmed nor in-flight pending set -> genuine external modification
                                        rec.CpuSetDirty = false;
                                    } else {
                                        bool setOk = orig.Length == 0
                                            ? SetProcessDefaultCpuSets(h, null, 0)
                                            : SetProcessDefaultCpuSets(h, orig, (uint)orig.Length);
                                        uint[] after;
                                        if (setOk && TryGetProcessCpuSets(h, out after) && CpuSetsEqual(orig, after)) rec.CpuSetDirty = false;
                                        else ok = false;
                                    }
                                }
                            }
                            if (rec.PriorityDirty) {
                                uint cur = GetPriorityClass(h);
                                if (cur == 0) ok = false;
                                else if (cur == BELOW_NORMAL_PRIORITY_CLASS) {
                                    if (SetPriorityClass(h, rec.OriginalPriorityClass) && GetPriorityClass(h) == rec.OriginalPriorityClass) rec.PriorityDirty = false;
                                    else ok = false;
                                } else { rec.PriorityDirty = false; }
                            }
                            if (rec.EcoDirty) {
                                var cur = new PowerThrottling { Version = 1 };
                                if (!GetProcessInformation(h, 4, ref cur, 12)) ok = false;
                                else if (cur.ControlMask == 1 && cur.StateMask == 1) {
                                    var saved = new PowerThrottling { Version = 1, ControlMask = rec.OriginalPowerMask, StateMask = rec.OriginalPowerState };
                                    var after = new PowerThrottling { Version = 1 };
                                    if (SetProcessInformation(h, 4, ref saved, 12) && GetProcessInformation(h, 4, ref after, 12) &&
                                        after.ControlMask == saved.ControlMask && after.StateMask == saved.StateMask) rec.EcoDirty = false;
                                    else ok = false;
                                } else { rec.EcoDirty = false; }
                            }
                            if (!ok || rec.CpuSetDirty || rec.PriorityDirty || rec.EcoDirty) remaining.Add(rec);
                        }
                    }

                    report.UnresolvedProcesses = remaining.Count(r => r.SessionId == mySession);
                    // M-R02: Never swallow ledger delete/update failures!
                    try {
                        if (remaining.Count == 0) File.Delete(file);
                        else BackupStore.SameVolumeAtomicReplace(file, new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(remaining)));
                    } catch { report.LedgerWriteFailed = true; }
                    return true;
                });
            } catch { report.LedgerWriteFailed = true; }

            return report;
        }

        static bool RestoreTrackedVerified(TrackedProcess tp, bool restoreCpuSets, bool restorePriority, bool restoreEco) {
            if (tp.Handle == null || tp.Handle.IsInvalid) return false;
            if (HasProcessExited(tp.Handle)) {
                tp.CpuSetDirty = tp.CpuSetVerified = false;
                tp.PriorityDirty = tp.PriorityVerified = false;
                tp.EcoDirty = tp.EcoVerified = false;
                return TryRemoveFromLedger(tp.Pid, tp.CreationTicks);
            }

            bool allOk = true;
            if (restoreCpuSets && tp.CpuSetDirty) {
                if (!tp.OriginalCpuSetsKnown) {
                    allOk = false;
                } else {
                    uint[] curSets;
                    uint[] orig = tp.OriginalCpuSetIds ?? new uint[0];
                    if (!TryGetProcessCpuSets(tp.Handle, out curSets)) {
                        allOk = false;
                    } else if (CpuSetsEqual(curSets, orig)) {
                        tp.CpuSetDirty = tp.CpuSetVerified = false;
                    } else if (!MatchesManagedCpuSet(curSets, tp.AppliedCpuSetIds, tp.PendingAppliedCpuSetIds, tp.CpuSetApplyPhase)) {
                        // M-R01 & 高-08: Genuine external modification -> preserve external setting
                        tp.CpuSetDirty = tp.CpuSetVerified = false;
                        tp.ExternalCpuSetConflict = true;
                    } else {
                        bool setOk = orig.Length == 0
                            ? SetProcessDefaultCpuSets(tp.Handle, null, 0)
                            : SetProcessDefaultCpuSets(tp.Handle, orig, (uint)orig.Length);
                        uint[] verify;
                        if (setOk && TryGetProcessCpuSets(tp.Handle, out verify) && CpuSetsEqual(orig, verify)) {
                            tp.CpuSetDirty = tp.CpuSetVerified = false;
                        } else { allOk = false; }
                    }
                }
            }
            if (restorePriority && tp.PriorityDirty) {
                uint cur = GetPriorityClass(tp.Handle);
                if (cur == 0) allOk = false;
                else if (cur == BELOW_NORMAL_PRIORITY_CLASS) {
                    if (SetPriorityClass(tp.Handle, tp.OriginalPriorityClass) && GetPriorityClass(tp.Handle) == tp.OriginalPriorityClass) {
                        tp.PriorityDirty = tp.PriorityVerified = false;
                    } else { allOk = false; }
                } else { tp.PriorityDirty = tp.PriorityVerified = false; }
            }
            if (restoreEco && tp.EcoDirty) {
                var cur = new PowerThrottling { Version = 1 };
                if (!GetProcessInformation(tp.Handle, 4, ref cur, 12)) allOk = false;
                else if (cur.ControlMask == 1 && cur.StateMask == 1) {
                    var restore = tp.SavedPower;
                    var verify = new PowerThrottling { Version = 1 };
                    if (SetProcessInformation(tp.Handle, 4, ref restore, 12) &&
                        GetProcessInformation(tp.Handle, 4, ref verify, 12) &&
                        verify.ControlMask == restore.ControlMask && verify.StateMask == restore.StateMask) {
                        tp.EcoDirty = tp.EcoVerified = false;
                    } else { allOk = false; }
                } else { tp.EcoDirty = tp.EcoVerified = false; }
            }

            try {
                if (tp.HasAnyDirty) UpsertLedgerStrict(tp.ToLedger(), true);
                else if (!TryRemoveFromLedger(tp.Pid, tp.CreationTicks)) allOk = false;
            } catch { allOk = false; }
            return allOk;
        }

        static bool IsParentStillAlive(int parentPid, long expectedParentBirth) {
            if (expectedParentBirth == 0) return false; // M-R05: require verified parent identity
            using (var h = new NativeHandle(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, false, parentPid))) {
                if (h.IsInvalid || HasProcessExited(h)) return false;
                long b;
                return TryReadCreationTime(h, out b) && b == expectedParentBirth;
            }
        }

        static string WorkerLifeMutexName(int sessionId) {
            return string.Format(@"Local\MateLiteWorkerLife_{0}_{1}", sessionId, ScopeHash());
        }

        /// <summary>
        /// Worker connects as CLIENT to UI-hosted NamedPipeServerStream (eliminates High->Medium UAC Access Denied!).
        /// Verifies parent identity & acquires Worker Lifecycle Mutex BEFORE running orphan recovery (fixes A-H03).
        /// </summary>
        public static int RunWorker(int parentPid, long parentBirth, string pipeName) {
            int mySession = Process.GetCurrentProcess().SessionId;
            if (!IsParentStillAlive(parentPid, parentBirth)) return 2;

            using (var lifeMutex = new Mutex(false, WorkerLifeMutexName(mySession))) {
                bool lifeOwned = false;
                try {
                    try { lifeOwned = lifeMutex.WaitOne(0); }
                    catch (AbandonedMutexException) { lifeOwned = true; }
                    if (!lifeOwned) return 3; // Another legitimate Worker is already active — DO NOT disturb its Job or WAL!
                    return RunWorkerLocked(parentPid, parentBirth, pipeName, mySession);
                } finally {
                    if (lifeOwned) { try { lifeMutex.ReleaseMutex(); } catch { } }
                }
            }
        }

        static int RunWorkerLocked(int parentPid, long parentBirth, string pipeName, int mySession) {
            var startupRecovery = RecoverOrphanedEntries();
            var topo = CpuTopology.Detect();
            string mateRoot = AppPaths.FindMateInstallRoot();
            string vtsExe = AppPaths.FindVtsExe();
            string vtsDir = string.IsNullOrEmpty(vtsExe) ? "" : Path.GetDirectoryName(vtsExe);
            int preservedExternalTotal = 0;

            var policy = new IsolationPolicy();
            var status = new IsolationStatus {
                State = startupRecovery.IsClean ? "等待配置" : "存在上次未还原残留",
                IsolatedCoresLabel = topo.IsolatedRangeLabel,
                FullyRestored = startupRecovery.IsClean,
                UnrestoredProcesses = startupRecovery.UnresolvedProcesses
            };
            object sync = new object();
            bool running = true;
            var js = new JavaScriptSerializer();

            // Inverted Pipe: Worker connects to UI-hosted server pipe cleanly even when Admin!
            var pipeThread = new Thread(delegate() {
                try {
                    using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut)) {
                        client.Connect(8000);
                        using (var reader = new StreamReader(client, Encoding.UTF8, false, 4096, true))
                        using (var writer = new StreamWriter(client, Encoding.UTF8, 4096, true)) {
                            while (running && client.IsConnected) {
                                string line = reader.ReadLine();
                                if (line == null) { running = false; break; }
                                var incoming = js.Deserialize<IsolationPolicy>(line);
                                if (incoming != null) {
                                    // The Worker independently checks its own hardware even if
                                    // an older UI supplies the previous all-on policy.
                                    incoming.RestrictToSupportedTargets(topo);
                                    lock (sync) {
                                        policy = incoming;
                                        if (policy.StopRequested) running = false;
                                    }
                                }
                                string reply;
                                lock (sync) { reply = js.Serialize(status); }
                                writer.WriteLine(reply);
                                writer.Flush();
                            }
                        }
                    }
                } catch { running = false; }
            });
            pipeThread.IsBackground = true;
            pipeThread.Start();

            // Named Job Object: query ACTUAL initial state instead of assuming Disabled (fixes H-R04)
            var rendererJob = new NativeHandle(CreateJobObject(IntPtr.Zero, SessionJobName(mySession)));
            JobRateState jobState = rendererJob.IsInvalid ? JobRateState.Unknown : QueryJobRateState(rendererJob);
            int activeJobCap = 0;
            var jobAssignedKeys = new HashSet<string>();
            var tracked = new Dictionary<int, TrackedProcess>();
            var fgWatch = new Stopwatch();
            long nextScanMs = 0;

            Action deactivateAll = delegate() {
                if (jobState != JobRateState.Disabled && !rendererJob.IsInvalid) {
                    bool wrote; int je;
                    bool jobOffOk = ConfigureJobRate(rendererJob, false, 0, out wrote, out je);
                    jobState = jobOffOk ? JobRateState.Disabled : JobRateState.Unknown;
                    if (jobOffOk) activeJobCap = 0;
                }
                foreach (var kv in tracked.ToArray()) {
                    var tp = kv.Value;
                    bool hadExtBefore = tp.ExternalCpuSetConflict;
                    bool ok = false;
                    try { ok = RestoreTrackedVerified(tp, true, true, true); } catch { ok = false; }
                    if (tp.ExternalCpuSetConflict && !hadExtBefore) preservedExternalTotal++;
                    if (ok && !tp.HasAnyDirty) {
                        try { tp.Dispose(); } catch { }
                        tracked.Remove(kv.Key);
                        jobAssignedKeys.Remove(tp.Pid + "-" + tp.CreationTicks);
                    }
                }
                lock (sync) { status.PreservedExternalCount = preservedExternalTotal; }
            };

            try {
                while (running) {
                    if (!IsParentStillAlive(parentPid, parentBirth)) break;

                    IsolationPolicy pol;
                    lock (sync) { pol = policy; }
                    if (pol.StopRequested) break;

                    bool shouldActivate = pol.HasTargets && (pol.AlwaysActive
                        ? !IsMateForeground(mySession)
                        : IsForegroundProcess(pol.GameProcess, mySession));

                    if (shouldActivate) { if (!fgWatch.IsRunning) fgWatch.Restart(); }
                    else { fgWatch.Reset(); nextScanMs = 0; }

                    bool ready = shouldActivate && fgWatch.Elapsed.TotalSeconds >= Math.Max(0, pol.DelaySeconds);
                    if (!ready) {
                        if (tracked.Count > 0 || jobState != JobRateState.Disabled) deactivateAll();
                        bool ledgerCorrupt;
                        int realUnresolved = CountUnresolvedInLedger(mySession, out ledgerCorrupt);
                        lock (sync) {
                            status.Active = false;
                            status.WaitingGame = !shouldActivate;
                            status.IsolatedProcesses = tracked.Values.Count(x => x.CpuSetVerified);
                            status.CappedRenderers = jobState == JobRateState.Enabled ? jobAssignedKeys.Count : 0;
                            status.EcoProcesses = tracked.Values.Count(x => x.EcoVerified || x.PriorityVerified);
                            status.JobRateCapActive = jobState == JobRateState.Enabled;
                            status.FullyRestored = realUnresolved == 0 && !ledgerCorrupt && jobState == JobRateState.Disabled;
                            status.UnrestoredProcesses = realUnresolved;
                            status.Errors = realUnresolved + (jobState != JobRateState.Disabled ? 1 : 0);
                            status.State = !status.FullyRestored
                                ? "还原未完全确认（" + status.UnrestoredProcesses + " 项）"
                                : !pol.HasTargets ? "Windows 默认调度"
                                : (shouldActivate ? "延迟缓冲中…" : (pol.AlwaysActive ? "伴侣在前台 · 已暂停" : "等待游戏进入前台"));
                            status.Detail = topo.StrategySummary;
                        }
                        Thread.Sleep(450);
                        continue;
                    }

                    int errors = 0;
                    int lastErr = 0;
                    bool wantJobCap = pol.IsolateMateUi && pol.CapElectronCpu;
                    int wantedCap = Math.Max(5, Math.Min(50, pol.ElectronCpuCapPercent));

                    if (wantJobCap && !rendererJob.IsInvalid) {
                        if (jobState != JobRateState.Enabled || activeJobCap != wantedCap) {
                            bool wrote; int je;
                            if (ConfigureJobRate(rendererJob, true, wantedCap, out wrote, out je)) {
                                jobState = JobRateState.Enabled; activeJobCap = wantedCap;
                            } else {
                                if (wrote) jobState = JobRateState.Unknown;
                                errors++; lastErr = je;
                            }
                        }
                    } else if (!wantJobCap && jobState != JobRateState.Disabled && !rendererJob.IsInvalid) {
                        bool wrote; int je;
                        if (ConfigureJobRate(rendererJob, false, 0, out wrote, out je)) {
                            jobState = JobRateState.Disabled; activeJobCap = 0;
                        } else {
                            jobState = JobRateState.Unknown;
                            errors++; lastErr = je;
                        }
                    }

                    // 中-03: Periodically re-verify live Job state & tracked CPU Sets every scan cycle
                    bool doReverify = fgWatch.ElapsedMilliseconds >= nextScanMs;
                    if (doReverify && !rendererJob.IsInvalid && jobState == JobRateState.Enabled) {
                        jobState = QueryJobRateState(rendererJob);
                    }

                    // Reconcile existing tracked processes + retry unverified CPU Sets (M-R06 & 中-03)
                    foreach (var kv in tracked.ToArray()) {
                        var tp = kv.Value;
                        if (tp.Handle == null || tp.Handle.IsInvalid || HasProcessExited(tp.Handle)) {
                            jobAssignedKeys.Remove(tp.Pid + "-" + tp.CreationTicks);
                            TryRemoveFromLedger(tp.Pid, tp.CreationTicks);
                            tp.Dispose();
                            tracked.Remove(kv.Key);
                            continue;
                        }
                        if (doReverify && tp.CpuSetVerified && !tp.ExternalCpuSetConflict) {
                            uint[] liveSets;
                            if (TryGetProcessCpuSets(tp.Handle, out liveSets) && !CpuSetsEqual(liveSets, tp.AppliedCpuSetIds)) {
                                // 高-07 & A-H10: External tool modified CPU Sets -> enter conflict state, preserve external choice & count it!
                                tp.ExternalCpuSetConflict = true;
                                preservedExternalTotal++;
                                tp.CpuSetVerified = false;
                                tp.CpuSetDirty = false;
                                tp.CpuSetApplyPhase = "idle";
                                tp.PendingAppliedCpuSetIds = new uint[0];
                                try {
                                    if (tp.HasAnyDirty) UpsertLedgerStrict(tp.ToLedger(), true);
                                    else TryRemoveFromLedger(tp.Pid, tp.CreationTicks);
                                } catch { }
                            }
                        }
                        bool roleWanted = tp.Role == "live2d" ? pol.IsolateLive2D : pol.IsolateMateUi;
                        if (!roleWanted) {
                            if (RestoreTrackedVerified(tp, true, true, true) && !tp.HasAnyDirty) {
                                jobAssignedKeys.Remove(tp.Pid + "-" + tp.CreationTicks);
                                tp.Dispose();
                                tracked.Remove(kv.Key);
                            } else { errors++; }
                            continue;
                        }
                        if (!tp.CpuSetVerified && !tp.ExternalCpuSetConflict && tp.OriginalCpuSetsKnown && topo.IsolatedCpuSetIds.Length > 0) {
                            ApplyCpuSetsVerified(tp, topo.IsolatedCpuSetIds, ref errors, ref lastErr);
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

                                    bool candidateMate = pol.IsolateMateUi &&
                                        string.Equals(name, "直播伴侣", StringComparison.OrdinalIgnoreCase);
                                    bool candidateLive2d = pol.IsolateLive2D && (
                                        string.Equals(name, "VTube Studio", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "ExpressionApp", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(name, "facetracker", StringComparison.OrdinalIgnoreCase));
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

                                        // M-R05: Re-verify image filename directly from the open handle!
                                        string handleProcName = Path.GetFileNameWithoutExtension(imgPath);
                                        if (!string.Equals(handleProcName, name, StringComparison.OrdinalIgnoreCase)) continue;

                                        string role = null;
                                        bool isRenderer = false;
                                        if (candidateMate) {
                                            if (string.IsNullOrEmpty(mateRoot) || !AppPaths.IsPathInsideDir(imgPath, mateRoot)) continue;
                                            if (!IsMateRenderer(h)) continue;
                                            role = "mate-renderer";
                                            isRenderer = true;
                                        } else if (candidateLive2d) {
                                            bool validVts = string.Equals(handleProcName, "VTube Studio", StringComparison.OrdinalIgnoreCase) &&
                                                !string.IsNullOrEmpty(vtsDir) && AppPaths.IsPathInsideDir(imgPath, vtsDir);
                                            bool validFace = (string.Equals(handleProcName, "ExpressionApp", StringComparison.OrdinalIgnoreCase) ||
                                                string.Equals(handleProcName, "facetracker", StringComparison.OrdinalIgnoreCase)) &&
                                                ((!string.IsNullOrEmpty(vtsDir) && AppPaths.IsPathInsideDir(imgPath, vtsDir)) ||
                                                 AppPaths.IsPathInsideDir(imgPath, @"C:\Program Files\NVIDIA Corporation"));
                                            if (validVts || validFace) role = "live2d";
                                        }
                                        if (role == null) continue;

                                        tp = new TrackedProcess {
                                            Pid = p.Id, SessionId = mySession, CreationTicks = birth,
                                            ProcessName = handleProcName, ImagePath = Path.GetFullPath(imgPath),
                                            Role = role, IsElectronRenderer = isRenderer, Handle = h
                                        };
                                        ownershipTaken = true;

                                        // A-H02: Tri-state WAL lookup — if ledger read failed, SKIP modifying this PID to avoid overwriting originals!
                                        RecoveryRecord existingRec;
                                        var lookup = LookupLedgerRecord(p.Id, birth, out existingRec);
                                        if (lookup == LedgerLookupStatus.Error) {
                                            errors++;
                                            continue;
                                        }
                                        if (lookup == LedgerLookupStatus.Found && existingRec != null) {
                                            tp.OriginalCpuSetsKnown = existingRec.OriginalCpuSetsKnown;
                                            tp.OriginalCpuSetIds = existingRec.OriginalCpuSetIds ?? new uint[0];
                                            tp.AppliedCpuSetIds = existingRec.AppliedCpuSetIds ?? new uint[0];
                                            tp.PendingAppliedCpuSetIds = existingRec.PendingAppliedCpuSetIds ?? new uint[0];
                                            tp.CpuSetApplyPhase = existingRec.CpuSetApplyPhase ?? "idle";
                                            tp.CpuSetDirty = existingRec.CpuSetDirty;
                                            tp.PriorityDirty = existingRec.PriorityDirty;
                                            tp.OriginalPriorityClass = existingRec.OriginalPriorityClass;
                                            tp.EcoDirty = existingRec.EcoDirty;
                                            tp.SavedPower = new PowerThrottling { Version = 1, ControlMask = existingRec.OriginalPowerMask, StateMask = existingRec.OriginalPowerState };
                                        } else {
                                            uint[] origSets;
                                            tp.OriginalCpuSetsKnown = TryGetProcessCpuSets(tp.Handle, out origSets);
                                            tp.OriginalCpuSetIds = origSets;
                                            uint origPrio = GetPriorityClass(tp.Handle);
                                            tp.OriginalPriorityClass = origPrio != 0 ? origPrio : NORMAL_PRIORITY_CLASS;
                                            var origPower = new PowerThrottling { Version = 1 };
                                            if (GetProcessInformation(tp.Handle, 4, ref origPower, 12)) tp.SavedPower = origPower;
                                        }

                                        if (tp.OriginalCpuSetsKnown && topo.IsolatedCpuSetIds.Length > 0) {
                                            ApplyCpuSetsVerified(tp, topo.IsolatedCpuSetIds, ref errors, ref lastErr);
                                        } else if (!tp.OriginalCpuSetsKnown) {
                                            errors++; lastErr = Marshal.GetLastWin32Error();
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
                                        }
                                    } finally {
                                        if (!ownershipTaken) h.Dispose();
                                        if (tp != null) {
                                            // M-R03: Nested try/finally guarantees handle disposal even if restore throws
                                            try {
                                                bool rbOk = RestoreTrackedVerified(tp, true, true, true);
                                                if (!rbOk && tp.HasAnyDirty) { try { UpsertLedgerStrict(tp.ToLedger()); } catch { } }
                                            } finally { tp.Dispose(); }
                                        }
                                    }
                                } catch { }
                            }
                        } finally { foreach (var p in procs) p.Dispose(); }
                    }

                    bool curCorrupt;
                    int curUnresolved = CountUnresolvedInLedger(mySession, out curCorrupt);
                    int extConflicts = tracked.Values.Count(x => x.ExternalCpuSetConflict);
                    lock (sync) {
                        status.Active = true;
                        status.WaitingGame = false;
                        status.IsolatedProcesses = tracked.Values.Count(x => x.CpuSetVerified);
                        status.CappedRenderers = jobState == JobRateState.Enabled ? tracked.Values.Count(x => x.JobAssigned) : 0;
                        status.EcoProcesses = tracked.Values.Count(x => x.EcoVerified || x.PriorityVerified);
                        status.JobRateCapActive = jobState == JobRateState.Enabled;
                        status.Errors = errors;
                        status.LastErrorCode = lastErr;
                        status.ExternalConflicts = extConflicts;
                        status.PreservedExternalCount = preservedExternalTotal;
                        status.UnrestoredProcesses = curUnresolved;
                        status.FullyRestored = curUnresolved == 0 && !curCorrupt;
                        status.State = errors > 0 && status.IsolatedProcesses == 0 ? "权限不足或应用失败"
                            : (status.IsolatedProcesses == 0 ? "等待目标进程" : "核心隔离生效中");
                        status.Detail = string.Format("已隔离 {0} 个进程至 {1} · 网页限速 {2} 个（{3}）{4}",
                            status.IsolatedProcesses, topo.IsolatedRangeLabel, status.CappedRenderers,
                            jobState == JobRateState.Enabled ? activeJobCap + "%" : "未限速",
                            extConflicts > 0 ? " · 保留外部修改 " + extConflicts + " 项" : " · 保护 MediaSDK 推流");
                    }
                    Thread.Sleep(550);
                }
            } finally {
                // 中-08: Outer finally guarantees native handle & Job disposal even if ledger mutex times out!
                try {
                    running = false;
                    for (int attempt = 0; attempt < 4; attempt++) {
                        try { deactivateAll(); } catch { }
                        try {
                            bool c;
                            if (CountUnresolvedInLedger(mySession, out c) == 0 && !c && jobState == JobRateState.Disabled) break;
                        } catch { }
                        Thread.Sleep(200);
                    }
                } finally {
                    foreach (var tp in tracked.Values) { try { tp.Dispose(); } catch { } }
                    tracked.Clear();
                    if (!rendererJob.IsInvalid) { try { rendererJob.Dispose(); } catch { } }
                }
            }

            // H-R05: Final exit code MUST consult actual unresolved WAL ledger count + Job state!
            bool finalCorrupt = false;
            int finalLedgerLeft = 1;
            try { finalLedgerLeft = CountUnresolvedInLedger(mySession, out finalCorrupt); }
            catch { finalCorrupt = true; }
            return (finalLedgerLeft == 0 && !finalCorrupt && jobState == JobRateState.Disabled) ? 0 : 2;
        }

        static void ApplyCpuSetsVerified(TrackedProcess tp, uint[] targetSets, ref int errors, ref int lastErr) {
            // 高-08: Persist PendingAppliedCpuSetIds + "applying" phase WITHOUT overwriting Confirmed AppliedCpuSetIds!
            bool hadPriorDirty = tp.CpuSetDirty;
            uint[] priorConfirmed = tp.AppliedCpuSetIds ?? new uint[0];
            string priorPhase = tp.CpuSetApplyPhase ?? "idle";

            tp.CpuSetDirty = true;
            tp.PendingAppliedCpuSetIds = targetSets;
            tp.CpuSetApplyPhase = "applying";
            try { UpsertLedgerStrict(tp.ToLedger()); }
            catch {
                tp.CpuSetDirty = hadPriorDirty;
                tp.PendingAppliedCpuSetIds = new uint[0];
                tp.CpuSetApplyPhase = priorPhase;
                errors++; return;
            }

            if (SetProcessDefaultCpuSets(tp.Handle, targetSets, (uint)targetSets.Length)) {
                uint[] verify;
                if (TryGetProcessCpuSets(tp.Handle, out verify) && CpuSetsEqual(targetSets, verify)) {
                    tp.AppliedCpuSetIds = targetSets;
                    tp.PendingAppliedCpuSetIds = new uint[0];
                    tp.CpuSetApplyPhase = "applied";
                    tp.CpuSetVerified = true;
                    try { UpsertLedgerStrict(tp.ToLedger()); } catch { }
                } else {
                    // A-H01: SetProcessDefaultCpuSets SUCCEEDED but read-back failed -> KEEP "applying" + PendingAppliedCpuSetIds!
                    // NEVER clear pending set until verified restored or confirmed external!
                    errors++;
                    try { UpsertLedgerStrict(tp.ToLedger()); } catch { }
                }
            } else {
                tp.CpuSetDirty = hadPriorDirty;
                tp.AppliedCpuSetIds = hadPriorDirty ? priorConfirmed : new uint[0];
                tp.PendingAppliedCpuSetIds = new uint[0];
                tp.CpuSetApplyPhase = hadPriorDirty ? "applied" : "idle";
                try { if (tp.HasAnyDirty) UpsertLedgerStrict(tp.ToLedger(), true); else TryRemoveFromLedger(tp.Pid, tp.CreationTicks); } catch { }
                errors++;
                lastErr = Marshal.GetLastWin32Error();
            }
        }

        static void ApplyPriorityVerified(TrackedProcess tp, ref int errors, ref int lastErr) {
            uint curPrio = GetPriorityClass(tp.Handle);
            if (curPrio != NORMAL_PRIORITY_CLASS) return;
            tp.OriginalPriorityClass = curPrio;
            tp.PriorityDirty = true;
            try { UpsertLedgerStrict(tp.ToLedger()); } catch { tp.PriorityDirty = false; errors++; return; }

            if (SetPriorityClass(tp.Handle, BELOW_NORMAL_PRIORITY_CLASS)) {
                if (GetPriorityClass(tp.Handle) == BELOW_NORMAL_PRIORITY_CLASS) tp.PriorityVerified = true;
                else { errors++; RestoreTrackedVerified(tp, false, true, false); }
            } else {
                tp.PriorityDirty = false;
                try { if (tp.HasAnyDirty) UpsertLedgerStrict(tp.ToLedger()); else TryRemoveFromLedger(tp.Pid, tp.CreationTicks); } catch { }
                errors++; lastErr = Marshal.GetLastWin32Error();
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
                var check = new PowerThrottling { Version = 1 };
                if (GetProcessInformation(tp.Handle, 4, ref check, 12) && check.ControlMask == 1 && check.StateMask == 1) tp.EcoVerified = true;
                else { errors++; RestoreTrackedVerified(tp, false, false, true); }
            } else {
                tp.EcoDirty = false;
                try { if (tp.HasAnyDirty) UpsertLedgerStrict(tp.ToLedger()); else TryRemoveFromLedger(tp.Pid, tp.CreationTicks); } catch { }
                errors++; lastErr = Marshal.GetLastWin32Error();
            }
        }

        public static string RunSelfTest() {
            var topo = CpuTopology.Detect();
            if (topo.IsolatedCpuSetIds.Length == 0) throw new Exception("No isolated CPU Set IDs available");
            int mySession = Process.GetCurrentProcess().SessionId;

            using (var proc = Process.Start(new ProcessStartInfo(AppPaths.SelfExe, "--sleep-child") { UseShellExecute = false, CreateNoWindow = true })) {
                try {
                    Thread.Sleep(250);
                    using (var h = new NativeHandle(OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_QUOTA | PROCESS_TERMINATE | SYNCHRONIZE, false, proc.Id))) {
                        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());

                        uint[] customOrig = new[] { topo.IsolatedCpuSetIds[0] };
                        if (!SetProcessDefaultCpuSets(h, customOrig, (uint)customOrig.Length)) throw new Exception("Seed custom CPU set failed");

                        // H-R02 test: WAL upsert preserves first-seen OriginalCpuSetIds even if re-upserted with isolated sets!
                        long birth;
                        if (!TryReadCreationTime(h, out birth)) throw new Exception("Read birth failed");
                        string img = QueryImagePath(h);
                        UpsertLedgerStrict(new RecoveryRecord {
                            Pid = proc.Id, SessionId = mySession, CreationTimeTicks = birth,
                            ProcessName = proc.ProcessName, ImagePath = img,
                            CpuSetDirty = true, OriginalCpuSetsKnown = true,
                            OriginalCpuSetIds = customOrig, AppliedCpuSetIds = topo.IsolatedCpuSetIds
                        });
                        // Attempt to re-upsert with isolated sets as "original" -> MUST preserve customOrig!
                        UpsertLedgerStrict(new RecoveryRecord {
                            Pid = proc.Id, SessionId = mySession, CreationTimeTicks = birth,
                            ProcessName = proc.ProcessName, ImagePath = img,
                            CpuSetDirty = true, OriginalCpuSetsKnown = true,
                            OriginalCpuSetIds = topo.IsolatedCpuSetIds, AppliedCpuSetIds = topo.IsolatedCpuSetIds
                        });
                        var preserved = TryFindExistingLedgerRecord(proc.Id, birth);
                        if (preserved == null || !CpuSetsEqual(preserved.OriginalCpuSetIds, customOrig))
                            throw new Exception("H-R02: WAL failed to preserve first-seen original CPU sets!");

                        // 高-08 test: Crash window between WAL PendingAppliedCpuSetIds write and Win32 syscall MUST still restore customOrig!
                        if (!SetProcessDefaultCpuSets(h, topo.IsolatedCpuSetIds, (uint)topo.IsolatedCpuSetIds.Length)) throw new Exception("Apply isolated sets failed");
                        UpsertLedgerStrict(new RecoveryRecord {
                            Pid = proc.Id, SessionId = mySession, CreationTimeTicks = birth,
                            ProcessName = proc.ProcessName, ImagePath = img,
                            CpuSetDirty = true, OriginalCpuSetsKnown = true,
                            OriginalCpuSetIds = customOrig,
                            AppliedCpuSetIds = topo.IsolatedCpuSetIds,
                            PendingAppliedCpuSetIds = new[] { topo.IsolatedCpuSetIds[topo.IsolatedCpuSetIds.Length - 1] },
                            CpuSetApplyPhase = "applying"
                        });
                        var rep = RecoverOrphanedEntries();
                        if (!rep.IsClean) throw new Exception("WAL recovery failed");
                        uint[] verifyCustom;
                        if (!TryGetProcessCpuSets(h, out verifyCustom) || !CpuSetsEqual(verifyCustom, customOrig))
                            throw new Exception("高-08: WAL failed to restore exact customOrig during applying crash window!");

                        // Restore to empty cleanly
                        SetProcessDefaultCpuSets(h, null, 0);

                        // Corrupted ledger guard
                        File.WriteAllText(AppPaths.RecoveryLedgerFile, "{corrupted_json", Encoding.UTF8);
                        var corruptRep = RecoverOrphanedEntries();
                        if (corruptRep.IsClean || !corruptRep.LedgerCorrupted) throw new Exception("Corrupted ledger must be flagged!");
                        File.Delete(AppPaths.RecoveryLedgerFile);

                        // Named Job 100x toggle + cross-handle disable + initial state query (H-R04)
                        using (var job = new NativeHandle(CreateJobObject(IntPtr.Zero, SessionJobName(mySession)))) {
                            if (job.IsInvalid) throw new Exception("CreateJobObject failed");
                            if (!AssignProcessToJobObject(job, h)) throw new Exception("AssignProcessToJobObject failed");
                            bool wrote; int je;
                            for (int i = 0; i < 100; i++) {
                                if (!ConfigureJobRate(job, true, 15, out wrote, out je)) throw new Exception("Job enable #" + i);
                                if (!ConfigureJobRate(job, false, 0, out wrote, out je)) throw new Exception("Job disable #" + i);
                            }
                            if (!ConfigureJobRate(job, true, 15, out wrote, out je)) throw new Exception("Job enable pre-recover");
                            if (QueryJobRateState(job) != JobRateState.Enabled) throw new Exception("H-R04: QueryJobRateState failed");
                            var jobRec = RecoverOrphanedEntries();
                            if (!jobRec.IsClean || QueryJobRateState(job) != JobRateState.Disabled) throw new Exception("Named Job recovery failed");
                        }
                        return string.Format("Cross-Process WAL + Original Preservation + 100x Named Job OK ({0})", topo.IsolatedRangeLabel);
                    }
                } finally { try { if (!proc.HasExited) proc.Kill(); } catch { } }
            }
        }
    }

    /// <summary>
    /// UI-hosted NamedPipeServerStream client controller (eliminates Admin-Worker UAC Access Denied, fixes M-R04 & H-R03).
    /// All lifecycle operations serialized by SemaphoreSlim.
    /// </summary>
    public sealed class IsolatorClient : IDisposable {
        readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        readonly JavaScriptSerializer js = new JavaScriptSerializer();
        Process worker;
        NamedPipeServerStream serverPipe;
        StreamReader pipeReader;
        StreamWriter pipeWriter;

        public bool IsRunning { get { return worker != null && !worker.HasExited; } }
        public bool IsElevated { get; private set; }
        public IsolationStatus LastStatus { get; private set; }

        public IsolatorClient() { LastStatus = new IsolationStatus(); }

        static PipeSecurity BuildCrossIntegrityPipeSecurity() {
            var ps = new PipeSecurity();
            var curUser = WindowsIdentity.GetCurrent().User;
            if (curUser != null) ps.AddAccessRule(new PipeAccessRule(curUser, PipeAccessRights.FullControl, AccessControlType.Allow));
            ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            return ps;
        }

        public async Task StartAsync(IsolationPolicy initialPolicy, bool runAsAdmin) {
            if (initialPolicy == null || !initialPolicy.HasTargets)
                throw new InvalidOperationException("未选择可用的隔离目标，已保留 Windows 默认调度。");
            await gate.WaitAsync().ConfigureAwait(false);
            try {
                // 高-06: Refuse launching a second Worker if previous Worker is still alive or exit unconfirmed!
                if (!StopInternal() && worker != null) {
                    throw new InvalidOperationException("上一个隔离后台进程尚未确认退出，禁止并发启动第二个隔离进程。");
                }
                string pipeName = "MateLiteIso_" + Guid.NewGuid().ToString("N");
                serverPipe = new NamedPipeServerStream(
                    pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message,
                    PipeOptions.Asynchronous, 4096, 4096, BuildCrossIntegrityPipeSecurity());

                var waitConnTask = Task.Factory.FromAsync(serverPipe.BeginWaitForConnection, serverPipe.EndWaitForConnection, null);

                long birth = CoreIsolator.GetCurrentProcessBirthTicks();
                string args = string.Format("--worker {0} {1} --parent-birth {2} --worker-root \"{3}\"",
                    Process.GetCurrentProcess().Id, pipeName, birth, AppPaths.LocalRoot);
                var psi = new ProcessStartInfo(AppPaths.SelfExe, args) {
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                if (runAsAdmin) psi.Verb = "runas";
                worker = Process.Start(psi);
                IsElevated = runAsAdmin;

                var completed = await Task.WhenAny(waitConnTask, Task.Delay(10000)).ConfigureAwait(false);
                if (completed != waitConnTask) {
                    StopInternal();
                    throw new TimeoutException("隔离后台进程连接超时（请确认 UAC 授权或检查安全软件拦截）。");
                }
                await waitConnTask.ConfigureAwait(false);

                pipeReader = new StreamReader(serverPipe, Encoding.UTF8, false, 4096, true);
                pipeWriter = new StreamWriter(serverPipe, Encoding.UTF8, 4096, true);

                var st = await ExchangeInternalAsync(initialPolicy, 2000).ConfigureAwait(false);
                if (!IsRunning) throw new Exception("隔离后台进程已提前退出。");
                LastStatus = st;
            } catch {
                StopInternal();
                throw;
            } finally { gate.Release(); }
        }

        public async Task<IsolationStatus> SyncAsync(IsolationPolicy policy, int timeoutMs = 1500) {
            if (!await gate.WaitAsync(300).ConfigureAwait(false)) return LastStatus;
            try {
                if (!IsRunning || serverPipe == null || !serverPipe.IsConnected) {
                    LastStatus = new IsolationStatus { State = "隔离进程已退出", Errors = worker != null ? 1 : 0, FullyRestored = worker == null };
                    return LastStatus;
                }
                LastStatus = await ExchangeInternalAsync(policy, timeoutMs).ConfigureAwait(false);
                return LastStatus;
            } catch (Exception ex) {
                LastStatus = new IsolationStatus { State = "通信异常：" + ex.Message, Errors = 1, FullyRestored = false };
                return LastStatus;
            } finally { gate.Release(); }
        }

        async Task<IsolationStatus> ExchangeInternalAsync(IsolationPolicy policy, int timeoutMs) {
            try {
                var writeTask = pipeWriter.WriteLineAsync(js.Serialize(policy));
                if (await Task.WhenAny(writeTask, Task.Delay(timeoutMs)).ConfigureAwait(false) != writeTask) throw new TimeoutException("IPC 写入超时");
                await writeTask.ConfigureAwait(false);

                // 中-08: Protect FlushAsync with timeout too
                var flushTask = pipeWriter.FlushAsync();
                if (await Task.WhenAny(flushTask, Task.Delay(timeoutMs)).ConfigureAwait(false) != flushTask) throw new TimeoutException("IPC 刷新超时");
                await flushTask.ConfigureAwait(false);

                var readTask = pipeReader.ReadLineAsync();
                if (await Task.WhenAny(readTask, Task.Delay(timeoutMs)).ConfigureAwait(false) != readTask) throw new TimeoutException("IPC 读取超时");
                string reply = await readTask.ConfigureAwait(false);
                if (string.IsNullOrEmpty(reply)) throw new IOException("隔离后台断开连接");
                var s = js.Deserialize<IsolationStatus>(reply);
                return s ?? LastStatus;
            } catch (TimeoutException) {
                // 中-08: Discard poisoned pipe after timeout so abandoned async tasks cannot corrupt subsequent exchanges
                DisposePipe();
                throw;
            }
        }

        public async Task<bool> StopAsync() {
            await gate.WaitAsync().ConfigureAwait(false);
            try {
                return await Task.Run(() => StopInternal()).ConfigureAwait(false);
            } finally { gate.Release(); }
        }

        bool StopInternal() {
            bool verifiedClean = true;
            bool workerStillAlive = false;
            int preservedExternal = LastStatus != null ? LastStatus.PreservedExternalCount : 0;
            if (worker != null) {
                try {
                    if (!worker.HasExited && serverPipe != null && serverPipe.IsConnected && pipeWriter != null) {
                        try {
                            var stopReply = ExchangeInternalAsync(new IsolationPolicy { StopRequested = true }, 1500).Result;
                            if (stopReply != null && stopReply.PreservedExternalCount > preservedExternal)
                                preservedExternal = stopReply.PreservedExternalCount;
                        } catch { }
                    }
                    DisposePipe();
                    if (!worker.HasExited) {
                        if (!worker.WaitForExit(5000)) {
                            verifiedClean = false;
                            try { worker.Kill(); worker.WaitForExit(1500); } catch { }
                        }
                    }
                    if (!worker.HasExited) {
                        workerStillAlive = true;
                        verifiedClean = false;
                    } else {
                        try { if (worker.ExitCode != 0) verifiedClean = false; }
                        catch { verifiedClean = false; }
                    }
                } catch {
                    // 高-06: Treat unknown exit state as potentially still alive; DO NOT drop worker reference!
                    workerStillAlive = true;
                    verifiedClean = false;
                } finally {
                    if (!workerStillAlive && worker != null) {
                        worker.Dispose();
                        worker = null;
                    }
                }
            } else {
                DisposePipe();
            }

            // H-R03: Only run orphan recovery when old worker is confirmed exited (no concurrent race!)
            int leftover = 0;
            if (!workerStillAlive) {
                var rec = CoreIsolator.RecoverOrphanedEntries();
                if (!rec.IsClean) verifiedClean = false;
                leftover = rec.UnresolvedProcesses;
            }

            IsElevated = false;
            LastStatus = new IsolationStatus {
                State = verifiedClean ? "未开启" : "部分还原未确认",
                FullyRestored = verifiedClean,
                UnrestoredProcesses = leftover,
                PreservedExternalCount = preservedExternal
            };
            return verifiedClean;
        }

        void DisposePipe() {
            if (pipeWriter != null) { try { pipeWriter.Dispose(); } catch { } pipeWriter = null; }
            if (pipeReader != null) { try { pipeReader.Dispose(); } catch { } pipeReader = null; }
            if (serverPipe != null) { try { serverPipe.Dispose(); } catch { } serverPipe = null; }
        }

        public void Dispose() {
            gate.Wait();
            try { StopInternal(); }
            finally { gate.Release(); gate.Dispose(); }
        }
    }
}
