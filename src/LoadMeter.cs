using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Runtime.InteropServices;
using System.Windows.Controls;
partial class Studio{
 class Meter{
 [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint mask,bool inherit,int pid);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
 [DllImport("kernel32.dll")]static extern bool GetProcessTimes(IntPtr h,out long birth,out long exit,out long kernel,out long user);
 static double Cpu(int pid,out string identity){
 var h=OpenProcess(0x1000,false,pid);
 if(h==IntPtr.Zero)throw new InvalidOperationException();
 try{long birth,exit,k,u;
 if(!GetProcessTimes(h,out birth,out exit,out k,out u))throw new InvalidOperationException();
 identity=pid+"-"+birth;return (k+u)/10000000.0;}finally{CloseHandle(h);}}
 public static void VerifyCpu(){string a,b;int pid=Process.GetCurrentProcess().Id;double first=Cpu(pid,out a);
 if(Cpu(pid,out b)<first||a!=b)throw new Exception("CPU sampling");}
 public static string[] names={"直播伴侣","MediaSDK_Server","VTube Studio",Scene.Game,"ExpressionApp","obs64","livehime"};
 public static string[] labels={"伴侣界面","采集与合成","Live2D",Scene.Name,"NVIDIA 面捕","OBS","B 站直播姬"};
 Dictionary<string,double> lastCpu=new Dictionary<string,double>();
 Dictionary<string,long> lastGpu=new Dictionary<string,long>();
 Stopwatch clock=Stopwatch.StartNew();double last=-1;
 public double[,] sum=new double[Meter.names.Length,5];public int[] count=new int[Meter.names.Length];public bool gpu=true;bool complete=true;
 public double[,] Read(){
 double now=clock.Elapsed.TotalSeconds,dt=now-last;
 var next=new Dictionary<string,double>();var g=new Dictionary<string,long>();var map=new Dictionary<int,int>();var rows=new double[Meter.names.Length,5];bool[] running=new bool[Meter.names.Length],valid=new bool[Meter.names.Length];
 foreach(var p in Process.GetProcesses())using(p)try{
 int i=Array.FindIndex(names,n=>string.Equals(n,p.ProcessName,StringComparison.OrdinalIgnoreCase));if(i<0||!Scene.Model&&(i==2||i==4))continue;
 map[p.Id]=i;running[i]=true;if(i==3){rows[i,0]=rows[i,4]=double.NaN;continue;}rows[i,4]+=p.WorkingSet64/1048576.0;
 string id;double prev,t=Cpu(p.Id,out id);next[id]=t;
 if(lastCpu.TryGetValue(id,out prev)&&dt>0){valid[i]=true;rows[i,0]+=100*(t-prev)/dt/Environment.ProcessorCount;}
 }catch{if(map.ContainsKey(p.Id))rows[map[p.Id],0]=double.NaN;}
 try{
 if(map.Count==0){gpu=true;}else{
 var stats=new PerformanceCounterCategory("GPU Engine").ReadCategory()["Running Time"];
 if(stats==null||stats.Count==0)throw new Exception();
 gpu=true;foreach(string key in stats.Keys){
 if(!key.StartsWith("pid_",StringComparison.OrdinalIgnoreCase))continue;int cut=key.IndexOf('_',4),owner;if(cut<=4||!int.TryParse(key.Substring(4,cut-4),out owner)||!map.ContainsKey(owner))continue;var m=Regex.Match(key,@"^pid_(\d+)_.*_engtype_(3d|copy|videoencode)$",RegexOptions.IgnoreCase);
 int i;if(!m.Success||!map.TryGetValue(int.Parse(m.Groups[1].Value),out i))continue;
 long raw=stats[key].RawValue,previous;g[key]=raw;
 if(lastGpu.TryGetValue(key,out previous)&&dt>0&&raw>=previous){
 string kind=m.Groups[2].Value.ToLowerInvariant();rows[i,kind=="3d"?1:kind=="copy"?2:3]+=(raw-previous)/100000.0/dt;}
 }}}catch{complete=gpu=false;}
 for(int i=0;i<Meter.names.Length;i++){
 if(!running[i]){rows[i,0]=-1;continue;}if(i==3){if(last>=0&&gpu){count[i]++;for(int j=0;j<5;j++)sum[i,j]+=rows[i,j];}continue;}if(last<0||!valid[i]){rows[i,0]=double.NaN;continue;}
 count[i]++;for(int j=0;j<5;j++)sum[i,j]+=rows[i,j];}
 lastCpu=next;lastGpu=g;last=now;return rows;}
 public string Summary(){
 var lines=new List<string>();for(int i=0;i<Meter.names.Length;i++)if(count[i]>0)lines.Add(labels[i]+"  CPU "+(double.IsNaN(sum[i,0])?"不可用":(sum[i,0]/count[i]).ToString("F1")+"%")+(complete?"  ·  3D "+(sum[i,1]/count[i]).ToString("F1")+"%  ·  复制 "+(sum[i,2]/count[i]).ToString("F1")+"%"+"  ·  编码 "+(sum[i,3]/count[i]).ToString("F1")+"%":"  GPU 计数器不可用")+"  ·  "+(i==3?"不查询游戏工作集":(sum[i,4]/count[i]).ToString("F0")+" MB"));
 return string.Join("\n",lines);}
 public static string Sample(int n,int delay){
 Thread.Sleep(delay);var m=new Meter();m.Read();for(int i=0;i<n;i++){Thread.Sleep(2000);m.Read();}
 return m.Summary();}
 }
 void LivePanel(StackPanel parent,Window owner){
 var panel=new StackPanel();var block=Box(panel,white,12,16,13);block.Margin=new Thickness(0,0,0,14);parent.Children.Add(block);
 var head=new DockPanel{Margin=new Thickness(0,0,0,10)};Put(head,T("每 2 秒刷新",12,muted),Dock.Right);head.Children.Add(T("进程负载",17,ink,true));panel.Children.Add(head);
 var displays=new TextBlock[Meter.names.Length,5];
 for(int i=-1;i<Meter.names.Length;i++){var line=new System.Windows.Controls.Primitives.UniformGrid{Columns=6,Margin=new Thickness(10,4,8,4)};
 line.Children.Add(T(i<0?"进程":Meter.labels[i],13,i<0?muted:ink,true));
 for(int j=0;j<5;j++){var t=T(i<0?new[]{"CPU","GPU 3D","GPU 复制","视频编码","工作集 MB"}[j]:"—",13,muted);line.Children.Add(t);if(i>=0)displays[i,j]=t;}
 var entry=Box(line,i<0?"#313138":"#27272D",i<0?6:0,0,0);entry.BorderThickness=new Thickness(0,0,0,i>=0&&i<Meter.names.Length-1?1:0);if(Scene.Model||i!=2&&i!=4)panel.Children.Add(entry);}
 var tip=T("每 2 秒按进程名汇总。跳过游戏进程 CPU 与工作集查询，游戏前台或记录时暂停面板。",12,muted);tip.Margin=new Thickness(0,10,0,0);panel.Children.Add(tip);
 var meter=new Meter();bool done=false,paused=false;
 owner.Closed+=delegate{done=true;};
 owner.Loaded+=async delegate{try{await Task.Run(()=>meter.Read());while(!done){
 await Task.Delay(2000);if(done)break;if(!owner.IsVisible||recording!=null||!guardBtn.IsEnabled||owner.WindowState==WindowState.Minimized||section!=0||ForegroundGame()){paused=true;continue;}
 if(paused){meter=new Meter();await Task.Run(()=>meter.Read());paused=false;continue;}
 var rows=await Task.Run(()=>meter.Read());if(done)break;UpdateHome(rows);DrawTraces();
 for(int i=0;i<Meter.names.Length;i++)for(int j=0;j<5;j++){
 var t=displays[i,j];t.Text=rows[i,0]<0?(j==0?"未运行":"—"):i==3&&(j==0||j==4)?"—":double.IsNaN(rows[i,j])||j>0&&j<4&&!meter.gpu?"不可用":j==4?rows[i,j].ToString("F0"):rows[i,j].ToString("F1")+"%";t.Foreground=C(rows[i,0]<0?"#A39FA9":j!=4&&rows[i,j]>75?amber:ink);}
 }}catch{tip.Text="本机性能计数器不可用，重新打开页面可重试。";}};
 }
}
