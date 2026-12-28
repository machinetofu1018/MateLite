using System;
using System.IO;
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
            var log = new StringBuilder();
            log.AppendLine("=== MateLite 0.6.0 Automated SelfTest ===");

            // 1. CPU Topology
            var topo = CpuTopology.Detect();
            Assert(topo.LogicalProcessors >= 2, "logical processors");
            Assert(topo.IsolatedLogicalIds.Length >= 1, "isolated logical ids");
            Assert(topo.IsolatedAffinityMask != 0, "isolated affinity mask");
            log.AppendLine("[OK] Topology: " + topo.BrandName + " | " + topo.StrategySummary + " | " + topo.IsolatedRangeLabel);

            // 2. CoreIsolator live Win32 CPU Sets + Job HardCap + Restore
            string isoResult = CoreIsolator.RunSelfTest();
            log.AppendLine("[OK] CoreIsolator: " + isoResult);

            // 3. Worker Named Pipe IPC handshake & clean exit
            using (var client = new IsolatorClient()) {
                var pol = new IsolationPolicy {
                    GameProcess = "NonExistentGameForTest",
                    AlwaysActive = false,
                    IsolateMateUi = true,
                    CapElectronCpu = true,
                    ElectronCpuCapPercent = 15
                };
                client.Start(pol, false);
                Thread.Sleep(350);
                var st = client.Sync(pol);
                Assert(client.IsRunning, "worker should be running");
                Assert(st != null && st.WaitingGame, "worker should report waiting for game");
                bool stoppedClean = client.Stop();
                Assert(stoppedClean && !client.IsRunning, "worker should stop cleanly");
                log.AppendLine("[OK] IsolatorClient NamedPipe IPC & clean stop OK");
            }

            // 4. MateOptimizer isolated temp-dir Apply + Byte-exact Restore
            string tmpMate = Path.Combine(Path.GetTempPath(), "MateLite2TestMate_" + Guid.NewGuid().ToString("N"));
            try {
                Directory.CreateDirectory(Path.Combine(tmpMate, "storage"));
                Directory.CreateDirectory(Path.Combine(tmpMate, "WBStore"));
                string origSettings = "{\"resolution\":[1920,1080],\"fps\":60,\"bitrate\":8000,\"newVideoEnc\":\"HEVC_NVENC_EX\",\"preset\":\"p6\",\"lookAhead\":true,\"psychoVisualTuning\":true,\"useEffectComposer\":true,\"useLynxFlyMicGift\":true}";
                string origAtom = "{\"VIDEO\":{\"0\":{\"videoCoderSetting\":{\"preset\":\"p6\",\"lookAhead\":true,\"psychoVisualTuning\":false}}}}";
                string origLab = "{\"mateLabStore\":{\"enableAISummary\":true,\"enableAiComment\":true,\"gameHighlightEnabled\":true,\"gameHighlightBacktrackingEnabled\":true,\"enableVoiceTrigger\":true}}";
                string origMsg = "{\"messageStyleStore\":{\"newMessageSetting\":{\"showGiftEffect\":true,\"showNormalGiftEffect\":true,\"showFlyMicGiftEffect\":true,\"showFaceGiftEffect\":true,\"showReservationLiveMessage\":true,\"showPopularityBonusPointsMessage\":true,\"showLuckyBagMessage\":true,\"showFansclubMessage\":true}}}";
                string origSrc = "{\"sourceStore\":{\"currentScene\":\"s1\",\"sceneSource\":{\"s1\":{\"data\":{\"a\":{\"type\":\"game\",\"visible\":true,\"payload\":{\"exe\":\"r5apex_dx12.exe\",\"fps\":120,\"fpsLimit\":false}}}}}}}";

                File.WriteAllText(Path.Combine(tmpMate, @"storage\settings.json"), origSettings, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(tmpMate, @"storage\live-atom-settings.json"), origAtom, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(tmpMate, @"WBStore\mateLabStore.json"), origLab, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(tmpMate, @"WBStore\messageStyleStore.json"), origMsg, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(tmpMate, @"WBStore\sourceStore.json"), origSrc, new UTF8Encoding(false));

                // Save original backup scope dir cleanly by using a fresh AppConfig
                var cfg = new AppConfig {
                    GameProcess = "r5apex_dx12",
                    UseLive2D = true,
                    OptimizeNvencPreset = true,
                    DisableEffectComposer = true,
                    DisableAiAndGifts = true,
                    AlignCapture60 = true
                };

                // Ensure test does not overwrite real user backups!
                string realBackup = Path.Combine(AppPaths.BackupRoot, "mate");
                bool hadRealBackup = Directory.Exists(realBackup);
                string savedReal = realBackup + "_sav_" + Guid.NewGuid().ToString("N");
                if (hadRealBackup) Directory.Move(realBackup, savedReal);
                try {
                    string applyRes = MateOptimizer.Apply(cfg, tmpMate, true);
                    var afterAudit = MateOptimizer.Inspect(tmpMate);
                    Assert(afterAudit.Preset == "p4", "preset should become p4");
                    Assert(!afterAudit.LookAhead && !afterAudit.PsychoVisual, "lookAhead/psycho should be off");
                    Assert(!afterAudit.UseEffectComposer && !afterAudit.UseLynxFlyMicGift, "effectComposer/lynxGift should be off");
                    Assert(afterAudit.EnabledAiCount == 0 && afterAudit.EnabledGiftAnimCount == 0, "AI & gift anims should be 0");
                    Assert(afterAudit.CaptureSummary.Contains("60fps"), "capture should align 60fps");

                    MateOptimizer.RestoreAll(tmpMate, true);
                    Assert(File.ReadAllText(Path.Combine(tmpMate, @"storage\settings.json")) == origSettings, "settings byte restore");
                    Assert(File.ReadAllText(Path.Combine(tmpMate, @"WBStore\sourceStore.json")) == origSrc, "sourceStore byte restore");
                    log.AppendLine("[OK] MateOptimizer Apply + Restore: " + applyRes);
                } finally {
                    if (Directory.Exists(realBackup)) Directory.Delete(realBackup, true);
                    if (hadRealBackup) Directory.Move(savedReal, realBackup);
                }
            } finally {
                if (Directory.Exists(tmpMate)) Directory.Delete(tmpMate, true);
            }

            // 5. VtsOptimizer isolated temp-dir Apply + Byte-exact Restore
            string tmpVts = Path.Combine(Path.GetTempPath(), "MateLite2TestVts_" + Guid.NewGuid().ToString("N"));
            try {
                Directory.CreateDirectory(Path.Combine(tmpVts, "Config"));
                Directory.CreateDirectory(Path.Combine(tmpVts, "Logs"));
                string origVts = "{\"SavedSettings\":[{\"Key\":\"Config_SetGPUPriority\",\"Value\":true},{\"Key\":\"Config_Webcam_Resolution\",\"Value\":\"1920 x 1080\"},{\"Key\":\"Config_Webcam_Tracking_Quality\",\"Value\":\"Level_6\"},{\"Key\":\"Config_SetWindowResX\",\"Value\":2560},{\"Key\":\"Config_SetWindowResY\",\"Value\":1440},{\"Key\":\"Config_Live2DMaskTextureResolution\",\"Value\":8192},{\"Key\":\"Config_Live2DMaskCount\",\"Value\":256},{\"Key\":\"Config_Spout_On\",\"Value\":false},{\"Key\":\"Config_UseMicrophone\",\"Value\":false},{\"Key\":\"Config_RecordMicrophone\",\"Value\":true}]}";
                File.WriteAllText(Path.Combine(tmpVts, @"Config\vts_config.json"), origVts, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(tmpVts, @"Logs\application_log.txt"), "Used masks: 4\n", new UTF8Encoding(false));

                string realVtsBackup = Path.Combine(AppPaths.BackupRoot, "vts");
                bool hadRealVts = Directory.Exists(realVtsBackup);
                string savedVts = realVtsBackup + "_sav_" + Guid.NewGuid().ToString("N");
                if (hadRealVts) Directory.Move(realVtsBackup, savedVts);
                try {
                    var cfg = new AppConfig {
                        DisableVtsGpuPriority = true,
                        DownscaleVtsWebcam = true,
                        TargetWebcamRes = "1280 x 720",
                        LimitVtsWindow720p = true,
                        CompressVtsMask64 = true,
                        EnableVtsSpout = true
                    };
                    string vRes = VtsOptimizer.Apply(cfg, tmpVts, true);
                    var va = VtsOptimizer.Inspect(tmpVts);
                    Assert(!va.SetGpuPriority, "SetGPUPriority off");
                    Assert(va.WebcamRes == "1280 x 720" && va.TrackingQuality == "Level_4", "webcam downscale");
                    Assert(va.WindowResX == 1280 && va.WindowResY == 720, "window 720p");
                    Assert(va.MaskRes == 4096 && va.MaskCount == 64, "mask 4k/64");
                    Assert(va.SpoutOn, "spout on");
                    Assert(!va.RecordMicrophone, "record mic off");

                    VtsOptimizer.RestoreAll(tmpVts, true);
                    Assert(File.ReadAllText(Path.Combine(tmpVts, @"Config\vts_config.json")) == origVts, "vts byte restore");
                    log.AppendLine("[OK] VtsOptimizer Apply + Restore: " + vRes);
                } finally {
                    if (Directory.Exists(realVtsBackup)) Directory.Delete(realVtsBackup, true);
                    if (hadRealVts) Directory.Move(savedVts, realVtsBackup);
                }
            } finally {
                if (Directory.Exists(tmpVts)) Directory.Delete(tmpVts, true);
            }

            // 6. Telemetry + Bench diff check
            using (var tel = new TelemetryEngine()) {
                tel.Sample("r5apex_dx12", true);
                Thread.Sleep(500);
                var s2 = tel.Sample("r5apex_dx12", true);
                Assert(s2.SystemCpu >= 0, "system cpu reading");
                log.AppendLine(string.Format("[OK] Telemetry: SysCPU={0:F1}% GPU={1} Enc={2}",
                    s2.SystemCpu, BenchStorage.Fmt(s2.TotalGpu3D, "%"), BenchStorage.Fmt(s2.TotalGpuEncode, "%")));
            }
            var diff = BenchStorage.CompareText(
                new BenchSummary { Id = "A", StreamCpuTotal = 16.5, Stream3DTotal = 15.5, MediaSdk3D = 7.8, AvgFps = 220, Low1Fps = 105 },
                new BenchSummary { Id = "B", StreamCpuTotal = 9.2, Stream3DTotal = 7.4, MediaSdk3D = 3.2, AvgFps = 235, Low1Fps = 142 });
            Assert(diff.Contains("[改善]"), "diff verdict");
            log.AppendLine("[OK] BenchStorage comparison OK");

            // 7. UI 3-page navigation + visual screenshots (feed sample telemetry & demo chart for visual audit)
            var demoA = new BenchSummary { Id = "优化前", Label = "原设置", StreamCpuTotal = 16.6, Stream3DTotal = 15.5, MediaSdk3D = 7.8, MateUiCpu = 3.0, VtsCpu = 6.5, FaceCpu = 4.3, Vts3D = 2.2, Face3D = 5.5, SystemCpu = 66.4, TotalGpu3D = 78.8, AvgFps = 218.4, Low1Fps = 105.9 };
            var demoB = new BenchSummary { Id = "优化后", Label = "0.6 全链路", StreamCpuTotal = 10.2, Stream3DTotal = 8.4, MediaSdk3D = 3.9, MateUiCpu = 1.9, VtsCpu = 3.8, FaceCpu = 2.4, Vts3D = 1.4, Face3D = 2.8, SystemCpu = 58.1, TotalGpu3D = 71.2, AvgFps = 232.6, Low1Fps = 138.4 };
            win.Navigate(0);
            for (int k = 0; k < 14; k++) {
                win.Home.UpdateTelemetry(new TelemetrySnapshot {
                    SystemCpu = 52 + (k % 5) * 2.3, TotalGpu3D = 68 + (k % 4) * 3.1, TotalGpuEncode = 4.0,
                    UsedVramMB = 6420, FreeRamMB = 19456, ToolCpu = 0.04,
                    StreamPipelineCpu = 14.8 - k * 0.25 + (k % 3) * 0.6,
                    StreamPipelineGpu3D = 13.5 - k * 0.2 + (k % 4) * 0.5,
                    Components = new System.Collections.Generic.List<ComponentMetrics> {
                        new ComponentMetrics { Key = "mate_ui", Name = "伴侣界面 (Electron)", Running = true, ProcessCount = 11, CpuPercent = 2.8, Gpu3DPercent = 0.2, GpuEncodePercent = 0, MemoryMB = 2180 },
                        new ComponentMetrics { Key = "media_sdk", Name = "采集合成 (MediaSDK)", Running = true, ProcessCount = 1, CpuPercent = 2.6, Gpu3DPercent = 7.4, GpuEncodePercent = 7.8, MemoryMB = 392 },
                        new ComponentMetrics { Key = "vts", Name = "Live2D (VTube Studio)", Running = true, ProcessCount = 1, CpuPercent = 6.3, Gpu3DPercent = 2.2, GpuEncodePercent = 0, MemoryMB = 640 },
                        new ComponentMetrics { Key = "face", Name = "NVIDIA 面捕", Running = true, ProcessCount = 1, CpuPercent = 4.2, Gpu3DPercent = 5.4, GpuEncodePercent = 0, MemoryMB = 310 }
                    }
                });
            }
            win.SaveScreenshot("page-home.png");
            win.Navigate(1); win.SaveScreenshot("page-tune.png");
            win.Navigate(2); win.Verify.PreviewComparison(demoA, demoB); win.SaveScreenshot("page-verify.png");
            win.Navigate(0);
            log.AppendLine("[OK] UI 3 pages rendered & screenshots saved (page-home.png, page-tune.png, page-verify.png)");

            File.WriteAllText("selftest-report.txt", log.ToString(), Encoding.UTF8);
        }
    }
}
