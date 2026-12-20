import shutil
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

TAGS_XML = Path(r"E:\Koikatu-Game\BepInEx\config\StudioTagBrowser.tags.xml")


def merge_xml(patch_path: Path):
    if TAGS_XML.exists():
        backup = TAGS_XML.with_suffix(".xml.bak")
        shutil.copy2(TAGS_XML, backup)
        root = ET.parse(TAGS_XML).getroot()
    else:
        root = ET.Element("tags")

    categories = list(root.findall("category"))
    items = {}
    order = []
    for el in root.findall("item"):
        k = el.attrib.get("key", "")
        if not k:
            continue
        tags = [t.text.strip() for t in el.findall("tag") if t.text and t.text.strip()]
        if k not in items:
            order.append(k)
            items[k] = []
        seen = {t.lower() for t in items[k]}
        for t in tags:
            if t.lower() not in seen:
                items[k].append(t)
                seen.add(t.lower())

    patch_root = ET.parse(patch_path).getroot()
    added_items = 0
    updated_items = 0
    for el in patch_root.findall("item"):
        k = el.attrib.get("key", "")
        if not k:
            continue
        new_tags = [t.text.strip() for t in el.findall("tag") if t.text and t.text.strip()]
        if not new_tags:
            continue
        if k not in items:
            order.append(k)
            items[k] = list(dict.fromkeys(new_tags))
            added_items += 1
        else:
            seen = {t.lower() for t in items[k]}
            changed = False
            for t in new_tags:
                if t.lower() not in seen:
                    items[k].append(t)
                    seen.add(t.lower())
                    changed = True
            if changed:
                updated_items += 1

    out = ET.Element("tags")
    for c in categories:
        out.append(c)
    for k in order:
        if not items[k]:
            continue
        el = ET.SubElement(out, "item", key=k)
        for t in items[k]:
            ET.SubElement(el, "tag").text = t

    ET.indent(out, space="  ")
    tmp = TAGS_XML.with_suffix(".xml.tmp")
    ET.ElementTree(out).write(tmp, encoding="utf-8", xml_declaration=True)
    tmp.replace(TAGS_XML)
    print(f"Merged {patch_path.name}: +{added_items} new items, ~{updated_items} updated items. Total items in tags.xml: {len(order)}")


if __name__ == "__main__":
    merge_xml(Path(sys.argv[1]))
