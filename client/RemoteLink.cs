using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.ServiceProcess;

namespace RemoteLink {
public class LocalState {
 public string Token="",UserId="",Username="",DeviceId="",DeviceToken="",OwnerId="",PeerId="",HostPassword="",Rendezvous="",PublicKey="";
 public bool Remote=true,Files=true,Terminal=true,Configured=false,DriverRequested=false;
}
public static class Store {
 public static readonly string DirectoryPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RemoteLink");
 public static readonly string FilePath=Path.Combine(DirectoryPath,"identity.bin");
 public static JavaScriptSerializer Json=new JavaScriptSerializer();
 public static LocalState Load(){if(!File.Exists(FilePath))return new LocalState();return Json.Deserialize<LocalState>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FilePath),null,DataProtectionScope.CurrentUser)));}
 public static void Save(LocalState state){Directory.CreateDirectory(DirectoryPath);byte[] bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Serialize(state)),null,DataProtectionScope.CurrentUser);string temp=FilePath+".next";File.WriteAllBytes(temp,bytes);if(File.Exists(FilePath))File.Replace(temp,FilePath,null);else File.Move(temp,FilePath);}
 public static string Random(int count){byte[] bytes=new byte[count];using(var r=RandomNumberGenerator.Create())r.GetBytes(bytes);return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();}
}
public class Api {
 public string Origin;
 readonly HttpClient client=new HttpClient(){Timeout=TimeSpan.FromSeconds(15)};
 public Api(string origin){var u=new Uri(origin);if(u.Scheme!="https"&&!u.IsLoopback)throw new Exception("服务器必须使用 HTTPS");Origin=origin.TrimEnd('/');}
 public async Task<Dictionary<string,object>> Call(string path,object data=null,string token=""){
  using(var req=new HttpRequestMessage(data==null?HttpMethod.Get:HttpMethod.Post,Origin+path)){
   if(token!="")req.Headers.TryAddWithoutValidation("Authorization","Bearer "+token);
   if(data!=null)req.Content=new StringContent(Store.Json.Serialize(data),Encoding.UTF8,"application/json");
   using(var response=await client.SendAsync(req)){var value=Store.Json.Deserialize<Dictionary<string,object>>(await response.Content.ReadAsStringAsync());if(!response.IsSuccessStatusCode)throw new ApiError(value.ContainsKey("error")?Convert.ToString(value["error"]):"请求失败",(int)response.StatusCode);return value;}
  }
 }
}
public class ApiError:Exception {public int Status;public ApiError(string message,int status):base(message){Status=status;}}
public static class Engine {
 public static readonly string Installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"RustDesk","rustdesk.exe");
 public static string Bundled {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine","rustdesk.exe");}}
 public const string ExpectedHash="9661a978cf138453dfffd6db3140fd5a8775a66c98bc676d247db576388673e0";
 public static string Quote(string text){var result=new StringBuilder("\"");int slashes=0;foreach(char c in text){if(c=='\\'){slashes++;continue;}if(c=='"'){result.Append('\\',slashes*2+1);result.Append(c);slashes=0;continue;}result.Append('\\',slashes);slashes=0;result.Append(c);}result.Append('\\',slashes*2);result.Append('"');return result.ToString();}
 public static string Run(string file,params string[] args){using(var p=new Process()){p.StartInfo=new ProcessStartInfo(file,String.Join(" ",args.Select(Quote))){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WindowStyle=ProcessWindowStyle.Hidden};p.Start();var output=p.StandardOutput.ReadToEndAsync();var error=p.StandardError.ReadToEndAsync();if(!p.WaitForExit(60000)){try{p.Kill();}catch{}throw new Exception("远控引擎操作超时");}Task.WaitAll(output,error);if(p.ExitCode!=0)throw new Exception("远控引擎操作失败，代码 "+p.ExitCode);return output.Result.Trim();}}
 public static bool ServiceRunning(){try{using(var s=new ServiceController("RustDesk"))return s.Status==ServiceControllerStatus.Running;}catch{return false;}}
 public static bool Available(){return File.Exists(Installed)&&ServiceRunning();}
 public static string GetId(){if(!Available())return "";var result=Run(Installed,"--get-id");return System.Text.RegularExpressions.Regex.Match(result,@"\b\d{6,16}\b").Value;}
 public static void Configure(){
  var state=Store.Load();if(state.Rendezvous==""||state.PublicKey==""||state.HostPassword.Length<24)throw new Exception("请先从客户端准备配置");
  if(File.Exists(Installed)&&!state.Configured)throw new Exception("检测到已有 RustDesk 安装。为保护原配置，请先备份并卸载旧安装，再配置本机。");
  if(!File.Exists(Bundled))throw new Exception("缺少官方引擎文件");
  using(var sha=SHA256.Create()){var actual=BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(Bundled))).Replace("-","").ToLowerInvariant();if(actual!=ExpectedHash)throw new Exception("引擎校验失败，请重新下载安装包");}
  if(!File.Exists(Installed)){Run(Bundled,"--silent-install","printer=0");for(int i=0;i<20&&!Available();i++)Thread.Sleep(500);}
  if(!Available())throw new Exception("远控服务未启动，请在 Windows 服务中检查 RustDesk");
  string[,] settings={{"custom-rendezvous-server",state.Rendezvous},{"key",state.PublicKey},{"relay-server","127.0.0.1:9"},{"api-server",""},{"force-always-relay","N"},{"enable-keyboard",state.Remote?"Y":"N"},{"enable-clipboard",state.Remote?"Y":"N"},{"enable-file-transfer",state.Files?"Y":"N"},{"enable-terminal",state.Terminal?"Y":"N"},{"approve-mode","password"},{"verification-method","use-permanent-password"}};
  for(int i=0;i<settings.GetLength(0);i++){Run(Installed,"--option",settings[i,0],settings[i,1]);if(Run(Installed,"--option",settings[i,0])!=settings[i,1])throw new Exception("引擎配置校验失败："+settings[i,0]);}
  string changed=Run(Installed,"--password",state.HostPassword);if(changed.IndexOf("Done",StringComparison.OrdinalIgnoreCase)<0)throw new Exception("无人值守口令设置未确认，请检查管理员权限");
  state.PeerId=GetId();if(state.PeerId=="")throw new Exception("尚未取得设备 ID，请稍后重试");state.Configured=true;Store.Save(state);
 }
 public static void InstallDriver(){if(!File.Exists(Installed))throw new Exception("请先配置远控引擎");Run(Installed,"--install-idd");}
 public static void Connect(string mode,string peer,string password){
  if(!Available())throw new Exception("请先配置本机远控引擎");if(!System.Text.RegularExpressions.Regex.IsMatch(peer,@"^\d{6,16}$"))throw new Exception("设备 ID 格式错误");
  string action=mode=="files"?"--file-transfer":mode=="terminal"?"--terminal":"--connect";
  Process.Start(new ProcessStartInfo(Installed,action+" "+Quote(peer)+" --password "+Quote(password)){UseShellExecute=false});
 }
}
public class MainWindow:Window {
 readonly Api api;LocalState state;bool registering=false,busy=false;DispatcherTimer timer;TextBox username,deviceName;PasswordBox password;TextBlock status,accountLabel;StackPanel loginPanel,workspace,devices;CheckBox remote,files,terminal;Button authButton,updateButton;bool updateBusy=false;Release availableRelease;
 public MainWindow(string origin,bool automaticUpdates=true){
  api=new Api(origin);state=Store.Load();Title="澜翻远程";Width=1080;Height=760;MinWidth=960;MinHeight=650;WindowStartupLocation=WindowStartupLocation.CenterScreen;FontFamily=new FontFamily("Segoe UI");FontSize=14;Background=Brush("#F5F6F4");Foreground=Brush("#202D29");
  var root=new Grid(){Margin=new Thickness(28)};root.RowDefinitions.Add(new RowDefinition(){Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition());root.RowDefinitions.Add(new RowDefinition(){Height=GridLength.Auto});Content=root;
  var header=new DockPanel(){Margin=new Thickness(0,0,0,24)};updateButton=Button("检查更新",async()=>await CheckForUpdates(false));DockPanel.SetDock(updateButton,Dock.Right);header.Children.Add(updateButton);header.Children.Add(Text("澜翻远程",25,FontWeights.SemiBold));accountLabel=Text("Windows · 直连优先",13,FontWeights.Normal);accountLabel.HorizontalAlignment=HorizontalAlignment.Right;header.Children.Add(accountLabel);root.Children.Add(header);
  var body=new Grid();body.ColumnDefinitions.Add(new ColumnDefinition(){Width=new GridLength(290)});body.ColumnDefinitions.Add(new ColumnDefinition(){Width=new GridLength(24)});body.ColumnDefinitions.Add(new ColumnDefinition());Grid.SetRow(body,1);root.Children.Add(body);
  var side=new StackPanel();side.Children.Add(Text("连接自己的另一台电脑",21,FontWeights.SemiBold));side.Children.Add(Paragraph("同一账号管理设备。画面、文件和终端走电脑间加密直连。",0,10,0,24));
  loginPanel=new StackPanel();username=Input("用户名");password=new PasswordBox(){Padding=new Thickness(10),Margin=new Thickness(0,4,0,14)};loginPanel.Children.Add(Label("用户名"));loginPanel.Children.Add(username);loginPanel.Children.Add(Label("密码（至少 10 位）"));loginPanel.Children.Add(password);authButton=Button("登录",async()=>await Authenticate(),true);loginPanel.Children.Add(authButton);loginPanel.Children.Add(Button("登录 / 注册切换",()=>{registering=!registering;authButton.Content=registering?"注册并登录":"登录";SetStatus(registering?"注册账号，用于管理自己的设备。":"请输入已有账号。");}));side.Children.Add(loginPanel);
  workspace=new StackPanel(){Visibility=Visibility.Collapsed};deviceName=Input(Environment.MachineName);deviceName.Text=Environment.MachineName;workspace.Children.Add(Label("本机名称"));workspace.Children.Add(deviceName);remote=Check("允许远程操控 / 剪贴板",state.Remote);files=Check("允许文件传输",state.Files);terminal=Check("允许独立终端",state.Terminal);workspace.Children.Add(remote);workspace.Children.Add(files);workspace.Children.Add(terminal);workspace.Children.Add(Button("配置引擎并绑定本机",async()=>await ConfigureHost(),true));workspace.Children.Add(Button("配置虚拟显示驱动",async()=>await ConfigureDriver()));workspace.Children.Add(Button("刷新设备",async()=>await RefreshDevices()));workspace.Children.Add(Button("退出账号",async()=>await Logout()));workspace.Children.Add(Paragraph("首次配置需要管理员授权。关闭本窗口后设备会停止心跳；使用时请保持客户端运行。",0,16,0,0));side.Children.Add(workspace);body.Children.Add(side);
  var right=new Grid();right.RowDefinitions.Add(new RowDefinition(){Height=GridLength.Auto});right.RowDefinitions.Add(new RowDefinition());Grid.SetColumn(right,2);body.Children.Add(right);right.Children.Add(Text("我的设备",21,FontWeights.SemiBold));devices=new StackPanel(){Margin=new Thickness(0,16,0,0)};var scroll=new ScrollViewer(){Content=devices,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetRow(scroll,1);right.Children.Add(scroll);devices.Children.Add(Paragraph("登录后显示这个账号绑定的设备。",0,20,0,0));
  status=Paragraph("服务器只负责账号与配对，未部署画面中转。",0,18,0,0);Grid.SetRow(status,2);root.Children.Add(status);timer=new DispatcherTimer(){Interval=TimeSpan.FromSeconds(15)};timer.Tick+=async(s,e)=>{if(!busy&&state.Token!=""){try{await Heartbeat();await RefreshDevices();}catch(Exception ex){SetStatus(ex.Message);}}};timer.Start();Loaded+=async(s,e)=>{if(state.Token!=""){try{var result=await api.Call("/api/me",null,state.Token);ShowWorkspace();await Heartbeat();await RefreshDevices();}catch{state.Token="";Store.Save(state);SetStatus("登录已过期，请重新登录。");}}if(automaticUpdates)await CheckForUpdates(true);};Closing+=async(s,e)=>{timer.Stop();try{await Heartbeat(false);}catch{}};
 }
 static SolidColorBrush Brush(string value){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));}
 static TextBlock Text(string t,int size,FontWeight weight){return new TextBlock(){Text=t,FontSize=size,FontWeight=weight,TextWrapping=TextWrapping.Wrap};}
 static TextBlock Paragraph(string t,double l,double top,double r,double b){var p=Text(t,13,FontWeights.Normal);p.Foreground=Brush("#63736B");p.LineHeight=21;p.Margin=new Thickness(l,top,r,b);return p;}
 static TextBlock Label(string t){var p=Text(t,13,FontWeights.Medium);p.Margin=new Thickness(0,8,0,3);return p;}
 static TextBox Input(string placeholder){return new TextBox(){Padding=new Thickness(10),Margin=new Thickness(0,4,0,12),MaxLength=48,ToolTip=placeholder};}
 static CheckBox Check(string t,bool value){return new CheckBox(){Content=t,IsChecked=value,Margin=new Thickness(0,5,0,6)};}
 static Button Button(string label,Action action,bool primary=false){var b=new Button(){Content=label,Padding=new Thickness(14,9,14,9),Margin=new Thickness(0,6,8,0),Background=Brush(primary?"#285E4B":"#FFFFFF"),Foreground=primary?Brushes.White:Brush("#283B32"),BorderBrush=Brush("#D3DDD6"),HorizontalContentAlignment=HorizontalAlignment.Center};b.Click+= (s,e)=>action();return b;}
 void SetStatus(string value){status.Text=value;}
 async Task CheckForUpdates(bool silent){
  if(updateBusy||busy)return;updateBusy=true;updateButton.IsEnabled=false;
  try{
   var release=availableRelease??await Updater.Check(api.Origin);
   if(!Updater.Newer(release.version)){if(!silent)SetStatus("当前已是最新版本（"+Updater.CurrentVersion+"）。");return;}
   availableRelease=release;updateButton.Content="有新版本，点击更新";
   if(silent)return;
   if(MessageBox.Show("发现新版本 "+release.version+"。\n\n"+release.notes+"\n\n下载安装并保留账号与设备配置？安装时将关闭管理器。","澜翻远程更新",MessageBoxButton.YesNo,MessageBoxImage.Information)!=MessageBoxResult.Yes)return;
   string file=await Updater.Download(api.Origin,release,value=>SetStatus("正在下载更新："+value+"%"));
   SetStatus("校验通过，正在打开更新安装器。");Updater.Install(file);Application.Current.Shutdown();
  }catch{if(!silent)SetStatus("更新未完成，请检查网络后重试；校验失败的文件不会安装。");}
  finally{updateBusy=false;updateButton.IsEnabled=true;}
 }

 void ShowWorkspace(){loginPanel.Visibility=Visibility.Collapsed;workspace.Visibility=Visibility.Visible;accountLabel.Text=state.Username+" · 我的账号";}
 async Task Authenticate(){if(busy)return;busy=true;authButton.IsEnabled=false;try{var result=await api.Call(registering?"/api/register":"/api/login",new{username=username.Text.Trim(),password=password.Password});var user=(Dictionary<string,object>)result["user"];state.Token=(string)result["token"];state.UserId=(string)user["id"];state.Username=(string)user["username"];password.Clear();Store.Save(state);ShowWorkspace();await Heartbeat();await RefreshDevices();SetStatus("已登录。配置本机后，其他同账号设备即可看到它。");}catch(Exception ex){SetStatus(ex.Message);}finally{busy=false;authButton.IsEnabled=true;}}
 Dictionary<string,bool> Permissions(){return new Dictionary<string,bool>{{"remote",remote.IsChecked==true},{"files",files.IsChecked==true},{"terminal",terminal.IsChecked==true}};}
 async Task ConfigureHost(){if(busy)return;busy=true;try{
  if(state.OwnerId!=""&&state.OwnerId!=state.UserId)throw new Exception("本机已绑定另一个账号，请先在原账号解绑并清理本机配置。");
  var config=await api.Call("/api/config");state.Rendezvous=(string)config["rendezvous"];state.PublicKey=(string)config["publicKey"];if(state.PublicKey=="")throw new Exception("配对服务器公钥尚未准备好");state.Remote=remote.IsChecked==true;state.Files=files.IsChecked==true;state.Terminal=terminal.IsChecked==true;if(state.HostPassword=="")state.HostPassword=Store.Random(24);Store.Save(state);
  SetStatus("请在 Windows 管理员提示中确认配置。不会修改已有其他服务器的 RustDesk 安装。");await Elevated("--configure-host");state=Store.Load();if(!state.Configured)throw new Exception("引擎配置未完成");
  if(state.DeviceId==""){var bound=await api.Call("/api/devices/register",new{name=deviceName.Text.Trim(),peerId=state.PeerId,password=state.HostPassword,permissions=Permissions()},state.Token);state.DeviceId=(string)bound["id"];state.DeviceToken=(string)bound["deviceToken"];state.OwnerId=state.UserId;Store.Save(state);}
  else await api.Call("/api/devices/"+state.DeviceId+"/permissions",new{deviceToken=state.DeviceToken,permissions=Permissions()},state.Token);
  await Heartbeat();await RefreshDevices();SetStatus("本机已配置并绑定。安装虚拟显示驱动后，可在远控窗口的显示器菜单创建大屏。");
 }catch(Exception ex){SetStatus(ex.Message);}finally{busy=false;}}
 async Task ConfigureDriver(){if(busy)return;busy=true;try{await Elevated("--install-driver");state=Store.Load();state.DriverRequested=true;Store.Save(state);SetStatus("已执行驱动安装。请在远控会话的显示器菜单检查虚拟显示器；可能需要 Windows 再次确认或重启。");}catch(Exception ex){SetStatus(ex.Message);}finally{busy=false;}}
 static async Task Elevated(string mode){var p=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,mode){UseShellExecute=true,Verb="runas"});await Task.Run(()=>p.WaitForExit());if(p.ExitCode!=0)throw new Exception("配置没有完成，请查看弹出的具体提示。");p.Dispose();}
 async Task Heartbeat(bool enabled=true){if(state.Token==""||state.DeviceId==""||state.OwnerId!=state.UserId)return;await api.Call("/api/devices/"+state.DeviceId+"/heartbeat",new{deviceToken=state.DeviceToken,available=enabled&&Engine.Available()},state.Token);}
 async Task RefreshDevices(){if(state.Token=="")return;var result=await api.Call("/api/devices",null,state.Token);devices.Children.Clear();var values=((System.Collections.IEnumerable)result["devices"]).Cast<object>().ToArray();if(values.Length==0)devices.Children.Add(Paragraph("还没有设备。在本机或另一台 Windows 上登录后，点击“配置引擎并绑定本机”。",0,20,0,0));foreach(var value in values){var d=(Dictionary<string,object>)value;bool online=Convert.ToBoolean(d["online"]);string id=(string)d["id"];var card=new StackPanel(){Margin=new Thickness(18)};var border=new Border(){Background=Brushes.White,BorderBrush=Brush("#DAE2DC"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,0,12),Child=card};card.Children.Add(Text((string)d["name"]+(id==state.DeviceId?" · 本机":""),18,FontWeights.SemiBold));card.Children.Add(Paragraph(online?"在线 · 等待直连":"离线 · 请保持被控端客户端运行",0,5,0,8));var actions=new WrapPanel();var permission=(Dictionary<string,object>)d["permissions"];foreach(var item in new[]{new[]{"远控","remote"},new[]{"文件","files"},new[]{"终端","terminal"},new[]{"虚拟大屏","virtual"}}){string mode=item[1];var b=Button(item[0],async()=>await Connect(id,mode));b.IsEnabled=online&&Convert.ToBoolean(permission[mode=="virtual"?"remote":mode]);actions.Children.Add(b);}actions.Children.Add(Button("解绑",async()=>await Remove(id)));card.Children.Add(actions);devices.Children.Add(border);}}
 async Task Connect(string id,string mode){try{var result=await api.Call("/api/devices/"+id+"/connect",new{mode=mode},state.Token);Engine.Connect(mode,(string)result["peerId"],(string)result["password"]);SetStatus(mode=="virtual"?"已打开远控窗口：顶部显示器菜单 → 虚拟显示器 → 添加并选择分辨率。":"已发起直连。请以远控窗口的连接状态为准；直连失败时不会经服务器转发。");}catch(Exception ex){SetStatus(ex.Message);}}
 async Task Remove(string id){if(MessageBox.Show("解绑会移除账号中的设备记录与后续授权。已开启的远控需在被控端断开；已获知口令的设备需通过被控端更换口令撤销。继续？","解绑设备",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;try{await api.Call("/api/devices/"+id+"/remove",new{},state.Token);if(id==state.DeviceId){state.DeviceId="";state.DeviceToken="";state.OwnerId="";Store.Save(state);}await RefreshDevices();}catch(Exception ex){SetStatus(ex.Message);}}
 async Task Logout(){try{await Heartbeat(false);await api.Call("/api/logout",new{},state.Token);}catch{}state.Token="";Store.Save(state);workspace.Visibility=Visibility.Collapsed;loginPanel.Visibility=Visibility.Visible;devices.Children.Clear();accountLabel.Text="Windows · 直连优先";SetStatus("已退出账号。RustDesk 服务仍在本机，如需撤销既有口令，请在引擎中停用访问或更换口令。");}
 public void Screenshot(string file){UpdateLayout();var bitmap=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(this);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var s=File.Create(file))png.Save(s);}
}
public static class Program {
 [STAThread]public static int Main(string[] args){ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;try{
  if(args.Length>0&&(args[0]=="--configure-host"||args[0]=="--install-driver")){if(args[0]=="--configure-host")Engine.Configure();else Engine.InstallDriver();return 0;}
  if(args.Length>0&&args[0]=="--update-self-test"){Updater.SelfTest();return 0;}
  if(args.Length>2&&args[0]=="--verify-update"){var release=Updater.Check(args[1]).GetAwaiter().GetResult();string file=Updater.Download(args[1],release,null).GetAwaiter().GetResult();File.WriteAllText(args[2],Store.Json.Serialize(new{ok=true,version=release.version,signatureVerified=true,downloadHashVerified=true,installerExecuted=false}));File.Delete(file);return 0;}
  if(args.Length>0&&args[0]=="--self-test"){var test="test-"+Store.Random(4);var encrypted=ProtectedData.Protect(Encoding.UTF8.GetBytes(test),null,DataProtectionScope.CurrentUser);if(Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser))!=test)throw new Exception("DPAPI failure");if(Engine.Quote("hello world")!="\"hello world\"")throw new Exception("Quoting failure");return 0;}
  if(args.Length>1&&args[0]=="--integration-test"){Integration.Run(args[1]).GetAwaiter().GetResult();return 0;}
  string origin=Environment.GetEnvironmentVariable("REMOTE_LINK_SERVER")??File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"service.config")).Trim();var app=new Application();var window=new MainWindow(origin,!(args.Length>1&&args[0]=="--screenshot"));if(args.Length>1&&args[0]=="--screenshot"){window.Loaded+=(s,e)=>{window.Screenshot(args[1]);app.Shutdown();};}app.Run(window);return 0;
 }catch(Exception ex){if(args.Length>2&&args[0]=="--verify-update"){File.WriteAllText(args[2],Store.Json.Serialize(new{ok=false,error=ex.Message}));return 1;}if(args.Length>1&&args[0]=="--integration-test"){File.WriteAllText(args[1],Store.Json.Serialize(new{ok=false,error=ex.Message}));return 1;}MessageBox.Show(ex.Message,"澜翻远程",MessageBoxButton.OK,MessageBoxImage.Warning);return 1;}}
}
}
