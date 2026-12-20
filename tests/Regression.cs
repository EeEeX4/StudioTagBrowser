using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

// Compiled only by build.ps1 -Test. Run the plugin's managed logic offline,
// without constructing a Unity component, calling Awake or touching game data.
static class Regression
{
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
            string file = new AssemblyName(e.Name).Name + ".dll";
            foreach (string dir in new[] { @"CharaStudio_Data\Managed", @"BepInEx\core", args[3], @"BepInEx\plugins" })
            {
                string path = Path.Combine(Path.Combine(args[0], dir), file);
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            if (AssemblyName.GetAssemblyName(args[4]).Name == new AssemblyName(e.Name).Name)
                return Assembly.LoadFrom(args[4]);
            return null;
        };
        try
        {
            CheckLayouts();
            CheckFiles(args[1], args[2]);
            CheckDetailArchive(args[2]);
            RunPlugin(args[2]);
            Console.WriteLine("PASS");
            return 0;
        }
        catch (Exception e)
        {
            for (; e != null; e = e.InnerException) Console.Error.WriteLine(e.GetType().Name + " " + e.Message + " " + e.StackTrace);
            return 1;
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void RunPlugin(string scratch) { StudioTagBrowser.CheckLogic(scratch); }

    internal static void Require(bool pass, string reason)
    {
        if (!pass) throw new Exception(reason);
    }

    static void CheckDetailArchive(string scratch)
    {
        string archive = Path.Combine(scratch, "detail.zipmod");
        var data = new byte[4096];
        new Random(21).NextBytes(data);
        using (var zip = new ICSharpCode.SharpZipLib.Zip.ZipOutputStream(File.Create(archive)))
        {
            foreach (string key in new[] { "stored", "deflated" })
            {
                var entry = new ICSharpCode.SharpZipLib.Zip.ZipEntry("abdata/" + key);
                if (key == "stored") entry.CompressionMethod = ICSharpCode.SharpZipLib.Zip.CompressionMethod.Stored;
                zip.PutNextEntry(entry);
                zip.Write(data, 0, data.Length);
                zip.CloseEntry();
            }
        }
        foreach (string key in new[] { "stored", "deflated" })
        {
            foreach (bool hd in new[] { false, true })
            {
                var job = new PreviewSource(archive, key, scratch, hd);
                try
                {
                    for (int i = 0; i < 500 && !job.Finished; ++i) System.Threading.Thread.Sleep(10);
                    Require(job.Finished && job.Error == null, key + " extraction " + job.Error);
                    if (hd) Require(job.Percent == 100 && data.SequenceEqual(File.ReadAllBytes(job.FileName)), "HD extraction");
                    else Require(job.FileName == null, "thumbnail path changed");
                }
                finally { job.Cancel(); }
                Require(Directory.GetFiles(scratch, "preview-*.tmp").Length == 0, "staging leak");
            }
        }
        File.Delete(archive);
        Console.WriteLine("HD stored/deflated staging, progress and cleanup OK");
    }

    static void CheckLayouts()
    {
        int cases = 0;
        foreach (int width in new[] {520, 640, 809, 810, 820, 940, 1280, 1525, 1920, 3840})
        foreach (int height in new[] {350, 400, 560, 640, 720, 1064, 2160})
        foreach (int sidebar in new[] {150, 180, 204, 320, 480})
        foreach (int tile in new[] {56, 76, 100, 132, 164})
        for (int flags = 0; flags < 16; ++flags)
        {
            var b = BrowserLayout.Measure(width, height, sidebar, tile, (flags&1)!=0,
                (flags&2)!=0, (flags&4)!=0, (flags&8)!=0);
            Require(b.Capacity > 0 && b.CardWidth >= b.ImageSize && b.ImageSize >= 48, "unusable tile");
            Require(b.CardWidth >= 56 && b.CardHeight - b.ImageSize >= 19, "caption clipped");
            Require(b.GridWidth >= 314 && b.GridX + b.GridWidth == width - BrowserLayout.Margin, "grid toolbar clipped");
            Require(b.GridInset + (b.CardWidth + BrowserLayout.Gap) * b.Columns - BrowserLayout.Gap <= b.GridWidth, "grid too wide");
            Require((b.CardHeight + BrowserLayout.Gap) * b.Rows - BrowserLayout.Gap <= b.GridHeight, "grid too tall");
            Require(b.GridY + b.GridHeight < b.ProgressY && b.ProgressY <= b.BatchY && b.BatchY <= b.FooterY, "overlap");
            Require(b.BodyBottom - b.BodyTop >= 138, "sidebar too small");
            Require(BrowserLayout.PageFor(30414, b.Capacity, 30415) == 30414 / b.Capacity, "last page");
            Require(BrowserLayout.PageFor(640, b.Capacity, 0) == 0, "empty results");
            cases++;
        }
        Console.WriteLine("Layout combinations: " + cases);
    }

    static void CheckFiles(string root, string scratch)
    {
        string path = Path.Combine(scratch, "roundtrip.xml");
        var legacy = Path.Combine(root, "StudioTagBrowser.tags.share.xml");
        bool full = File.Exists(legacy);
        if (full) File.Copy(legacy, path);
        else File.WriteAllText(path,"<tags><item key='game/1/1/1'><tag>家具/灯具</tag></item></tags>");
        var store = new TagFile(path);
        Dictionary<string, string> colors;
        var original = store.Read(out colors);
        Require(original.Count == (full ? 30340 : 1) && original.Values.Sum(x => x.Length) == (full ? 43931 : 1), "share library count");
        colors.Add("Test/类别 & A", "#70DAE489");
        store.Save(original, colors.Keys, k => colors[k]);
        var reloaded = store.Read(out colors);
        Require(original.Count == reloaded.Count && original.All(x => x.Value.SequenceEqual(reloaded[x.Key])), "tag round trip");
        Require(colors["Test/类别 & A"] == "#70DAE489", "category color");
        Require(File.Exists(path + ".previous"), "backup");
        File.AppendAllText(path, "  ");
        bool guarded = false;
        try { store.Save(original, colors.Keys, k => colors[k]); } catch (IOException) { guarded = true; }
        Require(guarded && File.ReadAllText(path).EndsWith("  "), "external edit lost");
        File.WriteAllText(path, "<other />");
        guarded = false;
        try { store.Read(out colors); } catch (FormatException) { guarded = true; }
        Require(guarded, "wrong root accepted");
        guarded = false;
        try { store.Save(original, new string[0], k => null); } catch (InvalidOperationException) { guarded = true; }
        Require(guarded && File.ReadAllText(path) == "<other />", "corrupt file overwritten");
        Console.WriteLine("Tag library: backup and external edits OK");
    }
}

public sealed partial class StudioTagBrowser
{
    internal static void CheckLogic(string scratch)
    {
        string[] titles = { "道具浏览器", "Items", "アイテム", "아이템" };
        for (int i=0; i<titles.Length; ++i)
        {
            UiText.Language = i;
            Regression.Require(UiText.T("道具浏览器")==titles[i],"language "+i);
            Regression.Require(UiText.Category("保存")=="保存" && UiText.Category("自建/灯具")=="自建/灯具","custom categories");
            Regression.Require(UiText.T("BH-12")=="BH-12" && UiText.T(null)==null,"unknown keys");
            foreach (var path in DefaultPaths)
                Regression.Require((UiText.Category(path)==path)==(i==0) || i==2,"localized path "+path);
            Regression.Require(UiText.Leaf("家具/灯具")==new[]{"灯具","Lights","照明","조명"}[i],"category leaf");
        }
        UiText.Language = 0;
        var type = typeof(StudioTagBrowser);
        var b = (StudioTagBrowser)FormatterServices.GetUninitializedObject(type);
        foreach (var f in type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        {
            if (f.FieldType == typeof(string)) continue;
            if (f.FieldType.IsGenericType && f.FieldType.Namespace == "System.Collections.Generic")
                f.SetValue(b, Activator.CreateInstance(f.FieldType));
            if (f.FieldType == typeof(TagFile)) f.SetValue(b, new TagFile(Path.Combine(scratch, f.Name == "aliasFile" ? "aliases.xml" : "fixture.xml")));
            if (f.FieldType == typeof(TagNode)) f.SetValue(b, new TagNode { Path = "" });
        }
        CheckCatalogIndex();
        Regression.Require(PrimaryPaths.Contains("武器与载具/机甲") && PrimaryPaths.Contains("场景/供电设施") && PrimaryPaths.Contains("配饰/发型与发片") && PrimaryPaths.Contains("配饰/腿部与足饰") && DefaultPaths.Length==91,"shared taxonomy");
        var example=new Item { Approved=new ApprovedAnnotation{Tags=new[]{"武器与载具/机甲","风格/现代"},Keywords=new[]{"机器人"}}};
        var effective=MergeApproved(example,new[]{"家具/灯具",FavoriteTag,"自建/主题"});
        Regression.Require(example.Conflict && !effective.Contains("武器与载具/机甲") && effective.Contains("家具/灯具") && effective.Contains("机器人") && effective.Contains("自建/主题") && effective.Contains(FavoriteTag),"priority");
        Regression.Require(!HasPrimary(new[]{"管理/常用收藏","风格/现代","自建/灯具"}) && MergeApproved(example,new[]{FavoriteTag}).Contains("武器与载具/机甲"),"fallback");
        var testFile=Path.Combine(scratch,"fixture.xml");
        File.WriteAllText(testFile,"<catalog inventory='2'><item id='existing' key='mod/old' category='room'/><item id='gone' key='mod/missing'/></catalog>");
        var added=new Item{Key="mod/new",Name="Sofa",NativePath="room"};
        var updated=new Item{Key="mod/old",Name="New chair",NativePath="room"};
        var diff=Delta.Scan(new List<Item>{added,updated},testFile);
        Regression.Require(diff.Added==1 && diff.Updated==1 && diff.Removed==1 && diff.Write,"incremental diff");
        var accessory = new Item{Key="mod/Hair/647158/1/1",Group=647158,Name="Ribbon",NativePath="Hair"};
        string id=AliasKey(accessory);
        File.WriteAllText(testFile,"<catalog inventory='3' variants='1' notices='1'><item id='"+id+"' key='"+accessory.Key+"' category='Hair' change='accessory'/></catalog>");
        var dupe=new Item{Key=accessory.Key,Name=accessory.Name,Group=accessory.Group,NativePath="Hair"};
        diff=Delta.Scan(new List<Item>{accessory,dupe},testFile);
        Regression.Require(!diff.Write && !diff.Fresh && diff.Accessories==1 && diff.Added==0 && dupe.Change==null,"distinct accessory persistence");
        diff.Acknowledge(new[]{accessory});
        Regression.Require(diff.Accessories==0 && accessory.Change==null && accessory.Detected=="accessory","read leaves review untouched");
        diff=Delta.Scan(new List<Item>{accessory},testFile);
        Regression.Require(diff.Accessories==0 && accessory.Change==null,"read survives reload");
        File.Delete(testFile+".read");
        var archive=Path.Combine(scratch,"change.zipmod");
        Action<byte> writeBundle=value=>{
            using(var zip=new ICSharpCode.SharpZipLib.Zip.ZipOutputStream(File.Create(archive)))
            {
                foreach(string name in new[]{"a","b"})
                {
                    zip.PutNextEntry(new ICSharpCode.SharpZipLib.Zip.ZipEntry("abdata/"+name));
                    zip.WriteByte(name=="a"?value:(byte)7);
                    zip.CloseEntry();
                }
            }
        };
        writeBundle(3);
        var assets=new List<Item>{new Item{Key="test/a",Bundle="a",Archive=archive,Name="A",NativePath="P"},
                                  new Item{Key="test/b",Bundle="b",Archive=archive,Name="B",NativePath="P"}};
        var marks=new BundleMarks();
        var baseline=new System.Xml.Linq.XElement("catalog");
        foreach(var x in assets)
        {
            string mark=marks.Get(x);
            Regression.Require(mark.Length>0,"ZIP entry metadata");
            baseline.Add(new System.Xml.Linq.XElement("item",new System.Xml.Linq.XAttribute("key",x.Key),
                new System.Xml.Linq.XAttribute("id",AliasKey(x)),new System.Xml.Linq.XAttribute("category","P"),
                new System.Xml.Linq.XAttribute("revision","10-100"),new System.Xml.Linq.XAttribute("bundleMark",mark)));
        }
        baseline.Save(testFile);
        Regression.Require(Delta.Scan(assets,testFile).Updated==0,"repack without content change");
        writeBundle(4);
        diff=Delta.Scan(assets,testFile);
        Regression.Require(diff.Updated==1 && assets[0].Change=="changed" && assets[1].Change==null,"only the modified asset");
        File.Delete(archive);
        File.WriteAllText(testFile,"<tags/>");
        Regression.Require(DefaultPreviewCapacity == 1024 && b.PreviewCapacity == 1024, "default cache");
        Regression.Require(CapacityFor(512, 72) == 512 && CapacityFor(4096, 72) == 4096 &&
            CapacityFor(99999, 72) == 4096 && CapacityFor(64, 360) == 361, "cache limits or page protection");
        b.pageSize = 1;
        b.search = b.sidebarFilter = "";
        b.ReadLabels();
        b.CheckSearchIndex();
        b.CheckQueries();
    }

    static class LegacyRows
    {
        public static List<Sideloader.AutoResolver.StudioResolveInfo> LoadedStudioResolutionInfo;
    }
    static class ModernRows
    {
        public static IEnumerable<Sideloader.AutoResolver.StudioResolveInfo> GetStudioResolveInfos(int local, bool onlyItems)
        {
            return LegacyRows.LoadedStudioResolutionInfo.Where(x=>x.LocalSlot==local && (!onlyItems || x.ResolveItem));
        }
    }
    static void CheckCatalogIndex()
    {
        LegacyRows.LoadedStudioResolutionInfo=new List<Sideloader.AutoResolver.StudioResolveInfo>{
            new Sideloader.AutoResolver.StudioResolveInfo{LocalSlot=900, Slot=7, GUID="other", ResolveItem=false},
            new Sideloader.AutoResolver.StudioResolveInfo{LocalSlot=900, Slot=8, GUID="example", ResolveItem=true, Author="A", Name="B"}
        };
        foreach (Type t in new[]{typeof(ModernRows),typeof(LegacyRows)})
        {
            var lookup=new StudioLookup(t);
            var row=lookup.Resolve(900);
            Regression.Require(lookup.Available && row.GUID=="example" && row.Slot==8 && row.Author=="A" &&
                row.Name=="B" && lookup.Resolve(8)==null,"Studio lookup: "+lookup.Mode);
            Console.WriteLine("Sideloader "+lookup.Mode+" OK");
        }
        var unsupported=new StudioLookup(typeof(Regression));
        Regression.Require(!unsupported.Available && unsupported.Resolve(900)==null,"unsupported lookup");
        Regression.Require(new StudioLookup(typeof(Sideloader.AutoResolver.UniversalAutoResolver)).Available, "installed Sideloader API");
        var mod = new BrowserMod {
            Author = "Author", Name = "Example", GUID = "test", Slot = 4 };
        var original = new Dictionary<string, string[]> {
            { "game/1/2/3", new[] { "group/b", "GROUP/A" } },
            { "mod/test/1/2/4", new[] { "group/a" } },
            { "game/1/2/5", new[] { "group", "group/a" } }
        };
        var a = new Item { Group = 1, Category = 2, Slot = 3, Mod = mod, Name = "Z", Bundle = "b" };
        var b = new Item { Group = 1, Category = 2, Slot = 5, Name = "A", Bundle = "a" };
        var c = new Item { Group = 1, Category = 2, Slot = 6, Name = "C", Bundle = "b" };
        var build = new CatalogBuild {
            Items = new List<Item> { b, c, a }, OriginalLabels = original,
            PngNames = new[] { "x.png", "p/00000001-00000002-A.png", "a/longer/00000001-00000002-a.png" }
        };
        build.Index(null);
        if (build.Error != null) throw build.Error;
        Regression.Require(build.Done && build.ByKey.Count == 3 && build.Items.SequenceEqual(new[] {a,b,c}) &&
            build.Queue.SequenceEqual(new[] {b,c,a}), "catalog or batch order");
        Regression.Require(original.ContainsKey("game/1/2/3") && original[a.Key].Length == 1 &&
            !build.Labels.ContainsKey("game/1/2/3") && build.Labels[a.Key].Length == 2, "legacy migration modified input");
        Regression.Require(build.Counts["group"] == 2 && build.Counts["group/a"] == 2 &&
            build.Untagged == 3 && build.Authors.Count == 2 && build.AuthorMap[a].Name == "Author", "catalog tag counts");
        Regression.Require(build.Packaged.Count == 1 && build.Packaged["00000001-00000002-A"].StartsWith("a/longer"),
            "packaged path preference");
        Regression.Require(ItemPreviews.LibraryImage("mod/示例","a","b","123") ==
            "1C8F7FAD159C17AB84C4CA8998A8885BE92B01838F200B94F219BFE6C43EEF4B.jpg", "portable thumbnail identity");
        Regression.Require(!ItemPreviews.ReachedCleanupLimit(160, 1024) &&
            ItemPreviews.ReachedCleanupLimit(320, 0) && ItemPreviews.ReachedCleanupLimit(8, 320L * 1048576),
            "resource cleanup bounds");
        Console.WriteLine("Catalog ordering, label migration, deduplication, preview index and cleanup limits OK");
        var same = new Item { Group=1, Category=2, Slot=7, Mod=mod, Name="Z", Bundle="b" };
        var different = new Item { Group=1, Category=2, Slot=8, Mod=mod, Name="Other", Bundle="b" };
        string initialId=AliasKey(a);
        var split=new CatalogBuild { Items=new List<Item>{same,different,a}, OriginalLabels=new Dictionary<string,string[]>{{a.Key,new[]{"风格/现代"}}}, PngNames=new string[0] };
        split.Index(null);
        if(split.Error!=null)throw split.Error;
        Regression.Require(split.Items.Count==2 && split.Items.Contains(a) && split.Collapsed==1 && split.SharedKeys.Count==0 &&
            split.ByKey.Count==2 && a.Key!=different.Key && AliasKey(a)==initialId && split.Labels.ContainsKey(a.Key) &&
            split.Labels.ContainsKey(different.Key) && split.OriginalLabels.Count==1,"variant identity and inherited labels");
        string stable=a.Key;
        var single=new CatalogBuild { Items=new List<Item>{a}, OriginalLabels=split.Labels, PngNames=new string[0] };
        single.Index(null);
        Regression.Require(single.Error==null && a.Key==stable && AliasKey(a)==initialId,"remaining variant after uninstall");
    }

    void CheckNavigation(Item a, Item b, Item c)
    {
        GoBack();
        Browse();
        Regression.Require(history.Count == 0, "empty back or same scope");
        Browse("家具");
        search = "Green";
        sortMode = SortMode.ByName;
        var group = itemAuthorMap[a];
        AddSearchTag(group.Name, group.Key, group.Items);
        AddSearchTag("家具");
        page = 1;
        selectedItem = b;
        sidebarFilter = "lamp";
        tagScroll = new UnityEngine.Vector2(0, 31);
        JumpToMod(b);
        int depth = history.Count;
        JumpToMod(b);
        Regression.Require(history.Count == depth, "same mod should not add another step");
        selectedItem = a;
        JumpToAuthor(a);
        Regression.Require(results.Contains(c), "author drill-down");
        GoBack();
        Regression.Require(authorScopeKey == itemModMap[a].Key && selectedItem == a && !results.Contains(c),
            "back to mod");
        sidebarFilter = "";
        selectedItem = c;
        CycleSortMode();
        GoBack();
        Regression.Require(browseCategory == "家具" && search == "Green" && searchTags.Count == 2 &&
            searchScopes.ContainsKey(group.Key) && sortMode == SortMode.ByName && page == 1 && returnIndex == 1 &&
            selectedItem == b && tagScroll.y == 31 && sidebarFilter == "lamp" && results.SequenceEqual(new[]{a,b}),
            "back to scoped search and detail");
        GoBack();
        Regression.Require(history.Count == 0 && !searching && selectedItem == null && results.Count == catalog.Count,
            "back to all");
        page = 1;
        JumpToMod(b);
        pageSize = 2;
        GoBack();
        Regression.Require(page == 0 && returnIndex == 1 && selectedItem == null, "right click and resized grid");
        pageSize = 1;
        for (int i = 0; i < 40; ++i) Browse(i % 2 == 0 ? "家具" : "风格");
        Regression.Require(history.Count == HistoryLimit, "history size bound");
        Browse();
        history.Clear();
        ResetViewer();
        ZoomViewer(2, new UnityEngine.Vector2(25, -10));
        Regression.Require(viewerZoom == 2 && viewerPan.x == -25 && viewerPan.y == 10, "zoom pivot");
        ZoomViewer(10, UnityEngine.Vector2.zero);
        Regression.Require(viewerZoom == 4 && LimitPan(100, 260, 200) == 30 && LimitPan(-10, 100, 200) == 0,
            "zoom and pan limits");
        viewerOpen = true;
        viewerItem = a;
        selectedItem = a;
        HandleEscape();
        Regression.Require(!viewerOpen && !viewerPending && viewerItem == null && selectedItem == a, "Esc should only close enlarged view");
        viewerModel = true;
        ResetViewer();
        RotateModel(new UnityEngine.Vector2(200, -100));
        Regression.Require(modelDirty && modelAngle.x == -90 && modelAngle.y == -45 &&
            detailAngle.x == 0 && detailAngle.y == 0, "3D orbit should not change the saved detail angle");
        ResetViewer();
        Regression.Require(!modelDirty && modelAngle.x == 0 && modelAngle.y == 0 && viewerZoom == 1, "3D reset");
        viewerModel = false;
        selectedItem = null;
        ResetViewer();
        Console.WriteLine("Back stack, source filters, page anchors, selected detail, viewer zoom, pan and Esc OK");
    }

    void CheckSearchIndex()
    {
        var code = new Item { Key = "code", Name = "BH-12", TranslatedName = "错误译名",
            Approved = new ApprovedAnnotation { Aliases = new[]{"BH-12机器人","人形机器人","BH-12"},
                Keywords = new string[0], Tags = new[]{"角色配饰/角色与生物模型"} } };
        code.Approved.Bind(code);
        code.Index = new SearchData(code,null,MergeApproved(code,null));
        Regression.Require(code.Title=="BH-12" && new Query("BH-12",false).Rank(code.Index)==0 &&
            code.Index.Find("bh12",false)==2 && code.Index.Find("错误译名",false)<0 &&
            code.Index.Find("机器人",false)==5 && HasCategory(code.Index.Labels,"人形机器人") &&
            !HasCategory(code.Index.Labels,"BH-12"), "raw codes and legacy keywords");
        code.Index.UpdateTags(code.Index.Labels,new[]{"别的词"});
        Regression.Require(code.Index.Find("bh-12",false)==0 && code.Index.Find("人形机器人",false)==5,
            "manual alias keeps code and tags");
        foreach(string model in new[]{"MiG-29A","HMM-01","C100","BH-12","F-14A","VF-1AS","089"})
            Regression.Require(IsModelCode(model), "model code "+model);
        foreach(string plain in new[]{"Desk Lamp 2","Cup01","Window 6","Chair 16 AA","Shelf_01","car15"})
            Regression.Require(!IsModelCode(plain), "ordinary name "+plain);
        var light=new Item {Name="Desk Lamp 2"};
        light.Index=new SearchData(light,null,null);
        Regression.Require(light.Title=="台灯2" && light.Name=="Desk Lamp 2" &&
            new Query("Desk Lamp 2",false).Rank(light.Index)==0 && new Query("台灯2",false).Rank(light.Index)>=0 &&
            new Query("台灯 2",false).Rank(light.Index)>=0 && NumberedName("Desk_Lamp_02",null)=="台灯02" &&
            NumberedName("Chair 16 AA",null)==null && NumberedName("Fern 1",new[]{"蕨类1"})=="蕨类1",
            "numbered names preserve stems and leading zeroes");
        Console.WriteLine("Original code, legacy tags, title and number search OK");
        var overrides = new Dictionary<string,string[]>();
        var sibling = new Item {Key="same",Name="Wall",Bundle="a"};
        overrides[AliasKey(sibling)] = new[]{"墙壁"};
        Regression.Require(OverrideFor(overrides,sibling)[0]=="墙壁" &&
            OverrideFor(overrides,new Item {Key="same",Name="Wall",Bundle="b"})==null &&
            OverrideFor(overrides,new Item {Key="same",Name="Floor",Bundle="a"})==null,"shared slot isolation");
        var chest = new SearchData(new Item { Name = "Chest 2", TranslatedName = "胸部 2" }, null,
            new[] {"生活杂物/箱包容器"});
        Regression.Require(chest.Find("胸部",false) < 0 && chest.Find("宝箱",false) == 2, "cache conflict");
        var jp = new SearchData(new Item { Name = "アイス箱 ゴミ箱 おにぎり 木の机" },null,null);
        Regression.Require(jp.Find("椅子",false) < 0 && jp.Find("垃圾桶",false) == 2 &&
            jp.Find("饭团",false) == 2 && jp.Find("桌子",false) == 2, "Japanese longest match");
        var mag = new SearchData(new Item { Name = "Magazine", NativePath = "Demo" },null,new[]{"武器与载具/热兵器科幻"});
        Regression.Require(mag.Find("弹匣",false) == 2 && mag.Find("杂志",false) < 0,"weapon context");
        mag.UpdateTags(new[]{"生活杂物/书籍文具"},null);
        Regression.Require(mag.Find("弹匣",false) < 0 && mag.Find("杂志",false) == 2,"retag");
        mag.UpdateTags(null,new[]{"周刊"});
        Regression.Require(mag.Find("周刊",false)==2 && mag.Find("demo",false)==3 && mag.Find("magazine",false)==0,"override keeps metadata");
        chest.UpdateTags(null,new string[0]);
        Regression.Require(chest.Find("胸部",false)<0 && chest.Find("宝箱",false)<0 && chest.Find("chest",false)==1,"empty override");
        var lamp = new SearchData(new Item {Name="Desk_Lamp"},null,null);
        Regression.Require(new Query("台灯", false).Rank(lamp)==0 && new Query("灯",false).Rank(lamp)==2,"phrase and single character");
        var eyewear = new SearchData(new Item {Name="Frame"},null,new[]{"配饰/眼镜与眼罩"});
        var cobra = new SearchData(new Item {Name="眼镜王蛇"},null,new[]{"武器与载具/冷兵器"});
        var glasses = new Query("眼镜",false);
        Regression.Require(glasses.Rank(eyewear)>=0 && glasses.Rank(eyewear)<glasses.Rank(cobra) &&
            new Query("眼镜王蛇",false).Rank(cobra)==0,"category before compound word");
        Regression.Require(lamp.Find("桌子",false) < 0, "desk lamp isn't a desk");
        var scene = new SearchData(new Item {Name="Amusement Park Part_BayWindowLG Crystal Pistol Grip"},null,null);
        Regression.Require(scene.Find("窗户",false)==2 && scene.Find("baywindowlg",false)==1 && scene.Find("水",false)<0 &&
            scene.Find("水晶",false)==2 && scene.Find("公园",false)<0 && scene.Find("游乐园",false)==2 &&
            scene.Find("手枪",false)<0 && scene.Find("握把",false)==2, "phrases, compounds, CamelCase");
        var rock = new SearchData(new Item {Name="Rocket"} ,null,new[]{"场景/地形天空水体"});
        Regression.Require(rock.Find("水",false)<0 && rock.Find("石头",false)<0 && rock.Find("地形天空水体",false)==5,"compound and token boundaries");
        Console.WriteLine("Chinese aliases, Japanese phrases, tag disambiguation, override and translation conflict OK");
        var wood = new Item { Key = "wood", Name = "Wooden Chair", NativePath = "Furniture/Seating",
            TranslatedName = "木椅", TranslatedPath = "家具/坐具", Bundle = "internal-hidden.unity3d" };
        var wheel = new Item { Key = "wheel", Name = "Wheelchair" };
        var sofa = new Item { Key = "sofa", Name = "Blue Sofa" };
        var pillow = new Item { Key = "pillow", Name = "Sofa Pillow" };
        var exact = new Item { Key = "exact", Name = "Chair" };
        catalog.AddRange(new[] { wood, wheel, pillow, sofa, exact });
        foreach (var item in catalog) labels[item.Key] = new[] { "家具/桌椅沙发" };
        search = "chair"; Filter();
        Regression.Require(results.SequenceEqual(new[] {exact, wood, wheel}), "exact name first");
        search = "chair -w"; Filter();
        Regression.Require(results.SequenceEqual(new[] {exact}), "exclude word prefix");
        search = "chair -wheel"; Filter();
        Regression.Require(results.SequenceEqual(new[] {exact, wood}), "negative prefix restored candidates");
        search = "-chair"; Filter();
        Regression.Require(results.SequenceEqual(new[] {pillow, sofa}), "negative only");
        search = "WOODEN_CHAIR"; Filter();
        Regression.Require(results.SequenceEqual(new[] {wood}), "space to underscore");
        search = "木椅　seating\t家具/坐具"; Filter();
        Regression.Require(results.SequenceEqual(new[] {wood}), "translated and native paths");
        search = "沙发"; Filter();
        Regression.Require(results.SequenceEqual(new[] {sofa, pillow}), "seat over accessory and no unrelated chairs");
        search = "桌"; Filter();
        search = "桌椅"; Filter();
        search = "桌椅沙发"; Filter();
        Regression.Require(results.Count == 5, "compound chip query and prefix");
        search = "internal-hidden"; Filter();
        Regression.Require(results.Count == 0 && new Query(search, true).Rank(wood.Index) >= 0, "developer field isolation");
        labels[wood.Key] = new[] { "自定义/试验" };
        RefreshSearchTags(wood);
        Regression.Require(wood.Index.Find("试验", false) >= 0 && wood.Index.Find("桌椅沙发", false) < 0,
            "tag update should replace old matches");
        catalog.Clear();
        labels.Clear();
        recentQueries.Clear();
        search = "";
        Filter();
        Console.WriteLine("Search ranking, aliases, translation, exclusions, negative cache expansion, developer and tag updates OK");
    }

    void CheckQueries()
    {
        var a = new Item { Key = "a", Name = "Green Chair" };
        var b = new Item { Key = "b", Name = "Green Lamp" };
        var c = new Item { Key = "c", Name = "Green Chair 2" };
        var d = new Item { Key = "d", Name = "Desk" };
        a.Mod = b.Mod = new BrowserMod {
            Name = "West Hall", Author = "Jane", GUID = "test.west" };
        c.Mod = new BrowserMod {
            Name = "East Hall", Author = "Jane", GUID = "test.east" };
        catalog.AddRange(new[] {a,b,c,d});
        foreach (var item in catalog) byKey.Add(item.Key, item);
        labels.Add(a.Key, new[] {"家具/桌椅沙发", "风格/现代"});
        labels.Add(b.Key, new[] {"家具/灯具"});
        labels.Add(c.Key, new[] {"家具厂", "风格/现代"});
        UpdateChoices();
        RebuildCounts();
        RebuildAuthors();
        CheckNavigation(a, b, c);
        Regression.Require(categoryCounts["家具"] == 2 && untaggedCount == 2, "category boundary");
        SetSidebarFilter("___no_match___");
        BuildSidebarRows();
        Regression.Require(sidebarRows.Count == 0, "empty sidebar filter");
        SetSidebarFilter("");
        SetSidebarTab(SidebarTab.Custom);
        BuildSidebarRows();
        Regression.Require(sidebarRows.Count == 0, "empty custom tab");
        SetSidebarTab(SidebarTab.Authors);
        SetSidebarFilter("West");
        BuildSidebarRows();
        Regression.Require(sidebarRows.Count == 2 && sidebarRows[1].Mod.Name == "West Hall", "mod sidebar");
        JumpToAuthor(a);
        search = "Jane test.west";
        Filter();
        Regression.Require(results.SequenceEqual(new[] {a,b}), "author and GUID");
        JumpToMod(a);
        RebuildAuthors();
        Filter();
        Regression.Require(results.SequenceEqual(new[] {a,b}) && authorScope != null, "MOD scope lost on reload");
        Browse("家具");
        batchSelection.Add("a");
        batchSelection.Add("b");
        search = "GREEN　chair";
        Filter();
        Regression.Require(results.SequenceEqual(new[] {a}) && batchSelection.SetEquals(new[] {"a"}), "scoped text & selection");
        ClearSearch();
        AddSearchTag("风格/现代");
        Regression.Require(results.SequenceEqual(new[] {a}), "category AND");
        RemoveSearchTag(0);
        Regression.Require(results.Count == 2 && !searching, "last chip removed");
        AddSearchTag("source", "scope", new[] {b,c});
        Regression.Require(results.SequenceEqual(new[] {b}), "source AND");
        recentKeys.AddRange(new[] {"d","missing","b","a"});
        Browse(recent: true);
        search = "green";
        Filter();
        Regression.Require(results.SequenceEqual(new[] {b,a}) && searchTags.Count == 0, "recent order and scope");
        Browse(unassigned: true);
        Regression.Require(results.Count==2 && results.Contains(d) && results.Contains(c), "items without standard main category");
        Browse();
        search = "gr"; Filter();
        Regression.Require(results.Count == 3, "global text");
        search = "GREEN chair"; Filter();
        Regression.Require(results.SequenceEqual(new[] {a,c}), "incremental tokens");
        search = "gr"; Filter();
        Regression.Require(results.Count == 3, "backspace");
        for (int q = 0; q < 9; ++q) { search = "empty" + q; Filter(); }
        Regression.Require(recentQueries.Count == 6, "bounded text cache");
        Browse();
        sortMode = SortMode.PreviewFirst;
        previewKeys.Add("b");
        previewIndexed = catalog.Count;
        Filter();
        Regression.Require(results[0] == b, "preview priority independent of texture cache");
        sortMode = SortMode.ByMod;
        Filter();
        page = 2;
        var batch = new CategoryPicker {Batch = true, ItemKeys = new[] {"a","b"}, Paths = new[] {"管理/待确认"}};
        batch.Selected.Add("管理/待确认");
        ApplyCategories(batch);
        Regression.Require(beforeBatch != null && page == 2 && HasCategory(labels["a"], "管理"), "batch or page reset");
        Regression.Require(WriteLabels(beforeBatch) && !HasCategory(labels["a"], "管理"), "undo");
        ApplyCategories(batch);
        ToggleFavorite(d);
        Regression.Require(beforeBatch == null && IsFavorite(d) && page == 2, "stale undo after favorite");
        Regression.Require(categoryCounts[FavoriteTag] == 1 && untaggedCount == 2, "favorite count");
        search = "常用收藏"; Filter();
        Regression.Require(results.SequenceEqual(new[] {d}), "search favorite tag");
        ToggleFavorite(d);
        Regression.Require(results.Count == 0 && categoryCounts[FavoriteTag] == 0 && untaggedCount == 2, "stale favorite query");
        ToggleFavorite(d);
        Regression.Require(results.Count == 1 && results[0] == d, "favorite re-added");
        Browse();
        var save = new LabelSave(tagFile, labels, customCategories, categoryColors);
        save.Start();
        Regression.Require(save.Worker.Join(5000) && save.Error == null, "background save");
        ReadLabels();
        Regression.Require(IsFavorite(d), "saved favorite persisted");
        EditCategory("", true);
        categoryDraft = "Custom";
        SaveCategory();
        EditCategory("Custom", true);
        categoryDraft = "Nested";
        SaveCategory();
        batch.Paths = new[] {"Custom/Nested"};
        batch.Selected.Clear();
        batch.Selected.Add(batch.Paths[0]);
        ApplyCategories(batch);
        EditCategory("Custom", false);
        categoryDraft = "Renamed";
        SaveCategory();
        Regression.Require(HasCategory(labels["a"], "Renamed/Nested") && !customCategories.Contains("Custom"), "rename subtree");
        ConfirmDeleteCategory("Renamed");
        DeleteCategory();
        Regression.Require(!HasCategory(labels["a"], "Renamed") && IsFavorite(d), "delete subtree isolation");
        Console.WriteLine("Scopes, empty lists, source index, paging, batch undo, favorites and category edits OK");
        Console.WriteLine("Cache bounds, prefix search, invalidation and background save OK");
    }
}
