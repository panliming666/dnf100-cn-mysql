"use strict";

// Node.js 20+ and jsdom 27.4.0. Executes the real GM HTML and scripts with
// synthetic API responses. No network, real server, or player DB is used.
const assert=require("node:assert/strict");
const fs=require("node:fs");
const path=require("node:path");
const vm=require("node:vm");
const {JSDOM}=require("jsdom");

const assets=path.resolve(__dirname,"../../100CN/02-开发源码/精灵的诗歌/src/FreshRoot/RemoteGm");
const roles=[
  {characterId:101,accountId:"synthetic-a",name:"测试甲",level:100,online:false},
  {characterId:202,accountId:"synthetic-b",name:"测试乙",level:95,online:true}
];
const snapshots={
  101:{bag:[{slot:3,item:41001,count:2,protect:false,level:7},{slot:19,item:41002,count:6,protect:true,level:null}],
    worn:[{slot:32,item:42001}],personal:[{slot:15,item:43001,count:4}],size:24,
    shared:[{slot:9,item:44001,count:11}],capacity:16},
  202:{bag:[],worn:[],personal:[],size:8,shared:[],capacity:8}
};
const career={jobs:[{id:0,name:"测试职业",branches:[{id:1,name:"测试分支",stages:[{id:0,name:"未觉醒"}]}]}],job:0,grow:1,level:100,sp:10,tp:0,tpBonus:0,skills:[]};
let mode="normal",cargoRequests=[],unexpected=[],heldResolve,heldStart,roleRows=roles,requests=[],writes=[];
let checks=0;
function check(condition,label){assert.ok(condition,label);checks++;console.log("PASS "+label);}
const dom=new JSDOM(fs.readFileSync(path.join(assets,"index.html"),"utf8"),{url:"https://gm.test/",runScripts:"outside-only"});
const context=dom.getInternalVMContext(),win=dom.window,doc=win.document;
win.HTMLDialogElement.prototype.showModal=function(){this.open=true;};
win.HTMLDialogElement.prototype.close=function(){this.open=false;};
Object.defineProperty(win.crypto,"randomUUID",{value:()=> "00000000-0000-4000-8000-000000000001"});
const byId=id=>doc.getElementById(id);
const evaluate=source=>vm.runInContext(source,context);
const rows=()=>Array.from(doc.querySelectorAll("#inventory-rows tr"));
const status=()=>byId("inventory-status").textContent;
const text=(entry,cell)=>cell===undefined?entry.textContent:entry.cells[cell].textContent;
function selectContainer(value){const el=byId("inventory-container");el.value=value;el.dispatchEvent(new win.Event("change"));}
function filter(value){const el=byId("inventory-filter");el.value=value;el.dispatchEvent(new win.Event("input"));}
function clickRole(name){const role=Array.from(byId("roles").querySelectorAll("button")).find(x=>x.textContent.includes(name));assert.ok(role);role.click();}
async function waitIdle(){
  for(let i=0;i<200;i++){if(!evaluate("busy"))return;await new Promise(resolve=>setImmediate(resolve));}
  throw new Error("GM page remained busy");
}
win.fetch=async (url,options)=>{
  const reply=(data,status=200)=>({ok:status>=200&&status<300,status,json:async()=>data});
  assert.equal(options.credentials,"same-origin");
  if(url==="/api/session")return reply({ok:true,username:"test-admin",csrf:"test-csrf"});
  if(url==="/api/logout")return reply({ok:true});
  if(url==="/api/command"&&options.method==="POST"){
    assert.equal(options.headers["X-CSRF-Token"],"test-csrf","read must use existing CSRF flow");
    const body=JSON.parse(options.body),p=body.payload;
    requests.push(body);
    if(body.requestId){writes.push(body);return reply({ok:true,data:{message:"synthetic receipt"}});}
    if(body.operation==="gm-panel"&&p.panel==="cargo"){
      cargoRequests.push(body);
      if(mode==="hold"){heldStart();await new Promise(resolve=>{heldResolve=resolve;});}
      if(mode==="expired")return reply({ok:false,error:"模拟会话失效"},401);
      if(mode==="malformed")return reply({ok:true,data:{panel:"cargo",data:{bag:[]}}});
      return reply({ok:true,data:{panel:"cargo",token:"snapshot-"+p.characterId,data:snapshots[p.characterId]}});
    }
    if(body.operation==="gm-panel"&&p.panel==="careers"&&mode==="hold-career"){heldStart();await new Promise(resolve=>{heldResolve=resolve;});}
    const value=({
      status:{backend:"mysql",accounts:2},
      characters:roleRows,
      "gold-status":{gold:100},
      "cera-status":{cera:5},
      "fatigue-status":{remaining:100,maximum:156},
      "gm-panel":{panel:"careers",data:career,token:"career"},
      "task-list":{grades:[],rows:[],page:1,pages:1,total:0,activeCount:0,completedCount:0},
      "quest-ticket-list":[]
    })[body.operation];
    if(value===undefined){unexpected.push(body.operation);return reply({ok:false,error:"未预期操作"},400);}
    return reply({ok:true,data:value});
  }
  unexpected.push(url);return reply({ok:false},404);
};
async function main(){
  vm.runInContext(fs.readFileSync(path.join(assets,"app.js"),"utf8"),context,{filename:"app.js"});
  vm.runInContext(fs.readFileSync(path.join(assets,"management.js"),"utf8"),context,{filename:"management.js"});
  await waitIdle();
  check(cargoRequests.length===0&&rows().length===0&&byId("inventory-details").hidden,
    "initial page does not query or expose an old inventory");

  check(evaluate("selected===null")&&requests.every(x=>!("characterId" in x.payload)),"initial authenticated refresh never implicitly selects a role or loads role-specific views");
  clickRole("测试甲");await waitIdle();
  byId("inventory-refresh").click();await waitIdle();
  check(cargoRequests.length===1&&cargoRequests[0].operation==="gm-panel"&&cargoRequests[0].payload.characterId===101&&!cargoRequests[0].requestId,
    "only existing read command targets selected character");
  check(status().includes("synthetic-a")&&status().includes("#101"),"snapshot identifies role and account");
  check(rows().length===2&&text(rows()[0]).includes("41001")&&text(rows()[1]).includes("受保护"),"sparse bag rows and protection are displayed");
  check(text(rows()[1],0)==="19","original slot preserved rather than compacted");
  filter("41002");
  check(rows().length===1&&text(rows()[0]).includes("41002"),"filter selects matching item");
  filter("no-hit");
  check(rows().length===0&&!byId("inventory-empty").hidden,"empty filter result clears rows");
  filter("");
  selectContainer("worn");
  check(rows().length===1&&text(rows()[0]).includes("42001")&&text(rows()[0],2)==="—","worn count remains unspecified");
  selectContainer("personal");
  check(rows().length===1&&text(rows()[0]).includes("43001")&&byId("inventory-capacity").textContent.includes("容量 24"),"personal warehouse item and own capacity");
  selectContainer("shared");
  check(rows().length===1&&text(rows()[0]).includes("44001")&&byId("inventory-capacity").textContent.includes("容量 16"),"account warehouse is distinct");

  clickRole("测试乙");await waitIdle();
  check(rows().length===0&&byId("inventory-details").hidden,"switching character invalidates previous snapshot");
  selectContainer("bag");
  byId("inventory-refresh").click();await waitIdle();
  check(cargoRequests.at(-1).payload.characterId===202&&status().includes("synthetic-b")&&!byId("inventory-empty").hidden,"empty bag belongs to new account");

  clickRole("测试甲");await waitIdle();
  // Force a synthetic role change while a read is held. The UI usually
  // serializes button clicks; verify the delayed-response guard independently.
  mode="hold";
  const started=new Promise(resolve=>{heldStart=resolve;});
  byId("inventory-refresh").click();await started;
  await evaluate("selected=people.find(role=>role.characterId===202);loadRole()");
  heldResolve();await waitIdle();mode="normal";
  check(rows().length===0&&byId("inventory-details").hidden,"delayed response cannot repaint a different role");

  mode="malformed";
  byId("inventory-refresh").click();await waitIdle();
  check(rows().length===0&&byId("inventory-details").hidden&&status().includes("失败"),"incomplete response is not silently shown as empty");
  mode="normal";
  clickRole("测试甲");await waitIdle();
  byId("inventory-refresh").click();await waitIdle();
  check(rows().length===2,"valid snapshot recovered");
  mode="expired";
  byId("inventory-refresh").click();await waitIdle();
  check(!byId("login").hidden&&rows().length===0&&byId("inventory-details").hidden&&!status().includes("synthetic-a"),"expired authentication clears old inventory and role label");
  check(unexpected.length===0&&writes.length===0,"no unexpected operations or write requests");
  check(evaluate("selected===null&&people.length===0&&careerView===null&&taskView===null")&&byId("career-skills").children.length===0&&byId("task-rows").children.length===0&&byId("mail-form").elements.itemId.value==="","expired session clears role identities, old tokens, task/career rows and mail draft");
  // Reauthenticate against the synthetic API. No role chosen until explicit input.
  byId("login-form").elements.username.value="test-admin";byId("login-form").elements.password.value="synthetic-password";
  byId("login-form").dispatchEvent(new win.Event("submit",{bubbles:true,cancelable:true}));await waitIdle();mode="normal";
  check(evaluate("selected===null")&&!byId("workspace").hidden,"new session cannot inherit previous selection");
  clickRole("测试甲");await waitIdle();
  const initial=requests.length;
  const mail=byId("mail-form");mail.elements.itemId.value="3300";mail.elements.count.value="2";
  function roleFilter(text){byId("search").value=text;byId("search").dispatchEvent(new win.Event("input"));}
  function presence(value){byId("role-presence").value=value;byId("role-presence").dispatchEvent(new win.Event("change"));}
  const names=()=>Array.from(byId("roles").querySelectorAll("strong"),e=>e.textContent);
  roleFilter("#202");check(names().join(",")==="测试乙"&&evaluate("selected.characterId")===101&&byId("role-filter-status").textContent.includes("当前操作目标仍保留"),"exact local row id matches another role without switching recipient");
  roleFilter("synthetic-B，#101");check(names().length===2,"multi-term OR matches real account or exact role id");
  presence("online");check(names().join(",")==="测试乙"&&evaluate("selected.characterId")===101,"online filter retains explicitly selected offline target");
  roleFilter("UID:101");check(names().length===0,"native UID spelling is not conflated with local role id");
  presence("all");roleFilter("missing");check(names().length===0&&mail.elements.itemId.value==="3300","zero matches retains original role draft");
  byId("role-filter-reset").click();check(names().length===2&&requests.length===initial&&writes.length===0,"all filters and reset are client-only, no hidden read/write");
  mail.dispatchEvent(new win.Event("submit",{bubbles:true,cancelable:true}));
  check(byId("review").open&&byId("review-target").textContent.includes("synthetic-a")&&byId("review-target").textContent.includes("#101"),"existing manual review labels exact selected role and account");
  byId("cancel").click();await new Promise(resolve=>setImmediate(resolve));
  check(writes.length===0,"cancelled review sends no request");
  // Same numeric role ID replaced by another account must invalidate the original selection.
  roleRows=[{...roles[0],accountId:"synthetic-replaced",name:"新账号"},roles[1]];
  byId("refresh").click();await waitIdle();
  check(evaluate("selected===null&&careerView===null&&taskView===null")&&mail.elements.itemId.value===""&&byId("role-name").textContent==="选择一个角色","refresh with recycled role ID clears old subject and draft, no fallback");
  const invalidRequests=requests.length;
  mail.elements.itemId.value="3300";mail.dispatchEvent(new win.Event("submit",{bubbles:true,cancelable:true}));
  check(!byId("review").open&&requests.length===invalidRequests&&writes.length===0,"no selected role means no confirmation or command");
  // Cross-account stale career response for the same numeric local ID.
  roleRows=roles;byId("refresh").click();await waitIdle();clickRole("测试甲");await waitIdle();
  mode="hold-career";const careerStarted=new Promise(resolve=>{heldStart=resolve;});
  byId("career-refresh").click();await careerStarted;
  evaluate('people=[{...selected,accountId:"synthetic-new-account"}];setSelected(people[0])');
  heldResolve();await waitIdle();mode="normal";
  check(evaluate("careerView===null")&&byId("career-job").children.length===0,"delayed career result cannot repaint recycled role id belonging to a new account");
  byId("refresh").click();await waitIdle();clickRole("测试乙");await waitIdle();
  mail.elements.itemId.value="3300";mail.elements.count.value="2";
  mail.dispatchEvent(new win.Event("submit",{bubbles:true,cancelable:true}));
  check(byId("review-target").textContent.includes("synthetic-b")&&byId("review").open,"explicit click selects only requested new target");
  byId("confirm").click();await waitIdle();await new Promise(resolve=>setImmediate(resolve));await waitIdle();
  check(writes.length===1&&writes[0].operation==="mail"&&writes[0].payload.accountId==="synthetic-b"&&writes[0].payload.characterId===202&&!!writes[0].requestId,"one explicit synthetic write retains existing requestId and exact target, no expanded operation");
  // Old confirmation cancelled when selection/session becomes invalid.
  mail.elements.itemId.value="3300";mail.dispatchEvent(new win.Event("submit",{bubbles:true,cancelable:true}));
  check(byId("review").open,"second synthetic review exists before invalidation");
  evaluate("showSession(null)");await new Promise(resolve=>setImmediate(resolve));
  check(!byId("review").open&&writes.length===1&&evaluate("selected===null&&careerView===null&&taskView===null"),"session invalidation cancels open review and old tokens without sending");
  console.log("GM_INVENTORY_DOM_PASS "+checks+" assertions");
}
main().catch(error=>{console.error(error);process.exitCode=1;}).finally(()=>win.close());
