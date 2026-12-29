using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MateLite.Core {
    /// <summary>
    /// Strict schema backup for Windows Game Mode registry values (SchemaVersion defaults to 0 so empty {} fails validation, fixes 高-07).
    /// </summary>
    public sealed class GameModeBackup {
        public int SchemaVersion = 0;
        public bool AutoExisted;
        public int AutoValue;
        public int AutoKind = (int)RegistryValueKind.DWord;
        public bool AllowExisted;
        public int AllowValue;
        public int AllowKind = (int)RegistryValueKind.DWord;
    }

    public sealed class VtsRegEntry {
        public string Name = "";
        public bool Existed;
        public int Value;
        public int Kind = (int)RegistryValueKind.DWord;
    }

    /// <summary>
    /// Backup for Unity PlayerPrefs fullscreen/resolution registry values under HKCU\Software\Denchi\VTube Studio.
    /// </summary>
    public sealed class VtsWindowBackup {
        public int SchemaVersion = 0;
        public List<VtsRegEntry> Entries = new List<VtsRegEntry>();
    }

    public sealed class VtsUnityWindowInfo {
        public bool Found;
        public int FullscreenMode = -1; // 0/1 = Fullscreen, 3 = Windowed
        public int Width = -1;
        public int Height = -1;
        public string Summary {
            get {
                if (!Found) return "未检测到 Unity 窗口注册表";
                string mode = FullscreenMode == 3 ? "窗口化" : (FullscreenMode == 0 || FullscreenMode == 1 ? "全屏" : "模式 " + FullscreenMode);
                return string.Format("{0} ({1}×{2})", mode, Width > 0 ? Width.ToString() : "?", Height > 0 ? Height.ToString() : "?");
            }
        }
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
        const string VtsUnityKey = @"Software\Denchi\VTube Studio";
        static string GameModeBackupFile { get { return Path.Combine(AppPaths.BackupRoot, "system", "gamemode-backup.json"); } }
        static string VtsWindowBackupFile { get { return Path.Combine(AppPaths.BackupRoot, "vts", "unity-window-backup.json"); } }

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

        /// <summary>
        /// Strict raw JSON validation for GameModeBackup before restoring registry (fixes 高-07).
        /// Rejects empty {}, missing SchemaVersion, missing Existed flags, or invalid RegistryValueKind.
        /// </summary>
        public static GameModeBackup ParseAndValidateGameModeBackup(string rawJson) {
            var js = new JavaScriptSerializer();
            var d = js.Deserialize<Dictionary<string, object>>(rawJson);
            if (d == null) throw new InvalidDataException("游戏模式备份不是有效 JSON 对象。");
            string[] required = { "SchemaVersion", "AutoExisted", "AutoValue", "AutoKind", "AllowExisted", "AllowValue", "AllowKind" };
            foreach (var k in required) {
                if (!d.ContainsKey(k) || d[k] == null) throw new InvalidDataException("游戏模式备份缺少必填字段：" + k);
            }
            if (!(d["AutoExisted"] is bool) || !(d["AllowExisted"] is bool))
                throw new InvalidDataException("游戏模式备份存在标记类型错误。");
            int ver = Convert.ToInt32(d["SchemaVersion"]);
            if (ver != 1) throw new InvalidDataException("不支持的游戏模式备份版本：" + ver);
            int k1 = Convert.ToInt32(d["AutoKind"]), k2 = Convert.ToInt32(d["AllowKind"]);
            if (!Enum.IsDefined(typeof(RegistryValueKind), k1) || !Enum.IsDefined(typeof(RegistryValueKind), k2))
                throw new InvalidDataException("游戏模式备份包含无效注册表类型。");
            return new GameModeBackup {
                SchemaVersion = ver,
                AutoExisted = (bool)d["AutoExisted"],
                AutoValue = Convert.ToInt32(d["AutoValue"]),
                AutoKind = k1,
                AllowExisted = (bool)d["AllowExisted"],
                AllowValue = Convert.ToInt32(d["AllowValue"]),
                AllowKind = k2
            };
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
                    catch (Exception rex) { throw new Exception("写入游戏模式失败且自动回滚失败：" + ex.Message + " / " + rex.Message, ex); }
                }
                throw;
            }
        }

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
            var snap = ParseAndValidateGameModeBackup(raw);
            ApplyGameModeStateVerified(snap);
            File.Delete(GameModeBackupFile);
            return true;
        }

        // === Unity VTube Studio Fullscreen / Windowed 720p Registry Management (New in 0.6.4!) ===

        public static VtsUnityWindowInfo InspectVtsUnityWindow() {
            var info = new VtsUnityWindowInfo();
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(VtsUnityKey)) {
                    if (key == null) return info;
                    foreach (string name in key.GetValueNames()) {
                        if (name.StartsWith("Screenmanager Fullscreen mode_h", StringComparison.OrdinalIgnoreCase)) {
                            info.FullscreenMode = Convert.ToInt32(key.GetValue(name));
                            info.Found = true;
                        } else if (name.StartsWith("Screenmanager Resolution Width_h", StringComparison.OrdinalIgnoreCase)) {
                            info.Width = Convert.ToInt32(key.GetValue(name));
                            info.Found = true;
                        } else if (name.StartsWith("Screenmanager Resolution Height_h", StringComparison.OrdinalIgnoreCase)) {
                            info.Height = Convert.ToInt32(key.GetValue(name));
                            info.Found = true;
                        }
                    }
                }
            } catch { }
            return info;
        }

        public static VtsWindowBackup CaptureVtsUnityWindowState() {
            var backup = new VtsWindowBackup { SchemaVersion = 1 };
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(VtsUnityKey)) {
                    if (key == null) return backup;
                    string[] prefixes = {
                        "Screenmanager Fullscreen mode_h",
                        "Screenmanager Resolution Width_h",
                        "Screenmanager Resolution Height_h",
                        "Screenmanager Resolution Use Native_h"
                    };
                    foreach (string name in key.GetValueNames()) {
                        if (!prefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;
                        object val = key.GetValue(name);
                        if (val == null) continue;
                        backup.Entries.Add(new VtsRegEntry {
                            Name = name,
                            Existed = true,
                            Value = Convert.ToInt32(val),
                            Kind = (int)key.GetValueKind(name)
                        });
                    }
                }
            } catch { }
            return backup;
        }

        /// <summary>
        /// Sets Unity VTS PlayerPrefs registry to Windowed (mode=3) 1280x720 with backup & read-back verification.
        /// Returns true if any registry value was changed.
        /// </summary>
        public static bool ApplyVtsUnityWindow720p(bool recordStandaloneBackup, out VtsWindowBackup originalBackup) {
            originalBackup = CaptureVtsUnityWindowState();
            if (originalBackup.Entries.Count == 0) return false;

            var desired = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            bool anyDiff = false;
            foreach (var e in originalBackup.Entries) {
                int target = e.Value;
                if (e.Name.StartsWith("Screenmanager Fullscreen mode_h", StringComparison.OrdinalIgnoreCase)) target = 3; // Windowed
                else if (e.Name.StartsWith("Screenmanager Resolution Width_h", StringComparison.OrdinalIgnoreCase)) target = Math.Min(e.Value, 1280);
                else if (e.Name.StartsWith("Screenmanager Resolution Height_h", StringComparison.OrdinalIgnoreCase)) target = Math.Min(e.Value, 720);
                else if (e.Name.StartsWith("Screenmanager Resolution Use Native_h", StringComparison.OrdinalIgnoreCase)) target = 0;
                desired[e.Name] = target;
                if (target != e.Value) anyDiff = true;
            }
            if (!anyDiff) return false;

            if (recordStandaloneBackup && !File.Exists(VtsWindowBackupFile)) {
                Directory.CreateDirectory(Path.GetDirectoryName(VtsWindowBackupFile));
                BackupStore.SameVolumeAtomicReplace(VtsWindowBackupFile,
                    new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(originalBackup)));
            }

            try {
                using (var key = Registry.CurrentUser.CreateSubKey(VtsUnityKey)) {
                    if (key == null) throw new Exception("无法访问 VTube Studio Unity 注册表项。");
                    foreach (var kv in desired) {
                        key.SetValue(kv.Key, kv.Value, RegistryValueKind.DWord);
                    }
                }
                var verify = InspectVtsUnityWindow();
                if (verify.FullscreenMode != 3 || verify.Width > 1280 || verify.Height > 720)
                    throw new IOException("VTS Unity 窗口注册表回读验证失败。");
                return true;
            } catch {
                try { RestoreVtsUnityWindowState(originalBackup); } catch { }
                throw;
            }
        }

        public static void RestoreVtsUnityWindowState(VtsWindowBackup snap) {
            if (snap == null || snap.SchemaVersion != 1 || snap.Entries == null)
                throw new InvalidDataException("VTS Unity 窗口备份结构无效。");
            using (var key = Registry.CurrentUser.CreateSubKey(VtsUnityKey)) {
                if (key == null) throw new Exception("无法打开 VTS Unity 注册表项进行还原。");
                foreach (var e in snap.Entries) {
                    if (string.IsNullOrEmpty(e.Name)) continue;
                    if (e.Existed) key.SetValue(e.Name, e.Value, (RegistryValueKind)e.Kind);
                    else key.DeleteValue(e.Name, false);
                }
            }
        }

        public static bool RestoreVtsUnityWindowBackup() {
            if (!File.Exists(VtsWindowBackupFile)) return false;
            var snap = new JavaScriptSerializer().Deserialize<VtsWindowBackup>(File.ReadAllText(VtsWindowBackupFile, Encoding.UTF8));
            RestoreVtsUnityWindowState(snap);
            File.Delete(VtsWindowBackupFile);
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
                string cx = ReadIniSectionKey(raw, "Video", "OutputCX"), cy = ReadIniSectionKey(raw, "Video", "OutputCY");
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
                if (eq > 0 && string.Equals(line.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase))
                    return line.Substring(eq + 1).Trim();
            }
            return "";
        }
    }
}
