using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;
partial class Studio{
 CheckBox lite,adaptive,passive,trial,adminMode;
 TextBlock deepBudget,evidence,camera,summaryDeep,extraEvidence;
 Cost dashboardCost=new Cost();Stopwatch budgetTimer=Stopwatch.StartNew();
 string personal{get{return Path.Combine(profileRoot,Scene.Legacy?"personal.json":"personal-"+Scene.Key+".json");}}
 bool scanningDeep;
 void OptionsEnabled(bool allow){foreach(var c in new[]{lite,adaptive,passive,trial,adminMode})c.IsEnabled=allow;}
 void LiveBudget(){
 try{dashboardCost.Update(budgetTimer.Elapsed.TotalSeconds);
 string worker="";if(guard!=null&&!guard.HasExited){guard.Refresh();worker="    降载进程 "+(guard.WorkingSet64/1048576.0).ToString("F0")+" MB";}
 deepBudget.Text="工具主进程    "+(double.IsNaN(dashboardCost.cpu)?"采样中":"CPU "+dashboardCost.cpu.ToString("F2")+"%")+"    工作集 "+dashboardCost.mb.ToString("F0")+" MB"+worker;}catch{}}
 async void UpdateDeep(){
 if(scanningDeep)return;scanningDeep=true;
 try{
 LiveBudget();if(recording!=null){summaryDeep.Text="采样中，暂停重复读取配置。";evidence.Text="新增日志事件将在报告中显示。";return;}summaryDeep.Text=Audit()+"\n"+(File.Exists(personal)?"已保存个人快照":"尚未保存个人快照");
 
 evidence.Text="正在核对本地日志…";
 var result=await Task.Run(()=>new[]{SafeRead(()=>{var x=new StreamWatch();x.Read(true);return x.Describe();}),SafeRead(ColorInfo),Scene.Model?SafeRead(cameraInfo):"",SafeRead(SceneSummary),SafeRead(()=>TraceInfo.Latest().Text())});
 evidence.Text=result[0]+"\n"+result[3]+"\n最近捕获请求    "+result[4]+"\n"+result[1];camera.Text=result[2];
 }catch(Exception e){evidence.Text=e.Message;}finally{scanningDeep=false;}}
 async void InspectComponents(){
 if(recording!=null||!guardBtn.IsEnabled)return;
 extraEvidence.Text="正在核对伴侣组件…";extraEvidence.Text=await Task.Run(()=>SafeRead(ComponentInfo));}
 static Setup BuildDeep(Setup current,bool full){
 var t=new JavaScriptSerializer().Deserialize<Setup>(Encode(current));
 t.Running=false;t.Limit=full?30:45;if(Capture.Output60())t.Rates=Capture.TargetRates(t.Rates,60);
 t.Lab="00000";t.Messages=full?"000000000":current.Messages;
 t.Plugins=string.Concat(current.Plugins.Select((x,i)=>i<7||full&&new[]{7,8,9,10,11,13,16,17,18}.Contains(i)?'0':x));
 if(full&&t.Mask==256)t.Mask=64;
 t.Policy=full?"1101110":"1100110";t.Validate();return t;}
 void UsePlan(int n){
 if(recording!=null||!guardBtn.IsEnabled)throw new Exception("请先结束记录。");
 if(n==5){if(!Baseline)throw new Exception("当前没有临时方案。");Swap(true);UpdateDeep();return;}
 if(Baseline)throw new Exception("请先返回切换前的 B 方案。");
 var from=Snapshot();if(n==0){
 Directory.CreateDirectory(profileRoot);
 if(File.Exists(personal)&&MessageBox.Show(this,"覆盖个人快照？","保存当前设置",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
 SaveProfile(personal,from);UpdateDeep();return;}
 if(n==1&&!File.Exists(personal))throw new Exception("请先保存个人快照。");
 var target=n==1?LoadSetup(personal):n==2?Defaults(from,true,true):BuildDeep(from,n==4);
 target.Running=false;
 string label=new[]{"","个人快照","完整受管功能","轻量","极致"}[n];
 target.PlanName=n==2?"完整功能":label;string off=string.Join("、",Enumerable.Range(0,19).Where(i=>from.Plugins[i]=='1'&&target.Plugins[i]=='0').Select(i=>Engine.ids[i]));
 Swap(false,target,label+"  ·  临时方案，先停止调度"+(off.Length>0?"\n将停用 "+off:"")+(n==4?"\n可能影响连麦、字幕、特效与礼物。外部 VTS 捕获保留。":""));
 UpdateDeep();}
 void ReadRecent(){
 if(!Directory.Exists(sessions))return;
 var paths=Directory.GetDirectories(sessions).OrderByDescending(x=>x).Select(x=>Path.Combine(x,"报告.txt")).Where(File.Exists).Take(3);
 recent.Text=string.Join("\n\n",paths.Select(x=>string.Join("\n",File.ReadLines(x).Take(3))));
 if(recent.Text=="")recent.Text="没有已完成的记录。";}
 TextBlock recent;
 StackPanel DeepPage(){
 var p=new StackPanel{Margin=new Thickness(28,4,28,22)};
 var top=new DockPanel();Put(top,B("刷新证据",lav,mint,UpdateDeep),Dock.Right);top.Children.Add(T("深度控制",25,ink,true));p.Children.Add(top);
 Func<string,StackPanel> part=title=>{var q=new StackPanel();q.Children.Add(T(title,17,ink,true));var frame=Box(q,white,14,18,14);frame.Margin=new Thickness(0,12,0,0);p.Children.Add(frame);return q;};
 Func<StackPanel,string,TextBlock> note=(q,s)=>{var t=T(s,13,muted);t.LineHeight=22;t.Margin=new Thickness(0,6,0,3);q.Children.Add(t);return t;};
 Func<StackPanel,WrapPanel> row=q=>{var r=new WrapPanel{Margin=new Thickness(0,8,0,0)};q.Children.Add(r);return r;};
 Action<WrapPanel,string,Action> add=(r,t,a)=>{var b=B(t,lav,mint,a);b.Margin=new Thickness(0,0,8,6);r.Children.Add(b);};
 var a1=part("01    实战采样与权限");deepBudget=note(a1,"");deepBudget.Foreground=C(mint);
 lite=Choice("节能采样",true);passive=Choice("仅系统负载，不读 RTSS",false);
 adaptive=Choice("动态降载",false);trial=Choice("预览对照 80 秒",false);adminMode=Choice("降载进程请求管理员权限",false);
 var r1=row(a1);foreach(var x in new[]{lite,passive,adaptive,trial,adminMode}){x.Margin=new Thickness(0,2,8,6);r1.Children.Add(x);}
 trial.Checked+=delegate{adaptive.IsChecked=false;};adaptive.Checked+=delegate{trial.IsChecked=false;};
 note(a1,"选项仅本次打开有效，权限选择在下次开启降载时生效。节能每 2 秒采样，精细每 1 秒。采样较慢时降至 3 秒并暂停热点线程采样。只读取已有 RTSS 数据，不启动叠加层。纯系统模式不统计帧率。");
 note(a1,"动态模式需先开启降载。连续两次 CPU ≥ 80% 或各有至少 3 帧超过 8.33 ms 才应用所选后台策略。低于 70% 且无慢帧并冷却 12 秒后释放。发现指定编码、捕获或调度异常时暂停。");
 note(a1,"预览对照需先打开伴侣窗口，启用仅游戏 前台自动收起。展开 / 收起 / 收起 / 展开各约 20 秒。窗口最小化不能证明渲染停止。");
 var r2=row(a1);add(r2,"前往实战记录",()=>Switch(7));add(r2,"后台策略",()=>Switch(4));
 var b1=part("02    方案与恢复");summaryDeep=note(b1,"");
 note(b1,"应用前退出伴侣，遮罩变化时同时退出 VTS。自动保存 B，轻量与极致可另开降载。个人快照只含受管字段，不能追溯首次安装。轻量与极致均保留已禁用插件。");
 var rb=row(b1);string[] plans={"保存个人快照","应用快照","完整功能","轻量","极致","返回 B"};
 for(int i=0;i<plans.Length;i++){int k=i;add(rb,plans[i],()=>UsePlan(k));}
 var c1=part("03    AI、采集与色彩证据");evidence=note(c1,"待读取");extraEvidence=note(c1,"仅在手动检查时枚举伴侣自身的模块。");
 var rc=row(c1);add(rc,"核对已加载组件",InspectComponents);add(rc,"渲染与灰阶卡",()=>Switch(2));add(rc,"对比两张截图",CompareScreens);colorResult=note(c1,"选择同一场景、相同裁剪的两张截图，先电脑再手机。全程本机处理。");
 var d1=part("04    NVIDIA 面捕与模型");camera=note(d1,"");if(!Scene.Model)((Border)d1.Parent).Visibility=Visibility.Collapsed;note(d1,"只修改 VTS，需先退出。720p 调整摄像头请求，实际模式以设备和重启日志为准。Spout 需接收端支持。");
 var rd=row(d1);foreach(var name in new[]{"720p","Spout","特效"}){string k=name;add(rd,k=="特效"?"关后处理":k=="720p"?"试用 720p30":"开 Spout",()=>VtsAction(k,false));add(rd,"撤销 "+k,()=>VtsAction(k,true));}
 var last=part("历史报告");recent=note(last,"按时间查看最近三局。");add(row(last),"读取最近三局",ReadRecent);return p;}
}
