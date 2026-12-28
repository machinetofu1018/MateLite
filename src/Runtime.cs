using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
partial class Studio {
 static string runtimeDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MateLite");
 static string pendingFile=Path.Combine(runtimeDir,"pending-capture.txt"),resultFile=Path.Combine(runtimeDir,"capture-result.txt");
 static string Self{get{return Process.GetCurrentProcess().MainModule.FileName;}}
 static string QueueState(){try{if(File.Exists(pendingFile))return "等待退出 · "+File.ReadAllLines(pendingFile)[0]+" 帧";if(File.Exists(resultFile))return File.ReadAllText(resultFile);}catch{}return "未排队";}
 static void QueueRate(int rate){
 Directory.CreateDirectory(runtimeDir);
 var id=Guid.NewGuid().ToString("N");
 File.WriteAllLines(pendingFile,new[]{rate.ToString(),id,Capture.Snapshot()});
 try{Process.Start(Self,"waitcapture "+id);}catch{File.Delete(pendingFile);throw;}}
 static void CancelQueue(){if(File.Exists(pendingFile))File.Delete(pendingFile);Directory.CreateDirectory(runtimeDir);File.WriteAllText(resultFile,"已取消等待");}
 static int Worker(string id){
 int free=0;
 for(;;){
 Thread.Sleep(3000);if(!File.Exists(pendingFile))return 0;
 var data=File.ReadAllLines(pendingFile);if(data.Length!=3||data[1]!=id)return 0;
 try{Engine.Check();}catch{free=0;continue;}
 if(++free<2)continue;
 string result;
 try{if(Capture.Snapshot()!=data[2])throw new Exception("捕获来源已变化，请重新选择。");
 if(!File.Exists(pendingFile)||!File.ReadAllLines(pendingFile).SequenceEqual(data))return 0;
 Capture.Set(int.Parse(data[0]));result="已写入  "+DateTime.Now.ToString("MM-dd HH:mm")+"  ·  "+Capture.Status();}
 catch(Exception e){result="未写入  "+e.Message;}
 if(File.Exists(pendingFile)&&File.ReadAllLines(pendingFile).SequenceEqual(data)){File.WriteAllText(resultFile,result);File.Delete(pendingFile);}return 0;}}
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
 [DllImport("kernel32.dll")]static extern bool GetProcessInformation(IntPtr h,int type,ref Power state,int len);
 [DllImport("kernel32.dll")]static extern bool SetProcessInformation(IntPtr h,int type,ref Power state,int len);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool QueryFullProcessImageName(IntPtr h,int flags,StringBuilder name,ref int size);
 [DllImport("ntdll.dll")]static extern int NtQueryInformationProcess(IntPtr h,int c,IntPtr b,int size,out int n);
 [StructLayout(LayoutKind.Sequential)]struct Power{public uint Version,Mask,State;}
 static bool ForegroundGame(){
 int id;GetWindowThreadProcessId(GetForegroundWindow(),out id);
 return Scene.Game!=""&&NamedPid(Scene.Game,id);}
 static bool IsMate(Process p){
 var h=p.Handle;int n=1024;var name=new StringBuilder(n);
 if(!QueryFullProcessImageName(h,0,name,ref n)||!string.Equals(name.ToString(),Path.Combine(Engine.home,Engine.ver,"直播伴侣.exe"),StringComparison.OrdinalIgnoreCase))return false;
 return true;}
 static bool IsRenderer(Process p){
 if(!IsMate(p))return false;var h=p.Handle;
 var buf=Marshal.AllocHGlobal(65536);
 try{int len;if(NtQueryInformationProcess(h,60,buf,65536,out len)!=0)return false;
 var cmd=Marshal.PtrToStringUni(Marshal.ReadIntPtr(buf,8),(ushort)Marshal.ReadInt16(buf)/2);
 return cmd.Split(' ').Contains("--type=renderer");}finally{Marshal.FreeHGlobal(buf);}}
 class Adjusted{
 public bool hardware,mem;
 public Process proc;
 public bool Memory(bool on){
 if(on==mem)return true;
 uint v=0;if(!ReadPriority(proc.Handle,0,ref v,4))return false;
 if(v!=(on?5u:3u)){mem=false;return true;}
 v=on?3u:5u;if(!WritePriority(proc.Handle,0,ref v,4))return false;
 mem=on;return true;}public bool eco,low;Power saved;
 public void Enable(){
 if(proc.PriorityClass!=ProcessPriorityClass.Normal)return;
 proc.PriorityClass=ProcessPriorityClass.BelowNormal;low=true;
 try{saved=new Power{Version=1};
 if(GetProcessInformation(proc.Handle,4,ref saved,12)&&saved.Mask==0){
 var mode=new Power{Version=1,Mask=1,State=1};eco=SetProcessInformation(proc.Handle,4,ref mode,12);}}catch{}}
 public bool Reset(){
 try{if(proc.HasExited)return true;
 bool restored=!mem||Memory(false);proc.Refresh();if(low){if(proc.PriorityClass==ProcessPriorityClass.BelowNormal)proc.PriorityClass=ProcessPriorityClass.Normal;low=false;}
 if(eco){var now=new Power{Version=1};if(!GetProcessInformation(proc.Handle,4,ref now,12))return false;
 if(now.Mask==1&&now.State==1&&!SetProcessInformation(proc.Handle,4,ref saved,12))return false;eco=false;}
 return restored;}catch{return false;}}
 }
 [StructLayout(LayoutKind.Sequential)]struct Bounds{public int l,t,r,b;}
 [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Bounds b);
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr h,int command);
 [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);class Preview{public static bool Visible(IEnumerable<Process> processes){foreach(var p in processes)try{if(p.ProcessName!="直播伴侣")continue;var w=p.MainWindowHandle;Bounds b;if(w!=IntPtr.Zero&&IsWindowVisible(w)&&!IsIconic(w)&&GetWindowRect(w,out b)&&b.r-b.l>=800&&b.b-b.t>=480&&IsMate(p))return true;}catch{}return false;}
 IntPtr handle;int owner;bool attempted;
 public bool Hidden{get{return handle!=IntPtr.Zero&&IsIconic(handle);}}
 public void Update(bool active,IEnumerable<Process> processes){
 if(!active){if(!attempted&&handle==IntPtr.Zero)return;attempted=false;int pid;GetWindowThreadProcessId(handle,out pid);
 if(handle!=IntPtr.Zero&&owner==pid&&IsIconic(handle))ShowWindowAsync(handle,4);
 handle=IntPtr.Zero;return;}
 if(attempted){int current;GetWindowThreadProcessId(handle,out current);if(owner==current)return;attempted=false;}
 foreach(var proc in processes)try{
 if(proc.ProcessName!="直播伴侣")continue;
 var h=proc.MainWindowHandle;Bounds b;
 if(h==IntPtr.Zero||IsIconic(h)||!GetWindowRect(h,out b)||b.r-b.l<800||b.b-b.t<480||!IsMate(proc))continue;
 if(ShowWindowAsync(h,7)){owner=proc.Id;handle=h;attempted=true;return;}
 }catch{}
 }}
 [DllImport("kernel32.dll",EntryPoint="GetProcessInformation")]static extern bool ReadPriority(IntPtr h,int type,ref uint v,int len);
 [DllImport("kernel32.dll",EntryPoint="SetProcessInformation")]static extern bool WritePriority(IntPtr h,int type,ref uint v,int len);
 [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx([In,Out]ulong[] data);
 static int FreeMB(){var d=new ulong[8];d[0]=64;return GlobalMemoryStatusEx(d)?(int)(d[2]>>20):-1;}
 static bool Hardware(Process p){
 int n=1024;var name=new StringBuilder(n);
 if(!QueryFullProcessImageName(p.Handle,0,name,ref n))return false;
 return new[]{Engine.lib+@"\GPU_Detect.exe",Engine.lib+@"\RemoteSystemStatisticHost.exe",Engine.home+Engine.ver+@"\resources\app\app.content\node_modules\@byted\electron-systeminfo\exe\bin\x64\systeminfo.exe"}.Contains(name.ToString(),StringComparer.OrdinalIgnoreCase);}
 static bool UsingMate(){int id;GetWindowThreadProcessId(GetForegroundWindow(),out id);
 return id==0||NamedPid("直播伴侣",id,true);}
 static bool Pressure(int free,bool current){return free>=0&&free<(current?4096:2048);}
 static int GuardWorker(int pid,string token){
 using(var parent=Process.GetProcessById(pid))
 using(var memory=System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting("Local\\"+token))
 using(var bus=memory.CreateViewAccessor()){
 var web=new WebThreads();var preview=new Preview();var changed=new Dictionary<int,Adjusted>();
 var timer=new Stopwatch();int lastGate=0,lastStage=0;bool pressure=false;long scan=0;int faults=0;
 Action<bool> update=delegate(bool active){
 if(active)timer.Start();else{timer.Reset();scan=0;faults=0;}
 int free=FreeMB();bool was=pressure;pressure=active&&bus.ReadInt32(32)==1&&Pressure(free,pressure);
 bool ready=active&&timer.Elapsed.TotalSeconds>=bus.ReadInt32(36);
 int gate=bus.ReadInt32(72);if(gate!=0&&unchecked((uint)(Environment.TickCount-bus.ReadInt32(76)))>8500)gate=3;bool switching=lastGate!=gate;lastGate=gate;if(gate==3)ready=false;bool applyNow=ready&&gate!=1;bus.Write(80,gate);bus.Write(40,free);bus.Write(44,ready?1:0);
 int stage=bus.ReadInt32(84);if(unchecked((uint)(Environment.TickCount-bus.ReadInt32(76)))>8500)stage=0;bool hideNow=ready&&stage!=1&&bus.ReadInt32(4)==1;if(lastStage!=stage||!ready)bus.Write(88,0);if(lastStage!=stage){scan=0;lastStage=stage;}if(!hideNow)preview.Update(false,null);int errors=applyNow?0:web.Release(true);if(switching)scan=0;
 foreach(var kv in changed.ToArray())try{if(applyNow&&!kv.Value.proc.HasExited){
 if(!kv.Value.hardware&&!kv.Value.Memory(pressure))errors++;continue;}
 if(kv.Value.Reset()){kv.Value.proc.Dispose();changed.Remove(kv.Key);}else errors++;}catch{errors++;}
 if(ready&&(applyNow||bus.ReadInt32(4)==1)&&(timer.ElapsedMilliseconds>=scan||was!=pressure)){
 scan=timer.ElapsedMilliseconds+4800;faults=0;
 bool ui=bus.ReadInt32(8)==1,hwOn=bus.ReadInt32(28)==1,hide=hideNow;
 bool threadOn=bus.ReadInt32(64)==1;if(ui||hwOn||pressure||hide||threadOn||stage==1){
 var all=Process.GetProcesses();
 try{
 if(hide)preview.Update(true,all);if(stage==1)bus.Write(88,Preview.Visible(all)?1:0);if(applyNow){
 foreach(var proc in all)try{
 if(changed.ContainsKey(proc.Id))continue;
 string n=proc.ProcessName;bool hw=n!="直播伴侣";
 if(hw?(!hwOn||(n!="GPU_Detect"&&n!="RemoteSystemStatisticHost"&&n!="systeminfo")):(!ui&&!pressure&&!threadOn))continue;
 if(!(hw?Hardware(proc):IsRenderer(proc)))continue;
 var a=new Adjusted{proc=proc,hardware=hw};changed.Add(proc.Id,a);
 if(hw||ui)a.Enable();
 if(!hw&&!a.Memory(pressure))errors++;
 }catch{faults++;}
 if(threadOn)faults+=web.Scan(changed.Values);}}finally{foreach(var proc in all){Adjusted held;if(!changed.TryGetValue(proc.Id,out held)||held.proc!=proc)proc.Dispose();}}
 }}
 bus.Write(68,web.Count);bus.Write(60,preview.Hidden?1:0);
 bus.Write(48,changed.Values.Count(x=>x.mem));bus.Write(52,changed.Values.Count(x=>x.hardware&&x.low));
 bus.Write(16,changed.Values.Count(x=>x.low));bus.Write(20,changed.Values.Count(x=>x.eco));bus.Write(24,errors+faults);bus.Write(12,active?2:1);};
 try{while(!parent.HasExited&&bus.ReadInt32(0)!=0){
 bool active=bus.ReadInt32(56)==0&&(bus.ReadInt32(0)==2?!UsingMate():ForegroundGame());update(active);
 if(bus.ReadInt32(0)!=0)Thread.Sleep(650);
 }}finally{for(int i=0;i<5;i++){update(false);if(changed.Count==0&&web.Count==0)break;Thread.Sleep(250);}}
 return changed.Count==0&&web.Count==0?0:2;}}
 static string VerifyGuard(){
 using(var proc=Process.Start(Self,"samplechild")){
 try{proc.PriorityClass=ProcessPriorityClass.Normal;var a=new Adjusted{proc=proc};a.Enable();proc.Refresh();
 if(!a.low||proc.PriorityClass!=ProcessPriorityClass.BelowNormal)throw new Exception("priority");
 if(!a.Memory(true)||!a.mem||!Pressure(1800,false)||Pressure(3000,false)||!Pressure(3000,true)||Pressure(4200,true))throw new Exception("memory priority");
 bool eco=a.eco;if(!a.Reset())throw new Exception("reset");proc.Refresh();
 if(proc.PriorityClass!=ProcessPriorityClass.Normal)throw new Exception("restore");
 var now=new Power{Version=1};if(eco&&(!GetProcessInformation(proc.Handle,4,ref now,12)||now.Mask!=0))throw new Exception("eco restore");
 uint m=0;if(!ReadPriority(proc.Handle,0,ref m,4)||m!=5)throw new Exception("memory restore");
 return "memory 5/3/5 OK, guard restore OK eco="+eco;
 }finally{if(!proc.HasExited)proc.Kill();}}}
}
