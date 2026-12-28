using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Windows;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Collections.Generic;
partial class Studio{
 static string vtsFile=Path.Combine(MaskConfig.root,@"Config\vts_config.json");
 const string bgColor="LastBackgroundColor",bgAlpha="LastBackgroundColorTransparent",bgName="LastBackgroundName";
 static Match Field(string s,string key){
 var hits=Regex.Matches(s,"\"Key\"\\s*:\\s*\"Config_"+key+"\"\\s*,\\s*\"Value\"\\s*:\\s*(true|false|\"[^\"\\\\]*\")(?=\\s*\\})");
 if(hits.Count!=1)throw new Exception("VTS 字段缺失或重复，无法确认 "+key);
 return hits[0];}
 static string GetBg(string s,string key){return Field(s,key).Groups[1].Value.Trim('"');}
 static string SetBg(string s,string color,string alpha){
 if(GetBg(s,bgName)!="ColorPicker"||!Regex.IsMatch(color,"^#[a-fA-F0-9]{8}$")||!(alpha=="true"||alpha=="false"))throw new Exception("请在 VTS 先选择 ColorPicker 纯色背景。");
 foreach(string key in new[]{bgColor,bgAlpha}){
 var g=Field(s,key).Groups[1];s=s.Remove(g.Index,g.Length).Insert(g.Index,key==bgColor?"\""+color+"\"":alpha);}
 new JavaScriptSerializer().DeserializeObject(s.TrimStart('\uFEFF'));return s;}
 static string ReadVts(string path){return new UTF8Encoding(false,true).GetString(File.ReadAllBytes(path));}
 static void SourceFlags(object item,List<string> flags){
 var d=item as Dictionary<string,object>;var arr=item as object[];
 if(arr!=null)foreach(var o in arr)SourceFlags(o,flags);
 if(d==null)return;
 object obj,exe,enabled;
 if(d.TryGetValue("payload",out obj)){
 var data=obj as Dictionary<string,object>;
 if(data!=null&&data.TryGetValue("exe",out exe)&&string.Equals(exe as string,"VTube Studio.exe",StringComparison.OrdinalIgnoreCase))
 flags.Add(d.TryGetValue("transparent",out enabled)&&enabled is bool?((bool)enabled?"开":"关"):"未知");}
 foreach(var o in d.Values)SourceFlags(o,flags);}
 static string AlphaStatus(){
 string s=ReadVts(vtsFile),color=GetBg(s,bgColor);bool pick=GetBg(s,bgName)=="ColorPicker",alpha=GetBg(s,bgAlpha)=="true";
 var flags=new List<string>();SourceFlags(new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Capture.source)),flags);
 return (pick?color:"非纯色背景")+"   ·   VTS 透明 "+(alpha?"开":"关")+"   ·   Spout "+(GetBg(s,"Spout_On")=="true"?"开":"关")+"   ·   伴侣来源透明（含配置副本） "+(flags.Count==0?"未识别":string.Join(" / ",flags))+"\n"+
 (!pick?"请先选择 ColorPicker。":!alpha||color!="#000000FF"?"可试透明黑，关闭色度键后隐藏再显示模型，比较游戏底色。":"已设透明黑。若仍偏色，隐藏模型来源后对照。")+" 设置值无法证明实际透明合成正常。";}
 static void WriteAlpha(string path,string store,bool undo){
 var old=ReadVts(path);string color=GetBg(old,bgColor),flag=GetBg(old,bgAlpha);
 string backup=Path.Combine(store,"before.json");string next;
 if(undo){
 if(!File.Exists(backup))throw new Exception("没有可撤销的背景修改。");
 if(color!="#000000FF"||flag!="true")throw new Exception("背景已另行修改，已停止撤销。");
 var saved=ReadVts(backup);next=SetBg(old,GetBg(saved,bgColor),GetBg(saved,bgAlpha));}
 else{
 SetBg(old,color,flag);next=SetBg(old,"#000000FF","true");
 if(old==next)throw new Exception("已经是透明黑。");}
 Directory.CreateDirectory(store);
 string temp=path+"."+Guid.NewGuid()+".tmp",bak=Path.Combine(store,Guid.NewGuid()+".json");
 try{
 File.WriteAllText(temp,next,new UTF8Encoding(false));
 if(ReadVts(path)!=old)throw new Exception("VTS 配置有变化，请重试。");
 if(!undo)File.WriteAllText(backup,old,new UTF8Encoding(false));
 File.Replace(temp,path,bak);if(ReadVts(path)!=next)throw new Exception("写入校验未通过，备份位于 "+bak);
 if(undo)File.Delete(backup);
 }finally{if(File.Exists(temp))File.Delete(temp);}}
 void ChangeAlpha(bool undo){
 if(recording!=null||!guardBtn.IsEnabled)throw new Exception("请先结束记录。");
 if(Process.GetProcessesByName("VTube Studio").Length!=0)throw new Exception("请完全退出 VTube Studio 再操作。");
 WriteAlpha(vtsFile,Path.Combine(runtimeDir,"Transparency"),undo);ReviewMatch();
 liveNote.Text=undo?"已撤销背景修改":"已备份并设为透明黑，重启 VTS 后核对";}
 void MatchTests(){
 var stats=new FrameStats();for(int i=0;i<10000;i++)stats.Add(i<10?40000:i<100?10000:4000);
 if(stats.slow!=100||stats.severe!=10||stats.Low(.001)!=25||Math.Abs(stats.Low(.01)-1000/13.0)>.001)throw new Exception("tail stats");
 string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"MateMatch-"+Guid.NewGuid())).FullName;
 var test=Path.Combine(dir,"vts.json");File.Copy(vtsFile,test);
 var raw=ReadVts(test);if(GetBg(raw,bgName)=="ColorPicker"){
 File.WriteAllText(test,SetBg(raw,"#00FF00FF","false"),new UTF8Encoding(false));var source=ReadVts(test);
 WriteAlpha(test,dir,false);if(GetBg(ReadVts(test),bgColor)!="#000000FF"||GetBg(ReadVts(test),bgAlpha)!="true")throw new Exception("alpha");
 WriteAlpha(test,dir,true);if(ReadVts(test)!=source)throw new Exception("undo");}
 var e=Events(dir,new Dictionary<int,int>{{2,10000},{4,40000},{12,16000}},Enumerable.Range(0,20).Select(i=>new ResourcePoint{t=i,row="sample",foreground=true}).ToList());
 if(File.ReadAllLines(Path.Combine(dir,"卡顿现场.csv")).Length!=15||!e.Contains("第 4 秒"))throw new Exception("events");
 using(var token=new System.Threading.CancellationTokenSource(3350)){
 var points=TrackResources(-1,dir,Stopwatch.StartNew(),true,token.Token);
 if(points.Count<2||points.Any(x=>x.row.Split(',').Length!=ResourceHeader().Split(',').Length))throw new Exception("resource log");}
 using(var stop=new System.Threading.CancellationTokenSource(1500))using(var self=Process.GetCurrentProcess()){var result=CaptureMatch(self,dir,false,stop.Token);if(!result.Contains("手动结束")||!File.Exists(Path.Combine(dir,"逐帧.csv"))||result.Contains("负载采集失败"))throw new Exception("match lifecycle");}File.WriteAllText("match-check.txt",AlphaStatus()+"\n"+Audit()+"\n"+stats.Summary()+"\n"+dir);}
}