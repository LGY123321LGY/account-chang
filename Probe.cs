using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Linq;
class Probe {
    static void Require(bool ok,string what){if(!ok)throw new Exception(what);}
    static void WorkspaceTest(){
        string root=Path.Combine(Path.GetTempPath(),"SwitchWorkspace-"+Guid.NewGuid().ToString("N"));
        string meta=Path.Combine(root,"state");
        var homes=new[]{"A","B","C"}.Select(x=>Directory.CreateDirectory(Path.Combine(root,x)).FullName).ToArray();
        string a=homes[0],b=homes[1],c=homes[2];
        Action<string,string,string> put=(home,name,body)=>{
            string file=Path.Combine(home,name);Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllText(file,body);
        };
        Func<string,string> config=home=>File.ReadAllText(Path.Combine(home,"config.toml"));
        string keyring="cli_auth_credentials_store = \"keyring\"\n";
        string primary=keyring+@"model = 'lab-model' # owner only
model_reasoning_effort = 'medium'
notify = ['private-command']
[desktop]
conversationDetailMode = 'STEPS_COMMANDS'
[mcp_servers.docs]
url = 'https://example.invalid/mcp'
enabled = true
http_headers = { Authorization = 'test-header-A' }
bearer_token_env_var = 'LOCAL_A'
[mcp_servers.docs.env]
LOCAL = 'private-value'
[mcp_servers.test]
command = 'npx'
args = ['-y', '@sample/local']
startup_timeout_sec = 10
[mcp_servers.unsafe]
url = 'https://example.invalid/mcp?key=fixture'
[mcp_servers.unsafe2]
command = 'node'
args = ['--token','test-only']
[mcp_servers.node_repl]
command = 'runtime-a'
";
        string secondary=keyring+@"model = 'old' # keep comment
[mcp_servers.docs]
url = 'https://example.invalid/mcp'
http_headers = { Authorization = 'test-header-B' }
[mcp_servers.node_repl]
command = 'runtime-b'
";
        put(a,"config.toml",primary);put(b,"config.toml",secondary);put(c,"config.toml",keyring);
        put(a,@"skills\demo\SKILL.md","user skill");
        put(a,@"skills\demo\.env","sample");
        put(a,@"skills\demo\private.key","placeholder");
        put(a,@"skills\demo\example.json","{\"api_key\":\"not-a-real-key\"}");
        put(a,@"skills\.system\demo\SKILL.md","system");
        put(b,@"rules\demo.rules","sample rule");
        put(a,"AGENTS.md","guide");put(b,"auth.json","private login");
        var ids=homes.Select(x=>Guid.NewGuid().ToString("N")).ToArray();
        var vault=new Vault();foreach(string id in ids)vault.Accounts.Add(new Account{Profile=id});
        var pair=new DeskPair{Primary=ids[0],Secondary=ids[1],Owner=ids[2]};pair.SetMembers(vault);
        Require(pair.Members.Count==3&&pair.Contains(ids[2])&&pair.Sources.Contains(ids[2]),"three members");
        Workspace.Merge(meta,new[]{a,b},null,false);
        Require(config(b)==secondary&&!Directory.Exists(meta),"read only");
        Workspace.Merge(meta,new[]{a,b},null,true);
        string save=Path.GetFileName(Directory.GetFiles(meta,"backup-*").Single());
        Require(config(b).Contains("lab-model")&&config(b).Contains("# keep comment")&&!config(b).Contains("owner only"),"personal comments");
        Require(config(b).Contains("test-header-B")&&config(b).Contains("runtime-b")&&!config(b).Contains("runtime-a"),"private MCP");
        Workspace.Undo(meta,save,homes);
        Require(config(b)==secondary&&config(a)==primary&&!File.Exists(Path.Combine(b,"AGENTS.md")),"undo");
        Workspace.Merge(meta,new[]{a,b},null,true);
        Workspace.Merge(meta,homes,null,true);
        Require(Workspace.Merge(meta,homes,null,true).Changes==0,"idempotence");
        Require(config(c).Contains("@sample/local")&&config(c).Contains("example.invalid/mcp")&&config(c).Contains("STEPS_COMMANDS"),"safe MCP and desktop settings");
        foreach(var word in new[]{"test-header","LOCAL_A","private-value","unsafe","test-only","runtime-a","runtime-b","private-command"})
            Require(!config(c).Contains(word),"private field "+word);
        foreach(var name in new[]{@"skills\demo\.env",@"skills\demo\private.key",@"skills\demo\example.json",@"skills\.system\demo\SKILL.md","auth.json"})
            Require(!File.Exists(Path.Combine(c,name)),"private file "+name);
        Require(File.ReadAllText(Path.Combine(c,@"rules\demo.rules"))=="sample rule"&&File.ReadAllText(Path.Combine(c,@"skills\demo\SKILL.md"))=="user skill","skills and rules");
        put(c,"config.toml",config(c).Replace("lab-model","new-model"));
        put(c,@"skills\demo\SKILL.md","edited");File.Delete(Path.Combine(c,@"rules\demo.rules"));
        Workspace.Merge(meta,new[]{c,a,b},null,true);
        Require(config(a).Contains("new-model")&&File.ReadAllText(Path.Combine(b,@"skills\demo\SKILL.md"))=="edited"&&!File.Exists(Path.Combine(a,@"rules\demo.rules")),"reverse sync");
        string withoutTest=System.Text.RegularExpressions.Regex.Replace(config(c),@"(?ms)^\[mcp_servers\.""test""\].*?(?=^\[|\z)","");
        Require(!withoutTest.Contains("@sample/local"),"test fixture");
        put(c,"config.toml",withoutTest);
        Workspace.Merge(meta,new[]{c,a,b},null,true);
        Require(!config(a).Contains("@sample/local")&&!config(b).Contains("@sample/local"),"MCP removal");
        Sidebar.EnsureLocalStore(c);
        Require(Sidebar.Read(c).Count==0,"new profile sidebar");
        Require(File.ReadAllText(Path.Combine(b,"auth.json"))=="private login","login unchanged");
        put(b,"config.toml",keyring+"[oops");
        string prior=config(a);
        try{Workspace.Merge(meta,homes,null,true);throw new Exception("accepted malformed TOML");}catch(ContinuityError){}
        Require(config(a)==prior,"atomic preflight");
        Console.WriteLine("PASS A/B/C, TOML, isolated MCP, user skills/rules, reverse sync, delete, rollback, malformed input");
    }
    [STAThread] static int Main(string[] args){
        if(args.Length==1&&args[0]=="--workspace-test"){
            try{WorkspaceTest();return 0;}
            catch(Exception e){Console.WriteLine(e.GetType().Name+" "+e.Message+" "+e.StackTrace);return 119;}
        }
        if(args.Length==1&&(args[0]=="--workspace-preview"||args[0]=="--workspace-seed"||args[0]=="--workspace-sync")){
            try{
                if(args[0]=="--workspace-sync"&&Official.BusyDesktop())return 116;
                Console.WriteLine(Workspace.Sync(DeskPair.Load(),args[0]!="--workspace-preview",args[0]=="--workspace-seed"));
                return 0;
            }catch(Exception ex){Console.WriteLine(ex.GetType().Name+" "+(ex is ContinuityError?ex.Message:"")+" "+ex.StackTrace);return 117;}
        }
        if(args.Length==2&&args[0]=="--undo-workspace"){
            if(Official.BusyDesktop())return 118;
            Workspace.Restore(DeskPair.Load(),args[1]);return 0;
        }
        if(args.Length==2&&args[0]=="--lab-sidebar"){
            try{
            string temp=Path.GetFullPath(args[1]);
            if(!temp.StartsWith(Path.Combine(Path.GetTempPath(),"SwitchSidebar-"),StringComparison.OrdinalIgnoreCase))return 110;
            string home=Path.Combine(temp,"target"),other=Path.Combine(temp,"source");
            var before=Sidebar.Read(home);
            var first=Sidebar.Sync(home,temp,other,true,Path.Combine(temp,"backup"));
            if(first.Projects!=2||first.Threads!=2||first.After.Count==0||Sidebar.Plan(home,temp,other).After.Count!=0)return 111;
            string db=Path.Combine(home,".codex-global-state.sqlite");
            var after=Sidebar.Read(home);
            var stale=new Dictionary<string,string>(first.After);
            stale["thread-project-assignments"]="stale";
            try{SqlSlice.UpdateSidebar(db,stale,first.Before);return 112;}catch(ContinuityError){}
            if(!Sidebar.Read(home).SequenceEqual(after))return 113;
            SqlSlice.UpdateSidebar(db,first.After,first.Before);
            if(!Sidebar.Read(home).SequenceEqual(before))return 114;
            Sidebar.Sync(home,temp,other,true,Path.Combine(temp,"backup"));
            Console.WriteLine("PASS sidebar idempotence, stale write rollback and restore");return 0;
            }catch(Exception e){Console.WriteLine(e.GetType().Name+" "+e.Message+" "+e.StackTrace);return 115;}
        }
        if(args.Length==2&&args[0]=="--undo-sidebar"){
            try{Sidebar.Restore(args[1]);Console.WriteLine("PASS sidebar restored");return 0;}
            catch(Exception ex){Console.WriteLine(ex.GetType().Name+" "+ex.Message);return 108;}
        }
        if(args.Length==1&&(args[0]=="--sidebar-preview"||args[0]=="--sidebar-bootstrap")){
            try{
                var pair=DeskPair.Load();
                if(pair==null||pair.Paused||pair.Owner==null)return 102;
                string dir=DeskPair.Store(pair.Owner);
                var active=Official.Home(pair.Owner);
                var other=Official.Home(pair.Owner==pair.Primary?pair.Secondary:pair.Primary);
                bool apply=args[0]=="--sidebar-bootstrap";
                if(apply){
                    var desktop=new Official();desktop.Detect(false);
                    if(desktop.Version!=Official.Target||!LocalIndex.Same(active,Environment.GetEnvironmentVariable("CODEX_HOME"))||
                        !LocalIndex.Same(dir,Environment.GetEnvironmentVariable("CODEX_SQLITE_HOME")))return 103;
                    var current=Sidebar.Read(active);
                    if(current.Count!=1||!current.ContainsKey("local-projects")||current["local-projects"]!="{}")return 104;
                }
                foreach(var home in new[]{active,other}){
                    var p=Sidebar.Sync(home,dir,home==active?other:active,apply);
                    Console.WriteLine((home==active?"current":"other")+" projects="+p.Projects+" threads="+p.Threads+" fields="+String.Join(",",p.After.Keys));
                }
                return 0;
            }catch(Exception ex){Console.WriteLine(ex.GetType().Name+" "+ex.Message+" "+ex.StackTrace);return 105;}
        }
        if(args.Length==1&&args[0]=="--preflight"){
            var pair=DeskPair.Load();
            if(pair==null||pair.Owner!=null)return 98;
            string stage=DeskPair.SafeDirectory(Path.Combine(DeskPair.Root,"preview-"+Guid.NewGuid().ToString("N")));
            try{
                var cli=new Official();cli.Detect();
                string a=Official.Home(pair.Primary),b=Official.Home(pair.Secondary);
                DeskHistory.CheckPair(a,b,pair.Since,true);
                int n=DeskHistory.Snapshot(a,stage,new[]{a},null,pair.Since,false,"openai",true);
                Console.WriteLine("PASS filtered records="+n+" groups="+LocalIndex.Read(stage,LocalIndex.State,"SELECT id FROM projects").Count);
                cli.VerifyStore(pair.Secondary,stage);
                Console.WriteLine("PASS destination app-server matched project IDs, latest thread path and project; no desktop switch");
                var records=LocalIndex.Read(stage,LocalIndex.State,"SELECT id,rollout_path FROM threads WHERE source='vscode' AND archived=0 ORDER BY updated_at DESC");
                var parts=new LocalChat{Id=records[0][0],FilePath=records[0][1]}.Parts();
                {
                    var expected=parts.SelectMany(id=>LocalIndex.Read(stage,LocalIndex.History,"SELECT turn_id,status FROM thread_turns WHERE thread_id="+SqlSlice.Quote(id)+" ORDER BY rollout_ordinal")).ToArray();
                    string[] origin=null;
                    foreach(var user in new[]{pair.Primary,pair.Secondary,pair.Primary}){
                        var keys=cli.TurnKeys(user,stage,records[0][0]);
                        if(origin==null)origin=keys;
                        Console.WriteLine("app-server "+(user==pair.Primary?"A":"B")+" turns="+keys.Length+" DB="+expected.Length+" same order="+keys.SequenceEqual(origin)+" not listed="+String.Join(",",expected.Where(x=>!keys.Contains(x[0])).Select(x=>x[1]))+" extra="+keys.Except(expected.Select(x=>x[0])).Count());
                        if(keys.Length==0||!keys.SequenceEqual(origin))return 100;
                    }
                }
                return 0;
            }catch(Exception ex){Console.WriteLine(ex.GetType().Name+" "+(ex is ContinuityError?ex.Message:"")+" "+ex.StackTrace);return 99;}
            finally{
                foreach(string f in Directory.GetFiles(stage))File.Delete(f);
                if(!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage,false);
            }
        }
        if(args.Length==4&&args[0]=="--lab-snapshot"){
            var root=Path.GetFullPath(args[1]);
            if(!root.StartsWith(Path.Combine(Path.GetTempPath(),"SwitchLab-"),StringComparison.OrdinalIgnoreCase)||
                !new[]{"A","B","C"}.Contains(args[2])||!new[]{"B","C","D"}.Contains(args[3])||args[2]==args[3])return 95;
            try{
                string dst=Path.Combine(root,args[3]),library=Path.Combine(root,"library");
                if(Directory.Exists(dst))return 96;
                string stage=Directory.CreateDirectory(Path.Combine(root,"stage-"+Guid.NewGuid().ToString("N"))).FullName;
                var sources=new[]{"A","library","B","C"}.Select(d=>Path.Combine(root,d)).ToArray();
                int n=DeskHistory.Snapshot(Path.Combine(root,args[2]),stage,sources,library,1,args[2]=="A","lab");
                DeskHistory.Install(stage,dst);
                // Exercise the same replacement path used when returning to
                // an account with an existing private index.
                foreach(var f in DeskHistory.Files)File.Copy(Path.Combine(dst,f),Path.Combine(stage,f));
                DeskHistory.Install(stage,dst);
                foreach(var f in DeskHistory.Files)if(!File.Exists(Path.Combine(dst,f+".previous")))return 101;
                Console.WriteLine("PASS snapshot records="+n);return 0;
            }catch(Exception ex){Console.WriteLine(ex);return 97;}
        }
        if(args.Length==2&&args[0]=="--viewer-test"){
            var c=new LocalChat{Id="00000000-0000-0000-0000-000000000001",Home=args[1],FilePath="rollout-00000000-0000-0000-0000-000000000001_00000000-0000-0000-0000-000000000002.jsonl"};
            string s=c.Transcript();
            if(c.Parts().Length!=2||!s.Contains("test-user")||!s.Contains("test-answer")||s.Contains("test-tool")||s.IndexOf("test-answer")<s.IndexOf("test-user"))return 87;
            Console.WriteLine("PASS offline reader, both segments, excludes tools");return 0;
        }
        if(args.Length==1&&args[0]=="--history-test"){
            var x=Path.GetTempFileName();var y=Path.GetTempFileName();
            try{
                string sample=Path.Combine(Path.GetPathRoot(x),"ExampleFolder");
                if(!LocalIndex.Same(@"\\?\"+sample+@"\",sample.ToLowerInvariant())||LocalIndex.Same(sample,Path.Combine(sample,"Child")))return 80;
                if(LocalIndex.CompareFiles(null,y)!="缺少本地记录")return 81;
                File.WriteAllText(x,new string('a',65537));File.Copy(x,y,true);
                if(LocalIndex.CompareFiles(x,y)!="记录一致")return 82;
                File.AppendAllText(x,"x");
                if(LocalIndex.CompareFiles(x,y)!="目标记录较短"||LocalIndex.CompareFiles(y,x)!="目标含后续内容")return 83;
                File.AppendAllText(y,"y");
                if(LocalIndex.CompareFiles(x,y)!="记录已分叉")return 84;
                Console.WriteLine("PASS exact paths, missing, equal, prefix, extended, divergent");return 0;
            }finally{File.Delete(x);File.Delete(y);}
        }
        if(args.Length==2&&args[0]=="--check-groups"){
            try{
                var account=Vault.Load().Accounts.Find(x=>x.Profile==args[1]);
                if(account==null)return 85;
                var client=new Official();client.Detect();client.Verify(account);
                Console.WriteLine(client.CheckGroups(account.Profile));
                var targets=LocalIndex.Chats(account.Profile);
                var groups=new Dictionary<string,int>();
                foreach(var chat in LocalIndex.Chats(null)){
                    var other=targets.Find(x=>x.Id==chat.Id);
                    if(chat.FilePath==null||chat.Archived&&other==null)continue;
                    string status=LocalIndex.Compare(chat,other);
                    if(!groups.ContainsKey(status))groups[status]=0;
                    groups[status]++;
                }
                foreach(var kv in groups)Console.WriteLine(kv.Key+"="+kv.Value);
                return 0;
            }catch(Exception ex){Console.WriteLine(ex.GetType().Name+" "+ex.StackTrace);return 86;}
        }
        if(args.Length>=2&&args[0]=="--projects"){
            try{
                var account=Vault.Load().Accounts.Find(x=>x.Profile==args[1]);
                if(account==null)return 85;
                var client=new Official();client.Detect();
                if(args.Length==4&&args[2]=="--apply")Console.WriteLine(client.ApplyProjects(account,args[3]));
                var plan=client.PlanProjects(account);
                foreach(var g in plan.Groups)Console.WriteLine(g.Folder+" existing="+(g.Existing!=null)+" threads="+g.Threads.Length);
                Console.WriteLine("groups="+plan.Groups.Count+" stamp="+plan.Stamp());
                return 0;
            }catch(Exception ex){Console.WriteLine(ex.GetType().Name+" "+ex.StackTrace);return 86;}
        }
        if(args.Length==1&&args[0]=="--quit-inspect"){
            var h=Official.DesktopWindow();
            bool ok=h.ToInt64()>0&&Official.QuitMenu(h,true,System.Threading.CancellationToken.None);
            Console.WriteLine("Unique File > Quit detected="+ok+" (inspection only)");
            return ok?0:75;
        }
        if(args.Length==1&&args[0]=="--exit-test"){
            var bg=Official.BackgroundOnly;
            var none=IntPtr.Zero;
            var one=new IntPtr(123);
            if(!Official.IsQuit("退出 ChatGPT Ctrl+Q")||!Official.IsQuit("Quit Codex\tCtrl+Q")||Official.IsQuit("退出登录")||Official.IsQuit("关闭 Ctrl+W"))return 70;
            if(Official.Classify(true,new List<IntPtr>())!=bg||Official.Classify(false,new List<IntPtr>())!=none||Official.Classify(true,new List<IntPtr>{one,one})!=Official.Multiple)return 71;
            var q=new Queue<IntPtr>(new[]{one,bg,none,bg,none,none});
            if(Official.AwaitExit(q.Dequeue,x=>{},x=>{},false)!="gone"||q.Count!=0)return 72;
            if(Official.AwaitExit(()=>bg,x=>{},x=>{},true)!="tray_timeout"||Official.AwaitExit(()=>one,x=>{},x=>{},true)!="restored")return 73;
            if(Official.AwaitExit(()=>Official.Multiple,x=>{},x=>{},false)!="multiple")return 74;
            Console.WriteLine("PASS quit menu, tray, multiple, restored, timeout, stable exit");return 0;
        }
        if(args.Length==1&&args[0]=="--environment"){
            var temp=Path.Combine(Path.GetTempPath(),"switch-"+Guid.NewGuid().ToString("N")+".toml");
            try{
                File.WriteAllText(temp,SharedSettings.Render(null));
                SharedSettings.Update(temp,null,"low");
                SharedSettings.Update(temp,"low","high");
                if(!SharedSettings.Matches(File.ReadAllText(temp),"high"))return 61;
                SharedSettings.Update(temp,"high",null);
                string custom=SharedSettings.Render(null)+"# private";
                File.WriteAllText(temp,custom);
                try{SharedSettings.Update(temp,null,"low");return 62;}catch(InvalidDataException){}
                if(File.ReadAllText(temp)!=custom)return 63;
                var checkpoint=new Vault{Phase="checking",Previous="a",Destination="b"};
                checkpoint.Projects.Add(new Reference{Id="old"});checkpoint.Projects[0].Pins.Add("new");
                var copy=Vault.Open(checkpoint.Seal());
                if(copy.Phase!="checking"||copy.Previous!="a"||copy.Projects[0].Pins[0]!="new")return 64;
                Console.WriteLine("PASS preference changes, reset, conflict preservation, encrypted checkpoint and pins");
                return 0;
            }finally{File.Delete(temp);}
        }
        if(args.Length==1&&args[0]=="--guard"){
            var h=Official.DesktopWindow();
            var reason=Official.Guard(h);
            Console.WriteLine("window="+(h.ToInt64()>0)+" guard="+(reason??"clear"));
            return h.ToInt64()>0?0:1;
        }
        if(args.Length==1&&args[0]=="--menu-test"){
            if(!Official.IsWorkspaceEntry("One Two Plus")||!Official.IsWorkspaceEntry("Example Team Business")||Official.IsWorkspaceEntry("帮助"))return 40;
            if(!Official.MayPrompt("flat_header")||Official.MayPrompt("ambiguous")||Official.MayPrompt("window"))return 41;
            var account=Official.ParseMenu("Example Team Business",new[]{"name+123@example.invalid","Example Team","个人账户"});
            if(account==null||account.Email!="name+123@example.invalid"||account.Workspace!="Example Team")return 42;
            if(Official.ParseMenu("Demo Plus",new[]{"Demo Plus"})!=null||Official.ParseMenu("Demo",new[]{"a@example.invalid","b@example.invalid"})!=null)return 43;
            Console.WriteLine("PASS flat header, workspace, hidden, ambiguous, guard policy");return 0;
        }
        if(args.Length==1&&args[0]=="--storage"){
            var legacy=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Vault>("{\"Accounts\":[],\"Projects\":[]}");
            if(legacy.Pending==null)return 22;
            var path=Path.Combine(Path.GetTempPath(),"test-profile-"+Guid.NewGuid().ToString("N")+".dat");
            var testVault=new Vault();string key=Guid.NewGuid().ToString("N");
            testVault.Accounts.Add(new Account{Email="test@example.invalid",Profile=key,Plan="plus",Workspace=""});
            testVault.SaveTo(path);var restored=Vault.Open(File.ReadAllBytes(path));
            if(restored.Accounts[0].Profile!=key)return 23;
            Console.WriteLine("PASS old index migration, DPAPI profile mapping roundtrip");return 0;
        }
        if(args.Length==1&&args[0]=="--desktop-read"){
            var h=Official.DesktopWindow();
            var a=Official.InspectDesktop(h);
            var rows=Vault.Load().Accounts.FindAll(x=>!String.IsNullOrEmpty(x.Profile));
            Console.WriteLine("stage="+Official.IdentityReason+" read="+(a!=null)+" profiles="+rows.Count+" matches="+rows.FindAll(x=>Official.CompareDesktop(x,a)=="verified").Count);
            return a==null&&!Official.MayPrompt(Official.IdentityReason)?1:0;
        }
        var api=new Official();api.Detect();
        if(args.Length==1&&(args[0]=="--verify-pair"||args[0]=="--verify-all")){
            var all=Vault.Load().Accounts.Where(x=>!String.IsNullOrEmpty(x.Profile)).ToList();
            if(all.Count==0||all.Select(a=>a.Profile).Distinct().Count()!=all.Count)return 51;
            foreach(int i in Enumerable.Range(0,all.Count).Concat(new[]{0})){
                api.Verify(all[i]);
                Console.WriteLine("PASS official profile "+(i+1)+" matched");
            }
            return 0;
        }
        if(args.Length==1&&args[0]=="--review"){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            api.Detect();Console.WriteLine("Cached detection ms="+timer.ElapsedMilliseconds);
            var h=Official.DesktopWindow();
            var guard=Official.Guard(h);
            Console.WriteLine("Window="+(h.ToInt64()>0)+" blocked="+(guard!=null)+" task="+(guard!=null&&guard.Contains("任务")));
            var accounts=Vault.Load().Accounts.FindAll(a=>!String.IsNullOrEmpty(a.Profile));
            Console.WriteLine("Persistent registrations="+accounts.Count);
            foreach(var a in accounts){
                var check=api.Verify(a);Console.WriteLine("Fresh process account matches="+a.Matches(check));
            }
            var first=new Account{Email="one@example.invalid",Workspace="Team"};
            if(Official.CompareDesktop(first,null)!="unknown"||Official.CompareDesktop(first,first)!="verified"||Official.CompareDesktop(first,new Account{Email=first.Email})!="email_only"||Official.CompareDesktop(first,new Account{Email="two@example.invalid",Workspace="Team"})!="mismatch"||Official.CompareDesktop(first,new Account{Email=first.Email,Workspace="Other"})!="mismatch")return 21;
            Console.WriteLine("PASS desktop match rules");return 0;
        }

        if(args.Length==1&&args[0]=="--profiles"){
            string a=Guid.NewGuid().ToString("N"), b=Guid.NewGuid().ToString("N");
            Official.Home(a,true);Official.Home(b,true);
            try{Official.Home("../invalid");return 8;}catch(InvalidDataException){}
            var sa=api.ProfileInfo(a,true);var sb=api.ProfileInfo(b,true);
            foreach(var k in new[]{"CODEX_HOME","CODEX_SQLITE_HOME","CODEX_ELECTRON_USER_DATA_PATH"}){
                if(sa.EnvironmentVariables[k]==sb.EnvironmentVariables[k])return 9;
            }
            Console.WriteLine("PASS distinct profile directories and desktop arguments");
            if(api.Restore(a)!=null||api.Restore(b)!=null||api.Restore(a)!=null)return 10;
            Console.WriteLine("PASS new keyring profiles A/B/A do not inherit default login");
            var cts=new System.Threading.CancellationTokenSource();
            bool ok=false;
            try{api.WebLogin(url=>{ok=Official.Trusted(url);cts.Cancel();},s=>{},cts.Token,a);return 11;}
            catch(OperationCanceledException){if(!ok)return 12;}
            if(api.Restore(a)!=null||api.Restore(b)!=null)return 13;
            Console.WriteLine("PASS keyring login URL and cancellation; no real sign-in");
            if(Official.BusyDesktop()&&api.StartDesktop(new Account{Profile=a}).Contains("退出"))Console.WriteLine("PASS desktop launch blocked while busy");
            else return 14;
            return 0;
        }

        if(args.Length==1 && args[0]=="--login-check"){
            var cts=new System.Threading.CancellationTokenSource();
            bool received=false;
            if(Official.Trusted("https://auth.openai.com.invalid/")||Official.Trusted("http://auth.openai.com/"))return 2;
            try{api.Authorize(Guid.NewGuid().ToString("N"),url=>{received=Official.Trusted(url);cts.Cancel();},text=>{},cts.Token);return 3;}
            catch(OperationCanceledException){if(!received)return 4;Console.WriteLine("PASS official URL received, canceled before browser launch");}
            var f=Path.Combine(Path.GetTempPath(),"CodexSwitcherTest-"+Guid.NewGuid().ToString("N")+".dat");
            var v1=new Vault();v1.Accounts.Add(new Account{Email="test@example.invalid",Workspace="示例",Plan="plus"});v1.SaveTo(f);
            var v2=Vault.Open(File.ReadAllBytes(f));if(v2.Accounts.Count!=1||v2.Accounts[0].Plan!="plus")return 5;
            v2.Accounts.Add(new Account{Email="test2@example.invalid",Workspace="示例2"});v2.SaveTo(f);
            if(Vault.Open(File.ReadAllBytes(f)).Accounts.Count!=2)return 6;
            Console.WriteLine("PASS encrypted file create, reload, replace, reload two records");
            return 0;
        }
        Console.WriteLine("MSIX "+api.Version+" signed CLI "+File.Exists(api.Exe));
        try{Console.WriteLine(api.Native(false));}catch(Exception e){Console.WriteLine("UIA "+e.GetType().Name);}
        try{var a=api.Read();Console.WriteLine("ChatGPT with email: "+(a!=null)+" workspace present: "+(a!=null&&a.Workspace!=""));}catch(Exception e){Console.WriteLine("Account "+e.GetType().Name);}
        try{var t=api.Threads(Directory.GetParent(Environment.CurrentDirectory).FullName);Console.WriteLine("Local thread references: "+t.Count);}catch(Exception e){Console.WriteLine("Threads "+e.GetType().Name);}
        var v=new Vault();v.Accounts.Add(new Account{Email="demo@example.invalid",Workspace="示例"});
        var bytes=v.Seal();
        if(Encoding.UTF8.GetString(bytes).Contains("demo@example.invalid")||!v.Accounts[0].Matches(Vault.Open(bytes).Accounts[0])||v.Accounts[0].Matches(new Account{Email="demo@example.invalid",Workspace="其他"}))return 1;
        bytes[bytes.Length-2]^=1;
        try{Vault.Open(bytes);return 1;}catch(System.Security.Cryptography.CryptographicException){}
        Console.WriteLine("PASS DPAPI roundtrip, tamper rejection, workspace difference");return 0;
    }
}
