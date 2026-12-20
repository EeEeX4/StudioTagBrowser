using System;
using System.IO;
using System.Xml;
using System.Collections.Generic;
using System.Linq;
using ICSharpCode.SharpZipLib.Zip;

public sealed partial class StudioTagBrowser
{
    Delta delta = new Delta();
    BepInEx.Configuration.ConfigEntry<int> readMode;
    bool firstInventory = true, refilterNotices;
    static readonly string[] ReadModes = { "手动", "查看详情后", "重启后" };
    bool NoticeLens { get { return lens=="最近新增" || lens=="新增配饰" || lens=="资源更新"; } }
    void SetReadMode(int mode)
    {
        if (mode>=0 && mode<ReadModes.Length) readMode.Value=mode;
    }
    int UnreadCount { get { return delta.Added+delta.Accessories+delta.Updated; } }
    void MarkRead(string key)
    {
        Item item;
        if (byKey.TryGetValue(key,out item) && item.Change!=null) Acknowledge(new[]{item});
    }
    void MarkAllRead()
    {
        Acknowledge(catalog.Where(i=>i.Change!=null).ToArray());
    }
    void Acknowledge(Item[] items)
    {
        if(items.Length==0 || catalogBuild!=null)return;
        try
        {
            delta.Acknowledge(items);
            refilterNotices=NoticeLens;
            status=UiText.T("已标记 ")+items.Length+UiText.T(" 件为已读，剩余 ")+UnreadCount+UiText.T(" 件");
        }
        catch(Exception e){Report(UiText.T("保存已读状态失败"),e);}
    }
    void ApplyReadFilter()
    {
        if (!refilterNotices) return;
        refilterNotices=false;
        if (NoticeLens) Filter(true);
    }

    // Only read ZIP directory metadata. No asset stream or model is opened.
    sealed class BundleMarks
    {
        readonly Dictionary<string,Dictionary<string,string>> packs =
            new Dictionary<string,Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
        public string Get(Item item)
        {
            if (String.IsNullOrEmpty(item.Archive) || String.IsNullOrEmpty(item.Bundle)) return "";
            Dictionary<string,string> entries;
            if (!packs.TryGetValue(item.Archive,out entries))
            {
                entries=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                packs.Add(item.Archive,entries);
                try
                {
                    var zip=new ZipFile(item.Archive);
                    try
                    {
                        foreach (ZipEntry entry in zip)
                            if(entry.IsFile && entry.Crc>=0 && entry.Name.StartsWith("abdata/",StringComparison.OrdinalIgnoreCase))
                                entries[entry.Name.Substring(7)]=entry.Size+"-"+entry.Crc.ToString("X8");
                    }
                    finally { zip.Close(); }
                }
                catch (Exception) { entries.Clear(); }
            }
            string mark;
            return entries.TryGetValue(item.Bundle.Replace('\\','/'),out mark) ? mark : "";
        }
    }
    // Worker thread only. Read headers, never open a bundle or instantiate a prefab.
    sealed class Delta
    {
        public int Added, Accessories, Updated, Removed, Mods;
        public bool Fresh;
        public bool Write;
        public string Message
        {
            get { return UiText.T("新增 ") + Added + UiText.T(" 件  ·  配饰 ") + Accessories + UiText.T("  ·  更新 ") + Updated + UiText.T("  ·  移出 ") + Removed + UiText.T("  /  标注中心"); }
        }
        static string Revision(string archive)
        {
            if (String.IsNullOrEmpty(archive)) return "";
            try
            {
                var f=new FileInfo(archive);
                return f.Exists ? f.Length.ToString()+"-"+f.LastWriteTimeUtc.Ticks : "";
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }
        string receipts;
        readonly HashSet<string> read=new HashSet<string>(StringComparer.Ordinal);
        public readonly List<Item> Restored=new List<Item>();
        public void Acknowledge(Item[] items)
        {
            var next=new HashSet<string>(read,StringComparer.Ordinal);
            foreach(var item in items) if(item.Change!=null) next.Add(item.Notice);
            string tmp=receipts+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllLines(tmp,next.ToArray());
                if(File.Exists(receipts))File.Replace(tmp,receipts,null);
                else File.Move(tmp,receipts);
            }
            finally { if(File.Exists(tmp))File.Delete(tmp); }
            foreach(var item in items)
            {
                if(item.Change==null)continue;
                read.Add(item.Notice);
                if(item.Change=="added")--Added;
                else if(item.Change=="accessory")--Accessories;
                else --Updated;
                item.Change=null;
            }
        }
        sealed class Previous { public string Version, Category, Change, Mark, Notice; }
        static bool Changed(Previous old,Item item)
        {
            if(old.Category!=item.NativePath)return true;
            if(old.Version==null || item.Revision=="" || old.Version==item.Revision)return false;
            if(!String.IsNullOrEmpty(old.Mark) && !String.IsNullOrEmpty(item.BundleMark))
                return old.Mark!=item.BundleMark;
            // An old snapshot may not have CRCs yet. Ignore a timestamp-only difference.
            return old.Version.Split('-')[0]!=item.Revision.Split('-')[0];
        }
        public static Delta Scan(List<Item> items,string path)
        {
            var prior=new Dictionary<string,Previous>(StringComparer.Ordinal);
            var keys=new HashSet<string>(StringComparer.Ordinal);
            var current=new HashSet<string>(StringComparer.Ordinal);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            var marks=new BundleMarks();
            var mods=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var revisions=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var result=new Delta();
            result.receipts=path+".read";
            var receipts=File.Exists(result.receipts) ? new HashSet<string>(File.ReadAllLines(result.receipts)) : new HashSet<string>();
            bool first=!File.Exists(path);
            result.Write=first;
            if (!first)
            {
                using (var xml=XmlReader.Create(path,new XmlReaderSettings { ProhibitDtd=true, XmlResolver=null, CheckCharacters=false }))
                {
                    if(xml.MoveToContent()!=XmlNodeType.Element || xml.Name!="catalog") throw new FormatException(UiText.T("目录格式错误"));
                    result.Write=xml.GetAttribute("inventory")!="3" || xml.GetAttribute("variants")!="1" || xml.GetAttribute("notices")!="1";
                    while(xml.Read()) if(xml.NodeType==XmlNodeType.Element && xml.Name=="item")
                    {
                        string id=xml.GetAttribute("id"), key=xml.GetAttribute("key");
                        if (id==null || key==null) continue;
                        keys.Add(key);
                        // Multiple resolved slots can point to the same asset. Only count its first occurrence.
                        if(!prior.ContainsKey(id)) prior[id]=new Previous {Version=xml.GetAttribute("revision"),
                            Category=xml.GetAttribute("category"), Change=xml.GetAttribute("change"),
                            Mark=xml.GetAttribute("bundleMark"), Notice=xml.GetAttribute("notice")};
                    }
                }
            }
            foreach (var item in items)
            {
                string archive=item.Archive ?? "";
                if (!revisions.TryGetValue(archive,out item.Revision))
                    revisions[archive]=item.Revision=Revision(archive);
                item.Change=item.Detected=item.Notice=item.BundleMark=null;
                if (first) continue;
                current.Add(item.SourceKey);
                string id=AliasKey(item);
                item.Change=null;
                if (!seen.Add(id)) continue;
                Previous old;
                if (!prior.TryGetValue(id,out old))
                    item.Change=keys.Contains(item.SourceKey)?"changed":"added";
                else
                {
                    item.BundleMark=old.Mark;
                    if(old.Version!=item.Revision && item.Revision!="")
                    {
                        result.Write=true;
                        item.BundleMark=marks.Get(item);
                    }
                    if(Changed(old,item))item.Change="changed";
                    else if(old.Change=="added" || old.Change=="changed" || old.Change=="accessory")
                    {
                        item.Notice=String.IsNullOrEmpty(old.Notice)?PhotoId(item):old.Notice;
                        item.Detected=old.Change;
                        if(receipts.Contains(item.Notice)) result.read.Add(item.Notice);
                        else { item.Change=old.Change;result.Restored.Add(item);result.Count(item); }
                    }
                }
                if (item.Change!=null && item.Notice==null)
                {
                    result.Fresh=true;
                    if(archive.Length>0)mods.Add(archive);
                    item.Notice=Guid.NewGuid().ToString("N");
                    result.Count(item);
                    item.Detected=item.Change;
                }
            }
            result.Mods=mods.Count;
            keys.ExceptWith(current);
            result.Removed=keys.Count;
            result.Fresh |= result.Removed>0;
            result.Write |= result.Fresh;
            return result;
        }
        void Count(Item item)
        {
            if (item.Group==647158 && item.Change!="changed") item.Change="accessory";
            if(item.Change=="accessory") ++Accessories;
            else if(item.Change=="added") ++Added;
            else ++Updated;
        }
    }
}
