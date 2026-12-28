using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Windows;
partial class Studio{
 void TestScenes(){
 string old=Capture.source,key=Scene.Key;string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"MateScenes-"+Guid.NewGuid())).FullName;
 string src=Path.Combine(root,"test.json");
 try{
 var check=new List<string>();
 Scene.Game=Scene.Normalize("Sample.Game.EXE");Scene.Model=false;BindScene();
 if(Scene.Game!="Sample.Game"||Scene.Key==key)throw new Exception("scene identity");
 Capture.source=src;
 string game="{\"type\":\"game\",\"payload\":{\"exe\":\"Sample.Game.exe\",\"fps\":144,\"fpsLimit\":false}}";
 string model=game.Replace("Sample.Game.exe","VTube Studio.exe");
 string other=game.Replace("Sample.Game.exe","Other.exe");
 Func<string,string> wrap=x=>"{\"sourceStore\":{\"sceneSource\":{\"example\":{\"data\":{\"one\":"+x+"}}},\"capture\":{}}}";
 string original=wrap(game+",\"two\":"+other+",\"model\":"+model);
 File.WriteAllText(src,original);
 var state=Capture.Snapshot();
 if(state!="false/144|-;-|-"||Capture.Dual(state))throw new Exception("single source "+state);
 var changed=Capture.Edit(original,Capture.TargetRates(state,60).Split(';'));
 if(!changed.Contains(model)||!changed.Contains(other)||Capture.Edit(changed,state.Split(';'))!=original)throw new Exception("single rollback");
 check.Add("Single game without mirror, ignored model, other game byte-preserved OK");
 var onlyKey=Scene.Key;Scene.Model=true;BindScene();
 if(Scene.Key==onlyKey||!Capture.Dual(Capture.Snapshot()))throw new Exception("model selection");
 File.WriteAllText(src,wrap(game));if(Capture.Snapshot()!=state)throw new Exception("missing VTS");
 File.WriteAllText(src,wrap(game.Replace("\"game\"","\"window\"")));if(Capture.Optional()!="skip")throw new Exception("non-game source");
 File.WriteAllText(src,wrap(game+",\"duplicate\":"+game));if(Capture.Optional()!="skip")throw new Exception("duplicate");
 Scene.Model=false;BindScene();
 File.WriteAllText(src,wrap(other));if(Capture.Optional()!="skip")throw new Exception("no game source");
 var skipped=Snapshot();if(skipped.Rates!="skip"||skipped.Mask!=0||BuildDeep(skipped,true).Rates!="skip")throw new Exception("scene-independent profile");
 if(Plan(skipped,skipped).Any(x=>x.Old!=x.Next))throw new Exception("preserve");
 var summary=SystemSummary(new List<ResourcePoint>{new ResourcePoint{cpu=24,gpu=42,mate=2,foreground=true},new ResourcePoint{cpu=100,foreground=false}});
 if(summary.Contains("模型")||!summary.Contains("24"))throw new Exception("summary "+summary);
 using(var feed=new Frames(0)){if(!Score(feed,DateTime.Now.AddDays(1),false,root).Contains("系统负载"))throw new Exception("No telemetry");}
 check.Add("Optional VTS, duplicate block, screen-only profile, no telemetry, foreground load OK");
 var w=new Studio();try{
 w.ShowActivated=false;w.Show();w.Switch(0);w.scenePanel.Visibility=Visibility.Visible;w.RefreshGames();if(w.gamesPanel.Children.Count==0)throw new Exception("picker empty");w.gamesPanel.Children.Clear();w.UpdateLayout();w.Screenshot("game-only");
 w.Switch(7);w.Screenshot("game-report");for(int i=1;i<9;i++)w.Switch(i);w.UpdateLayout();
 if(w.withMasks.IsChecked==true||w.sceneInput.Text!="Sample.Game.exe")throw new Exception("scene UI");
 }finally{w.Close();}
 check.Add("Window source protection, secondary window and ordinary game layout OK");
 File.WriteAllLines("scene-check.txt",check);
 }finally{Capture.source=old;Scene.Load(true);BindScene();}
 }
}
