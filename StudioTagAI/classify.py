"""Offline, append-only tag paths. Classify the item, never its owner or neighbouring item."""
import re, json
from pathlib import Path
from functools import lru_cache
from collections import defaultdict

NEW=('场景/道路标识','场景/供电设施','生活杂物/乐器与配件','武器与载具/机甲','特效与辅助/动画控制','特效与辅助/贴花与标记')
SIGN,POWER,MUSIC,MECH,CONTROL,DECAL=NEW
LIGHT,SMOKE='特效与辅助/光效粒子','特效与辅助/烟雾液体'
AMMO,GUN,BLADE,SHIELD,VEH,PART=['武器与载具/'+k for k in ('武器配件与弹药','热兵器科幻','冷兵器','护具盾牌','载具交通','载具部件')]
WALL='场景/建筑结构'
FOOD,DECOR,BAG,TOOL,DAILY,BOOK=['生活杂物/'+k for k in ('饮食餐具','装饰摆件','箱包容器','工具','日用小物','书籍文具')]
WEAR='角色配饰/散落衣物配件'
MODEL='角色配饰/角色与生物模型'
NONE=('','','')

@lru_cache(maxsize=1)
def references():
    return json.loads(Path(__file__).with_name('lexicon.json').read_text('utf8'))

def stem(t):
    """Only strip proven cosmetic variants. Preserve semantic words and part identifiers."""
    import core,series
    if core.is_code(t['name']):return ''
    n=series.norm(t['name'])
    if re.search(r'\d[.]\d|^mod |^part |(?:^| )v?\d+[-a-z]+\d',n):return ''
    x=re.sub(r'(?:[ _-]+(?:red|green|blue|white|black|gray|left|right|[a-z]|\d{1,4}[a-z]?)| *\((?:fk|ik|left|right|\d{1,4})\))+$','',n)
    if len(x)<3 or x in ('item','model','prop','object','dummy','thing','sample','set','weapon','part','base','body','map','test','effect'):return ''
    return x if re.search('[a-z一-鿿ぁ-ヿ]',x) else ''

def cohorts(records):
    """Input snapshot of corroborated non-target records. One vote per distinct variant."""
    import series
    groups=defaultdict(lambda:defaultdict(set))
    for t,g in records:
        k=stem(t)
        if not k:continue
        try:key=(*series.scope(t),k)
        except ValueError:continue
        groups[key][series.norm(t['name'])].add(g)
    out={}
    for key,group in groups.items():
        unique=set.union(*group.values())
        if len(group)>=3 and len(unique)==1 and '' not in unique:
            out[key]=(next(iter(unique)),len(group))
    return out

def inherited(t,index=None):
    import series
    k=stem(t)
    if not k:return '',0
    p,c=series.scope(t)
    if index is not None:return index.get((p,c,k),('',0))
    return references()['families'].get(p,{}).get(c,{}).get(k,('',0))

def controller(n,f):
    m=re.fullmatch(r'mod (chair|animpayload|prop) (\d+)(?: \(([jp])_([a-z0-9_]+)\))?',n)
    if not m:return NONE
    expected={'chair':'chair','animpayload':'anim','prop':'char'}[m[1]]
    if f!='p_mod_'+expected+'_'+m[2]:return NONE
    if expected=='anim':return '动画载荷'+m[2],CONTROL,'动画资源编号'
    parts=dict(base='底座',arm='扶臂',wrist='腕部',ankle='踝部',calf='小腿',leg='腿部',foot='脚部',
               footrest='脚踏',rearhands='后手架',rearhand='后手架',mech='机械',root='根',lift='升降',uppertilt='上部倾斜',
               backrest='靠背',bolt='螺栓',target='目标',wand='杆',tip='尖端',adjust='调节',mountrot='安装座旋转',
               rot='旋转',omni='万向',open='打开',slide='滑动',slideud='上下滑动',extendz='Z轴伸缩',
               framerot='框架旋转',tankhide='罐体隐藏',head='头部',subhide='辅助隐藏',active='激活',hide='隐藏',
               suction='吸附',electrode='电极',sub='辅助',hyd='液压',unit='单元')
    if not m[4] or m[3]!=('j' if expected=='chair' else 'p'):return NONE
    word=''
    for x in m[4].split('_'):
        if x in ('l','r','m'):word={'l':'左','r':'右','m':'中'}[x]+word
        elif x.isdigit():word+=x
        elif x in parts:word+=parts[x]
        elif re.fullmatch('slide[xyz]1?',x):word+=x[5].upper()+'轴滑动'+x[6:]
        elif re.fullmatch('(hyd|unit|rot|sub)[0-9][ab]?',x):word+=parts[re.match('[a-z]+',x)[0]]+re.search('[0-9].*',x)[0].upper()
        elif re.fullmatch('var[0-9](sub[12]?)?',x):word+='变体'+x[3:].replace('sub','辅助')
        else:return NONE
    return ('座椅' if expected=='chair' else '')+word+'节点',CONTROL,'资源与控制节点'

def effect(n):
    # Parse the entire variant, including letter, version, geometry and palette.
    m=re.fullmatch(r'([a-z ]+?) (\d+(?:\.\d+)?[a-z]?)(?: ([a-z ]+))?(?: \(([^()]+)\))?',n)
    if not m:return ''
    names={'impact hit':'命中冲击','scratch hit':'抓痕命中','sword slash hit':'剑斩命中','flash hit impact':'命中闪光','aura sparks':'光环火花',
        'sword slash anime':'动漫剑斩','sword slash combo':'连击剑斩','sword slash':'剑斩','sword impact':'剑击',
        'elemental projectile noise':'元素弹噪波','projectile particle':'弹道粒子','elemental area radius spin':'元素范围旋转',
        'realist rock particle':'写实岩石粒子','distorted line noise trails particle effect':'扭曲线条噪波拖尾','line noise trails particle effect':'线条噪波拖尾',
        'thunder discharge line noise particle effect':'雷电噪波线','magic impact':'魔法冲击','dust noise particle effect':'尘埃噪波粒子','aura charge':'光环蓄力',
        'spell circle aura':'法阵光环','map environment':'环境特效','glowing orb':'发光球','digital rain':'数字雨','magic circle':'魔法阵',
        'impact noise bullet effect':'噪波弹命中','toon impact':'卡通冲击','target marker ping':'目标标记提示','realistc explosion':'写实爆炸',
        'burning flame particle effect':'燃烧火焰粒子','burning flame dust noise particle effect':'火焰尘埃噪波','explosion effect':'爆炸特效',
        'firebolt animated effect':'火球动画','lightning charge animated effect':'闪电蓄力','shockwave animated':'冲击波动画','eletric discharge effect':'放电特效'}
    atoms=dict(blue='蓝色',pink='粉色',green='绿色',dark='暗',red='红色',white='白色',orange='橙色',yellow='黄色',purple='紫色',light='光',brown='棕色',black='黑色',
        fire='火',earth='土',water='水',storm='风暴',poison='毒',life='生命',darkness='暗影',shadow='暗影',spark='火花',sparks='火花',ice='冰',frost='冰霜',modular='模块',lightning='雷电',magic='魔法',
        default='默认',normal='标准',large='大范围',spread='扩散',concentrated='集中',small='小型',medium='中型',big='大型',delay='延迟',slow='慢速',
        linear='线性',sphere='球形',hemisphere='半球',circle='圆环',edge='边缘',triangle='三角',enchantment='结界',box='方盒',ground='地面',aura='光环',
        wave='波',waves='波',zero='零',gravity='重力',trail='拖尾',point='点',drag='拖动',pierce='穿透',orb='光球',orbs='光球',fireworks='烟花',bullet='子弹',barrage='弹幕',
        leaf='树叶',fall='飘落',snow='雪',wind='风',high='高',low='低',rain='雨',ray='光线',sun='阳光',blood='血液',splash='飞溅',cube='立方体',starshot='星弹')
    def tr(seq):
        result=''
        for token in seq:
            if re.fullmatch(r'[a-z]|\d+[a-z]?',token):result+=token.upper()
            elif token in atoms:result+=atoms[token]
            else:return None
        return result
    for base in sorted(names,key=len,reverse=True):
        if m[1]!=base and not m[1].startswith(base+' '):continue
        variant=tr((m[1][len(base):]+' '+(m[3] or '')).split())
        extra=tr((m[4] or '').split())
        if variant is None or extra is None:return ''
        word=names[base]+variant+m[2]+('（'+extra+'）' if extra else '')
        return word if len(word)<=24 else ''
    return ''

def lookup(t,key):
    import series
    p,c=key
    n=series.norm(t['name'])
    import modrules
    found=modrules.match(t,key,n)
    if found:return found
    if p=='mod/com.itemlink.restraint.chair3' and c=='/':return controller(n,t.get('file','').casefold())
    if p in ('mod/custom vfx','mod/casual vfx') and re.fullmatch('eijineer/'+re.escape(p[4:])+r'(?: \d+(?:\.\d+)?)?',c):
        liquid=re.search(r'\b(smoke|water rain|poison gas|water tornado|blood splash|water splash|map environment [\d.]+ \(rain)\b',n)
        return effect(n),SMOKE if liquid else LIGHT,'特效介质'
    if p.startswith('mod/conq.biomass.') and c=='conq/biomass':
        if m:=re.fullmatch(r'biomass slime (hanging )?(\d+)',n):return ('垂挂' if m[1] else '')+'生物质黏液'+m[2],SMOKE,'生物质形态'
        if m:=re.fullmatch(r'alien (egg closed|egg open|tendrils short|tendrils long) (\d+)( sideways)?( webbed)? ?([ab])?',n):
            part={'egg closed':'闭合外星虫卵','egg open':'开裂外星虫卵','tendrils short':'外星短触须','tendrils long':'外星长触须'}[m[1]]
            return ('横放' if m[3] else '')+('结网' if m[4] else '')+part+m[2]+(m[5] or '').upper(),MODEL,'生物质形态'
    if p=='mod/gg.battletechmechs' and c=='battletech/mechs' and (m:=re.fullmatch(r'.+ ([a-z]{2,5}\d*-[0-9a-z-]+)',n)):
        return m[1].upper()+'机甲',MECH,'机甲型号'
    if p=='mod/alex6677.pwplanes' and c=='aircrafts/project wingman':
        for end,word in [('landing gears','起落架'),('left canard','左鸭翼'),('right canard','右鸭翼')]:
            if n.endswith(' '+end):return t['name'][:-len(end)].strip().replace('/','／')+word,PART,'飞机部件'
        if re.fullmatch(r'(?:f/[cdes]-\d+|sk\.\d+u?|acg-01 chimera)',n):return t['name'].replace('/','／')+'战机',VEH,'飞机型号'
    if p=='mod/mhw-weapons-beta' and c=='zetastuff/mhw weapons beta':
        for token,w,g in [('quiver','箭袋',AMMO),('shield','盾牌',SHIELD),('sheath','刀鞘',AMMO)]:
            if '['+token+']' in n:return w,g,'武器部件'
        if n.endswith('(gunlance)'):return '铳枪',BLADE,'武器类型'
    if p=='mod/street props japan' and c=='ticklefist showa/signs':
        meanings={'wind currents':'注意横风','left double bend':'左向反向弯路','right double bend':'右向反向弯路',
            'road branch left':'左侧岔路','road branch right':'右侧岔路','no motorcycles or mopeds':'禁止摩托车与轻便摩托通行',
            'right bend':'右弯','left bend':'左弯','bicycles only':'自行车专用','turn right':'向右转','road entry left':'左侧汇入',
            'minimum speed limit 30 kmh':'最低限速30公里每小时','road closed to vehicles':'禁止车辆通行','no vehicles wider than 2poitnt5 metres':'限宽2.5米',
            'zig zag road':'连续弯路','traffic lights ahead':'前方信号灯','no parking':'禁止停车','left turn':'左转','right turn':'右转',
            'no stopping':'禁止临时停车','stopping permitted':'允许临时停车','no pedestrian crossing':'禁止行人横穿',
            'straight ahead or right turn permitted':'直行或右转','buses etc. only':'公交等车辆专用','center line':'道路中心线',
            'beware of animals':'注意动物','road closed to all':'禁止通行','other dangers':'注意危险',
            'no vehicles weighing over 5point5 tonnes':'限重5.5吨','sound horn':'鸣笛','traffic as shown':'按图示通行'}
        if m:=re.fullmatch(r'follow (?:the )?directions(\d+)',n):return '指定方向行驶标志'+m[1],SIGN,'道路标志'
        return (meanings[n]+'标志' if n in meanings else ''),SIGN,'道路标志'
    if p=='mod/conq.traffic.trafficstuff1' and c=='conq/traffic' and n.startswith('traffic sign '):
        z={'cyclists crossing ahead':'前方自行车横穿','cyclists':'注意骑车人','strong winds':'注意大风','speed limit 45':'限速45'}.get(n.split(' - ')[-1])
        return (z+'标志' if z else ''),SIGN,'道路标志'
    if p=='mod/conq.fireworks.fireworksset1' and c=='conq/fireworks' and (m:=re.fullmatch(r'rockets explosive (\d*[ab] r\d+)',n)):
        return '火箭烟花'+m[1].upper(),LIGHT,'烟花编号'
    if p=='mod/ticklefist.sbbkitbash20' and c=='ticklefist showa/mall shop prop':
        if m:=re.fullmatch(r'(dagasi|icecandy)(\d+[ab]?)',n):
            return ('日式零食' if m[1]=='dagasi' else '冰棍')+m[2].upper(),FOOD,'店铺食品'
    if p.startswith('mod/conq.foods.') and c=='conq/foods' and (m:=re.fullmatch(r'chocolate (\d+)',n)):
        return '巧克力'+m[1],FOOD,'成品食品'
    if p=='mod/aaa.megamanxdivestageimports' and c.startswith('megaman x dive stage parts imports/'):
        for base,area in [('x1 highway','高速公路'),('x3 power plant','发电厂'),('x4 air force','空军基地'),('x4 cyber space','网络空间'),('zx amusement park','游乐园'),('zx summer amusement park','夏日游乐园'),('x5 ride chaser','赛车关卡'),('halloween stage','万圣节关卡')]:
            if not n.startswith(base+' '):continue
            rest=n[len(base)+1:]
            if m:=re.fullmatch(r'(wall|pillar|ceiling|building|grid|viaduct|background) (\d+|[a-z])',rest):
                part={'wall':'墙体','pillar':'柱子','ceiling':'天花板','building':'建筑','grid':'格栅','viaduct':'高架桥','background':'背景'}[m[1]]
                return area+('网格块' if m[1]=='grid' else part)+m[2].upper(),('场景/舞台布景' if m[1]=='background' else WALL),'关卡系列'
            if m:=re.fullmatch(r'(floor|track) (\d+) (ship|slope|broken slope|flat|flat connector|no cables slope|flat with connector|pillar connection)',rest):
                kind={'ship':'舰船甲板','slope':'斜坡','broken slope':'破损斜坡','flat':'平直段','flat connector':'平直连接段','no cables slope':'无缆斜坡','flat with connector':'带接头平直段','pillar connection':'立柱连接处'}[m[3]]
                return area+('轨道' if m[1]=='track' else '')+kind+m[2],WALL,'关卡系列'
            if m:=re.fullmatch(r'other water slide ([a-z])',rest):return area+'水滑梯'+m[1].upper(),WALL,'关卡系列'
    if p=='mod/honkai3' and c.startswith('honkai 3rd/'):
        if c.endswith('/cannon') and re.fullmatch(r'mig-\d+( mk ii)?',n):return t['name']+'加农炮',GUN,'系列型号'
        if c.endswith(('/kodachi','/tachi','/claymore','/scythe')):return '',BLADE,'武器目录'
        if c.endswith(('/cannon','/pistol')):return '',GUN,'武器目录'
    if p=='mod/ticklefist.sbbkitbash24' and c=='ticklefist showa/power lines':
        m=re.fullmatch(r'([a-z_]+)-(\d+[a-z]?)',n)
        if m:
            word={'beam':'电杆横担','wire_connector':'电线连接器','pole':'电杆','base':'电杆底座'}.get(m[1])
            return (word+m[2].upper() if word else ''),POWER,'电力组件'
    if p=='mod/conq.forensics.forensicsset1' and c=='conq/forensics':
        m=re.fullmatch(r'chalk(?: (shape|leg|head|foot|arm|upper body|heart|tongue))? (\d+)',n)
        if m:
            body={None:'标记','shape':'轮廓','leg':'腿部轮廓','head':'头部轮廓','foot':'脚印','arm':'手臂轮廓','upper body':'上身轮廓','heart':'心形','tongue':'舌形'}[m[1]]
            return '现场粉笔'+body+m[2],DECAL,'现场标记'
        if m:=re.fullmatch('(forensic checker|evidence marker) ([0-9]+)',n):
            return ('取证校准标记' if m[1]=='forensic checker' else '物证标记牌')+m[2],TOOL,'取证工具'
    if p.startswith('mod/conq.decoration.') and c=='conq/decoration':
        if m:=re.fullmatch(r'ai artwork \(the (darkest hell|dance of the necromancer) (\d+)\)',n):
            return '画作《'+('至暗地狱' if m[1]=='darkest hell' else '死灵法师之舞')+m[2]+'》',DECOR,'画作标题'
        if m:=re.fullmatch('framed picture (\\d+) (\\d+)to(\\d+)',n):return f'装框画{m[1]}（{m[2]}:{m[3]}）',DECOR,'画幅比例'
        if m:=re.fullmatch('artwork (\\d+)',n):return '画作'+m[1],DECOR,'画作编号'
        if m:=re.fullmatch('hanger (\\d+) with (dress|bra|top|maid dress|thong|nightgown) (\\d+)',n):
            return '挂在衣架上的'+{'dress':'连衣裙','bra':'文胸','top':'上衣','maid dress':'女仆裙','thong':'丁字裤','nightgown':'睡裙'}[m[2]]+m[3],WEAR,'服装陈列'
    if p=='mod/ticklefist.sbbkitbash4' and c=='ticklefist/sbb building kb':
        if m:=re.fullmatch(r'building(\d+) (wall)?(\d+)',n):
            return '建筑'+m[1]+('墙体' if m[2] else '组件')+m[3],WALL,'建筑构件'
    if p=='mod/m2m.christmasstuff' and c=='m2m/christmas stuff':
        if m:=re.fullmatch(r'wood deer (\d+) (black|silver|dark brown|brown|gold|copper)',n):
            color={'black':'黑色','silver':'银色','brown':'棕色','dark brown':'深棕色','gold':'金色','copper':'铜色'}[m[2]]
            return color+'木鹿摆件'+m[1],DECOR,'节庆摆件'
        if m:=re.fullmatch(r'present boxes (\d+[a-z]?)',n):return '圣诞礼盒组'+m[1].upper(),BAG,'礼盒系列'
    if p=='mod/cyberpunk' and c=='ddqaq/items' and n.startswith('quadra'):
        part={'inside':'内饰','bonnet':'引擎盖','doorleft':'左车门','doorright':'右车门','tyre':'轮胎','light':'车灯','body':'车身'}.get(n[6:])
        if part:return 'Quadra'+part,PART,'车型与部件'
    if p=='mod/ww_neuroi' and c=='world witches/neuroi':
        if m:=re.fullmatch(r'neuroi ((?:x|nr)-\d+)',n):return 'Neuroi '+m[1].upper()+'模型',MODEL,'保留原文型号'
        if m:=re.fullmatch(r'neuroi (octahedron|dodecahedron|sphere|scout|plane|x-10) drone(?: ([a-z]))?',n):
            kind={'octahedron':'八面体','dodecahedron':'十二面体','sphere':'球形','scout':'侦察','plane':'飞机型','x-10':'X-10'}[m[1]]
            return 'Neuroi '+kind+'无人机'+(m[2] or '').upper(),VEH,'无人机变体'
    if p=='mod/hypermegapack' and c=='neptunia/peashy' and (m:=re.fullmatch(r'(box glove|star gloves|hand puppet)(?: (\d+))? ([lr])',n)):
        return ('左' if m[3]=='l' else '右')+{'box glove':'拳套','star gloves':'星形手套','hand puppet':'手偶'}[m[1]]+(m[2] or ''),WEAR,'左右变体'
    if p=='mod/mordhau.weapon.studio' and c=='mordhau weapons/targe shield' and (m:=re.fullmatch(r'hand-pavise shield\(pattern (\d+)\)',n)):
        return '手持大盾（图案'+m[1]+'）',SHIELD,'护具花纹'
    if p=='mod/[shinrou]aerial' and c=='weapons/aerial':
        part={'datuil':'左大腿','datuir':'右大腿','zhuti':'主体','jianjia':'肩甲','jianjiachajian':'肩甲插件','weiyi':'尾翼','hujiao':'足部护甲','xiaotui':'小腿','hushou':'护手','jiaozhang':'脚掌','beibao':'背包','xiaobi':'小臂'}.get(n.removeprefix('aerial_'))
        if part:return 'Aerial机甲'+part,(MECH if part=='主体' else PART),'机甲部件'
    if p=='mod/raiden shogun - boss studio acc' and c=='shibal/raiden shogun - boss':
        if m:=re.fullmatch(r'raiden shogun - boss (small arm|big arm|floor hand) ([lr])(\d+| ring)?',n):
            part={'small arm':'小型手臂','big arm':'巨臂','floor hand':'地面手掌'}[m[1]]
            return '雷电将军'+('左侧' if m[2]=='l' else '右侧')+part+(m[3] or '').replace(' ring','环'),MODEL,'角色部件'
        if n.endswith(' big sword'):return '雷电将军巨剑',BLADE,'角色武器'
    if p=='mod/bronya - herrscher of truth studio acc' and c=='shibal/kiana hof - weapons' and n.startswith('kiana - hot '):
        part={'sword_a':('剑A',BLADE),'sword_b':('剑B',BLADE),'wing_r':('右翼',WEAR),'gun':('枪械',GUN)}.get(n.removeprefix('kiana - hot '))
        if part:return '琪亚娜的'+part[0],part[1],'来源专名冲突'
    if p.startswith('mod/dham.gunsmith') and c.startswith('dham gunsmith project/'):
        if m:=re.fullmatch(r"(.+?) (ironsight rear|magnifier 'high'|magnifier 'low'|stock|flashlight)(?: (fde|blk|od))?",n):
            part={'ironsight rear':'后照门',"magnifier 'high'":'高位增倍镜',"magnifier 'low'":'低位增倍镜','stock':'枪托','flashlight':'枪灯'}[m[2]]
            return t['name'][:len(m[1])]+part+(' '+m[3].upper() if m[3] else ''),AMMO,'枪械部件'
        if 'attachments' in c:return '',AMMO,'枪械配件目录'
    if p.startswith('mod/conq.') and c.startswith('conq/'):
        if c=='conq/sport':
            if m:=re.fullmatch(r'field (single t|double t|single corner) (\d+)',n):
                return {'single t':'单T形','double t':'双T形','single corner':'转角'}[m[1]]+'场地标线'+m[2],DECAL,'场地标线'
            if m:=re.fullmatch(r'dumbbell (\d+)kg weight (\d+)',n):return m[1]+'公斤哑铃片'+m[2],'生活杂物/健身器材','运动器材'
        if c=='conq/party games' and (m:=re.fullmatch(r'conqnopoly (\d+)q',n)):
            return 'Conqnopoly游戏钞票'+m[1]+'Q',DAILY,'桌游配件'
        if c=='conq/plants' and (m:=re.fullmatch(r'plant pot (\d+[a-z]?)',n)):return '花盆'+m[1].upper(),DECOR,'园艺系列'
        if c=='conq/minerals' and (m:=re.fullmatch(r'crystal (\d+) (green|blue|purple) (\d+) static',n)):
            return {'green':'绿色','blue':'蓝色','purple':'紫色'}[m[2]]+'水晶'+m[1]+'-'+m[3]+'（静态）','场景/地形天空水体','矿物系列'
    exact=references()['objects'].get(p,{}).get(c,{}).get(n)
    return tuple(exact) if exact else NONE
