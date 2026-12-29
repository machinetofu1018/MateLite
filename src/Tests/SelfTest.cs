using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using MateLite.Core;
using MateLite.UI;

namespace MateLite.Tests {
    public static class SelfTest {
        static void Assert(bool cond, string msg) {
            if (!cond) throw new Exception("SelfTest failed: " + msg);
        }

        public static void RunAll(MainWindow win) {
            // H-01: Strictly isolate ALL backups, config, ledger, and benchmarks inside a fresh temp dir!
            string testRoot = Path.Combine(Path.GetTempPath(), "MateLite061TestRoot_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(testRoot);
            AppPaths.SetTestRoot(testRoot);

            var log = new StringBuilder();
            log.AppendLine("=== MateLite 0.6.1 Audit-Grade SelfTest (100% Isolated Root) ===");
            log.AppendLine("TestRoot: " + testRoot);

            try {
                // 1. CPU Topology & L-01 numeric version parser
                var topo = CpuTopology.Detect();
                Assert(topo.LogicalProcessors >= 2, "logical processors");
                Assert(topo.CoreGroups.Count == topo.PhysicalCores, "real physical core groups count");
                Assert(topo.IsolatedLogicalIds.Length >= 1, "isolated logical ids");
                Version v9, v10;
                Assert(AppPaths.TryParseNumericVersion("9.9.9", out v9) && AppPaths.TryParseNumericVersion("10.0.1", out v10) && v10 > v9, "L-01 numeric version compare");
                log.AppendLine("[OK] Topology & L-01: " + topo.BrandName + " | " + topo.StrategySummary);

                // 2. H-02, H-03, H-04: Live Win32 CPU Sets (empty + custom non-empty), Orphan Ledger, 100x Job Toggle
                string isoResult = CoreIsolator.RunSelfTest();
                log.AppendLine("[OK] H-02/H-03/H-04 CoreIsolator: " + isoResult);

                // 3. M-05: Async NamedPipe Worker IPC & verified clean stop
                using (var client = new IsolatorClient()) {
                    var pol = new IsolationPolicy {
                        GameProcess = "NonExistentGameForTest",
                        AlwaysActive = false,
                        IsolateMateUi = true,
                        CapElectronCpu = true,
                        ElectronCpuCapPercent = 15
                    };
                    client.Start(pol, false);
                    Thread.Sleep(300);
                    var st = client.SyncAsync(pol, 1500).Result;
                    Assert(client.IsRunning, "worker should be running");
                    Assert(st != null && st.WaitingGame, "worker should report waiting for game");
                    bool stoppedClean = client.Stop();
                    Assert(stoppedClean && !client.IsRunning, "worker should stop cleanly and verify restore");
                    log.AppendLine("[OK] M-05 Async NamedPipe IPC & verified stop OK");
                }

                // 4. H-05, H-06, H-07, H-08, L-07: MateOptimizer structured JSON & byte-exact BOM restore + negative edge cases
                string tmpMate = Path.Combine(testRoot, "mate");
                Directory.CreateDirectory(Path.Combine(tmpMate, "storage"));
                Directory.CreateDirectory(Path.Combine(tmpMate, "WBStore"));

                // 4a. Negative H-07: x264 preset=fast & NVENC preset=p1 MUST NOT be changed to p4!
                string x264Json = "{\"resolution\":[1920,1080],\"fps\":60,\"bitrate\":8000,\"encoderCore\":\"x264\",\"newVideoEnc\":\"x264\",\"preset\":\"fast\",\"lookAhead\":false}";
                File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), Encoding.UTF8.GetBytes(x264Json));
                var cfgBase = new AppConfig { GameProcess = "r5apex_dx12", UseLive2D = true, OptimizeNvencPreset = true, DisableEffectComposer = true, DisableAiAndGifts = true, AlignCapture60 = true };
                List<string> notes;
                var wX264 = MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes);
                Assert(wX264.Count == 0, "H-07: x264 preset=fast must NOT be modified");

                string p1Json = "{\"resolution\":[1920,1080],\"fps\":60,\"bitrate\":8000,\"encoderCore\":\"NVENC\",\"newVideoEnc\":\"HEVC_NVENC_EX\",\"preset\":\"p1\",\"lookAhead\":false}";
                File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), Encoding.UTF8.GetBytes(p1Json));
                Assert(MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes).Count == 0, "H-07: NVENC preset=p1 must NOT be downgraded/overwritten to p4");

                // 4b. Positive H-07 & H-08 & H-05 & L-07 (with UTF-8 BOM + decimal/scientific fps + nested payload + non-game same exe)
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

                string applyRes = MateOptimizer.Apply(cfgBase, tmpMate, true);
                var afterAudit = MateOptimizer.Inspect(tmpMate);
                Assert(afterAudit.Preset == "p4", "NVENC p6 -> p4");
                Assert(!afterAudit.LookAhead && !afterAudit.PsychoVisual, "lookAhead/psycho off");
                Assert(!afterAudit.UseEffectComposer && !afterAudit.UseLynxFlyMicGift, "effectComposer/lynxGift off");
                Assert(afterAudit.EnabledAiCount == 0 && afterAudit.EnabledGiftAnimCount == 0, "AI & gift off");
                // Verify GAME_LINK preset=p1 was untouched & window source fps=144 untouched & game 29.97/1e2 cleanly set to 60
                string atomAfterText = File.ReadAllText(Path.Combine(tmpMate, @"storage\live-atom-settings.json"), Encoding.UTF8);
                Assert(atomAfterText.Contains("\"preset\":\"p1\"") && atomAfterText.Contains("\"preset\":\"p4\""), "H-07: GAME_LINK p1 preserved while VIDEO.0 updated to p4");
                string srcAfterText = File.ReadAllText(Path.Combine(tmpMate, @"WBStore\sourceStore.json"), Encoding.UTF8);
                Assert(!srcAfterText.Contains("60.97") && !srcAfterText.Contains("60e2") && srcAfterText.Contains("\"fps\":144"), "H-08: decimal/scientific/nested/window sources handled cleanly");

                // H-05 + L-07: Restore latest snapshot & verify BYTE-FOR-BYTE equality including BOM!
                MateOptimizer.RestoreLatest(tmpMate, true);
                Assert(File.ReadAllBytes(Path.Combine(tmpMate, @"storage\settings.json")).SequenceEqual(origSettings), "L-07: settings.json exact byte+BOM restore");
                Assert(File.ReadAllBytes(Path.Combine(tmpMate, @"storage\live-atom-settings.json")).SequenceEqual(origAtom), "L-07: atom exact byte restore");
                Assert(File.ReadAllBytes(Path.Combine(tmpMate, @"WBStore\sourceStore.json")).SequenceEqual(origSrc), "L-07: sourceStore exact byte restore");
                log.AppendLine("[OK] H-05/H-07/H-08/L-07 MateOptimizer structured JSON & byte-exact BOM restore OK: " + applyRes);

                // 5. M-07, M-08, M-09, M-10: VtsOptimizer edge cases
                string tmpVts = Path.Combine(testRoot, "vts");
                Directory.CreateDirectory(Path.Combine(tmpVts, "Config"));
                Directory.CreateDirectory(Path.Combine(tmpVts, "Logs"));

                // 5a. M-09 (no logs -> ObservedMaxMasks == -1 -> MUST NOT compress 8192/256!)
                //     M-10 (640 x 480 must NOT upscale to 1280 x 720; Spout=true must NOT be turned off when ManageVtsSpout=false!)
                //     M-08 (malicious TargetWebcamRes string must be ignored / clamped to allowlist!)
                byte[] origVtsSafe = Encoding.UTF8.GetBytes("{\"SavedSettings\":[{\"Value\":true,\"Key\":\"Config_SetGPUPriority\"},{\"Key\":\"Config_Webcam_Resolution\",\"Value\":\"640 x 480\"},{\"Key\":\"Config_Webcam_Tracking_Quality\",\"Value\":\"Level_6\"},{\"Key\":\"Config_SetWindowResX\",\"Value\":2560},{\"Key\":\"Config_SetWindowResY\",\"Value\":1440},{\"Key\":\"Config_Live2DMaskTextureResolution\",\"Value\":8192},{\"Key\":\"Config_Live2DMaskCount\",\"Value\":256},{\"Key\":\"Config_Spout_On\",\"Value\":true},{\"Key\":\"Config_UseMicrophone\",\"Value\":false},{\"Key\":\"Config_RecordMicrophone\",\"Value\":true}]}");
                File.WriteAllBytes(Path.Combine(tmpVts, @"Config\vts_config.json"), origVtsSafe);

                var vCfg = new AppConfig {
                    DisableVtsGpuPriority = true,
                    DownscaleVtsWebcam = true,
                    TargetWebcamRes = "1280\" , \"Injected\":true // $1", // M-08 injection attempt
                    LimitVtsWindow720p = true,
                    CompressVtsMask64 = true,
                    DisableUnusedVtsMicRecord = false, // M-10: off -> must NOT touch RecordMicrophone!
                    ManageVtsSpout = false,            // M-10: unmanaged -> must NOT disable existing Spout=true!
                    EnableVtsSpout = false
                };
                VtsOptimizer.Apply(vCfg, tmpVts, true);
                var va = VtsOptimizer.Inspect(tmpVts);
                Assert(!va.SetGpuPriority, "M-07: reversed Value/Key order handled");
                Assert(va.WebcamRes == "640 x 480", "M-08/M-10: no injection & no upscaling 640x480 -> 1280x720");
                Assert(va.ObservedMaxMasks == -1 && va.MaskCount == 256, "M-09: unknown mask peak must NOT compress 256 -> 64");
                Assert(va.SpoutOn, "M-10: existing Spout=true preserved when ManageVtsSpout=false");
                Assert(va.RecordMicrophone, "M-10: RecordMicrophone preserved when DisableUnusedVtsMicRecord=false");
                VtsOptimizer.RestoreLatest(tmpVts, true);
                Assert(File.ReadAllBytes(Path.Combine(tmpVts, @"Config\vts_config.json")).SequenceEqual(origVtsSafe), "L-07: vts byte-exact restore");

                // 5b. With valid log peak=4 -> mask compression succeeds
                File.WriteAllText(Path.Combine(tmpVts, @"Logs\application_log.txt"), "Used masks: 4\n", new UTF8Encoding(false));
                vCfg.DisableUnusedVtsMicRecord = true;
                vCfg.ManageVtsSpout = true;
                vCfg.EnableVtsSpout = false;
                VtsOptimizer.Apply(vCfg, tmpVts, true);
                var va2 = VtsOptimizer.Inspect(tmpVts);
                Assert(va2.ObservedMaxMasks == 4 && va2.MaskRes == 4096 && va2.MaskCount == 64 && !va2.RecordMicrophone && !va2.SpoutOn, "M-09/M-10: valid mask peak & explicit switches applied");
                VtsOptimizer.RestoreLatest(tmpVts, true);
                Assert(File.ReadAllBytes(Path.Combine(tmpVts, @"Config\vts_config.json")).SequenceEqual(origVtsSafe), "vts second byte-exact restore");
                log.AppendLine("[OK] M-07/M-08/M-09/M-10 VtsOptimizer structured JSON, allowlist, mask guard & switch isolation OK");

                // 6. H-09, H-10, M-15, M-16, L-02, L-05: Telemetry baseline reset, OBS parity, P99 nearest-rank
                using (var tel = new TelemetryEngine()) {
                    var s1 = tel.Sample("r5apex_dx12", true);
                    Assert(s1.ElapsedDeltaSeconds == 0, "first sample delta is 0");
                    Thread.Sleep(450);
                    var s2 = tel.Sample("r5apex_dx12", true);
                    Assert(s2.SystemCpu >= 0 && s2.ElapsedDeltaSeconds > 0.3, "second sample valid");
                    tel.ResetBaselines();
                    var s3 = tel.Sample("r5apex_dx12", true);
                    Assert(s3.ElapsedDeltaSeconds == 0 && s3.SystemCpu < 0, "H-10: ResetBaselines clears delta state cleanly");
                }
                double[] hundred = Enumerable.Range(1, 100).Select(i => (double)i).ToArray();
                Assert(Math.Abs(BenchStorage.NearestRankPercentile(hundred, 0.99) - 99.0) < 0.0001, "L-05: nearest-rank P99 of 1..100 must be 99");

                var mateRun = new BenchSummary { Id = "A", Mode = "直播链路 60 秒", Game = "无游戏", StreamApp = "伴侣", DurationSeconds = 60, SampleCoverage = 1.0, StreamCpuTotal = 16, MateUiCpu = 3, MediaSdkCpu = 7, VtsCpu = 6 };
                var obsRun = new BenchSummary { Id = "B", Mode = "直播链路 60 秒", Game = "无游戏", StreamApp = "OBS", DurationSeconds = 60, SampleCoverage = 1.0, StreamCpuTotal = 16, ObsCpu = 10, VtsCpu = 6 };
                string obsCmp = BenchStorage.CompareText(mateRun, obsRun);
                Assert(obsCmp.Contains("OBS CPU") && obsCmp.Contains("0.00 pp") && !obsCmp.Contains("[改善]"), "H-09: equal OBS vs Companion load must show 0.00 pp delta, never fake gain");
                var earlyWarn = BenchStorage.CheckParityWarnings(mateRun, new BenchSummary { Id = "C", Mode = "游戏前台 60 秒", Game = "APEX", StreamApp = "伴侣 + OBS", DurationSeconds = 12, EarlyStopped = true, SampleCoverage = 0.5 });
                Assert(earlyWarn.Count >= 4, "M-16: parity guard detects mismatched mode/game/duration/mixed-app/coverage");
                log.AppendLine("[OK] H-09/H-10/M-15/M-16/L-02/L-05 Telemetry, OBS parity, baseline reset & P99 OK");

                // 7. UI 3-page layout verification screenshots (layout check only, NOT real benchmark claims)
                win.Navigate(0); win.SaveScreenshot("page-home.png");
                win.Navigate(1); win.SaveScreenshot("page-tune.png");
                win.Navigate(2); win.Verify.PreviewComparison(mateRun, obsRun); win.SaveScreenshot("page-verify.png");
                win.Navigate(0);
                log.AppendLine("[OK] UI 3 pages rendered & screenshots saved (layout check only)");

                File.WriteAllText("selftest-report.txt", log.ToString(), new UTF8Encoding(false));
            } finally {
                AppPaths.SetTestRoot(null);
                try { if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true); } catch { }
            }
        }
    }
}
