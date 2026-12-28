using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Web.Script.Serialization;
static class Capture {
 public static string source=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"webcast_mate\WBStore\sourceStore.json");
 static string dir;
 public static void Configure(){dir=Scene.Legacy?BackupFolder():Scene.Scoped("Capture");target=new[]{Scene.Exe,Scene.Model?"VTube Studio.exe":null};}
 static string BackupFolder(){
 var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MateLite");
 var legacy=Path.Combine(root,"Capture");var dual=Path.Combine(root,"CaptureDual");
 if(File.Exists(Path.Combine(dual,"original.json")))return dual;
 try{var old=Path.Combine(legacy,"original.json");var last=Path.Combine(legacy,"current.json");
 if(File.Exists(old)&&File.Exists(last)&&Read(source)==Read(last))return legacy;}catch{}
 return dual;}
 public static bool HasSeed{get{return File.Exists(seed);}}
 static string seed{get{return Path.Combine(dir,"original.json");}}
 static string current{get{return Path.Combine(dir,"current.json");}}
 static string[] target;
 public static string Optional(){try{return Snapshot();}catch{return "skip";}}
 public static bool Output60(){try{return Equals(new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(source)),"storage","settings.json")))["fps"],60);}catch{return false;}}
 public static string TargetRates(string state,int rate){
 if(state=="skip")return state;
 return string.Join(";",state.Split(';').Select((x,i)=>string.Join("|",x.Split('|').Select(k=>k=="-"?"-":"true/"+(i==0?60:rate)))));}
 public static bool Dual(string state){return state!="skip"&&state.Split(';')[1]!="-|-";}
 public static bool SameLayout(string a,string b){
 if(a=="skip"||b=="skip")return a==b;return a.Split(';','|').Select(x=>x=="-").SequenceEqual(b.Split(';','|').Select(x=>x=="-"));}
 public static bool Valid(string state){return state=="skip"||state.Split(';').Length==2&&state.Split(';').All(r=>r.Split('|').Length==2&&r.Split('|').All(k=>Regex.IsMatch(k,@"\A(?:-|(?:true|false)/[0-9]{1,3})\z")));}
 
 // Validate the document first, then track JSON token offsets so unrelated fields keep their original bytes.
 static readonly Regex Token=new Regex(@"""(?:\\.|[^""\\])*""|[{}\[\]:,]|[^\s{}\[\]:,""]+",RegexOptions.Compiled);
 static string Read(string file){return new UTF8Encoding(false,true).GetString(File.ReadAllBytes(file));}
 class Node{
 public Node payload;public string type;public string name;public int section=-1;public Dictionary<string,Match> fields=new Dictionary<string,Match>();}
 static string Field(Match token){return new JavaScriptSerializer().Deserialize<string>(token.Value);}
 static Match[,,] Items(string s){
 new JavaScriptSerializer().DeserializeObject(s.TrimStart('\ufeff'));
 var stack=new Stack<Node>();var records=new Match[2,2,2];var seen=new bool[2,2];
 string pending=null;
 foreach(Match t in Token.Matches(s)){
 string v=t.Value;
 if(v=="{"||v=="["){
 var node=new Node{name=pending,section=stack.Count==0?-1:stack.Peek().section};
 if(stack.Count==2&&stack.Peek().name=="sourceStore")node.section=pending=="sceneSource"?0:pending=="capture"?1:-1;
 stack.Push(node);pending=null;continue;}
 if(v=="}"||v=="]"){
 var parent=stack.Pop();pending=null;
 if(parent.section<0)continue;
 if(parent.name=="payload"&&parent.fields.ContainsKey("exe")&&stack.Count>0){
 if(stack.Peek().payload!=null)throw new Exception("来源包含重复参数。");stack.Peek().payload=parent;continue;}
 if(parent.payload==null||parent.type!="game")continue;
 var n=parent.payload;
 if(!n.fields["exe"].Value.StartsWith("\""))continue;int i=Array.FindIndex(target,x=>x!=null&&string.Equals(x,Field(n.fields["exe"]),StringComparison.OrdinalIgnoreCase));
 if(i<0)continue;
 string label=(i==0?Scene.Name:"Live2D")+(n.section==0?" 场景":" 备用");
 if(seen[i,n.section])throw new Exception(label+"存在多条同名捕获，已停止以免修改错误来源。");
 seen[i,n.section]=true;
 if(!n.fields.ContainsKey("fps")||!n.fields.ContainsKey("fpsLimit")||!Regex.IsMatch(n.fields["fps"].Value,@"^\d{1,3}$")||!Regex.IsMatch(n.fields["fpsLimit"].Value,"^(true|false)$"))throw new Exception(label+"帧率字段异常。");
 records[i,n.section,0]=n.fields["fpsLimit"];records[i,n.section,1]=n.fields["fps"];continue;}
 if(v==","||v==":")continue;
 if(pending==null){if(v.StartsWith("\"")&&stack.Count>0&&t.NextMatch().Value==":")pending=Field(t);continue;}
 var obj=stack.Peek();if(obj.section>=0&&pending=="type"){if(obj.type!=null)throw new Exception("来源类别重复。");obj.type=v.StartsWith("\"")?Field(t):"";}
 if(obj.name=="payload"&&(pending=="exe"||pending=="fps"||pending=="fpsLimit")){
 if(obj.fields.ContainsKey(pending))throw new Exception("捕获字段重复，已停止。");
 obj.fields.Add(pending,t);}
 pending=null;}
 if(Scene.Game==""||!seen[0,0])throw new Exception("未匹配 "+Scene.Name+" 的游戏捕获，保留现有来源。");
 if(!seen[1,0])records[1,1,0]=records[1,1,1]=null;
 return records;}
 static string[] Values(string s){
 var rec=Items(s);return Enumerable.Range(0,2).Select(i=>string.Join("|",Enumerable.Range(0,2).Select(j=>rec[i,j,0]==null?"-":rec[i,j,0].Value+"/"+rec[i,j,1].Value))).ToArray();}
 internal static string Edit(string s,string[] values){
 values=values.Select(x=>x.Contains("|")?x:x+"|"+x).ToArray();
 var b=new StringBuilder(s);var rec=Items(s);var edits=new Dictionary<Match,string>();
 for(int i=0;i<2;i++)for(int j=0;j<2;j++){
 var slot=values[i].Split('|')[j];if(rec[i,j,0]==null&&slot=="-")continue;
 if(rec[i,j,0]==null||slot=="-")throw new Exception("捕获来源结构已改变，请按当前场景重新保存。");var pair=slot.Split('/');
 for(int k=0;k<2;k++)edits.Add(rec[i,j,k],pair[k]);}
 foreach(var e in edits.OrderByDescending(x=>x.Key.Index)){b.Remove(e.Key.Index,e.Key.Length);b.Insert(e.Key.Index,e.Value);}
 string output=b.ToString();if(!Values(output).SequenceEqual(values))throw new Exception("捕获校验失败");return output;}
 internal static string OriginalRates(){
 if(!Scene.Legacy)return File.Exists(seed)?string.Join(";",Values(Read(seed))):Snapshot();foreach(var sub in new[]{"Capture","CaptureDual"}){
 var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MateLite",sub);
 var p=Path.Combine(root,"original.json");
 if(File.Exists(p))return string.Join(";",Values(Read(p)));}
 return Snapshot();}
 public static string Snapshot(){return string.Join(";",Values(Read(source)));}
 public static bool Aligned(){var v=Snapshot();return v==TargetRates(v,60);}
 static bool Compatible(string[] old,string[] initial,string[] last){
 for(int i=0;i<2;i++)for(int k=0;k<2;k++){
 var v=old[i].Split('|')[k];
 if(v!=initial[i].Split('|')[k]&&v!=last[i].Split('|')[k])return false;}
 return true;}
 public static string Verify(){
 if(Values(Read(source)).Any(x=>!x.Contains("-")&&x.Split('|')[0]!=x.Split('|')[1]))return "场景与备用记录不一致，配置有变动。应用后将同步两份记录。";
 if(!File.Exists(current))return "本场景尚未保存捕获方案";
 var wanted=Values(Read(current));var actual=Values(Read(source));
 return wanted.SequenceEqual(actual)?"配置与方案一致，实际抓取帧率待验证":"配置已变动，未自动覆盖。请检查伴侣是否重置了限帧。";}
 public static string Status(){
 var v=Values(Read(source));return Scene.Name+"   "+Label(v[0])+(v[1]=="-|-"?"":"    ·    Live2D   "+Label(v[1]));}
 static string Label(string v){var pair=v.Split('|');if(pair[1]=="-")return LabelOne(pair[0]);if(pair[0]!=pair[1])return "场景 "+LabelOne(pair[0])+" / 备用 "+LabelOne(pair[1]);return LabelOne(pair[0]);}
 static string LabelOne(string v){return v.StartsWith("true/")?v.Split('/')[1]+" FPS":"未限捕获";}
 public static void Set(int rate){SetCore(rate,false);} static void SetCore(int rate,bool simulation){
 if(!simulation)Engine.Check();if(!Engine.Current())throw new Exception("版本不符，请先检查兼容性。");
 if(rate!=0&&rate!=30&&rate!=60)throw new Exception("无效帧率");
 var settings=Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(source)),"storage","settings.json");
 if(rate!=0&&!Equals(new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(settings))["fps"],60))throw new Exception("该方案适配 60 帧输出。");
 var s=Read(source);var old=Values(s);Directory.CreateDirectory(dir);
 if(rate==0&&!File.Exists(seed))throw new Exception("尚未应用捕获方案。");
 if(File.Exists(current)&&!Compatible(old,Values(Read(seed)),Values(Read(current))))throw new Exception("来源已被其他程序调整，保留现有设置。");
 if(rate==30&&old[1]=="-|-")throw new Exception("此场景没有模型捕获来源。");var wanted=rate==0?Values(Read(seed)):TargetRates(string.Join(";",old),rate).Split(';');
 var next=Edit(s,wanted);
 if(next==s){if(rate==0&&File.Exists(current)){File.Delete(current);File.Move(seed,Path.Combine(dir,Guid.NewGuid().ToString("N")+".json"));}return;}
 string tmp=source+"."+Guid.NewGuid().ToString("N")+".tmp";
 string back=Path.Combine(dir,Guid.NewGuid().ToString("N")+".json");
 try{
 if(!File.Exists(seed))File.Copy(source,seed);
 File.WriteAllBytes(tmp,Encoding.UTF8.GetBytes(next));
 if(!simulation)Engine.Check();if(Read(source)!=s)throw new Exception("配置正在写入，请稍后再试。");
 File.Replace(tmp,source,back);
 if(Read(source)!=next)throw new Exception("写入后配置有变化，请检查。");
 File.Copy(source,current,true);
 if(rate==0){File.Delete(current);File.Move(seed,Path.Combine(dir,Guid.NewGuid().ToString("N")+".json"));}
 }finally{if(File.Exists(tmp))File.Delete(tmp);}}
 public static void Test(){
 var s=Read(source);var v=Values(s);foreach(var r in new[]{"30","60"}){var t=Edit(s,new[]{"true/60","true/"+r});if(Edit(t,v)!=s)throw new Exception("回滚测试失败");}
 var compact=new JavaScriptSerializer().Serialize(new JavaScriptSerializer().DeserializeObject(s.TrimStart('\ufeff')));
 var nested=compact.Replace("\"exe\":\"VTube Studio.exe\"","\"exe\":\"VTube Studio.exe\",\"extra\":{\"fps\":12,\"fpsLimit\":false,\"s\":\"} {\"}");
 if(Edit(Edit(nested,new[]{"true/60","true/30"}),v)!=nested)throw new Exception("nested field preservation");
 bool blocked=false;try{Values(compact.Replace("r5apex_dx12.exe","VTube Studio.exe"));}catch{blocked=true;}
 if(!blocked)throw new Exception("ambiguous source accepted");
 string orig=source,d=dir;
 try{
 var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"MateCapture-"+Guid.NewGuid())).FullName;
 dir=Path.Combine(root,"backups");source=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"WBStore")).FullName,"sourceStore.json");
 s=Edit(s,new[]{"false/30|true/60","false/60|true/60"});File.WriteAllBytes(source,Encoding.UTF8.GetBytes(s));File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(root,"storage")).FullName,"settings.json"),"{\"fps\":60}");
 SetCore(60,true);if(!Values(Read(source)).SequenceEqual(new[]{"true/60|true/60","true/60|true/60"}))throw new Exception("capture 60");
 File.WriteAllBytes(source,Encoding.UTF8.GetBytes(Edit(s,new[]{"false/30|true/60","true/60"})));if(!Verify().Contains("变动"))throw new Exception("reset detection");SetCore(30,true);if(!Values(Read(source)).SequenceEqual(new[]{"true/60|true/60","true/30|true/30"}))throw new Exception("capture 30");
 var previous=Read(source);File.WriteAllBytes(source,Encoding.UTF8.GetBytes(Edit(s,new[]{"true/45","true/30"})));
 bool refused=false;try{SetCore(60,true);}catch{refused=true;}if(!refused)throw new Exception("custom capture overwritten");File.WriteAllBytes(source,Encoding.UTF8.GetBytes(previous));
 SetCore(0,true);if(Read(source)!=s)throw new Exception("capture rollback");
 File.Delete(source);File.Delete(Path.Combine(root,"storage","settings.json"));
 foreach(string path in Directory.GetFiles(dir))File.Delete(path);Directory.Delete(dir);Directory.Delete(Path.Combine(root,"storage"));Directory.Delete(Path.Combine(root,"WBStore"));Directory.Delete(root);
 }finally{source=orig;dir=d;}
 }
}
