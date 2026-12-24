"use strict";
const assert=require("node:assert/strict"),fs=require("node:fs"),path=require("node:path");
const {JSDOM}=require("../RemoteGmInventoryRegression/node_modules/jsdom");
const root=path.resolve(__dirname,"../../100CN/02-开发源码/100CN启动器");
const read=name=>fs.readFileSync(path.join(root,"界面",name),"utf8");
let checks=0;
function check(condition,msg){assert.ok(condition,msg);checks++;}
const a={characterId:17,name:"<img src=x onerror=bad()>",level:40,accountId:"owner-a",online:false};
const b={characterId:18,name:"角色乙",level:40,accountId:"owner-b",online:false};
const id="9007199254740993";
const mail={id,title:"<svg onload=bad()>",sender:"<script>bad()</script>",createdAt:1,expiresAt:2000,
 read:false,saved:false,claimed:false,pending:true,expired:false,gold:10,cera:2,items:[{itemId:3300,count:3,claimed:false}]};
function mailPage(role,rows=[mail],cursor=id){return {panel:"post-history",readOnly:true,data:{characterId:role.characterId,total:51,messages:rows,nextBeforeId:cursor}};}
function auctionPage(page=1,enabled=true,itemId=3300){return {marketEnabled:enabled,page,pageSize:20,total:enabled?21:0,rows:enabled?[{listingId:id,count:id,itemId,unitPrice:1,totalPrice:3,listedAt:1,expiresAt:2000}]:[]};}
const dom=new JSDOM(read("GM管理.html"),{url:"https://launcher.invalid/GM管理.html#post-history",runScripts:"outside-only"});
const w=dom.window,d=w.document;
w.glyph=()=>"";w.scrollTo=()=>{};w.HTMLElement.prototype.scrollIntoView=()=>{};
const pending=[];let listener=null;
Object.defineProperty(w,"chrome",{value:{webview:{postMessage(raw){pending.push(JSON.parse(raw.slice(3)));},addEventListener(name,fn){if(name==="message")listener=fn;}}}});
w.eval([read("GM管理.js"),read("GM个人查询.js"),read("GM角色筛选.js"),read("GM操作.js"),"window.mountGmPersonalRead=mountGmPersonalRead;"].join("\n"));
const tick=()=>new Promise(resolve=>w.setTimeout(resolve,0));
const el=id=>d.getElementById(id);
const text=()=>el("editor").textContent;
const button=label=>[...el("editor").querySelectorAll("button")].find(x=>x.textContent===label);
const last=()=>pending.at(-1);
let responseSerial=0;
function reply(request,role,data,error){listener({data:{type:"gm",id:request.id,error,data:error?null:{
 ticket:null,readView:"view"+(++responseSerial),...(request.tab==="auction-own"?{readItemId:request.itemId??null}:{}),people:[a,b],selected:role.characterId,backend:"synthetic",data}}});}
(async()=>{
 try{
   check(last().tab==="post-history"&&last().kind==="load"&&last().characterId===0,"real menu route uses local read bridge");
   reply(last(),a,mailPage(a));await tick();
   check(text().includes(id)&&text().includes(mail.title)&&text().includes(mail.sender),"exact 64-bit ID and literal text");
   check(!el("editor").querySelector("svg,img,script")&&!el("applyGm")&&el("review").hidden,"no injected markup or writes");
   const oldNext=button("下一页");oldNext.click();
   const next=last();check(next.beforeId===id&&next.readView==="view1"&&next.readAccountId===a.accountId&&next.characterId===17,"cursor bound to role, account and read view");
   reply(next,a,mailPage(a,[],null));await tick();
   check(text().includes("没有留存邮件")&&!button("下一页"),"empty terminal page clears rows and next");
   // Old DOM callback cannot reuse its cursor.
   const count=pending.length;oldNext.click();check(pending.length===count,"detached stale button is inert");
   button("返回第一页").click();check(last().beforeId===undefined&&last().readView===undefined,"return first page drops prior cursor/view");
   const old=last();
   // Simulate programmatic selection during in-flight read. Actual controls
   // are disabled while pending; even a stale event cannot render old mail.
   el("person").value="18";el("person").dispatchEvent(new w.Event("change"));
   reply(old,a,mailPage(a));await tick();
   check(last().characterId===18&&last().readAccountId===b.accountId&&!text().includes(mail.title),"old role reply discarded");
   reply(last(),b,mailPage(b,[],null));await tick();
   check(text().includes("#18")&&!text().includes(mail.title),"new role owns current results");
   w.location.hash="auction-own";await tick();
   check(last().tab==="auction-own"&&last().characterId===18,"personal auction routes to same selected role");
   reply(last(),b,auctionPage());await tick();
   check(text().includes(id)&&button("下一页")&&!button("上一页"),"market IDs/counts exact and first page");
   button("下一页").click();check(last().page===2&&last().readAccountId===b.accountId&&typeof last().readView==="string","auction page bound to view");
   reply(last(),b,auctionPage(2));await tick();
   check(button("上一页")&&!button("下一页"),"auction final page controls");
   button("上一页").click();reply(last(),b,auctionPage(1,false));await tick();
   check(text().includes("拍卖当前关闭")&&!text().includes(id)&&!button("下一页"),"market closed clears stale listings");
   el("reloadGm").click();reply(last(),b,null,"本机服务已变化");await tick();
   check(text().includes("本机服务已变化")&&!text().includes(id),"failed query clears data");
   // Refresh after failure is an explicit new selection, never a stale cursor.
   el("reloadGm").click();check(last().characterId===0&&last().page===undefined,"failed selection requires fresh query");
   reply(last(),a,auctionPage());await tick();
   // Existing real UI bridge now carries the read-only API's item filter.
   for(const invalid of ["0","-1","4294967296","1e2","1.0"," 3","+3","abc"]){
     const requests=pending.length;
     el("auctionItemFilter").value=invalid;button("筛选").click();
     check(pending.length===requests&&text().includes("十进制整数"),"invalid item ID rejected without any host call: "+invalid);
   }
   el("auctionItemFilter").value="4294967295";button("筛选").click();
   check(last().itemId===4294967295&&last().page===undefined&&last().readView===undefined&&last().readAccountId===a.accountId,
       "max uint filter starts a new first-page query without previous pagination nonce");
   reply(last(),a,auctionPage(1,true,4294967295));await tick();
   check(el("auctionItemFilter").value==="4294967295"&&text().includes("筛选 #4294967295"),"applied filter shown exactly");
   const detached=button("下一页");detached.click();
   check(last().page===2&&last().itemId===4294967295&&typeof last().readView==="string","filtered paging retains item and current view");
   reply(last(),a,auctionPage(2,true,4294967295));await tick();
   button("返回第一页").click();
   check(last().itemId===4294967295&&last().page===undefined&&last().readView===undefined,"first-page restart preserves current filter without stale view");
   reply(last(),a,auctionPage(1,true,4294967295));await tick();
   el("auctionItemFilter").value="3300";
   el("auctionItemFilter").dispatchEvent(new w.KeyboardEvent("keydown",{key:"Enter"}));
   check(last().itemId===3300&&last().page===undefined&&last().readView===undefined,"changing filter with Enter starts a new page one");
   const changed=last(),nChanged=pending.length;detached.click();
   check(pending.length===nChanged,"detached old-filter page button cannot replay");
   reply(changed,a,auctionPage(1,true,3300));await tick();
   button("清除筛选").click();
   check(last().itemId===null&&last().page===undefined&&last().readView===undefined,"clear starts fresh unfiltered query");
   reply(last(),a,auctionPage());await tick();
   check(el("auctionItemFilter").value===""&&!text().includes("筛选 #"),"clear removes prior filter label");
   // In-flight filtered response cannot carry its item filter into another character.
   el("auctionItemFilter").value="3301";button("筛选").click();
   const delayed=last();el("person").value="18";el("person").dispatchEvent(new w.Event("change"));
   reply(delayed,a,auctionPage(1,true,3301));await tick();
   check(last().characterId===18&&last().readAccountId===b.accountId&&last().itemId===undefined&&!text().includes("筛选 #3301"),
       "old filtered reply discarded and role switch clears filter");
   reply(last(),b,auctionPage());await tick();
   check(el("auctionItemFilter").value==="","new role starts unfiltered");
   el("auctionItemFilter").value="3300";button("筛选").click();reply(last(),b,auctionPage(1,true,3300));await tick();
   el("reloadGm").click();
   check(last().itemId===undefined&&last().readView===undefined,"refresh resets filter and pagination");
   reply(last(),b,auctionPage());await tick();
   el("auctionItemFilter").value="3300";button("筛选").click();reply(last(),b,auctionPage(1,true,3300));await tick();
   w.location.hash="post-history";await tick();
   check(last().tab==="post-history"&&last().itemId===undefined,"mail navigation never forwards auction filter");
   reply(last(),b,mailPage(b,[],null));await tick();
   check(!el("auctionItemFilter"),"mail history does not expose auction filter controls");
   w.location.hash="auction-own";await tick();
   check(last().itemId===undefined&&last().readView===undefined,"reopening auction starts an unfiltered query");
   reply(last(),b,auctionPage());await tick();
   check(pending.every(x=>x.kind==="load"&&!x.op&&!x.ticket),"no read page sends implicit writes");
   // Directly verify malformed, out-of-scope and unsafe render DTOs.
   const container=d.createElement("div");d.body.append(container);
   assert.throws(()=>w.mountGmPersonalRead(container,"post-history",mailPage(b),a,()=>{}));checks++;
   assert.throws(()=>w.mountGmPersonalRead(container,"post-history",mailPage(a,[{...mail,id:Number(id)}]),a,()=>{}));checks++;
   assert.throws(()=>w.mountGmPersonalRead(container,"auction-own",auctionPage(1,true,3301),a,()=>{},3300));checks++;
   check(container.textContent==="","malformed or mismatched filter data leaves no prior rows");
   // Static launcher contract only: Windows named pipe integration is not
   // executed by this browser test. Validate exact local guards separately.
   const cs=fs.readFileSync(path.join(root,"LauncherGm.cs"),"utf8");
   check(cs.includes("if(readOnly&&game.RemoteConfigured)")&&cs.includes("if(readOnly&&wanted!=0&&role==null)"),"launcher refuses remote and stale selected role");
   check(cs.includes("if(!readOnly&&sequence==loadSequence")&&cs.includes("readOnly?null:Guid.NewGuid()"),"read views issue no write ticket");
   check(cs.includes("prior.Pid!=pid||prior.Tab!=tab||prior.Role.characterId!=role.characterId||prior.Role.accountId!=role.accountId"),"server bridge binds paging to service, tab and identity");
   check(cs.includes('game.GmCallAsync(pid,"gm-panel",new{role.characterId,panel="post-history"')&&cs.includes('game.GmCallAsync(pid,"gm-auction-own",new{role.characterId,role.accountId'),"bridge only constructs canonical read payloads");
   check(cs.includes("prior.ItemId!=auctionFilter")&&cs.includes("pageSize=20,itemId=auctionFilter"),"bridge binds filter to previous view and forwards existing API itemId");
   check(cs.includes("filter.TryGetUInt32(out uint itemId)")&&cs.includes('if(tab!="auction-own")'),"strict uint filter rejected on mail or malformed input");
   console.log("GM_PERSONAL_READ_UI_REGRESSION_PASS "+checks+" assertions");
 }finally{w.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
