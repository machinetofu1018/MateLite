using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MateLite.Core {
    public sealed class SystemHealthReport {
        public bool GameModeOn;
        public string HagsState = "系统默认（Win11 通常为开启）";
        public bool GameDvrOff;
        public string PowerPlan = "未知";
        public string ObsBaseline = "未检测到 OBS 配置";
        public bool MateSpoutAvailable;
        public string MateVersion = "";
    }

    public static class SystemTuner {
        public static SystemHealthReport Inspect() {
            var r = new SystemHealthReport();
            r.GameModeOn = ReadGameMode();
            r.HagsState = ReadHags();
            r.GameDvrOff = ReadGameDvrOff();
            r.PowerPlan = ReadPowerPlan();
            r.ObsBaseline = ReadObsBaseline();
            string verDir;
            r.MateVersion = AppPaths.FindMateActiveVersion(out verDir);
            r.MateSpoutAvailable = AppPaths.IsMateSpoutPluginPresent();
            return r;
        }

        public static bool ReadGameMode() {
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar")) {
                    if (key == null) return true; // Windows default is On if unset
                    object val = key.GetValue("AutoGameModeEnabled");
                    if (val == null) return true;
                    return Convert.ToInt32(val) != 0;
                }
            } catch { return false; }
        }

        public static void SetGameMode(bool enabled) {
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\GameBar")) {
                if (key == null) throw new Exception("无法访问 GameBar 注册表项。");
                key.SetValue("AutoGameModeEnabled", enabled ? 1 : 0, RegistryValueKind.DWord);
                key.SetValue("AllowAutoGameMode", enabled ? 1 : 0, RegistryValueKind.DWord);
            }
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
            // Check OBS latest log hint if registry key is omitted on Win11
            try {
                string logDir = Path.Combine(AppPaths.ObsAppData, "logs");
                if (Directory.Exists(logDir)) {
                    var latest = new DirectoryInfo(logDir).GetFiles("*.txt").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                    if (latest != null) {
                        string txt = File.ReadAllText(latest.FullName);
                        if (txt.Contains("Hardware-Accelerated GPU Scheduling enabled")) return "已开启（系统默认）";
                    }
                }
            } catch { }
            return "系统默认";
        }

        static bool ReadGameDvrOff() {
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\GameDVR")) {
                    if (key == null) return true;
                    object v = key.GetValue("AppCaptureEnabled");
                    return v == null || Convert.ToInt32(v) == 0;
                }
            } catch { return true; }
        }

        static string ReadPowerPlan() {
            try {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes")) {
                    if (key != null) {
                        string guid = (key.GetValue("ActivePowerScheme") as string ?? "").ToLowerInvariant();
                        if (guid.Contains("381b4222")) return "平衡（Balanced · 推荐 Ryzen CPPC）";
                        if (guid.Contains("8c5e7fda")) return "高性能（High Performance）";
                        if (guid.Contains("e9a42b02")) return "卓越性能（Ultimate）";
                        if (guid.Contains("a1841308")) return "节能（Power Saver）";
                        return guid;
                    }
                }
            } catch { }
            return "未知";
        }

        static string ReadObsBaseline() {
            try {
                string profDir = Path.Combine(AppPaths.ObsAppData, @"basic\profiles");
                if (!Directory.Exists(profDir)) return "未安装 OBS 或无配置";
                foreach (var dir in Directory.GetDirectories(profDir)) {
                    string ini = Path.Combine(dir, "basic.ini");
                    if (!File.Exists(ini)) continue;
                    string raw = File.ReadAllText(ini);
                    string preset = MatchIni(raw, "NVENCPreset2");
                    string bitrate = MatchIni(raw, "VBitrate");
                    string fps = MatchIni(raw, "FPSCommon");
                    string cx = MatchIni(raw, "OutputCX");
                    string cy = MatchIni(raw, "OutputCY");
                    return string.Format("OBS 参考：{0}×{1} · {2} FPS · {3} kbps · NVENC {4}",
                        cx == "" ? "1920" : cx, cy == "" ? "1080" : cy, fps == "" ? "60" : fps,
                        bitrate == "" ? "8000" : bitrate, preset == "" ? "p5" : preset);
                }
            } catch { }
            return "未检测到 OBS 配置";
        }

        static string MatchIni(string raw, string key) {
            var m = Regex.Match(raw, "^" + Regex.Escape(key) + "=(.*)$", RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }
    }
}
