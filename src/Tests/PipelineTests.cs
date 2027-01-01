using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using MateLite.Core;

namespace MateLite.Tests {
    public static class PipelineTests {
        const string GameId = "00000000-0000-0000-0000-000000000001";
        const string VtsId = "00000000-0000-0000-0000-000000000002";
        const string Header = "[111:22:2026-12-29/21:20:06.569:INFO] ";
        static readonly Encoding Utf8 = new UTF8Encoding(false);

        static void Check(bool test, string message) {
            if (!test) throw new Exception("Pipeline diagnostics: " + message);
        }

        static string Window(string exe, string id, int pid, string dimensions) {
            return Header + "[MSWindowCaptureWGC] CreateSession(begin...): exe[" + exe + "], class[test], pid[" + pid + "]\n"
                + Header + "[WindowVisual][CAPTURE_WINDOW_WGC_" + id + "][OnWindowEvent]eventRes = 0, eventState = 3,"
                + "eventError = 0x00000000, windowExe = " + exe + ", windowClass = test\n"
                + Header + "[MSWindowCaptureWGC][001] TryCaptureFrame: CreateTexture2D [" + dimensions + "], format:[87]\n";
        }

        static void CheckLiveOutputs(Action<string> append, Func<PipelineSnapshot> poll) {
            const string begin = "[MsApi] StartStream[0] type: STREAM_";
            const string end = "[MsApi] StopStream[0], type: STREAM_";
            const string success = ", view: 0, ret:(0x0)\n";
            append(Header + "init mediasdk log reporter beg\n"
                + Header + "[IPC][msapi.StartStream.Request] callid:[test]\n"
                + Header + begin + "LIVE_RTS, view: 0, ret:(0x100)\n"
                + Header + begin + "LIVE_RTMP, view: 1, ret:(0x0)\n"
                + Header + "settings: " + begin + "LIVE_RTMP" + success
                + Header + begin + "YUV" + success + Header + end + "LIVE_RTS" + success);
            var unknown = poll();
            Check(!unknown.LiveActive.HasValue && unknown.LiveProtocol == "" && !unknown.RecordingActive.HasValue,
                "requests, unsuccessful or unpaired events, secondary views and YUV are not output confirmation");
            append(Header + begin + "LIVE_RTS" + success + Header + begin + "YUV" + success
                + Header + end + "YUV" + success + Header + end + "LIVE_RTMP" + success
                + Header + end.Replace("[0]", "[1]") + "LIVE_RTS" + success
                + Header + end + "LIVE_RTS, view: 0, ret:(0x1)\n");
            var rts = poll();
            Check(rts.LiveActive == true && rts.LiveProtocol == "RTS" && !rts.RecordingActive.HasValue,
                "only a successful stop of this stream can end it");
            append(Header + begin + "RECORD_FFMPEG" + success);
            var both = poll();
            Check(both.LiveActive == true && both.RecordingActive == true, "live and local outputs are independent");
            append(Header + end + "LIVE_RTS" + success);
            var recording = poll();
            Check(recording.LiveActive == false && recording.LiveProtocol == "" && recording.RecordingActive == true,
                "stopping live does not stop recording");
            append(Header + begin + "LIVE_RTMP" + success + Header + end + "RECORD_FFMPEG" + success
                + Header + end + "LIVE_RTS" + success);
            var rtmp = poll();
            Check(rtmp.LiveActive == true && rtmp.LiveProtocol == "RTMP" && rtmp.RecordingActive == false
                && rts.LiveProtocol == "RTS", "switch protocol and reject stale stops");
        }

        static void CheckFilters(Action<string> append, Func<PipelineSnapshot> poll) {
            const string key = "[VideoFilter] ChromaKey filter create success, visual id:";
            const string vts = "[MSVisualFilter][000002085A642860] ";
            const string game = "[MSVisualFilter][000002085A5F57F0] ";
            append(Header + "[IPC][window.Create.Request] callid:[2]\n"
                + Header + "[MSVisual][" + VtsId + "] construct\n"
                + Header + "[WindowVisual] Create: Window[123] Class[UnityWndClass] EXE[VTube Studio.exe]\n"
                + Window("VTube Studio.exe", VtsId, 123, "360 480")
                + Window("r5apex_dx12.exe", GameId, 456, "2560 1440")
                + Header + "ChromaKeyFilter   VideoFilterPlugin.dll   Filter\n"
                + Header + "[IPC][chromakey.Create.Request] callid:[3]\n");
            Check(!poll().Vts.ChromaKeyCreated, "plugin enumeration and IPC requests are not keying evidence");
            append(Header + game + "construct\n" + Header + key + GameId + ", filter_idtest\n"
                + Header + vts + "construct\n" + Header + key + VtsId + ", filter_idtest2\n"
                + Header.Replace(":22:", ":23:") + game + "destruct\n");
            var keyed = poll();
            Check(keyed.Vts.ChromaKeyCreated && !keyed.Game.ChromaKeyCreated && keyed.VtsText.Contains("色键抠图")
                && keyed.StreamText.Contains("VTS ChromaKey") && BenchmarkCheck.VtsMaterial(keyed) == "VTS 窗口抠图",
                "temporary game key removed, VTS key retained by object identity");
            append(Header + game + "construct\n" + Header + "[VideoFilter] streamHD filter create success, visual id:" + GameId + "\n"
                + Header + "[MSVisualFilter][AAA] construct\n"
                + Header + "[VideoFilter] BrightEQ filter create success, visual id:" + VtsId + "\n");
            var enhanced = poll();
            Check(enhanced.Game.StreamHdCreated && !enhanced.Vts.StreamHdCreated && enhanced.Vts.BrightEqCreated
                && enhanced.Vts.ChromaKeyCreated, "different filters on both sources");
            append(Header + game + "destruct\n" + Header + "[MSVisualFilter][AAA] destruct\n"
                + Header + vts + "destruct\n");
            var removed = poll();
            Check(!removed.Vts.ChromaKeyCreated && !removed.Game.StreamHdCreated && !removed.Vts.BrightEqCreated
                && !removed.VtsText.Contains("抠图") && keyed.Vts.ChromaKeyCreated, "destroyed filters and immutable snapshots");
            append(Header + vts + "construct\n" + Header + key + VtsId + "\n"
                + Header + "[MSVisual][" + VtsId + "] destruct\n");
            Check(!poll().Vts.ChromaKeyCreated && BenchmarkCheck.VtsMaterial(poll()) == "", "closed source loses filter evidence");
            append(Header + game + "construct\n"
                + Header + "[VideoFilter] BrightEQ filter create success, visual id:" + GameId + "\n");
            var bright = poll();
            Check(bright.Game.BrightEqCreated && !bright.BmfInitialized && !bright.Game.StreamHdCreated
                && bright.StreamText.Contains("游戏 BrightEQ"), "standalone BrightEQ without StreamHD or BMF");
            append(Window("VTube Studio.exe", VtsId, 123, "360 480") + Header + "[MSWindowCaptureWGC] OnItemClosed\n");
            var unknown = poll();
            var plan = CapturePlan.Build(null, unknown, "r5apex_dx12", true);
            Check(!plan.Game.Confirmed && !plan.Vts.Confirmed && !unknown.Game.Closed && !unknown.Vts.Closed &&
                unknown.GameText.Contains("待复核") && unknown.VtsText.Contains("待复核") &&
                BenchmarkCheck.VtsMaterial(unknown) == "", "unattributed close with two windows must not claim either is still delivering");
            append(Window("r5apex_dx12.exe", GameId, 456, "2560 1440"));
            var reopened = poll();
            Check(reopened.Game.Mode == "WGC" && reopened.VtsText.Contains("待复核"),
                "reopening one source cannot establish the other source");
        }

        public static string Run(string testRoot) {
            using (var self = Process.GetCurrentProcess()) {
                var now = DateTime.Now;
                Check(PipelineDiagnostics.ProcessProblem(self.Id, now, self.ProcessName) == null &&
                    PipelineDiagnostics.ProcessProblem(self.Id, now, "UnexpectedImage") != null &&
                    PipelineDiagnostics.ProcessProblem(self.Id, self.StartTime.AddSeconds(-10), self.ProcessName) != null,
                    "limited process handle, image and reused PID checks");
                var fresh = new PipelineDiagnostics.RecentActivity();
                Check(!fresh.Confirm(true, now, 10, now) && !fresh.Confirm(true, now, 10, now.AddSeconds(2))
                    && !fresh.Confirm(true, now.AddSeconds(-1), 11, now.AddSeconds(3))
                    && fresh.Confirm(true, now.AddSeconds(4), 12, now.AddSeconds(5))
                    && !fresh.Confirm(true, now.AddSeconds(4), 12, now.AddSeconds(26))
                    && !fresh.Confirm(false, now.AddSeconds(27), 13, now.AddSeconds(27))
                    && !fresh.Confirm(true, now.AddSeconds(28), 14, now.AddSeconds(28)),
                    "restricted server requires a matched live process and recent writes after first observation");
            }
            string dir = Path.Combine(testRoot, "pipeline-" + Guid.NewGuid().ToString("N"));
            string log = Path.Combine(dir, "server.txt");
            bool running = true;
            var reader = new PipelineDiagnostics(dir, (pid, stamp) => running && pid == 111 && stamp.Hour == 21);
            Func<PipelineSnapshot> poll = () => reader.Read("r5apex_dx12");
            Action<string> append = s => File.AppendAllText(log, s, Utf8);
            Check(!poll().HasLog, "missing directory");
            Directory.CreateDirectory(dir);
            string failure = Header + "[MSGameCapture] Failed to capture game[Respawn001] [r5apex_dx12.exe] long than[15]";
            File.WriteAllText(Path.Combine(dir, "server-client.txt"), failure + "\n", Utf8);
            Check(!poll().HasLog, "must skip client logs");
            append("\uFEFF" + Header + "[VideoFilter] streamHD filter create success, visual id:" + VtsId + "\r\n\r\n"
                + Header + "[BMF INFO]: node id:0 hydra bytestreamhd init success! mode:5\n"
                + Window("VTube Studio.exe", VtsId, 123, "1280 720")
                + Header + "[MSGameCapture] StartIpc, target pid: 123, fps: 60, used_cpu_buffer: 0, capture_stacks: test\\" + VtsId + ".txt\n"
                + Header + "[MSGameCapture] Detected first frame event, message: [123][42][DxgiCapture.cpp]\n"
                + Header + "[MSGameCapture] Load Shared Texture Success, size: 1280 x 720, flip: 0\n"
                + Header + "[MSWindowCaptureWGC] Stop(end...)\n"
                + Header + "[GameVisual]: " + VtsId + ", CaptureMode OnAutoSwitchMode from Window to Game\n"
                + Window("r5apex_dx12.exe", GameId, 456, "2560 1440") + failure);
            var one = poll();
            Check(one.HasLog && !one.IsHistorical && !one.GameWarning && one.Game.TimeoutSeconds == 0, "split line or session check");
            Check(one.Game.Mode == "WGC" && one.Game.Pid == 456 && one.Game.Size == "2560×1440" && !one.Game.SharedTexture,
                "VTS texture must not identify APEX");
            Check(one.Game.SourceKind == "" && one.Vts.SourceKind == "game" && !one.RecordingActive.HasValue,
                "WGC and preview activity alone cannot identify material or local recording");
            Check(one.Vts.Mode == "Game" && one.Vts.Pid == 123 && one.Vts.SharedTexture && one.Vts.Size == "1280×720", "VTS switch");
            Check(one.Vts.FirstFrameSeen && !one.Game.FirstFrameSeen && one.Vts.CaptureFpsTarget == 60
                && one.Vts.UsesCpuBuffer == false && one.Game.UsesCpuBuffer == null, "first frame and IPC evidence by PID");
            Check(one.Vts.StreamHdCreated && !one.Game.StreamHdCreated && one.BmfInitialized
                && one.StreamText.Contains("VTS StreamHD") && !one.StreamText.Contains("游戏 StreamHD"), "source-specific StreamHD");
            append("\r\n" + Header + "[View 0] Create Preview Target:[1962 x 1104]\n"
                + Header + "[MSGameCapture] Load Shared Texture Success, size: 360 x 480, flip: 0\n"
                + Header + "[Visual2D] AsyncReady, msg: {\"id\":\"" + VtsId + "\",\"track\":0}\n"
                + Header + "[MsApi] SetDisplay index: 0 , show: 0\n"
                + Header + "[MsApi] SetDisplay res:0\n"
                + Header.Replace(":22:", ":23:") + "SUCCEED to clear scene\n"
                + Header + "[View 0] Create Preview Target:[1803 x 1014]\n"
                + Header + "[View 1] Create Preview Target:[640 x 360]\n"
                + Header + "[MSVisualTransition][001] Create Render Target:[1803 x 1014]\n"
                + Header + "[VideoFilter] streamHD filter create success, visual id:" + GameId + "\n"
                + Header + "[MSAudioChannel][a] Open Audio Channel, input sample rate 192000, output sample rate 48000\n"
                + Header + "[MSAudioChannel][b] Open Audio Channel, input sample rate 48000, output sample rate 48000\n");
            var two = poll();
            Check(two.Vts.Size == "360×480" && two.Game.Size == "2560×1440" && one.Vts.Size == "1280×720",
                "shared texture resize requires a matching source on the same render thread");
            Check(two.GameWarning && two.Game.TimeoutSeconds == 15 && two.Game.TimeoutTime == "21:20:06"
                && two.Game.StreamHdCreated && two.AudioWarning && two.GameText.Contains("WGC"), "runtime warnings");
            Check(two.PreviewSize == "1803×1014" && two.TransitionSize == two.PreviewSize && two.DisplayShown == false
                && two.DisplayAccepted == true && two.DisplayCleared && two.PreviewText.Contains("清屏"),
                "last actual preview target and show flag");
            string profile = "Profile Report: {\"OnDisplay\":\"{\\\"average\\\":9,\\\"max\\\":49}\","
                + "\"OnOutput\":\"{\\\"average\\\":945,\\\"max\\\":6000}\"}\n";
            append(Header + profile);
            Check(!poll().DisplayAverage.HasValue, "exclude mixed interval after display change");
            append(Header.Replace("21:20:06", "21:20:18") + profile);
            var stable = poll();
            Check(stable.DisplayAverage == 9 && stable.OutputAverage == 945 && stable.ProfileTime == "21:20:18",
                "raw SDK profile averages, independent of dimensions");
            append(Header + "[MsApi] SetDisplay index: 0 , show: 1\n"
                + Header + "[MsApi] SetDisplay res:-1\n"
                + Header + "[MsApi] SetDisplay index: 1 , show: 0\n"
                + Header + "[MsApi] SetDisplay res:0\n" + Header + "SUCCEED to clear scene\n");
            var failedDisplay = poll();
            Check(failedDisplay.DisplayAccepted == false && !failedDisplay.DisplayCleared && !failedDisplay.DisplayAverage.HasValue
                && failedDisplay.PreviewText.Contains("失败"), "failed request and second view cannot imply a main-view clear");
            append(Header + "[MsApi] SetDisplay index: 0 , show: 0\n"
                + Header.Replace(":22:", ":23:") + "[MsApi] SetDisplay res:0\n"
                + Header.Replace("21:20:06", "21:20:09") + "SUCCEED to clear scene\n");
            Check(!poll().DisplayAccepted.HasValue && !poll().DisplayCleared, "ignore unrelated return or late clear");
            append(Header + "SpoutSource    SpoutPlugin.dll     Visual\n"
                + Header + "[IPC][spout.UpdateSpout2Output.Request] callid:[a]\n"
                + Header + "[IPC][spout.EnumSpouts.Request] callid:[b]\n");
            Check(!poll().SpoutInputRequested, "registration, output and enumeration are not receiver creation");
            append(Header + "[IPC][spout.Create.Request] callid:[c]\n");
            Check(poll().SpoutInputRequested && poll().Vts.SharedTexture, "session request is independent of VTS capture");
            Check(one.Game.TimeoutSeconds == 0 && !one.Game.StreamHdCreated, "snapshots cannot be mutated by later reads");
            running = false;
            var history = poll();
            Check(history.IsHistorical && !history.GameWarning && !history.AudioWarning && history.Game.TimeoutSeconds == 15,
                "no live warnings from stale log");
            running = true;
            append(Header + "[MSWindowCaptureWGC] OnItemClosed\n" + Header + "[MSAudioChannel][a] destruct\n");
            var closed = poll();
            Check(closed.Game.Closed && !closed.Vts.Closed && !closed.GameWarning && !closed.AudioWarning
                && closed.Audio192To48 && closed.OpenResamplingChannels == 0, "source closure");
            append(Header + "[MSWindowCaptureWGC] CreateSession(begin...): exe[r5apex_dx12.exe], class[test], pid[789]\n"
                + Header + "[MSWindowCaptureWGC][001] TryCaptureFrame: CreateTexture2D [2560 1440], format:[87]\n");
            var reborn = poll();
            Check(!reborn.Game.Closed && !reborn.GameWarning && reborn.Game.Mode == "WGC" &&
                reborn.Game.TimeoutCount == 1 && reborn.Game.Pid == 789 && reborn.Game.Size == "2560×1440",
                "same WGC object reopened without a repeated WindowVisual event");
            File.WriteAllText(log, failure + "\n", Utf8);
            var shortLog = poll();
            Check(shortLog.GameWarning && !shortLog.GameText.Contains("WGC") && !shortLog.BmfInitialized
                && shortLog.PreviewSize == "" && !shortLog.Vts.SharedTexture && !shortLog.SpoutInputRequested
                && !shortLog.DisplayCleared, "truncate, timeout alone cannot prove WGC");
            append(Window("r5apex_dx12.exe", GameId, 789, "2560 1440").Replace("eventRes = 0", "eventRes = 1"));
            Check(poll().Game.Mode != "WGC", "window visibility is not a successful capture result");
            append(Window("r5apex_dx12.exe", GameId, 789, "2560 1440").Replace("eventState = 3", "eventState = 1"));
            Check(poll().Game.Mode == "WGC" && poll().Game.Size == "2560×1440", "normal window WGC result and paired texture");
            File.WriteAllText(log, Window("r5apex_dx12.exe", GameId, 789, "2560 1440")
                + Header + "[MSGameCapture] Load Shared Texture Success, size: 1280 x 720\n"
                + Header.Replace(":22:", ":23:") + "[GameVisual]: " + GameId + ", CaptureMode OnAutoSwitchMode from Window to Game\n",
                Utf8);
            var rewritten = poll();
            Check(!rewritten.GameWarning && rewritten.Game.Mode == "Game" && !rewritten.Game.SharedTexture,
                "same-path replacement or cross-thread false attribution");
            append(Header + "[VideoFilter] BrightEQ filter create success, visual id: " + GameId + ", filter_id: test\n"
                + Header + "[VideoFilter] streamHD filter create success, visual id:" + VtsId + "\n");
            var fallback = poll();
            Check(fallback.Game.BrightEqCreated && !fallback.Game.StreamHdCreated && !fallback.Vts.BrightEqCreated
                && fallback.StreamText.Contains("游戏 BrightEQ") && !fallback.StreamText.Contains("VTS StreamHD"),
                "source-specific BrightEQ, avoid unbound visual");
            append(Header + "[GameVisual]: " + GameId + ", CaptureMode OnAutoSwitchMode from Game to Window\n");
            Check(poll().Game.FallbackCount == 1 && poll().Game.FallbackCount == 1, "incremental read must not recount fallback");
            append(Header + "[MSVisual][" + GameId + "] destruct\n");
            Check(poll().Game.Closed, "capture source destruction");
            append(Header + "init mediasdk log reporter beg\n" + new string('a', 40000) + failure + "\n");
            var restart = poll();
            Check(restart.HasLog && !restart.Game.Closed && !restart.GameWarning && restart.Game.FallbackCount == 0,
                "server restart or oversized record");
            const string winId = "00000000-0000-0000-0000-000000000003";
            const string recording = "[MSStreamSession][recording_output] ";
            append(Header + "[GameVisual]: " + GameId + ", SetForceValidateExecutable(1), result: 0\n"
                + Header + "[MSGameCapture] Select(00000000001407E8,Respawn001,r5apex_dx12.exe), x64: 1\n"
                + Header + "[MSStreamSession][FAKE_ANALYZE_STREAM] Start(end,...)\n"
                + Header + recording + "Start(begin,...)\n");
            var starting = poll();
            Check(starting.Game.SourceKind == "game" && !starting.Game.FirstFrameSeen && !starting.RecordingActive.HasValue,
                "pending game material, preview stream and incomplete record start");
            append(Header + recording + "Start(end,...)\n" + Window("r5apex_dx12.exe", GameId, 20, "2560 1440")
                + failure + "\n" + Header + "[MSWindowCaptureWGC] OnItemClosed\n"
                + Header + "[MSWindowCaptureWGC] CreateSession(begin...): exe[r5apex_dx12.exe], class[test], pid[21]\n"
                + Header + "[MSWindowCaptureWGC][001] TryCaptureFrame: CreateTexture2D [2560 1440], format:[87]\n");
            var a = poll();
            Check(a.RecordingActive == true && a.Game.SourceKind == "game" && a.Game.Mode == "WGC" &&
                a.Game.Pid == 21 && !a.GameWarning && a.Game.TimeoutCount == 1, "game material WGC on new PID");
            append(Header + "[MSVisual][" + GameId + "] destruct\n"
                + Header + "[IPC][window.Create.Request] callid:[1]\n"
                + Header + "[MSVisual][" + winId + "] construct\n"
                + Header + "[WindowVisual] Create: Window[9] Class[Respawn001] EXE[r5apex_dx12.exe]\n"
                + Window("r5apex_dx12.exe", winId, 0, "2560 1440"));
            var b = poll();
            Check(b.RecordingActive == true && b.Game.SourceKind == "window" && b.Game.Mode == "WGC" &&
                b.Game.TimeoutCount == 0 && !b.GameWarning && !b.Game.Closed, "standalone window after game source removal");
            running = false;
            Check(!poll().RecordingActive.HasValue && poll().IsHistorical, "history cannot confirm a recording");
            running = true;
            append(Header + recording + "Stop(begin,...)\n" + Header + "Profile Report: {\"recording_output(FFmuxerStream)\":{}}\n");
            Check(poll().RecordingActive == false, "stopping is not recording, stale profile cannot restart");
            CheckLiveOutputs(append, poll);
            CheckFilters(append, poll);
            running = false;
            var historicalOutput = poll();
            Check(historicalOutput.IsHistorical && !historicalOutput.LiveActive.HasValue && historicalOutput.LiveProtocol == ""
                && !historicalOutput.RecordingActive.HasValue && !historicalOutput.Game.BrightEqCreated,
                "old live output and filters cannot confirm the current session");
            running = true;
            append(Header.Replace("[111:", "[222:") + "init mediasdk log reporter beg\n");
            var replaced = poll();
            Check(replaced.SessionPid == 222 && replaced.Game.SourceKind == "" && replaced.IsHistorical &&
                !replaced.RecordingActive.HasValue && !replaced.LiveActive.HasValue, "appended restart discards prior session evidence");
            string newer = Path.Combine(dir, "new.txt");
            File.WriteAllText(newer, Header + "[MSAudioChannel][c] Open Audio Channel, input sample rate 48000, output sample rate 48000\n"
                + failure + "\n" + Header + "[Main] exiting(end,...) success\n", Utf8);
            File.SetLastWriteTimeUtc(newer, DateTime.UtcNow.AddSeconds(2));
            var rotated = poll();
            Check(rotated.IsHistorical && !rotated.GameWarning && rotated.Game.FallbackCount == 0 && !rotated.Audio192To48,
                "rotation / ended server / format-only audio");
            Check(reader.Read("another.exe").Game.TimeoutSeconds == 0, "switch target");
            string rejected = "[21:18:49] [WebcamManager] Looking for webcam with parameters: test, 1280 x 720, 30, MJPEG\n"
                + "[21:18:49] [WebcamManager] Found webcam: 0, found capability: -1\n";
            string confirmed = "[21:19:02] [NVIDIA-Broadcast] [Remote-Log]: Final camera configuration: 1920x1080 30\n";
            var camera = CameraDiagnostics.Parse(rejected + confirmed);
            Check(camera.Unmatched == "1280×720 @ 30 FPS MJPEG" && camera.FinalInput == "1920×1080 @ 30 FPS" &&
                !camera.Describe().Contains("test"), "camera request is not actual camera input");
            Check(CameraDiagnostics.Parse(confirmed + rejected).FinalInput == "" &&
                CameraDiagnostics.Parse("[21:18:42] [ResolutionController] Current resolution: 1280x720.") == null,
                "rejected attempt clears previous input and window size cannot stand in for camera input");
            return "Live process checks, game/window material, RTS/RTMP and recording state, WGC, shared texture, preview clear/profile, filter lifetimes, Spout, resampling, rotation and history OK";
        }
    }
}
