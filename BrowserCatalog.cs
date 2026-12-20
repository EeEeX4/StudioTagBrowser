using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Sideloader.AutoResolver;
using UnityEngine;

public sealed partial class StudioTagBrowser
{
    // Copy Studio records in short slices. A worker sorts the snapshot and builds
    // plain managed indexes. No live Studio collection or Unity API is used there.
    sealed class CatalogBuild
    {
        public object Source;
        public int Size, Collapsed;
        public List<Item> Items;
        public IEnumerator<int> Capture;
        public StudioLookup Lookup;
        public Dictionary<string, string[]> OriginalLabels, Labels, Overrides;
        public string[] PngNames;
        public string Translations, ApprovalPath, InventoryPath, SharedPath;
        public Delta Changes;
        public bool ProtectCodes;
        public string AnnotationWarning;
        public Dictionary<string, string> Packaged;
        public Dictionary<string, Item> ByKey;
        public readonly HashSet<string> SharedKeys = new HashSet<string>(StringComparer.Ordinal);
        public List<AuthorGroup> Authors;
        public Dictionary<Item, AuthorGroup> AuthorMap;
        public Dictionary<Item, ModGroup> ModMap;
        public Dictionary<string, int> Counts;
        public int Untagged;
        public Item[] Queue;
        public Exception Error;
        public volatile bool Done;

        public void Index(object unused)
        {
            try
            {
                Labels = OriginalLabels;
                ByKey = new Dictionary<string, Item>(Items.Count, StringComparer.Ordinal);
                foreach (var item in Items)
                {
                    var mod = item.Mod;
                    string location = "/" + item.Group + "/" + item.Category + "/";
                    string legacy = "game" + location + item.Slot;
                    item.Key = mod == null ? legacy : "mod/" + mod.GUID + location + mod.Slot;
                    string[] oldTags;
                    if (mod != null && Labels.TryGetValue(legacy, out oldTags))
                    {
                        if (ReferenceEquals(OriginalLabels, Labels))
                            Labels = new Dictionary<string, string[]>(OriginalLabels, OriginalLabels.Comparer);
                        string[] current;
                        Labels[item.Key] = Labels.TryGetValue(item.Key, out current)
                            ? current.Concat(oldTags).Distinct(IgnoreCase).ToArray() : oldTags;
                        Labels.Remove(legacy);
                    }
                }
                // Native slots are not unique across assets. Preserve the publication identity
                // and split only browser keys. Identical records use the lowest live slot.
                var priorSplits = new HashSet<string>(Labels.Keys.Where(k => k.Length > 25 && k[k.Length-25] == '~')
                    .Select(k => k.Substring(0,k.Length-25)),StringComparer.Ordinal);
                var repeats = Items.GroupBy(i => i.Key, StringComparer.Ordinal)
                    .Where(g => g.Skip(1).Any() || priorSplits.Contains(g.Key)).ToArray();
                var redundant = new HashSet<Item>();
                foreach (var group in repeats)
                {
                    var identities = group.GroupBy(AliasKey, StringComparer.Ordinal).ToArray();
                    string[] inherited;
                    if (identities.Length > 1 && Labels.TryGetValue(group.Key, out inherited))
                    {
                        if (ReferenceEquals(OriginalLabels, Labels))
                            Labels = new Dictionary<string,string[]>(OriginalLabels, OriginalLabels.Comparer);
                        Labels.Remove(group.Key);
                    }
                    else inherited = null;
                    foreach (var identity in identities)
                    {
                        var item = identity.OrderBy(x => x.Slot).First();
                        foreach (var other in identity) if (other != item) redundant.Add(other);
                        if (identities.Length == 1 && !Labels.ContainsKey(VariantKey(item))) continue;
                        item.NativeKey = group.Key;
                        item.Key = VariantKey(item);
                        if (inherited != null && !Labels.ContainsKey(item.Key)) Labels[item.Key] = inherited;
                    }
                }
                Collapsed = Items.RemoveAll(redundant.Contains);
                Items.Sort(CompareCatalog);
                var cache = TranslationSnapshot(Translations);
                var approved = ReadApproved(ApprovalPath, out AnnotationWarning);
                string libraryWarning;
                var library = ReadApproved(SharedPath, out libraryWarning);
                if (String.IsNullOrEmpty(AnnotationWarning)) AnnotationWarning = libraryWarning;
                foreach (var item in Items)
                {
                    if(ByKey.ContainsKey(item.Key))SharedKeys.Add(item.Key);
                    ByKey[item.Key] = item;
                    string[] tags;
                    Labels.TryGetValue(item.Key, out tags);
                    if (approved != null && approved.ContainsKey(item.SourceKey))
                        item.Approved = approved[item.SourceKey].FirstOrDefault(x => x.Id == AliasKey(item));
                    if (item.Approved == null && library != null && library.ContainsKey(item.SourceKey))
                        item.Approved = library[item.SourceKey].FirstOrDefault(x => x.Id == AliasKey(item));
                    if (item.Approved != null) item.Approved.Bind(item);
                    item.Index = new SearchData(item, cache, MergeApproved(item,tags), OverrideFor(Overrides, item));
                    if (ProtectCodes && item.Index.Code) item.ProtectedTitle = "\u180e" + item.Name;
                    item.RawName = item.TranslatedName = item.TranslatedPath = item.ZipName = null;
                }
                BuildAuthors(Items, out Authors, out AuthorMap, out ModMap);
                Counts = CountCategories(Items, Labels, out Untagged);
                Packaged = ItemPreviews.BuildPackagedIndex(PngNames);
                Queue = SortPreviewQueue(Items);
                if (!String.IsNullOrEmpty(InventoryPath))
                {
                    try { Changes = Delta.Scan(Items,InventoryPath); }
                    catch (Exception ex) { AnnotationWarning = UiText.T("增量检测失败 ") + ex.Message; }
                }
            }
            catch (Exception e) { Error = e; }
            finally { Done = true; }
        }
    }

    CatalogBuild catalogBuild;
    object catalogSource;
    Item[] sortedPreviewQueue;
    float warmAfter;
    bool warmFailed;

    static string VariantKey(Item item)
    {
        return item.SourceKey + "~" + PhotoId(item).Substring(0,24);
    }

    static int CompareCatalog(Item a, Item b)
    {
        var x = a.Mod;
        var y = b.Mod;
        if (!ReferenceEquals(x, y))
        {
            string ax = x == null ? "" : x.Author, ay = y == null ? "" : y.Author;
            int order = String.IsNullOrEmpty(ax).CompareTo(String.IsNullOrEmpty(ay));
            if (order == 0) order = IgnoreCase.Compare(ax, ay);
            if (order == 0) order = IgnoreCase.Compare(x == null ? "" : x.Name ?? x.GUID,
                                                        y == null ? "" : y.Name ?? y.GUID);
            if (order == 0) order = IgnoreCase.Compare(x == null ? "" : x.GUID, y == null ? "" : y.GUID);
            if (order != 0) return order;
        }
        int name = IgnoreCase.Compare(a.Name, b.Name);
        return name != 0 ? name : StringComparer.Ordinal.Compare(a.Key, b.Key);
    }

    static Item[] SortPreviewQueue(List<Item> items)
    {
        var queue = items.ToArray();
        Array.Sort(queue, (a, b) => {
            int result = IgnoreCase.Compare(a.Bundle ?? "", b.Bundle ?? "");
            if (result == 0) result = IgnoreCase.Compare(a.Manifest ?? "", b.Manifest ?? "");
            return result == 0 ? StringComparer.Ordinal.Compare(a.Key, b.Key) : result;
        });
        return queue;
    }

    static int ItemCount(Studio.Info info)
    {
        if (info == null || info.dicItemLoadInfo == null) return 0;
        int n = 0;
        foreach (var group in info.dicItemLoadInfo.Values)
            foreach (var category in group.Values) n += category.Count;
        return n;
    }

    int catalogSourceSize;
    bool noStudioMapping;
    bool SourceMatches()
    {
        var info = Singleton<Studio.Info>.Instance;
        return info != null && ReferenceEquals(catalogSource, info.dicItemLoadInfo) && ItemCount(info) == catalogSourceSize;
    }

    static IEnumerator<int> CaptureItems(Studio.Info info, List<Item> items, StudioLookup lookup)
    {
        foreach (var g in info.dicItemLoadInfo)
        foreach (var c in g.Value)
        {
            Studio.Info.GroupInfo group;
            string groupName = "", categoryName = "";
            if (info.dicItemGroupCategory != null && info.dicItemGroupCategory.TryGetValue(g.Key, out group) && group != null)
            {
                groupName = group.name;
                if (group.dicCategory != null) group.dicCategory.TryGetValue(c.Key, out categoryName);
            }
            string native = groupName + "/" + categoryName;
            string translated = LocalTranslation(groupName) + "/" + LocalTranslation(categoryName);
            foreach (var pair in c.Value)
            {
                var data = pair.Value;
                var mod = lookup.Resolve(pair.Key);
                string name = (data.name ?? "").Trim();
                if (name.Length == 0) name = (data.fileName ?? "").Trim();
                string archive = null;
                string zip = mod != null && !String.IsNullOrEmpty(mod.GUID) && StudioLookup.Archive(mod.GUID, out archive)
                    ? System.IO.Path.GetFileName(archive) : null;
                items.Add(new Item { Group = g.Key, Category = c.Key, Slot = pair.Key, Asset = data, Mod = mod,
                    NativePath = native, TranslatedPath = translated, RawName = data.name, ZipName = zip, Archive = archive,
                    TranslatedName = LocalTranslation(name),
                    Bundle = data.bundlePath, Manifest = data.manifest, Name = name.Length == 0 ? "道具 #" + pair.Key : name });
                if ((items.Count & 127) == 0) yield return items.Count;
            }
        }
    }

    void BeginCatalog(bool reread)
    {
        if (catalogBuild != null) return;
        var info = Singleton<Studio.Info>.Instance;
        int count = ItemCount(info);
        if (count == 0)
        {
            if (visible) status = UiText.T("道具目录尚未就绪，请稍后刷新");
            warmAfter = Time.realtimeSinceStartup + .75f;
            return;
        }
        if (reread) ReadLabels();
        warmFailed = false;
        var items = new List<Item>(count);
        StudioLookup.RefreshArchives();
        var lookup = new StudioLookup(typeof(UniversalAutoResolver));
        catalogBuild = new CatalogBuild {
            Source = info.dicItemLoadInfo, Size = count, Items = items,
            ProtectCodes = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("gravydevsupreme.xunity.autotranslator"),
            InventoryPath = System.IO.Path.Combine(PhotoRoot,"catalog.xml"),
            ApprovalPath = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "StudioTagBrowser.approved.xml"),
            SharedPath = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "StudioTagBrowser.shared.xml"),
            Translations = System.IO.Path.Combine(BepInEx.Paths.CachePath, "KK_QuickAccessBox.cache"),
            OriginalLabels = labels, Overrides = aliasOverrides, Lookup = lookup, Capture = CaptureItems(info, items, lookup)
        };
    }

    void Reload(bool reread = false)
    {
        if (catalogBuild != null) return;
        if (annotationExport != null) { status=UiText.T("正在保存目录，请稍后刷新"); return; }
        FlushLabels();
        BeginCatalog(reread);
    }

    void TickCatalog(bool hasCamera)
    {
        if (catalogBuild == null)
        {
            if (catalog.Count != 0 || warmFailed) return;
            if (!hasCamera && !visible)
            {
                if (warmAfter == 0) warmAfter = Time.realtimeSinceStartup + .75f;
                return;
            }
            if (Time.realtimeSinceStartup < warmAfter) return;
            BeginCatalog(false);
            if (catalogBuild == null) return;
        }
        var build = catalogBuild;
        try
        {
            if (build.Capture != null)
            {
                float until = Time.realtimeSinceStartup + (visible ? .004f : .0015f);
                while (build.Capture.MoveNext())
                    if (Time.realtimeSinceStartup >= until) return;
                build.Capture.Dispose();
                build.Capture = null;
                build.PngNames = StudioLookup.PngNames();
                Logger.LogInfo("Sideloader studio lookup: " + build.Lookup.Mode);
                if (!build.Lookup.Available) build.InventoryPath = null;
                if (!ThreadPool.QueueUserWorkItem(build.Index)) build.Index(null);
                return;
            }
            // A user may have queued a manual preview on the previous page
            // while refreshing. Let that write finish before replacing its items.
            if (!build.Done || previewEdits.Count != 0) return;
            catalogBuild = null;
            if (build.Error != null) throw build.Error;
            var info = Singleton<Studio.Info>.Instance;
            // A scene change, label edit, or late mod registration supersedes this snapshot.
            if (info == null || !ReferenceEquals(build.Source, info.dicItemLoadInfo) ||
                !ReferenceEquals(build.OriginalLabels, labels) || ItemCount(info) != build.Size ||
                build.Items.Count + build.Collapsed != build.Size)
            {
                BeginCatalog(false);
                return;
            }
            PublishCatalog(build);
            warmFailed = false;
        }
        catch (Exception e)
        {
            catalogBuild = null;
            warmFailed = true;
            Report(UiText.T("读取道具失败，请刷新目录"), e);
        }
    }

    void PublishCatalog(CatalogBuild build)
    {
        recentQueries.Clear();
        catalogSource = build.Source;
        catalogSourceSize = build.Size;
        catalog.Clear();
        catalog.AddRange(build.Items);
        byKey = build.ByKey;
        sharedKeys = build.SharedKeys;
        labels = build.Labels;
        sortedPreviewQueue = build.Queue;
        recentCount = recentKeys.Count(byKey.ContainsKey);
        authors = build.Authors;
        itemAuthorMap = build.AuthorMap;
        itemModMap = build.ModMap;
        RestoreAuthorScope();
        categoryCounts = build.Counts;
        untaggedCount = build.Untagged;
        previewIndexed = 0;
        previewKeys.Clear();
        if (FullPreviewPending)
        {
            var queue = PreviewQueue();
            if (queue.Select(i => i.Key).SequenceEqual(fullPreviewItems.Select(i => i.Key)))
                fullPreviewItems = queue;
            else
            {
                fullPreviewItems = new Item[0];
                fullProcessed = 0;
                fullPreviewRunning = false;
            }
            pendingCachePath = null;
        }
        batchSelection.IntersectWith(byKey.Keys);
        picker = null;
        deletingCategory = null;
        CloseCategoryPalette();
        CloseViewer();
        angleItem = aliasItem = null;
        previews.Clear();
        previews.ReplacePackagedIndex(build.Packaged);
        selectedItem = null;
        previewEdits.Clear();
        Filter();
        if (writable) status = catalog.Count == 0 ? UiText.T("尚无道具，请等工作室加载完再刷新") : "";
        delta = build.Changes ?? new Delta();
        if (delta.Write && annotationExport == null) StartAnnotationExport(false);
        if (delta.Fresh) status=delta.Message;
        if (build.Changes!=null && firstInventory)
        {
            firstInventory=false;
            if(readMode.Value==2) Acknowledge(delta.Restored.ToArray());
        }
        noStudioMapping = !build.Lookup.Available;
        if (noStudioMapping)
            build.AnnotationWarning = UiText.T("Sideloader 未提供道具映射，暂用原生目录。请更新 KK BepisPlugins 后重启工作室。");
        if (build.AnnotationWarning != null) { status = build.AnnotationWarning; Logger.LogWarning(build.AnnotationWarning); }
    }

    static void BuildAuthors(List<Item> catalog, out List<AuthorGroup> authors,
        out Dictionary<Item, AuthorGroup> itemAuthorMap, out Dictionary<Item, ModGroup> itemModMap)
    {
        authors = new List<AuthorGroup>();
        itemAuthorMap = new Dictionary<Item, AuthorGroup>(catalog.Count);
        itemModMap = new Dictionary<Item, ModGroup>(catalog.Count);
        foreach (var group in catalog.GroupBy(AuthorName, IgnoreCase))
        {
            var author = new AuthorGroup {
                Key = "author/" + group.Key,
                Name = group.Key.Length == 0 ? "未标注作者" : group.Key,
                Items = group.ToArray(),
                Mods = group.GroupBy(i => i.Mod != null && !String.IsNullOrEmpty(i.Mod.GUID) ?
                    "mod/" + i.Mod.GUID : "source/" + ModName(i), IgnoreCase)
                    .Select(mod => new ModGroup {
                        Key = "mod/" + group.Key.Length + "/" + group.Key + "/" + mod.Key,
                        Name = ModName(mod.First()), Items = mod.ToArray()
                    })
                    .OrderBy(mod => mod.Name, IgnoreCase).ToArray()
            };
            authors.Add(author);
            foreach (var it in author.Items) itemAuthorMap[it] = author;
            foreach (var mod in author.Mods)
                foreach (var it in mod.Items) itemModMap[it] = mod;
        }
    }

    sealed class TagCount
    {
        public TagCount Parent;
        public int LastSeen, Total;
    }

    static TagCount TagCounter(Dictionary<string, TagCount> counters, string tag)
    {
        TagCount node;
        if (counters.TryGetValue(tag, out node)) return node;
        node = new TagCount();
        int slash = tag.LastIndexOf('/');
        if (slash > 0) node.Parent = TagCounter(counters, tag.Substring(0, slash));
        counters.Add(tag, node);
        return node;
    }

    static Dictionary<string, int> CountCategories(List<Item> catalog, Dictionary<string, string[]> labels,
        out int untagged)
    {
        var counters = new Dictionary<string, TagCount>(IgnoreCase);
        untagged = 0;
        for (int i = 0; i < catalog.Count; i++)
        {
            string[] tags;
            labels.TryGetValue(catalog[i].Key, out tags);
            if (catalog[i].Approved != null && catalog[i].Index != null) tags = catalog[i].Index.Labels;
            if (!HasPrimary(tags)) untagged++;
            if (tags == null) continue;
            foreach (var tag in tags)
            {
                if (String.IsNullOrEmpty(tag)) continue;
                for (var node = TagCounter(counters, tag); node != null && node.LastSeen != i + 1; node = node.Parent)
                {
                    node.LastSeen = i + 1;
                    node.Total++;
                }
            }
        }
        return counters.ToDictionary(pair => pair.Key, pair => pair.Value.Total, IgnoreCase);
    }
}
