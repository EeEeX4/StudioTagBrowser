import json
import re
import sys
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

WHITELIST = {
    "场景/建筑结构", "场景/整景房间", "场景/自然植被", "场景/地形天空水体", "场景/舞台布景",
    "家具/桌椅沙发", "家具/床榻", "家具/柜架", "家具/灯具", "家具/厨卫设施", "家具/布艺地毯",
    "生活杂物/饮食餐具", "生活杂物/装饰摆件", "生活杂物/电子家电", "生活杂物/书籍文具", "生活杂物/箱包容器", "生活杂物/日用小物",
    "武器与载具/冷兵器", "武器与载具/热兵器科幻", "武器与载具/护具盾牌", "武器与载具/载具交通",
    "特效与辅助/光效粒子", "特效与辅助/烟雾液体", "特效与辅助/文字漫画符号", "特效与辅助/几何与构图辅助",
    "角色配饰/手持小物", "角色配饰/散落衣物配件", "角色配饰/姿势与参考", "角色配饰/角色与生物模型",
    "H道具/情趣玩具", "H道具/束缚拘束", "H道具/互动器械", "H道具/体液与分泌物", "H道具/身体部位模型",
    "风格/现代", "风格/日式和风", "风格/欧式古典", "风格/中式", "风格/科幻赛博", "风格/奇幻中世纪",
    "主题/校园", "主题/居家", "主题/商业街景", "主题/医疗", "主题/野外自然",
    "管理/待确认",
}


def main():
    raw_path = Path(sys.argv[1])
    inp_path = Path(sys.argv[2])
    out_prefix = Path(sys.argv[3])

    raw = json.loads(raw_path.read_text(encoding="utf-8"))
    msg = raw.get("snapshot", {}).get("last_message", "") or raw.get("raw_reply", "")
    m = re.search(r"```json\s*(.*?)\s*```", msg, re.S)
    text = m.group(1) if m else msg
    data = json.loads(text)

    inp = json.loads(inp_path.read_text(encoding="utf-8"))
    inp_map = {it["key"]: it for it in inp}

    out_keys = [d["key"] for d in data]
    missing = [k for k in inp_map if k not in out_keys]
    extra = [k for k in out_keys if k not in inp_map]
    invalid_tags = []
    tag_counts = Counter()
    conf_counts = Counter()
    review_items = []

    for d in data:
        conf_counts[d.get("confidence", "?")] += 1
        for t in d.get("tags", []):
            if t not in WHITELIST:
                invalid_tags.append((d["key"], t))
            else:
                tag_counts[t] += 1
        if d.get("needs_review") or d.get("confidence") == "low":
            review_items.append(d)

    luna_path = Path(str(out_prefix) + "_luna.json")
    xml_path = Path(str(out_prefix) + "_apply.xml")
    luna_path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")

    root = ET.Element("tags")
    for d in data:
        valid = [t for t in d.get("tags", []) if t in WHITELIST]
        if not valid:
            continue
        el = ET.SubElement(root, "item", key=d["key"])
        for t in valid:
            ET.SubElement(el, "tag").text = t
    ET.indent(root, space="  ")
    ET.ElementTree(root).write(xml_path, encoding="utf-8", xml_declaration=True)

    print(f"Total output: {len(data)} (missing={len(missing)}, extra={len(extra)}, invalid_tags={len(invalid_tags)})")
    if invalid_tags:
        print("Invalid tags:", invalid_tags[:10])
    print("Confidence:", dict(conf_counts))
    print("Top tags:", tag_counts.most_common(15))
    print(f"Needs review ({len(review_items)}):")
    for r in review_items:
        cp = inp_map.get(r["key"], {}).get("cached_preview", "")
        print(f"  - {r['name']} | tags={r['tags']} | reason={r['reason']} | preview={cp}")


if __name__ == "__main__":
    main()
