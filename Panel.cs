using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using Forms=System.Windows.Forms;

partial class PanelWindow:Window {
    Vault vault;
    Official api=new Official();
    Account observed,target;
    StackPanel box=new StackPanel();
    TextBlock info;
    int page;
    bool working,hot;
    bool busy {get{return working;}set{working=value;tabs.IsEnabled=!value;}}
    Forms.NotifyIcon tray;
    HwndSource source;
    bool Ask(string s){return MessageBox.Show(this,s,Title,MessageBoxButton.OKCancel,MessageBoxImage.Information,MessageBoxResult.Cancel)==MessageBoxResult.OK;}
    bool Commit(Action change){
        var snapshot=vault.Seal();
        try{change();vault.Save();Events.Write("vault.saved_verified");RefreshTray();Draw();return true;}catch(Exception ex){Events.Write("vault.save_failed",ex);vault=Vault.Open(snapshot);Draw();Report("无法确认保存 · "+ex.GetType().Name+"。请查看诊断日志。");return false;}
    }
    void Report(string text){
        info.Text=text;info.Visibility=Visibility.Visible;scroll.ScrollToTop();
    }
    DeskPair ExamplePair(){
        var pair=new DeskPair{Owner=vault.Accounts.Last().Profile,Since=1704067200};
        pair.Members.AddRange(vault.Accounts.Select(a=>a.Profile));return pair;
    }
    void Draw(){
        box.Children.Clear();scroll.ScrollToTop();Navigation();
        var pair=preview?ExamplePair():DeskPair.Load();
        bool linked=pair!=null&&!pair.Paused;
        info=Label("",13,Accent);info.Visibility=Visibility.Collapsed;box.Children.Add(info);
        if(page==0||page==1){
            AccountList(pair,linked);
        }else if(page==4){
            box.Children.Add(Heading("添加账号"));ActionButton("重新打开网页登录",Login,true);
            Text("如已在网页完成登录，返回列表后可检查未完成的授权。");
        }else if(page==2){
            var back=Quiet("返回账号管理",()=>{page=1;target=observed=null;Draw();});
            back.Content=WithIcon("M15,5 L8,12 15,19","返回账号管理",Accent,13);back.HorizontalAlignment=HorizontalAlignment.Left;
            box.Children.Add(back);Line();
            box.Children.Add(Heading(target.Email,16));
            if(String.IsNullOrEmpty(target.Profile)){
                Text("此记录来自旧版，没有持久授权。");
                ActionButton("重新授权并保存",Login,true);
            }else{
                Text("独立配置  "+target.Profile.Substring(0,8)+"   ·   "+target.Plan);
                ActionButton("重新核验已保存的登录",VerifyTarget,observed==null);
                if(observed!=null&&observed.Profile==target.Profile){
                    Text((observed.Workspace==""?"未返回工作区":observed.Workspace)+"   ·   "+observed.Plan,14,Accent);
                    ActionButton("启动此账号的桌面配置（实验）",LaunchTarget,true);
                    ActionButton("用此账号打开 Codex CLI 项目",StartTerminal);
                    ActionButton("核对桌面菜单邮箱",()=>Run(()=>{api.Detect(false);return Official.Describe(Official.CompareDesktop(target,Official.InspectDesktop(Official.DesktopWindow())));},Report));
                }else ActionButton("重新授权为独立配置",Login);
                Text(linked&&pair.Contains(target.Profile)?"桌面项目与本地对话自动接续。CLI 使用单独的历史。":"此账号使用独立的桌面历史。");
            }
            Line();box.Children.Add(Quiet("移除此账号",()=>RemoveAccount(target),true));
        }else{
            var title=new DockPanel{Margin=new Thickness(0,0,0,8)};
            if(pair!=null)DockAt(title,Label(linked?"●  自动同步":"共享已暂停",12,linked?Positive:WarningInk));
            title.Children.Add(Heading("共享工作环境"));box.Children.Add(title);
            if(pair!=null){
                var scope=new StackPanel();
                scope.Children.Add(Scope("共享","项目、本地对话、通用配置、Skills、Rules、AGENTS.md 和 MCP 非敏感设置",Accent));
                scope.Children.Add(Scope("独立","登录、订阅、云端对话和 MCP 授权",Positive));
                box.Children.Add(Surface(scope,SectionFill,Edge,10));
                box.Children.Add(new Border{Height=10});
                foreach(var a in vault.Accounts.Where(x=>pair.Contains(x.Profile)))
                    box.Children.Add(Short((a.Profile==(pair.Owner??pair.Primary)?"同步来源    ":"共享账号    ")+a.Email,13,Ink));
                Text("同步范围    "+new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(pair.Since).ToLocalTime().ToString("yyyy-MM-dd")+" 起更新的本地 OpenAI 对话",12);
                if(linked){
                    var previewSync=Command("预览环境同步",()=>Run(()=>Workspace.Sync(pair,false).ToString(),Report),true);
                    var sync=Command("立即同步配置与文件",()=>{
                        if(Official.BusyDesktop()){Report("退出桌面和 CLI 后可单独同步。日常切换会自动执行。");return;}
                        Run(()=>Workspace.Sync(pair,true).ToString(),Report);
                    });
                    box.Children.Add(Duo(previewSync,sync));
                }
                box.Children.Add(Quiet(linked?"暂停共享 · 使用独立历史":"继续共享",()=>{
                    if(Official.BusyDesktop()){Report("请先退出 Codex、ChatGPT 和 CLI。");return;}
                    if(!Ask("暂停后保留已同步的文件。暂停期间新增的独立记录不会合并进共享历史。确认更改？"))return;
                    pair.Paused=!pair.Paused;pair.Save();Draw();
                }));
            }else Text("添加账号后，首次启动将自动开启共享。");
            Line();int foldStart=box.Children.Count;
            Text("以下工具针对旧独立配置，日常切换无需手动恢复。");
            foreach(var a in vault.Accounts.Where(x=>!String.IsNullOrEmpty(x.Profile)))
                ActionButton("预览恢复 / 查缺失 · "+a.Email,()=>PreviewProjects(a));
            Fold(foldStart,"核对旧配置与恢复项目");foldStart=box.Children.Count;
            ActionButton("选择本地项目",AddProject,true);
            foreach(var r in vault.Projects){
                Line();Text(r.Directory,14,Ink);
                Text(Directory.Exists(r.Directory)?"助手可访问 · 官方侧边栏未核验":"目录不可用");
                foreach(var pin in r.Pins.Concat(new[]{r.Id}).Where(x=>x!=null).Distinct()){
                    Text("已记录线程   "+pin);
                    ActionButton("移除编号 · "+pin.Substring(0,8),()=>Commit(()=>{r.Pins.Remove(pin);r.Origins.Remove(pin);if(r.Id==pin)r.Id=null;}));
                }
                ActionButton("在资源管理器中查看",()=>{if(Directory.Exists(r.Directory))Process.Start("explorer.exe","/e,\""+r.Directory+"\"");else Report("目录不可用。");});
                ActionButton("从默认配置核对或添加线程",()=>Scan(r,null));
                foreach(var a in vault.Accounts.Where(x=>!String.IsNullOrEmpty(x.Profile)))
                    {
                    ActionButton("核对线程 · "+a.Email+" · "+a.Workspace,()=>Scan(r,a));
                    ActionButton("打开项目 · CLI · "+a.Email,()=>{
                        if(Ask("确认 "+a.Email+" 有权使用此项目并启动官方 CLI？"))Run(()=>{api.Detect();api.StartTerminal(a,r.Directory);return "已请求打开项目。请用 /status 核对身份。";},Report);
                    });
                }
                ActionButton("移除此引用",()=>Commit(()=>vault.Projects.Remove(r)));
            }
            Fold(foldStart,"本地项目引用  ·  "+vault.Projects.Count);
        }
    }
    internal static void CopyLocal(string url){
        if(!Official.Trusted(url))throw new InvalidOperationException();
        var data=new DataObject();
        data.SetText(url,TextDataFormat.UnicodeText);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing",new MemoryStream(new byte[4]));
        data.SetData("CanIncludeInClipboardHistory",new MemoryStream(new byte[4]));
        data.SetData("CanUploadToCloudClipboard",new MemoryStream(new byte[4]));
        Clipboard.SetDataObject(data,true);
    }
    internal Action<string> CopyLink=CopyLocal;
    static void ClearOwnLink(uint sequence){
        if(sequence==0||sequence!=GetClipboardSequenceNumber())return;
        if(!OpenClipboard(IntPtr.Zero))return;
        try{if(sequence==GetClipboardSequenceNumber())EmptyClipboard();}finally{CloseClipboard();}
    }
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    void SelectAccount(Account a){
        if(busy)return;
        target=a;observed=null;page=2;Draw();
        if(String.IsNullOrEmpty(a.Profile)){
            if(Ask("旧版仅保存了账号资料。现在为 "+a.Email+" 重新进行官方授权？登录后将核对实际邮箱。"))Login();
            return;
        }
        LaunchTarget();
    }
    void VerifyTarget(){
        var a=target;
        Run(()=>{api.Detect();return api.Verify(a);},current=>{
            observed=current;Draw();
            Report("新进程已恢复 "+current.Email+" 的登录。桌面端尚未切换。");
        });
    }
    static bool WaitingForExit(string phase){
        return phase=="closing"||phase=="exit_timeout"||phase=="tray_timeout"||phase=="multiple";
    }
    static string PhaseLabel(string phase){
        switch(phase){
            case "checking":return "等待核验";
            case "unconfirmed_index":return "共享索引未确认";
            case "closing":return "等待原客户端退出";
            case "exit_timeout":return "退出超时";
            case "tray_timeout":return "客户端仍在后台";
            case "multiple":return "多个窗口";
            case "starting":return "正在启动";
            case "hidden":return "邮箱不可见";
            case "mismatch":return "身份不符";
            case "email_only":return "仅邮箱匹配";
            default:return "状态未知";
        }
    }
    void Identify(){
        Run(()=>{api.Detect(false);return api.Version==Official.Target?Official.Stable(Official.DesktopWindow(),CancellationToken.None):null;},a=>{
            api.LastDesktop=a;
            if(vault.Phase!=null&&a!=null){
                var wanted=vault.Accounts.FirstOrDefault(x=>x.Profile==vault.Destination);
                if(wanted!=null){
                    string code=Official.CompareDesktop(wanted,a);
                    if(Commit(()=>vault.Phase=code=="verified"?null:code))Report(Official.Describe(code));
                    return;
                }
            }
            Draw();Report(a==null?"当前菜单未提供可核实的邮箱，请在官方设置中核对。":"桌面邮箱 · "+a.Email);
        });
    }
    void LaunchTarget(){RefreshDesktop(false);}
    async void RefreshDesktop(bool refreshSidebar){
        if(busy)return;
        var a=target;
        var cts=loginStop=new CancellationTokenSource();
        busy=true;
        ProgressPage(refreshSidebar?"正在刷新项目侧栏":"正在切换账号",a.Email,"正在检查…");
        Text("仅在任务已保存时切换。取消可停止后续步骤，已退出或启动的窗口不会自动撤销。");
        var cancel=Standard("取消切换");
        cancel.Click+=(s,e)=>{cts.Cancel();cancel.IsEnabled=false;Report("正在取消…");};box.Children.Add(cancel);
        string result;
        try{
            cts.CancelAfter(TimeSpan.FromMinutes(9));
            api.Record=(phase,source)=>Dispatcher.Invoke(new Action(()=>{
                if(phase=="closing"){
                    var prior=vault.Accounts.Where(x=>x.Profile!=null&&Official.CompareDesktop(x,source)=="verified").ToArray();
                    vault.Previous=prior.Length==1?prior[0].Profile:null;
                }else if(phase=="starting"&&(!WaitingForExit(vault.Phase)||vault.Destination!=a.Profile))vault.Previous=null;
                vault.ManualProfile=null;vault.Destination=a.Profile;
                vault.Phase=phase=="verified"||phase=="cancelled"?null:phase;
                vault.Save();
            }));
            result=await Task.Run(()=>api.Switch(a,msg=>Dispatcher.Invoke(()=>Report(msg)),cts.Token,
                ()=>Dispatcher.Invoke(new Func<bool>(()=>{Show();Activate();return Ask("目标配置的登录已核验。助手无法检测所有后台任务。\n\n目标："+a.Email+" · "+a.Workspace+"\n请确认工作已保存、后台任务已结束。是否正常退出当前客户端并启动目标配置？");})),refreshSidebar));
        }catch(OperationCanceledException){result="已停止后续步骤。请核对当前窗口，必要时从开始菜单重新打开。";}
        catch(ContinuityError ex){Events.Write("continuity.blocked",ex);result=ex.Message;}
        catch(UnauthorizedAccessException){result="无法恢复授权，请在管理账号中重新授权。";}
        catch(InvalidDataException){result="配置或身份不符，已阻止切换。";}
        catch(Exception ex){Events.Write("switch.failed",ex);result="切换未确认 · "+ex.GetType().Name+"。如原窗口已退出，可从开始菜单恢复。";}
        finally{busy=false;loginStop=null;cts.Dispose();}
        page=0;target=null;Draw();Report(result);Show();Activate();
    }
    void RefreshTray(){
        if(tray==null)return;
        var menu=new Forms.ContextMenu();
        menu.MenuItems.Add("显示 / 隐藏",delegate{Toggle();});
        foreach(var a in vault.Accounts.Where(x=>!String.IsNullOrEmpty(x.Profile))){
            var choice=a;
            menu.MenuItems.Add("切换至 "+a.Email.Replace("&","&&")+"  "+a.Workspace,delegate{
                if(busy)return;Show();if(WindowState==WindowState.Minimized)WindowState=maximized?WindowState.Maximized:WindowState.Normal;Activate();page=0;SelectAccount(choice);
            });
        }
        menu.MenuItems.Add("退出助手",delegate{Close();});
        var old=tray.ContextMenu;tray.ContextMenu=menu;if(old!=null)old.Dispose();
    }
    void StartTerminal(){
        var a=target;
        using(var dlg=new Forms.FolderBrowserDialog{ShowNewFolderButton=false,Description="选择要使用 "+a.Email+" 打开的授权项目"}){
            if(dlg.ShowDialog()!=Forms.DialogResult.OK)return;
            var cwd=dlg.SelectedPath;
            Run(()=>{api.Detect();api.StartTerminal(a,cwd);return "已请求启动该配置的官方 CLI。请用 /status 核对。";},Report);
        }
    }
    void RemoveAccount(Account a){
        var pair=DeskPair.Load();
        if(pair!=null&&pair.Contains(a.Profile)&&!pair.Paused){Report("请先在共享环境中暂停自动接续。");return;}
        if(String.IsNullOrEmpty(a.Profile)){if(Ask("移除此条旧版记录？"))Commit(()=>{page=1;vault.Accounts.Remove(a);});return;}

        if(!Ask("退出此独立配置的官方登录并移除记录？\n"+a.Email+"\n会保留项目、配置和本地对话。请先退出全部客户端。"))return;
        Run(()=>{api.Detect();api.SignOut(a);return true;},ok=>Commit(()=>{page=1;vault.Accounts.Remove(a);}));
    }
    void Register(Account a){
        var requested=target;
        page=0;target=null;observed=null;
        bool different=requested!=null&&!String.Equals(a.Email,requested.Email,StringComparison.OrdinalIgnoreCase);
        if(Commit(()=>{vault.Pending.Remove(a.Profile);vault.Accounts.RemoveAll(x=>x.Profile==a.Profile||(String.IsNullOrEmpty(x.Profile)&&x.Matches(a)));vault.Accounts.Add(a);})){
            Report(different?"登录邮箱与目标不同，已单独保存。未切换桌面账号。":"已保存登录，启动时将按当前共享设置自动同步。");
        }
    }
    void Recover(string id){
        Run(()=>{api.Detect();return api.Restore(id);},a=>{
            if(a==null){if(Ask("此配置未读到已登录的账号。移除未完成的登记？"))Commit(()=>vault.Pending.Remove(id));}
            else if(Ask("恢复未完成的登记？\n"+a.Email+"  "+a.Workspace))Register(a);
        });
    }
    bool preview;
    CancellationTokenSource loginStop;
    internal Action<string> OpenBrowser=url=>{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});};
    async void Login(){
        if(busy)return;
        observed=null;page=4;Draw();busy=true;
        var cts=loginStop=new CancellationTokenSource();
        ProgressPage("添加 ChatGPT 账号",null,"正在查找官方 Codex 并核验签名，请稍候…");
        Text("官方 Codex 将使用独立目录和 Windows 凭据管理器。请只登录你有权使用的账号。");
        string pending=null;
        uint owned=0;
        bool browserFailed=false;
        var hint=Label("仅在本机浏览器使用，请勿转发。登录结束时将尝试清除本次复制的链接。",12,Muted);
        var copy=Standard("复制网页登录链接",true);copy.IsEnabled=false;
        copy.Click+=(s,e)=>{
            if(cts.IsCancellationRequested||pending==null)return;
            try{
                CopyLink(pending);
                if(CopyLink==CopyLocal)owned=GetClipboardSequenceNumber();
                hint.Text="链接已复制，请粘贴到本机浏览器。不要转发。";
            }catch{hint.Text="复制失败，剪贴板可能被占用，请重试。";}
        };
        box.Children.Add(copy);box.Children.Add(hint);
        Action revoke=()=>{pending=null;copy.IsEnabled=false;ClearOwnLink(owned);owned=0;};

        var cancel=Standard("取消登录");
        cancel.Click+=(s,e)=>{revoke();cts.Cancel();cancel.IsEnabled=false;Report("正在取消…");};box.Children.Add(cancel);
        try{
            var id=Guid.NewGuid().ToString("N");
            if(!preview){vault.Pending.Add(id);vault.Save();}
            Events.Write("login.detect");
            var a=await Task.Run(()=>{
                api.Detect();cts.Token.ThrowIfCancellationRequested();
                return api.Authorize(id,url=>{Dispatcher.Invoke(()=>{cts.Token.ThrowIfCancellationRequested();pending=url;copy.IsEnabled=true;});try{OpenBrowser(url);}catch{browserFailed=true;Events.Write("browser.open_failed");}},
                    text=>Dispatcher.Invoke(()=>{if(text.Contains("核对")){revoke();cancel.IsEnabled=false;}Report(browserFailed&&pending!=null?"浏览器未打开，请复制链接在本机登录。":text);}),cts.Token);
            });
            cts.Token.ThrowIfCancellationRequested();
            Register(a);
            if(!preview){Show();Activate();}
        }catch(OperationCanceledException){Events.Write("login.cancelled");Draw();Report("登录已取消。若网页已完成授权，返回列表检查待恢复记录。");}
        catch(Exception ex){
            Events.Write("login.failed",ex);Draw();
            Report(ex is TimeoutException?"登录超时，请重试。":ex is System.Security.SecurityException?"已找到 CLI，但未通过 OpenAI 签名验证。请检查官方安装。":ex is FileNotFoundException?"官方安装目录和 PATH 中都未找到 Codex CLI，请检查客户端安装。":ex is UnauthorizedAccessException?"授权未完成或访问被拒绝，请重新登录。":"登录失败 · "+ex.GetType().Name+"。请查看诊断日志。");
        }finally{revoke();busy=false;loginStop=null;cts.Dispose();}
    }

    void AddProject(){
        using(var dlg=new Forms.FolderBrowserDialog{ShowNewFolderButton=false,Description="选择有权访问的本地项目"}){
            if(dlg.ShowDialog()!=Forms.DialogResult.OK)return;
            string path=Path.GetFullPath(dlg.SelectedPath);
            if(path.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed){Report("仅支持本机固定磁盘。");return;}
            if(!vault.Projects.Any(x=>String.Equals(x.Directory,path,StringComparison.OrdinalIgnoreCase)))Commit(()=>vault.Projects.Add(new Reference{Directory=path}));
        }
    }
    async void Run<T>(Func<T> work,Action<T> done){
        if(busy)return;busy=true;box.IsEnabled=false;Report("正在检查官方组件，请稍候…");
        try{var result=await Task.Run(work);done(result);}
        catch(ContinuityError ex){Report(ex.Message);}
        catch(HistoryConflict ex){Report(ex.Message+"，已停止续聊。请在恢复预览中查看原记录。");}
        catch(Exception ex){Events.Write("profile.operation_failed",ex);observed=null;Draw();Report(ex is UnauthorizedAccessException?"未恢复到授权，请重新登录。":ex is InvalidDataException?"身份不一致或配置无效，操作已阻止。":ex is InvalidOperationException?"操作未完成，请检查客户端是否已退出。":"操作失败 · "+ex.GetType().Name+"。请核对授权和安装状态。");}
        finally{busy=false;box.IsEnabled=true;}
    }
    void OpenNative(){Run(()=>{api.Detect(false);return api.Native(true);},Report);}
    void PreviewProjects(Account a){
        if(!Ask("允许核对默认配置和 "+a.Email+" 的本地项目、线程编号、文件差异和轮次？本步不改分组，不发送消息。"))return;
        Run(()=>{
            api.Detect();
            var plan=api.PlanProjects(a);
            var dst=LocalIndex.Chats(a.Profile);
            var differences=LocalIndex.Chats(null).Where(x=>x.FilePath!=null)
                .Select(x=>new{Source=x,Target=dst.FirstOrDefault(y=>y.Id==x.Id)})
                .Where(x=>!x.Source.Archived||x.Target!=null)
                .Select(x=>new{x.Source,x.Target,Status=x.Target==null?"仅原配置有记录":x.Target.Archived?"目标已归档":LocalIndex.Compare(x.Source,x.Target)})
                .Where(x=>x.Status!="记录一致"&&x.Status!="目标含后续内容").ToList();
            return new{Plan=plan,Diff=differences};
        },result=>{
            var plan=result.Plan;
            box.Children.Clear();scroll.ScrollToTop();Text("恢复预览 · "+a.Email,16,Ink);
            info=Label("待处理 "+plan.Groups.Count+" 个项目，"+plan.Groups.Sum(g=>g.Threads.Length)+" 条已有对话。",13,WarningInk);box.Children.Add(info);
            ActionButton("‹ 返回项目",Draw);
            foreach(var g in plan.Groups)Text((g.Existing==null?"新建":"补充分组")+" · "+g.Threads.Length+" 条 · "+g.Folder);
            if(plan.Groups.Count>0)ActionButton("恢复以上项目分组",()=>{
                if(!Ask("请确认 "+a.Email+" 有权使用以上本地项目。仅写入项目和关联，保留对话原文。继续？"))return;
                Run(()=>{
                    try{api.Detect();return api.ApplyProjects(a,plan.Stamp());}
                    catch(Exception ex){Events.Write("projects.incomplete",ex);return "未确认全部完成。请重新预览，核对已经恢复的分组。";}
                },s=>{Draw();Report(s);});
            },true);
            Line();Text("需要核对的原记录 · "+result.Diff.Count,16,Ink);
            Text("仅比较默认配置与所选账号。查看文字不会续聊、合并或上传。");
            foreach(var d in result.Diff){
                Text(Path.GetFileName(d.Target==null?d.Source.Folder:d.Target.Folder)+" · "+d.Status+(d.Source.Archived?" · 原记录已归档":""),14,WarningInk);
                if(d.Target!=null&&!LocalIndex.Same(d.Source.Folder,d.Target.Folder))Text("原目录 · "+d.Source.Folder);
                Text(d.Source.Id,12);
                ActionButton("只读查看 · 原配置",()=>ReadChat(d.Source));
                if(d.Target!=null)ActionButton("只读查看 · 所选账号",()=>ReadChat(d.Target));
            }
        });
    }
    void ReadChat(LocalChat chat){
        if(!Ask("确认有权在本机查看此对话的文字？不含工具输出、图片和附件。"))return;
        Run(()=>chat.Transcript(),s=>{
            var view=new TextBox{Text=s,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(18),Background=Paint(CanvasColor),Foreground=Paint(Ink),FontSize=14};
            new Window{Owner=this,Title="本地只读 · "+chat.Id,Width=760,Height=600,Content=view,WindowStartupLocation=WindowStartupLocation.CenterOwner}.ShowDialog();
            view.Clear();
            Report("已关闭只读记录。");
        });
    }
    void Scan(Reference r,Account account){
        if(!Ask("只读查询此目录未归档的本地线程，不保存正文。"))return;
        Run(()=>{if(account!=null){api.Detect();api.Verify(account);}return api.Threads(r.Directory,account==null?null:account.Profile);},ids=>{
            var pins=r.Pins.Concat(new[]{r.Id}).Where(x=>x!=null).Distinct().ToList();
            box.Children.Clear();scroll.ScrollToTop();Text("本地线程 · "+(account==null?"默认配置":account.Email),16,Ink);
            info=Label("本地匹配 "+pins.Count(ids.Contains)+" / "+pins.Count+"。续聊时核对来源记录和轮次。",13,WarningInk);box.Children.Add(info);
            ActionButton("‹ 返回项目",Draw);
            foreach(var pin in pins){
                Text((ids.Contains(pin)?"找到 · ":"未找到 · ")+pin);
                string origin;
                if(!r.Origins.TryGetValue(pin,out origin)){Text("旧编号未登记来源。请移除引用后从原配置重新添加。");continue;}
                if(account!=null&&ids.Contains(pin))ActionButton("核对记录并打开 · CLI",()=>{
                    if(!Ask("允许比对来源、默认配置和目标的同编号本地记录，并以 "+account.Email+" 打开 "+pin+"？不会自动发消息。"))return;
                    Run(()=>{api.Detect();api.StartTerminal(account,r.Directory,pin,origin);return "已请求打开原线程。请在 CLI 核对身份和内容。";},Report);
                });
            }
            Text("点击编号添加引用，不转移内容");
            foreach(var id in ids.Except(pins))ActionButton(id,()=>Commit(()=>{r.Pins.Add(id);r.Origins[id]=account==null?"default":account.Profile;}));
        });
    }
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
    void Toggle(){if(IsVisible&&IsActive&&WindowState!=WindowState.Minimized)Hide();else{Show();if(WindowState==WindowState.Minimized)WindowState=maximized?WindowState.Maximized:WindowState.Normal;Activate();}}
    public PanelWindow(bool render){
        preview=render;InitShell();
        vault=render?new Vault():Vault.Load();if(!render)Events.Write(vault.Accounts.Count>0?"vault.loaded_accounts":"vault.empty");
        if(render){
            vault.Accounts.Add(new Account{Email="personal@example.invalid",Workspace="个人工作区",Plan="plus",Profile=Guid.NewGuid().ToString("N")});
            vault.Accounts.Add(new Account{Email="team@example.invalid",Workspace="Demo Team",Plan="team",Profile=Guid.NewGuid().ToString("N")});
            api.LastDesktop=vault.Accounts.Last();Draw();return;
        }
        SourceInitialized+=(s,e)=>{
            source=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            hot=RegisterHotKey(source.Handle,38,0x4003,65);
            source.AddHook(delegate(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){if(msg==0x312&&w.ToInt32()==38){Toggle();handled=true;}return IntPtr.Zero;});
            tray=new Forms.NotifyIcon{Text=Title,Icon=System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath)??System.Drawing.SystemIcons.Application,Visible=true};
            tray.DoubleClick+=(a,b)=>Toggle();RefreshTray();Draw();
        };
        Closing+=(s,e)=>{if(busy){e.Cancel=true;if(loginStop!=null)loginStop.Cancel();Report("正在结束检查，请稍后关闭。");return;}SaveSize();if(hot)UnregisterHotKey(source.Handle,38);if(tray!=null)tray.Dispose();};
    }
    [STAThread]static int Main(string[] args){
        bool render=args.Length>=1&&args[0]=="--render";
        try{
            bool first;using(var mutex=new Mutex(true,@"Local\CodexSwitcher_03"+(render?"_render":""),out first)){
                if(!first){MessageBox.Show("助手已启动，请查看系统托盘。");return 0;}
                var app=new Application();var w=new PanelWindow(render);
                if(!render)return app.Run(w);
                int width=args.Length>1?int.Parse(args[1]):490,height=args.Length>2?int.Parse(args[2]):576;
                if(args.Length>3)w.Zoom(int.Parse(args[3]));
                if(args.Length>4){
                    if(args[4]=="pending"){
                        w.api.LastDesktop=null;w.vault.Phase="checking";w.vault.Destination=w.vault.Accounts.Last().Profile;
                        w.vault.Accounts[0].Email="really-long-address-for-testing@example.invalid";
                        w.vault.Accounts[0].Workspace="";
                    }else {w.page=int.Parse(args[4]);w.target=w.vault.Accounts.First();}
                    w.Draw();
                }
                if(args.Length>5)w.ApplyTheme(args[5]);
                var v=w.frame;v.Measure(new Size(width,height));v.Arrange(new Rect(0,0,width,height));v.UpdateLayout();
                var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bmp.Render(v);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));using(var f=File.Create("panel-preview.png"))enc.Save(f);return 0;
            }
        }catch(Exception ex){if(!render)Events.Write("app.start_failed",ex);if(!render)MessageBox.Show("无法启动助手，请保留加密索引。"+ex.GetType().Name);return 1;}
    }
}
