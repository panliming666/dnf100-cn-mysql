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


// Global create/login gifts. No role selector, generic GM operation or new
// endpoint is reused: this module only calls the two explicitly gated routes.
let giftSnapshot=null,giftEdit=null,giftGeneration=0,giftReviewAwaiting=false;
function giftBlock(id,blocked){
  const button=el(id);button.dataset.blocked=String(blocked);button.disabled=busy||blocked;
}
function giftAllowed(){return !!csrf&&giftSessionCapability===true;}
function giftStamp(){return {session:sessionEpoch,generation:giftGeneration};}
function giftCurrent(stamp){return giftAllowed()&&stamp.session===sessionEpoch&&stamp.generation===giftGeneration;}
function clearGiftEditor(){
  giftEdit=null;el("gift-form").reset();el("gift-form").hidden=true;el("gift-fields").disabled=true;
  el("gift-select").value="";el("gift-editor-title").textContent="";el("gift-confirm-block").hidden=true;
  el("gift-enabled").disabled=true;giftBlock("gift-save",true);giftBlock("gift-edit-cancel",true);
}
function clearGiftSnapshot(){
  giftGeneration++;giftSnapshot=null;clearGiftEditor();
  el("gift-rows").replaceChildren();el("gift-select").replaceChildren(new Option("请选择",""));
  el("gift-select").disabled=true;el("gift-details").hidden=true;el("gift-empty").hidden=true;
  el("gift-revision").textContent="";giftBlock("gift-new",true);
}
function resetGiftCampaigns(enabled){
  if(giftReviewAwaiting&&reviewAbort)reviewAbort(false);
  clearGiftSnapshot();el("gift-receipt").hidden=true;el("gift-request-id").textContent="";el("gift-result").textContent="";
  const visible=enabled===true&&giftAllowed();
  el("gift-campaign-panel").hidden=!visible;el("gift-link").hidden=!visible;
  giftBlock("gift-refresh",!visible);el("gift-status").textContent="请手动读取活动配置。";
}
function giftInteger(value,min,max=Number.MAX_SAFE_INTEGER){
  if(!Number.isSafeInteger(value)||value<min||value>max)throw new Error("赠送数值无效或超出当前安全整数范围。");
  return value;
}
function giftTime(value){
  if(value===null)return null;
  if(typeof value!=="string"||!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/.test(value)||!Number.isFinite(Date.parse(value)))
    throw new Error("请输入包含明确时区的 ISO 日期，例如 2026-12-24T20:00:00+08:00。");
  return value;
}
function giftText(value,max,required,controlFree=false){
  if(typeof value!=="string"||value.length>max||required&&!value.trim()||controlFree&&/[\u0000-\u001f\u007f-\u009f]/u.test(value))
    throw new Error("赠送名称、标题或正文无效。");
  return value;
}
function giftBool(value){if(typeof value!=="boolean")throw new Error("赠送配置状态无效。");return value;}
function giftTemplate(value){
  if(!value||!Array.isArray(value.attachments)||value.attachments.length>30)throw new Error("赠送附件列表无效或超过30行。");
  const enabled=giftBool(value.enabled);
  return {enabled,title:giftText(value.title,60,enabled,true),body:giftText(value.body,480,enabled),
    gold:giftInteger(value.gold,0,2000000000),attachments:value.attachments.map(item=>{
      if(!item)throw new Error("赠送附件无效。");
      return {itemId:giftInteger(item.itemId,1,4294967294),count:giftInteger(item.count,1,2147483647)};
    })};
}
function giftCampaign(value,allowNew=false){
  if(!value)throw new Error("赠送活动无效。");
  const id=giftInteger(value.id,allowNew?0:1),enabled=giftBool(value.enabled);
  const startUtc=giftTime(value.startUtc),endUtc=giftTime(value.endUtc);
  if(!allowNew&&!startUtc||startUtc&&endUtc&&Date.parse(endUtc)<=Date.parse(startUtc))
    throw new Error("赠送时间范围无效。");
  const newCharacterGift=giftTemplate(value.newCharacterGift),existingCharacterGift=giftTemplate(value.existingCharacterGift);
  if(enabled&&(!newCharacterGift.enabled&&!existingCharacterGift.enabled||id===0))
    throw new Error("启用活动至少需要一封有效模板，新活动必须先保存关闭。");
  return {id,name:giftText(value.name,60,true,true),enabled,claimScope:giftInteger(value.claimScope,0,1),startUtc,endUtc,newCharacterGift,existingCharacterGift};
}
function giftView(value){
  if(!value||!Array.isArray(value.campaigns)||!Array.isArray(value.counts)||value.campaigns.length!==value.counts.length)
    throw new Error("赠送活动响应不完整，请重新读取。");
  const revision=giftInteger(value.revision,0),campaigns=value.campaigns.map(c=>giftCampaign(c)),counts=value.counts.map(c=>({
    campaignId:giftInteger(c?.campaignId,1),pending:giftInteger(c?.pending,0),delivered:giftInteger(c?.delivered,0),failed:giftInteger(c?.failed,0)
  }));
  const ids=new Set(campaigns.map(c=>c.id)),countIds=new Set(counts.map(c=>c.campaignId));
  if(ids.size!==campaigns.length||countIds.size!==counts.length||counts.some(c=>!ids.has(c.campaignId)))
    throw new Error("赠送活动编号或统计不一致。");
  // Copy only management DTO fields, never display arbitrary response data.
  return {revision,campaigns,counts};
}
function renderGiftView(view){
  clearGiftSnapshot();giftSnapshot=view;
  el("gift-revision").textContent="账本版本 "+view.revision+" · 共 "+view.campaigns.length+" 项活动";
  for(const c of view.campaigns){
    const count=view.counts.find(r=>r.campaignId===c.id);
    const row=document.createElement("tr");
    for(const value of ["#"+c.id+" · "+c.name,(c.enabled?"已启用":"已关闭")+" · "+(c.claimScope===1?"每账号一次":"每角色一次"),
      c.startUtc+" 至 "+(c.endUtc??"长期"),count.pending+" / "+count.delivered+" / "+count.failed]){
      const cell=document.createElement("td");cell.textContent=value;row.append(cell);
    }
    el("gift-rows").append(row);
    const option=document.createElement("option");option.value=String(c.id);option.textContent="#"+c.id+" · "+c.name;el("gift-select").append(option);
  }
  el("gift-empty").hidden=view.campaigns.length>0;el("gift-details").hidden=false;
  el("gift-select").disabled=view.campaigns.length===0;giftBlock("gift-new",false);
  el("gift-status").textContent="活动配置已读取。请选择或新建关闭草稿，不会自动发放。";
}
async function loadGiftCampaigns(){
  if(!giftAllowed())return;
  if(giftReviewAwaiting&&reviewAbort)reviewAbort(false);
  clearGiftSnapshot();const stamp=giftStamp();
  el("gift-status").textContent="正在读取活动配置…";
  try{
    const data=await command("gift-campaigns-read",{});
    if(giftCurrent(stamp))renderGiftView(giftView(data));
  }catch(error){
    if(giftCurrent(stamp)){clearGiftSnapshot();el("gift-status").textContent="读取失败："+error.message;throw error;}
  }
}
function updateGiftConfirmation(){
  const requires=!!giftEdit&&(giftEdit.priorEnabled||el("gift-enabled").checked);
  el("gift-confirm-block").hidden=!requires;
  if(!requires)el("gift-confirm-active").checked=false;
  giftBlock("gift-save",!giftEdit||requires&&!el("gift-confirm-active").checked);
}
function showGiftEditor(campaign){
  if(!giftAllowed()||!giftSnapshot||busy||reviewAbort)return;
  giftGeneration++;clearGiftEditor();
  const id=campaign?.id??0;giftEdit={id,priorEnabled:campaign?.enabled===true,revision:giftSnapshot.revision};
  el("gift-editor-title").textContent=id===0?"新建关闭草稿":"编辑 #"+id+" · "+campaign.name;
  el("gift-select").value=id===0?"":String(id);
  el("gift-name").value=campaign?.name??"";el("gift-scope").value=String(campaign?.claimScope??1);
  el("gift-start").value=campaign?.startUtc??"";el("gift-end").value=campaign?.endUtc??"";
  el("gift-enabled").checked=campaign?.enabled===true;el("gift-enabled").disabled=id===0;
  for(const [prefix,template] of [["gift-new",campaign?.newCharacterGift],["gift-old",campaign?.existingCharacterGift]]){
    el(prefix+"-on").checked=template?.enabled===true;el(prefix+"-title").value=template?.title??"";
    el(prefix+"-body").value=template?.body??"";el(prefix+"-gold").value=String(template?.gold??0);
    el(prefix+"-items").value=(template?.attachments??[]).map(i=>i.itemId+" "+i.count).join("\n");
  }
  el("gift-fields").disabled=false;el("gift-form").hidden=false;giftBlock("gift-edit-cancel",false);updateGiftConfirmation();
}
function parseGiftItems(value){
  const lines=value.trim()?value.trim().split(/\r?\n/u):[];
  if(lines.length>30)throw new Error("附件最多30行。");
  return lines.map(line=>{
    const match=/^([1-9]\d{0,9})[ \t]+([1-9]\d{0,9})$/u.exec(line.trim());
    if(!match)throw new Error("每行附件须填写两个正整数：物品编号 数量。");
    return {itemId:giftInteger(Number(match[1]),1,4294967294),count:giftInteger(Number(match[2]),1,2147483647)};
  });
}
function readGiftForm(){
  const template=prefix=>{
    const raw=el(prefix+"-gold").value;
    if(!/^\d{1,10}$/u.test(raw))throw new Error("请填写合法金币整数。");
    return {enabled:el(prefix+"-on").checked,title:el(prefix+"-title").value,body:el(prefix+"-body").value,
      gold:Number(raw),attachments:parseGiftItems(el(prefix+"-items").value)};
  };
  if(!giftEdit||!giftSnapshot||giftEdit.revision!==giftSnapshot.revision)throw new Error("请重新读取活动。");
  const prior=giftEdit.id===0?null:giftSnapshot.campaigns.find(c=>c.id===giftEdit.id);
  if(giftEdit.id!==0&&!prior)throw new Error("当前活动已变化，请重新读取。");
  const campaign=giftCampaign({id:giftEdit.id,name:el("gift-name").value,enabled:el("gift-enabled").checked,
    claimScope:Number(el("gift-scope").value),startUtc:el("gift-start").value.trim()||null,endUtc:el("gift-end").value.trim()||null,
    newCharacterGift:template("gift-new"),existingCharacterGift:template("gift-old")},true);
  const confirmActive=prior?.enabled===true||campaign.enabled;
  if(confirmActive&&!el("gift-confirm-active").checked)throw new Error("需要先明确确认影响全服的启用或修改，再核对操作。");
  return {revision:giftSnapshot.revision,campaign,confirmActive};
}
async function previewGiftCampaign(){
  if(!giftAllowed()||busy||reviewAbort||!giftEdit)return;
  const stamp=giftStamp(),edit=giftEdit,payload=readGiftForm(),c=payload.campaign;
  el("review-target").textContent=(c.id?"全服活动 #"+c.id+" · ":"新建关闭草稿 · ")+c.name+" · 账本版本 "+payload.revision;
  const scope=c.claimScope===1?"每账号一次":"每角色一次";
  el("review-description").textContent=payload.confirmActive
    ?(c.enabled?"启用或修改全服赠送活动（"+scope+"）。以后符合条件并合法登录的角色可能收到邮件；":"关闭已启用活动（"+scope+"）。")+"当前操作不会立即发邮件，已送邮件和领取记录保留。"
    :"仅保存关闭的活动草稿（"+scope+"），不会发放或启用。";
  el("review-description").textContent+=" 开始："+(c.startUtc??"提交时服务器当前 UTC")+"；结束："+(c.endUtc??"长期")+"。";
  el("review-parameters").textContent=JSON.stringify({operation:"gift-campaigns-save",payload},null,2);
  el("review").showModal();giftReviewAwaiting=true;
  const accepted=await new Promise(resolve=>{
    reviewAbort=resolve;el("cancel").onclick=()=>resolve(false);el("confirm").onclick=()=>resolve(true);el("review").oncancel=()=>resolve(false);
  });
  giftReviewAwaiting=false;reviewAbort=null;if(el("review").open)el("review").close();
  if(!accepted||!giftCurrent(stamp)||giftEdit!==edit)return;
  const id=crypto.randomUUID().replaceAll("-","");
  await run(async()=>{
    if(!giftCurrent(stamp)||giftEdit!==edit)return;
    clearGiftEditor();el("gift-receipt").hidden=false;el("gift-request-id").textContent="操作编号 "+id;
    el("gift-result").textContent="正在提交本次确认…";
    try{
      const reply=await api("/api/command",{operation:"gift-campaigns-save",payload,requestId:id});
      if(!giftCurrent(stamp))return;
      if(reply.requestId!==id)throw new Error("返回的操作编号未确认。");
      const confirmed=giftView(reply.data);
      if(confirmed.revision!==payload.revision+1)throw new Error("返回的活动版本未确认。");
      renderGiftView(confirmed);
      el("gift-result").textContent="已保存配置，账本版本 "+confirmed.revision+"。没有立即发送邮件。";
      notify("赠送活动配置已保存，操作回执已确认。");
    }catch(error){
      if(giftCurrent(stamp)){
        clearGiftSnapshot();el("gift-status").textContent="提交结果需核对，请手动读取活动；不会自动重试。";
        el("gift-result").textContent="操作未确认："+error.message+"。请先核对活动与上述操作编号，不要直接重复提交。";
        throw error;
      }
    }
  });
}
el("gift-refresh").onclick=()=>run(loadGiftCampaigns);
el("gift-new").onclick=()=>showGiftEditor(null);
el("gift-select").onchange=()=>{
  if(!giftAllowed()||!giftSnapshot||busy||reviewAbort){el("gift-select").value=giftEdit?.id?String(giftEdit.id):"";return;}
  const value=el("gift-select").value,record=giftSnapshot.campaigns.find(c=>String(c.id)===value);
  if(record)showGiftEditor(record);else{giftGeneration++;clearGiftEditor();}
};
el("gift-edit-cancel").onclick=()=>{if(!busy&&!reviewAbort){giftGeneration++;clearGiftEditor();}};
el("gift-form").oninput=event=>{
  if(!giftEdit)return;
  if(giftReviewAwaiting&&reviewAbort){giftGeneration++;reviewAbort(false);}
  if(event.target!==el("gift-confirm-active"))el("gift-confirm-active").checked=false;
  updateGiftConfirmation();
};
el("gift-enabled").onchange=()=>{el("gift-confirm-active").checked=false;updateGiftConfirmation();};
el("gift-confirm-active").onchange=updateGiftConfirmation;
el("gift-form").onsubmit=event=>{event.preventDefault();void previewGiftCampaign().catch(error=>notify(error.message,true));};
resetGiftCampaigns(giftSessionCapability);
