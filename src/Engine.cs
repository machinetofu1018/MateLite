using System;
using System.IO;

using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Collections.Generic;

using System.Text.RegularExpressions;
class Engine {
 public const string ver="13.6.2.638791055",home=@"C:\Program Files (x86)\webcast_mate\";
 public const string lib=home+ver+@"\resources\app\app.content\node_modules\@byted\mediasdk-client\lib";
 public static string folder=lib;
 public static string vault{get{return Path.Combine(folder,"MateLite.Disabled");}}
 public static string[] ids="AJA DeckLink NDI Lyric Slideshow CloudGame VR ASR CastCamera CloudBased RemoteVideoVisual RTC Bytelink Vtuber Web Analog EffectAudio EffectText EffectFilter".Split();
 public static string[] names="AJA 专业采集卡|DeckLink 采集卡|NDI 网络视频源|歌词显示|幻灯片轮播|云游戏源|VR 全景源|语音识别 / 字幕|手机摄像头接入|云端画面 / 画布|远程视频源|实时连麦 / RTC 音视频|ByteLink 连接源|伴侣内置虚拟主播|网页源 / 网页挂件|模拟输入源|特效音频源|特效文字源|共享特效滤镜".Split('|');
 public static string[] hashes="9E0C9236678770114FADEA9EFA30806896CE4B50A97982E92AC7619EDF47F885 6786EB8716911F8D9DB7A7291AEF0C07F7F55FF1E631631582B175F5714F1B73 CE8DCF2906693E091F46AF1944304D06912B919C4113AC4040579C272A633A2B CAA0B19101C1A8DA2C1CEA2E54AD072D56101EF940FCE7566DCD900E5B13EE04 8BC759347423C10EE58DD1F94A181C4E869E5A83146FD45ED6DFD9606C003A9B 4AC0906335A376432C385204C0F793C4C5E392FB753D00904CCCCFC468D3F8C6 4E935C5488F4FD45A57C6D1AF348DFE0185315222BBCD007754A665D9196047D DCCB34CA5146AED44ABBEBC91ECB174128AF1BFA4267C969AB9075C1C0ECE9D4 BA21B7769A674E7FB5D958D0AF2A02D32EB5CECB220A63B6AF7C39427F776303 280BD653AC6F779F608A20171AE2D4D144C6CC107117789B7547E6B1CE0253E4 7CECB3A4C8EFD46545F5A8327CDBA4AAAAAB9CA8FB89AE23AC57FA62588D4883 4F696ECA5D9A2D32A58B9A6A63EE7658B41E9F10BF0F814DBC4B7E6FAE0432CF 2A416749FA3D994691E59972590A53A031EA6AB72B4EB2D866A8556F490A7A33 AB76575337D441C408E5137441BDAFFFC3815FF455EDB1DD7BE470BA462A8926 7459BA03B02285FDC8E72D6A84566DE8CA88EE594FBC66A246BD8932D6A44657 A8866836704E8698C8CD1C035E7C3A7916E82E4F04452E4D432A2847DD579C75 FDAA6CA0184F8A24D053963538BF3E834E007D133B84CFE11855E44806341551 138CB3EDABB097F42432631160E83A675CABA009B8F9D9A926CEBFB628877D30 BA6F8E590B4731132FE64ADF28BA5EC2CB6B0C0D7E69348D502E6370FE1EB390".Split();
 public static string Dll(int i){return ids[i]+"Plugin.dll";}
 public static string PathOf(int i,bool on){return Path.Combine(on?Path.Combine(folder,"Plugins"):vault,Dll(i)+(on?"":".off"));}
 public static string Hash(string p){using(var h=SHA256.Create())using(var f=File.OpenRead(p))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","");}
 public static void Safe(string path){for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new Exception("目录存在重定向，已停止");}
 public static bool State(int i){
 string p=PathOf(i,true),q=PathOf(i,false);bool on=File.Exists(p);
 if(on==File.Exists(q))throw new Exception("缺失或重复");
 string src=on?p:q;
 if((File.GetAttributes(src)&FileAttributes.ReparsePoint)!=0||Hash(src)!=hashes[i])throw new Exception("文件不匹配");
 return on;}
 public static bool Current(){return Regex.IsMatch(File.ReadAllText(home+"launcher_config.json"),"\"cur_path\"\\s*:\\s*\""+Regex.Escape(ver)+"\"");}
 public static void Check(){
 if(folder!=lib)return;
 foreach(var name in new[]{"直播伴侣","直播伴侣 Launcher","MediaSDK_Server","app_shell_updater","differential_update"}){
 var ps=Process.GetProcessesByName(name);foreach(var p in ps)p.Dispose();if(ps.Length>0)throw new Exception("请完全退出伴侣并等待更新结束。检测到 "+name);}
 }
 public static int Change(string request,int fault){
 if(!Regex.IsMatch(request,"^[01-]{19}$")||request.Length!=ids.Length)throw new Exception("选择无效");
 using(var mutex=new System.Threading.Mutex(false,"Local\\MateLiteModules13")){
 if(!mutex.WaitOne(0))throw new Exception("另一个操作正在进行");
 try{
 Check();Safe(Path.Combine(folder,"Plugins"));Safe(vault);
 if(folder==lib&&request.Contains("0")&&!Current())throw new Exception("伴侣版本已更新，旧版本仅支持还原。");
 var todo=new List<int>();
 for(int i=0;i<ids.Length;i++)if(request[i]!='-'&&State(i)!=(request[i]=='1'))todo.Add(i);
 if(todo.Count==0)return 0;
 Directory.CreateDirectory(vault);Safe(vault);
 var done=new Stack<int>();
 try{
 foreach(int i in todo){
 Check();bool keep=request[i]=='1';if(State(i)==keep)throw new Exception("文件状态变化");
 File.Move(PathOf(i,!keep),PathOf(i,keep));done.Push(i);
 if(State(i)!=keep||done.Count==fault)throw new Exception("校验失败");}
 return done.Count;
 }catch(Exception ex){
 string errors="";
 foreach(int i in done)try{bool keep=request[i]=='1';File.Move(PathOf(i,keep),PathOf(i,!keep));if(State(i)==keep)throw new Exception();}catch{errors+=" "+Dll(i);}
 throw new Exception(ex.Message+(errors==""?"，本次更改已撤回":"，请检查未能恢复的文件"+errors));}
 }finally{mutex.ReleaseMutex();}}}
}
