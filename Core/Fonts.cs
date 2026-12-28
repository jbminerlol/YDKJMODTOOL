using System.Text;

namespace YDKJModTool.Core;

/// <summary>Vol 1 and Sports write their text with four TrueType fonts kept in their fonts folder:
/// the exe adds the files to Windows (AddFontResource "fonts:jar_____.ttf", ...) and then asks for
/// them by name (CreateFont "JackRoman", ...). A replacement font gets a name of its own the same
/// length as the original's ("JmodRoman"), written into the font and into the mod's exe, so Windows
/// can't mix it up with the real Jack fonts (often installed with the game).</summary>
public static class GameFonts
{
    public sealed class Slot
    {
        public string File, Name, ModName, Label;
        public override string ToString() => Label;
    }

    public static readonly Slot[] Slots =
    {
        new() { File = "JAR_____.TTF", Name = "JackRoman", ModName = "JmodRoman", Label = "Jack Roman" },
        new() { File = "JAC_____.TTF", Name = "JackCondensed", ModName = "JmodCondensed", Label = "Jack Condensed" },
        new() { File = "JAEC____.TTF", Name = "JackExtraCond", ModName = "JmodExtraCond", Label = "Jack Extra Condensed" },
        new() { File = "JAI_____.TTF", Name = "JackInput", ModName = "JmodInput", Label = "Jack Input" },
    };

    public static string Folder(Workspace ws) => Workspace.FindChild(ws.DataDir, "fonts");

    public static string FileOf(Workspace ws, Slot s)
    {
        var dir = Folder(ws);
        if (Directory.Exists(dir))
            foreach (var f in Directory.GetFiles(dir))
                if (string.Equals(Path.GetFileName(f), s.File, StringComparison.OrdinalIgnoreCase)) return f;
        return Path.Combine(dir, s.File);
    }

    public static bool Has(Workspace ws) => Slots.All(s => System.IO.File.Exists(FileOf(ws, s)));

    /// <summary>The game's code (the exe is a small loader for it).</summary>
    public static string Code(Workspace ws) => Directory.GetFiles(ws.Root, "*.jbg").FirstOrDefault();

    static int Find(byte[] code, string name)
    {
        var b = Encoding.ASCII.GetBytes(name + "\0");
        return code.AsSpan().IndexOf(b);
    }

    /// <summary>Whether the mod's exe asks for the replacement font (else the original).</summary>
    public static bool IsReplaced(Workspace ws, Slot s)
    {
        var code = Code(ws);
        return code != null && Find(System.IO.File.ReadAllBytes(code), s.ModName) >= 0;
    }

    static void AskFor(Workspace ws, Slot s, string name)
    {
        var path = Code(ws) ?? throw new FileNotFoundException("The game's .jbg file is missing.");
        var code = System.IO.File.ReadAllBytes(path);
        if (Find(code, name) >= 0) return;
        int at = Find(code, name == s.Name ? s.ModName : s.Name);
        if (at < 0) throw new InvalidDataException($"The font name {s.Name} isn't in {Path.GetFileName(path)}.");
        Encoding.ASCII.GetBytes(name).CopyTo(code, at);
        System.IO.File.WriteAllBytes(path, code);
    }

    /// <summary>Puts a TrueType font in place of one of the game's (renamed to the slot's mod name).</summary>
    public static void Replace(Workspace ws, Slot s, string ttfPath)
    {
        if (ws.ReadOnly) throw new InvalidOperationException("The original game is never changed.");
        var font = Ttf.Rename(System.IO.File.ReadAllBytes(ttfPath), s.ModName);
        System.IO.File.WriteAllBytes(FileOf(ws, s), font);
        AskFor(ws, s, s.ModName);
    }

    /// <summary>Puts the game's own font back.</summary>
    public static void Restore(Workspace ws, Workspace original, Slot s)
    {
        if (ws.ReadOnly) throw new InvalidOperationException("The original game is never changed.");
        System.IO.File.Copy(FileOf(original, s), FileOf(ws, s), true);
        AskFor(ws, s, s.Name);
    }
}

/// <summary>Just enough of TrueType: the table directory, the family name ('name' table) and which
/// characters have glyphs ('cmap').</summary>
public static class Ttf
{
    sealed class Table { public string Tag; public byte[] Data; }

    static List<Table> Tables(byte[] f)
    {
        if (f.Length < 12) throw new InvalidDataException("Not a font file.");
        uint ver = Be.U32(f, 0);
        if (ver == 0x74746366) throw new InvalidDataException("That's a font collection (.ttc); pick a single .ttf font.");
        if (ver == 0x4f54544f) throw new InvalidDataException("That's an OpenType font with PostScript outlines (.otf); the game needs a TrueType (.ttf) font.");
        if (ver != 0x00010000 && ver != 0x74727565) throw new InvalidDataException("Not a TrueType font.");
        int n = Be.U16(f, 4);
        var l = new List<Table>();
        for (int i = 0; i < n; i++)
        {
            int p = 12 + i * 16;
            if (p + 16 > f.Length) throw new InvalidDataException("The font's table directory is cut short.");
            uint off = Be.U32(f, p + 8), len = Be.U32(f, p + 12);
            if (off + (long)len > f.Length) throw new InvalidDataException("The font is cut short.");
            l.Add(new Table { Tag = Encoding.ASCII.GetString(f, p, 4), Data = f.AsSpan((int)off, (int)len).ToArray() });
        }
        foreach (var need in new[] { "cmap", "glyf", "head", "hhea", "hmtx", "loca", "maxp" })
            if (!l.Any(t => t.Tag == need)) throw new InvalidDataException($"The font has no '{need}' table.");
        return l;
    }

    /// <summary>The font's family name (Windows record, else Mac).</summary>
    public static string Family(byte[] f)
    {
        var name = Tables(f).FirstOrDefault(t => t.Tag == "name")?.Data;
        if (name == null || name.Length < 6) return "";
        int count = Be.U16(name, 2), store = Be.U16(name, 4);
        string mac = "";
        for (int i = 0; i < count && 6 + i * 12 + 12 <= name.Length; i++)
        {
            int p = 6 + i * 12;
            int plat = Be.U16(name, p), id = Be.U16(name, p + 6), len = Be.U16(name, p + 8), off = store + Be.U16(name, p + 10);
            if (id != 1 || off + len > name.Length) continue;
            if (plat == 3) return Encoding.BigEndianUnicode.GetString(name, off, len);
            if (plat == 1 && mac.Length == 0) mac = Encoding.Latin1.GetString(name, off, len);
        }
        return mac;
    }

    /// <summary>The font under a new family name: family, full and PostScript names are replaced
    /// (Windows and Mac records), the other names (copyright, ...) kept.</summary>
    public static byte[] Rename(byte[] f, string family)
    {
        var tables = Tables(f);
        var recs = new List<(int plat, int enc, int lang, int id, byte[] s)>();
        var old = tables.FirstOrDefault(t => t.Tag == "name")?.Data;
        var replaced = new HashSet<int> { 1, 2, 3, 4, 6, 16, 17, 18, 21, 22 };
        if (old != null && old.Length >= 6)
        {
            int count = Be.U16(old, 2), store = Be.U16(old, 4);
            for (int i = 0; i < count && 6 + i * 12 + 12 <= old.Length; i++)
            {
                int p = 6 + i * 12;
                int id = Be.U16(old, p + 6), len = Be.U16(old, p + 8), off = store + Be.U16(old, p + 10);
                if (replaced.Contains(id) || off + len > old.Length) continue;
                recs.Add((Be.U16(old, p), Be.U16(old, p + 2), Be.U16(old, p + 4), id, old.AsSpan(off, len).ToArray()));
            }
        }
        foreach (var (id, s) in new[] { (1, family), (2, "Regular"), (3, family), (4, family), (6, family) })
        {
            recs.Add((1, 0, 0, id, Encoding.ASCII.GetBytes(s)));
            recs.Add((3, 1, 0x409, id, Encoding.BigEndianUnicode.GetBytes(s)));
        }
        recs.Sort((a, b) => (a.plat, a.enc, a.lang, a.id).CompareTo((b.plat, b.enc, b.lang, b.id)));
        var o = new List<byte>();
        Be.Put16(o, 0);
        Be.Put16(o, recs.Count);
        Be.Put16(o, 6 + 12 * recs.Count);
        int at = 0;
        foreach (var r in recs)
        {
            Be.Put16(o, r.plat); Be.Put16(o, r.enc); Be.Put16(o, r.lang); Be.Put16(o, r.id);
            Be.Put16(o, r.s.Length); Be.Put16(o, at);
            at += r.s.Length;
        }
        foreach (var r in recs) o.AddRange(r.s);
        var nameTable = tables.FirstOrDefault(t => t.Tag == "name");
        if (nameTable == null) tables.Add(nameTable = new Table { Tag = "name" });
        nameTable.Data = o.ToArray();
        return Write(tables, Be.U32(f, 0));
    }

    static uint Sum(byte[] d, int start, int len)
    {
        uint s = 0;
        for (int i = 0; i < len; i += 4)
            s += (uint)((At(d, start + i) << 24) | (At(d, start + i + 1) << 16) | (At(d, start + i + 2) << 8) | At(d, start + i + 3));
        return s;

        int At(byte[] b, int p) => p < start + len && p < b.Length ? b[p] : 0;
    }

    static byte[] Write(List<Table> tables, uint version)
    {
        tables = tables.OrderBy(t => t.Tag, StringComparer.Ordinal).ToList();
        int n = tables.Count, pow = 1, log = 0;
        while (pow * 2 <= n) { pow *= 2; log++; }
        var head = tables.First(t => t.Tag == "head");
        head.Data = (byte[])head.Data.Clone();
        Be.Put32(head.Data, 8, 0);  // checkSumAdjustment, set below
        int at = 12 + 16 * n;
        var offsets = new int[n];
        for (int i = 0; i < n; i++) { offsets[i] = at; at += (tables[i].Data.Length + 3) & ~3; }
        var o = new byte[at];
        Be.Put32(o, 0, version);
        Be.Put16(o, 4, n);
        Be.Put16(o, 6, pow * 16);
        Be.Put16(o, 8, log);
        Be.Put16(o, 10, n * 16 - pow * 16);
        for (int i = 0; i < n; i++)
        {
            var t = tables[i];
            int p = 12 + i * 16;
            Encoding.ASCII.GetBytes(t.Tag).CopyTo(o, p);
            Be.Put32(o, p + 4, Sum(t.Data, 0, t.Data.Length));
            Be.Put32(o, p + 8, (uint)offsets[i]);
            Be.Put32(o, p + 12, (uint)t.Data.Length);
            t.Data.CopyTo(o, offsets[i]);
        }
        int h = offsets[tables.IndexOf(head)];
        Be.Put32(o, h + 8, 0xB1B0AFBA - Sum(o, 0, o.Length));
        return o;
    }

    /// <summary>The characters of "text" the font has no glyph for (Windows Unicode cmap, format 4).</summary>
    public static List<char> Missing(byte[] f, string text)
    {
        var cmap = Tables(f).First(t => t.Tag == "cmap").Data;
        int sub = -1;
        for (int i = 0; i < Be.U16(cmap, 2) && 4 + i * 8 + 8 <= cmap.Length; i++)
        {
            int p = 4 + i * 8;
            int off = (int)Be.U32(cmap, p + 4);
            if (Be.U16(cmap, p) == 3 && Be.U16(cmap, p + 2) is 0 or 1 && off + 2 <= cmap.Length && Be.U16(cmap, off) == 4) { sub = off; break; }
        }
        var missing = new List<char>();
        if (sub < 0) return text.Distinct().ToList();
        int segs = Be.U16(cmap, sub + 6) / 2;
        int ends = sub + 14, starts = ends + segs * 2 + 2, deltas = starts + segs * 2, ranges = deltas + segs * 2;
        bool symbol = false;
        for (int i = 0; i < Be.U16(cmap, 2); i++) symbol |= Be.U16(cmap, 4 + i * 8) == 3 && Be.U16(cmap, 4 + i * 8 + 2) == 0;
        foreach (char ch in text.Distinct())
        {
            int c = symbol && ch < 0x100 ? 0xf000 + ch : ch;
            int glyph = 0;
            for (int s = 0; s < segs; s++)
            {
                if (Be.U16(cmap, ends + s * 2) < c) continue;
                int start = Be.U16(cmap, starts + s * 2);
                if (start > c) break;
                int delta = Be.S16(cmap, deltas + s * 2), ro = Be.U16(cmap, ranges + s * 2);
                if (ro == 0) glyph = (c + delta) & 0xffff;
                else
                {
                    int g = ranges + s * 2 + ro + (c - start) * 2;
                    glyph = g + 2 <= cmap.Length ? Be.U16(cmap, g) : 0;
                    if (glyph != 0) glyph = (glyph + delta) & 0xffff;
                }
                break;
            }
            if (glyph == 0) missing.Add(ch);
        }
        return missing;
    }
}
