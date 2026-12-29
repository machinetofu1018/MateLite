using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MateLite.Core {
    public sealed class GameModeBackup {
        public int SchemaVersion = 0;
        public long GlobalSeq;
        public bool AutoExisted;
        public int AutoValue;
        public int AutoKind = (int)RegistryValueKind.DWord;
        public bool AllowExisted;
        public int AllowValue;
        public int AllowKind = (int)RegistryValueKind.DWord;
    }

    public sealed class VtsRegEntry {
        public string Name = "";
        public bool Existed;
        public int Value;
        public int Kind = (int)RegistryValueKind.DWord;
    }

    public sealed class VtsWindowBackup {
        public int SchemaVersion = 0;
        public List<VtsRegEntry> Entries = new List<VtsRegEntry>();
    }

    public sealed class VtsUnityWindowInfo {
        public bool Found;
        public int FullscreenMode = -1; // 0/1 = Fullscreen, 3 = Windowed
        public int Width = -1;
        public int Height = -1;
        public string Summary {
            get {
                if (!Found) return "未检测到 Unity 窗口注册表";
                string mode = FullscreenMode == 3 ? "窗口化" : (FullscreenMode == 0 || FullscreenMode == 1 ? "全屏" : "模式 " + FullscreenMode);
                return string.Format("{0} ({1}×{2})", mode, Width > 0 ? Width.ToString() : "?", Height > 0 ? Height.ToString() : "?");
            }
        }
    }

    public sealed class SystemHealthReport {
        public bool GameModeOn;
        public bool GameModeKnown;
        public string HagsState = "未知";
        public string GameDvrState = "未知";
        public string PowerPlan = "未知";
        public string ObsBaseline = "未检测到 OBS 配置";
        public bool MateSpoutAvailable;
        public string MateVersion = "";
    }

    public static class SystemTuner {
        const string GameBarKey = @"Software\Microsoft\GameBar";
        const string VtsUnityKey = @"Software\Denchi\VTube Studio";
        static string GameModeBackupFile { get { return Path.Combine(AppPaths.BackupRoot, "system", "gamemode-backup.json"); } }

        static readonly string[] AllowedVtsWindowPrefixes = {
            "Screenmanager Fullscreen mode_h",
            "Screenmanager Resolution Width_h",
            "Screenmanager Resolution Height_h",
            "Screenmanager Resolution Use Native_h"
        };

        public static bool IsAllowedVtsWindowValueName(string name) {
            if (string.IsNullOrWhiteSpace(name)) return false;
            return AllowedVtsWindowPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase) && name.Length > p.Length);
        }

        /// <summary>
        /// Unified proportional 720p target window sizing shared across JSON, Unity Registry, and SafeLaunch (fixes 中-05).
        /// </summary>
        public static void ComputeTargetVtsWindow720p(int curW, int curH, out int targetW, out int targetH) {
            if (curW > 0 && curH > 0) {
                int nw, nh;
                if (VtsOptimizer.ComputeDownscaledWindow(curW, curH, 1280, 720, out nw, out nh)) {
                    targetW = nw;
                    targetH = nh;
                } else {
                    targetW = curW;
                    targetH = curH;
                }
            } else {
                targetW = 1280;
                targetH = 720;
            }
        }

        public static SystemHealthReport Inspect() {
            var r = new SystemHealthReport();
            bool known;
            r.GameModeOn = ReadGameMode(out known);
            r.GameModeKnown = known;
            r.HagsState = ReadHags();
            r.GameDvrState = ReadGameDvrState();
            r.PowerPlan = ReadPowerPlan();
            r.ObsBaseline = ReadObsBaseline();
            string verDir;
            r.MateVersion = AppPaths.FindMateActiveVersion(out verDir);
            r.MateSpoutAvailable = AppPaths.IsMateSpoutPluginPresent();
            return r;
        }

        public static bool ReadGameMode() { bool k; return ReadGameMode(out k); }

        public static bool ReadGameMode(out bool known) {
            known = false;
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(GameBarKey)) {
                    if (key == null) { known = true; return true; }
                    object val = key.GetValue("AutoGameModeEnabled");
                    known = true;
                    return val == null || Convert.ToInt32(val) != 0;
                }
            } catch { known = false; return false; }
        }

        public static GameModeBackup CaptureGameModeState() {
            var b = new GameModeBackup { SchemaVersion = 1 };
            using (var key = Registry.CurrentUser.OpenSubKey(GameBarKey)) {
                if (key != null) {
                    object v1 = key.GetValue("AutoGameModeEnabled");
                    if (v1 != null) {
                        b.AutoExisted = true;
                        b.AutoValue = Convert.ToInt32(v1);
                        b.AutoKind = (int)key.GetValueKind("AutoGameModeEnabled");
                    }
                    object v2 = key.GetValue("AllowAutoGameMode");
                    if (v2 != null) {
                        b.AllowExisted = true;
                        b.AllowValue = Convert.ToInt32(v2);
                        b.AllowKind = (int)key.GetValueKind("AllowAutoGameMode");
                    }
                }
            }
            return b;
        }

        /// <summary>
        /// Shared strict raw-JSON validator for GameModeBackup used by BOTH standalone & unified batch restore (fixes 高-06).
        /// </summary>
        public static GameModeBackup ValidateGameModeBackupRaw(Dictionary<string, object> d) {
            if (d == null) throw new InvalidDataException("游戏模式备份不是有效 JSON 对象。");
            string[] required = { "SchemaVersion", "AutoExisted", "AutoValue", "AutoKind", "AllowExisted", "AllowValue", "AllowKind" };
            foreach (var k in required) {
                if (!d.ContainsKey(k) || d[k] == null) throw new InvalidDataException("游戏模式备份缺少必填字段：" + k);
            }
            if (!(d["AutoExisted"] is bool) || !(d["AllowExisted"] is bool))
                throw new InvalidDataException("游戏模式备份存在标记类型错误。");
            int ver = Convert.ToInt32(d["SchemaVersion"]);
            if (ver != 1) throw new InvalidDataException("不支持的游戏模式备份版本：" + ver);
            int k1 = Convert.ToInt32(d["AutoKind"]), k2 = Convert.ToInt32(d["AllowKind"]);
            if (!IsSupportedRegIntKind(k1) || !IsSupportedRegIntKind(k2))
                throw new InvalidDataException("游戏模式备份包含无效注册表类型。");
            long gseq = 0;
            if (d.ContainsKey("GlobalSeq") && d["GlobalSeq"] != null) gseq = Convert.ToInt64(d["GlobalSeq"]);
            return new GameModeBackup {
                SchemaVersion = ver,
                GlobalSeq = gseq,
                AutoExisted = (bool)d["AutoExisted"],
                AutoValue = Convert.ToInt32(d["AutoValue"]),
                AutoKind = k1,
                AllowExisted = (bool)d["AllowExisted"],
                AllowValue = Convert.ToInt32(d["AllowValue"]),
                AllowKind = k2
            };
        }

        static bool IsSupportedRegIntKind(int kind) {
            return kind == (int)RegistryValueKind.DWord || kind == (int)RegistryValueKind.QWord;
        }

        public static GameModeBackup ParseAndValidateGameModeBackup(string rawJson) {
            var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(rawJson);
            return ValidateGameModeBackupRaw(d);
        }

        public static GameModeBackup SetGameMode(bool enabled, bool recordStandaloneBackup = true) {
            var original = CaptureGameModeState();
            if (recordStandaloneBackup) {
                long newSeq = BackupStore.NextGlobalSeq();
                Directory.CreateDirectory(Path.GetDirectoryName(GameModeBackupFile));
                GameModeBackup toSave;
                if (File.Exists(GameModeBackupFile)) {
                    // A-H07: Preserve original baseline values while updating GlobalSeq to latest modification!
                    toSave = ParseAndValidateGameModeBackup(File.ReadAllText(GameModeBackupFile, Encoding.UTF8));
                    toSave.GlobalSeq = newSeq;
                } else {
                    toSave = original;
                    toSave.GlobalSeq = newSeq;
                }
                BackupStore.SameVolumeAtomicReplace(GameModeBackupFile,
                    new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(toSave)));
            }

            int target = enabled ? 1 : 0;
            bool firstWritten = false;
            bool secondWritten = false;
            try {
                using (var key = Registry.CurrentUser.CreateSubKey(GameBarKey)) {
                    if (key == null) throw new Exception("无法访问 GameBar 注册表项。");
                    key.SetValue("AutoGameModeEnabled", target, RegistryValueKind.DWord);
                    firstWritten = true;
                    key.SetValue("AllowAutoGameMode", target, RegistryValueKind.DWord);
                    secondWritten = true;
                }
                var after = CaptureGameModeState();
                if (!after.AutoExisted || after.AutoValue != target || after.AutoKind != (int)RegistryValueKind.DWord ||
                    !after.AllowExisted || after.AllowValue != target || after.AllowKind != (int)RegistryValueKind.DWord)
                    throw new IOException("游戏模式注册表回读验证不一致。");
                return original;
            } catch (Exception ex) {
                if (firstWritten || secondWritten) {
                    try { ApplyGameModeStateVerified(original); }
                    catch (Exception rex) { throw new Exception("写入游戏模式失败且自动回滚失败：" + ex.Message + " / " + rex.Message, ex); }
                }
                throw;
            }
        }

        /// <summary>
        /// Restores both GameMode values with type+value read-back verification and full 2-value rollback on failure (fixes 中-04).
        /// </summary>
        public static void ApplyGameModeStateVerified(GameModeBackup snap) {
            if (snap == null || snap.SchemaVersion != 1 || !IsSupportedRegIntKind(snap.AutoKind) || !IsSupportedRegIntKind(snap.AllowKind))
                throw new InvalidDataException("游戏模式备份结构无效或版本缺失，已拒绝还原。");

            var preRestore = CaptureGameModeState();
            bool firstRestored = false;
            bool secondRestored = false;
            try {
                using (var key = Registry.CurrentUser.CreateSubKey(GameBarKey)) {
                    if (key == null) throw new Exception("无法打开 GameBar 注册表项进行还原。");
                    if (snap.AutoExisted) key.SetValue("AutoGameModeEnabled", snap.AutoValue, (RegistryValueKind)snap.AutoKind);
                    else key.DeleteValue("AutoGameModeEnabled", false);
                    firstRestored = true;

                    if (snap.AllowExisted) key.SetValue("AllowAutoGameMode", snap.AllowValue, (RegistryValueKind)snap.AllowKind);
                    else key.DeleteValue("AllowAutoGameMode", false);
                    secondRestored = true;
                }
                var verify = CaptureGameModeState();
                if (verify.AutoExisted != snap.AutoExisted || (snap.AutoExisted && (verify.AutoValue != snap.AutoValue || verify.AutoKind != snap.AutoKind)) ||
                    verify.AllowExisted != snap.AllowExisted || (snap.AllowExisted && (verify.AllowValue != snap.AllowValue || verify.AllowKind != snap.AllowKind))) {
                    throw new IOException("游戏模式注册表还原后回读验证失败。");
                }
            } catch {
                // 中-04: Roll back BOTH written values in reverse order!
                try {
                    using (var key = Registry.CurrentUser.CreateSubKey(GameBarKey)) {
                        if (key != null) {
                            if (secondRestored) {
                                if (preRestore.AllowExisted) key.SetValue("AllowAutoGameMode", preRestore.AllowValue, (RegistryValueKind)preRestore.AllowKind);
                                else key.DeleteValue("AllowAutoGameMode", false);
                            }
                            if (firstRestored) {
                                if (preRestore.AutoExisted) key.SetValue("AutoGameModeEnabled", preRestore.AutoValue, (RegistryValueKind)preRestore.AutoKind);
                                else key.DeleteValue("AutoGameModeEnabled", false);
                            }
                        }
                    }
                } catch { }
                throw;
            }
        }

        public static long ReadStandaloneGameModeGlobalSeqFloor() {
            if (!File.Exists(GameModeBackupFile)) return 0;
            try {
                var snap = ParseAndValidateGameModeBackup(File.ReadAllText(GameModeBackupFile, Encoding.UTF8));
                return snap.GlobalSeq;
            } catch { return 0; }
        }

        // A-H08: Never swallow corrupted standalone GameMode backup as "false" (no conflict)!
        public static bool HasStandaloneGameModeBackupNewerThan(long thanGlobalSeq) {
            if (!File.Exists(GameModeBackupFile)) return false;
            var snap = ParseAndValidateGameModeBackup(File.ReadAllText(GameModeBackupFile, Encoding.UTF8));
            return snap.GlobalSeq > thanGlobalSeq;
        }

        public static bool RestoreGameModeBackup() {
            if (!File.Exists(GameModeBackupFile)) return false;
            string raw = File.ReadAllText(GameModeBackupFile, Encoding.UTF8);
            var snap = ParseAndValidateGameModeBackup(raw);
            string blocking = BackupStore.FindNewerActiveUnifiedBatchCovering("gamemode", snap.GlobalSeq);
            if (!string.IsNullOrEmpty(blocking))
                throw new InvalidOperationException("检测到更新的统一批次 " + blocking + " 包含游戏模式变更，请先还原该批次。");
            ApplyGameModeStateVerified(snap);
            File.Delete(GameModeBackupFile);
            return true;
        }

        // === Unity VTube Studio Fullscreen / Windowed 720p Registry Management (Hardened in 0.6.5) ===

        public static VtsUnityWindowInfo InspectVtsUnityWindow() {
            var info = new VtsUnityWindowInfo();
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(VtsUnityKey)) {
                    if (key == null) return info;
                    foreach (string name in key.GetValueNames()) {
                        if (name.StartsWith("Screenmanager Fullscreen mode_h", StringComparison.OrdinalIgnoreCase)) {
                            info.FullscreenMode = Convert.ToInt32(key.GetValue(name));
                            info.Found = true;
                        } else if (name.StartsWith("Screenmanager Resolution Width_h", StringComparison.OrdinalIgnoreCase)) {
                            info.Width = Convert.ToInt32(key.GetValue(name));
                            info.Found = true;
                        } else if (name.StartsWith("Screenmanager Resolution Height_h", StringComparison.OrdinalIgnoreCase)) {
                            info.Height = Convert.ToInt32(key.GetValue(name));
                            info.Found = true;
                        }
                    }
                }
            } catch { }
            return info;
        }

        static int GetVtsWindowSemanticSlot(string name) {
            if (string.IsNullOrWhiteSpace(name)) return -1;
            for (int i = 0; i < AllowedVtsWindowPrefixes.Length; i++) {
                if (name.StartsWith(AllowedVtsWindowPrefixes[i], StringComparison.OrdinalIgnoreCase) && name.Length > AllowedVtsWindowPrefixes[i].Length)
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// A-H09: Enforce exact same semantic uniqueness (at most 1 value per category, max 4 total) during capture as during restore!
        /// </summary>
        public static VtsWindowBackup CaptureVtsUnityWindowState() {
            var backup = new VtsWindowBackup { SchemaVersion = 1 };
            var seenSlots = new HashSet<int>();
            using (var key = Registry.CurrentUser.OpenSubKey(VtsUnityKey)) {
                if (key == null) return backup;
                foreach (string name in key.GetValueNames()) {
                    int slot = GetVtsWindowSemanticSlot(name);
                    if (slot < 0) continue;
                    if (!seenSlots.Add(slot)) {
                        // Duplicate semantic key in Unity registry -> return empty so MateLite refuses creating an unrestorable backup!
                        backup.Entries.Clear();
                        return backup;
                    }
                    object val = key.GetValue(name);
                    if (val == null) continue;
                    var kind = key.GetValueKind(name);
                    if (!IsSupportedRegIntKind((int)kind)) continue;
                    backup.Entries.Add(new VtsRegEntry {
                        Name = name,
                        Existed = true,
                        Value = Convert.ToInt32(val),
                        Kind = (int)kind
                    });
                }
            }
            return backup;
        }

        /// <summary>
        /// Strict raw-JSON validation for VtsWindowBackup (fixes 高-05):
        /// - Requires SchemaVersion == 1, non-empty Entries (1..4 unique items)
        /// - Every Name MUST match one of the 4 allowed Unity Screenmanager prefixes (blocks touching arbitrary Unity prefs!)
        /// - Explicit boolean Existed, supported RegistryValueKind, explicit numeric Value
        /// </summary>
        public static VtsWindowBackup ValidateVtsWindowBackupRaw(Dictionary<string, object> d) {
            if (d == null) throw new InvalidDataException("VTS Unity 窗口备份不是有效 JSON 对象。");
            if (!d.ContainsKey("SchemaVersion") || d["SchemaVersion"] == null)
                throw new InvalidDataException("VTS Unity 窗口备份缺少 SchemaVersion。");
            int ver = Convert.ToInt32(d["SchemaVersion"]);
            if (ver != 1) throw new InvalidDataException("不支持的 VTS Unity 窗口备份版本：" + ver);
            if (!d.ContainsKey("Entries") || !(d["Entries"] is IList))
                throw new InvalidDataException("VTS Unity 窗口备份缺少 Entries 数组。");

            var rawList = (IList)d["Entries"];
            if (rawList.Count == 0 || rawList.Count > 4)
                throw new InvalidDataException("VTS Unity 窗口备份条目数无效：" + rawList.Count);

            var result = new VtsWindowBackup { SchemaVersion = 1 };
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenSlots = new HashSet<int>();
            foreach (var item in rawList) {
                var ed = item as Dictionary<string, object>;
                if (ed == null) throw new InvalidDataException("VTS Unity 窗口备份包含非对象条目。");
                foreach (var req in new[] { "Name", "Existed", "Value", "Kind" }) {
                    if (!ed.ContainsKey(req) || ed[req] == null)
                        throw new InvalidDataException("VTS Unity 窗口备份条目缺少必填字段：" + req);
                }
                string name = ed["Name"] as string;
                int slot = GetVtsWindowSemanticSlot(name);
                if (slot < 0)
                    throw new InvalidDataException("VTS Unity 窗口备份包含非窗口配置键：" + (name ?? "(null)"));
                if (!seenNames.Add(name) || !seenSlots.Add(slot))
                    throw new InvalidDataException("VTS Unity 窗口备份包含重复窗口语义键：" + name);
                if (!(ed["Existed"] is bool))
                    throw new InvalidDataException("VTS Unity 窗口备份 Existed 类型无效。");
                bool existed = (bool)ed["Existed"];
                int kind = Convert.ToInt32(ed["Kind"]);
                if (existed && !IsSupportedRegIntKind(kind))
                    throw new InvalidDataException("VTS Unity 窗口备份包含不支持的注册表类型：" + kind);
                int val = Convert.ToInt32(ed["Value"]);
                result.Entries.Add(new VtsRegEntry { Name = name, Existed = existed, Value = val, Kind = kind });
            }
            return result;
        }

        public static VtsWindowBackup ParseAndValidateVtsWindowBackup(string rawJson) {
            var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(rawJson);
            return ValidateVtsWindowBackupRaw(d);
        }

        static void ValidateVtsWindowBackupStruct(VtsWindowBackup snap) {
            if (snap == null || snap.SchemaVersion != 1 || snap.Entries == null || snap.Entries.Count == 0 || snap.Entries.Count > 4)
                throw new InvalidDataException("VTS Unity 窗口备份结构无效或为空。");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenSlots = new HashSet<int>();
            foreach (var e in snap.Entries) {
                int slot = e == null ? -1 : GetVtsWindowSemanticSlot(e.Name);
                if (slot < 0)
                    throw new InvalidDataException("VTS Unity 窗口备份包含非窗口配置键。");
                if (!seen.Add(e.Name) || !seenSlots.Add(slot))
                    throw new InvalidDataException("VTS Unity 窗口备份包含重复窗口语义键：" + e.Name);
                if (e.Existed && !IsSupportedRegIntKind(e.Kind))
                    throw new InvalidDataException("VTS Unity 窗口备份包含不支持的注册表类型：" + e.Kind);
            }
        }

        public static bool NeedsVtsUnityWindow720p(out int targetW, out int targetH) {
            targetW = 1280; targetH = 720;
            var orig = CaptureVtsUnityWindowState();
            if (orig.Entries.Count == 0) return false;
            var info = InspectVtsUnityWindow();
            ComputeTargetVtsWindow720p(info.Width, info.Height, out targetW, out targetH);
            foreach (var e in orig.Entries) {
                if (e.Name.StartsWith("Screenmanager Fullscreen mode_h", StringComparison.OrdinalIgnoreCase) && e.Value != 3) return true;
                if (e.Name.StartsWith("Screenmanager Resolution Width_h", StringComparison.OrdinalIgnoreCase) && e.Value != targetW) return true;
                if (e.Name.StartsWith("Screenmanager Resolution Height_h", StringComparison.OrdinalIgnoreCase) && e.Value != targetH) return true;
                if (e.Name.StartsWith("Screenmanager Resolution Use Native_h", StringComparison.OrdinalIgnoreCase) && e.Value != 0) return true;
            }
            return false;
        }

        /// <summary>
        /// Sets Unity VTS PlayerPrefs registry to Windowed (mode=3) with unified proportional 720p sizing,
        /// per-entry read-back verification, and full rollback on failure (fixes 中-05 & 高-05).
        /// </summary>
        public static bool ApplyVtsUnityWindow720p(out VtsWindowBackup originalBackup, out int appliedW, out int appliedH) {
            originalBackup = CaptureVtsUnityWindowState();
            appliedW = 1280; appliedH = 720;
            if (originalBackup.Entries.Count == 0) return false;

            var info = InspectVtsUnityWindow();
            ComputeTargetVtsWindow720p(info.Width, info.Height, out appliedW, out appliedH);

            var desired = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            bool anyDiff = false;
            foreach (var e in originalBackup.Entries) {
                int target = e.Value;
                if (e.Name.StartsWith("Screenmanager Fullscreen mode_h", StringComparison.OrdinalIgnoreCase)) target = 3;
                else if (e.Name.StartsWith("Screenmanager Resolution Width_h", StringComparison.OrdinalIgnoreCase)) target = appliedW;
                else if (e.Name.StartsWith("Screenmanager Resolution Height_h", StringComparison.OrdinalIgnoreCase)) target = appliedH;
                else if (e.Name.StartsWith("Screenmanager Resolution Use Native_h", StringComparison.OrdinalIgnoreCase)) target = 0;
                desired[e.Name] = target;
                if (target != e.Value) anyDiff = true;
            }
            if (!anyDiff) return false;

            var written = new Stack<VtsRegEntry>();
            try {
                using (var key = Registry.CurrentUser.CreateSubKey(VtsUnityKey)) {
                    if (key == null) throw new Exception("无法访问 VTube Studio Unity 注册表项。");
                    foreach (var origEntry in originalBackup.Entries) {
                        int val = desired[origEntry.Name];
                        key.SetValue(origEntry.Name, val, RegistryValueKind.DWord);
                        written.Push(origEntry);
                    }
                    // Per-entry read-back verification (value + kind)
                    foreach (var kv in desired) {
                        object rb = key.GetValue(kv.Key);
                        if (rb == null || Convert.ToInt32(rb) != kv.Value || key.GetValueKind(kv.Key) != RegistryValueKind.DWord)
                            throw new IOException("VTS Unity 窗口注册表回读验证不一致：" + kv.Key);
                    }
                }
                return true;
            } catch (Exception ex) {
                // A-H04: Propagate internal rollback failure explicitly instead of swallowing!
                var rbErrs = new List<string>();
                try {
                    using (var key = Registry.CurrentUser.CreateSubKey(VtsUnityKey)) {
                        if (key == null) throw new Exception("无法打开注册表执行内部回滚");
                        while (written.Count > 0) {
                            var prev = written.Pop();
                            if (prev.Existed) key.SetValue(prev.Name, prev.Value, (RegistryValueKind)prev.Kind);
                            else key.DeleteValue(prev.Name, false);
                        }
                    }
                } catch (Exception rex) { rbErrs.Add(rex.Message); }
                if (rbErrs.Count > 0)
                    throw new IOException("VTS Unity 窗口注册表写入及内部回滚失败：" + ex.Message + " / " + string.Join("; ", rbErrs), ex);
                throw;
            }
        }

        /// <summary>
        /// Strict, verified, transactional restore of VTS Unity window registry entries (fixes 高-05).
        /// </summary>
        public static void RestoreVtsUnityWindowState(VtsWindowBackup snap) {
            ValidateVtsWindowBackupStruct(snap);
            var preMap = new Dictionary<string, VtsRegEntry>(StringComparer.OrdinalIgnoreCase);
            using (var key = Registry.CurrentUser.OpenSubKey(VtsUnityKey)) {
                if (key != null) {
                    foreach (var e in snap.Entries) {
                        object cur = key.GetValue(e.Name);
                        if (cur != null) {
                            preMap[e.Name] = new VtsRegEntry {
                                Name = e.Name, Existed = true,
                                Value = Convert.ToInt32(cur), Kind = (int)key.GetValueKind(e.Name)
                            };
                        } else {
                            preMap[e.Name] = new VtsRegEntry { Name = e.Name, Existed = false };
                        }
                    }
                }
            }

            var applied = new Stack<string>();
            try {
                using (var key = Registry.CurrentUser.CreateSubKey(VtsUnityKey)) {
                    if (key == null) throw new Exception("无法打开 VTS Unity 注册表项进行还原。");
                    foreach (var e in snap.Entries) {
                        if (e.Existed) key.SetValue(e.Name, e.Value, (RegistryValueKind)e.Kind);
                        else key.DeleteValue(e.Name, false);
                        applied.Push(e.Name);
                    }
                    // Read-back verification of existence, value, and kind for every restored entry
                    foreach (var e in snap.Entries) {
                        object rb = key.GetValue(e.Name);
                        if (e.Existed) {
                            if (rb == null || Convert.ToInt32(rb) != e.Value || (int)key.GetValueKind(e.Name) != e.Kind)
                                throw new IOException("VTS Unity 注册表还原后回读不一致：" + e.Name);
                        } else if (rb != null) {
                            throw new IOException("VTS Unity 注册表删除后仍存在：" + e.Name);
                        }
                    }
                }
            } catch {
                // Reverse rollback to pre-restore snapshot
                try {
                    using (var key = Registry.CurrentUser.CreateSubKey(VtsUnityKey)) {
                        if (key != null) {
                            while (applied.Count > 0) {
                                string name = applied.Pop();
                                VtsRegEntry pre;
                                if (preMap.TryGetValue(name, out pre)) {
                                    if (pre.Existed) key.SetValue(pre.Name, pre.Value, (RegistryValueKind)pre.Kind);
                                    else key.DeleteValue(pre.Name, false);
                                }
                            }
                        }
                    }
                } catch { }
                throw;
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
            try {
                string logDir = Path.Combine(AppPaths.ObsAppData, "logs");
                if (Directory.Exists(logDir)) {
                    var latest = new DirectoryInfo(logDir).GetFiles("*.txt").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                    if (latest != null && File.ReadAllText(latest.FullName).Contains("Hardware-Accelerated GPU Scheduling enabled"))
                        return "已开启（由系统日志确认）";
                }
            } catch { }
            return "未知（未在注册表显式配置）";
        }

        static string ReadGameDvrState() {
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\GameDVR")) {
                    if (key == null) return "未配置（系统默认）";
                    object v = key.GetValue("AppCaptureEnabled");
                    if (v == null) return "未配置（系统默认）";
                    return Convert.ToInt32(v) == 0 ? "已关闭" : "已开启";
                }
            } catch { return "查询失败"; }
        }

        static string ReadPowerPlan() {
            try {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes")) {
                    if (key != null) {
                        string guid = (key.GetValue("ActivePowerScheme") as string ?? "").ToLowerInvariant();
                        if (guid.Contains("381b4222")) return "平衡（Balanced）";
                        if (guid.Contains("8c5e7fda")) return "高性能（High Performance）";
                        if (guid.Contains("e9a42b02")) return "卓越性能（Ultimate）";
                        if (guid.Contains("a1841308")) return "节能（Power Saver）";
                        return string.IsNullOrEmpty(guid) ? "未知" : guid;
                    }
                }
            } catch { }
            return "未知";
        }

        /// <summary>
        /// Parses OBS Video FPS for all 3 modes: FPSType=0 (FPSCommon), FPSType=1 (FPSInt), FPSType=2 (FPSNum/FPSDen) (fixes 低-04).
        /// </summary>
        public static string ParseObsFpsFromIni(string rawIni) {
            string fpsType = ReadIniSectionKey(rawIni, "Video", "FPSType");
            if (fpsType == "1") {
                string val = ReadIniSectionKey(rawIni, "Video", "FPSInt");
                return string.IsNullOrEmpty(val) ? "" : val;
            }
            if (fpsType == "2") {
                int num, den;
                if (int.TryParse(ReadIniSectionKey(rawIni, "Video", "FPSNum"), out num) &&
                    int.TryParse(ReadIniSectionKey(rawIni, "Video", "FPSDen"), out den) &&
                    num > 0 && den > 0) {
                    return string.Format("{0:F2} ({1}/{2})", (double)num / den, num, den);
                }
                return "";
            }
            return ReadIniSectionKey(rawIni, "Video", "FPSCommon");
        }

        static string ReadObsBaseline() {
            try {
                string profRoot = Path.Combine(AppPaths.ObsAppData, @"basic\profiles");
                if (!Directory.Exists(profRoot)) return "未检测到 OBS 配置";
                string activeDir = null;
                bool confirmedActive = false;
                string globalIni = Path.Combine(AppPaths.ObsAppData, "global.ini");
                if (File.Exists(globalIni)) {
                    string profDirName = ReadIniSectionKey(File.ReadAllText(globalIni, Encoding.UTF8), "Basic", "ProfileDir");
                    if (!string.IsNullOrEmpty(profDirName)) {
                        string candidate = Path.Combine(profRoot, profDirName);
                        if (Directory.Exists(candidate)) { activeDir = candidate; confirmedActive = true; }
                    }
                }
                if (activeDir == null) {
                    activeDir = Directory.GetDirectories(profRoot)
                        .OrderByDescending(d => File.Exists(Path.Combine(d, "basic.ini")) ? File.GetLastWriteTimeUtc(Path.Combine(d, "basic.ini")) : DateTime.MinValue)
                        .FirstOrDefault();
                }
                if (activeDir == null) return "未检测到 OBS 配置文件";
                string ini = Path.Combine(activeDir, "basic.ini");
                if (!File.Exists(ini)) return "未检测到 OBS basic.ini";
                string raw = File.ReadAllText(ini, Encoding.UTF8);
                string profName = Path.GetFileName(activeDir);
                string cx = ReadIniSectionKey(raw, "Video", "OutputCX"), cy = ReadIniSectionKey(raw, "Video", "OutputCY");
                string fps = ParseObsFpsFromIni(raw);
                string outMode = ReadIniSectionKey(raw, "Output", "Mode");
                bool simple = string.IsNullOrEmpty(outMode) || string.Equals(outMode, "Simple", StringComparison.OrdinalIgnoreCase);
                string enc = simple ? ReadIniSectionKey(raw, "SimpleOutput", "StreamEncoder") : ReadIniSectionKey(raw, "AdvOut", "Encoder");
                string bitrate = simple ? ReadIniSectionKey(raw, "SimpleOutput", "VBitrate") : "见高级输出";
                string preset = simple ? ReadIniSectionKey(raw, "SimpleOutput", "NVENCPreset2") : "见高级输出";
                string res = (!string.IsNullOrEmpty(cx) && !string.IsNullOrEmpty(cy)) ? (cx + "×" + cy) : "未知";
                return string.Format("OBS {0}[{1}]：{2} · {3} · 编码器 {4} · 码率 {5} · 预设 {6}",
                    confirmedActive ? "活动配置" : "推测最近配置", profName, res,
                    string.IsNullOrEmpty(fps) ? "帧率未知" : fps + " FPS",
                    string.IsNullOrEmpty(enc) ? "未知" : enc,
                    string.IsNullOrEmpty(bitrate) ? "未知" : bitrate,
                    string.IsNullOrEmpty(preset) ? "未知" : preset);
            } catch { return "读取 OBS 配置失败"; }
        }

        static string ReadIniSectionKey(string raw, string section, string key) {
            bool inSection = false;
            foreach (string rawLine in raw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)) {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]")) {
                    inSection = string.Equals(line.Substring(1, line.Length - 2).Trim(), section, StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inSection) continue;
                int eq = line.IndexOf('=');
                if (eq > 0 && string.Equals(line.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase))
                    return line.Substring(eq + 1).Trim();
            }
            return "";
        }
    }
}
