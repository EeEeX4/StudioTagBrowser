using System;
using System.Collections.Generic;
using System.Threading;
using BepInEx.Configuration;
using UnityEngine;

public sealed partial class StudioTagBrowser
{
    internal const int DefaultPreviewCapacity = 1024;
    ConfigEntry<int> cfgPreviewCapacity, cfgAutoDelay, cfgLargeMod;
    ConfigEntry<bool> cfgAutoGenerate;
    bool previewSettings, draftAuto;
    int draftCapacity, draftDelay, draftLimit, draftReadMode;
    bool searchPending;
    float pageStableAt;
    readonly HashSet<Item> deferred = new HashSet<Item>();
    int lastLimit;
    bool lastAuto;
    int lastDelay;

    void BindPerformance()
    {
        cfgPreviewCapacity = Config.Bind("预览", "内存缓存张数", DefaultPreviewCapacity,
            new ConfigDescription("保留最近使用的缩略图。当前页和详情优先。只影响内存，不删除磁盘 JPG。", new AcceptableValueRange<int>(64, 4096)));
        cfgAutoGenerate = Config.Bind("预览", "浏览时自动补图", true, "关闭后只读取现成图。仍可在详情手动生成或批量补图。");
        cfgAutoDelay = Config.Bind("预览", "停留后补图毫秒", 250,
            new ConfigDescription("翻页或更改搜索条件后等待的时间。", new AcceptableValueRange<int>(0, 1500)));
        cfgLargeMod = Config.Bind("预览", "自动补图包大小上限MB", 64,
            new ConfigDescription("超过该大小的 zipmod 浏览时仅显示现成图，可手动生成。0 表示不限。", new AcceptableValueRange<int>(0, 512)));
    }

    internal static int CapacityFor(int requested, int pageItems)
    {
        return Math.Max(Math.Max(64, Math.Min(4096, requested)), pageItems + 1);
    }

    int PreviewCapacity { get { return CapacityFor(cfgPreviewCapacity == null ? DefaultPreviewCapacity : cfgPreviewCapacity.Value, pageSize); } }

    void ShowPreviewSettings()
    {
        draftCapacity = cfgPreviewCapacity.Value;
        draftReadMode = readMode.Value;
        draftAuto = cfgAutoGenerate.Value;
        draftDelay = cfgAutoDelay.Value;
        draftLimit = cfgLargeMod.Value;
        draftRelevance = cfgRelevance.Value;
        draftDeveloper = cfgDeveloperSearch.Value;
        draftFavorites = cfgFavoritesFirst.Value;
        previewSettings = true;
        RequestBlur();
    }

    void ApplyPreviewSettings()
    {
        cfgPreviewCapacity.Value = draftCapacity;
        SetReadMode(draftReadMode);
        cfgAutoGenerate.Value = draftAuto;
        cfgAutoDelay.Value = draftDelay;
        cfgLargeMod.Value = draftLimit;
        bool changed = draftDeveloper != cfgDeveloperSearch.Value || draftRelevance != cfgRelevance.Value ||
            draftFavorites != cfgFavoritesFirst.Value;
        applyingSearchOptions = true;
        try
        {
            cfgDeveloperSearch.Value = draftDeveloper;
            cfgRelevance.Value = draftRelevance;
            cfgFavoritesFirst.Value = draftFavorites;
        }
        finally { applyingSearchOptions = false; }
        if (changed) SearchModeChanged(null, EventArgs.Empty);
        previews.Trim(PreviewCapacity);
        previewSettings = false;
    }

    static readonly int[] CacheChoices = { 128, 256, 512, 1024, 2048, 4096 };

    void DrawPreviewSettings(int id)
    {
        float w = popupRect.width;
        GUI.Label(new Rect(16, 38, w - 32, 23), UiText.T("内存缓存上限"), theme.Heading);
        GUI.Label(new Rect(145, 38, w - 161, 23),
            String.Format(UiText.T("已用 {0} 张，纹理约 {1:0.0} MiB"), previews.Count, previews.TextureBytes / 1048576.0), theme.Count);
        float cell = (w - 32) / CacheChoices.Length;
        for (int i = 0; i < CacheChoices.Length; ++i)
        {
            int amount = CacheChoices[i];
            if (GUI.Button(new Rect(16 + cell * i, 68, cell - 4, 27), amount.ToString(),
                amount == draftCapacity ? theme.Primary : theme.Nav)) draftCapacity = amount;
        }
        int effective = CapacityFor(draftCapacity, pageSize);
        string tip = draftCapacity + UiText.T(" 张，按 256 × 256 估算约 ") + (draftCapacity / 4) + " MiB";
        if (effective > draftCapacity) tip += UiText.T("，当前页至少保留 ") + effective + UiText.T(" 张");
        GUI.Label(new Rect(16, 99, w - 32, 24), tip, theme.Muted);
        FillRect(new Rect(16, 131, w - 32, 1), BrowserTheme.Line);
        GUI.Label(new Rect(16, 144, 180, 25), UiText.T("浏览时自动补图"), theme.Heading);
        if (GUI.Button(new Rect(w - 98, 143, 82, 26), draftAuto ? UiText.T("已开启") : UiText.T("已关闭"),
            draftAuto ? theme.Primary : theme.Nav)) draftAuto = !draftAuto;
        GUI.enabled = draftAuto;
        GUI.Label(new Rect(16, 180, 137, 23), UiText.T("停留时间"));
        draftDelay = Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(149, 186, w - 254, 20), draftDelay, 0, 1500) / 50) * 50;
        GUI.Label(new Rect(w - 99, 179, 83, 24), draftDelay + " ms", theme.Count);
        GUI.Label(new Rect(16, 212, 141, 23), UiText.T("自动补图包大小上限"));
        draftLimit = Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(149, 218, w - 254, 20), draftLimit, 0, 512) / 8) * 8;
        GUI.Label(new Rect(w - 99, 211, 83, 24), draftLimit == 0 ? UiText.T("不限") : draftLimit + " MiB", theme.Count);
        GUI.enabled = true;
        float option = (w - 44) / 3;
        draftRelevance = GUI.Toggle(new Rect(16, 250, option, 27), draftRelevance, UiText.T("相关度优先"), draftRelevance ? theme.Primary : theme.Nav);
        draftFavorites = GUI.Toggle(new Rect(22 + option, 250, option, 27), draftFavorites, UiText.T("收藏优先"), draftFavorites ? theme.Primary : theme.Nav);
        draftDeveloper = GUI.Toggle(new Rect(28 + option * 2, 250, option, 27), draftDeveloper, UiText.T("开发者搜索"), draftDeveloper ? theme.Primary : theme.Nav);
        GUI.Label(new Rect(16,285,105,25),UiText.T("新增与更新"));
        float modeWidth=(w-136)/3;
        for (int i=0;i<ReadModes.Length;i++)
            if(GUI.Button(new Rect(120+i*(modeWidth+2),284,modeWidth-2,26),UiText.T(ReadModes[i]),draftReadMode==i?theme.Primary:theme.Nav))
                draftReadMode=i;
        GUI.Label(new Rect(16,313,w-32,22),draftReadMode==0?UiText.T("手动标记已读，不影响标注审核"):draftReadMode==1?UiText.T("打开道具详情后自动标记已读"):UiText.T("下次启动清除上次未读，保留新检测到的变化"),theme.Muted);
        if (GUI.Button(new Rect(16, 342, 93, 28), UiText.T("恢复默认")))
        { draftCapacity = DefaultPreviewCapacity; draftAuto = true; draftDelay = 250; draftLimit = 64;
          draftReadMode=0; draftRelevance = true; draftDeveloper = draftFavorites = false; }
        if (GUI.Button(new Rect(w - 184, 342, 77, 28), UiText.T("取消"))) previewSettings = false;
        if (GUI.Button(new Rect(w - 99, 342, 83, 28), UiText.T("应用"), theme.Primary)) ApplyPreviewSettings();
    }

    void ScheduleSearch(string query)
    {
        search = query;
        searchPending = !String.IsNullOrEmpty(Input.compositionString);
        if (!searchPending) Filter();
        if (previewEdits.Count == 0 && !fullPreviewRunning) previews.CancelPreparation();
    }

    void RunPreviewWork()
    {
        // The edit, visible page and whole-catalog job must never load three
        // models in a single frame or replace each other's pending archive.
        if (previewEdits.Count > 0)
        {
            UpdatePreviewEdits();
            return;
        }
        float now = Time.realtimeSinceStartup;
        if (visible && !searchPending)
        {
            UpdatePreviews();
            if (Time.realtimeSinceStartup - now >= .003f) return;
            if ((sortMode == SortMode.PreviewFirst && !browseRecents) || lens=="缺预览图") IndexPreviewSources();
        }
        if (fullPreviewRunning && !searchPending && Time.realtimeSinceStartup - now < .004f &&
            (!visible || now - lastInteraction > .15f)) UpdateFullPreview();
    }

    // Label dictionaries and tag arrays are replaced, never edited while being
    // saved. Reload/disable join the one writer before mutating or re-reading.
    sealed class LabelSave
    {
        readonly TagFile file;
        readonly Dictionary<string, string[]> items;
        readonly Dictionary<string, string> colors = new Dictionary<string, string>(IgnoreCase);
        internal Thread Worker;
        internal Exception Error;
        internal LabelSave(TagFile target, Dictionary<string, string[]> labels,
            IEnumerable<string> categories, Dictionary<string, Color32> palette)
        {
            file = target;
            items = labels;
            foreach (string path in categories)
            {
                Color32 color;
                colors[path] = palette.TryGetValue(path, out color) ? ColorHex(color) : null;
            }
        }
        internal void Write()
        {
            try { file.Save(items, colors.Keys, path => colors[path]); }
            catch (Exception e) { Error = e; }
        }
        internal void Start()
        {
            Worker = new Thread(Write) { IsBackground = true, Name = "StudioTagBrowser labels" };
            Worker.Start();
        }
    }

    LabelSave pendingLabels, savingLabels;
    long saveAfter;

    bool QueueLabels(Dictionary<string, string[]> next, HashSet<string> categories,
        Dictionary<string, Color32> colors)
    {
        try
        {
            if (cfgPreviewCapacity == null)
            {
                // Offline use has no player update loop.
                tagFile.Save(next, categories, path => colors.ContainsKey(path) ? ColorHex(colors[path]) : null);
                return true;
            }
            PumpLabels(false);
            if (!writable) return false;
            if (savingLabels == null) tagFile.CheckVersion();
            pendingLabels = new LabelSave(tagFile, next, categories, colors);
            saveAfter = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency / 5;
            return true;
        }
        catch (Exception e)
        {
            LabelFailure(e);
            return false;
        }
    }

    void LabelFailure(Exception e)
    {
        pendingLabels = null;
        writable = false;
        beforeBatch = null;
        Report(UiText.T("标签未写入，请检查文件并刷新目录"), e);
        detailStatus = UiText.T("标签保存失败");
        if (categoryTarget != null) categoryError = status;
    }

    void PumpLabels(bool flush)
    {
        if (savingLabels != null)
        {
            if (!flush && savingLabels.Worker.IsAlive) return;
            savingLabels.Worker.Join();
            var error = savingLabels.Error;
            savingLabels = null;
            if (error != null) { LabelFailure(error); return; }
        }
        if (pendingLabels == null || (!flush && System.Diagnostics.Stopwatch.GetTimestamp() < saveAfter)) return;
        var save = pendingLabels;
        pendingLabels = null;
        if (flush)
        {
            save.Write();
            if (save.Error != null) LabelFailure(save.Error);
            return;
        }
        try { save.Start(); savingLabels = save; }
        catch (Exception e) { LabelFailure(e); }
    }

    void FlushLabels() { PumpLabels(true); }

    void UpdateFavoriteCounts(string[] oldTags, string[] newTags, bool removing)
    {
        int count;
        int delta = removing ? -1 : 1;
        categoryCounts.TryGetValue(FavoriteTag, out count);
        categoryCounts[FavoriteTag] = Math.Max(0, count + delta);
        if (!HasCategory(removing ? newTags : oldTags, "管理"))
        {
            categoryCounts.TryGetValue("管理", out count);
            categoryCounts["管理"] = Math.Max(0, count + delta);
        }
        // Favorites are orthogonal to classification. Keep the primary count unchanged.
    }
}
