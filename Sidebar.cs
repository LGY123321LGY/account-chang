using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Values=System.Collections.Generic.Dictionary<string,string>;

// The desktop uses its own local project IDs. The app-server project ID
// belongs in the per-host mapping, not in a legacy thread assignment.
internal sealed class Sidebar {
    const string Db=".codex-global-state.sqlite";
    const string ProjectsKey="local-projects", OrderKey="project-order";
    const string HostKey="app-server-project-id-by-legacy-project-id-by-host";
    const string AssignKey="thread-project-assignments", MembersKey="thread-project-membership-host-ids";
    const string LooseKey="projectless-thread-ids";
    static readonly string[] Keys={ProjectsKey,OrderKey,HostKey,AssignKey,MembersKey,LooseKey};
    static JavaScriptSerializer Codec(){return new JavaScriptSerializer{MaxJsonLength=16777216};}
    public string Profile;
    public Values Before=new Values(),After=new Values();
    public int Projects,Threads;
    internal static void EnsureLocalStore(string home){
        var path=Path.Combine(home,Db);
        if(File.Exists(path))return;
        var tmp=path+"."+Guid.NewGuid().ToString("N");
        SqlSlice.NewSidebar(tmp);
        File.Move(tmp,path);
    }
    internal static Values Read(string home){
        var sql="SELECT key,value FROM settings WHERE scope='global' AND key IN ("+String.Join(",",Keys.Select(SqlSlice.Quote))+")";
        return LocalIndex.Read(home,Db,sql).ToDictionary(x=>x[0],x=>x[1]);
    }
    static T Parse<T>(Values rows,string k) where T:new(){
        if(!rows.ContainsKey(k))return new T();
        var obj=Codec().Deserialize<T>(rows[k]);
        if(obj==null)throw new ContinuityError("侧栏数据格式不兼容，未覆盖原设置。");
        return obj;
    }
    static string Field(Map m,string name){
        object v;return m!=null&&m.TryGetValue(name,out v)?v as string:null;
    }
    static string Match(Map local,string root){
        string id=null;
        foreach(var kv in local){
            var p=kv.Value as Map;
            if(p==null||!p.ContainsKey("rootPaths")||!(p["rootPaths"] is IEnumerable))continue;
            var paths=((IEnumerable)p["rootPaths"]).Cast<object>().OfType<string>().ToList();
            if(paths.Count!=1||!LocalIndex.Same(paths[0],root))continue;
            if(id!=null)throw new ContinuityError("同一目录有多个侧栏项目，停止自动合并。");
            id=kv.Key;
        }
        return id;
    }
    static string SuggestedName(Map source,string path,string fallback){
        var key=Match(source,path);
        if(key==null)return fallback;
        var p=(Map)source[key];
        var name=Field(p,"name");
        return p.ContainsKey("chatGptBacking")||String.IsNullOrWhiteSpace(name)?fallback:name;
    }
    void Change(Values rows,string key,object value){
        var json=Codec().Serialize(value);
        string old;rows.TryGetValue(key,out old);
        if(old==json)return;
        Before.Add(key,old);After.Add(key,json);
    }
    internal static Sidebar Plan(string home,string store,string other){
        var rows=Read(home);
        var plan=new Sidebar{Profile=Path.GetFileName(home)};
        var projects=Parse<Map>(rows,ProjectsKey);
        var otherRows=Read(other);
        var aliases=Parse<Map>(otherRows,ProjectsKey);
        var otherAssignments=Parse<Map>(otherRows,AssignKey);
        var otherMembership=Parse<Map>(otherRows,MembersKey);
        var corresponding=new Dictionary<string,string>();
        var order=Parse<List<string>>(rows,OrderKey);
        var maps=Parse<Map>(rows,HostKey);
        string host="local:"+home;
        var map=maps.ContainsKey(host)?maps[host] as Map:new Map();
        if(map==null)throw new ContinuityError("项目映射格式异常，已保留原设置。");
        var assignments=Parse<Map>(rows,AssignKey);
        var membership=Parse<Map>(rows,MembersKey);
        var loose=Parse<List<string>>(rows,LooseKey);
        var ids=new Dictionary<string,string>();
        var roots=LocalIndex.Read(store,LocalIndex.State,
            "SELECT p.id,p.name,r.path,p.created_at_ms,p.updated_at_ms FROM projects p JOIN project_roots r ON r.project_id=p.id "+
            "WHERE (SELECT count(*) FROM project_roots WHERE project_id=p.id)=1 ORDER BY p.position,p.id");
        bool add=false,reorder=false,remap=false,assign=false,member=false,removeLoose=false;
        foreach(var r in roots){
            string pid=Guid.ParseExact(r[0],"D").ToString("D"),path=LocalIndex.Normal(r[2]);
            if(path==null||!Directory.Exists(path)||new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)continue;
            string legacy=Match(projects,path);
            if(legacy==null){
                legacy=Guid.NewGuid().ToString("D");
                projects.Add(legacy,new Map{{"id",legacy},{"name",SuggestedName(aliases,path,r[1])},
                    {"rootPaths",new[]{path}},{"createdAt",Int64.Parse(r[3])},{"updatedAt",Int64.Parse(r[4])}});
                add=true;
            }
            if(ids.ContainsValue(legacy))throw new ContinuityError("多个项目指向同一目录，已停止自动改动。");
            ids.Add(pid,legacy);
            var old=Match(aliases,path);
            if(old!=null&&!((Map)aliases[old]).ContainsKey("chatGptBacking"))corresponding[old]=legacy;
            if(!order.Contains(legacy)){order.Add(legacy);reorder=true;}
            if(Field(map,legacy)!=pid){map[legacy]=pid;remap=true;}
            plan.Projects++;
        }
        var threads=LocalIndex.Read(store,LocalIndex.State,
            "SELECT id,project_id FROM threads WHERE model_provider='openai' AND archived=0 AND source IN ('cli','vscode','appServer')");
        foreach(var t in threads){
            string id=Guid.ParseExact(t[0],"D").ToString("D"),legacy;
            if(t[1]==null){
                // Some desktop versions persist a new assignment in the local
                // sidebar before the server has populated threads.project_id.
                if(!otherAssignments.ContainsKey(id)||Field(otherMembership,id)!="local")continue;
                var prev=otherAssignments[id] as Map;
                if(Field(prev,"projectKind")!="local"||!corresponding.TryGetValue(Field(prev,"projectId")??"",out legacy))continue;
            }else if(!ids.TryGetValue(t[1],out legacy))continue;
            if(assignments.ContainsKey(id)){
                var prev=assignments[id] as Map;
                // Never move a cloud thread, or override a user's existing group.
                if(Field(prev,"projectKind")!="local"||Field(prev,"projectId")!=legacy)continue;
            }
            if(membership.ContainsKey(id)&&Field(membership,id)!="local")continue;
            if(!assignments.ContainsKey(id)){
                assignments[id]=new Map{{"projectKind","local"},{"projectId",legacy}};assign=true;
            }
            if(!membership.ContainsKey(id)){membership[id]="local";member=true;}
            if(loose.Remove(id))removeLoose=true;
            plan.Threads++;
        }
        if(add)plan.Change(rows,ProjectsKey,projects);
        if(reorder)plan.Change(rows,OrderKey,order);
        if(remap){maps[host]=map;plan.Change(rows,HostKey,maps);}
        if(assign)plan.Change(rows,AssignKey,assignments);
        if(member)plan.Change(rows,MembersKey,membership);
        if(removeLoose)plan.Change(rows,LooseKey,loose);
        return plan;
    }
    internal static Sidebar Sync(string home,string store,string other,bool apply,string testBackupDir=null){
        var plan=Plan(home,store,other);
        if(!apply||plan.After.Count==0)return plan;
        string dir=DeskPair.SafeDirectory(testBackupDir??Path.Combine(DeskPair.Root,"sidebar-backups"));
        var file=Path.Combine(dir,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".dat");
        byte[] snapshot=Encoding.UTF8.GetBytes(Codec().Serialize(plan));
        var encrypted=ProtectedData.Protect(snapshot,null,DataProtectionScope.CurrentUser);
        using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            stream.Write(encrypted,0,encrypted.Length);stream.Flush(true);
        }
        if(!snapshot.SequenceEqual(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser)))throw new IOException();
        SqlSlice.UpdateSidebar(Path.Combine(home,Db),plan.Before,plan.After);
        var verified=Plan(home,store,other);
        if(verified.After.Count!=0||verified.Projects!=plan.Projects||verified.Threads!=plan.Threads)
            throw new ContinuityError("未能确认侧栏分组。请保留备份并正常重启。");
        return plan;
    }
    internal static void Restore(string name){
        if(String.IsNullOrEmpty(name)||name!=Path.GetFileName(name)||!name.EndsWith(".dat")||name.Contains(":"))throw new InvalidDataException();
        var bytes=File.ReadAllBytes(Path.Combine(DeskPair.Root,"sidebar-backups",name));
        var plan=Codec().Deserialize<Sidebar>(Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser)));
        if(!DeskPair.Load().Contains(plan.Profile)||plan.Before.Keys.Except(Keys).Any()||Official.BusyDesktop())throw new InvalidOperationException();
        SqlSlice.UpdateSidebar(Path.Combine(Official.Home(plan.Profile),Db),plan.After,plan.Before);
    }
}

internal static partial class SqlSlice {
    internal static void NewSidebar(string path){
        var db=Open(path,6);
        try{Exec(db,"CREATE TABLE settings(scope TEXT NOT NULL,key TEXT NOT NULL,value TEXT NOT NULL,PRIMARY KEY(scope,key)) WITHOUT ROWID;");}
        finally{sqlite3_close(db);}
    }
    [DllImport(Lib)] static extern int sqlite3_changes(IntPtr db);
    internal static void UpdateSidebar(string path,Values before,Values after){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        var db=Open(path,2);
        try{
            Exec(db,"PRAGMA trusted_schema=OFF; PRAGMA busy_timeout=1500; BEGIN IMMEDIATE;");
            foreach(var pair in after){
                string k=Quote(pair.Key),prior=before[pair.Key],next=pair.Value;
                if(prior==null)Exec(db,"INSERT OR IGNORE INTO settings(scope,key,value) VALUES('global',"+k+","+Quote(next)+")");
                else Exec(db,(next==null?"DELETE FROM settings":"UPDATE settings SET value="+Quote(next))+
                    " WHERE scope='global' AND key="+k+" AND value="+Quote(prior));
                if(sqlite3_changes(db)!=1)throw new ContinuityError("侧栏在同步中发生变化，已撤回整批修改。");
            }
            Exec(db,"COMMIT;");
        }finally{sqlite3_close(db);} // An uncommitted transaction rolls back on close.
    }
}
