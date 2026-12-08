using System;
using System.IO;
using System.Text;
using System.Net.Http;
using System.Reflection;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading.Tasks;

[assembly: AssemblyVersion("0.1.5.0")]
[assembly: AssemblyFileVersion("0.1.5.0")]
namespace RemoteLink {
public class Release {
 public string version,path,sha256,notes;
 public long size;
}
public static class Updater {
 public const string CurrentVersion="0.1.5";
 const long MaximumSize=300L*1024*1024;
 public static string TrustedKey(){using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("RemoteLink.UpdatePublicKey"))using(var reader=new StreamReader(stream))return reader.ReadToEnd();}
 static HttpClient Client(){return new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromMinutes(10)};}
 public static Release VerifyEnvelope(string json,string publicKey){
  if(json==null||json.Length>16384)throw new Exception("更新信息格式错误");
  var envelope=Store.Json.Deserialize<System.Collections.Generic.Dictionary<string,string>>(json);
  byte[] payload=Convert.FromBase64String(envelope["payload"]),signature=Convert.FromBase64String(envelope["signature"]);
  using(var rsa=new RSACryptoServiceProvider()){rsa.PersistKeyInCsp=false;rsa.FromXmlString(publicKey);if(!rsa.VerifyData(payload,CryptoConfig.MapNameToOID("SHA256"),signature))throw new Exception("更新签名校验失败，请稍后重试");}
  var release=Store.Json.Deserialize<Release>(Encoding.UTF8.GetString(payload));
  if(release==null||!System.Text.RegularExpressions.Regex.IsMatch(release.version??"",@"^\d{1,4}\.\d{1,4}\.\d{1,4}$")||release.path!="/downloads/RemoteLink-"+release.version+"-setup.exe"||!System.Text.RegularExpressions.Regex.IsMatch(release.sha256??"",@"^[a-f0-9]{64}$")||release.size<1||release.size>MaximumSize||(release.notes??"").Length>2000)throw new Exception("更新信息不完整");
  Version.Parse(release.version);return release;
 }
 public static bool Newer(string candidate){return Version.Parse(candidate)>Version.Parse(CurrentVersion);}
 static Uri Address(string origin,string path){var uri=new Uri(origin.TrimEnd('/')+path);if(uri.Scheme!="https"&&!uri.IsLoopback)throw new Exception("更新服务必须使用 HTTPS");return uri;}
 public static async Task<Release> Check(string origin){
  using(var client=Client()){client.Timeout=TimeSpan.FromSeconds(15);using(var response=await client.GetAsync(Address(origin,"/api/update"),HttpCompletionOption.ResponseHeadersRead)){
   response.EnsureSuccessStatusCode();using(var stream=await response.Content.ReadAsStreamAsync())using(var output=new MemoryStream()){byte[] buffer=new byte[2048];int count;while((count=await stream.ReadAsync(buffer,0,buffer.Length))>0){if(output.Length+count>16384)throw new Exception("更新信息过大");output.Write(buffer,0,count);}return VerifyEnvelope(Encoding.UTF8.GetString(output.ToArray()),TrustedKey());}
  }}
 }
 public static async Task VerifyCopy(Stream input,Stream output,Release release,Action<int> progress){
  long total=0;byte[] buffer=new byte[65536];int count;
  using(var hash=SHA256.Create()){
   while((count=await input.ReadAsync(buffer,0,buffer.Length))>0){total+=count;if(total>release.size||total>MaximumSize)throw new Exception("更新文件大小不符");hash.TransformBlock(buffer,0,count,buffer,0);await output.WriteAsync(buffer,0,count);if(progress!=null)progress((int)(total*100/release.size));}
   hash.TransformFinalBlock(new byte[0],0,0);string actual=BitConverter.ToString(hash.Hash).Replace("-","").ToLowerInvariant();
   if(total!=release.size||actual!=release.sha256)throw new Exception("更新文件校验失败，请重新下载");
  }
 }
 public static async Task<string> Download(string origin,Release release,Action<int> progress){
  string dir=Path.Combine(Store.DirectoryPath,"Updates",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);string file=Path.Combine(dir,"setup.exe"),partial=file+".part";
  try{using(var client=Client())using(var response=await client.GetAsync(Address(origin,release.path),HttpCompletionOption.ResponseHeadersRead)){
   response.EnsureSuccessStatusCode();if(response.Content.Headers.ContentLength.HasValue&&response.Content.Headers.ContentLength.Value!=release.size)throw new Exception("更新文件大小不符");
   using(var input=await response.Content.ReadAsStreamAsync())using(var output=new FileStream(partial,FileMode.CreateNew,FileAccess.Write,FileShare.None)){await VerifyCopy(input,output,release,progress);}
  }File.Move(partial,file);return file;}catch{if(File.Exists(partial))File.Delete(partial);throw;}
 }
 public static void Install(string file,Release release){
  if(!File.Exists(file))throw new Exception("更新文件不存在");
  string helper=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"UpdateLauncher.exe");
  if(!File.Exists(helper))throw new Exception("缺少更新启动器，请手动下载安装新版。");
  string cachedHelper=Path.Combine(Path.GetDirectoryName(file),"UpdateLauncher.exe");File.Copy(helper,cachedHelper,true);
  using(var parent=Process.GetCurrentProcess()){
   string[] args={parent.Id.ToString(),parent.StartTime.ToUniversalTime().Ticks.ToString(),file,AppDomain.CurrentDomain.BaseDirectory,release.sha256};
   var process=Process.Start(new ProcessStartInfo(cachedHelper,String.Join(" ",Array.ConvertAll(args,Engine.Quote))){UseShellExecute=false,CreateNoWindow=true});
   if(process==null)throw new Exception("无法启动更新交接程序");process.Dispose();
  }
 }
 public static void SelfTest(){
  using(var trusted=new RSACryptoServiceProvider()){trusted.PersistKeyInCsp=false;trusted.FromXmlString(TrustedKey());}
  using(var rsa=new RSACryptoServiceProvider(2048)){rsa.PersistKeyInCsp=false;byte[] bytes=Encoding.UTF8.GetBytes("update fixture");string hash;using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
   var release=new Release{version="0.2.0",path="/downloads/RemoteLink-0.2.0-setup.exe",size=bytes.Length,sha256=hash,notes="fixture"};
   Func<Release,string> signed=r=>{byte[] payload=Encoding.UTF8.GetBytes(Store.Json.Serialize(r));return Store.Json.Serialize(new{payload=Convert.ToBase64String(payload),signature=Convert.ToBase64String(rsa.SignData(payload,CryptoConfig.MapNameToOID("SHA256")))});};
   string envelope=signed(release);if(VerifyEnvelope(envelope,rsa.ToXmlString(false)).version!="0.2.0"||!Newer("0.2.0")||Newer(CurrentVersion)||Newer("0.1.0"))throw new Exception("Version test failed");
   Action<Action> rejects=action=>{bool rejected=false;try{action();}catch{rejected=true;}if(!rejected)throw new Exception("Invalid update accepted");};
   using(var wrong=new RSACryptoServiceProvider(2048)){wrong.PersistKeyInCsp=false;rejects(()=>VerifyEnvelope(envelope,wrong.ToXmlString(false)));}
   rejects(()=>VerifyEnvelope("{}",rsa.ToXmlString(false)));
   var tampered=Store.Json.Deserialize<System.Collections.Generic.Dictionary<string,string>>(envelope);tampered["payload"]=Convert.ToBase64String(Encoding.UTF8.GetBytes("tampered"));rejects(()=>VerifyEnvelope(Store.Json.Serialize(tampered),rsa.ToXmlString(false)));
   release.path="https://invalid.example/setup.exe";rejects(()=>VerifyEnvelope(signed(release),rsa.ToXmlString(false)));release.path="/downloads/RemoteLink-0.2.0-setup.exe";
   release.size=MaximumSize+1;rejects(()=>VerifyEnvelope(signed(release),rsa.ToXmlString(false)));release.size=bytes.Length;
   using(var input=new MemoryStream(bytes))using(var output=new MemoryStream())VerifyCopy(input,output,release,null).GetAwaiter().GetResult();
   release.sha256=new string('0',64);rejects(()=>{using(var input=new MemoryStream(bytes))using(var output=new MemoryStream())VerifyCopy(input,output,release,null).GetAwaiter().GetResult();});release.sha256=hash;
   rejects(()=>{using(var input=new MemoryStream(new byte[1]))using(var output=new MemoryStream())VerifyCopy(input,output,release,null).GetAwaiter().GetResult();});
   release.size=1;rejects(()=>{using(var input=new MemoryStream(bytes))using(var output=new MemoryStream())VerifyCopy(input,output,release,null).GetAwaiter().GetResult();});
  }
 }
}
}
