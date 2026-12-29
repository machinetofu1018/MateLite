using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

        // Companion static optimization options
        public bool OptimizeNvencPreset = true;
        public bool DisableEffectComposer = true;
        public bool DisableAiAndGifts = true;
        public bool AlignCapture60 = true;

        // VTS static optimization options
        public bool DisableVtsGpuPriority = true;
        public bool DownscaleVtsWebcam = true;
        public string TargetWebcamRes = "1280 x 720";
        public bool LimitVtsWindow720p = true;
        public bool CompressVtsMask64 = true;
        public bool DisableUnusedVtsMicRecord = true;
        public bool ManageVtsSpout = false;
        public bool EnableVtsSpout = false;
    }

    public static class AppPaths {
        static string rootOverride;

        public static string LocalRoot {
            get {
                return rootOverride ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MateLite", "v2");
            }
        }

        public static string ConfigFile { get { return Path.Combine(LocalRoot, "config.json"); } }
        public static string BackupRoot { get { return Path.Combine(LocalRoot, "Backups"); } }
        public static string BenchmarkRoot { get { return Path.Combine(LocalRoot, "Benchmarks"); } }
        public static string RecoveryLedgerFile { get { return Path.Combine(LocalRoot, "active-isolation.json"); } }

        public static readonly string MateAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "webcast_mate");

        public static readonly string ObsAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "obs-studio");

        public static string SelfExe {
            get { return Process.GetCurrentProcess().MainModule.FileName; }
        }

        /// <summary>
        /// Isolates all storage/backup/ledger paths for automated tests (fixes H-01).
        /// </summary>
        public static void SetTestRoot(string isolatedRoot) {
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
            var js = new JavaScriptSerializer();
            File.WriteAllText(ConfigFile, js.Serialize(cfg), Encoding.UTF8);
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

        /// <summary>
        /// Dynamically discovers active version dir with numeric version sorting and exe verification (fixes L-01).
        /// </summary>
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
                    if (TryParseNumericVersion(name, out v)) {
                        parsed.Add(Tuple.Create(v, name, d));
                    }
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
            string spout = Path.Combine(verDir, @"resources\app\app.content\node_modules\@byted\mediasdk-client\lib\Plugins\SpoutPlugin.dll");
            return File.Exists(spout);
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
                        if (!steamRoots.Contains(lib, StringComparer.OrdinalIgnoreCase))
                            steamRoots.Add(lib);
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
        public string TransactionId = "";
        public string CreatedAt = "";
        public string Scope = "";
        public string SourceRoot = "";
        public List<BackupEntry> Files = new List<BackupEntry>();
    }

    public sealed class BackupEntry {
        public string Key = "";
        public string TargetPath = "";
        public string SnapshotFile = "";
    }

    public sealed class PlannedFileWrite {
        public string Key = "";
        public string TargetPath = "";
        public byte[] NewBytes;
        public byte[] OriginalBytes;
    }

    /// <summary>
    /// Same-volume atomic file replacement + per-transaction snapshot backup & full rollback (fixes H-01, H-05, H-06, M-11).
    /// </summary>
    public static class BackupStore {
        public static string ScopeRoot(string scope) {
            return Path.Combine(AppPaths.BackupRoot, scope);
        }

        public static string SnapshotsDir(string scope) {
            return Path.Combine(ScopeRoot(scope), "snapshots");
        }

        public static string InitialDir(string scope) {
            return Path.Combine(ScopeRoot(scope), "initial");
        }

        public static bool HasAnySnapshot(string scope) {
            string dir = SnapshotsDir(scope);
            return Directory.Exists(dir) && Directory.GetDirectories(dir).Length > 0;
        }

        /// <summary>
        /// Performs a cross-file atomic transaction: saves per-transaction snapshots (and permanent initial backup if absent),
        /// writes all files using same-volume File.Replace, and rolls back every modified file in reverse order on any error.
        /// </summary>
        public static string CommitBatch(string scope, string sourceRoot, List<PlannedFileWrite> writes) {
            if (writes == null || writes.Count == 0) return "";
            string txId = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            string txDir = Path.Combine(SnapshotsDir(scope), txId);
            string initDir = InitialDir(scope);
            Directory.CreateDirectory(txDir);
            Directory.CreateDirectory(initDir);

            var manifest = new BackupManifest {
                TransactionId = txId,
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Scope = scope,
                SourceRoot = sourceRoot ?? ""
            };

            // Stage 1: Persist byte-exact snapshots BEFORE modifying any target file
            foreach (var w in writes) {
                if (!File.Exists(w.TargetPath))
                    throw new FileNotFoundException("目标配置文件不存在：" + w.TargetPath);
                w.OriginalBytes = File.ReadAllBytes(w.TargetPath);
                string snapPath = Path.Combine(txDir, w.Key);
                File.WriteAllBytes(snapPath, w.OriginalBytes);

                string initPath = Path.Combine(initDir, w.Key);
                if (!File.Exists(initPath)) File.WriteAllBytes(initPath, w.OriginalBytes);

                manifest.Files.Add(new BackupEntry {
                    Key = w.Key,
                    TargetPath = w.TargetPath,
                    SnapshotFile = snapPath
                });
            }

            // Stage 2: Same-volume atomic replace for each file with reverse rollback on failure
            var committed = new Stack<PlannedFileWrite>();
            try {
                foreach (var w in writes) {
                    SameVolumeAtomicReplace(w.TargetPath, w.NewBytes);
                    committed.Push(w);
                }
                var js = new JavaScriptSerializer();
                File.WriteAllText(Path.Combine(txDir, "manifest.json"), js.Serialize(manifest), new UTF8Encoding(false));
                return txId;
            } catch (Exception ex) {
                var rollbackErrors = new List<string>();
                while (committed.Count > 0) {
                    var done = committed.Pop();
                    try {
                        SameVolumeAtomicReplace(done.TargetPath, done.OriginalBytes);
                    } catch (Exception rex) {
                        rollbackErrors.Add(done.Key + ": " + rex.Message);
                    }
                }
                try { Directory.Delete(txDir, true); } catch { }
                string extra = rollbackErrors.Count == 0
                    ? "已自动回滚本批次全部更改。"
                    : "回滚部分失败：" + string.Join("; ", rollbackErrors);
                throw new Exception(ex.Message + "（" + extra + "）", ex);
            }
        }

        /// <summary>
        /// Restores the latest transaction snapshot (preserving later user edits made prior to the latest apply,
        /// and saving a pre-restore safety snapshot before overwriting).
        /// </summary>
        public static int RestoreLatestSnapshot(string scope, string expectedSourceRoot) {
            string dir = SnapshotsDir(scope);
            if (!Directory.Exists(dir)) return 0;
            var js = new JavaScriptSerializer();
            var manifests = new List<Tuple<string, BackupManifest>>();
            foreach (var sub in Directory.GetDirectories(dir).OrderByDescending(x => x)) {
                string mf = Path.Combine(sub, "manifest.json");
                if (!File.Exists(mf)) continue;
                try {
                    var m = js.Deserialize<BackupManifest>(File.ReadAllText(mf, Encoding.UTF8));
                    if (m != null && m.Files != null && m.Files.Count > 0) {
                        if (string.IsNullOrEmpty(expectedSourceRoot) ||
                            string.Equals(m.SourceRoot, expectedSourceRoot, StringComparison.OrdinalIgnoreCase)) {
                            manifests.Add(Tuple.Create(sub, m));
                        }
                    }
                } catch { }
            }
            if (manifests.Count == 0) return 0;

            var latestDir = manifests[0].Item1;
            var latest = manifests[0].Item2;

            // Create pre-restore safety snapshot before overwriting current files
            string safetyDir = Path.Combine(ScopeRoot(scope), "pre-restore", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(safetyDir);
            var staged = new List<PlannedFileWrite>();
            foreach (var entry in latest.Files) {
                if (!File.Exists(entry.SnapshotFile))
                    throw new FileNotFoundException("快照文件缺失：" + entry.SnapshotFile);
                byte[] snapBytes = File.ReadAllBytes(entry.SnapshotFile);
                byte[] curBytes = File.Exists(entry.TargetPath) ? File.ReadAllBytes(entry.TargetPath) : null;
                if (curBytes != null) File.WriteAllBytes(Path.Combine(safetyDir, entry.Key), curBytes);
                staged.Add(new PlannedFileWrite {
                    Key = entry.Key,
                    TargetPath = entry.TargetPath,
                    NewBytes = snapBytes,
                    OriginalBytes = curBytes
                });
            }

            var restored = new Stack<PlannedFileWrite>();
            try {
                foreach (var w in staged) {
                    SameVolumeAtomicReplace(w.TargetPath, w.NewBytes);
                    restored.Push(w);
                }
                // Archive consumed snapshot so consecutive restores walk backward cleanly
                string doneDir = Path.Combine(ScopeRoot(scope), "restored");
                Directory.CreateDirectory(doneDir);
                string archived = Path.Combine(doneDir, Path.GetFileName(latestDir));
                if (Directory.Exists(archived)) Directory.Delete(archived, true);
                Directory.Move(latestDir, archived);
                return staged.Count;
            } catch (Exception ex) {
                while (restored.Count > 0) {
                    var item = restored.Pop();
                    try {
                        if (item.OriginalBytes != null) SameVolumeAtomicReplace(item.TargetPath, item.OriginalBytes);
                    } catch { }
                }
                throw new Exception("还原失败并已撤回：" + ex.Message, ex);
            }
        }

        /// <summary>
        /// Replaces targetFile using temp + backup files strictly in targetFile's own directory (same volume, fixes M-11).
        /// </summary>
        public static void SameVolumeAtomicReplace(string targetFile, byte[] data) {
            string dir = Path.GetDirectoryName(targetFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string id = Guid.NewGuid().ToString("N");
            string tmp = targetFile + "." + id + ".tmp";
            string localBak = targetFile + "." + id + ".bak";
            try {
                File.WriteAllBytes(tmp, data);
                if (File.Exists(targetFile)) {
                    File.Replace(tmp, targetFile, localBak);
                    try { if (File.Exists(localBak)) File.Delete(localBak); } catch { }
                } else {
                    File.Move(tmp, targetFile);
                }
                byte[] verify = File.ReadAllBytes(targetFile);
                if (!verify.SequenceEqual(data)) throw new IOException("写入后字节校验不一致：" + targetFile);
            } finally {
                if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { } }
                if (File.Exists(localBak)) { try { File.Delete(localBak); } catch { } }
            }
        }
    }
}
