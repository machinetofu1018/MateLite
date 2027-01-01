using System;
using System.Linq;

namespace MateLite.Core {
    // The saved canvas can guide setup, but can never prove that a source is running.
    internal sealed class CaptureLine {
        internal readonly string Tag, Detail;
        internal readonly bool Warn, Confirmed;

        internal CaptureLine(string tag, string detail, bool warn = false, bool confirmed = false) {
            Tag = tag;
            Detail = detail;
            Warn = warn;
            Confirmed = confirmed;
        }
    }

    internal sealed class CapturePlan {
        internal CaptureLine Game, Vts, Filters, Preview, Output;
        internal bool Current, Cleared;

        // A previous successful hide in this session must not acknowledge a new click.
        internal void VerifyNewDisplay(PipelineSnapshot before, PipelineSnapshot after, bool restoring, bool windowChanged) {
            if (!Current) return;
            if (windowChanged && !before.IsCatchingUp && before.SessionPid == after.SessionPid &&
                after.DisplayEventLine > before.DisplayEventLine &&
                after.DisplayAccepted == true && after.DisplayShown == restoring) return;
            Cleared = false;
            Preview = new CaptureLine("待核对", "未收到本次预览切换回执，稍后点「仅检查」复核");
        }

        internal static CapturePlan Build(MateAudit audit, PipelineSnapshot log, string game, bool live2D) {
            var plan = new CapturePlan();
            plan.Current = log != null && log.HasLog && log.SessionPid > 0 && !log.IsHistorical && !log.IsCatchingUp;
            var g = plan.Current ? log.Game : null;
            var v = plan.Current && live2D ? log.Vts : null;
            string exe = (game ?? "").Trim();
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
            plan.Game = DescribeSource(audit, g, exe, false);
            if (live2D) plan.Vts = DescribeSource(audit, v, "VTube Studio.exe", true);

            string effects = string.Join("  ·  ", new[] { Effects(g, "游戏"), Effects(v, "VTS") }
                .Where(x => x.Length != 0));
            plan.Filters = effects != "" ? new CaptureLine("有记录", effects + "，逐帧开销未知")
                : HasVisual(g) && (!live2D || HasVisual(v)) ? new CaptureLine("未发现", "所查素材未见画质增强创建记录")
                : new CaptureLine("待核对", "按游戏和虚拟人素材分别检查增强滤镜");

            bool accepted = plan.Current && log.DisplayAccepted == true;
            plan.Cleared = accepted && log.DisplayShown == false && log.DisplayCleared;
            plan.Preview = plan.Cleared ? new CaptureLine("已清屏", "伴侣已确认隐藏并清屏", false, true)
                : accepted && log.DisplayShown == false ? new CaptureLine("已隐藏", "尚未收到清屏回执，稍后点「仅检查」复核")
                : accepted && log.DisplayShown == true ? new CaptureLine("显示中", "一键轻跑会最小化伴侣主窗口")
                : new CaptureLine("待核对", "最小化后核对伴侣的清屏回执");

            bool active = plan.Current && (log.LiveActive == true || log.RecordingActive == true);
            plan.Output = new CaptureLine(active ? "已启动" : "待核对",
                plan.Current ? BenchmarkCheck.Output(log) : "启动伴侣后可核对推流和本地录制", false, active);
            return plan;
        }

        static bool HasVisual(PipelineCapture source) {
            return source != null && !source.Closed && !string.IsNullOrEmpty(source.VisualId);
        }

        static string Effects(PipelineCapture source, string label) {
            if (source == null || source.Closed) return "";
            string names = source.StreamHdCreated ? "StreamHD" : "";
            if (source.BrightEqCreated) names += (names == "" ? "" : " / ") + "BrightEQ";
            return names == "" ? "" : label + " " + names;
        }

        static CaptureLine DescribeSource(MateAudit audit, PipelineCapture source, string exe, bool vts) {
            var items = audit == null ? new CaptureMaterial[0] : audit.Materials
                .Where(x => string.Equals(x.Exe, exe, StringComparison.OrdinalIgnoreCase)).ToArray();
            bool apex = !vts && (exe.Equals("r5apex_dx12.exe", StringComparison.OrdinalIgnoreCase)
                || exe.Equals("r5apex.exe", StringComparison.OrdinalIgnoreCase));
            string guide = apex ? "添加素材 → 窗口 → 选择 Apex Legends" : "可在测试场景对比独立窗口";
            if (items.Length > 1)
                return new CaptureLine("多路素材", "画布有 " + items.Length + " 路同名素材，请核对旧源是否仍在采集", true);
            if (source == null) {
                if (items.Length == 0) return new CaptureLine("待核对", vts ? "可选游戏进程透明捕获或窗口抠图"
                    : apex ? guide : "启动游戏和伴侣后检查捕获方式");
                var saved = items[0];
                string kind = saved.Kind == "window" ? (saved.ChromaKey ? "独立窗口 · 色键抠图" : "独立窗口") : "游戏进程";
                return new CaptureLine("配置", kind + (saved.Hidden ? " · 已隐藏，采集状态待核实" : " · 运行状态待核实"));
            }
            if (source.Closed) return new CaptureLine("已结束", "请在伴侣中核对所选窗口或进程", true);
            if (source.Mode == "Uncertain") return new CaptureLine("待复核", "有窗口关闭，请在伴侣中确认这一路画面", true);
            string size = string.IsNullOrEmpty(source.Size) ? "" : " · " + source.Size;
            if (source.Mode == "Game" && source.SharedTexture)
                return new CaptureLine("共享纹理", "游戏进程捕获" + size + "，保留当前方式", false, true);
            bool wgc = source.Mode == "WGC";
            if (source.TimeoutSeconds > 0) {
                string detail = "捕获超时 " + source.TimeoutSeconds + " 秒" + (wgc ? "，仍走 WGC" : "，路径待核对");
                return new CaptureLine("超时", detail + "。 " + (vts ? "检查透明画面和进程选择" : guide), true);
            }
            if (wgc && !string.IsNullOrEmpty(source.Size)) {
                if (source.SourceKind == "window") {
                    string kind = source.ChromaKeyCreated ? "窗口抠图" : "独立窗口";
                    return new CaptureLine(kind, "WGC 窗口捕获" + size + (vts ? "，请核对透明边缘" : ""), false, true);
                }
                if (source.SourceKind == "game") {
                    bool review = apex && (source.StreamHdCreated || source.BrightEqCreated || source.FallbackCount > 0);
                    return new CaptureLine("游戏进程", "当前使用 WGC" + size +
                        (review ? "。 " + guide : "，尚未确认共享纹理"), review);
                }
                return new CaptureLine("待核对", "WGC" + size + "，素材类型待确认");
            }
            return new CaptureLine("待核对", "尚未确认画面，请检查素材后重试");
        }
    }
}
