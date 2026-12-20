using System;
using System.Globalization;
using System.Linq;
using UnityEngine;

public sealed partial class StudioTagBrowser
{
    void DrawFloatingFrame(Rect rect, string title)
    {
        DrawFrame(rect.width, rect.height, 27);
        GUI.Label(new Rect(11, 0, rect.width - 54, 27), title, theme.Heading);
    }

    void DrawCategoryEditor(int id)
    {
        float width = popupRect.width;
        string path = categoryTarget ?? "";
        string prompt = !creatingCategory ? UiText.T("当前类别  ") + path : path.Length > 0 ? UiText.T("上级类别  ") + path : UiText.T("创建顶层类别");
        GUI.Label(new Rect(14, 35, width - 28, 24), new GUIContent(prompt, prompt), theme.Muted);
        GUI.SetNextControlName("StudioTagCategory");
        categoryDraft = GUI.TextField(new Rect(14, 63, width - 28, 28), categoryDraft, 80);
        if (categoryFocusRequested)
        {
            GUI.FocusControl("StudioTagCategory");
            categoryFocusRequested = false;
        }
        GUI.Label(new Rect(14, 96, width - 28, 24), categoryError.Length == 0 ? UiText.T("名称不能包含斜杠或逗号") : categoryError, theme.Muted);
        var evt = Event.current;
        bool enter = evt.type == EventType.KeyDown && (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
            && String.IsNullOrEmpty(Input.compositionString);
        if (enter) evt.Use();
        if (GUI.Button(new Rect(width - 181, 133, 78, 28), UiText.T("取消"))) { categoryTarget = null; RequestBlur(); }
        if ((ActionButton(new Rect(width - 95, 133, 81, 28), UiText.T("保存"), writable, theme.Primary) || enter)
            && writable && categoryTarget != null) SaveCategory();
    }

    void DrawPopup(int kind, float width, float height, GUI.WindowFunction draw, string title)
    {
        if (popupKind != kind)
        {
            popupKind = kind;
            popupRect = CenteredDialog(width, height);
        }
        popupRect.width = Mathf.Min(width, Screen.width);
        popupRect.height = Mathf.Min(height, Screen.height);
        popupRect = OnScreen(GUI.ModalWindow(GetInstanceID() ^ kind, OnScreen(popupRect), id =>
        {
            DrawFloatingFrame(popupRect, title);
            draw(id);
            GUI.DragWindow(new Rect(0, 0, popupRect.width, 23));
        }, GUIContent.none, GUIStyle.none));
    }

    static Rect CenteredDialog(float width, float height)
    {
        width = Mathf.Min(width, Screen.width);
        height = Mathf.Min(height, Screen.height);
        return new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
    }

    void DrawDeleteConfirmation(int id)
    {
        var dialog = popupRect;
        var text = theme.Wrapped;
        GUI.Label(new Rect(16, 35, dialog.width - 32, 36), UiText.T("删除「") + deletingCategory + "」？", text);
        GUI.Label(new Rect(16, 75, dialog.width - 32, 60),
            String.Format(UiText.T("这会删除该类别及其 {0} 个子类，并从 {1} 件道具移除该分支的标签。"),
                deletingSubcategories, deletingItems), text);
        if (GUI.Button(new Rect(dialog.width - 187, dialog.height - 39, 80, 25), UiText.T("取消")))
            deletingCategory = null;
        if (GUI.Button(new Rect(dialog.width - 97, dialog.height - 39, 81, 25), UiText.T("确认删除"), theme.Danger))
            DeleteCategory();
    }

    void DrawCategoryPicker(int id)
    {
        var current = picker;
        if (current == null) return;
        var dialog = popupRect;
        float width = dialog.width - 24;
        string instructions = current.CopySource != null ? UiText.T("将当前浏览的 ") + current.ItemKeys.Length + UiText.T(" 件道具加入自建类") :
            current.RemoveMode ? UiText.T("勾选要从 ") + current.ItemKeys.Length + UiText.T(" 件已选道具移除的类别（含子类）") :
            current.Batch ? UiText.T("追加到 ") + current.ItemKeys.Length + UiText.T(" 件 · 已有主类跳过，风格可叠加") : UiText.T("个人主类单选，主题、风格与自建分类可多选");
        GUI.Label(new Rect(12, 27, width, 20), instructions);
        GUI.Label(new Rect(12, 48, 57, 22), UiText.T("检索类别"));
        string searchText = GUI.TextField(new Rect(76, 48, width - 64, 22), current.Search);
        if (searchText != current.Search)
        {
            current.Search = searchText;
            current.Scroll = Vector2.zero;
            UpdatePickerMatches(current);
        }
        var body = new Rect(12, 77, width, Mathf.Max(25, dialog.height - 128));
        DrawPickerTree(current, body);
        GUI.Label(new Rect(12, dialog.height - 36, width - 180, 24), UiText.T("已选 ") + current.Selected.Count + UiText.T(" 个类别"));
        if (GUI.Button(new Rect(dialog.width - 180, dialog.height - 39, 71, 25), UiText.T("取消"))) picker = null;
        GUI.enabled = !current.Batch || current.Selected.Count > 0;
        string confirmText = current.RemoveMode ? UiText.T("移除类别") : current.Batch ? UiText.T("追加类别") : UiText.T("保存类别");
        if (GUI.Button(new Rect(dialog.width - 102, dialog.height - 39, 90, 25), confirmText, current.RemoveMode ? theme.Danger : theme.Primary))
            ApplyCategories(current);
        GUI.enabled = true;
    }

    void DrawPickerTree(CategoryPicker current, Rect view)
    {
        var rows = current.Rows;
        rows.Clear();
        bool filtering = current.Search.Trim().Length > 0;
        bool hasDefaults = tagTree.Children.Any(node => !customCategories.Contains(node.Path) &&
            current.VisiblePaths.Contains(node.Path));
        if (hasDefaults)
        {
            rows.Add(new PickerRow());
            if (current.DefaultsOpen || filtering)
                foreach (var node in tagTree.Children)
                    if (!customCategories.Contains(node.Path)) AddPickerRows(current, node, 1, filtering);
        }
        foreach (var node in tagTree.Children)
            if (customCategories.Contains(node.Path)) AddPickerRows(current, node, 0, filtering);

        if (rows.Count == 0) GUI.Label(new Rect(view.x + 3, view.y, view.width - 6, 22), UiText.T("没有匹配的类别"));
        else current.Scroll = DrawTreeRows(view, current.Scroll, rows.Count, i => rows[i].Depth == 0,
            (i, box, pinned) => DrawPickerRow(current, rows[i], box, filtering));
    }

    static void AddPickerRows(CategoryPicker current, TagNode node, int depth, bool filtering)
    {
        if (!current.VisiblePaths.Contains(node.Path)) return;
        bool hasChildren = node.Children.Any(child => current.VisiblePaths.Contains(child.Path));
        current.Rows.Add(new PickerRow { Node = node, Depth = depth, HasChildren = hasChildren });
        if (hasChildren && (filtering || current.Expanded.Contains(node.Path)))
            foreach (var child in node.Children) AddPickerRows(current, child, depth + 1, filtering);
    }

    static bool DrawPickerRow(CategoryPicker current, PickerRow row, Rect box, bool filtering)
    {
        bool enabled = GUI.enabled;
        if (row.Node == null)
        {
            GUI.enabled = enabled && !filtering;
            bool clicked = GUI.Button(box, current.DefaultsOpen || filtering ? UiText.T("−  默认分类") : UiText.T("+  默认分类"));
            GUI.enabled = enabled;
            if (clicked) current.DefaultsOpen = !current.DefaultsOpen;
            return clicked && !current.DefaultsOpen;
        }

        box.xMin += Mathf.Min(row.Depth * 14, box.width - 85);
        string path = row.Node.Path;
        bool open = filtering || current.Expanded.Contains(path);
        bool fold = false;
        if (row.HasChildren)
        {
            GUI.enabled = enabled && !filtering;
            fold = GUI.Button(new Rect(box.x, box.y, 23, box.height), open ? "−" : "+");
            GUI.enabled = enabled;
            if (fold && !current.Expanded.Add(path)) current.Expanded.Remove(path);
        }
        box.xMin += 27;
        bool selected = current.Selected.Contains(path);
        GUI.enabled = enabled && current.Matches.Contains(path);
        bool changed = GUI.Toggle(box, selected, new GUIContent(UiText.Leaf(path), UiText.Category(path))) != selected;
        GUI.enabled = enabled;
        if (changed)
        {
            if (selected) current.Selected.Remove(path);
            else
            {
                if (current.CopySource != null) current.Selected.Clear();
                if(!current.RemoveMode && PrimaryPaths.Contains(path))current.Selected.RemoveWhere(PrimaryPaths.Contains);
                current.Selected.Add(path);
            }
        }
        return fold && open && row.Depth == 0;
    }

    Rect ScreenRect(RectTransform transform)
    {
        transform.GetWorldCorners(categoryPaletteCorners);
        var bottom = RectTransformUtility.WorldToScreenPoint(categoryPaletteCamera, categoryPaletteCorners[0]);
        var top = RectTransformUtility.WorldToScreenPoint(categoryPaletteCamera, categoryPaletteCorners[2]);
        return Rect.MinMaxRect(bottom.x, bottom.y, top.x, top.y);
    }

    Rect CategoryPaletteScreenRect()
    {
        var header = ScreenRect(categoryPaletteTitle);
        if (categoryPaletteBody == null)
            return Rect.MinMaxRect(header.xMin - 8, header.yMin - header.width * .75f, header.xMax + 8, header.yMax + 3);
        var body = ScreenRect(categoryPaletteBody);
        return Rect.MinMaxRect(Mathf.Min(body.xMin, header.xMin) - 4, body.yMin - 5,
            Mathf.Max(body.xMax, header.xMax) + 4, header.yMax + 5);
    }

    void DrawCategoryPaletteActions()
    {
        if (categoryPaletteTitle == null) return;
        var native = CategoryPaletteScreenRect();
        const float width = 296, height = 92, gap = 6;
        float x = native.xMax + gap;
        float y = Screen.height - native.yMax;
        if (x + width > Screen.width) x = native.xMin - width - gap;
        if (x < 0)
        {
            x = native.xMin;
            y = Screen.height - native.yMin + gap;
            if (y + height > Screen.height) y = Screen.height - native.yMax - height - gap;
        }
        var position = OnScreen(new Rect(x, y, width, height));
        categoryPaletteActions = position;
        GUI.Window(GetInstanceID() ^ 0x10000000, position, id =>
        {
            DrawFloatingFrame(position, UiText.T("类别颜色"));
            var preview = new Rect(9, 28, width - 80, 23);
            DrawRoundedFill(preview, draftColor);
            GUI.Label(preview, new GUIContent(coloringCategory, coloringCategory), theme.Center);
            GUI.Label(new Rect(width - 64, 28, 55, 23), Mathf.RoundToInt(draftColor.a * 100f / 255f) + "%");
            if (GUI.Button(new Rect(9, 59, 92, 24), UiText.T("恢复默认"))) SaveCategoryColor(true);
            if (GUI.Button(new Rect(width - 155, 59, 69, 24), UiText.T("取消"))) CloseCategoryPalette();
            if (GUI.Button(new Rect(width - 78, 59, 69, 24), UiText.T("保存颜色"))) SaveCategoryColor(false);
        }, GUIContent.none, GUIStyle.none);
    }

    void OpenPreviewAngle(Item item)
    {
        angleItem = item;
        yawText = detailAngle.x.ToString("0.##", CultureInfo.InvariantCulture);
        pitchText = detailAngle.y.ToString("0.##", CultureInfo.InvariantCulture);
        GUI.FocusControl("");
    }

    static bool ReadAngle(string text, float limit, out float angle)
    {
        return Single.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out angle) &&
            !Single.IsNaN(angle) && !Single.IsInfinity(angle) && Mathf.Abs(angle) <= limit;
    }

    void DrawPreviewAngle(int id)
    {
        GUI.Label(new Rect(12, 29, 330, 24), angleItem.Title);
        GUI.Label(new Rect(12, 58, 72, 24), UiText.T("水平角度"));
        yawText = GUI.TextField(new Rect(85, 58, 83, 24), yawText, 9);
        if (GUI.Button(new Rect(174, 58, 52, 24), "−90°")) TurnPreview(-90);
        if (GUI.Button(new Rect(232, 58, 52, 24), "+90°")) TurnPreview(90);
        GUI.Label(new Rect(12, 91, 72, 24), UiText.T("俯仰角度"));
        pitchText = GUI.TextField(new Rect(85, 91, 83, 24), pitchText, 9);
        if (GUI.Button(new Rect(174, 91, 110, 24), UiText.T("默认角度"))) yawText = pitchText = "0";
        GUI.Label(new Rect(12, 125, 330, 22), UiText.T("相对默认视角，水平 ±360°，俯仰 ±90°"));
        float yaw, pitch;
        bool validYaw = ReadAngle(yawText, 360, out yaw);
        bool validPitch = ReadAngle(pitchText, 90, out pitch);
        if (GUI.Button(new Rect(152, 168, 70, 26), UiText.T("取消"))) angleItem = null;
        GUI.enabled = validYaw && validPitch && previewEdits.Count == 0;
        if (GUI.Button(new Rect(229, 168, 112, 26), UiText.T("按此角度重生成"), theme.Primary) && angleItem != null)
        {
            QueuePreviewEdits(new[] { angleItem }, false, false, new Vector2(yaw, pitch));
            angleItem = null;
        }
        GUI.enabled = true;
    }

    void TurnPreview(int degrees)
    {
        float yaw;
        ReadAngle(yawText, 360, out yaw);
        if (Single.IsNaN(yaw) || Single.IsInfinity(yaw)) yaw = 0;
        yawText = ((yaw + degrees) % 360).ToString("0.##", CultureInfo.InvariantCulture);
        GUI.FocusControl("");
    }

    void DrawDetail(int id)
    {
        var item = selectedItem;
        if (item == null) return;
        var detail = DetailRect;
        DrawFloatingFrame(detail, UiText.T("道具详情"));
        float w=detail.width, h=detail.height, inner=w-24;
        bool model=CanViewModel(item);
        bool canZoom=model || previews.Get(item.Key)!=null;
        if (ActionButton(new Rect(w-187,3,34,21),"‹",results.Count>0,theme.Nav)) StepDetail(-1);
        if (ActionButton(new Rect(w-150,3,34,21),"›",results.Count>0,theme.Nav)) StepDetail(1);
        if (GUI.Button(new Rect(w-112,3,74,21),detailPosition.HasValue?UiText.T("重新停靠"):UiText.T("已停靠"),theme.Ghost))
        {detailPosition=null;uiStateDirty=true;}
        if (GUI.Button(new Rect(w-34,2,29,22),"×",theme.Ghost))
        {selectedItem=lastClickedItem=null;RequestBlur();return;}
        for(int n=0;n<Sections.Length;n++)
        {
            if(GUI.Button(new Rect(10+n*(w-16)/4,34,(w-16)/4-4,25),UiText.T(Sections[n]),infoTab==n?theme.Chip:theme.Ghost))
            {infoTab=n;detailScroll=Vector2.zero;}
        }
        float footer=h-55;
        float imageHeight=Math.Min(inner,Math.Max(90,footer-66-(infoTab==0?170:infoTab==1?242:190)));
        var frame=new Rect(12,66,inner,imageHeight);
        DrawPreview(frame,item);
        if(canZoom && GUI.Button(frame,GUIContent.none,GUIStyle.none))OpenViewer();
        float y=frame.yMax+5;
        float half=(inner-4)/2;
        if(ActionButton(new Rect(12,y,half,25),UiText.T("查看大图"),canZoom))OpenViewer();
        if(ActionButton(new Rect(16+half,y,half,25),UiText.T("查看 3D"),model))OpenModelViewer();
        y+=32;
        string[] tags=item.Index.Labels??new string[0];
        float width=inner-18;
        string heading=item.Title;
        float headH=Math.Max(22,theme.Wrapped.CalcHeight(new GUIContent(heading),width));
        float nameH=headH+(item.DisplayName!=item.Name?22:0);
        var mod=item.Mod;
        ModGroup mg;AuthorGroup ag;
        bool hasMod=itemModMap.TryGetValue(item,out mg) && mod!=null;
        bool hasAuthor=itemAuthorMap.TryGetValue(item,out ag) && AuthorName(item).Length>0;
        float tagH=Math.Max(24,DrawTagChips(tags,width,0,false));
        string info=UiText.T("来源   ")+DisplaySource(item)+UiText.T("\n作者   ")+AuthorName(item)+UiText.T("\n原目录   ")+item.NativePath+
            "\nMOD ID   "+(mod==null?UiText.T("游戏内置"):mod.GUID)+UiText.T("\n道具 ID   ")+(mod==null?item.Slot:mod.Slot);
        if(item.Approved!=null)info+=UiText.T("\n已审核类别   ")+UiText.Join("  ",item.Approved.Tags);
        float body=infoTab==0?tagH+40:infoTab==1?125+28*((quickTags.Count+1)/2):infoTab==2?116:theme.Wrapped.CalcHeight(new GUIContent(info),width)+20;
        bool unread=infoTab==0 && item.Change!=null;
        detailScroll=GUI.BeginScrollView(new Rect(12,y,inner,Math.Max(34,footer-y-4)),detailScroll,new Rect(0,0,width,nameH+body+(unread?30:0)));
        GUI.Label(new Rect(0,0,width,headH),new GUIContent(heading,item.Name),theme.Wrapped);
        if(item.DisplayName!=item.Name)GUI.Label(new Rect(0,headH,width,21),UiText.T("原名   ")+item.Name,theme.Muted);
        float cy=nameH+3;
        float split=(width-5)/2;
        if(infoTab==0)
        {
            if(unread)
            {
                if(ActionButton(new Rect(0,cy,width,25),item.Change=="changed"?UiText.T("资源更新  ·  标记已读"):UiText.T("新增  ·  标记已读"),catalogBuild==null,theme.Chip))
                    MarkRead(item.Key);
                cy+=30;
            }
            if(ActionButton(new Rect(0,cy,split,25),hasMod?UiText.T("同 MOD  ")+mg.Items.Length:UiText.T("同 MOD"),hasMod))JumpToMod(item);
            if(ActionButton(new Rect(split+5,cy,split,25),hasAuthor?UiText.T("同作者  ")+ag.Items.Length:UiText.T("同作者"),hasAuthor))JumpToAuthor(item);
            if(tags.Length>0)DrawTagChips(tags,width,cy+32,true);
            else if(GUI.Button(new Rect(0,cy+32,width,24),UiText.T("+ 添加分类与搜索词"),theme.Chip))infoTab=1;
        }
        else if(infoTab==1)
        {
            string state=item.Conflict?UiText.T("分类冲突 · 已保留个人主类"):item.Index.Code?UiText.T("代号保留原名，中文词用于检索"):item.Index.Custom!=null?UiText.T("个人别名优先"):item.Approved!=null?UiText.T("AI 已审核 · 个人设置优先"):UiText.T("个人标签单独保存在本机");
            GUI.Label(new Rect(0,cy,width,21),state,theme.Muted);
            if(ActionButton(new Rect(0,cy+25,split,27),UiText.T("编辑分类"),writable,theme.Chip))OpenCategoryPicker(item);
            if(ActionButton(new Rect(split+5,cy+25,split,27),item.Index.Code?UiText.T("编辑搜索词"):UiText.T("编辑中文别名"),catalogBuild==null))OpenAliasEditor(item);
            advanceAfterEdit=GUI.Toggle(new Rect(0,cy+58,width,23),advanceAfterEdit,UiText.T("保存分类后查看下一件"));
            GUI.Label(new Rect(0,cy+86,width,22),quickTags.Count==0?UiText.T("最近用过的分类将出现在这里"):UiText.T("快速添加   ·   数字键 1–8"),theme.Muted);
            for(int n=0;n<quickTags.Count;n++)
            {
                string path=quickTags[n];
                if(ActionButton(new Rect((n%2)*(split+5),cy+112+(n/2)*28,split,24),(n+1)+"  "+UiText.Leaf(path),writable))
                {TagQuickly(new[]{item.Key},path);break;}
            }
        }
        else if(infoTab==2)
        {
            bool ready=previewEdits.Count==0;
            if(ActionButton(new Rect(0,cy,width,27),UiText.T("按模型重生成缩略图"),ready && model,theme.Chip))QueuePreviewEdits(new[]{item},false,false);
            if(ActionButton(new Rect(0,cy+33,split,25),UiText.T("调整角度"),ready && model))OpenPreviewAngle(item);
            if(ActionButton(new Rect(split+5,cy+33,split,25),UiText.T("恢复原图"),ready && detailHasOverride))QueuePreviewEdits(new[]{item},true,false);
            GUI.Label(new Rect(0,cy+66,width,44),UiText.T("缩略图调整不会影响场景模型。\n高清和 3D 仅在查看时生成。"),theme.Muted);
        }
        else GUI.Label(new Rect(0,cy,width,body),info,theme.Wrapped);
        GUI.EndScrollView();
        FillRect(new Rect(10,footer,w-20,1),BrowserTheme.Line);
        bool fav=IsFavorite(item);
        if(GUI.Button(new Rect(12,footer+8,inner-98,31),UiText.T("＋  放入场景"),theme.Primary))SpawnItem(item);
        if(ActionButton(new Rect(w-104,footer+8,88,31),fav?UiText.T("★ 已收藏"):UiText.T("☆ 收藏"),writable,fav?theme.Chip:theme.Nav))ToggleFavorite(item);
        if(!String.IsNullOrEmpty(detailStatus))GUI.Label(new Rect(12,h-16,inner-20,16),new GUIContent(detailStatus,detailStatus),theme.Muted);
        var grip = new Rect(detail.width - 22, detail.height - 22, 22, 22);
        DrawGrip(grip);
        var evt = Event.current;
        if (evt.type == EventType.MouseDown && evt.button == 0 && grip.Contains(evt.mousePosition))
        {
            detailResizing = true;
            detailPosition = detail.position;
            detailResizeStart = detail;
            detailResizeOffset = new Vector2(detail.width, detail.height) - evt.mousePosition;
            evt.Use();
        }
        GUI.DragWindow(new Rect(0, 0, detail.width - 40, 27));
    }

    float DrawTagChips(string[] tags, float width, float y, bool draw)
    {
        float x = 0;
        bool ctrl = Event.current.control;
        foreach (string tag in tags)
        {
            var content = new GUIContent(UiText.Category(tag), UiText.Category(tag));
            float w = Mathf.Min(width, theme.Chip.CalcSize(content).x + 12);
            if (x > 0 && x + w > width) { x = 0; y += 27; }
            if (draw && GUI.Button(new Rect(x, y, w, 23), content, theme.Chip))
            {
                if (ctrl) AddSearchTag(tag);
                else Browse(tag);
            }
            x += w + 5;
        }
        return x > 0 ? y + 27 : y;
    }
}
