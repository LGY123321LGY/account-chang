using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using Hashes=System.Collections.Generic.Dictionary<string,string>;
using Files=System.Collections.Generic.Dictionary<string,byte[]>;

// Files are merged only between registered homes. The default home supplies
// user-authored skills and rules once, never configuration or account state.
internal static class Workspace {
    static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
    static readonly string Root=Path.Combine(Vault.Root,"Environment010");
    static readonly Regex Sensitive=new Regex(@"(?im)-----BEGIN [A-Z ]*PRIVATE KEY-----|\bsk-[\w-]{18,}|(?:^|[\s""'])(?:[\w-]*[_-])?(?:password|passwd|token|secret|api[_-]?key|authorization|cookie|credential|access[_-]?key)[""']?\s*[:=]\s*[""']?(?!\s*(?:\$\{|<|\$env:|os\.|process\.env))[\w./+=_-]{8,}|://[^/\r\n ]+:[^/\r\n ]+@|Bearer\s+[\w.-]{12,}");
    static readonly Regex UnsafePath=new Regex(@"(?i)(^|[._-])(auth|credentials?|cookies?|private|secrets?|tokens?|keyring|passwords?|id_rsa|id_ed25519|env|cache|node_modules|__pycache__|venv)([._-]|$)");
    static readonly HashSet<string> Allowed=new HashSet<string>(("md mdx txt rst json jsonl yaml yml toml xml csv tsv js cjs mjs ts tsx jsx py sh bash ps1 cmd bat rb r sql lua go rs java kt cs cpp c h html css scss svg png jpg jpeg gif webp ico woff woff2 ttf otf rules").Split(' '),Paths);
    internal sealed class Change {
        public string Home,Name,Before,AfterHash;
        [ScriptIgnore]public byte[] Next;
    }
    internal sealed class Batch {
        public List<Change> Changes=new List<Change>();
        public string OldManifest,NewManifestHash;
    }
    internal sealed class Summary {
        public int Profiles,Settings,Servers,Skills,Rules,Skipped,Changes,Conflicts;
        public override string ToString(){
            return Profiles+" 个账号 · "+Settings+" 项设置 · "+Skills+" 个技能 · "+Rules+" 个规则文件 · "+Servers+" 个自定义 MCP · "+Changes+" 个文件变更 · "+Skipped+" 项保留本地 · "+Conflicts+" 个冲突";
        }
    }
    static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=268435456};}
    static string Hash(byte[] data){
        if(data==null)return null;
        using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(data));
    }
    static string Hash(string value){return value==null?null:Hash(Encoding.UTF8.GetBytes(value));}
    static byte[] Seal(object value){
        return ProtectedData.Protect(Encoding.UTF8.GetBytes(Json().Serialize(value)),null,DataProtectionScope.CurrentUser);
    }
    static T Read<T>(byte[] data){
        return Json().Deserialize<T>(Encoding.UTF8.GetString(ProtectedData.Unprotect(data,null,DataProtectionScope.CurrentUser)));
    }
    static string Guard(string home,string name){
        if(Path.IsPathRooted(name)||name.Contains(":")||name.Split('\\','/').Any(x=>x=="."||x==".."||x.Length==0))throw new IOException();
        string path=home;
        foreach(var part in name.Split('\\','/')){
            path=Path.Combine(path,part);
            if((File.Exists(path)||Directory.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        }
        return path;
    }
    static void Collect(string root,string name,Files files,HashSet<string> excluded,Summary summary){
        string path=Path.Combine(root,name);
        string leaf=Path.GetFileName(name);
        if(leaf==".system")return;
        if(!File.Exists(path)&&!Directory.Exists(path))return;
        if(leaf.StartsWith(".")||UnsafePath.IsMatch(leaf)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0){
            summary.Skipped++;excluded.Add(name);return;
        }
        if(Directory.Exists(path)){
            foreach(var item in Directory.GetFileSystemEntries(path)){
                string part=Path.GetFileName(item);
                if(name=="skills"&&!File.Exists(Path.Combine(item,"SKILL.md")))continue;
                if(name=="rules"&&!part.EndsWith(".rules",StringComparison.OrdinalIgnoreCase))continue;
                Collect(root,Path.Combine(name,part),files,excluded,summary);
            }
            return;
        }
        string ext=Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        if((!Allowed.Contains(ext)&&leaf!="LICENSE"&&leaf!="Makefile"&&leaf!="NOTICE")||new FileInfo(path).Length>16*1024*1024){
            excluded.Add(name);summary.Skipped++;return;
        }
        var bytes=File.ReadAllBytes(path);
        if(bytes.Length==0&&name.StartsWith("AGENTS.",StringComparison.OrdinalIgnoreCase))return;
        if(!new[]{"png","jpg","jpeg","gif","webp","ico","woff","woff2","ttf","otf"}.Contains(ext)){
            string text;
            try{text=new UTF8Encoding(false,true).GetString(bytes);}
            catch(DecoderFallbackException){excluded.Add(name);summary.Skipped++;return;}
            // Placeholder documentation and a function call that obtains a
            // value at runtime contain no literal credential.
            string scan=Regex.Replace(text,@"(?i)\bYOUR_KEY\b(?=[""'\s]|$)|\b[a-z_]+_api_key(?=\()","?");
            if(text.IndexOf('\0')>=0||Sensitive.IsMatch(scan)){excluded.Add(name);summary.Skipped++;return;}
        }
        files[name]=bytes;
    }
    static void Scan(string home,Files files,HashSet<string> blocked,Summary summary){
        foreach(string name in new[]{"skills","rules","AGENTS.md","AGENTS.override.md"})Collect(home,name,files,blocked,summary);
    }
    static void Plan(Batch batch,string home,string name,byte[] old,byte[] next){
        if(Hash(old)==Hash(next))return;
        batch.Changes.Add(new Change{Home=home,Name=name,Before=old==null?null:Convert.ToBase64String(old),Next=next,AfterHash=Hash(next)});
    }
    static void Write(string path,string expected,byte[] data){
        if(Hash(File.Exists(path)?File.ReadAllBytes(path):null)!=expected)throw new ContinuityError("同步期间本地文件已变化，已停止并尝试回滚。");
        if(data==null){if(expected!=null)File.Delete(path);return;}
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp=path+"."+Guid.NewGuid().ToString("N");
        try{
            using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(data,0,data.Length);output.Flush(true);}
            if(expected==null)File.Move(tmp,path);else File.Replace(tmp,path,null);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static byte[] Decode(string data){return data==null?null:Convert.FromBase64String(data);}
    static void Revert(Change change){
        Write(Guard(change.Home,change.Name),change.AfterHash,Decode(change.Before));
    }
    static string Manifest(string dir){return Guard(dir,"shared.dat");}
    internal static void Undo(string dir,string file,IEnumerable<string> homes){
        if(file!=Path.GetFileName(file)||!file.StartsWith("backup-")||!file.EndsWith(".dat"))throw new InvalidDataException();
        var batch=Read<Batch>(File.ReadAllBytes(Guard(dir,file)));
        if(Hash(File.ReadAllBytes(Manifest(dir)))!=batch.NewManifestHash)throw new ContinuityError("存在后续同步，不能覆盖。");
        foreach(var change in batch.Changes){
            if(!homes.Contains(change.Home,Paths))throw new InvalidDataException();
            var path=Guard(change.Home,change.Name);
            if(Hash(File.Exists(path)?File.ReadAllBytes(path):null)!=change.AfterHash)throw new ContinuityError("文件已修改，停止还原。");
        }
        foreach(var change in batch.Changes)Revert(change);
        Write(Manifest(dir),batch.NewManifestHash,Decode(batch.OldManifest));
    }
    static void Publish(string dir,Batch batch,byte[] old,Hashes manifest){
        DeskPair.SafeDirectory(dir);
        byte[] next=Seal(manifest);
        batch.OldManifest=old==null?null:Convert.ToBase64String(old);
        batch.NewManifestHash=Hash(next);
        string backup=Guard(dir,"backup-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".dat");
        Write(backup,null,Seal(batch));
        if(Read<Batch>(File.ReadAllBytes(backup)).Changes.Count!=batch.Changes.Count)throw new IOException();
        var applied=new Stack<Change>();
        try{
            foreach(var c in batch.Changes){
                string path=Guard(c.Home,c.Name);
                Write(path,Hash(Decode(c.Before)),c.Next);applied.Push(c);
                if(Hash(File.Exists(path)?File.ReadAllBytes(path):null)!=c.AfterHash)throw new IOException();
            }
            Write(Manifest(dir),Hash(old),next);
        }catch{
            while(applied.Count>0)try{Revert(applied.Pop());}catch{Events.Write("environment.rollback_conflict");}
            throw;
        }
    }
    internal static Summary Merge(string dir,string[] homes,string seed,bool apply,bool initialOnly=false){
        if(homes.Length==0||homes.Distinct(Paths).Count()!=homes.Length)throw new InvalidDataException();
        if(Directory.Exists(dir))DeskPair.SafeDirectory(dir);
        var old=File.Exists(Manifest(dir))?File.ReadAllBytes(Manifest(dir)):null;
        var last=old==null?new Hashes():Read<Hashes>(old);
        var manifest=new Hashes();
        var summary=new Summary{Profiles=homes.Length};var batch=new Batch();
        var blocked=new HashSet<string>(Paths);
        var data=new List<Files>();var docs=new List<SharedToml>();
        foreach(var home in homes){
            if((File.GetAttributes(home)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            var files=new Files(Paths);
            Scan(home,files,blocked,summary);
            files["config.toml"]=File.ReadAllBytes(Guard(home,"config.toml"));
            docs.Add(new SharedToml(files["config.toml"]));data.Add(files);
        }
        var values=new Hashes();
        var services=new HashSet<string>();
        foreach(var doc in docs){
            foreach(var group in doc.Data.GroupBy(p=>p.Key.Split('|')[0])){
                if(group.Key.StartsWith("mcp_servers.")&&!services.Add(group.Key))continue;
                foreach(var pair in group)
                    if(!values.ContainsKey(pair.Key))values.Add(pair.Key,pair.Value);
            }
        }
        foreach(var key in last.Keys.Where(k=>k.StartsWith("config:")).Select(k=>k.Substring(7))){
            if(docs[0].Data.ContainsKey(key)||docs[0].Protected(key))continue;
            if(key.StartsWith("mcp_servers.")){
                string section=key.Split('|')[0];
                if(!docs[0].Removable(section)&&docs.Skip(1).Any(d=>d.Data.ContainsKey(key)&&!d.Removable(section)))continue;
            }
            values[key]=null;
        }
        foreach(var pair in values)if(pair.Value!=null)manifest["config:"+pair.Key]=Hash(pair.Value);
        summary.Settings=values.Values.Count(v=>v!=null);
        summary.Servers=values.Where(p=>p.Value!=null&&p.Key.StartsWith("mcp_servers.")).Select(p=>p.Key.Split('|')[0]).Distinct().Count();
        for(int i=0;i<homes.Length;i++){
            var output=docs[i].Merge(values);
            if(output!=null)Plan(batch,homes[i],"config.toml",data[i]["config.toml"],output);
            summary.Skipped+=docs[i].Skipped;
        }
        if(!last.ContainsKey("seed:version")&&seed!=null&&Directory.Exists(seed)){
            var extra=new Files(Paths);
            Scan(seed,extra,new HashSet<string>(Paths),summary);
            foreach(string path in extra.Keys.Where(p=>last.ContainsKey("file:"+p)).ToArray())extra.Remove(path);
            data.Add(extra);
        }
        manifest["seed:version"]="1";
        var keys=data.SelectMany(x=>x.Keys).Where(x=>x!="config.toml").Distinct(Paths);
        foreach(string key in keys){
            if(blocked.Any(b=>key.Equals(b,StringComparison.OrdinalIgnoreCase)||key.StartsWith(b+"\\",StringComparison.OrdinalIgnoreCase)))continue;
            var choices=data.Where(d=>d.ContainsKey(key)).Select(d=>d[key]).ToList();
            byte[] bytes=choices[0];string previous;
            bool tracked=last.TryGetValue("file:"+key,out previous);
            var changed=choices.Where(x=>Hash(x)!=previous).ToList();
            if(tracked&&!data[0].ContainsKey(key)&&changed.Count==0)bytes=null;
            else if(tracked&&changed.Count>0)bytes=changed[0];
            if(changed.Select(x=>Hash(x)).Distinct().Count()>1)summary.Conflicts++;
            if(bytes!=null){
                manifest["file:"+key]=Hash(bytes);
                if(key.EndsWith("\\SKILL.md",StringComparison.OrdinalIgnoreCase))summary.Skills++;
                if(key.EndsWith(".rules",StringComparison.OrdinalIgnoreCase))summary.Rules++;
            }
            for(int i=0;i<homes.Length;i++){
                byte[] previousBytes;data[i].TryGetValue(key,out previousBytes);
                string file=Guard(homes[i],key);
                if(previousBytes==null&&File.Exists(file))continue;
                Plan(batch,homes[i],key,previousBytes,bytes);
            }
        }
        summary.Changes=batch.Changes.Count;
        if(initialOnly&&batch.Changes.Any(c=>c.Home==homes[0]&&c.Before!=null))
            throw new ContinuityError("当前账号有文件需要更新，将在正常退出时自动应用。");
        if(apply&&(old==null||summary.Changes>0||last.Count!=manifest.Count||last.Any(p=>!manifest.ContainsKey(p.Key)||manifest[p.Key]!=p.Value)))
            Publish(dir,batch,old,manifest);
        return summary;
    }
    internal static string[] Homes(DeskPair pair){
        string owner=pair.Owner??pair.Primary;
        return pair.Members.OrderByDescending(id=>id==owner).Select(x=>Official.Home(x)).ToArray();
    }
    internal static Summary Sync(DeskPair pair,bool apply,bool initialOnly=false){
        if(pair==null||pair.Paused)throw new ContinuityError("共享已暂停。");
        if(initialOnly&&(!LocalIndex.Same(Environment.GetEnvironmentVariable("CODEX_HOME"),Homes(pair)[0])||
            File.Exists(Manifest(Root))&&Read<Hashes>(File.ReadAllBytes(Manifest(Root))).ContainsKey("seed:version")))
            throw new ContinuityError("初始同步条件已变化，请在正常切换时同步。");
        return Merge(Root,Homes(pair),LocalIndex.Root(null),apply,initialOnly);
    }
    internal static void Restore(DeskPair pair,string name){Undo(Root,name,Homes(pair));}
}
