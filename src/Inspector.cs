using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
partial class Studio{
 class TraceInfo{
 public string game="—",model="—",date="未找到捕获记录",warning="";
 public static TraceInfo Read(TextReader r){
 var info=new TraceInfo();var targets=new Dictionary<string,string>();
 string line;
 while((line=r.ReadLine())!=null){
 if(!line.Contains("[MSGameCapture]"))continue;
 var time=Regex.Match(line,@"(\d{4})-(\d\d-\d\d)/(\d\d:\d\d:\d\d)");
 if(!time.Success)continue;
 var stamp=time.Groups[2].Value+" "+time.Groups[3].Value;
 var select=Regex.Match(line,@"\] (?:Select|GetWindow ret 1, target)\(.*?,([^,]+?)\),.*?pid: (\d+)",RegexOptions.IgnoreCase);
 if(select.Success){targets[select.Groups[2].Value]=select.Groups[1].Value;continue;}
 var start=Regex.Match(line,@"StartIpc, target pid: (\d+), fps: (\d+)");
 string name;
 if(start.Success&&targets.TryGetValue(start.Groups[1].Value,out name)){
 string value=start.Groups[2].Value+" FPS";
 if(name.Equals(Scene.Exe,StringComparison.OrdinalIgnoreCase))info.game=value;
 else if(Scene.Model&&name.Equals("VTube Studio.exe",StringComparison.OrdinalIgnoreCase))info.model=value;
 else continue;info.date=stamp;}
 if(line.Contains("Failed to capture game")&&line.Contains(Scene.Exe))info.warning=stamp+"  目标游戏捕获超时，请确认游戏画面持续更新。";
 }return info;}
 public static TraceInfo Latest(){
 var dir=new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"webcast_mate\logs"));
 var f=dir.GetFiles("*.txt").Where(x=>Regex.IsMatch(x.Name,@"^\d+_\d+_\d+-\d{4}[-\d]+\.txt$")).OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();
 if(f==null)return new TraceInfo();
 using(var fs=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
 if(fs.Length>8388608)fs.Position=fs.Length-8388608;
 using(var r=new StreamReader(fs))return Read(r);}}
 public string Text(){return date+"     /     "+Scene.Name+"  "+game+(Scene.Model?"     ·     Live2D  "+model:"")+(warning.Length>0?"\n"+warning:"");}
 }
 Button launchPlan;
 void Launch(bool tune){
 Engine.Check();
 var path=Path.Combine(Engine.home,"直播伴侣 Launcher.exe");
 if(!File.Exists(path))throw new Exception("未找到伴侣启动程序。");
 bool started=false,wrote=false;
 try{
 RequireIdle();if(tune){if(Scene.Game==""&&always.IsChecked!=true)throw new Exception("请先在运行总览选择游戏。");if(Baseline)throw new Exception("原始对照请使用普通启动。");
 if(!Engine.Current())throw new Exception("版本已变更，请使用普通启动并检查适配。");
 if(File.Exists(pendingFile))throw new Exception("有待写入的方案，请先在捕获页检查。");
 if(!guardBtn.IsEnabled)throw new Exception("请等待实测结束。");
 if(!Policies.Where((x,i)=>i!=2&&i!=5).Any(x=>x.IsChecked==true))throw new Exception("请先选择后台策略。");
 string snapshot=Capture.Optional();
 bool aligned=snapshot=="skip"||!Capture.Output60()||snapshot==Capture.TargetRates(snapshot,60)||snapshot==Capture.TargetRates(snapshot,30);
 string description=aligned?"保留当前捕获设置。":"备份并将当前匹配的游戏及可选模型捕获设置至 60 FPS。可在捕获页还原。";
 if(MessageBox.Show(this,description+"\n\n"+(always.IsChecked==true?"伴侣处于后台":"目标游戏位于前台")+(delayed.IsChecked==true?"约 5 秒后":"时")+"启用\n"+string.Join("、",Policies.Where((x,i)=>i!=2&&i!=5&&x.IsChecked==true).Select(c=>c.Content.ToString()))+"\n\n不改插件、面捕或推流参数。只启动伴侣，不会开播。","优化启动",MessageBoxButton.OKCancel,MessageBoxImage.Information,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
 if(guard==null){StartGuard(true);started=true;}
 if(Capture.Optional()!=snapshot)throw new Exception("捕获来源已变化，请重新检查。");
 if(!aligned){
 Capture.Set(60);wrote=true;
 File.WriteAllText(resultFile,"优化启动已同步 "+DateTime.Now.ToString("MM-dd HH:mm"));RefreshHome();}
 if(guard==null||guard.HasExited)throw new Exception("降载进程未能启动。");}
 Engine.Check();using(var p=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){WorkingDirectory=Engine.home,UseShellExecute=true})){}
 }catch(Exception ex){if(started)StopGuard();throw new Exception(ex.Message+(wrote?"\n捕获设置已同步，可在捕获页还原。":""));}}
 TextBlock trail,route,mode;
 Button sync;
 Action refreshCapture;
 bool scanning;
 async void Scan(){
 if(scanning||trail==null)return;scanning=true;
 try{var t=await Task.Run(()=>TraceInfo.Latest());trail.Text=t.Text();}catch{trail.Text="无法读取本机伴侣日志。";}finally{scanning=false;}}
 void Route(){
 if(route==null)return;
 if(Baseline){route.Text=PlanTitle()+"    ·    捕获已锁定";route.Foreground=C(mint);sync.Content="返回方案对比";return;}
 string snap=Capture.Optional();
 if(snap=="skip"){route.Text=Scene.Game==""?"选择目标游戏后即可开始":"未匹配唯一捕获源，仍可记录与降载";route.Foreground=C(muted);sync.Content="查看捕获设置";return;}
 bool ready=snap==Capture.TargetRates(snap,60)||snap==Capture.TargetRates(snap,30);
 route.Text=Capture.Dual(snap)?"游戏与模型捕获":"游戏捕获 · "+Scene.Name;
 route.Foreground=C(mint);sync.Content=ready||!Capture.Output60()?"查看捕获设置":"同步 60 帧";}
 void Tune(){if(Baseline){Switch(6);return;}
 if(sync.Content.ToString()=="查看捕获设置"){Switch(1);return;}
 if(MessageBox.Show(this,"将当前选中的游戏与可选模型捕获记录统一为 60 FPS。\n保留游戏帧率和直播输出设置。可在「捕获与实测」还原。\n伴侣运行时将等待退出后再写入。","同步捕获设置",MessageBoxButton.OKCancel,MessageBoxImage.Information,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
 Switch(1);setRate(60);refreshCapture();}
 Action<int> setRate;
 Border Evidence(){
 var pane=new StackPanel();
 var line=new DockPanel();sync=B("查看捕获设置",lav,accent,Tune);Put(line,sync,Dock.Right);
 var scan=B("刷新检查",white,muted,delegate{RefreshHome();Scan();});scan.Margin=new Thickness(0,0,9,0);Put(line,scan,Dock.Right);
 route=T("",17,mint,true);line.Children.Add(route);pane.Children.Add(line);
 trail=T("正在读取最近一次捕获请求…",13,ink);trail.LineHeight=22;trail.Margin=new Thickness(0,3,0,0);pane.Children.Add(trail);
 var note=T("日志记录启动时的请求值，实际采集帧率可能不同。更改配置后需重启伴侣再核对。",12,muted);note.Margin=new Thickness(0,5,0,0);pane.Children.Add(note);
 var card=Box(pane,white,15,18,13);card.Margin=new Thickness(0,0,0,12);return card;}
}
