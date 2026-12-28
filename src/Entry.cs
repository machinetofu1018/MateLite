using System;
using System.IO;
using System.Linq;using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
partial class Studio {
 [DllImport("user32")]static extern bool SetForegroundWindow(IntPtr hwnd);
 [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string name);
 [STAThread]static int Main(string[] args){
 bool test=args.Contains("test");
 try{
 Scene.Load(test);BindScene();if(args.Length==1&&args[0]=="testframes")return LiveCheck();
 if(args.Length==3&&args[0]=="worker")return GuardWorker(int.Parse(args[1]),args[2]);
 if(args.Length==2&&args[0]=="apply"){Engine.Change(args[1],-1);return 0;}
 if(args.Length==2&&args[0]=="waitcapture")return Worker(args[1]);
 if(args.Contains("samplechild")){Thread.Sleep(9000);return 0;}
 using(var singleton=new Mutex(false,test?@"Local\MateLiteQA":@"Local\MateLiteSuite")){
 bool owner;try{owner=singleton.WaitOne(0);}catch(AbandonedMutexException){owner=true;}
 if(!owner){if(!test)WakeExisting();return 0;}
 try{if(!test&&Scene.Game!="")Scene.Save();var app=new Application();var win=new Studio();win.InstallDesktop(test);
 if(test)win.ShowActivated=false;
 if(test)win.Loaded+=async delegate{
 try{await Task.Delay(4900);if(!args.Contains("sceneonly")){win.TrayTest();win.VerifySuite();}win.TestScenes();win.Close();}
 catch(Exception e){File.WriteAllText("failure.txt",e.ToString());app.Shutdown(1);}};
 return app.Run(win);
 }finally{singleton.ReleaseMutex();}
 }
 }catch(Exception e){if(test)File.WriteAllText("failure.txt",e.ToString());else MessageBox.Show(e.Message,"伴侣轻跑");return 1;}}
 void Screenshot(string path){
 UpdateLayout();var v=(FrameworkElement)Content;
 var bmp=new RenderTargetBitmap((int)v.ActualWidth,(int)v.ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(v);
 var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));using(var f=File.Create(path+".png"))enc.Save(f);}
 static string ScanBench(){
 Action before=delegate{foreach(var n in Meter.names)foreach(var p in Process.GetProcessesByName(n))p.Dispose();};
 Action after=delegate{foreach(var p in Process.GetProcesses())using(p){Array.IndexOf(Meter.names,p.ProcessName);}};
 var a=new List<double>();var b=new List<double>();before();after();
 for(int j=0;j<31;j++)foreach(bool old in new[]{j%2==0,j%2!=0}){
 var sw=Stopwatch.StartNew();if(old)before();else after();sw.Stop();(old?a:b).Add(sw.Elapsed.TotalMilliseconds);}
 a.Sort();b.Sort();
 return string.Format("Process discovery only, 31 paired rounds, median ms: old {0:F3}, new {1:F3}",a[15],b[15]);}
 void VerifySuite(){
 for(int i=0;i<tabs.Length;i++){Switch(i);UpdateLayout();if(i==0){((System.Windows.Controls.ScrollViewer)deck.Children[0]).ScrollToTop();UpdateLayout();}Screenshot("page"+i);}var oldWidth=Width;var oldHeight=Height;Width=MinWidth;Height=MinHeight;foreach(int i in new[]{0,3,6,7,8}){Switch(i);UpdateLayout();if(i==0){((System.Windows.Controls.ScrollViewer)deck.Children[0]).ScrollToTop();UpdateLayout();}Screenshot("compact"+i);}Width=oldWidth;Height=oldHeight;Switch(3);
 if(typeof(Studio).Assembly.GetName().Version.ToString()!="0.4.0.0")throw new Exception("preview version");if(Application.Current.Windows.Count!=1)throw new Exception("window count");
 if(cards.Children.Count!=22)throw new Exception("card count");
 search.Text="美颜";if(cards.Children.Count!=1)throw new Exception("search");Go(3);if(cards.Children.Count!=4)throw new Exception("category");
 Preset();if(cards.Children.Count!=Math.Max(1,basic.Count(i=>ok[i]&&before[i]))||basic.Any(i=>!ok[i]||keep[i])||Diff(11)||Diff(18))throw new Exception("preset");LoadData();Go(0);if(apply.IsEnabled)throw new Exception("reset");
 TestCard(levelsFile);Frames.Verify();Capture.Test();TestSegments();MatchTests();HistoricalCheck();WebThreads.Test();DeepTests();Meter.VerifyCpu();
 var trace=TraceInfo.Read(new StringReader("[1:2:2026-12-25/12:10:12.100:INFO] [MSGameCapture] Select(a,b,r5apex_dx12.exe), x64: 1, pid: 23, tid: 5\n[1:2:2026-12-25/12:10:13.100:INFO] [MSGameCapture] StartIpc, target pid: 23, fps: 60"));
 if(trace.game!="60 FPS"||trace.model!="—")throw new Exception("trace mapping");
 var sampled=Enumerable.Range(0,85).Select(x=>Tuple.Create((double)x,250.0)).ToList();
 if(Sampled(sampled,10)==null||Sampled(sampled,53)==null||Sampled(sampled.Take(4).ToList(),10)!=null)throw new Exception("fallback");
 var checkLog=TraceInfo.Latest();
 var report="RTSS ring, sampled fallback and grayscale card OK\n"+checkLog.Text()+"\n"+ScanBench()+"\n"+MaskConfig.Test()+"\n"+SceneSummary()+"\n"+Driver.State()+"\n"+Capture.Verify()+"\n"+VerifyGuard();
 var r=Parse(new[]{"SwapChainAddress,MsBetweenPresents"}.Concat(Enumerable.Repeat("xx,10",3000)).ToArray());
  if(!r.Contains("100"))throw new Exception("parse");
 var oldReports=reports;reports=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"MateQA-"+Guid.NewGuid())).FullName;
 if(File.Exists("rtss-85.csv")){
 var session=Directory.CreateDirectory(Path.Combine(reports,"replay")).FullName;
 using(var f=new Frames(0)){f.Data.Clear();f.Data.AddRange(File.ReadAllLines("rtss-85.csv"));
 var score=Score(f,DateTime.Now,true,session);StoreResult(session,score);
 if(!At(lastResult).Contains("1% Low")||!score.Contains("P99"))throw new Exception("85s replay");
 f.Data.RemoveRange(1,f.Data.Count-1);f.Rates.AddRange(sampled);
 var fallback=Score(f,DateTime.Now,true,session);
 if(!fallback.Contains("采样 P5")||fallback.Contains("变化"))throw new Exception("fallback comparison");
 report+="\n85s RTSS replay, saved report, RTSS fallback report OK";}
 File.Delete(lastResult);foreach(var x in Directory.GetFiles(session))File.Delete(x);Directory.Delete(session);}
 foreach(string key in new[]{"优化前","优化后"})File.WriteAllText(Path.Combine(reports,key+".txt"),key+"  "+r);
 if(!Results().Contains("变化"))throw new Exception("compare");
 foreach(string key in new[]{"优化前","优化后"})File.Delete(Path.Combine(reports,key+".txt"));Directory.Delete(reports);reports=oldReports;
 always.IsChecked=false;StartGuard(false);for(int k=0;k<25&&bus.ReadInt32(12)==0;k++)Thread.Sleep(100);
 if(bus.ReadInt32(12)!=1)throw new Exception("background guard IPC");
 bus.Write(56,1);bus.Write(0,2);Thread.Sleep(800);if(bus.ReadInt32(12)!=1||bus.ReadInt32(44)!=0)throw new Exception("pause IPC");
 bus.Write(64,0);bus.Write(8,0);bus.Write(4,0);bus.Write(28,0);bus.Write(32,0);bus.Write(36,0);
 bus.Write(56,0);Thread.Sleep(1100);if(bus.ReadInt32(12)!=2||bus.ReadInt32(44)!=1)throw new Exception("resume IPC");
 bus.Write(76,Environment.TickCount);bus.Write(72,3);Thread.Sleep(900);if(bus.ReadInt32(44)!=0||bus.ReadInt32(80)!=3)throw new Exception("safety pause");bus.Write(72,1);bus.Write(76,Environment.TickCount-9000);Thread.Sleep(900);if(bus.ReadInt32(80)!=3)throw new Exception("watchdog");bus.Write(72,0);bus.Write(56,1);Thread.Sleep(900);if(bus.ReadInt32(12)!=1||bus.ReadInt32(44)!=0)throw new Exception("re-pause IPC");
 StopGuard();if(guardLine.Text.Contains("无法"))throw new Exception("worker stop");
 File.WriteAllText("verification.txt",report+"\nCPU sampling, IPC pause/resume, log PID mapping, partial capture reset, custom rate preservation and AB segmentation OK\nTray hide, restore, taskbar, 9 pages, 1 window, search, presets, 22 controls, capture restore, IPC and FPS parser OK\n");
 ProfileChecks();var oldFolder=Engine.folder;var oldDir=Gifts.dir;var oldFile=Gifts.file;try{TestCopies();}finally{Engine.folder=oldFolder;Gifts.dir=oldDir;Gifts.file=oldFile;}}
 void TestCopies(){ var temp=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Studio-"+Guid.NewGuid())).FullName;
 Directory.CreateDirectory(Path.Combine(temp,"Plugins"));var sources=Enumerable.Range(0,19).Select(i=>Engine.PathOf(i,Engine.State(i))).ToArray();Engine.folder=temp;
 for(int i=0;i<19;i++)File.Copy(sources[i],Engine.PathOf(i,true));
 bool rolled=false;
 try{Engine.Change(new string('0',19),8);}catch{rolled=true;}
 if(!rolled||Enumerable.Range(0,19).Any(i=>!Engine.State(i)))throw new Exception("rollback");
 if(Engine.Change(new string('0',19),-1)!=19||Engine.Change(new string('1',19),-1)!=19)throw new Exception("restore");
 for(int i=0;i<19;i++){if(!Engine.State(i))throw new Exception("hash");File.Delete(Engine.PathOf(i,true));}
 Directory.Delete(Engine.vault);Directory.Delete(Path.Combine(temp,"Plugins"));
 string copy=Path.Combine(temp,"lab.json");File.Copy(lab,copy);
 var orig=File.ReadAllBytes(copy);var flags=Flags(Gifts.Read(orig));var inverse=flags.Select(x=>!x).ToArray();
 SaveLab(copy,flags,inverse,temp);SaveLab(copy,inverse,flags,temp);
 if(!orig.SequenceEqual(File.ReadAllBytes(copy)))throw new Exception("Lab rollback");
 File.AppendAllText("verification.txt","5 AI and highlight flags roundtrip OK\n");
 string msg=Path.Combine(temp,"settings.json");File.Copy(Gifts.file,msg);File.WriteAllLines(Path.Combine(temp,"changed.txt"),Gifts.groups[0]);Gifts.dir=temp;Gifts.file=msg;
 var bytes=File.ReadAllBytes(msg);
 Gifts.Apply(Gifts.groups[1],false,true);Gifts.Apply(Gifts.groups[1],true,true);
 if(!bytes.SequenceEqual(File.ReadAllBytes(msg))||File.ReadAllLines(Gifts.state).Length!=4)throw new Exception("gift rollback");
 foreach(var file in Directory.GetFiles(temp))File.Delete(file);Directory.Delete(temp);
 File.AppendAllText("verification.txt","22 controls, search, category, preset, reset, 19 plugin copies, forced rollback and independent message restore OK");}
}
