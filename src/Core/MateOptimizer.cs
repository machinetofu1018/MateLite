using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace MateLite.Core {
    public sealed class MateAudit {
        // Configured sources only. Hidden items may still capture, and visible ones may fail.
        internal readonly List<CaptureMaterial> Materials = new List<CaptureMaterial>();
        public bool Installed;
        public string AuditWarning = "";
        public string Version = "";
        public string Resolution = "未知";
        public int Fps = -1;
        public string Encoder = "未知";
        public string EncoderCore = "未知";
        public bool IsNvenc;
        public string Preset = "未知";
        public int Bitrate = -1;
        public bool? LookAhead;
        public bool? PsychoVisual;
        public bool? UseLynxFlyMicGift;
        public int EnabledAiCount = -1;
        public int EnabledGiftAnimCount = -1;
        public int GameSourceCount;
        public int DuplicateGameSources;
        public int HiddenGameSources;
        public string CaptureSummary = "未知";
        public bool HasBackup;
        public bool SpoutPluginAvailable;
    }

    internal sealed class CaptureMaterial {
        internal string Exe, Kind;
        internal bool Hidden, ChromaKey;
    }

    /// <summary>
    /// Hardened structured-JSON optimizer for Douyin Live Companion (0.6.3).
    /// - Leave useEffectComposer and useLynxFlyMicGift untouched. Both reset on restart.
    /// - Strict type checking distinguishes missing encoder fields vs invalid non-string types (fixes M-R12).
    /// </summary>
    public static class MateOptimizer {
        public const string Scope = "mate";
        static readonly string[] HigherNvencPresets = { "p5", "p6", "p7" };

        static string SettingsPath(string appData) { return Path.Combine(appData, @"storage\settings.json"); }
        static string AtomPath(string appData) { return Path.Combine(appData, @"storage\live-atom-settings.json"); }
        static string MateLabPath(string appData) { return Path.Combine(appData, @"WBStore\mateLabStore.json"); }
        static string MessagePath(string appData) { return Path.Combine(appData, @"WBStore\messageStyleStore.json"); }
        static string SourcePath(string appData) { return Path.Combine(appData, @"WBStore\sourceStore.json"); }

        static readonly string[] AiKeys = {
            "enableAISummary", "enableAiComment", "gameHighlightEnabled",
            "gameHighlightBacktrackingEnabled", "enableVoiceTrigger"
        };

        static readonly string[] GiftKeys = {
            "showGiftEffect", "showNormalGiftEffect", "showFlyMicGiftEffect", "showFaceGiftEffect",
            "showReservationLiveMessage", "showPopularityBonusPointsMessage", "showLuckyBagMessage", "showFansclubMessage"
        };

        public static bool IsMateRunning() {
            return AppPaths.IsProcessRunning("直播伴侣", "MediaSDK_Server", "直播伴侣 Launcher");
        }

        static JavaScriptSerializer NewJson() {
            return new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        }

        /// <summary>
        /// Strict non-conflicting NVENC verification; rejects wrong non-string types on ANY encoder field (fixes M-R12).
        /// </summary>
        static bool IsStrictNvencEncoder(Dictionary<string, object> d) {
            if (d == null) return false;
            string core, newEnc, oldEnc;
            if (!TryStrictOptionalString(d, "encoderCore", out core)) return false;
            if (!TryStrictOptionalString(d, "newVideoEnc", out newEnc)) return false;
            if (!TryStrictOptionalString(d, "videoEnc", out oldEnc)) return false;

            bool corePresent = !string.IsNullOrEmpty(core);
            bool newEncPresent = !string.IsNullOrEmpty(newEnc);
            bool oldEncPresent = !string.IsNullOrEmpty(oldEnc);
            if (!corePresent && !newEncPresent && !oldEncPresent) return false;

            Func<string, bool> isKnownNvenc = s =>
                string.Equals(s, "HEVC_NVENC_EX", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "H264_NVENC_EX", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "NVENC_H264", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "NVENC_HEVC", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "AV1_NVENC_EX", StringComparison.OrdinalIgnoreCase);

            bool coreOk = corePresent && string.Equals(core, "NVENC", StringComparison.OrdinalIgnoreCase);
            bool newOk = newEncPresent && isKnownNvenc(newEnc);
            bool oldOk = oldEncPresent && isKnownNvenc(oldEnc);

            if (corePresent && !coreOk) return false;
            if (newEncPresent && !newOk) return false;
            if (oldEncPresent && !oldOk) return false;
            return coreOk || newOk || oldOk;
        }

        static bool TryStrictOptionalString(Dictionary<string, object> d, string key, out string val) {
            val = null;
            object raw;
            if (!d.TryGetValue(key, out raw) || raw == null) return true; // genuinely absent or JSON null
            string s = raw as string;
            if (s == null) return false; // M-R12: present with non-string type -> reject!
            val = s;
            return true;
        }

        public static MateAudit Inspect(string customAppData = null) {
            string appData = customAppData ?? AppPaths.MateAppData;
            var a = new MateAudit();
            string verDir;
            a.Version = AppPaths.FindMateActiveVersion(out verDir);
            a.Installed = Directory.Exists(appData) && File.Exists(SettingsPath(appData));
            a.HasBackup = BackupStore.HasCommittedSnapshot(Scope, appData);
            a.SpoutPluginAvailable = AppPaths.IsMateSpoutPluginPresent();
            if (!a.Installed) return a;

            var js = NewJson();
            var warns = new List<string>();

            try {
                var s = js.Deserialize<Dictionary<string, object>>(ReadText(SettingsPath(appData)));
                if (s == null) throw new InvalidDataException("settings.json 为空");
                if (s.ContainsKey("resolution") && s["resolution"] is IList) {
                    var list = (IList)s["resolution"];
                    int rw, rh;
                    if (list.Count >= 2 && TryExactInt(list[0], out rw) && TryExactInt(list[1], out rh))
                        a.Resolution = rw + " × " + rh;
                }
                int fps; if (TryGetExactInt(s, "fps", out fps)) a.Fps = fps;
                int br; if (TryGetExactInt(s, "bitrate", out br)) a.Bitrate = br;
                string core = StrictStr(s, "encoderCore");
                string enc = StrictStr(s, "newVideoEnc");
                a.EncoderCore = string.IsNullOrEmpty(core) ? "未知" : core;
                a.Encoder = string.IsNullOrEmpty(enc) ? a.EncoderCore : enc;
                a.IsNvenc = IsStrictNvencEncoder(s);
                string preset = StrictStr(s, "preset");
                a.Preset = string.IsNullOrEmpty(preset) ? "未知" : preset;
                a.LookAhead = StrictBool(s, "lookAhead");
                a.PsychoVisual = StrictBool(s, "psychoVisualTuning");
                a.UseLynxFlyMicGift = StrictBool(s, "useLynxFlyMicGift");
            } catch (Exception ex) { warns.Add("settings.json 解析异常(" + ex.Message + ")"); }

            try {
                if (File.Exists(MateLabPath(appData))) {
                    var root = js.Deserialize<Dictionary<string, object>>(ReadText(MateLabPath(appData)));
                    var lab = GetDict(root, "mateLabStore");
                    if (lab != null) a.EnabledAiCount = AiKeys.Count(k => StrictBool(lab, k) == true);
                }
            } catch { warns.Add("mateLabStore.json 解析异常"); }

            try {
                if (File.Exists(MessagePath(appData))) {
                    var root = js.Deserialize<Dictionary<string, object>>(ReadText(MessagePath(appData)));
                    var nm = GetDict(GetDict(root, "messageStyleStore"), "newMessageSetting");
                    if (nm != null) a.EnabledGiftAnimCount = GiftKeys.Count(k => StrictBool(nm, k) == true);
                }
            } catch { warns.Add("messageStyleStore.json 解析异常"); }

            try {
                if (File.Exists(SourcePath(appData))) {
                    var root = js.Deserialize<Dictionary<string, object>>(ReadText(SourcePath(appData)));
                    var ss = GetDict(root, "sourceStore");
                    var scenes = GetDict(ss, "sceneSource");
                    string curId = StrictStr(ss, "currentScene");
                    var sc = GetDict(scenes, curId);
                    if (sc != null) {
                        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var labels = new List<string>();
                        foreach (var side in new[] { "data", "data2" }) {
                            var d = GetDict(sc, side);
                            if (d == null) continue;
                            foreach (var item in d.Values.OfType<Dictionary<string, object>>()) {
                                string kind = StrictStr(item, "type");
                                if (kind != "game" && kind != "window") continue;
                                var pl = GetDict(item, "payload");
                                string exe = Path.GetFileName(StrictStr(pl, "exe") ?? "");
                                if (string.IsNullOrEmpty(exe)) continue;
                                bool hidden = StrictBool(item, "visible") == false;
                                var filters = GetDict(item, "filter");
                                bool key = filters != null && filters.Values.OfType<Dictionary<string, object>>().Any(IsColorKey);
                                a.Materials.Add(new CaptureMaterial { Exe = exe, Kind = kind, Hidden = hidden, ChromaKey = key });
                                if (!seen.Add(exe)) a.DuplicateGameSources++;
                                if (kind == "window") {
                                    labels.Add(Path.GetFileNameWithoutExtension(exe) + (key ? "（窗口抠图）" : "（独立窗口）"));
                                    continue;
                                }
                                a.GameSourceCount++;
                                if (hidden) a.HiddenGameSources++;
                                bool? lim = StrictBool(pl, "fpsLimit");
                                double fps = 0;
                                bool hasFps = pl != null && pl.ContainsKey("fps") && TryExactNumber(pl["fps"], out fps);
                                labels.Add(string.Format("{0}({1})", Path.GetFileNameWithoutExtension(exe),
                                    lim == true && hasFps ? fps.ToString("0.##") + "fps" : (lim == false ? "未限帧" : "未知")));
                            }
                        }
                        a.CaptureSummary = labels.Count > 0 ? string.Join(" · ", labels) : "当前画布未识别到游戏或窗口素材";
                    }
                }
            } catch { a.Materials.Clear(); warns.Add("sourceStore.json 解析异常"); }

            a.AuditWarning = string.Join("；", warns);
            return a;
        }

        static bool IsColorKey(Dictionary<string, object> filter) {
            int type;
            var payload = GetDict(filter, "payload");
            return TryGetExactInt(filter, "type", out type) && type == 2 && payload != null &&
                payload.ContainsKey("color") && payload.ContainsKey("spill") &&
                payload.ContainsKey("similarity") && payload.ContainsKey("smoothness");
        }

        public static List<PlannedFileWrite> PlanWrites(AppConfig cfg, string customAppData, out List<string> changeNotes) {
            string appData = customAppData ?? AppPaths.MateAppData;
            changeNotes = new List<string>();
            var planned = new List<PlannedFileWrite>();
            if (!File.Exists(SettingsPath(appData)))
                throw new Exception("未找到直播伴侣配置文件：" + SettingsPath(appData));

            var js = NewJson();
            int exactOutputFps = 0;

            byte[] settingsBytes = File.ReadAllBytes(SettingsPath(appData));
            var settingsDict = js.Deserialize<Dictionary<string, object>>(DecodeUtf8(settingsBytes));
            if (settingsDict == null) throw new InvalidDataException("settings.json 格式无效");
            bool hasExactOutputFps = TryGetExactInt(settingsDict, "fps", out exactOutputFps);
            bool settingsChanged = false;

            if (cfg.OptimizeNvencPreset && IsStrictNvencEncoder(settingsDict)) {
                string curPreset = (StrictStr(settingsDict, "preset") ?? "").ToLowerInvariant();
                if (HigherNvencPresets.Contains(curPreset)) {
                    settingsDict["preset"] = "p4";
                    settingsChanged = true;
                    changeNotes.Add("NVENC 预设 " + curPreset + "→p4");
                }
                if (StrictBool(settingsDict, "lookAhead") == true) {
                    settingsDict["lookAhead"] = false;
                    settingsChanged = true;
                    changeNotes.Add("关闭 LookAhead");
                }
                if (StrictBool(settingsDict, "psychoVisualTuning") == true) {
                    settingsDict["psychoVisualTuning"] = false;
                    settingsChanged = true;
                    changeNotes.Add("关闭 PsychoVisualTuning");
                }
            }
            if (settingsChanged) {
                planned.Add(MakeWrite("settings.json", SettingsPath(appData), settingsBytes, js.Serialize(settingsDict)));
            }

            if (cfg.OptimizeNvencPreset && File.Exists(AtomPath(appData))) {
                byte[] atomBytes = File.ReadAllBytes(AtomPath(appData));
                var atomRoot = js.Deserialize<Dictionary<string, object>>(DecodeUtf8(atomBytes));
                var mainCoder = GetDict(GetDict(GetDict(atomRoot, "VIDEO"), "0"), "videoCoderSetting");
                if (mainCoder != null && IsStrictNvencEncoder(mainCoder)) {
                    bool atomChanged = false;
                    string curPreset = (StrictStr(mainCoder, "preset") ?? "").ToLowerInvariant();
                    if (HigherNvencPresets.Contains(curPreset)) { mainCoder["preset"] = "p4"; atomChanged = true; }
                    if (StrictBool(mainCoder, "lookAhead") == true) { mainCoder["lookAhead"] = false; atomChanged = true; }
                    if (StrictBool(mainCoder, "psychoVisualTuning") == true) { mainCoder["psychoVisualTuning"] = false; atomChanged = true; }
                    if (atomChanged) {
                        planned.Add(MakeWrite("live-atom-settings.json", AtomPath(appData), atomBytes, js.Serialize(atomRoot)));
                        changeNotes.Add("同步 live-atom 主编码参数");
                    }
                }
            }

            if (cfg.DisableAiAndGifts) {
                if (File.Exists(MateLabPath(appData))) {
                    byte[] labBytes = File.ReadAllBytes(MateLabPath(appData));
                    var labRoot = js.Deserialize<Dictionary<string, object>>(DecodeUtf8(labBytes));
                    var lab = GetDict(labRoot, "mateLabStore");
                    if (lab != null) {
                        bool labChanged = false;
                        foreach (var k in AiKeys) {
                            if (StrictBool(lab, k) == true) { lab[k] = false; labChanged = true; }
                        }
                        if (labChanged) {
                            planned.Add(MakeWrite("mateLabStore.json", MateLabPath(appData), labBytes, js.Serialize(labRoot)));
                            changeNotes.Add("关闭后台 AI 流");
                        }
                    }
                }
                if (File.Exists(MessagePath(appData))) {
                    byte[] msgBytes = File.ReadAllBytes(MessagePath(appData));
                    var msgRoot = js.Deserialize<Dictionary<string, object>>(DecodeUtf8(msgBytes));
                    var nm = GetDict(GetDict(msgRoot, "messageStyleStore"), "newMessageSetting");
                    if (nm != null) {
                        bool msgChanged = false;
                        foreach (var k in GiftKeys) {
                            if (StrictBool(nm, k) == true) { nm[k] = false; msgChanged = true; }
                        }
                        if (msgChanged) {
                            planned.Add(MakeWrite("messageStyleStore.json", MessagePath(appData), msgBytes, js.Serialize(msgRoot)));
                            changeNotes.Add("关闭花哨礼物与活动动效");
                        }
                    }
                }
            }

            if (cfg.AlignCapture60 && hasExactOutputFps && (exactOutputFps == 30 || exactOutputFps == 60) && File.Exists(SourcePath(appData))) {
                byte[] srcBytes = File.ReadAllBytes(SourcePath(appData));
                var srcRoot = js.Deserialize<Dictionary<string, object>>(DecodeUtf8(srcBytes));
                var ss = GetDict(srcRoot, "sourceStore");
                var scenes = GetDict(ss, "sceneSource");
                string curId = StrictStr(ss, "currentScene");
                var sc = GetDict(scenes, curId);
                if (sc != null) {
                    var targets = new List<string>();
                    if (!string.IsNullOrWhiteSpace(cfg.GameProcess)) targets.Add(cfg.GameProcess + ".exe");
                    if (cfg.UseLive2D) targets.Add("VTube Studio.exe");

                    bool srcChanged = false;
                    foreach (var side in new[] { "data", "data2" }) {
                        var d = GetDict(sc, side);
                        if (d == null) continue;
                        foreach (var item in d.Values.OfType<Dictionary<string, object>>()) {
                            if (!Equals(StrictStr(item, "type"), "game")) continue;
                            var pl = GetDict(item, "payload");
                            if (pl == null) continue;
                            string exe = Path.GetFileName(StrictStr(pl, "exe") ?? "");
                            if (string.IsNullOrEmpty(exe) || !targets.Any(t => string.Equals(t, exe, StringComparison.OrdinalIgnoreCase))) continue;

                            bool? curLim = StrictBool(pl, "fpsLimit");
                            double curFps = 0;
                            bool hasFps = pl.ContainsKey("fps") && TryExactNumber(pl["fps"], out curFps);
                            if (!curLim.HasValue || !hasFps) continue;

                            // 低-03: Require BOTH exact value AND integer JSON type when aligning capture FPS
                            bool isExactIntMatch = (pl["fps"] is int && (int)pl["fps"] == exactOutputFps) ||
                                (pl["fps"] is long && (long)pl["fps"] == exactOutputFps);
                            if (!curLim.Value || !isExactIntMatch || Math.Abs(curFps - exactOutputFps) > 0.0001) {
                                pl["fpsLimit"] = true;
                                pl["fps"] = exactOutputFps;
                                srcChanged = true;
                            }
                        }
                    }
                    if (srcChanged) {
                        planned.Add(MakeWrite("sourceStore.json", SourcePath(appData), srcBytes, js.Serialize(srcRoot)));
                        changeNotes.Add("捕获对齐输出 " + exactOutputFps + " FPS");
                    }
                }
            }

            return planned;
        }

        public static string Apply(AppConfig cfg, string customAppData = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsMateRunning())
                throw new Exception("请先完全退出「抖音直播伴侣」，再应用配置优化。");
            string appData = customAppData ?? AppPaths.MateAppData;
            List<string> notes;
            var planned = PlanWrites(cfg, appData, out notes);
            if (planned.Count == 0) return "没有需要写入的伴侣配置。";
            BackupStore.CommitBatch(Scope, appData, planned);
            return "已写入伴侣配置：" + string.Join(" · ", notes);
        }

        public static string RestoreLatest(string customAppData = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsMateRunning())
                throw new Exception("请先完全退出「抖音直播伴侣」，再执行配置还原。");
            string appData = customAppData ?? AppPaths.MateAppData;
            var res = BackupStore.RestoreLatestSnapshot(Scope, appData);
            return res.FilesRestored == 0 ? "没有可还原的伴侣操作快照。" : string.Format("已还原最近一次优化前的 {0} 个伴侣配置文件。", res.FilesRestored);
        }

        public static string SafeLaunchSequence(bool useLive2D, bool forceVtsWindow720p = true) {
            var notes = new List<string>();
            if (useLive2D && !AppPaths.IsProcessRunning("VTube Studio")) {
                string vtsExe = AppPaths.FindVtsExe();
                if (!string.IsNullOrEmpty(vtsExe)) {
                    string vtsArgs = "-nosteam";
                    int tw = 1280, th = 720;
                    if (forceVtsWindow720p) {
                        // 中-05: Compute proportional target size consistently with VtsOptimizer & SystemTuner
                        var winInfo = SystemTuner.InspectVtsUnityWindow();
                        SystemTuner.ComputeTargetVtsWindow720p(winInfo.Width, winInfo.Height, out tw, out th);
                        vtsArgs = string.Format("-nosteam -screen-fullscreen 0 -screen-width {0} -screen-height {1}", tw, th);
                    }
                    Process.Start(new ProcessStartInfo(vtsExe, vtsArgs) {
                        WorkingDirectory = Path.GetDirectoryName(vtsExe),
                        UseShellExecute = true
                    });
                    notes.Add(forceVtsWindow720p ? string.Format("已按窗口化 {0}×{1} 启动 VTube Studio", tw, th) : "已先启动 VTube Studio");
                    System.Threading.Thread.Sleep(2500);
                }
            }
            if (!IsMateRunning()) {
                string mate = AppPaths.FindMateLauncherExe();
                if (string.IsNullOrEmpty(mate)) throw new Exception("未找到抖音直播伴侣安装路径。");
                Process.Start(new ProcessStartInfo(mate) {
                    WorkingDirectory = Path.GetDirectoryName(mate),
                    UseShellExecute = true
                });
                notes.Add("已启动抖音直播伴侣");
            }
            if (AppPaths.IsProcessRunning("RTSS")) {
                notes.Add("提示：检测到 RTSS 已提前运行，如遇 VTS 透明失效请先确认透明后再开小飞机");
            }
            return notes.Count == 0 ? "直播伴侣已在运行中。" : string.Join(" · ", notes);
        }

        public static List<Tuple<string, string>> DiscoverGames() {
            var list = new List<Tuple<string, string>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string, string> add = (proc, label) => {
                if (string.IsNullOrWhiteSpace(proc)) return;
                string key = proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? proc.Substring(0, proc.Length - 4) : proc;
                if (string.Equals(key, "VTube Studio", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "直播伴侣", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "MateLiteSuite", StringComparison.OrdinalIgnoreCase)) return;
                if (seen.Add(key)) list.Add(Tuple.Create(key, label));
            };

            try {
                string sp = SourcePath(AppPaths.MateAppData);
                if (File.Exists(sp)) {
                    foreach (Match m in Regex.Matches(ReadText(sp), "\"exe\"\\s*:\\s*\"([^\"]+\\.exe)\"", RegexOptions.IgnoreCase)) {
                        string exe = Path.GetFileNameWithoutExtension(m.Groups[1].Value);
                        add(exe, exe + "（伴侣来源）");
                    }
                }
            } catch { }

            try {
                string[] skip = { "explorer", "chrome", "msedge", "firefox", "ApplicationFrameHost", "TextInputHost", "SystemSettings", "Taskmgr", "obs64", "cmd", "powershell", "pwsh", "Code", "WeChat", "QQ" };
                foreach (var p in Process.GetProcesses()) {
                    using (p) {
                        try {
                            if (p.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(p.MainWindowTitle)) continue;
                            if (skip.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase)) continue;
                            add(p.ProcessName, p.ProcessName + " · " + (p.MainWindowTitle.Length > 24 ? p.MainWindowTitle.Substring(0, 24) : p.MainWindowTitle));
                        } catch { }
                    }
                }
            } catch { }

            add("r5apex_dx12", "APEX (r5apex_dx12)");
            add("VALORANT-Win64-Shipping", "无畏契约 (VALORANT)");
            add("cs2", "CS2");
            add("TslGame", "PUBG (TslGame)");
            add("NarakaBladepoint", "永劫无间");
            return list;
        }

        static PlannedFileWrite MakeWrite(string key, string path, byte[] origBytes, string newJson) {
            return new PlannedFileWrite {
                Key = key, TargetPath = path,
                ExpectedOriginalSha256 = BackupStore.Sha256Hex(origBytes),
                NewBytes = new UTF8Encoding(false).GetBytes(newJson)
            };
        }

        static string DecodeUtf8(byte[] bytes) { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\ufeff'); }
        static string ReadText(string path) { return DecodeUtf8(File.ReadAllBytes(path)); }
        static Dictionary<string, object> GetDict(Dictionary<string, object> d, string k) {
            object v; return d != null && !string.IsNullOrEmpty(k) && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null;
        }
        static string StrictStr(Dictionary<string, object> d, string k) {
            object v; return d != null && d.TryGetValue(k, out v) ? v as string : null;
        }
        static bool? StrictBool(Dictionary<string, object> d, string k) {
            object v; return d != null && d.TryGetValue(k, out v) && v is bool ? (bool?)v : null;
        }
        static bool TryExactNumber(object v, out double num) {
            num = 0;
            if (v is int) { num = (int)v; return true; }
            if (v is long) { num = (long)v; return true; }
            if (v is double) { double d = (double)v; if (double.IsNaN(d) || double.IsInfinity(d)) return false; num = d; return true; }
            if (v is decimal) { num = (double)(decimal)v; return true; }
            if (v is float) { float f = (float)v; if (float.IsNaN(f) || float.IsInfinity(f)) return false; num = f; return true; }
            return false;
        }
        static bool TryExactInt(object v, out int result) {
            result = 0;
            if (v is int) { result = (int)v; return true; }
            if (v is long) { long l = (long)v; if (l < int.MinValue || l > int.MaxValue) return false; result = (int)l; return true; }
            if (v is decimal) { decimal m = (decimal)v; if (decimal.Truncate(m) != m || m < int.MinValue || m > int.MaxValue) return false; result = (int)m; return true; }
            if (v is double) { double d = (double)v; if (double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d || d < int.MinValue || d > int.MaxValue) return false; result = (int)d; return true; }
            return false;
        }
        static bool TryGetExactInt(Dictionary<string, object> d, string k, out int result) {
            result = 0; object v; return d != null && d.TryGetValue(k, out v) && TryExactInt(v, out result);
        }
    }
}
