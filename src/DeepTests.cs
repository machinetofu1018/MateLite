using System;
using System.IO;
using System.Linq;
using System.Text;
partial class Studio{
 void DeepTests(){
 var pixels=Enumerable.Range(0,8192).Select(i=>(byte)(i%4==3?255:i<4096?12:110)).ToArray();var other=pixels.ToArray();for(int i=1;i<other.Length;i+=4)other[i]+=7;if(!PixelDiff(pixels,other).Contains("+7"))throw new Exception("tint test");var ctl=new AutoLoad();if(ctl.Step(1,true,90,0,false)!=1||ctl.Step(3,true,85,0,false)!=2||ctl.Step(10,true,50,0,false)!=2||ctl.Step(16,true,50,0,false)!=1||ctl.Step(17,true,50,0,true)!=3||ctl.Step(40,true,20,0,false)!=3)throw new Exception("dynamic");
 var log=new StreamWatch();log.Parse("[MSVideoEncoder][mediasdk-mate-ai-stream] Open(end,...), timebase[1/1]");log.Parse("[MSVideoEncoder][123] encode failed");log.Parse("[MSVideoEncoder][mediasdk-mate-ai-stream] Dispose(end,...)");
 if(log.ai!=1||log.closed!=1||log.failures!=1||log.aiTime!="timebase[1/1]")throw new Exception("stream event");
 var probe=new AutoLoad();if(probe.Step(1,true,20,4,false)!=1||probe.Step(3,true,20,4,false)!=2||probe.Step(4,false,20,0,false)!=1)throw new Exception("frame trigger");var copy=Path.Combine(Path.GetTempPath(),"DeepQA-"+Guid.NewGuid());Directory.CreateDirectory(copy);
 var path=Path.Combine(copy,"vts.json");var original=ReadVts(vtsFile);
 foreach(string mode in new[]{"720p","Spout","特效"}){
 string raw=original;string key=mode=="720p"?"Webcam_Resolution":mode=="Spout"?"Spout_On":"PostProcessingOn";
 var g=Field(raw,key).Groups[1];raw=raw.Remove(g.Index,g.Length).Insert(g.Index,mode=="720p"?"\"1920 x 1080\"":mode=="Spout"?"false":"true");
 File.WriteAllText(path,raw,new UTF8Encoding(false));
 VtsPatch(path,copy,mode,false,true);if(ReadVts(path)==raw)throw new Exception(mode);
 VtsPatch(path,copy,mode,true,true);if(ReadVts(path)!=raw)throw new Exception("undo "+mode);}
 var sample=Snapshot();var litePlan=BuildDeep(sample,false);var deep=BuildDeep(sample,true);
 Plan(sample,deep);Plan(sample,litePlan);
 if(deep.Limit!=30||litePlan.Limit!=45||deep.Lab!="00000"||deep.Plugins[12]!=sample.Plugins[12])throw new Exception("plans");
 log=new StreamWatch();log.Read(true);var timer=System.Diagnostics.Stopwatch.StartNew();using(var token=new System.Threading.CancellationTokenSource(8500)){var samplePoints=TrackResources(-1,copy,timer,false,token.Token);if(samplePoints.Count<3||samplePoints.Any(x=>x.row.Split(',').Length!=ResourceHeader().Split(',').Length))throw new Exception("low cost sample");File.WriteAllText("load-check.txt",File.ReadAllText(Path.Combine(copy,"采样说明.txt"))+"\n"+samplePoints.Count+" samples, "+GpuFields(gpu));}
 File.WriteAllText("deep-check.txt",log.Describe()+"\n"+cameraInfo()+"\n"+ColorInfo()+"\nDynamic hysteresis, fault hold, saved plans, camera/spout/effects round trips OK");}
}