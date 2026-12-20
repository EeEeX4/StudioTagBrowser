using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

public sealed partial class StudioTagBrowser
{
    // Constructed once on the catalog worker. No disk reads or translation calls in Filter.
    static class Lexicon
    {
        internal static readonly Dictionary<string,string[]> Words = new Dictionary<string,string[]>(StringComparer.Ordinal);
        internal static readonly Dictionary<char,List<string>> Prefixes = new Dictionary<char,List<string>>();
        internal static readonly HashSet<string> Phrases = new HashSet<string>(StringComparer.Ordinal);
        internal static readonly HashSet<string> Parts = new HashSet<string>(StringComparer.Ordinal) {
            "pillow","pillows","cover","cushion","sheet","legrest","rack","table","leg","legs","footrest"
        };

        static Lexicon()
        {
            using (var reader = new StreamReader(typeof(StudioTagBrowser).Assembly.GetManifestResourceStream(
                "StudioTagBrowser.SearchAliases.txt"), Encoding.UTF8))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.StartsWith("#", StringComparison.Ordinal)) continue;
                    foreach (var pair in line.Split(new[] {' ', '\t'}, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] parts = pair.Split('='), aliases = parts[1].Split(',');
                        foreach (string key in parts[0].Split('|'))
                        {
                            Words.Add(key, aliases);
                            if (key.Contains("_")) Phrases.Add(key.Substring(0, key.IndexOf('_')));
                            if (Latin(key[0])) continue;
                            List<string> list;
                            if (!Prefixes.TryGetValue(key[0], out list)) Prefixes[key[0]] = list = new List<string>();
                            list.Add(key);
                        }
                    }
                }
            }
            foreach (var list in Prefixes.Values) list.Sort((a,b) => b.Length.CompareTo(a.Length));
        }
    }

    // Translate the entire base name, never a fragment of a longer model name.
    // Keep the suffix as text: "02" and "2" may refer to different assets.
    static string NumberedName(string name, string[] approved)
    {
        if (String.IsNullOrEmpty(name)) return null;
        int pos = name.Length;
        while (pos > 0 && name[pos-1] >= '0' && name[pos-1] <= '9') --pos;
        if (pos == name.Length || pos == 0 || name[pos-1] == '.') return null;
        string stem = name.Substring(0,pos).TrimEnd(' ', '　', '_', '-');
        if (stem.Length == 0 || stem.Any(c => c >= '0' && c <= '9')) return null;
        string[] words;
        string suffix = name.Substring(pos);
        if (Lexicon.Words.TryGetValue(NormalizeText(stem).Replace('-','_'),out words))
            return words[0] + suffix;
        if (approved == null || approved.Length == 0 || pos == stem.Length) return null;
        string preferred = approved[0].Trim();
        if (preferred.EndsWith(suffix,StringComparison.Ordinal))
            preferred = preferred.Substring(0,preferred.Length-suffix.Length).TrimEnd();
        if (preferred.Length == 0 || preferred.Any(Char.IsDigit) ||
            !preferred.Any(c => c >= '一' && c <= '鿿')) return null;
        return preferred + suffix;
    }

    static bool Latin(char c) { return c >= 'a' && c <= 'z'; }
    static bool Tagged(string[] tags, string tag) { return tags != null && Array.IndexOf(tags, tag) >= 0; }
    static bool Storage(string[] tags) { return Tagged(tags, "生活杂物/箱包容器") || Tagged(tags, "家具/柜架"); }
    static bool AmbiguousTranslation(string names, int end, string[] tags)
    {
        if (names.Contains("胸部") && Storage(tags) && names.Substring(0,end).Contains("chest")) return true;
        return names.Contains("杂志") && Tagged(tags, "武器与载具/热兵器科幻") && names.Substring(0,end).Contains("magazine");
    }

    static string ContextAlias(string token, string[] tags)
    {
        switch (token)
        {
            case "bolt": case "stock": case "sight":
                if (!Tagged(tags,"武器与载具/热兵器科幻")) return null;
                return token == "bolt" ? "枪栓" : token == "stock" ? "枪托" : "瞄具";
            case "chest": return Storage(tags) ? (Tagged(tags,"家具/柜架") ? "储物箱\v箱子" : "宝箱\v箱子") : null;
            case "magazine": case "mag":
                if (Tagged(tags,"武器与载具/热兵器科幻")) return "弹匣\v弹夹";
                return Tagged(tags,"生活杂物/书籍文具") ? "杂志" : null;
            case "tank": return Tagged(tags,"武器与载具/载具交通") ? "坦克" : null;
            case "plane": return Tagged(tags,"武器与载具/载具交通") ? "飞机" : "平面";
            case "fan": return Tagged(tags,"生活杂物/电子家电") ? "风扇" : Tagged(tags,"角色配饰/手持小物") ? "扇子" : null;
            case "bow": return Tagged(tags,"武器与载具/冷兵器") ? "弓箭\v弓" : null;
            case "barrel": return Tagged(tags,"武器与载具/热兵器科幻") ? "枪管" : Storage(tags) ? "桶" : null;
            case "mouse": return Tagged(tags,"生活杂物/电子家电") ? "鼠标" : null;
            case "glass": return Tagged(tags,"生活杂物/饮食餐具") ? "玻璃杯\v杯子" : "玻璃";
            case "light": return Tagged(tags,"特效与辅助/光效粒子") ? "光效" : null;
            default: return null;
        }
    }

    // Keep original spellings intact for Latin queries. Split Part_windowRoundA only for inference.
    static string AliasSource(string raw, string names)
    {
        if (String.IsNullOrEmpty(raw)) return names;
        StringBuilder expanded = null;
        int start = 0;
        for (int i = 1; i < raw.Length; i++)
        {
            if (!Latin(raw[i-1]) || raw[i] < 'A' || raw[i] > 'Z') continue;
            if (expanded == null) expanded = new StringBuilder(raw.Length + 8);
            expanded.Append(raw, start, i-start).Append('_');
            start = i;
        }
        if (expanded == null) return names;
        expanded.Append(raw, start, raw.Length-start);
        int end = names.IndexOf('\v');
        return NormalizeText(expanded.ToString()) + (end < 0 ? "" : names.Substring(end));
    }

    static bool NextToken(string names, int pos, string word)
    {
        if (pos >= names.Length || (names[pos] != '_' && names[pos] != '-')) return false;
        int end = ++pos + word.Length;
        return end <= names.Length && (end == names.Length || !Latin(names[end])) &&
            String.CompareOrdinal(names,pos,word,0,word.Length) == 0;
    }

    static void AppendAliases(StringBuilder b, string names, string[] tags, out bool accessory)
    {
        accessory = false;
        bool seating = false;
        HashSet<string> seen = null;
        if (names.Contains("「") && names.Contains("」") && names.Contains("line"))
            AddAlias(b, names, "对白\v台词\v文字", ref seen);
        if (names.StartsWith("花_",StringComparison.Ordinal)) AddAlias(b,names,"花朵\v鲜花",ref seen);
        string previous = null;
        for (int i = 0; i < names.Length;)
        {
            int start = i;
            char c = names[i++];
            string word = null;
            if (Latin(c))
            {
                while (i < names.Length && Latin(names[i])) i++;
                word = names.Substring(start, i-start);
                // These phrases refer to another object, not both nouns independently.
                if (word == "plant" && previous == "power")
                {
                    AddAlias(b,names,"发电厂",ref seen);
                    previous = null;
                    continue;
                }
                if (word == "park" && (previous == "amusement" || previous == "car" || previous == "pac"))
                {
                    if (previous == "car") AddAlias(b,names,"停车场",ref seen);
                    else if (previous == "amusement") AddAlias(b,names,"游乐园",ref seen);
                    previous = null;
                    continue;
                }
                if (((word == "desk" || word == "table") && NextToken(names,i,"lamp")) ||
                    (word == "pistol" && NextToken(names,i,"grip")) ||
                    (word == "car" && NextToken(names,i,"park")) ||
                    (word == "light" && (NextToken(names,i,"blue") || NextToken(names,i,"green"))) ||
                    (word == "fire" && NextToken(names,i,"select")))
                {
                    previous = word;
                    continue;
                }
                if (seating && Lexicon.Parts.Contains(word)) accessory = true;
                if (previous != null && Lexicon.Phrases.Contains(previous))
                    AddAliases(b, names, previous + "_" + word, ref seen, ref seating);
                previous = word;
            }
            else
            {
                if (c == '_' || c == '-') continue;
                previous = null;
                if (c == '\v') { seating = false; continue; }
                List<string> options;
                if (!Lexicon.Prefixes.TryGetValue(c, out options)) continue;
                foreach (string key in options)
                {
                    if (names.Length - start < key.Length || String.CompareOrdinal(names,start,key,0,key.Length) != 0) continue;
                    word = key;
                    i = start + key.Length;
                    break;
                }
                if (word == null || (word == "パン" && !Tagged(tags,"生活杂物/饮食餐具") && !Tagged(tags,"生活杂物/食材"))) continue;
                if (word == "イス" && start > 0 && names[start-1] >= 'ァ' && names[start-1] <= 'ヶ') continue;
            }
            if (word != "line" || !names.Contains("「")) AddAliases(b, names, word, ref seen, ref seating);
            string context = ContextAlias(word, tags);
            if (context != null) AddAlias(b, names, context, ref seen);
        }
    }

    static void AddAliases(StringBuilder b, string names, string key, ref HashSet<string> seen, ref bool seating)
    {
        string[] aliases;
        if (!Lexicon.Words.TryGetValue(key, out aliases)) return;
        foreach (string value in aliases)
        {
            if (value.Contains("沙发") || value.Contains("椅子")) seating = true;
            AddAlias(b, names, value, ref seen);
        }
    }

    static void AddAlias(StringBuilder b, string names, string value, ref HashSet<string> seen)
    {
        if (names.IndexOf(value, StringComparison.Ordinal) >= 0) return;
        if (seen == null) seen = new HashSet<string>(StringComparer.Ordinal);
        if (seen.Add(value)) b.Append('\v').Append(value);
    }

    // A missing key uses the automatic names. An empty entry deliberately suppresses them.
    readonly TagFile aliasFile = new TagFile(Path.Combine(BepInEx.Paths.ConfigPath, "StudioTagBrowser.aliases.xml"));
    Dictionary<string,string[]> aliasOverrides = new Dictionary<string,string[]>(StringComparer.Ordinal);
    Item aliasItem;
    string aliasDraft, aliasAuto, aliasTranslation, aliasError;
    bool aliasFocus, aliasWritable;

    // Some SID records reuse the same original slot. Do not propagate one item's
    // correction to other assets. Avoid the reassigned runtime slot in fallback names.
    static string KeyPart(string value)
    {
        return (value ?? "").Replace("%","%25").Replace("|","%7C");
    }

    static string AliasKey(Item item)
    {
        var asset = item.Asset;
        string name = asset == null ? item.Name : asset.name;
        string file = asset == null ? null : asset.fileName;
        return String.Join("|", new[] { KeyPart(item.SourceKey), KeyPart(name), KeyPart(item.Bundle), KeyPart(file) });
    }

    static string[] OverrideFor(Dictionary<string,string[]> values, Item item)
    {
        string[] custom;
        return values != null && values.Count > 0 && values.TryGetValue(AliasKey(item),out custom) ? custom : null;
    }

    void ReadAliasOverrides()
    {
        try
        {
            Dictionary<string,string> ignored;
            var loaded = aliasFile.Read(out ignored);
            if (ignored.Count != 0) throw new FormatException(UiText.T("别名文件中含有类别"));
            aliasOverrides = loaded;
            aliasWritable = true;
        }
        catch (Exception e) { aliasWritable = false; Report(UiText.T("别名读取失败，已暂停写入"), e); }
    }

    void OpenAliasEditor(Item item)
    {
        var index = item.Index;
        var b = new StringBuilder();
        bool part;
        int end = index.Names.IndexOf('\v');
        aliasTranslation = end < 0 ? UiText.T("无") : index.Names.Substring(end+1).Replace('\v',' ').Replace('_',' ');
        string names = index.Names;
        if (end >= 0 && AmbiguousTranslation(names, end, index.Labels)) {
            names = names.Substring(0,end);
            aliasTranslation += UiText.T("（与类别冲突，已忽略）");
        }
        if (!index.Code) AppendAliases(b, AliasSource(item.Name,names), index.Labels, out part);
        aliasAuto = b.ToString().TrimStart('\v').Replace('\v',' ');
        aliasDraft = index.Custom == null ? aliasAuto : String.Join(" ",index.Custom);
        aliasItem = item;
        aliasFocus = true;
        aliasError = aliasWritable ? "" : UiText.T("别名文件无法读取，请修复后刷新目录。");
    }

    void SaveAliases(bool restore)
    {
        if (aliasItem == null || catalogBuild != null || !aliasWritable) return;
        if (!restore && aliasDraft.Contains("/")) { aliasError = UiText.T("请用空格或逗号分隔，不能包含斜杠。"); return; }
        var copy = new Dictionary<string,string[]>(aliasOverrides, StringComparer.Ordinal);
        string key = AliasKey(aliasItem);
        if (restore) copy.Remove(key);
        else copy[key] = aliasDraft.Split(new[] {' ', '\t', '　', ',', '，', '、'}, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        try { aliasFile.Save(copy, new string[0], null); }
        catch (Exception e) { aliasError = UiText.T("未保存，请检查文件权限或刷新目录后重试。"); Report(UiText.T("别名保存失败"),e); return; }
        aliasOverrides = copy;
        RefreshSearchTags(aliasItem);
        aliasItem = null;
        RequestBlur();
        recentQueries.Clear();
        Filter(true);
        detailStatus = restore ? UiText.T("已恢复自动别名") : UiText.T("别名已保存");
    }

    void DrawAliasEditor(int id)
    {
        float w = popupRect.width - 28;
        GUI.Label(new Rect(14,32,w,23), new GUIContent(aliasItem.Title, aliasItem.Title),theme.Heading);
        bool code = aliasItem.Index.Code;
        if (code)
        {
            GUI.Label(new Rect(14,56,w,23),UiText.T("型号保留原名。识别结果显示在详情标签中。"),theme.Muted);
            GUI.Label(new Rect(14,80,w,23),UiText.T("修改 AI 描述标签请到「工具 → AI 标注」。"),theme.Muted);
            GUI.Label(new Rect(14,110,w,24),UiText.T("个人搜索词"));
        }
        else
        {
            GUI.Label(new Rect(14,56,w,23), new GUIContent(UiText.T("名称翻译    ") + aliasTranslation,aliasTranslation),theme.Muted);
            GUI.Label(new Rect(14,80,w,23), new GUIContent(UiText.T("自动别名    ") + (aliasAuto.Length == 0 ? UiText.T("无") : aliasAuto),aliasAuto),theme.Muted);
            GUI.Label(new Rect(14,110,w,24),aliasItem.Index.Custom == null ? UiText.T("自定义别名  ·  当前使用自动匹配") : UiText.T("自定义别名  ·  当前使用个人修正"));
        }
        GUI.SetNextControlName("StudioAlias");
        aliasDraft = GUI.TextField(new Rect(14,138,w,30), aliasDraft, 256);
        if (aliasFocus) { GUI.FocusControl("StudioAlias"); aliasFocus = false; }
        GUI.Label(new Rect(14,174,w,23),code ? UiText.T("空格或逗号分隔。个人搜索词不会修改原名或描述标签。") : UiText.T("空格或逗号分隔。保存后替代名称翻译与自动别名，留空可停用两者。"),theme.Muted);
        GUI.Label(new Rect(14,198,w,23),aliasError.Length > 0 ? aliasError : UiText.T("原名、作者、MOD 和类别仍可搜索。标签有误请用「编辑类别」。"),theme.Muted);
        bool ready = aliasWritable && catalogBuild == null && String.IsNullOrEmpty(Input.compositionString);
        if (ActionButton(new Rect(14,237,110,29),UiText.T("恢复自动"),ready && aliasItem.Index.Custom != null)) SaveAliases(true);
        if (GUI.Button(new Rect(w-158,237,78,29),UiText.T("取消"))) { aliasItem = null; RequestBlur(); }
        if (ActionButton(new Rect(w-70,237,84,29),UiText.T("保存"),ready,theme.Primary)) SaveAliases(false);
    }
}
