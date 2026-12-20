using System;
using System.IO;
using System.Threading;
using ICSharpCode.SharpZipLib.Zip;

// A single job owns at most one temporary file. The worker never touches Unity,
// Sideloader's open archives, or the game's scene/bundle reference counts.
internal sealed class PreviewSource
{
    // One reader at a time. A cancelled read drains before reusing the buffer.
    // Never wait for a worker on the Unity thread.
    static readonly byte[] buffer = new byte[65536];
    internal readonly string Archive, Bundle;
    readonly string folder;
    readonly bool highDetail, survey;
    volatile bool cancelled;
    volatile bool finished;
    volatile int percent;
    internal int Percent { get { return percent; } }
    internal bool TooLarge { get; private set; }
    string file;
    internal bool Finished { get { return finished; } }
    internal string FileName { get { return finished && !cancelled ? file : null; } }
    internal string Error { get; private set; }

    internal PreviewSource(string archive, string bundle, string directory, bool highDetail = false, bool survey = false)
    {
        Archive = archive;
        Bundle = bundle;
        folder = directory;
        this.highDetail = highDetail;
        this.survey = survey;
        if (!ThreadPool.QueueUserWorkItem(Extract)) finished = true;
    }

    static void Discard(string path)
    {
        if (path == null) return;
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal void Cancel()
    {
        lock (this)
        {
            cancelled = true;
            if (finished) Discard(file);
        }
    }

    // Mono's native DeflateStream avoids the high CPU and allocation cost of a
    // managed inflater on large entries. Central-directory metadata comes from
    // SharpZipLib. For unusual ZIP layouts fall back to its own entry stream.
    Stream OpenEntry(ZipFile zip, ZipEntry entry)
    {
        var source = File.OpenRead(Archive);
        try
        {
            source.Position = entry.Offset;
            var header = new BinaryReader(source);
            if (header.ReadUInt32() == 0x04034b50)
            {
                source.Seek(22, SeekOrigin.Current);
                int skip = header.ReadUInt16() + header.ReadUInt16();
                source.Seek(skip, SeekOrigin.Current);
                if (source.Position <= source.Length - entry.CompressedSize)
                    return new System.IO.Compression.DeflateStream(source, System.IO.Compression.CompressionMode.Decompress);
            }
        }
        catch (Exception) { source.Dispose(); return zip.GetInputStream(entry); }
        source.Dispose();
        return zip.GetInputStream(entry);
    }

    void Extract(object ignored)
    {
        lock (buffer) ExtractLocked();
    }

    void ExtractLocked()
    {
        string temp = null;
        try
        {
            if (cancelled) return;
            var zip = new ZipFile(Archive);
            try
            {
                var entry = zip.GetEntry("abdata/" + Bundle.Replace('\\', '/'));
                // Legacy accessory exports sometimes prepend mhw_ only in the list.
                // Never guess a different archive, directory, number, or sibling part.
                if (entry == null && survey && Bundle.StartsWith("chara/mhw_", StringComparison.OrdinalIgnoreCase))
                    entry=zip.GetEntry("abdata/chara/"+Bundle.Substring("chara/mhw_".Length));
                // Thumbnails can stream stored entries through Sideloader. For
                // one large view prefer an isolated, immediately unloadable bundle.
                if (entry != null && entry.Size > (survey ? 3072L : 512L) * 1024 * 1024)
                {
                    TooLarge = true;
                    return;
                }
                if (entry == null || entry.IsCrypted || entry.Size <= 0 ||
                    (!highDetail && entry.Size < buffer.Length) ||
                    (entry.CompressionMethod != CompressionMethod.Deflated &&
                        (!highDetail || entry.CompressionMethod != CompressionMethod.Stored))) return;
                Directory.CreateDirectory(folder);
                temp = Path.Combine(folder, "preview-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var input = entry.CompressionMethod == CompressionMethod.Stored ? zip.GetInputStream(entry) : OpenEntry(zip, entry))
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    long remaining = entry.Size;
                    var crc = new ICSharpCode.SharpZipLib.Checksums.Crc32();
                    while (remaining > 0)
                    {
                        if (cancelled) return;
                        int read = input.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
                        if (read == 0) throw new EndOfStreamException();
                        crc.Update(buffer, 0, read);
                        output.Write(buffer, 0, read);
                        remaining -= read;
                        if (highDetail) percent = (int)((entry.Size - remaining) * 100L / entry.Size);
                    }
                    if (input.ReadByte() >= 0 || crc.Value != entry.Crc) throw new IOException("Bundle size or checksum mismatch");
                }
                file = temp;
            }
            finally { zip.Close(); }
        }
        catch (Exception e) { Error = e.Message; file = null; }
        finally
        {
            lock (this)
            {
                if (cancelled || file == null) Discard(temp);
                finished = true;
            }
        }
    }
}
