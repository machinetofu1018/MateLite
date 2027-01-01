using System;
using System.Diagnostics;

namespace MateLite.Core {
    // One shot on entry and before sampling. No timer, counters, or persistent settings.
    internal sealed class BenchmarkCheck {
        internal string Text, Label;
        internal bool Warning;

        static bool Current(PipelineSnapshot log) {
            return log != null && log.HasLog && !log.IsHistorical && !log.IsCatchingUp;
        }

        internal static string Output(PipelineSnapshot log) {
            if (Current(log)) {
                if (log.LiveActive == true) {
                    string protocol = log.LiveProtocol == "RTS" || log.LiveProtocol == "RTMP" ? " " + log.LiveProtocol : "";
                    return "推流中" + protocol + (log.RecordingActive == true ? " · 录制中" : "");
                }
                if (log.RecordingActive == true) return "录制中";
                if (log.LiveActive == false) return log.RecordingActive == false ? "推流已停 · 未录制" : "推流已停 · 录制待确认";
                if (log.RecordingActive == false) return "未录制 · 推流待确认";
            }
            return "推流/录制待确认";
        }

        internal static string VtsMaterial(PipelineSnapshot log) {
            if (!Current(log) || log.Vts == null || log.Vts.Closed) return "";
            var vts = log.Vts;
            string path = vts.Mode == "Game" && vts.SharedTexture ? "共享纹理" :
                vts.Mode == "WGC" && !string.IsNullOrEmpty(vts.Size) ? (vts.SourceKind == "window" ? "窗口" : "WGC") : "";
            return path == "" ? "" : "VTS " + path + (vts.ChromaKeyCreated ? "抠图" : "");
        }

        internal static string Material(PipelineSnapshot log) {
            if (!Current(log) || log.Game == null || log.Game.Closed || log.Game.Mode == "Uncertain") return "素材待确认";
            return log.Game.SourceKind == "game" ? "游戏进程" :
                log.Game.SourceKind == "window" ? "独立窗口" : "素材待确认";
        }

        internal static string Preview(PipelineSnapshot log) {
            if (!Current(log) || log.DisplayAccepted != true || !log.DisplayShown.HasValue) return "预览待确认";
            if (log.DisplayShown.Value) return "预览显示";
            return log.DisplayCleared ? "预览清屏" : "预览隐藏";
        }

        static bool Running(string name, int session) {
            try {
                var list = Process.GetProcessesByName(name);
                try {
                    foreach (var process in list) {
                        try { if (process.SessionId == session) return true; }
                        catch (InvalidOperationException) { }
                        catch (System.ComponentModel.Win32Exception) { }
                    }
                } finally { foreach (var process in list) process.Dispose(); }
            } catch (System.ComponentModel.Win32Exception) { }
            return false;
        }

        internal static BenchmarkCheck Inspect(string game, bool foreground, bool live2d,
            PipelineSnapshot log, bool? gameFrames, bool obsOnly) {
            using (var self = Process.GetCurrentProcess()) {
                int session = self.SessionId;
                bool rtss = foreground && Running("RTSS", session);
                bool rtx = live2d && Running("ExpressionApp", session);
                bool cpu = live2d && !rtx && Running("facetracker", session);
                return Describe(game, foreground, live2d, log, rtss, gameFrames, rtx, cpu, obsOnly);
            }
        }

        internal static BenchmarkCheck Describe(string game, bool foreground, bool live2d,
            PipelineSnapshot log, bool rtss, bool? gameFrames, bool rtx, bool cpu, bool obsOnly) {
            bool outputActive = Current(log) && (log.LiveActive == true || log.RecordingActive == true);
            string source = Material(log);
            string vts = live2d ? VtsMaterial(log) : "";
            string materials = source + (vts == "" ? "" : " · " + vts);
            string frames = !foreground ? "RTSS 免检" : gameFrames == true ? "RTSS 已读帧" :
                !rtss ? "RTSS 未启动" : gameFrames == false ? "RTSS 未读到游戏帧" : "RTSS 已启动";
            CameraEvidence cam = log == null ? null : log.Camera;
            bool failed = cam != null && cam.IsCurrentSession &&
                (cam.Stopped || (cam.FinalInput == "" && cam.Unmatched != ""));
            string face = !live2d ? "面捕免检" : cpu ? "CPU 面捕进程" : failed ? "面捕输入异常" :
                !rtx ? "未见面捕进程" : "RTX 面捕进程";
            string target = !foreground ? "直播链路" : string.Equals(game, "r5apex_dx12", StringComparison.OrdinalIgnoreCase)
                ? "APEX" : string.IsNullOrWhiteSpace(game) ? "游戏前台" : game;
            return new BenchmarkCheck {
                Text = frames + "   ·   " + (obsOnly ? "OBS" : "伴侣" + Output(log) + "   ·   " + materials) + "   ·   " + face,
                Label = target + " · " + (obsOnly ? "OBS" : materials + " · " + Preview(log)),
                Warning = (foreground && !(gameFrames ?? rtss)) || (live2d && !cpu && (!rtx || failed))
                    || (!obsOnly && (!outputActive || source == "素材待确认"))
            };
        }
    }
}
