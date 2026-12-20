"use strict";
const $=id=>document.getElementById(id), token=location.hash.slice(1)||sessionStorage.stToken;
if(location.hash){sessionStorage.stToken=token;history.replaceState(null,"","/")}
let data,offset=0,selected=new Map(),state,settings,editing,resume=false,timer,toastTimer,requestId=0;
const labels={new:ui("未分析"),pending:ui("待审核"),approved:ui("已发布"),uncertain:ui("需确认"),rejected:ui("已拒绝"),error:ui("失败")};
const esc=x=>String(x??"").replace(/[&<>"']/g,c=>"&#"+c.charCodeAt(0)+";");
const val=id=>$(id).value.trim(),checked=id=>$(id).checked;
function toast(msg){clearTimeout(toastTimer);$("toast").textContent=msg;$("toast").hidden=false;toastTimer=setTimeout(()=>$("toast").hidden=true,4800)}
async function api(path,p={}){
 const r=await fetch("/"+path,{method:"POST",headers:{"X-Session":token,"Content-Type":"application/json"},body:JSON.stringify(p)});
 if(r.status===403)throw Error(ui("本次会话已过期，请重新打开管理器"));
 if(path==="preview")return r.ok?URL.createObjectURL(await r.blob()):null;
 const body=await r.json();if(!r.ok)throw Error(body.error);return body;
}
function bind(id,fn){$(id).onclick=async()=>{try{await fn()}catch(e){alert(e.message)}}}
function scope(){return {filter:val("filter"),q:val("q"),opinion:val("filter")==="doubts"?val("opinion"):"",pack:$("pack").hidden?"":$("pack").value,offset}}
const categoryOption=t=>'<option value="'+esc(t)+'">'+esc(uiCategory(t))+'</option>';
const primary=t=>!(/^(风格|主题|管理)\//.test(t));
async function intake(){
 const result=await api("packs"),chosen=$("pack").value;
 $("pack").innerHTML=ui('<option value="">全部变更 MOD</option>')+result.map(([m,n])=>'<option value="'+esc(m)+'">'+esc(m||ui("内置"))+' · '+n+'</option>').join("");
 if(result.some(([m])=>m===chosen))$("pack").value=chosen
}
async function showFilter(f){
 $("filter").value=f;$("q").value="";$("opinion").value="";$("pack").value="";await list(true);await status()
}
for(const [id,f] of [["accessoryReview","accessoryReview"],["accessory","accessories"],["changesOnly","inbox"],["reviewNew","inboxReview"]])bind(id,()=>showFilter(f));
bind("unselect",()=>{selected.clear();updateSelection()});
bind("increment",async()=>{
 if(val("filter")!=="incoming")await showFilter("incoming");
 else {await list(true);await status()}
 if(!data.count)return toast(ui("当前筛选没有增量道具，请检查关键词和 MOD"));
 if(state.busy||state.counts.queued)return;
 $("mode").value="flash";$("limit").value=Math.min(data.count,5000);
 task(false)
});
$("opinion").onchange=$("pack").onchange=()=>$("find").click();
function identity(r){return {id:r.id,rev:r.rev,version:r.version}}
function words(r,s){return (r.code?s.keywords:s.aliases)||[]}
function suggest(r){return val("filter")==="approved"?r.applied:r.suggestion}
function updateSelection(){
 $("selectBatch").hidden=!laneHelp[val("filter")]||data.count<=40||!!selected.size;
 $("selectBatch").disabled=!!state?.busy;
 $("selectBatch").textContent=data.count>500?ui("选前 500 件"):ui("选择全部 ")+data.count+ui(" 件");
 $("sel").textContent=ui("已选 ")+selected.size+ui(" 项")+(selected.size?ui(" · 可跨页选 500 项"):"");
 const list=[...selected.values()];
 $("unselect").hidden=!list.length;
 const blocked=!!state?.busy||!list.length||list.length>500||list.some(r=>r.manual||r.accessory||r.applied.id||!["uncertain","pending"].includes(r.state));
 const canAccept=r=>r.lane==="proposed"||r.lane==="doubts";
 const mixed=list.some(r=>!canAccept(r));
 $("catAccept").disabled=blocked||mixed;
 $("catAccept").hidden=!["proposed","doubts"].includes(val("filter"))&&!list.some(canAccept);
 $("catAccept").title=mixed?ui("仅可同时采纳待采纳和分类存疑的道具"):ui("逐件采纳各自的候选主类，保存前可预览");
 const changes=list.some(r=>r.advice?.kind==="change");
 $("catAccept").textContent=changes||val("opinion")==="change"?ui("采纳原候选"):ui("采纳建议");
 $("catAdvice").classList.toggle("primary",val("opinion")==="change");
 $("catAccept").classList.toggle("primary",val("opinion")!=="change");
 $("catAdvice").hidden=!changes&&val("opinion")!=="change";
 $("catAdvice").disabled=blocked||list.some(r=>r.lane!=="doubts"||!r.advice?.tag);
 $("catAdvice").title=ui("按每件的 Luna 建议改类。证据不足的条目请先取消勾选");
 $("catCorrect").disabled=blocked;
 $("catPersonal").disabled=blocked||list.some(r=>r.tags.filter(t=>primary(t)&&data.tags.includes(t)).length!==1);
 $("catPersonal").hidden=!["proposed","doubts","handled","differences"].includes(val("filter"));
 $("keepLocal").hidden=val("filter")!=="conflicts";
 $("undoLocal").hidden=val("filter")!=="kept";
 $("keepLocal").disabled=$("undoLocal").disabled=!!state?.busy||!list.length||list.length>500;
 $("series").disabled=!!state?.busy||list.length!==1;
 $("ruleBook").disabled=!!state?.busy;
 $("terms").disabled=!!state?.busy||list.length!==1||list[0].code;
 $("photos").disabled=!!state?.busy||!list.length||list.length>500||!!state?.photos;
 $("survey").disabled=$("photos").disabled;
 $("combine").disabled=$("photos").disabled||list.length<2;
 $("select").checked=!!data.rows.length&&data.rows.every(r=>selected.has(r.id));
 $("select").indeterminate=!checked("select")&&data.rows.some(r=>selected.has(r.id));
 $("approve").disabled=!!state?.busy||val("filter")==="approved"||!list.length||list.length>500||list.some(r=>r.state!=="pending"||r.conflict||r.lane==="doubts");
 $("approve").title=list.some(r=>r.conflict)?ui("个人主类与候选不同，发布前需单独统一。分类采纳不会覆盖个人标签"):ui("需勾选待审核项");
 $("reject").disabled=val("filter")==="approved"||!list.length||list.some(r=>!["pending","uncertain","error"].includes(r.state));
 $("remove").disabled=!list.length||list.some(r=>!r.applied.id);
 document.querySelectorAll("#rows tr[data-id]").forEach(tr=>{
  tr.classList.toggle("selected",selected.has(tr.dataset.id));tr.querySelector("input").checked=selected.has(tr.dataset.id);
 });
}
function choose(r,v){
 if(v&&!selected.has(r.id)&&selected.size>=500)return toast(ui("已选满 500 件，可先处理此批"));
 v?selected.set(r.id,r):selected.delete(r.id)
}

const laneHelp={
 proposed:ui("主类已有复核结论，与个人标签不同。勾选后可批量采纳、指定主类或采用个人主类。"),
 doubts:ui("核对后可多选。点「采纳建议」保留每件各自的候选主类，点「批量纠错」统一指定主类。其他疑点会保留。"),
 handled:ui("已采纳或已人工调整的分类。可继续纠错，也可在分类记录中回滚整批操作。"),
 differences:ui("个人标签与当前候选仍不同的全部常规道具，包含已处理项。采纳只影响审核库，发布前仍需统一个人主类。")
};
const verdictLabels={candidate:ui("支持候选"),third:ui("建议第三类"),hold:ui("证据不足"),accept:ui("已采纳"),correct:ui("已纠正"),personal:ui("已选个人"),series:ui("系列人工"),manual:ui("人工确认")};
function showOpinion(a){
 if(!a)return "";
 const text=a.kind==="change"?ui("建议改为 ")+uiCategory(a.tag):a.kind==="agree"?ui("支持原候选"):ui("证据不足");
 return '<div class="opinion '+esc(a.kind)+'"><b>Luna · '+esc(text)+'</b><small>'+esc(a.reason)+'</small></div>'
}
function classBadge(r){
 if(val("filter")==="approved")return "";
 const title=({proposed:ui("待采纳"),doubts:ui("分类存疑"),handled:ui("已处理")})[r.lane];
 if(!title)return r.conflict?ui('<span class="badge conflict">个人主类不同</span>'):"";
 return '<span class="badge '+esc(r.lane)+'">'+title+(verdictLabels[r.verdict]?" · "+verdictLabels[r.verdict]:"")+'</span>'+(r.lane==="handled"&&r.conflict?ui('<span class="badge">与个人主类不同</span>'):'')
}
document.querySelectorAll("[data-lane]").forEach(b=>b.onclick=()=>showFilter(b.dataset.lane).catch(e=>alert(e.message)));
$("moreTools").addEventListener("click",e=>{if(e.target.closest("button"))$("moreTools").open=false});
document.addEventListener("click",e=>{if(!e.target.closest("#moreTools"))$("moreTools").open=false});
const catApi=(op,params={})=>api("category",{op,...params});
let catRequest,catSeq=0;
async function previewCat(){
 const seq=++catSeq;
 $("catSave").disabled=true;$("classPreview").replaceChildren();
 catRequest.tag=val("catChoice");
 if(catRequest.action==="correct"&&!catRequest.tag){$("classNote").textContent=ui("选择一个主类即可预览 ")+catRequest.rows.length+ui(" 件道具的变更。");return}
 $("classNote").textContent=ui("正在检查版本和可操作范围…");
 try{
  const p=await catApi("preview",catRequest);if(seq!==catSeq)return;
  catRequest.token=p.token;
  const other=p.rows.filter(r=>r[5]).length,advice=catRequest.action==="advice",accept=catRequest.action==="accept";
  const note=advice?ui("将按 Luna 建议逐件调整 ")+p.total+ui(" 件的主类。请核对原候选和保存后的分类。"):p.doubts?ui("所选 ")+p.total+ui(" 件中有 ")+p.doubts+ui(" 件分类存疑。将逐件采纳原候选主类，确认后移入「已处理」。"):p.label+"　·　"+p.total+ui(" 件");
  $("classNote").textContent=note+(other?ui(" 另有疑点的 ")+other+ui(" 件仍留在「需确认」。"):"");
  const headings=p.doubts&&accept?ui("<th>存疑原因</th><th>采纳的候选主类</th>"):ui("<th>原候选</th><th>保存后</th>");
  $("classPreview").innerHTML=ui('<table><thead><tr><th>道具 / MOD</th><th>个人主类</th>')+headings+'</tr></thead><tbody>'+
   p.rows.map(([name,mod,old,prior,next,other,reason,opinion])=>{
    const detail=p.doubts&&accept?(reason?ui('<span class="badge doubts">分类存疑</span>')+esc(reason.replace(/^分类复核待定 · (待补证据 · )?/,"").replace(/ · 其他疑点保留$/,"")):ui("已有复核结论")):esc(uiCategory(prior)||ui("未设置"));
    return '<tr><td>'+esc(name)+'<small>'+esc(mod)+'</small></td><td>'+esc(uiCategory(old)||ui("未设置"))+'</td><td>'+detail+showOpinion(opinion)+'</td><td><b class="accent">'+esc(uiCategory(next))+'</b>'+(other?ui('<small>其他疑点保留</small>'):'')+'</td></tr>'
   }).join("")+'</tbody></table>';
  $("classPreview").scrollTop=0;
  $("catSave").textContent=advice?ui("按 Luna 建议保存 ")+p.total+ui(" 件"):accept?ui("确认采纳 ")+p.total+ui(" 件"):ui("保存 ")+p.total+ui(" 件候选");$("catSave").disabled=false
 }catch(e){
  if(seq===catSeq)$("classNote").textContent=e.message.includes("只能采纳已有复核结论")?ui("旧版后台还在运行。请先保存其他编辑，点右上角「退出管理器」，再重新打开「启动标注.cmd」。"):e.message
 }
}
for(const [id,action] of [["catAccept","accept"],["catAdvice","advice"],["catCorrect","correct"],["catPersonal","personal"]])bind(id,async()=>{
 catRequest={action,rows:[...selected.values()].map(identity)};
 $("classTitle").textContent=$(id).textContent;
 $("catField").hidden=action!=="correct";
 $("catChoice").innerHTML=ui('<option value="">请选择主类</option>')+data.tags.filter(t=>primary(t)&&!t.startsWith("配饰/")).map(t=>categoryOption(t)).join("");
 $("catSave").textContent=ui("保存候选");$("classDialog").showModal();await previewCat()
});
$("catChoice").onchange=previewCat;
$("classDialog").onclose=()=>{catSeq++};
bind("catSave",async()=>{
 $("catSave").disabled=true;
 const b=await catApi("apply",catRequest);
 $("classDialog").close();selected.clear();await refresh();toast(ui("分类批次 #")+b.b+ui(" 已保存 ")+b.total+ui(" 件，可在分类记录回滚。未发布"))
});
bind("classJournal",async()=>{
 const {rows}=await catApi("history");
 $("classHistory").innerHTML=rows.map(b=>'<div class="split"><span><b>#'+b.b+'　'+esc(b.label)+'</b><small>'+esc(b.tm)+' · '+b.total+ui(' 件</small></span>')+(b.undone?ui('已回滚'):'<button data-undo="'+b.b+ui('">回滚此批次</button>'))+'</div>').join("")||ui("暂无分类批次");
 document.querySelectorAll("[data-undo]").forEach(b=>b.onclick=async()=>{
  const batch=Number(b.dataset.undo),rec=rows.find(t=>t.b===batch);
  if(!confirm(ui("回滚分类批次 #")+batch+"「"+rec.label+ui("」的 ")+rec.total+ui(" 件候选？")))return;
  try{b.disabled=true;await catApi("undo",{batch});$("classLog").close();selected.clear();await refresh();toast(ui("分类已回滚，发布文件未改动"))}catch(e){b.disabled=false;alert(e.message)}
 });
 $("classLog").showModal()
});
let familyId,previewToken="",ruleSeq=0;
const ruleApi=(op,params={})=>api("series",{op,...params});
function clearRule(){
 ruleSeq++;previewToken="";$("applyRule").disabled=true;
 $("diffRows").replaceChildren();$("ruleSummary").textContent="";
 $("prefixBox").hidden=val("matchMode")!=="prefix"
}
$("ruleFields").oninput=clearRule;
bind("series",async()=>{
 const [r]=selected.values(),info=await ruleApi("info",{id:r.id});
 familyId=r.id;
 $("familyName").textContent=r.name+" · "+words(r,suggest(r)).join("、");
 $("familyScope").textContent=r.mod+"　"+info.pack+"　/　"+r.category+ui("　·　系列名 ")+info.stem;
 $("matchMode").value=r.code?"exact":"family";
 $("seriesPrefix").value=r.name.split(/[ _-]/)[0];$("oldTerm").value=$("newTerm").value="";
 $("seriesTag").innerHTML=ui('<option value="">保留原分类</option>')+info.tags.map(t=>categoryOption(t)).join("");
 const labels={prefix:ui("专名"),names:ui("全名"),tags:ui("分类")};
 const rows=Object.entries(info.entries).flatMap(([k,v])=>Object.entries(v).map(([s,z])=>[labels[k],s,z]));
 $("dictionary").textContent=ui("本目录参考词典和分类规则（")+rows.length+"）　"+([info.term,info.tag,...(info.evidence||[])].filter(Boolean).join(" · ")||ui("本项暂无匹配"));
 $("dictRows").innerHTML=rows.map(a=>"<div>"+a.map(esc).join("　")+" </div>").join("");
 $("dictionary").parentElement.open=false;
 clearRule();$("family").showModal()
});
const spec=()=>({id:familyId,mode:val("matchMode"),prefix:val("seriesPrefix"),tag:val("seriesTag"),find:val("oldTerm"),word:val("newTerm")});
bind("tryRule",async()=>{
 clearRule();const counter=ruleSeq,r=await ruleApi("preview",spec());
 if(counter!==ruleSeq)return;
 previewToken=r.token;$("applyRule").disabled=!r.total;
 $("ruleSummary").textContent=ui("将更新 ")+r.total+ui(" 件　·　无变化 ")+r.unchanged+ui(" 件　·　保护跳过 ")+r.skipped+ui(" 件");
 $("diffRows").innerHTML=r.rows.map(([name,a,b])=>'<div style="padding:8px;border-top:1px solid var(--line);overflow-wrap:anywhere"><b>'+esc(name)+'</b><small>'+esc(a)+'</small>→ '+esc(b)+'</div>').join("")
});
bind("applyRule",async()=>{
 if(!previewToken)return;
 $("applyRule").disabled=true;
 const r=await ruleApi("apply",{...spec(),token:previewToken});
 $("family").close();selected.clear();await refresh();toast(ui("系列纠错 #")+r.b+ui(" 已更新 ")+r.count+ui(" 件，尚未发布"))
});
bind("ruleBook",async()=>{
 const {rules}=await ruleApi("list");
 $("ruleRows").innerHTML=rules.map(({b,tm,pack,cat,spec:s,total,active})=>
  '<section style="padding:10px 0;border-bottom:1px solid var(--line)"><b>#'+b+"　"+esc(s.base)+" · "+total+ui(" 件</b><small>")+esc([tm,pack,cat].join("　"))+"</small>"+
  esc([s.find?s.find+" → "+s.word:s.word,uiCategory(s.tag)].filter(Boolean).join("　"))+
  (active>=0?'<div class="bar">'+(active===1?'<button data-op="disable" data-id="'+b+ui('">停用</button>'):ui("已停用"))+'<button data-op="undo" data-id="'+b+ui('">撤销本批并停用</button></div>'):ui("　已撤销"))+"</section>"
 ).join("")||ui("尚未保存自定义规则。选择一件道具，点击「系列纠错」查看内置词典。");
 $("ruleRows").querySelectorAll("button").forEach(el=>el.onclick=async()=>{
  if(!confirm(el.textContent+" #"+el.dataset.id+"？"))return;
  try{await ruleApi(el.dataset.op,{b:+el.dataset.id});$("ruleLog").close();selected.clear();await refresh();toast(ui("已更新规则记录"))}catch(e){alert(e.message)}
 });
 $("ruleLog").showModal()
});
bind("selectBatch",async()=>{
 const seq=requestId,f=scope();
 if(!laneHelp[f.filter]||selected.size)return;
 $("selectBatch").disabled=true;
 try{
  const res=await api("categorySelection",f);
  if(seq!==requestId||selected.size||JSON.stringify(scope())!==JSON.stringify(f))return;
  if(data.query!==JSON.stringify([f.filter,f.q,f.opinion]))return toast(ui("搜索条件已改变，请先查询再选择"));
  res.rows.forEach(r=>choose(r,true));updateSelection()
 }finally{$("selectBatch").disabled=false}
});
$("select").onchange=()=>{data.rows.forEach(r=>choose(r,checked("select")));updateSelection()};
const chips=arr=>(arr||[]).map(t=>'<span class="chip">'+esc(t)+'</span>').join("");
const observer=new IntersectionObserver(entries=>{for(const entry of entries)if(entry.isIntersecting){
 const el=entry.target;observer.unobserve(el);
 api("preview",{id:el.dataset.pic}).then(url=>{
  if(!url)return;
  if(!el.isConnected){URL.revokeObjectURL(url);return}
  const img=new Image();img.className="thumb";img.src=url;img.alt=ui("道具预览");
  img.onclick=()=>{$("large").querySelector("img").src=img.src;$("large").showModal()};el.replaceWith(img);
 }).catch(()=>{});
}});
async function list(reset=false){
 if(reset){selected.clear();offset=0}
 $("laneInfo").textContent=laneHelp[val("filter")]||ui("按主类处理复核建议。采纳和纠错只改审核库，发布是单独操作。");
 document.querySelectorAll("[data-lane]").forEach(b=>b.setAttribute("aria-pressed",val("filter")===b.dataset.lane?"true":"false"));
 $("localAccessory").hidden=val("filter")!=="accessories";
 $("run").hidden=["accessories","accessoryReview"].includes(val("filter"));
 if(val("filter")==="accessoryReview")$("laneInfo").textContent=ui("配饰单独审核。可按中文分类名、MOD 或原名查询，纠正时仅显示配饰主类。");
 $("pack").hidden=!["incoming","accessories","accessoryReview","inbox","inboxReview"].includes(val("filter"));
 if($("pack").hidden)$("pack").value="";
 if(val("filter")!=="doubts")$("opinion").value="";
 const f=scope(),seq=++requestId,next=await api("list",f);if(seq!==requestId)return;
 next.query=JSON.stringify([f.filter,f.q,f.opinion]);
 data=next;offset=data.offset;
 $("opinion").hidden=f.filter!=="doubts"||(!data.hasAdvice&&!f.opinion);
 if(!$("opinion").hidden)$("laneInfo").textContent=ui("可按 Luna 复审结果筛选后多选。「采纳建议」保留每件原候选，有改类建议时可另选「采纳 Luna 建议」。保存前可预览，整批可回滚。");
 observer.disconnect();document.querySelectorAll("#rows img").forEach(im=>URL.revokeObjectURL(im.src));
 $("rows").innerHTML=data.rows.map(r=>{
  const s=suggest(r),a=words(r,s),source=val("filter")==="approved"?ui("已发布内容"):r.source;
  return '<tr data-id="'+r.id+ui('"><td><input type="checkbox" aria-label="选择"></td><td><span class="thumb" data-pic="')+r.id+ui('">暂无预览</span></td>')+
    '<td class="cell"><div class="name">'+esc(r.display||r.name)+(r.display&&r.display!==r.name?ui('<small>原名 · ')+esc(r.name)+'</small>':'')+(r.code?ui(' <span class="badge pending">保留代号</span>'):'')+'</div><small>'+esc(r.mod)+' · '+esc(r.category)+'</small>'+chips((r.tags||[]).map(uiCategory))+(r.delta?'<span class="badge">'+({added:ui("新增"),changed:ui("更新"),restored:ui("恢复")})[r.delta]+'</span>':'')+(r.manual?ui('<span class="badge pending">个人别名优先</span>'):'')+'</td>'+
    '<td class="cell">'+classBadge(r)+(r.code?chips(a):'<b>'+esc(a.join(" · "))+'</b>')+'<div>'+chips((s.tags||[]).map(uiCategory))+'</div>'+showOpinion(r.advice)+'<small>'+esc((s.reason||(!a.length&&!s.tags?ui("尚无建议"):"")).split("。原依据 ")[0])+'</small>'+
    (s.reason?.includes("。原依据 ")?ui('<details><summary>此前依据</summary>')+esc(s.reason.split("。原依据 ").slice(1).join("。原依据 "))+'</details>':'')+
    (r.applied.id&&r.state!=="approved"&&val("filter")==="approved"?ui('<small>另有分析记录，请在对应列表审核。</small>'):'')+
    (r.applied.id&&r.state!=="approved"&&val("filter")!=="approved"?ui('<small>当前发布 · ')+esc(words(r,r.applied).join("、"))+'</small>':'')+'</td>'+
    '<td class="cell"><span class="badge '+r.state+'">'+labels[r.state]+'</span>'+(s.confidence!=null&&!r.verdict?Math.round(100*s.confidence)+"%":"")+
    '<small>'+esc(source)+ui('</small></td><td><button class="edit">纠正</button></td></tr>');
 }).join("")||'<tr><td colspan="6" style="text-align:center;padding:55px">'+(state.counts.total?ui('当前筛选没有道具，试试其他分类。'):ui('请在工作室打开道具浏览器，选择「工具 → 标注中心」同步目录。'))+'</td></tr>';
 document.querySelectorAll("#rows tr[data-id]").forEach((tr,i)=>{
  const r=data.rows[i];tr.querySelector("input").onchange=e=>{choose(r,e.target.checked);updateSelection()};
  tr.querySelector(".edit").onclick=()=>edit(r);observer.observe(tr.querySelector(".thumb"));
 });
 $("range").textContent=(data.count?offset+1:0)+" – "+(offset+data.rows.length)+ui("　共 ")+data.count+ui(" 件");
 $("prev").disabled=!offset;$("next").disabled=offset+40>=data.count;updateSelection()
}
// A space can be part of a variant name. Only split punctuation outside paired delimiters.
function splitEditorWords(raw,spaces){
 const closes={"(" :")","（":"）","[":"]","【":"】","「":"」","『":"』","“":"”","《":"》"};
 const stack=[],result=[];
 let part="";
 function push(){const text=part.trim();if(text&&!result.includes(text))result.push(text);part=""}
 for(const ch of raw){
  if(ch===stack[stack.length-1])stack.pop();
  else if(closes[ch])stack.push(closes[ch]);
  if(!stack.length&&(/[,，、]/.test(ch)||(spaces&&/\s/.test(ch))))push();
  else part+=ch
 }
 push();return result
}
function editorWordError(terms){
 if(terms.length>8)return ui("当前有 ")+terms.length+ui(" 个词，最多 8 个");
 for(const [i,term] of terms.entries()){
  const prefix=ui("第 ")+(i+1)+ui(" 个词「")+term.slice(0,24)+"」";
  if(!/[一-鿿]/u.test(term))return prefix+ui("需要包含中文。型号或编号请和中文名称写在一起");
  if([...term].length>24)return prefix+ui("超过 24 字，请缩短或用逗号分隔");
  if(/[\x00-\x1f<>/|]/.test(term))return prefix+ui("含有不支持的字符，请移除 < > / | 或控制字符")
 }
 return ""
}
let originalWords=[];
function checkEditorWords(){
 const raw=$("aliases").value,spaces=checked("splitSpaces");
 const terms=!spaces&&raw===originalWords.join("，")?originalWords:splitEditorWords(raw,spaces);
 const message=editorWordError(terms),help=$("wordFeedback");
 $("aliases").setAttribute("aria-invalid",String(!!message));$("save").disabled=!!message;
 help.classList.toggle("invalid",!!message);
 help.textContent=message||(terms.length+ui(" / 8 个词 · 每个最多 24 字")+(spaces?"":ui(" · 保留词内空格")));
 return message?null:terms
}
$("aliases").oninput=checkEditorWords;$("splitSpaces").onchange=checkEditorWords;
function edit(r){
 editing=r;const s=suggest(r);$("editing").textContent=ui("纠正 · ")+r.name;$("basis").textContent=s.reason||r.category;
 $("wordLabel").textContent=r.code?ui("描述标签（保留原代号）"):ui("中文别名");
 originalWords=words(r,s).slice();$("aliases").value=originalWords.join("，");
 $("splitSpaces").checked=false;checkEditorWords();
 $("choices").innerHTML=data.tags.filter(t=>!primary(t)||t.startsWith("配饰/")===r.accessory).map(t=>'<label><input type="checkbox" value="'+esc(t)+'" '+((s.tags||[]).includes(t)?"checked":"")+'> '+esc(uiCategory(t))+'</label>').join("");
 $("tagQuery").value="";
 const local=r.tags.filter(t=>primary(t)&&data.tags.includes(t));
 const current=(s.tags||[]).filter(primary);
 $("editCompare").innerHTML=ui("<p>个人主类　")+esc(local.map(uiCategory).join("、")||ui("未设置"))+ui("</p><p>建议主类　")+esc(current.map(uiCategory).join("、")||ui("未设置"))+"</p>"+
  (r.conflict?ui("<p>可采用建议、个人主类或另选主类。此处保存候选，不会改动个人标签或发布。</p>"):"")+(local.length?ui('<button id="preferLocal">采用个人主类</button>'):"");
 const opts=[...$("choices").querySelectorAll("input")];
 function chooseMain(tag){for(const el of opts)if(primary(el.value))el.checked=el.value===tag}
 if(local.length)$("preferLocal").onclick=()=>chooseMain(local[0]);
 for(const el of opts)el.onchange=()=>{if(el.checked&&primary(el.value))chooseMain(el.value)};
 $("tagQuery").oninput=()=>{for(const el of opts)el.parentElement.hidden=!el.value.includes(val("tagQuery"))&&!uiCategory(el.value).toLowerCase().includes(val("tagQuery").toLowerCase())};
 $("editor").showModal()
}
bind("save",async()=>{
 const terms=checkEditorWords();if(!terms)return;
 const edit={[editing.code?"keywords":"aliases"]:terms,tags:[...document.querySelectorAll("#choices input:checked")].map(x=>x.value)};
 await api("edit",{rows:[identity(editing)],edit});$("editor").close();selected.clear();await refresh();toast(ui("已保存，请在待审核列表确认"))
});
for(const action of ["keepLocal","undoLocal"])bind(action,async()=>{
 const rows=[...selected.values()].map(identity);
 if(!confirm($(action).textContent+" · "+rows.length+ui(" 项？只调整候选主类，保留别名、主题、风格和待审状态。")))return;
 await api(action,{rows});selected.clear();await refresh();
 toast(action==="keepLocal"?ui("已采用个人主类，可在「已沿用个人主类」撤销。未发布"):ui("已恢复原候选，未发布"))
});
for(const action of ["approve","reject","remove"])bind(action,async()=>{
 const rows=[...selected.values()].map(identity);
 if(!confirm(ui("确认")+$(action).textContent+" "+rows.length+ui(" 项？")))return;
 await api(action,{rows});selected.clear();await refresh();toast(action==="reject"?ui("已拒绝建议，保留原有发布内容"):ui("已更新发布文件，请在工作室刷新目录"))
});
async function status(){
 const prev=state;state=await api("status");const c=state.counts;
 document.querySelectorAll("[data-lane]").forEach(b=>{
   b.querySelector("b").textContent=(c[b.dataset.lane]||0).toLocaleString();
   b.setAttribute("aria-pressed",val("filter")===b.dataset.lane?"true":"false");
 });
 $("cancelPhotos").hidden=!state.photos;
 $("photos").hidden=!!state.photos;
 $("photos").disabled=state.busy||!selected.size||selected.size>500;
 $("survey").hidden=!!state.photos;
 $("survey").disabled=$("photos").disabled;
 $("combine").hidden=!!state.photos;
 $("combine").disabled=$("photos").disabled||selected.size<2;
 $("accessoryReview").hidden=!c.accessoryReview;
 $("accessoryReview").textContent=ui("配饰审核 ")+(c.accessoryReview||0).toLocaleString();
 $("localAccessory").disabled=state.busy||!!c.queued;
 $("accessory").hidden=!c.accessories;
 $("accessory").textContent=ui("配饰增量 ")+(c.accessories||0).toLocaleString();
 $("accessory").title=ui("角色配饰单独处理。点击筛选后用「新建任务」分析");
 $("increment").disabled=!!(state.busy||state.photos||c.queued||!c.incoming);
 $("intakeTitle").textContent=c.incoming?ui("可增量分析 ")+c.incoming+ui(" 件 · ")+c.mods+ui(" 个来源"):ui("常规道具已同步，暂无待分析增量");
 $("intakeNote").textContent=ui("已保护或在队列 ")+c.protected+ui(" 件　·　离线保留 ")+c.inactive+ui(" 件　·　只生成候选，审核后才生效");
 $("overview").innerHTML=[[ui("全部道具"),"total","all"],[ui("常规道具增量"),"incoming","incoming"],[ui("待审核"),"pending","pending"],[ui("需确认"),"uncertain","uncertain"],[ui("已发布"),"live","approved"],[ui("剩余任务"),"queued","queue"]].map(([n,k,f])=>
  '<div class="stat '+(val("filter")===f?'active':'')+'" data-filter="'+f+'"><small>'+n+'</small><strong>'+(c[k]||0).toLocaleString()+'</strong></div>').join("");
 document.querySelectorAll(".stat").forEach(d=>d.onclick=()=>{$("filter").value=d.dataset.filter;$("pack").value="";$("q").value="";$("find").click()});
 $("notice").textContent=state.dirty?ui("发布文件未更新，请重试发布"):state.message+(c.error?ui("　·　失败 ")+c.error+ui(" 项"):"");
 if(state.photos)$("notice").textContent+=ui("　·　等待工作室空闲补图");
 else if(state.lastPhotos)$("notice").textContent+="　·　"+state.lastPhotos;
 if(prev?.photos&&!state.photos)await list();
 $("publish").hidden=!state.dirty;$("pause").hidden=!state.busy;
 $("resume").hidden=$("clear").hidden=state.busy||!c.queued;$("run").disabled=state.busy||!!c.queued||!!state.photos;
 $("reload").disabled=state.busy;
 if(prev?.busy&&!state.busy&&!selected.size){if(["incoming","accessories"].includes(val("filter")))$("filter").value="inboxReview";await list()}
}
async function refresh(){await status();await list()}
bind("terms",async()=>{
 const id=[...selected.keys()][0],t=await api("glossary",{id});
 const term=prompt(t.mod+" / "+t.name+ui("\n填写中文专名，下次分析时生效。留空删除该映射。"),t.word);
 if(term===null)return;
 await api("glossary",{id,term});toast(ui("已更新本地专名表，不会修改个人标签或已发布内容"))
});
async function queuePhotos(survey,combine=false){
 const ids=[...selected.keys()];
 const desc=combine?ui("按同 MOD 同目录合拍，同时生成单件图"):survey?ui("生成四格复核图，尝试隔离部件或分帧显示特效"):ui("生成高清图");
 if(!confirm(ui("为选中的 ")+ids.length+ui(" 件道具")+desc+ui("？工作室空闲时逐个渲染，可能短暂卡顿。完成后可用 Flash 重新分析，本地模型需退出工作室。")))return;
 const task=await api("photos",{ids,survey,combine});await status();toast(ui("已加入 ")+task.count+ui(" 项，音频和无模型资源已跳过"))
}
bind("photos",()=>queuePhotos(false));
bind("survey",()=>queuePhotos(true));bind("combine",()=>queuePhotos(true,true));
bind("cancelPhotos",async()=>{await api("cancelPhotos");await status();toast(ui("已取消补图，保留已有图片"))});
bind("find",async()=>{await status();await list(true)});
$("filter").onchange=()=>$("find").click();$("q").onkeydown=e=>{if(e.key==="Enter")$("find").click()};
for(const k of ["prev","next"])bind(k,async()=>{offset+=k==="next"?40:-40;await list();scrollTo(0,0)});
bind("reload",async()=>{await api("reload");await intake();await list(true);await status();toast(ui("已读取最新导出目录"))});
bind("history",async()=>{
 const journal=await api("history");
 $("changes").innerHTML=journal.map(r=>'<div class="split"><span>#'+r.b+'　'+esc(r.tm)+'　'+(r.action==="approve"?ui("发布"):ui("撤下"))+' '+r.total+ui(' 项</span>')+(r.undone?ui('已回滚'):'<button data-batch="'+r.b+ui('">回滚此批次</button>'))+'</div>').join("")||ui("暂无发布记录");
 document.querySelectorAll("[data-batch]").forEach(b=>b.onclick=async()=>{
  if(!confirm(ui("恢复到批次 #")+b.dataset.batch+ui(" 之前的发布内容？")))return;
  try{await api("rollback",{batch:b.dataset.batch});$("journal").close();selected.clear();await refresh();toast(ui("已回滚，请在工作室刷新目录"))}catch(e){alert(e.message)}
 });
 $("journal").showModal()
});
for(const [role,name] of [["text",ui("文本")],["vision",ui("视觉")]]){
 $("providers").insertAdjacentHTML("beforeend",'<section id="'+role+'Service"><h3>'+name+ui('模型</h3><input id="')+role+ui('Url" placeholder="API 地址，含 /v1"><div class="flex"><label>模型名<input id="')+role+ui('Model"></label><label>密钥（可选）<input type="password" autocomplete="off" id="')+role+'Key"></label></div><label><input type="checkbox" id="'+role+ui('Consent"> 允许发送')+(role==="vision"?ui("预览图及文字"):ui("名称、MOD、原生目录"))+ui('至上方远程地址，可能产生费用</label></section>'));
 $(role+"Url").oninput=()=>$(role+"Consent").checked=false
}
function mode(){
 const flash=val("mode")==="flash";
 $("flashPanel").hidden=!flash;
 $("flashPicture").hidden=!checked("vision");
 $("builtin").hidden=val("mode")!=="builtin";$("api").hidden=val("mode")!=="api";
 $("localNote").hidden=flash;
 $("thinkOptions").hidden=flash||!checked("vision");
 $("visionService").hidden=$("proj").hidden=!checked("vision")
}
$("mode").onchange=$("vision").onchange=mode;
function task(cont){
 if(!cont&&["accessories","incoming"].includes(val("filter")))$("mode").value="flash";
 $("flashText").checked=$("flashImages").checked=false;
 resume=cont;$("taskTitle").textContent=resume?ui("继续队列"):ui("新建标注任务");
 $("scope").textContent=resume?ui("继续处理剩余 ")+state.counts.queued+ui(" 项"):selected.size?ui("处理选中的 ")+selected.size+ui(" 项"):ui("按当前筛选顺序处理，共 ")+data.count+ui(" 项");
 $("limit").disabled=resume||!!selected.size;
 for(const role of ["text","vision"]){$(role+"Consent").checked=false}
 mode();$("task").showModal()
}
bind("localAccessory",async()=>{
 const ids=[...selected.keys()];
 if(!confirm(ui("按名称和原生挂点在本地处理 ")+(ids.length||Math.min(data.count,5000))+ui(" 件配饰，仅保存候选。")))return;
 const r=await api("accessoryRules",{...scope(),ids});
 await showFilter("accessoryReview");toast(ui("已生成 ")+r.total+ui(" 件配饰候选，未发布"))
});
bind("run",()=>task(false));bind("resume",()=>task(true));
bind("start",async()=>{
 const config={};for(const k of Object.keys(settings))if(k!=="server")config[k]=(k==="vision"||k==="thinkRetry")?checked(k):val(k);
 config.textKey=val("textKey");config.visionKey=val("visionKey");
 const flash=config.mode==="flash";
 if(flash){
   if(!checked("flashText")||(config.vision&&!checked("flashImages")))return alert(ui("请确认本次云端处理范围。只分析文字可以关闭视觉复核。"));
   config.textKey=val("flashKey");config.visionKey="";
 }
 const n=resume?state.counts.queued:selected.size||Math.min(+val("limit"),data.count);
 if(!resume&&!selected.size&&(!Number.isInteger(+val("limit"))||+val("limit")<1||+val("limit")>5000))return alert(ui("上限应为 1–5000"));
 const p={...scope(),limit:val("limit"),resume,ids:[...selected.keys()],config,cloud:checked(flash?"flashText":"textConsent"),images:checked(flash?"flashImages":"visionConsent")};
 if(!resume&&!selected.size){
  p.ids=await api("targets",{...scope(),limit:p.limit});
  if(!p.ids.length)return alert(ui("当前筛选范围没有道具"));
 }
 if(!confirm(ui("开始处理 ")+(p.ids.length&&!resume?p.ids.length:n)+ui(" 项？")+(flash?ui("将使用 DeepSeek V4.1 Flash，最多 16 并发，仅保存候选。"):config.mode==="api"?ui("请确认服务地址与计费范围。"):ui("模型会在工作室退出后运行。"))))return;
 await api("start",p);$("task").close();selected.clear();updateSelection();await status()
});
$("task").onclose=()=>{$("flashKey").value=$("textKey").value=$("visionKey").value=""};
for(const id of ["clear","pause","publish"])bind(id,async()=>{
 if(id==="clear"&&!confirm(ui("仅移除排队任务，保留分析结果？")))return;
 await api(id);await refresh()
});
bind("exit",async()=>{await api("exit");clearInterval(timer);document.body.textContent=ui("管理器已退出，可关闭此页面。")});
document.querySelectorAll("[data-close]").forEach(b=>b.onclick=()=>b.closest("dialog").close());
(async()=>{
 await status();if(!state.busy)await api("reload");
 settings=await api("settings");
 for(const [k,v] of Object.entries(settings)){
  if((k==="vision"||k==="thinkRetry"))$(k).checked=v;else if(k==="server")$(k).textContent=ui("运行时 · ")+v;else $(k).value=v
 }
 await intake();await status();
 $("filter").value=state.counts.incoming?"incoming":state.counts.proposed?"proposed":state.counts.doubts?"doubts":state.counts.pending?"pending":state.counts.uncertain?"uncertain":"missing";
 await refresh();timer=setInterval(()=>status().catch(()=>{$("notice").textContent=ui("管理器连接中断，请重新启动")}),4000)
})().catch(e=>{$("notice").textContent=e.message});
