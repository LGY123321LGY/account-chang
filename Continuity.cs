using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal sealed class ContinuityError:IOException {
    internal ContinuityError(string text):base(text){}
}

// Never execute SQL writes on the source. Materialize and filter a private
// in-memory snapshot before creating either of the new on-disk databases.
internal static partial class SqlSlice {
    const string Lib="winsqlite3.dll";
    [DllImport(Lib)] static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Lib)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib)] static extern IntPtr sqlite3_backup_init(IntPtr dst,byte[] destName,IntPtr src,byte[] srcName);
    [DllImport(Lib)] static extern int sqlite3_backup_step(IntPtr backup,int pages);
    [DllImport(Lib)] static extern int sqlite3_backup_finish(IntPtr backup);
    [DllImport(Lib)] static extern int sqlite3_exec(IntPtr db,byte[] statement,IntPtr cb,IntPtr data,IntPtr error);
    static byte[] Utf(string text){return Encoding.UTF8.GetBytes(text+"\0");}
    static IntPtr Open(string path,int flags){
        IntPtr db;
        if(sqlite3_open_v2(Utf(path),out db,flags,IntPtr.Zero)==0)return db;
        if(db!=IntPtr.Zero)sqlite3_close(db);
        throw new ContinuityError("数据库无法打开。请检查磁盘空间与访问权限。");
    }
    static void Backup(IntPtr src,IntPtr dst){
        var b=sqlite3_backup_init(dst,Utf("main"),src,Utf("main"));
        if(b==IntPtr.Zero)throw new ContinuityError("无法创建对话快照。");
        int rc=sqlite3_backup_step(b,-1);
        if(sqlite3_backup_finish(b)!=0||rc!=101)throw new ContinuityError("对话数据库忙或空间不足。请稍后重试。");
    }
    static void Exec(IntPtr db,string sql){
        int rc=sqlite3_exec(db,Utf(sql),IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(rc!=0)throw new ContinuityError("对话库结构不兼容，已停止。SQLite "+rc);
    }
    internal static string Quote(string s){return "'"+s.Replace("'","''")+"'";}
    internal static void CloseWal(string path){
        if(!File.Exists(path)||!File.Exists(path+"-wal")&&!File.Exists(path+"-shm"))return;
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None)){}
        var handle=Open(path,2);
        try{Exec(handle,"PRAGMA wal_checkpoint(TRUNCATE); PRAGMA journal_mode=DELETE;");}
        finally{sqlite3_close(handle);}
    }
    internal static void Copy(string source,string dest,string sql){
        if(File.Exists(dest)||(File.GetAttributes(source)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        var ram=Open(":memory:",6);
        try{
            var src=Open(source,1);
            try{Backup(src,ram);}finally{sqlite3_close(src);}
            Exec(ram,"PRAGMA trusted_schema=OFF; PRAGMA temp_store=MEMORY; PRAGMA secure_delete=ON; PRAGMA foreign_keys=OFF; BEGIN; "+sql+" COMMIT; VACUUM;");
            var dst=Open(dest,6);
            try{Backup(ram,dst);Exec(dst,"PRAGMA journal_mode=DELETE;");}finally{sqlite3_close(dst);}
        }finally{sqlite3_close(ram);}
    }
}

// Keep Primary and Secondary for reading 0.9 manifests. Active membership
// always comes from the registered profiles, never from directory discovery.
internal sealed class DeskPair {
    public string Primary,Secondary,Owner,Library;
    public long Since;
    public bool Paused=false;
    public List<string> Sources=new List<string>();
    internal List<string> Members=new List<string>();
    internal bool Contains(string id){return !String.IsNullOrEmpty(id)&&Members.Contains(id);}
    internal static List<string> Registered(Vault vault){
        return vault.Accounts.Select(a=>a.Profile).Where(x=>!String.IsNullOrEmpty(x)).Distinct().ToList();
    }
    internal void SetMembers(Vault vault){
        Members=Registered(vault);
        Sources=Sources.Concat(new[]{Primary,Secondary,Owner}).Where(x=>x!=null).Distinct().ToList();
        foreach(var id in Sources.Concat(Members))Store(id);
    }
    internal static readonly string Root=Path.Combine(Vault.Root,"Continuity090");
    static readonly string FileName=Path.Combine(Root,"pair.dat");
    internal static string SafeDirectory(string path){
        Directory.CreateDirectory(path);
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        return path;
    }
    internal static string Store(string id){
        Guid g;if(!Guid.TryParseExact(id,"N",out g))throw new InvalidDataException();
        return Path.Combine(Root,g.ToString("N"));
    }
    internal static DeskPair Load(){
        var vault=Vault.Load();
        if(!File.Exists(FileName)){
            var ids=Registered(vault);
            if(ids.Count==0)return null;
            string primary=ids.FirstOrDefault(x=>LocalIndex.Same(Official.Home(x),Environment.GetEnvironmentVariable("CODEX_HOME")))??ids[0];
            var fresh=new DeskPair{Primary=primary,Secondary=ids.FirstOrDefault(x=>x!=primary),
                Since=(long)(DateTime.Today.AddDays(-6).ToUniversalTime()-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds};
            fresh.SetMembers(vault);
            return fresh;
        }
        SafeDirectory(Root);
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(FileName),null,DataProtectionScope.CurrentUser);
        var p=new JavaScriptSerializer().Deserialize<DeskPair>(Encoding.UTF8.GetString(bytes));
        if(p==null||p.Primary==null||p.Since<=0)throw new InvalidDataException();
        p.SetMembers(vault);
        if(p.Owner!=null)Guid.ParseExact(p.Library,"N");
        return p;
    }
    internal void Save(){
        SafeDirectory(Root);
        byte[] data=ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this)),null,DataProtectionScope.CurrentUser);
        string path=FileName+"."+Guid.NewGuid().ToString("N");
        using(var s=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){s.Write(data,0,data.Length);s.Flush(true);}
        if(File.Exists(FileName))File.Replace(path,FileName,FileName+".previous");else File.Move(path,FileName);
    }
}

internal static class DeskHistory {
    const string State=LocalIndex.State,History=LocalIndex.History;
    internal static readonly string[] Files={State,History};
    static readonly string[] StateTables={"_sqlx_migrations","sqlite_sequence","threads","projects","project_roots","project_idempotency_keys","thread_sections","thread_attachments","thread_dynamic_tools","thread_read_receipts","thread_spawn_edges","session_model_ids","backfill_state","rollout_migration_state","remote_control_enrollments","external_agent_config_imports","guardian_review_feedback","rollout_migration_skipped_rollouts"};
    static readonly string[] HistoryTables={"_sqlx_migrations","thread_turns","thread_items","thread_history_projection_state","thread_realtime_items"};
    static List<string[]> Rows(string home,long since,string provider="openai"){
        return LocalIndex.Read(home,State,"SELECT id,rollout_path FROM threads WHERE model_provider="+SqlSlice.Quote(provider)+" AND updated_at>="+since+" ORDER BY id");
    }
    static string CheckedFile(string path,string id,IEnumerable<string> allowed){
        string normal=LocalIndex.Normal(path);
        if(!allowed.Any(x=>LocalIndex.SessionFile(x,normal,id)))
            throw new ContinuityError("对话 "+id.Substring(0,8)+" 缺少本地文件或路径不受信任，原记录已保留。");
        return normal;
    }
    internal static void CheckPair(string primary,string secondary,long since,bool preview=false){
        var main=Rows(primary,since).ToDictionary(x=>x[0]);
        if(main.Count==0)throw new ContinuityError("来源中没有近期 OpenAI 本地记录。");
        foreach(var row in Rows(secondary,since)){
            string[] src;string id=Guid.Parse(row[0]).ToString("D");
            if(!main.TryGetValue(id,out src))throw new ContinuityError("另一账号有独有对话 "+id.Substring(0,8)+"，为防止遗漏，未启用共享。");
            var a=CheckedFile(row[1],id,new[]{secondary});
            var b=CheckedFile(src[1],id,new[]{primary});
            string result=LocalIndex.CompareFiles(a,b,preview);
            if(result!="记录一致"&&result!="目标含后续内容")throw new ContinuityError("对话 "+id.Substring(0,8)+" 两侧记录分叉或来源较短，已保留两份。");
        }
    }
    static void CheckTables(string dir,string file,string[] tables){
        var actual=LocalIndex.Read(dir,file,"SELECT name FROM sqlite_master WHERE type='table'").Select(x=>x[0]);
        if(actual.Except(tables).Any())throw new ContinuityError("发现未适配的数据表，请先更新助手。");
    }
    static string CopyPart(string source,string root,string library){
        string relative=source.Substring(root.Length+1);
        string path=Path.Combine(library,relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if(!File.Exists(path))File.Copy(source,path,false);
        if(LocalIndex.CompareFiles(source,path)!="记录一致")throw new ContinuityError("复制期间对话发生变化，已停止。");
        return path;
    }
    internal static int Snapshot(string from,string stage,string[] permitted,string library,long since,bool initial,string provider="openai",bool preview=false){
        CheckTables(from,State,StateTables);CheckTables(from,History,HistoryTables);
        var rows=Rows(from,since,provider);
        if(rows.Count==0)throw new ContinuityError("没有可共享的近期记录，已停止。");
        var state=new StringBuilder("DELETE FROM threads WHERE model_provider<>"+SqlSlice.Quote(provider)+" OR updated_at<"+since+"; ");
        state.Append("DELETE FROM remote_control_enrollments; DELETE FROM external_agent_config_imports; DELETE FROM guardian_review_feedback; DELETE FROM rollout_migration_skipped_rollouts; ");
        state.Append("DELETE FROM thread_spawn_edges WHERE parent_thread_id NOT IN (SELECT id FROM threads) OR child_thread_id NOT IN (SELECT id FROM threads); ");
        foreach(string t in new[]{"thread_attachments","thread_dynamic_tools","thread_read_receipts"})
            state.Append("DELETE FROM "+t+" WHERE thread_id NOT IN (SELECT id FROM threads); ");
        var ids=new HashSet<string>();
        foreach(var r in rows){
            string id=Guid.ParseExact(r[0],"D").ToString("D");
            string file=CheckedFile(r[1],id,permitted);
            var parts=new LocalChat{Id=id,FilePath=file}.Parts();
            foreach(string part in parts)ids.Add(part);
            if(!initial)continue;
            var copied=CopyPart(file,from,library);
            if(parts.Length>1){
                var dir=Path.GetDirectoryName(file);
                foreach(var other in Directory.GetFiles(dir,"rollout-*-"+id+".jsonl"))
                    CopyPart(CheckedFile(other,id,new[]{from}),from,library);
            }
            state.Append("UPDATE threads SET rollout_path="+SqlSlice.Quote(copied)+" WHERE id="+SqlSlice.Quote(id)+"; ");
        }
        string keep="("+String.Join(",",ids.Select(SqlSlice.Quote))+")";
        state.Append("DELETE FROM session_model_ids WHERE session_id NOT IN "+keep+"; ");
        var history=new StringBuilder();
        foreach(string t in HistoryTables.Skip(1))history.Append("DELETE FROM "+t+" WHERE thread_id NOT IN "+keep+"; ");
        if(!preview&&LocalIndex.Read(from,History,"SELECT 1 FROM thread_turns WHERE thread_id IN "+keep+" AND status IN ('inProgress','in_progress') LIMIT 1").Count>0)
            throw new ContinuityError("检测到尚未结束的对话，已暂停切换。");
        SqlSlice.Copy(Path.Combine(from,State),Path.Combine(stage,State),state.ToString());
        SqlSlice.Copy(Path.Combine(from,History),Path.Combine(stage,History),history.ToString());
        foreach(string file in Files){
            if(LocalIndex.Read(stage,file,"PRAGMA quick_check").Single()[0]!="ok"||LocalIndex.Read(stage,file,"PRAGMA foreign_key_check").Count!=0)
                throw new ContinuityError("本地索引检查失败。");
        }
        if(!Rows(stage,since,provider).Select(x=>x[0]).SequenceEqual(rows.Select(x=>x[0])))throw new ContinuityError("线程编号核对失败。");
        foreach(string t in HistoryTables.Skip(1)){
            string query="SELECT thread_id,count(*) FROM "+t+" WHERE thread_id IN "+keep+" GROUP BY thread_id ORDER BY thread_id";
            if(!LocalIndex.Read(from,History,query).Select(x=>x[0]+":"+x[1]).SequenceEqual(LocalIndex.Read(stage,History,query).Select(x=>x[0]+":"+x[1])))
                throw new ContinuityError("对话明细数量核对失败。");
        }
        return rows.Count;
    }
    internal static void Install(string stage,string target){
        // Only the inactive profile's 0.9 index may be replaced. Keep its
        // previous pair and never change the authoritative source on failure.
        DeskPair.SafeDirectory(target);
        foreach(string file in Files){
            var dst=Path.Combine(target,file);
            SqlSlice.CloseWal(dst);
            foreach(string suffix in new[]{"-wal","-shm","-journal"})
                if(File.Exists(dst+suffix))throw new ContinuityError("目标索引尚未关闭，保留原配置。请完成退出后重试。");
            if(File.Exists(dst)&&(File.GetAttributes(dst)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        }
        foreach(string file in Files){
            string dst=Path.Combine(target,file),src=Path.Combine(stage,file);
            if(File.Exists(dst))File.Replace(src,dst,dst+".previous");else File.Move(src,dst);
        }
    }
}

partial class Official {
    internal string[] TurnKeys(string profile,string dir,string threadId){
        var keys=new List<string>();
        var seen=new HashSet<string>();
        string cursor=null;
        do{
            var response=Query("thread/turns/list",new{threadId=threadId,itemsView="notLoaded",sortDirection="asc",limit=100,cursor=cursor},profile,dir);
            foreach(Map turn in (System.Collections.IEnumerable)response["data"])keys.Add((string)turn["id"]);
            cursor=Get(response,"nextCursor") as string;
            if(cursor!=null&&!seen.Add(cursor))throw new InvalidDataException();
        }while(cursor!=null);
        return keys.ToArray();
    }
    static void WaitIdle(CancellationToken token){
        for(int i=0;i<30&&BusyDesktop();i++){token.ThrowIfCancellationRequested();Thread.Sleep(300);}
        if(BusyDesktop())throw new ContinuityError("仍有 Codex、ChatGPT 或 CLI 进程，请等任务结束并正常退出后重试。");
    }
    internal void VerifyStore(string profile,string dir){
        var local=LocalIndex.Read(dir,LocalIndex.State,"SELECT id FROM projects");
        var seen=new HashSet<string>();string cursor=null;
        do{
            var reply=Query("project/list",new{limit=100,cursor=cursor},profile,dir);
            foreach(Map p in (System.Collections.IEnumerable)reply["data"])
                if(!seen.Add((string)p["id"]))throw new ContinuityError("项目分页异常。");
            cursor=Get(reply,"nextCursor") as string;
        }while(cursor!=null);
        if(!seen.SetEquals(local.Select(x=>x[0])))throw new ContinuityError("官方进程返回的项目与本地索引不同，已停止。");
        var sample=LocalIndex.Read(dir,LocalIndex.State,"SELECT id,project_id,rollout_path FROM threads WHERE archived=0 AND source IN ('cli','vscode','appServer') AND preview<>'' AND attached_thread_parent_id IS NULL ORDER BY updated_at DESC LIMIT 1");
        if(sample.Count>0){
            var row=sample[0];
            var result=Query("thread/list",new{includedThreadIds=new[]{row[0]},useStateDbOnly=true,archived=false},profile,dir);
            if(!((System.Collections.IEnumerable)result["data"]).Cast<Map>().Any(x=>Object.Equals(Get(x,"id"),row[0])&&
                Object.Equals(Get(x,"projectId"),row[1])&&LocalIndex.Same(Get(x,"path") as string,row[2])))
                throw new ContinuityError("官方进程未读回相同的近期线程和分组，已阻止启动。");
            var expected=new LocalChat{Id=row[0],FilePath=row[2]}.Parts().SelectMany(part=>
                LocalIndex.Read(dir,LocalIndex.History,"SELECT turn_id FROM thread_turns WHERE thread_id="+SqlSlice.Quote(part)+" AND status='completed' ORDER BY rollout_ordinal"))
                .Select(x=>x[0]).ToArray();
            if(expected.Length>0){
                var ids=new HashSet<string>(expected);
                if(!TurnKeys(profile,dir,row[0]).Where(ids.Contains).SequenceEqual(expected))
                    throw new ContinuityError("官方进程未读回原对话全部已完成轮次，已暂停切换。");
            }
        }
    }
    internal void PrepareDesktop(ProcessStartInfo start,string id,Action<string> progress,CancellationToken token){
        var pair=DeskPair.Load();
        if(pair==null||pair.Paused||!pair.Contains(id))return;
        progress("正在等待本地对话写入完成…");
        WaitIdle(token);
        var target=DeskPair.Store(id);
        string a=Home(pair.Primary);
        progress("正在同步通用配置、用户技能、规则和 MCP…");
        var env=Workspace.Sync(pair,true);
        Events.Write("environment.synced."+env.Profiles+"."+env.Changes+".skipped."+env.Skipped);
        token.ThrowIfCancellationRequested();
        bool first=pair.Owner==null;
        if(first){
            progress("比对两份近期记录，检查是否存在分叉…");
            if(!File.Exists(Path.Combine(a,LocalIndex.History))||
               LocalIndex.Read(a,LocalIndex.State,"SELECT 1 FROM threads WHERE model_provider='openai' AND updated_at>="+pair.Since+" LIMIT 1").Count==0){
                if(id!=pair.Primary)pair.Primary=id;
                pair.Save();
                return;
            }
            foreach(var member in pair.Members.Where(x=>x!=pair.Primary)){
                var candidate=Home(member);
                if(File.Exists(Path.Combine(candidate,LocalIndex.State)))DeskHistory.CheckPair(a,candidate,pair.Since);
            }
            pair.Library=Guid.NewGuid().ToString("N");
        }
        string library=Path.Combine(DeskPair.Root,"library-"+pair.Library);
        string from=first?a:DeskPair.Store(pair.Owner);
        if(pair.Owner!=id){
            var stage=DeskPair.SafeDirectory(Path.Combine(DeskPair.Root,"stage-"+Guid.NewGuid().ToString("N")));
            if(first)DeskPair.SafeDirectory(library);
            progress(first?"正在保留原分组和最近七天的 OpenAI 对话…":"正在核对项目、历史轮次和最新回复…");
            token.ThrowIfCancellationRequested();
            var permitted=pair.Sources.Union(pair.Members).Select(x=>Home(x)).Concat(new[]{library}).ToArray();
            int n=DeskHistory.Snapshot(from,stage,permitted,library,pair.Since,first);
            token.ThrowIfCancellationRequested();
            WaitIdle(token);
            DeskHistory.Install(stage,target);
            Directory.Delete(stage,false);
            Events.Write("continuity.staged."+n);
        }
        progress("用官方进程核对项目列表和最近的原对话…");
        token.ThrowIfCancellationRequested();
        VerifyStore(id,target);
        WaitIdle(token);
        token.ThrowIfCancellationRequested();
        progress("核对桌面侧栏项目和本地对话分组…");
        string other=Home(pair.Owner??pair.Primary);
        Sidebar.EnsureLocalStore(Home(id));
        if(!File.Exists(Path.Combine(other,".codex-global-state.sqlite")))other=Home(id);
        var status=Sidebar.Sync(Home(id),target,other,true);
        Events.Write("sidebar.verified."+status.Projects+"."+status.Threads);
        WaitIdle(token);
        if(pair.Owner!=id){
            pair.Owner=id;
            if(!pair.Sources.Contains(id))pair.Sources.Add(id);
            pair.Save();
        }
        start.EnvironmentVariables["CODEX_SQLITE_HOME"]=target;
        Events.Write("continuity.ready");
    }
    internal static bool IndexInUse(string profile){
        string path=Path.Combine(DeskPair.Store(profile),LocalIndex.State);
        if(!File.Exists(path))return false;
        try{using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None)){}return false;}
        catch(IOException ex){return (ex.HResult&65535)==32;}
    }
}
