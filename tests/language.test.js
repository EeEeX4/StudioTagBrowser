const {test}=require("node:test"),assert=require("node:assert/strict");
const fs=require("node:fs"),vm=require("node:vm"),path=require("node:path");
const read=name=>fs.readFileSync(path.join(__dirname,"../StudioTagAI",name),"utf8");
for(const [i,lang] of ["zh-CN","en","ja","ko"].entries()){
 test("Manager UI and category values: "+lang,()=>{
   const select={},node={nodeValue:"同步道具目录",parentElement:{closest:()=>false}};
   let first=true;
   const document={documentElement:{},getElementById:()=>select,querySelectorAll:()=>[],
     createTreeWalker:()=>({nextNode:()=>{const r=first;first=false;return r},currentNode:node})};
   const context=vm.createContext({document,NodeFilter:{SHOW_TEXT:4},localStorage:{getItem:()=>lang}});
   const app=read("app.js");
   const declarations=["const esc=","const categoryOption=","const primary="].map(s=>app.split("\n").find(l=>l.startsWith(s))).join("\n");
   const editor=app.slice(app.indexOf("function splitEditorWords("),app.indexOf("let originalWords="));
   const {ui,uiCategory,categoryOption,primary,editorWordError}=vm.runInContext(read("locale.js")+"\n"+declarations+"\n"+editor+"\n;({ui,uiCategory,categoryOption,primary,editorWordError})",context);
   assert.equal(select.value,lang);
   assert.equal(node.nodeValue,["同步道具目录","Sync catalog","目録を同期","목록 동기화"][i]);
   assert.equal(uiCategory("自建/保存"),"自建/保存");
   assert.ok(primary("家具/灯具")&&!primary("管理/常用收藏"));
   assert.equal(editorWordError(["长链IK B"]),"");
   assert.ok(editorWordError(["BH-12"]).includes("BH-12"));
   for(const row of read("ui.tsv").trimEnd().split(/\r?\n/)){
     const fields=row.split("\t");
     if(!fields[0].startsWith("@"))continue;
     const key=fields[0].slice(1),label=i?fields[i]:key;
     assert.equal(categoryOption(key),'<option value="'+key+'">'+label.replaceAll('&','&#38;')+'</option>');
   }
 });
}
