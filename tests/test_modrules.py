from pathlib import Path
import sys,unittest
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'StudioTagAI'))
import classify,series,modrules,core

class Rules(unittest.TestCase):
    def pick(self,name,pack='mod/blue archive',cat='Eijineer/Blue Archive',file=''):
        t=dict(name=name,key=pack+'/1/2/3',file=file,category=cat)
        return classify.lookup(t,series.scope(t))

    def test_scoped_owners(self):
        self.assertEqual(self.pick('Otogi Magazine')[:2],('音葵的弹匣',classify.AMMO))
        self.assertFalse(self.pick('Otogi Magazine',cat='Eijineer/Genshin Impact')[0])
        self.assertFalse(self.pick('Otogi Magazine',pack='mod/nonmatching')[0])
        self.assertEqual(self.pick('Ice Flower 2 Plant',cat='Eijineer/Genshin Impact')[0],'冰雾花2')
        self.assertFalse(self.pick('Ice Flower 2 Plant')[0])
        self.assertFalse(modrules.owner(('mod/blue archive','eijineer/blue archive'),'riot weapon'))

    def test_variants(self):
        self.assertIn('右',self.pick('Hoshino Prime Pocket Down R')[0])
        self.assertIn('左',self.pick('Hoshino Prime Pocket Down L 2')[0])
        self.assertIn('半开',self.pick('Toki Bunny Suitcase (Half Open) (FK)')[0])
        self.assertEqual(self.pick('Nagusa Weapon Bullet 1')[1],classify.AMMO)
        self.assertNotEqual(self.pick('Sena Casual Bullet Medicine')[1],classify.AMMO)

    def test_missing_mesh(self):
        pick=lambda f:self.pick('回転180_Bタイプ（obj無し）','game/10','ギミック/obj無し',f)
        self.assertEqual(pick('p_koi_stu_180kaitennone02_02')[:2],('旋转180度B型控制器',classify.CONTROL))
        self.assertNotEqual(pick('p_koi_stu_30kaitennone02_02')[1],classify.CONTROL)
        self.assertEqual(self.pick('[MK90]Mud','mod/makotoyuki90.kk_kks_3ds_pack_1','Mk90 3DS/[MK90]Walk 1','mk90_walk_mud')[0],'泥地脚步声')

    def test_exact_name_and_effect(self):
        self.assertEqual(self.pick('Kanji Chibi','mod/anna.persona chibi','AnnaAnon/Persona Chibis')[0],'巽完二Q版')
        self.assertEqual(self.pick('Water Rain Drops Particle Effect 1.03 (Circle)','mod/custom vfx','Eijineer/Custom VFX 2.0','vfx_MEeffect1 (87)')[:2],('雨滴1.03（圆形）',classify.SMOKE))
        self.assertEqual(modrules.fx_variant('cut 1.1 (thousand) (spread large fast)'),'斩击1.1（千斩、大范围快速扩散）')
        self.assertFalse(modrules.fx_variant('cut 1.1 (unknown)'))
        self.assertEqual(modrules.fx_variant('impact noise bullet effect 1.05 (green arrow sky barrage 2)'),'噪波冲击弹1.05（绿色空中箭雨2）')

    def test_mismatch(self):
        self.assertTrue(modrules.conflict(dict(name='Mosin M91',file='mosin_m28'),'莫辛M28步枪'))
        self.assertTrue(modrules.conflict(dict(name='Christmas Tree Green'),'白色圣诞树'))
        self.assertFalse(modrules.conflict(dict(name='Red and White Christmas Tree'),'红色和白色圣诞树'))
        self.assertFalse(modrules.conflict(dict(name='Mosin M91',file='mosin_m91'),'莫辛M91步枪'))
        self.assertTrue(modrules.conflict(dict(name='SIGHT',file='G26 SIGHT',category='Hateleite_Pistol/GLOCK G27'),'照门'))
        self.assertFalse(modrules.conflict(dict(name='Grenade'),'红色手雷'))

    def test_feedback(self):
        self.assertEqual(self.pick('おにぎり たわら 1','mod/yamadamod.studioitem_foodp','[ymd] 小道具/食べ物関係','si_gohan07')[1],classify.FOOD)
        self.assertEqual(self.pick('FRAME','mod/hateleite_pistol','Hateleite_Pistol/KBP OTS33','OTS33 FRAME')[0],'OTS33手枪底把')
        self.assertEqual(self.pick('AR DD Stock FDE','mod/dham.ar_stocks','DHam Gunsmith Project/AR Stocks')[1],classify.AMMO)
        self.assertEqual(self.pick('4K FOV60 Monitor CH02','mod/cz_add_camera_4k_60fov','[cz]/more camera 3','4K_60_m2')[0],'4K视场角60度监视器CH02')
        self.assertFalse(self.pick('4K FOV60 Monitor CH02','mod/cz_add_camera_4k_60fov','[cz]/more camera 3','4K_90_m2')[0])

    def test_gun(self):
        self.assertEqual(self.pick('BODY','mod/hateleite_pistol','Hateleite_Pistol/CZ75 AUTO','CZ75A MAIN')[:2],('CZ75A枪身',classify.AMMO))
        self.assertFalse(self.pick('BODY',file='CZ75A MAIN')[0])
        self.assertEqual(self.pick('MG-151/20 - Alt 03','mod/wwuf_weapons','World Witches/Weapons (Alt Skins)','item_weapon_mg151_alt3')[:2],('MG151／20机炮涂装03',classify.GUN))

    def test_signs_and_buildings(self):
        self.assertEqual(self.pick('sign02 men1','mod/ticklefist.sbbkitbash22','Ticklefist/SBB Hallway KB','sign02_men1')[1],'特效与辅助/文字漫画符号')
        self.assertEqual(self.pick('Parisian_SM_B_grp','mod/kitbash3d1','Kitbash/Parisian','Parisian_SM_B_grp')[:2],('巴黎风小型建筑组B',classify.WALL))
        self.assertFalse(self.pick('Parisian_SM_B_grp','mod/kitbash3d1','Kitbash/Parisian','Parisian_SM_D_grp')[0])
