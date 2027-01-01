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
    /// Hardened VTube Studio optimizer (0.6.5):
    /// - Enforces strict (ArraySection, Key, ValueType) mapping (fixes 中-06).
    /// - Unifies vts_config.json + Unity Registry inside ONE coordinated transaction (fixes 高-04).
    /// - Shares proportional 720p sizing with SystemTuner & SafeLaunch (fixes 中-05).
    /// </summary>
    public static class VtsOptimizer {
        public const string Scope = "vts";
        static readonly string[] AllowedWebcamResolutions = { "1280 x 720", "640 x 480" };

        static readonly HashSet<string> KnownSettingArrays = new HashSet<string>(StringComparer.Ordinal) {
            "StringData", "IntData", "FloatData", "BoolData"
        };

        sealed class IndexedEntry {
            public string ArrayName;
            public Dictionary<string, object> Entry;
        }

        public static bool IsVtsRunning() {
            return AppPaths.IsProcessRunning("VTube Studio", "ExpressionApp", "facetracker");
        }

        public static string FormatTrackingQuality(string raw) {
            if (string.IsNullOrEmpty(raw) || raw == "未知") return "未知";
            if (raw == "Level_6") return "NVIDIA Broadcast (RTX)";
            if (raw == "Level_7") return "NVIDIA Broadcast V3";
            if (raw.StartsWith("Level_")) return "OpenSeeFace " + raw.Replace("Level_", "档位 ");
            return raw;
        }

        static JavaScriptSerializer NewJson() {
            return new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        }

        // Old versions could back up a CPU tracking mode. Never put that mode back over RTX.
        // Validate both typed entries, then patch only the value in the restore payload.
        // The archive and its original checksum remain untouched.
        internal static byte[] PreserveBroadcast(byte[] current, byte[] snapshot) {
            const string key = "Config_Webcam_Tracking_Quality";
            var utf8 = new UTF8Encoding(false, true);
            var js = NewJson();
            Func<string, string> tracking = s => GetStr(IndexEntries(
                js.Deserialize<Dictionary<string, object>>(s.TrimStart('\uFEFF'))), key);
            string text = utf8.GetString(snapshot);
            string prior = tracking(text);
            if (prior == null || !Regex.IsMatch(prior, @"^Level_[1-5]$") || tracking(utf8.GetString(current)) != "Level_6")
                return snapshot;
            // Preserve exact formatting and BOM even when the same literal occurs in unrelated fields.
            var candidates = Regex.Matches(text, "\"Value\"\\s*:\\s*\"(" + prior + ")\"");
            if (candidates.Count <= 64) {
                foreach (Match m in candidates) {
                    int pos = m.Groups[1].Index;
                    string result = text.Substring(0, pos) + "Level_6" + text.Substring(pos + prior.Length);
                    if (tracking(result) == "Level_6") return utf8.GetBytes(result);
                }
            }
            throw new InvalidDataException("旧快照中的面捕档位与 NVIDIA Broadcast 冲突，无法安全保留当前档位。");
        }

        static Dictionary<string, List<IndexedEntry>> IndexEntries(Dictionary<string, object> root) {
            var map = new Dictionary<string, List<IndexedEntry>>(StringComparer.Ordinal);
            if (root == null) return map;
            foreach (var kv in root) {
                if (!KnownSettingArrays.Contains(kv.Key)) continue;
                var list = kv.Value as IList;
                if (list == null) continue;
                foreach (var item in list) {
                    var entry = item as Dictionary<string, object>;
                    if (entry == null || !entry.ContainsKey("Key") || !entry.ContainsKey("Value")) continue;
                    string key = entry["Key"] as string;
                    if (string.IsNullOrEmpty(key)) continue;
                    List<IndexedEntry> bucket;
                    if (!map.TryGetValue(key, out bucket)) { bucket = new List<IndexedEntry>(); map[key] = bucket; }
                    bucket.Add(new IndexedEntry { ArrayName = kv.Key, Entry = entry });
                }
            }
            return map;
        }

        // 中-06: Require BOTH global key uniqueness across known arrays AND exact expected section array!
        static Dictionary<string, object> GetUniqueTypedEntry(Dictionary<string, List<IndexedEntry>> index, string expectedArray, string key) {
            List<IndexedEntry> bucket;
            if (!index.TryGetValue(key, out bucket) || bucket.Count != 1) return null;
            if (!string.Equals(bucket[0].ArrayName, expectedArray, StringComparison.Ordinal)) return null;
            return bucket[0].Entry;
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
                var e = GetUniqueTypedEntry(idx, "BoolData", "Config_SetGPUPriority");
                if (e != null && e["Value"] is bool && (bool)e["Value"]) {
                    e["Value"] = false; dirty = true; changes.Add("关闭 VTS 高 GPU 优先级");
                }
            }

            if (cfg.DownscaleVtsWebcam) {
                string targetRes = AllowedWebcamResolutions.Contains(cfg.TargetWebcamRes) ? cfg.TargetWebcamRes : "1280 x 720";
                var resEntry = GetUniqueTypedEntry(idx, "StringData", "Config_Webcam_Resolution");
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

            // Note: Level_6 is NVIDIA Broadcast RTX face tracking — NEVER downgrade Level_6 to CPU OpenSeeFace Level_4!

            if (cfg.LimitVtsWindow720p) {
                var ex = GetUniqueTypedEntry(idx, "IntData", "Config_SetWindowResX");
                var ey = GetUniqueTypedEntry(idx, "IntData", "Config_SetWindowResY");
                int wx, wy, nw, nh;
                if (ex != null && ey != null && TryExactInt(ex["Value"], out wx) && TryExactInt(ey["Value"], out wy) &&
                    ComputeDownscaledWindow(wx, wy, 1280, 720, out nw, out nh)) {
                    ex["Value"] = nw; ey["Value"] = nh; dirty = true;
                    changes.Add(string.Format("窗口等比缩至 {0}×{1}", nw, nh));
                }
            }

            if (cfg.DisableUnusedVtsMicRecord) {
                var useMic = GetUniqueTypedEntry(idx, "BoolData", "Config_UseMicrophone");
                var recMic = GetUniqueTypedEntry(idx, "BoolData", "Config_RecordMicrophone");
                if (useMic != null && recMic != null && useMic["Value"] is bool && recMic["Value"] is bool &&
                    !(bool)useMic["Value"] && (bool)recMic["Value"]) {
                    recMic["Value"] = false; dirty = true; changes.Add("关闭闲置麦克风录音");
                }
            }

            if (cfg.CompressVtsMask64) {
                int used = ReadMaxUsedMasks(sa);
                var emRes = GetUniqueTypedEntry(idx, "IntData", "Config_Live2DMaskTextureResolution");
                var emCnt = GetUniqueTypedEntry(idx, "IntData", "Config_Live2DMaskCount");
                int mr, mc;
                if (used >= 1 && used <= 64 && emRes != null && emCnt != null &&
                    TryExactInt(emRes["Value"], out mr) && TryExactInt(emCnt["Value"], out mc) &&
                    mr == 8192 && mc == 256) {
                    emRes["Value"] = 4096; emCnt["Value"] = 64; dirty = true;
                    changes.Add("遮罩 8K/256→4K/64（最近日志峰值 " + used + "，切换复杂模型前请复核）");
                }
            }

            if (cfg.ManageVtsSpout) {
                var sp = GetUniqueTypedEntry(idx, "BoolData", "Config_Spout_On");
                if (sp != null && sp["Value"] is bool && (bool)sp["Value"] != cfg.EnableVtsSpout) {
                    sp["Value"] = cfg.EnableVtsSpout; dirty = true;
                    changes.Add(cfg.EnableVtsSpout ? "开启 VTS 的 Spout2 发送" : "关闭 VTS 的 Spout2 发送");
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

        /// <summary>
        /// Coordinated VTS standalone apply: JSON + Unity Window Registry committed & rolled back in ONE transaction (fixes 高-04).
        /// </summary>
        public static string Apply(AppConfig cfg, string customStreamingAssets = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsVtsRunning())
                throw new Exception("请先完全退出 VTube Studio（含面捕进程），再应用 Live2D 配置。");
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            List<string> changes;
            var planned = PlanWrites(cfg, sa, out changes);

            bool isRealVts = string.IsNullOrEmpty(customStreamingAssets);
            int targetW = 1280, targetH = 720;
            bool needReg = isRealVts && cfg.LimitVtsWindow720p && SystemTuner.NeedsVtsUnityWindow720p(out targetW, out targetH);
            if (planned.Count == 0 && !needReg)
                return "VTube Studio 已处于目标状态（或缺少日志未改遮罩），无需重复写入。";

            VtsWindowBackup preCaptured = needReg ? SystemTuner.CaptureVtsUnityWindowState() : null;
            Func<VtsWindowBackup> regAction = null;
            if (needReg) {
                regAction = () => {
                    VtsWindowBackup orig;
                    int aw, ah;
                    SystemTuner.ApplyVtsUnityWindow720p(out orig, out aw, out ah);
                    changes.Add(string.Format("Unity 窗口化 {0}×{1}", aw, ah));
                    return orig;
                };
            }

            BackupStore.CommitBatch(Scope, sa, planned, "", null, 0, regAction, preCaptured);
            return "已应用 VTS 配置：" + string.Join(" · ", changes);
        }

        public static string RestoreLatest(string customStreamingAssets = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsVtsRunning())
                throw new Exception("请先完全退出 VTube Studio，再执行配置还原。");
            string sa = customStreamingAssets ?? AppPaths.FindVtsStreamingAssets();
            if (string.IsNullOrEmpty(sa)) throw new Exception("未检测到 VTube Studio 安装目录。");
            var res = BackupStore.RestoreLatestSnapshot(Scope, sa);
            if (res.Status == TxRestoreStatus.NeverStarted || (res.FilesRestored == 0 && !res.VtsWindowRestored))
                return "没有可还原的 VTS 独立操作快照。";
            var parts = new List<string>();
            if (res.FilesRestored > 0) parts.Add("vts_config.json");
            if (res.BroadcastPreserved) parts.Add("已保留 NVIDIA Broadcast 面捕");
            if (res.VtsWindowRestored) parts.Add("Unity 窗口注册表");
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
        static string GetStr(Dictionary<string, List<IndexedEntry>> idx, string key) { var e = GetUniqueTypedEntry(idx, "StringData", key); return e != null ? e["Value"] as string : null; }
        static int GetExactInt(Dictionary<string, List<IndexedEntry>> idx, string key, int def) { var e = GetUniqueTypedEntry(idx, "IntData", key); int val; return e != null && TryExactInt(e["Value"], out val) ? val : def; }
        static bool? GetBool(Dictionary<string, List<IndexedEntry>> idx, string key) { var e = GetUniqueTypedEntry(idx, "BoolData", key); return e != null && e["Value"] is bool ? (bool?)e["Value"] : null; }
    }

    /// <summary>
    /// Pre-written unified batch coordinator with per-subtask stages, raw-JSON backup validation, and bidirectional GlobalSeq ordering (0.6.5).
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
            int targetW, targetH;
            bool needVtsWindow = wantVts && cfg.LimitVtsWindow720p && SystemTuner.NeedsVtsUnityWindow720p(out targetW, out targetH);

            if (mateWrites.Count == 0 && vtsWrites.Count == 0 && !needGameMode && !needVtsWindow)
                return "所有配置均已处于目标状态，无需写入。";

            long batchGlobalSeq = BackupStore.NextGlobalSeq();
            string preMateTx = mateWrites.Count > 0 ? BackupStore.AllocateTxId(MateOptimizer.Scope) : "";
            string preVtsTx = vtsWrites.Count > 0 ? BackupStore.AllocateTxId(VtsOptimizer.Scope) : "";

            var batch = new UnifiedBatchManifest {
                SchemaVersion = 2,
                GlobalSeq = batchGlobalSeq,
                MateSourceRoot = Path.GetFullPath(curMateRoot),
                MateTxId = preMateTx,
                MateStage = mateWrites.Count > 0 ? "planned" : "none",
                VtsSourceRoot = string.IsNullOrEmpty(curVtsSa) ? "" : Path.GetFullPath(curVtsSa),
                VtsTxId = preVtsTx,
                VtsStage = vtsWrites.Count > 0 ? "planned" : "none",
                GameModeStage = "none",
                GameModeOriginal = needGameMode ? SystemTuner.CaptureGameModeState() : null,
                VtsWindowStage = "none",
                VtsWindowOriginal = needVtsWindow ? SystemTuner.CaptureVtsUnityWindowState() : null
            };
            string batchFile = BackupStore.CreatePreparingUnifiedBatch(batch);

            try {
                if (mateWrites.Count > 0) {
                    BackupStore.CommitBatch(MateOptimizer.Scope, curMateRoot, mateWrites, batch.BatchId, preMateTx, batchGlobalSeq);
                    batch.MateStage = "committed";
                    BackupStore.UpdateUnifiedBatch(batchFile, batch);
                }
                if (vtsWrites.Count > 0) {
                    BackupStore.CommitBatch(VtsOptimizer.Scope, curVtsSa, vtsWrites, batch.BatchId, preVtsTx, batchGlobalSeq);
                    batch.VtsStage = "committed";
                    BackupStore.UpdateUnifiedBatch(batchFile, batch);
                }
                if (needVtsWindow) {
                    batch.VtsWindowChanged = true;
                    batch.VtsWindowStage = "applied";
                    BackupStore.UpdateUnifiedBatch(batchFile, batch);
                    VtsWindowBackup unused;
                    int aw, ah;
                    SystemTuner.ApplyVtsUnityWindow720p(out unused, out aw, out ah);
                    vtsNotes.Add(string.Format("Unity 窗口化 {0}×{1}", aw, ah));
                }
                if (needGameMode) {
                    batch.GameModeChanged = true;
                    batch.GameModeStage = "applied";
                    BackupStore.UpdateUnifiedBatch(batchFile, batch);
                    SystemTuner.SetGameMode(true, false);
                }
                batch.State = "committed";
                BackupStore.UpdateUnifiedBatch(batchFile, batch);
            } catch (Exception ex) {
                var rbErrors = new List<string>();
                if (batch.GameModeChanged && batch.GameModeOriginal != null) {
                    try { SystemTuner.ApplyGameModeStateVerified(batch.GameModeOriginal); batch.GameModeRestored = true; batch.GameModeStage = "restored"; }
                    catch (Exception rex) { rbErrors.Add("游戏模式回滚失败(" + rex.Message + ")"); }
                }
                if (batch.VtsWindowChanged && batch.VtsWindowOriginal != null) {
                    try { SystemTuner.RestoreVtsUnityWindowState(batch.VtsWindowOriginal); batch.VtsWindowRestored = true; batch.VtsWindowStage = "restored"; }
                    catch (Exception rex) { rbErrors.Add("VTS 窗口注册表回滚失败(" + rex.Message + ")"); }
                }
                // 高-02: Use RestoreByTxIdDetailed — NEVER treat missing snapshot file inside an existing txDir as restored!
                if (!string.IsNullOrEmpty(batch.VtsTxId) && !batch.VtsRestored) {
                    var res = BackupStore.RestoreByTxIdDetailed(VtsOptimizer.Scope, curVtsSa, batch.VtsTxId, batch.BatchId);
                    if (res.Status == TxRestoreStatus.Restored || res.Status == TxRestoreStatus.AlreadyRestored ||
                        (res.Status == TxRestoreStatus.NeverStarted && batch.VtsStage == "planned")) {
                        batch.VtsRestored = true; batch.VtsStage = "restored";
                    } else {
                        rbErrors.Add("VTS 回滚失败(" + res.Message + ")");
                    }
                }
                if (!string.IsNullOrEmpty(batch.MateTxId) && !batch.MateRestored) {
                    var res = BackupStore.RestoreByTxIdDetailed(MateOptimizer.Scope, curMateRoot, batch.MateTxId, batch.BatchId);
                    if (res.Status == TxRestoreStatus.Restored || res.Status == TxRestoreStatus.AlreadyRestored ||
                        (res.Status == TxRestoreStatus.NeverStarted && batch.MateStage == "planned")) {
                        batch.MateRestored = true; batch.MateStage = "restored";
                    } else {
                        rbErrors.Add("伴侣回滚失败(" + res.Message + ")");
                    }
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

        /// <summary>
        /// Restores ALL active backup layers in strict reverse GlobalSeq order until original baseline is reached (fixes multi-layer restore confusion!).
        /// </summary>
        public static string RestoreAllToInitial() {
            string curMateRoot = AppPaths.MateAppData;
            string curVtsSa = AppPaths.FindVtsStreamingAssets();

            // Pre-check running apps once before touching anything
            if (BackupStore.CountActiveUndoLayers(curMateRoot, curVtsSa) == 0)
                return "当前已是最初默认状态，没有待还原的备份。";

            if (MateOptimizer.IsMateRunning())
                throw new Exception("请先完全退出「抖音直播伴侣」，再执行一键彻底还原。");
            if (!string.IsNullOrEmpty(curVtsSa) && VtsOptimizer.IsVtsRunning())
                throw new Exception("请先完全退出「VTube Studio（含面捕进程）」，再执行一键彻底还原。");

            var steps = new List<string>();
            for (int guard = 0; guard < 32; guard++) {
                string batchFile;
                Dictionary<string, object> rawBatchDict;
                var batch = BackupStore.LoadLatestActionableUnifiedBatch(out batchFile, out rawBatchDict);
                long batchSeq = batch != null ? batch.GlobalSeq : -1;
                long mateSeq = BackupStore.GetLatestStandaloneGlobalSeq(MateOptimizer.Scope, curMateRoot);
                long vtsSeq = !string.IsNullOrEmpty(curVtsSa) ? BackupStore.GetLatestStandaloneGlobalSeq(VtsOptimizer.Scope, curVtsSa) : -1;
                long gmSeq = SystemTuner.HasStandaloneGameModeBackupNewerThan(-1) ? SystemTuner.ReadStandaloneGameModeGlobalSeqFloor() : -1;

                long topSeq = Math.Max(Math.Max(batchSeq, mateSeq), Math.Max(vtsSeq, gmSeq));
                if (topSeq < 0) break;

                if (batch != null && batchSeq >= mateSeq && batchSeq >= vtsSeq && batchSeq >= gmSeq) {
                    steps.Add(RestoreAll());
                } else if (vtsSeq >= mateSeq && vtsSeq >= gmSeq && vtsSeq >= 0) {
                    var vr = BackupStore.RestoreLatestSnapshot(VtsOptimizer.Scope, curVtsSa);
                    var vp = new List<string>();
                    if (vr.FilesRestored > 0) vp.Add("VTS 配置");
                    if (vr.BroadcastPreserved) vp.Add("已保留 NVIDIA Broadcast 面捕");
                    if (vr.VtsWindowRestored) vp.Add("VTS 原始窗口/2K 全屏");
                    if (vp.Count > 0) steps.Add(string.Join(" + ", vp));
                } else if (mateSeq >= gmSeq && mateSeq >= 0) {
                    var mr = BackupStore.RestoreLatestSnapshot(MateOptimizer.Scope, curMateRoot);
                    if (mr.FilesRestored > 0) steps.Add("伴侣 " + mr.FilesRestored + " 个原文件");
                } else if (gmSeq >= 0) {
                    if (SystemTuner.RestoreGameModeBackup()) steps.Add("Windows 游戏模式");
                } else {
                    break;
                }
            }
            if (steps.Count == 0) return "当前已是最初默认状态，没有待还原的备份。";
            return string.Format("已彻底还原全部 {0} 层历史变更至最初默认：{1}", steps.Count, string.Join(" → ", steps));
        }

        public static string RestoreAll() {
            string curMateRoot = AppPaths.MateAppData;
            string curVtsSa = AppPaths.FindVtsStreamingAssets();

            string batchFile;
            Dictionary<string, object> rawBatchDict;
            var batch = BackupStore.LoadLatestActionableUnifiedBatch(out batchFile, out rawBatchDict);
            if (batch != null) {
                // A-H06: Strictly validate UnifiedBatchManifest SchemaVersion, BatchId & stage coherence BEFORE touching disk/registry!
                BackupStore.ValidateUnifiedBatchManifestRaw(rawBatchDict, batch, batchFile);
                // 高-09: Bidirectional GlobalSeq guard against any newer standalone operation
                if (!string.IsNullOrEmpty(batch.MateTxId) && !batch.MateRestored &&
                    BackupStore.HasNewerStandaloneSnapshotThanGlobal(MateOptimizer.Scope, curMateRoot, batch.GlobalSeq))
                    throw new InvalidOperationException("检测到在批次 " + batch.BatchId + " 之后单独应用过伴侣优化，请先在 02 标签页还原最新独立快照。");
                if (((!string.IsNullOrEmpty(batch.VtsTxId) && !batch.VtsRestored) || (batch.VtsWindowChanged && !batch.VtsWindowRestored)) &&
                    !string.IsNullOrEmpty(curVtsSa) &&
                    BackupStore.HasNewerStandaloneSnapshotThanGlobal(VtsOptimizer.Scope, curVtsSa, batch.GlobalSeq))
                    throw new InvalidOperationException("检测到在批次 " + batch.BatchId + " 之后单独应用过 VTS 优化，请先在 03 标签页还原最新独立快照。");
                if (batch.GameModeChanged && !batch.GameModeRestored &&
                    SystemTuner.HasStandaloneGameModeBackupNewerThan(batch.GlobalSeq))
                    throw new InvalidOperationException("检测到在批次 " + batch.BatchId + " 之后单独调整过游戏模式，请先还原独立游戏模式备份。");

                bool needMate = !string.IsNullOrEmpty(batch.MateTxId) && !batch.MateRestored;
                bool needVts = !string.IsNullOrEmpty(batch.VtsTxId) && !batch.VtsRestored;
                bool needVtsWin = (batch.VtsWindowChanged || batch.VtsWindowStage == "applied") && !batch.VtsWindowRestored;
                bool needGm = (batch.GameModeChanged || batch.GameModeStage == "applied") && !batch.GameModeRestored;

                // 高-05 & 高-06: Strictly validate nested GameModeOriginal & VtsWindowOriginal from raw JSON BEFORE touching anything!
                GameModeBackup validatedGm = null;
                if (needGm) {
                    object rawGm;
                    if (rawBatchDict == null || !rawBatchDict.TryGetValue("GameModeOriginal", out rawGm) || !(rawGm is Dictionary<string, object>))
                        throw new InvalidDataException("统一批次 " + batch.BatchId + " 标记已修改游戏模式但缺少有效原始备份，已拒绝还原。");
                    validatedGm = SystemTuner.ValidateGameModeBackupRaw((Dictionary<string, object>)rawGm);
                }
                VtsWindowBackup validatedVtsWin = null;
                if (needVtsWin) {
                    object rawWin;
                    if (rawBatchDict == null || !rawBatchDict.TryGetValue("VtsWindowOriginal", out rawWin) || !(rawWin is Dictionary<string, object>))
                        throw new InvalidDataException("统一批次 " + batch.BatchId + " 标记已修改 VTS Unity 窗口但缺少有效原始备份，已拒绝还原。");
                    validatedVtsWin = SystemTuner.ValidateVtsWindowBackupRaw((Dictionary<string, object>)rawWin);
                }

                if (needMate && MateOptimizer.IsMateRunning())
                    throw new Exception("请先完全退出「抖音直播伴侣」，再还原批次 " + batch.BatchId + "。");
                if ((needVts || needVtsWin) && VtsOptimizer.IsVtsRunning())
                    throw new Exception("请先完全退出「VTube Studio」，再还原批次 " + batch.BatchId + "。");

                // 高-01: Preserve previous batch state BEFORE transitioning to "restoring"!
                string prevBatchState = batch.State;
                batch.State = "restoring";
                BackupStore.UpdateUnifiedBatch(batchFile, batch);

                var done = new List<string>();
                var errors = new List<string>();

                if (needMate) {
                    var res = BackupStore.RestoreByTxIdDetailed(MateOptimizer.Scope, curMateRoot, batch.MateTxId, batch.BatchId);
                    bool unstartedAllowed = res.Status == TxRestoreStatus.NeverStarted &&
                        (batch.MateStage == "planned" || (string.IsNullOrEmpty(batch.MateStage) && prevBatchState == "preparing"));
                    if (res.Status == TxRestoreStatus.Restored || res.Status == TxRestoreStatus.AlreadyRestored || unstartedAllowed) {
                        batch.MateRestored = true;
                        batch.MateStage = "restored";
                        BackupStore.UpdateUnifiedBatch(batchFile, batch);
                        if (res.FilesRestored > 0) done.Add("伴侣 " + res.FilesRestored + " 个文件");
                    } else {
                        errors.Add("伴侣：" + res.Message);
                    }
                }
                if (needVts) {
                    if (string.IsNullOrEmpty(curVtsSa)) {
                        errors.Add("VTS：未检测到当前 VTS 安装目录");
                    } else {
                        var res = BackupStore.RestoreByTxIdDetailed(VtsOptimizer.Scope, curVtsSa, batch.VtsTxId, batch.BatchId);
                        bool unstartedAllowed = res.Status == TxRestoreStatus.NeverStarted &&
                            (batch.VtsStage == "planned" || (string.IsNullOrEmpty(batch.VtsStage) && prevBatchState == "preparing"));
                        if (res.Status == TxRestoreStatus.Restored || res.Status == TxRestoreStatus.AlreadyRestored || unstartedAllowed) {
                            batch.VtsRestored = true;
                            batch.VtsStage = "restored";
                            BackupStore.UpdateUnifiedBatch(batchFile, batch);
                            if (res.FilesRestored > 0) done.Add("VTS " + res.FilesRestored + " 个文件");
                            if (res.BroadcastPreserved) done.Add("已保留 NVIDIA Broadcast 面捕");
                        } else {
                            errors.Add("VTS：" + res.Message);
                        }
                    }
                }
                if (needVtsWin) {
                    try {
                        SystemTuner.RestoreVtsUnityWindowState(validatedVtsWin);
                        batch.VtsWindowRestored = true;
                        batch.VtsWindowStage = "restored";
                        BackupStore.UpdateUnifiedBatch(batchFile, batch);
                        done.Add("VTS Unity 窗口注册表");
                    } catch (Exception ex) { errors.Add("VTS 窗口注册表：" + ex.Message); }
                }
                if (needGm) {
                    try {
                        SystemTuner.ApplyGameModeStateVerified(validatedGm);
                        batch.GameModeRestored = true;
                        batch.GameModeStage = "restored";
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
                return "已按批次 " + batch.BatchId + " 完整还原：" + (done.Count == 0 ? "全部子项此前均已完成或未实际修改" : string.Join(" · ", done));
            }

            bool hasMate = BackupStore.HasCommittedSnapshot(MateOptimizer.Scope, curMateRoot);
            bool hasVts = !string.IsNullOrEmpty(curVtsSa) && BackupStore.HasCommittedSnapshot(VtsOptimizer.Scope, curVtsSa);
            if (hasMate && MateOptimizer.IsMateRunning()) throw new Exception("请先完全退出「抖音直播伴侣」，再执行还原。");
            if (hasVts && VtsOptimizer.IsVtsRunning()) throw new Exception("请先完全退出「VTube Studio」，再执行还原。");

            var parts = new List<string>();
            if (hasMate) {
                var m = BackupStore.RestoreLatestSnapshot(MateOptimizer.Scope, curMateRoot);
                if (m.FilesRestored > 0) parts.Add("伴侣 " + m.FilesRestored + " 个文件");
            }
            if (hasVts) {
                var v = BackupStore.RestoreLatestSnapshot(VtsOptimizer.Scope, curVtsSa);
                if (v.FilesRestored > 0) parts.Add("VTS " + v.FilesRestored + " 个文件");
                if (v.BroadcastPreserved) parts.Add("已保留 NVIDIA Broadcast 面捕");
                if (v.VtsWindowRestored) parts.Add("VTS Unity 窗口注册表");
            }
            if (SystemTuner.RestoreGameModeBackup()) parts.Add("Windows 游戏模式");
            return parts.Count == 0 ? "没有可还原的操作快照或系统变更。" : "已还原：" + string.Join(" · ", parts);
        }
    }
}
