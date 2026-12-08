using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
namespace RemoteLink {
public static class Integration {
 public static async Task Run(string output){
  string origin=Environment.GetEnvironmentVariable("REMOTE_LINK_SERVER")??"http://127.0.0.1:4339";var api=new Api(origin);string suffix=Store.Random(5),secret=Store.Random(24);
  var a=await api.Call("/api/register",new{username="native-a-"+suffix,password="native-test-password-123"});
  var b=await api.Call("/api/register",new{username="native-b-"+suffix,password="native-test-password-123"});
  File.WriteAllText(output+".cleanup.json",Store.Json.Serialize(new{users=new[]{a["user"],b["user"]}}));
  string token=(string)a["token"],other=(string)b["token"];
  var device=await api.Call("/api/devices/register",new{name="Windows API fixture",peerId="987"+DateTime.UtcNow.Ticks.ToString().Substring(8),password=secret,permissions=new{remote=true,files=true,terminal=true}},token);
  string id=(string)device["id"],dt=(string)device["deviceToken"];
  await api.Call("/api/devices/"+id+"/heartbeat",new{deviceToken=dt,available=true},token);
  var list=await api.Call("/api/devices",null,token);var values=((System.Collections.IEnumerable)list["devices"]).Cast<object>().ToArray();if(values.Length!=1)throw new Exception("Native list deserialization failed");
  var connected=await api.Call("/api/devices/"+id+"/connect",new{mode="terminal"},token);if((string)connected["password"]!=secret)throw new Exception("Credential roundtrip failed");
  bool denied=false;try{await api.Call("/api/devices/"+id+"/connect",new{mode="remote"},other);}catch(ApiError e){denied=e.Status==404;}if(!denied)throw new Exception("Account isolation failed");
  await api.Call("/api/devices/"+id+"/remove",new{},token);await api.Call("/api/logout",new{},token);await api.Call("/api/logout",new{},other);
  File.WriteAllText(output,Store.Json.Serialize(new{ok=true,kind="NATIVE_API_FIXTURE",accounts=2,deviceRegistration=true,onlineState=true,independentTerminalAuthorization=true,accountIsolation=true,cleanupDevice=true,physicalRemoteControlTested=false}));
 }
}
}
