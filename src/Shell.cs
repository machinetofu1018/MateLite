using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
partial class Studio{
 const string title="伴侣轻跑 · MateLite 0.4 预览版",mint=accent;
 int section;Grid deck=new Grid();StackPanel sidebar=new StackPanel();
 Button[] tabs=new Button[9];TextBlock[] stats=new TextBlock[4];
 TextBlock activity,guardLine,configLine,alert;Button run,guardBtn;
 CheckBox minimize,lower,always;
 DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
 MemoryMappedFile memory;MemoryMappedViewAccessor bus;Process guard;
 IntPtr gpu;
 [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlInit_v2();
 [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlShutdown();
 [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr d);
 [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr d,out ulong data);
 [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetEncoderUtilization(IntPtr d,out uint data,out uint period);
 static ScrollViewer Scroller(FrameworkElement e){return new ScrollViewer{Content=e,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};}
 void Switch(int index){
 section=index;
 for(int i=0;i<tabs.Length;i++){
 SelectNav(i,i==index);
 deck.Children[i].Visibility=i==index?Visibility.Visible:Visibility.Collapsed;}
 if(index==8&&IsLoaded)UpdateDeep();if(index==7)ReviewMatch();if(index==6)RefreshProfiles();if(index==0){((ScrollViewer)deck.Children[0]).ScrollToTop();RefreshHome();if(IsLoaded)Scan();}if(index==1&&refreshCapture!=null)refreshCapture();
 if(index==3&&!order.Any(Diff)){LoadData();Draw(false);}
 }
 void RefreshHome(){
 string d=SafeRead(Driver.State).Replace("界面进程上限  ","界面 ").Replace("未创建专用限帧配置","界面未限帧");
  try{var cfg=Gifts.Settings(Gifts.Read(File.ReadAllBytes(Gifts.file)));var changed=File.Exists(Gifts.state)&&File.ReadAllLines(Gifts.state).Any(k=>cfg.ContainsKey(k)&&(bool)cfg[k]);
 alert.Text=changed?"部分礼物或消息效果已开启    查看设置  →":"";
 alert.Visibility=changed?Visibility.Visible:Visibility.Collapsed;}catch{alert.Text="未能检查礼物设置";alert.Visibility=Visibility.Visible;}
 if(Baseline)alert.Visibility=Visibility.Collapsed;
 if(launchPlan!=null)launchPlan.Visibility=Baseline||lastOn==true?Visibility.Collapsed:Visibility.Visible;
 Route();configLine.Text=d+"     /     "+CaptureInfo();
 }
 public Studio(){
 Title=title;FontFamily=new FontFamily("Microsoft YaHei UI");UseLayoutRounding=true;Background=C(pale);
 WindowStartupLocation=WindowStartupLocation.CenterScreen;Width=Math.Min(1220,SystemParameters.WorkArea.Width);Height=Math.Min(925,SystemParameters.WorkArea.Height);MinWidth=970;MinHeight=650;
 var ico=BitmapDecoder.Create(typeof(Studio).Assembly.GetManifestResourceStream("logo.ico"),BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames.Last();Icon=ico;
 BuildFrame(ico);
 MakeModules();deck.Children.Add(Scroller(Home()));deck.Children.Add(Scroller(PerfPage()));deck.Children.Add(Scroller(RenderPage()));deck.Children.Add(modules);deck.Children.Add(Scroller(PolicyPage()));deck.Children.Add(Scroller(LabPage()));deck.Children.Add(Scroller(ComparePage()));deck.Children.Add(Scroller(MatchPage()));deck.Children.Add(Scroller(DeepPage()));Switch(0);Loaded+=delegate{Scan();((ScrollViewer)deck.Children[0]).ScrollToTop();};
 try{if(nvmlInit_v2()==0)nvmlDeviceGetHandleByIndex_v2(0,out gpu);}catch{}
 clock.Tick+=delegate{GuardStatus();DesktopStatus();if(section==4&&IsVisible&&WindowState!=WindowState.Minimized)PolicyStatus();if(section==8&&IsVisible&&WindowState!=WindowState.Minimized)LiveBudget();};clock.Start();
 Closed+=delegate{clock.Stop();StopGuard();if(gpu!=IntPtr.Zero)try{nvmlShutdown();}catch{}};
 }
 StackPanel Home(){
 var p=new StackPanel{Margin=new Thickness(28,4,28,22)};
 var top=new DockPanel{Margin=new Thickness(0,0,0,12)};
 launchPlan=B("优化启动",accent,white,()=>Launch(true));Put(top,launchPlan,Dock.Right);
 run=B("普通启动",white,ink,()=>Launch(false));run.Margin=new Thickness(0,0,10,0);Put(top,run,Dock.Right);
 SceneButton(top);top.Children.Add(T("运行总览",25,ink,true));p.Children.Add(top);scenePanel=GamePanel();p.Children.Add(scenePanel);
 p.Children.Add(DashboardHero());
 alert=T("",12,amber,false);alert.Background=Brushes.Transparent;alert.Padding=new Thickness(0,0,0,0);alert.HorizontalAlignment=HorizontalAlignment.Left;alert.Cursor=Cursors.Hand;alert.MouseLeftButtonUp+=delegate{Switch(3);Go(1);};alert.Margin=new Thickness(2,9,2,0);p.Children.Add(alert);var tiles=new System.Windows.Controls.Primitives.UniformGrid{Columns=4,Margin=new Thickness(0,14,0,14)};
 var keys=new[]{"直播伴侣 CPU","模型与面捕 CPU","GPU 利用率","视频编码器"};var colors=new[]{mint,"#CBAACD","#B5BCD8",amber};
 if(!Scene.Model){tiles.Columns=3;keys[1]="";}for(int i=0;i<4;i++){var col=new StackPanel();var head=new DockPanel();Put(head,Glyph(new[]{0xE9D9,0xE77B,0xE7F4,0xE714}[i],colors[i],15),Dock.Right);head.Children.Add(T(keys[i],13,muted,true));col.Children.Add(head);
 stats[i]=T("—",25,ink,true);stats[i].Margin=new Thickness(0,6,0,0);var row=new DockPanel();Put(row,Spark(i,colors[i]),Dock.Right);row.Children.Add(stats[i]);col.Children.Add(row);var block=Box(col,white,0,19,0);block.BorderThickness=new Thickness(i==0?0:1,0,0,0);block.BorderBrush=C("#403D46");if(i!=1||Scene.Model)tiles.Children.Add(block);}
 var metricBox=Box(tiles,white,13,0,0);metricBox.Margin=new Thickness(0,12,0,12);p.Children.Add(metricBox);
 p.Children.Add(Evidence());var control=new StackPanel();var block2=Box(control,white,14,18,12);block2.Margin=new Thickness(0,0,0,14);p.Children.Add(block2);
 var line=new DockPanel();guardBtn=B("开启降载",accent,white,ToggleGuard);Put(line,guardBtn,Dock.Right);var labels=new StackPanel();labels.Children.Add(T("游戏降载",17,ink,true));
 guardLine=T("在「后台与内存」中选择生效条件和降载方式。",13,muted);guardLine.Margin=new Thickness(0,5,0,0);labels.Children.Add(guardLine);line.Children.Add(labels);control.Children.Add(line);
 
 lower=Choice("降低界面 CPU 优先级",true);minimize=Choice("收起伴侣主窗口",false);always=Choice("持续降载（不限游戏）",false);
 var settings=B("调整策略",lav,mint,()=>Switch(4));settings.Margin=new Thickness(0,0,9,0);line.Children.Insert(1,settings);DockPanel.SetDock(settings,Dock.Right);
 LivePanel(p,this);
 return p;}
 static CheckBox Choice(string name,bool on){return new CheckBox{Template=OptionStyle,Cursor=Cursors.Hand,Content=name,IsChecked=on,FontSize=13,Foreground=C(ink),Margin=new Thickness(0,0,22,1)};}
 bool? lastOn;void UpdateHome(double[,] r){
 bool on=r[0,0]>=0||r[1,0]>=0;
 if(lastOn.HasValue&&lastOn.Value!=on){RefreshHome();if(IsLoaded)Scan();}lastOn=on;activity.Text=on?(!(r[3,0]<0)?"游戏与直播伴侣运行中":"直播伴侣运行中"):"直播伴侣未启动";
 run.Content=on?"伴侣已运行":"普通启动";run.IsEnabled=!on;launchPlan.Visibility=on||Baseline?Visibility.Collapsed:Visibility.Visible;
 stats[0].Text=on?(Math.Max(0,r[0,0])+Math.Max(0,r[1,0])).ToString("F1")+"%":"—";
 stats[1].Text=r[2,0]<0&&r[4,0]<0?"—":(Math.Max(0,r[2,0])+Math.Max(0,r[4,0])).ToString("F1")+"%";
 for(int i=0;i<2;i++)if(stats[i].Text.Contains("NaN"))stats[i].Text="—";
 stats[2].Text=stats[3].Text="—";
 try{ulong val;uint a,b;if(gpu!=IntPtr.Zero){if(nvmlDeviceGetUtilizationRates(gpu,out val)==0)stats[2].Text=(uint)val+"%";if(nvmlDeviceGetEncoderUtilization(gpu,out a,out b)==0)stats[3].Text=a+"%";}}catch{}
 }
 readonly System.Windows.Shapes.Polyline[] traces=new System.Windows.Shapes.Polyline[4];
 readonly Queue<double>[] samples=new Queue<double>[4];
 FrameworkElement Spark(int i,string color){
 var plot=traces[i]=new System.Windows.Shapes.Polyline{Stroke=C(color),StrokeThickness=1.8,Width=62,Height=29,StrokeLineJoin=PenLineJoin.Round,VerticalAlignment=VerticalAlignment.Bottom};
 samples[i]=new Queue<double>();plot.ToolTip="最近 30 个样本，纵轴随峰值调整";return plot;}
 void DrawTraces(){
 for(int i=0;i<4;i++){double v;var q=samples[i];if(double.TryParse(stats[i].Text.TrimEnd('%'),out v)){q.Enqueue(v);if(q.Count>30)q.Dequeue();}else q.Clear();
 double max=Math.Max(5,q.DefaultIfEmpty().Max());traces[i].Points=new PointCollection(q.Select((x,j)=>new Point(q.Count<2?60:2+58.0*j/(q.Count-1),27-24*x/max)));}}
 void ToggleGuard(){if(guard==null&&Scene.Game==""&&always.IsChecked!=true)throw new Exception("请先在总览选择游戏。");if(recording!=null&&guard==null)throw new Exception("请在记录前开启降载。");
 if(guard!=null){StopGuard();return;}if(Baseline&&!TunedPlan)throw new Exception("当前为原始对照。请先在方案对比中恢复优化方案。");
 if(lower.IsChecked!=true&&minimize.IsChecked!=true&&hardware.IsChecked!=true&&pressure.IsChecked!=true&&backgroundThreads.IsChecked!=true)throw new Exception("请在后台与内存中至少选择一项降载措施。");
 StartGuard(true);}
 void StartGuard(bool elevated){
 string key="MateLite"+Guid.NewGuid().ToString("N");memory=MemoryMappedFile.CreateNew("Local\\"+key,96);bus=memory.CreateViewAccessor();bus.Write(64,backgroundThreads.IsChecked==true?1:0);
 bus.Write(28,hardware.IsChecked==true?1:0);bus.Write(32,pressure.IsChecked==true?1:0);bus.Write(36,delayed.IsChecked==true?5:0);
 bus.Write(4,minimize.IsChecked==true?1:0);bus.Write(8,lower.IsChecked==true?1:0);bus.Write(0,always.IsChecked==true?2:1);
 try{var launch=new ProcessStartInfo(Self,"worker "+Process.GetCurrentProcess().Id+" "+key){UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden};if(elevated&&adminMode.IsChecked==true)launch.Verb="runas";guard=Process.Start(launch);
 guardBtn.Content="停止并还原";lower.IsEnabled=minimize.IsEnabled=always.IsEnabled=false;GuardStatus();PolicyStatus();}
 catch{StopGuard();throw;}}
 void GuardStatus(){
 if(guard==null)return;
 if(guard.HasExited){StopGuard();guardLine.Text="降载已退出，请检查权限或其他运行实例。";return;}
 var code=bus.ReadInt32(12);if(bus.ReadInt32(80)==3){mode.Text="●   保护暂停";guardLine.Text="采样超时或捕获、编码、调度异常。请结束记录并检查伴侣。";return;}var waiting=bus.ReadInt32(80)==1;mode.Text=waiting?"●   动态待命":bus.ReadInt32(56)!=0?"●   实测暂停中":bus.ReadInt32(44)==1?(bus.ReadInt32(16)+bus.ReadInt32(48)+bus.ReadInt32(60)+bus.ReadInt32(68)>0?"●   正在降载":"●   等待可调进程"):"●   等待触发";guardLine.Text=waiting?"动态策略待命，保留选定的预览策略。":bus.ReadInt32(56)!=0?"正在记录未降载基线。":code==0?"正在启动…":code==1?(bus.ReadInt32(24)>0?"还原异常，请检查伴侣。":always.IsChecked==true?"伴侣位于前台，已暂停。":"等待目标游戏进入前台。"):bus.ReadInt32(44)==0?"等待延迟生效…":"已降优先级 "+bus.ReadInt32(16)+" 个    节能调度 "+bus.ReadInt32(20)+" 个    线程 "+bus.ReadInt32(68)+"    异常 "+bus.ReadInt32(24)+(bus.ReadInt32(60)==1?"    窗口已收起":"");}
 void StopGuard(){
 bool success=true;
 if(bus!=null){bus.Write(0,0);if(guard!=null){success=guard.WaitForExit(4000)&&guard.ExitCode==0;guard.Dispose();guard=null;}
 bus.Dispose();memory.Dispose();bus=null;}
 mode.Text="●   降载未开启";guardBtn.Content="开启降载";lower.IsEnabled=minimize.IsEnabled=always.IsEnabled=true;
 guardLine.Text=success?"降载已停止，进程调度已还原。":"无法确认全部还原，请重启直播伴侣。";PolicyStatus();}
}
