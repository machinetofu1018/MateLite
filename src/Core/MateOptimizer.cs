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
        public string Version = "";
        public string Resolution = "—";
        public int Fps;
        public string Encoder = "—";
        public string EncoderCore = "—";
        public bool IsNvenc;
        public string Preset = "—";
        public int Bitrate;
        public bool LookAhead;
        public bool PsychoVisual;
        public bool UseEffectComposer;
        public bool UseLynxFlyMicGift;
        public int EnabledAiCount;
        public int EnabledGiftAnimCount;
        public int GameSourceCount;
        public int DuplicateGameSources;
        public int HiddenGameSources;
        public string CaptureSummary = "—";
        public bool HasBackup;
        public bool SpoutPluginAvailable;
    }

    /// <summary>
    /// Version-agnostic, structured-JSON transactional optimizer for Douyin Live Companion (fixes H-05, H-06, H-07, H-08).
    /// Zero global regex edits; strict path, encoder, and numeric validation.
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

        static bool IsNvencEncoder(Dictionary<string, object> d) {
            if (d == null) return false;
            string core = StrOf(d, "encoderCore", "");
            string enc = StrOf(d, "newVideoEnc", StrOf(d, "videoEnc", ""));
            return core.IndexOf("NVENC", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   enc.IndexOf("NVENC", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static MateAudit Inspect(string customAppData = null) {
            string appData = customAppData ?? AppPaths.MateAppData;
            var a = new MateAudit();
            string verDir;
            a.Version = AppPaths.FindMateActiveVersion(out verDir);
            a.Installed = Directory.Exists(appData) && File.Exists(SettingsPath(appData));
            a.HasBackup = BackupStore.HasAnySnapshot(Scope);
            a.SpoutPluginAvailable = AppPaths.IsMateSpoutPluginPresent();
            if (!a.Installed) return a;

            var js = NewJson();

            try {
                var s = js.Deserialize<Dictionary<string, object>>(ReadText(SettingsPath(appData)));
                if (s != null) {
                    if (s.ContainsKey("resolution") && s["resolution"] is IList) {
                        var list = (IList)s["resolution"];
                        if (list.Count >= 2) a.Resolution = list[0] + " × " + list[1];
                    }
                    a.Fps = IntOf(s, "fps", 0);
                    a.Bitrate = IntOf(s, "bitrate", 0);
                    a.EncoderCore = StrOf(s, "encoderCore", "—");
                    a.Encoder = StrOf(s, "newVideoEnc", a.EncoderCore);
                    a.IsNvenc = IsNvencEncoder(s);
                    a.Preset = StrOf(s, "preset", "—");
                    a.LookAhead = BoolOf(s, "lookAhead", false);
                    a.PsychoVisual = BoolOf(s, "psychoVisualTuning", false);
                    a.UseEffectComposer = BoolOf(s, "useEffectComposer", false);
                    a.UseLynxFlyMicGift = BoolOf(s, "useLynxFlyMicGift", false);
                }
            } catch { }

            try {
                if (File.Exists(MateLabPath(appData))) {
                    var root = js.Deserialize<Dictionary<string, object>>(ReadText(MateLabPath(appData)));
                    var lab = GetDict(root, "mateLabStore");
                    if (lab != null) a.EnabledAiCount = AiKeys.Count(k => BoolOf(lab, k, false));
                }
            } catch { }

            try {
                if (File.Exists(MessagePath(appData))) {
                    var root = js.Deserialize<Dictionary<string, object>>(ReadText(MessagePath(appData)));
                    var nm = GetDict(GetDict(root, "messageStyleStore"), "newMessageSetting");
                    if (nm != null) a.EnabledGiftAnimCount = GiftKeys.Count(k => BoolOf(nm, k, false));
                }
            } catch { }

            try {
                if (File.Exists(SourcePath(appData))) {
                    var root = js.Deserialize<Dictionary<string, object>>(ReadText(SourcePath(appData)));
                    var ss = GetDict(root, "sourceStore");
                    var scenes = GetDict(ss, "sceneSource");
                    string curId = StrOf(ss, "currentScene", "");
                    var sc = GetDict(scenes, curId);
                    if (sc != null) {
                        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var labels = new List<string>();
                        foreach (var side in new[] { "data", "data2" }) {
                            var d = GetDict(sc, side);
                            if (d == null) continue;
                            foreach (var item in d.Values.OfType<Dictionary<string, object>>()) {
                                if (!Equals(item.ContainsKey("type") ? item["type"] : null, "game")) continue;
                                var pl = GetDict(item, "payload");
                                string exe = Path.GetFileName(StrOf(pl, "exe", ""));
                                if (string.IsNullOrEmpty(exe)) continue;
                                a.GameSourceCount++;
                                if (!seen.Add(exe)) a.DuplicateGameSources++;
                                if (item.ContainsKey("visible") && Equals(item["visible"], false)) a.HiddenGameSources++;
                                bool lim = BoolOf(pl, "fpsLimit", false);
                                double fps = DoubleOf(pl, "fps", 0);
                                labels.Add(string.Format("{0}({1})", Path.GetFileNameWithoutExtension(exe),
                                    lim ? fps.ToString("0.##") + "fps" : "未限帧"));
                            }
                        }
                        a.CaptureSummary = labels.Count > 0 ? string.Join(" · ", labels) : "当前画布无游戏捕获源";
                    }
                }
            } catch { }

            return a;
        }

        /// <summary>
        /// Plans all structured JSON edits in memory without writing to disk (enables cross-file transactions).
        /// </summary>
        public static List<PlannedFileWrite> PlanWrites(AppConfig cfg, string customAppData, out List<string> changeNotes) {
            string appData = customAppData ?? AppPaths.MateAppData;
            changeNotes = new List<string>();
            var planned = new List<PlannedFileWrite>();
            if (!File.Exists(SettingsPath(appData)))
                throw new Exception("未找到直播伴侣配置文件：" + SettingsPath(appData));

            var js = NewJson();
            int outputFps = 0;

            // 1. settings.json (top-level properties ONLY, H-07)
            var settingsDict = js.Deserialize<Dictionary<string, object>>(ReadText(SettingsPath(appData)));
            if (settingsDict == null) throw new InvalidDataException("settings.json 格式无效");
            outputFps = IntOf(settingsDict, "fps", 0);
            bool settingsChanged = false;

            if (cfg.OptimizeNvencPreset && IsNvencEncoder(settingsDict)) {
                string curPreset = StrOf(settingsDict, "preset", "").ToLowerInvariant();
                if (HigherNvencPresets.Contains(curPreset)) {
                    settingsDict["preset"] = "p4";
                    settingsChanged = true;
                    changeNotes.Add("NVENC 预设 " + curPreset + "→p4");
                }
                if (settingsDict.ContainsKey("lookAhead") && settingsDict["lookAhead"] is bool && (bool)settingsDict["lookAhead"]) {
                    settingsDict["lookAhead"] = false;
                    settingsChanged = true;
                }
                if (settingsDict.ContainsKey("psychoVisualTuning") && settingsDict["psychoVisualTuning"] is bool && (bool)settingsDict["psychoVisualTuning"]) {
                    settingsDict["psychoVisualTuning"] = false;
                    settingsChanged = true;
                }
            }
            if (cfg.DisableEffectComposer) {
                bool effChanged = false;
                if (settingsDict.ContainsKey("useEffectComposer") && settingsDict["useEffectComposer"] is bool && (bool)settingsDict["useEffectComposer"]) {
                    settingsDict["useEffectComposer"] = false;
                    effChanged = true;
                }
                if (settingsDict.ContainsKey("useLynxFlyMicGift") && settingsDict["useLynxFlyMicGift"] is bool && (bool)settingsDict["useLynxFlyMicGift"]) {
                    settingsDict["useLynxFlyMicGift"] = false;
                    effChanged = true;
                }
                if (effChanged) {
                    settingsChanged = true;
                    changeNotes.Add("停用冗余特效合成器");
                }
            }
            if (settingsChanged) {
                planned.Add(MakeWrite("settings.json", SettingsPath(appData), js.Serialize(settingsDict)));
            }

            // 2. live-atom-settings.json (ONLY VIDEO["0"]["videoCoderSetting"] when NVENC + preset in p5/p6/p7, H-07)
            if (cfg.OptimizeNvencPreset && File.Exists(AtomPath(appData))) {
                var atomRoot = js.Deserialize<Dictionary<string, object>>(ReadText(AtomPath(appData)));
                var mainCoder = GetDict(GetDict(GetDict(atomRoot, "VIDEO"), "0"), "videoCoderSetting");
                if (mainCoder != null && IsNvencEncoder(mainCoder)) {
                    bool atomChanged = false;
                    string curPreset = StrOf(mainCoder, "preset", "").ToLowerInvariant();
                    if (HigherNvencPresets.Contains(curPreset)) {
                        mainCoder["preset"] = "p4";
                        atomChanged = true;
                    }
                    if (mainCoder.ContainsKey("lookAhead") && mainCoder["lookAhead"] is bool && (bool)mainCoder["lookAhead"]) {
                        mainCoder["lookAhead"] = false;
                        atomChanged = true;
                    }
                    if (mainCoder.ContainsKey("psychoVisualTuning") && mainCoder["psychoVisualTuning"] is bool && (bool)mainCoder["psychoVisualTuning"]) {
                        mainCoder["psychoVisualTuning"] = false;
                        atomChanged = true;
                    }
                    if (atomChanged) {
                        planned.Add(MakeWrite("live-atom-settings.json", AtomPath(appData), js.Serialize(atomRoot)));
                    }
                }
            }

            // 3. mateLabStore.json & messageStyleStore.json (strict path-constrained bool keys, H-07)
            if (cfg.DisableAiAndGifts) {
                if (File.Exists(MateLabPath(appData))) {
                    var labRoot = js.Deserialize<Dictionary<string, object>>(ReadText(MateLabPath(appData)));
                    var lab = GetDict(labRoot, "mateLabStore");
                    if (lab != null) {
                        bool labChanged = false;
                        foreach (var k in AiKeys) {
                            if (lab.ContainsKey(k) && lab[k] is bool && (bool)lab[k]) {
                                lab[k] = false;
                                labChanged = true;
                            }
                        }
                        if (labChanged) {
                            planned.Add(MakeWrite("mateLabStore.json", MateLabPath(appData), js.Serialize(labRoot)));
                            changeNotes.Add("关闭后台 AI 流");
                        }
                    }
                }
                if (File.Exists(MessagePath(appData))) {
                    var msgRoot = js.Deserialize<Dictionary<string, object>>(ReadText(MessagePath(appData)));
                    var nm = GetDict(GetDict(msgRoot, "messageStyleStore"), "newMessageSetting");
                    if (nm != null) {
                        bool msgChanged = false;
                        foreach (var k in GiftKeys) {
                            if (nm.ContainsKey(k) && nm[k] is bool && (bool)nm[k]) {
                                nm[k] = false;
                                msgChanged = true;
                            }
                        }
                        if (msgChanged) {
                            planned.Add(MakeWrite("messageStyleStore.json", MessagePath(appData), js.Serialize(msgRoot)));
                            changeNotes.Add("关闭花哨礼物与活动动效");
                        }
                    }
                }
            }

            // 4. sourceStore.json (structured walk of currentScene game sources, matched to actual output fps, H-08)
            if (cfg.AlignCapture60 && (outputFps == 30 || outputFps == 60) && File.Exists(SourcePath(appData))) {
                var srcRoot = js.Deserialize<Dictionary<string, object>>(ReadText(SourcePath(appData)));
                var ss = GetDict(srcRoot, "sourceStore");
                var scenes = GetDict(ss, "sceneSource");
                string curId = StrOf(ss, "currentScene", "");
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
                            // Strictly match ONLY type == "game" (fixes H-08)
                            if (!Equals(item.ContainsKey("type") ? item["type"] : null, "game")) continue;
                            var pl = GetDict(item, "payload");
                            if (pl == null) continue;
                            string exe = Path.GetFileName(StrOf(pl, "exe", ""));
                            if (string.IsNullOrEmpty(exe) || !targets.Any(t => string.Equals(t, exe, StringComparison.OrdinalIgnoreCase))) continue;

                            bool curLim = BoolOf(pl, "fpsLimit", false);
                            double curFps = DoubleOf(pl, "fps", -1);
                            if (!curLim || Math.Abs(curFps - outputFps) > 0.001) {
                                pl["fpsLimit"] = true;
                                pl["fps"] = outputFps;
                                srcChanged = true;
                            }
                        }
                    }
                    if (srcChanged) {
                        planned.Add(MakeWrite("sourceStore.json", SourcePath(appData), js.Serialize(srcRoot)));
                        changeNotes.Add("捕获对齐输出 " + outputFps + " FPS");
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
            int n = BackupStore.RestoreLatestSnapshot(Scope, appData);
            return n == 0 ? "没有可还原的伴侣操作快照。" : string.Format("已还原最近一次优化前的 {0} 个伴侣配置文件（同时保留了还原前安全快照）。", n);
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

        static PlannedFileWrite MakeWrite(string key, string path, string json) {
            return new PlannedFileWrite {
                Key = key,
                TargetPath = path,
                NewBytes = new UTF8Encoding(false).GetBytes(json)
            };
        }

        static string ReadText(string path) {
            return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)).TrimStart('\ufeff');
        }

        static Dictionary<string, object> GetDict(Dictionary<string, object> d, string k) {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null;
        }

        static int IntOf(Dictionary<string, object> d, string k, int def) {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null) {
                try { return Convert.ToInt32(v); } catch { }
            }
            return def;
        }

        static double DoubleOf(Dictionary<string, object> d, string k, double def) {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null) {
                try { return Convert.ToDouble(v); } catch { }
            }
            return def;
        }

        static bool BoolOf(Dictionary<string, object> d, string k, bool def) {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v is bool) return (bool)v;
            return def;
        }

        static string StrOf(Dictionary<string, object> d, string k, string def) {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null && !string.IsNullOrEmpty(v.ToString())) return v.ToString();
            return def;
        }
    }
}
