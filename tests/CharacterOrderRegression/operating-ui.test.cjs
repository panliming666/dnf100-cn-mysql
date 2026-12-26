"use strict";
const assert=require("node:assert/strict"),fs=require("node:fs"),path=require("node:path"),vm=require("node:vm");
class Element{
  constructor(tag){this.tagName=tag;this.children=[];this.style={};this.textContent="";this.value="";}
  set innerHTML(_){throw Error("Operating settings must not interpret user text as HTML");}
  append(...rows){for(const row of rows){row.parentElement=this;this.children.push(row);}}
  replaceChildren(...rows){this.children=[];this.append(...rows);}
  remove(){this.parentElement.children=this.parentElement.children.filter(row=>row!==this);}
  scrollIntoView(){}
}
const workspace=new Element("div"),nav=new Element("nav"),calls=[];
const suspicious="<img src=x onerror=alert(1)>";
const settings={revision:7,pickup:[{id:1,enabled:true,item:3037,minRarity:0,minimumCount:1,cera:7,items:[],announce:true,itemLink:false,name:suspicious,message:"{player} 获得 {item}",dungeon:0}],
  offers:[{id:17,version:7,enabled:true,name:"多材料回收",tag:"材料",jobs:65535,costs:[{kind:"item",item:3037,count:2,rarity:-1},{kind:"gold",item:0,count:10,rarity:-1}],reward:{gold:0,cera:3,items:[]},chance:5000,limit:"daily",limitCount:3,recipe:true}]};
const context=vm.createContext({document:{createElement:tag=>new Element(tag),querySelector:()=>nav},el:id=>{assert.equal(id,"workspace");return workspace;},structuredClone,
  run:async action=>action(),command:async operation=>{assert.equal(operation,"operating-settings");return structuredClone(settings);},
  review:async(operation,payload)=>calls.push({operation,payload}),notify:message=>{throw Error(message);},print:()=>{}});
const source=path.resolve(__dirname,"../../100CN/02-开发源码/精灵的诗歌/src/FreshRoot/RemoteGm/operating.js");
vm.runInContext(fs.readFileSync(source,"utf8"),context,{filename:source});
function all(root){return [root,...root.children.flatMap(all)];}
(async()=>{
  assert.equal(workspace.children.length,1);assert.equal(nav.children[0].textContent,"拾取与循环经济");
  await all(workspace).find(row=>row.tagName==="button"&&row.textContent==="读取运营配置").onclick();
  assert(all(workspace).some(row=>row.tagName==="td"&&row.textContent.includes(suspicious)),"untrusted names are retained as text");
  const rows=all(workspace).filter(row=>row.tagName==="tr");
  const offer=rows.find(row=>row.children.some(cell=>cell.textContent.includes("17 多材料回收")));
  assert(offer.children.some(cell=>cell.textContent.includes("物品3037×2＋金币×10")));
  assert(offer.children.some(cell=>cell.textContent.includes("50%／每日 3")));
  const pickup=rows.find(row=>row.children.some(cell=>cell.textContent.includes(suspicious)));
  await all(pickup).find(row=>row.tagName==="button"&&row.textContent==="停用").onclick();
  assert.equal(calls.length,1);assert.equal(calls[0].operation,"operating-settings-update");
  assert.equal(calls[0].payload.revision,7);assert.equal(calls[0].payload.pickup[0].enabled,false);
  assert.equal(settings.pickup[0].enabled,true,"edits do not mutate the loaded settings before review");
  console.log("PASS operating UI: startup, plain-text rendering, multi-material display, limits, reviewed revisioned updates");
})().catch(error=>{console.error(error);process.exitCode=1;});
