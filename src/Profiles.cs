using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Web.Script.Serialization;
partial class Studio{
 public class Setup{
 public string Version,Plugins,Messages,Rates,Lab,Policy;
 public int Limit,Mask;
 public string SceneId;public bool Running;public string PlanName;
 public void Validate(){
 if(Version!=Engine.ver||!Regex.IsMatch(Plugins,@"\A[01]{19}\z")||!Regex.IsMatch(Messages,@"\A[01]{9}\z")||
 !Regex.IsMatch(Policy,@"\A[01]{6,7}\z")||!Regex.IsMatch(Lab,@"\A[01]{5}\z")||
 !Capture.Valid(Rates)||(SceneId??"legacy")!=Scene.Key||
 !new[]{0,30,45,60}.Contains(Limit)||!new[]{0,64,256}.Contains(Mask))throw new Exception("方案或版本不匹配。");}
 public string Describe(){return string.Format("插件 {0}/19    消息效果 {1}/9    AI 与高光 {2}/5    界面 {3}    遮罩 {4}",Plugins.Count(c=>c=='1'),Messages.Count(c=>c=='1'),Lab.Count(c=>c=='1'),Limit==0?"无限帧":Limit+" FPS",Mask==0?"未管理":Mask.ToString());}
 }
 static string Bits(IEnumerable<bool> values){return string.Concat(values.Select(x=>x?"1":"0"));}
 static string MessageBits(string s){var cfg=Gifts.Settings(s);return Bits(Gifts.keys.Select(k=>(bool)cfg[k]));}
 static string LabBits(string s){return Bits(Flags(s));}
 static string ReadUtf(string f){return Gifts.Read(File.ReadAllBytes(f));}
 static string pluginState(){return Bits(Enumerable.Range(0,19).Select(Engine.State));}
 static string profileRoot{get{return Path.Combine(runtimeDir,"Profiles");}}
 static string restorePath{get{return Path.Combine(profileRoot,"optimized.json");}}
 static string marker{get{return Path.Combine(profileRoot,"baseline.json");}}
 static string PlanTitle(){try{if(!Baseline)return "B 当前";string n=LoadSetup(marker).PlanName;return new[]{"个人快照","完整功能","轻量","极致"}.Contains(n)?n:"A 对照";}catch{return "对照待核对";}}static bool TunedPlan{get{string name=PlanTitle();return name=="轻量"||name=="极致"||name=="个人快照";}}static bool Baseline{get{return File.Exists(marker);}}
 static string Encode(Setup s){s.Validate();return new JavaScriptSerializer().Serialize(s);}
 static Setup LoadSetup(string file){
 var s=new JavaScriptSerializer().Deserialize<Setup>(File.ReadAllText(file));s.Validate();return s;}
 static int MaskMode(){try{return MaskConfig.Mode();}catch{return 0;}}
 Setup Snapshot(){
 if(!Engine.Current())throw new Exception("请先核对伴侣版本。");
 var s=new Setup{SceneId=Scene.Key,Version=Engine.ver,Plugins=pluginState(),Messages=MessageBits(ReadUtf(Gifts.file)),Rates=Capture.Optional(),
 Lab=LabBits(ReadUtf(lab)),Limit=Driver.Limit(),Mask=Scene.Model?MaskMode():0,Policy=Bits(Policies.Select(x=>x.IsChecked==true)),Running=guard!=null&&!guard.HasExited};
 s.Validate();return s;}
 static Setup Defaults(Setup now,bool masks,bool extras){
 var s=new JavaScriptSerializer().Deserialize<Setup>(Encode(now));
 s.Plugins=new string('1',19);s.Limit=0;s.Running=false;
 var saved=File.Exists(Gifts.state)?File.ReadAllLines(Gifts.state):new string[0];
 s.Messages=Bits(Gifts.keys.Select((k,i)=>now.Messages[i]=='1'||saved.Contains(k)||extras));
 if(masks&&MaskConfig.Saved&&now.Mask==64)s.Mask=256;
 string backup=Directory.Exists(runtimeDir)?Directory.GetFiles(runtimeDir,"Lab-*.bak").OrderBy(x=>x).FirstOrDefault():null;
 if(extras)s.Lab="11111";else if(backup!=null)s.Lab=LabBits(ReadUtf(backup));
 if(s.Rates!="skip"){var orig=Capture.OriginalRates();if(Capture.SameLayout(s.Rates,orig))s.Rates=orig;}s.Validate();return s;}
 static string EditMessages(string s,string dest){
 var from=MessageBits(s);
 for(int i=0;i<from.Length;i++)if(from[i]!=dest[i]){
 var rx=new Regex("(\""+Gifts.keys[i]+"\"\\s*:\\s*)(true|false)\\b");
 if(rx.Matches(s).Count!=1)throw new Exception("消息字段重复。");
 s=rx.Replace(s,"$1"+(dest[i]=='1'?"true":"false"));}
 if(MessageBits(s)!=dest)throw new Exception("消息校验失败。");
 return s;}
 sealed class ChangeFile{
 public string PathName,Old,Next;
 public ChangeFile(string p,Func<string,string> map){PathName=p;Old=ReadUtf(p);Next=map(Old);}
 public void Write(string dir,bool undo){
 if(Old==Next)return;
 string from=undo?Next:Old,to=undo?Old:Next;
 string tmp=PathName+"."+Guid.NewGuid()+".tmp";
 try{File.WriteAllBytes(tmp,Encoding.UTF8.GetBytes(to));
 Engine.Check();
 if(ReadUtf(PathName)!=from)throw new Exception("配置已被其他程序改写，已停止。");
 File.Replace(tmp,PathName,Path.Combine(dir,Path.GetFileName(PathName)+"-"+Guid.NewGuid()+".bak"));
 if(ReadUtf(PathName)!=to)throw new Exception("配置写入后校验失败。文件已被其他程序改写，保留现场并检查备份。");}
 finally{if(File.Exists(tmp))File.Delete(tmp);}}
 }
 static ChangeFile[] Plan(Setup from,Setup dest){
 from.Validate();dest.Validate();
 var files=new[]{from.Rates=="skip"&&dest.Rates=="skip"?new ChangeFile(Gifts.file,s=>s):new ChangeFile(Capture.source,s=>Capture.Edit(s,dest.Rates.Split(';'))),
 new ChangeFile(Gifts.file,s=>EditMessages(s,dest.Messages)),
 new ChangeFile(lab,s=>EditLab(s,from.Lab.Select(x=>x=='1').ToArray(),dest.Lab.Select(x=>x=='1').ToArray()))};
 if(Capture.Optional()!=from.Rates||MessageBits(files[1].Old)!=from.Messages||LabBits(files[2].Old)!=from.Lab)throw new Exception("配置发生变化，请重试。");return files;}
 static void SwapPlugins(string bits){
 var pi=new ProcessStartInfo(Self,"apply "+bits){UseShellExecute=true,Verb="runas"};
 using(var p=Process.Start(pi)){p.WaitForExit();if(p.ExitCode!=0)throw new Exception("插件切换未完成。");}
 }
 static void Transaction(Setup from,Setup dest,ChangeFile[] files,string dir,Action<string> plugins,Action<int> driver,Action<int> mask,Action verify){
 var undo=new Stack<Action>();
 try{
 foreach(var item in files){var f=item;if(f.Old!=f.Next){f.Write(dir,false);undo.Push(()=>f.Write(dir,true));}}
 if(from.Mask!=dest.Mask){mask(dest.Mask);undo.Push(()=>mask(from.Mask));}
 if(from.Limit!=dest.Limit){driver(dest.Limit);undo.Push(()=>driver(from.Limit));}
 if(from.Plugins!=dest.Plugins){plugins(dest.Plugins);undo.Push(()=>plugins(from.Plugins));}
 verify();
 }catch(Exception e){
 var issues=new List<string>();
 while(undo.Count>0)try{undo.Pop()();}catch(Exception x){issues.Add(x.Message);}
 throw new Exception(e.Message+(issues.Count==0?"\n已撤回完成的步骤。":"\n回滚异常  "+string.Join(" / ",issues))+"\n备份目录  "+dir);}}
 static bool Same(Setup a,Setup b){return a.Plugins==b.Plugins&&a.Rates==b.Rates&&a.Messages==b.Messages&&a.Lab==b.Lab&&a.Limit==b.Limit&&a.Mask==b.Mask;}
 static void SaveProfile(string path,Setup setup){
 string temp=path+"."+Guid.NewGuid()+".tmp";
 try{File.WriteAllText(temp,Encode(setup));if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);}}
 void Swap(bool restore,Setup selected=null,string description=null){
 if(!guardBtn.IsEnabled)throw new Exception("测量结束后再切换。");
 if(recording!=null)throw new Exception("请先结束实战记录。");if(restore!=Baseline)throw new Exception("方案状态已更新，请刷新。");
 Engine.Check();if(File.Exists(pendingFile))throw new Exception("请先在捕获页取消待应用任务。");
 var from=Snapshot();var dest=restore?LoadSetup(restorePath):(selected??Defaults(from,withMasks.IsChecked==true,extrasOn.IsChecked==true));
 if(from.Mask!=dest.Mask&&(from.Mask==0||dest.Mask==0||Process.GetProcessesByName("VTube Studio").Length>0))throw new Exception("切换遮罩需要先退出 VTube Studio。仅对比伴侣时，可在还原前取消「包含 VTS 遮罩」。");
 bool keepSources=!Capture.SameLayout(from.Rates,dest.Rates);if(keepSources){if(!restore)throw new Exception("快照与当前捕获来源不匹配。");dest.Rates=from.Rates;}var files=Plan(from,dest);
 string changes=(restore?"恢复已保存的优化方案":(description??"切换至 A 对照，实际启用数量如下"))+(keepSources?"\n捕获来源已变化，本次保留现有来源，仅恢复其他设置。":"")+"\n\n"+dest.Describe()+"\n捕获    "+dest.Rates.Replace("skip","保留现有来源").Replace("true/","限 ").Replace("false/","关 ").Replace(";","   /   ")+
 "\n\n会更改本机插件及专用 NVIDIA 配置。保留直播账号、画面、码率和模型。未应用的勾选不会写入或保存。"+(restore?"":"\n当前已生效的设置将存为优化方案。")+
 (from.Mask==dest.Mask?"":"\n遮罩位置数将切换至 "+dest.Mask)+"\n继续？";
 if(MessageBox.Show(this,changes,"整套切换",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
 Engine.Check();if(!Same(from,Snapshot()))throw new Exception("配置已变化，请重新检查。");
 var dir=Directory.CreateDirectory(Path.Combine(profileRoot,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"))).FullName;
 SaveProfile(Path.Combine(dir,"before.json"),from);SaveProfile(Path.Combine(dir,"target.json"),dest);
 if(!restore)SaveProfile(restorePath,from);
 if(guard!=null){StopGuard();if(guardLine.Text.Contains("无法"))throw new Exception(guardLine.Text);}
 try{
 Transaction(from,dest,files,dir,SwapPlugins,Driver.Save,n=>MaskConfig.Apply(n==256),delegate{
 if(!Same(dest,Snapshot()))throw new Exception("方案复核不一致。");
 if(restore)File.Delete(marker);else SaveProfile(marker,dest);});
 }catch{if(from.Running)try{StartGuard(true);}catch{guardLine.Text="请手动重新开启降载。";}throw;}
 var all=Policies;for(int i=0;i<all.Length;i++)all[i].IsChecked=i<dest.Policy.Length&&dest.Policy[i]=='1';
 SavePolicies();LoadData();Go(0);reloadLab();RefreshHome();refreshCapture();refreshRender();
 if(dest.Running)try{StartGuard(true);}catch{MessageBox.Show("配置已恢复，降载尚未启动。请手动开启。");}
 RefreshProfiles();MessageBox.Show(restore?"优化设置已恢复。请普通启动伴侣并复测。":(description==null?"已进入 A 对照。请普通启动伴侣，不开启降载。":"已应用临时方案，方案对比页可恢复切换前的 B。"));}
}

