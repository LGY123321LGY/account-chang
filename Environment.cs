using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

internal static class SharedSettings {
    // Never rewrite a user's TOML. Only handle the exact managed keyring template.
    internal const string Base="cli_auth_credentials_store = \"keyring\"";
    internal static string Render(string level){
        if(level!=null&&!new[]{"low","medium","high"}.Contains(level))throw new InvalidDataException();
        return Base+"\r\n"+(level==null?"":"model_reasoning_effort = \""+level+"\"\r\n");
    }
    internal static bool Matches(string text,string value){
        return text.Replace("\r\n","\n")==Render(value).Replace("\r\n","\n");
    }
    internal static void Update(string path,string previous,string next){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        string tmp=path+"."+Guid.NewGuid().ToString("N");
        try{
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var reader=new StreamReader(file,new UTF8Encoding(false,true))){
                string text=reader.ReadToEnd();
                if(Matches(text,next))return;
                if(!Matches(text,previous))throw new InvalidDataException();
                File.WriteAllText(tmp,Render(next),new UTF8Encoding(false));
                if(File.ReadAllText(path)!=text)throw new IOException();
                File.Replace(tmp,path,null);
            }
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public static void Apply(Vault vault,List<string> ids,string level){
        if(Official.BusyDesktop())throw new InvalidOperationException();
        var undo=new Stack<Action>();
        var old=vault.Joined;string before=vault.Effort;
        try{
            foreach(string id in old.Union(ids)){
                if(!vault.Accounts.Any(x=>x.Profile==id))throw new InvalidDataException();
                string file=Path.Combine(Official.Home(id),"config.toml");
                string from=old.Contains(id)?before:null,to=ids.Contains(id)?level:null;
                if(Matches(File.ReadAllText(file),to)){
                    if(from!=to)throw new InvalidDataException();
                    continue;
                }
                Update(file,from,to);
                undo.Push(()=>Update(file,to,from));
            }
            vault.Joined=ids;vault.Effort=level;vault.Save();
        }catch{
            vault.Joined=old;vault.Effort=before;
            while(undo.Count>0){try{undo.Pop()();}catch{Events.Write("settings.rollback_conflict");}}
            throw;
        }
    }
}
