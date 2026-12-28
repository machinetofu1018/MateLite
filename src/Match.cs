using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
partial class Studio{
 static string ProfileLabel(Setup s){
 return (s.Plugins.All(c=>c=='1')&&s.Messages.All(c=>c=='1')&&s.Lab.All(c=>c=='1')?"受管功能全开":"部分受管功能关闭")+"    ·    "+s.Describe();}
 static string sessions{get{return Scene.Scoped("Matches");}}
 CancellationTokenSource recording;
 TextBlock liveNote,sessionInfo,review,alphaText;Button startMatch;
 CheckBox threads;
 bool exitAfter;
 class FrameStats{
 readonly Dictionary<int,int> hist=new Dictionary<int,int>();
 public long us;public int n,slow,severe;
 public void Add(int x){int k;hist.TryGetValue(x,out k);hist[x]=k+1;n++;us+=x;if(x>8333)slow++;if(x>33333)severe++;}
 public double Low(double fraction){
 int take=(int)Math.Ceiling(fraction*n),left=take;long total=0;
 foreach(var item in hist.OrderByDescending(p=>p.Key)){int c=Math.Min(left,item.Value);total+=(long)c*item.Key;left-=c;if(left==0)break;}
 return total>0?1000000.0*take/total:0;}
 public string Summary(){
 if(n==0)return "无有效前台帧。请确认 RTSS 已启动并能读取目标游戏，然后切回游戏。";
 return string.Format("有效帧 {0:N0}   ·   {1:F1} 秒   ·   平均 {2:F1} FPS   ·   1% Low {3}   ·   0.1% Low {4}\n超过 8.33 ms 共 {5} 帧，超过 33.33 ms 共 {6} 帧。",n,us/1e6,n*1e6/us,n>=1000?Low(.01).ToString("F1"):"样本不足",n>=10000?Low(.001).ToString("F1"):"样本不足",slow,severe);}
 }
 class HotThreads{
 Dictionary<string,double> previous=new Dictionary<string,double>();double last;
 public string Sample(double now){
 var next=new Dictionary<string,double>();string top="";double peak=-1;
 foreach(string name in Scene.Model?new[]{"直播伴侣","MediaSDK_Server","VTube Studio","ExpressionApp"}:new[]{"直播伴侣","MediaSDK_Server"})
 foreach(var p in Process.GetProcessesByName(name))using(p)try{
 foreach(ProcessThread thread in p.Threads)using(thread)try{
 string key=name+"-"+p.Id+"-"+thread.Id;double seconds=thread.TotalProcessorTime.TotalSeconds,a;next[key]=seconds;
 if(previous.TryGetValue(key,out a)&&seconds>=a&&now>last){
 double pct=100*(seconds-a)/(now-last);if(pct>peak){peak=pct;top=key;}}
 }catch{}}catch{}
 previous=next;last=now;return peak<0?"":top+" "+peak.ToString("F1",CultureInfo.InvariantCulture)+"%";}
 }
 static string F(double d){return double.IsNaN(d)?"":d.ToString("F3",CultureInfo.InvariantCulture);}
 class ResourcePoint{public double t;public string row;public int minimized=-1,stage;public double cpu=-1,gpu=-1,encode=-1,mate=-1,model=-1,three=-1;public bool foreground;}
 static string ResourceHeader(){
 return "seconds,foreground,guardReady,lowered,previewHidden,adjustedThreads,gate,previewStage,toolCpu,toolMB,freeMB,systemCpu,gpuTotal,gpuEncoder,gpuTempC,gpuClockMHz,gpuUsedMB,hotThreadPercentOneCore,"+string.Join(",",Meter.names.SelectMany(x=>new[]{"cpu","3d","copy","encode","workingMB"}.Select(y=>x+"_"+y)));}
 static int FrontId(){int pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);return pid;}
 List<ResourcePoint> TrackResources(int pid,string dir,Stopwatch sw,bool detailed,CancellationToken token){
 int interval=lightMode?2000:1000;var list=new List<ResourcePoint>();var meter=new Meter();var hot=new HotThreads();var global=new GeneralLoad();var cost=new Cost();var auto=new AutoLoad();var watch=new StreamWatch();watch.Begin();
 using(var w=new StreamWriter(Path.Combine(dir,"负载.csv"),false,Encoding.UTF8)){
 w.WriteLine(ResourceHeader());w.AutoFlush=true;
 while(!token.IsCancellationRequested){
 long started=sw.ElapsedMilliseconds;var r=meter.Read();var p=new ResourcePoint{t=sw.Elapsed.TotalSeconds,foreground=FrontId()==pid};
 string policy="0,0,0,0";var b=bus;
 if(b!=null)try{policy=b.ReadInt32(44)+","+b.ReadInt32(16)+","+b.ReadInt32(60)+","+b.ReadInt32(68);}catch{policy=",,,";}
 if(b!=null&&policy!=",,,")p.minimized=policy.Split(',')[2]=="1"?1:0;string system=global.Read(gpu);var sys=system.Split(',');p.cpu=Number(sys[0]);p.gpu=Number(sys[1]);p.encode=Number(sys[2]);cost.Update(p.t);if(cost.cpu>1.0||sw.ElapsedMilliseconds-started>120||FreeMB()<1536)interval=3000;var gate=Manage(auto,watch,b,p,system);var line=new StringBuilder(F(p.t)+","+(p.foreground?1:0)+","+policy+","+gate+","+p.stage+","+F(cost.cpu)+","+F(cost.mb)+","+FreeMB()+","+system+","+GpuFields(gpu)+","+(detailed&&interval<3000?hot.Sample(p.t):""));
 for(int i=0;i<Meter.names.Length;i++)for(int j=0;j<5;j++)
 line.Append(",").Append(r[i,0]<0||double.IsNaN(r[i,0])&&!(i==3&&list.Count>0&&j>0&&j<4)||j>0&&j<4&&!meter.gpu?"":F(r[i,j]));
 if(r[0,0]>=0||r[1,0]>=0){p.mate=(r[0,0]>=0?r[0,0]:0)+(r[1,0]>=0?r[1,0]:0);if(meter.gpu&&list.Count>0)p.three=r[0,1]+r[1,1];}
 if(Scene.Model&&(r[2,0]>=0||r[4,0]>=0))p.model=(r[2,0]>=0?r[2,0]:0)+(r[4,0]>=0?r[4,0]:0);
 p.row=line.ToString();list.Add(p);w.WriteLine(p.row);
 token.WaitHandle.WaitOne(interval);}File.WriteAllText(Path.Combine(dir,"采样说明.txt"),cost.Text()+"\n末次采样间隔 "+interval+" ms\n"+auto.Detail()+"\n"+watch.Describe());
 }return list;}
 static string AvgLoad(IEnumerable<ResourcePoint> group,Func<ResourcePoint,double> selector){
 var a=group.Select(selector).Where(x=>x>=0).ToArray();return a.Length==0?"—":a.Average().ToString("F1")+"%";}
 static string Events(string dir,Dictionary<int,int> worst,List<ResourcePoint> points){
 var peaks=new List<KeyValuePair<int,int>>();
 foreach(var e in worst.OrderByDescending(k=>k.Value)){if(peaks.All(k=>Math.Abs(k.Key-e.Key)>6))peaks.Add(e);if(peaks.Count==12)break;}
 using(var w=new StreamWriter(Path.Combine(dir,"卡顿现场.csv"),false,Encoding.UTF8)){
 w.WriteLine("peakSecond,peakMs,"+ResourceHeader());
 foreach(var e in peaks)foreach(var p in points.Where(p=>p.t>=e.Key-3&&p.t<e.Key+4))w.WriteLine(e.Key+","+F(e.Value/1000.0)+","+p.row);}
 if(peaks.Count==0)return "没有记录到超过 8.33 ms 的前台帧。";
 var fg=points.Where(p=>p.foreground).ToList();var near=fg.Where(p=>peaks.Any(k=>p.t>=k.Key-1&&p.t<k.Key+2)).ToList();
 var rest=fg.Where(p=>!worst.ContainsKey((int)p.t)&&!near.Contains(p)).ToList();
 Func<List<ResourcePoint>,string> desc=x=>AvgLoad(x,p=>p.mate)+"  /  "+AvgLoad(x,p=>p.three)+(Scene.Model?"  /  "+AvgLoad(x,p=>p.model):"");
 return "最长帧    "+string.Join("     ",peaks.Take(4).Select(x=>"第 "+x.Key+" 秒  "+(x.Value/1000.0).ToString("F1")+" ms"))+
 "\n伴侣 CPU  /  伴侣 3D"+(Scene.Model?"  /  VTS 与面捕 CPU":"")+"（近似时间对齐）\n慢帧附近 "+near.Count+" 个点    "+desc(near)+"     其余无慢帧时段 "+rest.Count+" 个点    "+desc(rest)+"\n最多保留 12 个独立峰值前后 3 秒的负载。相关性不能确定卡顿原因。";}

 static string LoadChange(List<ResourcePoint> first,List<ResourcePoint> second){
 Func<Func<ResourcePoint,double>,string> delta=f=>{
 var a=first.Where(x=>x.foreground&&f(x)>=0).Select(f).ToArray();var b=second.Where(x=>x.foreground&&f(x)>=0).Select(f).ToArray();
 return a.Length<3||b.Length<3?"—":(b.Average()-a.Average()).ToString("+0.0;-0.0;0");};
 return "开启后变化（百分点）   伴侣 CPU "+delta(x=>x.mate)+"   系统 CPU "+delta(x=>x.cpu)+"   GPU "+delta(x=>x.gpu)+"   编码 "+delta(x=>x.encode);}
 static string SystemSummary(List<ResourcePoint> all){
 var fg=all.Where(x=>x.foreground).ToList();if(fg.Count==0)return "未采到目标游戏前台负载，不能用于对比。";
 return "前台 "+fg.Count+" 个采样点    CPU "+AvgLoad(fg,x=>x.cpu)+"    GPU "+AvgLoad(fg,x=>x.gpu)+"    编码 "+AvgLoad(fg,x=>x.encode)+"    伴侣 CPU "+AvgLoad(fg,x=>x.mate)+(Scene.Model?"    模型与面捕 CPU "+AvgLoad(fg,x=>x.model):"");}
 string CaptureMatch(Process game,string dir,bool detailed,CancellationToken stop){
 int pid=game.Id;var sw=Stopwatch.StartNew();var score=new FrameStats();var worst=new Dictionary<int,int>();
 string reason="手动结束",warn="";int skipped=0;double excluded=0,previous=0,validTime=0;bool allow=false;
 List<ResourcePoint> points=new List<ResourcePoint>();
 using(var scope=CancellationTokenSource.CreateLinkedTokenSource(stop))
 using(var feed=new Frames(pid))
 using(var csv=new StreamWriter(Path.Combine(dir,"逐帧.csv"),false,Encoding.UTF8,32768)){
 csv.WriteLine("seconds,ms,foregroundValid");
 feed.StreamFrame=(us,t)=>{
 csv.WriteLine(t.ToString("F6",CultureInfo.InvariantCulture)+","+F(us/1000.0)+","+(allow?1:0));if(!allow){skipped++;return;}
 score.Add(us);int s=Math.Max(0,(int)t),old;
 if(us>8333)Interlocked.Increment(ref slowBurst);if(us>8333&&(!worst.TryGetValue(s,out old)||us>old))worst[s]=us;};
 var reader=Task.Run(()=>TrackResources(pid,dir,sw,detailed,scope.Token));
 try{
 double goodSince=double.PositiveInfinity,update=0,nextDiskCheck=30;bool was=false;double presence=2;
 while(!stop.IsCancellationRequested){
 double now=sw.Elapsed.TotalSeconds;if(previewTrial&&safetyHold){reason="保护触发，预览实验中止";break;}if(previewTrial&&trialDone){reason="预览实验完成";break;}if(now>=14400){reason="达到 4 小时上限";break;}
 if(now>=presence&&!NamedPid(Scene.Game,pid)){reason="游戏退出";break;}
 if(now>=presence)presence=now+2;bool fg=FrontId()==pid;if(fg&&!was)goodSince=now;
 allow=fg&&was&&previous-goodSince>=1;was=fg;
 if(allow)validTime+=now-previous;else excluded+=now-previous;previous=now;
 if(useFeed){feed.Poll(now);feed.Rates.Clear();}else feed.State="仅系统负载 · 未读取 RTSS";
 if(now>=update){if(reader.IsFaulted&&(previewTrial||adaptiveOn)){safetyHold=true;reason="采样异常，已中止实验";break;}if(now>=nextDiskCheck){nextDiskCheck=now+30;if(new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace<134217728){reason="磁盘空间不足";break;}}
 csv.Flush();update=now+1;
 string msg=(safetyHold?"保护暂停   ":previewTrial?"预览实验 "+Math.Min(4,(int)(trialTime/20)+1)+"/4   ":adaptiveOn?"动态模式   ":"")+sw.Elapsed.ToString(@"hh\:mm\:ss")+"     "+(allow?"前台记录中":"等待切回游戏或预热")+"    ·    "+feed.State+"    ·    慢帧 "+score.slow+(reader.IsFaulted?"    负载不可用":"");
 Dispatcher.BeginInvoke(new Action(()=>{if(recording!=null&&!recording.IsCancellationRequested&&IsVisible)liveNote.Text=msg;}));}
 stop.WaitHandle.WaitOne(useFeed&&feed.State.IndexOf("未检测到 RTSS",StringComparison.Ordinal)<0?250:750);}
 }finally{scope.Cancel();try{points=reader.GetAwaiter().GetResult();}catch(Exception e){warn="\n负载采集失败  "+e.Message;}}
 return reason+"    ·    "+sw.Elapsed.ToString(@"hh\:mm\:ss")+"    ·    排除后台与预热 "+excluded.ToString("F1")+" 秒 / "+skipped+" 帧\n"+
 SystemSummary(points)+"\n"+(useFeed&&score.n>0?score.Summary():"本次仅有负载数据，未统计游戏帧率。")+"\n"+(score.n==0?feed.State:Events(dir,worst,points))+PreviewEvidence(points)+
 "\nRTSS 重同步 "+feed.Resets+" 次    ·    前台计时 "+validTime.ToString("F1")+" 秒"+
 (useFeed&&score.n>0&&Math.Abs(validTime-score.us/1e6)>Math.Max(2,validTime*.05)?"    帧覆盖异常，仅供排查":"")+warn;}
 }
 async void ToggleMatch(){
 if(recording!=null){recording.Cancel();startMatch.IsEnabled=false;liveNote.Text="正在保存报告…";return;}
 try{
 if(!guardBtn.IsEnabled)throw new Exception("请先结束短测。");
 if(new DriveInfo(Path.GetPathRoot(sessions)).AvailableFreeSpace<536870912)throw new Exception("磁盘可用空间不足 512 MB。");
 using(var game=GameProcess()){
 if(File.Exists(pendingFile))throw new Exception("存在等待写入的捕获配置，请先完成或取消排队。");BeginOptions();string dir=Directory.CreateDirectory(Path.Combine(sessions,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"))).FullName;
 string stamp=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+ "    "+Scene.Title+" PID "+game.Id+"\n";
 string context=stamp+OptionLabel()+"\n"+Audit()+"\n"+(Scene.Model?SafeRead(AlphaStatus):"")+"\n"+SafeRead(SceneSummary)+"\n"+SafeRead(()=>TraceInfo.Latest().Text());
 File.WriteAllText(Path.Combine(dir,"开始配置.txt"),context);
 bool detailed=threads.IsChecked==true;recording=new CancellationTokenSource();threads.IsEnabled=false;OptionsEnabled(false);
 startMatch.Content="结束并保存";navText[7].Text="实战记录中";liveNote.Text=useFeed?"正在连接 RTSS…":"正在启动纯系统采样…";
 try{
 string result=await Task.Run(()=>CaptureMatch(game,dir,detailed,recording.Token));
 result+="\n"+At(Path.Combine(dir,"采样说明.txt")); File.WriteAllText(Path.Combine(dir,"报告.txt"),stamp+result+"\n\n开始配置\n"+context+"\n\n结束配置\n"+Audit());
 liveNote.Text="已保存   ·   "+Path.GetFileName(dir);
 }finally{EndOptions();recording.Dispose();recording=null;threads.IsEnabled=true;OptionsEnabled(true);startMatch.Content="开始整局记录";navText[7].Text=pageNames[7];startMatch.IsEnabled=true;ReviewMatch();}
 }
 }catch(Exception e){liveNote.Text="未完成    "+e.Message;}
 if(exitAfter)Close();}
 
 string Audit(){
 return SafeRead(()=>{var s=Snapshot();string state=PlanTitle();
 if(Baseline){var target=LoadSetup(marker);state+=Same(s,target)&&(!s.Running||TunedPlan)?" · 与保存对照一致":" · 有偏差，请复核";}
 return state+"    /    "+(s.Running?"降载运行中":"降载关闭")+(backgroundThreads.IsChecked==true?"    /    已选线程策略":"")+"\n"+ProfileLabel(s)+"\n"+CaptureInfo();});}
 void ReviewMatch(){
 if(recording!=null)return;sessionInfo.Text=Audit();if(Scene.Model&&alphaText!=null)alphaText.Text=SafeRead(AlphaStatus);
 review.Text=SafeRead(()=>{string f=Directory.Exists(sessions)?Directory.GetDirectories(sessions).OrderByDescending(x=>x).FirstOrDefault():null;
 return f==null?"还没有实战记录。":File.Exists(Path.Combine(f,"报告.txt"))?string.Join("\n",At(Path.Combine(f,"报告.txt")).Split(new[]{"\n\n"},StringSplitOptions.None).Take(1)):"最近一次记录尚未生成报告，可打开目录查看已写入的 CSV。";});}
 StackPanel MatchPage(){
 var panel=new StackPanel{Margin=new Thickness(28,4,28,22)};
 var titleRow=new DockPanel();Put(titleRow,B("打开记录目录",white,ink,()=>Process.Start(Directory.CreateDirectory(sessions).FullName)),Dock.Right);
 titleRow.Children.Add(T("实战诊断",25,ink,true));panel.Children.Add(titleRow);
 Func<string,string,StackPanel> card=(label,color)=>{var inner=new StackPanel();inner.Children.Add(T(label,16,color==dark?mint:ink,true));var box=Box(inner,color,14,18,15);box.Margin=new Thickness(0,13,0,0);panel.Children.Add(box);return inner;};
 Func<StackPanel,string,string,TextBlock> line=(p,s,color)=>{var t=T(s,13,color);t.LineHeight=22;t.Margin=new Thickness(0,6,0,4);p.Children.Add(t);return t;};
 var hero=card(Scene.Title+"    /    整局记录",lav);var row=new DockPanel();hero.Children.Add(row);
 startMatch=B("开始整局记录",accent,white,ToggleMatch);Put(row,startMatch,Dock.Right);liveNote=T("启动目标游戏后开始 · 自动选择采样方式",16,ink,true);row.Children.Add(liveNote);
 line(hero,"切回游戏后预热 1 秒。切出期间不计入成绩，游戏退出或满 4 小时自动保存。无 RTSS 时仅记录负载。",muted);
 threads=Choice("附加热点线程记录（增加采样开销）",false);hero.Children.Add(threads);
 review=line(card("最近一局",white),"",ink);
 var current=card("配置核对    /    不代表组件已加载",white);sessionInfo=line(current,"",ink);
 if(Scene.Model){var alpha=card("透明通道    /    VTube Studio",white);alphaText=line(alpha,"",muted);
 var actions=new WrapPanel{Margin=new Thickness(0,8,0,0)};alpha.Children.Add(actions);
 actions.Children.Add(B("重新检查",lav,mint,ReviewMatch));actions.Children.Add(B("设置透明黑",accent,white,()=>ChangeAlpha(false)));actions.Children.Add(B("撤销背景修改",lav,mint,()=>ChangeAlpha(true)));
 foreach(Button a in actions.Children)a.Margin=new Thickness(0,0,10,0);}Closing+=(s,e)=>{if(recording!=null){e.Cancel=true;exitAfter=true;recording.Cancel();}};
 return panel;}
}
