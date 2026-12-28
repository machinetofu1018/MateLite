using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
partial class Studio{

 [System.Runtime.InteropServices.DllImport("kernel32.dll")]
 static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
 sealed class GeneralLoad{
 long idle,total;
 public string Read(IntPtr device){
 string cpu="",card="",enc="";long a,b,c;
 if(GetSystemTimes(out a,out b,out c)){
 long t=b+c;if(total!=0&&t>total)cpu=F(100.0*(1-(a-idle)/(double)(t-total)));total=t;idle=a;}
 if(device!=IntPtr.Zero)try{
 ulong val;uint u,v;
 if(nvmlDeviceGetUtilizationRates(device,out val)==0)card=((uint)val).ToString();
 if(nvmlDeviceGetEncoderUtilization(device,out u,out v)==0)enc=u.ToString();
 }catch{}
 return cpu+","+card+","+enc;}}
 static string PreviewEvidence(List<ResourcePoint> points){
 var stable=points.Where((p,i)=>p.stage==0||(p.stage<=4&&i>=2&&points[i-2].stage==p.stage&&points[i-2].foreground&&points[i-1].foreground&&p.minimized==(p.stage==2||p.stage==3?1:0))).ToList();if(points.Any(p=>p.stage>0)&&Enumerable.Range(1,4).Any(n=>stable.Count(x=>x.stage==n&&x.three>=0&&x.foreground)<3))return "\n预览实验未收集到四段可靠数据，请保持伴侣窗口初始可见。";var hidden=stable.Where(x=>x.foreground&&x.minimized==1&&x.three>=0).ToList();
 var normal=stable.Where(x=>x.foreground&&x.minimized==0&&x.three>=0).ToList();
 if(hidden.Count<5||normal.Count<5)return "\n预览对比样本不足（需自动收起和未自动收起各 5 个有效前台采样点）。";
 return "\n伴侣 3D    自动收起 "+AvgLoad(hidden,p=>p.three)+"    未自动收起 "+AvgLoad(normal,p=>p.three)+"    手动最小化不计为自动收起。";}
 static void HistoricalCheck(){
 if(!Directory.Exists(reports))return;foreach(string dir in Directory.GetDirectories(reports,"*跑动").OrderByDescending(x=>x).Take(2)){
 string f=Path.Combine(dir,"逐帧.csv");if(!File.Exists(f))continue;
 var stats=new FrameStats();
 foreach(var line in File.ReadLines(f).Skip(1)){
 var fields=line.Split(',');double t=Number(fields[2]);if(t>=10&&t<62)stats.Add((int)Math.Round(1000*Number(fields[1])));}
 File.AppendAllText("match-check.txt","\n"+Path.GetFileName(dir)+"\n"+stats.Summary());}}

}