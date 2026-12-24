"use strict";
const assert=require("node:assert/strict"),fs=require("node:fs"),path=require("node:path");
const {JSDOM}=require("../RemoteGmInventoryRegression/node_modules/jsdom");
const dir=path.resolve(__dirname,"../../100CN/02-开发源码/100CN启动器/界面");
const read=f=>fs.readFileSync(path.join(dir,f),"utf8");
const a={characterId:17,name:"甲<img src=x onerror=bad()>",accountId:"local-甲",level:40,job:0,online:false};
const b={characterId:71,name:"乙",accountId:"Bob<svg onload=bad()>",level:80,job:0,online:true};
const c={characterId:65535,name:"丙",accountId:"local-甲",level:100,job:0,online:true};
const people=[a,b,c],pending=[];
let checks=0,listener;
const check=(ok,msg)=>{assert.ok(ok,msg);checks++;};
const d0=new JSDOM(read("GM管理.html"),{url:"https://launcher.invalid/GM管理.html#mail",runScripts:"outside-only"});
const w=d0.window,d=w.document;
w.glyph=()=>"";w.scrollTo=()=>{};w.HTMLElement.prototype.scrollIntoView=()=>{};
w.HTMLDialogElement.prototype.showModal=function(){this.open=true;};
w.HTMLDialogElement.prototype.close=function(){this.open=false;};
Object.defineProperty(w,"chrome",{value:{webview:{postMessage(raw){pending.push(JSON.parse(raw.slice(3)));},addEventListener(n,fn){if(n==="message")listener=fn;}}}});
w.eval([read("GM管理.js"),read("GM个人查询.js"),read("GM角色筛选.js"),read("GM操作.js")].join("\n"));
const el=id=>d.getElementById(id),last=()=>pending.at(-1);
const tick=()=>new Promise(resolve=>w.setTimeout(resolve,0));
function reply(request,role,data,error=null,ticket="ticket-17",roles=people){
  listener({data:{type:"gm",id:request.id,error,data:error?null:{
    ticket,readView:ticket===null?"read-view":null,people:roles,selected:role?.characterId??0,backend:"synthetic",data}}});
}
const inbox={total:0,unread:0,mails:[]};
const mailData=role=>({panel:"post-history",readOnly:true,data:{characterId:role.characterId,total:0,messages:[],nextBeforeId:null}});
const values=()=>[...el("person").options].map(o=>o.value);
const filter=(input)=>{el("roleFilterQuery").value=input;el("roleFilterQuery").dispatchEvent(new w.Event("input",{bubbles:true}));};
const online=mode=>{el("roleFilterOnline").value=mode;el("roleFilterOnline").dispatchEvent(new w.Event("change",{bubbles:true}));};
const selected=id=>el("person").value===String(id);
(async()=>{
 try{
   check(last().tab==="mail"&&el("gmRoleFilter").hidden,"no search before actual role-list reply");
   reply(last(),a,inbox);await tick();
   check(!el("gmRoleFilter").hidden&&selected(a.characterId)&&values().length===3&&
       !el("roleFilterQuery").disabled,"authoritative role list enables local filter");
   check(el("person").textContent.includes(a.name)&&el("person").textContent.includes(b.accountId)&&
       !el("person").querySelector("img,svg,script"),"malicious role/account text stays literal in native options");
   const requestCount=pending.length;
   el("itemId").value="3300";el("itemId").dispatchEvent(new w.Event("input",{bubbles:true}));
   check(el("review").textContent.includes(a.name)&&el("review").textContent.includes("#17")&&!el("applyGm").disabled,
       "existing mail draft and original operation target initialized");
   filter("BOB");
   check(values().join(",")==="17,71"&&selected(17)&&el("roleFilterStatus").textContent.includes("当前操作目标仍保留"),
       "case-insensitive account filter pins nonmatching current target");
   filter("丙");
   check(values().join(",")==="17,65535"&&selected(17),"role name search finds only matched candidate plus pinned current target");
   filter("local-甲");
   check(values().join(",")==="17,65535"&&selected(17),"account string matches every role in that actual account");
   filter("乙，丙;#17");
   check(values().join(",")==="17,71,65535"&&selected(17),"multi-term Chinese punctuation and exact role number are OR conditions");
   filter("#71");
   check(values().join(",")==="17,71"&&selected(17)&&!values().includes("65535"),"exact current-repository role ID does not guess native CID");
   filter("#65535");check(values().join(",")==="17,65535","highest actual role number accepted");
   for(const invalid of ["#0","#65536","#017","#1e2","UID:71","CID:71","UID 71","CID：71"]){
      filter(invalid);check(values().join(",")==="17"&&selected(17),"invalid/unmapped role identifier never switches target: "+invalid);
   }
   check(el("roleFilterStatus").textContent.includes("未提供原生 UID/CID"),"native identifiers explicitly distinguished from current role number");
   filter("not-present");
   check(values().join(",")==="17"&&selected(17)&&el("roleFilterStatus").textContent.includes("匹配 0"),"no results retains selected role");
   el("roleFilterReset").click();online("online");
   check(values().join(",")==="17,71,65535"&&selected(17)&&el("roleFilterStatus").textContent.includes("匹配 2"),"online snapshot filter preserves current offline target");
   online("offline");check(values().join(",")==="17"&&selected(17),"offline snapshot filter");
   el("roleFilterReset").click();filter("乙");
   const query=el("roleFilterQuery");query.setSelectionRange(0,query.value.length);
   const paste=new w.Event("paste",{bubbles:true,cancelable:true});
   Object.defineProperty(paste,"clipboardData",{value:{getData:()=>"乙\n丙"}});
   query.dispatchEvent(paste);
   check(values().join(",")==="17,71,65535"&&selected(17),"newline paste becomes independent search terms");
   d.dispatchEvent(new w.KeyboardEvent("keydown",{key:"k",altKey:true,bubbles:true,cancelable:true}));
   check(d.activeElement===query,"Alt+K focuses only local role search");
   check(pending.length===requestCount&&el("review").textContent.includes(a.name)&&el("itemId").value==="3300",
       "all searches, presence and reset actions cause zero host requests and keep original mail draft and recipient");
   // Explicit confirmation is synthetic WebView only, never a real server
   // write. Verify the unchanged pre-existing mail command uses the original
   // role/ticket despite the currently visible search results.
   filter("乙");el("applyGm").click();
   check(el("pop").open&&el("pbody").textContent.includes(a.name),"confirmation still names original target");
   el("confirmGm").click();
   const send=last();
   check(send.kind==="write"&&send.op==="mail"&&send.characterId===17&&send.ticket==="ticket-17"&&send.args.itemId===3300,
       "only explicit synthetic confirmation retains original target and write ticket");
   check(el("gmRoleFilter").hidden&&el("roleFilterQuery").disabled,"filter cleared while confirmed operation is pending");
   listener({data:{type:"gm",id:send.id,data:{message:"synthetic confirmation response"}}});await tick();
   reply(last(),a,inbox,null,"ticket-refreshed");await tick();
   check(el("roleFilterQuery").value===""&&values().length===3&&selected(17),"reload after explicit confirmation clears stale filter");
   filter("#71");const nBefore=pending.length;
   el("person").value="71";el("person").dispatchEvent(new w.Event("change"));
   check(pending.length===nBefore+1&&last().kind==="load"&&last().characterId===71&&el("gmRoleFilter").hidden,
       "explicit role selection alone requests ordinary existing role load and clears filter");
   reply(last(),b,inbox,null,"ticket-71");await tick();
   check(selected(71)&&el("roleFilterQuery").value===""&&values().length===3,"new role uses newly loaded unfiltered snapshot");
   filter("#17");el("reloadGm").click();const stale=last();
   check(el("gmRoleFilter").hidden&&el("roleFilterQuery").disabled,"refresh disables role search pending new snapshot");
   // Navigate away while old response is delayed, then receive old role list.
   w.location.hash="records";await tick();
   reply(stale,b,inbox);await tick();
   check(last().tab==="records"&&el("gmRoleFilter").hidden,"old reply cannot expose stale role filter on records");
   listener({data:{type:"gm",id:last().id,data:{records:[]}}});await tick();
   check(el("gmRoleFilter").hidden&&el("roleFilterQuery").disabled,"records has no role search");
   w.location.hash="post-history";await tick();
   reply(last(),b,mailData(b),null,null);await tick();
   check(!el("gmRoleFilter").hidden&&selected(71)&&el("roleFilterQuery").value==="","returning to role-scoped view uses fresh list");
   el("reloadGm").click();reply(last(),b,null,"synthetic stale service");await tick();
   check(el("gmRoleFilter").hidden&&el("roleFilterQuery").disabled&&!el("person").textContent.includes(a.name),
       "failed load hides filter and stale roles");
   el("reloadGm").click();reply(last(),null,{},null,null,[]);await tick();
   check(el("gmRoleFilter").hidden&&el("roleFilterQuery").disabled&&el("person").textContent.includes("暂无角色"),
       "empty role list never exposes search or chooses a target");
   w.location.hash="event";await tick();
   check(el("gmRoleFilter").hidden&&el("roleFilterQuery").disabled,"global activity navigation never opens role filter");
   reply(last(),null,null,"synthetic no activity fixture",null,[]);await tick();
   check(pending.filter(p=>p.kind==="write").length===1,"no implicit writes across all search navigation or failures");
   console.log("GM_ROLE_FILTER_UI_REGRESSION_PASS "+checks+" assertions");
 }finally{w.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
