using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows.Controls;
using X2Switch;

class Regression {
 static void Assert(bool ok,string message){if(!ok)throw new Exception(message);}
 static object Field(object value,string name){return value.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(value);}
 static void Call(object value,string name,params object[] args){value.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(value,args);}
 [STAThread]static int Main(string[] args){
  if(args.Length==2&&args[0]=="--snapshot-writer"){for(int i=0;i<80;i++)Json.Save(args[1],new{sequence=i,payload=new string('x',1024)});return 0;}
  string dir=Path.Combine(Path.GetTempPath(),"x2switch-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
  try{
   var status=new Dictionary<string,object>{{"workerPid",42},{"phase","stopped"}};
   Assert(SessionStatus.Accept("B",2,42,"B",2,status),"Current worker snapshot rejected");
   Assert(!SessionStatus.Accept("B",2,42,"A",1,status),"Previous session overwrote new session");
   Assert(!SessionStatus.Accept("B",3,42,"B",2,status),"Old same-directory recovery snapshot accepted");
   Assert(!SessionStatus.Accept("B",2,43,"B",2,status),"Previous worker terminal state accepted");
   Assert(!SessionStatus.Accept("B",2,0,"B",2,status),"Pre-authorization snapshot accepted");
   Assert(!SessionStatus.Terminal("degraded")&&!SessionStatus.Terminal("future-state")&&SessionStatus.Terminal("stopped"),"Unknown state interpreted as stopped");
   status["updated"]=DateTime.Now.AddDays(-5).ToString("o");Assert(SessionStatus.Fresh(status,DateTime.Now),"Completed restoration rejected because it is old");status["phase"]="running";Assert(!SessionStatus.Fresh(status,DateTime.Now),"Stale running state accepted");
   string sessions=Path.Combine(dir,"sessions"),old=Path.Combine(sessions,"old"),failed=Path.Combine(sessions,"new");
   Directory.CreateDirectory(old);Directory.CreateDirectory(failed);
   Json.Save(Path.Combine(old,"backup.json"),new{PublicGuid=Guid.NewGuid().ToString(),Policy=new{mode="rule"}});
   Json.Save(Path.Combine(old,"status.json"),new{phase="running",workerPid=0,updated=DateTime.Now.AddDays(-5).ToString("o")});
   Json.Save(Path.Combine(failed,"status.json"),new{phase="error",workerPid=0,updated=DateTime.Now.ToString("o")});
   var candidate=RecoveryCandidate.Find(sessions);Assert(candidate!=null&&candidate.DirectoryPath==old&&!candidate.WorkerAlive,"Latest failed launch hid orphan backup");
   Json.Save(Path.Combine(old,"status.json"),new{phase="stopped",NeedsRecovery=false,updated=DateTime.Now.ToString("o")});Assert(RecoveryCandidate.Find(sessions)==null,"Restored backup offered again");
   foreach(string file in Directory.GetFiles(old))File.Delete(file);foreach(string file in Directory.GetFiles(failed))File.Delete(file);Directory.Delete(old);Directory.Delete(failed);Directory.Delete(sessions);

   string path=Path.Combine(dir,"status.json");Json.Save(path,new{sequence=0,payload=new string('x',1024)});
   var writers=new Task[2];int done=0,reads=0;
   for(int i=0;i<2;i++)writers[i]=Task.Run(()=>{for(int j=0;j<150;j++)Json.Save(path,new{sequence=j,payload=new string('x',1024)});Interlocked.Increment(ref done);});
   DateTime deadline=DateTime.UtcNow.AddSeconds(15);
   while(Volatile.Read(ref done)<2&&DateTime.UtcNow<deadline&&!Task.WhenAll(writers).IsCompleted){var current=Json.Load(path);Assert(current.ContainsKey("sequence")&&Json.Text(current,"payload").Length==1024,"Partial status document read");reads++;}
   Assert(Task.WaitAll(writers,10000),"Snapshot writers timed out");Assert(reads>0,"Concurrent reader did not run");Assert(Directory.GetFiles(dir,"*.tmp").Length==0,"Temporary snapshot files leaked");
   string executable=Assembly.GetExecutingAssembly().Location;
   using(var first=Process.Start(new ProcessStartInfo(executable,"--snapshot-writer \""+path+"\""){UseShellExecute=false,CreateNoWindow=true}))
   using(var second=Process.Start(new ProcessStartInfo(executable,"--snapshot-writer \""+path+"\""){UseShellExecute=false,CreateNoWindow=true})){
    try{deadline=DateTime.UtcNow.AddSeconds(20);while((!first.HasExited||!second.HasExited)&&DateTime.UtcNow<deadline){var current=Json.Load(path);Assert(Json.Text(current,"payload").Length==1024,"Partial cross-process snapshot");}Assert(first.WaitForExit(1000)&&second.WaitForExit(1000)&&first.ExitCode==0&&second.ExitCode==0,"Cross-process snapshot writer failed");}
    finally{if(!first.HasExited){first.Kill();first.WaitForExit();}if(!second.HasExited){second.Kill();second.WaitForExit();}}
   }

   // Construct without showing: no Loaded event, discovery, elevated worker or network writes.
   var window=new MainWindow();
   ((TextBlock)Field(window,"clashStatus")).Text="共享已停止";
   ((TextBlock)Field(window,"traffic")).Text="OLD TRAFFIC";
   ((TextBlock)Field(window,"clients")).Text="OLD CLIENTS";
   Call(window,"BeginSession",dir,false);
   Assert(((TextBlock)Field(window,"clashStatus")).Text=="共享启动中","Startup retained stopped badge");
   Assert(!((Button)Field(window,"start")).IsEnabled,"Duplicate startup remained enabled");
   Assert(!((TextBlock)Field(window,"traffic")).Text.Contains("OLD")&&!((TextBlock)Field(window,"clients")).Text.Contains("OLD"),"Startup retained stale metrics");
   Call(window,"Transition",true);
   Assert(((TextBlock)Field(window,"clashStatus")).Text=="共享恢复中","Restore retained running badge");
   Console.WriteLine("PASS: session/worker isolation, unknown states, concurrent atomic snapshots, startup/restore UI reset.");return 0;
  }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
  finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}
 }
}
