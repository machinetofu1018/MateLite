using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
partial class Studio{
 CheckBox withMasks,extrasOn;TextBlock stateLine,summaryLine,runResult;Button resetAll,resumeAll,routeTest;Action refreshRender;
 const string RunA="原始跑动",RunB="优化跑动";
 static string RouteResult(){
 var list=new[]{RunA,RunB}.Select(x=>At(Path.Combine(reports,x+".txt"))).Where(x=>x.Length>0).ToList();
 return list.Count==0?"暂无跑动记录。先测当前优化方案，切换后再跑同一路线。":(list.Count==2?"最近两组结果    ·    B 相对 A\n":"")+CompareText(list);}
 void RefreshProfiles(){
 bool clean=Baseline;
 resetAll.IsEnabled=!clean;resumeAll.IsEnabled=clean;withMasks.IsEnabled=extrasOn.IsEnabled=!clean;
 stateLine.Text=(PlanTitle())+"     /     "+(guard==null?"调度关闭":"调度已开启");
 routeTest.IsEnabled=!TunedPlan;routeTest.Content=TunedPlan?"请用实战诊断记录临时方案":clean?"记录 A  ·  跑动 60 秒":"记录 B  ·  跑动 60 秒";
 summaryLine.Text=SafeRead(()=>ProfileLabel(Snapshot())+"\n"+CaptureInfo());
 runResult.Text=SafeRead(RouteResult);}
 StackPanel ComparePage(){
 var p=new StackPanel{Margin=new Thickness(28,4,28,22)};
 var title=new DockPanel();Put(title,B("刷新",lav,mint,RefreshProfiles),Dock.Right);
 title.Children.Add(T("方案对比",25,ink,true));p.Children.Add(title);
 var top=new StackPanel();stateLine=T("",18,mint,true);top.Children.Add(stateLine);
 summaryLine=T("",14,ink);summaryLine.LineHeight=24;summaryLine.Margin=new Thickness(0,7,0,0);top.Children.Add(summaryLine);
 var card=Box(top,white,14,18,15);card.Margin=new Thickness(0,14,0,14);p.Children.Add(card);
 var swap=new StackPanel();swap.Children.Add(T("切换方案前请完全退出直播伴侣",17,ink,true));
 var expl=T("还原会先保存当前生效的方案，再启用全部插件、恢复原捕获设置和消息效果、移除伴侣专用限帧并停止调度。AI 与高光沿用最早备份，没有备份则维持原值。",13,muted);expl.LineHeight=21;expl.Margin=new Thickness(0,6,0,12);swap.Children.Add(expl);
 var checks=new WrapPanel();withMasks=Choice("包含 VTS 遮罩（需退出 VTS）",Scene.Model);withMasks.Visibility=Scene.Model?Visibility.Visible:Visibility.Collapsed;extrasOn=Choice("完整功能对照（全开 AI、高光和消息效果）",false);
 checks.Children.Add(withMasks);checks.Children.Add(extrasOn);swap.Children.Add(checks);
 var actions=new WrapPanel{Margin=new Thickness(0,15,0,0)};
 resetAll=B("A    切换到对照方案",lav,accent,()=>Swap(false));resumeAll=B("B    恢复优化方案",accent,white,()=>Swap(true));resetAll.Margin=new Thickness(0,0,12,0);actions.Children.Add(resetAll);actions.Children.Add(resumeAll);swap.Children.Add(actions);
 p.Children.Add(Box(swap,white,14,18,15));
 var h=T("固定路线对比",18,ink,true);h.Margin=new Thickness(0,17,0,7);p.Children.Add(h);
 var note=T("两轮均普通启动伴侣，保持同一画质和相同场景。点记录后 10 秒内切回游戏，重复同一路线或操作 60 秒。每轮需手动开始，原始对照不启用降载。",13,muted);
 note.LineHeight=22;p.Children.Add(note);
 var row=new WrapPanel{Margin=new Thickness(0,12,0,12)};
 routeTest=B("记录",accent,white,delegate{});routeTest.Margin=new Thickness(0,0,10,0);row.Children.Add(routeTest);
 row.Children.Add(B("普通启动伴侣",lav,mint,()=>Launch(false)));p.Children.Add(row);
 runResult=T("",13,ink);runResult.LineHeight=22;p.Children.Add(Box(runResult,white,12,16,14));
 routeTest.Click+=async delegate{
 if(!guardBtn.IsEnabled)return;
 try{
 if(!Gifts.Busy())throw new Exception("请先普通启动伴侣并开始相同的直播场景。");
 if(Baseline){
 var live=Snapshot();var saved=LoadSetup(marker);
 if(guard!=null||live.Plugins!=saved.Plugins||live.Limit!=saved.Limit||live.Mask!=saved.Mask)throw new Exception("插件、限帧、遮罩或调度已变化，请核对方案。");
 if(!Same(live,saved)&&MessageBox.Show(this,"伴侣启动后调整了部分捕获、AI 或消息设置。继续会按实际配置记录。","检测到设置变化",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
 }
 if(!Baseline&&guard==null&&MessageBox.Show(this,"调度未开启。点击「是」开启后再跑，点击「否」只测当前静态配置。","优化方案",MessageBoxButton.YesNo)==MessageBoxResult.Yes)ToggleGuard();
 row.IsEnabled=false;await Measure(runResult,Baseline?RunA:RunB);
 }catch(Exception ex){runResult.Text=ex.Message;}finally{row.IsEnabled=true;}};
 return p;}
}
