"""Offline regression suite. This module never opens Studio or contacts the provider."""
import json, os, sys, tempfile, threading, time, unittest
from pathlib import Path
from unittest.mock import patch
import xml.etree.ElementTree as ET
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'StudioTagAI'))
import core, manager, incremental

class Incremental(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name)
        self.path=self.root/'cache/StudioTagBrowser.AI/catalog.xml'
        self.path.parent.mkdir(parents=True)
        self.old=self.item(1)
        self.new=self.item(2)
        self.snapshot(self.old)
        self.app=manager.App(self.root)
        self.s=self.app.store
    def item(self,i,category='room',group=2,**extra):
        k=f'mod/pack/{group}/4/{i}'
        return dict(key=k,id=k+'|Lamp '+str(i),name='Lamp '+str(i),category=category,revision='a',mod='Test Series',
                    archive='',bundle='',file='lamp',png='',**extra)
    def snapshot(self,*entries):
        doc=ET.Element('catalog',schema='1',inventory='3')
        ET.SubElement(doc,'category').text='家具/灯具'
        for x in entries:
            row=ET.SubElement(doc,'item',x)
            ET.SubElement(row,'tag').text='家具/灯具'
        self.path.write_bytes(ET.tostring(doc,encoding='utf-8'))
        n=getattr(self,'n',1700000000)+1
        self.n=n
        os.utime(self.path,(n,n))
        if hasattr(self,'s'):self.s.refresh()
    def rows(self,f='incoming',**p):return self.s.query(dict(filter=f,**p))['rows']
    def count(self):return self.app.engine.status()['counts']
    def test_add_restore_update_same_slot_and_protection(self):
        self.assertEqual(self.count()['incoming'],0)
        self.snapshot(self.old,self.new,self.new,self.item(3,manual="1"),self.item(4,group=647158))
        self.assertEqual([self.count()[k]for k in ['total','incoming','accessories','protected']],[4,1,1,1])
        self.assertEqual([r['name'] for r in self.rows(pack='Test Series')],['Lamp 2'])
        self.assertEqual(len(self.rows(pack='Other')),0)
        with self.s.db() as db:self.s.put(db,self.rows()[0]['id'],'pending',dict(aliases=['台灯']),'文本')
        self.snapshot(self.old)
        self.assertEqual(self.count()['inactive'],3)
        self.snapshot(self.old,self.new)
        self.assertEqual(self.count()['incoming'],0)
        self.assertEqual(self.rows('inboxReview')[0]['delta'],'restored')
        self.snapshot(self.old,dict(self.new,revision='b'))
        self.assertEqual(self.rows()[0]['delta'],'changed')
        self.snapshot(self.old,dict(self.new,id='new asset name',name='Window'))
        self.assertEqual(self.rows()[0]['name'],'Window')
        self.assertEqual(self.rows()[0]['delta'],'changed')
        self.assertFalse(self.s.target.exists())
    def test_resource_notices(self):
        self.snapshot(dict(self.old,revision='a-200',bundleMark='123-AD'))
        self.snapshot(dict(self.old,revision='a-300',bundleMark='123-AD'))
        self.snapshot(dict(self.old,revision='b-400',bundleMark='123-AD'))
        self.assertEqual(self.count()['incoming'],0)
        self.snapshot(dict(self.old,revision='b-500',bundleMark='123-BC'))
        self.assertEqual(self.rows()[0]['delta'],'changed')
        self.snapshot(dict(self.old,revision='b-500',bundleMark='123-BC',notice='read'))
        self.assertEqual(self.count()['incoming'],1)

    def test_local_accessory_candidates(self):
        import accessory_rules
        known=self.item(3,'アクセサリー/ao_head',647158)
        known.update(name='Hair Clip',file='hair_clip')
        unknown=self.item(4,'アクセサリー/ao_face',647158)
        unknown.update(name='XYZ-91',file='xyz91')
        self.snapshot(self.old,self.new,known,unknown)
        self.assertEqual(set(accessory_rules.PATHS),{x for x in incremental.PRIMARY if x.startswith('配饰/')})
        self.assertEqual(self.app.dispatch('accessoryRules',{})['total'],2)
        self.assertEqual([self.count()[k] for k in ('accessories','accessoryReview','incoming','live')],[0,2,1,0])
        self.assertEqual({r['state'] for r in self.rows('accessoryReview')},{'pending','uncertain'})
        with self.assertRaises(ValueError):core.check_category_scope(known,dict(tags=['家具/灯具']))
        with self.assertRaises(ValueError):core.check_category_scope(self.new,dict(tags=['配饰/发饰']))
        with self.assertRaises(ValueError):self.app.dispatch('accessoryRules',dict(ids=[known['id']]))
        self.assertFalse(self.s.target.exists())

    def test_protected_on_update(self):
        allrows=[self.item(i) for i in range(1,7)]
        self.snapshot(*allrows)
        cases=[('approved','文本'),('rejected','文本'),('pending','系列人工'),('pending','人工'),('uncertain','文本'),('pending','文本')]
        with self.s.db() as db:
            for r,(state,src) in zip(self.rows('all'),cases):self.s.put(db,r['id'],state,{},src)
        self.snapshot(*(dict(d,revision='b')for d in allrows))
        self.assertEqual(self.count()['incoming'],2)
        self.assertEqual(self.count()['protected'],4)
        self.snapshot(*(dict(d,revision='b')for d in allrows))
        self.assertEqual(self.count()['incoming'],2)
    def test_conflict_atomic_undo_no_publish(self):
        self.snapshot(self.old,self.new)
        with self.s.db() as db:
            for r,state in zip(self.rows('all'),('pending','uncertain')):
                self.s.put(db,r['id'],state,dict(tags=['武器与载具/机甲','风格/现代'],aliases=['灯具']),'文本')
        before=self.rows('conflicts')
        self.assertEqual(len(before),2)
        with self.assertRaises(ValueError):self.s.action('approve',before)
        with self.assertRaises(ValueError):self.s.action('keepLocal',[before[0],dict(before[1],rev=0)])
        self.assertEqual(len(self.rows('conflicts')),2)
        self.s.action('keepLocal',before)
        kept=self.rows('kept')
        self.assertEqual(self.rows('conflicts'),[])
        self.assertEqual(kept[0]['suggestion']['tags'],['家具/灯具','风格/现代'])
        self.assertEqual(kept[1]['state'],'uncertain')
        self.s.action('undoLocal',kept)
        self.assertEqual(self.rows('kept'),[])
        self.assertEqual([r['suggestion']for r in self.rows('conflicts')],[r['suggestion']for r in before])
        self.assertFalse(self.s.target.exists())
    def test_dispatch_permission_exact_scope_pause_resume(self):
        self.snapshot(*(self.item(i) for i in range(1,36)),self.item(36,group=647158))
        e=self.app.engine
        p=dict(filter='incoming',limit=100,config=dict(mode='flash',vision=False,textKey='dummy-key-only'))
        with self.assertRaises(ValueError):e.start(p)
        p['cloud']=True
        with self.assertRaises(ValueError):e.start(dict(p,ids=[self.rows('accessories')[0]['id']]))
        seen=set()
        def infer(config,item):
            self.assertEqual(config['textUrl'],incremental.URL)
            self.assertEqual(config['textModel'],incremental.MODEL)
            seen.add(item['id'])
            time.sleep(.025)
            return ('pending',dict(aliases=['灯具'],tags=['家具/灯具']),'文本')
        with patch.object(e,'infer',side_effect=InterruptedError()):
            e.start(p);e.thread.join(8)
        self.assertEqual(self.count()['queued'],34)
        with patch.object(e,'infer',side_effect=infer):
            e.start(dict(p,resume=True));e.thread.join(10)
        self.assertEqual([self.count()[k]for k in ['queued','incoming','pending','accessories','live']],[0,0,34,1,0])
        self.assertEqual(len(seen),34)
        self.assertEqual(e.peak,16)
        self.assertNotIn('dummy-key-only',e.settings.read_text('utf8'))
        self.assertFalse(self.s.target.exists())
    def test_rate_limit_cooldown_and_no_auth_retries(self):
        gate=incremental.Requests(threading.Event())
        err=ConnectionError('API HTTP 403')
        err.status=403
        def denied():raise err
        with self.assertRaises(ConnectionError):gate.run(denied)
        self.assertEqual(gate.failures,{'403':1})
        err.status=429
        err.retry_after=60
        with patch.object(gate.cancel,'wait',return_value=True) as pause:
            with self.assertRaises(InterruptedError):gate.run(denied)
            self.assertGreater(pause.call_args.args[0],59)
        self.assertGreater(gate.ready,time.monotonic()+59)
    def test_retry_only_visual_pass(self):
        e=self.app.engine
        gate=incremental.Requests(e.cancel)
        item=self.s.row(self.rows('all')[0]['id'])
        ans=dict(aliases=['台灯'],tags=['家具/灯具'],confidence=.95,needs_vision=False,reason='clear')
        transient=ConnectionError('API HTTP 503')
        transient.status=503
        cfg=dict(core.DEFAULTS,mode='flash',_requests=gate)
        with patch('incremental.time.monotonic',side_effect=range(0,1000000,500)),patch('core.preview',return_value=('image/png',b'fixture')),patch('catalogue.quality',return_value=''),patch('core.call_model',side_effect=[dict(ans,needs_vision=True),transient,ans]) as model:
            e.infer(cfg,item)
        self.assertEqual([bool(c.args[3])for c in model.call_args_list],[False,True,True])
        self.assertEqual(gate.failures,{'503':1})
    def test_private_data_omitted(self):
        obj=incremental.context(dict(self.new,file=r'E:\mods\foo\lamp.asset',name='http://h.test',archive='secret.zipmod',tags=['private']))
        self.assertEqual(obj['file'],'lamp.asset')
        self.assertFalse(obj['name'])
        self.assertTrue(set(obj)=={'file','mod','name','category','peers'})
