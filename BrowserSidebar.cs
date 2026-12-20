using System;
using UnityEngine;

public sealed partial class StudioTagBrowser
{
    void SetSidebarFilter(string value)
    {
        if (value == sidebarFilter) return;
        sidebarFilter = value;
        categoryMenu = null;
        sidebarDirty = true;
        tagScroll = Vector2.zero;
    }

    void SetSidebarTab(SidebarTab tab)
    {
        sidebarTab = tab;
        categoryMenu = null;
        sidebarDirty = true;
        tagScroll = Vector2.zero;
    }

    static bool TagMatchesFilter(TagNode node, string filter)
    {
        if (UiText.Category(node.Path).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
            node.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
            node.Path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        foreach (var child in node.Children)
            if (TagMatchesFilter(child, filter)) return true;
        return false;
    }

    void AddTagRows(TagNode node, int depth, string filter = "")
    {
        bool filtering = filter.Length > 0;
        if (filtering && !TagMatchesFilter(node, filter)) return;
        sidebarRows.Add(new SidebarRow { Kind = SidebarKind.Tag, Tag = node, Depth = depth });
        if (IgnoreCase.Equals(categoryMenu, node.Path))
        {
            sidebarRows.Add(new SidebarRow { Kind = SidebarKind.EditMenu, Tag = node });
            sidebarRows.Add(new SidebarRow { Kind = SidebarKind.ManageMenu, Tag = node });
        }
        if (filtering || expanded.Contains(node.Path))
            foreach (var child in node.Children) AddTagRows(child, depth + 1, filter);
    }

    void BuildSidebarRows()
    {
        if (!sidebarDirty) return;
        sidebarDirty = false;
        sidebarRows.Clear();
        string filter = sidebarFilter.Trim();
        if(sidebarTab==SidebarTab.Mods)
        {
            foreach(var author in authors)
                foreach(var mod in author.Mods)
                    if(filter.Length==0||mod.Name.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0||
                        author.Name.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0)
                        sidebarRows.Add(new SidebarRow{Kind=SidebarKind.Mod,Author=author,Mod=mod});
            sidebarRows.Sort((a,b)=>IgnoreCase.Compare(a.Mod.Name,b.Mod.Name));
            return;
        }
        if (sidebarTab != SidebarTab.Authors)
        {
            foreach (var node in tagTree.Children)
                if (sidebarTab != SidebarTab.Custom || customCategories.Contains(node.Path))
                    AddTagRows(node, 0, filter);
            return;
        }
        foreach (var author in authors)
        {
            bool includeAll = filter.Length == 0 || author.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
            bool added = includeAll;
            if (added) sidebarRows.Add(new SidebarRow { Kind = SidebarKind.Author, Author = author });
            if (filter.Length == 0 && !expandedAuthors.Contains(author)) continue;
            foreach (var mod in author.Mods)
            {
                if (!includeAll && mod.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!added) sidebarRows.Add(new SidebarRow { Kind = SidebarKind.Author, Author = author });
                added = true;
                sidebarRows.Add(new SidebarRow { Kind = SidebarKind.Mod, Author = author, Mod = mod });
            }
        }
    }

    bool DrawSidebarRow(SidebarRow row, Rect box, bool pinned)
    {
        if (row.Kind == SidebarKind.EditMenu || row.Kind == SidebarKind.ManageMenu)
        {
            DrawCategoryMenu(row, box);
            return false;
        }
        bool source = row.Kind != SidebarKind.Tag;
        var tag = row.Tag;
        var author = row.Author;
        var mod = row.Mod;
        var items = !source ? null : mod == null ? author.Items : mod.Items;
        string name = !source ? (UiText.Language==0 ? tag.Name : UiText.Leaf(tag.Path)) : mod == null ? (author.Name=="未标注作者"?UiText.T(author.Name):author.Name) : mod.Name;
        string path = !source ? tag.Path : mod == null ? author.Name : author.Name + " / " + mod.Name;
        bool selected = source ? ReferenceEquals(items, authorScope) : IgnoreCase.Equals(tag.Path, browseCategory);
        bool children = source ? mod == null && author.Mods.Length > 0 : tag.Children.Count > 0;
        bool custom = !source && customCategories.Contains(tag.Path);
        int depth = source ? (mod == null || sidebarTab==SidebarTab.Mods ? 0 : 1) : row.Depth;
        bool filtering = sidebarFilter.Trim().Length > 0;
        bool open = filtering || (source ? expandedAuthors.Contains(author) : expanded.Contains(tag.Path));
        int count = 0;
        if (source) count = items.Length;
        else categoryCounts.TryGetValue(tag.Path, out count);

        if (pinned) FillRect(box, BrowserTheme.Header);
        if(!source && draggingCard && box.Contains(Event.current.mousePosition) && writable && path!=FavoriteTag)
        {
            dropPath=path;DrawRoundedFill(box,BrowserTheme.Active);
        }
        if (selected) DrawRoundedFill(box, BrowserTheme.Active);
        box.xMin += Mathf.Min(depth * 12, box.width - (custom ? 120 : 96));
        if (children)
        {
            if (ActionButton(new Rect(box.x, box.y, 21, box.height), open ? "−" : "+", !filtering, theme.Ghost))
            {
                if (source)
                {
                    if (open) expandedAuthors.Remove(author);
                    else expandedAuthors.Add(author);
                }
                else if (open) expanded.Remove(tag.Path);
                else expanded.Add(tag.Path);
                sidebarDirty = true;
                return open && depth == 0;
            }
        }
        box.xMin += 21;
        if (custom)
        {
            if (ActionButton(new Rect(box.xMax - 21, box.y, 21, box.height), "...", writable, theme.Ghost))
            {
                categoryMenu = IgnoreCase.Equals(categoryMenu, tag.Path) ? null : tag.Path;
                sidebarDirty = true;
            }
            box.xMax -= 22;
        }
        Color32 color;
        if (custom && categoryColors.TryGetValue(tag.Path, out color))
        {
            DrawRoundedFill(new Rect(box.x, box.y + 4, 5, box.height - 8), color);
            box.xMin += 6;
        }
        string number = count.ToString();
        float countWidth = 5 + number.Length * 7;
        bool clicked = GUI.Button(box, new GUIContent("", (source ? path : UiText.Category(path)) + "  (" + number + ")"), theme.Row);
        GUI.Label(new Rect(box.x + 3, box.y, Mathf.Max(1, box.width - countWidth - 7), box.height), name);
        GUI.Label(new Rect(box.xMax - countWidth - 3, box.y, countWidth, box.height), number, theme.Count);
        if (!clicked) return false;
        if (appendSearchTag)
        {
            if (source) AddSearchTag(path, mod == null ? author.Key : mod.Key, items);
            else AddSearchTag(path);
        }
        else if (source)
        {
            SwitchScope(null,false,false,path,mod==null?author.Key:mod.Key,items);
            if (mod == null) expandedAuthors.Add(author);
        }
        else
        {
            SwitchScope(path);
            if (children) expanded.Add(path);
        }
        sidebarDirty = true;
        return false;
    }

    void DrawCategoryMenu(SidebarRow row, Rect box)
    {
        string path = row.Tag.Path;
        float width = (box.width - 3) * .5f;
        var left = new Rect(box.x, box.y, width, box.height);
        var right = new Rect(box.x + width + 3, box.y, width, box.height);
        if (row.Kind == SidebarKind.EditMenu)
        {
            if (GUI.Button(left, UiText.T("重命名"))) EditCategory(path, false);
            if (GUI.Button(right, UiText.T("新建子类"))) EditCategory(path, true);
            return;
        }
        if (GUI.Button(left, UiText.T("设置颜色")) && writable)
            OpenCategoryPalette(path);
        if (GUI.Button(right, UiText.T("删除"), theme.Danger)) ConfirmDeleteCategory(path);
    }

    static Vector2 DrawTreeRows(Rect view, Vector2 scroll, int count, Func<int, bool> isRoot, Func<int, Rect, bool, bool> drawRow)
    {
        if (count == 0 || view.height < 1) return Vector2.zero;
        float contentHeight = SidebarRowHeight * count;
        bool overflows = contentHeight > view.height;
        float width = view.width - (overflows ? GUI.skin.verticalScrollbar.fixedWidth + 3 : 0);
        scroll.y = Mathf.Clamp(scroll.y, 0, Mathf.Max(0, contentHeight - view.height));
        scroll = GUI.BeginScrollView(view, scroll, new Rect(0, 0, width, contentHeight),
            false, overflows, GUIStyle.none, GUI.skin.verticalScrollbar);
        int start = Mathf.Clamp(Mathf.FloorToInt(scroll.y / SidebarRowHeight), 0, count - 1);
        int root = start;
        while (root > 0 && !isRoot(root)) root--;
        int next = root + 1;
        while (next < count && !isRoot(next)) next++;
        float covered = view.height >= SidebarRowHeight * 2 && isRoot(root) && scroll.y > root * SidebarRowHeight ?
            Mathf.Clamp(next * SidebarRowHeight - scroll.y, 0, SidebarRowHeight) : 0;
        float clipY = scroll.y + covered;
        int end = Mathf.Min(count, Mathf.CeilToInt((scroll.y + view.height) / SidebarRowHeight));
        int collapsed = -1;
        GUI.BeginGroup(new Rect(0, clipY, width, view.height - covered));
        for (int i = start; i < end; i++)
        {
            float top = i * SidebarRowHeight;
            if (top + SidebarRowHeight <= clipY) continue;
            if (drawRow(i, new Rect(3, top - clipY + 1, width - 6, SidebarRowHeight - 2), false))
                collapsed = i;
        }
        GUI.EndGroup();
        GUI.EndScrollView();
        if (covered > 0)
        {
            GUI.BeginGroup(new Rect(view.x, view.y, width, covered));
            if (drawRow(root, new Rect(3, covered - SidebarRowHeight + 1, width - 6, SidebarRowHeight - 2), true))
                collapsed = root;
            GUI.EndGroup();
        }
        if (collapsed >= 0) scroll.y = Mathf.Min(scroll.y, collapsed * SidebarRowHeight);
        return scroll;
    }

    bool QuickLink(Rect box, string title, int count, bool selected)
    {
        var caption = new GUIContent(title + " " + count, title + "  (" + count + ")");
        if (theme.Nav.CalcSize(caption).x > box.width) caption.text = title;
        return GUI.Toggle(box, selected, caption, theme.Nav) != selected;
    }

    void DrawSidebar()
    {
        float x = BrowserLayout.Margin, y = layout.BodyTop + 6, w = layout.Sidebar;
        float h = layout.BodyBottom - y - 6;
        var area = new Rect(x, y, w, h);
        var evt = Event.current;
        if (evt.type == EventType.MouseDown)
            appendSearchTag = evt.button == 0 && evt.control && area.Contains(evt.mousePosition);
        bool release = evt.rawType == EventType.MouseUp && evt.button == 0;
        float half = (w - 4) * .5f;
        bool compact = h < 186;
        float quickHeight = compact ? 20 : 26;
        int favoriteCount;
        categoryCounts.TryGetValue(FavoriteTag, out favoriteCount);
        if (QuickLink(new Rect(x, y, half, quickHeight), UiText.T("全部"), catalog.Count,
            !Scoped)) SwitchScope();
        if (QuickLink(new Rect(x + half + 4, y, half, quickHeight), UiText.T("收藏"), favoriteCount, IgnoreCase.Equals(browseCategory, FavoriteTag)))
        {
            if (appendSearchTag) AddSearchTag(FavoriteTag);
            else SwitchScope(FavoriteTag);
        }
        y += quickHeight + 3;
        if (QuickLink(new Rect(x, y, half, quickHeight), UiText.T("最近"), recentCount, browseRecents)) SwitchScope(recent: true);
        if (QuickLink(new Rect(x + half + 4, y, half, quickHeight), UiText.T("未分类"), untaggedCount, untagged)) SwitchScope(unassigned:true);
        y += quickHeight + (compact ? 3 : 9);
        if(h>245)
        {
            if(GUI.Button(new Rect(x,y,w,27),UnreadCount>0 ? UiText.T("新增 ")+(delta.Added+delta.Accessories)+UiText.T("   /   更新 ")+delta.Updated+"   ›":UiText.T("常用搜索与管理    ›"),theme.Chip))libraryPopup=true;
            y+=34;
        }
        float third = (w - 6) / 4;
        for (int i = 0; i < 4; i++)
        {
            bool chosen = i == (int)sidebarTab;
            string name = i == 0 ? UiText.T("分类") : i == 1 ? UiText.T("作者") : i==2?UiText.T("自建"):"MOD";
            if (GUI.Toggle(new Rect(x + i * (third + 2), y, third, 24), chosen, name, theme.Ghost) != chosen)
                SetSidebarTab((SidebarTab)i);
        }
        y += compact ? 26 : 29;
        if (compact && ActionButton(new Rect(x + w - 26, y, 26, 24), "+", writable, theme.Nav)) EditCategory("", true);
        var filterRect = new Rect(x, y, w - (compact ? 29 : 0), 24);
        if (sidebarFilter.Length > 0)
        {
            if (GUI.Button(new Rect(filterRect.xMax - 23, y, 23, 24), "×", theme.Ghost))
            {
                SetSidebarFilter("");
                RequestBlur();
            }
            filterRect.xMax -= 24;
        }
        GUI.SetNextControlName("StudioTagSidebarFilter");
        SetSidebarFilter(GUI.TextField(filterRect, sidebarFilter, 64));
        if (sidebarFilter.Length == 0 && GUI.GetNameOfFocusedControl() != "StudioTagSidebarFilter")
            GUI.Label(new Rect(x + 8, y, w - 12, 24), sidebarTab == SidebarTab.Authors || sidebarTab==SidebarTab.Mods ? UiText.T("查找作者 / MOD") : UiText.T("查找分类"), theme.Muted);
        y += compact ? 26 : 30;
        float footer = area.yMax - (compact ? 0 : 30);
        var view = new Rect(x, y, w, Mathf.Max(1, footer - y));
        BuildSidebarRows();
        if (sidebarRows.Count == 0)
            GUI.Label(view, sidebarTab == SidebarTab.Custom && sidebarFilter.Length == 0 ? UiText.T("暂无自建分类") : UiText.T("没有匹配项"), theme.Hint);
        else tagScroll = DrawTreeRows(view, tagScroll, sidebarRows.Count, i => sidebarRows[i].IsRoot,
            (i, box, pinned) => DrawSidebarRow(sidebarRows[i], box, pinned));
        if(!compact)
        {
            if(ActionButton(new Rect(x,footer+4,half,26),UiText.T("+ 新分类"),writable))EditCategory("",true);
            if(ActionButton(new Rect(x+half+4,footer+4,half,26),h>245?UiText.T("标注中心"):UiText.T("管理"),catalogBuild==null,theme.Chip))
            { if(h>245)StartAnnotationExport(true);else libraryPopup=true; }
        }
        if (release) appendSearchTag = false;

        var divider = new Rect(x + w + 1, layout.BodyTop, 8, layout.BodyBottom - layout.BodyTop);
        FillRect(new Rect(divider.x + 3, divider.y, 1, divider.height),
            sidebarResizing || divider.Contains(evt.mousePosition) ? BrowserTheme.Teal : BrowserTheme.Line);
        if (evt.type == EventType.MouseDown && evt.button == 0 && divider.Contains(evt.mousePosition))
        {
            sidebarResizing = true;
            sidebarDragOffset = w - evt.mousePosition.x;
            evt.Use();
        }
    }
}
