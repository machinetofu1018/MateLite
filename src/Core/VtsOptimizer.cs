using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace MateLite.Core {
    public sealed class VtsAudit {
        public bool Installed;
        public string ConfigPath = "";
        public bool SetGpuPriority;
        public string WebcamRes = "—";
        public string WebcamFps = "—";
        public string TrackingQuality = "—";
        public int WindowResX;
        public int WindowResY;
        public int MaskRes;
        public int MaskCount;
        public int ObservedMaxMasks;
        public bool SpoutOn;
        public bool PostProcessingOn;
        public bool TransparentBg;
        public bool UseMicrophone;
        public bool RecordMicrophone;
        public bool HasBackup;
    }

    /// <summary>
    /// Live2D / VTube Studio & NVIDIA Face-Tracking optimizer.
    /// Directly targets the #1 measured bottleneck (~10.8% CPU + ~7.6% GPU 3D).
    /// </summary>
    public static class VtsOptimizer {
        const string Scope = "vts";

        public static bool IsVtsRunning() {
            return AppPaths.IsProcessRunning("VTube Studio", "ExpressionApp");
        }

        public static VtsAudit Inspect(string customStreamingAssets = null) {
            var a = new VtsAudit();
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            a.HasBackup = BackupStore.HasAnyBackup(Scope);
            if (string.IsNullOrEmpty(sa)) return a;
            string cfg = Path.Combine(sa, @"Config\vts_config.json");
            if (!File.Exists(cfg)) return a;

            a.Installed = true;
            a.ConfigPath = cfg;
            string raw = ReadText(cfg);
            a.SetGpuPriority = ReadBool(raw, "Config_SetGPUPriority", false);
            a.WebcamRes = ReadString(raw, "Config_Webcam_Resolution", "—");
            a.WebcamFps = ReadString(raw, "Config_Webcam_FPS", "—");
            a.TrackingQuality = ReadString(raw, "Config_Webcam_Tracking_Quality", "—");
            a.WindowResX = ReadInt(raw, "Config_SetWindowResX", 0);
            a.WindowResY = ReadInt(raw, "Config_SetWindowResY", 0);
            a.MaskRes = ReadInt(raw, "Config_Live2DMaskTextureResolution", 0);
            a.MaskCount = ReadInt(raw, "Config_Live2DMaskCount", 0);
            a.SpoutOn = ReadBool(raw, "Config_Spout_On", false);
            a.PostProcessingOn = ReadBool(raw, "Config_PostProcessingOn", false);
            a.TransparentBg = ReadBool(raw, "Config_LastBackgroundColorTransparent", false);
            a.UseMicrophone = ReadBool(raw, "Config_UseMicrophone", false);
            a.RecordMicrophone = ReadBool(raw, "Config_RecordMicrophone", false);
            a.ObservedMaxMasks = ReadMaxUsedMasks(sa);
            return a;
        }

        public static string Apply(AppConfig cfg, string customStreamingAssets = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsVtsRunning())
                throw new Exception("请先完全退出 VTube Studio（含面捕进程），再应用 Live2D 降载配置。");

            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            if (string.IsNullOrEmpty(sa)) throw new Exception("未检测到 VTube Studio 安装目录。");
            string path = Path.Combine(sa, @"Config\vts_config.json");
            if (!File.Exists(path)) throw new Exception("未找到 vts_config.json。");

            string raw = ReadText(path);
            string next = raw;
            var changes = new List<string>();

            if (cfg.DisableVtsGpuPriority && ReadBool(next, "Config_SetGPUPriority", false)) {
                next = WriteBool(next, "Config_SetGPUPriority", false);
                changes.Add("关闭 VTS 抢占高 GPU 优先级");
            }
            if (cfg.DownscaleVtsWebcam) {
                string targetRes = string.IsNullOrWhiteSpace(cfg.TargetWebcamRes) ? "1280 x 720" : cfg.TargetWebcamRes;
                if (ReadString(next, "Config_Webcam_Resolution", "") != targetRes) {
                    next = WriteString(next, "Config_Webcam_Resolution", targetRes);
                    changes.Add("面捕输入→" + targetRes);
                }
                if (ReadString(next, "Config_Webcam_Tracking_Quality", "") == "Level_6") {
                    next = WriteString(next, "Config_Webcam_Tracking_Quality", "Level_4");
                    changes.Add("追踪档位→Level_4");
                }
            }
            if (cfg.LimitVtsWindow720p) {
                if (ReadInt(next, "Config_SetWindowResX", 0) > 1280 || ReadInt(next, "Config_SetWindowResY", 0) > 720) {
                    next = WriteInt(next, "Config_SetWindowResX", 1280);
                    next = WriteInt(next, "Config_SetWindowResY", 720);
                    changes.Add("渲染窗口→1280×720");
                }
            }
            if (!ReadBool(next, "Config_UseMicrophone", true) && ReadBool(next, "Config_RecordMicrophone", false)) {
                next = WriteBool(next, "Config_RecordMicrophone", false);
                changes.Add("关闭闲置麦克风录音");
            }
            if (cfg.CompressVtsMask64) {
                int used = ReadMaxUsedMasks(sa);
                if (ReadInt(next, "Config_Live2DMaskCount", 0) == 256 && used <= 64) {
                    next = WriteInt(next, "Config_Live2DMaskTextureResolution", 4096);
                    next = WriteInt(next, "Config_Live2DMaskCount", 64);
                    changes.Add("遮罩显存 8K/256→4K/64");
                }
            }
            if (cfg.EnableVtsSpout != ReadBool(next, "Config_Spout_On", false)) {
                next = WriteBool(next, "Config_Spout_On", cfg.EnableVtsSpout);
                changes.Add(cfg.EnableVtsSpout ? "开启 Spout2 直通输出" : "关闭 Spout2 输出");
            }

            if (next == raw) return "VTube Studio 已处于目标优化状态，无需重复写入。";

            new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }.DeserializeObject(next);
            BackupStore.AtomicWriteUtf8(Scope, "vts_config.json", path, next);
            return "已应用 VTS 降载：" + string.Join(" · ", changes);
        }

        public static string RestoreAll(string customStreamingAssets = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsVtsRunning())
                throw new Exception("请先完全退出 VTube Studio，再执行配置还原。");
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            if (string.IsNullOrEmpty(sa)) throw new Exception("未检测到 VTube Studio 安装目录。");
            string path = Path.Combine(sa, @"Config\vts_config.json");
            bool ok = BackupStore.RestoreOriginal(Scope, "vts_config.json", path);
            return ok ? "已按原始备份字节级还原 vts_config.json。" : "没有可还原的 VTS 配置备份。";
        }

        static int ReadMaxUsedMasks(string sa) {
            int max = 0;
            try {
                string logDir = Path.Combine(sa, "Logs");
                if (!Directory.Exists(logDir)) return 0;
                foreach (var f in new DirectoryInfo(logDir).GetFiles("application_log*.txt").OrderByDescending(x => x.LastWriteTime).Take(10)) {
                    using (var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var sr = new StreamReader(fs)) {
                        string line;
                        while ((line = sr.ReadLine()) != null) {
                            var m = Regex.Match(line, @"Used masks:\s*(\d+)");
                            if (m.Success) max = Math.Max(max, int.Parse(m.Groups[1].Value));
                        }
                    }
                }
            } catch { }
            return max;
        }

        static string ReadText(string path) {
            return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)).TrimStart('\ufeff');
        }

        static string ReadString(string raw, string key, string def) {
            var m = Regex.Match(raw, "\"Key\"\\s*:\\s*\"" + Regex.Escape(key) + "\"\\s*,\\s*\"Value\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : def;
        }

        static int ReadInt(string raw, string key, int def) {
            var m = Regex.Match(raw, "\"Key\"\\s*:\\s*\"" + Regex.Escape(key) + "\"\\s*,\\s*\"Value\"\\s*:\\s*(-?\\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : def;
        }

        static bool ReadBool(string raw, string key, bool def) {
            var m = Regex.Match(raw, "\"Key\"\\s*:\\s*\"" + Regex.Escape(key) + "\"\\s*,\\s*\"Value\"\\s*:\\s*(true|false)");
            return m.Success ? m.Groups[1].Value == "true" : def;
        }

        static string WriteString(string raw, string key, string val) {
            return Regex.Replace(raw, "(\"Key\"\\s*:\\s*\"" + Regex.Escape(key) + "\"\\s*,\\s*\"Value\"\\s*:\\s*\")[^\"]*(\")", "${1}" + val + "${2}");
        }

        static string WriteInt(string raw, string key, int val) {
            return Regex.Replace(raw, "(\"Key\"\\s*:\\s*\"" + Regex.Escape(key) + "\"\\s*,\\s*\"Value\"\\s*:\\s*)-?\\d+", "${1}" + val);
        }

        static string WriteBool(string raw, string key, bool val) {
            return Regex.Replace(raw, "(\"Key\"\\s*:\\s*\"" + Regex.Escape(key) + "\"\\s*,\\s*\"Value\"\\s*:\\s*)(true|false)", "${1}" + (val ? "true" : "false"));
        }
    }
}
