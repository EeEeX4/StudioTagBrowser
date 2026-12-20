"""Local-only, category review should never write a publication."""
import tempfile,sys,json,unittest
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'StudioTagAI'))
import manager, core, category_review

class CategoryReview(unittest.TestCase):
    def setUp(self):
        f=tempfile.TemporaryDirectory()
        self.addCleanup(f.cleanup)
        self.app=manager.App(Path(f.name));self.s=self.app.store
        self.primary='家具/灯具';self.other='生活杂物/工具'
        with self.s.db() as db:
            for i in range(6):
                item=dict(key='mod/m/%s/2/%s'%('647158' if i==5 else '1',i),name='Lamp '+str(i),
                        mod='Fixture',id='Lamp'+str(i),category='room',tags=[self.primary])
                uid=str(i)
                db.execute('insert into items values(?,?,?,?,0,0,1)',(uid,core.dump(item),item['name'],item['name'].lower()))
                src='Flash 4.1 · 复核建议第三类 · 未发布'
                p=dict(tags=[self.primary if i==3 else self.other,'风格/现代'],aliases=['台灯'],keywords=[],reason='测试')
                if i in (2,3):
                    src='Flash 4.1 · 分类复核待定 · 专项未发布'
                    p.update(classification=dict(verdict='hold',other=i==3))
                if i==4:src='无专项复核'
                self.s.put(db,uid,'uncertain' if i in (1,2,3) else 'pending',p,src)
    def items(self,name):
        return self.s.query(dict(filter=name))['rows']
    def req(self,op,**args):
        return self.app.dispatch('category',dict(op=op,**args))
    def apply(self,action,rows,tag=None):
        args=dict(rows=rows,action=action,tag=tag)
        preview=self.req('preview',**args)
        return self.req('apply',token=preview['token'],**args)['b']
    def tearDown(self):
        self.assertFalse(self.s.target.exists())
        with self.s.db()as d:
            for name in ('applied','changes','batches','queue'):
                self.assertEqual(d.execute('select count(*) from '+name).fetchone()[0],0)
    def test_doubts_remain_separate_until_manual_adoption(self):
        self.assertEqual([r['id']for r in self.items('proposed')],['0','1'])
        self.assertEqual([r['id']for r in self.items('doubts')],['2','3','4'])
        self.assertEqual(len(self.items('differences')),4)
        self.assertEqual(len(self.app.dispatch('categorySelection',dict(filter='doubts',q='lamp 3'))['rows']),1)
        with self.assertRaises(ValueError):self.app.dispatch('categorySelection',dict(filter='all'))
        with self.assertRaises(ValueError):self.apply('correct',self.items('all'),self.primary)
        rows=self.items('doubts')
        p=self.req('preview',action='accept',rows=rows)
        self.assertEqual((p['total'],p['doubts']),(3,3))
        self.assertEqual([r[4]for r in p['rows']],[self.other,self.primary,self.other])
        self.assertTrue(all(r[6]=='测试'for r in p['rows']))
        self.assertEqual(self.items('doubts'),rows)
        with self.assertRaises(ValueError):self.req('apply',action='accept',rows=rows[:2],token=p['token'])
        a=self.req('apply',action='accept',rows=rows,token=p['token'])['b']
        self.assertEqual(self.items('doubts'),[])
        done=self.items('handled')
        self.assertEqual([r['state']for r in done],['pending','uncertain','pending'])
        for before,after in zip(rows,done):
            self.assertEqual(after['verdict'],'accept')
            for key in ('tags','aliases','keywords'):
                self.assertEqual(after['suggestion'][key],before['suggestion'][key])
            self.assertEqual(after['tags'],before['tags'])
        with self.assertRaises(ValueError):self.apply('accept',done)
        self.req('undo',batch=a)
        self.assertEqual([r['suggestion'] for r in self.items('doubts')],[r['suggestion'] for r in rows])
    def test_mixed_adoption_with_other_issues_and_duplicate_guard(self):
        rows=self.items('proposed')+self.items('doubts')
        p=self.req('preview',action='accept',rows=rows)
        self.assertEqual((p['total'],p['doubts']),(5,3))
        self.assertIsNone(p['rows'][0][6])
        with self.assertRaises(ValueError):self.apply('accept',rows*2)
        with self.assertRaises(ValueError):self.apply('accept',self.items('all'))
        a=self.apply('accept',rows)
        self.assertEqual(len(self.items('handled')),5)
        self.assertIn('3 件分类存疑',self.req('history')['rows'][0]['label'])
        self.req('undo',batch=a)
        self.assertEqual(len(self.items('proposed')),2)
        self.assertEqual(len(self.items('doubts')),3)
    def test_ambiguous_candidate_stops_whole_batch(self):
        for tags in ([],[self.primary,self.other]):
            with self.s.db()as db:
                val=json.loads(db.execute("select proposal from review where id='3'").fetchone()[0])
                val['tags']=tags
                db.execute("update review set proposal=?,rev=rev+1 where id='3'",(core.dump(val),))
            with self.assertRaisesRegex(ValueError,'Lamp 3.*唯一'):
                self.apply('accept',self.items('doubts'))
            self.assertEqual(self.items('handled'),[])
            self.assertEqual(self.req('history')['rows'],[])
    def advice_fixture(self):
        path=self.s.folder/'luna-review.json'
        tags={'2':self.primary,'3':self.primary,'4':''}
        with self.s.db()as d:
            entries={uid:dict(tag=tags[uid],stamp=category_review.digest(values),reason='原生部件名')
                for uid,*values in d.execute("select id,data,state,proposal,source from items join review using(id) where id in ('2','3','4')")}
        path.write_text(json.dumps(dict(schema=1,rows=entries)),encoding='utf8')
        return path
    def test_local_advice_is_read_only_and_filterable(self):
        path=self.advice_fixture()
        for kind,uid in [('agree','3'),('change','2'),('unsure','4')]:
            args=dict(filter='doubts',opinion=kind)
            rows=self.app.dispatch('categorySelection',args)['rows']
            self.assertEqual([r['id'] for r in rows],[uid])
            self.assertEqual(rows[0]['advice']['kind'],kind)
            self.assertEqual(self.app.dispatch('list',args)['rows'],rows)
        self.assertEqual(self.req('history')['rows'],[])
        self.assertEqual(self.items('doubts')[0]['suggestion']['tags'][0],self.other)
        with self.assertRaises(ValueError):self.apply('advice',self.items('doubts'))
        with self.assertRaises(ValueError):self.apply('advice',self.items('proposed'))
        rows=self.items('doubts')[:2]
        a=self.apply('advice',rows)
        done=self.items('handled')
        self.assertEqual([r['state']for r in done],['pending','uncertain'])
        self.assertTrue(all(r['suggestion']['tags']==[self.primary,'风格/现代'] for r in done))
        self.req('undo',batch=a)
        self.assertEqual([r['advice']for r in self.items('doubts')[:2]],[r['advice']for r in rows])
        self.assertEqual(self.items('doubts')[0]['suggestion']['tags'][0],self.other)
        # Explicit adoption of the original is distinct from adopting a different Luna suggestion.
        a=self.apply('accept',self.items('doubts')[:1])
        self.assertEqual(self.items('handled')[0]['suggestion']['tags'][0],self.other)
        self.req('undo',batch=a)
        rows=self.items('doubts')[:1]
        p=self.req('preview',action='advice',rows=rows)
        path.write_text('broken',encoding='utf8')
        with self.assertRaises(ValueError):self.req('apply',action='advice',token=p['token'],rows=rows)
        self.assertFalse(self.s.query(dict(filter='doubts'))['hasAdvice'])
    def test_changed_item_ignores_stale_advice(self):
        self.advice_fixture()
        rows=self.items('doubts')[:1]
        p=self.req('preview',action='advice',rows=rows)
        with self.s.db() as db:db.execute("update items set data=data||' ' where id='2'")
        self.assertEqual([r['id'] for r in self.s.query(dict(filter='doubts',opinion='missing'))['rows']],['2'])
        self.assertIsNone(self.items('doubts')[0]['advice'])
        with self.assertRaises(ValueError):self.req('apply',action='advice',token=p['token'],rows=rows)
        self.assertEqual(self.req('history')['rows'],[])
    def test_correction_and_versioned_undo(self):
        original=self.items('proposed')
        a=self.apply('accept',original)
        m=self.items('handled')
        self.assertEqual([r['state'] for r in m],['pending','uncertain'])
        b=self.apply('correct',m[1:],self.primary)
        self.assertEqual(len(self.items('differences')),3)
        self.assertEqual(self.items('handled')[-1]['suggestion']['tags'],[self.primary,'风格/现代'])
        with self.assertRaises(ValueError):self.req('undo',batch=a)
        self.assertEqual(len(self.items('handled')),2)
        self.req('undo',batch=b);self.req('undo',batch=a)
        self.assertEqual([r['suggestion']for r in self.items('proposed')],[r['suggestion']for r in original])
        with self.assertRaises(ValueError):self.apply('accept',original)
        with self.assertRaises(ValueError):self.req('undo',batch=a)
    def test_correct_doubts_preserve_other_flags(self):
        a=self.apply('correct',self.items('doubts')[:2],self.primary)
        self.assertEqual([r['state']for r in self.items('handled')],['pending','uncertain'])
        self.assertTrue(all(r['suggestion']['aliases']==['台灯']for r in self.items('handled')))
        self.req('undo',batch=a)
        self.assertEqual(len(self.items('doubts')),3)
    def test_preview_required_and_queue_protected(self):
        rows=self.items('proposed')
        with self.assertRaises(ValueError):self.req('apply',rows=rows,action='accept',token='bad')
        with self.assertRaises(ValueError):self.apply('personal',rows*2)
        with self.assertRaises(ValueError):self.apply('correct',rows,'风格/现代')
        with self.s.db() as d:d.execute("insert into queue values('1',0)")
        with self.assertRaises(ValueError):self.apply('accept',rows)
        with self.s.db() as d:d.execute("delete from queue")
        self.assertEqual(self.req('history')['rows'],[])
    def test_reclassify_after_personal_change(self):
        row=self.items('proposed')[0]
        with self.s.db()as db:
            obj=json.loads(db.execute("select data from items where id='0'").fetchone()[0])
            obj['tags']=[self.other]
            db.execute("update items set data=? where id='0'",(core.dump(obj),))
        self.assertEqual(len(self.items('proposed')),1)
        with self.assertRaises(ValueError):self.apply('accept',[row])
    def test_refresh_and_rollback_guard(self):
        rows=self.items('proposed')
        b=self.apply('personal',rows)
        self.assertEqual(len(self.items('handled')),2)
        with self.s.db()as db:db.execute("update items set data=data||' ' where id='1'")
        with self.assertRaises(ValueError):self.req('undo',batch=b)
        self.assertEqual(len(self.items('handled')),2)
