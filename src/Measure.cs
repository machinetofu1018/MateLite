using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Globalization;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;
partial class Studio{
 static string lastResult{get{return Path.Combine(reports,"最近一次.txt");}}
 static string At(string path){return File.Exists(path)?File.ReadAllText(path):"";}
 static List<Tuple<double,double>> Hml(DateTime since,int length){
 var rates=new List<Tuple<double,double>>();
 string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"HardwareMonitoring.hml");
 if(!File.Exists(path))return rates;
 using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
 using(var reader=new StreamReader(stream)){
 int field=-1;string line;
 while((line=reader.ReadLine())!=null){
 if(line.StartsWith("02,")){field=Array.FindIndex(line.Split(','),x=>x.Trim()=="Framerate");continue;}
 if(field<2||!line.StartsWith("80,")||line.Length<24)continue;
 DateTime dt;if(!DateTime.TryParseExact(line.Substring(3,19),"dd-MM-yyyy HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out dt))continue;
 double sec=(dt-since).TotalSeconds;if(sec<0||sec>=length)continue;
 var cols=line.Split(',');if(cols.Length<=field)continue;
 double fps=Number(cols[field].Trim());if(fps>0)rates.Add(Tuple.Create(sec,fps));}
 }}return rates;}
 static string Sampled(List<Tuple<double,double>> data,int start,int duration=30){
 var a=data.Where(x=>x.Item1>=start+1&&x.Item1<start+duration-1).ToList();
 if(a.Count<duration*.6||a.Last().Item1-a.First().Item1<duration-7)return null;
 var val=a.Select(x=>x.Item2).OrderBy(x=>x).ToArray();
 return string.Format("平均 {0:F1} FPS    采样 P5 {1:F1} FPS    共 {2} 次",val.Average(),val[val.Length/20],val.Length);}
 static string Score(Frames feed,DateTime begin,bool auto,string folder,bool routeRun=false){
 var lines=feed.Data.ToArray();File.WriteAllLines(Path.Combine(folder,"逐帧.csv"),lines);
 
 try{return "RTSS 逐帧数据\n"+(auto?CompareAuto(lines):Parse(Segment(lines,routeRun?10:8,routeRun?60:30),routeRun?54000:24000));}
 catch(Exception){ }
 foreach(string source in new[]{"RTSS 周期","小飞机 HML（无法核实进程）"}){
 List<Tuple<double,double>> set;try{set=source=="RTSS 周期"?feed.Rates:Hml(begin,auto?85:routeRun?70:38);}catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
 File.WriteAllLines(Path.Combine(folder,source.Substring(0,3)+"采样.csv"),new[]{"seconds,fps"}.Concat(set.Select(x=>string.Format(CultureInfo.InvariantCulture,"{0:F3},{1:F3}",x.Item1,x.Item2))));
 var a=Sampled(set,auto||routeRun?10:8,routeRun?60:30);var b=auto?Sampled(set,53):"";
 if(a!=null&&b!=null)return source+" · 仅有采样值，无法计算 1% Low\n"+(auto?"关闭调度    "+a+"\n开启调度    "+b:a);}
 return "系统负载报告 · 没有足够的帧数据，不计算 FPS 或低帧。";}
 static void StoreResult(string folder,string result){
 var value=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"    "+Path.GetFileName(folder)+"\n"+result;
 File.WriteAllText(Path.Combine(folder,"结果.txt"),value);File.WriteAllText(lastResult,value);}
 async Task Measure(TextBlock output,string label){
 bool routeRun=label==RunA||label==RunB,auto=label==null;int length=auto?85:routeRun?70:38;
 if(recording!=null)throw new Exception("请先结束实战记录。");bool systemOnly=passive.IsChecked==true;if(auto&&Baseline&&!TunedPlan)throw new Exception("当前为 A 原始对照。请在「方案对比」中记录 A 跑动，85 秒测试需先恢复 B。");
 if(!guardBtn.IsEnabled)throw new Exception("已有一轮测量正在进行。");if(File.Exists(pendingFile))throw new Exception("存在等待写入的捕获配置，请先完成或取消排队。");
 Directory.CreateDirectory(reports);string folder=Directory.CreateDirectory(Path.Combine(reports,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+(label??"同局"))).FullName;
 var bridge=bus;var phases=new[]{new Meter(),new Meter()};var system=new GeneralLoad();var loads=new[]{new List<ResourcePoint>(),new List<ResourcePoint>()};system.Read(gpu);
 const string header="seconds,phase,foreground,active,lowered,mem,minimized,errors,frames";
 string context="";bool paused=false;
 try{
 using(var game=GameProcess()){if(auto&&!Gifts.Busy())throw new Exception("请先打开直播伴侣。");
 if(auto&&guard==null){
 if(MessageBox.Show(this,"降载尚未开启。是否按当前策略开启降载并立即开始 85 秒测试？授权后 10 秒内切回游戏。","同局测试",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)throw new Exception("已取消。");
 ToggleGuard();bridge=bus;}
 if(auto&&(guard==null||guard.HasExited))throw new Exception("无法启动降载，请检查当前策略和权限。");
 using(var feed=new Frames(game.Id)){
 context=(routeRun?DateTime.Now.ToString("MM-dd HH:mm")+"    "+Snapshot().Describe()+"\n":"")+Scene.Title+" PID "+game.Id+"    "+CaptureInfo()+"\n"+(bridge==null?"调度关闭":string.Join(" · ",Policies.Where(c=>c.IsChecked==true).Select(c=>c.Content.ToString())));
 StoreResult(folder,"已开始采集。若长时间停留在此状态，表示上次测试中断。\n"+context);
 guardBtn.IsEnabled=power.IsEnabled=false;
 if(auto){bridge.Write(56,1);paused=true;}
 DateTime begin=DateTime.Now;var sw=Stopwatch.StartNew();double lastSample=-5,switchTime=0,lastRefresh=-1,nextPresence=2;
 int checks=0,first=0,hits=0,away=0,errors=0,baseline=0;
 using(var log=new StreamWriter(Path.Combine(folder,"状态.csv")){AutoFlush=true}){
 log.WriteLine(header);
 while(true){
 if(closingShort)throw new Exception("退出前结束了本次短测。");double sec=sw.Elapsed.TotalSeconds;
 if(sec>=nextPresence&&!NamedPid(Scene.Game,game.Id))throw new Exception("游戏已退出。");
 if(sec>=nextPresence)nextPresence=sec+2;if(!systemOnly)feed.Poll(sec);else feed.State="仅采集系统负载";
 if(sec>=length)break;
 if((auto||routeRun&&bridge!=null)&&(guard==null||bus!=bridge||guard.HasExited))throw new Exception("降载进程已退出。");
 if(auto&&sec>=41&&switchTime==0){bridge.Write(56,0);switchTime=sec;}
 int phase=auto?(sec>=10&&sec<40?0:sec>=53&&sec<83?1:-1):(sec>=(routeRun?10:8)?0:-1);
 bool fg=FrontId()==game.Id;
 int ready=bridge!=null&&bus==bridge?bridge.ReadInt32(44):0,cpu=bridge!=null&&bus==bridge?bridge.ReadInt32(16):0,mem=bridge!=null&&bus==bridge?bridge.ReadInt32(48):0,hide=bridge!=null&&bus==bridge?bridge.ReadInt32(60):0,err=bridge!=null&&bus==bridge?bridge.ReadInt32(24):0;
 log.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0:F3},{1},{2},{3},{4},{5},{6},{7},{8}",sec,phase,fg,ready,cpu,mem,hide,err,feed.Total));
 if(sec-lastRefresh>=.9){lastRefresh=sec;output.Text=(phase<0?(sec<40?"请切回游戏":"等待调度稳定"):auto?(phase==0?"关闭调度":"开启调度"):"手动测量")+"    "+(int)sec+" / "+length+" 秒    "+feed.State;}
 if(phase>=0){
 if(!fg)away++;if(err>0)errors++;
 if(phase==0){first++;if(routeRun&&ready==1&&cpu+mem+hide+(bridge==null?0:bridge.ReadInt32(68))>0)hits++;if(auto&&ready+cpu+mem+hide+(bridge==null?0:bridge.ReadInt32(68))!=0)baseline++;}
 else{checks++;if(ready==1&&cpu+mem+hide+(bridge==null?0:bridge.ReadInt32(68))>0)hits++;}
 if(sec-lastSample>=3){lastSample=sec;var rows=await Task.Run(()=>phases[phase].Read());var v=system.Read(gpu).Split(',');
 var point=new ResourcePoint{cpu=Number(v[0]),gpu=Number(v[1]),encode=Number(v[2]),foreground=fg,t=sec};
 if(rows[0,0]>=0||rows[1,0]>=0)point.mate=(rows[0,0]>=0?rows[0,0]:0)+(rows[1,0]>=0?rows[1,0]:0);
 if(rows[2,0]>=0||rows[4,0]>=0)point.model=(rows[2,0]>=0?rows[2,0]:0)+(rows[4,0]>=0?rows[4,0]:0);
 loads[phase].Add(point);}}
 await Task.Delay(200);
 }}
 context+="\n"+feed.State+"    中断 "+feed.Resets+"    非前台检查 "+away+(auto?"    调度生效 "+hits+"/"+checks+"    异常 "+errors+"    基线异常 "+baseline:"");
 string score=systemOnly?"纯系统负载":await Task.Run(()=>Score(feed,begin,auto,folder,routeRun));
 context+="\n"+(auto?"第一段  ":"")+SystemSummary(loads[0])+(auto?"\n第二段  "+SystemSummary(loads[1]):"");
 File.WriteAllLines(Path.Combine(folder,"负载.csv"),new[]{"phase,seconds,foreground,systemCPU,systemGPU,encoder,mateCPU,modelCPU"}.Concat(loads.SelectMany((phase,i)=>phase.Select(p=>i+","+F(p.t)+","+(p.foreground?1:0)+","+string.Join(",",new[]{p.cpu,p.gpu,p.encode,p.mate,p.model}.Select(v=>v<0?"":F(v)))))));
 if(routeRun)context+="\n实际降载 "+hits+"/"+first+" 次检查    调度异常 "+errors;
 bool ok=loads[0].Count>=5&&(!auto||loads[1].Count>=5)&&(!routeRun||bridge==null||hits>=first*.90&&errors==0)&&first>=(routeRun?180:90)&&away==0&&(!routeRun||Gifts.Busy())&&(!auto||(switchTime>=41&&switchTime<44&&checks>=90&&hits>=checks*.9&&errors==0&&baseline==0));
 if(!ok&&auto){score=score.Replace("关闭调度","第一段").Replace("开启调度","第二段");score=System.Text.RegularExpressions.Regex.Replace(score,@"平均帧率变化[^\n]+\n+","");}
 if(ok&&auto)context+="\n"+LoadChange(loads[0],loads[1]);
 string summary=(ok?"有效测量":away>0?"未纳入对比，游戏失去前台 "+away+" 次检查，请等结束后再切出":"未纳入对比，调度或采样检查未通过")+"    "+score;
 string text=summary+"\n"+context+"\n\n"+(auto?"第一段\n":"")+phases[0].Summary()+(auto?"\n\n第二段\n"+phases[1].Summary():"");
 StoreResult(folder,text);
 if(ok){if(auto)File.WriteAllText(AutoPath,text);else File.WriteAllText(Path.Combine(reports,label+".txt"),label+"    "+score.Replace("\n"," ")+"\n"+context+"\n"+phases[0].Summary());}
 output.Text=routeRun&&ok?RouteResult():At(lastResult)+(auto||!ok?"":"\n\n"+Results());}}}
 catch(Exception ex){string msg="本次未完成    "+ex.Message+"\n"+context;StoreResult(folder,msg);output.Text=msg;}
 finally{if(paused&&bus==bridge)bridge.Write(56,0);guardBtn.IsEnabled=power.IsEnabled=true;if(closingShort)Close();}}
}
