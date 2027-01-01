using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using MateLite.Core;
using MateLite.UI;

namespace MateLite.Tests {
    // Deterministic samples only. No process enumeration, PDH, NVML, RTSS or production log reads.
    internal static class TelemetryTests {
        static void Check(bool condition, string reason) {
            if (!condition) throw new Exception("Telemetry self-test failed: " + reason);
        }

        static BenchSummary FullRun() {
            return new BenchSummary {
                Mode = "游戏前台 60 秒", Game = "r5apex_dx12", StreamApp = "伴侣", DurationSeconds = 60,
                CpuCoverage = 1, GpuCoverage = 1, NvmlGpuCoverage = 1, NvmlGpuActive = 80, FrameCount = 15000,
                FrameTimeSpanSeconds = 60, AvgFps = 250, Low1Fps = 130, P99FrameMs = 6, StreamCpuTotal = 8
            };
        }

        public static void Run() {
            Check(TelemetryEngine.ComponentKey("r5apex_dx12", 22, 3, 3, 1, "R5APEX_DX12", 22, false) == "game" &&
                TelemetryEngine.ComponentKey("r5apex_dx12", 23, 3, 3, 1, "r5apex_dx12", 22, false) == null,
                "foreground game PID");
            Check(TelemetryEngine.ComponentKey("dwm", 22, 2, 3, 1, "", 0, false) == null &&
                TelemetryEngine.ComponentKey("System", 4, 0, 3, 1, "", 0, false) == "system" &&
                TelemetryEngine.ComponentKey("audiodg", 5, 0, 3, 1, "", 0, false) == "audiodg" &&
                TelemetryEngine.ComponentKey("RTSS", 12, 3, 3, 1, "rtss", 0, false) == "rtss",
                "session and process precedence");
            Check(TelemetryEngine.CpuShare(64, 160) == 40 && TelemetryEngine.CpuShare(-1, 160) < 0 &&
                TelemetryEngine.CpuShare(0, 0) < 0, "whole-machine CPU denominator and reset");
            var game = new ComponentMetrics { Running = true, Key = "game", CpuPercent = 10 };
            var dwm = new ComponentMetrics { Running = true, Key = "dwm", CpuPercent = 2 };
            Check(TelemetryEngine.ResidualCpu(55, new[] { game, dwm }) == 43, "residual CPU");
            dwm.CpuSampleFailed = true;
            Check(TelemetryEngine.ResidualCpu(55, new[] { game, dwm }) < 0, "incomplete CPU must stay unknown");

            int pid; string luid, kind;
            Check(TelemetryEngine.ParseEngine("pid_77_luid_0x0_0x1_phys_0_eng_6_engtype_Compute_1", out pid, out luid, out kind)
                && pid == 77 && luid == "luid_0x0_0x1" && kind == "compute", "numbered compute engine");
            var counters = new[] {
                new TelemetryEngine.GpuCounter { Key = "game", Luid = "a", Kind = "3d", Load = 12 },
                new TelemetryEngine.GpuCounter { Key = "game", Luid = "b", Kind = "3d", Load = 25 },
                new TelemetryEngine.GpuCounter { Key = "game", Luid = "a", Kind = "copy", Load = 3 },
                new TelemetryEngine.GpuCounter { Key = "game", Luid = "a", Kind = "copy", Load = -1 },
                new TelemetryEngine.GpuCounter { Key = "game", Luid = "a", Kind = "videoencode", Load = 0 },
                new TelemetryEngine.GpuCounter { Key = "game", Luid = "a", Kind = "videodecode", Load = 5 }
            };
            TelemetryEngine.AggregateEngines(counters, "a", new Dictionary<string, ComponentMetrics> { { "game", game } });
            Check(game.HasValid3DReading && game.Gpu3DPercent == 12 && game.GpuCopyPercent < 0 &&
                game.GpuComputePercent < 0 && game.GpuEncodePercent == 0 && game.GpuDecodePercent == 5,
                "GPU adapter, reset isolation, zero vs missing");

            var s = FullRun();
            var slices = new List<VerifyPage.WeightedSample> {
                new VerifyPage.WeightedSample { WeightSec = 15, Snap = new TelemetrySnapshot { Components = { game, dwm } } },
                new VerifyPage.WeightedSample { WeightSec = 45, Snap = new TelemetrySnapshot {
                    Components = { new ComponentMetrics { Key = "game", Running = true, CpuPercent = 50, Gpu3DPercent = 4 } }
                } }
            };
            VerifyPage.PopulateAttribution(s, slices);
            slices[0].Snap.MediaServerPid = 1;
            slices[1].Snap.MediaServerPid = 2;
            Check(VerifyPage.StreamChanged(slices), "same-name MediaSDK process restart");
            Check(s.GameCpu == 40 && s.GameCpuCoverage == 1 && s.Game3D == 6 && s.DwmCpu < 0 &&
                s.EngineLoads["game"].Gpu3DPercent == 6 && s.EngineLoads["game"].GpuCopyPercent < 0, "weighted attribution");
            s.CpuLogicalProcessors = 16;
            Check(Math.Abs(BenchStorage.GameCpuPerFrame(s) - 25.6) < 1e-7, "cumulative CPU ms per game frame");
            s.GameCpuCoverage = 0.5;
            Check(BenchStorage.GameCpuPerFrame(s) < 0, "incomplete game CPU coverage");
            var serializer = new JavaScriptSerializer();
            var old = serializer.Deserialize<BenchSummary>("{\"StreamCpuTotal\":12.5}");
            Check(old.GameCpu < 0 && old.Dwm3D < 0 && old.EngineLoads.Count == 0 && old.StreamCpuTotal == 12.5,
                "pre-0.6.8 report defaults");
            Check(serializer.Deserialize<BenchSummary>(serializer.Serialize(s)).EngineLoads["game"].Gpu3DPercent == 6,
                "engine report round trip");
            Check(VerifyPage.LiveLog(new PipelineSnapshot { HasLog = true, IsHistorical = true }) == null &&
                VerifyPage.LiveLog(new PipelineSnapshot { HasLog = true, IsCatchingUp = true }) == null,
                "exclude old and incomplete logs");

            var a = FullRun();
            var b = FullRun();
            b.StreamCpuTotal = 2;
            string diff = BenchStorage.CompareText(a, b);
            Check(BenchStorage.CheckParityWarnings(a, b).Count == 0 &&
                diff.Contains("[仅观测]") && !diff.Contains("[改善]"), "single pair is observational");
            a.PipelineStart = a.PipelineEnd = new PipelineSnapshot { HasLog = true, LiveActive = true, LiveProtocol = "RTS" };
            b.PipelineStart = new PipelineSnapshot { HasLog = true, LiveActive = true, LiveProtocol = "RTMP" };
            b.PipelineEnd = new PipelineSnapshot { HasLog = true, LiveActive = false };
            var conditions = BenchStorage.CheckParityWarnings(a, b);
            Check(conditions.Any(x => x.Contains("推流协议")) && conditions.Any(x => x.Contains("起止")),
                "different live protocols and mid-test stream stop must be visible");
            b.GameRestarted = b.GpuAdapterChanged = true;
            Check(BenchStorage.CheckParityWarnings(a, b).Count >= 2, "changed game process and adapter");
            b.NvmlGpuActive = 42;
            b.FrameCount = 0;
            b.DurationSeconds = 45;
            var warnings = BenchStorage.CheckParityWarnings(a, b);
            Check(warnings.Any(x => x.Contains("RTSS")) && warnings.Any(x => x.Contains("75%")) &&
                warnings.Any(x => x.Contains("60 秒")), "load, duration and RTSS guards");
        }
    }
}
