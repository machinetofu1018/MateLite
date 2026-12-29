using System;
using System.Collections;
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
        /// <summary>
        /// -1 indicates unknown (no logs or no mask entries found), never conflated with 0 (fixes M-09).
        /// </summary>
        public int ObservedMaxMasks = -1;
        public bool SpoutOn;
        public bool PostProcessingOn;
        public bool TransparentBg;
        public bool UseMicrophone;
        public bool RecordMicrophone;
        public bool HasBackup;
    }

    /// <summary>
    /// Structured JSON optimizer for VTube Studio & NVIDIA Face-Tracking (fixes M-07, M-08, M-09, M-10).
    /// Zero regex string injection; strict resolution allowlist, uniqueness check, and per-switch ownership.
    /// </summary>
    public static class VtsOptimizer {
        public const string Scope = "vts";
        static readonly string[] AllowedWebcamResolutions = { "1280 x 720", "640 x 480" };

        public static bool IsVtsRunning() {
            return AppPaths.IsProcessRunning("VTube Studio", "ExpressionApp");
        }

        static JavaScriptSerializer NewJson() {
            return new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        }

        /// <summary>
        /// Collects all {Key, Value} entry dictionaries across top-level array sections in vts_config.json (fixes M-07).
        /// </summary>
        static Dictionary<string, List<Dictionary<string, object>>> IndexEntries(Dictionary<string, object> root) {
            var map = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal);
            if (root == null) return map;
            foreach (var kv in root) {
                var list = kv.Value as IList;
                if (list == null) continue;
                foreach (var item in list) {
                    var entry = item as Dictionary<string, object>;
                    if (entry == null || !entry.ContainsKey("Key") || !entry.ContainsKey("Value")) continue;
                    string key = entry["Key"] as string;
                    if (string.IsNullOrEmpty(key)) continue;
                    List<Dictionary<string, object>> bucket;
                    if (!map.TryGetValue(key, out bucket)) {
                        bucket = new List<Dictionary<string, object>>();
                        map[key] = bucket;
                    }
                    bucket.Add(entry);
                }
            }
            return map;
        }

        static Dictionary<string, object> GetUniqueEntry(Dictionary<string, List<Dictionary<string, object>>> index, string key) {
            List<Dictionary<string, object>> bucket;
            if (!index.TryGetValue(key, out bucket) || bucket.Count != 1) return null;
            return bucket[0];
        }

        static bool TryParseResolutionArea(string res, out int area) {
            area = 0;
            if (string.IsNullOrWhiteSpace(res)) return false;
            var m = Regex.Match(res.Trim(), @"^(\d{2,5})\s*[xX×]\s*(\d{2,5})$");
            if (!m.Success) return false;
            int w, h;
            if (!int.TryParse(m.Groups[1].Value, out w) || !int.TryParse(m.Groups[2].Value, out h)) return false;
            area = w * h;
            return area > 0;
        }

        public static VtsAudit Inspect(string customStreamingAssets = null) {
            var a = new VtsAudit();
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            a.HasBackup = BackupStore.HasAnySnapshot(Scope);
            if (string.IsNullOrEmpty(sa)) return a;
            string cfg = Path.Combine(sa, @"Config\vts_config.json");
            if (!File.Exists(cfg)) return a;

            a.Installed = true;
            a.ConfigPath = cfg;
            try {
                var root = NewJson().Deserialize<Dictionary<string, object>>(ReadText(cfg));
                var idx = IndexEntries(root);
                a.SetGpuPriority = GetBool(idx, "Config_SetGPUPriority", false);
                a.WebcamRes = GetStr(idx, "Config_Webcam_Resolution", "—");
                a.WebcamFps = GetStr(idx, "Config_Webcam_FPS", "—");
                a.TrackingQuality = GetStr(idx, "Config_Webcam_Tracking_Quality", "—");
                a.WindowResX = GetInt(idx, "Config_SetWindowResX", 0);
                a.WindowResY = GetInt(idx, "Config_SetWindowResY", 0);
                a.MaskRes = GetInt(idx, "Config_Live2DMaskTextureResolution", 0);
                a.MaskCount = GetInt(idx, "Config_Live2DMaskCount", 0);
                a.SpoutOn = GetBool(idx, "Config_Spout_On", false);
                a.PostProcessingOn = GetBool(idx, "Config_PostProcessingOn", false);
                a.TransparentBg = GetBool(idx, "Config_LastBackgroundColorTransparent", false);
                a.UseMicrophone = GetBool(idx, "Config_UseMicrophone", false);
                a.RecordMicrophone = GetBool(idx, "Config_RecordMicrophone", false);
            } catch { }
            a.ObservedMaxMasks = ReadMaxUsedMasks(sa);
            return a;
        }

        public static List<PlannedFileWrite> PlanWrites(AppConfig cfg, string customStreamingAssets, out List<string> changes) {
            changes = new List<string>();
            var planned = new List<PlannedFileWrite>();
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            if (string.IsNullOrEmpty(sa)) throw new Exception("未检测到 VTube Studio 安装目录。");
            string path = Path.Combine(sa, @"Config\vts_config.json");
            if (!File.Exists(path)) throw new Exception("未找到 vts_config.json。");

            var js = NewJson();
            var root = js.Deserialize<Dictionary<string, object>>(ReadText(path));
            if (root == null) throw new InvalidDataException("vts_config.json 格式无效");
            var idx = IndexEntries(root);

            bool dirty = false;

            if (cfg.DisableVtsGpuPriority) {
                var e = GetUniqueEntry(idx, "Config_SetGPUPriority");
                if (e != null && e["Value"] is bool && (bool)e["Value"]) {
                    e["Value"] = false;
                    dirty = true;
                    changes.Add("关闭 VTS 抢占高 GPU 优先级");
                }
            }

            if (cfg.DownscaleVtsWebcam) {
                // M-08: strict allowlist validation (prevents arbitrary JSON/regex injection)
                string targetRes = AllowedWebcamResolutions.Contains(cfg.TargetWebcamRes)
                    ? cfg.TargetWebcamRes : "1280 x 720";
                var resEntry = GetUniqueEntry(idx, "Config_Webcam_Resolution");
                if (resEntry != null && resEntry["Value"] is string) {
                    string curRes = (string)resEntry["Value"];
                    int curArea, targetArea;
                    // M-10: strictly downscale only (never upscale 640x480 -> 1280x720)
                    if (TryParseResolutionArea(curRes, out curArea) && TryParseResolutionArea(targetRes, out targetArea) && curArea > targetArea) {
                        resEntry["Value"] = targetRes;
                        dirty = true;
                        changes.Add("面捕输入 " + curRes + "→" + targetRes);
                    }
                }
                var qEntry = GetUniqueEntry(idx, "Config_Webcam_Tracking_Quality");
                if (qEntry != null && qEntry["Value"] is string && (string)qEntry["Value"] == "Level_6") {
                    qEntry["Value"] = "Level_4";
                    dirty = true;
                    changes.Add("追踪档位→Level_4");
                }
            }

            if (cfg.LimitVtsWindow720p) {
                var ex = GetUniqueEntry(idx, "Config_SetWindowResX");
                var ey = GetUniqueEntry(idx, "Config_SetWindowResY");
                if (ex != null && ey != null && IsNumeric(ex["Value"]) && IsNumeric(ey["Value"])) {
                    int wx = Convert.ToInt32(ex["Value"]), wy = Convert.ToInt32(ey["Value"]);
                    if (wx > 1280 || wy > 720) {
                        ex["Value"] = 1280;
                        ey["Value"] = 720;
                        dirty = true;
                        changes.Add("渲染窗口→1280×720");
                    }
                }
            }

            // M-10: explicit independent switch for unused mic recording
            if (cfg.DisableUnusedVtsMicRecord) {
                var useMic = GetUniqueEntry(idx, "Config_UseMicrophone");
                var recMic = GetUniqueEntry(idx, "Config_RecordMicrophone");
                if (useMic != null && recMic != null && useMic["Value"] is bool && recMic["Value"] is bool &&
                    !(bool)useMic["Value"] && (bool)recMic["Value"]) {
                    recMic["Value"] = false;
                    dirty = true;
                    changes.Add("关闭闲置麦克风录音");
                }
            }

            // M-09: compress mask ONLY when ObservedMaxMasks is reliably known (1..64)
            if (cfg.CompressVtsMask64) {
                int used = ReadMaxUsedMasks(sa);
                var emRes = GetUniqueEntry(idx, "Config_Live2DMaskTextureResolution");
                var emCnt = GetUniqueEntry(idx, "Config_Live2DMaskCount");
                if (used >= 1 && used <= 64 && emRes != null && emCnt != null && IsNumeric(emRes["Value"]) && IsNumeric(emCnt["Value"])) {
                    if (Convert.ToInt32(emRes["Value"]) == 8192 && Convert.ToInt32(emCnt["Value"]) == 256) {
                        emRes["Value"] = 4096;
                        emCnt["Value"] = 64;
                        dirty = true;
                        changes.Add("遮罩显存 8K/256→4K/64（实测峰值 " + used + "）");
                    }
                }
            }

            // M-10: only touch Spout if explicitly opted-in via ManageVtsSpout
            if (cfg.ManageVtsSpout) {
                var sp = GetUniqueEntry(idx, "Config_Spout_On");
                if (sp != null && sp["Value"] is bool && (bool)sp["Value"] != cfg.EnableVtsSpout) {
                    sp["Value"] = cfg.EnableVtsSpout;
                    dirty = true;
                    changes.Add(cfg.EnableVtsSpout ? "开启 Spout2 直通输出" : "关闭 Spout2 输出");
                }
            }

            if (dirty) {
                planned.Add(new PlannedFileWrite {
                    Key = "vts_config.json",
                    TargetPath = path,
                    NewBytes = new UTF8Encoding(false).GetBytes(js.Serialize(root))
                });
            }
            return planned;
        }

        public static string Apply(AppConfig cfg, string customStreamingAssets = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsVtsRunning())
                throw new Exception("请先完全退出 VTube Studio（含面捕进程），再应用 Live2D 降载配置。");
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            List<string> changes;
            var planned = PlanWrites(cfg, sa, out changes);
            if (planned.Count == 0) return "VTube Studio 已处于目标状态（或缺少日志未自动改遮罩），无需重复写入。";
            BackupStore.CommitBatch(Scope, sa, planned);
            return "已应用 VTS 降载：" + string.Join(" · ", changes);
        }

        public static string RestoreLatest(string customStreamingAssets = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsVtsRunning())
                throw new Exception("请先完全退出 VTube Studio，再执行配置还原。");
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            if (string.IsNullOrEmpty(sa)) throw new Exception("未检测到 VTube Studio 安装目录。");
            int n = BackupStore.RestoreLatestSnapshot(Scope, sa);
            return n > 0 ? "已还原最近一次优化前的 vts_config.json。" : "没有可还原的 VTS 操作快照。";
        }

        /// <summary>
        /// Returns -1 when logs are missing or contain no mask count entries (fixes M-09).
        /// </summary>
        public static int ReadMaxUsedMasks(string sa) {
            int max = -1;
            try {
                string logDir = Path.Combine(sa, "Logs");
                if (!Directory.Exists(logDir)) return -1;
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
            } catch { return -1; }
            return max;
        }

        static string ReadText(string path) {
            return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)).TrimStart('\ufeff');
        }

        static bool IsNumeric(object v) {
            return v is int || v is long || v is double || v is decimal || v is float;
        }

        static string GetStr(Dictionary<string, List<Dictionary<string, object>>> idx, string key, string def) {
            var e = GetUniqueEntry(idx, key);
            return e != null && e["Value"] is string ? (string)e["Value"] : def;
        }

        static int GetInt(Dictionary<string, List<Dictionary<string, object>>> idx, string key, int def) {
            var e = GetUniqueEntry(idx, key);
            return e != null && IsNumeric(e["Value"]) ? Convert.ToInt32(e["Value"]) : def;
        }

        static bool GetBool(Dictionary<string, List<Dictionary<string, object>>> idx, string key, bool def) {
            var e = GetUniqueEntry(idx, key);
            return e != null && e["Value"] is bool ? (bool)e["Value"] : def;
        }
    }

    /// <summary>
    /// Cross-system atomic batch coordinator for "Apply All" and "Restore All" (fixes H-06).
    /// Pre-checks ALL processes and prepares ALL writes BEFORE modifying disk or registry.
    /// </summary>
    public static class BatchOptimizer {
        public static string ApplyAll(AppConfig cfg) {
            bool wantVts = cfg.UseLive2D && VtsOptimizer.Inspect().Installed;
            // Stage 1: Check ALL processes upfront before changing anything
            if (MateOptimizer.IsMateRunning())
                throw new Exception("请先完全退出「抖音直播伴侣」，再应用全部优化。");
            if (wantVts && VtsOptimizer.IsVtsRunning())
                throw new Exception("请先完全退出「VTube Studio（含面捕）」，再应用全部优化。");

            // Stage 2: Plan ALL edits in memory (if any parse fails, nothing has been touched)
            List<string> mateNotes;
            var mateWrites = MateOptimizer.PlanWrites(cfg, AppPaths.MateAppData, out mateNotes);
            List<string> vtsNotes = new List<string>();
            List<PlannedFileWrite> vtsWrites = new List<PlannedFileWrite>();
            string vtsSa = AppPaths.FindVtsStreamingAssets();
            if (wantVts) vtsWrites = VtsOptimizer.PlanWrites(cfg, vtsSa, out vtsNotes);

            // Stage 3: Commit in transaction with full reverse rollback on any failure
            bool mateCommitted = false;
            bool vtsCommitted = false;
            bool gameModeChanged = false;
            GameModeBackup prevGameMode = null;
            try {
                if (mateWrites.Count > 0) {
                    BackupStore.CommitBatch(MateOptimizer.Scope, AppPaths.MateAppData, mateWrites);
                    mateCommitted = true;
                }
                if (vtsWrites.Count > 0) {
                    BackupStore.CommitBatch(VtsOptimizer.Scope, vtsSa, vtsWrites);
                    vtsCommitted = true;
                }
                if (!SystemTuner.ReadGameMode()) {
                    prevGameMode = SystemTuner.CaptureGameModeState();
                    SystemTuner.SetGameMode(true, true);
                    gameModeChanged = true;
                }
            } catch (Exception ex) {
                if (gameModeChanged) try { SystemTuner.ApplyGameModeState(prevGameMode); } catch { }
                if (vtsCommitted) try { BackupStore.RestoreLatestSnapshot(VtsOptimizer.Scope, vtsSa); } catch { }
                if (mateCommitted) try { BackupStore.RestoreLatestSnapshot(MateOptimizer.Scope, AppPaths.MateAppData); } catch { }
                throw new Exception("批量应用失败，已自动回滚全部变更：" + ex.Message, ex);
            }

            var summary = new List<string>();
            if (mateNotes.Count > 0) summary.Add("伴侣：" + string.Join("、", mateNotes));
            if (vtsNotes.Count > 0) summary.Add("VTS：" + string.Join("、", vtsNotes));
            if (gameModeChanged) summary.Add("已开启 Windows 游戏模式");
            return summary.Count == 0 ? "所有配置均已处于推荐优化状态。" : string.Join(" | ", summary);
        }

        public static string RestoreAll() {
            bool hasMate = BackupStore.HasAnySnapshot(MateOptimizer.Scope);
            bool hasVts = BackupStore.HasAnySnapshot(VtsOptimizer.Scope);
            if (hasMate && MateOptimizer.IsMateRunning())
                throw new Exception("请先完全退出「抖音直播伴侣」，再执行全部还原。");
            if (hasVts && VtsOptimizer.IsVtsRunning())
                throw new Exception("请先完全退出「VTube Studio」，再执行全部还原。");

            var parts = new List<string>();
            if (hasMate) {
                int m = BackupStore.RestoreLatestSnapshot(MateOptimizer.Scope, AppPaths.MateAppData);
                if (m > 0) parts.Add("伴侣 " + m + " 个文件");
            }
            string vtsSa = AppPaths.FindVtsStreamingAssets();
            if (hasVts && !string.IsNullOrEmpty(vtsSa)) {
                int v = BackupStore.RestoreLatestSnapshot(VtsOptimizer.Scope, vtsSa);
                if (v > 0) parts.Add("VTS " + v + " 个文件");
            }
            if (SystemTuner.RestoreGameModeBackup()) {
                parts.Add("Windows 游戏模式已还原");
            }
            return parts.Count == 0 ? "没有可还原的操作快照或系统变更。" : "已还原：" + string.Join(" · ", parts);
        }
    }
}
