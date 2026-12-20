using System;
using UnityEngine;
#if KKS
using Crc32 = ICSharpCode.SharpZipLib.Checksum.Crc32;
#else
using Crc32 = ICSharpCode.SharpZipLib.Checksums.Crc32;
#endif

// Only this adapter depends on the game's bundle API and SharpZipLib version.
internal static class GameCompatibility
{
#if KKS
    internal const string Name = "KKS";
#else
    internal const string Name = "KK";
#endif

    internal static LoadedAssetBundle Lookup(string path, string manifest)
    {
#if KKS
        return AssetBundleManager.GetLoadedAssetBundle(path, manifest);
#else
        string error;
        return AssetBundleManager.GetLoadedAssetBundle(path, out error, manifest);
#endif
    }

    internal static uint References(LoadedAssetBundle bundle)
    {
        if (bundle == null) return 0;
#if KKS
        return bundle.ReferencedCount;
#else
        return bundle.m_ReferencedCount;
#endif
    }

    internal sealed class Checksum
    {
        readonly Crc32 crc = new Crc32();
        internal long Value { get { return crc.Value; } }

        internal void Update(byte[] buffer, int count)
        {
#if KKS
            crc.Update(new ArraySegment<byte>(buffer, 0, count));
#else
            crc.Update(buffer, 0, count);
#endif
        }
    }

    internal static byte[] Jpeg(Texture2D image, int quality)
    {
        return image.EncodeToJPG(quality);
    }
}
