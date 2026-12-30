using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Collections.Generic;

partial class Official {
    const string Store="cli_auth_credentials_store = \"keyring\"";
    static void GuardFolder(string path,bool create){
        if(create)Directory.CreateDirectory(path);
        if(!Directory.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("profile");
    }
    internal static string Home(string id,bool create=false){
        Guid g;
        if(!Guid.TryParseExact(id,"N",out g)||id!=g.ToString("N"))throw new InvalidDataException();
        string baseDir=Path.Combine(Vault.Root,"profiles");
        GuardFolder(Vault.Root,create);GuardFolder(baseDir,create);
        string dir=Path.Combine(baseDir,id);
        if(create&&Directory.Exists(dir))throw new IOException();
        GuardFolder(dir,create);
        string config=Path.Combine(dir,"config.toml");
        if(create)File.WriteAllText(config,Store+Environment.NewLine,new UTF8Encoding(false));
        if(!File.Exists(config)||(File.GetAttributes(config)&FileAttributes.ReparsePoint)!=0||
           !File.ReadLines(config).Any(x=>x.Trim()==Store))throw new InvalidDataException();
        return dir;
    }
    internal ProcessStartInfo ProfileInfo(string id,bool desktop=false){
        var dir=Home(id);
        var exe=desktop?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","WindowsApps",Family,"chatgpt-desktop.exe"):Exe;
        if(!File.Exists(exe))throw new FileNotFoundException();
        var si=Info(exe,desktop?"":"app-server --listen stdio:// -c cli_auth_credentials_store=keyring");
        si.WorkingDirectory=dir;
        si.EnvironmentVariables["CODEX_HOME"]=dir;
        si.EnvironmentVariables["CODEX_SQLITE_HOME"]=dir;
        foreach(string k in new[]{"CODEX_ELECTRON_USER_DATA_PATH","CODEX_CLI_PATH","CODEX_AUTH_JSON","CODEX_APP_SERVER_WS_URL","CODEX_APP_SERVER_SOCKET","CODEX_APP_SERVER_TRANSPORT"})si.EnvironmentVariables.Remove(k);
        if(desktop){
            var ui=Path.Combine(dir,"desktop");
            GuardFolder(ui,true);
            si.EnvironmentVariables["CODEX_ELECTRON_USER_DATA_PATH"]=ui;
            si.Arguments="--user-data-dir=\""+ui+"\"";
            si.RedirectStandardOutput=false;si.RedirectStandardError=false;si.RedirectStandardInput=false;
            si.StandardOutputEncoding=null;si.CreateNoWindow=false;
        }
        return si;
    }
    public Account Restore(string id){
        var found=ParseAccount(Query("account/read",new{refreshToken=false},id));
        if(found!=null)found.Profile=id;
        return found;
    }
    public Account Verify(Account expected){
        var got=Restore(expected.Profile);
        if(got==null)throw new UnauthorizedAccessException();
        if(!expected.Matches(got))throw new InvalidDataException();
        return got;
    }
    public Account Authorize(string id,Action<string> open,Action<string> status,CancellationToken stop){
        Home(id,true);
        var a=WebLogin(open,status,stop,id);
        a.Profile=id;
        status("官方登录完成，正在启动另一个进程验证授权能否恢复…");
        var actual=Verify(a);
        Events.Write("profile.restored_after_restart");
        return actual;
    }
    internal static bool BusyDesktop(){
        foreach(var name in new[]{"ChatGPT","Codex"}){
            var procs=Process.GetProcessesByName(name);
            foreach(var proc in procs)proc.Dispose();
            if(procs.Length!=0)return true;
        }
        return false;
    }
    public string StartDesktop(Account expected,CancellationToken stop=default(CancellationToken)){
        if(Version!=Target)return "桌面版本未适配，未启动。";
        if(BusyDesktop())return "请保存任务并完整退出 Codex、ChatGPT 和 CLI，随后重试。";
        Verify(expected);
        var si=ProfileInfo(expected.Profile,true);
        PrepareDesktop(si,expected.Profile,message=>{},stop);
        if(BusyDesktop())return "检测到其他 Codex 进程，已阻止启动。";
        stop.ThrowIfCancellationRequested();
        using(var p=Process.Start(si)){
            if(p==null)throw new IOException();
        }
        Events.Write("profile.desktop_requested");
        return "已请求启动该配置。请先核对桌面头像中的邮箱和工作区，身份不一致时请退出。";
    }
    public void SignOut(Account expected){
        if(BusyDesktop())throw new InvalidOperationException();
        var current=Restore(expected.Profile);
        if(current==null)return;
        if(!expected.Matches(current))throw new InvalidDataException();
        Query("account/logout",new{},expected.Profile);
        if(Restore(expected.Profile)!=null)throw new InvalidOperationException();
        Events.Write("profile.logged_out");
    }
}
