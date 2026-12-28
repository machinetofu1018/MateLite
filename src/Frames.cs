using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.IO.MemoryMappedFiles;
using System.Globalization;
using System.Diagnostics;
using System.Collections.Generic;
partial class Studio{
 // RTSS SDK, RTSSSharedMemory.h, v2.5 prefix. Never write the map.
 sealed class Frames:IDisposable{
 MemoryMappedFile map;MemoryMappedViewAccessor view;
 readonly int pid;long entry=-1;int cursor=-1;double previous;
 readonly int[] ring=new int[1024];const int Buffer=924,Position=Buffer+4096;
 public string State="等待 RTSS";public int Total,Resets;
 public readonly List<string> Data=new List<string>{"SwapChainAddress,MsBetweenPresents,TimeInSeconds"};
 public readonly List<Tuple<double,double>> Rates=new List<Tuple<double,double>>();
 public Action<int,double> StreamFrame;double retry;uint stamp;public Frames(int id){pid=id;}
 public void Dispose(){if(view!=null)view.Dispose();if(map!=null)map.Dispose();map=null;view=null;cursor=-1;entry=-1;}
 bool Locate(){
 if(view==null){
 map=MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2",MemoryMappedFileRights.Read);
 view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);}
 int version=view.ReadInt32(4),size=view.ReadInt32(8),offset=view.ReadInt32(12),count=view.ReadInt32(16);
 if(view.ReadUInt32(0)!=0x52545353||version<0x20005||version>=0x30000||size<Position+4||offset<20||count<1||count>4096||offset+(long)size*count>view.Capacity)throw new InvalidDataException("RTSS 共享格式不兼容");
 if(entry>=0&&view.ReadInt32(entry)==pid)return true;
 cursor=-1;entry=-1;
 for(int i=0;i<count;i++){long p=offset+(long)i*size;if(view.ReadInt32(p)==pid){entry=p;return true;}}
 State="RTSS 未找到目标 PID "+pid;return false;}
 static int Delta(int pos,int last){return (pos-last)&1023;}
 public void Poll(double now){
 try{
 if(now<retry)return;if(!Locate()){retry=now+1;return;}
 uint start=view.ReadUInt32(entry+268),end=view.ReadUInt32(entry+272),frames=view.ReadUInt32(entry+276);
 if(StreamFrame==null&&stamp!=end&&end>start&&start!=0&&frames>0){
 if(stamp!=0&&end-start<3000)Rates.Add(Tuple.Create(now,1000.0*frames/(end-start)));stamp=end;}
 int pos=view.ReadInt32(entry+Position)&1023;
 if(cursor<0){previous=now;cursor=pos;State="已找到进程，等待新帧";return;}
 int n=Delta(pos,cursor);if(n==0){if(now-previous>2)State="RTSS 帧缓冲暂停更新";return;}
 var values=ring;int first=Math.Min(1024-cursor,n);
 view.ReadArray(entry+Buffer+cursor*4,values,0,first);
 if(first<n)view.ReadArray(entry+Buffer,values,first,n-first);
 if(view.ReadInt32(entry)!=pid){cursor=-1;return;}
 double ms=0;bool invalid=false;for(int i=0;i<n;i++){if(values[i]<=0)invalid=true;ms+=values[i];}ms/=1000;
 double elapsed=now-previous;cursor=pos;previous=now;
 if(invalid||ms>elapsed*1000+1200||elapsed>1.8){Resets++;State="帧缓冲曾中断，正在重新同步";return;}
 double t=now-ms/1000;
 for(int i=0;i<n;i++){int us=values[i];t+=us/1000000.0;if(StreamFrame!=null)StreamFrame(us,t);else Data.Add(string.Format(CultureInfo.InvariantCulture,"RTSS-{0},{1:F3},{2:F6}",pid,us/1000.0,t));}
 Total+=n;State="RTSS 逐帧  "+Total+" 帧";
 }catch(FileNotFoundException){retry=now+3;State="系统负载模式 · 未检测到 RTSS";Dispose();}
 catch(IOException){if(StreamFrame!=null)throw;State="RTSS 读取中断";Dispose();}catch(Exception ex){retry=now+3;State="RTSS 读取失败  "+ex.Message;Dispose();}}
 public static void Verify(){
 if(Delta(7,1020)!=11||Delta(11,11)!=0)throw new Exception("ring wrap");}
 }
 static int LiveCheck(){
 try{
 var p=Process.GetProcessesByName("VTube Studio").Single();
 using(var feed=new Frames(p.Id)){
 var sw=Stopwatch.StartNew();
 do{feed.Poll(sw.Elapsed.TotalSeconds);Thread.Sleep(200);}while(sw.Elapsed.TotalSeconds<85);
 feed.Poll(sw.Elapsed.TotalSeconds);
 File.WriteAllLines("rtss-85.csv",feed.Data);
 var detail="VTube Studio 85s · 只验证采集，不切换调度\n"+feed.State+"   中断 "+feed.Resets+"   周期采样 "+feed.Rates.Count+"\n";
 File.WriteAllText("rtss-85.txt",detail+CompareAuto(feed.Data.ToArray()).Replace("关闭调度","前段样本").Replace("开启调度","后段样本"));return 0;}
 }catch(Exception ex){File.WriteAllText("rtss-85-error.txt",ex.ToString());return 1;}}
}
