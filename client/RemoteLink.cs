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
public static class Program {
 static Mutex lifetimeMutex;
 static void HoldLifetimeMutex(){bool created;lifetimeMutex=new Mutex(false,"Local\\WaveWaveStudio.LanfanRemote",out created);if(!created)throw new Exception("澜翻远程已在运行，请回到原窗口，或先正常退出再重新打开。");}

 [STAThread]public static int Main(string[] args){ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;try{
  if(args.Length>0&&(args[0]=="--configure-host"||args[0]=="--install-driver")){if(args[0]=="--configure-host")Engine.Configure();else Engine.InstallDriver();return 0;}
  if(args.Length>1&&args[0]=="--ui-self-test"){MainWindow.SelfTest(args[1]);return 0;}
  if(args.Length>0&&args[0]=="--update-self-test"){Updater.SelfTest();return 0;}
  if(args.Length>2&&args[0]=="--verify-update"){var release=Updater.Check(args[1]).GetAwaiter().GetResult();string file=Updater.Download(args[1],release,null).GetAwaiter().GetResult();File.WriteAllText(args[2],Store.Json.Serialize(new{ok=true,version=release.version,signatureVerified=true,downloadHashVerified=true,installerExecuted=false}));File.Delete(file);return 0;}
  if(args.Length>0&&args[0]=="--self-test"){var test="test-"+Store.Random(4);var encrypted=ProtectedData.Protect(Encoding.UTF8.GetBytes(test),null,DataProtectionScope.CurrentUser);if(Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser))!=test)throw new Exception("DPAPI failure");if(Engine.Quote("hello world")!="\"hello world\"")throw new Exception("Quoting failure");return 0;}
  if(args.Length>1&&args[0]=="--integration-test"){Integration.Run(args[1]).GetAwaiter().GetResult();return 0;}
  string origin=Environment.GetEnvironmentVariable("REMOTE_LINK_SERVER")??File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"service.config")).Trim();bool screenshot=args.Length>1&&args[0]=="--screenshot";if(!screenshot)HoldLifetimeMutex();var app=new Application();var window=new MainWindow(origin,!screenshot,screenshot);if(screenshot){window.Loaded+=(s,e)=>{window.PreparePreview(args.Length>2?args[2]:"guest");if(args.Length>4){window.Width=Double.Parse(args[3]);window.Height=Double.Parse(args[4]);}window.Screenshot(args[1]);app.Shutdown();};}app.Run(window);return 0;
 }catch(Exception ex){if(args.Length>1&&args[0]=="--ui-self-test"){File.WriteAllText(args[1],Store.Json.Serialize(new{ok=false,error=ex.Message}));return 1;}if(args.Length>2&&args[0]=="--verify-update"){File.WriteAllText(args[2],Store.Json.Serialize(new{ok=false,error=ex.Message}));return 1;}if(args.Length>1&&args[0]=="--integration-test"){File.WriteAllText(args[1],Store.Json.Serialize(new{ok=false,error=ex.Message}));return 1;}MessageBox.Show(ex.Message,"澜翻远程",MessageBoxButton.OK,MessageBoxImage.Warning);return 1;}}
}
}
