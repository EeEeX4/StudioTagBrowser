using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using UnityEngine;

// Only UI literals and known category paths enter this table. Never translate item data.
internal static class UiText
{
    internal static readonly string[] Codes = { "zh-CN", "en", "ja", "ko" };
    internal static readonly string[] Names = { "中文", "English", "日本語", "한국어" };
    internal static int Language;
    static readonly Dictionary<string,string[]> rows = new Dictionary<string,string[]>(StringComparer.Ordinal);

    static readonly Dictionary<string,string[]> categories = new Dictionary<string,string[]>(StringComparer.Ordinal);
    static readonly Dictionary<string,string[]> leaves = new Dictionary<string,string[]>(StringComparer.Ordinal);

    static UiText()
    {
        using (var reader = new StreamReader(typeof(UiText).Assembly.GetManifestResourceStream("StudioTagBrowser.ui.tsv")))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string[] cells = line.Replace("\\n", "\n").Split('\t');
                if (cells.Length != Codes.Length) throw new FormatException("Invalid UI translation");
                if (cells[0].StartsWith("@",StringComparison.Ordinal))
                {
                    string path = cells[0].Substring(1);
                    cells[0] = path;
                    categories.Add(path,cells);
                    leaves.Add(path, Array.ConvertAll(cells, s => s.Substring(s.LastIndexOf('/')+1)));
                }
                else rows.Add(cells[0], cells);
            }
        }
    }

    internal static string T(string key)
    {
        string[] row;
        return Language != 0 && key != null && rows.TryGetValue(key, out row) ? row[Language] : key;
    }

    internal static string Category(string path)
    {
        // Distinct namespace prevents custom categories such as "Save" matching UI strings.
        if (Language == 0 || path == null) return path;
        string[] row;
        return categories.TryGetValue(path, out row) ? row[Language] : path;
    }

    internal static string Leaf(string path)
    {
        string[] row;
        return leaves.TryGetValue(path,out row) ? row[Language] : path.Substring(path.LastIndexOf('/')+1);
    }

    internal static string Join(string separator, string[] paths)
    {
        return String.Join(separator, Language == 0 ? paths : Array.ConvertAll(paths, Category));
    }
}

public sealed partial class StudioTagBrowser
{
    ConfigEntry<string> uiLanguage;
    bool languagePopup;
    void BindLanguage()
    {
        uiLanguage = Config.Bind("Interface", "Language", "zh-CN",
            new ConfigDescription("Interface only / 界面语言 / 表示言語 / 표시 언어",
                new AcceptableValueList<string>(UiText.Codes)));
        UpdateLanguage();
    }

    void UpdateLanguage()
    {
        int next = Math.Max(0,Array.IndexOf(UiText.Codes,uiLanguage.Value));
        if (next == UiText.Language) return;
        UiText.Language = next;
        sidebarDirty = true;
        status = detailStatus = "";
        if (theme != null) { theme.Dispose(); theme = null; }
    }

    void DrawLanguage(int id)
    {
        for (int i=0; i<UiText.Names.Length; ++i)
        {
            if (GUI.Button(new Rect(14+144*(i%2),40+40*(i/2),138,34),UiText.Names[i],
                UiText.Language == i ? theme.Primary : theme.Nav))
            {
                uiLanguage.Value = UiText.Codes[i];
                languagePopup = false;
            }
        }
        if (GUI.Button(new Rect(14,124,282,27), UiText.T("取消"))) languagePopup = false;
    }
}
