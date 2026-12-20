"""Scope exceptions to both package and catalogue. No changes to the original name."""
import re

OWNERS={
    ('mod/tower of fantasy','eijineer/tower of fantasy'):{
        'annabella':'安娜贝拉','bai ling':'白伶','hilda':'希尔达','lin ya':'凛夜',
        'pepper':'佩佩','saki fuwa':'不破咲','shiro':'西萝','tian lang':'天琅','nemesis':'奈美西丝','marc':'马克'},
    ('mod/blue archive','eijineer/blue archive'):{
        'arona':'阿罗娜','rio':'莉央','seia':'圣娅','kisaki':'妃咲','hatsune miku':'初音未来',
        'nagusa':'名草','hikari':'光','nozomi':'望','otogi':'音葵','yukino':'雪乃'},
}
# Exact keys only. Search labels can use a descriptive component or common Chinese name.
CREATURES={
    ('mod/[frostation] monster compendium','frostation/monster compendium'):{
        'alatreon':'煌黑龙','lunastra':'炎妃龙','shara ishvalda (armored form)':'天地煌啼龙（岩甲形态）',
        'moon presence':'月之魔物','amygdala':'亚弥达拉','garl vinland':'卡尔·文兰',
        'imp (2016)':'小恶魔（2016）','imp (eternal)':'小恶魔（永恒）','revenant demon':'亡魂恶魔'},
    ('mod/anna.persona chibi','annaanon/persona chibis'):{'kanji chibi':'巽完二Q版','naoto chibi':'白钟直斗Q版','yu chibi':'鸣上悠Q版'},
    ('mod/animalpack1.mod','noble_kale/animals'):{'morgana catform (p5)':'摩尔加纳（猫形态）'},
    ('mod/monsterparkpack2.mod','noble_kale/monster park'):{
        'cerberus (p5)':'刻耳柏洛斯','ifrit (ffxiv)':'伊弗利特','kamoshida boss (p5)':'鸭志田首领',
        'kurama kyuubi (naruto)':'九尾九喇嘛','incubus (p5)':'男梦魔','manus (ds)':'深渊之主马努斯',
        'malboro (final fantasy)':'魔界花','basilisk (ds)':'咒蛙','reaper king (arkse)':'死神国王'},
    ('mod/noblekale.monsterpack.mod','noble_kale/monster park'):{
        'alien chestburster (alien)':'异形破胸体','xenomorph (alien)':'异形','capra demon (ds)':'羊头恶魔',
        'mind flayer (???)':'夺心魔'},
    ('mod/anna.smtv demon pack','annaanon/smtv'):{
        'matador':'斗牛士','mot':'莫特','mara':'魔罗','maria':'玛利亚','poltergeist':'骚灵',
        'cait sith':'猫妖精','mitra':'密特拉',"odin's crow":'奥丁的乌鸦'},
    ('mod/huttbundle.mod','noble_kale/monster park'):{'jabba the hutt (sw)':'赫特人贾巴'},
    ('mod/residentevil.mod','noble_kale/monster park'):{
        'nemesis (classic)(revil)':'追踪者（经典版）','nemesis (remake)(revil)':'追踪者（重制版）'},
    ('mod/revilbundle2.mod','noble_kale/monster park'):{
        'hunter beta(revil)':'猎杀者贝塔','nemesis (cartoon)(revil)':'追踪者（卡通版）',
        'wbirkin g2(revil)':'威廉·柏金G2形态','wbirkin g3(revil)':'威廉·柏金G3形态'},
}
def owner(scope,n):
    for k,w in OWNERS.get(scope,{}).items():
        if n==k or n.startswith(k+' '):return w
    return ''

FX={
 'digital rain':'数字雨','elemental frost bullet track':'冰霜元素弹道','elemental shadow bullet track':'暗影元素弹道',
 'elemental glow':'元素辉光','elemental spark':'元素火花','elemental track':'元素轨迹','explosion':'爆炸',
 'cut':'斩击','magic aura':'魔法光环','projectile':'投射物','spell darkness':'暗影法术','sword impact':'剑击',
 'lightning bullet barrage':'闪电弹幕','dash dust':'冲刺扬尘','realist rock':'写实岩石','sword slash':'剑斩',
 'white magic':'白魔法','impact noise bullet':'噪波冲击弹','core homing projectile trail':'核心追踪弹拖尾',
 'distort smoke trail':'扭曲烟迹','earth rocks':'土石','fire flames':'火焰','fire light torch':'火炬光效',
 'flame dust noise':'火焰尘埃噪波','healing area':'治疗区域','ice frost dust':'冰霜尘埃','ice rock':'冰岩',
 'linear dust blast':'直线扬尘爆发','poison gas':'毒气','realist flame splash':'写实火焰飞溅',
 'realist red blood splash':'写实红色血液飞溅','rock hit impact':'岩石撞击','rock particle orbit':'岩石环绕',
 'shield distortion':'护盾扭曲','teleport cast':'传送施法','water rain drops':'雨滴','wide line noise':'宽线噪波',
 'firebolt':'火焰弹','lightning charge':'闪电蓄力','mouse drag sparks':'鼠标拖拽火花',
 'water splash':'水花飞溅','wind dust':'风尘','elemental beam':'元素光束',
}
FX_DETAIL=dict(x.split('=',1) for x in (
 '3d=三维 stand=立式 tunnel=隧道 mega=特大 shadow=暗影 light=光明 void=虚空 life=生命 explosion=爆炸 smoke=烟雾 '
 'flame=火焰 pillar=柱 large=大 thousand=千斩 spread=扩散 fast=快速 yellow=黄色 orb=球体 aura=光环 '
 'sparks=火花 red=红色 lightning=闪电 arrow=箭 barrage=弹幕 green=绿色 wind=风 shoot=发射 darkness=暗影 '
 'rain=雨 charge=蓄力 ground=地面 crack=裂纹 sword=剑 medium=中等 rush=突进 linear=直线 long=长 wave=波 '
 'impact=冲击 meteor=流星 pink=粉色 sky=空中 dust=尘埃 line=线形 purple=紫色 enchantment=附魔 edge=边缘 '
 'hemisphere=半球 box=盒体 circle=圆形 sphere=球体 cone=锥体 standard=标准 concrete=混凝土 small=小型 '
 'simple=简易 fire=火焰 eyed=眼 chidori=千鸟 blue=蓝色 spray=喷射 auto=自动 noise=噪波 projectile=投射物'
 ).split())

def fx_variant(n):
    m=re.fullmatch(r'([a-z ]+?)(?: (?:animated|particle))?(?: effect)?(?: (\d+(?:\.\d+)?[a-z]?))?((?: \([a-z0-9 +]+\))+)',n)
    if not m or m[1] not in FX:return ''
    terms=[]
    for seq in re.findall(r'\(([^()]+)\)',m[3]):
        tokens=seq.replace('+',' + ').split()
        if any(k!='+' and not k.isdigit() and k not in FX_DETAIL for k in tokens):return ''
        phrase={'spread large fast':'大范围快速扩散','pink arrow sky barrage':'粉色空中箭雨','green arrow sky barrage':'绿色空中箭雨',
            'large sword ground crack':'巨剑地裂','ground crack':'地裂','green wind shoot':'绿色风弹','3d stand':'立体竖屏',
            'rush linear':'直线冲刺','long linear wave':'长线波','impact meteor rain':'流星雨冲击','flame pillar large':'大型火柱',
            'yellow orb aura':'黄色光球','red eyed flame':'红眼火焰','purple auto noise projectile':'紫色自动噪波弹',
            'large sphere spread':'大型球状扩散','large cone spread':'大型锥形扩散'}
        tail=tokens.pop() if tokens[-1].isdigit() else ''
        terms.append(phrase.get(' '.join(tokens),''.join(FX_DETAIL.get(k,k) for k in tokens))+tail)
    result=FX[m[1]]+(m[2] or '').upper()+'（'+'、'.join(terms)+'）'
    return result if len(result)<=24 else ''

def conflict(t,word):
    """Detect conflicting paint variants or model numbers; never trust a filename over a conflicting title."""
    import series
    name=series.norm(t['name'])
    cat=series.norm(t.get('category',''))
    f=series.norm(t.get('file',''))
    colors={'red':'红','white':'白','pink':'粉','blue':'蓝','green':'绿','yellow':'黄','black':'黑','purple':'紫'}
    rgb={v for k,v in colors.items() if re.search(r'(?<![a-z])'+k+r'(?![a-z])',name)}
    supplied=set(re.findall(r'([红白粉蓝绿黄黑紫])色',word))
    if len(rgb)==1 and supplied and not supplied.issubset(rgb):return '原名与候选颜色冲突'
    def pair(text):
        return {(a,b) for a,b in re.findall(r'(?<![a-z])([a-z]{1,6})[- ]?(\d{2,4})(?!\d)',text)}
    for a,b in pair(name):
        if a in ('etc','bottle','part','item','prop','model','fx','type'):continue
        if any(a==c and b!=d and (c,d) not in pair(name) for c,d in pair(f)|pair(word.casefold())):
            return '原名与候选或资源型号冲突'
    if cat.startswith('hateleite_pistol/'):
        if any(a==c and b!=d for a,b in pair(cat) for c,d in pair(f)):
            return '目录与配件型号冲突'
    return ''

def match(t,scope,n):
    import classify as c,series
    p,cat=scope
    f=series.norm(t.get('file',''))
    if p in ('mod/custom vfx','mod/casual vfx') and re.fullmatch('eijineer/'+re.escape(p[4:])+r'(?: \d+(?:\.\d+)?)?',cat):
        w=fx_variant(n)
        if w and (f.startswith(('vfx','cvfx')) or (p=='mod/casual vfx' and f.startswith(('digital ','explosion')))):
            liquid=n.startswith(('distort smoke','water ','poison gas','realist red blood'))
            return w,c.SMOKE if liquid else c.LIGHT,'特效与完整变体'
    if scope==('mod/cz_add_camera_4k_60fov','[cz]/more camera 3'):
        m=re.fullmatch(r'(4k|16:9|1:1) fov(\d+) monitor ch(\d+)',n)
        file=re.fullmatch(r'(4k|169|11)_(\d+)_m_?(\d+)',f)
        if m and file and m[1].replace(':','')==file[1] and m[2]==file[2] and int(m[3])==int(file[3]):
            return m[1].upper()+'视场角'+m[2]+'度监视器CH'+m[3],'特效与辅助/几何与构图辅助','相机通道与视场角'
    if scope==('mod/yamadamod.studioitem_foodp','[ymd] 小道具/食べ物関係') and n.startswith('おにぎり ') and f.startswith('si_gohan'):
        return '圆柱形饭团'+n[-1] if re.fullmatch(r'おにぎり たわら \d',n) else '',c.FOOD,'成品饭团'
    if scope==('mod/dham.ar_stocks','dham gunsmith project/ar stocks') and 'stock' in n:
        return '',c.AMMO,'枪托零件'
    if scope==('mod/conq.outdoor.survivalset1a','conq/outdoor') and n.startswith('firewood ') and f.startswith('camp_firewood'):
        return '木柴',c.DAILY,'露营用品'
    if scope==('mod/m2m.newyearitems','m2m/newyearset') and n=='mochi' and f=='kagamimochi':
        return '新年镜饼',c.FOOD,'节日成品食品'
    if scope==('mod/kitbash3d4','kitbash/rooftops') and n.startswith(('antdish','antbar','antdrum')):
        return '',c.WALL,'屋顶天线构件'
    if scope==('mod/blue archive','eijineer/blue archive') and re.fullmatch('eri weapon bullet [12]',n):
        return ('子弹1' if n.endswith('1') else '子弹组2'),c.AMMO,'独立弹药组件'
    if scope==('mod/ticklefist.sbbkitbash20','ticklefist showa/mall flyer') and n.startswith('shopboard'):
        return '店铺招牌','特效与辅助/文字漫画符号','需确认招牌文字'
    if scope==('mod/ticklefist.sbbkitbash22','ticklefist/sbb library kb') and re.fullmatch(r'sign02 \d+',n):
        return '图书馆'+n.split()[-1]+'号标牌','特效与辅助/文字漫画符号','需确认标牌文字'
    exact=CREATURES.get(scope,{}).get(n)
    if exact:return exact,c.MODEL,'按作品核对专名'
    if scope==('mod/csol-zombie','csol/zombie') and f.startswith('csol_zombie_') and f.endswith('_host'):
        if m:=re.fullmatch('([一-鿿]+次级)[a-z]+_host',n):return m[1]+'宿主',c.MODEL,'沿用原名专有部分'
    if scope==('mod/[frostation] monster compendium','frostation/monster compendium') and f==n:
        if m:=re.fullmatch('scp ([0-9]+)(_[0-9]+)?',n):return 'SCP-'+m[1]+(m[2]or '')+'模型',c.MODEL,'编号生物图鉴'
    if scope==('mod/conq.monsters.mutantsset1','conq/monsters'):
        if m:=re.fullmatch(r'bio mutant (\d+[a-z])( \(bloody\))?',n):
            return '生化变异体'+m[1].upper()+('（血污）' if m[2] else ''),c.MODEL,'变异体版本'
    if scope==('mod/azurlane36','titan36/azurlane'):
        if m:=re.fullmatch(r'prinzeugen turret(\d+)',n):return '欧根亲王炮塔'+m[1],c.AMMO,'舰装炮塔'
    if p=='game/10' and cat=='ギミック/obj無し' and f.startswith('p_koi_stu_'):
        if m:=re.fullmatch(r'回転(\d+)(_bタイプ)?\(obj無し\)',n):
            if f=='p_koi_stu_'+m[1]+'kaitennone'+('02' if m[2] else '00')+'_02':
                return '旋转'+m[1]+'度'+('B型' if m[2] else '')+'控制器',c.CONTROL,'无实体动画节点'
        if m:=re.fullmatch(r'投げ(0[12])\(obj無し\)',n):
            if f=='p_koi_stu_nagenone0'+str(int(m[1])-1)+'_00_02_anm':
                return '投掷动画控制器'+m[1],c.CONTROL,'无实体动画节点'
    if p=='game/6' and cat=='map/メカ' and f.startswith('p_acs_'):
        if m:=re.fullmatch(r'メカ装甲(\d+(?:×\d+)?)',n):return '机械装甲配件'+m[1],c.WEAR,'机械穿戴配件'
        part={'チューブ':'导管','デルタ':'三角件','バイザー':'护目镜','ループ':'环',
              'レシーバー':'接收器','ボール':'球','ビームポール':'光束杆','アンプ':'放大器',
              'ウィング':'翼','ブースター':'推进器','タイ':'领带'}.get(n.removeprefix('メカ')) if n.startswith('メカ') else None
        if part:return '机械'+part,c.WEAR,'机械穿戴配件'
    if p=='mod/wwuf_weapons' and cat.startswith('world witches/weapons') and f.startswith('item_weapon_'):
        if m:=re.fullmatch(r'(mg-151/20|mg-42|ho-103|solothurn s-18/100)(?: - alt (\d+))?',n):
            model={'mg-151/20':('mg151','MG151/20机炮'),'mg-42':('mg42','MG42机枪'),
                   'ho-103':('ho103','Ho-103机枪'),'solothurn s-18/100':('s18','索洛图恩S-18/100反坦克步枪')}[m[1]]
            if model[0] in f:return model[1].replace('/','／')+('涂装'+m[2] if m[2] else ''),c.GUN,'枪械型号与涂装'
    if p=='mod/0083_apex legend' and cat in ('0083/ar','0083/dmr','0083/lmg','0083/pistols','0083/item'):
        for stem,name,tag in [('bocek','波塞克复合弓',c.BLADE),('hemlok burst ar','赫姆洛克突击步枪',c.GUN),
                ('r-301 carbine','R-301卡宾枪',c.GUN),('devotion lmg','专注轻机枪',c.GUN),
                ('spitfire','喷火轻机枪',c.GUN),('rampage lmg','暴走轻机枪',c.GUN),('wingman','辅助手枪',c.GUN)]:
            if n==stem:return name,tag,'武器专名'
            if n.startswith(stem+' ') and 'acog' not in n:return '',tag,'武器系列'
    if p=='mod/blue archive' and cat=='eijineer/blue archive':
        # Confirmed isolated previews. Do not generalise asset-level exceptions to a family.
        item={
            ('fubuki summer ice cream','ba_fubuki5 (5)'):('吹雪的夏日冰棒',c.FOOD),
            ('izumi new year food 5','ba_izumi18 (5)'):('泉的新年柠檬角5','生活杂物/食材'),
            ('juri part time cherry','ba_juri5 (1)'):('朱莉的打工甜点拼盘',c.FOOD),
            ('maki camp stick','ba_maki6 (11)'):('真纪的露营登山杖',c.TOOL),
            ('mimori summer food','ba_mimori (4)'):('三森的夏日三明治篮',c.FOOD),
            ('nodoka telescope','ba_nodoka3'):('和香的三脚架望远镜',c.TOOL),
            ('saki summer canteen','ba_saki (4)'):('咲的夏日迷彩水壶',c.BAG),
        }.get((n,f))
        if item:return (*item,'目录原名与实图')

        base=series.library().get(p,{}).get(cat,{}).get('prefix',{})
        m=re.fullmatch(r'(\w+)(?: (summer|winter|new year|band|prime|casual|qipao|pajama|bunny|yukata|camp|sports))? (.+?)(?: \(fk\))?',n)
        if not m:return
        who=owner(scope,n) or base.get(m[1])
        if not who:return
        variant={'summer':'夏日','winter':'冬日','new year':'新年','band':'乐队','prime':'临战','casual':'便装','qipao':'旗袍','pajama':'睡衣','bunny':'兔女郎','yukata':'浴衣','camp':'露营','sports':'运动'}.get(m[2],'')
        obj=m[3]
        things=[
          (c.AMMO,{'magazine':'弹匣','weapon magazine':'弹匣','catridge':'枪弹'}),
          (c.FOOD,{'ice cream':'冰淇淋','food box (food set fk)':'食盒','hot dog':'热狗','pie':'派','ladle':'汤勺','wok':'炒锅','choco mint':'薄荷巧克力','sweet potato':'烤红薯','skewer':'烤串','canteen':'水壶'}),
          (c.DAILY,{'chain':'锁链','stick':'棍子','wistle':'哨子','medicine':'药品','telescope':'望远镜','key':'钥匙','bell':'铃铛','match':'火柴','flag red':'红旗','water gun':'水枪'}),
          (c.BOOK,{'pen':'笔','leaflet fan':'宣传扇'}),
          (c.WEAR,{'name tag':'名牌','nametag':'名牌','horn (half)':'半截角','tail':'尾巴','glasses':'眼镜','necklace':'项链','earphone':'耳机'}),
          (c.VEH,{'drone':'无人机'}),(c.LIGHT,{'halo':'光环'}),
          (c.BAG,{'suitcase (half open)':'半开手提箱','suitcase (open)':'打开的手提箱','bag (right)':'右侧包','bag':'包'}),
          ('生活杂物/电子家电',{'remocon':'遥控器','microphone mike':'麦克风'}),
          (c.MODEL,{'robot dog':'机器狗','cat':'猫'}),
          (c.DECOR,{'penguin 1':'企鹅摆件1','penguin 2':'企鹅摆件2'})]
        prefix=who+'的'+variant
        for tag,d in things:
            if obj in d:return prefix+d[obj],tag,'角色与物件'
        if m2:=re.fullmatch(r'weapon bullet (\d+)',obj):return prefix+'子弹'+m2[1],c.AMMO,'角色与物件'
        if m2:=re.fullmatch(r'pocket (down )?([rlf])(?: (\d+))?',obj):
            return prefix+('下方' if m2[1] else '')+dict(r='右',l='左',f='前')[m2[2]]+'口袋'+(m2[3]or ''),c.WEAR,'角色与物件'
        if m2:=re.fullmatch(r'table piece (\d+)',obj):
            return prefix+'棋子'+m2[1],c.DAILY,'棋盘与棋子'
        if m2:=re.fullmatch(r'bird (\d+)',obj):return prefix+'小鸟'+m2[1],c.MODEL,'角色与物件'
    if p=='mod/blue archive' and cat=='eijineer/genshin impact':
        m=re.fullmatch(r'(ice flower|fire flower|sweet flower|graze lily|radish) (\d+) plant',n)
        if m:return {'ice flower':'冰雾花','fire flower':'烈焰花','sweet flower':'甜甜花','graze lily':'琉璃百合','radish':'白萝卜'}[m[1]]+m[2],'场景/自然植被','植物专名'
    if p=='mod/hateleite_pistol' and cat.startswith('hateleite_pistol/'):
        part={'fsight':'准星','rsight':'照门','zev rsight':'ZEV照门','sights':'瞄具','body':'枪身','frame':'手枪底把',
            'grip1':'握把1','grip2':'握把2','wooden grip':'木制握把','stock grip':'枪托握把',
            'tan frame':'沙色手枪底把','spring':'弹簧','lock lever':'锁定杆','lam':'激光指示模块'}.get(n)
        if part and f:
            model=t['file'].split()[0]
            if re.fullmatch('[a-zA-Z0-9.-]{2,12}',model):return model+part,c.AMMO,'手枪部件'
    if p=='mod/kitbash3d1' and cat=='kitbash/parisian' and f==n:
        if m:=re.fullmatch('parisian_(sm|md|lg)_([a-z])_grp',n):
            return '巴黎风'+dict(sm='小型',md='中型',lg='大型')[m[1]]+'建筑组'+m[2].upper(),c.WALL,'建筑组规格'
    if p.startswith('mod/ticklefist.sbbkitbash') and cat.startswith('ticklefist/sbb '):
        if re.match('sign[0-9]',n) and f.startswith('sign'):
            return '', '特效与辅助/文字漫画符号','室内标牌'
    if p=='mod/ticklefist.sbbkitbash20' and cat.startswith('ticklefist showa/'):
        if 'mall shop prop' in cat:
            if n.startswith('dish') or n.startswith('dinerfoods'):return '',c.FOOD,'餐厅成品与餐具'
            if n.startswith('dagasi'):return '',c.FOOD,'零食系列'
        if 'foundation canal' in cat and n.startswith('canal '):return '水渠构件'+n[6:].upper(),c.WALL,'水渠构件'
        if 'foundation decal' in cat and n.startswith('crosswalk '):return '人行横道标线',c.SIGN,'道路标线'
    if p=='mod/makotoyuki90.kk_kks_3ds_pack_1' and cat.startswith('mk90 3ds/[mk90]'):
        obj=n.removeprefix('[mk90]').strip()
        if 'walk' in cat and f.startswith('mk90_walk_'):
            surface=dict(forest='林地',grass='草地',hay='干草',mattress='床垫',mud='泥地',snow='雪地').get(obj)
            if surface and obj in f:return surface+'脚步声','特效与辅助/音效','步行音频文件名'
        if 'sword' in cat and (m:=re.fullmatch('sword (hit|miss) (\\d+)',obj)) and (m[1]+'_'+m[2]) in f:
            return ('剑击命中声' if m[1]=='hit' else '挥剑落空声')+m[2],'特效与辅助/音效','剑击音频文件名'
    if p=='mod/onmyoji' and cat=='onmyoji/items':
        if m:=re.fullmatch(r'(baizangzhu|guanhu|shimengmo|qingwaciqi|yuzhuanjinhuli)(\d*(?:\.\d+)?)',n):
            return dict(baizangzhu='白藏主',guanhu='管狐',shimengmo='食梦貘',qingwaciqi='青蛙瓷器',yuzhuanjinhuli='玉藻前狐狸')[m[1]]+m[2],c.MODEL,'式神与变体'
    if p=='mod/aaa.megamanxdivestageimports' and cat.endswith('/x4 air force'):
        if m:=re.fullmatch('x4 air force grid (\\d+)',n):return '空军关卡格栅'+m[1],c.WALL,'关卡部件'
        if n.endswith('ship upper wing'):return '飞船上翼',c.PART,'关卡部件'
        if n.endswith('laser cannon'):return '激光炮',c.GUN,'关卡武器'
