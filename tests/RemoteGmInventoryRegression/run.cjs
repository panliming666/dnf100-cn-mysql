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
let mode="normal",cargoRequests=[],unexpected=[],heldResolve,heldStart,roleRows=roles,requests=[],writes=[],inboxRequests=[],countsRequests=[];
let giftCapability, giftRequests=[], giftRevision=7;
const mockGiftTemplate=()=>({enabled:true,title:"合成标题",body:"合成邮件正文",gold:0,attachments:[]});
let giftCampaigns=[{id:5,name:"活动<img src=x onerror=bad()>",enabled:true,claimScope:1,
  startUtc:"2026-12-24T08:00:00+08:00",endUtc:null,newCharacterGift:mockGiftTemplate(),existingCharacterGift:mockGiftTemplate()}];
function mockGiftView(){
  return {revision:giftRevision,campaigns:structuredClone(giftCampaigns),
    counts:giftCampaigns.map(c=>({campaignId:c.id,pending:1,delivered:2,failed:0})),
    reservations:[{scopeKey:"secret-account-should-not-render",accountId:"private-recipient"}]};
}
let checks=0;
function check(condition,label){assert.ok(condition,label);checks++;console.log("PASS "+label);}
const dom=new JSDOM(fs.readFileSync(path.join(assets,"index.html"),"utf8"),{url:"https://gm.test/",runScripts:"outside-only"});
const context=dom.getInternalVMContext(),win=dom.window,doc=win.document;
win.HTMLDialogElement.prototype.showModal=function(){this.open=true;};
win.HTMLDialogElement.prototype.close=function(){this.open=false;};
let uuidCount=0;
Object.defineProperty(win.crypto,"randomUUID",{value:()=> "00000000-0000-4000-8000-"+String(++uuidCount).padStart(12,"0")});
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
  if(url==="/api/session")return reply({ok:true,username:"test-admin",csrf:"test-csrf",giftCampaignsEnabled:giftCapability});
  if(url==="/api/logout")return reply({ok:true});
  if(url==="/api/command"&&options.method==="POST"){
    assert.equal(options.headers["X-CSRF-Token"],"test-csrf","read must use existing CSRF flow");
    const body=JSON.parse(options.body),p=body.payload;
    requests.push(body);
    if(body.operation==="gift-campaigns-read"){
      giftRequests.push(body);assert.deepEqual(p,{});assert.equal(body.requestId,undefined);
      if(mode==="hold-gift"){heldStart();await new Promise(resolve=>{heldResolve=resolve;});}
      if(mode==="expired-gift")return reply({ok:false,error:"会话失效"},401);
      const view=mockGiftView();
      if(mode==="bad-gift-view")view.counts[0].campaignId=999;
      return reply({ok:true,data:view});
    }
    if(body.operation==="gift-campaigns-save"){
      giftRequests.push(body);writes.push(body);
      assert.ok(body.requestId);assert.deepEqual(Object.keys(p).sort(),["campaign","confirmActive","revision"]);
      assert.equal(p.revision,giftRevision);
      if(mode==="failed-gift-save")return reply({ok:false,error:"模拟CAS拒绝"});
      const campaign=structuredClone(p.campaign);
      campaign.startUtc??="2026-12-24T08:00:00+08:00";
      if(campaign.id===0){assert.equal(campaign.enabled,false);campaign.id=6;giftCampaigns.push(campaign);}
      else giftCampaigns=giftCampaigns.map(c=>c.id===campaign.id?campaign:c);
      giftRevision++;
      return reply({ok:true,data:mockGiftView(),requestId:mode==="wrong-gift-receipt"?"wrong":body.requestId});
    }
    if(body.requestId){writes.push(body);return reply({ok:true,data:{message:"synthetic receipt"}});}
    if(body.operation==="gm-counts"){
      countsRequests.push(body);
      if(mode==="hold-counts"){heldStart();await new Promise(resolve=>{heldResolve=resolve;});}
      if(mode==="expired-counts")return reply({ok:false,error:"管理计数会话失效"},401);
      const rows=[
        ["oculus_daily","洞察之眼 · 每日入场",1],["oculus_weekly","洞察之眼 · 每周入场",3],
        ["oculus_reward_weekly","洞察之眼 · 每周翻牌",2],["oculus_abyss_reward_daily","洞察之眼 · 深渊每日奖励",1],
        ["fiend_daily","魔界大战 · 每日入场",1],["fiend_weekly","魔界大战 · 每周入场",1],
        ["exile_daily","流放者山脉 · 每日入场",1],["exile_weekly","流放者山脉 · 每周入场",2],
        ["exile_boss_reward_weekly","流放者山脉 · 首领奖励",1],["exile_card_weekly","流放者山脉 · 翻牌奖励",1],
        ["blackcrow_daily","黑鸦之境 · 每日入场",1],["blackcrow_weekly","黑鸦之境 · 每周入场",2],
        ["blackcrow_reward_weekly","黑鸦之境 · 每周翻牌",1],["blackcrow_final_daily","黑鸦之境 · 每日最终奖励",1],
        ["blackcrow_daily_522","黑鸦之境 · 每日 522",1],["blackcrow_daily_523","黑鸦之境 · 每日 523",1],
        ["blackcrow_daily_524","黑鸦之境 · 每日 524",1],["blackcrow_daily_525","黑鸦之境 · 每日 525",1]
      ].map(([key,label,limit],i)=>({key,label,limit,value:p.characterId===101?([0,1,2,5][i]??0):0}));
      const view={day:mode==="bad-counts-day"?"20260230":"20261224",counts:rows};
      if(mode==="unsafe-count-label")rows[0].label="<img src=x onerror=bad()> 原生标记";
      if(mode==="duplicate-counts")rows[17].key=rows[0].key;
      if(mode==="negative-counts")rows[1].value=-1;
      if(mode==="short-counts")rows.pop();
      return reply({ok:true,data:view});
    }
    if(body.operation==="inbox"){
      inboxRequests.push(body);
      if(mode==="hold-inbox"){heldStart();await new Promise(resolve=>{heldResolve=resolve;});}
      if(mode==="expired-inbox")return reply({ok:false,error:"邮箱会话失效"},401);
      const target=roleRows.find(r=>r.characterId===p.characterId),first=p.characterId===101;
      const mail=(mailId,title,sender,extra={})=>({mailId,title,sender,body:"hidden-body <script>bad()</script>",
        gold:0,cera:0,read:false,claimed:false,expired:false,createdAt:1700000000,expiresAt:1800000000,items:[],...extra});
      const mails=first?[mail(9007199254740992,"标题<img src=x onerror=bad()>","甲<svg onload=bad()>",{items:[{itemId:3300,count:24,claimed:false}]}),
        mail(201,"第二封","乙",{read:true,claimed:true,expired:true,gold:5,cera:3,items:[{itemId:3221,count:1,claimed:true}]}),
        ...Array.from({length:198},(_,i)=>mail(200-i,"普通记录 "+i,"合成发件人",{read:true,claimed:true}))]:[];
      const result={characterId:p.characterId,accountId:mode==="wrong-inbox-owner"?"wrong-owner":target?.accountId,
        name:target?.name,level:target?.level,inbox:{characterId:p.characterId,total:first?203:0,unread:first?3:0,mails}};
      if(mode==="malformed-inbox")result.inbox.mails=[];
      return reply({ok:true,data:result});
    }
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
  // New existing-button projection tests begin with a fresh synthetic session.
  mode="normal";byId("login-form").elements.username.value="test-admin";byId("login-form").elements.password.value="synthetic-password";
  byId("login-form").dispatchEvent(new win.Event("submit",{bubbles:true,cancelable:true}));await waitIdle();
  check(inboxRequests.length===0&&byId("inbox-details").hidden,"initial/new session makes no hidden inbox call");
  clickRole("测试甲");await waitIdle();
  check(inboxRequests.length===0,"explicit selection does not automatically query inbox");
  byId("inbox").click();await waitIdle();
  const mailRows=()=>Array.from(byId("inbox-rows").querySelectorAll("tr"));
  check(inboxRequests.length===1&&inboxRequests[0].operation==="inbox"&&inboxRequests[0].payload.characterId===101&&
      inboxRequests[0].payload.accountId==="synthetic-a"&&!inboxRequests[0].requestId,
      "existing explicit button uses the exact existing authenticated inbox command");
  check(mailRows().length===200&&byId("inbox-count").textContent.includes("203 封")&&byId("inbox-count").textContent.includes("最多200")&&
      byId("inbox-count").textContent.includes("不是完整历史"),"recent200 table clearly distinguishes total 203 and no history pagination");
  check(byId("inbox-status").textContent.includes("synthetic-a")&&byId("inbox-status").textContent.includes("#101"),"mail snapshot identifies exact role and account");
  check(mailRows()[0].textContent.includes("标题<img src=x onerror=bad()>")&&mailRows()[0].textContent.includes("#3300 × 24")&&
      !byId("inbox-details").querySelector("img,svg,script")&&!byId("inbox-details").textContent.includes("hidden-body"),
      "sender/title/attachment text is safe DOM and body not newly shown");
  check(mailRows()[0].textContent.includes("编号无法精确显示")&&!mailRows()[0].textContent.includes("9007199254740992"),"unsafe JSON integer never masquerades as exact mail identifier");
  function queryMail(v){byId("inbox-query").value=v;byId("inbox-query").dispatchEvent(new win.Event("input"));}
  function mailState(v){byId("inbox-state").value=v;byId("inbox-state").dispatchEvent(new win.Event("change"));}
  const mailRequests=requests.length;
  queryMail("#201");check(mailRows().length===1&&mailRows()[0].textContent.includes("已过期")&&mailRows()[0].textContent.includes("#3221 × 1"),"exact safe ID filter displays existing status and attachment flags");
  queryMail("#9007199254740992");check(mailRows().length===0&&!byId("inbox-empty").hidden,"rounded unsafe identifier is not searchable as exact id");
  queryMail("");mailState("unread");check(mailRows().length===1&&mailRows()[0].textContent.includes("未读"),"unread filter uses actual read and expiry flags");
  byId("inbox-filter-reset").click();check(mailRows().length===200&&requests.length===mailRequests&&writes.length===1,"all local mailbox filters cause zero API requests or new writes");
  clickRole("测试乙");await waitIdle();
  check(mailRows().length===0&&byId("inbox-details").hidden,"switching role clears older inbox snapshot");
  byId("inbox").click();await waitIdle();
  check(mailRows().length===0&&!byId("inbox-details").hidden&&!byId("inbox-empty").hidden&&byId("inbox-status").textContent.includes("synthetic-b"),"zero mail result belongs to new selected account");
  mode="wrong-inbox-owner";byId("inbox").click();await waitIdle();
  check(mailRows().length===0&&byId("inbox-details").hidden&&byId("inbox-status").textContent.includes("失败"),"mismatched account response is refused");
  clickRole("测试甲");await waitIdle();mode="malformed-inbox";byId("inbox").click();await waitIdle();
  check(mailRows().length===0&&byId("inbox-details").hidden,"incomplete recent-page result is never falsely shown as empty");
  mode="hold-inbox";const inboxStarted=new Promise(resolve=>{heldStart=resolve;});
  byId("inbox").click();await inboxStarted;
  evaluate("setSelected(people.find(r=>r.characterId===202))");
  heldResolve();await waitIdle();mode="normal";
  check(mailRows().length===0&&byId("inbox-details").hidden,"delayed inbox response cannot repaint another selected role");
  byId("inbox").click();await waitIdle();mode="expired-inbox";byId("inbox").click();await waitIdle();
  check(!byId("login").hidden&&mailRows().length===0&&byId("inbox-details").hidden&&!byId("inbox-status").textContent.includes("synthetic-b"),"mailbox session expiration clears old rows and owner");
  check(inboxRequests.every(r=>!r.requestId&&Object.keys(r.payload).sort().join(",")==="accountId,characterId")&&
      writes.length===1&&unexpected.length===0,"new inbox table never requests a cursor, changes mail, or widens operation set");
  // Native management counters are not the complete raid/history system.
  mode="normal";byId("login-form").elements.username.value="test-admin";byId("login-form").elements.password.value="synthetic-password";
  byId("login-form").dispatchEvent(new win.Event("submit",{bubbles:true,cancelable:true}));await waitIdle();
  check(countsRequests.length===0&&byId("counts-details").hidden,"new session never reads management counters implicitly");
  byId("read-counts").click();await waitIdle();
  check(countsRequests.length===0&&byId("counts-details").hidden,"no explicitly selected character means no counters read");
  clickRole("测试甲");await waitIdle();
  check(countsRequests.length===0,"selection loads ordinary views without new counters request");
  byId("read-counts").click();await waitIdle();
  const countRows=()=>Array.from(byId("counts-rows").querySelectorAll("tr"));
  const cell=(r,i)=>countRows()[r].cells[i].textContent;
  check(countsRequests.length===1&&countsRequests[0].operation==="gm-counts"&&countsRequests[0].payload.characterId===101&&
      countsRequests[0].payload.accountId==="synthetic-a"&&!countsRequests[0].requestId,
      "one explicit click uses existing authorized gm-counts read and exact role payload");
  check(countRows().length===18&&byId("counts-status").textContent.includes("synthetic-a")&&byId("counts-day").textContent.includes("2026-12-24"),
      "all eighteen current native returned counters and server day are labelled");
  check(cell(0,0).includes("洞察之眼 · 每日入场")&&cell(0,1)==="每日"&&cell(0,2)==="0"&&cell(0,3)==="1"&&cell(0,4)==="1",
      "unused daily management counter has its full management-table remainder");
  check(cell(1,1)==="每周"&&cell(1,2)==="1"&&cell(1,3)==="3"&&cell(1,4)==="2",
      "partially used weekly counter subtracts actual server values");
  check(cell(2,2)==="2"&&cell(2,3)==="2"&&cell(2,4)==="0"&&cell(3,2)==="5"&&cell(3,3)==="1"&&cell(3,4)==="0",
      "full and over-limit actual used values remain visible; no negative remainder or silently rewritten limit");
  check(byId("counts-details").textContent.includes("不代表实际入场资格")&&byId("counts-details").textContent.includes("历史通关记录")&&
      !byId("counts-details").querySelector("button,input,select"),"display is management-only, not admission, full raid history or write controls");
  mode="unsafe-count-label";byId("read-counts").click();await waitIdle();
  check(countRows()[0].textContent.includes("<img src=x onerror=bad()>")&&!byId("counts-details").querySelector("img,script,svg"),
      "backend label remains safe literal DOM text");
  for(const badMode of ["bad-counts-day","duplicate-counts","negative-counts","short-counts"]){
    mode=badMode;byId("read-counts").click();await waitIdle();
    check(countRows().length===0&&byId("counts-details").hidden&&byId("counts-status").textContent.includes("失败"),"malformed native counter snapshot rejected: "+badMode);
  }
  mode="normal";byId("read-counts").click();await waitIdle();clickRole("测试乙");await waitIdle();
  check(countRows().length===0&&byId("counts-details").hidden&&!byId("counts-status").textContent.includes("synthetic-a"),"role change clears old counters and owner label");
  mode="hold-counts";const countsStarted=new Promise(resolve=>{heldStart=resolve;});
  byId("read-counts").click();await countsStarted;
  evaluate('people=[{...selected,accountId:"synthetic-other-owner"}];setSelected(people[0])');
  heldResolve();await waitIdle();mode="normal";
  check(countRows().length===0&&byId("counts-details").hidden,"late response cannot repaint reused role id from another account");
  byId("refresh").click();await waitIdle();clickRole("测试甲");await waitIdle();
  byId("read-counts").click();await waitIdle();const preResetReads=countsRequests.length,preResetWrites=writes.length;
  byId("reset-counts").click();
  check(byId("review").open&&writes.length===preResetWrites&&byId("review-target").textContent.includes("synthetic-a"),"existing restore confirmation still requires explicit approval");
  byId("confirm").click();await new Promise(resolve=>setImmediate(resolve));await waitIdle();
  check(writes.length===preResetWrites+1&&writes.at(-1).operation==="gm-count-reset"&&writes.at(-1).payload.characterId===101&&
      writes.at(-1).payload.accountId==="synthetic-a"&&countsRequests.length===preResetReads&&byId("counts-details").hidden,
      "exact existing restore request only after confirmation, invalidates old view without hidden extra counter fetch");
  byId("read-counts").click();await waitIdle();mode="expired-counts";byId("read-counts").click();await waitIdle();
  check(!byId("login").hidden&&countRows().length===0&&byId("counts-details").hidden&&!byId("counts-status").textContent.includes("synthetic-a"),
      "expired session clears counter table and owner label");
  check(countsRequests.every(r=>!r.requestId&&Object.keys(r.payload).sort().join(",")==="accountId,characterId")&&
      writes.length===2&&unexpected.length===0,"only existing explicit counter reads plus unchanged prior synthetic mail/restore writes");

  // Actual gift UI uses only the new optional campaign routes. An old or
  // explicitly false session never exposes controls or performs a probe.
  check(giftRequests.length===0&&byId("gift-campaign-panel").hidden&&byId("gift-link").hidden,
    "old authenticated responses have no implicit capability or gift request");
  async function giftLogin(flag){
    giftCapability=flag;mode="normal";
    byId("login-form").elements.username.value="test-admin";byId("login-form").elements.password.value="synthetic-password";
    byId("login-form").dispatchEvent(new win.Event("submit",{bubbles:true,cancelable:true}));await waitIdle();
  }
  await giftLogin(false);
  byId("gift-refresh").click();await waitIdle();
  check(byId("gift-campaign-panel").hidden&&byId("gift-link").hidden&&giftRequests.length===0,
    "explicit disabled capability keeps UI hidden and does not probe gift routes");
  evaluate("showSession(null)");await giftLogin(true);
  check(!byId("gift-campaign-panel").hidden&&!byId("gift-link").hidden&&byId("gift-details").hidden&&giftRequests.length===0,
    "authenticated opt-in exposes only explicit read, not auto fetch or draft");
  check(!Array.from(byId("native-operation").options).some(o=>o.value.startsWith("gift-campaigns-")),
    "new routes are not added to the generic role operation selector");
  byId("gift-refresh").click();await waitIdle();
  const gifts=()=>Array.from(byId("gift-rows").querySelectorAll("tr"));
  check(giftRequests.length===1&&giftRequests[0].operation==="gift-campaigns-read"&&
    Object.keys(giftRequests[0].payload).length===0&&!giftRequests[0].requestId&&gifts().length===1&&
    byId("gift-revision").textContent.includes("7"),"explicit read uses exact empty payload, not selected role or write GUID");
  check(gifts()[0].textContent.includes("活动<img src=x onerror=bad()>")&&gifts()[0].textContent.includes("1 / 2 / 0")&&
    !byId("gift-campaign-panel").querySelector("img,svg,script")&&!byId("gift-campaign-panel").textContent.includes("secret-account-should-not-render"),
    "campaign names are literal safe DOM and only aggregate counts are shown");
  mode="bad-gift-view";byId("gift-refresh").click();await waitIdle();mode="normal";
  check(gifts().length===0&&byId("gift-details").hidden&&byId("gift-new").disabled&&byId("gift-status").textContent.includes("失败"),
    "misbound campaign aggregate response clears editable state and refuses stale values");
  byId("gift-refresh").click();await waitIdle();
  const initialGiftWrites=writes.length;
  function setGift(id,value){const el=byId(id);el.value=value;el.dispatchEvent(new win.Event("input",{bubbles:true}));}
  function toggleGift(id,value){const el=byId(id);el.checked=value;el.dispatchEvent(new win.Event("input",{bubbles:true}));el.dispatchEvent(new win.Event("change",{bubbles:true}));}
  function chooseGift(id){const el=byId("gift-select");el.value=String(id);el.dispatchEvent(new win.Event("change"));}
  function submitGift(){byId("gift-form").dispatchEvent(new win.Event("submit",{bubbles:true,cancelable:true}));}
  async function settleReview(){await new Promise(resolve=>setImmediate(resolve));await waitIdle();}
  byId("gift-new").click();
  check(!byId("gift-form").hidden&&byId("gift-enabled").disabled&&!byId("gift-enabled").checked&&writes.length===initialGiftWrites,
    "explicit new draft defaults closed and cannot directly enable");
  setGift("gift-name","合成草稿");toggleGift("gift-new-on",true);setGift("gift-new-title","新标题");setGift("gift-new-body","合成正文 <img src=x>");
  setGift("gift-new-items","3300 2");setGift("gift-start","2026-12-24T12:00:00");
  submitGift();await settleReview();
  check(!byId("review").open&&writes.length===initialGiftWrites,"timestamp without explicit timezone is refused before confirmation");
  setGift("gift-start","2026-12-24T12:00:00+08:00");
  setGift("gift-new-items","3300 -1");submitGift();await settleReview();
  check(!byId("review").open&&writes.length===initialGiftWrites,"invalid material amount cannot enter review or send");
  setGift("gift-new-items","3300 2");submitGift();
  check(byId("review").open&&byId("review-target").textContent.includes("合成草稿")&&byId("review-target").textContent.includes("7")&&
    byId("review-description").textContent.includes("关闭")&&writes.length===initialGiftWrites,
    "draft confirmation displays exact name and prior ledger version without a write");
  byId("cancel").click();await settleReview();
  check(writes.length===initialGiftWrites&&!byId("review").open,"cancelled draft review sends no request");
  submitGift();byId("confirm").click();byId("confirm").click();await settleReview();
  let last=writes.at(-1);
  check(writes.length===initialGiftWrites+1&&last.operation==="gift-campaigns-save"&&last.payload.revision===7&&
    last.payload.campaign.id===0&&!last.payload.campaign.enabled&&!last.payload.confirmActive&&
    last.payload.campaign.newCharacterGift.attachments[0].itemId===3300&&last.payload.campaign.newCharacterGift.attachments[0].count===2&&
    !("characterId" in last.payload)&&!byId("gift-receipt").hidden&&byId("gift-request-id").textContent.includes(last.requestId)&&
    byId("gift-revision").textContent.includes("8"),"double click yields one exact global draft write and durable receipt response projection");
  check(giftRequests.filter(r=>r.operation==="gift-campaigns-read").length===3&&byId("gift-form").hidden,
    "saving draft uses returned authoritative version, not an automatic read or editable stale form");
  chooseGift(6);toggleGift("gift-enabled",true);
  check(!byId("gift-confirm-block").hidden&&byId("gift-save").disabled,"enabling existing draft requires first independent confirmation");
  submitGift();await settleReview();
  check(!byId("review").open&&writes.length===initialGiftWrites+1,"programmatic submit cannot skip first confirmation");
  toggleGift("gift-confirm-active",true);setGift("gift-name","合成草稿改名");
  check(!byId("gift-confirm-active").checked&&byId("gift-save").disabled,"editing after approval clears the active confirmation");
  toggleGift("gift-confirm-active",true);submitGift();
  check(byId("review").open&&byId("review-target").textContent.includes("#6")&&byId("review-target").textContent.includes("8")&&
    byId("review-description").textContent.includes("全服")&&writes.length===initialGiftWrites+1,
    "second confirmation explicitly shows global campaign id, exact revision and activation");
  byId("cancel").click();await settleReview();
  check(writes.length===initialGiftWrites+1,"cancellation at second enable confirmation never submits");
  submitGift();byId("confirm").click();await settleReview();
  last=writes.at(-1);
  check(writes.length===initialGiftWrites+2&&last.payload.confirmActive===true&&last.payload.campaign.id===6&&last.payload.campaign.enabled===true&&
    last.payload.revision===8&&byId("gift-revision").textContent.includes("9"),
    "only both explicit confirmations submit active update against authoritative revision");
  chooseGift(6);toggleGift("gift-enabled",false);
  check(!byId("gift-confirm-block").hidden&&byId("gift-save").disabled,"closing an already active campaign is also an explicitly confirmed edit");
  toggleGift("gift-confirm-active",true);submitGift();
  check(byId("review-description").textContent.includes("关闭已启用"),"closing review states it preserves prior mail and receipts");
  mode="wrong-gift-receipt";byId("confirm").click();await settleReview();mode="normal";
  last=writes.at(-1);
  check(writes.length===initialGiftWrites+3&&byId("gift-details").hidden&&byId("gift-form").hidden&&
    byId("gift-request-id").textContent.includes(last.requestId)&&byId("gift-result").textContent.includes("未确认")&&
    giftRequests.filter(r=>r.operation==="gift-campaigns-read").length===3,
    "wrong operation receipt clears editable state and retains exact uncertain request id without auto retry");
  byId("gift-refresh").click();await waitIdle();
  check(byId("gift-revision").textContent.includes("10")&&gifts().length===2,"user can explicitly refresh and verify uncertain result");
  chooseGift(5);toggleGift("gift-confirm-active",true);submitGift();
  check(byId("review").open,"active edit confirmation open before session invalidation");
  evaluate("showSession(null)");await settleReview();
  check(!byId("review").open&&byId("gift-campaign-panel").hidden&&byId("gift-receipt").hidden&&byId("gift-request-id").textContent===""&&writes.length===initialGiftWrites+3,
    "session invalidation cancels open global review, clears drafts and receipt, no new write");
  await giftLogin(true);
  mode="hold-gift";const giftStarted=new Promise(resolve=>{heldStart=resolve;});
  byId("gift-refresh").click();await giftStarted;
  evaluate("showSession(null)");heldResolve();await waitIdle();mode="normal";
  check(byId("gift-campaign-panel").hidden&&gifts().length===0&&byId("gift-details").hidden&&byId("gift-form").hidden,
    "held old-session gift response cannot repaint hidden panel or restore old draft");
  await giftLogin(false);
  check(byId("gift-campaign-panel").hidden&&byId("gift-link").hidden&&writes.length===initialGiftWrites+3&&unexpected.length===0,
    "later session without capability has no inherited data; existing old routes and writes preserved");
  console.log("GM_INVENTORY_DOM_PASS "+checks+" assertions");
}
main().catch(error=>{console.error(error);process.exitCode=1;}).finally(()=>win.close());
