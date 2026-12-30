// Offline integration test. Run with Node 24 and a signed local Codex CLI.
const fs = require("node:fs");
const path = require("node:path");
const http = require("node:http");
const readline = require("node:readline");
const cp = require("node:child_process");
const assert = require("node:assert/strict");
const { DatabaseSync } = require("node:sqlite");
const exe = process.argv[2];
assert(exe && path.isAbsolute(exe), "Expected absolute Codex CLI path");
const root = fs.mkdtempSync(path.join(process.env.TEMP, "SwitchLab-"));
let number = 0;
const server = http.createServer((req, res) => {
  req.resume();
  if (!req.url.endsWith("/responses")) return res.writeHead(404).end();
  res.writeHead(200, { "Content-Type": "text/event-stream" });
  let sequence = 0;
  function emit(type, fields) {
    const data = {type, sequence_number: sequence++, ...fields};
    res.write("event: " + type + "\ndata: " + JSON.stringify(data) + "\n\n");
  }
  const response = {object: "response", id: "resp_"+number, created_at: Math.floor(Date.now()/1000), status:"in_progress", output:[]};
  const msg = {id: "msg_"+number, type:"message", role:"assistant", status:"completed",
    content:[{type:"output_text", text:"LAB-REPLY-"+number, annotations:[]}]};
  emit("response.created", {response});
  emit("response.output_item.added", {output_index:0, item:{...msg, status:"in_progress",content:[]}});
  emit("response.output_text.delta", {output_index:0,item_id:msg.id,content_index:0,delta:msg.content[0].text});
  emit("response.output_item.done", {output_index:0,item:msg});
  emit("response.completed", {response:{...response,status:"completed",output:[msg],
    usage:{input_tokens:10,output_tokens:5,total_tokens:15}}});
  res.end();
});

async function client(side, slot, task) {
  const home = path.join(root,side);
  fs.mkdirSync(home,{recursive:true});
  const env = {CODEX_HOME:home,CODEX_SQLITE_HOME:path.join(root,slot)};
  for (const key of ["LOCALAPPDATA","SystemRoot","USERPROFILE","TEMP","TMP","PATH","APPDATA","COMSPEC","PATHEXT"])
    if (process.env[key]) env[key] = process.env[key];
  fs.writeFileSync(path.join(home,"config.toml"), [
    'model_provider = "lab"', 'model = "gpt-5"', '[model_providers.lab]', 'name = "local test"',
    'base_url = "http://127.0.0.1:'+server.address().port+'/v1"', 'wire_api = "responses"', 'requires_openai_auth = false'
  ].join("\n"));
  const proc = cp.spawn(exe,["app-server","--listen","stdio://"],{cwd:root,env,windowsHide:true});
  proc.stderr.resume();
  const closed = new Promise(resolve => proc.once("close",resolve));
  const send = value => proc.stdin.write(JSON.stringify(value)+"\n");
  let next = 0;
  const pending = new Map();
  readline.createInterface({input:proc.stdout}).on("line",line=>{
    const obj = JSON.parse(line);
    if (!obj.method && pending.has(obj.id)) pending.get(obj.id)(obj);
  });
  function call(method,params) {
    return new Promise((resolve,reject)=>{
      const id=++next;
      const timer=setTimeout(()=>reject(Error("Timeout: "+method)),20000);
      pending.set(id, obj=>{
        clearTimeout(timer);
        pending.delete(id);
        if (obj.error) reject(Error(method+" "+obj.error.code));
        else resolve(obj.result);
      });
      send({id,method,params});
    });
  }
  try {
    await call("initialize",{clientInfo:{name:"codex_switcher_lab",version:"0.11.1"},capabilities:{experimentalApi:true}});
    send({method:"initialized"});
    await task(call);
  } finally {
    proc.stdin.end();
    await closed;
  }
}

async function run() {
  await new Promise(resolve=>server.listen(0,"127.0.0.1",resolve));
  let projectId,threadId;
  const slots=["A","B","C"];
  for (const side of ["A","B","A"]) {
    const slot=slots[number];
    if (number) {
      if(number===1){
        const db=new DatabaseSync(path.join(root,"A","state_5.sqlite"));
        const insert=db.prepare("INSERT INTO threads(id,rollout_path,created_at,updated_at,source,model_provider,cwd,title,sandbox_policy,approval_mode) VALUES (?,?,?,?,?,?,?,?,?,?)");
        for(const [provider,time] of [["custom",100],["lab",0]])
          insert.run(require("node:crypto").randomUUID(),"excluded",0,time,"vscode",provider,root,"excluded","read-only","never");
        db.close();
      }
      const result=cp.spawnSync(path.join(__dirname,"Check.exe"),["--lab-snapshot",root,slots[number-1],slot],{encoding:"utf8"});
      assert.equal(result.status,0,result.stdout);
      const db=new DatabaseSync(path.join(root,slot,"state_5.sqlite"),{readOnly:true});
      assert.equal(db.prepare("SELECT count(*) AS n FROM threads").get().n,1);
      assert.equal(db.prepare("SELECT count(*) AS n FROM threads WHERE model_provider!='lab'").get().n,0);
      db.close();
    }
    await client(side,slot,async call=>{
      const policy={approvalPolicy:"never",sandbox:"read-only"};
      let thread;
      if (!threadId) {
        const p=await call("project/import",{name:"test",roots:[{path:root}],idempotencyKey:"test-a",threads:[]});
        projectId=p.project.id;
        thread=(await call("thread/start",{projectId,cwd:root,ephemeral:false,...policy})).thread;
        threadId=thread.id;
      } else {
        thread=(await call("thread/resume",{threadId,excludeTurns:true,...policy})).thread;
      }
      assert.equal(thread.modelProvider,"lab");
      assert.equal(thread.id,threadId);
      assert.equal(thread.projectId,projectId);
      const history=async ()=>(await call("thread/turns/list",{threadId,itemsView:"full",sortDirection:"asc"})).data;
      if(number)assert.equal((await history()).length,number);
      number++;
      await call("turn/start",{threadId,input:[{type:"text",text:"LAB-QUESTION-"+number}]});
      for (let i=0;i<40;i++) {
        await new Promise(resolve=>setTimeout(resolve,250));
        const rows=await history();
        if(rows.length!==number || rows[number-1].status!=="completed")continue;
        rows.forEach((row,n)=>{
          const text=JSON.stringify(row);
          assert(text.includes("LAB-QUESTION-"+(n+1)) && text.includes("LAB-REPLY-"+(n+1)));
        });
        console.log("PASS simulated profile",side,"same project, thread and full turns:",number);
        return;
      }
      throw Error("No completed local turn");
    });
  }
}
run().finally(()=>server.close());
