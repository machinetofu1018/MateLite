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
    /// Hardened VTube Studio optimizer (fixes M-R13, M-R14, H-R07, H-R08, H-R09).
    /// - Strict explicit settings array whitelist (no loose EndsWith("Settings")).
    /// - Webcam downscale checks BOTH width >= targetW and height >= targetH (never enlarges either axis!).
    /// - LowerVtsTrackingQuality is an independent explicit switch.
    /// </summary>
    public static class VtsOptimizer {
        public const string Scope = "vts";
        static readonly string[] AllowedWebcamResolutions = { "1280 x 720", "640 x 480" };

        // Official VTube Studio vts_config.json typed setting array sections (verified on live config)
        static readonly HashSet<string> KnownSettingArrays = new HashSet<string>(StringComparer.Ordinal) {
            "StringData", "IntData", "FloatData", "BoolData"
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
                if (!KnownSettingArrays.Contains(kv.Key)) continue; // M-R13: strict whitelist only
                var list = kv.Value as IList;
                if (list == null) continue;
                foreach (var item in list) {
                    var entry = item as Dictionary<string, object>;
                    if (entry == null || !entry.ContainsKey("Key") || !entry.ContainsKey("Value")) continue;
                    string key = entry["Key"] as string;
                    if (string.IsNullOrEmpty(key)) continue;
                    List<Dictionary<string, object>> bucket;
                    if (!map.TryGetValue(key, out bucket)) { bucket = new List<Dictionary<string, object>>(); map[key] = bucket; }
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

        static bool TryParseResolution(string res, out int w, out int h) {
            w = h = 0;
            if (string.IsNullOrWhiteSpace(res)) return false;
            var m = Regex.Match(res.Trim(), @"^(\d{2,5})\s*[xX×]\s*(\d{2,5})$");
            if (!m.Success) return false;
            return int.TryParse(m.Groups[1].Value, out w) && int.TryParse(m.Groups[2].Value, out h) && w > 0 && h > 0;
        }

        static bool TryExactInt(object v, out int result) {
            result = 0;
            if (v is int) { result = (int)v; return true; }
            if (v is long) { long l = (long)v; if (l < int.MinValue || l > int.MaxValue) return false; result = (int)l; return true; }
            if (v is decimal) { decimal m = (decimal)v; if (decimal.Truncate(m) != m || m < int.MinValue || m > int.MaxValue) return false; result = (int)m; return true; }
            if (v is double) { double d = (double)v; if (double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d || d < int.MinValue || d > int.MaxValue) return false; result = (int)d; return true; }
            return false;
        }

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
            } catch (Exception ex) { a.AuditWarning = "vts_config.json 解析异常(" + ex.Message + ")"; }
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
                    e["Value"] = false; dirty = true; changes.Add("关闭 VTS 高 GPU 优先级");
                }
            }

            // M-R14: Check BOTH width >= targetW AND height >= targetH (and strictly larger area using long) so portrait 960x1080 is never widened!
            if (cfg.DownscaleVtsWebcam) {
                string targetRes = AllowedWebcamResolutions.Contains(cfg.TargetWebcamRes) ? cfg.TargetWebcamRes : "1280 x 720";
                var resEntry = GetUniqueEntry(idx, "Config_Webcam_Resolution");
                int cw, ch, tw, th;
                if (resEntry != null && resEntry["Value"] is string &&
                    TryParseResolution((string)resEntry["Value"], out cw, out ch) &&
                    TryParseResolution(targetRes, out tw, out th) &&
                    cw >= tw && ch >= th && ((long)cw * ch > (long)tw * th)) {
                    string prev = (string)resEntry["Value"];
                    resEntry["Value"] = targetRes;
                    dirty = true;
                    changes.Add("面捕输入 " + prev + "→" + targetRes);
                }
            }

            // M-R14: Tracking quality is now its own independent explicit switch
            if (cfg.LowerVtsTrackingQuality) {
                var qEntry = GetUniqueEntry(idx, "Config_Webcam_Tracking_Quality");
                if (qEntry != null && qEntry["Value"] is string && (string)qEntry["Value"] == "Level_6") {
                    qEntry["Value"] = "Level_4"; dirty = true; changes.Add("追踪档位 Level_6→Level_4");
                }
            }

            if (cfg.LimitVtsWindow720p) {
                var ex = GetUniqueEntry(idx, "Config_SetWindowResX");
                var ey = GetUniqueEntry(idx, "Config_SetWindowResY");
                int wx, wy, nw, nh;
                if (ex != null && ey != null && TryExactInt(ex["Value"], out wx) && TryExactInt(ey["Value"], out wy) &&
                    ComputeDownscaledWindow(wx, wy, 1280, 720, out nw, out nh)) {
                    ex["Value"] = nw; ey["Value"] = nh; dirty = true;
                    changes.Add(string.Format("窗口等比缩至 {0}×{1}", nw, nh));
                }
            }

            if (cfg.DisableUnusedVtsMicRecord) {
                var useMic = GetUniqueEntry(idx, "Config_UseMicrophone");
                var recMic = GetUniqueEntry(idx, "Config_RecordMicrophone");
                if (useMic != null && recMic != null && useMic["Value"] is bool && recMic["Value"] is bool &&
                    !(bool)useMic["Value"] && (bool)recMic["Value"]) {
                    recMic["Value"] = false; dirty = true; changes.Add("关闭闲置麦克风录音");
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
                    emRes["Value"] = 4096; emCnt["Value"] = 64; dirty = true;
                    changes.Add("遮罩 8K/256→4K/64（最近日志峰值 " + used + "，切换复杂模型前请复核）");
                }
            }

            if (cfg.ManageVtsSpout) {
                var sp = GetUniqueEntry(idx, "Config_Spout_On");
                if (sp != null && sp["Value"] is bool && (bool)sp["Value"] != cfg.EnableVtsSpout) {
                    sp["Value"] = cfg.EnableVtsSpout; dirty = true;
                    changes.Add(cfg.EnableVtsSpout ? "开启 Spout2 直通输出" : "关闭 Spout2 输出");
                }
            }

            if (dirty) {
                planned.Add(new PlannedFileWrite {
                    Key = "vts_config.json", TargetPath = path,
                    ExpectedOriginalSha256 = BackupStore.Sha256Hex(rawBytes),
                    NewBytes = new UTF8Encoding(false).GetBytes(js.Serialize(root))
                });
            }
            return planned;
        }

        public static string Apply(AppConfig cfg, string customStreamingAssets = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsVtsRunning())
                throw new Exception("请先完全退出 VTube Studio（含面捕进程），再应用 Live2D 配置。");
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            List<string> changes;
            var planned = PlanWrites(cfg, sa, out changes);

            bool isRealVts = string.IsNullOrEmpty(customStreamingAssets);
            bool regChanged = false;
            if (isRealVts && cfg.LimitVtsWindow720p) {
                VtsWindowBackup origWin;
                if (SystemTuner.ApplyVtsUnityWindow720p(true, out origWin)) {
                    regChanged = true;
                    changes.Add("Unity 窗口模式→窗口化 1280×720");
                }
            }

            if (planned.Count == 0 && !regChanged)
                return "VTube Studio 已处于目标状态（或缺少日志未改遮罩），无需重复写入。";
            if (planned.Count > 0) BackupStore.CommitBatch(Scope, sa, planned);
            return "已应用 VTS 配置：" + string.Join(" · ", changes);
        }

        public static string RestoreLatest(string customStreamingAssets = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsVtsRunning())
                throw new Exception("请先完全退出 VTube Studio，再执行配置还原。");
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            if (string.IsNullOrEmpty(sa)) throw new Exception("未检测到 VTube Studio 安装目录。");
            int n = BackupStore.RestoreLatestSnapshot(Scope, sa);
            bool regRestored = string.IsNullOrEmpty(customStreamingAssets) && SystemTuner.RestoreVtsUnityWindowBackup();
            if (n == 0 && !regRestored) return "没有可还原的 VTS 独立操作快照。";
            var parts = new List<string>();
            if (n > 0) parts.Add("vts_config.json");
            if (regRestored) parts.Add("Unity 窗口注册表");
            return "已还原 VTS 配置：" + string.Join(" · ", parts);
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
        static string GetStr(Dictionary<string, List<Dictionary<string, object>>> idx, string key) { var e = GetUniqueEntry(idx, key); return e != null ? e["Value"] as string : null; }
        static int GetExactInt(Dictionary<string, List<Dictionary<string, object>>> idx, string key, int def) { var e = GetUniqueEntry(idx, key); int val; return e != null && TryExactInt(e["Value"], out val) ? val : def; }
        static bool? GetBool(Dictionary<string, List<Dictionary<string, object>>> idx, string key) { var e = GetUniqueEntry(idx, key); return e != null && e["Value"] is bool ? (bool?)e["Value"] : null; }
    }

    /// <summary>
    /// Pre-written, idempotent-retry unified batch coordinator (fixes H-R07, H-R08, H-R09).
    /// Writes UnifiedBatchManifest (including original GameMode registry state) BEFORE touching ANY component!
    /// Persists per-subtask restoration progress so partial failures converge cleanly on retry.
    /// </summary>
    public static class BatchOptimizer {
        public static string ApplyAll(AppConfig cfg) {
            string curMateRoot = AppPaths.MateAppData;
            string curVtsSa = AppPaths.FindVtsStreamingAssets();
            bool wantVts = cfg.UseLive2D && !string.IsNullOrEmpty(curVtsSa) && VtsOptimizer.Inspect(curVtsSa).Installed;

            if (MateOptimizer.IsMateRunning()) throw new Exception("请先完全退出「抖音直播伴侣」，再应用全部优化。");
            if (wantVts && VtsOptimizer.IsVtsRunning()) throw new Exception("请先完全退出「VTube Studio（含面捕）」，再应用全部优化。");

            List<string> mateNotes;
            var mateWrites = MateOptimizer.PlanWrites(cfg, curMateRoot, out mateNotes);
            List<string> vtsNotes = new List<string>();
            List<PlannedFileWrite> vtsWrites = new List<PlannedFileWrite>();
            if (wantVts) vtsWrites = VtsOptimizer.PlanWrites(cfg, curVtsSa, out vtsNotes);

            bool gmKnown;
            bool needGameMode = SystemTuner.ReadGameMode(out gmKnown) == false && gmKnown;
            bool needVtsWindow = wantVts && cfg.LimitVtsWindow720p &&
                SystemTuner.InspectVtsUnityWindow().Found &&
                (SystemTuner.InspectVtsUnityWindow().FullscreenMode != 3 || SystemTuner.InspectVtsUnityWindow().Width > 1280 || SystemTuner.InspectVtsUnityWindow().Height > 720);

            if (mateWrites.Count == 0 && vtsWrites.Count == 0 && !needGameMode && !needVtsWindow)
                return "所有配置均已处于目标状态，无需写入。";

            // 高-01: Pre-allocate ALL sub-transaction IDs BEFORE touching ANY file or registry key!
            string preMateTx = mateWrites.Count > 0 ? BackupStore.AllocateTxId(MateOptimizer.Scope) : "";
            string preVtsTx = vtsWrites.Count > 0 ? BackupStore.AllocateTxId(VtsOptimizer.Scope) : "";
            var batch = new UnifiedBatchManifest {
                MateSourceRoot = Path.GetFullPath(curMateRoot),
                MateTxId = preMateTx,
                VtsSourceRoot = string.IsNullOrEmpty(curVtsSa) ? "" : Path.GetFullPath(curVtsSa),
                VtsTxId = preVtsTx,
                GameModeOriginal = needGameMode ? SystemTuner.CaptureGameModeState() : null,
                VtsWindowOriginal = needVtsWindow ? SystemTuner.CaptureVtsUnityWindowState() : null
            };
            string batchFile = BackupStore.CreatePreparingUnifiedBatch(batch);

            try {
                if (mateWrites.Count > 0) {
                    BackupStore.CommitBatch(MateOptimizer.Scope, curMateRoot, mateWrites, batch.BatchId, preMateTx);
                }
                if (vtsWrites.Count > 0) {
                    BackupStore.CommitBatch(VtsOptimizer.Scope, curVtsSa, vtsWrites, batch.BatchId, preVtsTx);
                }
                if (needVtsWindow) {
                    batch.VtsWindowChanged = true;
                    BackupStore.UpdateUnifiedBatch(batchFile, batch);
                    VtsWindowBackup unused;
                    SystemTuner.ApplyVtsUnityWindow720p(false, out unused);
                    vtsNotes.Add("Unity 窗口化 1280×720");
                }
                if (needGameMode) {
                    batch.GameModeChanged = true;
                    BackupStore.UpdateUnifiedBatch(batchFile, batch);
                    SystemTuner.SetGameMode(true, false);
                }
                batch.State = "committed";
                BackupStore.UpdateUnifiedBatch(batchFile, batch);
            } catch (Exception ex) {
                var rbErrors = new List<string>();
                if (batch.GameModeChanged && batch.GameModeOriginal != null) {
                    try { SystemTuner.ApplyGameModeStateVerified(batch.GameModeOriginal); batch.GameModeRestored = true; }
                    catch (Exception rex) { rbErrors.Add("游戏模式回滚失败(" + rex.Message + ")"); }
                }
                if (batch.VtsWindowChanged && batch.VtsWindowOriginal != null) {
                    try { SystemTuner.RestoreVtsUnityWindowState(batch.VtsWindowOriginal); batch.VtsWindowRestored = true; }
                    catch (Exception rex) { rbErrors.Add("VTS 窗口注册表回滚失败(" + rex.Message + ")"); }
                }
                if (!string.IsNullOrEmpty(batch.VtsTxId)) {
                    try { BackupStore.RestoreByTxId(VtsOptimizer.Scope, curVtsSa, batch.VtsTxId); batch.VtsRestored = true; }
                    catch (FileNotFoundException) { batch.VtsRestored = true; }
                    catch (Exception rex) { rbErrors.Add("VTS 回滚失败(" + rex.Message + ")"); }
                }
                if (!string.IsNullOrEmpty(batch.MateTxId)) {
                    try { BackupStore.RestoreByTxId(MateOptimizer.Scope, curMateRoot, batch.MateTxId); batch.MateRestored = true; }
                    catch (FileNotFoundException) { batch.MateRestored = true; }
                    catch (Exception rex) { rbErrors.Add("伴侣回滚失败(" + rex.Message + ")"); }
                }
                batch.State = rbErrors.Count == 0 ? "restored" : "restoring";
                try { BackupStore.UpdateUnifiedBatch(batchFile, batch); } catch { }
                string tail = rbErrors.Count == 0
                    ? "已按批次编号完整回滚全部变更。"
                    : "警告：部分补偿失败（" + string.Join("；", rbErrors) + "），批次清单已保留供重试还原。";
                throw new Exception("批量应用失败：" + ex.Message + "（" + tail + "）", ex);
            }

            var summary = new List<string>();
            if (mateNotes.Count > 0) summary.Add("伴侣：" + string.Join("、", mateNotes));
            if (vtsNotes.Count > 0) summary.Add("VTS：" + string.Join("、", vtsNotes));
            if (needGameMode) summary.Add("已开启 Windows 游戏模式");
            return string.Join(" | ", summary);
        }

        public static string RestoreAll() {
            string curMateRoot = AppPaths.MateAppData;
            string curVtsSa = AppPaths.FindVtsStreamingAssets();

            string batchFile;
            var batch = BackupStore.LoadLatestActionableUnifiedBatch(out batchFile);
            if (batch != null) {
                // 高-04: Refuse clobbering newer standalone optimizations applied AFTER this unified batch!
                if (!string.IsNullOrEmpty(batch.MateTxId) && !batch.MateRestored &&
                    BackupStore.HasNewerStandaloneSnapshotThan(MateOptimizer.Scope, curMateRoot, BackupStore.GetSnapshotSequence(MateOptimizer.Scope, batch.MateTxId)))
                    throw new InvalidOperationException("检测到在批次 " + batch.BatchId + " 之后单独应用过伴侣优化，请先在 02 卡片还原最新独立快照。");
                if (!string.IsNullOrEmpty(batch.VtsTxId) && !batch.VtsRestored && !string.IsNullOrEmpty(curVtsSa) &&
                    BackupStore.HasNewerStandaloneSnapshotThan(VtsOptimizer.Scope, curVtsSa, BackupStore.GetSnapshotSequence(VtsOptimizer.Scope, batch.VtsTxId)))
                    throw new InvalidOperationException("检测到在批次 " + batch.BatchId + " 之后单独应用过 VTS 优化，请先在 03 卡片还原最新独立快照。");

                bool needMate = !string.IsNullOrEmpty(batch.MateTxId) && !batch.MateRestored;
                bool needVts = !string.IsNullOrEmpty(batch.VtsTxId) && !batch.VtsRestored;
                bool needVtsWin = batch.VtsWindowChanged && !batch.VtsWindowRestored && batch.VtsWindowOriginal != null;
                bool needGm = batch.GameModeChanged && !batch.GameModeRestored && batch.GameModeOriginal != null;

                if (needMate && MateOptimizer.IsMateRunning())
                    throw new Exception("请先完全退出「抖音直播伴侣」，再还原批次 " + batch.BatchId + "。");
                if ((needVts || needVtsWin) && VtsOptimizer.IsVtsRunning())
                    throw new Exception("请先完全退出「VTube Studio」，再还原批次 " + batch.BatchId + "。");

                batch.State = "restoring";
                BackupStore.UpdateUnifiedBatch(batchFile, batch);

                var done = new List<string>();
                var errors = new List<string>();

                if (needMate) {
                    try {
                        int n = BackupStore.RestoreByTxId(MateOptimizer.Scope, curMateRoot, batch.MateTxId);
                        batch.MateRestored = true;
                        BackupStore.UpdateUnifiedBatch(batchFile, batch);
                        if (n > 0) done.Add("伴侣 " + n + " 个文件");
                    } catch (FileNotFoundException) {
                        if (batch.State == "preparing") { batch.MateRestored = true; BackupStore.UpdateUnifiedBatch(batchFile, batch); }
                        else errors.Add("伴侣：未找到事务 " + batch.MateTxId);
                    } catch (Exception ex) { errors.Add("伴侣：" + ex.Message); }
                }
                if (needVts) {
                    try {
                        if (string.IsNullOrEmpty(curVtsSa)) throw new Exception("未检测到当前 VTS 安装目录");
                        int n = BackupStore.RestoreByTxId(VtsOptimizer.Scope, curVtsSa, batch.VtsTxId);
                        batch.VtsRestored = true;
                        BackupStore.UpdateUnifiedBatch(batchFile, batch);
                        if (n > 0) done.Add("VTS " + n + " 个文件");
                    } catch (Exception ex) { errors.Add("VTS：" + ex.Message); }
                }
                if (needVtsWin) {
                    try {
                        SystemTuner.RestoreVtsUnityWindowState(batch.VtsWindowOriginal);
                        batch.VtsWindowRestored = true;
                        BackupStore.UpdateUnifiedBatch(batchFile, batch);
                        done.Add("VTS Unity 窗口注册表");
                    } catch (Exception ex) { errors.Add("VTS 窗口注册表：" + ex.Message); }
                }
                if (needGm) {
                    try {
                        SystemTuner.ApplyGameModeStateVerified(batch.GameModeOriginal);
                        batch.GameModeRestored = true;
                        BackupStore.UpdateUnifiedBatch(batchFile, batch);
                        done.Add("Windows 游戏模式");
                    } catch (Exception ex) { errors.Add("游戏模式：" + ex.Message); }
                }

                if (errors.Count > 0) {
                    throw new Exception("批次 " + batch.BatchId + " 部分还原失败（已完成项已记录，可直接重试剩余项）：成功 [" +
                        string.Join("、", done) + "]；失败 [" + string.Join("；", errors) + "]");
                }
                batch.State = "restored";
                BackupStore.UpdateUnifiedBatch(batchFile, batch);
                return "已按批次 " + batch.BatchId + " 完整还原：" + (done.Count == 0 ? "全部子项此前均已完成" : string.Join(" · ", done));
            }

            bool hasMate = BackupStore.HasCommittedSnapshot(MateOptimizer.Scope, curMateRoot);
            bool hasVts = !string.IsNullOrEmpty(curVtsSa) && BackupStore.HasCommittedSnapshot(VtsOptimizer.Scope, curVtsSa);
            if (hasMate && MateOptimizer.IsMateRunning()) throw new Exception("请先完全退出「抖音直播伴侣」，再执行还原。");
            if (hasVts && VtsOptimizer.IsVtsRunning()) throw new Exception("请先完全退出「VTube Studio」，再执行还原。");

            var parts = new List<string>();
            if (hasMate) { int m = BackupStore.RestoreLatestSnapshot(MateOptimizer.Scope, curMateRoot); if (m > 0) parts.Add("伴侣 " + m + " 个文件"); }
            if (hasVts) { int v = BackupStore.RestoreLatestSnapshot(VtsOptimizer.Scope, curVtsSa); if (v > 0) parts.Add("VTS " + v + " 个文件"); }
            if (SystemTuner.RestoreVtsUnityWindowBackup()) parts.Add("VTS Unity 窗口注册表");
            if (SystemTuner.RestoreGameModeBackup()) parts.Add("Windows 游戏模式");
            return parts.Count == 0 ? "没有可还原的操作快照或系统变更。" : "已还原：" + string.Join(" · ", parts);
        }
    }
}
