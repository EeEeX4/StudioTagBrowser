using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using BepInEx;
using Time = UnityEngine.Time;

public sealed partial class StudioTagBrowser
{
    // The offline manager uses the same pattern, including for pre-0.24.1 catalogs.
    static class ModelCodes
    {
        internal static readonly System.Text.RegularExpressions.Regex Pattern;
        static ModelCodes()
        {
            using (var reader = new StreamReader(typeof(StudioTagBrowser).Assembly.GetManifestResourceStream(
                "StudioTagBrowser.code-pattern.txt")))
                Pattern = new System.Text.RegularExpressions.Regex(@"\A" + reader.ReadToEnd().Trim() + @"\z");
        }
    }

    static bool IsModelCode(string name)
    {
        if (String.IsNullOrEmpty(name) || name.Length > 18) return false;
        for (int i = 0; i < name.Length; i++)
            if (name[i] >= '0' && name[i] <= '9') return ModelCodes.Pattern.IsMatch(name);
        return false;
    }

    // Separate read-only overlay. Never send approved data to the personal tag writer.
    sealed class ApprovedAnnotation
    {
        public string Id;
        public string[] Aliases, Tags, Keywords;

        // Earlier managers used <alias> for descriptions, even on model codes.
        public void Bind(Item item)
        {
            if (!IsModelCode(item.Name) || Aliases.Length == 0) return;
            Keywords = Keywords.Concat(Aliases).Select(x => System.Text.RegularExpressions.Regex.Replace(
                x, System.Text.RegularExpressions.Regex.Escape(item.Name), "",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim(' ','-', '_', '(', ')', '（', '）'))
                .Where(x => x.Any(c => c >= '一' && c <= '鿿') && !x.Contains("/"))
                .Distinct(IgnoreCase).ToArray();
            Aliases = new string[0];
        }
    }

    static Dictionary<string,List<ApprovedAnnotation>> ReadApproved(string path, out string warning)
    {
        warning = null;
        if (String.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length > 64L * 1024 * 1024) throw new FormatException("Oversize AI annotation file");
            var result = new Dictionary<string,List<ApprovedAnnotation>>(StringComparer.Ordinal);
            var allowed = new HashSet<string>(DefaultPaths, StringComparer.Ordinal);
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { ProhibitDtd = true, XmlResolver = null }))
            {
                var root = XElement.Load(reader);
                if (root.Name != "approved" || (string)root.Attribute("schema") != "1") throw new FormatException("AI schema");
                foreach (var node in root.Elements("item"))
                {
                    string key = (string)node.Attribute("key"), id = (string)node.Attribute("id");
                    var aliases = node.Elements("alias").Select(a => a.Value.Trim()).ToArray();
                    var keywords = node.Elements("keyword").Select(a => a.Value.Trim()).Distinct(IgnoreCase).ToArray();
                    var tags = node.Elements("tag").Select(a => a.Value).ToArray();
                    if (tags.Any(t => !allowed.Contains(t) || t.StartsWith("管理/")))
                    {
                        warning = UiText.T("发现不兼容标签，已保留可用字段，请同步分类库");
                        tags = tags.Where(t=>allowed.Contains(t) && !t.StartsWith("管理/")).ToArray();
                    }
                    if (String.IsNullOrEmpty(key) || String.IsNullOrEmpty(id) ||
                        keywords.Length > 8 || keywords.Any(x => x.Length == 0 || x.Length > 48 || x.Contains("/") || x.Any(Char.IsControl)) ||
                        aliases.Length > 8 || aliases.Any(x => x.Length == 0 || x.Length > 48 || x.Any(Char.IsControl)) ||
                        tags.Length > 6 || tags.Any(t => !allowed.Contains(t) || t.StartsWith("管理/"))) continue;
                    List<ApprovedAnnotation> group;
                    if (!result.TryGetValue(key, out group)) result.Add(key, group = new List<ApprovedAnnotation>());
                    group.Add(new ApprovedAnnotation { Id = id, Aliases = aliases, Tags = tags, Keywords = keywords });
                }
            }
            return result;
        }
        catch (Exception ex) { warning = Path.GetFileName(path) + ": " + ex.Message; return null; }
    }

    static string[] MergeApproved(Item item, string[] tags)
    {
        var a = item.Approved;
        item.Conflict = false;
        if (a == null || (a.Tags.Length == 0 && a.Keywords.Length == 0)) return tags;
        // An existing main category is a local override. Never erase it, even on rollback.
        var local = tags ?? new string[0];
        bool locked = HasPrimary(local);
        var combined = new List<string>(local);
        bool assigned = false;
        foreach (string tag in a.Tags)
        {
            if (PrimaryPaths.Contains(tag))
            {
                if (locked || assigned)
                {
                    if (!combined.Contains(tag)) item.Conflict = true;
                    continue;
                }
                assigned = true;
            }
            combined.Add(tag);
        }
        return combined.Concat(a.Keywords).Distinct(IgnoreCase).ToArray();
    }

    // All file IO and formatting run on a low priority thread, on explicit request only.
    sealed class AnnotationExport
    {
        public Item[] Items;
        public Dictionary<string,string[]> Personal, Overrides;
        public Dictionary<string,string> Packaged;
        public string Folder, Error;
        public bool Launch;
        public volatile bool Done;

        public void Write()
        {
            string temp = null;
            try
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder,"catalog.xml");
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var xml = XmlWriter.Create(temp, new XmlWriterSettings { CheckCharacters = false }))
                {
                    xml.WriteStartElement("catalog");
                    xml.WriteAttributeString("schema","1");
                    xml.WriteAttributeString("inventory","3");
                    xml.WriteAttributeString("variants","1");
                    xml.WriteAttributeString("notices","1");
                    var marks=new BundleMarks();
                    foreach (string tag in DefaultPaths)
                        if (!tag.StartsWith("管理/")) xml.WriteElementString("category",tag);
                    int count = 0;
                    foreach (var item in Items)
                    {
                        var asset = item.Asset;
                        string[] personal;
                        Personal.TryGetValue(item.Key,out personal);
                        xml.WriteStartElement("item");
                        xml.WriteAttributeString("key",item.SourceKey);
                        if (!String.IsNullOrEmpty(item.Revision)) xml.WriteAttributeString("revision",item.Revision);
                        string mark=item.BundleMark ?? (item.BundleMark=marks.Get(item));
                        if (!String.IsNullOrEmpty(mark)) xml.WriteAttributeString("bundleMark",mark);
                        if (!String.IsNullOrEmpty(item.Detected))
                        {
                            xml.WriteAttributeString("change",item.Detected);
                            xml.WriteAttributeString("notice",item.Notice);
                        }
                        xml.WriteAttributeString("id",AliasKey(item));
                        xml.WriteAttributeString("name",item.Name);
                        if (item.DisplayName != item.Name) xml.WriteAttributeString("display", item.DisplayName);
                        xml.WriteAttributeString("category",item.NativePath);
                        xml.WriteAttributeString("mod",ModName(item));
                        xml.WriteAttributeString("bundle",item.Bundle);
                        xml.WriteAttributeString("file",asset.fileName);
                        xml.WriteAttributeString("archive",item.Archive);
                        xml.WriteAttributeString("png",ItemPreviews.PackagedPath(Packaged,asset,item.Group,item.Category,item.Slot,item.Mod));
                        var index = item.Index;
                        if (OverrideFor(Overrides,item) != null) xml.WriteAttributeString("manual","1");
                        if (!index.Code && index.AliasEnd > index.NameEnd) xml.WriteAttributeString("known","1");
                        if (personal != null) foreach (var tag in personal)
                            if (tag != FavoriteTag) xml.WriteElementString("tag",tag);
                        xml.WriteEndElement();
                        if ((++count & 255) == 0) Thread.Sleep(4);
                    }
                    xml.WriteEndElement();
                }
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            catch (Exception ex) { Error = ex.Message; }
            finally
            {
                try { if (temp != null && File.Exists(temp)) File.Delete(temp); } catch (Exception) {}
                Done = true;
            }
        }
    }

    // Explicitly requested offline captures. No model instances in the user's scene.
    Queue<Item> annotationPhotos;
    string photoJob;
    Dictionary<string,string> surveyModes;
    float nextPhotoScan;
    int photoTotal, photoDone, photoFailed;
    static string PhotoRoot { get { return Path.Combine(Paths.CachePath,"StudioTagBrowser.AI"); } }

    static string PhotoId(Item item)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(AliasKey(item)))).Replace("-","").ToLowerInvariant();
    }

    void FinishAnnotationPhotos(bool cancel)
    {
        annotationPhotos = null;
        surveyModes = null;
        previews.EndAssembly();
        previews.CancelPreparation();
        previews.ReleaseHeldBundle();
        status = (cancel ? UiText.T("已取消") : UiText.T("已完成")) + UiText.T(" AI 补图 ") + photoDone + UiText.T("，跳过 ") + photoFailed;
        try
        {
            string target = Path.Combine(PhotoRoot,"hd-result.txt");
            File.WriteAllText(target, photoJob + "|" + photoDone + "|" + photoFailed + "|" + (cancel ? "cancel" : "done"));
            string job = Path.Combine(PhotoRoot,"hd-job.xml");
            if (File.Exists(job) && File.ReadAllText(job).Contains(photoJob)) File.Delete(job);
        }
        catch (Exception ex) { Logger.LogWarning(ex.Message); }
    }

    bool RunAnnotationPhotos(bool ready)
    {
        if (!ready || catalogBuild != null || catalog.Count == 0 || fullPreviewRunning || previewEdits.Count != 0 ||
            Time.realtimeSinceStartup - lastInteraction < .6f) return false;
        if (annotationPhotos == null && Time.realtimeSinceStartup < nextPhotoScan) return false;
        string job = Path.Combine(PhotoRoot,"hd-job.xml");
        if (annotationPhotos == null)
        {
            nextPhotoScan = Time.realtimeSinceStartup + 3;
            if (!File.Exists(job)) return false;
            try
            {
                if (new FileInfo(job).Length > 1048576) return false;
                XElement xml;
                using (var reader = XmlReader.Create(job,new XmlReaderSettings { ProhibitDtd=true, XmlResolver=null }))
                    xml = XElement.Load(reader);
                string token = (string)xml.Attribute("job");
                if (String.IsNullOrEmpty(token) || token == photoJob || token.Length != 32) return false;
                var ids = new HashSet<string>(xml.Elements("item").Take(500).Select(x => (string)x.Attribute("id")));
                var keys = new HashSet<string>(xml.Elements("item").Take(500).Select(x => (string)x.Attribute("key")));
                Directory.CreateDirectory(Path.Combine(PhotoRoot,"hd"));
                var work = new Queue<Item>(catalog.Where(i=>keys.Contains(i.Key) && CanViewModel(i) && ids.Remove(PhotoId(i))));
                if ((string)xml.Attribute("layout") == "survey")
                {
                    if (token.Any(c => !Uri.IsHexDigit(c))) return false;
                    surveyModes = xml.Elements("item").Take(500).ToDictionary(x => (string)x.Attribute("id"), x => (string)x.Attribute("mode"));
                    if((string)xml.Attribute("ordered")=="yes")
                    {
                        var order=xml.Elements("item").Take(500).Select(x=>(string)x.Attribute("id")).ToList();
                        work=new Queue<Item>(work.OrderBy(v=>order.IndexOf(PhotoId(v))));
                    }
                    Directory.CreateDirectory(Path.Combine(Path.Combine(PhotoRoot,"views"),token));
                }
                else surveyModes = null;
                photoJob = token;
                photoDone = 0;
                photoFailed = ids.Count;
                photoTotal = photoFailed + work.Count;
                annotationPhotos = work;
                previews.CancelPreparation();
                previews.ReleaseHeldBundle();
            }
            catch (Exception ex) { Logger.LogWarning(ex.Message); return false; }
        }
        if (annotationPhotos.Count == 0 || !File.Exists(job))
        {
            FinishAnnotationPhotos(annotationPhotos.Count != 0);
            return true;
        }
        if (!previews.CanRender) return true;
        Item item = annotationPhotos.Peek();
        var spec=surveyModes==null?new string[0]:(surveyModes[PhotoId(item)]??"").Split(':');
        bool grouped=spec.Length==4 && (spec[2]=="assembly" || spec[2]=="lineup");
        try
        {
            if (!previews.Prepare(item.Asset,item.Mod,true,true,surveyModes!=null)) return true;
            if (previews.DetailTooLarge) throw new IOException("Oversized bundle");
            string file = Path.Combine(Path.Combine(PhotoRoot,"hd"),PhotoId(item)+".jpg");
            var id = PhotoId(item);
            previews.SetMember(grouped?id:null,grouped && spec[3]=="target");
            var detail = surveyModes==null ? previews.RenderDetail(item.Asset,detailAngle,false)
                : previews.Survey(item.Asset, item.RawName ?? item.Name, spec[0]);
            if(surveyModes!=null && previews.BindingInfo.Length!=0)
            {
                try { File.WriteAllText(Path.Combine(Path.Combine(Path.Combine(PhotoRoot,"views"),photoJob),id+".bindings.txt"),previews.BindingInfo); }
                catch(IOException e){Logger.LogWarning(e.Message);}
            }
            if (detail == null) throw new IOException("No renderable mesh");
            try
            {
                if (surveyModes==null) WritePhoto(detail,file);
                else
                {
                    file=Path.Combine(Path.Combine(Path.Combine(PhotoRoot,"views"),photoJob),id+"."+previews.SurveyLayout+".jpg");
                    File.WriteAllBytes(file, GameCompatibility.Jpeg((UnityEngine.Texture2D)detail,90));
                }
            }
            finally { ItemPreviews.ReleaseDetail(detail); }
            photoDone++;
        }
        catch (Exception ex) { photoFailed++; Logger.LogWarning("AI HD "+item.Key+" "+ex.Message); }
        if (surveyModes==null) previews.CancelPreparation();
        previews.ReleaseHeldBundle();
        annotationPhotos.Dequeue();
        if(grouped && (annotationPhotos.Count==0 || !(surveyModes[PhotoId(annotationPhotos.Peek())]??"").StartsWith(spec[0]+":"+spec[1]+":"+spec[2]+":",StringComparison.Ordinal)))
        {
            try { previews.WriteAssembly(Path.Combine(Path.Combine(PhotoRoot,"views"),photoJob),spec[2]=="lineup"); }
            catch(Exception e){Logger.LogWarning("Group preview: "+e.Message);}
            finally { previews.EndAssembly(); }
        }
        status = UiText.T("AI 补图 ") + (photoDone+photoFailed) + "/" + photoTotal;
        if (annotationPhotos.Count==0) FinishAnnotationPhotos(false);
        return true;
    }

    static void WritePhoto(UnityEngine.Texture source,string file)
    {
        const int side=640;
        var old=UnityEngine.RenderTexture.active;
        var target=UnityEngine.RenderTexture.GetTemporary(side,side,0,UnityEngine.RenderTextureFormat.ARGB32);
        UnityEngine.Texture2D cpu=null;
        string tmp=file+".tmp";
        try
        {
            UnityEngine.Graphics.Blit(source,target);
            UnityEngine.RenderTexture.active=target;
            cpu=new UnityEngine.Texture2D(side,side,UnityEngine.TextureFormat.RGB24,false,true);
            cpu.ReadPixels(new UnityEngine.Rect(0,0,side,side),0,0,false);
            File.WriteAllBytes(tmp,GameCompatibility.Jpeg(cpu,91));
            if (File.Exists(file)) File.Replace(tmp,file,null);
            else File.Move(tmp,file);
        }
        finally
        {
            UnityEngine.RenderTexture.active=old;
            UnityEngine.RenderTexture.ReleaseTemporary(target);
            if (cpu!=null) UnityEngine.Object.Destroy(cpu);
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    AnnotationExport annotationExport;

    void StartAnnotationExport(bool launch)
    {
        if (noStudioMapping) { status = UiText.T("缺少 Sideloader 道具映射，已保护上次标注目录。请更新 KK BepisPlugins。"); return; }
        if (annotationExport != null) { annotationExport.Launch |= launch; return; }
        if (catalogBuild != null || catalog.Count == 0) return;
        var export = new AnnotationExport {
            Items = catalog.ToArray(), Personal = labels, Overrides = aliasOverrides,
            Packaged = previews.PackagedSnapshot, Launch = launch,
            Folder = Path.Combine(Paths.CachePath,"StudioTagBrowser.AI")
        };
        annotationExport = export;
        if (launch) status = UiText.T("正在同步标注中心…");
        new Thread(export.Write) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
    }

    void FinishAnnotationExport()
    {
        var export = annotationExport;
        annotationExport = null;
        if (export.Error != null) { status = UiText.T("导出失败 ") + export.Error; return; }
        if (!export.Launch) return;
        status = UiText.T("已同步目录，标注中心在浏览器中打开");
        try
        {
            string manager = Path.Combine(Path.GetDirectoryName(Paths.ConfigPath), "StudioTagAI");
            string script = Path.Combine(manager, "manager.py");
            if (!File.Exists(script)) throw new FileNotFoundException(script);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                FileName = "pythonw.exe", Arguments = "-I -B \"" + script + "\"",
                WorkingDirectory = manager, UseShellExecute = false, CreateNoWindow = true
            });
        }
        catch (Exception e) { Report(UiText.T("请运行 BepInEx/StudioTagAI/启动标注.cmd"),e); }
    }
}
