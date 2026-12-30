using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

static class Events {
    internal static void Write(string name,Exception error=null){
        try{
            Directory.CreateDirectory(Vault.Root);
            if((File.GetAttributes(Vault.Root)&FileAttributes.ReparsePoint)!=0)return;
            var file=Path.Combine(Vault.Root,"events.log");
            if(File.Exists(file)&&(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return;
            string line=DateTimeOffset.Now.ToString("o")+" v0.11.1 "+name+(error==null?"":" "+error.GetType().Name+" "+error.HResult.ToString("X8"))+Environment.NewLine;
            if(File.Exists(file)&&new FileInfo(file).Length>262144)File.WriteAllText(file,line);else File.AppendAllText(file,line);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}

partial class Official {
    internal static bool Trusted(string link){
        Uri u;
        return Uri.TryCreate(link,UriKind.Absolute,out u)&&u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo==""&&u.IdnHost=="auth.openai.com"&&link.IndexOfAny(new[]{'\r','\n','"','\\'})<0;
    }
    public Account WebLogin(Action<string> open,Action<string> status,CancellationToken stop,string profile){
        if(!File.Exists(Exe))throw new FileNotFoundException();
        var si=ProfileInfo(profile);
            using(var p=Process.Start(si)){
                p.BeginErrorReadLine();
                var json=new JavaScriptSerializer();
                Action<object> send=o=>{var buf=Encoding.UTF8.GetBytes(json.Serialize(o)+"\n");var w=p.StandardInput.BaseStream;w.Write(buf,0,buf.Length);w.Flush();};
                string login=null;
                bool finished=false;
                Func<int,int,Map> wait=(id,seconds)=>{
                    var sw=Stopwatch.StartNew();
                    while(true){
                        var read=p.StandardOutput.ReadLineAsync();
                        while(!read.Wait(150)){
                            stop.ThrowIfCancellationRequested();
                            if(sw.Elapsed.TotalSeconds>=seconds)throw new TimeoutException();
                        }
                        stop.ThrowIfCancellationRequested();
                        if(sw.Elapsed.TotalSeconds>=seconds)throw new TimeoutException();
                        if(read.Result==null)throw new EndOfStreamException();
                        var obj=json.Deserialize<Map>(read.Result);
                        if(id==0){
                            var detail=Get(obj,"params") as Map;
                            if((string)Get(obj,"method")!="account/login/completed"||!Object.Equals(Get(detail,"loginId"),login))continue;
                            finished=true;
                            if(!Object.Equals(Get(detail,"success"),true))throw new UnauthorizedAccessException();
                            return detail;
                        }
                        if(obj.ContainsKey("method")||!Object.Equals(Get(obj,"id"),id))continue;
                        var result=Get(obj,"result") as Map;
                        if(result==null)throw new InvalidDataException();
                        return result;
                    }
                };
                Func<int,string,object,Map> call=(id,method,args)=>{send(new{id=id,method=method,@params=args});return wait(id,25);};
                try{
                    stop.ThrowIfCancellationRequested();
                    call(1,"initialize",new{clientInfo=new{name="codex_switcher_local",version="0.11.1"}});
                    send(new{method="initialized"});
                    if(Get(call(2,"account/read",new{refreshToken=false}),"account")!=null)throw new InvalidOperationException();
                    Events.Write("login.start");
                    var flow=call(3,"account/login/start",new{type="chatgpt"});
                    login=Get(flow,"loginId") as string;
                    string url=Get(flow,"authUrl") as string;
                    if(String.IsNullOrEmpty(login)||!Trusted(url)||(string)Get(flow,"type")!="chatgpt")throw new InvalidDataException();
                    stop.ThrowIfCancellationRequested();
                    open(url);
                    Events.Write("login.browser_requested");
                    status("请在浏览器完成 ChatGPT 登录。等待官方回调，最多 5 分钟。");
                    wait(0,300);
                    Events.Write("login.completed");
                    status("正在核对官方返回的账号信息…");
                    for(int i=0;i<4;i++){
                        var a=ParseAccount(call(4+i,"account/read",new{refreshToken=false}));
                        if(a!=null){Events.Write("login.identity_verified");return a;}
                        Thread.Sleep(400);
                    }
                    throw new InvalidDataException();
                }finally{
                    if(login!=null&&!finished){
                        try{send(new{id=20,method="account/login/cancel",@params=new{loginId=login}});}
                        catch(IOException){}
                    }
                    p.StandardInput.Close();
                    p.WaitForExit(3000);
                }
            }
    }
}