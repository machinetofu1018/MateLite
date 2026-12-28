using System;
using System.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
// Public NVAPI DRS declarations and IDs from NVIDIA/nvapi, headers dated 2026.
sealed class Driver:IDisposable{
 const int fps=0x10835002;
 const string exe="直播伴侣.exe",profileName="MateLite - Douyin UI (exclusive)";
 [DllImport("nvapi64.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
 [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
 static extern IntPtr nvapi_QueryInterface(uint id);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int Init();
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int Open(out IntPtr h);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int Session(IntPtr h);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int Find(IntPtr h,byte[] name,out IntPtr p,[In,Out]byte[] app);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int Create(IntPtr h,byte[] profile,out IntPtr p);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int Op(IntPtr h,IntPtr p,[In,Out]byte[] data);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int Get(IntPtr h,IntPtr p,int id,[In,Out]byte[] data);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int Delete(IntPtr h,IntPtr p);
 static T Api<T>(uint id)where T:class{
 var ptr=nvapi_QueryInterface(id);if(ptr==IntPtr.Zero)throw new Exception("此驱动不支持该操作。");
 return (T)(object)Marshal.GetDelegateForFunctionPointer(ptr,typeof(T));}
 static void Check(int code){if(code!=0)throw new Exception("NVIDIA 驱动返回 "+code+"，未确认写入。");}
 static byte[] Block(int n){var a=new byte[n];Put(a,0,n|65536);return a;}
 static void Put(byte[] a,int at,int v){BitConverter.GetBytes(v).CopyTo(a,at);}
 static void Put(byte[] a,int at,string v){Encoding.Unicode.GetBytes(v).CopyTo(a,at);}
 static int N(byte[] a,int at){return BitConverter.ToInt32(a,at);}
 static string Str(byte[] a,int at){return Encoding.Unicode.GetString(a,at,4096).Split('\0')[0];}
 IntPtr session,profile;bool init;
 public Driver(){Check(Api<Init>(0x0150e828)());init=true;try{Check(Api<Open>(0x0694d52e)(out session));Check(Api<Session>(0x375dbd6b)(session));}catch{Dispose();throw;}}
 public void Dispose(){if(session!=IntPtr.Zero){Api<Session>(0xdad9cff8)(session);session=IntPtr.Zero;}if(init){Api<Init>(0xd22bdd7e)();init=false;}}
 int Read(){
 var app=Block(12296);var key=new byte[4096];Put(key,0,exe);
 int rc=Api<Find>(0xeee566b2)(session,key,out profile,app);
 if(rc==-166)return -1;Check(rc);
 var info=Block(4116);Check(Api<Op>(0x61cd6fd6)(session,profile,info));
 if(Str(info,4)!=profileName||N(info,4104)!=0||N(info,4108)!=1||N(info,4112)!=1||Str(app,8)!=exe)throw new Exception("检测到已有或共享的 NVIDIA 配置，保留不改。");
 var opt=Block(12320);Check(Api<Get>(0x73bf8338)(session,profile,fps,opt));
 int cap=N(opt,8220);if(N(opt,4108)!=0||!(new[]{30,45,60}).Contains(cap))throw new Exception("已有独立设置，保留不改。");
 return cap;}
 void Update(int limit){
 if(!new[]{0,30,45,60}.Contains(limit))throw new Exception("未支持的帧率。");
 int old=Read();if(limit==0){if(old>0)Check(Api<Delete>(0x17093206)(session,profile));return;}
 if(old<0){
 var info=Block(4116);Put(info,4,profileName);Check(Api<Create>(0xcc176068)(session,info,out profile));
 var app=Block(12296);Put(app,8,exe);Put(app,4104,"MateLite Douyin UI");
 Check(Api<Op>(0x4347a9de)(session,profile,app));}
 var opt=Block(12320);Put(opt,4100,fps);Put(opt,8220,limit);
 Check(Api<Op>(0x577dd202)(session,profile,opt));}
 public static int Limit(){using(var d=new Driver()){return Math.Max(0,d.Read());}}
 public static string State(){using(var d=new Driver()){int n=d.Read();return n<0?"未创建专用限帧配置":"界面进程上限  "+n+" FPS";}}
 public static void Save(int n){
 if(!Engine.Current()||!File.Exists(Path.Combine(Engine.home,Engine.ver,exe)))throw new Exception("伴侣版本已变化。");
 int expected=n==0?-1:n;
 using(var d=new Driver()){if(d.Read()==expected)return;d.Update(n);if(d.Read()!=expected)throw new Exception("预检不一致，已放弃更改。");Check(Api<Session>(0xfcbc7e14)(d.session));}
 using(var verify=new Driver())if(verify.Read()!=expected)throw new Exception("驱动未保留预期设置，请在 NVIDIA 控制面板检查。");}
 public static string Test(){
 using(var d=new Driver()){int old=d.Read();if(old!=-1)return "existing profile";
 d.Update(30);if(d.Read()!=30)throw new Exception("cap test");d.Update(60);if(d.Read()!=60)throw new Exception("cap edit");
 d.Update(0);if(d.Read()!=-1)throw new Exception("remove");}
 return "In-memory DRS 30/60/restore OK. "+State();}
}
