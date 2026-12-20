import sys, tempfile, unittest
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'StudioTagAI'))
import core, classify as cl, series, nouns

class Classification(unittest.TestCase):
    def item(self,n,pack='Studio',cat='Set',file=''):
        return dict(key=f'mod/{pack}/1/2/3',name=n,category=cat,file=file)
    def lookup(self,t):
        return cl.lookup(t,series.scope(t))
    def test_family(self):
        pool=[(self.item(f'Desk Lamp {i}'),'家具/灯具')for i in range(1,4)]
        x=cl.cohorts(pool)
        self.assertEqual(cl.inherited(self.item('Desk Lamp Red 5'),x),('家具/灯具',3))
        for t in [self.item('Desk Lamp Head 5'),self.item('Desk Lamp 5','Studio2'),self.item('Desk Lamp 5',cat='Other'),self.item('Desk Lamp 2.0'),self.item('BH-12')]:
            self.assertEqual(cl.inherited(t,x),('',0))
        self.assertEqual(cl.cohorts(pool[:2]*3),{})
        self.assertEqual(cl.cohorts(pool+[(self.item('Desk Lamp 4'),cl.WALL)]),{})
    def test_priority(self):
        self.assertEqual(nouns.head('步枪弹匣')[1],cl.AMMO)
        self.assertEqual(nouns.head('装甲车')[1],cl.VEH)
        self.assertEqual(nouns.head('机甲左机翼')[1],cl.PART)
        self.assertEqual(nouns.head('电吉他')[1],cl.MUSIC)
        self.assertEqual(nouns.head('装甲车车门')[1],cl.PART)
    def test_ba(self):
        t=self.item('Arisu Weapon (FK)','Blue Archive','Eijineer/Blue Archive')
        self.assertEqual(self.lookup(t)[:2],('爱丽丝的轨道炮',cl.GUN))
        t['name']='Shokuhou Misaki Weapon Magazine'
        self.assertEqual(self.lookup(t)[:2],('食蜂操祈的弹匣',cl.AMMO))
        t['category']='Eijineer/Genshin Impact'
        self.assertEqual(self.lookup(t),cl.NONE)
        self.assertEqual(series.hint(t),('',''))
    def test_code_and_node(self):
        self.assertEqual(cl.stem(self.item('BH-12')),'')
        t=self.item('Mod Chair 44 (J_FootRest_R_Rot)','com.itemlink.restraint.chair3','/','p_mod_chair_44')
        self.assertEqual(self.lookup(t)[:2],('座椅右脚踏旋转节点',cl.CONTROL))
        self.assertEqual(self.lookup(dict(t,file='p_mod_chair_45')),cl.NONE)
        self.assertEqual(self.lookup(dict(t,key='mod/other/1/2/3')),cl.NONE)
    def test_effect(self):
        self.assertIn('1.10',cl.effect('impact hit blue b 1.10 (large spread)'))
        self.assertNotEqual(cl.effect('impact hit blue b 1.10 (large spread)'),cl.effect('impact hit blue b 1.1 (large spread)'))
        self.assertEqual(cl.effect('unknown effect 123 (red)'),'')
    def test_new_categories_and_manual_precedence(self):
        with tempfile.TemporaryDirectory() as tmp:
            s=core.Store(Path(tmp))
            t=self.item('Chalk Shape 10','conq.forensics.forensicsset1','ConQ/Forensics')
            self.assertTrue(set(cl.NEW).issubset(s.tags))
            s.tags+=['主题/医疗',cl.WALL]
            st,v,_=series.postprocess(s,t,'pending',dict(tags=['主题/医疗']),'ai')
            self.assertEqual((st,v['tags']),('uncertain',[cl.DECAL,'主题/医疗']))
            rule=dict(mode='exact',base=series.norm(t['name']),tag=cl.WALL,find='',word='')
            with s.db() as db:
                db.execute('insert into series_rules(tm,pack,cat,spec,total) values(?,?,?,?,1)',(core.stamp(),*series.scope(t),core.dump(rule)))
            self.assertEqual(series.postprocess(s,t,'pending',dict(aliases=['现场粉笔轮廓'],tags=[cl.WALL]),'api')[0],'pending')
            self.assertFalse(s.target.exists())
    def test_dictionary(self):
        for p,dirs in cl.references()['objects'].items():
            for c,names in dirs.items():
                for name,(w,g,_) in names.items():
                    self.assertTrue(len(w)<=24 and w.strip() and g,(p,c,name,w))
                    self.assertNotRegex(w,r'[<>/|\x00-\x1f]')
if __name__=='__main__':unittest.main()
