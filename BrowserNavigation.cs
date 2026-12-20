using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed partial class StudioTagBrowser
{
    // Store the query and an anchor, not a second catalog or any preview textures.
    const int HistoryLimit = 32;
    sealed class Location
    {
        public string Category, Scope, Query, SidebarFilter, Lens;
        public bool Untagged, Recents;
        public SearchChip[] Chips;
        public SortMode Sort;
        public SidebarTab Tab;
        public string[] Expanded, ExpandedAuthors;
        public Vector2 SidebarScroll, ChipScroll, DetailScroll, DetailAngle;
        public int First;
        public Item Anchor, Detail;
    }

    readonly List<Location> history = new List<Location>();
    int? returnIndex;

    void RememberLocation(Item origin)
    {
        if (catalog.Count == 0) return;
        int first = page * pageSize;
        Item anchor = first < results.Count ? results[first] : null;
        Item target = origin ?? selectedItem;
        // A detail window can remain open while paging. Only anchor to a
        // visible item, so going back never jumps to the wrong page.
        for (int i = first; target != null && i < results.Count && i < first + pageSize; i++)
            if (results[i] == target) { anchor = target; break; }
        if (history.Count == HistoryLimit) history.RemoveAt(0);
        history.Add(new Location {
            Lens=lens, Category = browseCategory, Scope = authorScopeKey, Untagged = untagged, Recents = browseRecents,
            Query = search, Chips = searchTags.ToArray(), Sort = sortMode, First = first, Anchor = anchor,
            Tab = sidebarTab, SidebarFilter = sidebarFilter, SidebarScroll = tagScroll, ChipScroll = searchChipScroll,
            Expanded = expanded.ToArray(), ExpandedAuthors = expandedAuthors.Select(a => a.Key).ToArray(),
            Detail = selectedItem, DetailScroll = detailScroll, DetailAngle = detailAngle
        });
    }

    static int FindOrigin(List<Item> items, Item saved)
    {
        if (saved == null) return -1;
        // Refresh replaces Item instances. Different slots can share a tag key.
        return items.FindIndex(i => i == saved || (i.Slot == saved.Slot && i.Key == saved.Key));
    }

    void GoBack()
    {
        if (history.Count == 0) return;
        int last = history.Count - 1;
        var from = history[last];
        history.RemoveAt(last);
        ResetQuery();
        categoryMenu = null;
        contextMenuItem = null;
        browseRecents = from.Recents;
        untagged = from.Untagged;
        lens=from.Lens;
        var paths = new HashSet<string>(CategoryPaths(tagTree), IgnoreCase);
        browseCategory = from.Category != null && paths.Contains(from.Category) ? from.Category : null;
        search = from.Query;
        searchTags.AddRange(from.Chips.Where(c => c.Path == null || paths.Contains(c.Path)));
        searchChipScroll = from.ChipScroll;
        scrollToNewSearchTag = false;
        authorScopeKey = from.Scope;
        RestoreAuthorScope();
        sidebarTab = from.Tab;
        sidebarFilter = from.SidebarFilter;
        expanded.Clear();
        expanded.UnionWith(from.Expanded.Where(paths.Contains));
        expandedAuthors.Clear();
        var open = new HashSet<string>(from.ExpandedAuthors, IgnoreCase);
        foreach (var author in authors)
            if (open.Contains(author.Key)) expandedAuthors.Add(author);
        tagScroll = from.SidebarScroll;
        if (sortMode != from.Sort) uiStateDirty = true;
        sortMode = from.Sort;
        Filter();

        int index = FindOrigin(results, from.Anchor);
        int position = index >= 0 ? index : from.First;
        page = BrowserLayout.PageFor(position, pageSize, results.Count);
        // The next Layout may have a different tile count after restoring chips.
        returnIndex = position;
        int detail = batchMode ? -1 : FindOrigin(catalog, from.Detail);
        selectedItem = detail < 0 ? null : catalog[detail];
        detailScroll = from.DetailScroll;
        detailAngle = from.DetailAngle;
        detailStatus = "";
        detailHasOverride = selectedItem != null && previews != null &&
            previews.HasManualPreview(selectedItem.Key, selectedItem.Asset, selectedItem.Mod);
        showDetailOnTop = selectedItem != null;
    }
}
