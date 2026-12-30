using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Runtime.InteropServices;
using Map=System.Collections.Generic.Dictionary<string,object>;

public class Account {
    public string Email, Workspace, Plan, Profile;
    public bool Matches(Account other) {
        return other!=null && !String.IsNullOrEmpty(Email) && String.Equals(Email,other.Email,StringComparison.OrdinalIgnoreCase) && Workspace==other.Workspace;
    }
}
public class Reference {
    public string Directory, Id;
    public List<string> Pins=new List<string>();
    public Dictionary<string,string> Origins=new Dictionary<string,string>();
}
public class Vault {
    public string Previous,Destination,Phase,ManualProfile;
    public List<string> Joined=new List<string>();
    public string Effort;
    public List<string> Pending=new List<string>();
    public List<Account> Accounts=new List<Account>();
    public List<Reference> Projects=new List<Reference>();
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexSwitcher");
    public static readonly string FileName=Path.Combine(Root,"local.dat");
    public byte[] Seal(){
        byte[] bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this));
        try{return ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);}
        finally{Array.Clear(bytes,0,bytes.Length);}
    }
    public static Vault Open(byte[] data){
        var bytes=ProtectedData.Unprotect(data,null,DataProtectionScope.CurrentUser);
        try{
            var v=new JavaScriptSerializer().Deserialize<Vault>(Encoding.UTF8.GetString(bytes));
            if(v==null||v.Accounts==null||v.Projects==null)throw new InvalidDataException();
            return v;
        } finally{Array.Clear(bytes,0,bytes.Length);}
    }
    public void Save(){
        string backup=Path.Combine(Root,"before-080.dat");
        if(File.Exists(FileName)&&!File.Exists(backup)){
            if((File.GetAttributes(Root)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            var bytes=File.ReadAllBytes(FileName);
            Open(bytes);
            using(var output=new FileStream(backup,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                output.Write(bytes,0,bytes.Length);output.Flush(true);
            }
        }
        SaveTo(FileName);
    } internal void SaveTo(string path){
        string Root=Path.GetDirectoryName(path); string FileName=path; Directory.CreateDirectory(Root);
        if((File.GetAttributes(Root)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        string tmp=FileName+"."+Guid.NewGuid().ToString("N");
        var encoded=Seal();File.WriteAllBytes(tmp,encoded);Open(File.ReadAllBytes(tmp));
        if(File.Exists(FileName))File.Replace(tmp,FileName,null);else File.Move(tmp,FileName); var stored=File.ReadAllBytes(FileName);if(!encoded.SequenceEqual(stored))throw new IOException();Open(stored);
    }
    public static Vault Load(){return File.Exists(FileName)?Open(File.ReadAllBytes(FileName)):new Vault();}
}
partial class Official {
    public string Version="",Exe="";
    public const string Target="26.1218.14179.0";
    public const string Family="OpenAI.Codex_2p2nqsd0c76g0";
    static readonly string Sys=Environment.SystemDirectory;
    DateTime verifiedUntil;
    long exeSize,exeStamp;
    public void Detect(bool needCli=true){
        if(needCli&&DateTime.UtcNow<verifiedUntil&&Version==Target&&File.Exists(DesktopPath)&&File.Exists(Exe)){
            var binary=new FileInfo(Exe);
            if(binary.Length==exeSize&&binary.LastWriteTimeUtc.Ticks==exeStamp)return;
        }
        verifiedUntil=DateTime.MinValue;
        string script=@"$ErrorActionPreference='Stop'
try {
$p=Get-AppxPackage -Name OpenAI.Codex
if($p.PackageFamilyName -eq 'OpenAI.Codex_2p2nqsd0c76g0'){ 'VER='+[string]$p.Version }
} catch { 'PACKAGE_UNKNOWN' }
if ($env:SWITCHER_MENU_ONLY -eq '1') { exit 0 }
$bin=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'OpenAI\Codex\bin'
$paths=@(Get-ChildItem -LiteralPath $bin -Directory -ErrorAction SilentlyContinue |
 Where-Object { !($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } |
 ForEach-Object { Get-Item -LiteralPath (Join-Path $_.FullName 'codex.exe') -ErrorAction SilentlyContinue } |
 Sort-Object LastWriteTimeUtc -Descending | ForEach-Object {$_.FullName})
$paths+=@(Get-Command codex.exe -CommandType Application -All -ErrorAction SilentlyContinue | ForEach-Object {$_.Source})
foreach($c in ($paths | Select-Object -Unique)){
try {
$s=Get-AuthenticodeSignature -LiteralPath $c
if($s.Status -eq 'Valid' -and $s.SignerCertificate.GetNameInfo([System.Security.Cryptography.X509Certificates.X509NameType]::SimpleName,$false) -eq 'OpenAI OpCo, LLC'){
'EXE='+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($c))
exit 0 }
} catch { continue }
}
if($paths.Count -gt 0){exit 12}
exit 11";
        var si=Info(Path.Combine(Sys,@"WindowsPowerShell\v1.0\powershell.exe"),"-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
        si.EnvironmentVariables["SWITCHER_MENU_ONLY"]=needCli?"0":"1";
        si.EnvironmentVariables["PSModulePath"]=Path.Combine(Sys,@"WindowsPowerShell\v1.0\Modules");
        Version="";Exe="";
        using(var p=Process.Start(si)){
            p.BeginErrorReadLine();p.StandardInput.Close();
            if(!p.WaitForExit(45000)){Events.Write("detect.timeout");throw new TimeoutException();}
            foreach(string s in p.StandardOutput.ReadToEnd().Split('\n')){
                if(s.StartsWith("VER="))Version=s.Substring(4).Trim();
                if(s.StartsWith("EXE="))Exe=Encoding.UTF8.GetString(Convert.FromBase64String(s.Substring(4).Trim()));
            }
            if(!needCli)return;
            if(p.ExitCode==12){Events.Write("detect.signature_rejected");throw new System.Security.SecurityException();}
            if(p.ExitCode==11){Events.Write("detect.no_cli");throw new FileNotFoundException();}
            if(p.ExitCode!=0||!File.Exists(Exe)){Events.Write("detect.failed");throw new InvalidOperationException();}
            var checkedFile=new FileInfo(Exe);exeSize=checkedFile.Length;exeStamp=checkedFile.LastWriteTimeUtc.Ticks;verifiedUntil=DateTime.UtcNow.AddMinutes(2);Events.Write("detect.signed_cli");
        }
    }
    static ProcessStartInfo Info(string exe,string args){
        var s=new ProcessStartInfo(exe,args){WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
        foreach(string key in new[]{"OPENAI_API_KEY","CODEX_API_KEY","CODEX_ACCESS_TOKEN","CODEX_THREAD_ID","OPENAI_BASE_URL","CODEX_APP_SERVER_URL"})s.EnvironmentVariables.Remove(key);
        return s;
    }
    static object Get(Map m,string k){object v;return m!=null&&m.TryGetValue(k,out v)?v:null;}
    public Account Read(){
        return ParseAccount(Query("account/read",new {refreshToken=false}));} internal static Account ParseAccount(Map result){var a=Get(result,"account") as Map;
        if((string)Get(a,"type")!="chatgpt"||String.IsNullOrEmpty((string)Get(a,"email")))return null;
        return new Account{Email=(string)Get(a,"email"),Workspace=(string)Get(a,"workspaceName")??"",Plan=(string)Get(a,"planType")??"unknown"};
    }
    public List<string> Threads(string cwd,string profile=null){
        return LocalIndex.Chats(profile).Where(x=>!x.Archived&&LocalIndex.Same(x.Folder,cwd)&&x.FilePath!=null).Select(x=>x.Id).ToList();
    }
    Map Query(string method,object args,string profile=null,string indexHome=null){
        if(!File.Exists(Exe))throw new FileNotFoundException();
        var si=profile==null?Info(Exe,"app-server --listen stdio://"):ProfileInfo(profile);
        if(indexHome!=null)si.EnvironmentVariables["CODEX_SQLITE_HOME"]=indexHome;
        using(var p=Process.Start(si)){
            p.BeginErrorReadLine();
            try{
                var serializer=new JavaScriptSerializer(){MaxJsonLength=16777216};
                var w=p.StandardInput.BaseStream;
                Action<object> send=o=>{var bytes=Encoding.UTF8.GetBytes(serializer.Serialize(o)+"\n");w.Write(bytes,0,bytes.Length);w.Flush();};
                Func<int,Map> receive=id=>{
                    var sw=Stopwatch.StartNew();
                    while(sw.ElapsedMilliseconds<15000){
                        var read=p.StandardOutput.ReadLineAsync();
                        if(!read.Wait(Math.Max(1,15000-(int)sw.ElapsedMilliseconds)))throw new TimeoutException();
                        if(read.Result==null)throw new EndOfStreamException();
                        var obj=serializer.Deserialize<Map>(read.Result);
                        if(!Object.Equals(Get(obj,"id"),id)||obj.ContainsKey("method"))continue;
                        var result=Get(obj,"result") as Map;
                        if(result==null)throw new InvalidDataException();
                        return result;
                    }
                    throw new TimeoutException();
                };
                send(new{method="initialize",id=1,@params=new{clientInfo=new{name="codex_switcher_local",title="Codex Switcher",version="0.11.1"},capabilities=new{experimentalApi=method=="project/import"||method=="thread/metadata/update"||method=="project/list"}}});
                var hello=receive(1);
                if(profile!=null&&!LocalIndex.Same(Get(hello,"codexHome") as string,Home(profile)))throw new InvalidDataException();
                send(new{method="initialized"});
                send(new{method=method,id=2,@params=args});return receive(2);
            }finally{p.StandardInput.Close();if(!p.WaitForExit(indexHome==null?1500:12000)&&indexHome!=null)throw new ContinuityError("官方核对进程未退出。");}
        }
    }
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr h,int cmd);
    static bool Running(AutomationElement root){

        var labels=new OrCondition(new[]{"停止","停止生成","处理中","Stop","Stop generating","Working","In progress"}.Select(n=>(Condition)new PropertyCondition(AutomationElement.NameProperty,n)).ToArray());
        return root.FindFirst(TreeScope.Descendants,labels)!=null;
    }
    internal static int Match(string menu,string[] items,string email){
        if(!new[]{"切换账号","切换账户","切换帐户","Switch accounts","Switch account"}.Contains(menu)||String.IsNullOrWhiteSpace(email)||!email.Contains("@"))return -1;
        var hits=Enumerable.Range(0,items.Length).Where(i=>String.Equals(items[i].Trim(),email,StringComparison.OrdinalIgnoreCase)).ToArray();
        return hits.Length==1?hits[0]:-1;
    }
    static AutomationElement Menu(AutomationElement root,string name){
        var found=root.FindAll(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Menu),new PropertyCondition(AutomationElement.NameProperty,name)));
        return found.Count==1?found[0]:null;
    }
    static AutomationElement[] Items(AutomationElement menu){
        return menu.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.MenuItem)).Cast<AutomationElement>().Where(x=>!x.Current.IsOffscreen).ToArray();
    }
    static AutomationElement WaitMenu(AutomationElement root,string name){
        for(int i=0;i<12;i++){System.Threading.Thread.Sleep(100);var m=Menu(root,name);if(m!=null)return m;}
        return null;
    }
    public void StartTerminal(Account a,string cwd,string thread=null,string origin=null){
        if(!Directory.Exists(cwd))throw new DirectoryNotFoundException();
        Verify(a);
        var si=ProfileInfo(a.Profile);
        si.WorkingDirectory=cwd;
        si.Arguments="-c cli_auth_credentials_store=keyring";
        if(thread!=null){
            Guid id;
            if(!Guid.TryParseExact(thread,"D",out id)||String.IsNullOrEmpty(origin))throw new InvalidDataException();
            var dst=LocalIndex.Chats(a.Profile).SingleOrDefault(x=>x.Id==thread&&!x.Archived&&LocalIndex.Same(x.Folder,cwd));
            var src=LocalIndex.Chats(origin=="default"?null:origin).SingleOrDefault(x=>x.Id==thread);
            string result=LocalIndex.Compare(src,dst);
            if(result!="记录一致"&&result!="目标含后续内容")throw new HistoryConflict(result);
            if(origin!="default"&&File.Exists(Path.Combine(LocalIndex.Root(null),LocalIndex.State))){
                var original=LocalIndex.Chats(null).SingleOrDefault(x=>x.Id==thread);
                if(original!=null){
                    var check=LocalIndex.Compare(original,dst);
                    if(check!="记录一致"&&check!="目标含后续内容")throw new HistoryConflict("默认配置对比 · "+check);
                }
            }
            var response=Query("thread/list",new{includedThreadIds=new[]{thread},useStateDbOnly=true,archived=false},a.Profile);
            if(!((System.Collections.IEnumerable)response["data"]).Cast<Map>().Any(x=>Object.Equals(Get(x,"id"),thread)&&
                Object.Equals(Get(x,"ephemeral"),false)&&LocalIndex.Same(Get(x,"path") as string,dst.FilePath)&&LocalIndex.Same(Get(x,"cwd") as string,cwd)))
                throw new HistoryConflict("官方索引未确认相同记录");
            si.Arguments+=" resume "+id.ToString("D");
        }
        si.RedirectStandardInput=false;si.RedirectStandardError=false;si.RedirectStandardOutput=false;
        si.StandardOutputEncoding=null;si.CreateNoWindow=false;
        using(var p=Process.Start(si)){if(p==null||p.WaitForExit(600))throw new IOException();}
    }
    public string CheckDesktop(Account a){
        return Native(true,a);
    }
    static string CheckProfile(AutomationElement root,AutomationElement profile,Account expected){
        var menu=WaitMenu(root,profile.Current.Name);
        if(menu==null)return "无法读取桌面身份。";
        var first=Items(menu).FirstOrDefault();
        if(first==null)return "没有可核对的工作区菜单。";
        object pattern;
        var name=first.Current.Name;
        if(!first.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out pattern))return "工作区菜单不可展开，请手动核对。";
        var group=(ExpandCollapsePattern)pattern;
        if(group.Current.ExpandCollapseState==ExpandCollapseState.Collapsed)group.Expand();
        var sub=WaitMenu(root,name);
        if(sub==null)return "未读取到桌面账号邮箱。";
        var emails=Items(sub).Select(x=>x.Current.Name.Trim()).Where(s=>s.Contains("@")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(emails.Length!=1)return "没有唯一的桌面邮箱，不能确认。";
        if(!String.Equals(emails[0],expected.Email,StringComparison.OrdinalIgnoreCase))return "桌面邮箱与目标不一致，请停止使用此窗口。";
        return "桌面邮箱匹配，请在官方菜单核对实际工作区和订阅。";
    }

    public string Native(bool open,Account target=null){
        if(Version!=Target)return "版本未适配，请手动打开官方个人资料菜单。";
        var windows=new List<IntPtr>();
        foreach(var p in Process.GetProcessesByName("ChatGPT"))using(p){
            if(p.MainWindowHandle==IntPtr.Zero)continue;
            string expected=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps","OpenAI.Codex_"+Target+"_x64__2p2nqsd0c76g0","app","ChatGPT.exe");
            if(String.Equals(p.MainModule.FileName,expected,StringComparison.OrdinalIgnoreCase))windows.Add(p.MainWindowHandle);
        }
        if(windows.Count!=1)return "请打开且仅保留一个官方客户端主窗口。";
        var h=windows[0];
        if(open){if(IsIconic(h))ShowWindowAsync(h,9);SetForegroundWindow(h);}
        var root=AutomationElement.FromHandle(h);
        if(target!=null&&Running(root))return "检测到进行中的任务，请等待结束后再切换。";
        var condition=new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),new OrCondition(new PropertyCondition(AutomationElement.NameProperty,"打开个人资料菜单"),new PropertyCondition(AutomationElement.NameProperty,"Open profile menu")));
        var buttons=root.FindAll(TreeScope.Descendants,condition);
        if(buttons.Count!=1)return "未唯一定位个人资料按钮，请在官方客户端手动打开。";
        object action;
        if(buttons[0].TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out action)){
            var dropdown=(ExpandCollapsePattern)action;
            if(!open)return "已定位头像，支持 ExpandCollapse。";
            if(dropdown.Current.ExpandCollapseState==ExpandCollapseState.Collapsed)dropdown.Expand();
            if(target!=null)return CheckProfile(root,buttons[0],target);
            return "已请求展开菜单。请在官方界面核对账号。";
        }
        if(!buttons[0].TryGetCurrentPattern(InvokePattern.Pattern,out action))return "头像控件未提供标准展开或调用操作，请手动打开。";
        if(!open)return "已定位官方个人资料按钮，支持 Invoke。";
        if(root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Menu))!=null)return "客户端已有菜单打开，请自行核对。";
        ((InvokePattern)action).Invoke();
        if(target!=null)return CheckProfile(root,buttons[0],target);
        return "已请求打开头像菜单。请在官方界面操作，尚未验证切换结果。";
    }
}
