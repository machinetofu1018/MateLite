using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using MateLite.Core;
using MateLite.Tests;
using MateLite.UI;

[assembly: AssemblyTitle("伴侣轻跑 · MateLite")]
[assembly: AssemblyProduct("MateLite")]
[assembly: AssemblyVersion("0.6.1.0")]
[assembly: AssemblyFileVersion("0.6.1.0")]
[assembly: AssemblyInformationalVersion("0.6.1-preview")]

namespace MateLite {
    public static class Program {
        const string WakeEventName = @"Local\MateLite2.Wake";

        [STAThread]
        public static int Main(string[] args) {
            try {
                if (args.Length == 1 && args[0] == "--sleep-child") {
                    Thread.Sleep(10000);
                    return 0;
                }
                if (args.Length == 3 && args[0] == "--worker") {
                    return CoreIsolator.RunWorker(int.Parse(args[1]), args[2]);
                }

                bool testMode = args.Contains("--test");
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
                                    SelfTest.RunAll(win);
                                    win.Close();
                                } catch (Exception ex) {
                                    System.IO.File.WriteAllText("test-failure.txt", ex.ToString());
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
                if (args.Contains("--test")) System.IO.File.WriteAllText("test-failure.txt", ex.ToString());
                else MessageBox.Show(ex.Message, "伴侣轻跑 0.6", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
