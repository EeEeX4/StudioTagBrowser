"""Read-only rules for a second review. Return a category hint or a hold reason.
Callers pass their category table so no database or Studio session is opened.
"""
import re
def direct(name,cat):
    n=name.lower()
    c=cat.lower()
    if 'gunlance' in n and 'mhw' in c:return 17
    if 'ar stocks' in c or 'attachments_mag' in c or 'gunsmith' in c:return 48
    if re.search('firearms|weapons of 2142|/arma|/pistols|/lmg|/rifle|/smg|weapons \\(alt skins',c):
        if re.search(r'\b(bolt|magazine|receiver|barrel|handle|muzzle|scope|grip|silencer|stock|buffer|spring|mag)\b',n):return 48
        if 'knife' in n:return 17
        if re.search(r'rifle|pistol|shotgun|carbine|machine gun|mg-151|solothurn',n):return 18
    if 'blue archive' in c:
        if 'weapon bullet' in n:return 48
        if 'microphone' in n:return 55
        if 'drink bottle' in n:return 11
        if 'beach chair' in n or 'table ' in n:return 5
        if 'accessory' in n or 'hand tie' in n:return 26
    if 'airborne fortress' in c or 'azurlane' in c or 'macross' in c or 'r-type' in c or 'azur lane' in c:
        if re.search(r'\b(cockpit|bridge|turret|boatmouth|hub|hall|rail|cradle)\d*',n):return 49
        if re.search(r'^(vf-|yf-|sdf-|meltran ship|zentran ship|sf-3a|armd-|megaroad)',n):return 20
    if 'power lines' in c and re.search(r'cable|power|transformer|pole',n):return 54
    if any(k in c for k in ('/roads','/road parts')) and re.search('joint|road [a-z]',n):return 0
    if 'holoen' in n and 'smol' in c:return 28
    if 'smtv' in c and not re.search('staff|spear',n):return 28
    if 'cookies & candies' in c:return 11
    if 'mordhau weapons' in c:return 17
    if re.search('soulworker/weapon|honkai 3rd/(kodachi|tachi|claymore)',c) and not 'umbrella' in n:return 17
    if 'world witches/neuroi' in c:return 56
    if 'shower hose' in n and 'pbs weapons' in c:return 18
    return -1

def risk(t,v,n,main,word,primary):
    name=t['name'].lower()
    cat=t['category'].lower()
    old,w=word(v),word(n)
    g=primary(n)
    if g==main[25] and ('piercing' in name or '耳环' in w):return '穿戴配件误作手持'
    if 'tank_' in name and 'kitbash' in cat and g==main[15]:return '场景储罐与容器混淆'
    if 'smol' in cat and 'copter' in name:return '角色造型和载具需区分'
    if 'joycon' in name and '腕带' not in w:return '需区分手柄和腕带'
    if 'weapon bullet' in name and re.search('步枪|手枪',w) and 'rifle' not in name:return '弹药武器归属待查'
    if 'fgoac-shuten' in cat and re.search('修登|修坦',w):return '酒吞童子专名不一致'
    if w!=old:
        extra=set(re.findall('[金银红蓝粉黑白灰绿紫]色',w))-set(re.findall('[金银红蓝粉黑白灰绿紫]色',old))
        if extra and not re.search('gold|silver|red|blue|pink|black|white|gray|green|purple',name) and primary(v)!=g and primary(v) and g!=main[56]:return '颜色与主类同时改动'
        if '火箭' in w and '发射' in old and 'rocket' not in name and '火箭' not in old:return '发射器类型无法核实'
        if re.search(r'左|右',w) and re.search('左|右',old) and ('左' in w)!=('左' in old):return '侧别冲突'
    return ''

def separate_citation(row):
    """Only optional trailing citation fields may be absent. Never infer a citation."""
    if not isinstance(row,list) or len(row) not in (7,8,9):
        raise ValueError('Expected seven fields and optional citation')
    if len(row)==9 and type(row[8]) is str and str(row[7]).isdigit():
        return int(row[7]),row[8]
    return 0,''
