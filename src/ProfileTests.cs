using System;
using System.IO;
using System.Linq;
partial class Studio{
 void ProfileChecks(){
 var b=Snapshot();var a=Baseline?LoadSetup(restorePath):Defaults(b,true,true);var plan=Plan(b,a);
 if(!Baseline&&(a.Plugins!=new string('1',19)||a.Limit!=0||a.Messages!="111111111"||a.Lab!="11111"||a.Running))throw new Exception("default profile");
 var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"MateProfile-"+Guid.NewGuid())).FullName;
 string cfg=Path.Combine(root,"test.json");SaveProfile(cfg,b);
 if(Encode(LoadSetup(cfg))!=Encode(b))throw new Exception("profile serialization");
 var old=Engine.folder;
 try{
 var sources=Enumerable.Range(0,19).Select(i=>Engine.PathOf(i,Engine.State(i))).ToArray();
 Engine.folder=root;Directory.CreateDirectory(Path.Combine(root,"Plugins"));Directory.CreateDirectory(Engine.vault);
 for(int i=0;i<19;i++)File.Copy(sources[i],Engine.PathOf(i,b.Plugins[i]=='1'));
 for(int i=0;i<plan.Length;i++){plan[i].PathName=Path.Combine(root,"file"+i);File.WriteAllBytes(plan[i].PathName,System.Text.Encoding.UTF8.GetBytes(plan[i].Old));}
 int cap=b.Limit,slots=b.Mask;
 Action<string> plug=bits=>Engine.Change(bits,-1);
 Action<int> drv=x=>cap=x,mask=x=>slots=x;
 Action verify=delegate{if(cap!=b.Limit||slots!=b.Mask||pluginState()!=b.Plugins||plan.Any(f=>ReadUtf(f.PathName)!=f.Old))throw new Exception("profile restore");};
 bool failed=false;try{Transaction(b,a,plan,root,plug,drv,mask,delegate{throw new Exception("test abort");});}catch(Exception e){failed=e.Message.Contains("test abort");}
 if(!failed)throw new Exception("profile failure path");verify();
 Transaction(b,a,plan,root,plug,drv,mask,delegate{if(pluginState()!=a.Plugins||cap!=a.Limit||plan.Any(f=>ReadUtf(f.PathName)!=f.Next))throw new Exception("profile apply");});
 var reverse=new[]{new ChangeFile(plan[0].PathName,s=>Capture.Edit(s,b.Rates.Split(';'))),
 new ChangeFile(plan[1].PathName,s=>EditMessages(s,b.Messages)),
 new ChangeFile(plan[2].PathName,s=>EditLab(s,Flags(s),b.Lab.Select(x=>x=='1').ToArray()))};
 Transaction(a,b,reverse,root,plug,drv,mask,verify);
 for(int i=0;i<19;i++)File.Delete(Engine.PathOf(i,b.Plugins[i]=='1'));
 Directory.Delete(Engine.vault);Directory.Delete(Path.Combine(root,"Plugins"));
 foreach(var f in Directory.GetFiles(root))File.Delete(f);Directory.Delete(root);
 }finally{Engine.folder=old;}
 if(File.Exists("rtss-85.csv")){
 var s=Parse(Segment(File.ReadAllLines("rtss-85.csv"),10,60),54000);
 if(!s.Contains("1% Low"))throw new Exception("route 60");
 File.AppendAllText("verification.txt","\n60s RTSS replay: "+s+"\n");}
 File.AppendAllText("verification.txt","Profile A/B: plugin + settings copies, simulated driver and mask, forced rollback and byte-identical restoration OK\n");}
}
