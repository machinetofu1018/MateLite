using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MateLite.Core {
    public sealed class GameModeBackup {
        public bool AutoExisted;
        public int AutoValue;
        public bool AllowExisted;
        public int AllowValue;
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

        public static bool ReadGameMode() {
            bool known;
            return ReadGameMode(out known);
        }

        public static bool ReadGameMode(out bool known) {
            known = false;
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(GameBarKey)) {
                    if (key == null) { known = true; return true; }
                    object val = key.GetValue("AutoGameModeEnabled");
                    known = true;
                    if (val == null) return true;
                    return Convert.ToInt32(val) != 0;
                }
            } catch {
                known = false;
                return false;
            }
        }

        public static GameModeBackup CaptureGameModeState() {
            var b = new GameModeBackup();
            using (var key = Registry.CurrentUser.OpenSubKey(GameBarKey)) {
                if (key != null) {
                    object v1 = key.GetValue("AutoGameModeEnabled");
                    if (v1 != null) { b.AutoExisted = true; b.AutoValue = Convert.ToInt32(v1); }
                    object v2 = key.GetValue("AllowAutoGameMode");
                    if (v2 != null) { b.AllowExisted = true; b.AllowValue = Convert.ToInt32(v2); }
                }
            }
            return b;
        }

        /// <summary>
        /// Writes both GameMode values atomically with immediate rollback of the first value if the second fails (fixes 高-08).
        /// </summary>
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
                // Verify both values read back as expected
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

        public static void ApplyGameModeStateVerified(GameModeBackup snap) {
            if (snap == null) return;
            using (var key = Registry.CurrentUser.CreateSubKey(GameBarKey)) {
                if (key == null) throw new Exception("无法打开 GameBar 注册表项进行还原。");
                if (snap.AutoExisted) key.SetValue("AutoGameModeEnabled", snap.AutoValue, RegistryValueKind.DWord);
                else key.DeleteValue("AutoGameModeEnabled", false);

                if (snap.AllowExisted) key.SetValue("AllowAutoGameMode", snap.AllowValue, RegistryValueKind.DWord);
                else key.DeleteValue("AllowAutoGameMode", false);
            }
            var verify = CaptureGameModeState();
            if (verify.AutoExisted != snap.AutoExisted || (snap.AutoExisted && verify.AutoValue != snap.AutoValue) ||
                verify.AllowExisted != snap.AllowExisted || (snap.AllowExisted && verify.AllowValue != snap.AllowValue)) {
                throw new IOException("游戏模式注册表还原后回读验证失败。");
            }
        }

        public static bool RestoreGameModeBackup() {
            if (!File.Exists(GameModeBackupFile)) return false;
            var snap = new JavaScriptSerializer().Deserialize<GameModeBackup>(File.ReadAllText(GameModeBackupFile, Encoding.UTF8));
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
                    if (latest != null) {
                        string txt = File.ReadAllText(latest.FullName);
                        if (txt.Contains("Hardware-Accelerated GPU Scheduling enabled")) return "已开启（由系统日志确认）";
                    }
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

        static string ReadObsBaseline() {
            try {
                string profRoot = Path.Combine(AppPaths.ObsAppData, @"basic\profiles");
                if (!Directory.Exists(profRoot)) return "未检测到 OBS 配置";
                string activeDir = null;
                string globalIni = Path.Combine(AppPaths.ObsAppData, "global.ini");
                if (File.Exists(globalIni)) {
                    string g = File.ReadAllText(globalIni, Encoding.UTF8);
                    string profDirName = MatchIni(g, "ProfileDir");
                    if (!string.IsNullOrEmpty(profDirName)) {
                        string candidate = Path.Combine(profRoot, profDirName);
                        if (Directory.Exists(candidate)) activeDir = candidate;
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
                string cx = MatchIni(raw, "OutputCX"), cy = MatchIni(raw, "OutputCY");
                string fps = MatchIni(raw, "FPSCommon"), bitrate = MatchIni(raw, "VBitrate"), preset = MatchIni(raw, "NVENCPreset2");
                string res = (!string.IsNullOrEmpty(cx) && !string.IsNullOrEmpty(cy)) ? (cx + "×" + cy) : "未知";
                return string.Format("OBS 活动配置[{0}]：{1} · {2} · {3} · NVENC {4}",
                    profName, res,
                    string.IsNullOrEmpty(fps) ? "帧率未知" : fps + " FPS",
                    string.IsNullOrEmpty(bitrate) ? "码率未知" : bitrate + " kbps",
                    string.IsNullOrEmpty(preset) ? "未知" : preset);
            } catch { return "读取 OBS 配置失败"; }
        }

        static string MatchIni(string raw, string key) {
            var m = Regex.Match(raw, "^" + Regex.Escape(key) + "=(.*)$", RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }
    }
}
