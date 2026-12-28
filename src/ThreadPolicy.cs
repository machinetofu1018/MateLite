using System;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Controls;
partial class Studio{
 CheckBox backgroundThreads;
 sealed class WebThreads{
 [DllImport("kernel32.dll")]static extern IntPtr OpenThread(uint access,bool inherit,int id);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
 [DllImport("kernel32.dll")]static extern int GetProcessIdOfThread(IntPtr h);
 [DllImport("kernel32.dll")]static extern int GetThreadPriority(IntPtr h);
 [DllImport("kernel32.dll")]static extern bool SetThreadPriority(IntPtr h,int priority);
 [DllImport("kernel32.dll")]static extern int GetThreadDescription(IntPtr h,out IntPtr name);
 [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr p);
 [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr h,uint timeout);
 [DllImport("kernel32.dll")]static extern int GetCurrentThreadId();
 readonly Dictionary<int,IntPtr> held=new Dictionary<int,IntPtr>();
 public int Count{get{return held.Count;}}
 static bool Background(string name){return name=="ThreadPoolBackgroundWorker"||name=="ThreadPoolSingleThreadBackgroundBlocking"||name=="ThreadPoolBackgroundBlocking";}
 static string Name(IntPtr h){
 IntPtr n;if(GetThreadDescription(h,out n)!=0||n==IntPtr.Zero)return "";
 try{return Marshal.PtrToStringUni(n);}finally{LocalFree(n);}}
 public int Scan(IEnumerable<Adjusted> active){
 int errors=Release(false);
 foreach(var item in active.Where(a=>!a.hardware)){
 var p=item.proc;
 try{if(p.HasExited||!IsRenderer(p))continue;p.Refresh();
 foreach(ProcessThread t in p.Threads)using(t){
 if(held.ContainsKey(t.Id))continue;
 IntPtr h=OpenThread(0x100000|0x40|0x20|0x800,false,t.Id);
 if(h==IntPtr.Zero)continue;
 try{if(GetProcessIdOfThread(h)!=p.Id||!Background(Name(h))||GetThreadPriority(h)!=0||p.HasExited)continue;
 if(SetThreadPriority(h,-1)){held.Add(t.Id,h);h=IntPtr.Zero;}else errors++;
 }finally{if(h!=IntPtr.Zero)CloseHandle(h);}
 }}catch{errors++;}}
 return errors;}
 public int Release(bool reset){
 int errors=0;
 foreach(var kv in held.ToArray()){
 var h=kv.Value;bool done=WaitForSingleObject(h,0)==0;
 if(!done&&!reset)continue;
 if(!done){int prior=GetThreadPriority(h);
 if(prior==int.MaxValue||prior==-1&&!SetThreadPriority(h,0)){errors++;continue;}}
 CloseHandle(h);held.Remove(kv.Key);}
 return errors;}
 public static void Test(){
 if(Background("CrRendererMain")||Background("ThreadPoolForegroundWorker")||!Background("ThreadPoolBackgroundWorker"))throw new Exception("Thread names");
 var w=new WebThreads();int id=GetCurrentThreadId();
 var h=OpenThread(0x100000|0x40|0x20|0x800,false,id);
 if(h==IntPtr.Zero)throw new Exception("Thread test handle");
 int start=GetThreadPriority(h);
 try{Name(h);if(start!=0||!SetThreadPriority(h,-1))throw new Exception("Thread test start");
 w.held.Add(id,h);if(w.Release(true)!=0||w.Count!=0)throw new Exception("Thread restore");h=IntPtr.Zero;
 if(GetThreadPriority(new IntPtr(-2))!=start)throw new Exception("Thread priority mismatch");
 }finally{if(h!=IntPtr.Zero){SetThreadPriority(h,start);CloseHandle(h);}}}
 }
}