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
        public string GameProcess = "r5apex_dx12";
        public string GameDisplayName = "APEX";
        public bool UseLive2D = true;

        // Core isolation options
        public bool IsolateAlways = false;
        public bool IsolateMateUi = true;
        public bool IsolateLive2D = true;
        public bool CapElectronCpu = true;
        public int ElectronCpuCapPercent = 15;
        public bool LowerBackgroundPriority = true;
        public int DelaySeconds = 3;
        public bool WorkerAsAdmin = false;

        // Companion static optimization options (removed proven-ineffective useEffectComposer in 0.6.3)
        public bool OptimizeNvencPreset = true;
        public bool DisableAiAndGifts = true;
        public bool AlignCapture60 = true;

        // VTS static optimization options
        public bool DisableVtsGpuPriority = true;
        public bool DownscaleVtsWebcam = true;
        public bool LowerVtsTrackingQuality = true;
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
        // 中-02: Scope WAL ledger file per Windows session ID to match Local\ cross-process mutex scope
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
                    var cfg = js.Deserialize<AppConfig>(File.ReadAllText(ConfigFile, Encoding.UTF8));
                    if (cfg != null) return cfg;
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

        /// <summary>
        /// Checks whether two paths are equal or one contains the other (fixes H-R01).
        /// </summary>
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
        public long Sequence;
        public string TransactionId = "";
        public string State = "preparing"; // preparing | committed | rollback_failed | restoring | restored
        public string CreatedAt = "";
        public string Scope = "";
        public string SourceRoot = "";
        public string ParentBatchId = "";
        public List<BackupEntry> Files = new List<BackupEntry>();
    }

    public sealed class BackupEntry {
        public string Key = "";
        public string RelativeTarget = ""; // H-R09: derived & verified against trusted scope map
        public string SnapshotFileName = "";
        public long ByteLength;
        public string Sha256 = "";
    }

    public sealed class PlannedFileWrite {
        public string Key = "";
        public string TargetPath = "";
        public string ExpectedOriginalSha256 = "";
        public byte[] NewBytes;
        public byte[] OriginalBytes;
    }

    /// <summary>
    /// Pre-written unified batch manifest with per-subtask idempotent restoration state (fixes H-R07 & H-R08).
    /// </summary>
    public sealed class UnifiedBatchManifest {
        public long Sequence;
        public string BatchId = "";
        public string State = "preparing"; // preparing | committed | restoring | restored | failed
        public string CreatedAt = "";
        public string MateSourceRoot = "";
        public string MateTxId = "";
        public bool MateRestored;
        public string VtsSourceRoot = "";
        public string VtsTxId = "";
        public bool VtsRestored;
        public bool GameModeChanged;
        public bool GameModeRestored;
        public GameModeBackup GameModeOriginal;
        public bool VtsWindowChanged;
        public bool VtsWindowRestored;
        public VtsWindowBackup VtsWindowOriginal;
    }

    /// <summary>
    /// Hardened transactional backup & restore engine (fixes H-R06, H-R07, H-R08, H-R09, M-R07, M-R09, M-R10).
    /// - Trusted (Scope, Key) -> relative path mapping prevents manifest path hijacking (H-R09).
    /// - Zero-window rollback: tracks replaced files even on post-replace verify failure and verifies disk bytes before deleting snapshot (H-R06).
    /// - Rebuilds sequence floor from existing snapshot folders if .seq is missing/corrupted (M-R07).
    /// </summary>
    public static class BackupStore {
        static readonly object SeqLock = new object();

        // H-R09: Trusted relative path mapping per (scope, key)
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
                // M-R07: Rebuild sequence floor from existing directory/file prefixes so missing .seq never resets to 0!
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

        public static bool HasCommittedSnapshot(string scope, string expectedSourceRoot = null) {
            string dir = SnapshotsDir(scope);
            if (!Directory.Exists(dir)) return false;
            var js = new JavaScriptSerializer();
            foreach (var sub in Directory.GetDirectories(dir)) {
                string mf = Path.Combine(sub, "manifest.json");
                if (!File.Exists(mf)) continue;
                try {
                    var m = js.Deserialize<BackupManifest>(File.ReadAllText(mf, Encoding.UTF8));
                    if (m != null && m.State == "committed" && m.Files != null && m.Files.Count > 0 &&
                        (string.IsNullOrEmpty(expectedSourceRoot) || string.Equals(Path.GetFullPath(m.SourceRoot), Path.GetFullPath(expectedSourceRoot), StringComparison.OrdinalIgnoreCase)))
                        return true;
                } catch { }
            }
            return false;
        }

        public static string CreatePreparingUnifiedBatch(UnifiedBatchManifest batch) {
            Directory.CreateDirectory(UnifiedBatchDir);
            batch.Sequence = NextSequence(UnifiedBatchDir);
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

        public static UnifiedBatchManifest LoadLatestActionableUnifiedBatch(out string manifestPath) {
            manifestPath = null;
            if (!Directory.Exists(UnifiedBatchDir)) return null;
            var js = new JavaScriptSerializer();
            var files = Directory.GetFiles(UnifiedBatchDir, "*.json").OrderByDescending(x => x).ToArray();
            UnifiedBatchManifest best = null;
            foreach (var f in files) {
                var b = js.Deserialize<UnifiedBatchManifest>(File.ReadAllText(f, Encoding.UTF8));
                if (b == null) throw new InvalidDataException("统一批次清单损坏：" + f);
                if (b.State == "committed" || b.State == "restoring" || b.State == "preparing") {
                    if (best == null || b.Sequence > best.Sequence) {
                        best = b;
                        manifestPath = f;
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// Zero-window transactional batch commit (fixes H-R06, H-R09, M-R10).
        /// </summary>
        public static string AllocateTxId(string scope) {
            long seq = NextSequence(SnapshotsDir(scope));
            return string.Format("{0:D6}-{1}-{2}", seq, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"), Guid.NewGuid().ToString("N").Substring(0, 6));
        }

        public static string CommitBatch(string scope, string sourceRoot, List<PlannedFileWrite> writes, string parentBatchId = "", string preallocatedTxId = null) {
            if (writes == null || writes.Count == 0) return "";
            string normRoot = Path.GetFullPath(sourceRoot);
            string txId = string.IsNullOrEmpty(preallocatedTxId) ? AllocateTxId(scope) : preallocatedTxId;
            long seq = 0;
            int dash = txId.IndexOf('-');
            if (dash > 0) long.TryParse(txId.Substring(0, dash), out seq);
            if (seq <= 0) seq = NextSequence(SnapshotsDir(scope));
            string txDir = Path.Combine(SnapshotsDir(scope), txId);
            Directory.CreateDirectory(txDir);

            var manifest = new BackupManifest {
                Sequence = seq,
                TransactionId = txId,
                State = "preparing",
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Scope = scope,
                SourceRoot = normRoot,
                ParentBatchId = parentBatchId ?? ""
            };
            string manifestPath = Path.Combine(txDir, "manifest.json");
            var js = new JavaScriptSerializer();
            File.WriteAllText(manifestPath, js.Serialize(manifest), new UTF8Encoding(false));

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

            // Stage 2: Execute same-volume replace; push onto rollback stack EVEN IF verification threw after replace (H-R06)!
            var touched = new Stack<PlannedFileWrite>();
            try {
                foreach (var w in writes) {
                    // M-R10: Re-verify hash immediately before replacing each target file
                    string preHash = Sha256Hex(File.ReadAllBytes(w.TargetPath));
                    if (!string.Equals(preHash, Sha256Hex(w.OriginalBytes), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("替换前检测到目标文件被并发修改：" + w.Key);

                    bool replaced = false;
                    try {
                        SameVolumeAtomicReplace(w.TargetPath, w.NewBytes, out replaced);
                    } catch {
                        if (replaced) touched.Push(w); // H-R06: MUST include partially replaced file in outer rollback!
                        throw;
                    }
                    touched.Push(w);
                }
                manifest.State = "committed";
                SameVolumeAtomicReplace(manifestPath, new UTF8Encoding(false).GetBytes(js.Serialize(manifest)));
                return txId;
            } catch (Exception ex) {
                var rollbackErrors = new List<string>();
                while (touched.Count > 0) {
                    var done = touched.Pop();
                    try {
                        SameVolumeAtomicReplace(done.TargetPath, done.OriginalBytes);
                        if (!File.ReadAllBytes(done.TargetPath).SequenceEqual(done.OriginalBytes))
                            throw new IOException("回滚后字节不匹配");
                    } catch (Exception rex) {
                        rollbackErrors.Add(done.Key + ": " + rex.Message);
                    }
                }
                // H-R06: Only delete txDir if EVERY single touched file was verified byte-identical to OriginalBytes!
                if (rollbackErrors.Count == 0) {
                    try { Directory.Delete(txDir, true); } catch { }
                    throw new Exception(ex.Message + "（已逐字节验证并回滚本批次全部更改。）", ex);
                } else {
                    manifest.State = "rollback_failed";
                    try { File.WriteAllText(manifestPath, js.Serialize(manifest), new UTF8Encoding(false)); } catch { }
                    throw new Exception(ex.Message + "（警告：部分回滚失败，原始快照已保留于 " + txDir + "：" + string.Join("; ", rollbackErrors) + "）", ex);
                }
            }
        }

        /// <summary>
        /// Idempotent restore by txId: also recognizes already-archived restored transactions (fixes 高-02 & 高-03).
        /// </summary>
        public static int RestoreByTxId(string scope, string trustedCurrentRoot, string txId) {
            string txDir = Path.Combine(SnapshotsDir(scope), txId);
            string mf = Path.Combine(txDir, "manifest.json");
            if (!File.Exists(mf)) {
                // 高-03: Check if already archived in restored/ -> treat as idempotent success!
                string archMf = Path.Combine(ScopeRoot(scope), "restored", txId, "manifest.json");
                if (File.Exists(archMf)) {
                    var arch = new JavaScriptSerializer().Deserialize<BackupManifest>(File.ReadAllText(archMf, Encoding.UTF8));
                    if (arch != null && arch.State == "restored" && string.Equals(arch.TransactionId, txId, StringComparison.OrdinalIgnoreCase))
                        return 0;
                }
                throw new FileNotFoundException("未找到指定事务清单：" + txId);
            }
            return RestoreFromManifestDir(scope, trustedCurrentRoot, txDir, txId, true);
        }

        public static bool HasNewerStandaloneSnapshotThan(string scope, string trustedCurrentRoot, long minSequence) {
            string dir = SnapshotsDir(scope);
            if (!Directory.Exists(dir)) return false;
            var js = new JavaScriptSerializer();
            string normRoot = Path.GetFullPath(trustedCurrentRoot);
            foreach (var sub in Directory.GetDirectories(dir)) {
                string mf = Path.Combine(sub, "manifest.json");
                if (!File.Exists(mf)) continue;
                try {
                    var m = js.Deserialize<BackupManifest>(File.ReadAllText(mf, Encoding.UTF8));
                    if (m != null && string.IsNullOrEmpty(m.ParentBatchId) && m.State == "committed" &&
                        m.Sequence > minSequence &&
                        string.Equals(Path.GetFullPath(m.SourceRoot), normRoot, StringComparison.OrdinalIgnoreCase))
                        return true;
                } catch { }
            }
            return false;
        }

        public static long GetSnapshotSequence(string scope, string txId) {
            if (string.IsNullOrEmpty(txId)) return 0;
            int dash = txId.IndexOf('-');
            long n;
            return dash > 0 && long.TryParse(txId.Substring(0, dash), out n) ? n : 0;
        }

        public static int RestoreLatestSnapshot(string scope, string trustedCurrentRoot) {
            string dir = SnapshotsDir(scope);
            if (!Directory.Exists(dir)) return 0;
            var js = new JavaScriptSerializer();
            string normRoot = Path.GetFullPath(trustedCurrentRoot);

            var candidates = new List<Tuple<string, BackupManifest>>();
            var subDirs = Directory.GetDirectories(dir).OrderByDescending(x => x).ToArray();
            foreach (var sub in subDirs) {
                string mf = Path.Combine(sub, "manifest.json");
                if (!File.Exists(mf)) continue;
                BackupManifest m;
                try {
                    m = js.Deserialize<BackupManifest>(File.ReadAllText(mf, Encoding.UTF8));
                } catch (Exception ex) {
                    throw new InvalidDataException("检测到损坏的备份清单（" + sub + "），已中止以防误选旧快照：" + ex.Message, ex);
                }
                if (m == null || m.Files == null || m.Files.Count == 0) continue;
                // 高-02: Allow recovering preparing / rollback_failed / committed snapshots!
                if (m.State != "committed" && m.State != "preparing" && m.State != "rollback_failed" && m.State != "restoring") continue;
                // 高-04: Do not let standalone restore consume a snapshot owned by an active unified batch!
                if (!string.IsNullOrEmpty(m.ParentBatchId)) continue;
                if (!string.Equals(Path.GetFullPath(m.SourceRoot), normRoot, StringComparison.OrdinalIgnoreCase)) continue;
                candidates.Add(Tuple.Create(sub, m));
            }
            if (candidates.Count == 0) return 0;
            var latest = candidates.OrderByDescending(c => c.Item2.Sequence).First();
            return RestoreFromManifestDir(scope, trustedCurrentRoot, latest.Item1, latest.Item2.TransactionId, false);
        }

        sealed class RestoreStep {
            public string Key;
            public string TargetPath;
            public byte[] TargetNewBytes;
            public bool OriginallyExisted;
            public byte[] PreRestoreBytes;
        }

        /// <summary>
        /// Derives target paths strictly from TrustedKeyMap + currentSourceRoot and verifies txId/scope/state/SHA-256 (fixes H-R06, H-R09, M-R09).
        /// </summary>
        static int RestoreFromManifestDir(string scope, string trustedCurrentRoot, string txDir, string expectedTxId, bool allowAlreadyRestored) {
            string mf = Path.Combine(txDir, "manifest.json");
            var js = new JavaScriptSerializer();
            var manifest = js.Deserialize<BackupManifest>(File.ReadAllText(mf, Encoding.UTF8));
            if (manifest == null || manifest.Files == null || manifest.Files.Count == 0)
                throw new InvalidDataException("备份清单无效：" + mf);

            if (!string.Equals(manifest.Scope, scope, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("备份清单作用域不匹配：" + manifest.Scope);
            if (!string.IsNullOrEmpty(expectedTxId) && !string.Equals(manifest.TransactionId, expectedTxId, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("备份清单事务编号不匹配：" + manifest.TransactionId);
            // 高-03: Idempotent return if already restored (e.g. archive move failed on previous run)
            if (manifest.State == "restored") {
                if (allowAlreadyRestored) return 0;
                throw new InvalidOperationException("备份清单已完成还原：" + manifest.TransactionId);
            }
            // 高-02: Allow recovering interrupted preparing / rollback_failed / restoring snapshots
            if (manifest.State != "committed" && manifest.State != "restoring" && manifest.State != "preparing" && manifest.State != "rollback_failed")
                throw new InvalidOperationException("备份清单状态不可还原：" + manifest.State);

            string normRoot = Path.GetFullPath(trustedCurrentRoot);
            if (!string.Equals(Path.GetFullPath(manifest.SourceRoot), normRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("备份来源目录与当前实测安装目录不匹配，已拒绝还原。");

            var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var steps = new List<RestoreStep>();
            foreach (var entry in manifest.Files) {
                // H-R09: Derive target path strictly from trusted map, never blindly from JSON string
                string trustedTarget = ResolveTrustedTargetPath(scope, entry.Key, normRoot);
                if (!seenTargets.Add(trustedTarget))
                    throw new InvalidOperationException("备份清单包含重复文件键：" + entry.Key);

                string snapName = string.IsNullOrEmpty(entry.SnapshotFileName) ? entry.Key : Path.GetFileName(entry.SnapshotFileName);
                string fullSnap = Path.GetFullPath(Path.Combine(txDir, snapName));
                if (!AppPaths.IsPathInsideDir(fullSnap, txDir) || !File.Exists(fullSnap))
                    throw new FileNotFoundException("快照文件缺失或非法：" + fullSnap);

                byte[] snapBytes = File.ReadAllBytes(fullSnap);
                if (entry.ByteLength > 0 && snapBytes.Length != entry.ByteLength)
                    throw new InvalidDataException("快照文件长度校验失败：" + entry.Key);
                if (!string.IsNullOrEmpty(entry.Sha256) &&
                    !string.Equals(Sha256Hex(snapBytes), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("快照文件 SHA-256 校验失败：" + entry.Key);

                bool existed = File.Exists(trustedTarget);
                byte[] preBytes = existed ? File.ReadAllBytes(trustedTarget) : null;
                steps.Add(new RestoreStep {
                    Key = entry.Key,
                    TargetPath = trustedTarget,
                    TargetNewBytes = snapBytes,
                    OriginallyExisted = existed,
                    PreRestoreBytes = preBytes
                });
            }

            string safetyDir = Path.Combine(ScopeRoot(scope), "pre-restore", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(safetyDir);
            foreach (var st in steps) {
                if (st.OriginallyExisted && st.PreRestoreBytes != null)
                    File.WriteAllBytes(Path.Combine(safetyDir, st.Key), st.PreRestoreBytes);
            }

            // M-R09: Intermediate state "restoring" -> only mark "restored" & archive after all files succeed; restore "committed" on rollback
            manifest.State = "restoring";
            SameVolumeAtomicReplace(mf, new UTF8Encoding(false).GetBytes(js.Serialize(manifest)));

            var applied = new Stack<RestoreStep>();
            try {
                foreach (var st in steps) {
                    bool replaced = false;
                    try {
                        SameVolumeAtomicReplace(st.TargetPath, st.TargetNewBytes, out replaced);
                    } catch {
                        if (replaced) applied.Push(st); // H-R06
                        throw;
                    }
                    applied.Push(st);
                }
                manifest.State = "restored";
                SameVolumeAtomicReplace(mf, new UTF8Encoding(false).GetBytes(js.Serialize(manifest)));
            } catch (Exception ex) {
                var rbErrs = new List<string>();
                while (applied.Count > 0) {
                    var item = applied.Pop();
                    try {
                        if (item.OriginallyExisted) SameVolumeAtomicReplace(item.TargetPath, item.PreRestoreBytes);
                        else if (File.Exists(item.TargetPath)) File.Delete(item.TargetPath);
                    } catch (Exception rex) { rbErrs.Add(item.Key + ": " + rex.Message); }
                }
                manifest.State = "committed"; // M-R09: revert state so user can retry cleanly!
                try { SameVolumeAtomicReplace(mf, new UTF8Encoding(false).GetBytes(js.Serialize(manifest))); } catch { }
                string suffix = rbErrs.Count == 0
                    ? "已撤回本次还原并恢复快照可用状态。"
                    : "警告：撤回部分失败（" + string.Join("; ", rbErrs) + "），快照已保留。";
                throw new Exception("还原失败：" + ex.Message + "（" + suffix + "）", ex);
            }

            // Archive separately after files & state are cleanly committed (M-R09: archive failure does not undo successful restore!)
            try {
                string doneDir = Path.Combine(ScopeRoot(scope), "restored");
                Directory.CreateDirectory(doneDir);
                string archived = Path.Combine(doneDir, Path.GetFileName(txDir));
                if (Directory.Exists(archived)) Directory.Delete(archived, true);
                Directory.Move(txDir, archived);
            } catch { }
            return steps.Count;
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
                    } catch {
                        // Leave replaced = true so caller knows outer rollback is still required! (H-R06)
                    }
                }
                throw;
            } finally {
                if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { } }
                if (!replaced && File.Exists(localBak)) { try { File.Delete(localBak); } catch { } }
            }
        }
    }
}
