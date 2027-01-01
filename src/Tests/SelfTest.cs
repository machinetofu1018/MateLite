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
            Assert(AppPaths.IsIsolatedRoot && !AppPaths.PathsOverlap(AppPaths.LocalRoot, AppPaths.ProductionLocalRoot),
                "H-R01: Test root must be strictly disjoint from production LocalRoot");
            Directory.CreateDirectory(outputDir);

            var log = new StringBuilder();
            log.AppendLine("=== MateLite 0.7.0 SelfTest (Unit + Local Non-Admin IPC + UI Render) ===");
            log.AppendLine("TestRoot: " + testRoot + " | OutDir: " + outputDir);

            // 1. CPU Topology, non-contiguous formatting & numeric version compare
            var topo = CpuTopology.Detect();
            Assert(topo.LogicalProcessors >= 2 && topo.CoreGroups.Count == topo.PhysicalCores, "topology core groups");
            Assert(CpuTopology.FormatCoreIdRanges(new[] { 4, 6, 7, 8, 12 }).Contains("4, 6–8, 12"), "non-contiguous core range label");
            Version v9, v10;
            Assert(AppPaths.TryParseNumericVersion("9.9.9", out v9) && AppPaths.TryParseNumericVersion("10.0.1", out v10) && v10 > v9, "numeric version");
            log.AppendLine("[OK] [Unit] Topology & numeric version compare OK");
            log.AppendLine("[OK] " + DefaultsTests.Run(testRoot));
            log.AppendLine("[OK] " + PipelineTests.Run(testRoot));
            log.AppendLine("[OK] " + CapturePlanTests.Run(testRoot));
            log.AppendLine("[OK] " + PreviewWindowTests.Run());
            TelemetryTests.Run();
            log.AppendLine("[OK] Process attribution, GPU engine accounting, RTSS coverage and report compatibility");

            // 2. CoreIsolator WAL (including 高-08 applying crash window) & 100x Named Job unit test
            string isoResult = CoreIsolator.RunSelfTest();
            log.AppendLine("[OK] [Unit/ChildProc] CoreIsolator: " + isoResult);

            // 3. Non-admin inverted pipe Worker IPC round-trip (explicitly non-elevated, waiting-game state)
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
                Assert(client.IsRunning && st != null && st.WaitingGame, "non-admin inverted pipe worker start & sync");
                bool stoppedClean = client.StopAsync().Result;
                Assert(stoppedClean && !client.IsRunning, "non-admin inverted pipe worker verified stop");
                log.AppendLine("[OK] [Non-Admin IPC] Inverted pipe Worker start/sync/stop OK");
            }

            // 4. MateOptimizer: non-string encoder reject, 59.94 guard, TOCTOU, strict int FPS==60 (低-03), byte+BOM restore
            string tmpMate = Path.Combine(testRoot, "mate");
            Directory.CreateDirectory(Path.Combine(tmpMate, "storage"));
            Directory.CreateDirectory(Path.Combine(tmpMate, "WBStore"));
            var cfgBase = new AppConfig { GameProcess = "r5apex_dx12", UseLive2D = true, OptimizeNvencPreset = true, DisableAiAndGifts = true, AlignCapture60 = true };
            List<string> notes;

            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"),
                Encoding.UTF8.GetBytes("{\"resolution\":[1920,1080],\"fps\":60,\"bitrate\":8000,\"encoderCore\":\"NVENC\",\"newVideoEnc\":12345,\"preset\":\"p6\",\"lookAhead\":true}"));
            Assert(MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes).Count == 0, "M-R12: non-string encoder field must reject NVENC edit");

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
            byte[] origSrc = Encoding.UTF8.GetBytes("{\"sourceStore\":{\"currentScene\":\"s1\",\"sceneSource\":{\"s1\":{\"data\":{\"g1\":{\"type\":\"game\",\"visible\":true,\"payload\":{\"exe\":\"r5apex_dx12.exe\",\"fps\":59.99999,\"fpsLimit\":true,\"nested\":{\"a\":1}}},\"g2\":{\"type\":\"game\",\"visible\":true,\"payload\":{\"exe\":\"VTube Studio.exe\",\"fps\":1e2,\"fpsLimit\":false}},\"w1\":{\"type\":\"window\",\"visible\":true,\"payload\":{\"exe\":\"r5apex_dx12.exe\",\"fps\":144,\"fpsLimit\":false}}}}}}}");

            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), origSettings);
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\live-atom-settings.json"), origAtom);
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\mateLabStore.json"), origLab);
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\messageStyleStore.json"), origMsg);
            File.WriteAllBytes(Path.Combine(tmpMate, @"WBStore\sourceStore.json"), origSrc);
            var mixed = MateOptimizer.Inspect(tmpMate);
            Assert(mixed.CaptureSummary.Contains("窗口") && mixed.DuplicateGameSources == 1,
                "Target selected as both window and game must be reported across material types");

            // TOCTOU test + 中-02 verify failed preparation leaves ZERO orphan tx directories!
            var toctouPlan = MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes);
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), origSettings.Concat(Encoding.UTF8.GetBytes(" ")).ToArray());
            bool toctouBlocked = false;
            try { BackupStore.CommitBatch(MateOptimizer.Scope, tmpMate, toctouPlan); }
            catch (Exception) { toctouBlocked = true; }
            Assert(toctouBlocked, "TOCTOU external edit must abort CommitBatch");
            Assert(!Directory.Exists(BackupStore.SnapshotsDir(MateOptimizer.Scope)) || Directory.GetDirectories(BackupStore.SnapshotsDir(MateOptimizer.Scope)).Length == 0,
                "中-02: Failed preparation must clean up empty tx directory");
            File.WriteAllBytes(Path.Combine(tmpMate, @"storage\settings.json"), origSettings);

            string applyRes = MateOptimizer.Apply(cfgBase, tmpMate, true);
            var js = new JavaScriptSerializer();
            var parsedSrc = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(tmpMate, @"WBStore\sourceStore.json"), Encoding.UTF8));
            var dataDict = (Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)parsedSrc["sourceStore"])["sceneSource"])["s1"])["data"];
            var g1p = (Dictionary<string, object>)((Dictionary<string, object>)dataDict["g1"])["payload"];
            var g2p = (Dictionary<string, object>)((Dictionary<string, object>)dataDict["g2"])["payload"];
            var w1p = (Dictionary<string, object>)((Dictionary<string, object>)dataDict["w1"])["payload"];
            Assert((bool)g1p["fpsLimit"] && g1p["fps"] is int && (int)g1p["fps"] == 60, "低-03: near-60 float 59.99999 must normalize to strict int 60");
            Assert((bool)g2p["fpsLimit"] && g2p["fps"] is int && (int)g2p["fps"] == 60, "L-R02: g2 fps strictly int 60");
            Assert(!(bool)w1p["fpsLimit"] && w1p["fps"] is int && (int)w1p["fps"] == 144, "L-R02: window untouched at int 144");

            MateOptimizer.RestoreLatest(tmpMate, true);
            Assert(File.ReadAllBytes(Path.Combine(tmpMate, @"storage\settings.json")).SequenceEqual(origSettings), "exact byte+BOM restore");
            Assert(File.ReadAllBytes(Path.Combine(tmpMate, @"WBStore\sourceStore.json")).SequenceEqual(origSrc), "exact sourceStore restore");
            log.AppendLine("[OK] [Unit] MateOptimizer TOCTOU cleanup, strict int FPS & byte-exact restore OK: " + applyRes);

            // 5. 高-02, 高-03, 高-09: txId traversal rejection, missing snapshot file detection, bidirectional GlobalSeq guard
            var badTxRes = BackupStore.RestoreByTxIdDetailed(MateOptimizer.Scope, tmpMate, @"..\evil", "");
            Assert(badTxRes.Status == TxRestoreStatus.CorruptedOrMissingSnapshot, "高-03: traversal txId must be rejected");
            var neverStarted = BackupStore.RestoreByTxIdDetailed(MateOptimizer.Scope, tmpMate, "000999-20261229-000000-000-abcdef", "");
            Assert(neverStarted.Status == TxRestoreStatus.NeverStarted, "高-02: non-existent txDir must return NeverStarted");

            string mateTx = BackupStore.CommitBatch(MateOptimizer.Scope, tmpMate, MateOptimizer.PlanWrites(cfgBase, tmpMate, out notes));
            // Simulate a newer unified batch covering "mate" -> standalone restore MUST be blocked by GlobalSeq guard (高-09)!
            var fakeUnified = new UnifiedBatchManifest { MateSourceRoot = tmpMate, MateTxId = "000888-20261229-000000-000-123456", MateStage = "committed", State = "committed" };
            string fakeUnifiedFile = BackupStore.CreatePreparingUnifiedBatch(fakeUnified);
            fakeUnified.State = "committed";
            BackupStore.UpdateUnifiedBatch(fakeUnifiedFile, fakeUnified);
            bool blockedByNewerBatch = false;
            try { BackupStore.RestoreLatestSnapshot(MateOptimizer.Scope, tmpMate); }
            catch (InvalidOperationException) { blockedByNewerBatch = true; }
            Assert(blockedByNewerBatch, "高-09: standalone restore must be blocked by newer active unified batch");
            File.Delete(fakeUnifiedFile);

            // Remove one snapshot file inside committed txDir -> MUST report CorruptedOrMissingSnapshot (NOT NeverStarted / Restored, 高-02)!
            string snapToDelete = Path.Combine(BackupStore.SnapshotsDir(MateOptimizer.Scope), mateTx, "settings.json");
            byte[] savedSnap = File.ReadAllBytes(snapToDelete);
            File.Delete(snapToDelete);
            var missingSnapRes = BackupStore.RestoreByTxIdDetailed(MateOptimizer.Scope, tmpMate, mateTx, "");
            Assert(missingSnapRes.Status == TxRestoreStatus.CorruptedOrMissingSnapshot, "高-02: missing snapshot file must return CorruptedOrMissingSnapshot");
            File.WriteAllBytes(snapToDelete, savedSnap);
            var restoredOk = BackupStore.RestoreByTxIdDetailed(MateOptimizer.Scope, tmpMate, mateTx, "");
            Assert(restoredOk.Status == TxRestoreStatus.Restored, "restored cleanly after restoring missing snapshot");
            log.AppendLine("[OK] [Unit] BackupStore 高-02 missing-snapshot, 高-03 txId guard & 高-09 GlobalSeq ordering OK");

            // 6. VtsOptimizer: 中-06 wrong section array rejection, portrait webcam guard & proportional window scaling
            string tmpVts = Path.Combine(testRoot, "vts");
            Directory.CreateDirectory(Path.Combine(tmpVts, "Config"));
            Directory.CreateDirectory(Path.Combine(tmpVts, "Logs"));
            // Config_SetGPUPriority placed in wrong array StringData -> MUST be ignored (中-06)!
            byte[] wrongArrVts = Encoding.UTF8.GetBytes("{\"StringData\":[{\"Key\":\"Config_SetGPUPriority\",\"Value\":true}]}");
            File.WriteAllBytes(Path.Combine(tmpVts, @"Config\vts_config.json"), wrongArrVts);
            Assert(VtsOptimizer.PlanWrites(new AppConfig { DisableVtsGpuPriority = true }, tmpVts, out notes).Count == 0,
                "中-06: Config_SetGPUPriority in wrong array StringData must be skipped");

            byte[] origVts = Encoding.UTF8.GetBytes("{\"UnknownPluginSettings\":[{\"Key\":\"Config_SetGPUPriority\",\"Value\":true}],\"BoolData\":[{\"Key\":\"Config_SetGPUPriority\",\"Value\":true},{\"Key\":\"Config_Spout_On\",\"Value\":true},{\"Key\":\"Config_UseMicrophone\",\"Value\":false},{\"Key\":\"Config_RecordMicrophone\",\"Value\":true}],\"StringData\":[{\"Key\":\"Config_Webcam_Resolution\",\"Value\":\"960 x 1080\"},{\"Key\":\"Config_Webcam_Tracking_Quality\",\"Value\":\"Level_6\"}],\"IntData\":[{\"Key\":\"Config_SetWindowResX\",\"Value\":800},{\"Key\":\"Config_SetWindowResY\",\"Value\":1000},{\"Key\":\"Config_Live2DMaskTextureResolution\",\"Value\":8192},{\"Key\":\"Config_Live2DMaskCount\",\"Value\":256}]}");
            File.WriteAllBytes(Path.Combine(tmpVts, @"Config\vts_config.json"), origVts);
            var vCfg = new AppConfig { DisableVtsGpuPriority = true, DownscaleVtsWebcam = true, TargetWebcamRes = "1280 x 720", LimitVtsWindow720p = true, CompressVtsMask64 = true, DisableUnusedVtsMicRecord = false, ManageVtsSpout = false };
            VtsOptimizer.Apply(vCfg, tmpVts, true);
            var va = VtsOptimizer.Inspect(tmpVts);
            Assert(va.SetGpuPriority == false && va.WebcamRes == "960 x 1080" && va.TrackingQuality == "Level_6" &&
                va.WindowResX == 576 && va.WindowResY == 720 && va.MaskCount == 256 && va.SpoutOn == true && va.RecordMicrophone == true,
                "VTS bounds, typed array whitelist, NVIDIA Level_6 preservation & switches");
            VtsOptimizer.RestoreLatest(tmpVts, true);
            Assert(File.ReadAllBytes(Path.Combine(tmpVts, @"Config\vts_config.json")).SequenceEqual(origVts), "VTS byte-exact restore");
            // A legacy CPU snapshot must not replace a user's subsequent NVIDIA Broadcast selection.
            string legacy = "{\"StringData\":[{\"Key\":\"Other\",\"Value\":\"Level_4\"},{\"Key\":\"Config_Webcam_Tracking_Quality\",\"Value\":\"Level_4\"}]," +
                "\"IntData\":[{\"Key\":\"Config_SetWindowResX\",\"Value\":2560},{\"Key\":\"Config_SetWindowResY\",\"Value\":1440}]}";
            string vtsFile = Path.Combine(tmpVts, @"Config\vts_config.json");
            File.WriteAllBytes(vtsFile, bom.Concat(Encoding.UTF8.GetBytes(legacy)).ToArray());
            VtsOptimizer.Apply(vCfg, tmpVts, true);
            File.WriteAllBytes(vtsFile, origVts);
            var safeRestore = VtsOptimizer.RestoreLatest(tmpVts, true);
            var expected = legacy.Replace("Tracking_Quality\",\"Value\":\"Level_4", "Tracking_Quality\",\"Value\":\"Level_6");
            Assert(safeRestore.Contains("NVIDIA Broadcast") && File.ReadAllBytes(vtsFile).SequenceEqual(bom.Concat(Encoding.UTF8.GetBytes(expected))),
                "legacy VTS restore leaves the RTX selection and preserves BOM and unrelated fields");
            log.AppendLine("[OK] [Unit] VtsOptimizer 中-06 typed-array whitelist, portrait guard & byte-exact restore OK");

            // 7. 高-05, 高-06, 低-04: Strict GameMode + VtsWindow registry backup validation & OBS fractional FPS
            bool emptyGmRejected = false;
            try { SystemTuner.ParseAndValidateGameModeBackup("{}"); } catch (InvalidDataException) { emptyGmRejected = true; }
            Assert(emptyGmRejected, "高-06: empty {} GameModeBackup must be rejected");
            bool emptyVtsWinRejected = false;
            try { SystemTuner.ParseAndValidateVtsWindowBackup("{\"SchemaVersion\":1,\"Entries\":[]}"); } catch (InvalidDataException) { emptyVtsWinRejected = true; }
            Assert(emptyVtsWinRejected, "高-05: empty VtsWindowBackup Entries must be rejected");
            bool rogueVtsKeyRejected = false;
            try { SystemTuner.ParseAndValidateVtsWindowBackup("{\"SchemaVersion\":1,\"Entries\":[{\"Name\":\"UserModelPath_h999\",\"Existed\":false,\"Value\":0,\"Kind\":4}]}"); }
            catch (InvalidDataException) { rogueVtsKeyRejected = true; }
            Assert(rogueVtsKeyRejected, "高-05: non-window Unity registry key must be rejected");
            string fracObs = SystemTuner.ParseObsFpsFromIni("[Video]\nFPSType=2\nFPSNum=60000\nFPSDen=1001\n");
            Assert(fracObs.Contains("59.94"), "低-04: OBS fractional FPSType=2 must parse 60000/1001");
            log.AppendLine("[OK] [Unit] Strict registry backup schemas (高-05/高-06) & OBS fractional FPS (低-04) OK");

            // 8. H-R10 synthetic comparison parity guard
            var r1 = new BenchSummary { Id = "A", Mode = "直播链路 60 秒", Game = "无游戏", Live2DEnabled = true, StreamApp = "伴侣", StreamAppPresentRatio = 1.0, DurationSeconds = 60, CpuCoverage = 1, GpuCoverage = 1, StreamCpuTotal = 16, Stream3DTotal = 15 };
            var r2 = new BenchSummary { Id = "B", Mode = "直播链路 60 秒", Game = "无游戏", Live2DEnabled = true, StreamApp = "伴侣", HadStreamAppSwitch = true, StreamAppPresentRatio = 0.5, DurationSeconds = 60, CpuCoverage = 1, GpuCoverage = 1, StreamCpuTotal = 8, Stream3DTotal = 5 };
            string cmpSwitch = BenchStorage.CompareText(r1, r2);
            Assert(cmpSwitch.Contains("[仅观测]") && !cmpSwitch.Contains("[改善]"), "H-R10: mid-run stream app switch must suppress [改善] verdict");
            log.AppendLine("[OK] [Synthetic] StreamApp switch & presence parity guard OK");

            // 9. Clean Mode (default) ZERO telemetry allocation + 01-04 tabbed TunePage + Debug Mode toggle screenshots!
            log.AppendLine("[OK] " + HotkeyTests.Run(win));
            Assert(!win.Config.DebugMode && !win.IsMonitoring && win.Pipeline == null && !win.HasIsolationTargets,
                "Clean Mode must start without telemetry, pipeline reader, sampling timer or isolation targets");
            win.Navigate(3);
            Assert(win.Home.Root.Visibility == System.Windows.Visibility.Visible, "clean mode blocks diagnostic navigation");
            win.Navigate(0); win.SaveScreenshot(Path.Combine(outputDir, "page-home-clean.png"));
            Assert(HasAction(win.Home.Root, "一键轻跑") && HasAction(win.Home.Root, "仅检查"),
                "Normal mode must offer one-click preview control and a read-only check");
            var demo = new PipelineSnapshot {
                HasLog = true, SessionPid = 42, LiveActive = true, LiveProtocol = "RTS",
                Game = new PipelineCapture { SourceKind = "game", Mode = "WGC", Size = "2560×1440",
                    TimeoutSeconds = 15, StreamHdCreated = true },
                Vts = new PipelineCapture { SourceKind = "game", Mode = "Game", Size = "360×480", SharedTexture = true },
                DisplayShown = false, DisplayAccepted = true, DisplayCleared = true
            };
            win.Home.Capture.Display(CapturePlan.Build(null, demo, "r5apex_dx12", true), "自检样例", "");
            win.SaveScreenshot(Path.Combine(outputDir, "page-home-capture.png"));
            Assert(!win.IsMonitoring && !win.HasBenchmarkHotkey && !win.IsIsolationRunning,
                "Showing the capture summary must not enable background work");
            win.Home.RefreshCleanOverview();
            win.NavigateToTuneTab(0); Assert(win.Tune.ActiveTab == 0, "tab 01 active"); win.SaveScreenshot(Path.Combine(outputDir, "page-tune-tab01.png"));
            win.NavigateToTuneTab(1); Assert(win.Tune.ActiveTab == 1, "tab 02 active"); win.SaveScreenshot(Path.Combine(outputDir, "page-tune-tab02.png"));
            win.NavigateToTuneTab(2); Assert(win.Tune.ActiveTab == 2, "tab 03 active"); win.SaveScreenshot(Path.Combine(outputDir, "page-tune-tab03.png"));
            win.NavigateToTuneTab(3); Assert(win.Tune.ActiveTab == 3, "tab 04 active"); win.SaveScreenshot(Path.Combine(outputDir, "page-tune-tab04.png"));

            // Switch ON Debug Mode -> verify TelemetryEngine allocated & all 3 pages render cleanly
            win.SetDebugMode(true, false);
            Assert(win.Config.DebugMode && win.IsTelemetryAllocated, "Debug Mode ON must allocate TelemetryEngine");
            win.Navigate(0); win.SaveScreenshot(Path.Combine(outputDir, "page-home-debug.png"));
            win.NavigateToTuneTab(3); win.SaveScreenshot(Path.Combine(outputDir, "page-tune-tab04-debug.png"));
            win.Navigate(2);
            log.AppendLine("[OK] " + BenchmarkCheckTests.Run(win));
            win.SaveScreenshot(Path.Combine(outputDir, "page-verify.png"));
            win.Navigate(3);
            Assert(win.Pipeline != null && win.IsMonitoring, "debug diagnostics enabled");
            win.Pipeline.Display(new PipelineSnapshot {
                HasLog = true, GameWarning = true, AudioWarning = true, Audio192To48 = true,
                LiveActive = true, LiveProtocol = "RTMP",
                StatusText = "界面自检样例 · 非实测数据",
                Camera = new CameraEvidence { FinalInput = "1920×1080 @ 30 FPS", Unmatched = "1280×720 @ 30 FPS MJPEG", IsCurrentSession = true },
                GameText = "游戏捕获超时 15 秒 · 仍为 WGC 2560×1440",
                VtsText = "游戏捕获 · 共享纹理 1280×720",
                Game = new PipelineCapture { TimeoutSeconds = 15 },
                PreviewText = "1803×1014 · 隐藏并清屏 · 过渡 1803×1014",
                ProfileTime = "21:20:21", DisplayAverage = 9, OutputAverage = 945,
                StreamText = "游戏 StreamHD · VTS StreamHD · 会话 BMF 已初始化",
                AudioText = "192 → 48 kHz 重采样 · 建议核对共享模式"
            }, "r5apex_dx12");
            win.SaveScreenshot(Path.Combine(outputDir, "page-pipeline.png"));

            // Switch OFF Debug Mode -> verify TelemetryEngine disposed!
            win.SetDebugMode(false, false);
            Assert(!win.Config.DebugMode && !win.IsMonitoring && win.Pipeline == null &&
                win.Home.Root.Visibility == System.Windows.Visibility.Visible, "disable diagnostics and dispose telemetry");
            win.Navigate(0);
            log.AppendLine("[OK] [UI] Clean Mode zero-telemetry default, 01-04 sub-tabs & Debug Mode toggle rendered cleanly");

            File.WriteAllText(Path.Combine(outputDir, "selftest-report.txt"), log.ToString(), new UTF8Encoding(false));
        }

        static bool HasAction(System.Windows.DependencyObject element, string name) {
            var button = element as System.Windows.Controls.Button;
            if (button != null && Equals(button.Content, name) && button.IsVisible) return true;
            foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(element)) {
                var item = child as System.Windows.DependencyObject;
                if (item != null && HasAction(item, name)) return true;
            }
            return false;
        }
    }
}
