using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

public sealed partial class StudioTagBrowser
{
    int viewMode, infoTab;
    string lens, dropPath, tagAfterDrop;
    string[] keysAfterDrop;
    Item dragCandidate;
    Vector2 dragStart;
    bool draggingCard, libraryPopup, advanceAfterEdit;
    readonly List<string> queryHistory=new List<string>(), savedQueries=new List<string>(), quickTags=new List<string>();
    ConfigEntry<string> cfgSaved,cfgQuick,cfgHistory;
    ConfigEntry<int> cfgView;
    static readonly string[] ViewNames={"图文","图片","列表"};
    static readonly string[] Sections={"概览","标注","预览设置","来源"};
    static readonly string[] Lenses={"最近新增","资源更新","未分类","缺中文词","缺预览图","分类冲突","新增配饰"};
    string ActiveLens { get { return lens ?? ""; } }
    bool Scoped { get { return !String.IsNullOrEmpty(lens) || browseCategory!=null || authorScope!=null || untagged || browseRecents || searchTags.Count>0; } }

    void BindWorkspace()
    {
        readMode=Config.Bind("界面状态","新增与更新已读方式",0,new ConfigDescription("0 手动，1 查看详情后，2 重启后清除上次未读；不影响审核任务。",new AcceptableValueRange<int>(0,2)));
        cfgSaved=Config.Bind("界面状态","收藏搜索","","收藏的搜索词");
        cfgHistory=Config.Bind("界面状态","搜索历史","","最近使用的搜索词");
        cfgQuick=Config.Bind("界面状态","最近标签","","快捷打标顺序");
        cfgView=Config.Bind("界面状态","卡片布局",0,"0 图文，1 图片，2 列表");
        viewMode=Mathf.Clamp(cfgView.Value,0,2);
        LoadTerms(cfgQuick.Value,quickTags);
        LoadTerms(cfgSaved.Value,savedQueries);
        LoadTerms(cfgHistory.Value,queryHistory);
    }
    static void LoadTerms(string value,List<string> dest)
    {
        foreach(var t in value.Split('|').Take(8))
            if(t.Length>0) try { dest.Add(Uri.UnescapeDataString(t)); } catch(UriFormatException) {}
    }
    static string Terms(List<string> dest) { return String.Join("|",dest.Select(s=>Uri.EscapeDataString(s)).ToArray()); }
    void Record(List<string> dest,string value)
    {
        if(String.IsNullOrEmpty(value) || value.Trim().Length==0)return;
        value=value.Trim();
        if(dest.Count!=0 && dest[0]==value)return;
        dest.Remove(value);dest.Insert(0,value);
        if(dest.Count>8)dest.RemoveAt(8);
        uiStateDirty=true;
    }
    bool Included(Item item)
    {
        switch(lens)
        {
            case "新增配饰":return item.Change=="accessory";
            case "最近新增":return item.Change=="added";
            case "资源更新":return item.Change=="changed";
            case "分类冲突":return item.Conflict;
            case "缺中文词":
                if(item.Name.Any(ch=>ch>='一'&&ch<='鿿'))return false;
                return item.Index.Code ? (item.Approved==null || item.Approved.Keywords.Length==0) &&
                    (item.Index.Custom==null || item.Index.Custom.Length==0) : item.Index.NameEnd==item.Index.AliasEnd;
            case "缺预览图":return previewIndexed==catalog.Count && !previewKeys.Contains(item.Key);
            default:return true;
        }
    }
    void SwitchScope(string path=null,bool unassigned=false,bool recent=false,string source=null,string key=null,Item[] items=null,string section=null)
    {
        string text=search;
        if(items!=null) BrowseAuthor(source,key,items);
        else Browse(path,unassigned,recent);
        lens=section;
        if(!String.IsNullOrEmpty(text) || section!=null){search=text;Filter();}
        selectedItem=null;
        libraryPopup=false;
    }
    void ShowLibrary(int id)
    {
        float w=popupRect.width-28;
        GUI.Label(new Rect(14,34,w,23),UiText.T("道具管理   /   保留当前关键词"),theme.Heading);
        for(int i=0;i<Lenses.Length;i++)
        {
            string title=UiText.T(Lenses[i]);
            if(i==0)title+=" "+delta.Added;
            if(i==1)title+=" "+delta.Updated;
            if(i==2)title+=" "+untaggedCount;
            if(i==6)title+=" "+delta.Accessories;
            if(GUI.Button(new Rect(14+i%3*(w+5)/3,62+i/3*33,(w-10)/3,28),title,theme.Nav))
                SwitchScope(null,i==2,false,null,null,null,i==2?null:Lenses[i]);
        }
        float third=(w+5)/3;
        if(ActionButton(new Rect(14+third,128,third-5,28),UiText.T("全部已读 (")+UnreadCount+")",UnreadCount>0 && catalogBuild==null,theme.Chip))
            MarkAllRead();
        if(GUI.Button(new Rect(14+2*third,128,third-5,28),new GUIContent(UiText.T("已读：")+UiText.T(ReadModes[readMode.Value]),UiText.T("点击切换手动、查看详情后、重启后。只清除新增和更新提醒，不影响审核。")),theme.Nav))
            SetReadMode((readMode.Value+1)%3);
        if(ActionButton(new Rect(14,162,w,30),UiText.T("打开标注中心   ·   新增 / 待审核 / 需确认"),catalogBuild==null && catalog.Count>0,theme.Primary))
        { libraryPopup=false;StartAnnotationExport(true); }
        GUI.Label(new Rect(14,207,w*.48f,25),UiText.T("收藏的搜索"),theme.Heading);
        GUI.Label(new Rect(19+w*.5f,207,w*.48f,25),UiText.T("最近搜索"),theme.Heading);
        for(int c=0;c<2;c++)
        {
            var list=c==0?savedQueries:queryHistory;
            float x=14+c*(w+8)/2;
            if(list.Count==0)GUI.Label(new Rect(x,238,w/2-7,25),c==0?UiText.T("搜索后点下方收藏"):UiText.T("回车或查看道具后记录"),theme.Muted);
            for(int i=0;i<list.Count;i++)
            {
                float y=237+i*27;
                if(GUI.Button(new Rect(x,y,w/2-33,24),new GUIContent(list[i],list[i]),theme.Row))
                {search=list[i];libraryPopup=false;Filter();}
                if(GUI.Button(new Rect(x+w/2-32,y,24,24),"×",theme.Ghost))
                {list.RemoveAt(i);uiStateDirty=true;break;}
            }
        }
        float bottom=popupRect.height-43;
        if(ActionButton(new Rect(14,bottom,128,28),UiText.T("收藏当前搜索"),search.Trim().Length>0))Record(savedQueries,search);
        if(GUI.Button(new Rect(148,bottom,100,28),UiText.T("清空历史"))){queryHistory.Clear();uiStateDirty=true;}
        if(GUI.Button(new Rect(w-62,bottom,76,28),UiText.T("关闭"),theme.Nav))libraryPopup=false;
    }
    void SetCardMode(int value)
    {
        viewMode=value%3;
        uiStateDirty=true;
    }
    void AdaptView()
    {
        int gap=BrowserLayout.Gap;
        if(viewMode==1)
        {
            layout.CaptionHeight=0;
            layout.ImageSize=Math.Min(ThumbnailSize,Math.Min(layout.CardWidth,layout.GridHeight));
            layout.CardHeight=layout.ImageSize;
        }
        else if(viewMode==2)
        {
            layout.GridInset=0;layout.Columns=1;
            layout.CardWidth=layout.GridWidth;
            layout.CardHeight=Math.Min(layout.GridHeight,Mathf.Clamp(ThumbnailSize,58,92));
            layout.ImageSize=layout.CardHeight;
            layout.CaptionHeight=0;
        }
        layout.Rows=Math.Max(1,(layout.GridHeight+gap)/(layout.CardHeight+gap));
    }

    void SelectDetail(Item item)
    {
        selectedItem=item;
        detailHasOverride=previews.HasManualPreview(item.Key,item.Asset,item.Mod);
        detailAngle=detailScroll=Vector2.zero;
        detailStatus="";
        showDetailOnTop=true;
        RequestBlur();
        Record(queryHistory,search);
        if (item.Change!=null && readMode!=null && readMode.Value==1) MarkRead(item.Key);
    }
    void StepDetail(int dir)
    {
        int n=results.IndexOf(selectedItem)+dir;
        if(n<0 || n>=results.Count)return;
        SelectDetail(results[n]);page=n/Math.Max(1,pageSize);
        lastClickedItem=null;
    }
    HashSet<string> sharedKeys = new HashSet<string>(StringComparer.Ordinal);
    string[] undoKeys;
    // A label affects its ancestors only once per item. Use effective tags before and after
    // the edit so an overridden AI category also disappears from the correct counts.
    void CountItemLabels(string[] tags,int deltaCount)
    {
        if(!HasPrimary(tags))untaggedCount+=deltaCount;
        if(tags==null)return;
        var paths=new HashSet<string>(IgnoreCase);
        foreach(string path in tags)
        {
            if(string.IsNullOrEmpty(path))continue;
            paths.Add(path);
            AddCategoryAncestors(paths,path);
        }
        foreach(string path in paths)
        {
            int n;
            categoryCounts.TryGetValue(path,out n);
            categoryCounts[path]=Math.Max(0,n+deltaCount);
        }
    }
    bool WriteSelection(Dictionary<string,string[]> next,string[] keys,bool undo=false)
    {
        if(!writable)return false;
        // Only the small-edit path can assume one visible row per identity and an intact tree.
        if(keys==null || keys.Length>128 || keys.Any(k=>sharedKeys.Contains(k) || !byKey.ContainsKey(k) || byKey[k].Index==null))
        {
            undoKeys=null;
            return WriteLabels(next);
        }
        if(!QueueLabels(next,customCategories,categoryColors))return false;
        beforeBatch=null;
        undoKeys=undo?null:keys;
        labels=next;
        recentQueries.Clear();
        foreach(var key in keys.Distinct(StringComparer.Ordinal))
        {
            var item=byKey[key];
            CountItemLabels(item.Index.Labels,-1);
            RefreshSearchTags(item);
            CountItemLabels(item.Index.Labels,1);
        }
        sidebarDirty=true;
        if(Scoped || PinFavorites || !String.IsNullOrEmpty(search))Filter(true);
        return true;
    }
    void TagQuickly(string[] keys,string path)
    {
        if(!writable||keys==null||keys.Length==0||!CategoryPaths(tagTree).Contains(path))return;
        var next=new Dictionary<string,string[]>(labels);
        int changed=0;
        foreach(string k in keys)
        {
            string[] tags;
            if(!next.TryGetValue(k,out tags))tags=new string[0];
            if(tags.Contains(path))continue;
            if(PrimaryPaths.Contains(path) && HasPrimary(tags))continue;
            next[k]=tags.Concat(new[]{path}).ToArray();changed++;
        }
        if(changed>0)
        {
            var before=labels;
            if(!WriteSelection(next,keys))return;
            beforeBatch=before;
            Record(quickTags,path);
        }
        status=detailStatus=UiText.T("添加 ")+changed+UiText.T(" 件")+(keys.Length>changed?UiText.T("，跳过重复或已有主类 ")+(keys.Length-changed):UiText.T("  ·  Ctrl+Z 撤销"));
    }
    void TrackDrop()
    {
        var evt=Event.current;
        if(tagAfterDrop!=null && evt.type==EventType.Layout)
        {
            TagQuickly(keysAfterDrop,tagAfterDrop);
            tagAfterDrop=null;keysAfterDrop=null;
        }
        if(evt.rawType==EventType.MouseDown){dragCandidate=null;draggingCard=false;}
        if(dragCandidate!=null && evt.rawType==EventType.MouseDrag && (dragStart-evt.mousePosition).sqrMagnitude>36)
            draggingCard=true;
        dropPath=null;
    }
    void FinishDrop()
    {
        var evt=Event.current;
        if(draggingCard && evt.type==EventType.Repaint)
            GUI.Label(new Rect(evt.mousePosition.x+9,evt.mousePosition.y-29,190,24),dropPath==null?UiText.T("拖到左侧分类"):UiText.T("添加到 ")+UiText.Category(dropPath),theme.Chip);
        if(evt.rawType!=EventType.MouseUp)return;
        if(draggingCard && dropPath!=null && dragCandidate!=null && writable)
        {
            keysAfterDrop=batchMode && batchSelection.Contains(dragCandidate.Key)?batchSelection.ToArray():new[]{dragCandidate.Key};
            tagAfterDrop=dropPath;
        }
        dragCandidate=null;draggingCard=false;
    }
    void CardButton(Rect rect,string text,Item item,int action)
    {
        bool can=action==0?writable:action==2?CanViewModel(item):action==1?CanViewModel(item)||previews.Get(item.Key)!=null:true;
        if(!ActionButton(rect,text,can,action==3?theme.Primary:theme.Nav))return;
        lastClickedItem=null;
        if(action==0)ToggleFavorite(item);
        else if(action==3)SpawnItem(item);
        else if(action==4)QueuePreviewEdits(new[]{item},false,false);
        else {SelectDetail(item);if(action==1)OpenViewer();else OpenModelViewer();}
    }
    void CardActions(Rect card,Item item)
    {
        if(batchMode || !card.Contains(Event.current.mousePosition) || contextMenuItem!=null || draggingCard)return;
        float width=card.width;
        bool row=viewMode==2;
        float n=row?34:Math.Min(32,(width-6)/4);
        float y=row?card.center.y-12:card.y+3;
        float x=card.xMax-3-4*n;
        if(width>=91)
        {
            CardButton(new Rect(x,y,n-1,23),IsFavorite(item)?"★":"☆",item,0);
            CardButton(new Rect(x+n,y,n-1,23),n>=31?UiText.T("大图"):UiText.T("图"),item,1);
            CardButton(new Rect(x+2*n,y,n-1,23),"3D",item,2);
        }
        CardButton(new Rect(x+3*n,y,Math.Max(16,n-1),23),"+",item,3);
        if(deferred.Contains(item) && previewEdits.Count==0)
            CardButton(new Rect(card.x+3,card.y+Math.Max(27,(layout.ImageSize-21)*.5f),Math.Min(width-6,layout.ImageSize-6),21),UiText.T("补图"),item,4);
    }
}
