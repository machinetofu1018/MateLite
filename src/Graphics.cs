using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
class MaskConfig{
 public const string root=@"C:\Program Files (x86)\Steam\steamapps\common\VTube Studio\VTube Studio_Data\StreamingAssets";
 static string path=Path.Combine(root,@"Config\vts_config.json");
 static string backups=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MateLite","VTS");
 const string size="Config_Live2DMaskTextureResolution",count="Config_Live2DMaskCount";
 static string Read(string name){return new UTF8Encoding(false,true).GetString(File.ReadAllBytes(name));}
 static Regex R(string key){return new Regex("(\"Key\"\\s*:\\s*\""+key+"\"\\s*,\\s*\"Value\"\\s*:\\s*)([0-9]+)(?=\\s*\\})");}
 static int Value(string s,string k){
 if(R(k).Matches(s).Count!=1)throw new Exception("VTS 设置格式变化，已停止。");
 return int.Parse(R(k).Match(s).Groups[2].Value);}
 static string Transform(string s,int x,int c){
 Value(s,size);Value(s,count);
 string t=R(count).Replace(R(size).Replace(s,"$"+"{1}"+x),"$"+"{1}"+c);
 new JavaScriptSerializer().DeserializeObject(t.TrimStart('\ufeff'));
 if(Value(t,size)!=x||Value(t,count)!=c)throw new Exception("遮罩校验失败。");return t;}
 public static int Max(){
 int max=0;
 foreach(var file in new DirectoryInfo(Path.Combine(root,"Logs")).GetFiles("application_log*.txt").OrderByDescending(f=>f.LastWriteTime).Take(20))
 using(var r=new StreamReader(new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))){
 string line;while((line=r.ReadLine())!=null){var m=Regex.Match(line,@"Used masks:\s*(\d+)");if(m.Success)max=Math.Max(max,int.Parse(m.Groups[1].Value));}}
 return max;}
 public static int Mode(){
 var s=Read(path);int w=Value(s,size),n=Value(s,count);
 if(w==4096&&n==64)return 64;if(w==8192&&n==256)return 256;
 return 0;}
 public static bool Saved{get{return File.Exists(Path.Combine(backups,"before.json"));}}
 public static string Status(){
 var s=Read(path);int x=Value(s,size);var peak=Max();return "配置  "+x+" × "+x+"   /   "+Value(s,count)+" 个位置     最近日志峰值  "+(peak==0?"未知":peak.ToString());}
 public static string LastRun(){
 var f=new DirectoryInfo(Path.Combine(root,"Logs")).GetFiles("application_log*.txt").OrderByDescending(l=>l.LastWriteTime).FirstOrDefault();
 if(f==null)return "没有启动日志";
 string text;using(var reader=new StreamReader(new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)))text=reader.ReadToEnd();
 var m=Regex.Matches(text,@"Side length: (\d+)x\d+\. You can have a total of (\d+) masks\..*?scaled to (\d+)x");
 if(m.Count==0)return "等待 VTS 记录实际遮罩设置";
 var g=m[m.Count-1].Groups;var s=Read(path);
 var rates=Regex.Matches(text,@"Current FPS \(measured\): ([0-9.]+)");
 bool same=g[1].Value==Value(s,size).ToString()&&g[2].Value==Value(s,count).ToString();
 return (same?"日志与配置一致":"下次启动后需核对")+"    ·    上次每个遮罩 "+g[3].Value+" px"+(rates.Count==0?"":"    ·    上次采样 "+rates[rates.Count-1].Groups[1].Value+" FPS");
 }
 public static string Test(){
 var s=Read(path);int w=Value(s,size),c=Value(s,count);
 if(Transform(Transform(s,4096,64),w,c)!=s||Transform(Transform(s,8192,256),w,c)!=s)throw new Exception("遮罩往返失败");return Status();}
 static void Check(){if(Process.GetProcessesByName("VTube Studio").Length>0)throw new Exception("请先退出 VTube Studio，再调整遮罩。");}
 public static void Apply(bool restore){
 Check();var s=Read(path);string original=Path.Combine(backups,"before.json");
 if(restore&&!File.Exists(original))throw new Exception("未找到本工具的原始备份。");
 if(!restore){int used=Max();if(used<1||used>64)throw new Exception("没有足够日志确认 64 个位置够用。");}
 int w=Value(s,size),c=Value(s,count);int x=restore?8192:4096,n=restore?256:64;
 if(w==x&&c==n)return;
 if(!((w==8192&&c==256)||(w==4096&&c==64)))throw new Exception("发现自定义遮罩设置，已保留。");
 if(restore&&(Value(Read(original),size)!=x||Value(Read(original),count)!=n))throw new Exception("备份与预期不符。");
 string next=Transform(s,x,n);if(Transform(next,w,c)!=s)throw new Exception("校验失败");
 Directory.CreateDirectory(backups);
 if(!restore&&!File.Exists(original))File.Copy(path,original);
 var id=Guid.NewGuid().ToString("N");string tmp=path+"."+id+".tmp",bak=Path.Combine(backups,id+".json");
 try{File.WriteAllBytes(tmp,Encoding.UTF8.GetBytes(next));Check();if(Read(path)!=s)throw new Exception("VTS 配置正在更新。");
 File.Replace(tmp,path,bak);if(Read(path)!=next)throw new Exception("写入后校验失败。");
 }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
}
partial class Studio{
 static string SceneSummary(){
 var js=new JavaScriptSerializer();var source=js.Deserialize<Dictionary<string,object>>(File.ReadAllText(Capture.source));
 var store=(Dictionary<string,object>)source["sourceStore"];var scenes=(Dictionary<string,object>)store["sceneSource"];
 int total=0,dup=0;var hidden=new HashSet<string>();
 foreach(var scene in scenes.Values.OfType<Dictionary<string,object>>() )foreach(string side in new[]{"data","data2"}){
 if(!scene.ContainsKey(side))continue;var data=scene[side] as Dictionary<string,object>;if(data==null)continue;
 var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 foreach(var src in data.Values.OfType<Dictionary<string,object>>() ){
 if(!src.ContainsKey("type")||!Equals(src["type"],"game")||!src.ContainsKey("payload"))continue;
 var payload=src["payload"] as Dictionary<string,object>;if(payload==null||!payload.ContainsKey("exe"))continue;
 string name=Path.GetFileName((string)payload["exe"]);if(string.IsNullOrEmpty(name))continue;total++;
 if(!seen.Add(name))dup++;
 if(src.ContainsKey("visible")&&Equals(src["visible"],false))hidden.Add(name);
 }}
 string config=Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Capture.source)),"storage","settings.json");
 var video=js.Deserialize<Dictionary<string,object>>(File.ReadAllText(config));
 return "游戏捕获源 "+total+" 个    ·    同画布重复目标 "+dup+" 个    ·    输出 "+video["fps"]+" FPS    ·    "+video["newVideoEnc"]+"\n"+(hidden.Count>0?"保存为隐藏的来源  "+string.Join("、",hidden)+"。请核对实际预览，未自动移除。":"未发现显式隐藏的游戏捕获源。");}
 static string SafeRead(Func<string> read){try{return read();}catch(Exception e){return e.Message;}}
 StackPanel RenderPage(){
 var win=this;var page=new StackPanel{Margin=new Thickness(28,4,28,22)};
 page.Children.Add(T("渲染与色彩",25,ink,true));
 Func<string,string,string,StackPanel> card=delegate(string title,string state,string detail){
 var body=new StackPanel();var box=Box(body,white,13,19,15);box.Margin=new Thickness(0,12,0,0);page.Children.Add(box);body.Children.Add(T(title,17,ink,true));
 var status=T(state,14,accent,true);status.LineHeight=23;status.Margin=new Thickness(0,6,0,4);body.Children.Add(status);
 var info=T(detail,13,muted);info.LineHeight=21;body.Children.Add(info);return body;};
 var drv=card("01    伴侣界面帧率",SafeRead(Driver.State),"只为直播伴侣.exe 创建 NVIDIA 配置，影响该进程的整个界面，不能单独控制预览。不会给游戏或 MediaSDK_Server.exe 设上限。重启伴侣后核对预览、网页源和输出，异常时还原。");
 var actions=new WrapPanel{Margin=new Thickness(0,12,0,0)};drv.Children.Add(actions);
 foreach(int cap in new[]{30,45,60,0}){
 int val=cap;var b=B(val==0?"还原驱动配置":val+" FPS",lav,accent,delegate{
 RequireIdle();if(MessageBox.Show(win,"将"+(val==0?"删除本工具的专用配置":"为同名伴侣程序设置 "+val+" FPS 上限")+"，影响本机所有用户。正在运行的伴侣需重启。继续？","NVIDIA 应用配置",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
 Driver.Save(val);
 ((TextBlock)drv.Children[1]).Text=SafeRead(Driver.State);});b.Margin=new Thickness(0,0,8,4);actions.Children.Add(b);}
 StackPanel mask=null;TextBlock live=null;if(Scene.Model){mask=card("02    VTube Studio 遮罩",SafeRead(MaskConfig.Status),"单模型方案把 8192 × 8192 缩到 4096 × 4096，容量从 256 降到 64，按相同分区规则每个遮罩仍为 1024 × 1024。加载大量道具前请还原。不会更改模型文件、面捕或手柄检测。");
 live=T(SafeRead(MaskConfig.LastRun),12,muted);live.Margin=new Thickness(0,8,0,0);mask.Children.Add(live);var row=new WrapPanel{Margin=new Thickness(0,12,0,0)};mask.Children.Add(row);
 foreach(bool restore in new[]{false,true}){bool val=restore;var b=B(val?"恢复 256 个位置":"使用 64 个位置",lav,accent,delegate{RequireIdle();MaskConfig.Apply(val);((TextBlock)mask.Children[1]).Text=SafeRead(MaskConfig.Status);live.Text=SafeRead(MaskConfig.LastRun);});b.Margin=new Thickness(0,0,8,4);row.Children.Add(b);}
 }var check=card("场景与编码检查",SafeRead(SceneSummary),"仅检查本地场景配置。同名程序可能对应不同窗口，隐藏来源也可能用于场景切换。");
 LevelsCard(page);var line=new WrapPanel{Margin=new Thickness(0,14,0,0)};page.Children.Add(line);refreshRender=delegate{((TextBlock)check.Children[1]).Text=SafeRead(SceneSummary);if(Scene.Model){((TextBlock)mask.Children[1]).Text=SafeRead(MaskConfig.Status);live.Text=SafeRead(MaskConfig.LastRun);}((TextBlock)drv.Children[1]).Text=SafeRead(Driver.State);};var scan=B("重新检查",white,ink,refreshRender);scan.Margin=new Thickness(0,0,10,0);line.Children.Add(scan);line.Children.Add(B("查看捕获与实测",accent,white,delegate{Switch(1);}));
 return page;}}
