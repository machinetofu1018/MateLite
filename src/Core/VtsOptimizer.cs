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
        public string AuditWarning = "";
        public string ConfigPath = "";
        public bool? SetGpuPriority;
        public string WebcamRes = "未知";
        public string WebcamFps = "未知";
        public string TrackingQuality = "未知";
        public int WindowResX = -1;
        public int WindowResY = -1;
        public int MaskRes = -1;
        public int MaskCount = -1;
        public int ObservedMaxMasks = -1;
        public bool? SpoutOn;
        public bool? PostProcessingOn;
        public bool? TransparentBg;
        public bool? UseMicrophone;
        public bool? RecordMicrophone;
        public bool HasBackup;
    }

    /// <summary>
    /// Hardened structured-JSON optimizer for VTube Studio (fixes 中-07, 中-08, 中-11, 低-05).
    /// - Restricts lookup to known VTS settings sections.
    /// - Aspect-ratio preserving window downscale (never enlarges width/height on portrait/ultrawide).
    /// - Exact integer validation for window & mask fields.
    /// - Captures baseline SHA-256 for TOCTOU protection.
    /// </summary>
    public static class VtsOptimizer {
        public const string Scope = "vts";
        static readonly string[] AllowedWebcamResolutions = { "1280 x 720", "640 x 480" };
        public static readonly HashSet<string> AllowedBackupKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "vts_config.json" };

        static readonly HashSet<string> KnownSettingArrays = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "FileSettings", "SavedSettings", "Settings", "SavedConfig",
            "StringSettings", "IntSettings", "BoolSettings", "FloatSettings",
            "ConfigString", "ConfigInt", "ConfigBool", "ConfigFloat"
        };

        public static bool IsVtsRunning() {
            return AppPaths.IsProcessRunning("VTube Studio", "ExpressionApp");
        }

        static JavaScriptSerializer NewJson() {
            return new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        }

        static Dictionary<string, List<Dictionary<string, object>>> IndexEntries(Dictionary<string, object> root) {
            var map = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal);
            if (root == null) return map;
            foreach (var kv in root) {
                // 中-11: Restrict to known VTS settings array sections
                if (!KnownSettingArrays.Contains(kv.Key) && !kv.Key.EndsWith("Settings", StringComparison.OrdinalIgnoreCase))
                    continue;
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

        static bool TryExactInt(object v, out int result) {
            result = 0;
            if (v is int) { result = (int)v; return true; }
            if (v is long) { long l = (long)v; if (l < int.MinValue || l > int.MaxValue) return false; result = (int)l; return true; }
            if (v is decimal) { decimal m = (decimal)v; if (decimal.Truncate(m) != m || m < int.MinValue || m > int.MaxValue) return false; result = (int)m; return true; }
            if (v is double) { double d = (double)v; if (double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d || d < int.MinValue || d > int.MaxValue) return false; result = (int)d; return true; }
            return false;
        }

        /// <summary>
        /// Aspect-ratio preserving downscale inside (maxW x maxH) bounding box without ever enlarging either dimension (fixes 中-11).
        /// </summary>
        public static bool ComputeDownscaledWindow(int curW, int curH, int maxW, int maxH, out int newW, out int newH) {
            newW = curW; newH = curH;
            if (curW <= 0 || curH <= 0 || (curW <= maxW && curH <= maxH)) return false;
            double scale = Math.Min((double)maxW / curW, (double)maxH / curH);
            if (scale >= 1.0) return false;
            newW = Math.Max(2, ((int)Math.Floor(curW * scale) / 2) * 2);
            newH = Math.Max(2, ((int)Math.Floor(curH * scale) / 2) * 2);
            return newW < curW || newH < curH;
        }

        public static VtsAudit Inspect(string customStreamingAssets = null) {
            var a = new VtsAudit();
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            a.HasBackup = BackupStore.HasCommittedSnapshot(Scope, sa);
            if (string.IsNullOrEmpty(sa)) return a;
            string cfg = Path.Combine(sa, @"Config\vts_config.json");
            if (!File.Exists(cfg)) return a;

            a.Installed = true;
            a.ConfigPath = cfg;
            try {
                var root = NewJson().Deserialize<Dictionary<string, object>>(ReadText(cfg));
                if (root == null) throw new InvalidDataException("vts_config.json 为空");
                var idx = IndexEntries(root);
                a.SetGpuPriority = GetBool(idx, "Config_SetGPUPriority");
                a.WebcamRes = GetStr(idx, "Config_Webcam_Resolution") ?? "未知";
                a.WebcamFps = GetStr(idx, "Config_Webcam_FPS") ?? "未知";
                a.TrackingQuality = GetStr(idx, "Config_Webcam_Tracking_Quality") ?? "未知";
                a.WindowResX = GetExactInt(idx, "Config_SetWindowResX", -1);
                a.WindowResY = GetExactInt(idx, "Config_SetWindowResY", -1);
                a.MaskRes = GetExactInt(idx, "Config_Live2DMaskTextureResolution", -1);
                a.MaskCount = GetExactInt(idx, "Config_Live2DMaskCount", -1);
                a.SpoutOn = GetBool(idx, "Config_Spout_On");
                a.PostProcessingOn = GetBool(idx, "Config_PostProcessingOn");
                a.TransparentBg = GetBool(idx, "Config_LastBackgroundColorTransparent");
                a.UseMicrophone = GetBool(idx, "Config_UseMicrophone");
                a.RecordMicrophone = GetBool(idx, "Config_RecordMicrophone");
            } catch (Exception ex) {
                a.AuditWarning = "vts_config.json 解析异常(" + ex.Message + ")";
            }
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

            byte[] rawBytes = File.ReadAllBytes(path);
            var js = NewJson();
            var root = js.Deserialize<Dictionary<string, object>>(new UTF8Encoding(false, true).GetString(rawBytes).TrimStart('\ufeff'));
            if (root == null) throw new InvalidDataException("vts_config.json 格式无效");
            var idx = IndexEntries(root);
            bool dirty = false;

            if (cfg.DisableVtsGpuPriority) {
                var e = GetUniqueEntry(idx, "Config_SetGPUPriority");
                if (e != null && e["Value"] is bool && (bool)e["Value"]) {
                    e["Value"] = false;
                    dirty = true;
                    changes.Add("关闭 VTS 高 GPU 优先级");
                }
            }

            if (cfg.DownscaleVtsWebcam) {
                string targetRes = AllowedWebcamResolutions.Contains(cfg.TargetWebcamRes)
                    ? cfg.TargetWebcamRes : "1280 x 720";
                var resEntry = GetUniqueEntry(idx, "Config_Webcam_Resolution");
                if (resEntry != null && resEntry["Value"] is string) {
                    string curRes = (string)resEntry["Value"];
                    int curArea, targetArea;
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
                int wx, wy, nw, nh;
                if (ex != null && ey != null && TryExactInt(ex["Value"], out wx) && TryExactInt(ey["Value"], out wy) &&
                    ComputeDownscaledWindow(wx, wy, 1280, 720, out nw, out nh)) {
                    ex["Value"] = nw;
                    ey["Value"] = nh;
                    dirty = true;
                    changes.Add(string.Format("窗口等比缩至 {0}×{1}", nw, nh));
                }
            }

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

            if (cfg.CompressVtsMask64) {
                int used = ReadMaxUsedMasks(sa);
                var emRes = GetUniqueEntry(idx, "Config_Live2DMaskTextureResolution");
                var emCnt = GetUniqueEntry(idx, "Config_Live2DMaskCount");
                int mr, mc;
                if (used >= 1 && used <= 64 && emRes != null && emCnt != null &&
                    TryExactInt(emRes["Value"], out mr) && TryExactInt(emCnt["Value"], out mc) &&
                    mr == 8192 && mc == 256) {
                    emRes["Value"] = 4096;
                    emCnt["Value"] = 64;
                    dirty = true;
                    changes.Add("遮罩 8K/256→4K/64（日志峰值 " + used + "）");
                }
            }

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
                    ExpectedOriginalSha256 = BackupStore.Sha256Hex(rawBytes),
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
            int n = BackupStore.RestoreLatestSnapshot(Scope, sa, AllowedBackupKeys);
            return n > 0 ? "已还原最近一次优化前的 vts_config.json。" : "没有可还原的 VTS 操作快照。";
        }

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

        static string ReadText(string path) { return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)).TrimStart('\ufeff'); }

        static string GetStr(Dictionary<string, List<Dictionary<string, object>>> idx, string key) {
            var e = GetUniqueEntry(idx, key);
            return e != null ? e["Value"] as string : null;
        }

        static int GetExactInt(Dictionary<string, List<Dictionary<string, object>>> idx, string key, int def) {
            var e = GetUniqueEntry(idx, key);
            int val;
            return e != null && TryExactInt(e["Value"], out val) ? val : def;
        }

        static bool? GetBool(Dictionary<string, List<Dictionary<string, object>>> idx, string key) {
            var e = GetUniqueEntry(idx, key);
            return e != null && e["Value"] is bool ? (bool?)e["Value"] : null;
        }
    }

    /// <summary>
    /// Unified cross-component batch coordinator with explicit BatchManifest & non-swallowing rollback (fixes 高-08 & 高-09).
    /// </summary>
    public static class BatchOptimizer {
        public static string ApplyAll(AppConfig cfg) {
            bool wantVts = cfg.UseLive2D && VtsOptimizer.Inspect().Installed;
            if (MateOptimizer.IsMateRunning())
                throw new Exception("请先完全退出「抖音直播伴侣」，再应用全部优化。");
            if (wantVts && VtsOptimizer.IsVtsRunning())
                throw new Exception("请先完全退出「VTube Studio（含面捕）」，再应用全部优化。");

            List<string> mateNotes;
            var mateWrites = MateOptimizer.PlanWrites(cfg, AppPaths.MateAppData, out mateNotes);
            List<string> vtsNotes = new List<string>();
            List<PlannedFileWrite> vtsWrites = new List<PlannedFileWrite>();
            string vtsSa = AppPaths.FindVtsStreamingAssets();
            if (wantVts) vtsWrites = VtsOptimizer.PlanWrites(cfg, vtsSa, out vtsNotes);

            string mateTx = "";
            string vtsTx = "";
            bool gmAttempted = false;
            GameModeBackup prevGm = null;

            try {
                if (mateWrites.Count > 0) mateTx = BackupStore.CommitBatch(MateOptimizer.Scope, AppPaths.MateAppData, mateWrites);
                if (vtsWrites.Count > 0) vtsTx = BackupStore.CommitBatch(VtsOptimizer.Scope, vtsSa, vtsWrites);

                bool gmKnown;
                bool gmOn = SystemTuner.ReadGameMode(out gmKnown);
                if (gmKnown && !gmOn) {
                    prevGm = SystemTuner.CaptureGameModeState();
                    gmAttempted = true;
                    SystemTuner.SetGameMode(true, false);
                }

                if (!string.IsNullOrEmpty(mateTx) || !string.IsNullOrEmpty(vtsTx) || gmAttempted) {
                    BackupStore.SaveUnifiedBatch(new UnifiedBatchManifest {
                        MateSourceRoot = AppPaths.MateAppData,
                        MateTxId = mateTx,
                        VtsSourceRoot = vtsSa,
                        VtsTxId = vtsTx,
                        GameModeChanged = gmAttempted,
                        GameModeOriginal = prevGm
                    });
                }
            } catch (Exception ex) {
                // 高-08: Explicit rollback by exact txId; NEVER swallow rollback failures!
                var rbErrors = new List<string>();
                if (gmAttempted && prevGm != null) {
                    try { SystemTuner.ApplyGameModeStateVerified(prevGm); }
                    catch (Exception rex) { rbErrors.Add("游戏模式回滚失败(" + rex.Message + ")"); }
                }
                if (!string.IsNullOrEmpty(vtsTx)) {
                    try { BackupStore.RestoreByTxId(VtsOptimizer.Scope, vtsSa, vtsTx, VtsOptimizer.AllowedBackupKeys); }
                    catch (Exception rex) { rbErrors.Add("VTS 回滚失败(" + rex.Message + ")"); }
                }
                if (!string.IsNullOrEmpty(mateTx)) {
                    try { BackupStore.RestoreByTxId(MateOptimizer.Scope, AppPaths.MateAppData, mateTx, MateOptimizer.AllowedBackupKeys); }
                    catch (Exception rex) { rbErrors.Add("伴侣回滚失败(" + rex.Message + ")"); }
                }
                string tail = rbErrors.Count == 0
                    ? "已按事务编号完整回滚全部变更。"
                    : "警告：部分补偿回滚失败（" + string.Join("；", rbErrors) + "），相关快照已保留。";
                throw new Exception("批量应用失败：" + ex.Message + "（" + tail + "）", ex);
            }

            var summary = new List<string>();
            if (mateNotes.Count > 0) summary.Add("伴侣：" + string.Join("、", mateNotes));
            if (vtsNotes.Count > 0) summary.Add("VTS：" + string.Join("、", vtsNotes));
            if (gmAttempted) summary.Add("已开启 Windows 游戏模式");
            return summary.Count == 0 ? "所有配置均已处于目标状态，无需写入。" : string.Join(" | ", summary);
        }

        /// <summary>
        /// Restores the latest unified batch by exact transaction IDs (never mixes unrelated batches, fixes 高-09).
        /// </summary>
        public static string RestoreAll() {
            string batchFile;
            var batch = BackupStore.LoadLatestUnifiedBatch(out batchFile);
            if (batch != null) {
                if (!string.IsNullOrEmpty(batch.MateTxId) && MateOptimizer.IsMateRunning())
                    throw new Exception("请先完全退出「抖音直播伴侣」，再还原批次 " + batch.BatchId + "。");
                if (!string.IsNullOrEmpty(batch.VtsTxId) && VtsOptimizer.IsVtsRunning())
                    throw new Exception("请先完全退出「VTube Studio」，再还原批次 " + batch.BatchId + "。");

                var done = new List<string>();
                var errors = new List<string>();
                if (!string.IsNullOrEmpty(batch.MateTxId)) {
                    try {
                        int n = BackupStore.RestoreByTxId(MateOptimizer.Scope, batch.MateSourceRoot, batch.MateTxId, MateOptimizer.AllowedBackupKeys);
                        done.Add("伴侣 " + n + " 个文件");
                    } catch (Exception ex) { errors.Add("伴侣：" + ex.Message); }
                }
                if (!string.IsNullOrEmpty(batch.VtsTxId)) {
                    try {
                        int n = BackupStore.RestoreByTxId(VtsOptimizer.Scope, batch.VtsSourceRoot, batch.VtsTxId, VtsOptimizer.AllowedBackupKeys);
                        done.Add("VTS " + n + " 个文件");
                    } catch (Exception ex) { errors.Add("VTS：" + ex.Message); }
                }
                if (batch.GameModeChanged && batch.GameModeOriginal != null) {
                    try {
                        SystemTuner.ApplyGameModeStateVerified(batch.GameModeOriginal);
                        done.Add("Windows 游戏模式");
                    } catch (Exception ex) { errors.Add("游戏模式：" + ex.Message); }
                }

                if (errors.Count > 0) {
                    throw new Exception("批次 " + batch.BatchId + " 部分还原失败（未归档该批次，可重试）：成功 [" +
                        string.Join("、", done) + "]；失败 [" + string.Join("；", errors) + "]");
                }
                BackupStore.MarkUnifiedBatchRestored(batchFile, batch);
                return "已按批次 " + batch.BatchId + " 还原：" + string.Join(" · ", done);
            }

            // Fallback: standalone snapshots if user only applied Mate or VTS individually
            bool hasMate = BackupStore.HasCommittedSnapshot(MateOptimizer.Scope, AppPaths.MateAppData);
            string vtsSa = AppPaths.FindVtsStreamingAssets();
            bool hasVts = !string.IsNullOrEmpty(vtsSa) && BackupStore.HasCommittedSnapshot(VtsOptimizer.Scope, vtsSa);
            if (hasMate && MateOptimizer.IsMateRunning()) throw new Exception("请先完全退出「抖音直播伴侣」，再执行还原。");
            if (hasVts && VtsOptimizer.IsVtsRunning()) throw new Exception("请先完全退出「VTube Studio」，再执行还原。");

            var parts = new List<string>();
            if (hasMate) {
                int m = BackupStore.RestoreLatestSnapshot(MateOptimizer.Scope, AppPaths.MateAppData, MateOptimizer.AllowedBackupKeys);
                if (m > 0) parts.Add("伴侣 " + m + " 个文件");
            }
            if (hasVts) {
                int v = BackupStore.RestoreLatestSnapshot(VtsOptimizer.Scope, vtsSa, VtsOptimizer.AllowedBackupKeys);
                if (v > 0) parts.Add("VTS " + v + " 个文件");
            }
            if (SystemTuner.RestoreGameModeBackup()) parts.Add("Windows 游戏模式");
            return parts.Count == 0 ? "没有可还原的操作快照或系统变更。" : "已还原：" + string.Join(" · ", parts);
        }
    }
}
