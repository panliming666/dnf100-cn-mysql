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
