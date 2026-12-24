"use strict";
// This diagnostic module only receives the selected role's read DTO.
// No HTML insertion, write tokens, network requests or action buttons.
function mountGmPersonalRead(container,tab,response,role,onPage){
  const doc=container.ownerDocument;
  const fail=()=>{container.replaceChildren();throw new Error("只读查询结果不完整，请刷新。");};
  const node=(tag,value)=>{const n=doc.createElement(tag);if(value!==undefined)n.textContent=String(value);return n;};
  const integer=n=>Number.isSafeInteger(n)&&n>=0;
  const id=s=>typeof s==="string"&&/^[1-9][0-9]{0,19}$/.test(s)&&BigInt(s)<=18446744073709551615n;
  const scalar=v=>typeof v==="number"&&!Number.isSafeInteger(v)?"超出精确整数范围":v==null?"—":String(v);
  const date=v=>integer(v)&&v<=8640000000000?new Date(v*1000).toLocaleString("zh-CN",{hour12:false}):"—";
  const bool=v=>typeof v==="boolean";
  const row=(pairs)=>{const item=node("article"),dl=node("dl");
    for(const [label,value] of pairs){const group=node("div");group.append(node("dt",label),node("dd",scalar(value)));dl.append(group);}
    item.append(dl);return item;
  };
  const control=(label,options)=>{const b=node("button",label);b.type="button";b.className="btn";
    b.onclick=()=>{if(b.disabled||!container.isConnected)return;for(const other of nav.querySelectorAll("button"))other.disabled=true;onPage(options);};return b;};
  const summary=node("p"),list=node("div"),nav=node("div");
  summary.setAttribute("role","status");list.className="gm-history";nav.className="gm-actions";
  if(tab==="post-history"){
    const data=response?.data,items=data?.messages;
    if(response?.panel!=="post-history"||response.readOnly!==true||data?.characterId!==role.characterId||
       !integer(data?.total)||!Array.isArray(items)||items.length>50||items.length>data.total||
       !(data.nextBeforeId===null||id(data.nextBeforeId))||
       items.some(m=>!id(m.id)||typeof m.title!=="string"||typeof m.sender!=="string"||
          ![m.read,m.saved,m.claimed,m.pending,m.expired].every(bool)||!Array.isArray(m.items)||
          m.items.some(i=>!integer(i.itemId)||typeof i.count!=="number"||!bool(i.claimed)))||
       new Set(items.map(m=>m.id)).size!==items.length||
       items.some((m,i)=>i>0&&BigInt(items[i-1].id)<=BigInt(m.id))||
       data.nextBeforeId!==null&&(!items.length||data.nextBeforeId!==items.at(-1).id))fail();
    summary.textContent="留存邮件共 "+data.total+" 封 · 本页 "+items.length+" 封。过期记录仅供核对，金额不是可领余额。";
    for(const m of items){
      list.append(row([["邮件编号",m.id],["标题",m.title],["发件人",m.sender],["收到",date(m.createdAt)],
        ["到期",date(m.expiresAt)],["状态",[m.read?"已读":"未读",m.saved?"收藏":"未收藏",m.claimed?"已领":"未领",
            m.pending?"含待领内容":"无待领内容",m.expired?"已过期":"未过期"].join(" / ")],
        ["原信金币",m.gold],["原信点券",m.cera],
        ["附件",m.items.length?m.items.map(i=>"#"+scalar(i.itemId)+" × "+scalar(i.count)+(i.claimed?"（已领取）":"")).join("；"):"无"]]));
    }
    if(!items.length)list.append(node("p","当前页没有留存邮件。"));
    nav.append(control("返回第一页",{}));
    if(data.nextBeforeId!==null)nav.append(control("下一页",{beforeId:data.nextBeforeId}));
  }else if(tab==="auction-own"){
    if(!response||!bool(response.marketEnabled)||!integer(response.page)||response.page<1||
       response.page>2147483647||response.pageSize!==20||!integer(response.total)||
       !Array.isArray(response.rows)||response.rows.length>20||response.rows.length>response.total||
       response.rows.some(r=>!id(r.listingId)||!id(r.count)||!integer(r.itemId)||r.itemId===0||
          !integer(r.unitPrice)||!integer(r.totalPrice))||
       new Set(response.rows.map(r=>r.listingId)).size!==response.rows.length||
       !response.marketEnabled&&(response.total!==0||response.rows.length!==0))fail();
    summary.textContent=response.marketEnabled?"个人在售共 "+response.total+" 条 · 第 "+response.page+" 页":"拍卖当前关闭，暂无可交易挂单。";
    for(const r of response.rows)list.append(row([["挂单编号",r.listingId],["物品编号",r.itemId],["数量",r.count],
      ["单价（金币）",r.unitPrice],["总价（金币）",r.totalPrice],["上架",date(r.listedAt)],["到期",date(r.expiresAt)]]));
    if(!response.rows.length&&response.marketEnabled)list.append(node("p","当前页没有个人在售记录。"));
    if(response.marketEnabled&&response.page>1)nav.append(control("上一页",{page:response.page-1}));
    if(response.marketEnabled&&response.page<2147483647&&response.page*response.pageSize<response.total)
      nav.append(control("下一页",{page:response.page+1}));
    nav.append(control("返回第一页",{}));
  }else fail();
  container.replaceChildren(summary,list,nav);
}
