"""Review-only category decisions. Publishing and personal files are deliberately outside this journal."""
import hashlib,json,time
import incremental as inc

SCOPES={'proposed':"cr.lane='proposed'",'doubts':"cr.lane='doubts'",'handled':"cr.lane='handled'",
        'differences':'cr.diff=1'}
ACTIONS={'accept':'采纳复核建议','advice':'采纳 Luna 复审','correct':'批量纠正主类','personal':'采用个人主类','flash':'Flash 专项复核'}
LEGACY={'复核支持候选':'candidate','复核建议第三类':'third','分类复核待定':'hold','复核支持原类':'old','合并后同类':'same'}
def check(expr,msg):
    if not expr:raise ValueError(msg)
def dump(x):return json.dumps(x,ensure_ascii=False,separators=(',',':'))
def digest(x):return hashlib.sha256(dump(x).encode()).hexdigest()

def init(db):
    exists=db.execute("select 1 from sqlite_master where type='table' and name='class_index'").fetchone()
    db.executescript("""
    CREATE TABLE IF NOT EXISTS class_batches(b INTEGER PRIMARY KEY,tm TEXT,action TEXT,label TEXT,total INTEGER,undone INTEGER DEFAULT 0);
    CREATE TABLE IF NOT EXISTS class_history(b INTEGER,id TEXT,prior TEXT,after TEXT,rev INTEGER,stamp TEXT,base_rev INTEGER,PRIMARY KEY(b,id));
    CREATE INDEX IF NOT EXISTS class_row ON class_history(id,b);
    CREATE TABLE IF NOT EXISTS class_index(id TEXT PRIMARY KEY,lane TEXT,diff INTEGER,verdict TEXT);
    CREATE INDEX IF NOT EXISTS class_lanes ON class_index(lane,id);
    CREATE TABLE IF NOT EXISTS class_refresh(id TEXT PRIMARY KEY);
    """)
    # Queue invalidations, including updates from external tools which have no Python UDFs.
    for table in ('review','items'):
        for op,ref in [('insert','new'),('update','new'),('delete','old')]:
            db.execute(f"""create trigger if not exists class_{table}_{op} after {op} on {table}
                begin insert into class_refresh values({ref}.id) on conflict(id) do nothing; end""")
    if not exists:db.execute('insert or ignore into class_refresh select id from review')
    sync(db)

def verdict(source,value):
    if source=='人工':return 'manual'
    if source=='系列人工':return 'series'
    if source in ('Flash 4.1 · 专项复核 · 未发布','Flash 4.1 · 分类复核待定 · 专项未发布'):
        return value.get('classification',{}).get('verdict','')
    return next((v for k,v in LEGACY.items() if source=='Flash 4.1 · '+k+' · 未发布'),'')

def classify(raw,state,proposal,source):
    obj=json.loads(raw)
    if inc.accessory(obj):return '',0,''
    value=json.loads(proposal or '{}')
    diff=inc.conflict(raw,proposal)
    flag=verdict(source,value)
    if flag=='manual' and value.get('classification',{}).get('verdict') in ('accept','correct','personal'):
        flag=value['classification']['verdict']
    if flag=='hold':lane='doubts'
    elif flag in ('accept','correct','personal') or diff and flag in ('manual','series'):lane='handled'
    elif diff and flag in ('candidate','third'):lane='proposed'
    elif diff:lane='doubts'
    else:lane=''
    return lane,diff,flag

def sync(db):
    if not db.execute('select 1 from class_refresh limit 1').fetchone():return
    db.execute('delete from class_index where id in (select id from class_refresh)')
    rows=db.execute("""select p.id,i.data,r.state,r.proposal,r.source from class_refresh p join review r using(id)
        join items i using(id) where i.active and not i.manual and r.state in ('pending','uncertain')""")
    db.executemany("insert into class_index values(?,?,?,?)",((u,*classify(*args)) for u,*args in rows))
    db.execute("delete from class_refresh")

def summary(db):
    sync(db)
    counts={k:0 for k in SCOPES}
    for lane,n,diff in db.execute("select lane,count(*),sum(diff) from class_index group by lane"):
        if lane:counts[lane]=n
        counts['differences']+=diff
    return counts

def current(db,uid):
    r=db.execute("""select i.data,r.state,r.proposal,r.source,r.rev,coalesce(a.version,0) version
        from items i join review r using(id) left join applied a using(id)
        where i.id=? and i.active=1 and i.manual=0 and a.val is null and r.state in ('pending','uncertain')
        and not exists (select 1 from queue q where q.id=i.id)""",(uid,)).fetchone()
    check(r and not inc.accessory(json.loads(r['data'])),'包含配饰、已发布、排队或不可修改的道具，整批未改动')
    return r
def packed(r):return [r['state'],r['proposal'],r['source']]
def snapshot(r):return digest([r['data'],r['version']])
def categories(v):return [t for t in v.get('tags',[]) if t in inc.PRIMARY]
def read_advice(folder):
    # Optional, local, read-only. No advisory ever changes a review on load.
    path=folder/'luna-review.json'
    try:
        if path.stat().st_size>16*1024*1024:return {}
        doc=json.loads(path.read_text('utf-8-sig'))
        if isinstance(doc,dict) and doc.get('schema')==1 and isinstance(doc.get('rows'),dict):
            return doc['rows']
    except (OSError,ValueError,RecursionError):pass
    return {}

def advice_for(entries,uid,raw,state,proposal,source):
    item=entries.get(uid)
    if not isinstance(item,dict) or item.get('stamp')!=digest([raw,state,proposal,source]):return
    target=item.get('tag')
    reason=item.get('reason')
    if not isinstance(reason,str) or not reason.strip() or not isinstance(target,str):return
    if target and target not in inc.PRIMARY:return
    kind='unsure' if not target else 'agree' if categories(json.loads(proposal))==[target] else 'change'
    return dict(kind=kind,tag=target,reason=reason.strip()[:160])

def replace(store,item,old,target):
    v=dict(old,tags=[target]+[t for t in old.get('tags',[])if t not in inc.PRIMARY])
    if categories(old)!=[target]:v.pop('confidence',None)
    store.validate(v,item['name'])
    return v

def commit(db,action,label,plan):
    check(plan and action in ACTIONS,'没有可应用的变更')
    check(len(plan)==len({p[0]for p in plan}),'批次含重复道具')
    b=db.execute("insert into class_batches(tm,action,label,total) values(?,?,?,?)",
            (time.strftime('%Y-%m-%d %H:%M:%S'),action,label,len(plan))).lastrowid
    for uid,rev,stamp,prior,after in plan:
        r=current(db,uid)
        check(snapshot(r)==stamp and r['rev']==rev and prior==packed(r),'数据已变化，请重新预览')
        db.execute('insert into class_history values(?,?,?,?,?,?,?)',(b,uid,dump(prior),dump(after),rev+1,stamp,rev))
        db.execute('update review set state=?,proposal=?,source=?,rev=rev+1 where id=?',(*after,uid))
    sync(db)
    return dict(b=b,total=len(plan))

def undo(db,b):
    batch=db.execute("select * from class_batches where b=? and undone=0",(b,)).fetchone()
    check(batch,'该批次已回滚或不存在')
    records=db.execute("select * from class_history where b=?",(b,)).fetchall()
    check(len(records)==batch['total'],'缺少完整历史，已停止')
    for v in records:
        uid=v['id'];r=current(db,uid)
        check(r['rev']==v['rev'] and dump(packed(r))==v['after'] and snapshot(r) in v['stamp'].split(),
              '存在后续修改或快照变动，不能覆盖。请先回滚后续批次，整批未改动')
        db.execute('update review set state=?,proposal=?,source=?,rev=rev+1 where id=?',(*json.loads(v['prior']),uid))
        # Only reconnect the exact predecessor. Monotonically increasing revisions prevent stale requests.
        db.execute("""update class_history set rev=? where id=? and after=? and instr(' '||stamp||' ',' '||?||' ')>0 and b=(
            select max(h.b) from class_history h join class_batches l on l.b=h.b
            where h.id=? and l.undone=0 and h.b<?) and rev=?""",
            (r['rev']+1,uid,v['prior'],snapshot(r),uid,b,v['base_rev']))
    db.execute('update class_batches set undone=1 where b=?',(b,))
    sync(db)
    return dict(b=b,total=len(records))

def manage(store,data):
    op=data.get('op')
    with store.db() as db:
        if op=='history':
            return dict(rows=[dict(row)for row in db.execute("select * from class_batches order by b desc")])
        db.execute('begin immediate')
        if op=='undo':return undo(db,int(data['batch']))
        check(op in ('preview','apply'),'无效操作')
        action=data.get('action')
        check(action in ('accept','advice','correct','personal'),'不支持的分类操作')
        target=data.get('tag')
        if action=='correct':check(target in inc.PRIMARY,'请选择统一分类库中的一个主类')
        rows=data.get('rows',[])
        check(isinstance(rows,list) and 1<=len(rows)<=500,'每批选择 1–500 件')
        check(len({row['id'] for row in rows})==len(rows),'选择中有重复项')
        entries=read_advice(store.folder) if action in ('advice','accept') else {}
        plan=[];details=[];doubts=0
        for row in rows:
            uid=row['id'];r=current(db,uid)
            check(row['rev']==r['rev'] and row['version']==r['version'],'列表已变化，请刷新后重新预览')
            obj=json.loads(r['data']);old=json.loads(r['proposal'])
            lane=classify(r['data'],*packed(r))[0]
            local=categories(obj);prior=categories(old)
            if action=='personal':
                check(len(local)==1,'有道具的个人主类缺失或多选，请改用指定主类')
                target=local[0]
            doubt_reason=None
            opinion=advice_for(entries,uid,r['data'],*packed(r)) if lane=='doubts' else None
            if action=='advice':
                check(opinion and opinion['tag'],f"「{obj['name']}」缺少有效的复审建议，请刷新后重新选择")
                target=opinion['tag']
                doubts+=1
            if action=='accept':
                check(lane in ('proposed','doubts'),f"「{obj['name']}」不在待采纳或分类存疑中，请重新选择")
                check(len(prior)==1,f"「{obj['name']}」没有唯一的候选主类，请先取消勾选或纠正主类")
                target=prior[0]
                if lane=='doubts':
                    doubts+=1
                    doubt_reason=(old.get('reason') or '').split('。原依据 ',1)[0] or '尚无复核结论'
            value=replace(store,obj,old,target)
            other=r['state']=='uncertain' and old.get('classification',{}).get('other',True)
            value['classification']=dict(verdict='accept' if action=='advice' else action,other=other)
            decision='人工采纳存疑候选' if doubt_reason else ACTIONS[action]
            if action=='advice':decision+=' · '+opinion['reason']
            value['reason']=(decision+' · '+target+'。原依据 '+(old.get('reason') or ''))[:220]
            after=['uncertain' if other else 'pending',dump(value),'人工']
            plan.append([uid,r['rev'],snapshot(r),packed(r),after])
            details.append([obj['name'],obj['mod'],'、'.join(local),'、'.join(prior),target,other,doubt_reason,opinion])
        label=ACTIONS[action]+(' · '+target if action=='correct' else '')
        if doubts and action=='accept':label=f'采纳候选主类 · 含 {doubts} 件分类存疑'
        sig=digest([action,label,plan,details])
        if op=='preview':return dict(rows=details,token=sig,total=len(plan),label=label,doubts=doubts)
        check(sig==data.get('token'),'预览已失效，请重新核对选择')
        return commit(db,action,label,plan)
