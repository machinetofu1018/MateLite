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

        public static void RunAll(MainWindow win, string testRoot) {
            // 高-01: Program.cs has ALREADY established isolated testRoot BEFORE MainWindow was constructed!
            Assert(AppPaths.IsIsolatedRoot && string.Equals(AppPaths.LocalRoot, testRoot, StringComparison.OrdinalIgnoreCase),
                "高-01: AppPaths must already be isolated before SelfTest starts");

            var log = new StringBuilder();
            log.AppendLine("=== MateLite 0.6.2 Audit-Grade SelfTest (Pre-Isolated Cross-Process Root) ===");
            log.AppendLine("TestRoot: " + testRoot);

            // 1. CPU Topology, non-contiguous formatting (低-04) & numeric version compare (L-01)
            var topo = CpuTopology.Detect();
            Assert(topo.LogicalProcessors >= 2 && topo.CoreGroups.Count == topo.PhysicalCores, "topology core groups");
            Assert(CpuTopology.FormatCoreIdRanges(new[] { 4, 6, 7, 8, 12 }).Contains("4, 6–8, 12"), "低-04: non-contiguous core range label");
            Version v9, v10;
            Assert(AppPaths.TryParseNumericVersion("9.9.9", out v9) && AppPaths.TryParseNumericVersion("10.0.1", out v10) && v10 > v9, "L-01 numeric version");
            log.AppendLine("[OK] Topology, non-contiguous label & numeric version OK");

            // 2. 高-02/03/04/06: Live CPU Sets (empty + custom non-empty), Corrupted Ledger Guard, WAL Orphan Recovery, 100x Named Job + Cross-Handle Disable
            string isoResult = CoreIsolator.RunSelfTest();
            log.AppendLine("[OK] CoreIsolator: " + isoResult);

            // 3. 高-01 & 中-04: Async Worker IPC inherits --root & stops cleanly with verified exit code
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
                Assert(client.IsRunning && st != null && st.WaitingGame, "async worker start & sync");
                bool stoppedClean = client.StopAsync().Result;
                Assert(stoppedClean && !client.IsRunning, "async worker clean verified stop");
                log.AppendLine("[OK] Async Worker IPC (--root inherited) & verified stop OK");
            }

            // 4. 中-08 (TOCTOU), 中-09 (conflicting encoder), 中-10 (fractional 29.97 output FPS), 低-06 (structured FPS==60 assert)
            string tmpMate = Path.Combine(testRoot, "mate");
            Directory.CreateDirectory(Path.Combine(tmpMate, "storage"));
            Directory.CreateDirectory(Path.Combine(tmpMate, "WBStore"));
            var cfgBase = new AppConfig { GameProcess = "r5apex_dx12", UseLive2D = true, OptimizeNvencPreset = true, DisableEffectComposer = true, DisableAiAndGifts = true, AlignCapture60 = true };
            List<string> notes;

            // 4a. Conflicting encoderCore vs newVideoEnc -> MUST NOT touch preset (中-09)
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"),
                Encoding.UTF8.GetBytes("{\"resolution\":[1920,1080],\"fps\":59.94,\"bitrate\":8000,\"encoderCore\":\"x264\",\"newVideoEnc\":\"HEVC_NVENC_EX\",\"preset\":\"p6\",\"lookAhead\":true}"));
            Assert(MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes).Count == 0, "中-09: conflicting encoder must not be modified");

            // 4b. Fractional 59.94 output FPS -> MUST NOT align capture to 60 (中-10)
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"),
                Encoding.UTF8.GetBytes("{\"resolution\":[1920,1080],\"fps\":59.94,\"bitrate\":8000,\"encoderCore\":\"NVENC\",\"newVideoEnc\":\"HEVC_NVENC_EX\",\"preset\":\"p4\",\"lookAhead\":false}"));
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\sourceStore.json"),
                Encoding.UTF8.GetBytes("{\"sourceStore\":{\"currentScene\":\"s1\",\"sceneSource\":{\"s1\":{\"data\":{\"g1\":{\"type\":\"game\",\"visible\":true,\"payload\":{\"exe\":\"r5apex_dx12.exe\",\"fps\":120,\"fpsLimit\":false}}}}}}}"));
            Assert(MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes).Count == 0, "中-10: fractional 59.94 fps must not trigger 60 alignment");

            // 4c. Positive full structured apply + TOCTOU rejection (中-08) + structured field assert (低-06) + byte-exact BOM restore
            byte[] bom = new byte[] { 0xEF, 0xBB, 0xBF };
            byte[] origSettings = bom.Concat(Encoding.UTF8.GetBytes("{\"resolution\":[1920,1080],\"fps\":60,\"bitrate\":8000,\"encoderCore\":\"NVENC\",\"newVideoEnc\":\"HEVC_NVENC_EX\",\"preset\":\"p6\",\"lookAhead\":true,\"psychoVisualTuning\":true,\"useEffectComposer\":true,\"useLynxFlyMicGift\":true}")).ToArray();
            byte[] origAtom = Encoding.UTF8.GetBytes("{\"VIDEO\":{\"0\":{\"videoCoderSetting\":{\"encoderCore\":\"NVENC\",\"preset\":\"p6\",\"lookAhead\":true,\"psychoVisualTuning\":false}}},\"GAME_LINK\":{\"1\":{\"videoCoderSetting\":{\"encoderCore\":\"\",\"preset\":\"p1\"}}}}");
            byte[] origLab = Encoding.UTF8.GetBytes("{\"mateLabStore\":{\"enableAISummary\":true,\"enableAiComment\":true,\"gameHighlightEnabled\":true,\"gameHighlightBacktrackingEnabled\":true,\"enableVoiceTrigger\":true}}");
            byte[] origMsg = Encoding.UTF8.GetBytes("{\"messageStyleStore\":{\"newMessageSetting\":{\"showGiftEffect\":true,\"showNormalGiftEffect\":true,\"showFlyMicGiftEffect\":true,\"showFaceGiftEffect\":true,\"showReservationLiveMessage\":true,\"showPopularityBonusPointsMessage\":true,\"showLuckyBagMessage\":true,\"showFansclubMessage\":true}}}");
            byte[] origSrc = Encoding.UTF8.GetBytes("{\"sourceStore\":{\"currentScene\":\"s1\",\"sceneSource\":{\"s1\":{\"data\":{\"g1\":{\"type\":\"game\",\"visible\":true,\"payload\":{\"exe\":\"r5apex_dx12.exe\",\"fps\":29.97,\"fpsLimit\":false,\"nested\":{\"a\":1}}},\"g2\":{\"type\":\"game\",\"visible\":true,\"payload\":{\"exe\":\"VTube Studio.exe\",\"fps\":1e2,\"fpsLimit\":false}},\"w1\":{\"type\":\"window\",\"visible\":true,\"payload\":{\"exe\":\"r5apex_dx12.exe\",\"fps\":144,\"fpsLimit\":false}}}}}}}");

            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), origSettings);
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\live-atom-settings.json"), origAtom);
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\mateLabStore.json"), origLab);
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\messageStyleStore.json"), origMsg);
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\sourceStore.json"), origSrc);

            // 中-08 TOCTOU test: plan -> externally modify settings.json -> CommitBatch MUST throw!
            var toctouPlan = MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes);
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), origSettings.Concat(Encoding.UTF8.GetBytes(" ")).ToArray());
            bool toctouBlocked = false;
            try { BackupStore.CommitBatch(MateOptimizer.Scope, tmpMate, toctouPlan); }
            catch (IOException) { toctouBlocked = true; }
            Assert(toctouBlocked, "中-08: TOCTOU external modification must abort CommitBatch");
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), origSettings);

            string applyRes = MateOptimizer.Apply(cfgBase, tmpMate, true);
            // 低-06: Structurally parse sourceStore.json and assert exact target fps==60 & fpsLimit==true while window stays 144!
            var js = new JavaScriptSerializer();
            var parsedSrc = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(tmpMate, @"WBStore\sourceStore.json"), Encoding.UTF8));
            var dataDict = (Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)parsedSrc["sourceStore"])["sceneSource"])["s1"])["data"];
            var g1p = (Dictionary<string, object>)((Dictionary<string, object>)dataDict["g1"])["payload"];
            var g2p = (Dictionary<string, object>)((Dictionary<string, object>)dataDict["g2"])["payload"];
            var w1p = (Dictionary<string, object>)((Dictionary<string, object>)dataDict["w1"])["payload"];
            Assert((bool)g1p["fpsLimit"] && Convert.ToInt32(g1p["fps"]) == 60, "低-06: g1 fps strictly 60");
            Assert((bool)g2p["fpsLimit"] && Convert.ToInt32(g2p["fps"]) == 60, "低-06: g2 fps strictly 60");
            Assert(!(bool)w1p["fpsLimit"] && Convert.ToInt32(w1p["fps"]) == 144, "低-06: window source untouched at 144");

            MateOptimizer.RestoreLatest(tmpMate, true);
            Assert(File.ReadAllBytes(Path.Combine(tmpMate, @"storage\settings.json")).SequenceEqual(origSettings), "exact byte+BOM restore");
            Assert(File.ReadAllBytes(Path.Combine(tmpMate, @"WBStore\sourceStore.json")).SequenceEqual(origSrc), "exact sourceStore restore");
            log.AppendLine("[OK] MateOptimizer TOCTOU, conflicting encoder, 59.94 guard, structured FPS==60 & byte-exact restore OK: " + applyRes);

            // 5. 中-11: Portrait VTS window aspect-ratio downscale (800x1000 -> 576x720, NEVER enlarging width!)
            int nw, nh;
            Assert(VtsOptimizer.ComputeDownscaledWindow(800, 1000, 1280, 720, out nw, out nh) && nw <= 800 && nh <= 720 && nw == 576 && nh == 720,
                "中-11: portrait window must scale proportionally to 576x720 without enlarging width");
            Assert(!VtsOptimizer.ComputeDownscaledWindow(960, 540, 1280, 720, out nw, out nh), "small window must not upscale");

            string tmpVts = Path.Combine(testRoot, "vts");
            Directory.CreateDirectory(Path.Combine(tmpVts, "Config"));
            Directory.CreateDirectory(Path.Combine(tmpVts, "Logs"));
            byte[] origVts = Encoding.UTF8.GetBytes("{\"SavedSettings\":[{\"Value\":true,\"Key\":\"Config_SetGPUPriority\"},{\"Key\":\"Config_Webcam_Resolution\",\"Value\":\"640 x 480\"},{\"Key\":\"Config_Webcam_Tracking_Quality\",\"Value\":\"Level_6\"},{\"Key\":\"Config_SetWindowResX\",\"Value\":800},{\"Key\":\"Config_SetWindowResY\",\"Value\":1000},{\"Key\":\"Config_Live2DMaskTextureResolution\",\"Value\":8192},{\"Key\":\"Config_Live2DMaskCount\",\"Value\":256},{\"Key\":\"Config_Spout_On\",\"Value\":true},{\"Key\":\"Config_UseMicrophone\",\"Value\":false},{\"Key\":\"Config_RecordMicrophone\",\"Value\":true}]}");
            File.WriteAllBytes(Path.Combine(tmpVts, @"Config\vts_config.json"), origVts);
            var vCfg = new AppConfig { DisableVtsGpuPriority = true, DownscaleVtsWebcam = true, TargetWebcamRes = "1280\" , \"Bad\":true", LimitVtsWindow720p = true, CompressVtsMask64 = true, DisableUnusedVtsMicRecord = false, ManageVtsSpout = false };
            VtsOptimizer.Apply(vCfg, tmpVts, true);
            var va = VtsOptimizer.Inspect(tmpVts);
            Assert(va.SetGpuPriority == false && va.WebcamRes == "640 x 480" && va.WindowResX == 576 && va.WindowResY == 720 && va.MaskCount == 256 && va.SpoutOn == true && va.RecordMicrophone == true,
                "VTS portrait downscale + allowlist + unknown mask guard + independent switches");
            VtsOptimizer.RestoreLatest(tmpVts, true);
            Assert(File.ReadAllBytes(Path.Combine(tmpVts, @"Config\vts_config.json")).SequenceEqual(origVts), "VTS byte-exact restore");
            log.AppendLine("[OK] VtsOptimizer aspect-ratio downscale, unknown mask guard & byte-exact restore OK");

            // 6. 高-10, 中-13, L-05: Telemetry baseline reset, GPU missing != 0, parity suppression & nearest-rank P99
            using (var tel = new TelemetryEngine()) {
                var s1 = tel.Sample("r5apex_dx12", true);
                Assert(s1.ElapsedDeltaSeconds == 0 && !s1.Pipeline3DComplete && s1.StreamPipelineGpu3D < 0, "高-10: first tick must not emit fake 0 3D");
                Thread.Sleep(450);
                var s2 = tel.Sample("r5apex_dx12", true);
                Assert(s2.SystemCpu >= 0 && s2.ElapsedDeltaSeconds > 0.3, "second sample valid");
                tel.ResetBaselines();
                var s3 = tel.Sample("r5apex_dx12", true);
                Assert(s3.ElapsedDeltaSeconds == 0 && s3.SystemCpu < 0, "baseline reset");
            }
            double[] hundred = Enumerable.Range(1, 100).Select(i => (double)i).ToArray();
            Assert(Math.Abs(BenchStorage.NearestRankPercentile(hundred, 0.99) - 99.0) < 0.0001, "L-05 nearest-rank P99");

            var runA = new BenchSummary { Id = "A", Mode = "直播链路 60 秒", Game = "无游戏", Live2DEnabled = true, StreamApp = "伴侣", DurationSeconds = 60, CpuCoverage = 1, GpuCoverage = 1, StreamCpuTotal = 16, Stream3DTotal = 15, MateUiCpu = 3, MediaSdkCpu = 7, VtsCpu = 6 };
            var runB = new BenchSummary { Id = "B", Mode = "直播链路 60 秒", Game = "无游戏", Live2DEnabled = true, StreamApp = "OBS", DurationSeconds = 60, CpuCoverage = 1, GpuCoverage = 1, StreamCpuTotal = 16, Stream3DTotal = 15, ObsCpu = 10, VtsCpu = 6 };
            string cmpEqual = BenchStorage.CompareText(runA, runB);
            Assert(cmpEqual.Contains("OBS CPU") && cmpEqual.Contains("0.00 pp") && !cmpEqual.Contains("[改善]"), "H-09 equal OBS vs Companion");

            var badRun = new BenchSummary { Id = "C", Mode = "直播链路 60 秒", Game = "无游戏", Live2DEnabled = true, StreamApp = "伴侣", HadMixedApps = true, DurationSeconds = 60, CpuCoverage = 0.5, GpuCoverage = 0.5, StreamCpuTotal = 5, Stream3DTotal = 2 };
            string cmpSuppressed = BenchStorage.CompareText(runA, badRun);
            Assert(cmpSuppressed.Contains("[仅观测]") && !cmpSuppressed.Contains("[改善]"), "中-13: parity warning must suppress [改善] verdict!");
            log.AppendLine("[OK] Telemetry, GPU-missing guard, OBS parity & verdict suppression OK");

            // 7. UI layout check only (zero synthetic performance claims, 低-06)
            win.Navigate(0); win.SaveScreenshot("page-home.png");
            win.Navigate(1); win.SaveScreenshot("page-tune.png");
            win.Navigate(2); win.SaveScreenshot("page-verify.png");
            win.Navigate(0);
            log.AppendLine("[OK] UI 3 pages rendered cleanly (layout verification only)");

            File.WriteAllText("selftest-report.txt", log.ToString(), new UTF8Encoding(false));
        }
    }
}
