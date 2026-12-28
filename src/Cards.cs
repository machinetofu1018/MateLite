using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
partial class Studio{
 void LoadData(){
 for(int i=0;i<22;i++)try{
 bool val;
 if(i<19)val=Engine.State(i);else{
 var cfg=Gifts.Settings(Gifts.Read(File.ReadAllBytes(Gifts.file)));var group=Gifts.groups[i-19];int n=group.Count(k=>(bool)cfg[k]);
 if(i==19)titles[i]=n>0&&n<group.Length?"礼物动画（部分开启）":"礼物动画";else if(n>0&&n<group.Length)throw new Exception("分项设置不同，保留原配置");
 val=n>0;if(!val&&(!File.Exists(Gifts.state)||!group.Any(k=>File.ReadAllLines(Gifts.state).Contains(k))))throw new Exception("原本已关闭，未由本工具更改");}
 before[i]=keep[i]=val;ok[i]=true;
 }catch(Exception e){ok[i]=false;error[i]=e.Message;}}
 bool Diff(int i){return ok[i]&&keep[i]!=before[i];}
 void Go(int i){tab=i;search.Clear();Draw(true);}
 string Technical(int i){return i<19?Engine.Dll(i):string.Join(", ",Gifts.groups[i-19]);}
 void Draw(bool reset){
 double pos=scroll.VerticalOffset;int n=order.Count(Diff);nav.Children.Clear();
 for(int j=0;j<6;j++){int k=j;var b=B(sections[j]+(j==5?" "+n:""),tab==j?accent:white,tab==j?white:muted,delegate{Go(k);});b.Padding=new Thickness(11,8,11,8);b.FontSize=13;b.Margin=new Thickness(0,0,6,0);nav.Children.Add(b);}
 string q=search.Text.Trim();header.Text=q==""?"功能管理":"搜索结果";banner.Visibility=tab==0&&q==""?Visibility.Visible:Visibility.Collapsed;
 count.Text=n==0?"没有待应用的更改":n+" 项待应用";apply.IsEnabled=n>0;
 note.Text=tab==5?"请核对连带影响。点击下方「检查并应用」后仍需确认。":"右侧显示目标状态。选择后先预览，确认应用才会更改文件。";
 cards.Children.Clear();
 foreach(int index in order){
 int i=index;
 if(q!=""?(titles[i]+desc[i]+Technical(i)).IndexOf(q,StringComparison.OrdinalIgnoreCase)<0:(tab==5?!Diff(i):tab!=0&&tab!=cats[i]))continue;
 var row=new DockPanel();var tile=Box(row,white,13,15,14);tile.VerticalAlignment=VerticalAlignment.Top;tile.Margin=new Thickness(0,0,6,10);tile.BorderThickness=new Thickness(1);tile.BorderBrush=C(Diff(i)?accent:"#3C3942");cards.Children.Add(tile);
 var pic=Box(Glyph(symbols[i],new[]{"", "#F3ACC2","#CFB7E0",mint,"#A8C9D6"}[cats[i]],20),new[]{"","#47323D","#3E354A",lav,"#2D3D47"}[cats[i]],11,11,11);pic.Margin=new Thickness(0,0,14,0);Put(row,pic,Dock.Left);
 var controls=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0)};
 if(ok[i]){
 var pair=new StackPanel{Orientation=Orientation.Horizontal};foreach(bool on in new[]{true,false}){bool v=on;var opt=B(v?"保留":"停用",keep[i]==v?(v?lav:"#46362F"):pale,keep[i]==v?(v?mint:amber):muted,delegate{keep[i]=v;Draw(false);});opt.Padding=new Thickness(13,7,13,7);pair.Children.Add(opt);}
 controls.Children.Add(Box(pair,pale,10,3,3));if(Diff(i)){var pending=T(before[i]?"待停用":"待还原",12,accent,true);pending.HorizontalAlignment=HorizontalAlignment.Center;pending.Margin=new Thickness(0,4,0,0);controls.Children.Add(pending);}
 }else{var err=T(error[i],12,amber);err.MaxWidth=135;controls.Children.Add(err);}
 Put(row,controls,Dock.Right);
 var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};var head=new WrapPanel();head.Children.Add(T(titles[i],16,ink,true));bool shared=i==18||i==11;
 var chip=Box(T(shared?"共享组件":i>=19?"设置开关":basic.Contains(i)?"单机可精简":"按需保留",11,shared?amber:muted),shared?"#46362F":pale,5,7,3);chip.Margin=new Thickness(10,0,0,0);head.Children.Add(chip);text.Children.Add(head);
 var d=T(desc[i],13,muted);d.LineHeight=21;d.Margin=new Thickness(0,5,0,0);text.Children.Add(d);
 var detail=new Expander{Header="技术详情",Foreground=C(muted),FontSize=11,Margin=new Thickness(0,6,0,0),Content=T((i<19?"移出插件目录  ·  ":"修改消息设置  ·  ")+Technical(i),12,muted)};text.Children.Add(detail);row.Children.Add(text);}
 if(cards.Children.Count==0)cards.Children.Add(Box(T(q==""?"没有待应用项。选择功能后可在这里核对。":"没有匹配项，试试「美颜」「PK」或「礼物」。",15,muted),white,12,22,25));
 scroll.ScrollToVerticalOffset(reset?0:pos);}
 void Commit(){RequireIdle();
 Engine.Check();var changes=order.Where(Diff).ToArray();if(changes.Length==0)return;
 string lines=string.Join("\n",changes.Select(i=>(keep[i]?"还原   ":"停用   ")+titles[i]+(i==11?"（普通连麦也会受影响）":i==18?"（可能影响贴纸等特效）":"")));
 bool files=changes.Any(i=>i<19);
 if(MessageBox.Show(this,lines+"\n\n"+(files?"插件移动影响本机所有用户，可能导致场景缺失或启动失败。可退出伴侣后全部还原。\n":"")+"消息设置仅影响当前账户。继续应用？","确认更改",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
 string req=string.Concat(Enumerable.Range(0,19).Select(i=>Diff(i)?keep[i]?"1":"0":"-"));
 try{
 if(files){var pi=new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,"apply "+req){UseShellExecute=true,Verb="runas"};using(var p=Process.Start(pi)){p.WaitForExit();if(p.ExitCode!=0)throw new Exception("插件切换未完成，消息配置未继续写入。");}}
 foreach(bool restore in new[]{false,true}){
 var keys=changes.Where(i=>i>=19&&keep[i]==restore).SelectMany(i=>Gifts.groups[i-19]).ToArray();
 if(keys.Length>0)Gifts.Apply(keys,restore,false);}
 var expected=(bool[])keep.Clone();LoadData();MessageBox.Show(changes.All(i=>ok[i]&&before[i]==expected[i])?"写入并校验完成。请打开伴侣检查画面和声音。":"部分状态未能确认，请检查列表。");
 }catch(Exception ex){MessageBox.Show("操作未全部完成，请检查实际状态。\n"+ex.Message);}
 finally{LoadData();Go(0);}}
}
