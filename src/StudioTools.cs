using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Windows;
partial class Studio{
 static string cameraInfo(){
 var s=ReadVts(vtsFile);var log=new DirectoryInfo(Path.Combine(MaskConfig.root,"Logs")).GetFiles("application_log_*.txt").OrderByDescending(f=>f.LastWriteTime).FirstOrDefault();
 string request="未找到启动参数";
 if(log!=null){
 using(var fs=new FileStream(log.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
 if(fs.Length>2097152)fs.Position=fs.Length-2097152;
 using(var r=new StreamReader(fs)){
 string line;while((line=r.ReadLine())!=null)if(line.Contains("[NVIDIA-Broadcast]")&&line.Contains("Starting tracker")){
 var m=Regex.Match(line,@"--cam_res=(\d+x\d+)");if(m.Success)request=log.LastWriteTime.ToString("MM-dd HH:mm")+" 日志请求 "+m.Groups[1].Value;}}}}
 return "VTS 摄像头 "+GetBg(s,"Webcam_Resolution")+"  ·  "+GetBg(s,"Webcam_FPS")+" FPS    NVIDIA "+request+
 "\nSpout "+(GetBg(s,"Spout_On")=="true"?"开":"关")+"    后处理 "+(GetBg(s,"PostProcessingOn")=="true"?"开":"关")+"    "+MaskConfig.Status();}
 static string VtsEdit(string raw,Dictionary<string,string> diff){
 var s=raw;
 foreach(var pair in diff){
 if(!new[]{"Webcam_Resolution","Webcam_FPS","Spout_On","PostProcessingOn"}.Contains(pair.Key))throw new Exception("不支持的字段。");
 string val=pair.Value;
 if(pair.Key=="Webcam_Resolution"?!Regex.IsMatch(val,@"^\d{2,5} x \d{2,5}$"):pair.Key=="Webcam_FPS"?!Regex.IsMatch(val,@"^\d{1,3}$"):val!="true"&&val!="false")throw new Exception("VTS 字段格式不支持。");
 var g=Field(s,pair.Key).Groups[1];string value=pair.Key.StartsWith("Webcam")?"\""+val+"\"":val;
 if(g.Value.StartsWith("\"")!=value.StartsWith("\""))throw new Exception("VTS 字段类型变化。");
 s=s.Remove(g.Index,g.Length).Insert(g.Index,value);}
 new JavaScriptSerializer().DeserializeObject(s.TrimStart('\ufeff'));return s;}
 static void VtsPatch(string file,string dir,string kind,bool undo,bool test){
 var js=new JavaScriptSerializer();var raw=ReadVts(file);
 var wanted=new Dictionary<string,string>();
 if(kind=="720p"){wanted["Webcam_Resolution"]="1280 x 720";wanted["Webcam_FPS"]="30";}
 else if(kind=="Spout")wanted["Spout_On"]="true";
 else if(kind=="特效")wanted["PostProcessingOn"]="false";
 else throw new Exception("未知设置");
 var original=wanted.Keys.ToDictionary(x=>x,x=>GetBg(raw,x));
 string saved=Path.Combine(dir,kind+".json");Directory.CreateDirectory(dir);
 if(undo){
 if(!File.Exists(saved))throw new Exception("没有这项设置的备份。");
 if(wanted.Any(x=>original[x.Key]!=x.Value))throw new Exception("这些字段已另行修改，已保留现场。");
 var old=js.Deserialize<Dictionary<string,string>>(File.ReadAllText(saved));
 if(old.Count!=wanted.Count||!old.Keys.All(wanted.ContainsKey))throw new Exception("备份字段不匹配。");
 wanted=old;}
 else if(File.Exists(saved))throw new Exception("已有未撤销的修改，请先撤销。");
 var next=VtsEdit(raw,wanted);if(next==raw)throw new Exception("已经是该设置。");
 string tmp=file+"."+Guid.NewGuid()+".tmp";string bak=Path.Combine(dir,Guid.NewGuid()+".bak");
 try{
 File.WriteAllText(tmp,next,new UTF8Encoding(false));
 if(!test&&Process.GetProcessesByName("VTube Studio").Length!=0)throw new Exception("请先退出 VTube Studio。");
 if(raw!=ReadVts(file))throw new Exception("设置已变化，请刷新。");
 if(!undo)File.WriteAllText(saved,js.Serialize(original));
 try{File.Replace(tmp,file,bak);}catch{if(!undo&&raw==ReadVts(file))File.Delete(saved);throw;}
 if(next!=ReadVts(file))throw new Exception("文件复核失败。备份 "+bak);
 if(undo)File.Delete(saved);
 }finally{if(File.Exists(tmp))File.Delete(tmp);}}
 void VtsAction(string kind,bool undo){
 if(recording!=null||!guardBtn.IsEnabled)throw new Exception("请先结束采样。");
 if(MessageBox.Show(this,(undo?"只恢复本项保存的字段。":kind=="720p"?"将 VTS 摄像头请求改为 1280 × 720 / 30 FPS。面部细节可能减少，摄像头需支持此模式。直播输出不变。":kind=="Spout"?"启用 VTS Spout 输出，接收端需要另外选用该来源。不要重复采集。":"关闭 VTS 后处理，会影响视觉效果。")+"\n请先退出 VTS。","确认更改",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
 VtsPatch(vtsFile,Path.Combine(runtimeDir,"StudioTools"),kind,undo,false);UpdateDeep();}
 static string ColorInfo(){
 var js=new JavaScriptSerializer();
 var video=js.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Capture.source)),"storage","settings.json")));
 return "伴侣配置    "+string.Join("    ",new[]{"fps","bitrate","preset","colorSpace","colorRange","rateControl"}.Where(video.ContainsKey).Select(k=>k+" "+video[k]))+
 "\n色域与范围保留原始枚举，日志与配置的数字不能直接对应。用灰阶卡检查黑白端。";}
 static string ComponentInfo(){
 var list=new HashSet<string>();int seen=0,unknown=0;
 foreach(var name in new[]{"直播伴侣","MediaSDK_Server"})foreach(var p in Process.GetProcessesByName(name))using(p)try{
 string path=p.MainModule.FileName;
 if(!path.StartsWith(Engine.home+Engine.ver+@"\",StringComparison.OrdinalIgnoreCase))continue;
 foreach(ProcessModule m in p.Modules)using(m){
 if(!m.FileName.StartsWith(Engine.home+Engine.ver+@"\",StringComparison.OrdinalIgnoreCase))continue;
 if(new[]{"SAMIToolkit.dll","effect.dll","EffectToolkit.dll","EffectPlatform.dll","EffectResourcePlugin.dll"}.Contains(m.ModuleName,StringComparer.OrdinalIgnoreCase)||Enumerable.Range(0,19).Any(i=>m.ModuleName.Equals(Engine.Dll(i),StringComparison.OrdinalIgnoreCase)))list.Add(m.ModuleName);}
 seen++;
 }catch{unknown++;}
 return "伴侣进程核对 "+seen+" 个，无法确认 "+unknown+" 个    已加载的受查组件 "+(list.Count==0?"未观察到":string.Join("、",list.OrderBy(x=>x)))+"。加载不代表正在执行。";}
}
