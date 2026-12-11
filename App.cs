using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace X2Switch {
 public sealed class Choice {
  public string Label {get;set;} public string Value {get;set;} public Dictionary<string,object> Data {get;set;}
  public override string ToString(){return Label;}
 }
 public sealed class MainWindow:Window {
  readonly string dataRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"x2switch");
  readonly string baseDir=Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
  readonly SolidColorBrush ink=Brush("#F2F5EF"),muted=Brush("#899286"),accent=Brush("#9BF00B");
  ComboBox upstream,hotspot,node,band,engine,duration;TextBox ssid,visiblePassword;PasswordBox password;CheckBox reveal,remember;
  TextBlock summary,subsummary,route,details,capabilities,clients,traffic,banner,clashStatus;Button start,stop,refresh,recover;
  DispatcherTimer timer;string sessionDir;int sessionRevision,workerPid;bool restartAfterRecovery,launching,stopRequested,refreshing,closing,hasClash,externalActive,polling;Dictionary<string,object> saved;
  [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
  static SolidColorBrush Brush(string color){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));}
  public MainWindow(bool startSaved=false){
   Title="x2switch";Width=1120;Height=860;MinWidth=960;MinHeight=720;WindowStartupLocation=WindowStartupLocation.CenterScreen;Background=Brush("#171C16");FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");FontSize=14;Foreground=ink;
   using(var iconStream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("x2switch.icon.png")){if(iconStream!=null){var bitmap=new System.Windows.Media.Imaging.BitmapImage();bitmap.BeginInit();bitmap.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;bitmap.StreamSource=iconStream;bitmap.EndInit();bitmap.Freeze();Icon=bitmap;}}
   Directory.CreateDirectory(dataRoot);saved=Load(Path.Combine(dataRoot,"settings.json"));
   Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri(Path.Combine(baseDir,"Theme.xaml"),UriKind.Absolute)});Resources["Accent"]=accent;try{accent.Color=(Color)ColorConverter.ConvertFromString(Setting("Accent","#9BF00B"));}catch{}
   SourceInitialized+=(s,e)=>{try{int dark=1;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref dark,4);}catch{}};
   var root=new Grid();root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(204)});root.ColumnDefinitions.Add(new ColumnDefinition());Content=root;
   var rail=new Border{Background=Brush("#191F18"),Padding=new Thickness(24,30,20,24)};root.Children.Add(rail);var side=new DockPanel();rail.Child=side;
   var foot=new StackPanel();DockPanel.SetDock(foot,Dock.Bottom);side.Children.Add(foot);foot.Children.Add(T("WINDOWS NATIVE GATEWAY",10,Brush("#75836A")));foot.Children.Add(T("v0.1.1  ·  本机运行",12,Brush("#899286"),new Thickness(0,8,0,0)));
   var nav=new StackPanel();side.Children.Add(nav);nav.Children.Add(T("x2switch",29,Brush("#F2F5EF")));nav.Children.Add(T("让代理接上游戏机",12,Brush("#899286"),new Thickness(0,7,0,38)));
   nav.Children.Add(T("●  代理热点",14,Brush("#9BF00B"),new Thickness(0,0,0,18)));
   var logButton=RailButton("打开本机记录");logButton.Click+=(s,e)=>OpenFolder(dataRoot);nav.Children.Add(logButton);
   var exportButton=RailButton("导出诊断报告");exportButton.Click+=async(s,e)=>await Export();nav.Children.Add(exportButton);
   var helpButton=RailButton("连接说明");helpButton.Click+=(s,e)=>MessageBox.Show(this,"1. 先在 Clash Verge Rev 中启动 Mihomo 服务。\n2. 选择已联网的有线或无线接口。\n3. 选择另一块无线网卡、热点名称、密码和频段。\n4. 点击启动并确认 Windows 权限提示。\n5. 手机 / Switch：IP 自动、DNS 自动、代理服务器关闭。\n\n停止共享会恢复本次修改前的网络与代理设置。\n游戏 NAT 类型和联机效果需要在真实设备上测试。","x2switch 连接说明",MessageBoxButton.OK,MessageBoxImage.Information);nav.Children.Add(helpButton);
   var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Grid.SetColumn(scroll,1);root.Children.Add(scroll);var body=new StackPanel{Margin=new Thickness(32,26,32,30)};scroll.Content=body;
   var header=new DockPanel{Margin=new Thickness(0,0,0,22)};body.Children.Add(header);refresh=Button("刷新设备",false);DockPanel.SetDock(refresh,Dock.Right);header.Children.Add(refresh);refresh.Click+=async(s,e)=>await RefreshDevices();
   var themeButton=Button("主题",false);themeButton.MinWidth=64;themeButton.Margin=new Thickness(0,0,10,0);DockPanel.SetDock(themeButton,Dock.Right);header.Children.Add(themeButton);themeButton.Click+=(s,e)=>ShowThemes(themeButton);
   var heading=new StackPanel();header.Children.Add(heading);heading.Children.Add(T("把代理，变成热点。",27,ink));heading.Children.Add(T("选择上游网络，通过 Clash 分享给手机与 Switch。",13,muted,new Thickness(0,8,0,0)));
   var status=Card(new Thickness(20));body.Children.Add(status);var statusBody=new StackPanel();status.Child=statusBody;
   var statusTop=new DockPanel();statusBody.Children.Add(statusTop);clashStatus=T("检查 Mihomo…",12,muted);DockPanel.SetDock(clashStatus,Dock.Right);statusTop.Children.Add(clashStatus);summary=T("准备你的代理热点",20,ink);statusTop.Children.Add(summary);
   subsummary=T("启动前会保存当前配置；停止后恢复。",12,muted,new Thickness(0,7,0,0));statusBody.Children.Add(subsummary);
   route=T("上游网络  →  Mihomo TUN  →  独立无线网卡  →  手机 / Switch",13,accent,new Thickness(0,20,0,0));route.TextWrapping=TextWrapping.Wrap;statusBody.Children.Add(route);
   banner=T("正在读取网卡与驱动能力…",12,muted,new Thickness(0,12,0,0));banner.TextWrapping=TextWrapping.Wrap;statusBody.Children.Add(banner);
   var columns=new Grid{Margin=new Thickness(0,18,0,0)};columns.ColumnDefinitions.Add(new ColumnDefinition());columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(18)});columns.ColumnDefinitions.Add(new ColumnDefinition());body.Children.Add(columns);
   var networkCard=Card(new Thickness(20));columns.Children.Add(networkCard);var network=new StackPanel();networkCard.Child=network;network.Children.Add(T("01  网络与代理",16,ink));
   upstream=Combo();hotspot=Combo();node=Combo();Field(network,"互联网上游",upstream,"已连接的以太网或 Wi-Fi");Field(network,"分享热点的无线网卡",hotspot,"使用独立网卡，保持上游连接");Field(network,"Clash 代理节点",node,"只列出声明支持 UDP 的独立节点");
   capabilities=T("",11,muted,new Thickness(0,12,0,0));capabilities.TextWrapping=TextWrapping.Wrap;network.Children.Add(capabilities);
   var wifiCard=Card(new Thickness(20));Grid.SetColumn(wifiCard,2);columns.Children.Add(wifiCard);var wifi=new StackPanel();wifiCard.Child=wifi;wifi.Children.Add(T("02  热点设置",16,ink));
   ssid=TextInput();ssid.Text=Setting("Ssid","x2switch");Field(wifi,"热点名称",ssid,null);
   var pwGrid=new Grid();password=new PasswordBox{Height=36,Padding=new Thickness(10,6,10,6),BorderBrush=Brush("#485143"),BorderThickness=new Thickness(1),Background=Brush("#252B23")};visiblePassword=TextInput();visiblePassword.Visibility=Visibility.Collapsed;pwGrid.Children.Add(password);pwGrid.Children.Add(visiblePassword);
   Field(wifi,"热点密码",pwGrid,"8–63 位英文 / 数字 / 符号；留空沿用原密码");
   var checks=new WrapPanel{Margin=new Thickness(0,8,0,0)};reveal=new CheckBox{Content="显示密码",FontSize=11,Foreground=muted,Margin=new Thickness(0,0,14,0)};remember=new CheckBox{Content="在本机加密记住",IsChecked=true,FontSize=11,Foreground=muted};checks.Children.Add(reveal);checks.Children.Add(remember);wifi.Children.Add(checks);
   reveal.Checked+=(s,e)=>{visiblePassword.Text=password.Password;password.Visibility=Visibility.Collapsed;visiblePassword.Visibility=Visibility.Visible;};reveal.Unchecked+=(s,e)=>{password.Password=visiblePassword.Text;visiblePassword.Visibility=Visibility.Collapsed;password.Visibility=Visibility.Visible;};
   try{string secret=Setting("PasswordProtected","");if(secret.Length>0)password.Password=Secrets.Unprotect(secret);}catch{}
   var small=new Grid{Margin=new Thickness(0,14,0,0)};small.ColumnDefinitions.Add(new ColumnDefinition());small.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});small.ColumnDefinitions.Add(new ColumnDefinition());wifi.Children.Add(small);
   var frequency=new StackPanel();small.Children.Add(frequency);band=Combo();Field(frequency,"频段",band,null);var timerPanel=new StackPanel();Grid.SetColumn(timerPanel,2);small.Children.Add(timerPanel);duration=Combo();duration.Items.Add(new Choice{Label="直到手动停止",Value="0"});duration.Items.Add(new Choice{Label="30 分钟后停止",Value="1800"});duration.Items.Add(new Choice{Label="2 小时后停止",Value="7200"});duration.SelectedIndex=0;Field(timerPanel,"共享时长",duration,null);
   engine=Combo();engine.Items.Add(new Choice{Label="Windows 移动热点 · 可选频段",Value="mobile"});engine.Items.Add(new Choice{Label="传统 Hosted Network · 自动频段",Value="legacy"});engine.SelectedIndex=0;Field(wifi,"热点方式",engine,"WPA2-Personal · 停止时恢复原热点设置");
   var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,20,0,0)};body.Children.Add(actions);start=Button("启动代理热点",true);stop=Button("停止并恢复",false);stop.IsEnabled=false;recover=Button("恢复上次会话",false);recover.IsEnabled=false;
   recover.Margin=new Thickness(0,0,12,0);actions.Children.Add(recover);stop.Margin=new Thickness(0,0,12,0);actions.Children.Add(stop);actions.Children.Add(start);
   start.Click+=async(s,e)=>await StartGateway();stop.Click+=(s,e)=>StopGateway();recover.Click+=(s,e)=>Recover();
   var live=Card(new Thickness(18));live.Margin=new Thickness(0,18,0,0);body.Children.Add(live);var liveGrid=new Grid();liveGrid.ColumnDefinitions.Add(new ColumnDefinition());liveGrid.ColumnDefinitions.Add(new ColumnDefinition());live.Child=liveGrid;clients=T("客户端  —",14,ink);traffic=T("TUN 连接  —",14,ink);Grid.SetColumn(traffic,1);liveGrid.Children.Add(clients);liveGrid.Children.Add(traffic);
   details=T("客户端连接信息将在启动后显示。",12,muted,new Thickness(0,12,0,0));details.TextWrapping=TextWrapping.Wrap;body.Children.Add(details);
   foreach(var combo in new[]{upstream,hotspot,node})combo.SelectionChanged+=(s,e)=>UpdateRoute();hotspot.SelectionChanged+=(s,e)=>UpdateBands();engine.SelectionChanged+=(s,e)=>UpdateBands();
   Loaded+=async(s,e)=>{await RefreshDevices();if(startSaved)await StartGateway(true);};Closing+=OnClosing;
   timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};timer.Tick+=async(s,e)=>await Poll();timer.Start();
  }
  static TextBlock T(string text,double size,Brush color,Thickness? margin=null){return new TextBlock{Text=text,FontSize=size,Foreground=color,Margin=margin??new Thickness(0)};}
  void ShowThemes(Button owner){var menu=new ContextMenu();string[,] colors={{"Xbox 绿","#9BF00B"},{"冰川蓝","#55D8FF"},{"电光紫","#C69CFF"},{"琥珀橙","#FFBD59"}};for(int i=0;i<4;i++){string color=colors[i,1];var item=new MenuItem{Header=colors[i,0],Foreground=Brush(color)};item.Click+=(s,e)=>{accent.Color=(Color)ColorConverter.ConvertFromString(color);saved["Accent"]=color;Json.Save(Path.Combine(dataRoot,"settings.json"),saved);};menu.Items.Add(item);}owner.ContextMenu=menu;menu.PlacementTarget=owner;menu.IsOpen=true;}
  Border Card(Thickness padding){return new Border{Background=Brush("#242923"),BorderBrush=Brush("#46513F"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=padding};}
  Button Button(string text,bool primary){return new Button{Content=text,Height=40,MinWidth=114,Padding=new Thickness(16,0,16,0),Background=primary?accent:Brush("#242923"),Foreground=primary?Brush("#152000"):ink,BorderBrush=primary?accent:Brush("#485143"),BorderThickness=new Thickness(1),Cursor=System.Windows.Input.Cursors.Hand};}
  Button RailButton(string text){return new Button{Content=text,HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(0,10,0,10),Margin=new Thickness(0,0,0,5),Background=Brush("#191F18"),Foreground=Brush("#B0BCA6"),BorderThickness=new Thickness(0),Cursor=System.Windows.Input.Cursors.Hand};}
  ComboBox Combo(){return new ComboBox{Height=36,FontSize=12,Padding=new Thickness(7,4,7,4),BorderBrush=Brush("#485143"),Background=Brush("#252B23"),HorizontalContentAlignment=HorizontalAlignment.Stretch};}
  new TextBox TextInput(){return new TextBox{Height=36,Padding=new Thickness(10,6,10,6),BorderBrush=Brush("#485143"),BorderThickness=new Thickness(1),Background=Brush("#252B23")};}
  void Field(Panel parent,string label,UIElement control,string hint){parent.Children.Add(T(label,12,muted,new Thickness(0,15,0,7)));parent.Children.Add(control);if(hint!=null){var t=T(hint,10,muted,new Thickness(0,5,0,0));t.TextWrapping=TextWrapping.Wrap;parent.Children.Add(t);}}
  static Dictionary<string,object> Load(string path){try{return Json.Load(path);}catch{return new Dictionary<string,object>();}}
  string Setting(string key,string fallback){string value=Json.Text(saved,key);return value.Length>0?value:fallback;}
  static IEnumerable<Dictionary<string,object>> Maps(object array){var list=array as IEnumerable;if(list==null)yield break;foreach(object item in list){var map=item as Dictionary<string,object>;if(map!=null)yield return map;}}
  static string First(object array){var list=array as IEnumerable;if(list==null)return "";foreach(object item in list)if(item!=null)return item.ToString();return "";}
  Choice Selected(ComboBox combo){return combo.SelectedItem as Choice;}
  static bool Flag(Dictionary<string,object> d,string key){return d!=null&&d.ContainsKey(key)&&d[key]!=null&&Convert.ToBoolean(d[key]);}
  void SelectValue(ComboBox combo,string value){foreach(Choice c in combo.Items)if(c.Value==value){combo.SelectedItem=c;return;}if(combo.Items.Count>0)combo.SelectedIndex=0;}
  async Task<Dictionary<string,object>> Inspect(){
   string dir=Path.Combine(dataRoot,"inspections",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);string request=Path.Combine(dir,"request.json");Json.Save(request,new Dictionary<string,object>());
   await Task.Run(()=>{var psi=Script("inspect",request,false);psi.RedirectStandardOutput=true;psi.RedirectStandardError=true;using(var p=Process.Start(psi)){var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();if(!p.WaitForExit(45000)){try{p.Kill();}catch{}throw new TimeoutException("设备检测超时。");}Task.WaitAll(stdout,stderr);if(!File.Exists(Path.Combine(dir,"inspect.json")))throw new InvalidOperationException("设备检测失败，请查看本机记录。 "+stderr.Result.Substring(0,Math.Min(240,stderr.Result.Length)));}});
   return Load(Path.Combine(dir,"inspect.json"));
  }
  ProcessStartInfo Script(string action,string request,bool elevated){return new ProcessStartInfo{FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe"),Arguments="-NoProfile -ExecutionPolicy Bypass -File \""+Path.Combine(baseDir,"gateway.ps1")+"\" -Action "+action+" -RequestFile \""+request+"\"",UseShellExecute=elevated,Verb=elevated?"runas":"",CreateNoWindow=!elevated,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=baseDir};}
  async Task RefreshDevices(){
   if(refreshing)return;refreshing=true;refresh.IsEnabled=false;banner.Text="正在检测设备、热点频段与 Mihomo…";
   try{
    var d=await Inspect();string oldUp=Selected(upstream)==null?Setting("UpstreamGuid",""):Selected(upstream).Value;string oldAp=Selected(hotspot)==null?Setting("HotspotGuid",""):Selected(hotspot).Value;upstream.Items.Clear();hotspot.Items.Clear();
    foreach(var a in Maps(d["Adapters"])){
     var c=new Choice{Value=Json.Text(a,"Guid"),Label=Json.Text(a,"Name")+" · "+Json.Text(a,"Description"),Data=a};upstream.Items.Add(c);if(Flag(a,"Wireless"))hotspot.Items.Add(new Choice{Value=c.Value,Label=c.Label,Data=a});
    }
    SelectValue(upstream,oldUp);if(oldUp.Length==0){foreach(Choice c in upstream.Items)if(Json.Text(c.Data,"Status")=="Up"&&First(c.Data["Gateway"]).Length>0){upstream.SelectedItem=c;break;}}
    SelectValue(hotspot,oldAp);if(oldAp.Length==0){foreach(Choice c in hotspot.Items)if(c.Value!=(Selected(upstream)==null?"":Selected(upstream).Value)&&(Flag(Json.Map(c.Data,"Mobile"),"Supported")||Flag(c.Data,"Hosted"))){hotspot.SelectedItem=c;break;}}
    var chosen=Selected(hotspot);if(chosen!=null&&Flag(Json.Map(chosen.Data,"Mobile"),"KnownBindingFailure")&&Flag(chosen.Data,"Hosted"))engine.SelectedIndex=1;
    var clash=Json.Map(d,"Clash");hasClash=clash!=null;node.Items.Clear();
    if(clash!=null){foreach(var p in Maps(clash["Nodes"]).OrderBy(x=>Json.Text(x,"Name").Contains("香港S07")?0:1).ThenBy(x=>Json.Text(x,"Name")))node.Items.Add(new Choice{Label=Json.Text(p,"Name"),Value=Json.Text(p,"Name"),Data=p});SelectValue(node,Setting("Node",""));clashStatus.Text="●  Mihomo 已连接 · "+Json.Text(clash,"Mode");clashStatus.Foreground=accent;}else{clashStatus.Text="Mihomo 未就绪";clashStatus.Foreground=Brush("#B65A36");}
    var hs=Json.Map(d,"Hotspot");externalActive=hs!=null&&Convert.ToInt32(hs["State"])==2&&sessionDir==null;
    banner.Text=externalActive?"检测到已有热点；x2switch 不会接管其他会话。请先关闭已有热点。":hasClash?"已读取网卡能力。启动后，电脑流量也会采用所选节点；停止时恢复。":Json.Text(d,"ClashError");
    UpdateBands();UpdateRoute();FindRecoverable();start.IsEnabled=hasClash&&!externalActive&&sessionDir==null;
   }catch(Exception ex){banner.Text=ex.Message;start.IsEnabled=false;}finally{refreshing=false;refresh.IsEnabled=true;}
  }
  void UpdateBands(){
   if(band==null||engine==null)return;string prior=Selected(band)==null?Setting("Band","TwoPointFourGigahertz"):Selected(band).Value;band.Items.Clear();var ap=Selected(hotspot);bool legacy=Selected(engine)!=null&&Selected(engine).Value=="legacy";
   if(legacy){band.Items.Add(new Choice{Label="自动 · 实际频段启动后显示",Value="Auto"});capabilities.Text="传统热点由驱动选择频段，不能强制指定。此模式会核实热点实际使用的是所选独立网卡。";}
   else if(ap!=null){var mobile=Json.Map(ap.Data,"Mobile");var bands=mobile!=null&&mobile.ContainsKey("Bands")?(mobile["Bands"] as IEnumerable):null;if(bands!=null)foreach(object value in bands){string v=Convert.ToString(value);string label=v=="TwoPointFourGigahertz"?"2.4 GHz · 兼容优先":v=="FiveGigahertz"?"5 GHz · 低干扰":v=="SixGigahertz"?"6 GHz":"自动";band.Items.Add(new Choice{Label=label,Value=v});}capabilities.Text=Flag(mobile,"KnownBindingFailure")?"本机已发现该驱动的选卡限制：移动热点可能误用主板网卡。建议传统模式；错误归属会阻止共享。":Flag(mobile,"Supported")?"仅显示所选网卡报告支持的频段。启动时仍会核实热点的实际物理网卡。":"该网卡的移动热点不可用；若支持，可选择传统模式。";}
   SelectValue(band,prior);
  }
  void UpdateRoute(){if(route==null)return;route.Text=(Selected(upstream)==null?"上游网络":Json.Text(Selected(upstream).Data,"Name"))+"  →  Mihomo TUN  →  "+(Selected(hotspot)==null?"独立无线网卡":Json.Text(Selected(hotspot).Data,"Name"))+"  →  手机 / Switch";}
  async Task StartGateway(bool approved=false){
   if(sessionDir!=null||launching)return;
   var pending=RecoveryCandidate.Find(Path.Combine(dataRoot,"sessions"));if(pending!=null){await RecoverSaved(pending,true,approved);return;}
   var up=Selected(upstream);var ap=Selected(hotspot);var proxy=Selected(node);var frequency=Selected(band);if(up==null||ap==null||proxy==null||frequency==null){MessageBox.Show(this,"请先选择可用的上游、独立无线网卡、节点和频段。","x2switch");return;}
   if(up.Value==ap.Value||Json.Text(up.Data,"Status")!="Up"||First(up.Data["Gateway"]).Length==0){MessageBox.Show(this,"上游需要已经联网，并且与热点无线网卡分开。","x2switch");return;}
   string name=ssid.Text.Trim();string pw=reveal.IsChecked==true?visiblePassword.Text:password.Password;if(Encoding.UTF8.GetByteCount(name)<1||Encoding.UTF8.GetByteCount(name)>32||name.Any(Char.IsControl)){MessageBox.Show(this,"热点名称需要 1–32 个 UTF-8 字节，且不能包含控制字符。","x2switch");return;}
   if(pw.Length>0&&(pw.Length<8||pw.Length>63||pw.Any(c=>c<32||c>126))){MessageBox.Show(this,"密码需要 8–63 位可打印的英文、数字或符号。","x2switch");return;}
   string preview="上游："+up.Label+"\n热点网卡："+ap.Label+"\n节点："+proxy.Value+"\n热点："+name+"\n频段："+frequency.Label+"\n\n启动将启用 Windows 共享与 TUN，并将电脑的 Mihomo 切为全局模式、绑定所选上游。电脑现有代理连接可能沿用旧策略。\n\n会先备份；停止或关闭客户端时恢复。本次不更改订阅、家庭路由器或防火墙开关。";
   if(!approved&&MessageBox.Show(this,preview,"启动 x2switch",MessageBoxButton.OKCancel,MessageBoxImage.Information)!=MessageBoxResult.OK)return;
   string dir=Path.Combine(dataRoot,"sessions",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(dir);
   string encrypted=pw.Length>0?Secrets.Protect(pw):"";var request=new Dictionary<string,object>{{"UpstreamGuid",up.Value},{"HotspotGuid",ap.Value},{"Node",proxy.Value},{"Ssid",name},{"PasswordProtected",encrypted},{"Band",frequency.Value},{"Engine",Selected(engine).Value},{"DurationSeconds",Int32.Parse(Selected(duration).Value)}};
   Json.Save(Path.Combine(dir,"request.json"),request);File.WriteAllText(Path.Combine(dir,"heartbeat"),"alive");
   BeginSession(dir,false);
   try{using(var p=Process.Start(Script("run",Path.Combine(dir,"request.json"),true))){workerPid=p.Id;}Json.Save(Path.Combine(dataRoot,"active.json"),new{Session=dir});saved=new Dictionary<string,object>(request);saved.Remove("DurationSeconds");saved["Accent"]=accent.Color.ToString();saved["PasswordProtected"]=remember.IsChecked==true?encrypted:"";Json.Save(Path.Combine(dataRoot,"settings.json"),saved);}
   catch(Win32Exception ex){LaunchFailed(ex.NativeErrorCode==1223?"已取消 Windows 管理员授权。":ex.Message);}catch(Exception ex){LaunchFailed(ex.Message);}finally{launching=false;}
   await Poll();
  }
  void ClearMetrics(){clients.Text="客户端  —";traffic.Text="全机 TUN 连接  —";}
  void Transition(bool restoring){summary.Text=restoring?"正在停止并恢复":"正在启动代理热点";subsummary.Text=restoring?"正在撤销共享并恢复原来的代理与热点设置。":"Windows 正在验证网卡、ICS 与转发，请稍候。";clashStatus.Text=restoring?"共享恢复中":"共享启动中";clashStatus.Foreground=muted;ClearMetrics();details.Text="手机 / Switch 的互联网访问需要在设备上确认。";}
  void BeginSession(string dir,bool restoring){sessionRevision++;sessionDir=dir;workerPid=0;launching=true;stopRequested=restoring;SetRunningControls(true);recover.IsEnabled=false;Transition(restoring);banner.Text="等待 Windows 管理员授权…";}
  void LaunchFailed(string message){if(workerPid==0){sessionDir=null;sessionRevision++;SetRunningControls(false);summary.Text="操作未启动";clashStatus.Text="共享未启动";}banner.Text=message;}
  void SetRunningControls(bool active){foreach(var c in new Control[]{upstream,hotspot,node,band,engine,duration,ssid,password,visiblePassword})c.IsEnabled=!active;start.IsEnabled=!active&&hasClash&&!externalActive;stop.IsEnabled=active;refresh.IsEnabled=!active;}
  void StopGateway(){if(sessionDir==null||launching)return;File.WriteAllText(Path.Combine(sessionDir,"stop.signal"),"stop");stopRequested=true;stop.IsEnabled=false;Transition(true);}
  async Task Poll(){
   if(polling||launching||sessionDir==null)return;polling=true;string readDir=sessionDir;int revision=sessionRevision;
   try{File.WriteAllText(Path.Combine(readDir,"heartbeat"),"alive");var d=await Task.Run(()=>Load(Path.Combine(readDir,"status.json")));if(!SessionStatus.Accept(sessionDir,sessionRevision,workerPid,readDir,revision,d)){if(sessionDir==readDir&&sessionRevision==revision)CheckWorker();return;}string phase=Json.Text(d,"phase");
    if(stopRequested&&(phase=="running"||phase=="starting"||phase=="degraded"))return;
    if(!SessionStatus.Fresh(d,DateTime.Now)){clashStatus.Text="共享状态待确认";clashStatus.Foreground=muted;ClearMetrics();banner.Text="后台状态更新超时，正在检查会话。";CheckWorker();return;}
    if(phase=="running"){clashStatus.Text=Flag(d,"gatewayHealthy")?"● 本机共享与转发正常":"共享已启动 · 转发待确认";clashStatus.Foreground=Flag(d,"gatewayHealthy")?accent:muted;summary.Text="代理热点正在运行";subsummary.Text=Json.Text(d,"ssid")+"  ·  "+Json.Text(d,"node");clients.Text="已连接客户端  "+Json.Text(d,"peers");if(d.ContainsKey("tcp"))traffic.Text="全机 TUN   TCP "+Json.Text(d,"tcp")+"  /  UDP "+Json.Text(d,"udp");details.Text="网关 "+(d.ContainsKey("gateway")?First(d["gateway"]):"—")+"  ·  IP / DNS 自动  ·  客户端代理关闭\n手机联网、游戏 NAT 与多人联机需在设备上确认；TUN 数字包含电脑流量。";banner.Text="正在共享 · "+(Json.Text(d,"actualBand").Length>0?Json.Text(d,"actualBand")+" · 驱动自动":Json.Text(d,"band")=="TwoPointFourGigahertz"?"2.4 GHz":Json.Text(d,"band")=="FiveGigahertz"?"5 GHz":Json.Text(d,"band"));}
    else if(phase=="starting"||phase=="restoring"||phase=="failing"){Transition(phase!="starting");banner.Text=Json.Text(d,"message");}
    else if(phase=="degraded"){summary.Text="共享路径异常";clashStatus.Text="转发验证未通过";clashStatus.Foreground=Brush("#FFBD59");ClearMetrics();banner.Text=Json.Text(d,"message");details.Text="正在复查 ICS、TUN 和 IPv4 转发；持续异常时会停止并恢复。";}
    else if(SessionStatus.Terminal(phase)){bool needs=phase=="recovery-needed";summary.Text=needs?"需要完成恢复":phase=="error"?"热点未能继续运行":"代理热点已停止";banner.Text=Json.Text(d,"message");ClearMetrics();details.Text="";if(d.ContainsKey("Errors")){string error=String.Join("\n",((IEnumerable)d["Errors"]).Cast<object>().Select(Convert.ToString));if(error.Length>0)details.Text=error;}subsummary.Text=needs?"备份仍保留，可使用“恢复上次会话”。":"配置备份与诊断记录已保存在本机。";sessionDir=null;sessionRevision++;clashStatus.Text="共享已停止";clashStatus.Foreground=muted;SetRunningControls(false);recover.IsEnabled=needs;FindRecoverable();if(restartAfterRecovery){restartAfterRecovery=false;if(phase=="stopped"&&!needs)await StartGateway(true);}}
    else{clashStatus.Text="共享状态待确认";clashStatus.Foreground=muted;ClearMetrics();banner.Text="等待后台报告有效状态。";CheckWorker();}
   }catch(Exception ex){banner.Text="读取状态失败："+ex.Message;}finally{polling=false;}
  }
  void CheckWorker(){if(workerPid<=0)return;try{using(var p=Process.GetProcessById(workerPid)){if(!p.HasExited)return;}}catch(ArgumentException){}catch{return;}summary.Text="后台已退出，需检查恢复";clashStatus.Text="共享状态待确认";clashStatus.Foreground=Brush("#FFBD59");ClearMetrics();banner.Text="后台进程已退出，尚未收到恢复完成记录。请使用“恢复上次会话”。";recover.IsEnabled=File.Exists(Path.Combine(sessionDir,"backup.json"));stop.IsEnabled=false;}
  void FindRecoverable(){if(sessionDir!=null)return;var candidate=RecoveryCandidate.Find(Path.Combine(dataRoot,"sessions"));recover.IsEnabled=candidate!=null&&!candidate.WorkerAlive;if(candidate!=null){summary.Text=candidate.WorkerAlive?"检测到仍在运行的后台":"检测到未完成的上次会话";subsummary.Text="恢复入口会查找历史备份，启动失败不会覆盖它。";banner.Text=candidate.WorkerAlive?"请先在原客户端停止共享。":"点击恢复上次会话，或直接启动以先清理本应用遗留的共享。";}}
  async void Recover(){var candidate=RecoveryCandidate.Find(Path.Combine(dataRoot,"sessions"));if(candidate!=null)await RecoverSaved(candidate,false,false);}
  async Task RecoverSaved(RecoveryCandidate candidate,bool startAfter,bool approved){
   if(launching)return;if(candidate.WorkerAlive){banner.Text="原后台仍在运行，请先在原客户端停止共享。";return;}
   var state=Load(Path.Combine(candidate.DirectoryPath,"status.json"));bool full=Flag(state,"NeedsRecovery");
   string message=full?"按历史备份恢复 x2switch 未完成的网络与代理设置。":"仅清理历史备份中属于 x2switch 的残留 ICS 标记，保留当前代理策略。正在使用的热点及其他软件的共享会阻止清理。";
   if(startAfter)message+="\n清理成功后将按当前选择启动热点，临时切换 Mihomo 为全局模式并绑定所选上游。停止时恢复。";
   if(!approved&&MessageBox.Show(this,message,"恢复 x2switch",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
   BeginSession(candidate.DirectoryPath,true);restartAfterRecovery=startAfter;
   try{Json.Save(Path.Combine(dataRoot,"active.json"),new{Session=candidate.DirectoryPath});using(var p=Process.Start(Script(full?"recover":"repair",Path.Combine(candidate.DirectoryPath,"request.json"),true))){workerPid=p.Id;}}
   catch(Exception ex){restartAfterRecovery=false;LaunchFailed(ex.Message);}finally{launching=false;}await Poll();
  }
  async Task Export(){try{var d=await Inspect();string folder=Path.Combine(dataRoot,"reports");Directory.CreateDirectory(folder);string path=Path.Combine(folder,"x2switch-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".json");Json.Save(path,d);OpenFolder(folder);}catch(Exception ex){MessageBox.Show(this,ex.Message,"导出失败");}}
  static void OpenFolder(string path){Directory.CreateDirectory(path);Process.Start(new ProcessStartInfo{FileName=path,UseShellExecute=true});}
  async void OnClosing(object sender,CancelEventArgs e){if(launching){e.Cancel=true;return;}if(closing||sessionDir==null)return;e.Cancel=true;if(MessageBox.Show(this,"关闭客户端会停止热点，并恢复本次修改前的网络设置。","关闭 x2switch",MessageBoxButton.OKCancel,MessageBoxImage.Information)!=MessageBoxResult.OK)return;closing=true;StopGateway();for(int i=0;i<20&&sessionDir!=null;i++){await Task.Delay(1000);await Poll();}timer.Stop();Close();}
 }
 public static class Program {
  [STAThread]public static void Main(string[] args){
   bool preview=args.Contains("--preview");bool first;using(var mutex=new Mutex(true,preview?"Local\\x2switch.Preview":"Local\\x2switch.Client",out first)){if(!first){MessageBox.Show("x2switch 已在运行。","x2switch");return;}try{var app=new Application();app.DispatcherUnhandledException+=(s,e)=>{MessageBox.Show(e.Exception.Message,"x2switch");e.Handled=true;};var window=new MainWindow(args.Contains("--start-saved"));if(preview)window.Title="x2switch · 预览";app.Run(window);}catch(Exception ex){MessageBox.Show(ex.Message,"x2switch");}}
  }
 }
}
