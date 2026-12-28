using System;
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
    /// Version-agnostic, transaction-safe optimizer for Douyin Live Companion (webcast_mate).
    /// Zero hardcoded version strings, zero Program Files DLL moving.
    /// </summary>
    public static class MateOptimizer {
        const string Scope = "mate";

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

        public static MateAudit Inspect(string customAppData = null) {
            string appData = customAppData ?? AppPaths.MateAppData;
            var a = new MateAudit();
            string verDir;
            a.Version = AppPaths.FindMateActiveVersion(out verDir);
            a.Installed = Directory.Exists(appData) && File.Exists(SettingsPath(appData));
            a.HasBackup = BackupStore.HasAnyBackup(Scope);
            a.SpoutPluginAvailable = AppPaths.IsMateSpoutPluginPresent();
            if (!a.Installed) return a;

            var js = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };

            // 1. settings.json
            try {
                var s = js.Deserialize<Dictionary<string, object>>(ReadText(SettingsPath(appData)));
                if (s != null) {
                    if (s.ContainsKey("resolution") && s["resolution"] is System.Collections.IList) {
                        var list = (System.Collections.IList)s["resolution"];
                        if (list.Count >= 2) a.Resolution = list[0] + " × " + list[1];
                    }
                    a.Fps = IntOf(s, "fps", 0);
                    a.Bitrate = IntOf(s, "bitrate", 0);
                    a.Encoder = StrOf(s, "newVideoEnc", StrOf(s, "encoderCore", "—"));
                    a.Preset = StrOf(s, "preset", "—");
                    a.LookAhead = BoolOf(s, "lookAhead", false);
                    a.PsychoVisual = BoolOf(s, "psychoVisualTuning", false);
                    a.UseEffectComposer = BoolOf(s, "useEffectComposer", false);
                    a.UseLynxFlyMicGift = BoolOf(s, "useLynxFlyMicGift", false);
                }
            } catch { }

            // 2. mateLabStore.json
            try {
                if (File.Exists(MateLabPath(appData))) {
                    var root = js.Deserialize<Dictionary<string, object>>(ReadText(MateLabPath(appData)));
                    var lab = root != null && root.ContainsKey("mateLabStore") ? root["mateLabStore"] as Dictionary<string, object> : null;
                    if (lab != null) {
                        a.EnabledAiCount = AiKeys.Count(k => BoolOf(lab, k, false));
                    }
                }
            } catch { }

            // 3. messageStyleStore.json
            try {
                if (File.Exists(MessagePath(appData))) {
                    var root = js.Deserialize<Dictionary<string, object>>(ReadText(MessagePath(appData)));
                    var ms = root != null && root.ContainsKey("messageStyleStore") ? root["messageStyleStore"] as Dictionary<string, object> : null;
                    var nm = ms != null && ms.ContainsKey("newMessageSetting") ? ms["newMessageSetting"] as Dictionary<string, object> : null;
                    if (nm != null) {
                        a.EnabledGiftAnimCount = GiftKeys.Count(k => BoolOf(nm, k, false));
                    }
                }
            } catch { }

            // 4. sourceStore.json
            try {
                if (File.Exists(SourcePath(appData))) {
                    var root = js.Deserialize<Dictionary<string, object>>(ReadText(SourcePath(appData)));
                    var ss = root != null && root.ContainsKey("sourceStore") ? root["sourceStore"] as Dictionary<string, object> : null;
                    var scenes = ss != null && ss.ContainsKey("sceneSource") ? ss["sceneSource"] as Dictionary<string, object> : null;
                    string curId = ss != null && ss.ContainsKey("currentScene") ? ss["currentScene"] as string : null;
                    if (scenes != null && curId != null && scenes.ContainsKey(curId)) {
                        var sc = scenes[curId] as Dictionary<string, object>;
                        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var labels = new List<string>();
                        foreach (var side in new[] { "data", "data2" }) {
                            if (sc == null || !sc.ContainsKey(side)) continue;
                            var d = sc[side] as Dictionary<string, object>;
                            if (d == null) continue;
                            foreach (var item in d.Values.OfType<Dictionary<string, object>>()) {
                                if (!Equals(item.ContainsKey("type") ? item["type"] : null, "game")) continue;
                                var pl = item.ContainsKey("payload") ? item["payload"] as Dictionary<string, object> : null;
                                if (pl == null || !pl.ContainsKey("exe")) continue;
                                string exe = Path.GetFileName(pl["exe"] as string ?? "");
                                if (string.IsNullOrEmpty(exe)) continue;
                                a.GameSourceCount++;
                                if (!seen.Add(exe)) a.DuplicateGameSources++;
                                if (item.ContainsKey("visible") && Equals(item["visible"], false)) a.HiddenGameSources++;
                                bool lim = BoolOf(pl, "fpsLimit", false);
                                int fps = IntOf(pl, "fps", 0);
                                labels.Add(string.Format("{0}({1})", Path.GetFileNameWithoutExtension(exe), lim ? fps + "fps" : "未限帧"));
                            }
                        }
                        a.CaptureSummary = labels.Count > 0 ? string.Join(" · ", labels) : "当前画布无游戏捕获源";
                    }
                }
            } catch { }

            return a;
        }

        public static string Apply(AppConfig cfg, string customAppData = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsMateRunning())
                throw new Exception("请先完全退出「抖音直播伴侣」，再应用配置优化（避免伴侣退出时覆盖配置文件）。");

            string appData = customAppData ?? AppPaths.MateAppData;
            if (!File.Exists(SettingsPath(appData)))
                throw new Exception("未找到直播伴侣配置文件：" + SettingsPath(appData));

            var changes = new List<string>();

            // 1. settings.json: preset p6 -> p4, lookAhead/psycho off, useEffectComposer/useLynxFlyMicGift off
            string settingsRaw = ReadText(SettingsPath(appData));
            string settingsNext = settingsRaw;
            if (cfg.OptimizeNvencPreset) {
                settingsNext = ReplaceJsonString(settingsNext, "preset", "p4");
                settingsNext = ReplaceJsonBool(settingsNext, "lookAhead", false);
                settingsNext = ReplaceJsonBool(settingsNext, "psychoVisualTuning", false);
            }
            if (cfg.DisableEffectComposer) {
                settingsNext = ReplaceJsonBool(settingsNext, "useEffectComposer", false);
                settingsNext = ReplaceJsonBool(settingsNext, "useLynxFlyMicGift", false);
            }
            if (settingsNext != settingsRaw) {
                ValidateJson(settingsNext);
                BackupStore.AtomicWriteUtf8(Scope, "settings.json", SettingsPath(appData), settingsNext);
                if (cfg.OptimizeNvencPreset) changes.Add("NVENC 预设→p4");
                if (cfg.DisableEffectComposer) changes.Add("停用冗余特效合成器");
            }

            // 2. live-atom-settings.json: sync VIDEO.0.videoCoderSetting preset -> p4
            if (cfg.OptimizeNvencPreset && File.Exists(AtomPath(appData))) {
                string atomRaw = ReadText(AtomPath(appData));
                string atomNext = Regex.Replace(atomRaw, "(\"preset\"\\s*:\\s*\")p[567](\")", "${1}p4${2}");
                atomNext = ReplaceJsonBool(atomNext, "lookAhead", false);
                atomNext = ReplaceJsonBool(atomNext, "psychoVisualTuning", false);
                if (atomNext != atomRaw) {
                    ValidateJson(atomNext);
                    BackupStore.AtomicWriteUtf8(Scope, "live-atom-settings.json", AtomPath(appData), atomNext);
                }
            }

            // 3. mateLabStore.json & messageStyleStore.json
            if (cfg.DisableAiAndGifts) {
                if (File.Exists(MateLabPath(appData))) {
                    string raw = ReadText(MateLabPath(appData));
                    string next = raw;
                    foreach (var k in AiKeys) next = ReplaceJsonBool(next, k, false);
                    if (next != raw) {
                        ValidateJson(next);
                        BackupStore.AtomicWriteUtf8(Scope, "mateLabStore.json", MateLabPath(appData), next);
                        changes.Add("关闭 5 项 AI 流");
                    }
                }
                if (File.Exists(MessagePath(appData))) {
                    string raw = ReadText(MessagePath(appData));
                    string next = raw;
                    foreach (var k in GiftKeys) next = ReplaceJsonBool(next, k, false);
                    if (next != raw) {
                        ValidateJson(next);
                        BackupStore.AtomicWriteUtf8(Scope, "messageStyleStore.json", MessagePath(appData), next);
                        changes.Add("关闭花哨礼物与活动动效");
                    }
                }
            }

            // 4. sourceStore.json: align game & VTS capture FPS to 60 if output is 60
            if (cfg.AlignCapture60 && File.Exists(SourcePath(appData))) {
                string raw = ReadText(SourcePath(appData));
                string next = AlignGameCaptureFps(raw, cfg.GameProcess + ".exe", cfg.UseLive2D ? "VTube Studio.exe" : null, 60);
                if (next != raw) {
                    ValidateJson(next);
                    BackupStore.AtomicWriteUtf8(Scope, "sourceStore.json", SourcePath(appData), next);
                    changes.Add("捕获对齐 60 FPS");
                }
            }

            return changes.Count == 0 ? "伴侣配置已处于最优状态，无需重复写入。" : "已应用伴侣优化：" + string.Join(" · ", changes);
        }

        public static string RestoreAll(string customAppData = null, bool skipProcessCheck = false) {
            if (!skipProcessCheck && IsMateRunning())
                throw new Exception("请先完全退出「抖音直播伴侣」，再执行配置还原。");

            string appData = customAppData ?? AppPaths.MateAppData;
            int count = 0;
            var map = new[] {
                Tuple.Create("settings.json", SettingsPath(appData)),
                Tuple.Create("live-atom-settings.json", AtomPath(appData)),
                Tuple.Create("mateLabStore.json", MateLabPath(appData)),
                Tuple.Create("messageStyleStore.json", MessagePath(appData)),
                Tuple.Create("sourceStore.json", SourcePath(appData))
            };
            foreach (var pair in map) {
                if (BackupStore.RestoreOriginal(Scope, pair.Item1, pair.Item2)) count++;
            }
            return count == 0 ? "没有需要还原的伴侣配置备份。" : string.Format("已按原始备份字节级还原 {0} 个伴侣配置文件。", count);
        }

        /// <summary>
        /// Safe ordered launcher: VTS first (if Live2D enabled and not running) -> wait -> Live Companion.
        /// Eliminates the RTSS / VTS shared-texture transparency race condition.
        /// </summary>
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

        /// <summary>
        /// Discovers candidate game exe names from Mate sourceStore + currently visible windows.
        /// </summary>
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

            // 1. From sourceStore.json
            try {
                string sp = SourcePath(AppPaths.MateAppData);
                if (File.Exists(sp)) {
                    foreach (Match m in Regex.Matches(ReadText(sp), "\"exe\"\\s*:\\s*\"([^\"]+\\.exe)\"", RegexOptions.IgnoreCase)) {
                        string exe = Path.GetFileNameWithoutExtension(m.Groups[1].Value);
                        add(exe, exe + "（伴侣来源）");
                    }
                }
            } catch { }

            // 2. Running visible windows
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

        static string AlignGameCaptureFps(string json, string gameExe, string vtsExe, int fps) {
            var targets = new[] { gameExe, vtsExe }.Where(x => !string.IsNullOrEmpty(x)).ToArray();
            if (targets.Length == 0) return json;
            // Match payload objects containing target exe, update fpsLimit:true and fps:60
            return Regex.Replace(json, "\\{[^{}]*\"exe\"\\s*:\\s*\"([^\"]+)\"[^{}]*\\}", m => {
                string exe = Path.GetFileName(m.Groups[1].Value);
                if (!targets.Any(t => string.Equals(t, exe, StringComparison.OrdinalIgnoreCase))) return m.Value;
                string block = m.Value;
                block = Regex.Replace(block, "(\"fpsLimit\"\\s*:\\s*)(true|false)", "${1}true");
                block = Regex.Replace(block, "(\"fps\"\\s*:\\s*)\\d+", "${1}" + fps);
                return block;
            });
        }

        static string ReadText(string path) {
            return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)).TrimStart('\ufeff');
        }

        static void ValidateJson(string json) {
            new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }.DeserializeObject(json);
        }

        static string ReplaceJsonString(string json, string key, string val) {
            return Regex.Replace(json, "(\"" + Regex.Escape(key) + "\"\\s*:\\s*\")[^\"]*(\")", "${1}" + val + "${2}");
        }

        static string ReplaceJsonBool(string json, string key, bool val) {
            return Regex.Replace(json, "(\"" + Regex.Escape(key) + "\"\\s*:\\s*)(true|false)\\b", "${1}" + (val ? "true" : "false"));
        }

        static int IntOf(Dictionary<string, object> d, string k, int def) {
            object v;
            if (d.TryGetValue(k, out v) && v != null) {
                int n;
                if (int.TryParse(v.ToString(), out n)) return n;
            }
            return def;
        }

        static bool BoolOf(Dictionary<string, object> d, string k, bool def) {
            object v;
            if (d.TryGetValue(k, out v) && v is bool) return (bool)v;
            return def;
        }

        static string StrOf(Dictionary<string, object> d, string k, string def) {
            object v;
            if (d.TryGetValue(k, out v) && v != null && !string.IsNullOrEmpty(v.ToString())) return v.ToString();
            return def;
        }
    }
}
