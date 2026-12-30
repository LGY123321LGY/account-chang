using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal class HistoryConflict:IOException {internal HistoryConflict(string reason):base(reason){}}
// Only read the local indexes. All project changes go through the official server.
internal static class LocalIndex {
    const string Lib="winsqlite3.dll";
    [DllImport(Lib)] static extern int sqlite3_open_v2(byte[] name,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Lib)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib)] static extern int sqlite3_prepare16_v2(IntPtr db,[MarshalAs(UnmanagedType.LPWStr)]string sql,int bytes,out IntPtr stmt,IntPtr tail);
    [DllImport(Lib)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int i);
    [DllImport(Lib)] static extern int sqlite3_column_count(IntPtr stmt);
    internal static string Root(string profile){
        return profile==null?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex"):Official.Home(profile);
    }
    internal static string Normal(string path){
        if(String.IsNullOrEmpty(path))return null;
        if(path.StartsWith(@"\\?\",StringComparison.Ordinal))path=path.Substring(4);
        if(path.Length<4||path[1]!=':'||path[2]!='\\'||!Char.IsLetter(path[0]))return null;
        return Path.GetFullPath(path).TrimEnd('\\');
    }
    internal static bool Same(string a,string b){
        return Normal(a)!=null&&String.Equals(Normal(a),Normal(b),StringComparison.OrdinalIgnoreCase);
    }
    internal static List<string[]> Read(string home,string file,string sql){
        string path=Path.Combine(home,file);
        if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("index unavailable");
        IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero;
        try{
            if(sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"),out db,1,IntPtr.Zero)!=0||
               sqlite3_prepare16_v2(db,sql,-1,out stmt,IntPtr.Zero)!=0)throw new InvalidDataException("index version");
            int rc;
            var rows=new List<string[]>();
            while((rc=sqlite3_step(stmt))==100){
                var row=new string[sqlite3_column_count(stmt)];
                for(int i=0;i<row.Length;i++)row[i]=Marshal.PtrToStringUni(sqlite3_column_text16(stmt,i));
                rows.Add(row);
            }
            if(rc!=101)throw new IOException("index busy");
            return rows;
        }finally{if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);if(db!=IntPtr.Zero)sqlite3_close(db);}
    }
    internal static bool SessionFile(string home,string file,string id){
        if(file==null||!file.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase)||
           !Path.GetFileName(file).Contains(id)||!File.Exists(file))return false;
        foreach(string folder in new[]{"sessions","archived_sessions"}){
            string root=Path.Combine(home,folder);
            if(!file.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase))continue;
            for(string p=file;p.Length>=root.Length;p=Path.GetDirectoryName(p))
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)return false;
            return new FileInfo(file).Length>0;
        }
        return false;
    }
    internal const string State="state_5.sqlite", History="thread_history_1.sqlite";
    internal static List<LocalChat> Chats(string profile){
        string home=Root(profile);
        var list=new List<LocalChat>();
        foreach(var row in Read(home,State,"SELECT id,cwd,rollout_path,archived,project_id FROM threads WHERE source IN ('vscode','cli','appServer') ORDER BY updated_at DESC")){
            Guid id;
            if(!Guid.TryParseExact(row[0],"D",out id))continue;
            string path=Normal(row[2]);
            // The default home can be a junction. Resolve the relative suffix under the
            // selected home only, never follow an index entry into another profile.
            if(path!=null&&!path.StartsWith(home+"\\",StringComparison.OrdinalIgnoreCase)){
                int start=path.LastIndexOf(@"\sessions\",StringComparison.OrdinalIgnoreCase);
                if(start<0)start=path.LastIndexOf(@"\archived_sessions\",StringComparison.OrdinalIgnoreCase);
                path=start<0?null:Normal(Path.Combine(home,path.Substring(start+1)));
            }
            var chat=new LocalChat{Id=id.ToString("D"),Folder=Normal(row[1]),Archived=row[3]=="1",Project=row[4],Home=home};
            if(SessionFile(home,path,chat.Id))chat.FilePath=path;
            list.Add(chat);
        }
        return list;
    }
    internal static string CompareFiles(string source,string target,bool preview=false){
        if(source==null||target==null)return "缺少本地记录";
        var share=preview?FileShare.ReadWrite:FileShare.Read;
        using(var a=File.Open(source,FileMode.Open,FileAccess.Read,share))
        using(var b=File.Open(target,FileMode.Open,FileAccess.Read,share)){
            var x=new byte[65536];var y=new byte[x.Length];
            long left=Math.Min(a.Length,b.Length);
            if(left==0)return "空记录";
            while(left>0){
                int n=(int)Math.Min(left,x.Length);
                if(a.Read(x,0,n)!=n||b.Read(y,0,n)!=n)throw new IOException();
                for(int i=0;i<n;i++)if(x[i]!=y[i])return "记录已分叉";
                left-=n;
            }
            return a.Length>b.Length?"目标记录较短":a.Length<b.Length?"目标含后续内容":"记录一致";
        }
    }
    internal static string Compare(LocalChat source,LocalChat target){
        if(source==null||target==null||source.Id!=target.Id)return "未找到同一编号的对话";
        bool sameFolder=Same(source.Folder,target.Folder);
        try{
            string result=CompareFiles(source.FilePath,target.FilePath);
            if(!sameFolder)return result+" · 目录不同";
            if(result!="记录一致"&&result!="目标含后续内容")return result;
            if(!source.Parts().SequenceEqual(target.Parts()))return "分段记录不同";
            if(source.Parts().Length>1)return "分段记录需人工核对";
            var a=source.Turns();var b=target.Turns();
            if(a.Count==0||b.Count==0)return "无可核对的轮次";
            if(!a.SequenceEqual(b.Take(a.Count)))return "轮次不完整或不一致";
            return result;
        }catch(IOException){return "记录正在使用或不可用";}
    }
}
internal class LocalChat {
    internal string Id,Folder,FilePath,Project,Home;
    internal bool Archived;
    internal string[] Parts(){
        // A continuation can have its own turn IDs in the history index.
        string name=Path.GetFileNameWithoutExtension(FilePath);
        Guid continuation;
        if(name!=null&&name.Contains(Id+"_")&&Guid.TryParseExact(name.Substring(name.LastIndexOf('_')+1),"D",out continuation))
            return new[]{Id,continuation.ToString("D")};
        return new[]{Id};
    }
    internal List<string> Turns(){
        var ids=new List<string>();
        foreach(string part in Parts()){
            var rows=LocalIndex.Read(Home,LocalIndex.History,"SELECT turn_id,status FROM thread_turns WHERE thread_id='"+Guid.Parse(part).ToString("D")+"' ORDER BY rollout_ordinal");
            if(rows.Count==0)return new List<string>();
            if(rows.Any(x=>x[1]=="inProgress"||x[1]=="in_progress"))throw new IOException();
            ids.AddRange(rows.Select(x=>x[0]));
        }
        return ids;
    }
    internal string Transcript(){
        var text=new StringBuilder();
        var parser=new JavaScriptSerializer{MaxJsonLength=16777216};
        foreach(string part in Parts()){
            var rows=LocalIndex.Read(Home,LocalIndex.History,"SELECT item_json FROM thread_items WHERE thread_id='"+Guid.Parse(part).ToString("D")+"' AND item_type IN ('userMessage','agentMessage') ORDER BY rollout_ordinal");
            foreach(var row in rows){
                var item=parser.Deserialize<Map>(row[0]);
                if((string)item["type"]=="agentMessage")text.AppendLine("助手").AppendLine(item["text"] as string).AppendLine();
                else{
                    text.AppendLine("用户");
                    foreach(Map c in (System.Collections.IEnumerable)item["content"])
                        if(c.ContainsKey("text"))text.AppendLine(c["text"] as string);
                    text.AppendLine();
                }
            }
        }
        return text.Length==0?"没有可显示的本地文字。":text.ToString();
    }
}
internal class ProjectGroup {
    public string Folder,Existing;
    public string[] Threads;
}
internal class ProjectPlan {
    public string Profile;
    public List<ProjectGroup> Groups=new List<ProjectGroup>();
    public string Stamp(){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this)))).Replace("-","");
    }
}
partial class Official {
    internal string CheckGroups(string profile){
        var projects=new HashSet<string>();int count=0,grouped=0;
        foreach(var method in new[]{"project/list","thread/list"}){
            var cursors=new HashSet<string>();
            string cursor=null;
            do{
                var args=new Map{{"limit",50},{"cursor",cursor}};
                if(method=="thread/list"){args["archived"]=false;args["useStateDbOnly"]=true;}
                var response=Query(method,args,profile);
                foreach(Map row in (System.Collections.IEnumerable)response["data"]){
                    if(method=="project/list")projects.Add((string)row["id"]);
                    else{
                        count++;
                        if(projects.Contains(Get(row,"projectId") as string))grouped++;
                    }
                }
                cursor=Get(response,"nextCursor") as string;
                if(cursor!=null&&!cursors.Add(cursor))throw new InvalidDataException();
            }while(cursor!=null);
        }
        return "official projects="+projects.Count+" grouped="+grouped+" visible="+count;
    }
    internal static IEnumerable<string> OriginalRoots(){
        return LocalIndex.Read(LocalIndex.Root(null),LocalIndex.State,"SELECT path FROM project_roots")
            .Select(x=>LocalIndex.Normal(x[0])).Where(x=>x!=null&&Directory.Exists(x)&&new DriveInfo(Path.GetPathRoot(x)).DriveType==DriveType.Fixed)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase);
    }
    internal ProjectPlan PlanProjects(Account a){
        Verify(a);
        var plan=new ProjectPlan{Profile=a.Profile};
        var home=Home(a.Profile);
        var roots=LocalIndex.Read(home,LocalIndex.State,"SELECT path,project_id FROM project_roots");
        var chats=LocalIndex.Chats(a.Profile);
        foreach(string path in OriginalRoots()){
            var existing=roots.Where(x=>LocalIndex.Same(x[0],path)).ToList();
            if(existing.Count>1)continue;
            var ids=chats.Where(x=>!x.Archived&&x.Project==null&&x.FilePath!=null&&LocalIndex.Same(x.Folder,path))
                .Select(x=>x.Id).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            if(existing.Count==0||ids.Length>0)plan.Groups.Add(new ProjectGroup{Folder=path,Existing=existing.Count==1?existing[0][1]:null,Threads=ids});
        }
        return plan;
    }
    internal string ApplyProjects(Account a,string stamp){
        var plan=PlanProjects(a);
        if(plan.Stamp()!=stamp)throw new IOException("preview changed");
        if(plan.Groups.Count==0)return "没有需要恢复的项目。";
        var journal=Path.Combine(Vault.Root,"restore-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".dat");
        var snapshot=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(plan));
        using(var stream=new FileStream(journal,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            var data=ProtectedData.Protect(snapshot,null,DataProtectionScope.CurrentUser);
            stream.Write(data,0,data.Length);stream.Flush(true);
        }
        int done=0,count=0;
        foreach(var g in plan.Groups){
            string project=g.Existing;
            var fresh=LocalIndex.Chats(a.Profile);
            var roots=LocalIndex.Read(Home(a.Profile),LocalIndex.State,"SELECT path,project_id FROM project_roots").Where(x=>LocalIndex.Same(x[0],g.Folder)).ToList();
            if((project==null?roots.Count!=0:roots.Count!=1||roots[0][1]!=project)||!Directory.Exists(g.Folder)||
               g.Threads.Any(id=>!fresh.Any(x=>x.Id==id&&!x.Archived&&x.Project==null&&x.FilePath!=null&&LocalIndex.Same(x.Folder,g.Folder))))throw new IOException("preview changed");
            if(project==null){
                var response=Query("project/import",new{idempotencyKey="switcher-"+stamp+"-"+done,name=Path.GetFileName(g.Folder),roots=new[]{new{path=g.Folder}},threads=g.Threads},a.Profile);
                project=Get(Get(response,"project") as Map,"id") as string;
            }else{
                foreach(var id in g.Threads)Query("thread/metadata/update",new{threadId=id,projectId=project},a.Profile);
            }
            if(String.IsNullOrEmpty(project)||!LocalIndex.Read(Home(a.Profile),LocalIndex.State,"SELECT path,project_id FROM project_roots").Any(x=>x[1]==project&&LocalIndex.Same(x[0],g.Folder)))throw new IOException("project verification");
            var after=LocalIndex.Chats(a.Profile);
            if(g.Threads.Any(id=>!after.Any(x=>x.Id==id&&x.Project==project)))throw new IOException("thread verification");
            done++;count+=g.Threads.Length;
        }
        return "已核对 "+done+" 个项目、"+count+" 条本地对话的分组。若侧栏未刷新，保存任务后正常重启 Codex。";
    }
}
