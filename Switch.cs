using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Windows.Automation;
using System.Collections.Generic;
using System.Runtime.InteropServices;

partial class Official {
    static readonly string DesktopPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps","OpenAI.Codex_"+Target+"_x64__2p2nqsd0c76g0","app","ChatGPT.exe");
    internal static readonly IntPtr BackgroundOnly=new IntPtr(-1),Multiple=new IntPtr(-2);
    delegate bool WindowVisitor(IntPtr h,IntPtr l);
    [DllImport("user32.dll")]static extern bool EnumWindows(WindowVisitor visitor,IntPtr data);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,uint command);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    internal static IntPtr Classify(bool running,List<IntPtr> windows){
        if(windows.Count>1)return Multiple;
        if(windows.Count==1)return windows[0];
        return running?BackgroundOnly:IntPtr.Zero;
    }
    internal static IntPtr DesktopWindow(){
        var ids=new HashSet<uint>();
        int session;
        using(var self=Process.GetCurrentProcess())session=self.SessionId;
        foreach(var p in Process.GetProcessesByName("ChatGPT"))using(p){
            try{
                if(p.SessionId==session&&String.Equals(p.MainModule.FileName,DesktopPath,StringComparison.OrdinalIgnoreCase))ids.Add((uint)p.Id);
            }catch(InvalidOperationException){if(!p.HasExited)throw;}
            catch(System.ComponentModel.Win32Exception){if(!p.HasExited)throw;}
        }
        var windows=new List<IntPtr>();
        if(ids.Count>0&&!EnumWindows((h,l)=>{
            uint pid;GetWindowThreadProcessId(h,out pid);
            if(ids.Contains(pid)&&IsWindowVisible(h)&&GetWindow(h,4)==IntPtr.Zero)windows.Add(h);
            return true;
        },IntPtr.Zero))throw new IOException();
        return Classify(ids.Count>0,windows);
    }
    static AutomationElement ProfileButton(AutomationElement root){
        var controls=root.FindAll(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
           new OrCondition(new PropertyCondition(AutomationElement.NameProperty,"打开个人资料菜单"),new PropertyCondition(AutomationElement.NameProperty,"Open profile menu"))));
        return controls.Count==1?controls[0]:null;
    }
    internal static string Guard(IntPtr hwnd){
        if(hwnd==IntPtr.Zero)return null;
        if(hwnd==BackgroundOnly)return "客户端仍在后台。请在系统托盘右键 Codex，选择退出。";
        if(hwnd==Multiple)return "检测到多个客户端窗口，请先保存工作并只保留一个窗口。";
        var root=AutomationElement.FromHandle(hwnd);
        if(Running(root))return "仍有任务在运行，未关闭窗口。请等任务结束再切换。";
        if(ProfileButton(root)==null||root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document))==null)return "无法确认客户端就绪，未关闭窗口。";
        if(root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Window))!=null)return "存在弹窗，请先处理后再切换。";
        return null;
    }
    static bool Expand(AutomationElement item){
        object obj;
        if(item==null||!item.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out obj))return false;
        var p=(ExpandCollapsePattern)obj;
        if(p.Current.ExpandCollapseState==ExpandCollapseState.Collapsed)p.Expand();
        return true;
    }
    [ThreadStatic] internal static string IdentityReason;
    static Account Miss(string reason){
        IdentityReason=reason;Events.Write("identity."+reason);return null;
    }
    internal static Account ParseMenu(string title,string[] rows){
        var emails=rows.SelectMany(x=>System.Text.RegularExpressions.Regex.Matches(x,@"[\w.!#$%&'*+/=?^_`{|}~-]+@[\w-]+(?:\.[\w-]+)+").Cast<System.Text.RegularExpressions.Match>().Select(m=>m.Value)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(emails.Length!=1)return Miss(emails.Length==0?"email_hidden":"ambiguous");
        var spaces=rows.Where(x=>x.Length>0&&!x.Contains("@")&&(title==x||title.StartsWith(x+" ",StringComparison.OrdinalIgnoreCase))).Distinct().ToArray();
        IdentityReason="read";
        return new Account{Email=emails[0],Workspace=spaces.Length==1?spaces[0]:""};
    }
    internal static bool IsWorkspaceEntry(string title){
        return System.Text.RegularExpressions.Regex.IsMatch(title,@"(?:^|\s)(Business|Team|Plus|Pro|Enterprise|Edu|Free|Go)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
    internal static Account InspectDesktop(IntPtr hwnd){
        IdentityReason="unavailable";
        if(hwnd.ToInt64()<=0)return Miss("window");
        if(IsIconic(hwnd))ShowWindowAsync(hwnd,9);
        SetForegroundWindow(hwnd);
        var root=AutomationElement.FromHandle(hwnd);
        var b=ProfileButton(root);
        if(b==null)return Miss("button");
        string name=b.Current.Name;
        bool opened=Menu(root,name)==null;
        try{
            if(opened&&!Expand(b))return Miss("expand");
            var menu=WaitMenu(root,name);
            if(menu==null)return Miss("menu");
            AutomationElement[] items=Items(menu);
            for(int i=0;i<8&&!items.Any(x=>IsWorkspaceEntry(x.Current.Name));i++){
                Thread.Sleep(120);items=Items(menu);
            }
            var heads=items.Where(x=>IsWorkspaceEntry(x.Current.Name)).ToArray();
            if(heads.Length!=1)return Miss("header");
            var title=heads[0].Current.Name;
            if(title.Contains("@"))return ParseMenu("",new[]{title});
            if(!Expand(heads[0]))return Miss("flat_header");
            var sub=WaitMenu(root,title);
            if(sub==null)return Miss("submenu");
            var rows=Items(sub).Select(i=>i.Current.Name.Trim()).ToArray();
            for(int i=0;i<6&&!rows.Any(x=>x.Contains("@"));i++){
                Thread.Sleep(150);rows=Items(sub).Select(x=>x.Current.Name.Trim()).ToArray();
            }
            return ParseMenu(title,rows);
        }finally{
            try{
                object obj;
                if(opened&&b.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out obj)){
                    var p=(ExpandCollapsePattern)obj;
                    if(p.Current.ExpandCollapseState==ExpandCollapseState.Expanded)p.Collapse();
                }
            }catch(ElementNotAvailableException){}
        }
    }
    internal static bool MayPrompt(string reason){return reason=="flat_header"||reason=="email_hidden";}
    internal static string CompareDesktop(Account wanted,Account actual){
        if(actual==null)return "unknown";
        if(!String.Equals(wanted.Email,actual.Email,StringComparison.OrdinalIgnoreCase))return "mismatch";
        if(String.IsNullOrWhiteSpace(wanted.Workspace)||String.IsNullOrWhiteSpace(actual.Workspace))return "email_only";
        return wanted.Workspace==actual.Workspace?"verified":"mismatch";
    }
    internal static string Describe(string code){
        if(code=="verified")return "桌面邮箱和工作区已核对一致。";
        if(code=="email_only")return "桌面邮箱一致，工作区未能确认。请核对后再使用。";
        if(code=="mismatch")return "桌面身份与目标不同，切换未通过。请勿继续提交任务。";
        return "无法读取桌面身份。请在官方菜单核对，尚未确认切换。";
    }
    static void Pause(CancellationToken token,int ms){if(token.WaitHandle.WaitOne(ms))token.ThrowIfCancellationRequested();}
    internal static bool IsQuit(string text){
        var clean=System.Text.RegularExpressions.Regex.Replace(text??"", @"\s*Ctrl\s*\+\s*Q\s*$","",System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        return new[]{"退出","退出 ChatGPT","退出 Codex","Quit","Quit ChatGPT","Quit Codex","Exit"}.Contains(clean);
    }
    internal static bool QuitMenu(IntPtr h,bool inspectOnly,CancellationToken token){
        var root=AutomationElement.FromHandle(h);
        var file=root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"application-menu-trigger-file-menu"));
        if(file==null)return false;
        bool invoked=false;
        object pattern;
        if(!file.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out pattern))return false;
        var exp=(ExpandCollapsePattern)pattern;
        if(exp.Current.ExpandCollapseState!=ExpandCollapseState.Collapsed)return false;
        try{
            exp.Expand();
            for(int i=0;i<20;i++){
                Pause(token,100);
                var menu=Menu(root,file.Current.Name);
                if(menu==null||menu.Current.AutomationId!="application-menu-content")continue;
                var options=Items(menu).Where(x=>IsQuit(x.Current.Name)).ToArray();
                if(options.Length==0)continue;
                object invoke;
                if(options.Length!=1||!options[0].Current.IsEnabled||!options[0].TryGetCurrentPattern(InvokePattern.Pattern,out invoke))return false;
                if(inspectOnly)return true;
                if(DesktopWindow()!=h||Guard(h)!=null)return false;
                token.ThrowIfCancellationRequested();
                ((InvokePattern)invoke).Invoke();invoked=true;Events.Write("quit.file_menu");return true;
            }
            return false;
        }finally{
            if(!invoked)try{exp.Collapse();}catch(InvalidOperationException){}catch(ElementNotAvailableException){}
        }
    }
    internal static string AwaitExit(Func<IntPtr> read,Action<int> pause,Action<string> progress,bool initial){
        IntPtr last=new IntPtr(-3);
        for(int i=0;i<360;i++){
            var h=read();
            if(h==IntPtr.Zero){
                pause(500);
                if(read()==IntPtr.Zero)return "gone";
                continue;
            }
            if(h==Multiple)return "multiple";
            if(initial&&h!=BackgroundOnly)return "restored";
            if(h!=last||i%30==0){
                progress((h==BackgroundOnly?"客户端仍在后台，请在右下角托盘右键 Codex / ChatGPT 选择退出。":"等待客户端退出，请处理保存提示或选择 文件 → 退出 ChatGPT。")+"退出后自动继续，剩余 "+(180-i/2)+" 秒。");
                last=h;
            }
            pause(500);
        }
        return last==BackgroundOnly?"tray_timeout":"exit_timeout";
    }
    public Account LastDesktop;
    internal Action<string,Account> Record {get;set;}
    void Mark(string state,Account source=null){
        if(Record!=null)Record(state,source);
        Events.Write("switch."+state);
    }
    static bool EmptyComposer(IntPtr h){
        var edits=AutomationElement.FromHandle(h).FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit))
            .Cast<AutomationElement>().Where(x=>!x.Current.IsOffscreen).ToArray();
        if(edits.Length!=1)return false;
        object p;
        return edits[0].TryGetCurrentPattern(ValuePattern.Pattern,out p)
            &&String.IsNullOrWhiteSpace(((ValuePattern)p).Current.Value);
    }
    internal static Account Stable(IntPtr h,CancellationToken token){
        var a=InspectDesktop(h);
        if(a==null)return null;
        Pause(token,750);
        if(DesktopWindow()!=h)return Miss("window");
        var b=InspectDesktop(h);
        return a.Matches(b)?b:Miss("unstable");
    }
    public string Switch(Account target,Action<string> progress,CancellationToken token,Func<bool> confirmHidden,bool refreshSidebar=false){
        LastDesktop=null;
        progress("正在检查官方客户端与目标授权…");
        Detect();
        if(Version!=Target||!File.Exists(DesktopPath))return "当前版本未适配，未退出客户端。";
        var h=DesktopWindow();
        if(h==BackgroundOnly){
            Events.Write("switch.wait_background");
            string wait=AwaitExit(DesktopWindow,ms=>Pause(token,ms),progress,true);
            if(wait=="tray_timeout"||wait=="exit_timeout"){Mark(wait);return "等待退出超时。请从托盘退出后点击继续切换。";}
            h=DesktopWindow();
        }
        string blocked=Guard(h);
        if(blocked!=null){Events.Write("switch.blocked");return blocked;}
        Verify(target);
        var start=ProfileInfo(target.Profile,true);
        token.ThrowIfCancellationRequested();
        if(h!=IntPtr.Zero){
            progress("正在核对当前桌面账号…");
            LastDesktop=Stable(h,token);
            var pair=DeskPair.Load();
            bool paired=pair!=null&&!pair.Paused&&pair.Contains(target.Profile);
            if(refreshSidebar&&(!paired||pair.Owner!=target.Profile||!IndexInUse(target.Profile)))return "当前窗口未使用这份共享索引，未退出。请从账号列表选择目标。";
            if(!refreshSidebar&&CompareDesktop(target,LastDesktop)=="verified"&&(!paired||pair.Owner==target.Profile&&IndexInUse(target.Profile))){
                Mark("verified");return "当前已是目标账号及工作区，无需重启。";
            }
            if(LastDesktop==null&&!MayPrompt(IdentityReason)&&!(refreshSidebar&&IdentityReason=="header"))return "无法确认菜单状态，未退出。请检查窗口后再试。";
            if(refreshSidebar&&LastDesktop!=null&&CompareDesktop(target,LastDesktop)=="mismatch")return "窗口身份与共享配置不同，未退出。";
            bool empty=EmptyComposer(h);
            token.ThrowIfCancellationRequested();
            if(!confirmHidden())return "已取消，当前客户端保持运行。";
            token.ThrowIfCancellationRequested();
            if(DesktopWindow()!=h||Guard(h)!=null)return "检测到任务或窗口变化，未退出。";
            Events.Write("switch.exit_confirmed_by_user");
            progress("即将正常退出。若有未保存的工作，请点取消。");
            Pause(token,3000);
            if(DesktopWindow()!=h||Guard(h)!=null)return "窗口或任务状态已变化，未退出。";
            token.ThrowIfCancellationRequested();
            if(empty&&!EmptyComposer(h))return "输入区已变化，未退出。";
            Mark("closing",LastDesktop);
            if(!QuitMenu(h,false,token)){
                Events.Write("quit.manual_required");
                progress("未找到唯一的退出菜单，请选择 文件 → 退出 ChatGPT。");
            }else Events.Write("switch.quit_requested");
            LastDesktop=null;
            var result=AwaitExit(DesktopWindow,ms=>Pause(token,ms),progress,false);
            if(result!="gone"){
                Mark(result);
                return result=="multiple"?Guard(Multiple):"原客户端尚未退出。请从托盘退出，再点继续切换。";
            }
            Events.Write("switch.exit_confirmed");
            Verify(target);
        }
        PrepareDesktop(start,target.Profile,progress,token);
        progress("正在启动目标配置…");
        token.ThrowIfCancellationRequested();
        if(DesktopWindow()!=IntPtr.Zero||!File.Exists(DesktopPath))return "客户端状态变化，已停止启动。";
        Mark("starting");
        using(var p=Process.Start(start)){if(p==null)throw new IOException();}
        Mark("checking");
        progress("等待官方客户端加载并核对登录身份…");
        for(int i=0;i<60;i++){
            Pause(token,800);
            var window=DesktopWindow();if(window.ToInt64()<=0)continue;
            try{
                var current=InspectDesktop(window);
                if(current==null){
                    if(MayPrompt(IdentityReason)){Mark("hidden");return "已启动窗口，但菜单未显示邮箱。请在官方设置中核对账号，尚未确认切换。";}
                    if(IdentityReason=="header"||IdentityReason=="ambiguous"||IdentityReason=="submenu")break;
                    continue;
                }
                var code=CompareDesktop(target,current);
                Pause(token,900);
                if(DesktopWindow()!=window)continue;
                var again=InspectDesktop(window);
                if(again==null||!current.Matches(again))continue;
                LastDesktop=again;
                if(code=="verified"&&LocalIndex.Same(start.EnvironmentVariables["CODEX_SQLITE_HOME"],DeskPair.Store(target.Profile))){
                    if(!IndexInUse(target.Profile)){
                        Mark("unconfirmed_index");
                        return "身份一致，但未检测到共享索引正在使用。请先核对项目和原对话，暂勿发送新消息。";
                    }
                    Mark(code);return "桌面身份一致，共享索引已打开。请在原项目中继续对话。";
                }
                Mark(code);return Describe(code);
            }catch(ElementNotAvailableException){}
        }
        Events.Write("switch.unverified");return Describe("unknown");
    }
}
