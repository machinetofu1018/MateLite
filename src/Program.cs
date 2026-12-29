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
[assembly: AssemblyVersion("0.6.2.0")]
[assembly: AssemblyFileVersion("0.6.2.0")]
[assembly: AssemblyInformationalVersion("0.6.2-preview")]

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
            try {
                // Inherit explicit --root BEFORE touching any config, backup, or recovery ledger (fixes 高-01)
                string explicitRoot = GetArgValue(args, "--root");
                if (!string.IsNullOrWhiteSpace(explicitRoot)) {
                    AppPaths.SetTestRoot(explicitRoot);
                }

                if (args.Length >= 1 && args[0] == "--sleep-child") {
                    Thread.Sleep(10000);
                    return 0;
                }
                if (args.Length >= 3 && args[0] == "--worker") {
                    long parentBirth = 0;
                    string pb = GetArgValue(args, "--parent-birth");
                    if (!string.IsNullOrEmpty(pb)) long.TryParse(pb, out parentBirth);
                    return CoreIsolator.RunWorker(int.Parse(args[1]), parentBirth, args[2]);
                }

                bool testMode = args.Contains("--test");
                if (testMode && string.IsNullOrWhiteSpace(explicitRoot)) {
                    // Establish test root BEFORE constructing Application or MainWindow (fixes 高-01)
                    isolatedTestRoot = Path.Combine(Path.GetTempPath(), "MateLite062TestRoot_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(isolatedTestRoot);
                    AppPaths.SetTestRoot(isolatedTestRoot);
                }

                string mutexName = testMode ? @"Local\MateLite2QA" : @"Local\MateLite2Main";
                using (var mutex = new Mutex(false, mutexName)) {
                    bool owned;
                    try { owned = mutex.WaitOne(0); }
                    catch (AbandonedMutexException) { owned = true; }

                    if (!owned) {
                        if (!testMode) {
                            try {
                                using (var ev = EventWaitHandle.OpenExisting(WakeEventName)) ev.Set();
                            } catch { }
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
                                    SelfTest.RunAll(win, AppPaths.LocalRoot);
                                    win.Close();
                                } catch (Exception ex) {
                                    File.WriteAllText("test-failure.txt", ex.ToString());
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
                if (args.Contains("--test")) File.WriteAllText("test-failure.txt", ex.ToString());
                else MessageBox.Show(ex.Message, "伴侣轻跑 0.6.2", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            } finally {
                // Only tear down isolated test root AFTER all windows, clients, and worker subprocesses have fully exited!
                if (!string.IsNullOrEmpty(isolatedTestRoot)) {
                    AppPaths.SetTestRoot(null);
                    try { if (Directory.Exists(isolatedTestRoot)) Directory.Delete(isolatedTestRoot, true); } catch { }
                }
            }
        }
    }
}
