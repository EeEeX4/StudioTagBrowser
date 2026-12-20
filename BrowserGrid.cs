using System;
using System.Linq;
using UnityEngine;

public sealed partial class StudioTagBrowser
{
    Item hoverCandidate;
    float hoverSince;
    int selectionControl;

    void DrawContextMenu()
    {
        var item = contextMenuItem;
        if (item == null) return;
        const float w = 182, rowH = 29, pad = 7;
        bool hasMod = item.Mod != null && itemModMap.ContainsKey(item);
        int rows = (hasMod ? 5 : 4)+(item.Change==null ? 0 : 1);
        float h = pad * 2 + rows * rowH;
        contextMenuRect = OnScreen(new Rect(contextMenuPos.x, contextMenuPos.y, w, h));
        int menuId = GetInstanceID() ^ 0x04000000;
        GUI.Window(menuId, contextMenuRect, id =>
        {
            DrawRoundedFill(new Rect(0, 0, w, h), BrowserTheme.Header);
            float y = pad;
            if (GUI.Button(new Rect(pad, y, w - pad * 2, rowH - 2), UiText.T("放入场景"), theme.Primary))
            {
                SpawnItem(item);
                contextMenuItem = null;
            }
            y += rowH;
            bool fav = IsFavorite(item);
            GUI.enabled = writable;
            if (GUI.Button(new Rect(pad, y, w - pad * 2, rowH - 2), fav ? UiText.T("★ 取消收藏") : UiText.T("☆ 加入收藏")))
            {
                ToggleFavorite(item);
                contextMenuItem = null;
            }
            y += rowH;
            GUI.enabled = true;
            if (item.Change!=null)
            {
                if(ActionButton(new Rect(pad,y,w-pad*2,rowH-2),UiText.T("标记已读"),catalogBuild==null,theme.Chip))
                {MarkRead(item.Key);contextMenuItem=null;}
                y+=rowH;
            }
            if (hasMod)
            {
                if (GUI.Button(new Rect(pad, y, w - pad * 2, rowH - 2), UiText.T("查看同 MOD 道具")))
                {
                    JumpToMod(item);
                    contextMenuItem = null;
                }
                y += rowH;
            }
            GUI.enabled = writable;
            if (GUI.Button(new Rect(pad, y, w - pad * 2, rowH - 2), UiText.T("编辑类别...")))
            {
                OpenCategoryPicker(item);
                contextMenuItem = null;
            }
            y += rowH;
            GUI.enabled = previewEdits.Count == 0;
            if (GUI.Button(new Rect(pad, y, w - pad * 2, rowH - 2), UiText.T("按模型重生成缩略图")))
            {
                QueuePreviewEdits(new[] { item }, false, false);
                contextMenuItem = null;
            }
            GUI.enabled = true;
        }, GUIContent.none, GUIStyle.none);
        GUI.BringWindowToFront(menuId);
    }

    void DrawHoverTooltip()
    {
        var item = hoveredItem;
        if (item == null) return;
        if (hoverCandidate != item)
        {
            hoverCandidate = item;
            hoverSince = Time.realtimeSinceStartup;
        }
        if (Time.realtimeSinceStartup - hoverSince < .35f) return;
        string[] tags;
        tags = item.Index.Labels;
        string author = AuthorName(item);
        string text = item.Title + (item.DisplayName != item.Name ? UiText.T("\n原名：") + item.Name : "") + "\nMOD: " + DisplaySource(item) + (author.Length > 0 ? " (" + author + ")" : "");
        if (tags != null && tags.Length > 0)
        {
            string joined = UiText.Join(" · ", tags);
            if (joined.Length > 90) joined = joined.Substring(0, 90) + "…";
            text += UiText.T("\n标签: ") + joined;
        }
        DrawTooltip(text, hoveredPos);
    }

    void DrawTooltip(string text, Vector2 pos)
    {
        var content = new GUIContent(text);
        float w = Mathf.Min(330, Mathf.Max(110, theme.Tooltip.CalcSize(content).x + 22));
        float h = theme.Tooltip.CalcHeight(content, w - 20) + 16;
        float x = pos.x + 15 + w > Screen.width ? pos.x - w - 12 : pos.x + 15;
        float y = pos.y + 18 + h > Screen.height ? pos.y - h - 12 : pos.y + 18;
        var rect = OnScreen(new Rect(x, y, w, h));
        DrawRoundedFill(rect, BrowserTheme.Edge);
        DrawRoundedFill(new Rect(rect.x + 1, rect.y + 1, w - 2, h - 2), BrowserTheme.Well);
        GUI.Label(new Rect(rect.x + 10, rect.y + 8, w - 20, h - 16), content, theme.Tooltip);
    }

    bool TrackBoxSelection(Rect bounds)
    {
        int control = GUIUtility.GetControlID(701231, FocusType.Passive);
        var evt = Event.current;
        switch (evt.GetTypeForControl(control))
        {
            case EventType.MouseDown:
                if (evt.button != 0 || !bounds.Contains(evt.mousePosition)) break;
                GUIUtility.hotControl = selectionControl = control;
                boxSelecting = true;
                boxMoved = false;
                boxStart = boxEnd = evt.mousePosition;
                evt.Use();
                break;
            case EventType.MouseDrag:
            case EventType.MouseUp:
                if (GUIUtility.hotControl != control || !boxSelecting) break;
                boxEnd = new Vector2(Mathf.Clamp(evt.mousePosition.x, 0, bounds.width),
                    Mathf.Clamp(evt.mousePosition.y, 0, bounds.height));
                boxMoved |= (boxEnd - boxStart).sqrMagnitude >= 25;
                bool finished = evt.type == EventType.MouseUp;
                evt.Use();
                if (finished)
                {
                    GUIUtility.hotControl = selectionControl = 0;
                    boxSelecting = false;
                    return true;
                }
                break;
        }
        return false;
    }

    void DrawGrid()
    {
        var grid = GridRect;
        var evt = Event.current;
        if (!boxSelecting && evt.type == EventType.ScrollWheel && grid.Contains(evt.mousePosition))
        {
            if (evt.delta.y > 0 && page + 1 < PageCount) { page++; evt.Use(); }
            else if (evt.delta.y < 0 && page > 0) { page--; evt.Use(); }
        }
        if (results.Count == 0)
        {
            float cy = grid.center.y;
            if (catalogBuild != null)
            {
                GUI.Label(new Rect(grid.x, cy - 14, grid.width, 28), UiText.T("正在整理道具目录…"), theme.Empty);
                return;
            }
            if(lens=="缺预览图" && previewIndexed<catalog.Count)
            {
                GUI.Label(new Rect(grid.x,cy-16,grid.width,32),UiText.T("检查缩略图  ")+previewIndexed+" / "+catalog.Count,theme.Empty);
                return;
            }
            bool emptyCatalog = catalog.Count == 0;
            GUI.Label(new Rect(grid.x, cy - 32, grid.width, 26),
                emptyCatalog ? (warmFailed ? UiText.T("读取道具失败，请查看下方错误详情") : UiText.T("工作室道具目录尚未就绪")) : UiText.T("没有匹配的道具"), theme.Empty);
            if (GUI.Button(new Rect(grid.center.x - 58, cy + 4, 116, 26), emptyCatalog ? UiText.T("刷新目录") : Scoped && search.Length>0 ? UiText.T("在全库中搜索") : UiText.T("查看全部道具")))
            {
                if (emptyCatalog) Reload(true);
                else if(Scoped && search.Length>0)SwitchScope();else Browse();
            }
            return;
        }
        int size = layout.ImageSize;
        int start = page * pageSize;
        GUI.BeginGroup(grid);
        bool commit = batchMode && TrackBoxSelection(new Rect(0, 0, grid.width, grid.height));
        var box = Rect.MinMaxRect(Mathf.Min(boxStart.x, boxEnd.x), Mathf.Min(boxStart.y, boxEnd.y),
            Mathf.Max(boxStart.x, boxEnd.x), Mathf.Max(boxStart.y, boxEnd.y));
        for (int index = 0; index < pageSize && start + index < results.Count; index++)
        {
            int itemIndex = start + index;
            var item = results[itemIndex];
            float x = layout.GridInset + index % layout.Columns * (layout.CardWidth + BrowserLayout.Gap);
            float y = index / layout.Columns * (layout.CardHeight + BrowserLayout.Gap);
            var card = new Rect(x, y, layout.CardWidth, layout.CardHeight);
            if (evt.type == EventType.Repaint && card.Contains(evt.mousePosition))
            {
                hoveredItem = item;
                hoveredPos = GUIUtility.GUIToScreenPoint(evt.mousePosition);
            }
            if (evt.rawType==EventType.MouseDown && evt.button==0 && card.Contains(evt.mousePosition) && (!batchMode || batchSelection.Contains(item.Key)))
            {dragCandidate=item;dragStart=GUIUtility.GUIToScreenPoint(evt.mousePosition)-window.position;}
            if(!batchMode && evt.type!=EventType.Repaint)CardActions(card,item);
            if (!batchMode && evt.type == EventType.MouseDown && card.Contains(evt.mousePosition))
            {
                if (evt.button == 1)
                {
                    contextMenuItem = item;
                    contextMenuPos = GUIUtility.GUIToScreenPoint(evt.mousePosition);
                    evt.Use();
                }
                else if (evt.button == 2)
                {
                    SpawnItem(item);
                    evt.Use();
                }
            }
            if (commit && dropPath==null && (boxMoved ? card.Overlaps(box) : card.Contains(boxStart) && card.Contains(boxEnd)))
            {
                if (!boxMoved && evt.shift && lastBatchClickIndex >= 0 && lastBatchClickIndex < results.Count)
                {
                    int lo = Math.Min(lastBatchClickIndex, itemIndex);
                    int hi = Math.Max(lastBatchClickIndex, itemIndex);
                    for (int k = lo; k <= hi; k++) batchSelection.Add(results[k].Key);
                }
                else if (!batchSelection.Add(item.Key) && !boxMoved)
                {
                    batchSelection.Remove(item.Key);
                }
                if (!boxMoved) lastBatchClickIndex = itemIndex;
            }
            bool marked = batchMode && (batchSelection.Contains(item.Key) || (boxSelecting && boxMoved && card.Overlaps(box)));
            bool selected = marked || selectedItem == item;
            if (batchMode)
                DrawRoundedFill(card, card.Contains(evt.mousePosition) ? BrowserTheme.Hover : BrowserTheme.Panel);
            else if (GUI.Button(card, GUIContent.none, theme.Cell))
            {
                contextMenuItem = null;
                float now = Time.realtimeSinceStartup;
                bool isDoubleClick = cfgDoubleClickAdd != null && cfgDoubleClickAdd.Value &&
                    lastClickedItem == item && now - lastClickTime <= 0.35f;
                if (selectedItem != item)SelectDetail(item);
                showDetailOnTop = true;
                if (isDoubleClick)
                {
                    SpawnItem(item);
                    lastClickedItem = null;
                }
                else
                {
                    lastClickedItem = item;
                    lastClickTime = now;
                }
            }
            if (evt.type != EventType.Repaint) continue;
            if (selected)
            {
                DrawRoundedFill(card, BrowserTheme.Teal);
                DrawRoundedFill(new Rect(x + 2, y + 2, card.width - 4, card.height - 4), BrowserTheme.Active);
            }
            DrawPreview(new Rect(x + 4, y + 4, (viewMode==2?size:card.width) - 8, size - 6), item);
            if(item.Change!=null || item.Conflict)
            {
                var mark=new Rect(x+5,y+5,34,19);
                DrawRoundedFill(mark,BrowserTheme.Active);
                GUI.Label(mark,item.Conflict?UiText.T("冲突"):item.Change=="changed"?UiText.T("更新"):UiText.T("新增"),theme.Accent);
            }
            if (IsFavorite(item))
            {
                var star = new Rect(card.xMax - 24, y + 5, 19, 19);
                DrawRoundedFill(star, BrowserTheme.Well);
                GUI.Label(star, "★", theme.Star);
            }
            if (marked)
            {
                var badge = new Rect(x + 5, y + 5, 21, 19);
                DrawRoundedFill(badge, BrowserTheme.Active);
                GUI.Label(badge, "✓", theme.Accent);
            }
            if(viewMode==2)
            {
                float startText=x+size+7, available=Math.Max(60,card.width-size-15-(card.Contains(evt.mousePosition)?138:30));
                GUI.Label(new Rect(startText,y+4,available,24),item.Title,theme.Heading);
                GUI.Label(new Rect(startText,y+28,available,22),DisplaySource(item)+"   /   "+item.NativePath,theme.Muted);
                if(size>=77)GUI.Label(new Rect(startText,y+50,available,21),UiText.Join("    ",item.Index.Labels??new string[0]),theme.Muted);
            }
            CardActions(card,item);
            if(viewMode!=0)continue;
            var caption = new Rect(x + 4, y + size, card.width - 8, layout.CaptionHeight - 3);
            bool wrap = layout.CaptionHeight == BrowserLayout.Caption;
            var style = wrap ? theme.Caption : theme.CompactCaption;
            GUI.Label(caption, FitCaption(item, caption, style, wrap), style);
        }
        if (batchMode && boxSelecting && boxMoved) FillRect(box, new Color(.22f, .8f, .73f, .27f));
        GUI.EndGroup();
    }

    static string FitCaption(Item item, Rect rect, GUIStyle style, bool wrap)
    {
        int width = (int)rect.width;
        int lines = wrap ? 2 : 1;
        if (item.Caption != null && item.CaptionWidth == width && item.CaptionLines == lines) return item.Caption;
        item.CaptionWidth = width;
        item.CaptionLines = lines;
        string name = item.Title.Replace('\n', ' ').Replace('\r', ' ');
        var content = new GUIContent(name);
        if (wrap ? style.CalcHeight(content, width) <= rect.height : style.CalcSize(content).x <= width)
            return item.Caption = name;
        int lo = 0, hi = name.Length;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            content.text = name.Substring(0, mid).TrimEnd() + "…";
            if (wrap ? style.CalcHeight(content, width) <= rect.height : style.CalcSize(content).x <= width)
                lo = mid;
            else hi = mid;
        }
        if (lo > 0 && Char.IsHighSurrogate(name[lo - 1])) lo--;
        return item.Caption = name.Substring(0, lo).TrimEnd() + "…";
    }

    void DrawPreview(Rect rect, Item item)
    {
        if (Event.current.type != EventType.Repaint) return;
        var image = previews.Get(item.Key);
        DrawRoundedFill(rect, BrowserTheme.Well);
        if (image != null) GUI.DrawTexture(rect, image, ScaleMode.ScaleToFit);
        else GUI.Label(rect, previews.Contains(item.Key) ? UiText.T("无预览") :
            deferred.Contains(item) ? UiText.T("悬停补图") : fullPreviewRunning && missingPreviews.ContainsKey(item) ? UiText.T("排队中") : UiText.T("载入中"), theme.Hint);
    }
}
