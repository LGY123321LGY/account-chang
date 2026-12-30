const {DatabaseSync}=require("node:sqlite");
const fs=require("node:fs"), path=require("node:path"), cp=require("node:child_process");
const assert=require("node:assert/strict"), id=require("node:crypto").randomUUID;
const dir=fs.mkdtempSync(path.join(process.env.TEMP,"SwitchSidebar-"));
const projects=[id(),id()], threads=[id(),id(),id()], old=id(), local=id();
const roots=["alpha","beta"].map(s=>path.join(dir,s));
roots.forEach(d=>fs.mkdirSync(d));
const index=new DatabaseSync(path.join(dir,"state_5.sqlite"));
index.exec("CREATE TABLE projects(id,name,position INTEGER,created_at_ms INTEGER,updated_at_ms INTEGER); CREATE TABLE project_roots(project_id,path); CREATE TABLE threads(id,project_id,model_provider,archived,source)");
projects.forEach((key,i)=>{
  index.prepare("INSERT INTO projects VALUES (?,?,?,?,?)").run(key,"Root "+i,i,1,1);
  index.prepare("INSERT INTO project_roots VALUES (?,?)").run(key,roots[i]);
  index.prepare("INSERT INTO threads VALUES (?,?,'openai',0,'vscode')").run(threads[i],key);
});
index.prepare("INSERT INTO threads VALUES (?,?,'openai',0,'vscode')").run(threads[2],projects[0]);
index.close();
const globalDb=d=>path.join(dir,d,".codex-global-state.sqlite");
for(const d of ["source","target"]){
  fs.mkdirSync(path.join(dir,d));
  const db=new DatabaseSync(globalDb(d));
  db.exec("CREATE TABLE settings(scope TEXT,key TEXT,value TEXT,PRIMARY KEY(scope,key)) WITHOUT ROWID");
  const put=(k,v)=>db.prepare("INSERT INTO settings VALUES ('global',?,?)").run(k,JSON.stringify(v));
  if(d==="source")put("local-projects",{[old]:{id:old,name:"Alias",rootPaths:[roots[1]]}});
  else {
    put("local-projects",{[local]:{id:local,name:"Keep",rootPaths:[roots[0]]}});
    put("project-order",[local]);
    put("thread-project-assignments",{[threads[2]]:{projectKind:"remote",projectId:"remote"}});
    put("projectless-thread-ids",[threads[0],"other"]);
    put("other-field","untouched");
    db.exec("INSERT INTO settings VALUES ('other','local-projects','{}')");
  }
  db.close();
}
const test=cp.spawnSync(path.join(__dirname,"Check.exe"),["--lab-sidebar",dir],{encoding:"utf8"});
assert.equal(test.status,0,test.stdout+test.stderr);
console.log(test.stdout.trim());
const target=new DatabaseSync(globalDb("target"),{readOnly:true});
const get=k=>JSON.parse(target.prepare("SELECT value FROM settings WHERE scope='global' AND key=?").get(k).value);
assert.equal(get("local-projects")[local].name,"Keep");
const added=get("project-order")[1];
assert.equal(get("local-projects")[added].name,"Alias");
assert.equal(get("thread-project-assignments")[threads[2]].projectId,"remote");
assert.equal(get("thread-project-assignments")[threads[1]].projectId,added);
assert.equal(get("app-server-project-id-by-legacy-project-id-by-host")["local:"+path.join(dir,"target")][added],projects[1]);
assert.deepEqual(get("projectless-thread-ids"),["other"]);
assert.equal(get("other-field"),"untouched");
assert.equal(target.prepare("SELECT value FROM settings WHERE scope='other'").get().value,"{}");
target.close();
console.log("PASS local aliases, root mapping, thread grouping, separate cloud and owner state");
