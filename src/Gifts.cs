using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Collections.Generic;
class Gifts{
 public static string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MateLite");
 public static string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"webcast_mate\WBStore\messageStyleStore.json");
 public static string state{get{return Path.Combine(dir,"changed.txt");}}
 public static string[][] groups={new[]{"showGiftEffect","showNormalGiftEffect","showFlyMicGiftEffect","showFaceGiftEffect"},new[]{"showReservationLiveMessage","showPopularityBonusPointsMessage","showLuckyBagMessage","showFansclubMessage"},new[]{"revenuePlaySound"}};
 public static string[] keys=groups.SelectMany(x=>x).ToArray();
 public static bool Busy(){var ps=Process.GetProcessesByName("直播伴侣");foreach(var p in ps)p.Dispose();return ps.Length>0;}
 public static string Read(byte[] b){return new UTF8Encoding(false,true).GetString(b);}
 public static Dictionary<string,object> Settings(string s){
 var j=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(s.TrimStart('\ufeff'));
 foreach(var k in new[]{"messageStyleStore","newMessageSetting"})j=(Dictionary<string,object>)j[k];
 return j;}
 public static string Apply(string[] selected,bool restore,bool test){
 Directory.CreateDirectory(dir);
 var old=File.ReadAllBytes(file);string s=Read(old);var cfg=Settings(s);
 var saved=File.Exists(state)?File.ReadAllLines(state).ToList():new List<string>();
 if(saved.Any(k=>!keys.Contains(k)))throw new Exception("还原记录无效");
 var edits=new List<string>();
 foreach(var key in restore?saved.Intersect(selected).ToArray():selected){
 var rx=new Regex("(\""+key+"\"\\s*:\\s*)(true|false)\\b");
 if(!cfg.ContainsKey(key)||!(cfg[key] is bool)||rx.Matches(s).Count!=1)throw new Exception("配置结构变化，已停止写入");
 if((bool)cfg[key]==restore)continue;
 s=rx.Replace(s,"$1"+(restore?"true":"false"));edits.Add(key);
 if(!saved.Contains(key))saved.Add(key);
 }
 var after=Settings(s);if(edits.Any(k=>(bool)after[k]!=restore))throw new Exception("未通过校验");
 if(edits.Count>0){
 string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
 try{
 var data=Encoding.UTF8.GetBytes(s);File.WriteAllBytes(tmp,data);
 if(!old.SequenceEqual(File.ReadAllBytes(file))||(!test&&Busy()))throw new Exception("伴侣或设置发生变化，请退出后重试");
 if(!restore)File.WriteAllLines(state,saved);
 File.Replace(tmp,file,Path.Combine(dir,"消息设置-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff")+".bak"));
 if(!data.SequenceEqual(File.ReadAllBytes(file)))throw new Exception("设置已被其他程序更新，请重新检查");
 }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 if(restore)File.WriteAllLines(state,saved.Except(selected));
 return (restore?"已还原 ":"已关闭 ")+edits.Count+" 项，下次启动伴侣时生效。";
 }
}
