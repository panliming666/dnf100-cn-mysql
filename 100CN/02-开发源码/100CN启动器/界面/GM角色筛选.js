"use strict";
// Pure local filtering of the already authorized, current role-list snapshot.
// Never changes the selected target, sends a request or emits a change event.
function createGmRoleFilter(container,person){
  const doc=container.ownerDocument,by=id=>doc.getElementById(id);
  const query=by("roleFilterQuery"),presence=by("roleFilterOnline"),reset=by("roleFilterReset"),status=by("roleFilterStatus");
  let roles=[],target=null,enabled=false;
  const roleId=n=>Number.isSafeInteger(n)&&n>=1&&n<=65535;
  const matches=(role,term)=>{
    if(term.startsWith("#"))return /^#[1-9][0-9]{0,4}$/.test(term)&&roleId(Number(term.slice(1)))&&role.characterId===Number(term.slice(1));
    return role.name.toLowerCase().includes(term)||role.accountId.toLowerCase().includes(term);
  };
  const setEnabled=value=>{
    enabled=!!value&&target!==null&&!person.disabled&&!container.hidden;
    query.disabled=presence.disabled=reset.disabled=!enabled;
  };
  function clear(){
    roles=[];target=null;container.hidden=true;
    query.value="";presence.value="all";status.textContent="";
    setEnabled(false);
    // Deliberately leave the original select alone. Its normal loading,
    // failure and role-change behavior belongs to the GM controller.
  }
  function render(){
    if(!target)return;
    const input=query.value.trim().toLowerCase();
    const terms=input.split(/[\s,，;；、]+/u).filter(Boolean);
    const unsupported=/(?:^|[\s,，;；、])(?:uid|cid)(?:\s*[:：=]|\s+\d)/iu.test(input);
    const tooLong=input.length>512||terms.length>64;
    const mode=presence.value;
    const matched=unsupported||tooLong?[]:roles.filter(role=>
      (mode==="all"||mode==="online"&&role.online===true||mode==="offline"&&role.online===false)&&
      (terms.length===0||terms.some(term=>matches(role,term))));
    const pinned=!matched.some(role=>role.characterId===target.characterId&&role.accountId===target.accountId);
    const visible=pinned?[target,...matched]:matched;
    const option=role=>{
      const node=doc.createElement("option");
      node.value=String(role.characterId);
      node.textContent=(pinned&&role===target?"当前目标（不匹配筛选） · ":"")+role.name+
        " · Lv."+role.level+" · "+role.accountId+" · #"+role.characterId+
        " · "+(role.online===true?"在线":"离线");
      return node;
    };
    person.replaceChildren(...visible.map(option));
    person.value=String(target.characterId);
    // Changing the option set cannot choose a different recipient. This
    // assignment is not a synthetic select/change event.
    const preserved=pinned?" · 当前操作目标仍保留（不匹配筛选）":" · 当前操作目标保持不变";
    status.textContent=(unsupported?"本仓未提供原生 UID/CID 映射，请用账号或 #角色编号":
      tooLong?"搜索条件过多，请缩短（最多 64 项）":
      "匹配 "+matched.length+" / "+roles.length+" 个角色（状态来自最近读取）")+preserved;
  }
  function show(people,selected){
    clear();
    if(!Array.isArray(people)||!roleId(selected)||
       people.some(role=>!role||!roleId(role.characterId)||typeof role.accountId!=="string"||
          typeof role.name!=="string"||typeof role.online!=="boolean")||
       new Set(people.map(role=>role.characterId)).size!==people.length)return;
    const current=people.find(role=>role.characterId===selected);
    if(!current)return;
    roles=people.slice();target=current;container.hidden=false;
    render();
    setEnabled(!person.disabled);
  }
  function update(event){
    if(enabled&&!person.disabled&&!event?.isComposing)render();
  }
  query.addEventListener("input",update);
  query.addEventListener("compositionend",update);
  query.addEventListener("paste",event=>{
    if(!enabled||person.disabled||!event.clipboardData)return;
    const text=event.clipboardData.getData("text");
    if(!/[\r\n]/.test(text))return;
    event.preventDefault();
    const start=query.selectionStart??query.value.length,end=query.selectionEnd??start;
    const value=(query.value.slice(0,start)+text.replace(/[\r\n]+/g," ")+query.value.slice(end)).slice(0,512);
    query.value=value;query.setSelectionRange(value.length,value.length);render();
  });
  presence.addEventListener("change",update);
  reset.addEventListener("click",()=>{
    if(!enabled||person.disabled)return;
    query.value="";presence.value="all";render();query.focus();
  });
  doc.addEventListener("keydown",event=>{
    if(!enabled||person.disabled||event.isComposing||!event.altKey||event.ctrlKey||event.metaKey||
       event.shiftKey||event.key.toLowerCase()!=="k"||doc.querySelector("dialog[open]"))return;
    event.preventDefault();query.focus();query.select();
  });
  clear();
  return {show,clear,setEnabled};
}
