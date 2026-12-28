using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;
partial class Studio{
 static ControlTemplate SwitchTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'><DockPanel><Border DockPanel.Dock='Right' Name='Track' Width='44' Height='24' CornerRadius='12' Background='#55535F'><Border Name='Dot' Width='18' Height='18' Background='#F5F2F5' CornerRadius='9' Margin='3' HorizontalAlignment='Left'/></Border><ContentPresenter VerticalAlignment='Center'/></DockPanel><ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='Track' Property='Background' Value='#F2ABC0'/><Setter TargetName='Dot' Property='Background' Value='#402230'/><Setter TargetName='Dot' Property='HorizontalAlignment' Value='Right'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter TargetName='Track' Property='Opacity' Value='0.5'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
 CheckBox hardware,pressure,delayed;
 TextBlock detail;
 Button power;
 CheckBox[] Policies{get{return new[]{lower,minimize,always,hardware,pressure,delayed,backgroundThreads};}}
 string prefs=Path.Combine(runtimeDir,"policy.txt");
 StackPanel PolicyPage(){
 var p=new StackPanel{Margin=new Thickness(28,4,28,22)};
 var top=new DockPanel();power=B("开启降载",accent,white,ToggleGuard);Put(top,power,Dock.Right);
 top.Children.Add(T("后台与内存",25,ink,true));p.Children.Add(top);
 detail=T("",14,accent,true);detail.Margin=new Thickness(0,14,0,6);p.Children.Add(detail);
 hardware=Choice("硬件检测降载",false);pressure=Choice("低内存保护",true);delayed=Choice("延迟 5 秒生效",true);
 backgroundThreads=Choice("网页后台线程降载（实验）",false);string[] notes={"仅调整伴侣的网页渲染进程，启用低于正常优先级与系统支持的节能调度。弹幕可能延迟。","最小化伴侣主窗口。手动展开后，本轮不再收起。无法保证停止预览渲染。","伴侣在后台时均可触发，切回伴侣恢复。关闭此项时只在 游戏 前台触发。","仅调整伴侣安装目录内的硬件信息、显卡检测和系统统计进程。硬件数据可能延迟。","可用内存低于 2 GB 时降低伴侣界面的内存优先级，回升到 4 GB 或退出降载时恢复。","避免短暂切换窗口触发降载。实际生效时间受轮询间隔影响。","仅对已确认的伴侣网页后台工作线程降一级，跳过主线程和未知名称。部分版本没有匹配项，实际数量见顶部。"};
 var all=Policies;
 if(File.Exists(prefs)){try{string s=File.ReadAllText(prefs);if(Regex.IsMatch(s,"^[01]{6,7}$"))for(int i=0;i<s.Length;i++)all[i].IsChecked=s[i]=='1';}catch{}}
 for(int i=0;i<all.Length;i++){
 var c=all[i];c.Template=SwitchTemplate;c.FontSize=15;c.FontWeight=FontWeights.SemiBold;
 c.Click+=delegate{SavePolicies();};
 var col=new StackPanel();col.Children.Add(c);var t=T(notes[i],13,muted);t.Margin=new Thickness(0,6,0,0);col.Children.Add(t);
 var card=Box(col,white,13,18,15);card.Margin=new Thickness(0,10,0,0);p.Children.Add(card);}
 var preset=B("选用 游戏 策略",lav,mint,delegate{lower.IsChecked=minimize.IsChecked=hardware.IsChecked=pressure.IsChecked=delayed.IsChecked=true;always.IsChecked=false;SavePolicies();});preset.Margin=new Thickness(0,12,0,0);preset.HorizontalAlignment=HorizontalAlignment.Left;p.Children.Add(preset);preset.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled"){Source=lower});
 var hint=T("仅保存选择。点击「开启降载」或在总览选择「优化启动」后生效。",13,muted);hint.Margin=new Thickness(0,16,0,0);p.Children.Add(hint);PolicyStatus();return p;}
 void SavePolicies(){try{Directory.CreateDirectory(runtimeDir);File.WriteAllText(prefs,string.Concat(Policies.Select(x=>x.IsChecked==true?"1":"0")));}catch{MessageBox.Show("偏好未保存");}}
 void PolicyStatus(){
 power.Content=guardBtn.Content;foreach(var c in Policies)c.IsEnabled=guard==null;
 detail.Text="系统可用 "+(FreeMB()/1024.0).ToString("F1")+" GB     /     "+(guard==null?"待开启":guardLine.Text+"     硬件降载 "+bus.ReadInt32(52)+"     内存降载 "+bus.ReadInt32(48));}
 static string lab=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"webcast_mate\WBStore\mateLabStore.json");
 static string[] fields={"enableAISummary","enableAiComment","enableVoiceTrigger","gameHighlightEnabled","gameHighlightBacktrackingEnabled"};
 static bool[] Flags(string s){
 var j=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(s.TrimStart('\ufeff'));
 var data=(Dictionary<string,object>)j["mateLabStore"];return fields.Select(k=>(bool)data[k]).ToArray();}
 static string EditLab(string s,bool[] prev,bool[] next){
 if(!Flags(s).SequenceEqual(prev))throw new Exception("设置已改变，请重新读取。");
 for(int i=0;i<fields.Length;i++)if(prev[i]!=next[i]){
 var rx=new Regex("(\""+fields[i]+"\"\\s*:\\s*)(true|false)\\b");
 if(rx.Matches(s).Count!=1)throw new Exception("字段重复，已取消。");
 s=rx.Replace(s,"$1"+(next[i]?"true":"false"));}
 if(!Flags(s).SequenceEqual(next))throw new Exception("校验失败");return s;}
 static void SaveLab(string path,bool[] before,bool[] after,string dir){
 if(path==lab&&!Engine.Current())throw new Exception("伴侣已更新，请先检查版本。");
 if(path==lab&&Gifts.Busy())throw new Exception("请完全退出伴侣再应用。");
 var bytes=File.ReadAllBytes(path);var edited=Encoding.UTF8.GetBytes(EditLab(Gifts.Read(bytes),before,after));
 Directory.CreateDirectory(dir);var tmp=path+"."+Guid.NewGuid()+".tmp";
 try{File.WriteAllBytes(tmp,edited);if((path==lab&&Gifts.Busy())||!File.ReadAllBytes(path).SequenceEqual(bytes))throw new Exception("伴侣状态已改变");
 File.Replace(tmp,path,Path.Combine(dir,"Lab-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff")+".bak"));
 if(!edited.SequenceEqual(File.ReadAllBytes(path)))throw new Exception("设置已更新，请重新读取。");}finally{if(File.Exists(tmp))File.Delete(tmp);}}
 Action reloadLab;
 StackPanel LabPage(){
 var p=new StackPanel{Margin=new Thickness(28,4,28,22)};
 var head=new DockPanel();Put(head,B("重新读取",lav,accent,()=>reloadLab()),Dock.Right);head.Children.Add(T("AI 与精彩时刻",25,ink,true));p.Children.Add(head);
 var summary=T("",14,accent,true);summary.Margin=new Thickness(0,16,0,6);p.Children.Add(summary);
 var names=new[]{"AI 直播总结","AI 评论建议","语音触发","游戏精彩时刻","精彩时刻回溯"};
 var notes=new[]{"下播总结。关闭后对局内收益未知。","按评论生成回复建议。","伴侣的语音触发设置，与麦克风采集分开。","伴侣内的游戏高光功能。","依赖精彩时刻。关闭高光时一并关闭回溯。"};
 var checks=new CheckBox[5];bool[] original=null;
 for(int i=0;i<5;i++){var row=new DockPanel();var c=checks[i]=Choice("启用",false);c.Template=SwitchTemplate;c.Content="";c.VerticalAlignment=VerticalAlignment.Center;Put(row,c,Dock.Right);
 var col=new StackPanel();col.Children.Add(T(names[i],16,ink,true));var note=T(notes[i],13,muted);note.Margin=new Thickness(0,5,0,0);col.Children.Add(note);row.Children.Add(col);
 var b=Box(row,white,12,18,14);b.Margin=new Thickness(0,10,0,0);p.Children.Add(b);}
 var bar=new WrapPanel{Margin=new Thickness(0,18,0,15)};p.Children.Add(bar);
 var apply=B("应用选择",accent,white,delegate{
 RequireIdle();var next=checks.Select(c=>c.IsChecked==true).ToArray();if(original.SequenceEqual(next))return;
 if(MessageBox.Show("将备份配置并修改 "+original.Where((x,i)=>x!=next[i]).Count()+" 项，确认应用？","伴侣轻跑",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
 SaveLab(lab,original,next,runtimeDir);reloadLab();});
 bar.Children.Add(apply);
 var off=B("预选全部关闭",lav,accent,delegate{foreach(var c in checks)c.IsChecked=false;});off.Margin=new Thickness(10,0,10,0);bar.Children.Add(off);
 bar.Children.Add(B("查看语音识别插件",white,accent,delegate{Switch(3);Go(0);search.Text="语音识别";}));
 p.Children.Add(T("粉色表示开启。这里只修改伴侣已保存的功能设置，无法确认所有分析模型均停止。不会改动 VTube Studio 或 NVIDIA 面捕。",13,muted));
 checks[3].Click+=delegate{if(checks[3].IsChecked!=true)checks[4].IsChecked=false;};
 checks[4].Click+=delegate{if(checks[4].IsChecked==true)checks[3].IsChecked=true;};
 reloadLab=delegate{try{original=Flags(Gifts.Read(File.ReadAllBytes(lab)));for(int i=0;i<5;i++)checks[i].IsChecked=original[i];
 summary.Text="磁盘配置    "+original.Count(x=>x)+" / 5 项开启     ·     完全退出伴侣后可写入";bar.IsEnabled=true;}
 catch{summary.Text="无法识别本机设置，已锁定写入。";bar.IsEnabled=false;}};
 reloadLab();return p;}
}
