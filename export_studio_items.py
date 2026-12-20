import concurrent.futures
import csv
import hashlib
import io
import json
import os
import re
import sys
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

GAME_ROOT = Path(r"E:\Koikatu-Game")
MODS_DIR = GAME_ROOT / "mods"
CACHE_DIR = GAME_ROOT / "BepInEx" / "cache" / "StudioTagBrowser"
TAGS_XML = GAME_ROOT / "BepInEx" / "config" / "StudioTagBrowser.tags.xml"
OUT_DIR = Path(__file__).resolve().parent

ITEMLIST_RE = re.compile(r"itemlist_(\d+)_(\d+)_(\d+)\.csv$", re.IGNORECASE)
ITEMGROUP_RE = re.compile(r"itemgroup_(\d+)\.csv$", re.IGNORECASE)
ITEMCAT_RE = re.compile(r"itemcategory_(\d+)_(\d+)\.csv$", re.IGNORECASE)


def dotnet_ticks(mtime_sec: float) -> int:
    # .NET DateTime.Ticks: 100-ns intervals since 0001-01-01 UTC
    # Unix epoch (1970-01-01) in .NET ticks = 621355968000000000
    return int(round(mtime_sec * 10_000_000)) + 621355968000000000


def thumbnail_guid_hash(guid: str) -> int:
    even = 5381
    odd = 5381
    for i, ch in enumerate(guid):
        code = ord(ch)
        if i % 2 == 0:
            even = ((even * 33) ^ code) & 0xFFFFFFFF
        else:
            odd = ((odd * 33) ^ code) & 0xFFFFFFFF
    val = (even + (odd * 1566083941)) & 0xFFFFFFFF
    return val


def sanitize_name(name: str) -> str:
    invalid = '<>:"/\\|?*'
    out = []
    for ch in name:
        if ch in invalid or ord(ch) < 32:
            if ch == '"':
                out.append("”")
            elif ch == "/":
                out.append("⁄")
            else:
                out.append("_")
        else:
            out.append(ch)
    return "".join(out)


def cache_path_for(key: str, zip_path: Path, bundle_path: str, file_name: str, existing_cache: set):
    st = zip_path.stat()
    # Try exact ticks; Windows stat st_mtime_ns gives exact 100ns ticks
    ticks = (st.st_mtime_ns // 100) + 621355968000000000
    stamp = f"{str(zip_path)}|{ticks}|{st.st_size}"
    raw = f"1|{key}|{stamp}|{bundle_path}|{file_name}".encode("utf-8")
    h = hashlib.sha256(raw).hexdigest().upper()
    manual = h + ".manual.jpg"
    normal = h + ".jpg"
    if manual in existing_cache:
        return str(CACHE_DIR / manual)
    if normal in existing_cache:
        return str(CACHE_DIR / normal)
    return None


def scan_zipmod(zip_path: Path, existing_cache: set):
    items = []
    try:
        with zipfile.ZipFile(zip_path, "r") as zf:
            names = zf.namelist()
            item_csvs = []
            group_csvs = []
            cat_csvs = []
            png_map = {}
            has_manifest = None
            for n in names:
                nl = n.lower()
                if nl == "manifest.xml":
                    has_manifest = n
                elif nl.endswith(".csv") and "studio/info" in nl:
                    base = n.rsplit("/", 1)[-1]
                    if ITEMLIST_RE.search(base):
                        item_csvs.append(n)
                    elif ITEMGROUP_RE.search(base):
                        group_csvs.append(n)
                    elif ITEMCAT_RE.search(base):
                        cat_csvs.append(n)
                elif nl.endswith(".png"):
                    stem = Path(n).stem.lower()
                    if stem not in png_map or len(n) < len(png_map[stem]):
                        png_map[stem] = n

            if not item_csvs:
                return items

            guid = ""
            mod_name = ""
            author = ""
            if has_manifest:
                try:
                    root = ET.fromstring(zf.read(has_manifest))
                    guid = (root.findtext("guid") or "").strip()
                    mod_name = (root.findtext("name") or "").strip()
                    author = (root.findtext("author") or "").strip()
                except Exception:
                    pass

            group_names = {}
            for gc in group_csvs:
                try:
                    text = zf.read(gc).decode("utf-8-sig", errors="replace")
                    for row in csv.reader(io.StringIO(text)):
                        if len(row) >= 2 and row[0].strip().isdigit():
                            group_names[int(row[0].strip())] = row[1].strip()
                except Exception:
                    pass

            cat_names = {}
            for cc in cat_csvs:
                m = ITEMCAT_RE.search(cc.rsplit("/", 1)[-1])
                g_id = int(m.group(2)) if m else -1
                try:
                    text = zf.read(cc).decode("utf-8-sig", errors="replace")
                    for row in csv.reader(io.StringIO(text)):
                        if len(row) >= 2 and row[0].strip().isdigit():
                            cat_names[(g_id, int(row[0].strip()))] = row[1].strip()
                except Exception:
                    pass

            guid_hash = f"{thumbnail_guid_hash(guid):08X}" if guid else ""

            for ic in item_csvs:
                m = ITEMLIST_RE.search(ic.rsplit("/", 1)[-1])
                if not m:
                    continue
                g_id = int(m.group(2))
                c_id = int(m.group(3))
                try:
                    text = zf.read(ic).decode("utf-8-sig", errors="replace")
                except Exception:
                    continue
                for row in csv.reader(io.StringIO(text)):
                    if len(row) < 6:
                        continue
                    slot_str = row[0].strip()
                    if not slot_str.isdigit():
                        continue
                    slot = int(slot_str)
                    # KK Studio ItemList CSV: [0]=ID, [1]=Group, [2]=Category, [3]=Name, [4]=Manifest, [5]=Bundle, [6]=Asset
                    if len(row) >= 7 and row[1].strip().isdigit() and row[2].strip().isdigit():
                        g_val = int(row[1].strip())
                        c_val = int(row[2].strip())
                        name = row[3].strip()
                        bundle = row[5].strip()
                        asset = row[6].strip()
                    else:
                        g_val, c_val = g_id, c_id
                        name = row[1].strip() if len(row) > 1 else ""
                        bundle = row[3].strip() if len(row) > 3 else ""
                        asset = row[4].strip() if len(row) > 4 else ""

                    key = f"mod/{guid}/{g_val}/{c_val}/{slot}" if guid else f"game/{g_val}/{c_val}/{slot}"
                    disp_name = name or asset or f"道具 #{slot}"
                    cached = cache_path_for(key, zip_path, bundle, asset, existing_cache)

                    prefix = f"{g_val:08d}-{c_val:08d}-"
                    numbered = f"{prefix}{slot:08d}"
                    sanitized = sanitize_name(name)
                    named = f"{prefix}{sanitized if sanitized else '_'}"
                    packaged = None
                    if guid_hash and (f"{numbered}-{guid_hash}".lower() in png_map):
                        packaged = png_map[f"{numbered}-{guid_hash}".lower()]
                    elif named.lower() in png_map:
                        packaged = png_map[named.lower()]
                    elif numbered.lower() in png_map:
                        packaged = png_map[numbered.lower()]

                    items.append({
                        "key": key,
                        "name": disp_name,
                        "asset": asset,
                        "bundle": bundle,
                        "mod_guid": guid,
                        "mod_name": mod_name or guid,
                        "author": author,
                        "group": g_val,
                        "category": c_val,
                        "slot": slot,
                        "studio_group": group_names.get(g_val, ""),
                        "studio_category": cat_names.get((g_val, c_val), ""),
                        "zipmod": str(zip_path),
                        "cached_preview": cached,
                        "packaged_preview": packaged,
                    })
    except Exception:
        pass
    return items


def main():
    existing_tags = {}
    if TAGS_XML.exists():
        root = ET.parse(TAGS_XML).getroot()
        for el in root.findall("item"):
            k = el.attrib.get("key", "")
            tags = [t.text.strip() for t in el.findall("tag") if t.text and t.text.strip()]
            if k and tags:
                existing_tags[k] = tags

    existing_cache = set()
    if CACHE_DIR.exists():
        existing_cache = {p.name for p in CACHE_DIR.iterdir() if p.is_file()}

    zipmods = list(MODS_DIR.rglob("*.zipmod"))
    print(f"Scanning {len(zipmods)} zipmods...", flush=True)

    all_items = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=12) as ex:
        futs = [ex.submit(scan_zipmod, zp, existing_cache) for zp in zipmods]
        for fut in concurrent.futures.as_completed(futs):
            res = fut.result()
            if res:
                all_items.extend(res)

    # Deduplicate by key and sort deterministically
    by_key = {}
    for it in all_items:
        by_key[it["key"]] = it
    catalog = sorted(by_key.values(), key=lambda x: (
        x["author"] == "", x["author"].lower(), x["mod_name"].lower(), x["mod_guid"].lower(), x["name"].lower(), x["key"]
    ))

    untagged = [it for it in catalog if it["key"] not in existing_tags]
    with_cached = sum(1 for it in untagged if it["cached_preview"])
    with_packaged = sum(1 for it in untagged if it["packaged_preview"])

    catalog_path = OUT_DIR / "studio_items_catalog.json"
    with open(catalog_path, "w", encoding="utf-8") as f:
        json.dump(catalog, f, ensure_ascii=False, indent=2)

    # First batch: 80 untagged items, prioritizing items with cached previews first so Luna can test both text + vision!
    batch_items = sorted(untagged, key=lambda x: (
        x["cached_preview"] is None,
        x["packaged_preview"] is None,
        x["author"] == "",
        x["author"].lower(),
        x["mod_name"].lower(),
        x["name"].lower(),
    ))[:80]

    batch_path = OUT_DIR / "batch_001_input.json"
    with open(batch_path, "w", encoding="utf-8") as f:
        json.dump(batch_items, f, ensure_ascii=False, indent=2)

    print(f"Total Studio MOD items found: {len(catalog)}")
    print(f"Already tagged: {len(catalog) - len(untagged)}, Untagged: {len(untagged)}")
    print(f"Untagged with cached .jpg preview: {with_cached}")
    print(f"Untagged with packaged .zipmod preview: {with_packaged}")
    print(f"Wrote full catalog to {catalog_path}")
    print(f"Wrote batch_001 ({len(batch_items)} items) to {batch_path}")


if __name__ == "__main__":
    main()
