using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Markup;
partial class Studio{
 void RequireIdle(){if(recording!=null||!guardBtn.IsEnabled)throw new InvalidOperationException("正在测量。请先结束记录，再修改配置或启动伴侣。");}
 static readonly ControlTemplate OptionStyle=(ControlTemplate)XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>
 <Border Name='outer' Background='#222227' BorderThickness='1' BorderBrush='#404049' CornerRadius='7' Padding='10,7'><StackPanel Orientation='Horizontal'><Border Name='toggle' Background='#29282F' CornerRadius='5' Width='16' Height='16' BorderThickness='1' BorderBrush='#85838D'><Path Name='check' Visibility='Hidden' Stroke='#301928' StrokeThickness='1.7' Data='M 3 7 L 6 10 L 11 4'/></Border><ContentPresenter Margin='7,0,0,0' VerticalAlignment='Center'/></StackPanel></Border>
 <ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='outer' Property='Background' Value='#40303A'/><Setter TargetName='outer' Property='BorderBrush' Value='#835566'/><Setter TargetName='toggle' Property='Background' Value='#F2ABC0'/><Setter TargetName='toggle' Property='BorderBrush' Value='#F2ABC0'/><Setter TargetName='check' Property='Visibility' Value='Visible'/></Trigger><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='outer' Property='BorderBrush' Value='#D997AE'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter TargetName='outer' Property='Opacity' Value='0.6'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
 readonly string[] pageNames={"运行总览","捕获与实测","渲染与色彩","功能管理","后台与内存","AI 与精彩时刻","方案对比","实战诊断","深度控制"};
 TextBlock[] navText=new TextBlock[9],navGlyph=new TextBlock[9];
 Border[] navMark=new Border[9];
 static string Group(int n){return n==0||n==8||n==7?"工作台":n==6||n==1?"测试与分析":"直播设置";}
 static Brush Gradient(string a,string b,double angle){
 var g=new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a),(Color)ColorConverter.ConvertFromString(b),angle);g.Freeze();return g;}
 void SelectNav(int i,bool active){
 tabs[i].Background=active?Gradient("#543B47","#3C2F39",0):Brushes.Transparent;
 navText[i].Foreground=C(active?"#FFD2DF":"#D1CDD4");navGlyph[i].Foreground=C(active?"#FFD2DF":"#B7B2BE");
 navMark[i].Visibility=active?Visibility.Visible:Visibility.Hidden;
 if(active)windowLocation.Text=Group(i)+"    /    "+pageNames[i];}
 void BuildFrame(ImageSource logo){
 WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.CanResize;
 WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=44,GlassFrameThickness=new Thickness(0),ResizeBorderThickness=new Thickness(6),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
 TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
 var root=new DockPanel{Background=C(pale),LastChildFill=true};
 var frame=new Border{BorderBrush=C("#393840"),BorderThickness=new Thickness(1),Child=root};Content=frame;
 StateChanged+=delegate{frame.Padding=WindowState==WindowState.Maximized?new Thickness(Math.Max(7,SystemParameters.WindowNonClientFrameThickness.Left)):new Thickness(0);zoomGlyph.Text=char.ConvertFromUtf32(WindowState==WindowState.Maximized?0xE923:0xE922);};
 var rail=new DockPanel{Width=210,Background=Gradient("#242329","#1F1E24",88)};
 Put(root,rail,Dock.Left);var main=new DockPanel();root.Children.Add(main);Put(main,Caption(),Dock.Top);main.Children.Add(deck);
 var brand=new DockPanel{Margin=new Thickness(22,23,10,25)};
 var image=new Image{Source=logo,Width=40,Height=40,Margin=new Thickness(0,0,11,0)};RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);Put(brand,image,Dock.Left);
 var word=new StackPanel();word.Children.Add(T("伴侣轻跑",19,ink,true));word.Children.Add(T("M A T E L I T E",10,"#B6ACB5",true));brand.Children.Add(word);Put(rail,brand,Dock.Top);
 var foot=new StackPanel{Margin=new Thickness(14,6,14,16)};
 var state=new StackPanel();mode=T("●   降载未开启",13,"#F7C0CF",true);state.Children.Add(mode);
 var version=T("伴侣  "+Engine.ver,11,"#B2ABB6");version.Margin=new Thickness(0,7,0,0);state.Children.Add(version);
 foot.Children.Add(Box(state,"#2F2D35",10,13,13));
 var ver=new DockPanel{Margin=new Thickness(8,16,8,0)};Put(ver,Box(T("预览版",11,"#F5B7CA",true),"#45313E",5,7,3),Dock.Right);ver.Children.Add(T("MateLite   "+release,12,"#C6BFC8",true));foot.Children.Add(ver);Put(rail,foot,Dock.Bottom);
 var icons=new[]{0xE80F,0xE714,0xE7F4,0xE74C,0xE950,0xE945,0xE8AB,0xE9D2,0xE9D5};
 foreach(int i in new[]{0,8,7,6,1,4,2,3,5}){
 if(i==0||i==6||i==4){var cap=T(Group(i),12,"#9B94A3",true);cap.Margin=new Thickness(26,i==0?0:18,0,9);sidebar.Children.Add(cap);}
 int idx=i;var row=new DockPanel();var symbol=navGlyph[i]=Glyph(icons[i],white,16);symbol.Margin=new Thickness(0,0,13,0);Put(row,symbol,Dock.Left);
 var mark=navMark[i]=new Border{Width=3,Height=18,CornerRadius=new CornerRadius(2),Background=C("#FFB8CC"),VerticalAlignment=VerticalAlignment.Center};Put(row,mark,Dock.Right);
 row.Children.Add(navText[i]=T(pageNames[i],14,ink,true));
 var button=tabs[i]=B(row,dark,white,()=>Switch(idx));button.Margin=new Thickness(13,0,13,4);button.Height=42;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
 button.MouseEnter+=delegate{if(section!=idx)button.Background=C("#323139");};button.MouseLeave+=delegate{if(section!=idx)button.Background=Brushes.Transparent;};
 System.Windows.Automation.AutomationProperties.SetName(button,pageNames[i]);sidebar.Children.Add(button);}
 rail.Children.Add(Scroller(sidebar));
 Action compact=delegate{
 bool small=ActualHeight<755;
 brand.Margin=small?new Thickness(21,14,8,12):new Thickness(22,23,10,25);
 foot.Margin=small?new Thickness(14,4,14,10):new Thickness(14,6,14,16);
 ver.Margin=small?new Thickness(8,9,8,0):new Thickness(8,16,8,0);
 foreach(var b in tabs){b.Height=small?35:42;b.Padding=new Thickness(16,small?5:9,16,small?5:9);b.Margin=new Thickness(13,0,13,small?2:4);}
 int groupIndex=0;foreach(UIElement item in sidebar.Children){var label=item as TextBlock;if(label!=null)label.Margin=new Thickness(26,groupIndex++==0?0:small?9:18,0,small?5:9);}
 };
 bool? wasSmall=null;SizeChanged+=delegate{if(wasSmall!=(ActualHeight<755)){wasSmall=ActualHeight<755;compact();}};
 var barStyle=(Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'><Setter Property='Width' Value='10'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Grid Background='Transparent'><Track Name='PART_Track' IsDirectionReversed='True' Orientation='Vertical'><Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0'/></Track.DecreaseRepeatButton><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border CornerRadius='3' Margin='2,2,2,2' Background='#595660'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb><Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0'/></Track.IncreaseRepeatButton></Track></Grid></ControlTemplate></Setter.Value></Setter></Style>");
 Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=barStyle;
 }
}
