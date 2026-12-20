using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using UnityEngine;
using InfoRow = Sideloader.AutoResolver.StudioResolveInfo;

// Freeze just the metadata the worker needs. Older releases exposed fields
// instead of properties, and did not have the int/bool lookup overload.
internal sealed class BrowserMod
{
    public string GUID, Author, Name;
    public int Slot;
}

internal sealed class StudioLookup
{
    const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    readonly Type resolver;
    Func<int,bool,IEnumerable<InfoRow>> direct;
    Dictionary<int,InfoRow> bySlot;
    internal string Mode { get; private set; }
    internal bool Available { get { return direct != null || bySlot != null; } }

    static Func<InfoRow,T> Reader<T>(string name, T fallback)
    {
        var p = typeof(InfoRow).GetProperty(name, Instance);
        if (p != null && p.PropertyType == typeof(T) && p.CanRead)
            return (Func<InfoRow,T>)Delegate.CreateDelegate(typeof(Func<InfoRow,T>), p.GetGetMethod(true));
        var f = typeof(InfoRow).GetField(name, Instance);
        if (f != null && f.FieldType == typeof(T)) return row => (T)f.GetValue(row);
        return row => fallback;
    }
    static readonly Func<InfoRow,string> GuidOf=Reader<string>("GUID",null),
        AuthorOf=Reader<string>("Author",null), NameOf=Reader<string>("Name",null);
    static readonly Func<InfoRow,int> Local=Reader("LocalSlot",-1), Original=Reader("Slot",-1);
    static readonly Func<InfoRow,bool> IsItem=Reader("ResolveItem",true);

    internal static object Member(Type type,string name)
    {
        var p=type.GetProperty(name,Static);
        if(p!=null && p.CanRead)return p.GetValue(null,null);
        var f=type.GetField(name,Static);
        return f==null ? null : f.GetValue(null);
    }

    internal StudioLookup(Type type)
    {
        resolver=type;
        try
        {
            var method=type.GetMethod("GetStudioResolveInfos",Static,null,new[]{typeof(int),typeof(bool)},null);
            if(method!=null)
                direct=Delegate.CreateDelegate(typeof(Func<int,bool,IEnumerable<InfoRow>>),method,false)
                    as Func<int,bool,IEnumerable<InfoRow>>;
        }
        catch(Exception ex){ Debug.LogWarning("[Studio Tag Browser] Resolver binding: "+ex.Message); }
        if(direct!=null) Mode="GetStudioResolveInfos";
        else Legacy();
    }

    void Legacy()
    {
        direct=null;
        Mode="unavailable";
        foreach(string key in new[]{"LoadedStudioResolutionInfos","LoadedStudioResolutionInfo","_LoadedStudioResolutionInfos"})
        {
            try
            {
                var rows=Member(resolver,key) as IEnumerable<InfoRow>;
                if(rows==null)continue;
                var index=new Dictionary<int,InfoRow>();
                foreach(var row in rows)
                {
                    if(row==null || !IsItem(row))continue;
                    int local=Local(row);
                    if(local>=0 && !index.ContainsKey(local))index.Add(local,row);
                }
                if(index.Count==0)continue;
                bySlot=index;
                Mode=key;
                return;
            }
            catch(Exception ex){ Debug.LogWarning("[Studio Tag Browser] "+key+": "+ex.Message); }
        }
    }

    internal BrowserMod Resolve(int slot)
    {
        InfoRow row=null;
        if(direct!=null)
        {
            try
            {
                var rows=direct(slot,true);
                if(rows!=null)row=rows.FirstOrDefault();
            }
            catch(Exception ex)
            {
                Debug.LogWarning("[Studio Tag Browser] Resolver fallback: "+ex.Message);
                Legacy();
            }
        }
        if(bySlot!=null)bySlot.TryGetValue(slot,out row);
        if(row==null || String.IsNullOrEmpty(GuidOf(row)) || Original(row)<0)return null;
        return new BrowserMod{GUID=GuidOf(row), Slot=Original(row), Author=AuthorOf(row), Name=NameOf(row)};
    }

    static readonly Type Loader=typeof(Sideloader.Sideloader);
    static IDictionary<string,string> archives;
    internal static void RefreshArchives()
    {
        try { archives=Member(Loader,"ZipArchives") as IDictionary<string,string>; }
        catch(Exception){archives=null;}
    }
    internal static bool Archive(string guid,out string path)
    {
        path=null;
        return archives!=null && !String.IsNullOrEmpty(guid) && archives.TryGetValue(guid,out path);
    }
    internal static string[] PngNames()
    {
        try
        {
            var get=Loader.GetMethod("GetPngNames",Static,null,Type.EmptyTypes,null);
            var names=get==null ? null : get.Invoke(null,null) as IEnumerable<string>;
            if(names!=null)return names.ToArray();
        }
        catch(Exception ex){ Debug.LogWarning("[Studio Tag Browser] PNG index: "+ex.Message); }
        return new string[0];
    }
    static Func<string,TextureFormat,bool,Texture2D> png;
    static bool checkedPng;
    internal static Texture2D Png(string path)
    {
        if (!checkedPng)
        {
            checkedPng=true;
            var method=Loader.GetMethod("GetPng",Static,null,new[]{typeof(string),typeof(TextureFormat),typeof(bool)},null);
            if(method!=null)
                png=Delegate.CreateDelegate(typeof(Func<string,TextureFormat,bool,Texture2D>),method,false)
                    as Func<string,TextureFormat,bool,Texture2D>;
        }
        return png==null ? null : png(path,TextureFormat.RGBA32,false);
    }
}
