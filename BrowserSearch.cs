using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using BepInEx.Configuration;

public sealed partial class StudioTagBrowser
{
    ConfigEntry<bool> cfgDeveloperSearch, cfgFavoritesFirst, cfgRelevance;
    bool draftDeveloper, draftFavorites, draftRelevance;

    void BindSearch()
    {
        cfgDeveloperSearch = Config.Bind("搜索", "开发者搜索", false, "额外匹配资源路径、文件名、清单、组、类别、槽位和 zipmod 文件名。");
        cfgFavoritesFirst = Config.Bind("搜索", "收藏优先", false, "除最近放入外，将收藏排在列表前方。");
        cfgRelevance = Config.Bind("搜索", "相关度优先", true, "按 MOD 浏览时，文字搜索优先显示名称匹配的道具。");
        cfgDeveloperSearch.SettingChanged += SearchModeChanged;
        cfgFavoritesFirst.SettingChanged += SearchModeChanged;
        cfgRelevance.SettingChanged += SearchModeChanged;
    }

    bool applyingSearchOptions;
    void SearchModeChanged(object sender, EventArgs args)
    {
        if (applyingSearchOptions) return;
        recentQueries.Clear();
        if (catalog.Count > 0) Filter();
    }

    static string NormalizeText(string value)
    {
        return (value ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('　', '_');
    }

    // Read only the optional translation snapshot, never load the other plugin.
    // QuickAccessBox 3.x serializes [category, group, item] under the old name key.
    static Dictionary<string, string[]> TranslationSnapshot(string path)
    {
        if (String.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length > 64L * 1024 * 1024) return null;
            return MessagePack.MessagePackSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllBytes(path));
        }
        catch (Exception) { return null; }
    }

    static readonly char[] BadSearchFileChars = Path.GetInvalidFileNameChars();
    static string TranslationKey(Item item)
    {
        string name = item.RawName ?? item.Name ?? "";
        if (name.IndexOfAny(BadSearchFileChars) >= 0)
            foreach (char c in BadSearchFileChars) name = name.Replace(c, c == '"' ? '”' : c == '/' ? '⁄' : '_');
        return String.Format("{0:D8}-{1:D8}-{2}", item.Group, item.Category, name.Length == 0 ? "_" : name);
    }

    static string LocalTranslation(string text)
    {
        string result;
        try
        {
            return KKAPI.Utilities.TranslationHelper.TryTranslate(text, out result) && !String.IsNullOrEmpty(result)
                ? result : text;
        }
        catch (Exception) { return text; }
    }


    // Two adjacent characters select one bit. Collisions only cause additional
    // exact checks. A missing bit safely skips an entire row.
    struct Signature
    {
        ulong lo, hi, han;
        public void Add(string text)
        {
            // Cheap rejection for single-character Chinese searches as well as bigram collisions.
            for (int i = 0; i < text.Length; i++)
            {
                int c = text[i];
                if (c >= 0x3400 && c <= 0x9fff) han |= 1UL << ((c ^ (c >> 6)) & 63);
            }
            for (int i = 1; i < text.Length; i++)
            {
                int bit = (text[i - 1] * 31 + text[i]) & 127;
                if (bit < 64) lo |= 1UL << bit;
                else hi |= 1UL << (bit - 64);
            }
        }
        public bool Covers(Signature other) { return (han & other.han) == other.han && (lo & other.lo) == other.lo && (hi & other.hi) == other.hi; }
    }

    sealed class SearchData
    {
        public string Text, Developer;
        public string[] Labels;
        public int NameEnd, AliasEnd, CategoryEnd, BaseEnd, NarrowEnd;
        public bool Favorite;
        bool accessory;
        public readonly string Names, NumberedTitle;
        public readonly bool Code;
        readonly string rawName;
        readonly string[] approvedAliases;
        public string[] Custom;
        public Signature Bits;

        public SearchData(Item item, Dictionary<string,string[]> cache, string[] tags, string[] custom = null)
        {
            string[] cached;
            if (cache == null || !cache.TryGetValue(TranslationKey(item), out cached) || cached == null || cached.Length != 3)
                cached = null;
            rawName = item.Name;
            if (item.Approved != null) approvedAliases = item.Approved.Aliases;
            string name = NormalizeText(item.Name);
            var buffer = new StringBuilder(name, 256);
            Code = IsModelCode(rawName);
            if (!Code)
            {
                NumberedTitle = NumberedName(rawName,approvedAliases);
                AppendAlternate(buffer, name, item.TranslatedName);
                if (cached != null) AppendAlternate(buffer, name, cached[2]);
            }
            Names = buffer.ToString();
            Custom = custom;
            BuildNames(buffer, tags);
            string path = NormalizeText(item.NativePath);
            buffer.Append('\v').Append(path);
            AppendAlternate(buffer, path, item.TranslatedPath);
            if (cached != null) AppendAlternate(buffer, path, cached[1] + "/" + cached[0]);
            CategoryEnd = buffer.Length;
            buffer.Append('\v').Append(NormalizeText(AuthorName(item))).Append('\v').Append(NormalizeText(ModName(item)));
            if (item.Mod != null) buffer.Append('\v').Append(NormalizeText(item.Mod.GUID));
            BaseEnd = buffer.Length;
            SetTags(buffer, tags);
            var data = item.Asset;
            Developer = NormalizeText(item.Bundle + "\v" + item.Manifest + "\v" + item.Group + "\v" + item.Category + "\v" +
                item.Slot + "\v" + (item.Mod == null ? "" : item.Mod.Slot.ToString()) + "\v" + item.ZipName +
                (data == null ? "" : "\v" + data.fileName + "\v" + data.childRoot));
        }

        static void AppendAlternate(StringBuilder b, string raw, string extra)
        {
            if (String.IsNullOrEmpty(extra)) return;
            string alt = NormalizeText(extra);
            if (alt != raw) b.Append('\v').Append(alt);
        }

        void BuildNames(StringBuilder buffer, string[] tags)
        {
            int end = Names.IndexOf('\v');
            buffer.Length = 0;
            if (end >= 0 && (Custom != null || AmbiguousTranslation(Names, end, tags)))
                buffer.Append(Names, 0, end);
            else buffer.Append(Names);
            NameEnd = buffer.Length;
            accessory = false;
            if (Code && (Names.Contains("-") || Names.Contains("_")))
                buffer.Append('\v').Append(Names.Replace("-", "").Replace("_", ""));
            if (Custom != null)
            {
                foreach (string alias in Custom) buffer.Append('\v').Append(NormalizeText(alias));
            }
            else if (!Code)
            {
                string names = NameEnd == Names.Length ? Names : buffer.ToString();
                AppendAliases(buffer, AliasSource(rawName,names), tags, out accessory);
                if (NumberedTitle != null) buffer.Append('\v').Append(NormalizeText(NumberedTitle));
                if (approvedAliases != null)
                    foreach (string alias in approvedAliases) buffer.Append('\v').Append(NormalizeText(alias));
            }
            AliasEnd = buffer.Length;
        }

        public void UpdateTags(string[] tags, string[] custom)
        {
            if (ReferenceEquals(Custom, custom) && (ReferenceEquals(Labels, tags) ||
                (Labels != null && tags != null && System.Linq.Enumerable.SequenceEqual(Labels, tags)))) return;
            Custom = custom;
            int start = AliasEnd, length = BaseEnd - start, category = CategoryEnd - start;
            var b = new StringBuilder(Text.Length + 64);
            BuildNames(b, tags);
            b.Append(Text, start, length);
            CategoryEnd = AliasEnd + category;
            BaseEnd = b.Length;
            SetTags(b, tags);
        }

        void SetTags(StringBuilder b, string[] tags)
        {
            Labels = tags;
            Favorite = false;
            bool combined = false, terrain = false, armor = false, effects = false;
            if (tags != null) foreach (string tag in tags)
            {
                if (IgnoreCase.Equals(tag, FavoriteTag)) Favorite = true;
                if (tag == "家具/桌椅沙发") { combined = true; b.Append("\v家具"); }
                else if (tag == "场景/地形天空水体") { terrain = true; b.Append("\v场景"); }
                else if (tag == "武器与载具/护具盾牌") { armor = true; b.Append("\v武器与载具"); }
                else if (tag == "特效与辅助/光效粒子") { effects = true; b.Append("\v特效与辅助"); }
                else b.Append('\v').Append(NormalizeText(tag));
            }
            NarrowEnd = b.Length;
            if (combined) b.Append("\v家具/桌椅沙发");
            if (terrain) b.Append("\v场景/地形天空水体");
            if (armor) b.Append("\v武器与载具/护具盾牌");
            if (effects) b.Append("\v特效与辅助/光效粒子");
            Text = b.ToString();
            Bits = new Signature();
            Bits.Add(Text);
        }

        // Only re-rank existing hits. Prefix caching and exclusions keep their recall.
        public int ChineseRank(string term, int rank)
        {
            if (term.Length < 2 || term[0] < '一' || term[0] > '鿿' || rank <= 0 || rank == 6) return rank;
            if (rank == 2)
            {
                for (int p = NameEnd; p < AliasEnd; )
                {
                    p = Text.IndexOf(term, p, AliasEnd-p, StringComparison.Ordinal);
                    if (p < 0) break;
                    int end = p + term.Length;
                    if ((p == 0 || Text[p-1] == '\v') && (end == AliasEnd || Text[end] == '\v')) return 0;
                    p = end;
                }
            }
            if (Labels != null) foreach (var label in Labels)
            {
                if (!PrimaryPaths.Contains(label)) continue;
                int leaf = label.LastIndexOf('/') + 1;
                int pos = label.IndexOf(term, leaf, StringComparison.Ordinal);
                if (pos < 0) continue;
                bool start = pos == leaf || label[pos-1] == '与';
                int end = pos + term.Length;
                if (start && (end == label.Length || label[end] == '与'))
                    return rank <= 2 ? 1 : 2;
            }
            return rank == 1 ? 3 : rank;
        }

        public int Find(string term, bool developer)
        {
            int hit = Text.IndexOf(term, StringComparison.Ordinal);
            // A short query may be expanded to 水晶 later. Do not reuse this narrowed candidate set.
            if (term == "水" && Custom == null)
                while (hit >= NameEnd && hit < AliasEnd && hit + 1 < AliasEnd &&
                    (Text[hit+1] == '晶' || Text[hit+1] == '果' || Text[hit+1] == '杯'))
                    hit = Text.IndexOf(term, hit+1, StringComparison.Ordinal);
            if (hit >= NarrowEnd && IsCompoundPart(term)) hit = -1;
            if (hit < 0) return developer && Developer.IndexOf(term, StringComparison.Ordinal) >= 0 ? 6 : -1;
            if (accessory && (term == "沙发" || term == "椅子" || term == "sofa" || term == "chair" || term == "couch"))
                return 5;
            if (hit < NameEnd)
            {
                int end = hit + term.Length;
                if ((hit == 0 || Text[hit-1] == '\v') && (end == NameEnd || Text[end] == '\v')) return 0;
                return 1;
            }
            return hit < AliasEnd ? 2 : hit < CategoryEnd ? 3 : hit < BaseEnd ? 4 : 5;
        }
    }

    static bool IsCompoundPart(string word)
    {
        return word == "沙发" || word == "椅" || word == "桌" || word == "桌椅" || word == "水" || word == "天" || word == "天空" ||
                word == "盾" || word == "盾牌" || word == "粒子";
    }

    void RefreshSearchTags(Item item)
    {
        string[] tags;
        labels.TryGetValue(item.Key, out tags);
        tags = MergeApproved(item,tags);
        string[] custom = OverrideFor(aliasOverrides, item);
        if (item.Index == null) item.Index = new SearchData(item, null, tags, custom);
        else
        {
            if (!ReferenceEquals(item.Index.Custom,custom)) item.Caption = null;
            item.Index.UpdateTags(tags, custom);
        }
    }

    sealed class Query
    {
        public readonly List<string> Include = new List<string>(), Exclude = new List<string>();
        public readonly string Key, Phrase;
        public readonly bool Developer;
        public Signature Bits;
        public Query(string search, bool developer)
        {
            Developer = developer;
            foreach (string part in search.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                string term = NormalizeText(part);
                if (term == "-") continue;
                if (term[0] == '-') Exclude.Add(term.Substring(1));
                else { Include.Add(term); Bits.Add(term); }
            }
            Key = String.Join(" ", Include.ToArray());
            if (Include.Count > 1) Phrase = Key.Replace(' ', '_');
        }

        public int Rank(SearchData index)
        {
            if (!Developer && !index.Bits.Covers(Bits)) return -1;
            int rank = 0;
            foreach (var term in Include)
            {
                int r = index.Find(term, Developer);
                if (r < 0) return -1;
                r = index.ChineseRank(term, r);
                if (r > rank) rank = r;
            }
            if (Phrase != null && rank <= 1) rank = index.Find(Phrase, false) == 0 ? 0 : 1;
            return rank;
        }

        public bool Rejected(SearchData index)
        {
            foreach (var term in Exclude) if (index.Find(term, Developer) >= 0) return true;
            return false;
        }
    }

    struct Hit
    {
        public Item Item;
        public int Rank;
    }

    sealed class Matches
    {
        public Query Query;
        public readonly List<Hit> Hits = new List<Hit>();
    }
    readonly LinkedList<Matches> recentQueries = new LinkedList<Matches>();

    // Cache only positive candidates. Extending "-w" to "-wheel" can ADD
    // results, so exclusions and sidebar scopes must always run afterwards.
    List<Hit> TextMatches(Query query)
    {
        List<Hit> prefix = null;
        int longest = 0;
        for (var node = recentQueries.First; node != null; node = node.Next)
        {
            Query old = node.Value.Query;
            if (old.Developer != query.Developer) continue;
            if (old.Key == query.Key)
            {
                recentQueries.Remove(node);
                recentQueries.AddFirst(node);
                return node.Value.Hits;
            }
            if (old.Key.Length <= longest || !query.Key.StartsWith(old.Key, StringComparison.Ordinal)) continue;
            if (IsCompoundPart(old.Include[old.Include.Count - 1]) && query.Key[old.Key.Length] != ' ') continue;
            prefix = node.Value.Hits;
            longest = old.Key.Length;
        }
        var found = new Matches { Query = query };
        int count = prefix == null ? catalog.Count : prefix.Count;
        for (int i = 0; i < count; i++)
        {
            var item = prefix == null ? catalog[i] : prefix[i].Item;
            if (item.Index == null) RefreshSearchTags(item);
            int rank = query.Rank(item.Index);
            if (rank >= 0) found.Hits.Add(new Hit { Item = item, Rank = rank });
        }
        recentQueries.AddFirst(found);
        if (recentQueries.Count > 6) recentQueries.RemoveLast();
        return found.Hits;
    }

    bool RankSearch { get { return (cfgRelevance == null || cfgRelevance.Value) && sortMode == SortMode.ByMod && !browseRecents; } }
    bool PinFavorites { get { return cfgFavoritesFirst != null && cfgFavoritesFirst.Value && !browseRecents; } }

    List<Item> SearchResults()
    {
        var query = new Query(search, cfgDeveloperSearch != null && cfgDeveloperSearch.Value);
        bool positive = query.Include.Count != 0;
        bool ranked = positive && RankSearch;
        bool scoped = browseRecents || authorScope != null;
        var matches = positive && !scoped ? TextMatches(query) : null;
        int count = browseRecents ? recentKeys.Count : authorScope != null ? authorScope.Length :
            matches == null ? catalog.Count : matches.Count;
        var result = new List<Item>(scoped || untagged || browseCategory != null || searchTags.Count > 0 ? Math.Min(count, 512) : count);
        // Stable buckets preserve the original MOD order inside each rank.
        var buckets = ranked ? new List<Item>[7] : null;
        bool needsTags = untagged || browseCategory != null || searchTags.Count != 0;
        for (int i = 0; i < count; ++i)
        {
            Item item;
            if (browseRecents)
            {
                if (!byKey.TryGetValue(recentKeys[i], out item)) continue;
            }
            else item = authorScope != null ? authorScope[i] : matches != null ? matches[i].Item : catalog[i];
            if (item.Index == null) RefreshSearchTags(item);
            if (lens!=null && !Included(item)) continue;
            if (needsTags && !InSearchScope(item)) continue;
            int rank = matches != null ? matches[i].Rank : positive ? query.Rank(item.Index) : 0;
            if (rank < 0 || (query.Exclude.Count > 0 && query.Rejected(item.Index))) continue;
            if (!ranked) result.Add(item);
            else (buckets[rank] ?? (buckets[rank] = new List<Item>())).Add(item);
        }
        if (ranked) foreach (var bucket in buckets) if (bucket != null) result.AddRange(bucket);
        return result;
    }

    bool InSearchScope(Item item)
    {
        var tags = item.Index.Labels;
        if (untagged && HasPrimary(tags)) return false;
        if (browseCategory != null && !HasCategory(tags, browseCategory)) return false;
        foreach (var chip in searchTags)
        {
            if (chip.Path != null && !HasCategory(tags, chip.Path)) return false;
            if (chip.Scope != null && !searchScopes[chip.Scope].Contains(item)) return false;
        }
        return true;
    }
}
