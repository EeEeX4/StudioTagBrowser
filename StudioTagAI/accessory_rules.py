"""Accessory attachment defaults and semantic name rules shared by local classification runs."""
import re,unicodedata
SLOTS=dict(head='头部装饰',hair='发饰',face='面部装饰',neck='颈饰',body='躯干与背饰',waist='腰饰',arm='手臂与腕饰',hand='手部与手持',leg='腿部与足饰',kokan='胯部装饰')
RULES=[
('发饰',r'hair[\W_]*(?:pin|band|clips?|ornament|ring|ribbon|acc|bow|tie|decor|braidpin|pieceacc)|髪飾|ヘアピン|髪留|发饰|发卡|发夹|发箍|ヘアバンド|カチューシャ|发带|髪紐|かんざし|hairpin|scrunchie|barrette'),
('眼镜与眼罩',r'glasses|goggles?|eyewear|eyepatch|eye.?mask|monocle|blindfold|眼鏡|眼镜|眼罩|眼帯|メガネ|めがね|ゴーグル|グラス'),
('耳饰',r'ear.?rings?|ear.?stud|ear.?cuff|イヤリング|耳飾|耳环|耳坠|耳钉|耳饰|耳環|耳ピアス'),
('耳机与通讯',r'head.?sets?|head.?phones?|ear.?phones?|earbud|microphone|ヘッドホン|イヤホン|耳机|耳機|麦克风'),
('帽子与头盔',r'(?<![a-z])(?:hat|cap|hood)s?(?![a-z])|helmet|beret|beanie|tiara|crown|top.?hat|キャップ|ハット|帽|王冠|兜|ヘルメット|ティアラ'),
('角与兽耳',r'horns?|kemomimi|nekomimi|(?:cat|animal|bunny|fox|wolf|elf|dog|rabbit).?ears?|antenna|獣耳|猫耳|ネコミミ|ウサ耳|うさ耳|ケモ耳|兽耳|兔耳|狐耳|触角|ツノ|牛角|竜角|恶魔角'),
('光环',r'halo\b|光环|光輪|天使の輪|ヘイロー'),
('发型与发片',r'hair|髪|ヘア|ウィッグ|ポニテ|ポニー|ツインテ|前发|后发|头发|呆毛|发型|发片|辫子|ponytail|twintail|bangs\b|braid|ahoge|サイドテール|おさげ'),
('面罩与口罩',r'mask|マスク|仮面|口罩|面具|面罩'),
('颈饰',r'necklace|collar|scarf|choker|neck.?tie|bow.?tie|pendant|マフラー|首輪|ネックレス|チョーカー|ネクタイ|项圈|项链|围巾|领带|领结|首飾'),
('翅膀',r'(?<![a-z])wings?(?![a-z])|翼|翅膀|ウィング|ウイング|羽根'),
('尾巴',r'(?<![a-z])tails?(?![a-z])|しっぽ|尻尾|シッポ|尾巴|狐尾|猫尾'),
('背包与提包',r'back.?pack|satchel|purse|handbag|(?:^|[^a-z])bag\b|リュック|バッグ|鞄|背包|挎包|手提包'),
('披风与围披',r'cape|cloak|mantle|マント|披风|披肩|斗篷'),
('腰饰',r'belt|waist|holster|腰|ベルト'),
('手臂与腕饰',r'bracelet|bangle|wrist|sleeve|armband|armlet|腕|袖|手环|手镯|ブレスレット'),
('手套与指饰',r'gloves?|mittens?|finger|nails?|手套|手袋|指輪|戒指|ネイル'),
('鞋靴',r'boots?|shoes?|heels?|sandal|靴|鞋|ブーツ'),
('腿部与足饰',r'garter|stocking|leggings?|ankle|knee|thigh|socks?|leg.?acc|脚|足首|腿|袜|ソックス'),
('服装部件',r'skirt|dress\b|jacket|swimsuit|bikini|panties|shorts|pants|スカート|衣装|内衣|裙|裤|水着'),
('盔甲与机械部件',r'armor|armour|shield|mecha|pauldron|gauntlet|装甲|アーマー|鎧|护甲|护盾'),
('手持装备',r'weapon|sword|rifle|pistol|blade|spear|staff\b|katana|hammer|shield|gun\b|dagger|saber|剣|武器|刀|銃|剑|枪|斧|弓|杖'),
('躯干与背饰',r'back.?acc|torso|body.?acc|胸|背饰|背部'),
('面部装饰',r'eyelash|eyebrow|beard|mustache|moustache|tears|髭|眉毛|まつげ|胡须|面纹'),
('装饰与特效',r'particle|aura\b|magic.?circle|エフェクト|光效|粒子|特效|魔法阵'),
('身体部件',r'genital|penis|dick\b|vagina|nipple|乳首|乳头|阴茎|性器'),
]
TYPES=list(dict.fromkeys([*SLOTS.values(),*(t for t,_ in RULES),'其他穿戴件']))
PATHS=['配饰/'+t for t in TYPES]
PATTERNS=[(t,re.compile(p,re.I))for t,p in RULES]
def classify(x):
    slot=x['category'].rsplit('/',1)[-1].removeprefix('ao_')
    default=SLOTS.get(slot,'其他穿戴件')
    def matches(text):
        s=unicodedata.normalize('NFKC',text)
        s=re.sub(r'(?<=[a-z])(?=[A-Z])',' ',s).replace('_',' ')
        return [t for t,pat in PATTERNS if pat.search(s)]
    hits=matches(x['name'])
    raw=matches(x['file'])
    if '发饰'in hits and '发型与发片'in hits:hits.remove('发型与发片')
    if '发饰'in raw and '发型与发片'in raw:raw.remove('发型与发片')
    if re.search(r'(?i)(?:^|[ _])chair(?:$|[ _])',x['name']):return slot,TYPES.index('其他穿戴件'),'多义'
    pick=(hits or raw or [default])[0]
    issue='多义' if len(set(hits+raw))>1 else '仅挂点' if not hits and not raw else '资源名' if not hits else ''
    return slot,TYPES.index(pick),issue


def candidate(item):
    slot,index,issue=classify(item)
    value=dict(aliases=[],keywords=[],tags=[PATHS[index]],reason='原生挂点 '+slot+' · '+(issue or '名称明确'))
    return ('uncertain' if issue else 'pending'),value,'配饰 · 本地规则'

def batch(store,params):
    import json,incremental as inc
    ids=list(dict.fromkeys(params.get('ids',[])))
    if not ids:ids=store.query(dict(params,filter='accessories',limit=5000),ids=True)
    if not 1<=len(ids)<=5000:raise ValueError('每批处理 1–5000 件配饰')
    with store.db() as db:
        db.execute('begin immediate')
        if db.execute('select 1 from queue').fetchone():raise ValueError('请先处理队列')
        eligible=dict(db.execute('select i.id,i.data from items i join intake d using(id) left join review r using(id) left join applied a using(id) where i.active=1 and '+inc.SCOPES['accessories']))
        for uid in ids:
            item=json.loads(eligible.get(uid,'{}'))
            if not item or not inc.accessory(item):raise ValueError('配饰增量已变更，请刷新')
            state,val,src=candidate(item)
            store.validate(val,item['name'])
            store.put(db,uid,state,val,src)
    return dict(total=len(ids))
