"use strict";
// Configuration uses the existing authenticated command endpoint and review
// dialog. User-provided labels are assigned as text, never interpreted as HTML.
(()=>{
  let settings=null;
  const jobs=["鬼剑士（男）","格斗家（女）","神枪手（男）","魔法师（女）","圣职者（男）","神枪手（女）","暗夜使者","格斗家（男）","魔法师（男）","黑暗武士","缔造者","鬼剑士（女）","守护者","魔枪士","圣职者（女）","枪剑士"];
  const rarity=["普通","高级","稀有","神器","史诗","勇者","传说","神话"];
  const limits={none:"不限购",daily:"每日",weekly:"每周",monthly:"每月",lifetime:"永久"};
  const node=(tag,text,cls)=>{const n=document.createElement(tag);if(text!==undefined)n.textContent=text;if(cls)n.className=cls;return n;};
  const button=(text,action)=>{const b=node("button",text);b.type="button";b.onclick=action;return b;};
  const panel=node("section",undefined,"card");panel.id="operating-panel";
  panel.append(node("h2","拾取奖励与循环商店"),node("p","先读取当前配置，再修改上架、回收和奖励规则。游戏中输入“循环商店”查看商品；输入“兑换 编号 次数”或“回收 编号 次数”使用。"));
  const status=node("p","尚未读取运营配置。");panel.append(status);
  const bar=node("div",undefined,"actions");bar.append(button("读取运营配置",()=>run(load)),button("查看最近兑换流水",()=>run(async()=>print(await command("operating-history")))));panel.append(bar);
  el("workspace").append(panel);
  const link=node("a","拾取与循环经济");link.href="#operating-panel";document.querySelector(".section-links")?.append(link);
  function field(parent,label,type="text",value="",choices){
    const wrap=node("label",label),input=node(type==="select"?"select":"input");
    if(type!=="select")input.type=type;
    if(choices)for(const [key,text] of Object.entries(choices)){const o=node("option",text);o.value=key;input.append(o);}
    if(type==="checkbox"){input.checked=!!value;input.style.width="auto";}else input.value=String(value);
    if(type==="number"){input.min="0";input.step="1";}
    wrap.append(input);parent.append(wrap);return input;
  }
  function number(input){const n=Number(input.value);if(!Number.isSafeInteger(n)||n<0)throw new Error("请填写非负整数。");return n;}
  function table(headers){const wrap=node("div",undefined,"task-table-wrap"),t=node("table"),head=node("thead"),tr=node("tr");for(const h of headers)tr.append(node("th",h));head.append(tr);const body=node("tbody");t.append(head,body);wrap.append(t);panel.append(wrap);return body;}
  function cells(body,texts,actions){const tr=node("tr");for(const text of texts)tr.append(node("td",String(text)));const td=node("td");for(const [text,action]of actions)td.append(button(text,action));tr.append(td);body.append(tr);}
  function itemRows(parent){
    const area=node("div"),rows=[];
    function add(value={item:0,count:1}){const r=node("div",undefined,"grid"),id=field(r,"物品编号","number",value.item),count=field(r,"数量","number",value.count);id.min=count.min="1";const record={r,id,count};r.append(button("移除",()=>{r.remove();rows.splice(rows.indexOf(record),1);}));rows.push(record);area.append(r);}
    parent.append(area,button("添加奖励物品",()=>add()));
    return {get:()=>rows.map(r=>({item:number(r.id),count:number(r.count)})),set(values){area.replaceChildren();rows.length=0;for(const v of values)add(v);}};
  }
  function costRows(parent){
    const area=node("div"),rows=[];
    function add(value={kind:"item",item:3037,count:1,rarity:-1}){
      const r=node("div",undefined,"grid"),kind=field(r,"消耗种类","select",value.kind,{item:"指定物品",gold:"金币",cera:"点券",gear:"装备回收"});
      const id=field(r,"物品编号（装备填 0 表示按品质）","number",value.item),count=field(r,"每次消耗","number",value.count),grade=field(r,"装备品质","select",Math.max(0,value.rarity),rarity);
      count.min="1";const record={r,kind,id,count,grade};r.append(button("移除材料",()=>{r.remove();rows.splice(rows.indexOf(record),1);}));
      kind.onchange=()=>{id.disabled=["gold","cera"].includes(kind.value);grade.disabled=kind.value!=="gear";};kind.onchange();rows.push(record);area.append(r);
    }
    parent.append(area,button("添加消耗材料",()=>add()));
    return {get:()=>rows.map(r=>({kind:r.kind.value,item:["gold","cera"].includes(r.kind.value)?0:number(r.id),count:number(r.count),rarity:r.kind.value==="gear"?number(r.grade):-1})),set(values){area.replaceChildren();rows.length=0;for(const v of values)add(v);}};
  }
  function copy(){if(!settings)throw new Error("请先读取运营配置。");return structuredClone(settings);}
  async function save(next){await review("operating-settings-update",next);await run(load);}
  async function change(kind,id,action){const next=copy();const index=next[kind].findIndex(x=>x.id===id);if(index<0)throw new Error("规则已变化，请重新读取。");if(action==="delete")next[kind].splice(index,1);else next[kind][index].enabled=!next[kind][index].enabled;await save(next);}
  panel.append(node("h3","拾取规则"));
  const pickupBody=table(["编号／名称","触发物品","奖励","播报","状态","操作"]);
  const pf=node("form"),pg=node("div",undefined,"grid");pf.append(pg);panel.append(pf);
  const p={id:field(pg,"规则编号","number",1),name:field(pg,"物品显示名称","text",""),item:field(pg,"触发物品编号（0 表示按装备品质）","number",0),rarity:field(pg,"最低装备品质","select",4,rarity),count:field(pg,"最低拾取数量","number",1),dungeon:field(pg,"限定副本编号（0 表示全部）","number",0),cera:field(pg,"每次额外点券","number",0),enabled:field(pg,"启用规则","checkbox",true),announce:field(pg,"全服播报","checkbox",true),link:field(pg,"显示可点击物品链接","checkbox",true),message:field(pg,"播报内容（支持 {player}、{item}、{count}）","text","{player} 获得了 {item} ×{count}")};
  p.id.min=p.count.min="1";p.name.maxLength=60;p.message.maxLength=160;
  const pi=itemRows(pf),ps=node("button","核对并保存拾取规则","primary");ps.type="submit";pf.append(ps);
  function editPickup(v){p.id.value=v.id;p.name.value=v.name;p.item.value=v.item;p.rarity.value=v.minRarity;p.count.value=v.minimumCount;p.dungeon.value=v.dungeon||0;p.cera.value=v.cera;p.enabled.checked=v.enabled;p.announce.checked=v.announce;p.link.checked=v.itemLink;p.message.value=v.message;pi.set(v.items);pf.scrollIntoView({block:"center"});}
  pf.onsubmit=event=>{event.preventDefault();void(async()=>{try{const next=copy(),v={id:number(p.id),enabled:p.enabled.checked,item:number(p.item),minRarity:number(p.rarity),minimumCount:number(p.count),cera:number(p.cera),items:pi.get(),announce:p.announce.checked,itemLink:p.link.checked,name:p.name.value.trim(),message:p.message.value,dungeon:number(p.dungeon)};const i=next.pickup.findIndex(r=>r.id===v.id);if(i<0)next.pickup.push(v);else next.pickup[i]=v;await save(next);}catch(e){notify(e.message,true);}})();};
  panel.append(node("h3","商品与回收配方"));
  const offerBody=table(["编号／名称","标签","消耗","奖励","成功率／限购","状态","操作"]);
  const of=node("form"),og=node("div",undefined,"grid");of.append(og);panel.append(of);
  const o={id:field(og,"商品编号","number",1),name:field(og,"商品名称","text",""),tag:field(og,"分类标签","text","常用"),recipe:field(og,"多材料／概率回收配方","checkbox",false),chance:field(og,"成功率（%）","number",100),limit:field(og,"账号限购周期","select","none",limits),count:field(og,"周期内最多兑换次数","number",0),gold:field(og,"成功一次奖励金币","number",0),cera:field(og,"成功一次奖励点券","number",0),enabled:field(og,"上架","checkbox",true)};
  o.id.min="1";o.chance.step="0.01";o.chance.min="0.01";o.chance.max="100";o.name.maxLength=50;o.tag.maxLength=20;
  const career=node("details"),careerSummary=node("summary","可用职业"),careerList=node("div",undefined,"grid");career.append(careerSummary,careerList);of.append(career);const jobBoxes=jobs.map(label=>field(careerList,label,"checkbox",true));career.append(button("全部职业",()=>jobBoxes.forEach(b=>b.checked=true)));
  of.append(node("p","回收失败也会扣除材料；锁定或带打造属性的装备不会参与自动回收。普通商品只允许一种消耗且必定成功。"));
  const costs=costRows(of),oi=itemRows(of),os=node("button","核对并保存商品","primary");os.type="submit";of.append(os);costs.set([{kind:"item",item:3037,count:1,rarity:-1}]);
  function editOffer(v){o.id.value=v.id;o.name.value=v.name;o.tag.value=v.tag;o.recipe.checked=v.recipe;o.chance.value=v.chance/100;o.limit.value=v.limit;o.count.value=v.limitCount;o.gold.value=v.reward.gold;o.cera.value=v.reward.cera;o.enabled.checked=v.enabled;jobBoxes.forEach((b,i)=>b.checked=!!(v.jobs&(1<<i)));costs.set(v.costs);oi.set(v.reward.items);of.scrollIntoView({block:"center"});}
  of.onsubmit=event=>{event.preventDefault();void(async()=>{try{const next=copy();const chance=Math.round(Number(o.chance.value)*100),materials=costs.get();if(!Number.isSafeInteger(chance)||chance<1||chance>10000)throw new Error("成功率请填写 0.01～100%。");if(!o.recipe.checked&&(chance!==10000||materials.length!==1))throw new Error("多材料或概率兑换请勾选回收配方。");const v={id:number(o.id),version:0,enabled:o.enabled.checked,name:o.name.value.trim(),tag:o.tag.value.trim(),jobs:jobBoxes.reduce((mask,b,i)=>mask|(b.checked?(1<<i):0),0),costs:materials,reward:{gold:number(o.gold),cera:number(o.cera),items:oi.get()},chance,limit:o.limit.value,limitCount:number(o.count),recipe:o.recipe.checked};const i=next.offers.findIndex(r=>r.id===v.id);if(i<0)next.offers.push(v);else next.offers[i]=v;await save(next);}catch(e){notify(e.message,true);}})();};
  async function load(){settings=await command("operating-settings");status.textContent=`已读取第 ${settings.revision} 版配置；${settings.pickup.length} 条拾取规则，${settings.offers.length} 件商品／配方。`;
    pickupBody.replaceChildren();offerBody.replaceChildren();
    for(const v of settings.pickup)cells(pickupBody,[`${v.id} ${v.name}`,v.item||`装备品质 ≥ ${rarity[v.minRarity]}`,`${v.cera} 点券；${v.items.length} 种物品`,v.announce?"全服播报":"关闭",v.enabled?"启用":"停用"],[["编辑",()=>editPickup(v)],[v.enabled?"停用":"启用",()=>change("pickup",v.id,"toggle").catch(e=>notify(e.message,true))],["删除",()=>change("pickup",v.id,"delete").catch(e=>notify(e.message,true))]]);
    for(const v of settings.offers)cells(offerBody,[`${v.id} ${v.name}`,v.tag,v.costs.map(c=>`${c.kind==="gold"?"金币":c.kind==="cera"?"点券":c.kind==="gear"?rarity[c.rarity]+"装备":"物品"+c.item}×${c.count}`).join("＋"),`${v.reward.gold} 金币／${v.reward.cera} 点券／${v.reward.items.length} 种物品`,`${v.chance/100}%／${limits[v.limit]} ${v.limitCount||""}`,v.enabled?"上架":"下架"],[["编辑",()=>editOffer(v)],[v.enabled?"下架":"上架",()=>change("offers",v.id,"toggle").catch(e=>notify(e.message,true))],["删除",()=>change("offers",v.id,"delete").catch(e=>notify(e.message,true))]]);
  }
})();
