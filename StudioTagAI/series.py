"""Local series dictionary. No network, game writes or approval actions."""
import json, re, unicodedata, hashlib, classify
from pathlib import Path
from functools import lru_cache

def norm(s):
    return ' '.join(unicodedata.normalize('NFKC',s).casefold().split())

def scope(item):
    chunks=item.get('key','').split('/')
    if chunks[0]=='mod' and len(chunks)>=5 and chunks[1]:
        pack='mod/'+chunks[1].casefold()
    elif chunks[0]=='game' and len(chunks)>=4:
        pack='game/'+chunks[1]
    else:
        raise ValueError('缺少稳定的 MOD 标识')
    return (pack,norm(item['category']))

def family(name):
    x=norm(name)
    m=re.fullmatch(r'(.+?)(?:[ _-]*[（(]?\d{1,5}[a-z]?[）)]?|[ _-]+[a-z])',x)
    if m and len(m[1])>=2 and m[1][-1] not in '.0123456789' and re.search(r'[a-z一-鿿ぁ-ヿ]',m[1]):
        return m[1]
    return x

@lru_cache(maxsize=1)
def library():
    p=Path(__file__).with_name('series.json')
    return json.loads(p.read_text('utf8')) if p.is_file() else {}

def hint(t,lib=None):
    pack,cat=scope(t)
    b=(library() if lib is None else lib).get(pack,{}).get(cat,{})
    name=norm(t['name'])
    term=b.get('names',{}).get(name,'')
    if not term:
        words=name.split()
        for i in range(min(len(words),4),0,-1):
            term=b.get('prefix',{}).get(' '.join(words[:i]),'')
            if term:break
    tag=b.get('tags',{}).get(name,'')
    if lib is None:
        import modrules
        term=term or modrules.owner((pack,cat),name)
        _,direct,_=classify.lookup(t,(pack,cat))
        tag=direct or tag or classify.inherited(t)[0]
    return term,tag


def matches(name,spec):
    import core
    n=norm(name)
    base=spec['base']
    if spec['mode']=='prefix':
        return n==base or n.startswith(tuple(base+x for x in (' ','-','_','(')))
    if spec['mode']=='family':
        return not core.is_code(name) and family(n)==base
    return n==base

def change(store,name,v,spec):
    import core
    field='keywords' if core.is_code(name) else 'aliases'
    out=store.validate(v,name)
    if spec['word']:
        if spec['find']:
            old,new=spec['find'],spec['word']
            out[field]=[new.join(chunk.replace(old,new) for chunk in w.split(new)) if old in new
                        else w.replace(old,new) for w in out[field]]
        else:
            out[field]=[spec['word']]
    if spec['tag']:
        out['tags']=[spec['tag']]+[x for x in out['tags'] if x not in core.main_tags(out['tags'])]
    return store.validate(out,name)

def manage(store,p):
    import core
    check=core.require
    op=p.get('op')
    with store.db() as db:
        db.execute('begin immediate')
        if op=='list':
            rules=[dict(b=b,tm=tm,pack=k,cat=c,spec=json.loads(s),total=n,active=a)
                   for b,tm,k,c,s,n,a in db.execute('select * from series_rules order by b desc')]
            return dict(rules=rules)
        if op in ('undo','disable'):
            b=int(p['b'])
            row=db.execute('select active from series_rules where b=?',(b,)).fetchone()
            check(row and (row[0]==1 or (op=='undo' and row[0]==0)),'该规则已停用或撤销')
            if op=='undo':
                for uid,old,rev in db.execute('select id,old,rev from series_history where b=?',(b,)):
                    current=db.execute("""select r.rev from review r join items i using(id)
                        where r.id=? and i.active and not i.manual and r.source='系列人工'
                        and r.id not in (select id from applied union select id from queue)""",(uid,)).fetchone()
                    check(current and current[0]==rev,'部分道具已经改变，撤销未执行。可单独停用规则。')
                    state,proposal,source=json.loads(old)
                    store.put(db,uid,state,json.loads(proposal),source)
            db.execute('update series_rules set active=? where b=?',(0 if op=='disable' else -1,b))
            return {}
        t=store.row(p['id'])
        pack,cat=scope(t)
        if op=='info':
            term,tag=hint(t)
            bucket=library().get(pack,{}).get(cat,{})
            w,g,reason=classify.lookup(t,(pack,cat))
            family_tag,count=classify.inherited(t)
            evidence=[reason,w]
            if count and (not g or g==family_tag):evidence.append(f'同系列 {count} 个变体一致 · {family_tag}（仅供参考）')
            if not reason and term:evidence.append('本目录专名表')
            return dict(pack=pack,cat=cat,stem=family(t['name']),term=term,tag=tag,evidence=evidence,
                        entries=bucket,tags=core.main_tags(store.tags))
        check(op in ('preview','apply'),'未知操作')
        mode=p['mode']
        check(mode in ('exact','family','prefix'),'请选择匹配方式')
        base={'exact':norm(t['name']),'family':family(t['name']),'prefix':norm(p.get('prefix',''))}[mode]
        spec=dict(mode=mode,base=base,word=p.get('word','').strip(),find=p.get('find','').strip(),tag=p.get('tag',''))
        check(base and matches(t['name'],spec) and (mode=='exact' or len(base)>=2),'范围必须匹配所选道具，代号请用精确或前缀匹配')
        check(spec['word'] or spec['tag'],'请至少填写一个中文词或主类')
        check(not spec['tag'] or spec['tag'] in core.main_tags(store.tags),'主类无效')
        check(not spec['find'] or spec['word'],'专名替换需要新词')
        if spec['word']:
            check(not core.vague([spec['word']]),'不能使用占位词')
            store.validate(dict(aliases=[spec['word']]))
            check(mode!='prefix' or spec['find'],'前缀范围只允许替换专名片段，避免覆盖所有部件名')
            check(spec['find']!=spec['word'],'请输入不同的新词')
        changes=[]
        skipped=unchanged=0
        sql="""select i.id,i.data,i.manual,r.state,r.proposal,r.source,r.rev,a.id,q.id
             from items i left join review r using(id) left join applied a using(id) left join queue q using(id)
             where i.active order by i.rowid"""
        for uid,raw,manual,state,prev,src,rev,live,busy in db.execute(sql):
            item=json.loads(raw)
            try:key=scope(item)
            except ValueError:continue
            if key!=(pack,cat) or not matches(item['name'],spec):continue
            if manual or live or busy or state not in ('uncertain','pending') or src in ('人工','系列人工'):
                skipped+=1
                continue
            v=json.loads(prev)
            after=change(store,item['name'],v,spec)
            if after==store.validate(v,item['name']):
                unchanged+=1
                continue
            changes.append((uid,item['name'],state,prev,src,rev,after))
        token=hashlib.sha256(core.dump([pack,cat,spec,changes,skipped,unchanged]).encode()).hexdigest()
        if op=='preview':
            def show(v):return ' · '.join((v.get('aliases') or v.get('keywords') or [])+v.get('tags',[]))
            return dict(token=token,total=len(changes),skipped=skipped,unchanged=unchanged,
                rows=[[name,show(json.loads(old)),show(val)]for _,name,_,old,_,_,val in changes])
        check(p.get('token')==token,'道具或规则已变化，请重新预览')
        check(changes,'没有可更新的候选')
        b=db.execute('insert into series_rules(tm,pack,cat,spec,total) values(?,?,?,?,?)',
            (core.stamp(),pack,cat,core.dump(spec),len(changes))).lastrowid
        for uid,name,state,prev,src,rev,after in changes:
            db.execute('insert into series_history values(?,?,?,?)',(b,uid,core.dump([state,prev,src]),rev+1))
            # Partial edits do not clear uncertainty about the other field.
            newstate='pending' if spec['word'] and not spec['find'] and spec['tag'] else state
            store.put(db,uid,newstate,dict(after,reason=f'系列纠错 #{b} · 未发布'),'系列人工')
        return dict(b=b,count=len(changes))

def postprocess(store,item,state,value,source):
    """Apply local corrections after inference. Built-in hints may flag conflicts only."""
    import core
    if state not in ('pending','uncertain') or core.incremental.accessory(item):return state,value,source
    try:key=scope(item)
    except ValueError:return state,value,source
    name=item['name']
    term,tag=hint(item)
    with store.db() as db:
        rules=[json.loads(r[0]) for r in db.execute(
            'select spec from series_rules where pack=? and cat=? and active=1 order by b',key)]
    updated=store.validate(value,name)
    for spec in rules:
        if matches(name,spec):
            updated=change(store,name,updated,spec)
    if updated!=store.validate(value,name):
        return 'uncertain',dict(updated,reason='已套用本地系列纠错，请核对其余信息'),source+' · 系列规则'
    active=[s for s in rules if matches(name,s)]
    if any(s['word'] for s in active):term=''
    if any(s['tag'] for s in active):tag=''
    if not any(s['tag'] for s in active):
        import nouns
        words=updated['aliases'] or updated['keywords']
        direct,kind,reason=classify.lookup(item,key)
        if words:
            by_name=nouns.head(words[0])[1]
            if by_name and not kind and tag and tag!=by_name:
                return 'uncertain',dict(value,reason='系列与物名冲突 · '+tag+' / '+by_name),source
            tag=tag or by_name
        elif direct and not core.is_code(name) and not active and kind in store.tags:
            try:
                candidate=store.validate(dict(updated,aliases=[direct],tags=[kind]+[x for x in updated['tags'] if x not in core.main_tags(updated['tags'])]),name)
            except ValueError:pass
            else:return 'uncertain',dict(candidate,reason=reason+' · 词典补全，请核对画面'),source
        if direct and kind and reason.startswith('角色武器 #') and words and direct not in words and not active:
            return 'uncertain',dict(value,reason=reason+' · 对照 '+direct),source
    if not active:
        import modrules
        mismatch=modrules.conflict(item,' '.join(updated['aliases'] or updated['keywords']))
        if mismatch:return 'uncertain',dict(value,reason=mismatch+' · '+value.get('reason','')),source
    if tag and tag in store.tags and not core.main_tags(updated['tags']) and len(updated['tags'])<6:
        return 'uncertain',dict(value,tags=[tag]+updated['tags'],reason='系列补充主类，请核对 · '+tag),source
    if (tag and tag in store.tags and tag not in updated['tags']) or (term and term not in ''.join(updated['aliases']+updated['keywords'])):
        return 'uncertain',dict(value,reason='核对系列词典 · '+' '.join((term,tag))+'。'+value.get('reason','')),source
    return state,value,source
