using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace X2Switch {
 public static class Json {
  static readonly object writeLock=new object();
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool MoveFileEx(string existing,string destination,int flags);
  public static string Write(object value) { return new JavaScriptSerializer { MaxJsonLength=32*1024*1024 }.Serialize(value); }
  public static Dictionary<string,object> Read(string value) { return new JavaScriptSerializer { MaxJsonLength=32*1024*1024 }.Deserialize<Dictionary<string,object>>(value); }
  public static string Text(IDictionary<string,object> d,string k) { return d.ContainsKey(k)&&d[k]!=null?Convert.ToString(d[k]):""; }
  public static Dictionary<string,object> Map(IDictionary<string,object> d,string k) { return d.ContainsKey(k)?d[k] as Dictionary<string,object>:null; }
  public static Dictionary<string,object> Load(string path) {
   lock(writeLock){
   for(int attempt=0;;attempt++)try{
    using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
    using(var reader=new StreamReader(stream,Encoding.UTF8))return Read(reader.ReadToEnd());
   }catch(IOException){if(attempt>=19)throw;System.Threading.Thread.Sleep(20);}
   }
  }
  public static void Save(string path,object value) {
   lock(writeLock){
   Directory.CreateDirectory(Path.GetDirectoryName(path));string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
   try {
    File.WriteAllText(tmp,Write(value),new UTF8Encoding(false));
    for(int attempt=0;;attempt++){
     // Rename with replacement in one filesystem operation; ReplaceFile can expose a gap.
     if(MoveFileEx(tmp,path,9))break;
     int error=Marshal.GetLastWin32Error();if(attempt>=19)throw new IOException("Could not replace JSON state file.",new System.ComponentModel.Win32Exception(error));
     System.Threading.Thread.Sleep(20);
    }
   }finally{if(File.Exists(tmp))File.Delete(tmp);}
   }
  }
 }
 public static class SessionStatus {
  public static bool Accept(string currentPath,int currentRevision,int workerPid,string readPath,int readRevision,IDictionary<string,object> snapshot) {
   return String.Equals(currentPath,readPath,StringComparison.OrdinalIgnoreCase)&&currentRevision==readRevision&&workerPid>0&&Json.Text(snapshot,"workerPid")==workerPid.ToString(System.Globalization.CultureInfo.InvariantCulture);
  }
  public static bool Terminal(string phase){return phase=="stopped"||phase=="error"||phase=="recovery-needed";}
  public static bool Fresh(IDictionary<string,object> snapshot,DateTime now){DateTime updated;return Terminal(Json.Text(snapshot,"phase"))||(DateTime.TryParse(Json.Text(snapshot,"updated"),out updated)&&(now-updated).TotalSeconds<=25);}
 }
 public sealed class RecoveryCandidate {
  public string DirectoryPath;public DateTime Updated;public bool WorkerAlive;
  public static RecoveryCandidate Find(string root){
   if(!Directory.Exists(root))return null;RecoveryCandidate best=null;
   foreach(string dir in Directory.GetDirectories(root))try{
    if(!File.Exists(Path.Combine(dir,"backup.json")))continue;
    var backup=Json.Load(Path.Combine(dir,"backup.json"));var status=Json.Load(Path.Combine(dir,"status.json"));string phase=Json.Text(status,"phase");
    if(phase=="stopped"||(status.ContainsKey("NeedsRecovery")&&!Convert.ToBoolean(status["NeedsRecovery"])))continue;
    if(Json.Text(backup,"PublicGuid").Length==0||!backup.ContainsKey("Policy"))continue;
    DateTime updated;if(!DateTime.TryParse(Json.Text(status,"updated"),out updated))updated=System.IO.Directory.GetLastWriteTime(dir);
    bool alive=false;int pid;if(Int32.TryParse(Json.Text(status,"workerPid"),out pid)&&pid>0)try{using(var process=Process.GetProcessById(pid)){alive=!process.HasExited&&process.StartTime<=updated.AddSeconds(5);}}catch(ArgumentException){}catch{alive=true;}
    if(best==null||updated>best.Updated)best=new RecoveryCandidate{DirectoryPath=dir,Updated=updated,WorkerAlive=alive};
   }catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}
   return best;
  }
 }
 public static class Secrets {
  public static string Protect(string text) { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text),null,DataProtectionScope.CurrentUser)); }
  public static string Unprotect(string value) { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value),null,DataProtectionScope.CurrentUser)); }
 }
 public static class MihomoClient {
  static string Secret() {
   string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"io.github.clash-verge-rev.clash-verge-rev","clash-verge.yaml");
   if(!File.Exists(path))throw new InvalidOperationException("未找到 Clash Verge Rev 配置。请先运行当前支持的 Clash Verge Rev / Mihomo。");
   foreach(string line in File.ReadAllLines(path,Encoding.UTF8)) {
    if(!line.StartsWith("secret:",StringComparison.Ordinal))continue;
    string s=line.Substring(7).Trim();
    if(s.StartsWith("\""))return new JavaScriptSerializer().Deserialize<string>(s);
    if(s.StartsWith("'")) { if(!s.EndsWith("'"))throw new InvalidOperationException("控制接口密钥格式不受支持。");return s.Substring(1,s.Length-2).Replace("''","'"); }
    if(s=="null"||s=="~")return "";
    if(s.Contains(" ")||s.Contains("\r")||s.Contains("\n"))throw new InvalidOperationException("控制接口密钥格式不受支持。");
    return s;
   }return "";
  }
  static byte[] DecodeBody(List<byte> raw,int headerEnd,bool chunked,int length,out bool complete) {
   complete=false;
   if(!chunked) { if(length<0)return new byte[0];if(raw.Count-headerEnd<length)return null;complete=true;return raw.Skip(headerEnd).Take(length).ToArray(); }
   int p=headerEnd;var body=new List<byte>();
   while(true) {
    int end=-1;for(int i=p;i+1<raw.Count;i++)if(raw[i]==13&&raw[i+1]==10){end=i;break;}
    if(end<0)return null;
    string hex=Encoding.ASCII.GetString(raw.Skip(p).Take(end-p).ToArray()).Split(';')[0];int n;
    if(!Int32.TryParse(hex,System.Globalization.NumberStyles.HexNumber,null,out n)||n<0)throw new IOException("无效的控制接口响应。");
    p=end+2;if(n==0){complete=true;return body.ToArray();}if(raw.Count-p<n+2)return null;
    body.AddRange(raw.Skip(p).Take(n));p+=n+2;
   }
  }
  public static Dictionary<string,object> Request(string method,string path,object body) {
   string[] pipes=Directory.GetFiles(@"\\.\pipe\").Select(Path.GetFileName).Where(n=>n.StartsWith("verge-mihomo-production-",StringComparison.OrdinalIgnoreCase)).ToArray();
   if(pipes.Length!=1)throw new InvalidOperationException("未找到唯一的 Mihomo 运行实例。请检查 Clash Verge Rev 服务模式。");
   string secret=Secret();if(secret.IndexOfAny(new[]{'\r','\n'})>=0)throw new InvalidOperationException("控制接口认证格式错误。");
   using(var pipe=new NamedPipeClientStream(".",pipes[0],PipeDirection.InOut,PipeOptions.Asynchronous)) {
    pipe.Connect(2500);byte[] bytes=body==null?new byte[0]:Encoding.UTF8.GetBytes(Json.Write(body));
    string headers=method+" "+path+" HTTP/1.1\r\nHost: localhost\r\nAuthorization: Bearer "+secret+"\r\nContent-Type: application/json\r\nContent-Length: "+bytes.Length+"\r\nConnection: close\r\n\r\n";
    byte[] h=Encoding.ASCII.GetBytes(headers);pipe.Write(h,0,h.Length);if(bytes.Length>0)pipe.Write(bytes,0,bytes.Length);pipe.Flush();
    var raw=new List<byte>();byte[] buffer=new byte[8192];int end=-1,length=-1,status=0;bool chunked=false;var clock=Stopwatch.StartNew();
    while(clock.ElapsedMilliseconds<10000) {
     var task=pipe.ReadAsync(buffer,0,buffer.Length);if(!task.Wait(3000))throw new TimeoutException("Mihomo 控制接口响应超时。");
     int n=task.Result;if(n==0)break;raw.AddRange(buffer.Take(n));if(raw.Count>16*1024*1024)throw new IOException("控制接口响应过大。");
     if(end<0) {
      for(int i=0;i+3<raw.Count;i++)if(raw[i]==13&&raw[i+1]==10&&raw[i+2]==13&&raw[i+3]==10){end=i+4;break;}
      if(end<0)continue;
      string hs=Encoding.ASCII.GetString(raw.Take(end).ToArray());var lines=hs.Split(new[]{"\r\n"},StringSplitOptions.None);
      status=Int32.Parse(lines[0].Split(' ')[1]);if(status!=200&&status!=204)throw new IOException("Mihomo 控制接口返回 "+status+"。");
      foreach(string line in lines) { if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))length=Int32.Parse(line.Substring(15).Trim());if(line.StartsWith("Transfer-Encoding:",StringComparison.OrdinalIgnoreCase)&&line.ToLowerInvariant().Contains("chunked"))chunked=true; }
      if(status==204)return new Dictionary<string,object>();
     }
     bool done;byte[] decoded=DecodeBody(raw,end,chunked,length,out done);if(done)return decoded.Length==0?new Dictionary<string,object>():Json.Read(Encoding.UTF8.GetString(decoded));
    }
    if(end>=0&&length<0&&!chunked)return Json.Read(Encoding.UTF8.GetString(raw.Skip(end).ToArray()));
    throw new IOException("Mihomo 控制接口响应不完整。");
   }
  }
  public static Dictionary<string,object> Get(string path) { return Request("GET",path,null); }
  public static void Patch(object body) { Request("PATCH","/configs",body); }
  public static void SelectGlobal(string node) { Request("PUT","/proxies/GLOBAL",new Dictionary<string,object>{{"name",node}}); }
 }
 public static class NativeWifi {
  [StructLayout(LayoutKind.Sequential)] public struct Status {
   public int State;public Guid DeviceId;[MarshalAs(UnmanagedType.ByValArray,SizeConst=6)]public byte[] Bssid;public int Phy;public uint Frequency;public uint Peers;
  }
  [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct InterfaceInfo { public Guid Guid;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Description;public int State; }
  [DllImport("wlanapi.dll")]static extern uint WlanOpenHandle(uint version,IntPtr reserved,out uint negotiated,out IntPtr handle);
  [DllImport("wlanapi.dll")]public static extern uint WlanCloseHandle(IntPtr handle,IntPtr reserved);
  [DllImport("wlanapi.dll")]static extern uint WlanEnumInterfaces(IntPtr h,IntPtr r,out IntPtr list);
  [DllImport("wlanapi.dll")]static extern uint WlanQueryInterface(IntPtr h,ref Guid id,int op,IntPtr r,out uint size,out IntPtr data,out int type);
  [DllImport("wlanapi.dll")]static extern uint WlanHostedNetworkQueryStatus(IntPtr h,out IntPtr s,IntPtr r);
  [DllImport("wlanapi.dll")]static extern uint WlanHostedNetworkStartUsing(IntPtr h,out int reason,IntPtr r);
  [DllImport("wlanapi.dll")]static extern uint WlanHostedNetworkForceStop(IntPtr h,out int reason,IntPtr r);
  [DllImport("wlanapi.dll")]static extern uint WlanHostedNetworkQueryProperty(IntPtr h,int op,out uint size,out IntPtr data,out int type,IntPtr r);
  [DllImport("wlanapi.dll")]static extern uint WlanHostedNetworkSetProperty(IntPtr h,int op,uint size,byte[] data,out int reason,IntPtr r);
  [DllImport("wlanapi.dll")]static extern uint WlanHostedNetworkQuerySecondaryKey(IntPtr h,out uint size,out IntPtr data,out bool phrase,out bool persistent,out int reason,IntPtr r);
  [DllImport("wlanapi.dll")]static extern uint WlanHostedNetworkSetSecondaryKey(IntPtr h,uint size,byte[] data,bool phrase,bool persistent,out int reason,IntPtr r);
  [DllImport("wlanapi.dll")]static extern void WlanFreeMemory(IntPtr p);
  static void Check(uint e,string op) { if(e!=0)throw new InvalidOperationException(op+"失败（Windows "+e+"）。"); }
  public static IntPtr Open() { uint version;IntPtr h;Check(WlanOpenHandle(2,IntPtr.Zero,out version,out h),"打开无线接口");return h; }
  public static void Close(IntPtr h) { WlanCloseHandle(h,IntPtr.Zero); }
  public static Status Query(IntPtr h) { IntPtr p;Check(WlanHostedNetworkQueryStatus(h,out p,IntPtr.Zero),"查询热点");try{return (Status)Marshal.PtrToStructure(p,typeof(Status));}finally{WlanFreeMemory(p);} }
  public static void Start(IntPtr h) { int reason;Check(WlanHostedNetworkStartUsing(h,out reason,IntPtr.Zero),"启动原生热点"); }
  public static string ActualBand(IntPtr h) { uint f=Query(h).Frequency;if(f>1000000)f/=1000;if((f>=1&&f<=14)||(f>=2412&&f<=2484))return "2.4 GHz";if((f>=32&&f<=177)||(f>=5000&&f<5925))return "5 GHz";if(f>=5925&&f<=7125)return "6 GHz";return "Unknown"; }
  public static void Stop(IntPtr h) { int reason;Check(WlanHostedNetworkForceStop(h,out reason,IntPtr.Zero),"停止原生热点"); }
  public static string WirelessJson() {
   IntPtr h=Open();IntPtr list=IntPtr.Zero;var result=new List<object>();
   try {Check(WlanEnumInterfaces(h,IntPtr.Zero,out list),"枚举无线接口");int count=Marshal.ReadInt32(list);int size=Marshal.SizeOf(typeof(InterfaceInfo));
    for(int i=0;i<count;i++) { var info=(InterfaceInfo)Marshal.PtrToStructure(IntPtr.Add(list,8+i*size),typeof(InterfaceInfo));uint n;IntPtr p;int type;Guid id=info.Guid;uint err=WlanQueryInterface(h,ref id,15,IntPtr.Zero,out n,out p,out type);object capable=null;
     if(err==0){try{capable=Marshal.ReadInt32(p)!=0;}finally{WlanFreeMemory(p);}}
     result.Add(new{Guid=info.Guid.ToString(),Description=info.Description,Hosted=capable});
    }return Json.Write(result);
   }finally{if(list!=IntPtr.Zero)WlanFreeMemory(list);Close(h);}
  }
  static byte[] Property(IntPtr h,int op) { uint size;IntPtr p;int type;Check(WlanHostedNetworkQueryProperty(h,op,out size,out p,out type,IntPtr.Zero),"读取热点设置");try{var b=new byte[size];Marshal.Copy(p,b,0,b.Length);return b;}finally{WlanFreeMemory(p);} }
  static void SetProperty(IntPtr h,int op,byte[] b) { int reason;Check(WlanHostedNetworkSetProperty(h,op,(uint)b.Length,b,out reason,IntPtr.Zero),"恢复热点设置"); }
  public static string SSID() { IntPtr h=Open();try{byte[] b=Property(h,0);return Encoding.UTF8.GetString(b,4,BitConverter.ToInt32(b,0));}finally{Close(h);} }
  public static string Backup(IntPtr h) {
   uint n;IntPtr p;bool phrase,persistent;int reason;Check(WlanHostedNetworkQuerySecondaryKey(h,out n,out p,out phrase,out persistent,out reason,IntPtr.Zero),"备份热点凭据");byte[] key=new byte[n];try{Marshal.Copy(p,key,0,key.Length);}finally{WlanFreeMemory(p);}
   return Secrets.Protect(Json.Write(new{Settings=Convert.ToBase64String(Property(h,0)),Enabled=Convert.ToBase64String(Property(h,3)),Key=Convert.ToBase64String(key),Phrase=phrase,Persistent=persistent}));
  }
  public static void Configure(IntPtr h,string ssid,string protectedPassword) {
   byte[] name=Encoding.UTF8.GetBytes(ssid);if(name.Length<1||name.Length>32)throw new InvalidOperationException("热点名称需要 1–32 个 UTF-8 字节。");
   byte[] settings=Property(h,0);Buffer.BlockCopy(BitConverter.GetBytes(name.Length),0,settings,0,4);Array.Clear(settings,4,32);Buffer.BlockCopy(name,0,settings,4,name.Length);SetProperty(h,0,settings);SetProperty(h,3,BitConverter.GetBytes(1));
   if(!String.IsNullOrEmpty(protectedPassword)) { string password=Secrets.Unprotect(protectedPassword);if(password.Length<8||password.Length>63||password.Any(c=>c<32||c>126))throw new InvalidOperationException("热点密码需为 8–63 位可打印 ASCII 字符。");byte[] b=Encoding.ASCII.GetBytes(password+"\0");int reason;Check(WlanHostedNetworkSetSecondaryKey(h,(uint)b.Length,b,true,true,out reason,IntPtr.Zero),"设置热点密码"); }
  }
  public static void Restore(IntPtr h,string backup) { var d=Json.Read(Secrets.Unprotect(backup));byte[] b=Convert.FromBase64String(Json.Text(d,"Key"));int reason;Check(WlanHostedNetworkSetSecondaryKey(h,(uint)b.Length,b,Convert.ToBoolean(d["Phrase"]),Convert.ToBoolean(d["Persistent"]),out reason,IntPtr.Zero),"恢复热点凭据");SetProperty(h,0,Convert.FromBase64String(Json.Text(d,"Settings")));SetProperty(h,3,Convert.FromBase64String(Json.Text(d,"Enabled"))); }
 }
}
