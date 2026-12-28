using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Markup;
partial class Studio:Window {
 const string ink="#F6F2F4",muted="#B7B3BC",accent="#F2ABC0",white="#27272D",pale="#19191F",lav="#41303A",dark="#231921",amber="#F0BD90";
 string[] titles="AJA 采集卡|黑魔法采集卡|局域网传画面|歌词滚动|图片轮播|云游戏画面|VR 全景|语音识别|手机当摄像头|云端导播|远程视频画面|PK 与语音连麦|设备互联|内置虚拟主播|网页挂件|模拟视频输入|特效声音|动态文字|美颜相关滤镜|礼物动画|活动消息|收礼提示音".Split('|');
 string[] desc={
 "只用电脑抓游戏、不接 AJA 设备时可停。","不使用 DeckLink 采集卡时可停。","双机直播用 NDI 传画面时保留。不会关闭本机游戏捕获。",
 "不显示歌词时可停。","不用自动轮播时可停。普通图片源单独保留。","用于云游戏画面。玩本机游戏时通常用不到。",
 "没有 VR 全景直播需求时可停。","可能影响自动字幕和语音转文字。普通麦克风单独保留。","用手机给伴侣提供镜头时保留。与手机给 VTube Studio 做面捕不同。",
 "使用云端场景、云导播画布时保留。","接入远端嘉宾画面时保留。单独停用不能关闭 PK。","停用实时音视频组件，会连带影响普通连麦、嘉宾声音和画面。不能单独隐藏 PK 入口。",
 "用途取决于设备连接方式。不能确认是否使用 ByteLink 时请保留。","只用外部 VTube Studio 时可尝试停用。请先确认模型仍能被捕获。","网页弹幕、打赏提醒、网页计时器都可能用到。建议保留。",
 "接入模拟信号设备时需保留。不确定输入类型时请保留。","可能影响互动音效。与麦克风、桌面音频采集分开。","使用特效文字、动态标题时保留。普通文字源单独保留。",
 "共享滤镜可能影响贴纸等特效，无法确认能关闭全部美颜。只想关美颜，建议在相机来源中关闭。","普通、飞麦和人脸礼物动画共 4 项。保留收礼和文字聊天。","隐藏预约、福袋、粉丝团和人气加成消息，保留普通弹幕。","只控制收到礼物的提示音，不改变游戏音量。"};
 int[] cats={4,4,4,2,2,4,4,3,4,3,3,3,4,2,2,4,2,2,2,1,1,1};
 int[] order={18,11,19,13,14,7,8,20,21,10,9,16,17,3,4,0,1,2,5,6,12,15};
 int[] basic={0,1,2,3,4,5,6};
 string[] sections={"全部功能","礼物与消息","画面与特效","PK 与连麦","设备与采集","待应用"};
 int[] icons={0xE80F,0xE8EC,0xE790,0xE716,0xE7F4,0xE9D5};
 int[] symbols={0xE7F4,0xE7F4,0xE968,0xE8D6,0xE91B,0xE753,0xE714,0xE720,0xE8EA,0xE753,0xE714,0xE716,0xE71B,0xE77B,0xE774,0xE7F4,0xE767,0xE8D2,0xE790,0xE8EC,0xE8BD,0xE7F5};
 bool[] before=new bool[22],keep=new bool[22],ok=new bool[22];
 string[] error=new string[22];
 int tab=0; StackPanel cards=new StackPanel(),nav=new StackPanel();ScrollViewer scroll=new ScrollViewer();
 TextBlock header,count,note;TextBox search=new TextBox();Button apply;Border banner;
 static Brush C(string s){return (Brush)new BrushConverter().ConvertFromString(s);}
 static TextBlock T(string s,double size,string c,bool bold=false){return new TextBlock{Text=s,FontSize=size,Foreground=C(c),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};}
 static TextBlock Glyph(int code,string c,int size){var t=T(char.ConvertFromUtf32(code),size,c);t.FontFamily=new FontFamily("Segoe MDL2 Assets");t.HorizontalAlignment=HorizontalAlignment.Center;return t;}
 static Border Box(UIElement child,string bg,int radius,int px,int py){return new Border{Child=child,Background=C(bg),CornerRadius=new CornerRadius(Math.Min(radius,13)),BorderBrush=C(bg==white?"#36363F":"#00000000"),BorderThickness=new Thickness(bg==white?1:0),Padding=new Thickness(px,py,px,py),VerticalAlignment=VerticalAlignment.Center};}
 static void Put(DockPanel p,UIElement e,Dock side){DockPanel.SetDock(e,side);p.Children.Add(e);}
 static ControlTemplate template=(ControlTemplate)XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border x:Name='surface' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' CornerRadius='9' BorderThickness='{TemplateBinding BorderThickness}' BorderBrush='{TemplateBinding BorderBrush}' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='surface' Property='Opacity' Value='0.82'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='surface' Property='Opacity' Value='0.62'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='surface' Property='BorderBrush' Value='#FFC1D7'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter TargetName='surface' Property='Opacity' Value='0.52'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
 static Button B(object text,string bg,string fg,Action fn){var b=new Button{Template=template,Content=text,Background=C(bg),BorderThickness=new Thickness(bg==white?1:0),BorderBrush=C("#45444D"),Foreground=C(bg==accent?"#301822":fg==white?ink:fg),Cursor=Cursors.Hand,Padding=new Thickness(16,9,16,9),HorizontalContentAlignment=HorizontalAlignment.Center,FontSize=14,FontWeight=FontWeights.SemiBold};b.Click+=delegate{try{fn();}catch(Exception e){MessageBox.Show(e.Message,"伴侣轻跑");}};return b;}
 DockPanel modules; void MakeModules(){
 var body=modules=new DockPanel{Margin=new Thickness(28,4,24,18)};
 var top=new DockPanel{Margin=new Thickness(0,0,0,17)};Put(body,top,Dock.Top);
 search.BorderThickness=new Thickness(0);search.Background=C(white);search.Foreground=C(ink);search.SelectionBrush=C(accent);search.CaretBrush=C(accent);search.Width=170;search.FontSize=14;search.VerticalContentAlignment=VerticalAlignment.Center;
 var field=new DockPanel();var glass=Glyph(0xE721,muted,15);glass.Margin=new Thickness(0,0,8,0);Put(field,glass,Dock.Left);
 var sg=new Grid();var hint=T("搜索功能或插件",13,muted);hint.IsHitTestVisible=false;sg.Children.Add(search);sg.Children.Add(hint);field.Children.Add(sg);Put(top,Box(field,white,10,13,10),Dock.Right);
 header=T("",25,ink,true);top.Children.Add(header);
 var intro=new DockPanel();banner=Box(intro,lav,14,18,15);banner.Margin=new Thickness(0,0,0,15);Put(body,banner,Dock.Top);
 var preset=B("预览精简方案",accent,white,Preset);preset.VerticalAlignment=VerticalAlignment.Center;preset.Margin=new Thickness(12,0,0,0);Put(intro,preset,Dock.Right);
 var words=new StackPanel();words.Children.Add(T(Scene.Title,17,mint,true));var line=T("预选 7 个外设和展示插件，已停用项不会重复操作。",13,muted);line.Margin=new Thickness(0,5,0,0);words.Children.Add(line);intro.Children.Add(words);
 var bottom=new DockPanel{Margin=new Thickness(0,13,0,0)};
 Put(body,bottom,Dock.Bottom); Put(body,nav,Dock.Top);nav.Orientation=Orientation.Horizontal;nav.Margin=new Thickness(0,0,0,15);
 apply=B("检查并应用",accent,white,Commit);Put(bottom,apply,Dock.Right);
 var undo=B("撤销选择",white,ink,delegate{LoadData();Go(0);});undo.Margin=new Thickness(0,0,10,0);Put(bottom,undo,Dock.Right);
 var restore=B("预览模块还原",pale,accent,delegate{for(int i=0;i<22;i++)if(ok[i])keep[i]=true;Go(5);});Put(bottom,restore,Dock.Right);
 count=T("",14,ink,true);bottom.Children.Add(count);
 note=T("",13,muted);note.Margin=new Thickness(0,0,0,11);Put(body,note,Dock.Top);
 scroll.Content=cards;scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;scroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;body.Children.Add(scroll);
 search.TextChanged+=delegate{hint.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Hidden;Draw(true);};
 LoadData();Draw(true);
 }
 void Preset(){foreach(int i in basic)if(ok[i])keep[i]=false;Go(5);}
}
