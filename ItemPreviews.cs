using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using Sideloader.AutoResolver;
using UnityEngine;
using Object = UnityEngine.Object;

// Build render-only previews. The asset's colliders, components and scripts are never instantiated.
sealed partial class ItemPreviews
{
    const int Size = 256;
    internal const int DetailSize = 1024;
    const int PackagedSizeLimit = 384;
    const int Layer = 31;
    const int CleanupBatch = 32;
    const int RenderLimitBetweenCleanups = 320;
    const long NativeGrowthLimit = 320L * 1024 * 1024;
    const int MaxPooledNodes = 128;
    static readonly Material[] NoMaterials = new Material[0];
    static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();
    static readonly Vector3 Stage = new Vector3(12000, 12000, 12000);
    readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
    readonly LinkedList<string> order = new LinkedList<string>();
    readonly Dictionary<string, LinkedListNode<string>> nodes = new Dictionary<string, LinkedListNode<string>>();
    readonly HashSet<string> unavailable = new HashSet<string>();
    readonly Dictionary<string, FileInfo> sources = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> paths = new Dictionary<string, string>();
    Dictionary<string, string> packaged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    readonly string cacheDirectory = Path.Combine(Paths.CachePath, "StudioTagBrowser");
    readonly string libraryDirectory = Path.Combine(Paths.ConfigPath, "StudioTagBrowser.Thumbnails");
    bool? hasLibrary;
    readonly Dictionary<string,string> libraryPaths = new Dictionary<string,string>();
    PreviewSource preparation, upcoming;
    public bool Prefetching { get { return upcoming != null; } }
    public int SharedReads { get; private set; }
    public int PreparationPercent { get { return preparation == null ? 0 : preparation.Percent; } }
    public bool DetailTooLarge { get { return preparation != null && preparation.Finished && preparation.TooLarge; } }
    string stagedPath;
    GameObject editPrefab;
    Studio.Info.ItemLoadInfo editAsset;
    float editTime, preparedAt;
    bool reportedFallback;
    int modelLoads;
    long modelBaseline, nativeGrowth;
    bool needsCleanup;

    void BeginModelLoad()
    {
        if (modelLoads == 0) modelBaseline = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
    }

    void EndModelLoad()
    {
        modelLoads++;
        lastModelLoad = Time.realtimeSinceStartup;
        nativeGrowth = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() - modelBaseline;
        needsCleanup = ReachedCleanupLimit(modelLoads, nativeGrowth);
    }

    internal static bool ReachedCleanupLimit(int loads, long growth)
    {
        return loads >= RenderLimitBetweenCleanups || growth >= NativeGrowthLimit;
    }
    public int Count { get { return textures.Count; } }
    public long TextureBytes { get; private set; }

    FileInfo Source(Studio.Info.ItemLoadInfo asset, BrowserMod mod)
    {
        string path;
        if (mod == null || !StudioLookup.Archive(mod.GUID, out path))
            path = Path.Combine(Path.Combine(Paths.GameRootPath, "abdata"), asset.bundlePath ?? "");
        FileInfo file;
        if (!sources.TryGetValue(path, out file)) sources[path] = file = new FileInfo(path);
        return file;
    }

    public bool Heavy(Studio.Info.ItemLoadInfo asset, BrowserMod mod, int limitMiB)
    {
        if (limitMiB <= 0) return false;
        try
        {
            var file = Source(asset, mod);
            return file.Exists && file.Length > limitMiB * 1048576L;
        }
        catch (Exception) { return true; }
    }

    public void CancelPreparation()
    {
        if (preparation != null) preparation.Cancel();
        if (companion != null) companion.Cancel();
        companion=null;
        if (upcoming != null) upcoming.Cancel();
        preparation = upcoming = null;
        stagedPath = null;
    }

    public void ReleaseEdit()
    {
        editPrefab = null;
        editAsset = null;
    }

    public void Maintain(Studio.Info.ItemLoadInfo selected)
    {
        if (editAsset != null && (editAsset != selected || Time.realtimeSinceStartup - editTime > 20f)) ReleaseEdit();
        if ((upcoming != null || (preparation != null && preparation.Finished)) && Time.realtimeSinceStartup - preparedAt > 5f)
            CancelPreparation();
    }

    // A single look-ahead job overlaps ZIP extraction with the current render.
    // It is speculative only. Prepare still checks the exact archive and path.
    public void Prefetch(Studio.Info.ItemLoadInfo asset, BrowserMod mod)
    {
        string archive;
        if (upcoming != null || mod == null || String.IsNullOrEmpty(asset.bundlePath) ||
            !StudioLookup.Archive(mod.GUID, out archive)) return;
        upcoming = new PreviewSource(archive, asset.bundlePath, cacheDirectory);
        preparedAt = Time.realtimeSinceStartup;
    }

    // Resolve the exact zip on the main thread. Only decompression and I/O run in the worker.
    public bool Prepare(Studio.Info.ItemLoadInfo asset, BrowserMod mod, bool editing, bool highDetail = false, bool survey = false)
    {
        stagedPath = null;
        if (editing && editPrefab != null && editAsset == asset) return true;
        string archive;
        if (mod == null || String.IsNullOrEmpty(asset.bundlePath) ||
            !StudioLookup.Archive(mod.GUID, out archive)) return true;
        if (preparation == null || archive != preparation.Archive || asset.bundlePath != preparation.Bundle)
        {
            if (preparation != null) preparation.Cancel();
            if (upcoming != null && archive == upcoming.Archive && asset.bundlePath == upcoming.Bundle)
            {
                preparation = upcoming;
                upcoming = null;
            }
            else
            {
                if (upcoming != null) upcoming.Cancel();
                upcoming = null;
                preparation = new PreviewSource(archive, asset.bundlePath, cacheDirectory, highDetail, survey);
            }
            reportedFallback = false;
        }
        preparedAt = Time.realtimeSinceStartup;
        if (!preparation.Finished) return false;
        if(survey && mod.GUID=="Tomimi Assets.mod" && String.Equals(asset.bundlePath,"chara/nk/tomimiprops.unity3d",StringComparison.OrdinalIgnoreCase)
            && (asset.fileName=="tomimitailstd" || asset.fileName=="tomimitail"))
        {
            if(companion==null || companion.Archive!=archive)
            {
                if(companion!=null)companion.Cancel();
                companion=new PreviewSource(archive,"chara/nk/tomimiset.unity3d",cacheDirectory,true,true);
            }
            if(!companion.Finished)return false;
        }
        else if(companion!=null){companion.Cancel();companion=null;}
        // Never fall back to inflating an oversized or failed archive on
        // the UI thread just because the user opened the viewer.
        if (highDetail && (preparation.TooLarge || preparation.Error != null))
        {
            if (preparation.Error != null) throw new IOException(preparation.Error);
            return true;
        }
        if (!reportedFallback && preparation.Error != null)
        {
            reportedFallback = true;
            Debug.LogWarning("[Studio Tag Browser] Using Studio loader for " + asset.bundlePath + ": " + preparation.Error);
        }
        stagedPath = preparation.FileName;
        return true;
    }

    public bool KnownUnavailable(string path) { return path != null && unavailable.Contains(path); }

    float lastModelLoad, nextPreview;
    AsyncOperation cleanup;
    string heldBundlePath, heldBundleManifest;
    bool heldBundleOwned;
    GameObject rigCameraObj;
    Camera rigCamera;
    Light rigLight;
    RenderTexture rigTarget;
    Texture2D rigReadback;

    public bool CanRead { get { return cleanup == null || cleanup.isDone; } }

    public bool CanRender
    {
        get
        {
            return CanRead && !needsCleanup &&
                Time.realtimeSinceStartup >= nextPreview;
        }
    }

    public bool CanRenderBatch
    {
        get
        {
            return CanRead && !needsCleanup;
        }
    }

    public void ReleaseHeldBundle()
    {
        if (!heldBundleOwned)
        {
            heldBundlePath = heldBundleManifest = null;
            return;
        }
        try
        {
            AssetBundleManager.UnloadAssetBundle(heldBundlePath, false,
                AssetBundleCheck.IsSimulation ? null : heldBundleManifest, false);
        }
        catch (Exception e) { Debug.LogWarning("[Studio Tag Browser] Held bundle release: " + e.Message); }
        heldBundleOwned = false;
        heldBundlePath = heldBundleManifest = null;
    }

    void DisposeRig()
    {
        EndAssembly();
        if (stageRoot != null) Object.Destroy(stageRoot.gameObject);
        stageRoot = null;
        meshPool.Clear();
        if (rigCamera != null) rigCamera.targetTexture = null;
        if (rigCameraObj != null) Object.Destroy(rigCameraObj);
        if (rigTarget != null) RenderTexture.ReleaseTemporary(rigTarget);
        if (rigReadback != null) Object.Destroy(rigReadback);
        rigCameraObj = null;
        rigCamera = null;
        rigLight = null;
        rigTarget = null;
        rigReadback = null;
    }

    void EnsureRig(bool highDetail)
    {
        if (rigCameraObj == null)
        {
            rigCameraObj = new GameObject("Studio Tag Browser shared preview rig");
            rigCameraObj.hideFlags = HideFlags.HideAndDontSave;
            rigCamera = rigCameraObj.AddComponent<Camera>();
            rigCamera.enabled = false;
            rigCamera.cullingMask = 1 << Layer;
            rigCamera.clearFlags = CameraClearFlags.SolidColor;
            rigCamera.backgroundColor = new Color(.20f, .23f, .27f);
            rigCamera.orthographic = true;
            rigLight = rigCameraObj.AddComponent<Light>();
            rigLight.enabled = false;
            rigLight.type = LightType.Directional;
            rigLight.cullingMask = 1 << Layer;
            rigLight.intensity = 1.35f;
        }
        if (highDetail) return;
        if (rigTarget == null)
            rigTarget = RenderTexture.GetTemporary(Size, Size, 24);
        if (rigReadback == null)
            rigReadback = new Texture2D(Size, Size, TextureFormat.RGB24, false, true) { hideFlags = HideFlags.HideAndDontSave };
    }

    public void CleanWhenIdle(bool browserVisible, float lastInteraction)
    {
        if (modelActive || modelLoads == 0 || (editPrefab != null && !needsCleanup)) return;
        if (cleanup != null && !cleanup.isDone) return;
        if (!needsCleanup)
        {
            // Driver allocations can stay high even when Unity reports little
            // growth. Always allow a post-batch sweep once interaction stops.
            if (browserVisible && modelLoads < CleanupBatch && nativeGrowth < 64L * 1024 * 1024) return;
            if (Time.realtimeSinceStartup - Mathf.Max(lastModelLoad, lastInteraction) < 1.5f) return;
        }
        ReleaseHeldBundle();
        ReleaseEdit();
        cleanup = Resources.UnloadUnusedAssets();
        modelLoads = 0;
        needsCleanup = false;
    }

    public void ReplacePackagedIndex(Dictionary<string, string> index)
    {
        packaged = index;
    }

    internal static Dictionary<string, string> BuildPackagedIndex(string[] paths)
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            int start = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\')) + 1;
            int end = path.LastIndexOf('.');
            if (end < start) end = path.Length;
            // Both numeric and named previews begin with two D8 fields and separators.
            if (end - start < 19 || path.IndexOf('-', start) < 0) continue;
            string name = path.Substring(start, end - start);
            string existing;
            if (!index.TryGetValue(name, out existing) || existing.Length < path.Length)
                index[name] = path;
        }
        return index;
    }

    static int ThumbnailGuidHash(string guid)
    {
        // Compatibility with QuickAccessBox's GUID-qualified thumbnail filenames.
        unchecked
        {
            int even = 5381, odd = 5381;
            for (int i = 0; i < guid.Length; i++)
                if (i % 2 == 0) even = even * 33 ^ guid[i];
                else odd = odd * 33 ^ guid[i];
            return even + odd * 1566083941;
        }
    }

    internal Dictionary<string,string> PackagedSnapshot { get { return packaged; } }
    internal static string PackagedPath(Dictionary<string,string> packaged, Studio.Info.ItemLoadInfo asset, int group, int category, int slot, BrowserMod mod)
    {
        string prefix = String.Format("{0:D8}-{1:D8}-", group, category);
        string numbered = prefix + (mod == null ? slot : mod.Slot).ToString("D8");
        string name = asset.name ?? "";
        if (name.IndexOfAny(InvalidNameChars) >= 0)
            foreach (char ch in InvalidNameChars)
                name = name.Replace(ch, ch == '"' ? '”' : ch == '/' ? '⁄' : '_');
        string named = prefix + (name.Length == 0 ? "_" : name);
        string path;
        if ((mod != null && !String.IsNullOrEmpty(mod.GUID) &&
            packaged.TryGetValue(numbered + "-" + ThumbnailGuidHash(mod.GUID).ToString("X8"), out path)) ||
            packaged.TryGetValue(named, out path) || packaged.TryGetValue(numbered, out path))
            return path;
        return null;
    }

    static Texture2D PreparePackaged(Texture2D source)
    {
        if (source == null) return null;
        int largest = Mathf.Max(source.width, source.height);
        if (largest <= PackagedSizeLimit)
        {
            // IMGUI in this linear Studio build displays raw channel values. Avoid
            // an additional sRGB decode of the PNG supplied by Sideloader.
            if (QualitySettings.activeColorSpace != ColorSpace.Linear)
            {
                source.Apply(false, true);
                return source;
            }
            Texture2D linear = null;
            try
            {
                linear = new Texture2D(source.width, source.height, source.format, false, true);
                if ((SystemInfo.copyTextureSupport & UnityEngine.Rendering.CopyTextureSupport.Basic) != 0 &&
                    source.mipmapCount == 1 && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11)
                {
                    // Both textures are non-readable during the bitwise sRGB -> linear copy.
                    // This avoids allocating a full RGBA byte[] for every PNG.
                    source.Apply(false, true);
                    linear.Apply(false, true);
                    Graphics.CopyTexture(source, linear);
                }
                else
                {
                    linear.LoadRawTextureData(source.GetRawTextureData());
                    linear.Apply(false, true);
                }
                Object.Destroy(source);
                return linear;
            }
            catch
            {
                if (linear != null) Object.Destroy(linear);
                return source;
            }
        }

        float scale = (float)PackagedSizeLimit / largest;
        int width = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
        int height = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
        var previous = RenderTexture.active;
        RenderTexture target = null;
        Texture2D resized = null;
        try
        {
            target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            resized = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            resized.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            resized.Apply(false, true);
            return resized;
        }
        catch
        {
            if (resized != null) Object.Destroy(resized);
            throw;
        }
        finally
        {
            RenderTexture.active = previous;
            if (target != null) RenderTexture.ReleaseTemporary(target);
            Object.Destroy(source);
        }
    }

    string CacheFile(string key, Studio.Info.ItemLoadInfo asset, BrowserMod mod)
    {
        string result;
        if (paths.TryGetValue(key, out result)) return result;
        var file = Source(asset, mod);
        string source = file.FullName;
        string stamp = file.Exists ? file.FullName + "|" + file.LastWriteTimeUtc.Ticks + "|" + file.Length : source;
        using (var sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes("1|" + key + "|" + stamp + "|" + asset.bundlePath + "|" + asset.fileName));
            return paths[key] = Path.Combine(cacheDirectory, BitConverter.ToString(hash).Replace("-", "") + ".jpg");
        }
    }

    // Distributed previews must survive a different game root and archive timestamp.
    internal static string LibraryImage(string key, string bundle, string asset, string size)
    {
        if (key.Length > 25 && key[key.Length-25] == '~') key = key.Substring(0,key.Length-25);
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(
                "shared1|" + key + "|" + bundle + "|" + asset + "|" + size))).Replace("-", "") + ".jpg";
    }

    string LibraryFile(string key, Studio.Info.ItemLoadInfo asset, BrowserMod mod)
    {
        if (!hasLibrary.HasValue) hasLibrary = Directory.Exists(libraryDirectory);
        if (!hasLibrary.Value) return null;
        string path;
        if (libraryPaths.TryGetValue(key, out path)) return path;
        var file = Source(asset, mod);
        var name = LibraryImage(key, asset.bundlePath, asset.fileName,
            file.Exists ? file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
        path = Path.Combine(libraryDirectory, name);
        return libraryPaths[key] = File.Exists(path) ? path : null;
    }

    static string ManualCacheFile(string path)
    {
        return Path.ChangeExtension(path, ".manual.jpg");
    }

    Texture2D ReadGenerated(string path)
    {
        if (!File.Exists(path)) return null;
        byte[] bytes = File.ReadAllBytes(path);
        var image = new Texture2D(2, 2, TextureFormat.RGB24, false, true);
        bool loaded = false;
        try
        {
            loaded = image.LoadImage(bytes, true);
            return loaded ? image : null;
        }
        finally { if (!loaded) Object.Destroy(image); }
    }

    bool SaveJpg(Texture2D image, string path)
    {
        if (path == null || image == null) return false;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            File.WriteAllBytes(temp, image.EncodeToJPG(85));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
            return true;
        }
        catch (Exception e) { Debug.LogWarning("[Studio Tag Browser] Cache write: " + e.Message); return false; }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    Texture2D LoadGenerated(Studio.Info.ItemLoadInfo asset, string path, out bool saved, Vector2 viewAngle, bool editing = false)
    {
        saved = false;
        if (String.IsNullOrEmpty(asset.bundlePath) || String.IsNullOrEmpty(asset.fileName)) return null;
        float start = Time.realtimeSinceStartup;
        Texture2D generated;
        BeginModelLoad();
        try { generated = (Texture2D)Render(asset, viewAngle, editing ? Mode.Edit : Mode.Tile); }
        finally
        {
            EndModelLoad();
            nextPreview = lastModelLoad + (editing ? 0f : Mathf.Clamp((lastModelLoad - start) * .2f, .002f, .035f));
        }
        if (generated == null) return null;
        if (path != null) saved = SaveJpg(generated, path);
        generated.Apply(false, true);
        return generated;
    }

    public bool Contains(string key) { return textures.ContainsKey(key); }

    public Texture2D Get(string key)
    {
        Texture2D texture;
        if (!textures.TryGetValue(key, out texture)) return null;
        Touch(key);
        return texture;
    }

    public void Clear()
    {
        ReleaseModel();
        ReleaseHeldBundle();
        CancelPreparation();
        ReleaseEdit();
        paths.Clear();
        libraryPaths.Clear();
        hasLibrary = null;
        sources.Clear();
        unavailable.Clear();
        DisposeRig();
        foreach (var texture in textures.Values)
            if (texture != null) Object.Destroy(texture);
        textures.Clear();
        order.Clear();
        nodes.Clear();
        TextureBytes = 0;
    }

    public bool TryRead(string key, Studio.Info.ItemLoadInfo asset, int group, int category, int slot,
        BrowserMod mod, int capacity, out string cachePath)
    {
        cachePath = null;
        Texture2D texture = null;
        try
        {
            cachePath = CacheFile(key, asset, mod);
            texture = ReadGenerated(ManualCacheFile(cachePath));
        }
        catch (Exception e) { Debug.LogWarning("[Studio Tag Browser] Manual preview read: " + e.Message); }
        try
        {
            string packagedPath = texture == null ? PackagedPath(packaged, asset, group, category, slot, mod) : null;
            if (packagedPath != null)
                texture = PreparePackaged(StudioLookup.Png(packagedPath));
        }
        catch (Exception e) { Debug.LogWarning("[Studio Tag Browser] Packaged preview " + key + ": " + e.Message); }
        if (texture == null)
        {
            try
            {
                if (cachePath != null) texture = ReadGenerated(cachePath);
                if (texture == null)
                {
                    texture = ReadGenerated(LibraryFile(key, asset, mod));
                    if (texture != null) SharedReads++;
                }
            }
            catch (Exception e) { Debug.LogWarning("[Studio Tag Browser] Cache read: " + e.Message); }
        }
        if (texture == null) return false;
        Store(key, texture, capacity);
        return true;
    }

    public void Generate(string key, Studio.Info.ItemLoadInfo asset, string cachePath, int capacity)
    {
        Texture2D texture = null;
        try
        {
            if (cachePath != null) texture = ReadGenerated(cachePath);
        }
        catch (Exception e) { Debug.LogWarning("[Studio Tag Browser] Cache read: " + e.Message); }
        try
        {
            bool saved;
            if (texture == null && !KnownUnavailable(cachePath))
            {
                texture = LoadGenerated(asset, cachePath, out saved, Vector2.zero);
                if (texture == null && cachePath != null) unavailable.Add(cachePath);
            }
        }
        catch (Exception e) { Debug.LogWarning("[Studio Tag Browser] Preview " + key + ": " + e.Message); }
        Store(key, texture, capacity);
    }

    public bool HasSourceImage(string key, Studio.Info.ItemLoadInfo asset, int group, int category, int slot,
        BrowserMod mod, out string cachePath)
    {
        cachePath = null;
        if (PackagedPath(packaged, asset, group, category, slot, mod) != null) return true;
        cachePath = CacheFile(key, asset, mod);
        return File.Exists(cachePath) || File.Exists(ManualCacheFile(cachePath)) || LibraryFile(key,asset,mod) != null;
    }

    public enum CacheResult { Generated, NoPreview, Failed }

    public bool HasManualPreview(string key, Studio.Info.ItemLoadInfo asset, BrowserMod mod)
    {
        try { return File.Exists(ManualCacheFile(CacheFile(key, asset, mod))); }
        catch (Exception) { return false; }
    }

    public bool RestoreSource(string key, Studio.Info.ItemLoadInfo asset, BrowserMod mod)
    {
        try
        {
            string cache = CacheFile(key, asset, mod);
            unavailable.Remove(cache);
            string path = ManualCacheFile(cache);
            if (File.Exists(path)) File.Delete(path);
            Forget(key);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Studio Tag Browser] Restore preview " + key + ": " + e.Message);
            return false;
        }
    }

    void Forget(string key)
    {
        Texture2D previous;
        if (!textures.TryGetValue(key, out previous)) return;
        if (previous != null)
        {
            TextureBytes -= Estimate(previous);
            Object.Destroy(previous);
        }
        textures.Remove(key);
        order.Remove(nodes[key]);
        nodes.Remove(key);
    }

    public CacheResult Regenerate(string key, Studio.Info.ItemLoadInfo asset, BrowserMod mod, int capacity,
        Vector2 viewAngle)
    {
        Texture2D texture = null;
        try
        {
            string path = ManualCacheFile(CacheFile(key, asset, mod));
            bool saved;
            texture = LoadGenerated(asset, path, out saved, viewAngle, capacity > 0);
            if (texture == null) return CacheResult.NoPreview;
            if (!saved) return CacheResult.Failed;
            unavailable.Remove(CacheFile(key, asset, mod));
            if (capacity > 0)
            {
                Store(key, texture, capacity);
                texture = null;
            }
            else Forget(key);
            return CacheResult.Generated;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Studio Tag Browser] Manual preview " + key + ": " + e.Message);
            return CacheResult.Failed;
        }
        finally
        {
            if (texture != null) Object.Destroy(texture);
        }
    }

    public CacheResult GenerateToDisk(string key, Studio.Info.ItemLoadInfo asset, string cachePath)
    {
        if (KnownUnavailable(cachePath)) return CacheResult.NoPreview;
        if (String.IsNullOrEmpty(asset.bundlePath) || String.IsNullOrEmpty(asset.fileName)) return CacheResult.NoPreview;
        try
        {
            Texture2D rendered;
            BeginModelLoad();
            try { rendered = (Texture2D)Render(asset, Vector2.zero, Mode.Batch); }
            finally
            {
                EndModelLoad();
            }
            if (rendered == null)
            {
                if (cachePath != null) unavailable.Add(cachePath);
                return CacheResult.NoPreview;
            }
            return SaveJpg(rendered, cachePath) ? CacheResult.Generated : CacheResult.Failed;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Studio Tag Browser] Preview " + key + ": " + e.Message);
            return CacheResult.Failed;
        }
    }

    static long Estimate(Texture2D image) { return (long)image.width * image.height * 4; }

    void Touch(string key)
    {
        var node = nodes[key];
        if (node == order.Last) return;
        order.Remove(node);
        order.AddLast(node);
    }

    public void Trim(int capacity)
    {
        while (order.Count > capacity && order.Count > 0) Forget(order.First.Value);
    }

    void Store(string key, Texture2D texture, int capacity)
    {
        Forget(key);
        if (texture != null)
        {
            texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            TextureBytes += Estimate(texture);
        }
        textures.Add(key, texture);
        nodes.Add(key, order.AddLast(key));
        Trim(capacity);
    }

    // These nodes are ours, never instantiated game prefabs. Reset every mesh,
    // material and parent link before returning them so no bundle stays pinned.
    sealed class MeshNode
    {
        public Transform Transform;
        public MeshFilter Filter;
        public MeshRenderer Renderer;
        public bool HasTint;
    }
    MaterialPropertyBlock tint;
    bool studioLighting;

    // Studio normally applies these defaults after placement. Set them on
    // our proxies only, without cloning or mutating any shared material.
    void ApplyPreviewColors(Studio.ItemComponent component, Renderer source, MeshNode node)
    {
        if (component == null || component.info == null || component.rendNormal == null ||
            Array.IndexOf(component.rendNormal, source) < 0) return;
        if (tint == null) tint = new MaterialPropertyBlock();
        tint.Clear();
        bool colored = false;
        for (int i = 0; i < component.info.Length && i < 3; i++)
        {
            var channel = component.info[i];
            if (channel == null || !channel.useColor) continue;
            tint.SetColor(i == 0 ? ItemShader._Color : i == 1 ? ItemShader._Color2 : ItemShader._Color3, channel.defColor);
            colored = true;
        }
        if (!colored) return;
        tint.SetColor(ItemShader._ShadowColor, component.defShadow);
        node.Renderer.SetPropertyBlock(tint);
        node.HasTint = true;
        var material = source.sharedMaterial;
        if (material != null && material.shader != null && material.shader.name == "Shader Forge/main_item_studio")
            studioLighting = true;
    }
    readonly List<MeshNode> meshPool = new List<MeshNode>();
    readonly List<Renderer> sourceRenderers = new List<Renderer>();
    readonly Dictionary<Transform, MeshNode> copies = new Dictionary<Transform, MeshNode>();
    Transform stageRoot;
    int meshCount;

    MeshNode CopyTransform(Transform source, Transform sourceRoot)
    {
        MeshNode node;
        if (copies.TryGetValue(source, out node)) return node;
        var parent = source == sourceRoot ? stageRoot : CopyTransform(source.parent, sourceRoot).Transform;
        if (meshCount == meshPool.Count)
        {
            var obj = new GameObject("Preview mesh");
            obj.layer = Layer;
            meshPool.Add(new MeshNode { Transform = obj.transform });
        }
        node = meshPool[meshCount++];
        var copy = node.Transform;
        copy.SetParent(parent, false);
        copy.localPosition = source == sourceRoot ? Vector3.zero : source.localPosition;
        copy.localRotation = source.localRotation;
        copy.localScale = source.localScale;
        copies.Add(source, node);
        return node;
    }

    void ResetStage()
    {
        for (int i = meshCount - 1; i >= 0; i--)
        {
            var node = meshPool[i];
            if (node.Renderer != null)
            {
                node.Renderer.enabled = false;
                if (node.HasTint)
                {
                    node.Renderer.SetPropertyBlock(null);
                    node.HasTint = false;
                }
                node.Renderer.sharedMaterials = NoMaterials;
                node.Filter.sharedMesh = null;
            }
            node.Transform.SetParent(stageRoot, false);
            if (i >= MaxPooledNodes)
            {
                Object.Destroy(node.Transform.gameObject);
                meshPool.RemoveAt(i);
            }
        }
        sourceRenderers.Clear();
        copies.Clear();
        studioLighting = false;
        meshCount = 0;
    }

    static LoadedAssetBundle LoadedNativeBundle(Studio.Info.ItemLoadInfo asset)
    {
        string error;
        try
        {
            return AssetBundleManager.GetLoadedAssetBundle(asset.bundlePath, out error,
                AssetBundleCheck.IsSimulation ? null : asset.manifest);
        }
        catch (KeyNotFoundException) { return null; }
    }

    GameObject LoadPrepared(Studio.Info.ItemLoadInfo asset, out AssetBundle bundle)
    {
        bundle = null;
        // One-shot views close their private bundle in this frame. Only the
        // modal model viewer owns it until the user returns to Studio.
        if (stagedPath == null || preparation == null || preparation.Bundle != asset.bundlePath) return null;
        try
        {
            bundle = AssetBundle.LoadFromFile(stagedPath);
            if (bundle == null) return null;
            // The redirector looks up the bundle's Unity name, even when the
            // file has a private path. A matching name reopens the same MOD.
            bundle.name = Path.GetFileName(stagedPath);
            var found=bundle.LoadAsset<GameObject>(asset.fileName);
            if(found==null && bindingMode)found=ResolvePrefab(bundle,asset);
            return found;
        }
        catch (Exception e) { Debug.LogWarning("[Studio Tag Browser] Prepared model: " + e.Message); return null; }
    }

    enum Mode { Tile, Batch, Edit, Detail, Model }
    bool modelActive;
    Bounds modelBounds;
    AssetBundle modelBundle;
    PreviewSource modelSource;

    public void ReleaseModel()
    {
        if (!modelActive) return;
        modelActive = false;
        try
        {
            if (stageRoot != null)
            {
                ResetStage();
                stageRoot.gameObject.SetActive(true);
            }
            else
            {
                meshPool.Clear();
                meshCount = 0;
            }
        }
        finally
        {
            try { if (modelBundle != null) modelBundle.Unload(true); }
            catch (Exception e) { Debug.LogWarning("[Studio Tag Browser] Model release: " + e.Message); }
            modelBundle = null;
            if (modelSource != null) modelSource.Cancel();
            modelSource = null;
        }
    }

    // Owned exclusively by the viewer. Never write to disk or the thumbnail LRU.
    public Texture RenderDetail(Studio.Info.ItemLoadInfo asset, Vector2 viewAngle, bool interactive)
    {
        Mode mode = interactive ? Mode.Model : Mode.Detail;
        if (editAsset == asset && editPrefab != null)
        {
            try { return RenderPrefab(editPrefab, viewAngle, mode); }
            finally { ReleaseEdit(); }
        }
        return Render(asset, viewAngle, mode);
    }

    Texture Render(Studio.Info.ItemLoadInfo asset, Vector2 viewAngle, Mode mode)
    {
        bool editing = mode == Mode.Edit;
        bool highDetail = mode == Mode.Detail || mode == Mode.Model;
        if (editing && editAsset == asset && editPrefab != null)
        {
            editTime = Time.realtimeSinceStartup;
            return RenderPrefab(editPrefab, viewAngle, mode);
        }
        if (heldBundleOwned && (!String.Equals(heldBundlePath, asset.bundlePath, StringComparison.OrdinalIgnoreCase) ||
            !String.Equals(heldBundleManifest, asset.manifest, StringComparison.OrdinalIgnoreCase)))
            ReleaseHeldBundle();

        var before = LoadedNativeBundle(asset);
        uint references = before == null ? 0 : before.m_ReferencedCount;
        LoadedAssetBundle after = null;
        AssetBundle owned = null;
        bool shared = false;
        Texture output = null;
        try
        {
            GameObject prefab = before == null ? LoadPrepared(asset, out owned) : null;
            if (prefab == null)
            {
                // Release a failed private lookup before Studio tries its own loader.
                if (owned != null) { owned.Unload(true); owned = null; }
                shared = true;
                if (highDetail) BeginModelLoad();
                try { prefab = CommonLib.LoadAsset<GameObject>(asset.bundlePath, asset.fileName, false, asset.manifest); }
                finally { after = LoadedNativeBundle(asset); }
            }
            if (editing)
            {
                editAsset = asset;
                editPrefab = prefab;
                editTime = Time.realtimeSinceStartup;
            }
            output = prefab == null ? null : RenderPrefab(prefab, viewAngle, mode);
            if (mode == Mode.Model && modelActive && owned != null)
            {
                modelBundle = owned;
                modelSource = preparation;
                owned = null;
                preparation = null;
                stagedPath = null;
            }
            return output;
        }
        finally
        {
            // Only our standalone temporary bundle can be destroyed immediately.
            // RenderPrefab has detached its meshes and materials before this point.
            // The angle editor deliberately keeps its prefab for the next adjustment.
            if (owned != null)
            {
                try { owned.Unload(!editing); }
                catch
                {
                    if (highDetail) ReleaseDetail(output);
                    throw;
                }
            }
            // A private HD bundle was already destroyed above. Counting it
            // towards a global sweep would stall unrelated work on closing.
            if (highDetail && shared) EndModelLoad();
            // Sideloader can satisfy the request without incrementing the native bundle refcount.
            // Release only a single observed acquisition and keep scene-owned assets intact.
            if (after != null && after.m_ReferencedCount == references + 1 &&
                (before == null || Object.ReferenceEquals(before, after)))
            {
                if (mode == Mode.Batch && !heldBundleOwned)
                {
                    heldBundlePath = asset.bundlePath;
                    heldBundleManifest = asset.manifest;
                    heldBundleOwned = true;
                }
                else
                {
                    try
                    {
                        AssetBundleManager.UnloadAssetBundle(asset.bundlePath, false,
                            AssetBundleCheck.IsSimulation ? null : asset.manifest, false);
                    }
                    catch (Exception e) { Debug.LogWarning("[Studio Tag Browser] Bundle release: " + e.Message); }
                }
            }
        }
    }

    public static void ReleaseDetail(Texture image)
    {
        if (image == null) return;
        var rt = image as RenderTexture;
        if (rt != null) rt.Release();
        Object.Destroy(image);
    }

    static Texture CopyDetail(RenderTexture source, Texture reuse, bool interactive)
    {
        if (reuse != null)
        {
            if (reuse is RenderTexture) Graphics.CopyTexture(source, reuse);
            else
            {
                var cpu = (Texture2D)reuse;
                cpu.ReadPixels(new Rect(0, 0, DetailSize, DetailSize), 0, 0, false);
                cpu.Apply(false, false);
            }
            return reuse;
        }
        // Keep the display-encoded bytes of the camera target, just as for
        // thumbnails. A depthless linear copy needs no CPU readback on D3D11.
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 &&
            (SystemInfo.copyTextureSupport & UnityEngine.Rendering.CopyTextureSupport.Basic) != 0)
        {
            var result = new RenderTexture(DetailSize, DetailSize, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                { hideFlags = HideFlags.HideAndDontSave, name = "Studio Tag Browser HD" };
            try
            {
                if (!result.Create()) throw new InvalidOperationException("HD target allocation failed");
                Graphics.CopyTexture(source, result);
                return result;
            }
            catch (Exception e)
            {
                ReleaseDetail(result);
                Debug.LogWarning("[Studio Tag Browser] HD copy: " + e.Message);
            }
        }
        var image = new Texture2D(DetailSize, DetailSize, TextureFormat.RGB24, false, true)
            { hideFlags = HideFlags.HideAndDontSave, name = "Studio Tag Browser HD" };
        try
        {
            image.ReadPixels(new Rect(0, 0, DetailSize, DetailSize), 0, 0, false);
            image.Apply(false, !interactive);
            return image;
        }
        catch { Object.Destroy(image); throw; }
    }

    Texture RenderPrefab(GameObject prefab, Vector2 viewAngle, Mode mode)
    {
        if (stageRoot == null)
        {
            meshPool.Clear();
            var root = new GameObject("Studio Tag Browser preview");
            root.hideFlags = HideFlags.HideAndDontSave;
            stageRoot = root.transform;
            stageRoot.position = Stage;
        }
        try
        {
            prefab.GetComponentsInChildren<Renderer>(false, sourceRenderers);
            if (focusMode && !HasActiveMesh(sourceRenderers))
            {
                // Read disabled source geometry only as a last resort. Never activate the prefab.
                prefab.GetComponentsInChildren<Renderer>(true, sourceRenderers);
                inactiveProxy = true;
            }
            var component = mode == Mode.Model || mode == Mode.Detail ? prefab.GetComponent<Studio.ItemComponent>() : null;
            var bounds = new Bounds();
            bool hasMesh = false;
            foreach (var source in sourceRenderers)
            {
                if (!source.enabled && !inactiveProxy) continue;
                var filter = source.GetComponent<MeshFilter>();
                var skinned = source as SkinnedMeshRenderer;
                var mesh = skinned != null ? skinned.sharedMesh : filter != null ? filter.sharedMesh : null;
                if (mesh == null) continue;
                var node = CopyTransform(source.transform, prefab.transform);
                if (node.Filter == null) node.Filter = node.Transform.gameObject.AddComponent<MeshFilter>();
                if (node.Renderer == null) node.Renderer = node.Transform.gameObject.AddComponent<MeshRenderer>();
                node.Filter.sharedMesh = mesh;
                var renderer = node.Renderer;
                renderer.sharedMaterials = source.sharedMaterials;
                if (component != null) ApplyPreviewColors(component, source, node);
                renderer.enabled = true;
                if (sheet != null) TrackPart(source, mesh, renderer, prefab.transform);
                if (hasMesh) bounds.Encapsulate(renderer.bounds);
                else { bounds = renderer.bounds; hasMesh = true; }
            }
            if (sheet != null) return SurveyFrames(prefab,bounds,hasMesh);
            if (!hasMesh) return null;

            var image = DrawStage(bounds, viewAngle, mode, null, 1, Vector2.zero);
            if (mode == Mode.Model && image != null)
            {
                // Retain only the render proxies. Hide them from all other
                // cameras and detach every source Transform and Renderer.
                stageRoot.gameObject.SetActive(false);
                sourceRenderers.Clear();
                copies.Clear();
                modelBounds = bounds;
                modelActive = true;
            }
            return image;
        }
        finally { if (!modelActive) ResetStage(); }
    }

    public void RedrawModel(Texture destination, Vector2 angle, float zoom, Vector2 pan)
    {
        if (!modelActive || destination == null) return;
        stageRoot.gameObject.SetActive(true);
        try { DrawStage(modelBounds, angle, Mode.Model, destination, zoom, pan); }
        finally { stageRoot.gameObject.SetActive(false); }
    }

    Texture DrawStage(Bounds bounds, Vector2 viewAngle, Mode mode, Texture reuse, float zoom, Vector2 pan)
    {
        bool highDetail = mode == Mode.Model || mode == Mode.Detail;
        var previous = RenderTexture.active;
        Texture2D image = null;
        RenderTexture temporary = null;
        try
        {
            EnsureRig(highDetail);
            float radius = Mathf.Max(bounds.extents.magnitude, .01f);
            rigCamera.orthographicSize = radius * 1.08f / zoom;
            rigCamera.nearClipPlane = .001f;
            rigCamera.farClipPlane = radius * 6f;
            try
            {
                var defaultView = Quaternion.LookRotation(new Vector3(-1, -.65f, 1.35f), Vector3.up);
                var orientation = Quaternion.AngleAxis(viewAngle.x, Vector3.up) * defaultView *
                    Quaternion.AngleAxis(viewAngle.y, Vector3.right);
                rigCameraObj.transform.rotation = orientation;
                var offset = new Vector3(-pan.x, pan.y, 0) * (2 * rigCamera.orthographicSize);
                rigCameraObj.transform.position = bounds.center + orientation * (offset - Vector3.forward * radius * 3f);

                int side = sheet != null ? DetailSize/2 : DetailSize;
                if (highDetail) temporary = RenderTexture.GetTemporary(side, side, 24, RenderTextureFormat.ARGB32);
                rigCamera.targetTexture = highDetail ? temporary : rigTarget;
                if (highDetail && studioLighting) rigLight.intensity = .75f;
                rigLight.enabled = true;
                try
                {
                    if (fitPanel) FrameAndRender(side);
                    else rigCamera.Render();
                    if (overlay!=null) RevealTarget();
                }
                finally
                {
                    rigLight.enabled = false;
                    if (highDetail && studioLighting) rigLight.intensity = 1.35f;
                }
                RenderTexture.active = rigCamera.targetTexture;
                if (sheet != null)
                {
                    sheet.ReadPixels(new Rect(0,0,side,side), (panel%2)*side, (1-panel/2)*side, false);
                    return sheet;
                }
                if (highDetail) return CopyDetail(temporary, reuse, mode == Mode.Model);
                if (mode == Mode.Batch)
                {
                    rigReadback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                    return rigReadback;
                }
                image = new Texture2D(Size, Size, TextureFormat.RGB24, false, true);
                image.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                image.Apply(false, false);
                return image;
            }
            finally
            {
                rigCamera.targetTexture = null;
            }
        }
        catch
        {
            if (image != null) Object.Destroy(image);
            throw;
        }
        finally
        {
            RenderTexture.active = previous;
            if (temporary != null) RenderTexture.ReleaseTemporary(temporary);
        }
    }
}
