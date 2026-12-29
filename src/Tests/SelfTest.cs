using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using MateLite.Core;
using MateLite.UI;

namespace MateLite.Tests {
    public static class SelfTest {
        static void Assert(bool cond, string msg) {
            if (!cond) throw new Exception("SelfTest failed: " + msg);
        }

        public static void RunAll(MainWindow win, string testRoot, string outputDir) {
            // H-R01: Verify strict pre-isolation & zero overlap with production LocalRoot!
            Assert(AppPaths.IsIsolatedRoot && !AppPaths.PathsOverlap(AppPaths.LocalRoot, AppPaths.ProductionLocalRoot),
                "H-R01: Test root must be strictly disjoint from production LocalRoot");
            Directory.CreateDirectory(outputDir);

            var log = new StringBuilder();
            log.AppendLine("=== MateLite 0.6.4 Audit-Grade SelfTest ===");
            log.AppendLine("TestRoot: " + testRoot + " | OutDir: " + outputDir);

            // 1. CPU Topology, non-contiguous formatting & numeric version compare
            var topo = CpuTopology.Detect();
            Assert(topo.LogicalProcessors >= 2 && topo.CoreGroups.Count == topo.PhysicalCores, "topology core groups");
            Assert(CpuTopology.FormatCoreIdRanges(new[] { 4, 6, 7, 8, 12 }).Contains("4, 6–8, 12"), "non-contiguous core range label");
            Version v9, v10;
            Assert(AppPaths.TryParseNumericVersion("9.9.9", out v9) && AppPaths.TryParseNumericVersion("10.0.1", out v10) && v10 > v9, "numeric version");
            log.AppendLine("[OK] Topology & numeric version OK");

            // 2. H-R02, H-R03, H-R04: Cross-process WAL Mutex, Original CPU Set Preservation, Corrupted Ledger, 100x Named Job
            string isoResult = CoreIsolator.RunSelfTest();
            log.AppendLine("[OK] CoreIsolator: " + isoResult);

            // 3. Inverted Cross-Integrity Pipe (UI server <-> Worker client) + verified stop
            using (var client = new IsolatorClient()) {
                var pol = new IsolationPolicy {
                    GameProcess = "NonExistentGameForTest",
                    AlwaysActive = false,
                    IsolateMateUi = true,
                    CapElectronCpu = true,
                    ElectronCpuCapPercent = 15
                };
                client.StartAsync(pol, false).Wait();
                var st = client.SyncAsync(pol, 1500).Result;
                Assert(client.IsRunning && st != null && st.WaitingGame, "inverted pipe worker start & sync");
                bool stoppedClean = client.StopAsync().Result;
                Assert(stoppedClean && !client.IsRunning, "inverted pipe worker verified stop");
                log.AppendLine("[OK] Inverted Cross-Integrity Pipe Worker IPC & verified stop OK");
            }

            // 4. MateOptimizer: M-R12 (wrong non-string encoder type), 59.94 guard, TOCTOU, strict int FPS==60 (L-R02), byte+BOM restore
            string tmpMate = Path.Combine(testRoot, "mate");
            Directory.CreateDirectory(Path.Combine(tmpMate, "storage"));
            Directory.CreateDirectory(Path.Combine(tmpMate, "WBStore"));
            var cfgBase = new AppConfig { GameProcess = "r5apex_dx12", UseLive2D = true, OptimizeNvencPreset = true, DisableAiAndGifts = true, AlignCapture60 = true };
            List<string> notes;

            // M-R12: non-string newVideoEnc MUST reject NVENC optimization!
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"),
                Encoding.UTF8.GetBytes("{\"resolution\":[1920,1080],\"fps\":60,\"bitrate\":8000,\"encoderCore\":\"NVENC\",\"newVideoEnc\":12345,\"preset\":\"p6\",\"lookAhead\":true}"));
            Assert(MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes).Count == 0, "M-R12: non-string encoder field must reject NVENC edit");

            // 59.94 fractional fps guard
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"),
                Encoding.UTF8.GetBytes("{\"resolution\":[1920,1080],\"fps\":59.94,\"bitrate\":8000,\"encoderCore\":\"NVENC\",\"newVideoEnc\":\"HEVC_NVENC_EX\",\"preset\":\"p4\",\"lookAhead\":false}"));
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\sourceStore.json"),
                Encoding.UTF8.GetBytes("{\"sourceStore\":{\"currentScene\":\"s1\",\"sceneSource\":{\"s1\":{\"data\":{\"g1\":{\"type\":\"game\",\"visible\":true,\"payload\":{\"exe\":\"r5apex_dx12.exe\",\"fps\":120,\"fpsLimit\":false}}}}}}}"));
            Assert(MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes).Count == 0, "fractional 59.94 fps must not trigger 60 alignment");

            byte[] bom = new byte[] { 0xEF, 0xBB, 0xBF };
            byte[] origSettings = bom.Concat(Encoding.UTF8.GetBytes("{\"resolution\":[1920,1080],\"fps\":60,\"bitrate\":8000,\"encoderCore\":\"NVENC\",\"newVideoEnc\":\"HEVC_NVENC_EX\",\"preset\":\"p6\",\"lookAhead\":true,\"psychoVisualTuning\":true,\"useLynxFlyMicGift\":true}")).ToArray();
            byte[] origAtom = Encoding.UTF8.GetBytes("{\"VIDEO\":{\"0\":{\"videoCoderSetting\":{\"encoderCore\":\"NVENC\",\"preset\":\"p6\",\"lookAhead\":true,\"psychoVisualTuning\":false}}},\"GAME_LINK\":{\"1\":{\"videoCoderSetting\":{\"encoderCore\":\"\",\"preset\":\"p1\"}}}}");
            byte[] origLab = Encoding.UTF8.GetBytes("{\"mateLabStore\":{\"enableAISummary\":true,\"enableAiComment\":true,\"gameHighlightEnabled\":true,\"gameHighlightBacktrackingEnabled\":true,\"enableVoiceTrigger\":true}}");
            byte[] origMsg = Encoding.UTF8.GetBytes("{\"messageStyleStore\":{\"newMessageSetting\":{\"showGiftEffect\":true,\"showNormalGiftEffect\":true,\"showFlyMicGiftEffect\":true,\"showFaceGiftEffect\":true,\"showReservationLiveMessage\":true,\"showPopularityBonusPointsMessage\":true,\"showLuckyBagMessage\":true,\"showFansclubMessage\":true}}}");
            byte[] origSrc = Encoding.UTF8.GetBytes("{\"sourceStore\":{\"currentScene\":\"s1\",\"sceneSource\":{\"s1\":{\"data\":{\"g1\":{\"type\":\"game\",\"visible\":true,\"payload\":{\"exe\":\"r5apex_dx12.exe\",\"fps\":29.97,\"fpsLimit\":false,\"nested\":{\"a\":1}}},\"g2\":{\"type\":\"game\",\"visible\":true,\"payload\":{\"exe\":\"VTube Studio.exe\",\"fps\":1e2,\"fpsLimit\":false}},\"w1\":{\"type\":\"window\",\"visible\":true,\"payload\":{\"exe\":\"r5apex_dx12.exe\",\"fps\":144,\"fpsLimit\":false}}}}}}}");

            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), origSettings);
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\live-atom-settings.json"), origAtom);
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\mateLabStore.json"), origLab);
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\messageStyleStore.json"), origMsg);
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\sourceStore.json"), origSrc);

            // TOCTOU test
            var toctouPlan = MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes);
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), origSettings.Concat(Encoding.UTF8.GetBytes(" ")).ToArray());
            bool toctouBlocked = false;
            try { BackupStore.CommitBatch(MateOptimizer.Scope, tmpMate, toctouPlan); }
            catch (IOException) { toctouBlocked = true; }
            Assert(toctouBlocked, "TOCTOU external edit must abort CommitBatch");
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), origSettings);

            string applyRes = MateOptimizer.Apply(cfgBase, tmpMate, true);
            // L-R02: Exact integer type check (rejects 59.94 or string "60")!
            var js = new JavaScriptSerializer();
            var parsedSrc = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(tmpMate, @"WBStore\sourceStore.json"), Encoding.UTF8));
            var dataDict = (Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)parsedSrc["sourceStore"])["sceneSource"])["s1"])["data"];
            var g1p = (Dictionary<string, object>)((Dictionary<string, object>)dataDict["g1"])["payload"];
            var g2p = (Dictionary<string, object>)((Dictionary<string, object>)dataDict["g2"])["payload"];
            var w1p = (Dictionary<string, object>)((Dictionary<string, object>)dataDict["w1"])["payload"];
            Assert((bool)g1p["fpsLimit"] && g1p["fps"] is int && (int)g1p["fps"] == 60, "L-R02: g1 fps strictly int 60");
            Assert((bool)g2p["fpsLimit"] && g2p["fps"] is int && (int)g2p["fps"] == 60, "L-R02: g2 fps strictly int 60");
            Assert(!(bool)w1p["fpsLimit"] && w1p["fps"] is int && (int)w1p["fps"] == 144, "L-R02: window untouched at int 144");

            MateOptimizer.RestoreLatest(tmpMate, true);
            Assert(File.ReadAllBytes(Path.Combine(tmpMate, @"storage\settings.json")).SequenceEqual(origSettings), "exact byte+BOM restore");
            Assert(File.ReadAllBytes(Path.Combine(tmpMate, @"WBStore\sourceStore.json")).SequenceEqual(origSrc), "exact sourceStore restore");
            log.AppendLine("[OK] MateOptimizer M-R12, TOCTOU, L-R02 exact int & byte-exact restore OK: " + applyRes);

            // 5. VtsOptimizer: M-R13 (unknown *Settings array ignored), M-R14 (portrait 960x1080 webcam NEVER widened to 1280x720!)
            string tmpVts = Path.Combine(testRoot, "vts");
            Directory.CreateDirectory(Path.Combine(tmpVts, "Config"));
            Directory.CreateDirectory(Path.Combine(tmpVts, "Logs"));
            byte[] origVts = Encoding.UTF8.GetBytes("{\"UnknownPluginSettings\":[{\"Key\":\"Config_SetGPUPriority\",\"Value\":true}],\"BoolData\":[{\"Key\":\"Config_SetGPUPriority\",\"Value\":true},{\"Key\":\"Config_Spout_On\",\"Value\":true},{\"Key\":\"Config_UseMicrophone\",\"Value\":false},{\"Key\":\"Config_RecordMicrophone\",\"Value\":true}],\"StringData\":[{\"Key\":\"Config_Webcam_Resolution\",\"Value\":\"960 x 1080\"},{\"Key\":\"Config_Webcam_Tracking_Quality\",\"Value\":\"Level_6\"}],\"IntData\":[{\"Key\":\"Config_SetWindowResX\",\"Value\":800},{\"Key\":\"Config_SetWindowResY\",\"Value\":1000},{\"Key\":\"Config_Live2DMaskTextureResolution\",\"Value\":8192},{\"Key\":\"Config_Live2DMaskCount\",\"Value\":256}]}");
            File.WriteAllBytes(Path.Combine(tmpVts, @"Config\vts_config.json"), origVts);
            var vCfg = new AppConfig { DisableVtsGpuPriority = true, DownscaleVtsWebcam = true, LowerVtsTrackingQuality = false, TargetWebcamRes = "1280 x 720", LimitVtsWindow720p = true, CompressVtsMask64 = true, DisableUnusedVtsMicRecord = false, ManageVtsSpout = false };
            VtsOptimizer.Apply(vCfg, tmpVts, true);
            var va = VtsOptimizer.Inspect(tmpVts);
            Assert(va.SetGpuPriority == false, "M-R13: UnknownPluginSettings ignored so SavedSettings entry uniquely updated");
            Assert(va.WebcamRes == "960 x 1080", "M-R14: portrait 960x1080 webcam must NOT be widened to 1280x720");
            Assert(va.TrackingQuality == "Level_6", "M-R14: independent tracking quality switch respected");
            Assert(va.WindowResX == 576 && va.WindowResY == 720 && va.MaskCount == 256 && va.SpoutOn == true && va.RecordMicrophone == true, "VTS bounds & switches");
            VtsOptimizer.RestoreLatest(tmpVts, true);
            Assert(File.ReadAllBytes(Path.Combine(tmpVts, @"Config\vts_config.json")).SequenceEqual(origVts), "VTS byte-exact restore");
            log.AppendLine("[OK] VtsOptimizer M-R13 whitelist, M-R14 portrait webcam guard & byte-exact restore OK");

            // 6. 高-07: Strict GameModeBackup validation MUST reject empty {} and missing version/fields!
            bool emptyGmRejected = false;
            try { SystemTuner.ParseAndValidateGameModeBackup("{}"); }
            catch (InvalidDataException) { emptyGmRejected = true; }
            Assert(emptyGmRejected, "高-07: empty {} GameModeBackup must be rejected");
            bool badVerRejected = false;
            try { SystemTuner.ParseAndValidateGameModeBackup("{\"SchemaVersion\":99,\"AutoExisted\":true,\"AutoValue\":1,\"AutoKind\":4,\"AllowExisted\":true,\"AllowValue\":1,\"AllowKind\":4}"); }
            catch (InvalidDataException) { badVerRejected = true; }
            Assert(badVerRejected, "高-07: unknown SchemaVersion must be rejected");

            // H-R10: Streaming app switch & low presence suppress [改善] verdict
            var r1 = new BenchSummary { Id = "A", Mode = "直播链路 60 秒", Game = "无游戏", Live2DEnabled = true, StreamApp = "伴侣", StreamAppPresentRatio = 1.0, DurationSeconds = 60, CpuCoverage = 1, GpuCoverage = 1, StreamCpuTotal = 16, Stream3DTotal = 15 };
            var r2 = new BenchSummary { Id = "B", Mode = "直播链路 60 秒", Game = "无游戏", Live2DEnabled = true, StreamApp = "伴侣", HadStreamAppSwitch = true, StreamAppPresentRatio = 0.5, DurationSeconds = 60, CpuCoverage = 1, GpuCoverage = 1, StreamCpuTotal = 8, Stream3DTotal = 5 };
            string cmpSwitch = BenchStorage.CompareText(r1, r2);
            Assert(cmpSwitch.Contains("[仅观测]") && !cmpSwitch.Contains("[改善]"), "H-R10: mid-run stream app switch must suppress [改善] verdict");
            log.AppendLine("[OK] H-R10 StreamApp switch & presence parity guard OK");

            // 7. L-R01: Write screenshots & report strictly inside outputDir (never arbitrary CWD!)
            win.Navigate(0); win.SaveScreenshot(Path.Combine(outputDir, "page-home.png"));
            win.Navigate(1); win.SaveScreenshot(Path.Combine(outputDir, "page-tune.png"));
            win.Navigate(2); win.SaveScreenshot(Path.Combine(outputDir, "page-verify.png"));
            win.Navigate(0);
            log.AppendLine("[OK] UI 3 pages rendered cleanly into isolated outputDir");

            File.WriteAllText(Path.Combine(outputDir, "selftest-report.txt"), log.ToString(), new UTF8Encoding(false));
        }
    }
}
