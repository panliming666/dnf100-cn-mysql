"use strict";
const assert=require("node:assert/strict"),vm=require("node:vm"),fs=require("node:fs"),path=require("node:path");
class Element{
  constructor(tag){this.tagName=tag;this.children=[];this.textContent="";this.value="";this.min=this.max="";}
  append(...nodes){this.children.push(...nodes);}replaceChildren(...nodes){this.children=[];this.append(...nodes);}
  set innerHTML(_){throw Error("UI must render plain text");}
}
const workspace=new Element("div"),nav=new Element("nav"),calls=[];
const fixture={guilds:[{guild:{id:1,name:"<img onerror=alert(1)>"},stamp:"snapshot",facilities:[{npc:400001064,level:2,upgrade:0}],members:[{id:2,name:"<script>",contribution:{total:200,points:100,monthly:150}}]}]};
const source=path.resolve(__dirname,"../../100CN/02-开发源码/精灵的诗歌/src/FreshRoot/RemoteGm/guild-management.js");
vm.runInNewContext(fs.readFileSync(source,"utf8"),{document:{createElement:t=>new Element(t),querySelector:()=>nav},el:()=>workspace,crypto:{randomUUID:()=>"new-request"},
 command:async op=>op==="guild-management"?structuredClone(fixture):{revision:4,hideStory:true},review:async(op,payload)=>calls.push({op,payload})});
const all=n=>[n,...n.children.flatMap(all)],find=text=>all(workspace).find(n=>n.tagName==="button"&&n.textContent===text);
(async()=>{
 await find("读取公会").onclick();assert(all(workspace).some(n=>n.textContent.includes("<img onerror")));
 const level=all(workspace).find(n=>n.tagName==="input"&&n.value===2);level.value="3";
 await find("保存设施").onclick();assert.equal(calls[0].op,"guild-management-update");
 assert.equal(calls[0].payload.level,3);assert.equal(calls[0].payload.stamp,"snapshot");assert.equal(calls[0].payload.requestId,"new-request");
 assert.equal(fixture.guilds[0].facilities[0].level,2);
 await find("读取剧情显示设置").onclick();await find("保存显示设置").onclick();assert.equal(calls[1].payload.revision,4);
 console.log("PASS guild UI: text rendering, facility controls, concurrency token, new receipt, independent story preference");
})().catch(e=>{console.error(e);process.exitCode=1;});
