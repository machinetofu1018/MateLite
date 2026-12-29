using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MateLite.Core {
    public sealed class GameModeBackup {
        public int SchemaVersion = 1;
        public bool AutoExisted;
        public int AutoValue;
        public int AutoKind = (int)RegistryValueKind.DWord;
        public bool AllowExisted;
        public int AllowValue;
        public int AllowKind = (int)RegistryValueKind.DWord;
    }

    public sealed class SystemHealthReport {
        public bool GameModeOn;
        public bool GameModeKnown;
        public string HagsState = "未知";
        public string GameDvrState = "未知";
        public string PowerPlan = "未知";
        public string ObsBaseline = "未检测到 OBS 配置";
        public bool MateSpoutAvailable;
        public string MateVersion = "";
    }

    public static class SystemTuner {
        const string GameBarKey = @"Software\Microsoft\GameBar";
        static string GameModeBackupFile { get { return Path.Combine(AppPaths.BackupRoot, "system", "gamemode-backup.json"); } }

        public static SystemHealthReport Inspect() {
            var r = new SystemHealthReport();
            bool known;
            r.GameModeOn = ReadGameMode(out known);
            r.GameModeKnown = known;
            r.HagsState = ReadHags();
            r.GameDvrState = ReadGameDvrState();
            r.PowerPlan = ReadPowerPlan();
            r.ObsBaseline = ReadObsBaseline();
            string verDir;
            r.MateVersion = AppPaths.FindMateActiveVersion(out verDir);
            r.MateSpoutAvailable = AppPaths.IsMateSpoutPluginPresent();
            return r;
        }

        public static bool ReadGameMode() { bool k; return ReadGameMode(out k); }

        public static bool ReadGameMode(out bool known) {
            known = false;
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(GameBarKey)) {
                    if (key == null) { known = true; return true; }
                    object val = key.GetValue("AutoGameModeEnabled");
                    known = true;
                    return val == null || Convert.ToInt32(val) != 0;
                }
            } catch { known = false; return false; }
        }

        public static GameModeBackup CaptureGameModeState() {
            var b = new GameModeBackup { SchemaVersion = 1 };
            using (var key = Registry.CurrentUser.OpenSubKey(GameBarKey)) {
                if (key != null) {
                    object v1 = key.GetValue("AutoGameModeEnabled");
                    if (v1 != null) {
                        b.AutoExisted = true;
                        b.AutoValue = Convert.ToInt32(v1);
                        b.AutoKind = (int)key.GetValueKind("AutoGameModeEnabled");
                    }
                    object v2 = key.GetValue("AllowAutoGameMode");
                    if (v2 != null) {
                        b.AllowExisted = true;
                        b.AllowValue = Convert.ToInt32(v2);
                        b.AllowKind = (int)key.GetValueKind("AllowAutoGameMode");
                    }
                }
            }
            return b;
        }

        public static GameModeBackup SetGameMode(bool enabled, bool recordStandaloneBackup = true) {
            var original = CaptureGameModeState();
            if (recordStandaloneBackup && !File.Exists(GameModeBackupFile)) {
                Directory.CreateDirectory(Path.GetDirectoryName(GameModeBackupFile));
                BackupStore.SameVolumeAtomicReplace(GameModeBackupFile,
                    new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(original)));
            }

            int target = enabled ? 1 : 0;
            bool firstWritten = false;
            try {
                using (var key = Registry.CurrentUser.CreateSubKey(GameBarKey)) {
                    if (key == null) throw new Exception("无法访问 GameBar 注册表项。");
                    key.SetValue("AutoGameModeEnabled", target, RegistryValueKind.DWord);
                    firstWritten = true;
                    key.SetValue("AllowAutoGameMode", target, RegistryValueKind.DWord);
                }
                var after = CaptureGameModeState();
                if (!after.AutoExisted || after.AutoValue != target || !after.AllowExisted || after.AllowValue != target)
                    throw new IOException("游戏模式注册表回读验证不一致。");
                return original;
            } catch (Exception ex) {
                if (firstWritten) {
                    try { ApplyGameModeStateVerified(original); }
                    catch (Exception rex) {
                        throw new Exception("写入游戏模式失败且自动回滚失败：" + ex.Message + " / " + rex.Message, ex);
                    }
                }
                throw;
            }
        }

        /// <summary>
        /// Validates schema, preserves original RegistryValueKind, and rolls back first value if second fails (fixes M-R11).
        /// </summary>
        public static void ApplyGameModeStateVerified(GameModeBackup snap) {
            if (snap == null || snap.SchemaVersion != 1)
                throw new InvalidDataException("游戏模式备份结构无效或版本缺失，已拒绝还原。");

            var preRestore = CaptureGameModeState();
            bool firstRestored = false;
            try {
                using (var key = Registry.CurrentUser.CreateSubKey(GameBarKey)) {
                    if (key == null) throw new Exception("无法打开 GameBar 注册表项进行还原。");
                    if (snap.AutoExisted) key.SetValue("AutoGameModeEnabled", snap.AutoValue, (RegistryValueKind)snap.AutoKind);
                    else key.DeleteValue("AutoGameModeEnabled", false);
                    firstRestored = true;

                    if (snap.AllowExisted) key.SetValue("AllowAutoGameMode", snap.AllowValue, (RegistryValueKind)snap.AllowKind);
                    else key.DeleteValue("AllowAutoGameMode", false);
                }
                var verify = CaptureGameModeState();
                if (verify.AutoExisted != snap.AutoExisted || (snap.AutoExisted && verify.AutoValue != snap.AutoValue) ||
                    verify.AllowExisted != snap.AllowExisted || (snap.AllowExisted && verify.AllowValue != snap.AllowValue)) {
                    throw new IOException("游戏模式注册表还原后回读验证失败。");
                }
            } catch {
                if (firstRestored) {
                    try {
                        using (var key = Registry.CurrentUser.CreateSubKey(GameBarKey)) {
                            if (key != null) {
                                if (preRestore.AutoExisted) key.SetValue("AutoGameModeEnabled", preRestore.AutoValue, (RegistryValueKind)preRestore.AutoKind);
                                else key.DeleteValue("AutoGameModeEnabled", false);
                            }
                        }
                    } catch { }
                }
                throw;
            }
        }

        public static bool RestoreGameModeBackup() {
            if (!File.Exists(GameModeBackupFile)) return false;
            string raw = File.ReadAllText(GameModeBackupFile, Encoding.UTF8);
            var snap = new JavaScriptSerializer().Deserialize<GameModeBackup>(raw);
            ApplyGameModeStateVerified(snap);
            File.Delete(GameModeBackupFile);
            return true;
        }

        static string ReadHags() {
            try {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers")) {
                    if (key != null) {
                        object v = key.GetValue("HwSchMode");
                        if (v != null) {
                            int n = Convert.ToInt32(v);
                            if (n == 2) return "已开启（HwSchMode=2）";
                            if (n == 1) return "已关闭（HwSchMode=1）";
                        }
                    }
                }
            } catch { }
            try {
                string logDir = Path.Combine(AppPaths.ObsAppData, "logs");
                if (Directory.Exists(logDir)) {
                    var latest = new DirectoryInfo(logDir).GetFiles("*.txt").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                    if (latest != null && File.ReadAllText(latest.FullName).Contains("Hardware-Accelerated GPU Scheduling enabled"))
                        return "已开启（由系统日志确认）";
                }
            } catch { }
            return "未知（未在注册表显式配置）";
        }

        static string ReadGameDvrState() {
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\GameDVR")) {
                    if (key == null) return "未配置（系统默认）";
                    object v = key.GetValue("AppCaptureEnabled");
                    if (v == null) return "未配置（系统默认）";
                    return Convert.ToInt32(v) == 0 ? "已关闭" : "已开启";
                }
            } catch { return "查询失败"; }
        }

        static string ReadPowerPlan() {
            try {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes")) {
                    if (key != null) {
                        string guid = (key.GetValue("ActivePowerScheme") as string ?? "").ToLowerInvariant();
                        if (guid.Contains("381b4222")) return "平衡（Balanced）";
                        if (guid.Contains("8c5e7fda")) return "高性能（High Performance）";
                        if (guid.Contains("e9a42b02")) return "卓越性能（Ultimate）";
                        if (guid.Contains("a1841308")) return "节能（Power Saver）";
                        return string.IsNullOrEmpty(guid) ? "未知" : guid;
                    }
                }
            } catch { }
            return "未知";
        }

        /// <summary>
        /// Parses INI sections cleanly, distinguishes confirmed active vs inferred profile, and reads actual Output Mode (fixes L-R04).
        /// </summary>
        static string ReadObsBaseline() {
            try {
                string profRoot = Path.Combine(AppPaths.ObsAppData, @"basic\profiles");
                if (!Directory.Exists(profRoot)) return "未检测到 OBS 配置";

                string activeDir = null;
                bool confirmedActive = false;
                string globalIni = Path.Combine(AppPaths.ObsAppData, "global.ini");
                if (File.Exists(globalIni)) {
                    string profDirName = ReadIniSectionKey(File.ReadAllText(globalIni, Encoding.UTF8), "Basic", "ProfileDir");
                    if (!string.IsNullOrEmpty(profDirName)) {
                        string candidate = Path.Combine(profRoot, profDirName);
                        if (Directory.Exists(candidate)) { activeDir = candidate; confirmedActive = true; }
                    }
                }
                if (activeDir == null) {
                    activeDir = Directory.GetDirectories(profRoot)
                        .OrderByDescending(d => File.Exists(Path.Combine(d, "basic.ini")) ? File.GetLastWriteTimeUtc(Path.Combine(d, "basic.ini")) : DateTime.MinValue)
                        .FirstOrDefault();
                }
                if (activeDir == null) return "未检测到 OBS 配置文件";

                string ini = Path.Combine(activeDir, "basic.ini");
                if (!File.Exists(ini)) return "未检测到 OBS basic.ini";
                string raw = File.ReadAllText(ini, Encoding.UTF8);
                string profName = Path.GetFileName(activeDir);
                string cx = ReadIniSectionKey(raw, "Video", "OutputCX");
                string cy = ReadIniSectionKey(raw, "Video", "OutputCY");
                string fpsType = ReadIniSectionKey(raw, "Video", "FPSType");
                string fps = fpsType == "1" ? ReadIniSectionKey(raw, "Video", "FPSInt") : ReadIniSectionKey(raw, "Video", "FPSCommon");
                string outMode = ReadIniSectionKey(raw, "Output", "Mode");
                bool simple = string.IsNullOrEmpty(outMode) || string.Equals(outMode, "Simple", StringComparison.OrdinalIgnoreCase);
                string enc = simple ? ReadIniSectionKey(raw, "SimpleOutput", "StreamEncoder") : ReadIniSectionKey(raw, "AdvOut", "Encoder");
                string bitrate = simple ? ReadIniSectionKey(raw, "SimpleOutput", "VBitrate") : "见高级输出";
                string preset = simple ? ReadIniSectionKey(raw, "SimpleOutput", "NVENCPreset2") : "见高级输出";

                string res = (!string.IsNullOrEmpty(cx) && !string.IsNullOrEmpty(cy)) ? (cx + "×" + cy) : "未知";
                return string.Format("OBS {0}[{1}]：{2} · {3} · 编码器 {4} · 码率 {5} · 预设 {6}",
                    confirmedActive ? "活动配置" : "推测最近配置", profName, res,
                    string.IsNullOrEmpty(fps) ? "帧率未知" : fps + " FPS",
                    string.IsNullOrEmpty(enc) ? "未知" : enc,
                    string.IsNullOrEmpty(bitrate) ? "未知" : bitrate,
                    string.IsNullOrEmpty(preset) ? "未知" : preset);
            } catch { return "读取 OBS 配置失败"; }
        }

        static string ReadIniSectionKey(string raw, string section, string key) {
            bool inSection = false;
            foreach (string rawLine in raw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)) {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]")) {
                    inSection = string.Equals(line.Substring(1, line.Length - 2).Trim(), section, StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inSection) continue;
                int eq = line.IndexOf('=');
                if (eq > 0 && string.Equals(line.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase)) {
                    return line.Substring(eq + 1).Trim();
                }
            }
            return "";
        }
    }
}
