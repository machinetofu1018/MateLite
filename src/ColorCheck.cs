using System;
using System.Text;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
partial class Studio{
 const string nvLib=@"C:\Windows\System32\nvml.dll";
 [DllImport(nvLib)] static extern int nvmlDeviceGetTemperature(IntPtr d,int sensor,out uint value);
 [DllImport(nvLib)] static extern int nvmlDeviceGetClockInfo(IntPtr d,int clock,out uint value);
 [DllImport(nvLib)] static extern int nvmlDeviceGetMemoryInfo(IntPtr d,out NvMemory mem);
 [StructLayout(LayoutKind.Sequential)] struct NvMemory{public ulong total,free,used;}
 static string GpuFields(IntPtr dev){
 string a="",b="",c="";
 if(dev!=IntPtr.Zero)try{uint temp,mhz;NvMemory mem;
 if(nvmlDeviceGetTemperature(dev,0,out temp)==0)a=temp.ToString();
 if(nvmlDeviceGetClockInfo(dev,0,out mhz)==0)b=mhz.ToString();
 if(nvmlDeviceGetMemoryInfo(dev,out mem)==0)c=(mem.used/1048576).ToString();
 }catch{}return a+","+b+","+c;}
 TextBlock colorResult;
 static byte[] Pixels(string path){
 using(var input=File.OpenRead(path)){
 var bmp=new BitmapImage();bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.StreamSource=input;bmp.DecodePixelWidth=320;bmp.EndInit();
 if(bmp.PixelHeight>640||bmp.PixelHeight<80)throw new Exception("请裁剪到相同画面区域。");
 var src=new FormatConvertedBitmap(bmp,PixelFormats.Bgra32,null,0);
 byte[] bytes=new byte[320*src.PixelHeight*4];src.CopyPixels(bytes,1280,0);return bytes;}}
 static double Y(byte[] s,int i){return .0722*s[i]+.7152*s[i+1]+.2126*s[i+2];}
 static string PixelDiff(byte[] a,byte[] b){
 if(a.Length!=b.Length)throw new Exception("宽高比不同，请先裁掉播放器边框。");
 int total=0,same=0;double shadow=0,tint=0;int dark=0,neutral=0;
 for(int i=0;i<a.Length;i+=4){
 if(a[i+3]<250||b[i+3]<250)continue;
 total++;double y=Y(a,i),delta=Y(b,i)-y;
 if(Math.Abs(delta)<=32)same++;
 if(y<=32){shadow+=delta;dark++;}
 if(y>=40&&y<=220&&Math.Abs(a[i]-a[i+2])<=10&&Math.Abs(a[i+1]-a[i])<=10&&Math.Abs(a[i+1]-a[i+2])<=10){
 tint+=b[i+1]-(b[i]+b[i+2])*.5-a[i+1]+(a[i]+a[i+2])*.5;neutral++;}}
 if(total<1000||same<.8*total)throw new Exception("场景差异较大，建议使用同一帧灰阶卡并裁剪对齐。");
 return "暗部亮度变化 "+(dark<100?"样本不足":(shadow/dark).ToString("+0.0;-0.0;0"))+"    中性区绿色偏移 "+(neutral<100?"样本不足":(tint/neutral).ToString("+0.0;-0.0;0"))+
 "\n以第一张为基准，正值表示更亮或更绿（8 位码值）。仅比较截图，无法测量手机屏幕本身。";}
 void CompareScreens(){
 if(recording!=null||!guardBtn.IsEnabled)throw new Exception("请先结束采样。");
 var files=new string[2];for(int i=0;i<2;i++){
 var d=new Microsoft.Win32.OpenFileDialog{Title=i==0?"选择电脑原始画面":"选择同一帧手机或直播截图",Filter="截图|*.png;*.jpg;*.jpeg;*.bmp"};
 if(d.ShowDialog(this)!=true)return;files[i]=d.FileName;}
 colorResult.Text=SafeRead(()=>PixelDiff(Pixels(files[0]),Pixels(files[1])));}
}
