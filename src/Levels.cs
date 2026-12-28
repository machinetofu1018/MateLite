using System;
using System.Windows;
using System.IO;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Diagnostics;
partial class Studio{
 static string levelsFile=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"SDR-709.png");
 static void TestCard(string path){
 var layer=new DrawingVisual();
 using(var dc=layer.RenderOpen()){
 Action<string,double,double,int,bool> label=(s,x,y,size,light)=>dc.DrawText(new FormattedText(s,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),size,light?Brushes.White:Brushes.Black,1.0),new Point(x,y));
 dc.DrawRectangle(Brushes.Black,null,new Rect(0,0,1920,1080));
 label("MATE LITE    /    SDR     +     RGB LEVELS                                     1920 x 1080",54,28,37,true);
 int[][] levels={new[]{0,4,8,12,16,20,24,32},new[]{0,32,64,96,128,160,208,255},new[]{224,231,235,239,243,247,251,255}};
 for(int j=0;j<3;j++)for(int i=0;i<8;i++){
 byte g=(byte)levels[j][i];int y=116+j*238;
 dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(g,g,g)),null,new Rect(i*240,y,240,238));
 label(g.ToString(),i*240+90,y+164,34,g<128);}
 string[] bars={"#FFFFFF","#FFFF00","#00FFFF","#00FF00","#FF00FF","#FF0000","#0000FF","#000000"};
 for(int i=0;i<8;i++)dc.DrawRectangle(C(bars[i]),null,new Rect(i*240,830,240,250));}
 var bmp=new RenderTargetBitmap(1920,1080,96,96,PixelFormats.Pbgra32);bmp.Render(layer);
 var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
 using(var file=File.Create(path))png.Save(file);}
 static void LevelsCard(StackPanel page){
 var body=new StackPanel();var line=new DockPanel();
 Put(line,B("打开灰阶卡",lav,accent,delegate{if(!File.Exists(levelsFile))TestCard(levelsFile);Process.Start("explorer.exe","/select,\""+levelsFile+"\"");}),Dock.Right);
 line.Children.Add(T("04    手机端画面发灰",17,ink,true));body.Children.Add(line);
 var help=T("先保留 SDR、709、局部。将 PNG 作为图片源铺满画布，对比原图、伴侣本地录制和手机直播。若黑块变灰、白块变暗，检查视频范围。仅游戏发灰时，优先检查游戏源滤镜和显示器增强。",13,muted);help.LineHeight=22;body.Children.Add(help);
 var box=Box(body,white,13,19,14);box.Margin=new Thickness(0,12,0,0);page.Children.Add(box);}
}

