using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Syntax;

// Only the values of known settings cross profile boundaries. Work on source
// spans so unrelated comments, local secrets and custom tables stay untouched.
internal sealed class SharedToml {
    static readonly HashSet<string> General=new HashSet<string>((
        "model review_model model_reasoning_effort plan_mode_reasoning_effort model_reasoning_summary "+
        "model_verbosity model_context_window model_auto_compact_token_limit model_supports_reasoning_summaries "+
        "personality service_tier web_search project_doc_max_bytes project_doc_fallback_filenames "+
        "tool_output_token_limit background_terminal_max_timeout_ms file_opener check_for_update_on_startup "+
        "suppress_unstable_features_warning hide_agent_reasoning show_raw_agent_reasoning approval_policy "+
        "sandbox_mode allow_login_shell review_model_reasoning_effort approvals_reviewer "+
        "commit_attribution project_root_markers tool_suggest_enabled").Split(' '));
    static readonly HashSet<string> Mcp=new HashSet<string>((
        "command args cwd url enabled required startup_timeout_sec startup_timeout_ms tool_timeout_sec "+
        "enabled_tools disabled_tools default_tools_approval_mode").Split(' '));
    static readonly Regex Section=new Regex(@"^(mcp_servers|plugins)\.(?:""([A-Za-z0-9_@.-]+)""|'([A-Za-z0-9_@.-]+)'|([A-Za-z0-9_-]+))$");
    static readonly Regex Unsafe=new Regex(@"(?i)(?:bearer\s|sk-[A-Za-z0-9_-]{12,}|authorization|passwd|password|secret|api[-_]?key|(?:^|[^a-z])(?:access[-_]?token|token|cookie|credential|auth)(?:[^a-z]|$)|codexswitcher[\\/]profiles|[a-z0-9_-]{40,}|[\r\n])");
    internal readonly Dictionary<string,string> Data=new Dictionary<string,string>();
    readonly Dictionary<string,KeyValueSyntax> nodes=new Dictionary<string,KeyValueSyntax>();
    readonly Dictionary<string,int> positions=new Dictionary<string,int>();
    readonly Dictionary<string,int> headers=new Dictionary<string,int>();
    readonly HashSet<string> blocked=new HashSet<string>();
    readonly HashSet<string> localAuth=new HashSet<string>();
    readonly string text;
    readonly string nl;
    readonly bool bom;
    internal int Skipped;
    static string Canonical(string raw){
        var m=Section.Match(raw);
        if(!m.Success)return raw;
        return m.Groups[1].Value+".\""+m.Groups[2].Value+m.Groups[3].Value+m.Groups[4].Value+"\"";
    }
    static string Name(string section){return section.Substring(section.IndexOf('.')+1).Trim('"');}
    static bool IsServer(string s){return s.StartsWith("mcp_servers.\"",StringComparison.Ordinal);}
    static bool IsShared(string section,string key,object v){
        if(section=="")return General.Contains(key);
        if(section=="desktop")return new[]{"conversationDetailMode","ambient-suggestions-enabled","theme","appearance","fontSize","codeFontSize","language","locale"}.Contains(key);
        if(section=="tui")return new[]{"notifications","notification_method","animations","show_tooltips","alternate_screen","status_line","theme","terminal_title"}.Contains(key);
        if(section=="windows")return key=="sandbox"||key=="sandbox_private_desktop";
        if(section=="agents")return key=="max_threads"||key=="max_depth"||key=="job_max_runtime_seconds";
        if(section=="history")return key=="max_bytes"||key=="persistence";
        if(section=="tools")return key=="web_search"||key=="view_image";
        if(section=="features")return v is bool&&!Regex.IsMatch(key,"(?i)auth|remote|token|login|credential|account|cloud");
        if(section.StartsWith("plugins.\"",StringComparison.Ordinal))return key=="enabled"&&v is bool;
        return IsServer(section)&&Mcp.Contains(key);
    }
    static bool Scalar(object obj){
        var str=obj as string;
        if(str!=null)return str.Length<2048&&!Unsafe.IsMatch(str);
        return obj is long||obj is bool||obj is double;
    }
    static bool SafeValue(string key,object value,bool server){
        var list=value as TomlArray;
        if(list!=null){
            if(!list.All(Scalar))return false;
            if(server&&key=="args")return list.All(a=>a is string&&Regex.IsMatch((string)a,@"^[a-zA-Z0-9_./:@\\-]{1,240}$")&&!((string)a).Contains("://")&&!Regex.IsMatch((string)a,@"[a-zA-Z0-9_]{24,}"));
            return true;
        }
        if(!Scalar(value))return false;
        string s=value as string;
        if(server&&key=="url"){
            Uri uri;
            return s!=null&&Uri.TryCreate(s,UriKind.Absolute,out uri)&&(uri.Scheme=="https"||uri.Scheme=="http"&&uri.IsLoopback)
                &&uri.UserInfo==""&&uri.Query==""&&uri.Fragment==""&&!s.Contains("%")&&!s.Contains("@")
                &&Regex.IsMatch(uri.AbsolutePath,@"^/(?:[a-zA-Z0-9_-]{1,18}/)*(?:mcp|sse|http|api|v\d+)?/?$");
        }
        if(server&&key=="command")return s!=null&&Regex.IsMatch(s,@"^(?:[a-zA-Z]:[\\/][\w .\\/-]+|[\w.-]+)$");
        if(server&&key=="cwd")return s!=null&&Regex.IsMatch(s,@"^[a-zA-Z]:[\\/][\w .\\/-]+$");
        return true;
    }
    static string Literal(object obj){
        if(obj is TomlArray){
            var a=new TomlArray();
            foreach(var v in (TomlArray)obj)a.Add(v);
            obj=a;
        }
        var t=new TomlTable();t.Add("v",obj);
        string formatted=Toml.FromModel(t);
        return formatted.Substring(formatted.IndexOf('=')+1).Trim();
    }
    internal SharedToml(byte[] bytes){
        bom=bytes.Length>=3&&bytes[0]==239&&bytes[1]==187&&bytes[2]==191;
        text=new UTF8Encoding(false,true).GetString(bytes,bom?3:0,bytes.Length-(bom?3:0));
        nl=text.Contains("\r\n")?"\r\n":"\n";
        var doc=Toml.Parse(text);
        if(doc.HasErrors)throw new ContinuityError("config.toml 格式无效，未改动账号配置。");
        var model=Toml.ToModel(doc);
        if(!model.ContainsKey("cli_auth_credentials_store")||!Object.Equals(model["cli_auth_credentials_store"],"keyring"))
            throw new ContinuityError("登录存储并非独立 keyring，已停止同步。");
        positions[""]=0;
        Read("",doc.KeyValues,model);
        foreach(var t in doc.Tables){
            if(t is TableArraySyntax)continue;
            string s=Canonical(t.Name.ToString().Trim());
            if(!Regex.IsMatch(s,@"^(?:desktop|windows|features|tui|agents|history|tools)$")&&!Section.IsMatch(s))continue;
            var key=s.Split('.')[0];
            var table=model[key] as TomlTable;
            if(s.Contains("."))table=table[Name(s)] as TomlTable;
            if(table==null||t.EndOfLineToken==null){blocked.Add(s);continue;}
            positions[s]=t.EndOfLineToken.Span.End.Offset+1;
            headers[s]=t.OpenBracket.Span.Start.Offset;
            if(IsServer(s)){
                if(Name(s)=="node_repl"||Unsafe.IsMatch(Name(s))){blocked.Add(s);continue;}
                if(table.Keys.Any(k=>!Mcp.Contains(k)))localAuth.Add(s);
                if(!table.ContainsKey("command")&&!table.ContainsKey("url")||
                   table.Any(k=>Mcp.Contains(k.Key)&&!SafeValue(k.Key,k.Value,true))){
                    blocked.Add(s);Skipped++;continue;
                }
            }
            Read(s,t.Items,table);
        }
        // Inline or dotted tables cannot be extended without disturbing
        // adjacent values. Leave these layouts local.
        foreach(var section in new[]{"desktop","windows","features","tui","agents","history","tools"})
            if(model.ContainsKey(section)&&!positions.ContainsKey(section))blocked.Add(section);
        foreach(var key in new[]{"mcp_servers","plugins"}){
            var map=model.ContainsKey(key)?model[key] as TomlTable:null;
            if(map==null)continue;
            foreach(string name in map.Keys){
                string s=key+".\""+name+"\"";
                if(!positions.ContainsKey(s))blocked.Add(s);
            }
        }
    }
    internal bool Protected(string path){
        var section=path.Split('|')[0];
        return blocked.Contains(section)||nodes.ContainsKey(path)&&!Data.ContainsKey(path);
    }
    internal bool Removable(string section){
        return IsServer(section)&&headers.ContainsKey(section)&&!blocked.Contains(section)&&!localAuth.Contains(section);
    }
    void Read(string section,IEnumerable<KeyValueSyntax> items,TomlTable model){
        foreach(var item in items){
            string k=item.Key.ToString().Trim();
            if(!model.ContainsKey(k)||!IsShared(section,k,model[k]))continue;
            var path=section+"|"+k;
            nodes[path]=item;
            if(SafeValue(k,model[k],IsServer(section)))Data[path]=Literal(model[k]);
            else Skipped++;
        }
    }
    internal byte[] Merge(Dictionary<string,string> desired){
        var edits=new List<Tuple<int,int,string>>();
        var insert=new Dictionary<string,List<string>>();
        var check=new Dictionary<string,string>();
        foreach(var group in desired.GroupBy(p=>p.Key.Split('|')[0])){
            string s=group.Key;
            if(blocked.Contains(s))continue;
            if(IsServer(s)){
                bool endpointChanged=new[]{"command","args","url","cwd"}.Any(k=>{
                    string a,next;Data.TryGetValue(s+"|"+k,out a);desired.TryGetValue(s+"|"+k,out next);return a!=next;
                });
                if(localAuth.Contains(s)&&endpointChanged){Skipped++;continue;}
                if(!new[]{"url","command"}.Any(k=>desired.ContainsKey(s+"|"+k)&&desired[s+"|"+k]!=null)){
                    if(!Removable(s)||Data.Keys.Any(k=>k.StartsWith(s+"|")&&!desired.ContainsKey(k)))continue;
                    edits.Add(Tuple.Create(headers[s],positions[s]-headers[s],""));
                }else if(new[]{"command","args","url","cwd"}.Any(k=>Data.ContainsKey(s+"|"+k)&&!desired.ContainsKey(s+"|"+k))){
                    Skipped++;continue;
                }
            }
            foreach(var p in group){
                string key=p.Key.Split('|')[1],old;
                Data.TryGetValue(p.Key,out old);
                if(old==p.Value||old==null&&nodes.ContainsKey(p.Key))continue;
                if(old!=null){
                    var item=nodes[p.Key];
                    int start=p.Value==null?item.Key.Span.Start.Offset:item.Value.Span.Start.Offset;
                    edits.Add(Tuple.Create(start,item.Value.Span.End.Offset+1-start,p.Value??""));
                }else if(p.Value!=null){
                    if(!insert.ContainsKey(s))insert[s]=new List<string>();
                    insert[s].Add(key+" = "+p.Value);
                }
                check[p.Key]=p.Value;
            }
        }
        if(check.Count==0)return null;
        foreach(var p in insert){
            bool exists=positions.ContainsKey(p.Key);
            edits.Add(Tuple.Create(exists?positions[p.Key]:text.Length,0,
                (exists?"":nl+"["+p.Key+"]"+nl)+String.Join(nl,p.Value)+nl));
        }
        var b=new StringBuilder(text);
        foreach(var edit in edits.OrderByDescending(x=>x.Item1).ThenByDescending(x=>x.Item2))
            b.Remove(edit.Item1,edit.Item2).Insert(edit.Item1,edit.Item3);
        var bytes=Encoding.UTF8.GetBytes((bom?"\uFEFF":"")+b.ToString());
        var parsed=new SharedToml(bytes);
        foreach(var expected in check){
            string actual;parsed.Data.TryGetValue(expected.Key,out actual);
            if(actual!=expected.Value)throw new ContinuityError("配置回读不一致，已停止同步。");
        }
        return bytes;
    }
}
