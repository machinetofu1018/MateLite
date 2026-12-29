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
        public bool Installed;
        public string AuditWarning = ""; // 低-05: explicit parse/format warning instead of silent false/0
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
        public bool? UseEffectComposer;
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

    /// <summary>
    /// Hardened structured-JSON optimizer for Douyin Live Companion (fixes 中-07, 中-08, 中-09, 中-10, 低-05).
    /// - Strict string/bool/exact-integer type validation (never rounds 29.97/59.94 to 30/60).
    /// - Strict non-conflicting NVENC encoder verification.
    /// - Captures baseline SHA-256 on every PlannedFileWrite for TOCTOU protection.
    /// </summary>
    public static class MateOptimizer {
        public const string Scope = "mate";
        static readonly string[] HigherNvencPresets = { "p5", "p6", "p7" };
        public static readonly HashSet<string> AllowedBackupKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "settings.json", "live-atom-settings.json", "mateLabStore.json", "messageStyleStore.json", "sourceStore.json"
        };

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
        /// Strict non-conflicting NVENC verification (fixes 中-09).
        /// Rejects contradictory encoderCore vs newVideoEnc and non-string values.
        /// </summary>
        static bool IsStrictNvencEncoder(Dictionary<string, object> d) {
            if (d == null) return false;
            string core = StrictStr(d, "encoderCore");
            string enc = StrictStr(d, "newVideoEnc");
            if (string.IsNullOrEmpty(enc)) enc = StrictStr(d, "videoEnc");

            bool corePresent = !string.IsNullOrEmpty(core);
            bool encPresent = !string.IsNullOrEmpty(enc);
            if (!corePresent && !encPresent) return false;

            bool coreIsNvenc = corePresent && string.Equals(core, "NVENC", StringComparison.OrdinalIgnoreCase);
            bool encIsNvenc = encPresent && (
                string.Equals(enc, "HEVC_NVENC_EX", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enc, "H264_NVENC_EX", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enc, "NVENC_H264", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enc, "NVENC_HEVC", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enc, "AV1_NVENC_EX", StringComparison.OrdinalIgnoreCase));

            if (corePresent && !coreIsNvenc) return false;
            if (encPresent && !encIsNvenc) return false;
            return coreIsNvenc || encIsNvenc;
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
                a.UseEffectComposer = StrictBool(s, "useEffectComposer");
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
                                if (!Equals(StrictStr(item, "type"), "game")) continue;
                                var pl = GetDict(item, "payload");
                                string exe = Path.GetFileName(StrictStr(pl, "exe") ?? "");
                                if (string.IsNullOrEmpty(exe)) continue;
                                a.GameSourceCount++;
                                if (!seen.Add(exe)) a.DuplicateGameSources++;
                                if (StrictBool(item, "visible") == false) a.HiddenGameSources++;
                                bool? lim = StrictBool(pl, "fpsLimit");
                                double fps;
                                bool hasFps = TryExactNumber(pl != null && pl.ContainsKey("fps") ? pl["fps"] : null, out fps);
                                labels.Add(string.Format("{0}({1})", Path.GetFileNameWithoutExtension(exe),
                                    lim == true && hasFps ? fps.ToString("0.##") + "fps" : (lim == false ? "未限帧" : "未知")));
                            }
                        }
                        a.CaptureSummary = labels.Count > 0 ? string.Join(" · ", labels) : "当前画布无游戏捕获源";
                    }
                }
            } catch { warns.Add("sourceStore.json 解析异常"); }

            a.AuditWarning = string.Join("；", warns);
            return a;
        }

        public static List<PlannedFileWrite> PlanWrites(AppConfig cfg, string customAppData, out List<string> changeNotes) {
            string appData = customAppData ?? AppPaths.MateAppData;
            changeNotes = new List<string>();
            var planned = new List<PlannedFileWrite>();
            if (!File.Exists(SettingsPath(appData)))
                throw new Exception("未找到直播伴侣配置文件：" + SettingsPath(appData));

            var js = NewJson();
            int exactOutputFps = 0;
            bool hasExactOutputFps = false;

            // 1. settings.json
            byte[] settingsBytes = File.ReadAllBytes(SettingsPath(appData));
            var settingsDict = js.Deserialize<Dictionary<string, object>>(DecodeUtf8(settingsBytes));
            if (settingsDict == null) throw new InvalidDataException("settings.json 格式无效");
            hasExactOutputFps = TryGetExactInt(settingsDict, "fps", out exactOutputFps);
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
            if (cfg.DisableEffectComposer) {
                bool effChanged = false;
                if (StrictBool(settingsDict, "useEffectComposer") == true) {
                    settingsDict["useEffectComposer"] = false;
                    effChanged = true;
                }
                if (StrictBool(settingsDict, "useLynxFlyMicGift") == true) {
                    settingsDict["useLynxFlyMicGift"] = false;
                    effChanged = true;
                }
                if (effChanged) {
                    settingsChanged = true;
                    changeNotes.Add("停用特效合成器/飞行礼物");
                }
            }
            if (settingsChanged) {
                planned.Add(MakeWrite("settings.json", SettingsPath(appData), settingsBytes, js.Serialize(settingsDict)));
            }

            // 2. live-atom-settings.json (strictly VIDEO["0"]["videoCoderSetting"] when NVENC, 中-09 & 低-05)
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

            // 3. mateLabStore.json & messageStyleStore.json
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

            // 4. sourceStore.json: ONLY align when outputFps is strictly exact integer 30 or 60, and payload has valid fpsLimit/fps types (fixes 中-10)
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

                            // 中-10: Require existing bool fpsLimit & numeric fps (do not invent/overwrite unexpected field types!)
                            bool? curLim = StrictBool(pl, "fpsLimit");
                            double curFps = 0;
                            bool hasFps = pl.ContainsKey("fps") && TryExactNumber(pl["fps"], out curFps);
                            if (!curLim.HasValue || !hasFps) continue;

                            if (!curLim.Value || Math.Abs(curFps - exactOutputFps) > 0.0001) {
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
            if (planned.Count == 0) return "伴侣配置已处于目标状态，无需重复写入。";
            BackupStore.CommitBatch(Scope, appData, planned);
            return "已应用伴侣优化：" + string.Join(" · ", notes);
        }

        public static string RestoreLatest(string customAppData = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsMateRunning())
                throw new Exception("请先完全退出「抖音直播伴侣」，再执行配置还原。");
            string appData = customAppData ?? AppPaths.MateAppData;
            int n = BackupStore.RestoreLatestSnapshot(Scope, appData, AllowedBackupKeys);
            return n == 0 ? "没有可还原的伴侣操作快照。" : string.Format("已还原最近一次优化前的 {0} 个伴侣配置文件。", n);
        }

        public static string SafeLaunchSequence(bool useLive2D) {
            var notes = new List<string>();
            if (useLive2D && !AppPaths.IsProcessRunning("VTube Studio")) {
                string vtsExe = AppPaths.FindVtsExe();
                if (!string.IsNullOrEmpty(vtsExe)) {
                    Process.Start(new ProcessStartInfo(vtsExe, "-nosteam") {
                        WorkingDirectory = Path.GetDirectoryName(vtsExe),
                        UseShellExecute = true
                    });
                    notes.Add("已先启动 VTube Studio");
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
                Key = key,
                TargetPath = path,
                ExpectedOriginalSha256 = BackupStore.Sha256Hex(origBytes),
                NewBytes = new UTF8Encoding(false).GetBytes(newJson)
            };
        }

        static string DecodeUtf8(byte[] bytes) {
            return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\ufeff');
        }

        static string ReadText(string path) { return DecodeUtf8(File.ReadAllBytes(path)); }

        static Dictionary<string, object> GetDict(Dictionary<string, object> d, string k) {
            object v;
            return d != null && !string.IsNullOrEmpty(k) && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null;
        }

        static string StrictStr(Dictionary<string, object> d, string k) {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v as string : null;
        }

        static bool? StrictBool(Dictionary<string, object> d, string k) {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v is bool) return (bool)v;
            return null;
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
            result = 0;
            object v;
            return d != null && d.TryGetValue(k, out v) && TryExactInt(v, out result);
        }
    }
}
