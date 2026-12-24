"use strict";
const el=id=>document.getElementById(id);
let csrf="",people=[],selected=null,busy=false,ticketCatalog=[],sessionEpoch=0,selectionEpoch=0,reviewAbort=null;
let giftSessionCapability=false;
const reads=["status","characters","accounts","gold-status","cera-status","fatigue-status","inbox","quests","events-status","gm-panel","gm-counts","gm-gear","gm-history","item-options","quest-ticket-list","receipt","full-receipt","quest-preview","task-list"];
const writes=["gold","cera","fatigue","level","mail","gm-panel-edit","quest-dungeons","quest-complete","quest-uncomplete","events-update","gm-count-set","gm-count-reset","gm-gear-set","gm-undo","quest-ticket-send","quest-level","full-prepare","full-mail","task-edit"];
for(const name of [...reads,...writes]){const option=document.createElement("option");option.value=name;option.textContent=(reads.includes(name)?"查询 · ":"写入 · ")+name;el("native-operation").append(option);}
function notify(message,error=false){el("feedback").textContent=message;el("feedback").hidden=false;el("feedback").classList.toggle("error",error);}
function lock(value){
  busy=value;for(const button of document.querySelectorAll("button"))button.disabled=value||button.dataset.blocked==="true";
}
function sameRole(a,b){return !!a&&!!b&&a.characterId===b.characterId&&a.accountId===b.accountId;}
function targetStamp(){return {role:selected,session:sessionEpoch,selection:selectionEpoch};}
function currentTarget(stamp){return !!csrf&&stamp.session===sessionEpoch&&stamp.selection===selectionEpoch&&sameRole(stamp.role,selected);}
function resetRoleViews(){
  selectionEpoch++;
  if(typeof clearInventory==="function")clearInventory();
  if(typeof clearInbox==="function")clearInbox();
  if(typeof clearCounts==="function")clearCounts();
  if(typeof clearCareerView==="function")clearCareerView();
  if(typeof clearTaskView==="function")clearTaskView(true);
  el("adjust-form").reset();el("mail-form").reset();el("native-form").reset();el("ticket-count").value="1";
  el("balances").replaceChildren();el("role-name").textContent="选择一个角色";el("role-detail").textContent="请明确选择角色后再操作。";
  el("online").textContent="";el("online").classList.remove("live");
  el("result").textContent="尚未执行操作。";el("request-id").textContent="";
  if(reviewAbort)reviewAbort(false);
  el("review-target").textContent="";el("review-parameters").textContent="";el("review-description").textContent="";
}
function setSelected(role){
  if(!sameRole(selected,role)&&!(selected===null&&role===null)){selected=role;resetRoleViews();}
  else selected=role;
}
function resetRoleFilter(){el("search").value="";el("role-presence").value="all";}
async function api(path,body){
  const epoch=sessionEpoch;
  const response=await fetch(path,{method:body?"POST":"GET",credentials:"same-origin",headers:body?{"Content-Type":"application/json","X-CSRF-Token":csrf}:{},body:body?JSON.stringify(body):undefined});
  const reply=await response.json();
  if(epoch!==sessionEpoch)throw new Error("当前管理会话已变化，请重新选择角色。");
  if(response.status===401&&path!=="/api/session"){showSession(null);throw new Error("管理登录已失效，请重新登录。");}
  if(!response.ok||!reply.ok)throw new Error(reply.error||"请求未完成，请核对当前状态。");
  return reply;
}
function showSession(session){
  sessionEpoch++;csrf=session?.csrf||"";people=[];selected=null;ticketCatalog=[];
  giftSessionCapability=!!csrf&&session?.giftCampaignsEnabled===true;
  if(typeof resetGiftCampaigns==="function")resetGiftCampaigns(giftSessionCapability);
  resetRoleViews();resetRoleFilter();roleList();
  el("ticket-kind").replaceChildren();el("account-form").reset();el("login-form").reset();
  el("summary").textContent="正在读取服务状态…";el("login").hidden=!!session;
  el("workspace").hidden=!session;el("logout").hidden=!session;el("operator").textContent=session?.username||"";
}
async function command(operation,payload={},requestId){return (await api("/api/command",{operation,payload,...(requestId?{requestId}:{})})).data;}
function print(value,id=""){el("result").textContent=JSON.stringify(value,null,2);el("request-id").textContent=id?"操作编号 "+id:"";}
function roleList(){
  const raw=el("search").value;
  const terms=raw.length<=512?raw.toLowerCase().trim().split(/[\s,，;；]+/u).filter(Boolean):null;
  const presence=el("role-presence").value;
  function matches(role){
    if(!terms||terms.length>64)return false;
    if(presence==="online"&&!role.online||presence==="offline"&&role.online)return false;
    return terms.length===0||terms.some(term=>{
      if(term.startsWith("#")||/^(uid|cid)[:：]?$/i.test(term)||/^(uid|cid)[:：]/i.test(term))return /^#[1-9]\d{0,4}$/.test(term)&&Number(term.slice(1))<=65535&&Number(term.slice(1))===role.characterId;
      return role.name.toLowerCase().includes(term)||role.accountId.toLowerCase().includes(term)||(/^[1-9]\d{0,4}$/.test(term)&&Number(term)<=65535&&Number(term)===role.characterId);
    });
  }
  const visible=people.filter(matches);
  el("roles").replaceChildren();
  for(const role of visible){
    const button=document.createElement("button");button.className="role";button.disabled=busy;button.setAttribute("aria-selected",String(sameRole(selected,role)));
    const name=document.createElement("strong");name.textContent=role.name;
    const note=document.createElement("small");note.textContent=role.accountId+" · Lv."+role.level+" · #"+role.characterId+(role.online?" · 在线":"");button.append(name,note);
    button.onclick=()=>run(async()=>{
      const candidates=people.filter(p=>p.characterId===role.characterId);const current=candidates.length===1&&sameRole(candidates[0],role)?candidates[0]:null;if(!current)return;
      if(!sameRole(selected,current)){setSelected(current);resetRoleFilter();}
      roleList();await loadRole();if(typeof loadCareers==="function"){await loadCareers();await loadTasks(1);}
    });el("roles").append(button);
  }
  el("empty").hidden=people.length>0;el("role-count").textContent=people.length+" 个";
  el("role-filter-status").textContent="匹配 "+visible.length+" / "+people.length+" 个"+(selected&&!visible.some(p=>sameRole(p,selected))?" · 当前操作目标仍保留："+selected.name+" · #"+selected.characterId:"");
}
async function loadRole(){
  if(typeof clearInventory==="function")clearInventory();
  if(typeof clearInbox==="function")clearInbox();
  if(typeof clearCounts==="function")clearCounts();
  el("balances").replaceChildren();el("role-name").textContent=selected?.name||"选择一个角色";el("role-detail").textContent=selected?selected.accountId+" · 角色 #"+selected.characterId+" · Lv."+selected.level:"选择后查看余额、疲劳与在线状态。";
  el("online").textContent=selected?(selected.online?"在线":"离线"):"";el("online").classList.toggle("live",!!selected?.online);
  if(!selected)return;
  const target=targetStamp(),payload={characterId:selected.characterId};
  const gold=await command("gold-status",payload);if(!currentTarget(target))return;
  const cera=await command("cera-status",payload);if(!currentTarget(target))return;
  const fatigue=await command("fatigue-status",payload);if(!currentTarget(target))return;
  for(const [label,value] of [["金币",gold.gold],["点券",cera.cera],["剩余疲劳",fatigue.remaining+" / "+fatigue.maximum]]){
    const box=document.createElement("div");box.className="stat";const caption=document.createElement("small"),number=document.createElement("strong");caption.textContent=label;number.textContent=typeof value==="number"?value.toLocaleString("zh-CN"):value;box.append(caption,number);el("balances").append(box);
  }
}
async function refresh(){const status=await command("status");const rows=await command("characters");
  people=rows;
  const still=selected?people.filter(p=>p.characterId===selected.characterId):[];
  if(selected&&(still.length!==1||!sameRole(still[0],selected))){setSelected(null);resetRoleFilter();}
  else if(still.length===1)selected=still[0];el("summary").textContent="服务运行中 · "+status.backend.toUpperCase()+" · "+status.accounts+" 个账号 · "+people.filter(p=>p.online).length+" 个角色在线";roleList();await loadRole();if(typeof loadCareers==="function"){await loadCareers();await loadTasks(1);}ticketCatalog=await command("quest-ticket-list");const select=el("ticket-kind");select.replaceChildren(...ticketCatalog.map(t=>{const option=document.createElement("option");option.value=t.itemId;option.textContent=t.name+" · #"+t.itemId+" · Lv."+t.level;return option;}));}
async function run(task){if(busy)return;lock(true);try{await task();}catch(error){notify(error.message,true);}finally{lock(false);}}
async function review(operation,payload){
  if(busy||reviewAbort||!csrf)return;
  const candidates=payload.characterId?people.filter(p=>p.characterId===payload.characterId):[];
  const target=candidates.length===1?candidates[0]:null;
  const global=operation==="create-account"||operation==="events-update";
  if(!global&&(!sameRole(selected,target)||payload.accountId!==undefined&&payload.accountId!==target.accountId)){
    notify("请先明确选择对应账号和角色，再核对操作。",true);return;
  }
  const stamp=targetStamp(),epoch=sessionEpoch;
  el("review-target").textContent=target?target.name+" · "+target.accountId+" · #"+target.characterId:"测试服管理";
  const display={operation,payload:{...payload}};if(display.payload.password)display.payload.password="（已填写）";
  let description="请核对目标角色与操作内容。";
  if(operation==="task-edit")description=({reset:"清空该角色的在接任务、角色任务完成标记与目标进度。已有资产和职业保留，可在修改记录中撤销。","clear-active":"清空该角色当前接取的任务与目标进度，保留完成记录。",complete:"将所选任务标记为已完成，不发任务奖励。",chain:"完成所选任务及可确定的前置链，不发任务奖励；有路线冲突时整批拒绝。",uncomplete:"取消所选任务的完成标记。"})[payload.action]||description;
  if(operation==="gm-count-reset")description="恢复该角色副本、团本每日与每周已用次数，并刷新账号共享的启示之夜次数。历史奖励和成就保留。";
  if(operation==="quest-ticket-send")description="向该角色邮箱发送任务完成券，请在游戏里领取后使用。";
  if(operation==="gm-panel-edit"&&payload.panel==="careers")description="写入所选职业设置。转职与觉醒会按目标职业重置技能和快捷栏；有装备或任务冲突时拒绝修改。";
  el("review-description").textContent=description;
  el("review-parameters").textContent=JSON.stringify(display,null,2);el("review").showModal();
  const accepted=await new Promise(resolve=>{
    reviewAbort=resolve;el("cancel").onclick=()=>resolve(false);el("confirm").onclick=()=>resolve(true);el("review").oncancel=()=>resolve(false);
  });reviewAbort=null;if(el("review").open)el("review").close();
  if(!accepted||!csrf||epoch!==sessionEpoch||!global&&!currentTarget(stamp))return;
  const id=crypto.randomUUID().replaceAll("-","");
  await run(async()=>{
    el("request-id").textContent="操作编号 "+id;
    try{const result=await api("/api/command",{operation,payload,requestId:id});print(result,id);notify("操作已完成，回执已保存。");if(operation==="create-account")el("account-form").reset();await refresh();}
    catch(error){if(epoch===sessionEpoch)print({operation,requestId:id,message:error.message});throw error;}
  });
}
function rolePayload(){if(!csrf||!selected||people.filter(p=>p.characterId===selected.characterId).length!==1||!people.some(p=>sameRole(p,selected)))throw new Error("请先选择角色。");return {characterId:selected.characterId,accountId:selected.accountId};}
el("login-form").onsubmit=event=>{event.preventDefault();void run(async()=>{const form=new FormData(event.target);const reply=await api("/api/session",{username:form.get("username"),password:form.get("password")});event.target.reset();showSession(reply);await refresh();notify("管理账号已登录。");});};
el("logout").onclick=()=>run(async()=>{await api("/api/logout",{});showSession(null);notify("已退出管理。");});
el("refresh").onclick=()=>run(refresh);el("search").oninput=roleList;
el("role-presence").onchange=roleList;el("role-filter-reset").onclick=()=>{resetRoleFilter();roleList();};
el("adjust-form").onsubmit=event=>{event.preventDefault();try{const form=new FormData(event.target),kind=form.get("kind"),amount=Number(form.get("amount")),payload=rolePayload();if(!Number.isSafeInteger(amount))throw new Error("请填写整数。");if(kind==="fatigue")payload.full=true;else if(kind==="level"){if(amount<1||amount>100)throw new Error("等级范围为 1 至 100。");payload.level=amount;}else{payload.amount=amount;payload.set=true;}void review(kind,payload);}catch(error){notify(error.message,true);}};
el("mail-form").onsubmit=event=>{event.preventDefault();try{const form=new FormData(event.target);void review("mail",{...rolePayload(),itemId:Number(form.get("itemId")),count:Number(form.get("count")),text:form.get("text")});}catch(error){notify(error.message,true);}};
el("account-form").onsubmit=event=>{event.preventDefault();const form=new FormData(event.target);void review("create-account",{account:form.get("account"),password:form.get("password")});};
el("accounts").onclick=()=>run(async()=>print(await command("accounts")));
el("inbox").onclick=()=>run(loadInbox);
el("item-options").onclick=()=>run(async()=>{const itemId=Number(new FormData(el("mail-form")).get("itemId"));if(!Number.isSafeInteger(itemId)||itemId<1)throw new Error("请先填写物品编号。");print(await command("item-options",{itemId}));});
el("send-ticket").onclick=()=>{try{const payload=rolePayload(),itemId=Number(el("ticket-kind").value),count=Number(el("ticket-count").value),ticket=ticketCatalog.find(x=>x.itemId===itemId);if(!ticket)throw new Error("任务完成券目录还未加载。");if(!Number.isSafeInteger(count)||count<1||count>99)throw new Error("数量范围为 1 至 99。");void review("quest-ticket-send",{...payload,itemId,count,text:ticket.name});}catch(error){notify(error.message,true);}};
el("reset-counts").onclick=()=>{try{const payload=rolePayload();if(selected?.online)throw new Error("请先退到选角界面。");void review("gm-count-reset",payload);}catch(error){notify(error.message,true);}};
el("unlock-dungeons").onclick=async()=>{try{const stamp=targetStamp(),payload=rolePayload();if(selected?.online)throw new Error("请先退到选角界面。");const quests=await command("quests",payload);if(!currentTarget(stamp))return;if(!quests.dungeons?.ids?.length)throw new Error("该角色副本前置已齐全。");await review("quest-dungeons",{...payload,token:quests.dungeons.token});}catch(error){notify(error.message,true);}};
el("native-form").onsubmit=event=>{event.preventDefault();try{const form=new FormData(event.target),operation=form.get("operation"),payload=JSON.parse(form.get("payload"));if(!payload||Array.isArray(payload)||typeof payload!=="object")throw new Error("参数必须是 JSON 对象。");if(!("characterId" in payload)&&selected)payload.characterId=selected.characterId;if(reads.includes(operation))void run(async()=>print(await command(operation,payload)));else void review(operation,payload);}catch(error){notify(error.message,true);}};
void run(async()=>{try{const session=await api("/api/session");showSession(session);await refresh();}catch{showSession(null);}});
