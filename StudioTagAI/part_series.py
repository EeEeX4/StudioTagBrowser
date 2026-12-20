"""Offline, one-hop family evidence. Never use the current review batch as seeds."""
import re
from collections import defaultdict
import series

# Validate scope and role together. An item at the same path may belong to a different mod.
RULES=[
 ('cz_add_camera_4k_60fov|cz_more_cameras_fov',r'\[cz\]/more camera [23]',r'.*fov\d+ monitor(?: ch\d+)?',13,'显示设备，保留比例、视场和通道'),
 ('harvexarc.studioeffects',r'.*/screen&cam',r'ch\d+-camera \d+°',24,'辅助相机节点，保留通道和角度'),
 ('m2m.valentinepack',r'm2m/valentinepack',r'chocolate (?:[23]|block [12] (?:breakable|separatable))',11,'成品巧克力，区分可掰和可分离'),
 ('m2m.newyearitems',r'm2m/newyearset',r'(?:kubire usu|mortar|rabbit pestle) - mochitsuki set',46,'捣年糕套装，臼与杵是不同工具'),
 ('bgzr06',r'.*/ships',r'.*cockpit.*|ang in (?:door a|shutter)',49,'飞船独立部件，保留机型'),
 ('dham.battlfieldprops',r'bfv props/battlefield',r'metro wall.*',0,'地铁站墙体，保留宽度和门洞'),
 ('makotoyuki90.kk_kks_3ds_pack_1',r'.*/\[mk90\](?:crowd|rain) 1',r'.*',52,'环境声，文件无可视主体'),
 ('makotoyuki90.kk_kks_3ds_pack_1',r'.*/\[mk90\]walk 1',r'.*',50,'行走音效，地名冲突勿猜'),
 ('xukmi.shaders.fx',r'xukmi/blur',r'blurred quad .*',24,'模糊辅助面片，保留算法和品质'),
 ('xukmi.shaders.fx|rikkibalboa.projectors|com.joan6694.projectors',r'.*/(?:projectors|effects \(edit in me\))',r'.*projector.*',24,'场景投影辅助，保留混合方式，非实体机器'),
 ('78srgi9u98emh.roboticarm|78srgi9u98emh.roboticarmvol2',r'pineapple/roboticarm',r'ik_simplearm_.*',46,'可调机械臂工具，关节数与文件冲突，只用原名区分版本'),
 ('street props japan',r'.*/neon signs',r'hostclub|pachinko|scaffolding_signs.*',23,'店铺发光招牌，非建筑和路标'),
 ('custom vfx',r'eijineer/custom vfx.*',r'(?:lightning bullet|projectile particle|spell darkness|cut ).*',21,'粒子效果，非实体弹药'),
 ('custom vfx',r'eijineer/custom vfx.*',r'water rain drops.*',22,'水滴效果'),
 ('blue archive',r'eijineer/blue archive',r'.*weapon bullet \d+',48,'武器配套弹药，非整枪'),
]
def role(item):
    pack,cat=series.scope(item)
    n=series.norm(item['name'])
    for mods,path,pattern,k,reason in RULES:
        if pack[4:] in mods.split('|') and re.fullmatch(path,cat) and re.fullmatch(pattern,n):
            return k,reason
    return None
def family_key(item):
    pack,cat=series.scope(item)
    x=series.norm(item['name'])
    # Preserve the part noun. Never reduce a code, model number or bare prefix to a series.
    x=re.sub(r'\b(?:left|right)\b','',x)
    x=re.sub(r'[\s_-]+(?:\d+(?:[.]\d+)?[a-z]?|[a-z])$','',x)
    x=' '.join(x.split())
    if len(x)<4 or not re.search(r'(?:[a-z]{3,}[ _-][a-z]{3,}|[\u4e00-\u9fff]{3}|(?:sword|monitor|door|wheel|wall|screen|bullet|magazine|cockpit|pistol|sight|grip|stock|plush|smoke|shelf|chair|tree|plant|window)$)',x):
        return None
    return pack,cat,x
def index(rows,excluded):
    out=defaultdict(dict)
    for uid,(item,v,state,*_) in rows.items():
        if uid in excluded or state not in ('pending','approved','applied'):continue
        key=family_key(item)
        if not key:continue
        ref=(item.get('bundle','').lower(),item.get('file','').lower())
        tags=tuple(v.get('tags',[]))
        if not ref[1] or not tags:continue
        out[key].setdefault(ref,set()).add(tags[0])
    return out
def suggest(item,idx,main):
    key=family_key(item)
    other=(item.get('bundle','').lower(),item.get('file','').lower())
    labels=[tag for ref,values in idx.get(key,{}).items() if ref!=other for tag in values]
    if len(labels)<2 or len(set(labels))!=1 or labels[0].startswith('H道具/'):return
    for k,tag in main.items():
        if tag==labels[0]:return k,len(labels)
