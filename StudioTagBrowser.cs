using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using KKAPI.Studio;
using KKAPI.Studio.UI;
using Sideloader.AutoResolver;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[BepInPlugin("local.kk.studio.tagbrowser", "Studio Tag Browser", "1.0.0")]
[BepInDependency(KKAPI.KoikatuAPI.GUID)]
[BepInProcess("CharaStudio.exe")]
public sealed partial class StudioTagBrowser : BaseUnityPlugin
{
    sealed class Item
    {
        public int Group, Category, Slot;
        public string Key, NativeKey, Name, Caption, Archive;
        public string SourceKey { get { return NativeKey ?? Key; } }
        // XUnity's ignore marker belongs only in IMGUI text, never in the catalog or index.
        public string Title { get { return ProtectedTitle ?? DisplayName; } }
        public string DisplayName { get { return Index != null && Index.Custom == null && Index.NumberedTitle != null ? Index.NumberedTitle : Name; } }
        public string ProtectedTitle;
        public ApprovedAnnotation Approved;
        public bool Conflict;
        public string Change, Revision, Detected, Notice, BundleMark;
        public string Bundle, Manifest, RawName, NativePath, TranslatedPath, TranslatedName, ZipName;
        public SearchData Index;
        public int CaptionWidth, CaptionLines;
        public Studio.Info.ItemLoadInfo Asset;
        public BrowserMod Mod;
    }

    static readonly int[] ThumbnailSizes = { 56, 76, 100, 132, 164 };
    static readonly string[] Defaults = {
        "场景", "家具", "生活杂物", "武器与载具", "特效与辅助", "角色配饰", "配饰", "H道具",
        "风格", "主题", "管理"
    };
    static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
    static string[] ReadCategories()
    {
        using (var sr = new StreamReader(typeof(StudioTagBrowser).Assembly.GetManifestResourceStream("StudioTagBrowser.categories.txt")))
            return sr.ReadToEnd().Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries)
                .Concat(new[]{"管理/常用收藏","管理/待确认"}).Distinct(StringComparer.Ordinal).ToArray();
    }
    static readonly string[] DefaultPaths = ReadCategories();
    static readonly HashSet<string> PrimaryPaths = new HashSet<string>(DefaultPaths.Where(s =>
        !s.StartsWith("管理/") && !s.StartsWith("风格/") && !s.StartsWith("主题/")), StringComparer.Ordinal);
    static bool HasPrimary(string[] labels)
    {
        if (labels != null) foreach (string s in labels) if (PrimaryPaths.Contains(s)) return true;
        return false;
    }
    sealed class TagNode
    {
        public string Name, Path;
        public readonly List<TagNode> Children = new List<TagNode>();
    }

    sealed class CategoryPicker
    {
        public bool Batch;
        public bool RemoveMode;
        public bool DefaultsOpen = true;
        public string CopySource;
        public string[] ItemKeys, Paths;
        public readonly HashSet<string> Selected = new HashSet<string>(IgnoreCase);
        public readonly HashSet<string> Expanded = new HashSet<string>(IgnoreCase);
        public readonly HashSet<string> Matches = new HashSet<string>(IgnoreCase);
        public readonly HashSet<string> VisiblePaths = new HashSet<string>(IgnoreCase);
        public readonly List<PickerRow> Rows = new List<PickerRow>();
        public string Search = "";
        public Vector2 Scroll;
    }

    struct PickerRow
    {
        public TagNode Node;
        public int Depth;
        public bool HasChildren;
    }

    sealed class AuthorGroup
    {
        public string Name, Key;
        public Item[] Items;
        public ModGroup[] Mods;
    }

    sealed class ModGroup
    {
        public string Name, Key;
        public Item[] Items;
    }

    sealed class SearchChip
    {
        public string Path, Scope, Name;
    }

    enum SidebarKind { Tag, Author, Mod, EditMenu, ManageMenu }
    enum SidebarTab { Categories, Authors, Custom, Mods }
    enum SortMode { ByMod, ByName, PreviewFirst }

    const string FavoriteTag = "管理/常用收藏";

    struct SidebarRow
    {
        public SidebarKind Kind;
        public TagNode Tag;
        public AuthorGroup Author;
        public ModGroup Mod;
        public int Depth;

        public bool IsRoot
        {
            get { return Kind == SidebarKind.Author || (Kind == SidebarKind.Tag && Depth == 0); }
        }
    }

    const float SidebarRowHeight = 27;
    BrowserLayout layout;
    BrowserTheme theme;
    SidebarTab sidebarTab;
    bool sidebarDirty = true;
    bool clearFocusRequested, categoryFocusRequested;
    Dictionary<string, Item> byKey = new Dictionary<string, Item>(StringComparer.Ordinal);
    int recentCount;
    readonly HashSet<string> previewKeys = new HashSet<string>(StringComparer.Ordinal);
    int previewIndexed;
    string authorScopeKey;
    List<AuthorGroup> authors = new List<AuthorGroup>();
    Dictionary<Item, AuthorGroup> itemAuthorMap = new Dictionary<Item, AuthorGroup>();
    Dictionary<Item, ModGroup> itemModMap = new Dictionary<Item, ModGroup>();
    readonly List<string> recentKeys = new List<string>();
    readonly List<SidebarRow> sidebarRows = new List<SidebarRow>();
    readonly Dictionary<string, HashSet<Item>> searchScopes = new Dictionary<string, HashSet<Item>>(IgnoreCase);
    readonly HashSet<AuthorGroup> expandedAuthors = new HashSet<AuthorGroup>();
    Item[] authorScope;
    string authorScopeName;

    static readonly Color[] LegacyCategoryColors = {
        Color.white, new Color(1f, .47f, .46f), new Color(1f, .66f, .37f),
        new Color(1f, .87f, .48f), new Color(.49f, .91f, .57f), new Color(.47f, .74f, 1f),
        new Color(.73f, .60f, 1f), new Color(1f, .60f, .80f)
    };
    Dictionary<string, Color32> categoryColors = new Dictionary<string, Color32>(IgnoreCase);
    const byte DefaultCategoryAlpha = 128;
    static string CategoryPaletteTitle { get { return UiText.T("道具标签 - 类别颜色"); } }
    static readonly FieldInfo PaletteWindowField = typeof(Studio.ColorPalette)
        .GetField("cgWindow", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo PaletteTitleField = typeof(Studio.ColorPalette)
        .GetField("textWinTitle", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo RootCanvasField = typeof(Studio.RootButtonCtrl)
        .GetField("canvas", BindingFlags.Instance | BindingFlags.NonPublic);
    string coloringCategory;
    Color32 draftColor;
    Studio.ColorPalette categoryPalette;
    RectTransform categoryPaletteTitle, categoryPaletteBody;
    Camera categoryPaletteCamera;
    Rect categoryPaletteActions;
    readonly Vector3[] categoryPaletteCorners = new Vector3[4];
    Rect popupRect;
    int popupKind;
    Item angleItem;
    Vector2 previewEditAngle, detailAngle;
    string yawText = "0", pitchText = "0";
    readonly TagNode tagTree = new TagNode { Path = "" };
    readonly HashSet<string> expanded = new HashSet<string>(IgnoreCase);
    readonly ItemPreviews previews = new ItemPreviews();
    readonly Dictionary<Item, string> missingPreviews = new Dictionary<Item, string>();
    List<Item> previewResults;
    int previewStart, previewEnd;
    Item[] fullPreviewItems = new Item[0];
    int fullProcessed, fullExisting, fullCreated, fullUnavailable, fullFailed;
    bool fullPreviewRunning;
    string pendingCachePath;
    readonly List<Item> catalog = new List<Item>();
    readonly Queue<Item> previewEdits = new Queue<Item>();
    bool restorePreviews, bulkPreviewEdit;
    int previewEditTotal, previewEditSucceeded, previewEditFailed;
    readonly List<SearchChip> searchTags = new List<SearchChip>();
    string browseCategory;
    bool searching { get { return searchTags.Count > 0 || search.Trim().Length > 0; } }
    bool appendSearchTag, scrollToNewSearchTag;
    Vector2 searchChipScroll;
    readonly HashSet<string> batchSelection = new HashSet<string>();
    Dictionary<string, string[]> labels = new Dictionary<string, string[]>();
    Dictionary<string, string[]> beforeBatch;
    HashSet<string> customCategories = new HashSet<string>(IgnoreCase);
    string categoryMenu, categoryTarget, categoryDraft = "";
    string categoryError = "";
    bool creatingCategory;
    CategoryPicker picker;
    string deletingCategory;
    int deletingSubcategories, deletingItems;
    List<Item> results = new List<Item>();
    readonly TagFile tagFile = new TagFile(Path.Combine(Paths.ConfigPath, "StudioTagBrowser.tags.xml"));
    Rect window = new Rect(130, 100, 820, 560);
    Vector2 tagScroll, detailScroll;
    string search = "", status = "";
    Item selectedItem;
    Item lastClickedItem;
    float lastClickTime;
    int lastBatchClickIndex = -1;
    string detailStatus = "";
    bool showDetailOnTop;
    bool detailHasOverride;
    bool batchMode;
    bool toolsMenuOpen;
    bool browseRecents;
    SortMode sortMode = SortMode.ByMod;
    string sidebarFilter = "";
    string pageInput = "1";
    int pageInputSynced = -1;
    Item contextMenuItem, hoveredItem;
    Vector2 contextMenuPos, hoveredPos;
    Rect contextMenuRect;
    bool focusSearchRequested;
    bool uiStateDirty;
    bool visible, untagged, writable = true;
    int page, thumbnailSize = 1, pageSize = 1;
    bool capturedMouse, resizing, textFocused;
    bool sidebarResizing, boxSelecting, boxMoved;
    float sidebarWidth = 204;
    float sidebarDragOffset;
    Vector2 boxStart, boxEnd;
    Vector2 resizeOffset;
    Vector2 detailSize = new Vector2(304, 455);
    Vector2? detailPosition;
    Vector2 detailResizeOffset;
    Rect detailResizeStart;
    bool detailResizing;
    Vector2 lastPointer;
    float lastInteraction;
    Studio.CameraControl camera;
    Studio.CameraControl.NoCtrlFunc blockDrag, allowZoom, allowKeys;
    GameObject inputShield;
    Canvas inputShieldCanvas, studioMainCanvas;
    ToolbarToggle toolbarToggle;
    Texture2D toolbarIcon;
    ConfigEntry<KeyboardShortcut> cfgToggleKey;
    ConfigEntry<bool> cfgShowFloatingButton;
    ConfigEntry<bool> cfgDoubleClickAdd;
    ConfigEntry<string> cfgWindowRect;
    ConfigEntry<string> cfgDetailRect;
    ConfigEntry<float> cfgSidebarWidth;
    ConfigEntry<int> cfgThumbnailSize;
    ConfigEntry<int> cfgSortMode;
    ConfigEntry<string> cfgRecentKeys;
    Dictionary<string, int> categoryCounts = new Dictionary<string, int>(IgnoreCase);
    int untaggedCount;
    int SharedPreviewReads { get { return previews.SharedReads; } }

    bool ShowFloatingLauncher { get { return cfgShowFloatingButton != null && cfgShowFloatingButton.Value; } }

    bool StudioUiHidden
    {
        get
        {
            if (inputShieldCanvas != null && !inputShieldCanvas.enabled) return true;
            var studio = Singleton<Studio.Studio>.Instance;
            if (studio == null) return true;
            if (studioMainCanvas == null && studio.rootButtonCtrl != null && RootCanvasField != null)
                studioMainCanvas = RootCanvasField.GetValue(studio.rootButtonCtrl) as Canvas;
            return studioMainCanvas != null && !studioMainCanvas.enabled;
        }
    }

    Rect Launcher { get { return new Rect(Screen.width / 2 - 48, Screen.height - 65, 96, 28); } }
    Vector2 Pointer { get { return new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y); } }
    bool OverPanel { get { return ContainsPanel(Pointer); } }
    bool ModalOpen { get { return visible && !StudioUiHidden && (languagePopup || libraryPopup || viewerOpen || categoryTarget != null || picker != null || deletingCategory != null || coloringCategory != null || aliasItem != null || angleItem != null || previewSettings); } }

    bool ContainsPanel(Vector2 point)
    {
        return !StudioUiHidden && (ModalOpen || (visible && (window.Contains(point) ||
            (selectedItem != null && DetailRect.Contains(point)) ||
            (contextMenuItem != null && contextMenuRect.Contains(point)))));
    }

    internal bool BlocksRaycast(Vector2 screenPoint)
    {
        if (!isActiveAndEnabled || StudioUiHidden) return false;
        var point = new Vector2(screenPoint.x, Screen.height - screenPoint.y);
        if (coloringCategory != null) return categoryPaletteActions.Contains(point);
        return capturedMouse || ContainsPanel(point) || (ShowFloatingLauncher && Launcher.Contains(point));
    }
    int ThumbnailSize { get { return ThumbnailSizes[thumbnailSize]; } }
    int PageCount { get { return Math.Max(1, (results.Count + pageSize - 1) / pageSize); } }
    Rect GridRect
    {
        get { return new Rect(layout.GridX, layout.GridY, layout.GridWidth, layout.GridHeight); }
    }

    void UpdateLayout()
    {
        int first = returnIndex ?? (page * pageSize);
        returnIndex = null;
        layout = BrowserLayout.Measure(Mathf.RoundToInt(window.width), Mathf.RoundToInt(window.height),
            Mathf.RoundToInt(sidebarWidth), ThumbnailSize, toolsMenuOpen, searchTags.Count > 0,
            batchMode, fullPreviewItems.Length > 0);
        AdaptView();
        pageSize = layout.Capacity;
        page = BrowserLayout.PageFor(first, pageSize, results.Count);
    }

    Rect DetailRect
    {
        get
        {
            float width = Mathf.Min(detailSize.x, Screen.width);
            float height = Mathf.Min(detailSize.y, Screen.height);
            if (detailResizing) return new Rect(detailResizeStart.x, detailResizeStart.y, width, height);
            if (!detailPosition.HasValue && !detailResizing)
            {
                float gap=Math.Max(Screen.width-window.xMax-6,window.x-6);
                if(gap>=304)width=Math.Min(width,gap);
                height=Math.Min(Screen.height,Math.Max(height,window.height));
            }
            if (detailPosition.HasValue)
                return OnScreen(new Rect(detailPosition.Value.x, detailPosition.Value.y, width, height));
            float right = window.xMax + 6;
            float left = window.x - width - 6;
            float x = right + width <= Screen.width ? right :
                left >= 0 ? left : Mathf.Clamp(window.xMax - width, 0, Screen.width - width);
            return new Rect(x, Mathf.Clamp(window.y, 0, Screen.height - height), width, height);
        }
    }

    void Update()
    {
        if (uiLanguage != null) UpdateLanguage();
        PumpLabels(false);
        if (annotationExport != null && annotationExport.Done) FinishAnnotationExport();
        // Commit deferred composition once the IME has finished.
        if (searchPending && String.IsNullOrEmpty(Input.compositionString)) Filter();
        if (coloringCategory != null &&
            (categoryPalette == null || !categoryPalette.isOpen || !categoryPalette.Check(CategoryPaletteTitle)))
            CloseCategoryPalette();
        var studio = Singleton<Studio.Studio>.Instance;
        var current = studio == null ? null : studio.cameraCtrl;
        if (camera != current)
        {
            DetachCamera();
            if (current != null) AttachCamera(current);
        }

        TickCatalog(current != null);
        ApplyReadFilter();
        bool uiHidden = StudioUiHidden;
        if (!uiHidden && cfgToggleKey != null && (!textFocused || cfgToggleKey.Value.Modifiers.Any()) && cfgToggleKey.Value.IsDown())
            SetVisible(!visible);
        if (visible && !uiHidden)
        {
            if (Input.GetKeyDown(KeyCode.Escape)) HandleEscape();
            else if (!ModalOpen && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && Input.GetKeyDown(KeyCode.F))
            {
                focusSearchRequested = true;
                clearFocusRequested = false;
            }
            else if (!ModalOpen && !textFocused && !boxSelecting && contextMenuItem == null)
            {
                bool ctrl=Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                if(ctrl && Input.GetKeyDown(KeyCode.Z) && OverPanel && writable && beforeBatch!=null)
                { if(WriteLabels(beforeBatch)){beforeBatch=null;status=UiText.T("已撤销最近一次打标");} }
                else if (Input.GetKeyDown(KeyCode.LeftArrow)){ if(selectedItem!=null)StepDetail(-1);else if(page>0)page--; }
                else if (Input.GetKeyDown(KeyCode.RightArrow)){ if(selectedItem!=null)StepDetail(1);else if(page+1<PageCount)page++; }
                else if(selectedItem!=null && infoTab==1 && OverPanel && !ctrl)
                    for(int i=0;i<quickTags.Count;i++)if(Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1+i)))
                    { TagQuickly(new[]{selectedItem.Key},quickTags[i]);break; }
            }
        }
        bool held = Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);
        if (!held || uiHidden)
        {
            capturedMouse = false;
            if (!held && uiStateDirty) SaveUiStateIfDirty();
        }
        if (uiHidden) boxSelecting = false;
        if (!uiHidden && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)))
            capturedMouse |= OverPanel || (ShowFloatingLauncher && Launcher.Contains(Pointer));
        if (resizing)
        {
            resizing = visible && !uiHidden && Input.GetMouseButton(0);
            if (resizing)
            {
                window.width = Mathf.Clamp(Pointer.x - window.x + resizeOffset.x, Mathf.Min(BrowserLayout.MinWidth, Screen.width - window.x), Screen.width - window.x);
                window.height = Mathf.Clamp(Pointer.y - window.y + resizeOffset.y, Mathf.Min(BrowserLayout.MinHeight, Screen.height - window.y), Screen.height - window.y);
                uiStateDirty = true;
            }
        }
        if (detailResizing)
        {
            detailResizing = visible && !uiHidden && selectedItem != null && Input.GetMouseButton(0);
            if (detailResizing)
            {
                Vector2 max = new Vector2(Screen.width - detailResizeStart.x, Screen.height - detailResizeStart.y);
                Vector2 size = Pointer - new Vector2(detailResizeStart.x, detailResizeStart.y) + detailResizeOffset;
                detailSize.x = Mathf.Clamp(size.x, Mathf.Min(304, max.x), max.x);
                detailSize.y = Mathf.Clamp(size.y, Mathf.Min(350, max.y), max.y);
                uiStateDirty = true;
            }
        }
        if (sidebarResizing)
        {
            sidebarResizing = visible && !uiHidden && Input.GetMouseButton(0);
            if (sidebarResizing)
            {
                sidebarWidth = Mathf.Clamp(Pointer.x - window.x + sidebarDragOffset, BrowserLayout.MinSidebar,
                    BrowserLayout.SidebarLimit((int)window.width));
                uiStateDirty = true;
            }
        }
        var pointer = Pointer;
        if (held || Input.anyKey || pointer != lastPointer || Input.GetAxis("Mouse ScrollWheel") != 0)
            lastInteraction = Time.realtimeSinceStartup;
        lastPointer = pointer;
        previews.Maintain(selectedItem == null ? null : selectedItem.Asset);
        previews.Trim(PreviewCapacity);
        if (viewerOpen && (uiHidden || !visible || selectedItem != viewerItem)) CloseViewer();
        previews.CleanWhenIdle(visible && !uiHidden, lastInteraction);
        if (!uiHidden && !resizing && !detailResizing && previews.CanRead)
        {
            if (viewerOpen)
            {
                if (!held || !viewerPending) UpdateViewer();
            }
            else if (!held && !RunAnnotationPhotos(current != null)) RunPreviewWork();
        }
    }

    void StartFullPreview()
    {
        // Group items by AssetBundle so consecutive items share the same loaded bundle without repeated zip extraction.
        fullPreviewItems = PreviewQueue();
        fullProcessed = fullExisting = fullCreated = fullUnavailable = fullFailed = 0;
        pendingCachePath = null;
        fullPreviewRunning = fullPreviewItems.Length > 0;
    }

    Item[] PreviewQueue()
    {
        return sortedPreviewQueue ?? (sortedPreviewQueue = SortPreviewQueue(catalog));
    }

    bool FullPreviewPending { get { return fullProcessed < fullPreviewItems.Length; } }

    void ToggleFullPreview()
    {
        if (FullPreviewPending)
        {
            fullPreviewRunning = !fullPreviewRunning;
            if (!fullPreviewRunning)
            {
                previews.ReleaseHeldBundle();
                if (previewEdits.Count == 0) previews.CancelPreparation();
            }
        }
        else StartFullPreview();
    }

    void QueuePreviewEdits(IEnumerable<Item> items, bool restore, bool bulk, Vector2 viewAngle = default(Vector2))
    {
        foreach (var item in items) previewEdits.Enqueue(item);
        restorePreviews = restore;
        bulkPreviewEdit = bulk;
        previewEditAngle = viewAngle;
        previewEditTotal = previewEdits.Count;
        previewEditSucceeded = previewEditFailed = 0;
        if (!bulk) detailStatus = restore ? UiText.T("等待恢复") : UiText.T("等待渲染");
    }

    void UpdatePreviewEdits()
    {
        int allowance = restorePreviews ? 8 : 1;
        float deadline = Time.realtimeSinceStartup + .003f;
        for (int i = 0; i < allowance && previewEdits.Count > 0; i++)
        {
            if (!restorePreviews && !previews.CanRender) return;
            var item = previewEdits.Peek();
            if (!restorePreviews && !previews.Prepare(item.Asset, item.Mod, !bulkPreviewEdit))
            {
                if (!bulkPreviewEdit && item == selectedItem) detailStatus = UiText.T("正在后台读取模型…");
                return;
            }
            previewEdits.Dequeue();
            string message;
            bool success;
            if (restorePreviews)
            {
                success = previews.RestoreSource(item.Key, item.Asset, item.Mod);
                message = success ? UiText.T("已恢复原预览") : UiText.T("恢复原预览失败");
            }
            else
            {
                var result = previews.Regenerate(item.Key, item.Asset, item.Mod, bulkPreviewEdit ? 0 : PreviewCapacity, previewEditAngle);
                success = result == ItemPreviews.CacheResult.Generated;
                message = success ? UiText.T("已保存模型缩略图") :
                    result == ItemPreviews.CacheResult.NoPreview ? UiText.T("没有可渲染的静态模型") : UiText.T("重生成失败");
            }
            missingPreviews.Remove(item);
            deferred.Remove(item);
            if (success)
            {
                previewEditSucceeded++;
                if (restorePreviews) RememberPreviewSource(item);
                else previewKeys.Add(item.Key);
            }
            else previewEditFailed++;
            if (selectedItem == item) detailStatus = message;
            if (selectedItem == item && success)
            {
                detailHasOverride = !restorePreviews;
                detailAngle = restorePreviews ? Vector2.zero : previewEditAngle;
            }
            if (bulkPreviewEdit)
                status = String.Format(UiText.T("{0} {1}/{2}  ·  成功 {3}  ·  未完成 {4}"),
                    restorePreviews ? UiText.T("恢复原图") : UiText.T("重生成缩略图"), previewEditTotal - previewEdits.Count,
                    previewEditTotal, previewEditSucceeded, previewEditFailed);
            if (Time.realtimeSinceStartup >= deadline) return;
        }
    }

    void PrefetchNextBundle(Item current)
    {
        if (previews.Prefetching) return;
        // Never scan the entire queue in a render frame or stage a known cache hit.
        int stop = Math.Min(fullPreviewItems.Length, fullProcessed + 17);
        for (int i = fullProcessed + 1; i < stop; i++)
        {
            Item next = fullPreviewItems[i];
            if (next.Mod == null || (next.Bundle == current.Bundle && next.Mod.GUID == (current.Mod == null ? null : current.Mod.GUID)))
                continue;
            try
            {
                string cache;
                if (!previews.HasSourceImage(next.Key, next.Asset, next.Group, next.Category, next.Slot, next.Mod, out cache)
                    && !previews.KnownUnavailable(cache)) previews.Prefetch(next.Asset, next.Mod);
            }
            catch (Exception) { /* A normal lookup reports any error when this item becomes current. */ }
            return;
        }
    }

    void UpdateFullPreview()
    {
        // Shared main thread with Studio. One asset load can still exceed this soft budget.
        float deadline = Time.realtimeSinceStartup + (visible ? .004f : .008f);
        for (int checks = 0; checks < 128 && fullPreviewRunning; checks++)
        {
            var item = fullPreviewItems[fullProcessed];
            bool found;
            try
            {
                found = pendingCachePath != null ? File.Exists(pendingCachePath) :
                    previews.HasSourceImage(item.Key, item.Asset, item.Group, item.Category,
                        item.Slot, item.Mod, out pendingCachePath);
            }
            catch (Exception e)
            {
                Logger.LogWarning("Thumbnail lookup for " + item.Key + ": " + e.Message);
                fullFailed++;
                AdvanceFullPreview();
                continue;
            }

            if (found) { fullExisting++; previewKeys.Add(item.Key); }
            else
            {
                if (!previews.CanRenderBatch || (!previews.KnownUnavailable(pendingCachePath) &&
                    !previews.Prepare(item.Asset, item.Mod, false))) return;
                PrefetchNextBundle(item);
                switch (previews.GenerateToDisk(item.Key, item.Asset, pendingCachePath))
                {
                    case ItemPreviews.CacheResult.Generated:
                        fullCreated++;
                        previewKeys.Add(item.Key);
                        missingPreviews.Remove(item);
                        deferred.Remove(item);
                        break;
                    case ItemPreviews.CacheResult.NoPreview: fullUnavailable++; break;
                    case ItemPreviews.CacheResult.Failed: fullFailed++; break;
                }
            }
            AdvanceFullPreview();
            if (!found || Time.realtimeSinceStartup >= deadline) return;
        }
    }

    void AdvanceFullPreview()
    {
        pendingCachePath = null;
        fullProcessed++;
        fullPreviewRunning = fullProcessed < fullPreviewItems.Length;
        if (!fullPreviewRunning)
        {
            previews.ReleaseHeldBundle();
            previews.CancelPreparation();
        }
    }

    void UpdatePreviews()
    {
        int start = page * pageSize;
        int end = Math.Min(start + pageSize, results.Count);
        if (!ReferenceEquals(previewResults, results) || previewStart != start || previewEnd != end ||
            lastAuto != cfgAutoGenerate.Value || lastLimit != cfgLargeMod.Value || lastDelay != cfgAutoDelay.Value)
        {
            lastAuto = cfgAutoGenerate.Value;
            lastLimit = cfgLargeMod.Value;
            lastDelay = cfgAutoDelay.Value;
            pageStableAt = Time.realtimeSinceStartup + lastDelay * .001f;
            if (!fullPreviewRunning) previews.CancelPreparation();
            deferred.Clear();
            missingPreviews.Clear();
            previewResults = results;
            previewStart = start;
            previewEnd = end;
        }

        // Let the warm items fill in before running synchronous model loads.
        int capacity = PreviewCapacity;
        float deadline = Time.realtimeSinceStartup + .003f;
        for (int probe = 0; probe < 8; probe++)
        {
            var item = NextPreview(false);
            if (item == null)
            {
                if (fullPreviewRunning || !previews.CanRender || Time.realtimeSinceStartup < pageStableAt ||
                    previewSettings || boxSelecting) return;
                item = NextPreview(true);
                if (item == null) return;
                string cache = missingPreviews[item];
                if (!previews.KnownUnavailable(cache) && !previews.Prepare(item.Asset, item.Mod, false)) return;
                previews.Generate(item.Key, item.Asset, cache, capacity);
                if (previews.Get(item.Key) != null) previewKeys.Add(item.Key);
                missingPreviews.Remove(item);
                return;
            }

            string path;
            if (!previews.TryRead(item.Key, item.Asset, item.Group, item.Category, item.Slot, item.Mod, capacity, out path))
            {
                missingPreviews[item] = path;
                if (!lastAuto || previews.Heavy(item.Asset, item.Mod, lastLimit)) deferred.Add(item);
            }
            else previewKeys.Add(item.Key);
            if (Time.realtimeSinceStartup >= deadline) return;
        }
    }

    Item NextPreview(bool render)
    {
        if (selectedItem != null && NeedsPreview(selectedItem, render)) return selectedItem;
        for (int index = previewStart; index < previewEnd; index++)
            if (NeedsPreview(results[index], render)) return results[index];
        return null;
    }

    bool NeedsPreview(Item item, bool render)
    {
        return !previews.Contains(item.Key) && missingPreviews.ContainsKey(item) == render && !deferred.Contains(item);
    }

    void RememberPreviewSource(Item item)
    {
        try
        {
            string path;
            if (previews.HasSourceImage(item.Key, item.Asset, item.Group, item.Category, item.Slot, item.Mod, out path))
                previewKeys.Add(item.Key);
            else previewKeys.Remove(item.Key);
        }
        catch (Exception e) { Logger.LogWarning("Preview source " + item.Key + ": " + e.Message); }
    }

    // Source availability survives texture eviction. Never stat the entire catalog in OnGUI.
    void IndexPreviewSources()
    {
        if (previewIndexed >= catalog.Count) return;
        float until = Time.realtimeSinceStartup + .002f;
        for (int i = 0; i < 96 && previewIndexed < catalog.Count; i++)
        {
            var item = catalog[previewIndexed++];
            if (!previewKeys.Contains(item.Key)) RememberPreviewSource(item);
            if (Time.realtimeSinceStartup >= until) break;
        }
        if (previewIndexed == catalog.Count) Filter(true);
    }

    void AttachCamera(Studio.CameraControl current)
    {
        camera = current;
        var oldDrag = camera.noCtrlCondition;
        var oldZoom = camera.zoomCondition;
        var oldKeys = camera.keyCondition;
        blockDrag = () => viewerOpen || capturedMouse || (oldDrag != null && oldDrag());
        allowZoom = () => !capturedMouse && !OverPanel && (oldZoom == null || oldZoom());
        allowKeys = () => !capturedMouse && !ModalOpen && !(visible && !StudioUiHidden && textFocused) && (oldKeys == null || oldKeys());
        camera.noCtrlCondition = blockDrag;
        camera.zoomCondition = allowZoom;
        camera.keyCondition = allowKeys;
        restoreCamera = () =>
        {
            if (current.noCtrlCondition == blockDrag) current.noCtrlCondition = oldDrag;
            if (current.zoomCondition == allowZoom) current.zoomCondition = oldZoom;
            if (current.keyCondition == allowKeys) current.keyCondition = oldKeys;
        };
    }

    Action restoreCamera;

    void DetachCamera()
    {
        if (camera != null && restoreCamera != null) restoreCamera();
        restoreCamera = null;
        camera = null;
    }

    void OnDisable()
    {
        CloseViewer();
        catalogBuild = null;
        FlushLabels();
        SaveUiStateIfDirty();
        CloseCategoryPalette();
        DetachCamera();
        previews.Clear();
        if (theme != null) theme.Dispose();
        theme = null;
        resizing = detailResizing = sidebarResizing = boxSelecting = capturedMouse = textFocused = false;
        if (inputShield != null) inputShield.SetActive(false);
    }

    void OnDestroy()
    {
        if (toolbarIcon != null) Destroy(toolbarIcon);
    }

    void OnEnable()
    {
        if (inputShield == null)
        {
            // Register the IMGUI rectangles with the same uGUI raycast path used by the Find window.
            inputShield = new GameObject("Studio Tag Browser Input Shield", typeof(RectTransform));
            inputShield.transform.SetParent(transform, false);
            var canvas = inputShield.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
            inputShieldCanvas = canvas;
            inputShield.AddComponent<GraphicRaycaster>();

            var surface = new GameObject("Pointer Surface", typeof(RectTransform));
            var rect = (RectTransform)surface.transform;
            rect.SetParent(inputShield.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            var graphic = surface.AddComponent<Image>();
            graphic.color = Color.clear;
            graphic.raycastTarget = true;
            surface.AddComponent<StudioTagBrowserRaycastFilter>().Browser = this;
            surface.AddComponent<EventTrigger>();
        }
        inputShield.SetActive(true);
    }

    void Awake()
    {
        BindWorkspace();
        BindPerformance();
        BindSearch();
        BindLanguage();
        cfgToggleKey = Config.Bind("通用", "打开/关闭快捷键", new KeyboardShortcut(KeyCode.B, KeyCode.LeftControl),
            "开关道具标签浏览器的快捷键");
        cfgShowFloatingButton = Config.Bind("界面", "显示底部悬浮按钮", false,
            "是否在屏幕底部显示额外的「道具标签」悬浮按钮（关闭后可通过左侧工具栏图标或快捷键打开）");
        cfgDoubleClickAdd = Config.Bind("交互", "双击缩略图直接放入场景", true,
            "在浏览网格中双击道具卡片时直接放入场景");
        cfgWindowRect = Config.Bind("界面状态", "主窗口位置与大小", "130,100,820,560", "自动保存的主窗口 Rect");
        cfgDetailRect = Config.Bind("界面状态", "详情窗位置与大小", "356,600", "自动保存的详情窗尺寸与位置");
        cfgSidebarWidth = Config.Bind("界面状态", "侧边栏宽度", 204f, "自动保存的侧边栏宽度");
        cfgThumbnailSize = Config.Bind("界面状态", "缩略图档位", 1, new ConfigDescription("缩略图尺寸索引", new AcceptableValueRange<int>(0, ThumbnailSizes.Length - 1)));
        cfgSortMode = Config.Bind("界面状态", "排序方式", 0, "0=按MOD分组, 1=按名称A-Z, 2=优先有缩略图");
        cfgRecentKeys = Config.Bind("界面状态", "最近放入记录", "", "自动保存的最近放入场景道具列表");
        LoadUiState();
        if(cfgDetailRect.Value=="304,455") detailSize=new Vector2(356,600);

        if (StudioAPI.InsideStudio)
        {
            toolbarIcon = CreateToolbarIcon();
            toolbarToggle = CustomToolbarButtons.AddLeftToolbarToggle(toolbarIcon, false, SetVisible);
        }

        ReadLabels();
        Logger.LogInfo(GameCompatibility.Name + " ready. Use the left toolbar button or shortcut to open Studio Tag Browser.");
    }

    void ReadLabels()
    {
        FlushLabels();
        ReadAliasOverrides();
        try
        {
            Dictionary<string, string> categories;
            var loaded = tagFile.Read(out categories);
            var colors = new Dictionary<string, Color32>(IgnoreCase);
            foreach (var entry in categories)
            {
                Color32 color;
                if (ReadCategoryColor(entry.Value, out color)) colors[entry.Key] = color;
            }
            recentQueries.Clear();
            labels = loaded;
            foreach (var item in catalog) RefreshSearchTags(item);
            customCategories = new HashSet<string>(categories.Keys, IgnoreCase);
            categoryColors = colors;
            writable = true;
            beforeBatch = null;
        }
        catch (Exception e) { writable = false; Report(UiText.T("标签文件读取失败，已暂停写入"), e); }
        UpdateChoices();
    }

    // Update and the KKAPI toolbar callback run outside IMGUI. Focus must be
    // changed inside the main window callback, where its controls are registered.
    void RequestBlur()
    {
        focusSearchRequested = textFocused = false;
        clearFocusRequested = true;
    }

    void SetVisible(bool show)
    {
        visible = show;
        if (toolbarToggle != null) toolbarToggle.SetValue(show, false);
        if (visible)
        {
            if (catalog.Count == 0) BeginCatalog(false);
            else if (catalogSource != null && !SourceMatches()) Reload();
        }
        else
        {
            CloseViewer();
            languagePopup = libraryPopup = toolsMenuOpen = previewSettings = false;
            dragCandidate=null;draggingCard=false;tagAfterDrop=null;
            if (!fullPreviewRunning && previewEdits.Count == 0) previews.CancelPreparation();
            previews.ReleaseEdit();
            previewResults = null;
            contextMenuItem = selectedItem = lastClickedItem = aliasItem = angleItem = null;
            categoryMenu = categoryTarget = deletingCategory = null;
            picker = null;
            CloseCategoryPalette();
            boxSelecting = false;
            sidebarDirty = true;
            RequestBlur();
        }
    }

    void HandleEscape()
    {
        if (languagePopup) languagePopup=false;
        else if (libraryPopup) libraryPopup=false;
        else if (viewerOpen) CloseViewer();
        else if (previewSettings) previewSettings = false;
        else if (contextMenuItem != null) contextMenuItem = null;
        else if (coloringCategory != null) CloseCategoryPalette();
        else if (deletingCategory != null) deletingCategory = null;
        else if (picker != null) picker = null;
        else if (aliasItem != null) { aliasItem = null; RequestBlur(); }
        else if (angleItem != null) angleItem = null;
        else if (categoryTarget != null) { categoryTarget = null; RequestBlur(); }
        else if (categoryMenu != null) { categoryMenu = null; sidebarDirty = true; }
        else if (toolsMenuOpen) toolsMenuOpen = false;
        else if (selectedItem != null) { selectedItem = null; RequestBlur(); }
        else if (searching || search.Length > 0) ClearSearch();
        else if (sidebarFilter.Length > 0) { SetSidebarFilter(""); RequestBlur(); }
        else if (textFocused) RequestBlur();
        else SetVisible(false);
    }

    void ResetQuery()
    {
        search = "";
        searchTags.Clear();
        searchScopes.Clear();
        searchChipScroll = Vector2.zero;
        RequestBlur();
    }

    void ClearSearch()
    {
        ResetQuery();
        Filter();
    }

    bool IsFavorite(Item item)
    {
        string[] tags;
        if (item == null || !labels.TryGetValue(item.Key, out tags) || tags == null) return false;
        foreach (string tag in tags) if (IgnoreCase.Equals(tag, FavoriteTag)) return true;
        return false;
    }

    void ToggleFavorite(Item item)
    {
        if (item == null || !writable) return;
        string[] existing;
        if (!labels.TryGetValue(item.Key, out existing)) existing = new string[0];
        bool fav = existing.Any(t => IgnoreCase.Equals(t, FavoriteTag));
        var updated = fav
            ? existing.Where(t => !IgnoreCase.Equals(t, FavoriteTag)).ToArray()
            : existing.Concat(new[] { FavoriteTag }).Distinct(IgnoreCase).ToArray();
        var next = new Dictionary<string, string[]>(labels);
        if (updated.Length == 0) next.Remove(item.Key);
        else next[item.Key] = updated;
        if(sharedKeys.Contains(item.Key))
        {
            if(!WriteLabels(next))return;
            status=detailStatus=fav?UiText.T("已取消收藏"):UiText.T("已加入收藏");
            return;
        }
        if (!QueueLabels(next, customCategories, categoryColors)) return;
        labels = next;
        beforeBatch = null;
        UpdateFavoriteCounts(existing, updated, fav);
        recentQueries.Clear();
        RefreshSearchTags(item);
        if (searching || untagged || browseCategory != null || PinFavorites) Filter(true);
        string msg = fav ? UiText.T("已取消收藏：") + item.Name : UiText.T("已加入收藏：") + item.Name;
        status = msg;
        if (selectedItem == item) detailStatus = fav ? UiText.T("已取消收藏") : UiText.T("已加入收藏");
    }

    void SpawnItem(Item item)
    {
        if (item == null) return;
        try
        {
            Singleton<Studio.Studio>.Instance.AddItem(item.Group, item.Category, item.Slot);
            recentKeys.RemoveAll(k => StringComparer.Ordinal.Equals(k, item.Key));
            recentKeys.Insert(0, item.Key);
            if (recentKeys.Count > 40) recentKeys.RemoveRange(40, recentKeys.Count - 40);
            uiStateDirty = true;
            recentCount = recentKeys.Count(byKey.ContainsKey);
            if (browseRecents) Filter();
            status = UiText.T("已添加：") + item.Name;
            if (selectedItem == item) detailStatus = UiText.T("已放入场景");
        }
        catch (Exception e)
        {
            Report(UiText.T("添加失败"), e);
            if (selectedItem == item) detailStatus = UiText.T("放入场景失败");
        }
    }

    void LoadUiState()
    {
        sidebarWidth = Mathf.Clamp(cfgSidebarWidth.Value, BrowserLayout.MinSidebar, BrowserLayout.MaxSidebar);
        thumbnailSize = Mathf.Clamp(cfgThumbnailSize.Value, 0, ThumbnailSizes.Length - 1);
        sortMode = (SortMode)Mathf.Clamp(cfgSortMode.Value, 0, 2);
        recentKeys.Clear();
        if (!String.IsNullOrEmpty(cfgRecentKeys.Value))
        {
            foreach (var k in cfgRecentKeys.Value.Split('|'))
                if (!String.IsNullOrEmpty(k) && recentKeys.Count < 40) recentKeys.Add(k);
        }
        float[] w = ParseFloats(cfgWindowRect.Value);
        if (w.Length == 4 && w[2] >= BrowserLayout.MinWidth && w[3] >= BrowserLayout.MinHeight)
            window = new Rect(w[0], w[1], w[2], w[3]);
        float[] d = ParseFloats(cfgDetailRect.Value);
        if (d.Length >= 2 && d[0] >= 304 && d[1] >= 350)
            detailSize = new Vector2(d[0], d[1]);
        if (d.Length >= 4)
            detailPosition = new Vector2(d[2], d[3]);
    }

    void SaveUiStateIfDirty()
    {
        if (!uiStateDirty || cfgWindowRect == null) return;
        uiStateDirty = false;
        cfgView.Value=viewMode;
        cfgSaved.Value=Terms(savedQueries);
        cfgHistory.Value=Terms(queryHistory);
        cfgQuick.Value=Terms(quickTags);
        cfgWindowRect.Value = String.Format(CultureInfo.InvariantCulture, "{0:0},{1:0},{2:0},{3:0}",
            window.x, window.y, window.width, window.height);
        cfgDetailRect.Value = detailPosition.HasValue
            ? String.Format(CultureInfo.InvariantCulture, "{0:0},{1:0},{2:0},{3:0}",
                detailSize.x, detailSize.y, detailPosition.Value.x, detailPosition.Value.y)
            : String.Format(CultureInfo.InvariantCulture, "{0:0},{1:0}", detailSize.x, detailSize.y);
        cfgSidebarWidth.Value = Mathf.Round(sidebarWidth);
        cfgThumbnailSize.Value = thumbnailSize;
        cfgSortMode.Value = (int)sortMode;
        cfgRecentKeys.Value = String.Join("|", recentKeys.ToArray());
    }

    static float[] ParseFloats(string raw)
    {
        if (String.IsNullOrEmpty(raw)) return new float[0];
        var parts = raw.Split(',');
        var list = new List<float>(parts.Length);
        foreach (var p in parts)
        {
            float v;
            if (Single.TryParse(p.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !Single.IsNaN(v) && !Single.IsInfinity(v))
                list.Add(v);
        }
        return list.ToArray();
    }

    static Texture2D CreateToolbarIcon()
    {
        const int s = 32;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
        var px = new Color32[s * s];
        for (int y = 0; y < s; y++)
        {
            // Match CharaStudio's native left-toolbar two-tone dark grey square button style.
            byte bg = y >= 16
                ? (byte)(94 + (y - 16) * 14 / 15)   // top half: #5E -> #6C
                : (byte)(68 + y * 10 / 15);         // bottom half: #44 -> #4E
            for (int x = 0; x < s; x++)
            {
                bool border = x == 0 || y == 0 || x == s - 1 || y == s - 1;
                byte c = border ? (byte)Mathf.Max(46, bg - 16) : bg;
                px[y * s + x] = new Color32(c, c, c, 255);
            }
        }

        // Upper half (y = 14..28): crisp white horizontal tag silhouette with punch hole.
        var white = new Color32(244, 244, 244, 255);
        for (int y = 15; y <= 27; y++)
            for (int x = 5; x <= 26; x++)
            {
                int dy = Mathf.Abs(y - 21);
                bool inside = x <= 20 ? dy <= 5 : (x - 20) + dy <= 6;
                if (!inside) continue;
                int hdx = x - 21, hdy = y - 21;
                if (hdx * hdx + hdy * hdy <= 2) continue; // punch hole
                px[y * s + x] = white;
            }

        // Lower half (y = 3..10): crisp pixel-aligned "TAG" label (like Studio's "move" / "KKPE" icons).
        string[] glyphT = { "111111", "111111", "001100", "001100", "001100", "001100", "001100" };
        string[] glyphA = { "011110", "110011", "110011", "111111", "111111", "110011", "110011" };
        string[] glyphG = { "011110", "110011", "110000", "110111", "110011", "110011", "011110" };
        DrawGlyph(px, s, glyphT, 5, 3, white);
        DrawGlyph(px, s, glyphA, 13, 3, white);
        DrawGlyph(px, s, glyphG, 21, 3, white);

        tex.SetPixels32(px);
        tex.Apply(false, false);
        return tex;
    }

    static void DrawGlyph(Color32[] px, int stride, string[] rows, int ox, int oy, Color32 color)
    {
        int h = rows.Length;
        for (int r = 0; r < h; r++)
        {
            string line = rows[r];
            int y = oy + (h - 1 - r);
            for (int c = 0; c < line.Length; c++)
                if (line[c] == '1') px[y * stride + (ox + c)] = color;
        }
    }

    void RebuildCounts()
    {
        categoryCounts = CountCategories(catalog, labels, out untaggedCount);
    }

    void Report(string message, Exception e)
    {
        status = message + "：" + e.Message;
        Logger.LogError(e);
    }

    static string AuthorName(Item item)
    {
        return item.Mod == null ? "" : (item.Mod.Author ?? "").Trim();
    }

    static string DisplaySource(Item item)
    {
        string name = ModName(item);
        return item.Mod == null || (String.IsNullOrEmpty(item.Mod.Name) && item.Mod.GUID == null) ? UiText.T(name) : name;
    }

    static string ModName(Item item)
    {
        if (item.Mod == null) return item.Slot < 100000000 ? "游戏内目录" : "来源未解析";
        return String.IsNullOrEmpty(item.Mod.Name) ? item.Mod.GUID ?? "未命名 MOD" : item.Mod.Name;
    }

    void RebuildAuthors()
    {
        BuildAuthors(catalog, out authors, out itemAuthorMap, out itemModMap);
        RestoreAuthorScope();
    }

    void RestoreAuthorScope()
    {
        searchScopes.Clear();
        expandedAuthors.Clear();
        authorScope = null;
        authorScopeName = null;
        foreach (var author in authors)
        {
            if (searchTags.Count == 0) break;
            if (searchTags.Any(chip => IgnoreCase.Equals(chip.Scope, author.Key)))
                searchScopes[author.Key] = new HashSet<Item>(author.Items);
            foreach (var mod in author.Mods)
                if (searchTags.Any(chip => IgnoreCase.Equals(chip.Scope, mod.Key)))
                    searchScopes[mod.Key] = new HashSet<Item>(mod.Items);
        }
        searchTags.RemoveAll(chip => chip.Scope != null && !searchScopes.ContainsKey(chip.Scope));
        if (authorScopeKey != null)
        {
            foreach (var author in authors)
            {
                if (IgnoreCase.Equals(author.Key, authorScopeKey))
                {
                    authorScopeName = author.Name;
                    authorScope = author.Items;
                    break;
                }
                var mod = author.Mods.FirstOrDefault(m => IgnoreCase.Equals(m.Key, authorScopeKey));
                if (mod == null) continue;
                authorScopeName = author.Name + " / " + mod.Name;
                authorScope = mod.Items;
                expandedAuthors.Add(author);
                break;
            }
            if (authorScope == null) authorScopeKey = null;
        }
        sidebarDirty = true;
    }

    void UpdateChoices()
    {
        tagTree.Children.Clear();
        var paths = new HashSet<string>(IgnoreCase);
        foreach (var path in Defaults.Concat(DefaultPaths)
            .Concat(customCategories.Concat(labels.Values.SelectMany(x => x)).Distinct(IgnoreCase).OrderBy(x => x, IgnoreCase)))
        {
            var parent = tagTree;
            foreach (var part in path.Split('/'))
            {
                var child = parent.Children.FirstOrDefault(n => IgnoreCase.Equals(n.Name, part));
                if (child == null)
                {
                    child = new TagNode { Name = part, Path = parent.Path.Length == 0 ? part : parent.Path + "/" + part };
                    parent.Children.Add(child);
                }
                paths.Add(child.Path);
                parent = child;
            }
        }
        searchTags.RemoveAll(chip => chip.Path != null && !paths.Contains(chip.Path));
        if (browseCategory != null && !paths.Contains(browseCategory)) browseCategory = null;
        expanded.RemoveWhere(t => !paths.Contains(t));
        sidebarDirty = true;
    }

    void Filter(bool preservePage = false)
    {
        returnIndex = null;
        searchPending = false;
        List<Item> matched = SearchResults();
        IEnumerable<Item> filtered = matched;
        if (!browseRecents)
        {
            if (sortMode == SortMode.ByName)
                filtered = filtered.OrderBy(i => i.Name, IgnoreCase).ThenBy(i => i.Key, StringComparer.Ordinal);
            else if (sortMode == SortMode.PreviewFirst && previewIndexed >= catalog.Count)
                filtered = filtered.OrderByDescending(i => previewKeys.Contains(i.Key)).ThenBy(i => i.Name, IgnoreCase);
        }
        results = ReferenceEquals(filtered, matched) ? matched : filtered.ToList();
        if (PinFavorites)
        {
            // Stable partition without a second comparison sort.
            int favorites = 0;
            foreach (var item in results) if (item.Index.Favorite) favorites++;
            if (favorites > 0 && favorites < results.Count)
            {
                var pinned = new Item[favorites];
                int next = 0, ordinary = results.Count;
                for (int i = results.Count - 1; i >= 0; i--)
                {
                    var item = results[i];
                    if (item.Index.Favorite) pinned[next++] = item;
                    else results[--ordinary] = item;
                }
                for (int i = 0; i < favorites; i++) results[i] = pinned[--next];
            }
        }
        page = preservePage ? Math.Min(page, PageCount - 1) : 0;
        pageInputSynced = lastBatchClickIndex = -1;
        lastClickedItem = null;
        boxSelecting = false;
        // Selections span pages, never silently target items outside the new result set.
        if (batchSelection.Count > 0) batchSelection.IntersectWith(results.Select(i => i.Key));
    }

    static bool HasCategory(string[] tags, string path)
    {
        if (tags == null) return false;
        foreach (string tag in tags) if (UnderCategory(tag, path)) return true;
        return false;
    }

    void Browse(string path = null, bool unassigned = false, bool recent = false)
    {
        if (!String.IsNullOrEmpty(lens) || authorScope != null || untagged != unassigned || browseRecents != recent ||
            !IgnoreCase.Equals(browseCategory, path) || searching || page != 0)
            RememberLocation(null);
        ResetQuery();
        lens=null;
        browseRecents = recent;
        browseCategory = path;
        authorScope = null;
        authorScopeName = authorScopeKey = null;
        untagged = unassigned;
        Filter();
    }

    void BrowseAuthor(string name, string key, Item[] items, Item origin = null)
    {
        if (!IgnoreCase.Equals(authorScopeKey, key) || searching || page != 0)
            RememberLocation(origin);
        ResetQuery();
        lens=null;
        browseRecents = untagged = false;
        browseCategory = null;
        authorScope = items;
        authorScopeKey = key;
        authorScopeName = name;
        Filter();
    }

    void JumpToMod(Item item)
    {
        ModGroup mod;
        AuthorGroup author;
        if (item == null || !itemModMap.TryGetValue(item, out mod)) return;
        string name = itemAuthorMap.TryGetValue(item, out author) ? author.Name + " / " + mod.Name : mod.Name;
        BrowseAuthor(name, mod.Key, mod.Items, item);
    }

    void JumpToAuthor(Item item)
    {
        AuthorGroup author;
        if (item == null || !itemAuthorMap.TryGetValue(item, out author)) return;
        BrowseAuthor(author.Name, author.Key, author.Items, item);
    }

    void CycleSortMode()
    {
        sortMode = (SortMode)(((int)sortMode + 1) % 3);
        uiStateDirty = true;
        Filter();
    }

    string SortModeLabel()
    {
        if (browseRecents) return UiText.T("最近放入");
        if (sortMode == SortMode.ByName) return UiText.T("按名称");
        if (sortMode == SortMode.PreviewFirst) return previewIndexed < catalog.Count
            ? UiText.T("索引 ") + (previewIndexed * 100 / catalog.Count) + "%" : UiText.T("有图优先");
        return RankSearch && search.Trim().Length != 0 ? UiText.T("相关度") : UiText.T("按 MOD");
    }

    void AddSearchTag(string name, string scope = null, Item[] items = null)
    {
        string path = scope == null ? name : null;
        if (searchTags.Any(chip => IgnoreCase.Equals(chip.Path, path) && IgnoreCase.Equals(chip.Scope, scope))) return;
        if (scope != null) searchScopes[scope] = new HashSet<Item>(items);
        searchTags.Add(new SearchChip { Path = path, Scope = scope, Name = name });
        scrollToNewSearchTag = true;
        Filter();
    }

    void RemoveSearchTag(int index)
    {
        string scope = searchTags[index].Scope;
        searchTags.RemoveAt(index);
        if (scope != null) searchScopes.Remove(scope);
        Filter();
    }

    bool WriteLabels(Dictionary<string, string[]> next, HashSet<string> nextCategories = null,
        Dictionary<string, Color32> nextColors = null)
    {
        if (!writable) return false;
        if (undoKeys!=null && ReferenceEquals(beforeBatch,next) && nextCategories==null && nextColors==null)
            return WriteSelection(next,undoKeys,true);
        nextCategories = nextCategories ?? customCategories;
        nextColors = nextColors ?? categoryColors;
        if (!QueueLabels(next, nextCategories, nextColors)) return false;
        // Only an uninterrupted batch operation owns a valid undo snapshot.
        var previousLabels = labels;
        bool changed = !ReferenceEquals(labels, next);
        labels = next;
        if (changed)
        {
            beforeBatch = null;
            recentQueries.Clear();
            foreach (var item in catalog)
            {
                string[] oldTags,newTags;
                previousLabels.TryGetValue(item.Key,out oldTags);
                next.TryGetValue(item.Key,out newTags);
                if (!ReferenceEquals(oldTags,newTags)) RefreshSearchTags(item);
            }
        }
        customCategories = nextCategories;
        categoryColors = nextColors;
        UpdateChoices();
        RebuildCounts();
        Filter(true);
        return true;
    }

    static bool UnderCategory(string path, string parent)
    {
        return IgnoreCase.Equals(path, parent) || (path.Length > parent.Length && path[parent.Length] == '/' &&
            path.StartsWith(parent, StringComparison.OrdinalIgnoreCase));
    }

    void EditCategory(string path, bool create)
    {
        categoryTarget = path;
        creatingCategory = create;
        categoryDraft = create ? "" : path.Substring(path.LastIndexOf('/') + 1);
        categoryError = "";
        categoryMenu = null;
        categoryFocusRequested = sidebarDirty = true;
        RequestBlur();
    }

    void SaveCategory()
    {
        string name = categoryDraft.Trim();
        if (name.Length == 0 || name.IndexOfAny(new[] {'/', '／', ',', '，', '、'}) >= 0 || name.Any(Char.IsControl))
        {
            categoryError = UiText.T("请输入一个不含斜杠或逗号的名称");
            return;
        }
        string parent = creatingCategory ? categoryTarget :
            categoryTarget.Substring(0, Math.Max(0, categoryTarget.LastIndexOf('/')));
        string destination = parent.Length == 0 ? name : parent + "/" + name;
        var existing = Defaults.Concat(DefaultPaths).Concat(customCategories).Concat(labels.Values.SelectMany(x => x));
        if ((creatingCategory || !IgnoreCase.Equals(destination, categoryTarget)) &&
            (IgnoreCase.Equals(destination, "默认分类") || existing.Any(path => UnderCategory(path, destination))))
        {
            categoryError = UiText.T("该名称已存在");
            return;
        }

        string original = categoryTarget;
        var nextCategories = new HashSet<string>(customCategories, IgnoreCase);
        var nextLabels = labels;
        var nextColors = categoryColors;
        if (creatingCategory) nextCategories.Add(destination);
        else
        {
            Func<string, string> rename = path => UnderCategory(path, original) ? destination + path.Substring(original.Length) : path;
            nextCategories = new HashSet<string>(customCategories.Select(rename), IgnoreCase);
            nextLabels = labels.ToDictionary(p => p.Key, p => p.Value.Select(rename).Distinct(IgnoreCase).ToArray());
            nextColors = categoryColors.ToDictionary(p => rename(p.Key), p => p.Value, IgnoreCase);
        }

        if (!WriteLabels(nextLabels, nextCategories, nextColors)) return;
        if (!creatingCategory) beforeBatch = null;
        if (parent.Length > 0) expanded.Add(parent);
        SetSidebarTab(SidebarTab.Custom);
        SetSidebarFilter("");
        status = creatingCategory ? UiText.T("已创建：") + destination : UiText.T("已重命名：") + destination;
        categoryTarget = null;
        RequestBlur();
    }

    static string ColorHex(Color32 color)
    {
        return "#" + ((color.r << 16) | (color.g << 8) | color.b).ToString("X6", CultureInfo.InvariantCulture)
            + color.a.ToString("X2", CultureInfo.InvariantCulture);
    }

    static bool ReadCategoryColor(string value, out Color32 color)
    {
        color = new Color32(255, 255, 255, DefaultCategoryAlpha);
        uint rgb;
        if (value != null && (value.Length == 7 || value.Length == 9) && value[0] == '#' &&
            UInt32.TryParse(value.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb))
        {
            byte alpha = value.Length == 9 ? (byte)rgb : DefaultCategoryAlpha;
            if (value.Length == 9) rgb >>= 8;
            color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, alpha);
            return true;
        }
        int legacy;
        if (!Int32.TryParse(value, out legacy) || legacy <= 0 || legacy >= LegacyCategoryColors.Length) return false;
        color = LegacyCategoryColors[legacy];
        color.a = DefaultCategoryAlpha;
        return true;
    }

    void OpenCategoryPalette(string path)
    {
        var studio = Singleton<Studio.Studio>.Instance;
        var palette = studio == null ? null : studio.colorPalette;
        var group = palette == null || PaletteWindowField == null ? null : PaletteWindowField.GetValue(palette) as CanvasGroup;
        var title = palette == null || PaletteTitleField == null ? null : PaletteTitleField.GetValue(palette) as Graphic;
        if (group == null || title == null)
        {
            status = UiText.T("工作室取色器暂不可用");
            return;
        }
        if (palette.isOpen && !palette.Check(CategoryPaletteTitle))
        {
            status = UiText.T("请先关闭当前打开的工作室取色器");
            return;
        }
        if (!categoryColors.TryGetValue(path, out draftColor)) draftColor = new Color32(105, 172, 246, DefaultCategoryAlpha);
        var canvas = group.GetComponentInParent<Canvas>();
        categoryPaletteCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        categoryPaletteTitle = title.rectTransform;
        var header = ScreenRect(categoryPaletteTitle);
        // The palette's CanvasGroup covers the whole screen. Locate the visible card below its title.
        float largest = 0;
        foreach (var graphic in group.GetComponentsInChildren<Graphic>(false))
        {
            if (!graphic.enabled || graphic.color.a <= 0) continue;
            var bounds = ScreenRect(graphic.rectTransform);
            if (bounds.width < header.width * .7f || bounds.width > header.width * 1.4f ||
                bounds.yMax > header.yMax + header.height || bounds.yMin >= header.yMin ||
                Mathf.Abs(bounds.center.x - header.center.x) > header.width * .15f) continue;
            if (bounds.height > largest)
            {
                largest = bounds.height;
                categoryPaletteBody = graphic.rectTransform;
            }
        }
        categoryPalette = palette;
        coloringCategory = path;
        categoryMenu = null;
        sidebarDirty = true;
        popupKind = 0;
        RequestBlur();
        if (!palette.isOpen) palette.visible = false;
        palette.Setup(CategoryPaletteTitle, draftColor, color => { draftColor = color; }, true);
    }

    void CloseCategoryPalette()
    {
        if (categoryPalette != null && categoryPalette.Check(CategoryPaletteTitle))
        {
            categoryPalette.Close();
            categoryPalette.visible = false;
        }
        categoryPalette = null;
        categoryPaletteTitle = categoryPaletteBody = null;
        categoryPaletteCamera = null;
        categoryPaletteActions = new Rect();
        coloringCategory = null;
    }

    void SaveCategoryColor(bool useDefault)
    {
        if (!writable || coloringCategory == null || !customCategories.Contains(coloringCategory)) return;
        var next = new Dictionary<string, Color32>(categoryColors, IgnoreCase);
        if (useDefault) next.Remove(coloringCategory);
        else next[coloringCategory] = draftColor;
        if (!WriteLabels(labels, nextColors: next)) return;
        status = UiText.T("已更新类别颜色：") + coloringCategory;
        CloseCategoryPalette();
    }

    static IEnumerable<string> CategoryPaths(TagNode node)
    {
        foreach (var child in node.Children)
        {
            yield return child.Path;
            foreach (string nested in CategoryPaths(child)) yield return nested;
        }
    }

    void OpenCategoryPicker(Item item, bool removeMode = false)
    {
        if (!writable) return;
        var current = new CategoryPicker
        {
            Batch = item == null,
            RemoveMode = item == null && removeMode,
            ItemKeys = item == null ? batchSelection.ToArray() : new[] { item.Key },
            Paths = CategoryPaths(tagTree).ToArray()
        };
        if (current.ItemKeys.Length == 0) return;
        string[] assigned;
        if (item != null && labels.TryGetValue(item.Key, out assigned))
        {
            current.Selected.UnionWith(assigned);
            foreach (string path in assigned) AddCategoryAncestors(current.Expanded, path);
        }
        UpdatePickerMatches(current);
        picker = current;
        categoryMenu = null;
        sidebarDirty = true;
        RequestBlur();
    }

    void CopyCurrentCategory()
    {
        if (!CanCopyCategory) return;
        picker = new CategoryPicker {
            Batch = true,
            CopySource = authorScopeName ?? browseCategory,
            ItemKeys = results.Select(item => item.Key).Distinct().ToArray(),
            Paths = CategoryPaths(tagTree).Where(customCategories.Contains).ToArray()
        };
        UpdatePickerMatches(picker);
        categoryMenu = null;
        sidebarDirty = true;
        RequestBlur();
    }

    bool CanCopyCategory
    {
        get
        {
            return writable && !searching && (browseCategory != null || authorScope != null)
                && results.Count > 0 && customCategories.Count > 0;
        }
    }

    static void AddCategoryAncestors(HashSet<string> paths, string path)
    {
        for (int slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
            paths.Add(path.Substring(0, slash));
    }

    static void UpdatePickerMatches(CategoryPicker current)
    {
        string query = current.Search.Trim();
        current.Matches.Clear();
        current.VisiblePaths.Clear();
        foreach (string path in current.Paths)
        {
            if (path.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 && UiText.Category(path).IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
            current.Matches.Add(path);
            current.VisiblePaths.Add(path);
            AddCategoryAncestors(current.VisiblePaths, path);
        }
    }

    void ApplyCategories(CategoryPicker current)
    {
        if (!writable) return;
        int oldPosition=advanceAfterEdit && !current.Batch && selectedItem!=null ? results.IndexOf(selectedItem) : -1;
        var tags = current.Paths.Where(current.Selected.Contains).ToArray();
        var next = new Dictionary<string, string[]>(labels);
        int changed = 0;
        foreach (string key in current.ItemKeys)
        {
            string[] existing;
            if (!labels.TryGetValue(key, out existing)) existing = new string[0];
            string[] updated;
            if (current.RemoveMode)
                updated = existing.Where(tag => !tags.Any(rem => UnderCategory(tag, rem))).ToArray();
            else
                updated = current.Batch ? existing.Concat(HasPrimary(existing)?tags.Where(tag=>!PrimaryPaths.Contains(tag)):tags).Distinct(IgnoreCase).ToArray() : tags;
            if (existing.Length == updated.Length && new HashSet<string>(existing, IgnoreCase).SetEquals(updated)) continue;
            if (updated.Length == 0) next.Remove(key);
            else next[key] = updated;
            changed++;
        }
        if (changed > 0)
        {
            var previous = labels;
            if (!WriteSelection(next,current.ItemKeys)) return;
            beforeBatch = previous;
            if(!current.RemoveMode && quickTags!=null)
                foreach(string tag in tags)if(tag!=FavoriteTag)Record(quickTags,tag);
        }
        status = (current.RemoveMode ? UiText.T("已从 ") : UiText.T("已更新 ")) + changed + (current.RemoveMode ? UiText.T(" 件道具移除所选类别") : UiText.T(" 件道具的类别"));
        if (!current.Batch)
        {
            detailStatus = UiText.T("已保存个人分类");
            if(oldPosition>=0)
            {
                if (results.Count==0) selectedItem=null;
                else if (results.Contains(selectedItem)) StepDetail(1);
                else
                {
                    int n=Math.Min(oldPosition,results.Count-1);
                    SelectDetail(results[n]);page=n/Math.Max(1,pageSize);
                }
            }
        }
        picker = null;
        RequestBlur();
    }

    void ConfirmDeleteCategory(string path)
    {
        if (!writable || !customCategories.Contains(path)) return;
        deletingCategory = path;
        deletingSubcategories = CategoryPaths(tagTree).Count(value => UnderCategory(value, path) && !IgnoreCase.Equals(value, path));
        deletingItems = labels.Values.Count(tags => tags.Any(tag => UnderCategory(tag, path)));
        categoryMenu = null;
        sidebarDirty = true;
        RequestBlur();
    }

    void DeleteCategory()
    {
        string path = deletingCategory;
        if (!writable || path == null || !customCategories.Contains(path)) return;
        var remaining = new HashSet<string>(customCategories.Where(category => !UnderCategory(category, path)), IgnoreCase);
        var next = new Dictionary<string, string[]>();
        foreach (var entry in labels)
        {
            var tags = entry.Value.Where(tag => !UnderCategory(tag, path)).ToArray();
            if (tags.Length > 0) next.Add(entry.Key, tags);
        }
        var retainedColors = categoryColors.Where(entry => remaining.Contains(entry.Key))
            .ToDictionary(entry => entry.Key, entry => entry.Value, IgnoreCase);
        if (!WriteLabels(next, remaining, retainedColors)) return;
        beforeBatch = null;
        if (categoryTarget != null && UnderCategory(categoryTarget, path)) categoryTarget = null;
        status = UiText.T("已删除类别：") + path + UiText.T("，更新 ") + deletingItems + UiText.T(" 件道具");
        deletingCategory = null;
        RequestBlur();
    }

}

sealed class StudioTagBrowserRaycastFilter : MonoBehaviour, ICanvasRaycastFilter
{
    public StudioTagBrowser Browser;

    public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
    {
        return Browser != null && Browser.BlocksRaycast(screenPoint);
    }
}
