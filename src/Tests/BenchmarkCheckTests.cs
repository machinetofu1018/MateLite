using System;
using System.IO;
using System.Linq;
using MateLite.Core;
using MateLite.UI;

namespace MateLite.Tests {
    internal static class BenchmarkCheckTests {
        static void Check(bool ok, string detail) {
            if (!ok) throw new Exception("Benchmark preflight: " + detail);
        }

        internal static string Run(MainWindow win) {
            Check(win.Verify.GameModeSelected && !win.HasBenchmarkHotkey, "default game and isolated hotkey");
            var log = new PipelineSnapshot {
                SessionPid = 123, HasLog = true, RecordingActive = true,
                DisplayShown = false, DisplayAccepted = true, DisplayCleared = true,
                Game = new PipelineCapture { SourceKind = "game", Mode = "WGC" },
                StatusText = "本次会话 · 测试记录"
            };
            var game = BenchmarkCheck.Describe("r5apex_dx12", true, true, log, true, true, true, false, false);
            Check(!game.Warning && game.Label == "APEX · 游戏进程 · 预览清屏" && game.Text.Contains("RTSS 已读帧"),
                "game source with WGC and clear");
            log.Game.SourceKind = "window";
            log.DisplayCleared = false;
            var window = BenchmarkCheck.Describe("r5apex_dx12", true, true, log, true, null, true, false, false);
            Check(!window.Warning && window.Label == "APEX · 独立窗口 · 预览隐藏", "window is distinct from a game source");
            win.Verify.ShowCheck(game);
            win.Verify.ShowCheck(window);
            Check(win.Verify.ManualLabel == "", "auto labels refresh");
            string reason;
            Check(VerifyPage.MatchLog(log, 987, out reason) == null && reason.Contains("不匹配"), "different server PID");
            Check(VerifyPage.MatchLog(log, 123, out reason) == log && reason == "", "verified snapshot retained");
            var summary = new BenchSummary { Id = "069-check", StreamApp = "伴侣", PipelineStart = log,
                PipelineEndIssue = "测试进程已退出", Preflight = window.Text };
            BenchStorage.Save(summary);
            var read = BenchStorage.LoadAll().First(s => s.Id == summary.Id);
            Check(read.PipelineStart.Game.SourceKind == "window" && read.PipelineStart.RecordingActive == true &&
                read.PipelineEnd == null && read.PipelineEndIssue == summary.PipelineEndIssue &&
                File.ReadAllText(Path.Combine(AppPaths.BenchmarkRoot, summary.Id, "报告.txt")).Contains(summary.PipelineEndIssue),
                "snapshot and rejection reason round trip");
            log.LiveActive = true;
            log.LiveProtocol = "RTS";
            log.Vts = new PipelineCapture { Mode = "Game", SharedTexture = true, SourceKind = "game" };
            var both = BenchmarkCheck.Describe("r5apex_dx12", true, true, log, true, true, true, false, false);
            Check(!both.Warning && both.Text.Contains("推流中 RTS") && both.Text.Contains("录制中")
                && both.Label.Contains("VTS 共享纹理"), "concurrent live and local recording with a VTS texture");
            log.RecordingActive = null;
            log.LiveProtocol = "RTMP";
            log.Vts = new PipelineCapture { Mode = "WGC", SourceKind = "window", Size = "360×480", ChromaKeyCreated = true };
            var stream = BenchmarkCheck.Describe("r5apex_dx12", true, true, log, true, true, true, false, false);
            Check(!stream.Warning && stream.Text.Contains("推流中 RTMP") && !stream.Text.Contains("录制待确认")
                && stream.Text.Contains("VTS 窗口抠图") && stream.Label.Contains("VTS 窗口抠图"), "live confirmed without local recording");
            var liveSummary = new BenchSummary { Id = "070-live", StreamApp = "伴侣", PipelineStart = log, Preflight = stream.Text };
            BenchStorage.Save(liveSummary);
            var saved = BenchStorage.LoadAll().First(x => x.Id == liveSummary.Id).PipelineStart;
            Check(saved.LiveActive == true && saved.LiveProtocol == "RTMP" && saved.Vts.ChromaKeyCreated
                && !File.ReadAllText(Path.Combine(AppPaths.BenchmarkRoot, liveSummary.Id, "报告.txt")).Contains("录制待确认"),
                "live status and keying survive the report round trip");
            log.IsCatchingUp = true;
            var partial = BenchmarkCheck.Describe("test", true, true, log, true, true, true, false, false);
            Check(partial.Warning && !partial.Text.Contains("推流中") && !partial.Label.Contains("抠图")
                && partial.Text.Contains("素材待确认"), "do not interpret partial logs as active");
            log.IsCatchingUp = false;
            log.LiveActive = false;
            log.RecordingActive = false;
            log.Camera = new CameraEvidence { IsCurrentSession = true, Unmatched = "1920×1080" };
            var bad = BenchmarkCheck.Describe("test", true, true, log, true, false, true, false, false);
            Check(bad.Warning && bad.Text.Contains("未读到游戏帧") && bad.Text.Contains("未录制") &&
                bad.Text.Contains("面捕输入异常"), "preflight missing RTSS frames, recording and camera");
            log.IsHistorical = true;
            var old = BenchmarkCheck.Describe("test", true, true, log, false, null, false, false, false);
            Check(old.Warning && old.Text.Contains("RTSS 未启动") && old.Text.Contains("录制待确认")
                && old.Label.Contains("素材待确认") && old.Label.Contains("预览待确认"), "never reuse stale session");
            window.Text = "界面自检样例   ·   " + window.Text;
            win.Verify.ShowCheck(window);
            return "Default game foreground, preflight, source labels and session-safe snapshot report OK";
        }
    }
}
