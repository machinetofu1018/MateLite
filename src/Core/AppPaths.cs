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
        public bool EnableVtsSpout = false;
    }

    public static class AppPaths {
        public static readonly string LocalRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MateLite", "v2");

        public static readonly string ConfigFile = Path.Combine(LocalRoot, "config.json");
        public static readonly string BackupRoot = Path.Combine(LocalRoot, "Backups");
        public static readonly string BenchmarkRoot = Path.Combine(LocalRoot, "Benchmarks");
        public static readonly string LogFile = Path.Combine(LocalRoot, "matelite.log");

        public static readonly string MateAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "webcast_mate");

        public static readonly string ObsAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "obs-studio");

        public static string SelfExe {
            get { return Process.GetCurrentProcess().MainModule.FileName; }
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

        /// <summary>
        /// Dynamically discovers Douyin Live Companion install folder without hardcoding version numbers.
        /// </summary>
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
            // Fallback: inspect running process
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
                        if (Directory.Exists(dir)) {
                            versionDir = dir;
                            return ver;
                        }
                    }
                }
                // Fallback: pick latest version-like folder
                var dirs = Directory.GetDirectories(root)
                    .Select(d => Path.GetFileName(d))
                    .Where(n => Regex.IsMatch(n, @"^\d+\.\d+"))
                    .OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (dirs.Length > 0) {
                    versionDir = Path.Combine(root, dirs[0]);
                    return dirs[0];
                }
            } catch { }
            return "";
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

        /// <summary>
        /// Dynamically discovers VTube Studio StreamingAssets folder across Steam libraries.
        /// </summary>
        public static string FindVtsStreamingAssets() {
            var steamRoots = new List<string> {
                @"C:\Program Files (x86)\Steam",
                @"C:\Program Files\Steam",
                @"D:\Steam",
                @"E:\Steam"
            };
            // Parse Steam libraryfolders.vdf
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

    /// <summary>
    /// Byte-exact transactional backup and restore store for configuration files.
    /// </summary>
    public static class BackupStore {
        public static string OriginalPath(string scope, string key) {
            return Path.Combine(AppPaths.BackupRoot, scope, "original", key);
        }

        public static bool HasOriginal(string scope, string key) {
            return File.Exists(OriginalPath(scope, key));
        }

        public static bool HasAnyBackup(string scope) {
            string dir = Path.Combine(AppPaths.BackupRoot, scope, "original");
            return Directory.Exists(dir) && Directory.GetFiles(dir).Length > 0;
        }

        public static void EnsureOriginalBackup(string scope, string key, string sourceFile) {
            if (!File.Exists(sourceFile)) return;
            string dest = OriginalPath(scope, key);
            if (File.Exists(dest)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(sourceFile, dest, false);
        }

        public static void AtomicWriteUtf8(string scope, string key, string targetFile, string content) {
            EnsureOriginalBackup(scope, key, targetFile);
            string histDir = Path.Combine(AppPaths.BackupRoot, scope, "history");
            Directory.CreateDirectory(histDir);
            string histFile = Path.Combine(histDir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + key);
            string tmp = targetFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                byte[] bytes = new UTF8Encoding(false).GetBytes(content);
                File.WriteAllBytes(tmp, bytes);
                if (File.Exists(targetFile)) {
                    File.Replace(tmp, targetFile, histFile);
                } else {
                    File.Move(tmp, targetFile);
                }
            } finally {
                if (File.Exists(tmp)) {
                    try { File.Delete(tmp); } catch { }
                }
            }
        }

        public static bool RestoreOriginal(string scope, string key, string targetFile) {
            string orig = OriginalPath(scope, key);
            if (!File.Exists(orig)) return false;
            string tmp = targetFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.Copy(orig, tmp, true);
                if (File.Exists(targetFile)) {
                    File.Replace(tmp, targetFile, null);
                } else {
                    File.Move(tmp, targetFile);
                }
                return true;
            } finally {
                if (File.Exists(tmp)) {
                    try { File.Delete(tmp); } catch { }
                }
            }
        }
    }
}
