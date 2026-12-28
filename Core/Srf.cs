using System.Text;

namespace YDKJModTool.Core;

/// <summary>Jellyvision SRF resource archive (big-endian): 'srf1', u32 file size, u32 directory size
/// (excluding the 12-byte header), then type groups: 4cc type, u32 count, count * (u32 id, u32 offset,
/// u32 size). The resource data follows the directory. Saving rebuilds the offsets and keeps the
/// original type and resource order.</summary>
public sealed class SrfArchive
{
    public sealed class Resource
    {
        public string Type;  // 4 characters
        public uint Id;
        public byte[] Data;
        public long Order = long.MaxValue;  // where its data was in the file (new ones go last)
    }

    public readonly List<Resource> Resources = new();
    public string Path;
    public bool Dirty;
    (DateTime time, long size) stamp;  // the file as loaded (or last saved)

    static (DateTime, long) Stamp(string path)
    {
        var f = new FileInfo(path);
        return f.Exists ? (f.LastWriteTimeUtc, f.Length) : (DateTime.MinValue, -1);
    }

    public static SrfArchive Load(string path)
    {
        var st = Stamp(path);
        var d = File.ReadAllBytes(path);
        var a = Parse(d);
        a.Path = path;
        a.stamp = st;
        return a;
    }

    public static SrfArchive Parse(byte[] d)
    {
        if (d.Length < 12 || Encoding.ASCII.GetString(d, 0, 4) != "srf1") throw new InvalidDataException("Not an SRF archive");
        uint dirSize = Be.U32(d, 8);
        var a = new SrfArchive();
        int p = 12;
        long end = Math.Min(d.Length, 12L + dirSize);
        while (p + 8 <= end)
        {
            string type = Encoding.Latin1.GetString(d, p, 4);
            uint count = Be.U32(d, p + 4);
            p += 8;
            for (uint i = 0; i < count && p + 12 <= end; i++, p += 12)
            {
                uint id = Be.U32(d, p), off = Be.U32(d, p + 4), size = Be.U32(d, p + 8);
                if (off + (long)size > d.Length) throw new InvalidDataException($"Resource {type} {id} runs past the end");
                a.Resources.Add(new Resource { Type = type, Id = id, Data = d.AsSpan((int)off, (int)size).ToArray(), Order = off });
            }
        }
        return a;
    }

    public IEnumerable<string> Types => Resources.Select(r => r.Type).Distinct();
    public IEnumerable<Resource> OfType(string type) => Resources.Where(r => r.Type == type);
    public Resource Find(string type, uint id) => Resources.FirstOrDefault(r => r.Type == type && r.Id == id);
    public byte[] Get(string type, uint id) => Find(type, id)?.Data;

    public void Set(string type, uint id, byte[] data)
    {
        var r = Find(type, id);
        if (r == null)
        {
            // New resources go after the last one of their type (or at the end).
            int at = Resources.FindLastIndex(x => x.Type == type);
            r = new Resource { Type = type, Id = id };
            Resources.Insert(at < 0 ? Resources.Count : at + 1, r);
        }
        r.Data = data;
        Dirty = true;
    }

    public byte[] ToBytes()
    {
        // Directory groups as they were: a run of resources of one type (a type can have two groups).
        var groups = new List<(string type, List<Resource> list)>();
        foreach (var r in Resources)
        {
            if (groups.Count > 0 && groups[^1].type == r.Type) groups[^1].list.Add(r);
            else groups.Add((r.Type, new List<Resource> { r }));
        }
        // Like the originals: the data in its original order, each resource starting on a 4-byte
        // boundary; the header's size counts the last one's padding, which isn't written.
        int dirSize = groups.Sum(g => 8 + 12 * g.list.Count);
        var offsets = new Dictionary<Resource, long>();
        long at = 12 + dirSize;
        foreach (var r in Resources.OrderBy(r => r.Order))
        {
            at = (at + 3) & ~3L;
            offsets[r] = at;
            at += r.Data.Length;
        }
        long total = (at + 3) & ~3L;
        var o = new byte[total];
        Encoding.ASCII.GetBytes("srf1").CopyTo(o, 0);
        Be.Put32(o, 4, (uint)total);
        Be.Put32(o, 8, (uint)dirSize);
        int p = 12;
        foreach (var (type, list) in groups)
        {
            Encoding.Latin1.GetBytes(type).CopyTo(o, p);
            Be.Put32(o, p + 4, (uint)list.Count);
            p += 8;
            foreach (var r in list)
            {
                Be.Put32(o, p, r.Id);
                Be.Put32(o, p + 4, (uint)offsets[r]);
                Be.Put32(o, p + 8, (uint)r.Data.Length);
                p += 12;
                r.Data.CopyTo(o, offsets[r]);
            }
        }
        return o;
    }

    /// <summary>Writes the archive. Saving over its own file is refused when something else (another
    /// window of the tool, say) changed that file since it was loaded: writing would undo that change.</summary>
    public void Save(string path = null)
    {
        path ??= Path;
        if (path == Path && stamp.size >= 0 && Stamp(path) != stamp)
            throw new IOException($"{System.IO.Path.GetFileName(path)} was changed by something else since the tool opened it (another window of the tool?). " +
                                  "Pick the game again at the top to reload it, then redo your change.");
        var bytes = ToBytes();
        CheckReadsBack(bytes);
        SafeWrite(path, bytes);
        if (path == Path) stamp = Stamp(path);
        Dirty = false;
    }

    /// <summary>Goes through a written archive's directory: every resource must be where it's said to
    /// be and hold its data (without copying them all again: a file can hold a long video).</summary>
    void CheckReadsBack(byte[] d)
    {
        int p = 12, end = 12 + (int)Be.U32(d, 8), n = 0;
        while (p + 8 <= end)
        {
            string type = Encoding.Latin1.GetString(d, p, 4);
            uint count = Be.U32(d, p + 4);
            p += 8;
            for (uint i = 0; i < count; i++, p += 12, n++)
            {
                var r = Resources[n];
                int off = (int)Be.U32(d, p + 4), size = (int)Be.U32(d, p + 8);
                if (r.Type != type || r.Id != Be.U32(d, p) || !d.AsSpan(off, size).SequenceEqual(r.Data)) throw new InvalidDataException($"{type} {r.Id} doesn't read back.");
            }
        }
        if (n != Resources.Count) throw new InvalidDataException("The archive doesn't read back.");
    }

    /// <summary>Writes a file by way of a .tmp next to it, so a failure can't leave it half written.
    /// Security software can refuse that swap ("Access to the path is denied") to an unsigned
    /// program that changes many files; then the file is written in place instead.</summary>
    public static void SafeWrite(string path, byte[] bytes)
    {
        if (!File.Exists(path)) { File.WriteAllBytes(path, bytes); return; }
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        try { File.Move(tmp, path, true); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            File.WriteAllBytes(path, bytes);
            try { File.Delete(tmp); } catch { }
        }
    }

    /// <summary>Resource ids that are four characters ("AAA\0") read as text.</summary>
    public static string IdText(uint id)
    {
        var b = new[] { (byte)(id >> 24), (byte)(id >> 16), (byte)(id >> 8), (byte)id };
        if (b.Take(3).All(c => c >= 0x20 && c < 0x7f) && (b[3] == 0 || (b[3] >= 0x20 && b[3] < 0x7f)))
            return Encoding.ASCII.GetString(b).TrimEnd('\0');
        return null;
    }

    public static uint TextId(string s)
    {
        var b = Encoding.ASCII.GetBytes(s.PadRight(4, '\0'));
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }
}

static class Be
{
    public static ushort U16(byte[] d, int p) => (ushort)(d[p] << 8 | d[p + 1]);
    public static short S16(byte[] d, int p) => (short)(d[p] << 8 | d[p + 1]);
    public static uint U32(byte[] d, int p) => (uint)(d[p] << 24 | d[p + 1] << 16 | d[p + 2] << 8 | d[p + 3]);
    public static void Put16(byte[] d, int p, int v) { d[p] = (byte)(v >> 8); d[p + 1] = (byte)v; }
    public static void Put32(byte[] d, int p, uint v) { d[p] = (byte)(v >> 24); d[p + 1] = (byte)(v >> 16); d[p + 2] = (byte)(v >> 8); d[p + 3] = (byte)v; }
    public static void Put16(List<byte> o, int v) { o.Add((byte)(v >> 8)); o.Add((byte)v); }
    public static void Put32(List<byte> o, uint v) { o.Add((byte)(v >> 24)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 8)); o.Add((byte)v); }
}

/// <summary>The games' text is Mac Roman (they were made on Macs).</summary>
public static class MacRoman
{
    static readonly string High =
        "ÄÅÇÉÑÖÜáàâäãåçéèêëíìîïñóòôöõúùûü†°¢£§•¶ß®©™´¨≠ÆØ∞±≤≥¥µ∂∑∏π∫ªºΩæø¿¡¬√ƒ≈∆«»… ÀÃÕŒœ–—“”‘’÷◊ÿŸ⁄€‹›ﬁﬂ‡·‚„‰ÂÊÁËÈÍÎÏÌÓÔÒÚÛÙıˆ˜¯˘˙˚¸˝˛ˇ";

    public static string Decode(byte[] d, int start = 0, int max = int.MaxValue)
    {
        var sb = new StringBuilder();
        for (int i = start; i < d.Length && i - start < max && d[i] != 0; i++)
        {
            byte c = d[i];
            sb.Append(c == 13 ? '\n' : c < 0x80 ? (char)c : High[c - 0x80]);
        }
        return sb.ToString();
    }

    public static byte[] Encode(string s)
    {
        var o = new List<byte>();
        foreach (char ch in s.Replace("\r\n", "\n"))
        {
            if (ch == '\n') o.Add(13);
            else if (ch < 0x80) o.Add((byte)ch);
            else
            {
                char c = ch switch { '\'' => '’', _ => ch };
                int k = High.IndexOf(c);
                o.Add(k >= 0 ? (byte)(0x80 + k) : (byte)'?');
            }
        }
        return o.ToArray();
    }
}
