namespace YDKJModTool.Core;

/// <summary>The exes' own copies of the question list, next to the game's data (Vol 1 in JackItms):
/// CDQList.win holds records of (u32 size, u32 key, size bytes of (u32 id, u32 offset) entries
/// ending in a zero id), little endian, one per key, the key being QHeaders.srf's 'vers' 1 ("D01")
/// read as an id; BigQFile.win holds each question's play history (12-byte records at those offsets
/// after a 12-byte header). At start-up the exe (Vol 1 0x41e334, Vol 2 the same) takes the record
/// whose key is 'vers' and only builds one from QHeaders.srf's 'Used' 1 when there is none. A mod
/// keeps the original's 'vers' and its copy of these files, so after questions were deleted it
/// offers questions whose files are gone (and reports a bad disc), and added ones never come up.
/// Emptied, both are rebuilt by the exe: an empty BigQFile.win gets its header (0x41e20c), an empty
/// CDQList.win a fresh record. That loses only which questions were already played.</summary>
public static class QuestionCache
{
    static string Find(Workspace ws, string name)
    {
        if (!Directory.Exists(ws.Root)) return null;
        return Directory.EnumerateFiles(ws.Root, "*.win", SearchOption.AllDirectories)
            .FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The question ids of the record the exe would use (null: there is none, so it
    /// builds a fresh one).</summary>
    public static HashSet<uint> CachedIds(Workspace ws, SrfArchive headers)
    {
        var path = Find(ws, "CDQList.win");
        var vers = headers?.Get("vers", 1);
        if (path == null || vers == null) return null;
        uint key = SrfArchive.TextId(MacRoman.Decode(vers));
        var d = File.ReadAllBytes(path);
        for (int p = 0; p + 8 <= d.Length;)
        {
            int size = BitConverter.ToInt32(d, p);
            uint k = BitConverter.ToUInt32(d, p + 4);
            if (size < 0 || p + 8L + size > d.Length) break;
            if (k == key)
            {
                var ids = new HashSet<uint>();
                for (int q = p + 8; q + 8 <= p + 8 + size; q += 8)
                {
                    uint id = BitConverter.ToUInt32(d, q);
                    if (id == 0) break;
                    ids.Add(id);
                }
                return ids;
            }
            p += 8 + size;
        }
        return null;
    }

    /// <summary>Whether the exe's saved list differs from the questions the game now has.</summary>
    public static bool Stale(Workspace ws, QuestionSet set)
    {
        var cached = CachedIds(ws, set.Headers);
        return cached != null && !cached.SetEquals(set.ListedIds());
    }

    /// <summary>The mod's own questions: the ones the original doesn't have, and the original's ones
    /// whose header or file was changed.</summary>
    public static HashSet<uint> MineIds(Workspace mod, Workspace original)
    {
        var set = new QuestionSet(mod);
        var orig = new QuestionSet(original);
        var origById = orig.Items.ToDictionary(q => q.Header.Id);
        var mine = new HashSet<uint>();
        foreach (var q in set.Items)
        {
            if (!origById.TryGetValue(q.Header.Id, out var o)) { mine.Add(q.Header.Id); continue; }
            if (!q.Header.Data.AsSpan().SequenceEqual(o.Header.Data)) { mine.Add(q.Header.Id); continue; }
            var a = new FileInfo(set.FileOf(q));
            var b = new FileInfo(orig.FileOf(o));
            if (!a.Exists || !b.Exists) continue;
            if (a.Length != b.Length || (a.LastWriteTimeUtc != b.LastWriteTimeUtc && !File.ReadAllBytes(a.FullName).AsSpan().SequenceEqual(File.ReadAllBytes(b.FullName))))
                mine.Add(q.Header.Id);
        }
        return mine;
    }

    /// <summary>"My questions first": the play history says every question but the mod's own was
    /// offered once (none was played). The exe sorts its list by played, then offered, then two
    /// running numbers (0x4200cc, Sports 0x41ce10) and takes the first that fit, so a board has the
    /// mod's questions first and then the others, which are put in a new order each time through
    /// those numbers. (Marking them played would make Vol 1's host remark on reruns.) BigQFile.win's
    /// records are u32 id, u16 offered, u16 played, u16 and u16 running numbers; CDQList.win is
    /// emptied so the exe finds each question's record by its id again (0x41e9cc).</summary>
    public static int PreferMine(Workspace mod, Workspace original)
    {
        if (mod.ReadOnly) return 0;
        var mine = MineIds(mod, original);
        if (mine.Count == 0) return 0;
        var big = Find(mod, "BigQFile.win");
        if (big == null) return 0;
        var old = File.ReadAllBytes(big);
        var o = new List<byte>(old.Length >= 12 ? old.Take(12) : new byte[12]);
        foreach (var id in new QuestionSet(mod).ListedIds())
        {
            o.AddRange(BitConverter.GetBytes(id));
            ushort order = (ushort)Random.Shared.Next(1, 0x7000);
            foreach (ushort v in new ushort[] { (ushort)(mine.Contains(id) ? 0 : 1), 0, order, order }) o.AddRange(BitConverter.GetBytes(v));
        }
        File.WriteAllBytes(big, o.ToArray());
        if (Find(mod, "CDQList.win") is { } cdq) File.WriteAllBytes(cdq, Array.Empty<byte>());
        return mine.Count;
    }

    /// <summary>Empties both files so the exe builds its list from QHeaders.srf again.</summary>
    public static void Reset(Workspace ws)
    {
        if (ws.ReadOnly) return;
        foreach (var name in new[] { "CDQList.win", "BigQFile.win" })
            if (Find(ws, name) is { } path && new FileInfo(path).Length > 0)
                File.WriteAllBytes(path, Array.Empty<byte>());
    }
}
