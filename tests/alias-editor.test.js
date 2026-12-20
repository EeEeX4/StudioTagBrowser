// Run with node --test tests/alias-editor.test.js. Exercise the functions used by the actual editor.
const {test}=require("node:test"),assert=require("node:assert/strict");
const fs=require("node:fs"),vm=require("node:vm"),path=require("node:path");
const js=fs.readFileSync(path.join(__dirname,"../StudioTagAI/app.js"),"utf8");
const source=js.slice(js.indexOf("function splitEditorWords("),js.indexOf("let originalWords="));
const {split,validate}=vm.runInNewContext(source+"\n;({split:splitEditorWords,validate:editorWordError})",{ui:text=>text});
test("preserve spaces in variants and mixed Chinese and English",()=>{
 for(const s of ["长链IK B","台灯 2","MK 2 火箭","机械臂 IK 13","中文 名称"])
  assert.deepEqual([...split(s,false)],[s]);
 assert.deepEqual([...split("长链IK B， 短链 A、台灯 2,短链 A",false)],["长链IK B","短链 A","台灯 2"]);
 assert.deepEqual([...split("台灯 灯具，灯光",true)],["台灯","灯具","灯光"]);
 assert.deepEqual([...split("  ， 、 ",false)],[]);
});
test("punctuation inside names stays inside",()=>{
 assert.deepEqual([...split("斩击（扩散、大范围），角色「走,快走」,图案(熊款,粉色)")],["斩击（扩散、大范围）","角色「走,快走」","图案(熊款,粉色)"]);
 assert.deepEqual([...split("武器（部件【左，右】、枪身 A），弹匣",true)],["武器（部件【左，右】、枪身 A）","弹匣"]);
});
test("show the invalid term instead of a generic length alert",()=>{
 assert.equal(validate(["长链IK B"]),"");
 assert.match(validate(["长链IK","B"]),/第 2 个词「B」/);
 assert.match(validate(["中".repeat(25)]),/24/);
 assert.equal(validate(["中".repeat(24)]),"");
 assert.match(validate(["台灯","灯光/装饰"]),/第 2 个词/);
 assert.match(validate(Array(9).fill("灯")),/最多 8/);
 assert.equal(validate([]),"");
});
