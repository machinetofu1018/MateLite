using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace MateLite.Core {
    public sealed class AppConfig {
        // 0.6.7 and earlier persisted every default as if it had been selected.
        public const int CurrentDefaultsVersion = 1;
        public int DefaultsVersion = CurrentDefaultsVersion;
        public string GameProcess = "r5apex_dx12";
        public string GameDisplayName = "APEX";
        public bool UseLive2D = true;

        // Clean streaming mode by default: zero telemetry polling / zero chart overhead unless DebugMode is enabled
        public bool DebugMode = false;

        // Core isolation options
        public bool IsolateAlways = false;
        public bool IsolateMateUi = false;
        public bool IsolateLive2D = false;
        public bool CapElectronCpu = false;
        public int ElectronCpuCapPercent = 15;
        public bool LowerBackgroundPriority = false;
        public int DelaySeconds = 3;
        public bool WorkerAsAdmin = false;

        // Companion static optimization options (removed proven-ineffective useEffectComposer in 0.6.3)
        public bool OptimizeNvencPreset = false;
        public bool DisableAiAndGifts = false;
        public bool AlignCapture60 = true;

        // VTS static optimization options (LowerVtsTrackingQuality removed in 0.6.7: Level_6 is NVIDIA RTX Broadcast!)
        public bool DisableVtsGpuPriority = false;
        public bool DownscaleVtsWebcam = false;
        public string TargetWebcamRes = "1280 x 720";
        public bool LimitVtsWindow720p = true;
        public bool CompressVtsMask64 = true;
        public bool DisableUnusedVtsMicRecord = true;
        public bool ManageVtsSpout = false;
        public bool EnableVtsSpout = false;
    }

    public static class AppPaths {
        static string rootOverride;

        public static string ProductionLocalRoot {
            get {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MateLite", "v2");
            }
        }

        public static bool IsIsolatedRoot { get { return !string.IsNullOrEmpty(rootOverride); } }
        public static string LocalRoot { get { return rootOverride ?? ProductionLocalRoot; } }
        public static string ConfigFile { get { return Path.Combine(LocalRoot, "config.json"); } }
        public static string BackupRoot { get { return Path.Combine(LocalRoot, "Backups"); } }
        public static string BenchmarkRoot { get { return Path.Combine(LocalRoot, "Benchmarks"); } }
        public static string RecoveryLedgerFile {
            get { return Path.Combine(LocalRoot, "active-isolation-s" + Process.GetCurrentProcess().SessionId + ".json"); }
        }

        public static readonly string MateAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "webcast_mate");

        public static readonly string ObsAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "obs-studio");

        public static string SelfExe {
            get { return Process.GetCurrentProcess().MainModule.FileName; }
        }

        public static void SetIsolatedRoot(string isolatedRoot) {
            rootOverride = isolatedRoot;
            if (!string.IsNullOrEmpty(isolatedRoot)) EnsureDirs();
        }

        public static void EnsureDirs() {
            Directory.CreateDirectory(LocalRoot);
            Directory.CreateDirectory(BackupRoot);
            Directory.CreateDirectory(BenchmarkRoot);
        }

        public static AppConfig LoadConfig() {
            EnsureDirs();
            try {
                if (File.Exists(ConfigFile)) {
                    var js = new JavaScriptSerializer();
                    var raw = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(ConfigFile, Encoding.UTF8));
                    if (raw == null) return new AppConfig();
                    var cfg = js.ConvertToType<AppConfig>(raw);
                    object version;
                    if (!raw.TryGetValue("DefaultsVersion", out version) || !(version is int) || (int)version < 1) {
                        // These legacy true defaults are now opt-in. Preserve unrelated choices
                        // (including the foreground rule) and write only on the next explicit save.
                        cfg.IsolateMateUi = cfg.IsolateLive2D = false;
                        cfg.CapElectronCpu = cfg.LowerBackgroundPriority = false;
                        cfg.OptimizeNvencPreset = cfg.DisableAiAndGifts = false;
                        cfg.DisableVtsGpuPriority = cfg.DownscaleVtsWebcam = false;
                        cfg.DefaultsVersion = AppConfig.CurrentDefaultsVersion;
                    }
                    return cfg;
                }
            } catch { }
            return new AppConfig();
        }

        public static void SaveConfig(AppConfig cfg) {
            EnsureDirs();
            File.WriteAllText(ConfigFile, new JavaScriptSerializer().Serialize(cfg), new UTF8Encoding(false));
        }

        public static string NormalizeDirPrefix(string dir) {
            if (string.IsNullOrWhiteSpace(dir)) return "";
            string full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full + Path.DirectorySeparatorChar;
        }

        public static bool IsPathInsideDir(string filePath, string rootDir) {
            if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(rootDir)) return false;
            try {
                return Path.GetFullPath(filePath).StartsWith(NormalizeDirPrefix(rootDir), StringComparison.OrdinalIgnoreCase);
            } catch { return false; }
        }

        public static bool HasReparsePointInPath(string path) {
            try {
                string cur = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                while (!string.IsNullOrEmpty(cur)) {
                    if (Directory.Exists(cur) || File.Exists(cur)) {
                        var attr = File.GetAttributes(cur);
                        if ((attr & FileAttributes.ReparsePoint) != 0) return true;
                    }
                    string parent = Path.GetDirectoryName(cur);
                    if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase)) break;
                    cur = parent;
                }
            } catch { return true; }
            return false;
        }

        public static bool PathsOverlap(string a, string b) {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            string pa = NormalizeDirPrefix(a);
            string pb = NormalizeDirPrefix(b);
            return pa.StartsWith(pb, StringComparison.OrdinalIgnoreCase) || pb.StartsWith(pa, StringComparison.OrdinalIgnoreCase);
        }

        public static string FindMateInstallRoot() {
            var candidates = new[] {
                @"C:\Program Files (x86)\webcast_mate",
                @"C:\Program Files\webcast_mate",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "webcast_mate")
            };
            foreach (var dir in candidates) {
                if (Directory.Exists(dir) && (File.Exists(Path.Combine(dir, "launcher_config.json")) || File.Exists(Path.Combine(dir, "直播伴侣 Launcher.exe"))))
                    return dir;
            }
            try {
                foreach (var p in Process.GetProcessesByName("直播伴侣")) {
                    using (p) {
                        try {
                            string exe = p.MainModule.FileName;
                            var parent = Directory.GetParent(Path.GetDirectoryName(exe));
                            if (parent != null && parent.Exists) return parent.FullName;
                        } catch { }
                    }
                }
            } catch { }
            return candidates[0];
        }

        public static string FindMateActiveVersion(out string versionDir) {
            versionDir = "";
            string root = FindMateInstallRoot();
            if (!Directory.Exists(root)) return "";
            try {
                string launcherCfg = Path.Combine(root, "launcher_config.json");
                if (File.Exists(launcherCfg)) {
                    string raw = File.ReadAllText(launcherCfg, Encoding.UTF8);
                    var m = Regex.Match(raw, "\"cur_path\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) {
                        string ver = m.Groups[1].Value.Trim();
                        string dir = Path.Combine(root, ver);
                        if (Directory.Exists(dir) && File.Exists(Path.Combine(dir, "直播伴侣.exe"))) {
                            versionDir = dir;
                            return ver;
                        }
                    }
                }
                var parsed = new List<Tuple<Version, string, string>>();
                foreach (var d in Directory.GetDirectories(root)) {
                    string name = Path.GetFileName(d);
                    if (!File.Exists(Path.Combine(d, "直播伴侣.exe"))) continue;
                    Version v;
                    if (TryParseNumericVersion(name, out v)) parsed.Add(Tuple.Create(v, name, d));
                }
                if (parsed.Count > 0) {
                    var best = parsed.OrderByDescending(x => x.Item1).First();
                    versionDir = best.Item3;
                    return best.Item2;
                }
            } catch { }
            return "";
        }

        public static bool TryParseNumericVersion(string text, out Version version) {
            version = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Split('.');
            if (parts.Length < 2 || parts.Length > 4) return false;
            int[] nums = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) {
                if (!int.TryParse(parts[i], out nums[i]) || nums[i] < 0) return false;
            }
            if (nums.Length == 2) version = new Version(nums[0], nums[1]);
            else if (nums.Length == 3) version = new Version(nums[0], nums[1], nums[2]);
            else version = new Version(nums[0], nums[1], nums[2], nums[3]);
            return true;
        }

        public static string FindMateExe() {
            string verDir;
            FindMateActiveVersion(out verDir);
            if (!string.IsNullOrEmpty(verDir)) {
                string exe = Path.Combine(verDir, "直播伴侣.exe");
                if (File.Exists(exe)) return exe;
            }
            string root = FindMateInstallRoot();
            string launcher = Path.Combine(root, "直播伴侣 Launcher.exe");
            return File.Exists(launcher) ? launcher : "";
        }

        public static string FindMateLauncherExe() {
            string root = FindMateInstallRoot();
            string launcher = Path.Combine(root, "直播伴侣 Launcher.exe");
            return File.Exists(launcher) ? launcher : FindMateExe();
        }

        public static bool IsMateSpoutPluginPresent() {
            string verDir;
            FindMateActiveVersion(out verDir);
            if (string.IsNullOrEmpty(verDir)) return false;
            return File.Exists(Path.Combine(verDir, @"resources\app\app.content\node_modules\@byted\mediasdk-client\lib\Plugins\SpoutPlugin.dll"));
        }

        public static string FindVtsStreamingAssets() {
            var steamRoots = new List<string> {
                @"C:\Program Files (x86)\Steam",
                @"C:\Program Files\Steam",
                @"D:\Steam",
                @"E:\Steam"
            };
            try {
                string vdf = @"C:\Program Files (x86)\Steam\steamapps\libraryfolders.vdf";
                if (File.Exists(vdf)) {
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf, Encoding.UTF8), "\"path\"\\s+\"([^\"]+)\"")) {
                        string lib = m.Groups[1].Value.Replace(@"\\", @"\");
                        if (!steamRoots.Contains(lib, StringComparer.OrdinalIgnoreCase)) steamRoots.Add(lib);
                    }
                }
            } catch { }

            foreach (string s in steamRoots) {
                string p = Path.Combine(s, @"steamapps\common\VTube Studio\VTube Studio_Data\StreamingAssets");
                if (File.Exists(Path.Combine(p, @"Config\vts_config.json"))) return p;
            }

            try {
                foreach (var p in Process.GetProcessesByName("VTube Studio")) {
                    using (p) {
                        try {
                            string dir = Path.GetDirectoryName(p.MainModule.FileName);
                            string sa = Path.Combine(dir, @"VTube Studio_Data\StreamingAssets");
                            if (File.Exists(Path.Combine(sa, @"Config\vts_config.json"))) return sa;
                        } catch { }
                    }
                }
            } catch { }
            return "";
        }

        public static string FindVtsExe() {
            string sa = FindVtsStreamingAssets();
            if (string.IsNullOrEmpty(sa)) return "";
            var dataDir = Directory.GetParent(sa);
            if (dataDir == null) return "";
            var root = Directory.GetParent(dataDir.FullName);
            if (root == null) return "";
            string exe = Path.Combine(root.FullName, "VTube Studio.exe");
            return File.Exists(exe) ? exe : "";
        }

        public static bool IsProcessRunning(params string[] names) {
            foreach (var n in names) {
                var ps = Process.GetProcessesByName(n);
                int count = ps.Length;
                foreach (var p in ps) p.Dispose();
                if (count > 0) return true;
            }
            return false;
        }
    }

    public sealed class BackupManifest {
        public int SchemaVersion = 0; // A-H06: defaults to 0 so missing version fails strict validation
        public long Sequence;
        public long GlobalSeq;
        public string TransactionId = "";
        public string State = "preparing"; // preparing | committed | rollback_failed | restoring | restored
        public string CreatedAt = "";
        public string Scope = "";
        public string SourceRoot = "";
        public string ParentBatchId = "";
        public bool VtsWindowChanged;
        public bool VtsWindowRestored;
        public VtsWindowBackup VtsWindowOriginal;
        public List<BackupEntry> Files = new List<BackupEntry>();
    }

    public sealed class BackupEntry {
        public string Key = "";
        public string RelativeTarget = "";
        public string SnapshotFileName = "";
        public long ByteLength = -1;
        public string Sha256 = "";
    }

    public sealed class PlannedFileWrite {
        public string Key = "";
        public string TargetPath = "";
        public string ExpectedOriginalSha256 = "";
        public byte[] NewBytes;
        public byte[] OriginalBytes;
    }

    public enum TxRestoreStatus {
        Restored,
        AlreadyRestored,
        NeverStarted,
        MissingManifest,
        CorruptedOrMissingSnapshot,
        Conflict,
        Failed
    }

    public sealed class TxRestoreResult {
        public bool BroadcastPreserved;
        public TxRestoreStatus Status;
        public int FilesRestored;
        public bool VtsWindowRestored;
        public string Message = "";
    }

    /// <summary>
    /// Pre-written unified batch manifest with explicit per-subtask stages & global sequence (fixes 高-01, 高-02, 高-03, 高-06, 高-09).
    /// </summary>
    public sealed class UnifiedBatchManifest {
        public int SchemaVersion = 0; // A-H06: defaults to 0 so missing version fails strict validation
        public long Sequence;
        public long GlobalSeq;
        public string BatchId = "";
        public string State = "preparing"; // preparing | committed | restoring | restored
        public string CreatedAt = "";
        public string MateSourceRoot = "";
        public string MateTxId = "";
        public string MateStage = "none"; // none | planned | committed | restored
        public bool MateRestored;
        public string VtsSourceRoot = "";
        public string VtsTxId = "";
        public string VtsStage = "none"; // none | planned | committed | restored
        public bool VtsRestored;
        public bool GameModeChanged;
        public string GameModeStage = "none"; // none | applied | restored
        public bool GameModeRestored;
        public GameModeBackup GameModeOriginal;
        public bool VtsWindowChanged;
        public string VtsWindowStage = "none"; // none | applied | restored
        public bool VtsWindowRestored;
        public VtsWindowBackup VtsWindowOriginal;
    }

    public static class BackupStore {
        static readonly object SeqLock = new object();
        static readonly Regex ValidTxIdPattern = new Regex(@"^[A-Za-z0-9][A-Za-z0-9_\-]{3,80}$", RegexOptions.Compiled);

        static readonly Dictionary<string, Dictionary<string, string>> TrustedKeyMap =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase) {
                { "mate", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                    { "settings.json", @"storage\settings.json" },
                    { "live-atom-settings.json", @"storage\live-atom-settings.json" },
                    { "mateLabStore.json", @"WBStore\mateLabStore.json" },
                    { "messageStyleStore.json", @"WBStore\messageStyleStore.json" },
                    { "sourceStore.json", @"WBStore\sourceStore.json" }
                }},
                { "vts", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                    { "vts_config.json", @"Config\vts_config.json" }
                }}
            };

        public static string ResolveTrustedTargetPath(string scope, string key, string sourceRoot) {
            Dictionary<string, string> map;
            string rel;
            if (string.IsNullOrWhiteSpace(sourceRoot) ||
                !TrustedKeyMap.TryGetValue(scope ?? "", out map) ||
                !map.TryGetValue(key ?? "", out rel))
                throw new InvalidOperationException("未受信任的作用域或文件键：" + scope + "/" + key);
            string full = Path.GetFullPath(Path.Combine(sourceRoot, rel));
            if (!AppPaths.IsPathInsideDir(full, sourceRoot))
                throw new InvalidOperationException("目标路径越界：" + full);
            return full;
        }

        public static string Sha256Hex(byte[] data) {
            using (var sha = SHA256.Create()) {
                return BitConverter.ToString(sha.ComputeHash(data ?? new byte[0])).Replace("-", "");
            }
        }

        public static string ScopeRoot(string scope) { return Path.Combine(AppPaths.BackupRoot, scope); }
        public static string SnapshotsDir(string scope) { return Path.Combine(ScopeRoot(scope), "snapshots"); }
        public static string UnifiedBatchDir { get { return Path.Combine(AppPaths.BackupRoot, "batches"); } }

        static long NextSequence(string dir) {
            lock (SeqLock) {
                Directory.CreateDirectory(dir);
                long floor = 0;
                try {
                    foreach (var entry in Directory.GetFileSystemEntries(dir)) {
                        string name = Path.GetFileName(entry);
                        int dash = name.IndexOf('-');
                        long n;
                        if (dash > 0 && long.TryParse(name.Substring(0, dash), out n) && n > floor) floor = n;
                    }
                } catch { }
                string seqFile = Path.Combine(dir, ".seq");
                long saved = 0;
                try { if (File.Exists(seqFile)) long.TryParse(File.ReadAllText(seqFile, Encoding.UTF8).Trim(), out saved); } catch { }
                long next = Math.Max(floor, saved) + 1;
                File.WriteAllText(seqFile, next.ToString(), new UTF8Encoding(false));
                return next;
            }
        }

        /// <summary>
        /// Monotonic global operation sequence across unified batches, file snapshots, and standalone registry ops (fixes 高-09).
        /// </summary>
        public static long NextGlobalSeq() {
            lock (SeqLock) {
                Directory.CreateDirectory(AppPaths.BackupRoot);
                string seqFile = Path.Combine(AppPaths.BackupRoot, ".global-seq");
                long floor = 0;
                try { if (File.Exists(seqFile)) long.TryParse(File.ReadAllText(seqFile, Encoding.UTF8).Trim(), out floor); } catch { }
                // Rebuild floor from existing manifests if .global-seq was lost
                var js = new JavaScriptSerializer();
                foreach (var scope in new[] { "mate", "vts" }) {
                    string sd = SnapshotsDir(scope);
                    if (!Directory.Exists(sd)) continue;
                    foreach (var sub in Directory.GetDirectories(sd)) {
                        string mf = Path.Combine(sub, "manifest.json");
                        if (!File.Exists(mf)) continue;
                        try {
                            var m = js.Deserialize<BackupManifest>(File.ReadAllText(mf, Encoding.UTF8));
                            if (m != null && m.GlobalSeq > floor) floor = m.GlobalSeq;
                        } catch { }
                    }
                }
                if (Directory.Exists(UnifiedBatchDir)) {
                    foreach (var f in Directory.GetFiles(UnifiedBatchDir, "*.json")) {
                        try {
                            var b = js.Deserialize<UnifiedBatchManifest>(File.ReadAllText(f, Encoding.UTF8));
                            if (b != null && b.GlobalSeq > floor) floor = b.GlobalSeq;
                        } catch { }
                    }
                }
                // A-H07: Include standalone GameMode backup GlobalSeq in floor rebuild!
                long gmSeq = SystemTuner.ReadStandaloneGameModeGlobalSeqFloor();
                if (gmSeq > floor) floor = gmSeq;
                long next = floor + 1;
                File.WriteAllText(seqFile, next.ToString(), new UTF8Encoding(false));
                return next;
            }
        }

        /// <summary>
        /// Strict txId syntax & canonical direct-child directory boundary check (fixes 高-03).
        /// </summary>
        public static string ValidateTxIdAndResolveDir(string scope, string txId) {
            if (string.IsNullOrWhiteSpace(scope) || !TrustedKeyMap.ContainsKey(scope))
                throw new InvalidOperationException("非法备份作用域：" + scope);
            if (string.IsNullOrWhiteSpace(txId) || !ValidTxIdPattern.IsMatch(txId) ||
                txId.Contains("..") || txId.Contains("\\") || txId.Contains("/"))
                throw new InvalidOperationException("非法事务编号（拒绝路径穿越或畸形标识）：" + txId);
            string baseDir = Path.GetFullPath(SnapshotsDir(scope)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string resolved = Path.GetFullPath(Path.Combine(baseDir, txId)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string parent = (Path.GetDirectoryName(resolved) ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(parent, baseDir, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFileName(resolved), txId, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("事务目录越界：" + txId);
            return resolved;
        }

        static string ResolveArchivedDir(string scope, string txId) {
            ValidateTxIdAndResolveDir(scope, txId);
            string doneDir = Path.GetFullPath(Path.Combine(ScopeRoot(scope), "restored")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string resolved = Path.GetFullPath(Path.Combine(doneDir, txId)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string parent = (Path.GetDirectoryName(resolved) ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(parent, doneDir, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("归档目录越界：" + txId);
            return resolved;
        }

        public static long GetLatestStandaloneGlobalSeq(string scope, string expectedSourceRoot) {
            string dir = SnapshotsDir(scope);
            if (!Directory.Exists(dir) || string.IsNullOrEmpty(expectedSourceRoot)) return -1;
            var js = new JavaScriptSerializer();
            string normRoot = Path.GetFullPath(expectedSourceRoot);
            long best = -1;
            foreach (var sub in Directory.GetDirectories(dir)) {
                string mf = Path.Combine(sub, "manifest.json");
                if (!File.Exists(mf)) continue;
                try {
                    string rawText = File.ReadAllText(mf, Encoding.UTF8);
                    var raw = js.Deserialize<Dictionary<string, object>>(rawText);
                    var m = js.Deserialize<BackupManifest>(rawText);
                    string err;
                    if (!ValidateBackupManifestSchema(raw, m, out err)) continue;
                    bool hasPayload = (m.Files != null && m.Files.Count > 0) || m.VtsWindowChanged;
                    if (hasPayload && string.IsNullOrEmpty(m.ParentBatchId) && m.State != "restored" &&
                        string.Equals(Path.GetFullPath(m.SourceRoot), normRoot, StringComparison.OrdinalIgnoreCase)) {
                        if (m.GlobalSeq > best) best = m.GlobalSeq;
                    }
                } catch { }
            }
            return best;
        }

        public static int CountActiveUndoLayers(string mateRoot, string vtsSa) {
            int count = 0;
            var js = new JavaScriptSerializer();
            if (Directory.Exists(UnifiedBatchDir)) {
                foreach (var f in Directory.GetFiles(UnifiedBatchDir, "*.json")) {
                    try {
                        var b = js.Deserialize<UnifiedBatchManifest>(File.ReadAllText(f, Encoding.UTF8));
                        if (b != null && b.State != "restored") count++;
                    } catch { }
                }
            }
            foreach (var pair in new[] { Tuple.Create("mate", mateRoot), Tuple.Create("vts", vtsSa) }) {
                if (string.IsNullOrEmpty(pair.Item2)) continue;
                string dir = SnapshotsDir(pair.Item1);
                if (!Directory.Exists(dir)) continue;
                string norm = Path.GetFullPath(pair.Item2);
                foreach (var sub in Directory.GetDirectories(dir)) {
                    string mf = Path.Combine(sub, "manifest.json");
                    if (!File.Exists(mf)) continue;
                    try {
                        var m = js.Deserialize<BackupManifest>(File.ReadAllText(mf, Encoding.UTF8));
                        bool hasPayload = m != null && ((m.Files != null && m.Files.Count > 0) || m.VtsWindowChanged);
                        if (hasPayload && string.IsNullOrEmpty(m.ParentBatchId) && m.State != "restored" &&
                            string.Equals(Path.GetFullPath(m.SourceRoot), norm, StringComparison.OrdinalIgnoreCase))
                            count++;
                    } catch { }
                }
            }
            if (SystemTuner.HasStandaloneGameModeBackupNewerThan(-1)) count++;
            return count;
        }

        public static bool HasCommittedSnapshot(string scope, string expectedSourceRoot = null) {
            string dir = SnapshotsDir(scope);
            if (!Directory.Exists(dir)) return false;
            var js = new JavaScriptSerializer();
            foreach (var sub in Directory.GetDirectories(dir)) {
                string mf = Path.Combine(sub, "manifest.json");
                if (!File.Exists(mf)) continue;
                try {
                    var m = js.Deserialize<BackupManifest>(File.ReadAllText(mf, Encoding.UTF8));
                    bool hasPayload = (m != null) && ((m.Files != null && m.Files.Count > 0) || m.VtsWindowChanged);
                    if (hasPayload && (m.State == "committed" || m.State == "restoring" || m.State == "rollback_failed") &&
                        (string.IsNullOrEmpty(expectedSourceRoot) || string.Equals(Path.GetFullPath(m.SourceRoot), Path.GetFullPath(expectedSourceRoot), StringComparison.OrdinalIgnoreCase)))
                        return true;
                } catch { }
            }
            return false;
        }

        public static string CreatePreparingUnifiedBatch(UnifiedBatchManifest batch) {
            Directory.CreateDirectory(UnifiedBatchDir);
            batch.SchemaVersion = 2;
            batch.Sequence = NextSequence(UnifiedBatchDir);
            if (batch.GlobalSeq <= 0) batch.GlobalSeq = NextGlobalSeq();
            batch.BatchId = string.Format("{0:D6}-{1}", batch.Sequence, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            batch.CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            batch.State = "preparing";
            string file = Path.Combine(UnifiedBatchDir, batch.BatchId + ".json");
            SameVolumeAtomicReplace(file, new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(batch)));
            return file;
        }

        public static void UpdateUnifiedBatch(string manifestPath, UnifiedBatchManifest batch) {
            if (string.IsNullOrEmpty(manifestPath) || batch == null) return;
            SameVolumeAtomicReplace(manifestPath, new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(batch)));
        }

        public static UnifiedBatchManifest LoadLatestActionableUnifiedBatch(out string manifestPath, out Dictionary<string, object> rawDict) {
            manifestPath = null;
            rawDict = null;
            if (!Directory.Exists(UnifiedBatchDir)) return null;
            var js = new JavaScriptSerializer();
            var files = Directory.GetFiles(UnifiedBatchDir, "*.json").OrderByDescending(x => x).ToArray();
            UnifiedBatchManifest best = null;
            foreach (var f in files) {
                string rawText = File.ReadAllText(f, Encoding.UTF8);
                var b = js.Deserialize<UnifiedBatchManifest>(rawText);
                if (b == null) throw new InvalidDataException("统一批次清单损坏：" + f);
                if (b.State == "committed" || b.State == "restoring" || b.State == "preparing") {
                    if (best == null || b.GlobalSeq > best.GlobalSeq || (b.GlobalSeq == best.GlobalSeq && b.Sequence > best.Sequence)) {
                        best = b;
                        manifestPath = f;
                        rawDict = js.Deserialize<Dictionary<string, object>>(rawText);
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// Strict raw-JSON schema validator for UnifiedBatchManifest (fixes A-H06).
        /// </summary>
        public static void ValidateUnifiedBatchManifestRaw(Dictionary<string, object> raw, UnifiedBatchManifest b, string filePath) {
            if (raw == null || b == null) throw new InvalidDataException("统一批次清单损坏：" + filePath);
            if (!raw.ContainsKey("SchemaVersion") || raw["SchemaVersion"] == null)
                throw new InvalidDataException("统一批次清单缺少 SchemaVersion：" + filePath);
            int ver = Convert.ToInt32(raw["SchemaVersion"]);
            if (ver != 2) throw new InvalidDataException("不支持的统一批次清单版本：" + ver);
            if (b.Sequence <= 0 || b.GlobalSeq <= 0 || string.IsNullOrWhiteSpace(b.BatchId))
                throw new InvalidDataException("统一批次清单序号或批次号无效：" + filePath);
            string expectedName = Path.GetFileNameWithoutExtension(filePath);
            if (!string.Equals(b.BatchId, expectedName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("统一批次文件名与 BatchId 不一致：" + expectedName);
            if ((b.MateStage == "planned" || b.MateStage == "committed") && string.IsNullOrWhiteSpace(b.MateTxId))
                throw new InvalidDataException("统一批次伴侣阶段有效但缺少 MateTxId：" + b.BatchId);
            if ((b.VtsStage == "planned" || b.VtsStage == "committed") && string.IsNullOrWhiteSpace(b.VtsTxId))
                throw new InvalidDataException("统一批次 VTS 阶段有效但缺少 VtsTxId：" + b.BatchId);
        }

        /// <summary>
        /// Bidirectional ordering guard (高-09 & A-H08): NEVER swallows corrupted manifests as "no conflict"!
        /// </summary>
        public static string FindNewerActiveUnifiedBatchCovering(string resource, long thanGlobalSeq) {
            if (!Directory.Exists(UnifiedBatchDir)) return null;
            var js = new JavaScriptSerializer();
            foreach (var f in Directory.GetFiles(UnifiedBatchDir, "*.json")) {
                string rawText = File.ReadAllText(f, Encoding.UTF8);
                var raw = js.Deserialize<Dictionary<string, object>>(rawText);
                var b = js.Deserialize<UnifiedBatchManifest>(rawText);
                ValidateUnifiedBatchManifestRaw(raw, b, f);
                if (b.State == "restored" || b.GlobalSeq <= thanGlobalSeq) continue;
                bool touches = false;
                if (resource == "mate" && !string.IsNullOrEmpty(b.MateTxId) && !b.MateRestored) touches = true;
                else if (resource == "vts" && ((!string.IsNullOrEmpty(b.VtsTxId) && !b.VtsRestored) || (b.VtsWindowChanged && !b.VtsWindowRestored))) touches = true;
                else if (resource == "gamemode" && b.GameModeChanged && !b.GameModeRestored) touches = true;
                if (touches) return b.BatchId;
            }
            return null;
        }

        /// <summary>
        /// Explicit v2 + legacy pre-0.6.5 BackupManifest schema validation (supports restoring valid older 0.6.1-0.6.4 backups while rejecting corrupted/unknown schemas).
        /// </summary>
        static bool ValidateBackupManifestSchema(Dictionary<string, object> raw, BackupManifest m, out string reason) {
            reason = "";
            if (raw == null || m == null) { reason = "清单不是有效 JSON 对象"; return false; }
            if (m.Sequence <= 0 || string.IsNullOrWhiteSpace(m.TransactionId) || string.IsNullOrWhiteSpace(m.Scope) || string.IsNullOrWhiteSpace(m.SourceRoot)) {
                reason = "缺少必填元数据（Sequence/TransactionId/Scope/SourceRoot）";
                return false;
            }
            if (raw.ContainsKey("SchemaVersion")) {
                if (raw["SchemaVersion"] == null) { reason = "SchemaVersion 为空"; return false; }
                int ver;
                try { ver = Convert.ToInt32(raw["SchemaVersion"]); } catch { reason = "SchemaVersion 类型无效"; return false; }
                if (ver != 2) { reason = "不支持的 SchemaVersion=" + ver; return false; }
                if (m.GlobalSeq <= 0) { reason = "v2 清单缺少有效 GlobalSeq"; return false; }
                return true;
            }
            // Explicit legacy pre-0.6.5 format: no SchemaVersion & no GlobalSeq, must have valid non-empty file entries with full SHA-256!
            if (raw.ContainsKey("GlobalSeq")) { reason = "半完整清单（无 SchemaVersion 却含 GlobalSeq）"; return false; }
            if (m.Files == null || m.Files.Count == 0) { reason = "旧版清单不含文件条目"; return false; }
            foreach (var f in m.Files) {
                if (f == null || string.IsNullOrWhiteSpace(f.Key) || string.IsNullOrWhiteSpace(f.Sha256) || f.Sha256.Length != 64 || f.ByteLength < 0) {
                    reason = "旧版清单文件校验字段不完整";
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Bidirectional ordering guard (高-09 & A-H08): rejects corrupted or missing manifest inside active snapshot dir instead of silently skipping!
        /// </summary>
        public static bool HasNewerStandaloneSnapshotThanGlobal(string scope, string trustedCurrentRoot, long thanGlobalSeq) {
            string dir = SnapshotsDir(scope);
            if (!Directory.Exists(dir)) return false;
            var js = new JavaScriptSerializer();
            string normRoot = Path.GetFullPath(trustedCurrentRoot);
            foreach (var sub in Directory.GetDirectories(dir)) {
                string mf = Path.Combine(sub, "manifest.json");
                if (!File.Exists(mf))
                    throw new InvalidDataException("检测到不完整的独立快照目录（缺失 manifest.json）：" + sub + "，已中止防越序覆盖。");
                string rawText = File.ReadAllText(mf, Encoding.UTF8);
                var raw = js.Deserialize<Dictionary<string, object>>(rawText);
                var m = js.Deserialize<BackupManifest>(rawText);
                string errReason;
                if (!ValidateBackupManifestSchema(raw, m, out errReason))
                    throw new InvalidDataException("检测到损坏或版本不兼容的独立快照清单：" + mf + "（" + errReason + "），已中止防越序覆盖。");
                if (string.IsNullOrEmpty(m.ParentBatchId) && m.State != "restored" &&
                    m.GlobalSeq > thanGlobalSeq &&
                    string.Equals(Path.GetFullPath(m.SourceRoot), normRoot, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static string AllocateTxId(string scope) {
            long seq = NextSequence(SnapshotsDir(scope));
            return string.Format("{0:D6}-{1}-{2}", seq, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"), Guid.NewGuid().ToString("N").Substring(0, 6));
        }

        /// <summary>
        /// Transactional batch commit with full preparation-phase cleanup (中-02), SHA-256 verification (中-01/中-03),
        /// and optional coordinated VTS Unity Registry update (高-04).
        /// </summary>
        public static string CommitBatch(
            string scope,
            string sourceRoot,
            List<PlannedFileWrite> writes,
            string parentBatchId = "",
            string preallocatedTxId = null,
            long globalSeqOverride = 0,
            Func<VtsWindowBackup> applyVtsWindowAction = null,
            VtsWindowBackup preCapturedVtsWindow = null) {

            bool hasFiles = writes != null && writes.Count > 0;
            bool hasRegAction = applyVtsWindowAction != null;
            if (!hasFiles && !hasRegAction) return "";

            string normRoot = Path.GetFullPath(sourceRoot);
            string txId = string.IsNullOrEmpty(preallocatedTxId) ? AllocateTxId(scope) : preallocatedTxId;
            string txDir = ValidateTxIdAndResolveDir(scope, txId);
            long seq = 0;
            int dash = txId.IndexOf('-');
            if (dash > 0) long.TryParse(txId.Substring(0, dash), out seq);
            if (seq <= 0) seq = NextSequence(SnapshotsDir(scope));
            long gseq = globalSeqOverride > 0 ? globalSeqOverride : NextGlobalSeq();

            var manifest = new BackupManifest {
                SchemaVersion = 2,
                Sequence = seq,
                GlobalSeq = gseq,
                TransactionId = txId,
                State = "preparing",
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Scope = scope,
                SourceRoot = normRoot,
                ParentBatchId = parentBatchId ?? "",
                VtsWindowOriginal = preCapturedVtsWindow
            };
            string manifestPath = Path.Combine(txDir, "manifest.json");
            var js = new JavaScriptSerializer();

            var touched = new Stack<PlannedFileWrite>();
            bool regMayHaveWritten = false;
            bool dirCreated = false;

            try {
                // Stage 1: Preparation inside try/catch so any failure before modifying target files cleans up txDir (中-02)!
                Directory.CreateDirectory(txDir);
                dirCreated = true;
                File.WriteAllText(manifestPath, js.Serialize(manifest), new UTF8Encoding(false));

                if (hasFiles) {
                    var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var w in writes) {
                        string trustedTarget = ResolveTrustedTargetPath(scope, w.Key, normRoot);
                        if (!string.Equals(Path.GetFullPath(w.TargetPath), trustedTarget, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("目标路径与受信任映射不符：" + w.TargetPath);
                        if (!seenTargets.Add(trustedTarget))
                            throw new InvalidOperationException("批处理包含重复目标文件：" + trustedTarget);
                        if (!File.Exists(trustedTarget))
                            throw new FileNotFoundException("目标配置文件不存在：" + trustedTarget);

                        w.OriginalBytes = File.ReadAllBytes(trustedTarget);
                        string curHash = Sha256Hex(w.OriginalBytes);
                        if (!string.IsNullOrEmpty(w.ExpectedOriginalSha256) &&
                            !string.Equals(curHash, w.ExpectedOriginalSha256, StringComparison.OrdinalIgnoreCase)) {
                            throw new IOException("配置文件在规划后已被外部修改，已中止写入：" + w.Key);
                        }

                        string snapPath = Path.Combine(txDir, w.Key);
                        File.WriteAllBytes(snapPath, w.OriginalBytes);
                        manifest.Files.Add(new BackupEntry {
                            Key = w.Key,
                            RelativeTarget = TrustedKeyMap[scope][w.Key],
                            SnapshotFileName = w.Key,
                            ByteLength = w.OriginalBytes.Length,
                            Sha256 = curHash
                        });
                    }
                    File.WriteAllText(manifestPath, js.Serialize(manifest), new UTF8Encoding(false));
                }

                // Stage 2: Execute same-volume replace
                if (hasFiles) {
                    foreach (var w in writes) {
                        string preHash = Sha256Hex(File.ReadAllBytes(w.TargetPath));
                        if (!string.Equals(preHash, Sha256Hex(w.OriginalBytes), StringComparison.OrdinalIgnoreCase))
                            throw new IOException("替换前检测到目标文件被并发修改：" + w.Key);

                        bool replaced = false;
                        try {
                            SameVolumeAtomicReplace(w.TargetPath, w.NewBytes, out replaced);
                        } catch {
                            if (replaced) touched.Push(w);
                            throw;
                        }
                        touched.Push(w);
                    }
                }

                // Stage 3: Coordinated VTS Unity Registry update inside the same transaction (高-04 & A-H04)!
                if (hasRegAction) {
                    manifest.VtsWindowChanged = true;
                    SameVolumeAtomicReplace(manifestPath, new UTF8Encoding(false).GetBytes(js.Serialize(manifest)));
                    regMayHaveWritten = true; // A-H04: Set BEFORE invoking action so partial-write throw still triggers outer rollback!
                    VtsWindowBackup appliedOrig = applyVtsWindowAction();
                    if (appliedOrig != null) manifest.VtsWindowOriginal = appliedOrig;
                }

                manifest.State = "committed";
                SameVolumeAtomicReplace(manifestPath, new UTF8Encoding(false).GetBytes(js.Serialize(manifest)));
                return txId;
            } catch (Exception ex) {
                var rollbackErrors = new List<string>();
                if (regMayHaveWritten && manifest.VtsWindowOriginal != null) {
                    try { SystemTuner.RestoreVtsUnityWindowState(manifest.VtsWindowOriginal); manifest.VtsWindowRestored = true; }
                    catch (Exception rex) { rollbackErrors.Add("Unity 窗口注册表回滚失败: " + rex.Message); }
                }
                while (touched.Count > 0) {
                    var done = touched.Pop();
                    try {
                        // 中-01: Verify disk still holds our written bytes before rolling back so concurrent external edit isn't silently clobbered
                        if (File.Exists(done.TargetPath) && !File.ReadAllBytes(done.TargetPath).SequenceEqual(done.NewBytes) && !File.ReadAllBytes(done.TargetPath).SequenceEqual(done.OriginalBytes)) {
                            rollbackErrors.Add(done.Key + ": 回滚前检测到外部并发修改，已保留现场");
                            continue;
                        }
                        SameVolumeAtomicReplace(done.TargetPath, done.OriginalBytes);
                        if (!File.ReadAllBytes(done.TargetPath).SequenceEqual(done.OriginalBytes))
                            throw new IOException("回滚后字节不匹配");
                    } catch (Exception rex) {
                        rollbackErrors.Add(done.Key + ": " + rex.Message);
                    }
                }
                if (rollbackErrors.Count == 0) {
                    if (dirCreated) { try { Directory.Delete(txDir, true); } catch { } }
                    throw new Exception(ex.Message + "（已验证并完整回滚本批次全部更改。）", ex);
                } else {
                    manifest.State = "rollback_failed";
                    try { File.WriteAllText(manifestPath, js.Serialize(manifest), new UTF8Encoding(false)); } catch { }
                    throw new Exception(ex.Message + "（警告：部分回滚失败，原始快照已保留于 " + txDir + "：" + string.Join("; ", rollbackErrors) + "）", ex);
                }
            }
        }

        /// <summary>
        /// Structured restore by txId with explicit status distinction (fixes 高-02 & 高-03).
        /// Never conflates "tx directory never existed" with "manifest exists but snapshot file is missing"!
        /// </summary>
        public static TxRestoreResult RestoreByTxIdDetailed(string scope, string trustedCurrentRoot, string txId, string expectedParentBatchId) {
            string txDir;
            try {
                txDir = ValidateTxIdAndResolveDir(scope, txId);
            } catch (Exception ex) {
                return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = ex.Message };
            }

            string mf = Path.Combine(txDir, "manifest.json");
            if (!Directory.Exists(txDir)) {
                string archDir = ResolveArchivedDir(scope, txId);
                string archMf = Path.Combine(archDir, "manifest.json");
                if (File.Exists(archMf)) {
                    try {
                        var arch = new JavaScriptSerializer().Deserialize<BackupManifest>(File.ReadAllText(archMf, Encoding.UTF8));
                        if (arch != null && arch.State == "restored" &&
                            string.Equals(arch.TransactionId, txId, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(arch.Scope, scope, StringComparison.OrdinalIgnoreCase) &&
                            (string.IsNullOrEmpty(expectedParentBatchId) || string.Equals(arch.ParentBatchId, expectedParentBatchId, StringComparison.OrdinalIgnoreCase))) {
                            return new TxRestoreResult { Status = TxRestoreStatus.AlreadyRestored, Message = "已归档还原" };
                        }
                    } catch { }
                    return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "已归档事务清单校验失败：" + txId };
                }
                return new TxRestoreResult { Status = TxRestoreStatus.NeverStarted, Message = "事务目录从未创建：" + txId };
            }
            if (!File.Exists(mf)) {
                return new TxRestoreResult { Status = TxRestoreStatus.MissingManifest, Message = "事务目录存在但缺失 manifest.json：" + txId };
            }

            return RestoreFromManifestDir(scope, trustedCurrentRoot, txDir, txId, expectedParentBatchId, true);
        }

        public static TxRestoreResult RestoreLatestSnapshot(string scope, string trustedCurrentRoot) {
            string dir = SnapshotsDir(scope);
            if (!Directory.Exists(dir)) return new TxRestoreResult { Status = TxRestoreStatus.NeverStarted };
            var js = new JavaScriptSerializer();
            string normRoot = Path.GetFullPath(trustedCurrentRoot);

            var candidates = new List<Tuple<string, BackupManifest>>();
            var subDirs = Directory.GetDirectories(dir).OrderByDescending(x => x).ToArray();
            foreach (var sub in subDirs) {
                string mf = Path.Combine(sub, "manifest.json");
                if (!File.Exists(mf))
                    throw new InvalidDataException("检测到不完整的快照目录（缺失 manifest.json）：" + sub + "，已中止以防误选旧快照。");
                BackupManifest m;
                try {
                    string rawText = File.ReadAllText(mf, Encoding.UTF8);
                    var raw = js.Deserialize<Dictionary<string, object>>(rawText);
                    m = js.Deserialize<BackupManifest>(rawText);
                    string errReason;
                    if (!ValidateBackupManifestSchema(raw, m, out errReason))
                        throw new InvalidDataException(errReason);
                } catch (Exception ex) {
                    throw new InvalidDataException("检测到损坏的备份清单（" + sub + "），已中止以防误选旧快照：" + ex.Message, ex);
                }
                if (m == null) continue;
                bool hasPayload = (m.Files != null && m.Files.Count > 0) || m.VtsWindowChanged;
                if (!hasPayload) continue;
                if (m.State != "committed" && m.State != "preparing" && m.State != "rollback_failed" && m.State != "restoring") continue;
                if (!string.IsNullOrEmpty(m.ParentBatchId)) continue;
                if (!string.Equals(Path.GetFullPath(m.SourceRoot), normRoot, StringComparison.OrdinalIgnoreCase)) continue;
                candidates.Add(Tuple.Create(sub, m));
            }
            if (candidates.Count == 0) return new TxRestoreResult { Status = TxRestoreStatus.NeverStarted };
            var latest = candidates.OrderByDescending(c => c.Item2.GlobalSeq).ThenByDescending(c => c.Item2.Sequence).First();

            // 高-09: Bidirectional ordering guard — refuse standalone restore if a newer unified batch covering this scope is active!
            string blockingBatch = FindNewerActiveUnifiedBatchCovering(scope, latest.Item2.GlobalSeq);
            if (!string.IsNullOrEmpty(blockingBatch))
                throw new InvalidOperationException("检测到更新的统一批次 " + blockingBatch + " 包含 " + scope + " 变更，请先点击「一键还原全部」还原该批次，防止跨序覆盖。");

            var res = RestoreFromManifestDir(scope, trustedCurrentRoot, latest.Item1, latest.Item2.TransactionId, "", false);
            if (res.Status != TxRestoreStatus.Restored && res.Status != TxRestoreStatus.AlreadyRestored)
                throw new Exception(res.Message);
            return res;
        }

        sealed class RestoreStep {
            public string Key;
            public string TargetPath;
            public byte[] TargetNewBytes;
            public bool OriginallyExisted;
            public byte[] PreRestoreBytes;
            public string PreRestoreSha256;
        }

        static TxRestoreResult RestoreFromManifestDir(string scope, string trustedCurrentRoot, string txDir, string expectedTxId, string expectedParentBatchId, bool allowAlreadyRestored) {
            string mf = Path.Combine(txDir, "manifest.json");
            var js = new JavaScriptSerializer();
            string rawMf = File.ReadAllText(mf, Encoding.UTF8);
            var rawDict = js.Deserialize<Dictionary<string, object>>(rawMf);
            var manifest = js.Deserialize<BackupManifest>(rawMf);
            string schemaErr;
            if (!ValidateBackupManifestSchema(rawDict, manifest, out schemaErr))
                return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "备份清单校验失败（" + schemaErr + "）：" + mf };

            bool hasFiles = manifest.Files != null && manifest.Files.Count > 0;
            if (!hasFiles && !manifest.VtsWindowChanged)
                return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "备份清单不含可还原项：" + mf };

            // 高-03: Verify directory name == manifest.TransactionId == expectedTxId, scope, and parentBatchId!
            string dirName = Path.GetFileName(txDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.Equals(manifest.TransactionId, dirName, StringComparison.OrdinalIgnoreCase))
                return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "事务目录名与清单编号不一致：" + dirName };
            if (!string.Equals(manifest.Scope, scope, StringComparison.OrdinalIgnoreCase))
                return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "备份清单作用域不匹配：" + manifest.Scope };
            if (!string.IsNullOrEmpty(expectedTxId) && !string.Equals(manifest.TransactionId, expectedTxId, StringComparison.OrdinalIgnoreCase))
                return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "备份清单事务编号不匹配：" + manifest.TransactionId };
            if (!string.IsNullOrEmpty(expectedParentBatchId) && !string.Equals(manifest.ParentBatchId, expectedParentBatchId, StringComparison.OrdinalIgnoreCase))
                return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "子事务父批次归属不匹配：" + manifest.ParentBatchId };

            if (manifest.State == "restored") {
                if (allowAlreadyRestored) return new TxRestoreResult { Status = TxRestoreStatus.AlreadyRestored, Message = "已完成还原" };
                return new TxRestoreResult { Status = TxRestoreStatus.Failed, Message = "备份清单已完成还原：" + manifest.TransactionId };
            }
            if (manifest.State != "committed" && manifest.State != "restoring" && manifest.State != "preparing" && manifest.State != "rollback_failed")
                return new TxRestoreResult { Status = TxRestoreStatus.Failed, Message = "备份清单状态不可还原：" + manifest.State };

            string normRoot = Path.GetFullPath(trustedCurrentRoot);
            if (!string.Equals(Path.GetFullPath(manifest.SourceRoot), normRoot, StringComparison.OrdinalIgnoreCase))
                return new TxRestoreResult { Status = TxRestoreStatus.Failed, Message = "备份来源目录与当前实测安装目录不匹配，已拒绝还原。" };

            // 高-05: If this manifest includes VTS Unity window state, strictly validate from raw JSON BEFORE touching anything!
            VtsWindowBackup validatedVtsWin = null;
            bool needVtsWin = manifest.VtsWindowChanged && !manifest.VtsWindowRestored;
            if (needVtsWin) {
                try {
                    object rawWinObj;
                    if (!rawDict.TryGetValue("VtsWindowOriginal", out rawWinObj) || !(rawWinObj is Dictionary<string, object>))
                        throw new InvalidDataException("缺少 VtsWindowOriginal 原始状态");
                    validatedVtsWin = SystemTuner.ValidateVtsWindowBackupRaw((Dictionary<string, object>)rawWinObj);
                } catch (Exception ex) {
                    return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "VTS Unity 窗口备份校验失败：" + ex.Message };
                }
            }

            var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var steps = new List<RestoreStep>();
            bool broadcastPreserved = false;
            if (hasFiles) {
                foreach (var entry in manifest.Files) {
                    string trustedTarget;
                    try { trustedTarget = ResolveTrustedTargetPath(scope, entry.Key, normRoot); }
                    catch (Exception ex) { return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = ex.Message }; }

                    if (!seenTargets.Add(trustedTarget))
                        return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "备份清单包含重复文件键：" + entry.Key };

                    // 中-03: Require non-empty SHA-256 and valid non-negative ByteLength!
                    if (string.IsNullOrWhiteSpace(entry.Sha256) || entry.Sha256.Length != 64 || entry.ByteLength < 0)
                        return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "备份清单缺失有效校验和或文件长度：" + entry.Key };

                    string snapName = string.IsNullOrEmpty(entry.SnapshotFileName) ? entry.Key : Path.GetFileName(entry.SnapshotFileName);
                    string fullSnap = Path.GetFullPath(Path.Combine(txDir, snapName));
                    if (!AppPaths.IsPathInsideDir(fullSnap, txDir) || !File.Exists(fullSnap))
                        return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "快照文件缺失或非法：" + fullSnap };

                    byte[] snapBytes = File.ReadAllBytes(fullSnap);
                    if (snapBytes.Length != entry.ByteLength)
                        return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "快照文件长度校验失败：" + entry.Key };
                    if (!string.Equals(Sha256Hex(snapBytes), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                        return new TxRestoreResult { Status = TxRestoreStatus.CorruptedOrMissingSnapshot, Message = "快照文件 SHA-256 校验失败：" + entry.Key };

                    bool existed = File.Exists(trustedTarget);
                    byte[] preBytes = existed ? File.ReadAllBytes(trustedTarget) : null;
                    if (existed && scope == VtsOptimizer.Scope &&
                        string.Equals(entry.Key, "vts_config.json", StringComparison.OrdinalIgnoreCase)) {
                        try {
                            var safe = VtsOptimizer.PreserveBroadcast(preBytes, snapBytes);
                            broadcastPreserved = !object.ReferenceEquals(safe, snapBytes);
                            snapBytes = safe;
                        } catch (Exception) {
                            return new TxRestoreResult { Status = TxRestoreStatus.Conflict,
                                Message = "无法确认旧快照是否保留 NVIDIA Broadcast 面捕，已停止还原 VTS 配置。" };
                        }
                    }
                    steps.Add(new RestoreStep {
                        Key = entry.Key,
                        TargetPath = trustedTarget,
                        TargetNewBytes = snapBytes,
                        OriginallyExisted = existed,
                        PreRestoreBytes = preBytes,
                        PreRestoreSha256 = existed ? Sha256Hex(preBytes) : ""
                    });
                }
            }

            if (steps.Count > 0) {
                string safetyDir = Path.Combine(ScopeRoot(scope), "pre-restore", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                Directory.CreateDirectory(safetyDir);
                foreach (var st in steps) {
                    if (st.OriginallyExisted && st.PreRestoreBytes != null)
                        File.WriteAllBytes(Path.Combine(safetyDir, st.Key), st.PreRestoreBytes);
                }
            }

            manifest.State = "restoring";
            SameVolumeAtomicReplace(mf, new UTF8Encoding(false).GetBytes(js.Serialize(manifest)));

            var applied = new Stack<RestoreStep>();
            bool winRestored = false;
            VtsWindowBackup preRestoreWinSnap = null;
            try {
                foreach (var st in steps) {
                    // 中-01: Re-verify disk hash right before replacing so concurrent external edits are detected!
                    if (st.OriginallyExisted) {
                        if (!File.Exists(st.TargetPath) || !string.Equals(Sha256Hex(File.ReadAllBytes(st.TargetPath)), st.PreRestoreSha256, StringComparison.OrdinalIgnoreCase))
                            throw new IOException("还原前检测到目标文件被外部并发修改：" + st.Key);
                    } else if (File.Exists(st.TargetPath)) {
                        throw new IOException("还原前检测到目标位置出现外部新建文件：" + st.Key);
                    }

                    bool replaced = false;
                    try {
                        SameVolumeAtomicReplace(st.TargetPath, st.TargetNewBytes, out replaced);
                    } catch {
                        if (replaced) applied.Push(st);
                        throw;
                    }
                    applied.Push(st);
                }
                if (needVtsWin) {
                    preRestoreWinSnap = SystemTuner.CaptureVtsUnityWindowState();
                    SystemTuner.RestoreVtsUnityWindowState(validatedVtsWin);
                    manifest.VtsWindowRestored = true;
                    winRestored = true;
                }
                manifest.State = "restored";
                SameVolumeAtomicReplace(mf, new UTF8Encoding(false).GetBytes(js.Serialize(manifest)));
            } catch (Exception ex) {
                var rbErrs = new List<string>();
                if (winRestored && preRestoreWinSnap != null && preRestoreWinSnap.Entries.Count > 0) {
                    try { SystemTuner.RestoreVtsUnityWindowState(preRestoreWinSnap); manifest.VtsWindowRestored = false; }
                    catch (Exception rex) { rbErrs.Add("Unity 窗口注册表撤回失败: " + rex.Message); }
                }
                while (applied.Count > 0) {
                    var item = applied.Pop();
                    try {
                        // A-H05: Verify current disk content still matches what this restore wrote before compensating!
                        if (File.Exists(item.TargetPath) && !File.ReadAllBytes(item.TargetPath).SequenceEqual(item.TargetNewBytes)) {
                            rbErrs.Add(item.Key + ": 反向补偿前检测到外部并发修改，已保留现场");
                            continue;
                        }
                        if (item.OriginallyExisted) SameVolumeAtomicReplace(item.TargetPath, item.PreRestoreBytes);
                        else if (File.Exists(item.TargetPath)) File.Delete(item.TargetPath);
                    } catch (Exception rex) { rbErrs.Add(item.Key + ": " + rex.Message); }
                }
                manifest.State = "committed";
                try { SameVolumeAtomicReplace(mf, new UTF8Encoding(false).GetBytes(js.Serialize(manifest))); } catch { }
                string suffix = rbErrs.Count == 0
                    ? "已撤回本次还原并恢复快照可用状态。"
                    : "警告：撤回部分失败（" + string.Join("; ", rbErrs) + "），快照已保留。";
                return new TxRestoreResult {
                    Status = ex is IOException && ex.Message.Contains("并发") ? TxRestoreStatus.Conflict : TxRestoreStatus.Failed,
                    Message = "还原失败：" + ex.Message + "（" + suffix + "）"
                };
            }

            // 高-03: Archive without ever deleting an existing archive collision!
            try {
                string doneDir = Path.Combine(ScopeRoot(scope), "restored");
                Directory.CreateDirectory(doneDir);
                string archived = ResolveArchivedDir(scope, manifest.TransactionId);
                if (!Directory.Exists(archived)) Directory.Move(txDir, archived);
            } catch { }
            return new TxRestoreResult {
                Status = TxRestoreStatus.Restored,
                FilesRestored = steps.Count,
                BroadcastPreserved = broadcastPreserved,
                VtsWindowRestored = winRestored
            };
        }

        public static void SameVolumeAtomicReplace(string targetFile, byte[] data) {
            bool replaced;
            SameVolumeAtomicReplace(targetFile, data, out replaced);
        }

        public static void SameVolumeAtomicReplace(string targetFile, byte[] data, out bool replaced) {
            replaced = false;
            string dir = Path.GetDirectoryName(targetFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string id = Guid.NewGuid().ToString("N");
            string tmp = targetFile + "." + id + ".tmp";
            string localBak = targetFile + "." + id + ".bak";
            bool targetExisted = File.Exists(targetFile);
            try {
                File.WriteAllBytes(tmp, data);
                if (targetExisted) File.Replace(tmp, targetFile, localBak);
                else File.Move(tmp, targetFile);
                replaced = true;

                byte[] verify = File.ReadAllBytes(targetFile);
                if (!verify.SequenceEqual(data)) throw new IOException("写入后字节校验不一致：" + targetFile);

                if (File.Exists(localBak)) { try { File.Delete(localBak); } catch { } }
            } catch {
                if (replaced) {
                    try {
                        if (targetExisted && File.Exists(localBak)) {
                            File.Replace(localBak, targetFile, null);
                            replaced = false;
                        } else if (!targetExisted && File.Exists(targetFile)) {
                            File.Delete(targetFile);
                            replaced = false;
                        }
                    } catch { }
                }
                throw;
            } finally {
                if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { } }
                if (!replaced && File.Exists(localBak)) { try { File.Delete(localBak); } catch { } }
            }
        }
    }
}
