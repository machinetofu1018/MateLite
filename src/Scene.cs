using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
static class Scene{
 public const string Apex="r5apex_dx12";
 static string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MateLite");
 static string file=Path.Combine(root,"game.txt");
 public static string Game=Apex;
 public static bool Model=true;
 public static bool Legacy{get{return Game.Equals(Apex,StringComparison.OrdinalIgnoreCase)&&Model;}}
 public static string Name{get{return Game==""?"未选择游戏":Game.Equals(Apex,StringComparison.OrdinalIgnoreCase)?"APEX":Game;}}
 public static string Title{get{return Name+(Model?"  +  Live2D":"  ·  普通直播");}}
 public static string Exe{get{return Game+".exe";}}
 public static string Key{get{
 if(Legacy)return "legacy";
 using(var h=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(Exe.ToUpperInvariant()+(Model?"|V":"|G")))).Replace("-","").Substring(0,24);}}
 public static string Scoped(string folder){return Legacy?Path.Combine(root,folder):Path.Combine(root,"Games",Key,folder);}
 public static string Normalize(string text){
 var name=text.Trim().Trim('"');
 if(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-4);
 if(name.Length==0||name.Length>150||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.Trim(' ','.')!=name||
 new[]{"VTube Studio","直播伴侣","直播伴侣 Launcher","MediaSDK_Server","ExpressionApp","obs64","livehime","MateLiteSuite","MateTest","explorer","System","Idle","dwm","RTSS","MSIAfterburner"}.Contains(name,StringComparer.OrdinalIgnoreCase))throw new Exception("请选择游戏主程序，或填写文件名，例如 Game.exe。");
 return name;}
 public static void Load(bool test){
 if(test){Game=Apex;Model=true;return;}
 if(File.Exists(file))try{var lines=File.ReadAllLines(file);if(lines.Length==2&&(lines[1]=="1"||lines[1]=="0")){Game=Normalize(lines[0]);Model=lines[1]=="1";return;}}catch{}
 var sources=Discover();Model=sources.Remove("VTube Studio");
 Game=sources.Count==1?sources.First():"";
 if(File.Exists(Path.Combine(root,"Profiles","baseline.json"))||File.Exists(Path.Combine(root,"pending-capture.txt"))){Game=Apex;Model=true;}
 }
 public static Dictionary<string,bool> Recent(){
 var result=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
 try{foreach(string entry in File.ReadAllLines(Path.Combine(root,"recent-games.txt")).Take(10)){
 if(entry.Length>2&&entry[1]=='|')result[Normalize(entry.Substring(2))]=entry[0]=='1';}}catch{}return result;}
 public static void Save(){
 string name=Normalize(Game);Directory.CreateDirectory(root);
 string tmp=file+"."+Guid.NewGuid()+".tmp";
 try{File.WriteAllLines(tmp,new[]{name,Model?"1":"0"});if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);try{var previous=Recent();previous.Remove(name);File.WriteAllLines(Path.Combine(root,"recent-games.txt"),new[]{(Model?"1|":"0|")+name}.Concat(previous.Take(9).Select(p=>(p.Value?"1|":"0|")+p.Key)));}catch{}}finally{if(File.Exists(tmp))File.Delete(tmp);}}
 public static HashSet<string> Discover(){
 var list=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 try{
 var obj=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Capture.source));
 var store=(Dictionary<string,object>)obj["sourceStore"];
 Collect(store["sceneSource"],list);
 }catch{}return list;}
 static void Collect(object item,HashSet<string> list){
 var d=item as Dictionary<string,object>;var a=item as object[];
 if(a!=null)foreach(var i in a)Collect(i,list);
 if(d==null)return;object t,p,e;
 if(d.TryGetValue("type",out t)&&Equals(t,"game")&&d.TryGetValue("payload",out p)&&p is Dictionary<string,object>&&((Dictionary<string,object>)p).TryGetValue("exe",out e)&&e is string){
 string name=(string)e;
 if(name.Equals("VTube Studio.exe",StringComparison.OrdinalIgnoreCase))list.Add("VTube Studio");
 else try{list.Add(Normalize(name));}catch{}}
 foreach(var i in d.Values)Collect(i,list);}
}
partial class Studio{
 delegate bool WindowVisitor(IntPtr hwnd,IntPtr param);
 [DllImport("user32.dll")]static extern bool EnumWindows(WindowVisitor visitor,IntPtr param);
 [DllImport("user32.dll")]static extern int GetWindowTextLengthW(IntPtr hwnd);
 static HashSet<int> WindowPids(){
 var ids=new HashSet<int>();
 EnumWindows((h,l)=>{if(IsWindowVisible(h)&&GetWindowTextLengthW(h)>0){int id;GetWindowThreadProcessId(h,out id);ids.Add(id);}return true;},IntPtr.Zero);return ids;}
 static Process GameProcess(){
 if(Scene.Game=="")throw new Exception("请先在运行总览选择游戏。");
 var games=Process.GetProcessesByName(Scene.Game);
 if(games.Length==1)return games[0];
 var ids=WindowPids();var visible=games.Where(x=>ids.Contains(x.Id)).ToArray();
 foreach(var p in games)if(visible.Length!=1||p.Id!=visible[0].Id)p.Dispose();
 if(visible.Length==1)return visible[0];
 throw new Exception(games.Length==0?"尚未检测到 "+Scene.Exe+"。先启动游戏或在运行总览切换目标。":"多个同名游戏窗口，无法区分。请只保留一个目标窗口。");}
 static void BindScene(){
 Capture.Configure();reports=Scene.Scoped("Measurements");Meter.names[3]=Scene.Game;Meter.labels[3]=Scene.Name;}
 Border scenePanel;TextBox sceneInput;CheckBox showVts;WrapPanel gamesPanel;
 void RefreshGames(){
 gamesPanel.Children.Clear();var list=Scene.Discover();list.Remove("VTube Studio");
 var windows=WindowPids();var visible=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 foreach(var p in Process.GetProcesses())using(p)try{if(windows.Contains(p.Id))visible.Add(Scene.Normalize(p.ProcessName));}catch{}
 var history=Scene.Recent();foreach(string n in list.Concat(history.Keys).Concat(visible.OrderBy(x=>x)).Distinct(StringComparer.OrdinalIgnoreCase)){
 string id=n;var b=B((list.Contains(n)?"来源  ":history.ContainsKey(n)?"最近  ":"")+n,lav,accent,()=>{sceneInput.Text=id+".exe";bool model;showVts.IsChecked=history.TryGetValue(id,out model)&&model;});b.FontSize=12;b.Padding=new Thickness(10,6,10,6);b.Margin=new Thickness(0,0,6,6);gamesPanel.Children.Add(b);}}
 void ApplyGame(){
 RequireIdle();if(guard!=null||Baseline||File.Exists(pendingFile))throw new Exception("请先停止降载、返回 B 方案并完成或取消待写入的捕获任务。");
 if(order.Any(Diff))throw new Exception("请先在功能管理应用或撤销待处理选择。");
 string game=Scene.Normalize(sceneInput.Text);bool model=showVts.IsChecked==true;
 if(game.Equals(Scene.Game,StringComparison.OrdinalIgnoreCase)&&model==Scene.Model){scenePanel.Visibility=Visibility.Collapsed;return;}
 if(MessageBox.Show(this,"切换到 "+game+(model?" + Live2D":" · 普通直播")+"？\n仅保存游戏选择并重新加载窗口。直播伴侣的来源、已应用的插件和全局开关保持不变。未应用的界面选择会重置。","直播场景",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
 string old=Scene.Game;bool previous=Scene.Model;Studio next=null;
 try{
 Scene.Game=game;Scene.Model=model;BindScene();
 next=new Studio{WindowStartupLocation=WindowStartupLocation.Manual,Left=Left,Top=Top,Width=Width,Height=Height};
 next.InstallDesktop(false);Scene.Save();next.Show();if(WindowState==WindowState.Maximized)next.WindowState=WindowState.Maximized;
 Application.Current.MainWindow=next;
 }catch{if(next!=null)next.Close();Scene.Game=old;Scene.Model=previous;BindScene();if(old!="")Scene.Save();throw;}
 Close();}
 Border GamePanel(){
 var panel=new StackPanel();
 panel.Children.Add(T("选择游戏主程序",16,ink,true));
 var row=new DockPanel{Margin=new Thickness(0,10,0,10)};
 Put(row,B("保存场景",accent,white,ApplyGame),Dock.Right);
 var scan=B("刷新窗口",lav,mint,RefreshGames);scan.Margin=new Thickness(0,0,8,0);Put(row,scan,Dock.Right);
 showVts=Choice("使用 VTube Studio",Scene.Model);showVts.VerticalAlignment=VerticalAlignment.Center;showVts.Margin=new Thickness(10,0,10,0);Put(row,showVts,Dock.Right);
 sceneInput=new TextBox{Text=Scene.Game==""?"":Scene.Exe,Background=C(pale),Foreground=C(ink),BorderThickness=new Thickness(0),FontSize=14,CaretBrush=C(accent),VerticalContentAlignment=VerticalAlignment.Center};
 row.Children.Add(Box(sceneInput,pale,8,12,9));panel.Children.Add(row);
 gamesPanel=new WrapPanel();panel.Children.Add(new ScrollViewer{Content=gamesPanel,MaxHeight=120,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
 var note=T("选伴侣已有来源、运行中的游戏窗口，或输入 Game.exe。不要选启动器。屏幕采集也能降载和记录，来源设置保持不变。",13,muted);note.LineHeight=21;panel.Children.Add(note);
 var card=Box(panel,white,13,18,14);card.Margin=new Thickness(0,0,0,12);card.Visibility=Scene.Game==""?Visibility.Visible:Visibility.Collapsed;if(Scene.Game=="")RefreshGames();return card;}
 void SceneButton(DockPanel row){
 var b=B("切换游戏",lav,mint,()=>{bool open=scenePanel.Visibility!=Visibility.Visible;scenePanel.Visibility=open?Visibility.Visible:Visibility.Collapsed;if(open)RefreshGames();});
 b.Margin=new Thickness(0,0,10,0);Put(row,b,Dock.Right);}
}
