using System;
using System.IO;
using MateLite.Core;

namespace MateLite.Tests {
    internal static class CapturePlanTests {
        static void Check(bool ok, string reason) {
            if (!ok) throw new Exception("Capture checklist: " + reason);
        }

        internal static string Run(string root) {
            string path = Path.Combine(root, "scene070");
            Directory.CreateDirectory(Path.Combine(path, "storage"));
            Directory.CreateDirectory(Path.Combine(path, "WBStore"));
            File.WriteAllText(Path.Combine(path, "storage", "settings.json"), "{}");
            string sources = Path.Combine(path, "WBStore", "sourceStore.json");
            const string scene = @"{""sourceStore"":{""currentScene"":""selected"",""sceneSource"":{
                ""other"":{""data"":{""old"":{""type"":""game"",""payload"":{""exe"":""r5apex_dx12.exe""}}}},
                ""selected"":{""data"":{""a"":{""type"":""window"",""payload"":{""exe"":""R5APEX_DX12.exe""}}},
                ""data2"":{""b"":{""type"":""window"",""payload"":{""exe"":""VTube Studio.exe""},""filter"":
                {""f"":{""type"":2,""payload"":{""color"":65280,""similarity"":400,""spill"":100,""smoothness"":80}}}}}}}}}";
            File.WriteAllText(sources, scene);
            var a = MateOptimizer.Inspect(path);
            const string game = "r5apex_dx12";
            var saved = CapturePlan.Build(a, null, game, true);
            Check(a.Materials.Count == 2 && a.GameSourceCount == 0 && a.DuplicateGameSources == 0 &&
                saved.Game.Detail.Contains("独立窗口") && saved.Vts.Detail.Contains("抠图") && !saved.Current,
                "window-only layout, selected scene and second canvas must be recognized as configuration");
            Check(File.ReadAllText(sources) == scene, "inspection must not rewrite the scene");

            var s = new PipelineSnapshot {
                HasLog = true, SessionPid = 123, DisplayShown = false, DisplayAccepted = true, DisplayCleared = true,
                LiveActive = true, LiveProtocol = "RTS",
                Game = new PipelineCapture { Executable = game + ".exe", SourceKind = "game", Mode = "WGC",
                    Size = "2560×1440", TimeoutSeconds = 15, StreamHdCreated = true },
                Vts = new PipelineCapture { SourceKind = "game", Mode = "Game", SharedTexture = true, Size = "360×480" }
            };
            var fallback = CapturePlan.Build(a, s, game, true);
            var oldReceipt = CapturePlan.Build(a, s, game, true);
            oldReceipt.VerifyNewDisplay(s, s, false, true);
            Check(!oldReceipt.Cleared && !oldReceipt.Preview.Confirmed, "old clear receipt cannot confirm a new request");
            var before = new PipelineSnapshot { SessionPid = 123, HasLog = true, DisplayEventLine = 10 };
            s.DisplayEventLine = 17;
            fallback.VerifyNewDisplay(before, s, false, true);
            before.IsCatchingUp = true;
            var backlog = CapturePlan.Build(null, s, game, true);
            backlog.VerifyNewDisplay(before, s, false, true);
            Check(!backlog.Cleared, "a delayed read may contain a previous hide request");
            Check(fallback.Game.Warn && fallback.Game.Detail.Contains("15") && fallback.Game.Detail.Contains("窗口") &&
                fallback.Game.Detail.Contains("WGC") && fallback.Vts.Tag.Contains("共享纹理") &&
                fallback.Filters.Detail.Contains("StreamHD") && fallback.Cleared && fallback.Output.Detail.Contains("推流"),
                "runtime overrides disk, including timeout, output and filters attributed to game");
            s.IsHistorical = true;
            var history = CapturePlan.Build(a, s, game, true);
            Check(!history.Current && !history.Cleared && !history.Game.Detail.Contains("15") &&
                !history.Filters.Detail.Contains("StreamHD"), "cannot reuse an ended session");
            var blank = CapturePlan.Build(null, new PipelineSnapshot { HasLog = true, SessionPid = 1 }, game, true);
            Check(blank.Filters.Tag.Contains("待核对"), "missing source is not evidence of a clean filter chain");
            s.IsHistorical = false;
            s.IsCatchingUp = true;
            Check(!CapturePlan.Build(a, s, game, true).Current, "incomplete log");
            s.IsCatchingUp = false;
            s.DisplayAccepted = false;
            s.Game.Closed = true;
            var closed = CapturePlan.Build(a, s, game, true);
            Check(!closed.Cleared && !closed.Game.Detail.Contains("15") && !closed.Filters.Detail.Contains("StreamHD"),
                "closed game and unaccepted display request");
            s.Game = new PipelineCapture { SourceKind = "window", Mode = "WGC", Size = "2560×1440" };
            s.Vts = new PipelineCapture { SourceKind = "window", Mode = "WGC", Size = "360×480",
                ChromaKeyCreated = true, BrightEqCreated = true };
            s.DisplayAccepted = true;
            s.DisplayCleared = false;
            var key = CapturePlan.Build(a, s, game, true);
            Check(!key.Game.Warn && key.Vts.Tag.Contains("抠图") && key.Filters.Detail.Contains("BrightEQ") && !key.Cleared,
                "keep window keying, hidden alone cannot confirm clear");
            var off = CapturePlan.Build(a, s, game, false);
            Check(off.Vts == null && !off.Filters.Detail.Contains("BrightEQ"), "Live2D off skips VTS advice");
            a.Materials.Add(new CaptureMaterial { Exe = game + ".exe", Kind = "game", Hidden = true });
            Check(CapturePlan.Build(a, s, game, true).Game.Warn, "duplicate game and window require manual review");
            s.Game = new PipelineCapture { SourceKind = "game", Mode = "Game", SharedTexture = true };
            Check(!CapturePlan.Build(null, s, "cs2", false).Game.Warn, "healthy game capture does not need switching");
            return "Capture plan: configured vs active, timeout, duplicates, filters, keying and clear receipt OK";
        }
    }
}
