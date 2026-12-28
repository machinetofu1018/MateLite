using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Media;
using Forms=System.Windows.Forms;
[assembly:System.Reflection.AssemblyTitle("伴侣轻跑 · MateLite")]
[assembly:System.Reflection.AssemblyProduct("MateLite")]
[assembly:System.Reflection.AssemblyVersion("0.4.0.0")]
[assembly:System.Reflection.AssemblyFileVersion("0.4.0.0")]
[assembly:System.Reflection.AssemblyInformationalVersion("0.4-preview")]
partial class Studio{
 const string release="0.4",wakeName=@"Local\MateLite.Restore.Main";
 Forms.NotifyIcon tray;
 Forms.ContextMenuStrip trayMenu;
 System.Drawing.Icon trayImage;
 EventWaitHandle wake;
 RegisteredWaitHandle listener;
 WindowState beforeHide;
 bool exiting,closingShort;
 TextBlock windowLocation,liveFlag,zoomGlyph;
 Button toTray;
 static void WakeExisting(){
 try{using(var ev=EventWaitHandle.OpenExisting(wakeName))ev.Set();}catch{
 var h=FindWindow(null,title);if(h!=IntPtr.Zero){ShowWindowAsync(h,9);SetForegroundWindow(h);}}}
 void InstallDesktop(bool test){
 if(!test){
 wake=new EventWaitHandle(false,EventResetMode.AutoReset,wakeName);
 listener=ThreadPool.RegisterWaitForSingleObject(wake,(s,b)=>{if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(BringBack));},null,Timeout.Infinite,false);}
 try{
 using(var input=typeof(Studio).Assembly.GetManifestResourceStream("logo.ico"))trayImage=new System.Drawing.Icon(input,32,32);
 trayMenu=new Forms.ContextMenuStrip{ShowImageMargin=false};
 trayMenu.Items.Add("打开伴侣轻跑",null,(s,e)=>RunTray(BringBack));
 trayMenu.Items.Add("实战诊断",null,(s,e)=>RunTray(()=>{BringBack();Switch(7);}));
 trayMenu.Items.Add("打开记录目录",null,(s,e)=>RunTray(()=>System.Diagnostics.Process.Start(Directory.CreateDirectory(sessions).FullName)));
 trayMenu.Items.Add(new Forms.ToolStripSeparator());
 trayMenu.Items.Add("退出并恢复调度",null,(s,e)=>RunTray(Close));
 PaintMenu();tray=new Forms.NotifyIcon{Icon=trayImage,Text="伴侣轻跑 0.4 预览版",ContextMenuStrip=trayMenu};
 tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)RunTray(BringBack);};
 }catch{toTray.IsEnabled=false;toTray.ToolTip="系统托盘不可用，仍可最小化到任务栏";}
 Closing+=(s,e)=>{if(!guardBtn.IsEnabled&&recording==null){e.Cancel=true;closingShort=true;BringBack();}};
 Closed+=delegate{exiting=true;if(listener!=null)listener.Unregister(null);if(wake!=null)wake.Dispose();
 if(tray!=null){tray.Visible=false;tray.Dispose();}if(trayMenu!=null)trayMenu.Dispose();if(trayImage!=null)trayImage.Dispose();};
 }
 void RunTray(Action fn){Dispatcher.BeginInvoke(new Action(()=>{if(exiting)return;try{fn();}catch(Exception e){BringBack();MessageBox.Show(this,e.Message,title);}}));}
 void BringBack(){
 if(exiting)return;
 if(!IsVisible){Show();WindowState=beforeHide;}
 if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
 if(tray!=null)tray.Visible=false;
 Activate();Focus();}
 void Fold(){if(!IsVisible)return;
 if(tray==null||!toTray.IsEnabled||exiting){WindowState=WindowState.Minimized;return;}
 beforeHide=WindowState;tray.Visible=true;Hide();}
 void Zoom(){WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;}
 Button WindowAction(int glyph,string label,Action act){
 var icon=Glyph(glyph,muted,13);var b=B(icon,pale,muted,act);
 b.Padding=new Thickness(0);b.Width=42;b.Height=30;b.ToolTip=label;b.BorderThickness=new Thickness(0);
 System.Windows.Automation.AutomationProperties.SetName(b,label);
 WindowChrome.SetIsHitTestVisibleInChrome(b,true);return b;}
 FrameworkElement Caption(){
 var bar=new DockPanel{Height=46,Margin=new Thickness(28,0,10,0),Background=Brushes.Transparent};
 var close=WindowAction(0xE8BB,"退出并恢复临时调度",Close);Put(bar,close,Dock.Right);
 var zoom=WindowAction(0xE922,"最大化或还原",Zoom);zoomGlyph=(TextBlock)zoom.Content;Put(bar,zoom,Dock.Right);
 Put(bar,WindowAction(0xE921,"最小化到任务栏",()=>WindowState=WindowState.Minimized),Dock.Right);
 toTray=WindowAction(0xE896,"收进系统托盘，保持后台运行",Fold);Put(bar,toTray,Dock.Right);
 liveFlag=T("本地运行",12,muted);liveFlag.Margin=new Thickness(0,0,14,0);Put(bar,liveFlag,Dock.Right);
 var trail=new StackPanel{Orientation=Orientation.Horizontal};var moon=Glyph(0xE708,accent,14);moon.Margin=new Thickness(0,0,7,0);trail.Children.Add(moon);trail.Children.Add(T("暮樱",12,accent,true));trail.Children.Add(T("     /     ",12,"#87818D"));windowLocation=T("",12,muted,true);trail.Children.Add(windowLocation);bar.Children.Add(trail);return bar;}
 void DesktopStatus(){
 string s=recording!=null?"实战记录中":!guardBtn.IsEnabled?"短测进行中":guard!=null?mode.Text.Replace("●","").Trim():"本地运行";
 if(liveFlag.Text!=s)liveFlag.Text=s;
 if(tray!=null&&tray.Visible){string text="伴侣轻跑 0.4  ·  "+s;if(tray.Text!=text)tray.Text=text;}}
 void TrayTest(){
 if(tray==null||trayMenu.Items.Count!=5)throw new Exception("tray init");
 Fold();if(IsVisible||!tray.Visible)throw new Exception("fold");
 BringBack();if(!IsVisible||tray.Visible)throw new Exception("restore");bool blocked=false;guardBtn.IsEnabled=false;try{RequireIdle();}catch(InvalidOperationException){blocked=true;}finally{guardBtn.IsEnabled=true;}if(!blocked)throw new Exception("sample lock");RequireIdle();
 WindowState=WindowState.Minimized;if(WindowState!=WindowState.Minimized||tray.Visible)throw new Exception("taskbar");
 BringBack();if(WindowState==WindowState.Minimized)throw new Exception("restore taskbar");}
}
