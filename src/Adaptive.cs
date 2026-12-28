using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.IO.MemoryMappedFiles;
using System.Text.RegularExpressions;
partial class Studio{
 static bool NamedPid(string name,int id,bool fail=false){
 try{var ps=Process.GetProcessesByName(name);try{return ps.Any(p=>p.Id==id);}finally{foreach(var p in ps)p.Dispose();}}catch{return fail;}}
 class Cost{
 double prev=-1,time,sum,max;int count;
 public double cpu=double.NaN,mb;
 public void Update(double now){
 using(var p=Process.GetCurrentProcess()){
 double t=p.TotalProcessorTime.TotalSeconds;mb=p.WorkingSet64/1048576.0;
 if(prev>=0&&now>prev){cpu=100*(t-time)/(now-prev)/Environment.ProcessorCount;max=Math.Max(cpu,max);sum+=cpu;count++;}
 time=t;prev=now;}}
 public string Text(){return count==0?"工具主进程采样不足":string.Format("工具主进程 CPU 采样均值 {0:F2}%  峰值 {1:F2}%  最近工作集 {2:F0} MB",sum/count,max,mb);}
 }
 class AutoLoad{
 int high,trigger;double lastHot=-100;bool on,fault;
 public int Step(double t,bool fg,double cpu,int slow,bool error){
 if(error)fault=true;if(fault)return 3;
 if(!fg){high=0;on=false;return 1;}
 if(cpu>=80||slow>=3){high++;lastHot=t;}else if(cpu<70&&slow==0)high=0;else high=0;
 if(!on&&high>=2){on=true;trigger++;}
 if(on&&t-lastHot>=12&&cpu<70&&slow==0)on=false;
 return on?2:1;}
 public string Detail(){return "动态降载触发 "+trigger+" 次"+(fault?"    发现采集、编码或调度错误，本轮停用降载。":"")+"    gate 0 常规 / 1 保留预览策略 / 2 选定降载 / 3 保护暂停";}
 }
 class StreamWatch{
 string path,partialLine="";long offset;DateTime nextScan;DateTime stamp;bool missing;
 public int ai,analysis,closed,timeouts,failures,opens;
 public string video="",aiTime="";bool incomplete;
 static FileInfo Latest(){
 var dir=new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"webcast_mate\logs"));
 return dir.GetFiles("*.txt").Where(f=>Regex.IsMatch(f.Name,@"^\d+_\d+_\d+-\d{4}[-\d]+\.txt$")).OrderByDescending(f=>f.LastWriteTimeUtc).FirstOrDefault();}
 public void Parse(string line){
 if(line.Length>4096)return;
 if(line.Contains("Failed to capture game")&&line.IndexOf(Scene.Exe,StringComparison.OrdinalIgnoreCase)>=0)timeouts++;
 if(!line.Contains("[MSVideoEncoder]"))return;
 if(line.Contains("[mediasdk-mate-ai-stream]")){
 if(line.Contains("Open(end")){ai++;aiTime=Regex.Match(line,@"timebase\[[\d/]+\]").Value;}
 if(line.Contains("Dispose(end"))closed++;return;}
 if(line.Contains("[FAKE_ANALYZE_STREAM]")){if(line.Contains("Open(end"))analysis++;return;}
 if(!Regex.IsMatch(line,@"\[MSVideoEncoder\]\[\d+\]"))return;
 if(line.Contains("Open(end")){opens++;video=string.Join("  ",Regex.Matches(line,@"(?:resolution|color space|video range|timebase|codec)\[[\w /.-]{1,40}\]").Cast<Match>().Select(m=>m.Value));}
 if(Regex.IsMatch(line,@"(?:encode failed|failed to encode|encoder error|device removed|device lost)",RegexOptions.IgnoreCase))failures++;}
 public void Begin(){try{var f=Latest();if(f!=null){path=f.FullName;offset=f.Length;stamp=f.LastWriteTime;}}catch{missing=true;}}
 public void Read(bool historical){
 try{FileInfo f;if(!historical&&path!=null&&DateTime.UtcNow<nextScan)f=new FileInfo(path);else{f=Latest();nextScan=DateTime.UtcNow.AddSeconds(10);}if(f==null){missing=true;return;}missing=false;
 if(f.FullName!=path||offset>f.Length){path=f.FullName;offset=0;partialLine="";}
 long n=f.Length;stamp=f.LastWriteTime;int cap=historical?4194304:262144;
 if(n-offset>cap){incomplete=true;offset=n-cap;partialLine="";}
 if(n==offset)return;
 using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
 fs.Position=offset;byte[] buf=new byte[n-offset];int got=fs.Read(buf,0,buf.Length);offset+=got;
 var lines=(partialLine+Encoding.UTF8.GetString(buf,0,got)).Split('\n');partialLine=lines.Last();
 if(partialLine.Length>4096)partialLine="";
 for(int i=0;i<lines.Length-1;i++)Parse(lines[i]);}
 }catch{missing=true;}}
 public string Describe(){return (missing||path==null?"日志不可用，以下事件可能缺失":stamp.ToString("MM-dd HH:mm:ss")+" 日志"+(incomplete?"（截取尾部）":""))+
 "    AI 流打开 "+ai+" / 释放 "+closed+" "+aiTime+"    分析流打开 "+analysis+"    游戏超时 "+timeouts+"    编码错误 "+failures+
 (video.Length==0?"":"\n主编码日志    "+video)+"\n仅统计所读日志事件。打开通道不等于持续推理，零事件也不证明模块停用。";}
 }
 bool useFeed=true,lightMode=true,adaptiveOn,previewTrial;
 int slowBurst;double trialTime,prevSample;volatile bool trialDone,safetyHold;
 int Manage(AutoLoad auto,StreamWatch log,MemoryMappedViewAccessor b,ResourcePoint p,string system){
 int burst=Interlocked.Exchange(ref slowBurst,0);
 log.Read(false);
 if(b==null){if(previewTrial)trialDone=true;return 0;}
 try{
 if((previewTrial||adaptiveOn)&&(log.failures>0||log.timeouts>0||b.ReadInt32(24)>0||b.ReadInt32(80)==3)){safetyHold=true;auto.Step(p.t,false,0,0,true);b.Write(76,Environment.TickCount);b.Write(72,3);return 3;}if(previewTrial){
 if(p.foreground&&prevSample>0)trialTime+=Math.Min(3.5,p.t-prevSample);prevSample=p.foreground?p.t:0;int phase=(int)(trialTime/20);p.stage=phase+1;trialDone=phase>=4;
 int setting=phase>=4?0:(phase==1||phase==2?2:1);
 if(setting==1&&b.ReadInt32(88)!=1)p.minimized=-1;b.Write(76,Environment.TickCount);b.Write(84,setting);return 0;}
 if(!adaptiveOn)return 0;
 double load; if(!double.TryParse(system.Split(',')[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out load))load=0;
 int gate=auto.Step(p.t,p.foreground,load,burst,log.failures>0||log.timeouts>0||b.ReadInt32(24)>0);
 b.Write(76,Environment.TickCount);b.Write(72,gate);return b.ReadInt32(80);
 }catch{return -1;}}
 void BeginOptions(){
 useFeed=passive.IsChecked!=true;lightMode=lite.IsChecked==true;adaptiveOn=adaptive.IsChecked==true;previewTrial=trial.IsChecked==true;
 if((previewTrial||adaptiveOn)&&(guard==null||guard.HasExited||bus==null))throw new Exception("请先在总览开启降载，或取消动态与预览实验。");
 if(previewTrial&&adaptiveOn)throw new Exception("请分开进行预览实验和动态降载。");
 if(previewTrial&&(minimize.IsChecked!=true||always.IsChecked==true))throw new Exception("预览实验需要启用自动收起，且仅限游戏 前台。");
 if(adaptiveOn&&!Policies.Where((x,i)=>i==0||i==3||i==4||i==6).Any(x=>x.IsChecked==true))throw new Exception("动态模式至少需要一项后台降载策略。");
 safetyHold=false;trialDone=false;trialTime=prevSample=0;slowBurst=0;}
 void EndOptions(){try{if(bus!=null){if(safetyHold||bus.ReadInt32(80)==3){StopGuard();liveNote.Text+="    保护触发，已请求停止降载，请核对总览。";}else{bus.Write(72,0);bus.Write(84,0);}}}catch{liveNote.Text+="    降载恢复未确认，请核对总览。";}adaptiveOn=previewTrial=false;}
 string OptionLabel(){return (useFeed?"自动识别帧数据":"仅系统负载")+"    "+(lightMode?"节能":"精细")+"    "+(adaptiveOn?"动态调度":previewTrial?"预览 ABBA":"固定策略");}
}
