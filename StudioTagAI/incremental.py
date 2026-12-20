"""Offline inventory diff and bounded DeepSeek dispatch. No UI or publishing dependency."""
import concurrent.futures as ft
import json, os, re, time, http.client, secrets, threading
from pathlib import Path

URL='https://opencode.ai/inference/go/v1'
MODEL='deepseek-v4.1-flash'
CATEGORIES=tuple(Path(__file__).with_name('categories.txt').read_text('utf-8-sig').splitlines())
PRIMARY=frozenset(t for t in CATEGORIES if not t.startswith(('管理/','风格/','主题/')))
# Do not requeue rejected, edited, approved or manually overridden items.
ELIGIBLE="""d.todo=1 and i.manual=0 and a.val is null and
 (r.id is null or (d.kind='changed' and r.state in ('pending','uncertain','error')
 and r.source not in ('人工','系列人工'))) and i.id not in (select id from queue)"""
SCOPES={'incoming':ELIGIBLE+" and d.addon=0",'accessories':ELIGIBLE+" and d.addon=1"}

def accessory(x):
    # This Studio adapter exposes the maker's accessories as a separate item group.
    parts=x['key'].rsplit('/',3)
    return int(len(parts)==4 and parts[1]=='647158')

def conflict(data,proposal):
    if not proposal:return 0
    local=PRIMARY.intersection(json.loads(data).get('tags',[]))
    if not local:return 0
    proposed=PRIMARY.intersection(json.loads(proposal).get('tags',[]))
    return int(bool(proposed-local))

def before(db):
    old={}
    slots=set()
    for uid,data,active in db.execute('select id,data,active from items'):
        x=json.loads(data)
        old[uid]=(x.get('revision'),x.get('category'),active,hash(data),x.get('bundleMark'))
        if active:slots.add(x.get('key'))
    return old,slots

def change(db,uid,x,seen,first):
    old,slots=seen
    prev=old.get(uid)
    if prev:
        rev,cat,active,_,mark=prev
        current=x.get('revision')
        if mark and x.get('bundleMark'):
            changed=mark!=x['bundleMark']
        else:
            changed=rev and current and rev.split('-',1)[0]!=current.split('-',1)[0]
        if changed or cat!=x['category']:
            kind='changed'
        elif not active:kind='restored'
        else:return
    elif first and x.get('change') not in ('added','changed','accessory'):return
    else:kind='changed' if x.get('key') in slots else 'added'
    # Reinstalled packages with unchanged identities recover their previous review.
    todo=kind!='restored' or db.execute('select 1 from review where id=?',(uid,)).fetchone() is None
    db.execute('insert or replace into intake(id,kind,todo,pack,seen,addon) values(?,?,?,?,?,?)',
               (uid,kind,int(todo),x['mod'],int(time.time()),accessory(x)))

def summary(db):
    row=db.execute("""select count(case when eligible and addon=0 then 1 end),
            count(distinct case when eligible and addon=0 then pack end),
            count(case when eligible and addon=1 then 1 end),
            count(case when kind='changed' then 1 end),
            count(case when not eligible then 1 end)
        from (select d.pack,d.addon,d.kind,("""+ELIGIBLE+""") eligible
            from intake d join items i on i.id=d.id left join review r on r.id=d.id
            left join applied a on a.id=d.id where d.todo=1 and i.active=1)""").fetchone()
    return dict(incoming=row[0],mods=row[1],accessories=row[2],changed=row[3],protected=row[4],
        inactive=db.execute('select count(*) from items where active=0').fetchone()[0])

def remote_config(config):
    # A preset must never attach the Reasonix key to an address supplied by the page.
    key=config.get('textKey','').strip() or os.environ.get('OPENCODE_API_KEY','').strip()
    if not key:
        env=Path(os.environ.get('APPDATA',''))/'reasonix'/'.env'
        if env.is_absolute() and env.is_file():
            key=next((s.split('=',1)[1].strip().strip("'\"") for s in env.read_text('utf-8-sig').splitlines()
                      if s.startswith('OPENCODE_API_KEY=')),'')
    if not key or not re.fullmatch('[!-~]{8,512}',key):raise ValueError('请填写 OpenCode Go 密钥，或在本机配置 Reasonix')
    for role in ('text','vision'):
        config[role+'Url']=URL
        config[role+'Key']=key
        config[role+'Model']=MODEL
    config.update(thinkRetry=False,session='stb-'+secrets.token_hex(16))

def clean(value):
    s=re.sub(r'[\x00-\x1f\x7f]',' ',str(value))[:200]
    if re.search(r'(?i)[a-z]:[/\\]|\\|^/|https?:|api[_-]?key|bearer |sk-\w{10}|\.zipmod|[A-Za-z0-9+/=]{55,}',s):return ''
    return s[:100]
def context(item):
    # No archive/bundle names, file paths, personal tags, previous guesses or item keys.
    out={k:clean(item.get(k,'')) for k in ('name','mod','category')}
    out['file']=clean(re.split(r'[\\/]',item.get('file',''))[-1])
    out['peers']=[[clean(s) for s in peer[:2] if not s.startswith("已审 ")] for peer in item.get('peers',[])[:4]]
    return out

class Requests:
    """Share throttling across workers and only retry the failed stage."""
    def __init__(self,cancel):
        self.cancel=cancel
        self.lock=threading.Lock()
        self.ready=0.
        self.sent=0
        self.failures={}
    def count(self):
        with self.lock:self.sent+=1
    def run(self,request):
        for attempt in range(3):
            while True:
                if self.cancel.is_set():raise InterruptedError()
                with self.lock:delay=self.ready-time.monotonic()
                if delay<=0:break
                if self.cancel.wait(delay+secrets.randbelow(600)/1000):raise InterruptedError()
            try:return request()
            except InterruptedError:raise
            except (OSError,http.client.HTTPException) as exc:
                status=getattr(exc,'status',None)
                code=str(status) if status else type(exc).__name__
                with self.lock:self.failures[code]=self.failures.get(code,0)+1
                if (attempt>=2 or status not in (None,408,425,429,500,502,503,504)
                        or getattr(exc,'retry_after',0)>120 or str(exc)=='API HTTP model mismatch'):raise
                base=6 if status in (429,503) else 2
                delay=max(getattr(exc,'retry_after',0),base*(2**attempt))
                with self.lock:self.ready=max(self.ready,time.monotonic()+delay)
    def note(self):
        with self.lock:
            causes=', '.join(str(k)+'×'+str(v) for k,v in sorted(self.failures.items()))
            return ' · 请求 '+str(self.sent)+(' · '+causes if causes else '')

def dispatch(engine,config,active):
    import series,catalogue
    store=engine.s
    store.context=catalogue.Context(store)
    engine.peak=engine.finished=0
    gate=config["_requests"]=Requests(engine.cancel)
    def one(uid):
        if engine.cancel.is_set() or active():raise InterruptedError()
        item=store.row(uid)
        try:
            result=engine.infer(config,item)
            return series.postprocess(store,item,*result)
        except (ValueError,KeyError,TypeError,IndexError):
            return 'error',dict(reason='缺少可用的结构化结果，请重试'),'响应错误'
    with store.db() as db:
        todo=iter([r[0] for r in db.execute('select id from queue order by seq')])
    live={}
    failed=None
    errors=0
    with ft.ThreadPoolExecutor(max_workers=16,thread_name_prefix='flash') as pool:
        while True:
            if active():engine.cancel.set()
            while not engine.cancel.is_set() and len(live)<16:
                uid=next(todo,None)
                if not uid:break
                live[pool.submit(one,uid)]=uid
            if not live:break
            engine.peak=max(engine.peak,len(live))
            engine.note=('正在暂停' if engine.cancel.is_set() else 'DeepSeek V4.1 Flash')+' · 并行 '+str(len(live))+'/16 · 完成 '+str(engine.finished)+gate.note()
            done,_=ft.wait(live,timeout=.8,return_when=ft.FIRST_COMPLETED)
            for future in done:
                uid=live.pop(future)
                try:state,val,src=future.result()
                except InterruptedError:engine.cancel.set();continue
                except Exception as exc:
                    if failed is None:failed=exc
                    engine.cancel.set()
                    continue
                with store.db() as db:
                    if not db.execute('select 1 from queue where id=?',(uid,)).fetchone():continue
                    store.put(db,uid,state,val,src)
                    db.execute('delete from queue where id=?',(uid,))
                errors=errors+1 if state=='error' else 0
                if errors>=3:
                    failed=ValueError('多次响应格式异常，请检查服务')
                    engine.cancel.set()
                engine.finished+=1
    if failed:
        engine.note='已暂停，保留未完成项 · '+(str(failed) if str(failed).startswith('API HTTP ') else type(failed).__name__)
    elif engine.cancel.is_set():engine.note='已暂停，未完成项可继续'
    else:engine.note='已完成 '+str(engine.finished)+' 件 · 仅生成候选，未发布'
    engine.note+=gate.note()
