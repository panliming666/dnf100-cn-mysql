"use strict";
let careerView=null,taskView=null;
const taskStates={available:"可接",active:"已接取",completed:"已完成",locked:"条件未满足"};
const taskGrades={epic:"主线",achievement:"成就",side:"外传",title:"称号",sub:"子任务",episode:"剧情",mission:"使命",daily:"日常",special:"特殊",realization:"觉醒",system:"系统",invisible:"隐藏",automission:"自动任务","auto daily mission":"自动日常","daily mission":"每日任务","common unique":"普通","normaly repeat":"重复","op hope mission":"代号希望","special daily schedule":"活动日常",urgent:"紧急",wedding:"婚礼"};
function options(select,rows,value){select.replaceChildren(...rows.map(x=>{const node=document.createElement("option");node.value=x.id;node.textContent=x.name;return node;}));if(value!==undefined)select.value=String(value);}
function careerBranches(){const job=careerView?.data.jobs.find(x=>x.id===Number(el("career-job").value));options(el("career-branch"),job?.branches||[]);careerStages();}
function careerStages(){const job=careerView?.data.jobs.find(x=>x.id===Number(el("career-job").value)),branch=job?.branches.find(x=>x.id===Number(el("career-branch").value));options(el("career-stage"),branch?.stages||[]);}
function clearCareerView(){
  careerView=null;el("career-current").textContent="选择角色后读取职业。";
  for(const id of ["career-job","career-branch","career-stage","career-skills"])el(id).replaceChildren();
  el("career-sp").value="";el("career-tp").value="";
}
async function loadCareers(){
  clearCareerView();
  if(!selected||!csrf)return;
  const stamp=targetStamp(),view=await command("gm-panel",{characterId:selected.characterId,panel:"careers"});
  if(!currentTarget(stamp))return;
  careerView={...view,stamp};const d=view.data;
  options(el("career-job"),d.jobs,d.job);careerBranches();
  el("career-branch").value=String(d.grow&15);careerStages();el("career-stage").value=String(d.grow>>4);
  const job=d.jobs.find(x=>x.id===d.job),branch=job?.branches.find(x=>x.id===(d.grow&15));
  el("career-current").textContent=job?.name+" · "+branch?.name+" · "+["未觉醒","一觉","二觉","三觉"][d.grow>>4]+" · Lv."+d.level+" · 剩余 SP "+d.sp+" / TP "+d.tp;
  el("career-sp").value=d.sp;el("career-tp").value=d.tpBonus;
  el("career-skills").replaceChildren(...d.skills.map(s=>{const tr=document.createElement("tr");for(const value of [s.id,"Lv."+s.level,s.slot]){const td=document.createElement("td");td.textContent=value;tr.append(td);}return tr;}));
}
function careerEdit(edit){try{if(!careerView||!currentTarget(careerView.stamp))throw new Error("请先刷新职业。");void review("gm-panel-edit",{...rolePayload(),panel:"careers",token:careerView.token,edit});}catch(error){notify(error.message,true);}}
function clearTaskView(resetFilter=false){
  taskView=null;el("task-confirm-name").value="";el("task-undo-list")?.remove();
  el("task-rows").replaceChildren();el("task-select-all").checked=false;el("task-page").textContent="";
  for(const id of ["task-prev","task-next"]){el(id).disabled=true;el(id).dataset.blocked="true";}
  if(resetFilter){
    el("task-search-form").reset();options(el("task-grade"),[{id:"",name:"全部类别"}],"");
  }
}
async function loadTasks(page=1){
  clearTaskView();
  if(!selected||!csrf)return;
  const stamp=targetStamp(),grade=el("task-grade").value;
  const view=await command("task-list",{characterId:selected.characterId,search:el("task-search").value,state:el("task-state").value,grade,page});
  if(!currentTarget(stamp))return;
  taskView={...view,stamp};options(el("task-grade"),[{id:"",name:"全部类别"},...view.grades.map(id=>({id,name:taskGrades[id]||id}))],grade);
  el("task-rows").replaceChildren(...view.rows.map(q=>{
    const tr=document.createElement("tr"),check=document.createElement("input");check.type="checkbox";check.value=q.id;check.className="task-choice";check.disabled=q.shared||(!q.canComplete&&q.state!=="completed");check.setAttribute("aria-label","选择任务 "+q.id);
    const cell=document.createElement("td");cell.append(check);tr.append(cell);
    const title=document.createElement("td"),name=document.createElement("strong"),detail=document.createElement("small");name.textContent=q.name;detail.textContent="#"+q.id+" · "+(taskGrades[q.grade]||q.grade)+" · Lv."+q.min+(q.shared?" · 账号共享":"");title.append(name,detail);tr.append(title);
    const state=document.createElement("td");state.textContent=taskStates[q.state];tr.append(state);
    const action=document.createElement("td"),button=document.createElement("button");button.textContent=q.state==="completed"?"取消完成":"完成";button.disabled=check.disabled;button.dataset.blocked=String(check.disabled);button.onclick=()=>taskEdit(q.state==="completed"?"uncomplete":"complete",[q.id]);action.append(button);tr.append(action);return tr;
  }));
  el("task-select-all").checked=false;
  el("task-prev").dataset.blocked=String(view.page<=1);el("task-next").dataset.blocked=String(view.page>=view.pages);
  el("task-page").textContent="第 "+view.page+" / "+view.pages+" 页 · 匹配 "+view.total+" 项 · 已接 "+view.activeCount+" / 已完成 "+view.completedCount;
}
function taskEdit(action,ids){try{
  if(!taskView||!currentTarget(taskView.stamp))throw new Error("请先刷新任务。");
  const payload={...rolePayload(),token:taskView.token,action};
  if(action==="reset"||action==="clear-active"){payload.confirmName=el("task-confirm-name").value;if(payload.confirmName!==selected?.name)throw new Error("请填写当前角色名确认清空。");}
  else {payload.ids=ids||Array.from(document.querySelectorAll(".task-choice:checked"),x=>Number(x.value));if(!payload.ids.length)throw new Error("请先选择任务。");}
  void review("task-edit",payload);
}catch(error){notify(error.message,true);}}
el("career-job").onchange=careerBranches;el("career-branch").onchange=careerStages;
el("career-refresh").onclick=()=>run(loadCareers);
el("career-save").onclick=()=>careerEdit({action:"set",job:Number(el("career-job").value),branch:Number(el("career-branch").value),stage:Number(el("career-stage").value)});
el("career-sp-save").onclick=()=>careerEdit({action:"sp",value:Number(el("career-sp").value)});
el("career-tp-save").onclick=()=>careerEdit({action:"tp",value:Number(el("career-tp").value)});
el("career-reset").onclick=()=>careerEdit({action:"reset"});
el("task-search-form").onsubmit=event=>{event.preventDefault();void run(()=>loadTasks(1));};
el("task-refresh").onclick=()=>run(()=>loadTasks(taskView?.page||1));
el("task-prev").onclick=()=>run(()=>loadTasks(Math.max(1,(taskView?.page||1)-1)));
el("task-next").onclick=()=>run(()=>loadTasks(Math.min(taskView?.pages||1,(taskView?.page||1)+1)));
el("task-select-all").onchange=event=>{for(const box of document.querySelectorAll(".task-choice:not(:disabled)"))box.checked=event.target.checked;};
el("task-complete").onclick=()=>taskEdit("complete");el("task-chain").onclick=()=>taskEdit("chain");el("task-uncomplete").onclick=()=>taskEdit("uncomplete");
el("task-clear-active").onclick=()=>taskEdit("clear-active");el("task-reset").onclick=()=>taskEdit("reset");
el("task-history").onclick=()=>run(async()=>{const stamp=targetStamp(),view=await command("gm-history",rolePayload());if(!currentTarget(stamp))return;print(view);const target=el("task-undo-list");target?.remove();const area=document.createElement("div");area.id="task-undo-list";area.className="actions";for(const record of view.items){const button=document.createElement("button");button.textContent=record.time+" · "+record.label+(record.conflict?"（"+record.conflict+"）":" · 撤销");button.disabled=!!record.conflict;button.dataset.blocked=String(!!record.conflict);button.onclick=()=>{if(currentTarget(stamp))void review("gm-undo",{...rolePayload(),snapshot:record.id});};area.append(button);}el("task-history").parentElement.append(area);});


// Use only the existing authenticated, CSRF-checked read command. The cargo
// projection is one snapshot of the chosen character and its account vault.
let inventoryView=null,inventoryGeneration=0;
const inventoryContainers={bag:"背包",worn:"穿戴",personal:"个人仓库",shared:"账号金库"};
function clearInventory(message="请选择角色后读取物品。此页面仅查询，不修改存档。"){
  inventoryGeneration++;
  inventoryView=null;
  el("inventory-status").textContent=message;
  el("inventory-rows").replaceChildren();
  el("inventory-capacity").textContent="";
  el("inventory-empty").hidden=true;
  el("inventory-details").hidden=true;
  el("inventory-filter").value="";
}
function inventoryValue(value){return value===null||value===undefined?"—":typeof value==="number"&&!Number.isSafeInteger(value)?"超出精确整数范围":String(value);}
function renderInventory(){
  if(!inventoryView)return;
  const kind=el("inventory-container").value,data=inventoryView.data;
  const query=el("inventory-filter").value.trim(),items=data[kind];
  const matches=items.filter(item=>!query||String(item.item).includes(query)||String(item.slot).includes(query));
  const capacity=kind==="personal"?data.size:kind==="shared"?data.capacity:null;
  el("inventory-capacity").textContent=inventoryContainers[kind]+" · "+items.length+" 条物品记录"+(capacity===null||capacity===undefined?"":" / 容量 "+inventoryValue(capacity))+" · 显示 "+matches.length+" 项";
  el("inventory-rows").replaceChildren(...matches.map(item=>{
    const row=document.createElement("tr");
    // Protection is defined by the existing projection only on bag entries;
    // other containers have no equivalent per-row protection fact here.
    const protection=kind==="bag"?(item.protect===true?"受保护":item.protect===false?"未标记":"—"):"—";
    for(const value of [item.slot,item.item,item.count,kind==="bag"?item.level:null,protection]){
      const cell=document.createElement("td");
      cell.textContent=inventoryValue(value);
      row.append(cell);
    }
    return row;
  }));
  el("inventory-empty").hidden=matches.length>0;
  el("inventory-details").hidden=false;
}
async function loadInventory(){
  clearInventory("正在读取所选角色的物品…");
  if(!selected||!csrf){clearInventory();return;}
  const target={characterId:selected.characterId,accountId:selected.accountId,name:selected.name};
  const generation=inventoryGeneration,session=csrf;
  try{
    const result=await command("gm-panel",{characterId:target.characterId,panel:"cargo"});
    if(generation!==inventoryGeneration||session!==csrf||
      selected?.characterId!==target.characterId||selected?.accountId!==target.accountId)return;
    const data=result?.data;
    if(result?.panel!=="cargo"||!data||!Object.keys(inventoryContainers).every(kind=>Array.isArray(data[kind])))throw new Error("物品查询结果不完整，请重新读取。");
    inventoryView={target,data};
    el("inventory-status").textContent=target.name+" · "+target.accountId+" · #"+target.characterId+" · 当前查询快照（仅查询）";
    renderInventory();
  }catch(error){
    if(generation===inventoryGeneration)clearInventory("读取物品失败，请核对角色状态后重试。");
    throw error;
  }
}
el("inventory-refresh").onclick=()=>run(loadInventory);
el("inventory-container").onchange=renderInventory;
el("inventory-filter").oninput=renderInventory;


// The existing explicit inbox button still calls the same legacy operation.
// It can involve the server's existing recovery path; the table adds no
// fetch, data scope, write permission, claim, deletion or history cursor.
let inboxView=null,inboxGeneration=0;
const inboxId=value=>{
  if(Number.isSafeInteger(value)&&value>0)return String(value);
  if(typeof value==="string"&&/^[1-9][0-9]{0,19}$/.test(value)&&
    (value.length<20||value<="18446744073709551615"))return value;
  return null;
};
const inboxNumber=value=>Number.isSafeInteger(value)&&value>=0?String(value):
  typeof value==="string"&&/^(0|[1-9][0-9]{0,19})$/.test(value)?value:"—";
function clearInbox(message="请选择角色后手动读取邮箱。"){
  inboxGeneration++;inboxView=null;el("inbox-status").textContent=message;
  el("inbox-rows").replaceChildren();el("inbox-count").textContent="";
  el("inbox-query").value="";el("inbox-state").value="all";
  el("inbox-details").hidden=true;el("inbox-empty").hidden=true;
}
function inboxTime(value){
  if(!Number.isSafeInteger(value)||value<0||value>8640000000000)return "—";
  const time=new Date(value*1000);return Number.isNaN(time.getTime())?"—":time.toLocaleString("zh-CN",{hour12:false});
}
function renderInbox(){
  if(!inboxView||!currentTarget(inboxView.stamp))return;
  const {data}=inboxView;
  const query=el("inbox-query").value.trim().toLowerCase(),state=el("inbox-state").value;
  const visible=data.mails.filter(mail=>{
    if(state==="unread"&&(mail.read||mail.expired)||state==="claimed"&&!mail.claimed||
       state==="unclaimed"&&mail.claimed||state==="expired"&&!mail.expired)return false;
    if(!query)return true;
    if(query.length>120)return false;
    const id=inboxId(mail.mailId);
    if(query.startsWith("#"))return id!==null&&id===query.slice(1);
    return id===query||[mail.title,mail.sender].some(value=>typeof value==="string"&&value.toLowerCase().includes(query));
  });
  el("inbox-count").textContent="服务端共 "+data.total+" 封 · 未读未过期 "+data.unread+" 封 · 最近返回 "+data.mails.length+
    "/最多200 封 · 当前筛选 "+visible.length+" 封（仅本次快照，不是完整历史）";
  el("inbox-rows").replaceChildren(...visible.map(mail=>{
    const tr=document.createElement("tr");
    const cells=[inboxId(mail.mailId)??"编号无法精确显示",mail.title??"—",mail.sender??"—",
      (mail.read?"已读":"未读")+" · "+(mail.claimed?"已领取标记":"未领取标记")+(mail.expired?" · 已过期":""),
      inboxNumber(mail.gold)+" / "+inboxNumber(mail.cera),inboxTime(mail.createdAt),inboxTime(mail.expiresAt)];
    for(const value of cells){const td=document.createElement("td");td.textContent=value;tr.append(td);}
    const attachments=document.createElement("td");
    if(mail.items.length===0)attachments.textContent="无附件";
    else for(const item of mail.items){
      const div=document.createElement("div");
      div.textContent="#"+inboxNumber(item.itemId)+" × "+inboxNumber(item.count)+" · "+(item.claimed?"已领":"未领标记");
      attachments.append(div);
    }
    tr.append(attachments);return tr;
  }));
  el("inbox-empty").hidden=visible.length!==0;
  el("inbox-details").hidden=false;
}
async function loadInbox(){
  clearInbox("正在读取所选角色的邮箱…");
  if(!selected||!csrf){clearInbox();return;}
  const stamp=targetStamp(),generation=inboxGeneration,payload=rolePayload();
  try{
    const response=await command("inbox",payload);
    if(generation!==inboxGeneration||!currentTarget(stamp))return;
    const data=response?.inbox,validMail=m=>m&&typeof m==="object"&&!Array.isArray(m)&&
      (m.title==null||typeof m.title==="string")&&(m.sender==null||typeof m.sender==="string")&&
      ["expired","read","claimed"].every(k=>typeof m[k]==="boolean")&&Array.isArray(m.items)&&
      m.items.every(it=>it&&typeof it==="object"&&typeof it.claimed==="boolean");
    if(response?.characterId!==payload.characterId||response?.accountId!==payload.accountId||
       data?.characterId!==payload.characterId||!Number.isSafeInteger(data.total)||data.total<0||
       !Number.isSafeInteger(data.unread)||data.unread<0||data.unread>data.total||
       !Array.isArray(data.mails)||data.mails.length!==Math.min(data.total,200)||!data.mails.every(validMail))
      throw new Error("邮箱响应的归属或内容不完整，请重新读取。");
    // Retain only the displayed scalar summary; body is intentionally not kept in this view.
    const summary={total:data.total,unread:data.unread,mails:data.mails.map(m=>({mailId:m.mailId,title:m.title,sender:m.sender,
      gold:m.gold,cera:m.cera,createdAt:m.createdAt,expiresAt:m.expiresAt,read:m.read,claimed:m.claimed,expired:m.expired,
      items:m.items.map(it=>({itemId:it.itemId,count:it.count,claimed:it.claimed}))}))};
    inboxView={stamp,data:summary};
    el("inbox-status").textContent=stamp.role.name+" · "+stamp.role.accountId+" · #"+stamp.role.characterId+" · 最近邮件查询快照";
    renderInbox();
  }catch(error){
    if(generation===inboxGeneration)clearInbox("读取邮箱失败，请核对角色状态后重试。");
    throw error;
  }
}
el("inbox-query").oninput=renderInbox;
el("inbox-state").onchange=renderInbox;
el("inbox-filter-reset").onclick=()=>{el("inbox-query").value="";el("inbox-state").value="all";renderInbox();};


// Existing authenticated gm-counts read, projected only after an explicit
// click. Limits here are the backend's management table values, not actual
// admission eligibility. Recovery continues through its original action.
let countsGeneration=0;
const nativeCountKeys=new Set([
  "oculus_daily","oculus_weekly","oculus_reward_weekly","oculus_abyss_reward_daily",
  "fiend_daily","fiend_weekly","exile_daily","exile_weekly","exile_boss_reward_weekly","exile_card_weekly",
  "blackcrow_daily","blackcrow_weekly","blackcrow_reward_weekly","blackcrow_final_daily",
  "blackcrow_daily_522","blackcrow_daily_523","blackcrow_daily_524","blackcrow_daily_525"
]);
function clearCounts(message="请选择角色后手动查询原生管理计数。"){
  countsGeneration++;el("counts-status").textContent=message;
  el("counts-day").textContent="";el("counts-rows").replaceChildren();el("counts-details").hidden=true;
}
function validCountsDay(day){
  if(typeof day!=="string"||!/^\d{8}$/.test(day))return false;
  const y=Number(day.slice(0,4)),m=Number(day.slice(4,6)),d=Number(day.slice(6,8));
  if(y<1000)return false;
  const date=new Date(Date.UTC(y,m-1,d));return date.getUTCFullYear()===y&&date.getUTCMonth()===m-1&&date.getUTCDate()===d;
}
function validCountsRows(rows){
  if(!Array.isArray(rows)||rows.length!==nativeCountKeys.size)return false;
  const seen=new Set();
  for(const row of rows){
    if(!row||typeof row!=="object"||!nativeCountKeys.has(row.key)||seen.has(row.key)||
       typeof row.label!=="string"||!row.label.trim()||
       !Number.isSafeInteger(row.limit)||row.limit<1||row.limit>2147483647||
       !Number.isSafeInteger(row.value)||row.value<0||row.value>2147483647)return false;
    seen.add(row.key);
  }
  return true;
}
async function loadCounts(){
  clearCounts("正在查询所选角色的原生管理计数…");
  if(!selected||!csrf){clearCounts();return;}
  const stamp=targetStamp(),generation=countsGeneration;
  try{
    const payload=rolePayload();
    // The legacy response contains no owner echo: bind it to the current
    // authorized request, session and explicit selected role identity.
    const view=await command("gm-counts",payload);
    if(generation!==countsGeneration||!currentTarget(stamp))return;
    if(!validCountsDay(view?.day)||!validCountsRows(view?.counts))
      throw new Error("管理计数结果不完整或格式无效，请重新查询。");
    el("counts-status").textContent=stamp.role.name+" · "+stamp.role.accountId+" · #"+stamp.role.characterId+" · 原生管理计数快照";
    el("counts-day").textContent="服务端计数日 "+view.day.slice(0,4)+"-"+view.day.slice(4,6)+"-"+view.day.slice(6,8)+"（中国时间 06:00 刷新日键）";
    el("counts-rows").replaceChildren(...view.counts.map(row=>{
      const tr=document.createElement("tr"),caption=document.createElement("td"),key=document.createElement("small");
      const label=document.createElement("strong");label.textContent=row.label;key.textContent=row.key;caption.append(label,key);tr.append(caption);
      for(const value of [row.key.includes("_daily")?"每日":"每周",row.value,row.limit,Math.max(0,row.limit-row.value)]){
        const cell=document.createElement("td");cell.textContent=String(value);tr.append(cell);
      }
      return tr;
    }));
    el("counts-details").hidden=false;
  }catch(error){
    if(generation===countsGeneration)clearCounts("管理计数读取失败，请核对当前角色后重试。");
    throw error;
  }
}
el("read-counts").onclick=()=>run(loadCounts);
