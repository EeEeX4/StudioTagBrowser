using System;
using System.Linq;
using UnityEngine;

public sealed partial class StudioTagBrowser
{
    bool resetLayoutRequested;

    void OnGUI()
    {
        if (viewerControl != 0 && (!viewerOpen || !visible || StudioUiHidden))
        {
            if (GUIUtility.hotControl == viewerControl) GUIUtility.hotControl = 0;
            viewerControl = 0;
        }
        if (selectionControl != 0 && (!boxSelecting || !visible || StudioUiHidden))
        {
            if (GUIUtility.hotControl == selectionControl) GUIUtility.hotControl = 0;
            selectionControl = 0;
        }
        if (StudioUiHidden || (!visible && !ShowFloatingLauncher)) return;
        if (theme == null) theme = new BrowserTheme(GUI.skin);
        var oldSkin = GUI.skin;
        bool oldEnabled = GUI.enabled;
        try
        {
            GUI.skin = theme.Skin;
            DrawWindows();
        }
        finally
        {
            GUI.skin = oldSkin;
            GUI.enabled = oldEnabled;
        }
    }

    void DrawWindows()
    {
        var evt = Event.current;
        if (evt.type == EventType.MouseDown && (ContainsPanel(evt.mousePosition) || (ShowFloatingLauncher && Launcher.Contains(evt.mousePosition))))
            capturedMouse = true;
        if (coloringCategory != null)
        {
            DrawCategoryPaletteActions();
            return;
        }
        if (ShowFloatingLauncher && !ModalOpen && GUI.Button(Launcher, UiText.T("道具标签")))
            SetVisible(!visible);
        if (!visible) return;
        // The viewer owns wheel and drag input, including over the grid below it.
        if (viewerOpen)
        {
            DrawViewerWindow();
            return;
        }
        if (evt.type == EventType.Layout && resetLayoutRequested)
        {
            resetLayoutRequested = false;
            window = new Rect(90, 70, 940, 640);
            sidebarWidth = 204;
            detailSize = new Vector2(356, 600);
            viewMode=0;
            detailPosition = null;
            thumbnailSize = 2;
            toolsMenuOpen = false;
            uiStateDirty = true;
        }
        window.width = Mathf.Min(Mathf.Max(window.width, BrowserLayout.MinWidth), Screen.width);
        window.height = Mathf.Min(Mathf.Max(window.height, BrowserLayout.MinHeight), Screen.height);
        window.x = Mathf.Clamp(window.x, 0, Screen.width - window.width);
        window.y = Mathf.Clamp(window.y, 0, Screen.height - window.height);
        if (evt.type == EventType.Layout || layout.Capacity < 1) UpdateLayout();
        if (evt.type == EventType.Repaint) hoveredItem = null;
        if (contextMenuItem != null && evt.type == EventType.MouseDown && !contextMenuRect.Contains(evt.mousePosition))
            contextMenuItem = null;
        var prevWin = window;
        window = GUI.Window(GetInstanceID(), window, Draw, GUIContent.none, GUIStyle.none);
        if (window.position != prevWin.position) uiStateDirty = true;
        if (visible && selectedItem != null)
        {
            int detailId = GetInstanceID() ^ int.MaxValue;
            var previous = DetailRect;
            var moved = GUI.Window(detailId, previous, DrawDetail, GUIContent.none, GUIStyle.none);
            if (detailPosition.HasValue || moved.position != previous.position)
            {
                var clamped = OnScreen(moved).position;
                if (!detailPosition.HasValue || detailPosition.Value != clamped)
                {
                    detailPosition = clamped;
                    uiStateDirty = true;
                }
            }
            if (showDetailOnTop)
            {
                GUI.BringWindowToFront(detailId);
                showDetailOnTop = false;
            }
        }
        if (languagePopup) DrawPopup(0x01000000,310,164,DrawLanguage,"Language / 语言 / 言語 / 언어");
        else if (libraryPopup)
            DrawPopup(0x00200000,474,510,ShowLibrary,UiText.T("搜索与道具管理"));
        else if (previewSettings)
            DrawPopup(0x00800000, 454, 385, DrawPreviewSettings, UiText.T("预览、搜索与已读设置"));
        else if (categoryTarget != null)
            DrawPopup(0x02000000, 380, 176, DrawCategoryEditor, creatingCategory ? UiText.T("新建类别") : UiText.T("重命名类别"));
        else if (deletingCategory != null)
            DrawPopup(0x20000000, 400, 185, DrawDeleteConfirmation, UiText.T("删除类别"));
        else if (picker != null)
            DrawPopup(0x40000000, 440, 500, DrawCategoryPicker, picker.RemoveMode ? UiText.T("移除类别") : picker.Batch ? UiText.T("追加类别") : UiText.T("编辑类别"));
        else if (aliasItem != null)
            DrawPopup(0x00400000, 470, 282, DrawAliasEditor, aliasItem.Index.Code ? UiText.T("个人搜索词") : UiText.T("纠正中文别名"));
        else if (angleItem != null)
            DrawPopup(0x08000000, 355, 210, DrawPreviewAngle, UiText.T("缩略图角度"));
        else popupKind = 0;

        if (contextMenuItem != null && !ModalOpen)
            DrawContextMenu();
        else if (!ModalOpen && evt.type == EventType.Repaint && !capturedMouse)
        {
            if (hoveredItem != null && (selectedItem == null || !DetailRect.Contains(hoveredPos)))
                DrawHoverTooltip();
            else if (!String.IsNullOrEmpty(GUI.tooltip) && window.Contains(evt.mousePosition))
                DrawTooltip(GUI.tooltip, evt.mousePosition);
        }
    }

    static Rect OnScreen(Rect rect)
    {
        rect.x = Mathf.Clamp(rect.x, 0, Mathf.Max(0, Screen.width - rect.width));
        rect.y = Mathf.Clamp(rect.y, 0, Mathf.Max(0, Screen.height - rect.height));
        return rect;
    }

    static bool ActionButton(Rect box, string text, bool available, GUIStyle style = null)
    {
        bool old = GUI.enabled;
        GUI.enabled = old && available;
        bool pressed = GUI.Button(box, text, style ?? GUI.skin.button);
        GUI.enabled = old;
        return pressed;
    }

    static void FillRect(Rect rect, Color color)
    {
        if (Event.current.type != EventType.Repaint || rect.width <= 0 || rect.height <= 0) return;
        var previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    void DrawRoundedFill(Rect rect, Color color)
    {
        if (Event.current.type != EventType.Repaint || rect.width <= 0 || rect.height <= 0) return;
        var previous = GUI.color;
        GUI.color = color;
        theme.Fill.Draw(rect, GUIContent.none, false, false, false, false);
        GUI.color = previous;
    }

    void DrawFrame(float width, float height, float headerHeight)
    {
        DrawRoundedFill(new Rect(0, 0, width, height), BrowserTheme.Edge);
        DrawRoundedFill(new Rect(1, 1, width - 2, height - 2), BrowserTheme.Surface);
        DrawRoundedFill(new Rect(1, 1, width - 2, headerHeight - 1), BrowserTheme.Header);
        FillRect(new Rect(1, headerHeight - 1, width - 2, 1), BrowserTheme.Line);
    }

    void Draw(int id)
    {
        var evt = Event.current;
        if (clearFocusRequested)
        {
            GUI.FocusControl("");
            clearFocusRequested = false;
        }
        float w = layout.Width, h = layout.Height;
        DrawFrame(w, h, BrowserLayout.Header);
        DrawRoundedFill(new Rect(12, 12, 5, 22), BrowserTheme.Teal);
        if(w>=600) GUI.Label(new Rect(26, 7, 86, 32), UiText.T("道具浏览器"), theme.Title);
        TrackDrop();
        float searchLeft = w < 600 ? 91 : w < 690 ? 179 : Math.Min(layout.GridX,240);
        if (ActionButton(new Rect(w<600?26:114, 9, 60, 28), UiText.T("‹ 返回"), history.Count > 0,
            history.Count > 0 ? theme.Chip : theme.Ghost)) GoBack();
        bool scoped=Scoped;
        float sw=w<700?48:76;
        if(GUI.Button(new Rect(searchLeft,9,sw,28),new GUIContent(scoped?(sw<60?UiText.T("范围"):UiText.T("当前范围")):UiText.T("全库"),scoped?UiText.T("保留关键词，切到全库搜索"):UiText.T("查看搜索历史、收藏与管理")),scoped?theme.Chip:theme.Nav))
        {
            if(scoped)SwitchScope();else libraryPopup=true;
        }
        DrawSearch(new Rect(searchLeft+sw+4,9,w-searchLeft-sw-232,28));
        if (GUI.Button(new Rect(w-220,9,55,28),new GUIContent(UiText.Names[UiText.Language],"Language / 语言 / 言語 / 언어"),theme.Chip)) languagePopup = true;
        if (GUI.Toggle(new Rect(w - 160, 9, 60, 28), batchMode, batchMode ? UiText.T("退出多选") : UiText.T("多选"), theme.Nav) != batchMode)
        {
            batchMode = !batchMode;
            boxSelecting = false;
            lastBatchClickIndex = -1;
            selectedItem = lastClickedItem = null;
            if (!batchMode) batchSelection.Clear();
            RequestBlur();
        }
        if (GUI.Toggle(new Rect(w - 94, 9, 49, 28), toolsMenuOpen, UiText.T("工具"), theme.Nav) != toolsMenuOpen)
            toolsMenuOpen = !toolsMenuOpen;
        if (GUI.Button(new Rect(w - 39, 9, 29, 28), "×", theme.Ghost)) SetVisible(false);

        // Use the current snapshot even on a click that adds or removes a toolbar.
        if (layout.BodyTop > BrowserLayout.Header) DrawTools(w);
        FillRect(new Rect(1,layout.BodyTop,layout.GridX-7,layout.BodyBottom-layout.BodyTop),BrowserTheme.Well);
        DrawSidebar();
        DrawGridToolbar();
        if (layout.GridY > layout.ChipY) DrawChips();
        DrawGrid();
        FinishDrop();
        if (layout.ProgressY < layout.BatchY && fullPreviewItems.Length > 0) DrawFullPreviewProgress(w, layout.ProgressY);
        if (layout.BatchY < layout.FooterY) DrawBatchBar(w, layout.BatchY);
        DrawFooter(w, layout.FooterY);
        UpdateTextFocus();

        var grip = new Rect(w - 21, h - 21, 21, 21);
        DrawGrip(grip);
        if (evt.type == EventType.MouseDown && evt.button == 0 && grip.Contains(evt.mousePosition))
        {
            resizing = true;
            resizeOffset = new Vector2(w, h) - evt.mousePosition;
            evt.Use();
        }
        GUI.DragWindow(new Rect(0, 0, 110, BrowserLayout.Header));
    }

    void DrawGrip(Rect grip)
    {
        for (int i = 0; i < 3; i++)
            for (int j = 0; j <= i; j++)
                FillRect(new Rect(grip.xMax - 7 - 4 * j, grip.yMax - 15 + 4 * i, 2, 2), BrowserTheme.Soft);
    }

    static Rect ToolCell(float step, int i) { return new Rect(10 + step*i, BrowserLayout.Header + 5, step-5, 24); }
    void DrawTools(float w)
    {

        FillRect(new Rect(1, BrowserLayout.Header, w - 2, 34), BrowserTheme.Panel);
        bool compact = w < 845;
        float step = (w - 15) / 7;

        if (ActionButton(ToolCell(step, 0), compact ? UiText.T("刷新") : UiText.T("刷新目录"), catalogBuild == null && previewEdits.Count == 0)) Reload(true);
        string action = fullPreviewRunning ? UiText.T("暂停生成") : FullPreviewPending ? UiText.T("继续生成") : compact ? UiText.T("生成全图") : UiText.T("生成全部缩略图");
        if (ActionButton(ToolCell(step, 1), action, catalog.Count > 0)) ToggleFullPreview();
        if (ActionButton(ToolCell(step, 2), compact ? UiText.T("加入自建") : UiText.T("当前类加入自建类"), CanCopyCategory)) CopyCurrentCategory();
        if (ActionButton(ToolCell(step, 3), annotationExport == null ? UiText.T("标注中心") : UiText.T("同步中"), catalog.Count > 0 && catalogBuild == null && annotationExport == null, theme.Primary)) StartAnnotationExport(true);
        if (GUI.Button(ToolCell(step, 4), compact ? UiText.T("设置") : UiText.T("浏览设置"), theme.Nav)) ShowPreviewSettings();
        bool showBtn = ShowFloatingLauncher;
        if (GUI.Toggle(ToolCell(step, 5), showBtn, compact ? UiText.T("悬浮") : UiText.T("底部悬浮按钮"), GUI.skin.button) != showBtn)
            cfgShowFloatingButton.Value = !showBtn;
        if (annotationPhotos != null)
        {
            if (GUI.Button(ToolCell(step, 6),UiText.T("取消补图"))) FinishAnnotationPhotos(true);
        }
        else if (GUI.Button(ToolCell(step, 6), compact ? UiText.T("重置") : UiText.T("重置布局"))) resetLayoutRequested = true;
    }

    void DrawSearch(Rect bar)
    {
        var evt = Event.current;
        bool focused = GUI.GetNameOfFocusedControl() == "StudioTagSearch";
        if (focused && evt.type == EventType.KeyDown &&
            (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) && String.IsNullOrEmpty(Input.compositionString))
        {
            Record(queryHistory,search);
            if(searchPending) Filter();
            evt.Use();
        }
        if (focused && searchTags.Count > 0 && evt.type == EventType.KeyDown && evt.keyCode == KeyCode.Backspace)
        {
            var editor = GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl) as TextEditor;
            if (search.Length == 0 || (editor != null && editor.cursorIndex == 0 && !editor.hasSelection))
            {
                RemoveSearchTag(searchTags.Count - 1);
                evt.Use();
            }
        }
        if (search.Length > 0 || searchTags.Count > 0)
        {
            if (GUI.Button(new Rect(bar.xMax - 25, bar.y, 25, bar.height), "×", theme.Ghost))
                ClearSearch();
            bar.xMax -= 27;
        }
        GUI.SetNextControlName("StudioTagSearch");
        string query = GUI.TextField(bar, search, 160);
        if (focusSearchRequested)
        {
            GUI.FocusControl("StudioTagSearch");
            focusSearchRequested = false;
        }
        if (query != search)
        {
            ScheduleSearch(query);
        }
        if (search.Length == 0 && GUI.GetNameOfFocusedControl() != "StudioTagSearch")
        {
            bool scoped = Scoped;
            string hint = bar.width < 150 ? UiText.T("搜索") : scoped ? UiText.T("在当前范围搜索") : bar.width >= 350 ? UiText.T("搜索道具、标签、作者或 MOD") : UiText.T("搜索道具");
            GUI.Label(new Rect(bar.x + 9, bar.y, bar.width - 14, bar.height), hint, theme.Muted);
            if (bar.width >= 260) GUI.Label(new Rect(bar.xMax - 65, bar.y, 56, bar.height), "Ctrl + F", theme.Count);
        }
    }

    void DrawChips()
    {
        var bar = new Rect(layout.GridX, layout.ChipY, layout.GridWidth, 24);
        if (searchTags.Count > 0)
        {
            var chipWidths = searchTags.Select(chip => Mathf.Clamp(GUI.skin.label.CalcSize(new GUIContent(UiText.Category(chip.Name))).x + 33, 62, 205)).ToArray();
            float contentWidth = chipWidths.Sum();
            float prefixWidth = Mathf.Min(contentWidth, bar.width);
            bool overflow = contentWidth > prefixWidth;
            float stripWidth = overflow ? prefixWidth - 46 : prefixWidth;
            float scrollMax = Mathf.Max(0, contentWidth - stripWidth);
            if (scrollToNewSearchTag) { searchChipScroll.x = scrollMax; scrollToNewSearchTag = false; }
            searchChipScroll.x = Mathf.Clamp(searchChipScroll.x, 0, scrollMax);
            if (overflow && GUI.Button(new Rect(bar.x, bar.y, 21, bar.height), "‹"))
                searchChipScroll.x = Mathf.Max(0, searchChipScroll.x - 145);
            if (overflow && GUI.Button(new Rect(bar.x + prefixWidth - 21, bar.y, 21, bar.height), "›"))
                searchChipScroll.x = Mathf.Min(scrollMax, searchChipScroll.x + 145);
            var strip = new Rect(bar.x + (overflow ? 23 : 0), bar.y, stripWidth, bar.height);
            searchChipScroll = GUI.BeginScrollView(strip, searchChipScroll,
                new Rect(0, 0, contentWidth, bar.height), false, false, GUIStyle.none, GUIStyle.none);
            float left = 0;
            int removed = -1;
            for (int i = 0; i < searchTags.Count; i++)
            {
                float chip = chipWidths[i];
                DrawRoundedFill(new Rect(left, 1, chip - 4, 22), BrowserTheme.Active);
                string name = UiText.Category(searchTags[i].Name);
                GUI.Label(new Rect(left + 4, 1, chip - 28, 22), new GUIContent(name, name));
                if (GUI.Button(new Rect(left + chip - 23, 2, 18, 20), "×", theme.Ghost)) removed = i;
                left += chip;
            }
            GUI.EndScrollView();
            if (removed >= 0) RemoveSearchTag(removed);
        }
    }

    void DrawGridToolbar()
    {
        float x = layout.GridX, y = layout.BodyTop + 6, right = layout.Width - 10;
        string current = UiText.T(lens) ?? (browseRecents ? UiText.T("最近放入") : untagged ? UiText.T("未分类") : authorScopeName ??
            (IgnoreCase.Equals(browseCategory, FavoriteTag) ? UiText.T("我的收藏") : UiText.Category(browseCategory) ?? UiText.T("全部道具")));
        bool narrow=layout.GridWidth<452;
        float start=right-(narrow?167:238);
        if(GUI.Button(new Rect(start,y,narrow?44:56,25),new GUIContent(UiText.T(ViewNames[viewMode]),UiText.T("切换图文、图片和列表")),theme.Nav))SetCardMode(viewMode+1);
        var heading = new Rect(x, y, start-x-5, 25);
        string count = results.Count.ToString();
        float countWidth = count.Length * 8 + 18;
        float textWidth = Mathf.Max(12,Mathf.Min(heading.width - countWidth - 6, theme.Heading.CalcSize(new GUIContent(current)).x + 1));
        GUI.Label(new Rect(x, y, textWidth, 25), new GUIContent(current, current), theme.Heading);
        var badge = new Rect(x + textWidth + 5, y + 2, countWidth, 21);
        DrawRoundedFill(badge, BrowserTheme.Active);
        GUI.Label(badge, count, theme.Accent);
        if (ActionButton(new Rect(start+(narrow?47:61), y, narrow?66:80, 25), SortModeLabel(), !browseRecents)) CycleSortMode();
        if (ActionButton(new Rect(right - (narrow?51:90), y, 24, 25), "−", thumbnailSize > 0))
        {
            thumbnailSize--;
            uiStateDirty = true;
        }
        if(!narrow) GUI.Label(new Rect(right - 64, y, 38, 25), new GUIContent(ThumbnailSize.ToString(), UiText.T("缩略图尺寸")), theme.Center);
        if (ActionButton(new Rect(right - 24, y, 24, 25), "+", thumbnailSize < ThumbnailSizes.Length - 1))
        {
            thumbnailSize++;
            uiStateDirty = true;
        }
    }

    void DrawFooter(float width, float y)
    {
        FillRect(new Rect(1, y, width - 2, 1), BrowserTheme.Line);
        y += 8;
        float x = width - 287;
        var evt = Event.current;
        string message = !writable ? UiText.T("标签只读，请检查文件后刷新目录") : status;
        if (writable && (pendingLabels != null || savingLabels != null)) message = UiText.T("正在保存标签…");
        if (searchPending && writable) message = UiText.T("正在筛选…");
        if (String.IsNullOrEmpty(message))
            message = batchMode ? UiText.T("框选或 Shift 连选，切换筛选时仅保留匹配项") :
                width >= 800 ? UiText.T("双击放入  ·  拖到分类打标  ·  Ctrl + 单击组合筛选") : UiText.T("双击放入场景，右键更多操作");
        GUI.Label(new Rect(12, y, x - 18, 24), new GUIContent(message, !writable ? status : message), theme.Muted);

        if (pageInputSynced != page)
        {
            pageInput = (page + 1).ToString();
            pageInputSynced = page;
        }
        if (ActionButton(new Rect(x, y, 38, 24), UiText.T("首页"), page > 0)) page = 0;
        if (ActionButton(new Rect(x + 42, y, 28, 24), "<", page > 0)) page--;
        GUI.SetNextControlName("StudioTagPageInput");
        pageInput = GUI.TextField(new Rect(x + 75, y, 48, 24), pageInput, 6, theme.PageField);
        if (GUI.GetNameOfFocusedControl() == "StudioTagPageInput" && evt.type == EventType.KeyDown &&
            (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter))
        {
            int targetPage;
            if (Int32.TryParse(pageInput.Trim(), out targetPage)) page = Mathf.Clamp(targetPage - 1, 0, PageCount - 1);
            pageInputSynced = -1;
            GUI.FocusControl("");
            evt.Use();
        }
        GUI.Label(new Rect(x + 127, y, 57, 24), "/ " + PageCount, theme.Center);
        if (ActionButton(new Rect(x + 188, y, 28, 24), ">", page + 1 < PageCount)) page++;
        if (ActionButton(new Rect(x + 220, y, 38, 24), UiText.T("末页"), page + 1 < PageCount)) page = PageCount - 1;
    }

    void DrawFullPreviewProgress(float width, float y)
    {
        string state = fullPreviewRunning ? UiText.T("生成中") : FullPreviewPending ? UiText.T("已暂停") : UiText.T("已完成");
        string message = String.Format(UiText.T("{0}  {1}/{2}    已有 {3}    新增 {4}    无图 {5}    失败 {6}"),
            state, fullProcessed, fullPreviewItems.Length, fullExisting, fullCreated, fullUnavailable, fullFailed);
        GUI.Label(new Rect(10, y, width - 83, 24), new GUIContent(message, message), theme.Muted);
        var bar = new Rect(10, y + 24, width - 20, 3);
        FillRect(bar, BrowserTheme.Line);
        bar.width *= (float)fullProcessed / fullPreviewItems.Length;
        FillRect(bar, BrowserTheme.Teal);
        string action = fullPreviewRunning ? UiText.T("暂停") : FullPreviewPending ? UiText.T("继续") : UiText.T("收起");
        if (GUI.Button(new Rect(width - 66, y, 56, 22), action))
        {
            if (FullPreviewPending) ToggleFullPreview();
            else
            {
                fullPreviewItems = new Item[0];
                fullProcessed = 0;
            }
        }
    }

    void DrawBatchBar(float width, float y)
    {
        FillRect(new Rect(1, y, width - 2, layout.FooterY - y), BrowserTheme.Header);
        y += 5;
        GUI.Label(new Rect(10, y, 83, 24), UiText.T("已选 ") + batchSelection.Count, theme.Accent);
        if (GUI.Button(new Rect(96, y, 56, 24), UiText.T("选本页")))
            batchSelection.UnionWith(results.Skip(page * pageSize).Take(pageSize).Select(i => i.Key));
        if (GUI.Button(new Rect(157, y, 88, 24), UiText.T("全选筛选结果")))
            batchSelection.UnionWith(results.Select(i => i.Key));
        if (GUI.Button(new Rect(250, y, 44, 24), UiText.T("清空")))
        {
            batchSelection.Clear();
            lastBatchClickIndex = -1;
        }
        float x = layout.CompactBatch ? 10 : 304;
        float row = layout.CompactBatch ? y + 28 : y;
        bool ready = batchSelection.Count > 0 && !searchPending;
        if (ActionButton(new Rect(x, row, 76, 24), UiText.T("追加类别"), writable && ready, theme.Primary))
            OpenCategoryPicker(null);
        if (ActionButton(new Rect(x + 81, row, 76, 24), UiText.T("移除类别"), writable && ready))
            OpenCategoryPicker(null, true);
        if (ActionButton(new Rect(x + 162, row, 52, 24), UiText.T("撤销"), writable && beforeBatch != null) && WriteLabels(beforeBatch))
        {
            beforeBatch = null;
            status = UiText.T("已撤销上次批量打标");
        }
        if (ActionButton(new Rect(width - 229, row, 116, 24), UiText.T("重生成缩略图"), ready && previewEdits.Count == 0))
            QueuePreviewEdits(catalog.Where(i => batchSelection.Contains(i.Key)), false, true);
        if (ActionButton(new Rect(width - 108, row, 98, 24), UiText.T("恢复原图"), ready && previewEdits.Count == 0))
            QueuePreviewEdits(catalog.Where(i => batchSelection.Contains(i.Key)), true, true);
    }

    void UpdateTextFocus()
    {
        string focus = GUI.GetNameOfFocusedControl();
        textFocused = focus == "StudioTagSearch" || focus == "StudioTagSidebarFilter" ||
            focus == "StudioTagPageInput" || (categoryTarget != null && focus == "StudioTagCategory");
    }
}
