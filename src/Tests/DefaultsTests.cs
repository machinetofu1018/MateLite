using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using MateLite.Core;

namespace MateLite.Tests {
    internal static class DefaultsTests {
        static void Check(bool ok, string detail) {
            if (!ok) throw new Exception("0.6.8 policy: " + detail);
        }

        public static string Run(string testRoot) {
            Check(AppPaths.IsIsolatedRoot && !AppPaths.PathsOverlap(testRoot, AppPaths.ProductionLocalRoot),
                "requires isolated test data");
            string previousRoot = AppPaths.LocalRoot;
            string root = Path.Combine(testRoot, "defaults");
            try {
                AppPaths.SetIsolatedRoot(root);
                CheckMigration();
                CheckPolicies();
                CheckPlan(root);
            } finally {
                AppPaths.SetIsolatedRoot(previousRoot);
            }
            return "Default scheduling, legacy migration, renderer-only policy, capture FPS and Level_6 OK";
        }

        static void CheckMigration() {
            var legacy = new JavaScriptSerializer().Serialize(new {
                IsolateLive2D = true, IsolateMateUi = true, CapElectronCpu = true, LowerBackgroundPriority = true,
                OptimizeNvencPreset = true, DisableAiAndGifts = true, DisableVtsGpuPriority = true, DownscaleVtsWebcam = true,
                GameProcess = "testGame", DebugMode = true, IsolateAlways = true, ElectronCpuCapPercent = 23,
                AlignCapture60 = false, TargetWebcamRes = "640 x 480", ManageVtsSpout = true, EnableVtsSpout = true
            });
            File.WriteAllText(AppPaths.ConfigFile, legacy);
            var cfg = AppPaths.LoadConfig();
            Check(!cfg.IsolateLive2D && !cfg.IsolateMateUi && !cfg.CapElectronCpu && !cfg.LowerBackgroundPriority &&
                  !cfg.OptimizeNvencPreset && !cfg.DisableAiAndGifts && !cfg.DisableVtsGpuPriority && !cfg.DownscaleVtsWebcam,
                  "legacy true defaults must become opt-in");
            Check(cfg.GameProcess == "testGame" && cfg.DebugMode && cfg.IsolateAlways && cfg.ElectronCpuCapPercent == 23 &&
                  !cfg.AlignCapture60 && cfg.TargetWebcamRes == "640 x 480" && cfg.ManageVtsSpout && cfg.EnableVtsSpout,
                  "unrelated user preferences must survive migration");
            Check(File.ReadAllText(AppPaths.ConfigFile) == legacy, "migration must not save on read");
            cfg.IsolateMateUi = cfg.OptimizeNvencPreset = cfg.DownscaleVtsWebcam = true;
            AppPaths.SaveConfig(cfg);
            cfg = AppPaths.LoadConfig();
            Check(cfg.IsolateMateUi && cfg.OptimizeNvencPreset && cfg.DownscaleVtsWebcam && !cfg.IsolateLive2D,
                  "new explicit choices must survive restart");
        }

        static void CheckPolicies() {
            var single = new CpuTopologyInfo { BrandName = "AMD Ryzen 7 5800X3D", PhysicalCores = 8,
                LastLevelCacheDomains = 1, IsolatedCpuSetIds = new uint[] { 41, 42, 43, 44 } };
            var hybrid = new CpuTopologyInfo { IsHybrid = true, IsolatedCpuSetIds = new uint[] { 77, 78 } };
            var cfg = new AppConfig();
            Check(!cfg.DebugMode && !new IsolationPolicy().HasTargets &&
                  !IsolationPolicy.FromConfig(cfg, hybrid).HasTargets, "default policy must not schedule anything");
            cfg.IsolateAlways = cfg.IsolateLive2D = cfg.CapElectronCpu = cfg.LowerBackgroundPriority = true;
            var blocked = IsolationPolicy.FromConfig(cfg, single);
            Check(!blocked.HasTargets && !blocked.CapElectronCpu && !blocked.LowerPriority && !blocked.AlwaysActive,
                  "single CCD must reject VTS and unbound scheduling options");
            var incoming = new IsolationPolicy { IsolateMateUi = true, IsolateLive2D = true };
            incoming.RestrictToSupportedTargets(single);
            Check(incoming.IsolateMateUi && !incoming.IsolateLive2D, "worker must independently reject VTS");
            Check(IsolationPolicy.FromConfig(cfg, hybrid).IsolateLive2D, "hybrid opt-in");
            cfg.UseLive2D = false;
            Check(!IsolationPolicy.FromConfig(cfg, hybrid).HasTargets, "VTS master switch");
            Check(CoreIsolator.IsRendererCommand("\"C:\\Program Files\\直播伴侣.exe\" --type=renderer --lang=zh-CN"),
                  "renderer detection");
            foreach (var args in new[] { "", "--type=utility", "--type=gpu-process", "--type=renderer-helper",
                "--url=\"text --type=renderer\"", "--type=gpu-process --type=renderer", "-- --type=renderer" })
                Check(!CoreIsolator.IsRendererCommand("直播伴侣.exe " + args), "non-renderer " + args);
        }

        static void CheckPlan(string root) {
            var cfg = new AppConfig();
            var js = new JavaScriptSerializer();
            List<string> notes;
            Directory.CreateDirectory(Path.Combine(root, "storage"));
            Directory.CreateDirectory(Path.Combine(root, "WBStore"));
            File.WriteAllText(Path.Combine(root, @"storage\settings.json"), js.Serialize(new {
                fps = 60, encoderCore = "NVENC", preset = "p6", lookAhead = true,
                useEffectComposer = true, useLynxFlyMicGift = true
            }));
            File.WriteAllText(Path.Combine(root, @"WBStore\sourceStore.json"), js.Serialize(new {
                sourceStore = new { currentScene = "s", sceneSource = new { s = new { data = new {
                    game = new { type = "game", payload = new { exe = "r5apex_dx12.exe", fps = 120, fpsLimit = false } }
                } } } }
            }));
            var plan = MateOptimizer.PlanWrites(cfg, root, out notes);
            Check(plan.Count == 1 && plan[0].Key == "sourceStore.json" &&
                  Encoding.UTF8.GetString(plan[0].NewBytes).Contains("\"fps\":60"), "capture only, preserve encoding");
            cfg.DisableAiAndGifts = true;
            Check(MateOptimizer.PlanWrites(cfg, root, out notes).Count == 1, "leave reset-on-restart settings alone");
            Directory.CreateDirectory(Path.Combine(root, "Config"));
            File.WriteAllText(Path.Combine(root, @"Config\vts_config.json"), js.Serialize(new {
                BoolData = new[] { new { Key = "Config_SetGPUPriority", Value = true } },
                StringData = new[] { new { Key = "Config_Webcam_Tracking_Quality", Value = "Level_6" },
                                     new { Key = "Config_Webcam_Resolution", Value = "1920 x 1080" } },
                IntData = new[] { new { Key = "Config_SetWindowResX", Value = 2560 },
                                  new { Key = "Config_SetWindowResY", Value = 1440 } }
            }));
            plan = VtsOptimizer.PlanWrites(cfg, root, out notes);
            Check(plan.Count == 1 && notes.Count == 1, "only resize VTS window");
            File.WriteAllBytes(plan[0].TargetPath, plan[0].NewBytes);
            var vts = VtsOptimizer.Inspect(root);
            Check(vts.SetGpuPriority == true && vts.WebcamRes == "1920 x 1080" && vts.TrackingQuality == "Level_6" &&
                  vts.WindowResX == 1280 && vts.WindowResY == 720, "preserve RTX tracking and camera input");
        }
    }
}
