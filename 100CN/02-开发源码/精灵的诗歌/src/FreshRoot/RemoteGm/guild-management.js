"use strict";
(()=>{
  const node=(tag,text)=>{const n=document.createElement(tag);if(text!==undefined)n.textContent=text;return n;};
  const panel=node("section");panel.className="card";panel.id="guild-management-panel";
  panel.append(node("h2","公会设施与贡献管理"),node("p","先读取公会。保存会核对当前状态，数据变化时请重新读取。契约天数留空表示保留原期限。"));
  const status=node("p","尚未读取。"),list=node("div"),loadButton=node("button","读取公会");loadButton.type="button";
  panel.append(loadButton,status,list);el("workspace").append(panel);
  const link=node("a","公会设施管理");link.href="#guild-management-panel";document.querySelector(".section-links")?.append(link);
  const button=(text,fn)=>{const b=node("button",text);b.type="button";b.onclick=()=>run(fn);return b;};
  function input(parent,label,value,min,max){const l=node("label",label),n=node("input");n.type="number";n.step="1";if(min!==undefined)n.min=min;if(max!==undefined)n.max=max;n.value=value;l.append(n);parent.append(l);return n;}
  function integer(n){const value=Number(n.value);if(!Number.isSafeInteger(value)||n.min!==""&&value<Number(n.min)||n.max!==""&&value>Number(n.max))throw new Error("请填写范围内的整数。");return value;}
  async function run(fn){try{loadButton.disabled=true;await fn();}catch(e){status.textContent=e.message;}finally{loadButton.disabled=false;}}
  async function save(group,changes){await review("guild-management-update",{guild:group.guild.id,stamp:group.stamp,requestId:crypto.randomUUID(),...changes});await load();}
  async function load(){const data=await command("guild-management");list.replaceChildren();for(const g of data.guilds??[]){
    const box=node("section");box.append(node("h3",`${g.guild.name}（#${g.guild.id}）`));list.append(box);
    for(const f of g.facilities){const row=node("div");row.className="grid";row.append(node("strong",`设施 ${f.npc}`));
      const level=input(row,"等级",f.level,1,f.npc>=400001064?4:5),days=input(row,"契约天数（留空保留）","",0,90);if(f.npc<400001064)days.disabled=true;
      row.append(button("保存设施",()=>{const changes={action:"facility",npc:f.npc,level:integer(level)};if(!days.disabled&&days.value!=="")changes.days=integer(days);return save(g,changes);}));
      if(f.upgrade>0)row.append(button("完成本次升级",()=>save(g,{action:"hurry",npc:f.npc})));box.append(row);
    }
    for(const member of g.members){const row=node("div");row.className="grid";row.append(node("strong",`${member.name}（#${member.id}）`));
      const m=member.contribution,total=input(row,"累计贡献",m.total,0,2147483647),weekly=input(row,"本周贡献",m.points,0,2147483647),monthly=input(row,"本月贡献",m.monthly,0,2147483647);
      row.append(button("保存贡献",()=>save(g,{action:"contribution",character:member.id,total:integer(total),weekly:integer(weekly),monthly:integer(monthly)})));box.append(row);
    }
  }status.textContent=`已读取 ${data.guilds?.length??0} 个公会。`;}
  loadButton.onclick=()=>run(load);
  const view=node("section");view.className="card";
  const readView=button("读取剧情显示设置",async()=>{
    const current=await command("client-view-settings");view.replaceChildren(node("h2","全服剧情显示"),readView);
    const label=node("label","屏蔽选角后的剧情摘要"),hide=node("input");hide.type="checkbox";hide.checked=current.hideStory;label.append(hide);view.append(label);
    view.append(button("保存显示设置",()=>review("client-view-settings-update",{revision:current.revision,hideStory:hide.checked})));
  });
  view.append(node("h2","全服剧情显示"),readView,node("p","下次选角生效。关闭屏蔽时保留角色实际阅读记录；不修改任务和副本动画。"));el("workspace").append(view);
})();
