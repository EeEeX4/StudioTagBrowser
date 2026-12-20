using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

// Keep the on-disk format compatible with the share library and merge_tags_xml.py.
internal sealed class TagFile
{
    readonly string path;
    long savedLength = -1;
    DateTime savedTime;
    bool ready;

    internal TagFile(string path) { this.path = path; }

    internal void CheckVersion()
    {
        var f = new FileInfo(path);
        if ((f.Exists ? f.Length : -1) != savedLength || (f.Exists && f.LastWriteTimeUtc != savedTime))
            throw new IOException(UiText.T("标签文件已在外部更改，请先用工具刷新目录"));
    }

    internal Dictionary<string, string[]> Read(out Dictionary<string, string> categories)
    {
        ready = false;
        var f = new FileInfo(path);
        savedLength = f.Exists ? f.Length : -1;
        savedTime = f.LastWriteTimeUtc;
        var labels = new Dictionary<string, string[]>(StringComparer.Ordinal);
        categories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (f.Exists)
        {
            var root = XElement.Load(path);
            if (root.Name != "tags") throw new FormatException(UiText.T("标签文件缺少 tags 根节点"));
            foreach (var node in root.Elements())
            {
                if (node.Name == "category")
                {
                    string name = ReadPath((string)node.Attribute("path"));
                    categories.Add(name, (string)node.Attribute("color"));
                }
                else if (node.Name == "item")
                {
                    string key = (string)node.Attribute("key");
                    if (String.IsNullOrEmpty(key) || node.Elements().Any(e => e.Name != "tag"))
                        throw new FormatException(UiText.T("道具记录缺少 key 或含有未知标签"));
                    labels.Add(key, node.Elements("tag").Select(t => ReadPath(t.Value))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
                }
                else throw new FormatException(UiText.T("未知节点 ") + node.Name);
            }
            CheckVersion();
        }
        ready = true;
        return labels;
    }

    static string ReadPath(string path)
    {
        if (String.IsNullOrEmpty(path) || path[0] == '/' || path[path.Length - 1] == '/' || path.Contains("//"))
            throw new FormatException(UiText.T("标签文件包含空类别"));
        return path;
    }

    internal void Save(Dictionary<string, string[]> labels, IEnumerable<string> categories, Func<string, string> color)
    {
        if (!ready) throw new InvalidOperationException(UiText.T("标签文件尚未成功读取"));
        CheckVersion();
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = XmlWriter.Create(temp, new XmlWriterSettings { Indent = true }))
            {
                writer.WriteStartElement("tags");
                foreach (string name in categories.OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
                {
                    writer.WriteStartElement("category");
                    writer.WriteAttributeString("path", name);
                    string value = color(name);
                    if (value != null) writer.WriteAttributeString("color", value);
                    writer.WriteEndElement();
                }
                foreach (var item in labels)
                {
                    writer.WriteStartElement("item");
                    writer.WriteAttributeString("key", item.Key);
                    foreach (string tag in item.Value) writer.WriteElementString("tag", tag);
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
            }
            CheckVersion();
            if (savedLength >= 0) File.Replace(temp, path, path + ".previous");
            else File.Move(temp, path);
            var saved = new FileInfo(path);
            savedLength = saved.Length;
            savedTime = saved.LastWriteTimeUtc;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
