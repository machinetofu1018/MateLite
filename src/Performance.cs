using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using System.Collections.Generic;
partial class Studio{
 static string reports=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MateLite","Measurements");


 string CaptureInfo(){try{return Capture.Status();}catch(Exception e){return e.Message;}}
 StackPanel PerfPage(){
 var w=this;var p=new StackPanel{Margin=new Thickness(28,4,28,22)};
p.Children.Add(T("捕获与实测",25,ink,true));var statusPanel=new StackPanel();var strip=Box(statusPanel,lav,12,18,12);strip.Margin=new Thickness(0,14,0,2);p.Children.Add(strip);var info=T(CaptureInfo(),15,accent,true);info.Margin=new Thickness(0,0,0,4);statusPanel.Children.Add(info);
 var verify=T("",12,accent);verify.Margin=new Thickness(0,0,0,6);statusPanel.Children.Add(verify);var message=T("伴侣运行时将等待退出后写入，关闭管理器不取消队列。上次任务  "+QueueState(),13,muted);statusPanel.Children.Add(message);
 var refresh=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};string lastState="";
 Action check=delegate{try{info.Text=CaptureInfo();verify.Text=Baseline?"原始对照期间保持捕获设置不变。":Capture.Verify();var now=QueueState();if(lastState!=""&&now!=lastState)message.Text=now;lastState=now;}catch(Exception e){verify.Text=e.Message;}};
 refreshCapture=check;check();refresh.Tick+=delegate{if(section==1&&IsVisible&&recording==null&&guardBtn.IsEnabled&&WindowState!=WindowState.Minimized)check();};w.Closed+=delegate{refresh.Stop();};refresh.Start();
 Action<int> set=delegate(int n){if(n>=0)RequireIdle();
 if(Baseline&&n>=0)throw new Exception("原始对照中，请先恢复优化方案。");if(n<0){CancelQueue();message.Text=QueueState();return;}
 if(n==0&&!Capture.HasSeed){if(File.Exists(pendingFile)){CancelQueue();message.Text="已取消排队，原始配置未更改。";return;}throw new Exception("尚未应用过捕获优化。");}try{Engine.Check();}catch{QueueRate(n);message.Text=QueueState()+"  ·  可以关闭管理器，注销或关机会中断等待。";return;}CancelQueue();Capture.Set(n);File.WriteAllText(resultFile,"最近写入 "+DateTime.Now.ToString("MM-dd HH:mm"));info.Text=CaptureInfo();message.Text="写入后校验通过。重启伴侣后再核对实际捕获。";};
 setRate=set;foreach(int rate in Scene.Model?new[]{60,30,0}:new[]{60,0}){
 int n=rate;var row=new DockPanel();var action=B(n==0?"还原":"应用",n==60?accent:lav,n==60?white:accent,delegate{set(n);});action.IsEnabled=Capture.Optional()!="skip"&&(n==0||Capture.Output60())&&(n!=30||Capture.Dual(Capture.Optional()));Put(row,action,Dock.Right);
 var sp=new StackPanel();sp.Children.Add(T(n==60?"当前来源 60 帧":n==30?"游戏 60 帧    /    模型 30 帧":"恢复原始捕获设置",16,ink,true));
 sp.Children.Add(T(n==60?"匹配当前 60 帧推流，减少多余的捕获请求。":n==30?"进一步减少模型画面采样，直播中的模型流畅度可能降低。":"只还原这两个来源的捕获帧率字段，保留其他场景变化。",13,muted));row.Children.Add(sp);
 var block=Box(row,white,12,16,15);block.Margin=new Thickness(0,10,0,0);p.Children.Add(block);}
 var cancel=B("取消自动应用",lav,accent,delegate{set(-1);});cancel.Margin=new Thickness(0,9,0,0);cancel.HorizontalAlignment=HorizontalAlignment.Left;p.Children.Add(cancel);cancel.Visibility=File.Exists(pendingFile)?Visibility.Visible:Visibility.Collapsed;refresh.Tick+=delegate{if(section==1&&IsVisible&&WindowState!=WindowState.Minimized)cancel.Visibility=File.Exists(pendingFile)?Visibility.Visible:Visibility.Collapsed;};
 var title=T("游戏实测",19,ink,true);title.Margin=new Thickness(0,18,0,7);p.Children.Add(title);
 p.Children.Add(T("开启降载后点同局对比，10 秒内切回游戏，保持同一视角 85 秒。手动记录为准备 8 秒、采集 30 秒。没有 RTSS 时比较负载，帧率数据按可用性补充。",13,muted));
 var line=new WrapPanel{Margin=new Thickness(0,12,0,10)};p.Children.Add(line);
 AutoRow(p,line);var result=T(Results(),14,ink);result.LineHeight=24;p.Children.Add(Box(result,white,12,17,14));
 foreach(string x in new[]{"优化前","优化后"}){
 string label=x;var b=B("手动记录"+x,lav,accent,delegate{});b.Margin=new Thickness(0,0,10,0);
 b.Click+=async delegate{line.IsEnabled=false;try{
 await Measure(result,label);
 }catch(Exception e){result.Text=e.Message;}finally{line.IsEnabled=true;}};line.Children.Add(b);}
return p;}
 static string Results(){var a=new List<string>();foreach(string k in new[]{"优化前","优化后"}){string f=Path.Combine(reports,k+".txt");if(File.Exists(f))a.Add(File.ReadAllText(f));} if(a.Count==0)return "暂无手动记录。每轮原始数据与诊断保存在独立目录。";
 return CompareText(a);}
 static string CompareText(List<string> a){var output=string.Join("\n\n",a);
 if(a.Count==2){
 var values=a.Select(x=>System.Text.RegularExpressions.Regex.Matches(x.Split('\n')[0],@"([0-9]+[.,]?[0-9]*) FPS").Cast<System.Text.RegularExpressions.Match>().Select(m=>double.Parse(m.Groups[1].Value.Replace(',','.'),CultureInfo.InvariantCulture)).ToArray()).ToArray();
 if(a.All(x=>x.Split('\n')[0].Contains("1% Low"))&&values.All(x=>x.Length>=2&&x[0]>0&&x[1]>0))output=string.Format("平均帧率变化  {0:+0.0;-0.0;0}%      1% Low 变化  {1:+0.0;-0.0;0}%\n\n",100*(values[1][0]/values[0][0]-1),100*(values[1][1]/values[0][1]-1))+output;}
 return output;}
 static string Parse(string[] lines,int minimumMs=24000){
 if(lines.Length<2)throw new Exception("没有可用的游戏帧数据。");
 var heads=lines[0].Split(',');int t=Array.FindIndex(heads,x=>x.Trim('"').Equals("MsBetweenPresents",StringComparison.OrdinalIgnoreCase)),s=Array.FindIndex(heads,x=>x.Trim('"')=="SwapChainAddress");
 if(t<0||s<0)throw new Exception("未识别的 PresentMon 格式。");
 var groups=lines.Skip(1).Select(x=>x.Split(',')).Where(x=>x.Length==heads.Length).GroupBy(x=>x[s]).OrderByDescending(g=>g.Count()).ToArray();if(groups.Length==0)throw new Exception("没有有效的交换链。");var frames=groups.First().Select(x=>{return Number(x[t]);}).Where(x=>x>0).OrderByDescending(x=>x).ToArray();
 if(frames.Length<300||frames.Sum()<minimumMs)throw new Exception("有效帧不足，未采用本次结果。");
 return string.Format("平均 {0:F1} FPS      1% Low  {1:F1} FPS      P99  {3:F2} ms    超 8.33 ms  {4} 帧    超 33.3 ms  {2} 帧",1000/frames.Average(),1000/frames.Take((frames.Length+99)/100).Average(),frames.Count(x=>x>1000.0/30),frames[frames.Length/100],frames.Count(x=>x>1000.0/120));}
}
