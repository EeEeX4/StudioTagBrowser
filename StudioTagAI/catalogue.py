"""Local catalogue context and independent safety checks for proposed item labels."""
import hashlib, json, re, os, secrets, xml.etree.ElementTree as ET
from functools import lru_cache
from collections import defaultdict,Counter
from pathlib import Path

NEW=('武器与载具/武器配件与弹药','武器与载具/载具部件','特效与辅助/音效','特效与辅助/语音','特效与辅助/环境声')
PART,VEHICLE,SFX,VOICE,AMBIENT=NEW
CREATURE='角色配饰/角色与生物模型'

def hd_image(t,root):
    uid=hashlib.sha256(t['id'].encode()).hexdigest()
    file=root/'cache/StudioTagBrowser.AI/hd'/(uid+'.jpg')
    try:
        meta=file.stat()
        source=Path(t['archive']) if t.get('archive') else root.parent/'abdata'/t['bundle']
        if meta.st_size>2097152 or (source.is_file() and source.stat().st_mtime_ns>meta.st_mtime_ns):return
        data=file.read_bytes()
        if data.startswith(b'\xff\xd8\xff') and data.endswith(b'\xff\xd9'):return 'image/jpeg',data
    except (KeyError,OSError):return

@lru_cache(maxsize=1)
def _decoder():
    # Use the Windows decoder in the offline process, with no Pillow dependency.
    import ctypes as c
    gd=c.WinDLL('gdiplus')
    shell=c.WinDLL('shlwapi')
    class Options(c.Structure):
        _fields_=[('version',c.c_uint),('callback',c.c_void_p),('bg',c.c_int),('codec',c.c_int)]
    token=c.c_size_t()
    if gd.GdiplusStartup(c.byref(token),c.byref(Options(1,None,0,1)),None):raise OSError('GDI+')
    shell.SHCreateMemStream.argtypes=(c.c_char_p,c.c_uint)
    shell.SHCreateMemStream.restype=c.c_void_p
    return gd,shell,token

def quality(img):
    if not img:return '缺图'
    if os.name!='nt' or len(img[1])<32:return ''
    import ctypes as c
    gd,shell,token=_decoder()
    stream=c.c_void_p(shell.SHCreateMemStream(img[1],len(img[1])))
    if not stream:return '解码失败'
    bmp=c.c_void_p()
    try:
        if gd.GdipCreateBitmapFromStream(stream,c.byref(bmp)):return '解码失败'
        w,h=c.c_uint(),c.c_uint()
        gd.GdipGetImageWidth(bmp,c.byref(w))
        gd.GdipGetImageHeight(bmp,c.byref(h))
        if min(w.value,h.value)<32:return '分辨率过低'
        color=c.c_uint()
        prev=[]
        edges=0
        for y in range(3,29):
            row=[]
            for x in range(3,29):
                if gd.GdipBitmapGetPixel(bmp,w.value*x//32,h.value*y//32,c.byref(color)):return '解码失败'
                rgb=color.value.to_bytes(4,'little')
                for nb in (row[-1] if row else None,prev[x-3] if prev else None):
                    if nb and any(abs(a-b)>22 for a,b in zip(rgb,nb)):edges+=1
                row.append(rgb)
            prev=row
        if edges<5:return '空白或渐变底图'
        if edges<18:return '主体过小或模糊'
        return ''
    finally:
        if bmp:gd.GdipDisposeImage(bmp)
        table=c.cast(stream,c.POINTER(c.POINTER(c.c_void_p))).contents
        c.WINFUNCTYPE(c.c_ulong,c.c_void_p)(table[2])(stream)

def survey_image(t,root,combined=False):
    uid=hashlib.sha256(t['id'].encode()).hexdigest()
    folder=root/'cache/StudioTagBrowser.AI/views'
    if not folder.is_dir():return
    types=('assembly','lineup') if combined else ('views','focus','parts','motion','skin','emitters','proxy')
    try:
        source=Path(t['archive']) if t.get('archive') else root.parent/'abdata'/t['bundle']
        minimum=source.stat().st_mtime if source.is_file() else 0
        paths=[p for p in folder.glob('*/'+uid+'.*.jpg')
               if re.fullmatch('[0-9a-f]{32}',p.parent.name) and p.name.split('.')[1] in types]
        for path in sorted(paths,key=lambda p:p.stat().st_mtime,reverse=True):
            meta=path.stat()
            if meta.st_size>2097152 or meta.st_mtime<minimum:continue
            b=path.read_bytes()
            if b.startswith(b'\xff\xd8') and b.endswith(b'\xff\xd9'):
                img=('image/jpeg',b)
                if not quality(img):return img
    except (KeyError,OSError):return

def request_hd(store,ids,survey=False,combine=False):
    ids=list(dict.fromkeys(ids))
    if not 0<len(ids)<=500:raise ValueError('请勾选 1–500 件道具')
    folder=store.root/'cache/StudioTagBrowser.AI'
    path=folder/'hd-job.xml'
    job=ET.Element('photos',job=secrets.token_hex(16))
    if combine:survey=True
    if survey:job.set('layout','survey')
    packs=defaultdict(list)
    for uid in ids:
        t=store.row(uid)
        if not audio(t) and t.get('file') and t.get('bundle'):
            node=ET.SubElement(job,'item',id=uid,key=t['key'])
            if combine:
                import series
                key=series.scope(t)
                if not key or not t.get('archive'):raise ValueError('合拍需选择来自 MOD 的模型')
                packs[(key,group(t))].append(node)
            elif survey:
                text=' '.join(t.get(k,'')for k in ('name','file','category'))
                node.set('mode','focus-fx' if re.search('vfx|particle|firework|explosioneffect|magic effect|smoke|projector',text,re.I) else 'focus')
    if combine:
        job.set('ordered','yes')
        if any(not 2<=len(g)<=12 for g in packs.values()):raise ValueError('每组请选择同一 MOD 同一目录的 2 至 12 件可渲染部件')
        for j,g in enumerate(packs.values()):
            for node in g:
                job.remove(node)
                node.set('mode',f'bind:{j+1}:assembly:target')
                job.append(node)
    if not len(job):raise ValueError('没有可补图的模型')
    folder.mkdir(parents=True,exist_ok=True)
    temp=path.with_suffix('.'+job.get('job')+'.tmp')
    try:
        if path.exists():raise ValueError('已有补图任务，请先完成或取消')
        temp.write_bytes(ET.tostring(job,encoding='utf-8'))
        temp.rename(path)
    finally:temp.unlink(missing_ok=True)
    return len(job)
def stem(text):
    return ' '.join(re.findall('[a-z]+|[一-鿿ぁ-ヿ]+',text.casefold()))
def safe(text):
    return re.split(r'[/\\]',text)[-1].strip()[:64]
def pack(t):
    return (t.get('archive') or t.get('bundle') or t.get('mod','')).casefold()
def group(t):
    return pack(t),t['category'].casefold()
def load_terms(folder):
    # Optional, per-mod translations maintained by the local reviewer.
    path=folder/'glossary.json'
    if not path.exists():return {}
    terms=json.loads(path.read_text('utf-8-sig'))
    if not isinstance(terms,dict):raise ValueError('glossary.json 必须按 MOD 名分组')
    return {(mod.casefold(),name.casefold()):word.strip() for mod,entries in terms.items()
            if isinstance(entries,dict) for name,word in entries.items()
            if isinstance(word,str) and 0<len(word.strip())<=24 and re.search('[一-鿿]',word) and not re.search(r'[\x00-\x1f<>/|]',word)}

class Context:
    """Build once per snapshot. No dependence on model output or evaluation notes."""
    def __init__(self,store):
        self.groups=defaultdict(list)
        self.terms=load_terms(store.folder)
        with store.db() as db:
            for row,approved in db.execute('select i.data,a.val from items i left join applied a on a.id=i.id where i.active=1 order by i.rowid'):
                t=json.loads(row)
                if not pack(t) or not t['category'].strip(' /'):continue
                aliases=json.loads(approved).get('aliases',[]) if approved else []
                self.groups[group(t)].append((t['id'],safe(t['name']),safe(t['file']),stem(t['name']),aliases[:1]))
    def enrich(self,t):
        items=self.groups.get(group(t),[])
        name=stem(t['name'])
        tokens=set(name.split())
        data=[]
        for uid,n,f,k,a in items:
            if uid==t['id'] or not n or n.casefold()==t['name'].casefold():continue
            same=int(bool(name) and k==name)
            rank=(same,len(tokens.intersection(k.split())),int(bool(a)),len(os.path.commonprefix([t['file'].casefold(),f.casefold()])))
            data.append((rank,n,f,k,a))
        data.sort(key=lambda x:x[0],reverse=True)
        hits=set()
        peers=[]
        for rank,n,f,k,a in data:
            if (k or n) in hits:continue
            hits.add(k or n)
            entry=[n[:44]]
            if f and stem(f)!=k:entry.append(f[:32])
            if a:entry.append('已审 '+a[0][:24])
            peers.append(entry)
            if len(peers)>=4:break
        return dict(t,peers=peers,term=self.terms.get((t['mod'].casefold(),t['name'].casefold())))

def audio(t):
    name,cat,file=t['name'].casefold(),t['category'].casefold(),t['file'].casefold()
    if not (cat.startswith('3dse/') or re.search(r'(^|_)3dse\d*(_|$)',file) or
            re.search(r'(?:^|/)(?:sound effects?|sfx|voice|音效|语音|環境音)(?:/|$)',cat)):return
    if re.search('ambient|環境音|环境声',name+' '+cat):
        return ['环境音'],AMBIENT
    if re.search('voice|moan|语音|ボイス',cat+' '+file):
        return (['语音','呻吟声'] if 'moan' in cat else ['语音']),VOICE
    return ['音效'],SFX

def component(t):
    cat=t['category'].casefold()
    raw=t['name']+' '+safe(t['file'])
    v=stem(raw)
    if re.search('striker units|wwuf strikers|aircraft parts|vehicle parts',cat):
        if 'propeller' in v:return ['螺旋桨'],VEHICLE
        if 'striker' in cat:
            side='左' if re.search(r'\bleft\b|\(l\)|_l\b',raw,re.I) else '右' if re.search(r'\bright\b|\(r\)|_r\b',raw,re.I) else ''
            return [side+'侧推进器' if side else '推进器'],VEHICLE
    if not re.search('weapons?|guns?|pistol|rifle|arms|armory|arma|handguard|attachment|magazine|glock|firearm|shotgun|titan36|mcx|ar[ -]?15|sniper|ak12|军火|枪械',cat+' '+t['mod'].casefold()):return
    matches=[]
    for pattern,word in (
        ('fore ?grip|afg','前握把'),('hand ?guards?|hg','护木'),('charging ?handle|charging|pullslide','拉机柄'),
        ('slide','套筒'),('claw ?mount','爪式安装座'),('mount','安装座'),('top ?cover|dust ?cover','防尘盖'),
        ('bipod','两脚架'),('tripod','三脚架'),('gas ?block(?:er)?','导气座'),('suppressor|silencer','消音器'),
        ('muzz(?:le)? ?br(?:ake|eak)','枪口制退器'),('magwell guard','弹匣井护板'),
        ('compensator','枪口补偿器'),('lasersight|laser sight','激光瞄准器'),('holosight|eotech','全息瞄准镜'),
        ('safety','保险装置'),('magazine|mag|rmag|exmagazine','弹匣'),('shells?|cartridge','弹药'),
        ('grenade|greande','榴弹')):
        if re.search(r'\b(?:'+pattern+r')\b',v):
            if word=='安装座' and '爪式安装座' in matches:continue
            if word=='榴弹' and 'launcher' in v:continue
            if word=='弹药' and 'pile' in v:word='炮弹堆'
            if word=='弹匣' and '弹匣井护板' in matches:continue
            matches.append(word)
    if matches:return matches[:2],PART

def risk(t,val):
    words=' '.join(val['aliases'] or val['keywords'])
    cat=t['category'].casefold()
    tag=val['tags'][0] if val['tags'] else ''
    if re.search('存疑|不确定|无法|未知|待确认|不详',words):return '占位词'
    if re.search(r'pokemon|digimon|ポケモン|数码宝贝|monster (?:park|compendium)|/smtv|/mechs',cat) and not t.get('term'):
        return '专名未收录'
    if ('kitbash/' in cat or 'building parts' in cat) and not tag.startswith('场景/'):return '场景构件与类别冲突'
    if re.search('weapon|gun|pistol|cannon|armory|kodachi',cat) and tag.startswith(('生活杂物/','家具/')):return '武器目录与类别冲突'
    if re.search('parts|attachment|handguard|striker unit',cat) and re.search('战斗机|轰炸机|步枪|手枪|狙击枪|冲锋枪',words):return '部件疑似整机'
    if re.search(r'^(?:[a-z]{1,6}\d{1,4}|(?:etc|item|object|prop|obj) ?\d+)$',t['name'],re.I) and cat.endswith(('/items','/etc','/item','/prop')):return '编号缺少语义'
    return ''
