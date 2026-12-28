using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Globalization;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;
partial class Studio{
 static string AutoPath{get{return Path.Combine(reports,"同局对比.txt");}}
 static double Number(string s){
 double v;return double.TryParse(s.Trim('"'),NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&!double.IsInfinity(v)&&!double.IsNaN(v)?v:-1;}
 static string[] Segment(string[] lines,double start,int length=30){
 if(lines.Length<2)throw new Exception("没有帧记录。");
 var header=lines[0].Split(',');
 int t=Array.FindIndex(header,x=>x.Trim('"').Equals("TimeInSeconds",StringComparison.OrdinalIgnoreCase));
 if(t<0)throw new Exception("采集工具缺少相对时间列。");
 var slice=new List<string>{lines[0]};
 foreach(var line in lines.Skip(1)){var parts=line.Split(',');if(parts.Length!=header.Length)continue;
 double sec=Number(parts[t]);if(sec>=start&&sec<start+length)slice.Add(line);}
 return slice.ToArray();}
 static string CompareAuto(string[] lines){
 string a=Parse(Segment(lines,10)),b=Parse(Segment(lines,53));
 return CompareText(new List<string>{"关闭调度    "+a,"开启调度    "+b});}
 static void TestSegments(){
 var list=new List<string>{"SwapChainAddress,MsBetweenPresents,TimeInSeconds"};
 for(int i=0;i<8500;i++){
 string s=(i*.01).ToString("F3",CultureInfo.InvariantCulture);
 list.Add("a,10,"+s);if(i>=5300&&i<8300)list.Add("other,20,"+s);}
 if(Segment(list.ToArray(),10).Length!=3001||!CompareAuto(list.ToArray()).Contains("变化"))throw new Exception("AB segmentation");
 bool failed=false;try{CompareAuto(list.Take(5000).ToArray());}catch{failed=true;}if(!failed)throw new Exception("short AB accepted");}
 static string LatestAB(){return File.Exists(lastResult)?At(lastResult):File.Exists(AutoPath)?At(AutoPath):"无需安装监控软件。默认比较系统与伴侣负载，有逐帧数据时附上 FPS 和低帧。";}
 void AutoRow(StackPanel p,WrapPanel buttons){
 var b=B("同局自动对比  ·  85 秒",accent,white,delegate{});b.Margin=new Thickness(0,0,10,0);buttons.Children.Add(b);
 var folder=B("结果目录",white,mint,delegate{Directory.CreateDirectory(reports);Process.Start("explorer.exe","\""+reports+"\"");});folder.Margin=new Thickness(0,0,10,0);buttons.Children.Add(folder);
 var status=T(SafeRead(LatestAB),14,ink);status.LineHeight=23;
 var tile=Box(status,white,12,16,14);tile.Margin=new Thickness(0,0,0,10);p.Children.Add(tile);
 b.Click+=async delegate{buttons.IsEnabled=false;try{await Measure(status,null);}catch(Exception ex){status.Text=ex.Message;}finally{buttons.IsEnabled=true;}};}
}
