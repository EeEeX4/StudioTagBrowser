import sys,tempfile,unittest
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'StudioTagAI'))
import core,series,manager

class Rules(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.app=manager.App(Path(tmp.name))
        self.s=self.app.store
        self.s.tags=['家具/灯具','主题/商业街景','家具/柜架']
        self.t=dict(key='mod/Pack/1/2/3',name='Desk Lamp 1',category='Lighting')
        with self.s.db() as d:
            for i in range(1,12):
                t=dict(self.t,name='Desk Lamp '+str(i))
                if i==3:t['key']='mod/other/1/2/3'
                if i==4:t['category']='Living'
                if i==5:t['name']='Desk Lamp Head 3'
                if i==11:t['name']='BH-12'
                d.execute('insert into items values(?,?,?,?,0,?,1)',(str(i),core.dump(t),t['name'],'',i==6))
                self.s.put(d,str(i),'rejected' if i==8 else 'uncertain',
                    dict(aliases=['旧灯'],keywords=[],tags=['家具/柜架','主题/商业街景']),'人工' if i==7 else 'API')
            d.execute("insert into queue values('9',1)")
            d.execute("insert into applied values('10','{}',1)")
        self.p=dict(id='1',mode='family',word='台灯',tag='家具/灯具')
    def go(self,op,**params):
        return self.app.dispatch('series',dict(self.p,op=op,**params))
    def test_scope_undo(self):
        m=self.go('preview')
        self.assertEqual((m['total'],m['skipped']),(2,5))
        self.assertIn('商业街景',m['rows'][0][-1])
        b=self.go('apply',token=m['token'])['b']
        self.assertEqual(self.go('list')['rules'][0]['b'],b)
        self.assertEqual(series.postprocess(self.s,self.t,'pending',{},'ai')[1]['aliases'],['台灯'])
        self.go('undo',b=b)
        with self.s.db() as d:
            self.assertEqual(d.execute('select count(*) from review where rev=3 and state="uncertain"').fetchone()[0],2)
        self.assertFalse(self.s.target.exists())
    def test_stale(self):
        m=self.go('preview')
        with self.s.db() as d:d.execute("update review set rev=99 where id='2'")
        with self.assertRaises(ValueError):self.go('apply',token=m['token'])
        b=self.go('apply',token=self.go('preview')['token'])['b']
        with self.s.db() as d:d.execute("update review set rev=110 where id='2'")
        with self.assertRaises(ValueError):self.go('undo',b=b)
        with self.s.db() as d:self.assertEqual(d.execute('select count(*) from review where rev>1').fetchone()[0],2)
        self.go('disable',b=b)
        self.assertEqual(series.postprocess(self.s,self.t,'pending',{},'ai')[1],{})
    def test_prefix(self):
        self.p.update(mode='prefix',prefix='Desk Lamp',word='新',tag='')
        with self.assertRaises(ValueError):self.go('preview')
        m=self.go('preview',find='旧')
        self.assertEqual(m['total'],3)
        self.assertIn('新灯',m['rows'][2][-1])
        self.go('apply',find='旧',token=m['token'])
        with self.s.db() as d:self.assertEqual(d.execute('select count(*) from review where state="pending"').fetchone()[0],0)
    def test_codes(self):
        self.p.update(id='11',word='电灯')
        with self.assertRaises(ValueError):self.go('preview')
        self.p.update(mode='exact')
        self.go('apply',token=self.go('preview')['token'])
        with self.s.db() as d:
            s=d.execute("select proposal from review where id='11'").fetchone()[0]
            self.assertIn('"aliases":[]',s)
            self.assertIn('"keywords":["电灯"]',s)
    def test_family(self):
        self.assertEqual(series.family('Desk Lamp 12'),'desk lamp')
        self.assertNotEqual(series.family('Lamp 2.0'),series.family('Lamp 2.1'))
        self.assertNotEqual(series.family('A1'),series.family('A2'))
