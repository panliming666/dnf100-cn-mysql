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
  {characterId:202,accountId:"synthetic-b",name:"测试乙",level:95,online:false}
];
const snapshots={
  101:{bag:[{slot:3,item:41001,count:2,protect:false,level:7},{slot:19,item:41002,count:6,protect:true,level:null}],
    worn:[{slot:32,item:42001}],personal:[{slot:15,item:43001,count:4}],size:24,
    shared:[{slot:9,item:44001,count:11}],capacity:16},
  202:{bag:[],worn:[],personal:[],size:8,shared:[],capacity:8}
};
const career={jobs:[{id:0,name:"测试职业",branches:[{id:1,name:"测试分支",stages:[{id:0,name:"未觉醒"}]}]}],job:0,grow:1,level:100,sp:10,tp:0,tpBonus:0,skills:[]};
let mode="normal",cargoRequests=[],unexpected=[],heldResolve,heldStart;
let checks=0;
function check(condition,label){assert.ok(condition,label);checks++;console.log("PASS "+label);}
const dom=new JSDOM(fs.readFileSync(path.join(assets,"index.html"),"utf8"),{url:"https://gm.test/",runScripts:"outside-only"});
const context=dom.getInternalVMContext(),win=dom.window,doc=win.document;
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
  if(url==="/api/session"&&options.method==="GET")return reply({ok:true,username:"test-admin",csrf:"test-csrf"});
  if(url==="/api/command"&&options.method==="POST"){
    assert.equal(options.headers["X-CSRF-Token"],"test-csrf","read must use existing CSRF flow");
    const body=JSON.parse(options.body),p=body.payload;
    if(body.requestId)unexpected.push(body.operation);
    if(body.operation==="gm-panel"&&p.panel==="cargo"){
      cargoRequests.push(body);
      if(mode==="hold"){heldStart();await new Promise(resolve=>{heldResolve=resolve;});}
      if(mode==="expired")return reply({ok:false,error:"模拟会话失效"},401);
      if(mode==="malformed")return reply({ok:true,data:{panel:"cargo",data:{bag:[]}}});
      return reply({ok:true,data:{panel:"cargo",token:"snapshot-"+p.characterId,data:snapshots[p.characterId]}});
    }
    const value=({
      status:{backend:"mysql",accounts:2},
      characters:roles,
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
  check(unexpected.length===0,"no unexpected operations or write requests");
  console.log("GM_INVENTORY_DOM_PASS "+checks+" assertions");
}
main().catch(error=>{console.error(error);process.exitCode=1;}).finally(()=>win.close());
