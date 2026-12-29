using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using MateLite.Core;
using MateLite.Tests;
using MateLite.UI;

[assembly: AssemblyTitle("伴侣轻跑 · MateLite")]
[assembly: AssemblyProduct("MateLite")]
[assembly: AssemblyVersion("0.6.4.0")]
[assembly: AssemblyFileVersion("0.6.4.0")]
[assembly: AssemblyInformationalVersion("0.6.4-preview")]

namespace MateLite {
    public static class Program {
        const string WakeEventName = @"Local\MateLite2.Wake";

        static string GetArgValue(string[] args, string flag) {
            for (int i = 0; i < args.Length - 1; i++) {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return null;
        }

        [STAThread]
        public static int Main(string[] args) {
            string isolatedTestRoot = null;
            string testOutputDir = null;
            try {
                if (args.Length >= 1 && args[0] == "--sleep-child") {
                    Thread.Sleep(10000);
                    return 0;
                }

                // H-R01: Separate worker inherited root (--worker-root) from --test mode
                if (args.Length >= 3 && args[0] == "--worker") {
                    string workerRoot = GetArgValue(args, "--worker-root");
                    if (!string.IsNullOrWhiteSpace(workerRoot)) AppPaths.SetIsolatedRoot(workerRoot);
                    long parentBirth = 0;
                    string pb = GetArgValue(args, "--parent-birth");
                    if (!string.IsNullOrEmpty(pb)) long.TryParse(pb, out parentBirth);
                    return CoreIsolator.RunWorker(int.Parse(args[1]), parentBirth, args[2]);
                }

                bool testMode = args.Contains("--test");
                if (testMode) {
                    // H-R01: --test ALWAYS uses a brand-new random temp root strictly disjoint from production LocalRoot!
                    string prodRoot = AppPaths.ProductionLocalRoot;
                    isolatedTestRoot = Path.Combine(Path.GetTempPath(), "MateLite064TestRoot_" + Guid.NewGuid().ToString("N"));
                    if (AppPaths.PathsOverlap(isolatedTestRoot, prodRoot))
                        throw new InvalidOperationException("测试目录不得与正式数据目录重合或包含。");
                    Directory.CreateDirectory(isolatedTestRoot);
                    AppPaths.SetIsolatedRoot(isolatedTestRoot);

                    // L-R01: Explicit --out dir or isolated output subfolder under testRoot (never pollutes arbitrary CWD)
                    string outArg = GetArgValue(args, "--out");
                    testOutputDir = !string.IsNullOrWhiteSpace(outArg) && !AppPaths.PathsOverlap(outArg, prodRoot)
                        ? Path.GetFullPath(outArg)
                        : Path.Combine(isolatedTestRoot, "out");
                    Directory.CreateDirectory(testOutputDir);
                }

                string mutexName = testMode ? @"Local\MateLite2QA" : @"Local\MateLite2Main";
                using (var mutex = new Mutex(false, mutexName)) {
                    bool owned;
                    try { owned = mutex.WaitOne(0); }
                    catch (AbandonedMutexException) { owned = true; }

                    if (!owned) {
                        if (!testMode) {
                            try { using (var ev = EventWaitHandle.OpenExisting(WakeEventName)) ev.Set(); } catch { }
                        }
                        return 0;
                    }

                    try {
                        var app = new Application();
                        var win = new MainWindow(testMode);
                        EventWaitHandle wake = null;
                        RegisteredWaitHandle reg = null;
                        if (!testMode) {
                            wake = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
                            reg = ThreadPool.RegisterWaitForSingleObject(wake, (s, b) => {
                                if (!win.Dispatcher.HasShutdownStarted)
                                    win.Dispatcher.BeginInvoke(new Action(win.RestoreFromTray));
                            }, null, Timeout.Infinite, false);
                        } else {
                            win.ShowActivated = false;
                            win.Loaded += delegate {
                                try {
                                    SelfTest.RunAll(win, isolatedTestRoot, testOutputDir);
                                    win.Close();
                                } catch (Exception ex) {
                                    File.WriteAllText(Path.Combine(testOutputDir, "test-failure.txt"), ex.ToString());
                                    app.Shutdown(1);
                                }
                            };
                        }
                        int rc = app.Run(win);
                        if (reg != null) reg.Unregister(null);
                        if (wake != null) wake.Dispose();
                        return rc;
                    } finally {
                        mutex.ReleaseMutex();
                    }
                }
            } catch (Exception ex) {
                if (args.Contains("--test")) {
                    string failPath = !string.IsNullOrEmpty(testOutputDir) ? Path.Combine(testOutputDir, "test-failure.txt") : Path.Combine(Path.GetTempPath(), "matelite-test-failure.txt");
                    try { File.WriteAllText(failPath, ex.ToString()); } catch { }
                } else {
                    MessageBox.Show(ex.Message, "伴侣轻跑 0.6.4", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                return 1;
            } finally {
                if (!string.IsNullOrEmpty(isolatedTestRoot)) {
                    AppPaths.SetIsolatedRoot(null);
                    try { if (Directory.Exists(isolatedTestRoot)) Directory.Delete(isolatedTestRoot, true); } catch { }
                }
            }
        }
    }
}
