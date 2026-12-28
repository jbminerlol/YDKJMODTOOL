using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace YDKJModTool.Core;

/// <summary>A decoded picture: ARGB pixels, 0 = transparent.</summary>
public sealed class Picture
{
    public int W, H;
    public uint[] Px;

    public Bitmap ToBitmap()
    {
        var bmp = new Bitmap(Math.Max(1, W), Math.Max(1, H), PixelFormat.Format32bppArgb);
        if (W == 0 || H == 0) return bmp;
        var bd = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var ints = new int[W * H];
        for (int i = 0; i < ints.Length; i++) ints[i] = (int)Px[i];
        for (int y = 0; y < H; y++) Marshal.Copy(ints, y * W, bd.Scan0 + y * bd.Stride, W);
        bmp.UnlockBits(bd);
        return bmp;
    }

    public static Picture FromBitmap(Bitmap src)
    {
        using var bmp = src.Clone(new Rectangle(0, 0, src.Width, src.Height), PixelFormat.Format32bppArgb);
        var p = new Picture { W = bmp.Width, H = bmp.Height, Px = new uint[bmp.Width * bmp.Height] };
        var bd = bmp.LockBits(new Rectangle(0, 0, p.W, p.H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var row = new int[p.W];
        for (int y = 0; y < p.H; y++)
        {
            Marshal.Copy(bd.Scan0 + y * bd.Stride, row, 0, p.W);
            for (int x = 0; x < p.W; x++) p.Px[y * p.W + x] = (uint)row[x];
        }
        bmp.UnlockBits(bd);
        return p;
    }

    /// <summary>Scaled (nearest neighbour) to another size, for a replacement of the wrong size.</summary>
    public Picture Resized(int w, int h)
    {
        var p = new Picture { W = w, H = h, Px = new uint[w * h] };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                p.Px[y * w + x] = Px[Math.Min(H - 1, y * H / h) * W + Math.Min(W - 1, x * W / w)];
        return p;
    }
}

/// <summary>Nearest palette colour (squared RGB distance), cached.</summary>
sealed class Quantizer
{
    readonly uint[] pal;
    readonly int first;
    readonly Dictionary<uint, byte> cache = new();
    public Quantizer(uint[] palette, int firstUsable = 0) { pal = palette; first = firstUsable; }

    public byte Index(uint argb)
    {
        argb |= 0xFF000000u;
        if (cache.TryGetValue(argb, out var hit)) return hit;
        int r = (int)(argb >> 16 & 255), g = (int)(argb >> 8 & 255), b = (int)(argb & 255);
        int best = first, bd = int.MaxValue;
        for (int i = first; i < pal.Length; i++)
        {
            int dr = r - (int)(pal[i] >> 16 & 255), dg = g - (int)(pal[i] >> 8 & 255), db = b - (int)(pal[i] & 255);
            int d = dr * dr * 3 + dg * dg * 4 + db * db * 2;
            if (d < bd) { bd = d; best = i; if (d == 0) break; }
        }
        cache[argb] = (byte)best;
        return (byte)best;
    }
}

/// <summary>'off4' animations (Sports and later): u32 offset of the image table, i16 version,
/// i16 block words, i16 frame count, frame blocks; at the table: i16 count, i16 opaque count,
/// count * (u32 offset, i16 width, i16 height). Each image is an LZ77 stream (three raw bytes, then a
/// flag byte per eight tokens, MSB first; 1 = u16le reference: low 12 bits distance (0 = end), high 4
/// bits length - 2, or 0 and a byte of length - 18) whose output runs across the rows as: skip count,
/// literal count (0 = another skip follows), literals. Images past the opaque count are font glyphs.</summary>
public sealed class Off4
{
    public sealed class Entry { public int W, H; public bool Glyph; public int Offset, Length; }

    public readonly byte[] Data;
    public readonly int TableOffset;
    public readonly List<Entry> Images = new();

    public Off4(byte[] d)
    {
        Data = d;
        TableOffset = (int)Be.U32(d, 0);
        int count = Be.S16(d, TableOffset), opaque = Be.S16(d, TableOffset + 2);
        for (int i = 0; i < count; i++)
        {
            int e = TableOffset + 4 + i * 8;
            Images.Add(new Entry { Offset = (int)Be.U32(d, e), W = Be.S16(d, e + 4), H = Be.S16(d, e + 6), Glyph = i >= opaque });
        }
        for (int i = 0; i < Images.Count; i++)
            Images[i].Length = (i + 1 < Images.Count ? Images[i + 1].Offset : d.Length) - Images[i].Offset;
    }

    public static bool Looks(byte[] d)
    {
        if (d.Length < 12) return false;
        uint t = Be.U32(d, 0);
        return t + 4 <= d.Length && Be.S16(d, 4) == 400;
    }

    public Picture Decode(int index, uint[] palette)
    {
        var e = Images[index];
        var p = new Picture { W = e.W, H = e.H, Px = new uint[Math.Max(0, e.W * e.H)] };
        if (e.W <= 0 || e.H <= 0) return p;
        var s = Unlz(Data, e.Offset, e.Offset + e.Length);
        int q = 0, px = 0, total = p.Px.Length;
        while (px < total && q < s.Count)
        {
            int n;
            do
            {
                px += s[q++];
                if (q >= s.Count) return p;
                n = s[q++];
            } while (n == 0);
            for (int k = 0; k < n && q < s.Count; k++, px++)
            {
                byte v = s[q++];
                if (px >= total) continue;
                p.Px[px] = e.Glyph ? (v > 10 ? (uint)Math.Min(255, (v - 10) * 51) << 24 : (uint)Math.Min(255, v * 51) << 24 | 0xFFFFFFu)
                                   : palette[v] | 0xFF000000u;
            }
        }
        return p;
    }

    static List<byte> Unlz(byte[] b, int start, int end)
    {
        var s = new List<byte>();
        for (int i = 0; i < 3 && start + i < end; i++) s.Add(b[start + i]);
        int p = start + 4, flags = start + 3 < end ? b[start + 3] : 0, bit = 0;
        for (;;)
        {
            if (bit == 8)
            {
                if (p >= end) break;
                flags = b[p++];
                bit = 0;
            }
            bool r = (flags & (0x80 >> bit++)) != 0;
            if (!r)
            {
                if (p >= end) break;
                s.Add(b[p++]);
                continue;
            }
            if (p + 2 > end) break;
            int v = b[p] | b[p + 1] << 8, dist = v & 0xfff, len = v >> 12;
            if (dist == 0) break;
            if (len != 0) { len += 2; p += 2; }
            else { if (p + 3 > end) break; len = b[p + 2] + 18; p += 3; }
            if (dist > s.Count) break;
            int from = s.Count - dist;
            for (int k = 0; k < len; k++) s.Add(s[from + k]);
        }
        return s;
    }

    /// <summary>The run stream for a picture (alpha &lt; 128 = transparent), LZ77-packed. It must
    /// account for every pixel, trailing transparent ones too: the exes draw row by row until the
    /// picture is full and would read on past the stream's end (Sports 0x41025c).</summary>
    public static byte[] Encode(Picture pic, uint[] palette)
    {
        var q = new Quantizer(palette);
        var s = new List<byte>();
        int total = pic.W * pic.H, px = 0;
        while (px < total)
        {
            int skip = 0;
            while (px < total && pic.Px[px] >> 24 < 128) { skip++; px++; }
            while (skip > 255) { s.Add(255); s.Add(0); skip -= 255; }
            s.Add((byte)skip);
            if (px >= total) break;  // like the originals: a last skip has no count after it
            int n = 0;
            while (px + n < total && n < 255 && pic.Px[px + n] >> 24 >= 128) n++;
            s.Add((byte)n);
            for (int k = 0; k < n; k++) s.Add(q.Index(pic.Px[px + k]));
            px += n;
        }
        // The exes unpack into a 6,008-byte buffer and only refill it between rows; where a chunk
        // ends depends on the packing, so a stream that would run a row dry is packed another way.
        byte[] packed = null;
        foreach (int longest in new[] { 273, 250, 200, 151, 97, 64, 33, 17, 11, 7, 5 })
            if (CheckStream(packed = Lz(s, longest), 0, int.MaxValue, pic.W, pic.H, true) == null) break;
        return packed;
    }

    /// <summary>Why the exe would draw this image wrong or crash on it (null: it's fine).</summary>
    public string Check(int index)
    {
        var e = Images[index];
        return e.W <= 0 || e.H <= 0 ? null : CheckStream(Data, e.Offset, e.Offset + e.Length, e.W, e.H);
    }

    /// <summary>Unpacks and walks a stream the way the exes do (Sports 0x410074 unpack, 0x413b68
    /// refill, 0x4148ac draw; the later games have the same code). "strict" also turns down what a
    /// few of the games' own pictures get away with: a row that runs just past what's unpacked, and
    /// unpacking far past the buffer (they go up to about 2,000 bytes).</summary>
    static string CheckStream(byte[] b, int start, int end, int w, int h, bool strict = false)
    {
        end = Math.Min(end, b.Length);
        if (start + 4 > end) return "the picture's data is missing";
        var s = new List<byte>(b.Skip(start).Take(3));
        var starts = new List<int>();  // where groups of eight tokens end: a chunk stops at one of these
        int p = start + 4, flags = b[start + 3], bit = 0;
        for (;;)
        {
            if (bit == 8)
            {
                starts.Add(s.Count);
                if (p >= end) return "the picture's data has no end mark";
                flags = b[p++];
                bit = 0;
            }
            bool r = (flags & (0x80 >> bit++)) != 0;
            if (p + (r ? 2 : 1) > end) return "the picture's data has no end mark";
            if (!r) { s.Add(b[p++]); continue; }
            int v = b[p] | b[p + 1] << 8, dist = v & 0xfff, len = v >> 12;
            if (dist == 0) break;
            if (dist > s.Count) return "a repeat reaches before the picture's start";
            if (len != 0) { len += 2; p += 2; }
            else
            {
                if (p + 3 > end) return "the picture's data has no end mark";
                // 18 or more bytes are copied four at a time (rep movsd): from closer than four
                // back that repeats bytes not written yet.
                if (dist < 4) return "a long repeat from less than four bytes back, which the game copies wrong";
                len = b[p + 2] + 18;
                p += 3;
            }
            for (int k = 0; k < len; k++) s.Add(s[s.Count - dist]);
        }
        // Draw: rows of skips and runs; the buffer is refilled only before a row.
        int Chunk(int limit) { int i = starts.BinarySearch(limit); if (i < 0) i = ~i; return i < starts.Count ? starts[i] : s.Count; }
        int have = Chunk(6008), low = have - w, q = 0, left = 0, over = have - 6008;
        bool skipping = false;
        for (int y = 0; y < h; y++)
        {
            if (q > low && have < s.Count) { int from = have - 0x1000; have = Chunk(from + 6008); low = have - 2 * w; over = Math.Max(over, have - from - 6008); }
            int row = w;
            for (;;)
            {
                if (left == 0)
                {
                    // A skip then a count, a count then a skip; zeros just move on to the other.
                    if (row == 0) break;
                    if (q >= s.Count) return $"the picture's data ends at row {y} of {h}: the game reads on past it";
                    if (strict && q >= have) return $"row {y} needs more data than the game keeps ready";
                    skipping = !skipping;
                    left = s[q++];
                    continue;
                }
                int n = Math.Min(left, row);
                if (!skipping) { if (strict && q + n > have) return $"row {y} needs more data than the game keeps ready"; q += n; if (q > s.Count) return $"the picture's data ends at row {y} of {h}: the game reads on past it"; }
                left -= n;
                row -= n;
                if (row == 0) break;
            }
        }
        return strict && over > 600 ? $"unpacking it writes {over} bytes past the game's buffer" : null;
    }

    static byte[] Lz(List<byte> s, int longest)
    {
        var o = new List<byte>();
        int i = 0;
        for (; i < 3; i++) o.Add(i < s.Count ? s[i] : (byte)0);
        var heads = new Dictionary<int, List<int>>();
        void Index(int at)
        {
            if (at + 3 > s.Count) return;
            int key = s[at] | s[at + 1] << 8 | s[at + 2] << 16;
            if (!heads.TryGetValue(key, out var l)) heads[key] = l = new List<int>();
            l.Add(at);
        }
        for (int k = 0; k < Math.Min(3, s.Count); k++) Index(k);
        int flagPos = -1, bit = 8;
        void Token(bool reference)
        {
            if (bit == 8) { flagPos = o.Count; o.Add(0); bit = 0; }
            if (reference) o[flagPos] |= (byte)(0x80 >> bit);
            bit++;
        }
        while (i < s.Count)
        {
            int bestLen = 0, bestDist = 0;
            if (i + 3 <= s.Count && heads.TryGetValue(s[i] | s[i + 1] << 8 | s[i + 2] << 16, out var cands))
            {
                for (int c = cands.Count - 1, tries = 64; c >= 0 && tries > 0; c--, tries--)
                {
                    int at = cands[c], dist = i - at;
                    if (dist > 0xfff) break;
                    int len = 0;
                    int most = dist < 4 ? Math.Min(17, longest) : longest;
                    while (i + len < s.Count && len < most && s[at + len] == s[i + len]) len++;
                    if (len > bestLen) { bestLen = len; bestDist = dist; if (len == longest) break; }
                }
            }
            if (bestLen >= 3)
            {
                Token(true);
                if (bestLen <= 17) { int v = bestDist | (bestLen - 2) << 12; o.Add((byte)v); o.Add((byte)(v >> 8)); }
                else { o.Add((byte)bestDist); o.Add((byte)(bestDist >> 8)); o.Add((byte)(bestLen - 18)); }
                for (int k = 0; k < bestLen; k++) Index(i + k);
                i += bestLen;
            }
            else
            {
                Token(false);
                o.Add(s[i]);
                Index(i);
                i++;
            }
        }
        Token(true);  // the end: a reference with distance 0
        o.Add(0);
        o.Add(0);
        return o.ToArray();
    }

    /// <summary>Re-packs every image the exe can't draw, from the picture this tool meant to write.
    /// Null when there is nothing to repair.</summary>
    public byte[] Repair(uint[] palette)
    {
        byte[] d = null;
        for (int i = 0; i < Images.Count; i++)
            if (!Images[i].Glyph && Check(i) != null)
                d = new Off4(d ?? Data).Replace(i, Encode(new Off4(d ?? Data).Decode(i, palette), palette));
        return d;
    }

    /// <summary>The resource with one image replaced (same size).</summary>
    public byte[] Replace(int index, byte[] encoded)
    {
        var o = new List<byte>(Data.AsSpan(0, Images[0].Offset).ToArray());
        int delta = 0;
        for (int i = 0; i < Images.Count; i++)
        {
            var e = Images[i];
            var bytes = i == index ? encoded : Data.AsSpan(e.Offset, e.Length).ToArray();
            int at = o.Count;
            o.AddRange(bytes);
            var arr = o;
            uint off = (uint)at;
            int t = TableOffset + 4 + i * 8;
            arr[t] = (byte)(off >> 24); arr[t + 1] = (byte)(off >> 16); arr[t + 2] = (byte)(off >> 8); arr[t + 3] = (byte)off;
            delta += bytes.Length - e.Length;
        }
        return o.ToArray();
    }
}

/// <summary>Vol 1's 'RLEP' art strips: chunks of tag, info, last, length (incl. 16-byte header), body.
/// CTAB = colour table (info = count &lt;&lt; 8 | id; count * (flags, r, g, b)); IHDR = frame header (info =
/// frame; body u32 kind, i16 top, left, bottom, right); CSTM/BSTM = a frame's run-length rows (info =
/// variant &lt;&lt; 24 | ctab &lt;&lt; 16 | frame). Row opcodes: low nibble op, high nibble n: 0 end (n=0 image,
/// n=1 row, n=3 repeat an earlier row u16), 1 skip n|byte, 2 run colour[n] x byte, 3/4/5 one/two/three
/// of colour[n], 6 run colour[byte] x n|byte, 7 literals (n=0 nibbles, n=1 bytes) x byte, 8 nibble
/// pair x n|byte, 9 byte pair x n|byte.</summary>
public sealed class Rlep
{
    public sealed class Chunk { public string Tag; public uint Info; public byte[] Body; }
    public sealed class Frame { public int Index, Left, Top, W, H, Ctab; public Chunk Data; }

    public readonly List<Chunk> Chunks = new();
    public readonly Dictionary<int, uint[]> Ctabs = new();
    public readonly List<Frame> Frames = new();

    public Rlep(byte[] b)
    {
        int p = 0;
        while (p + 16 <= b.Length)
        {
            uint info = Be.U32(b, p + 4), last = Be.U32(b, p + 8), len = Be.U32(b, p + 12);
            if (len < 16 || p + len > b.Length) break;
            Chunks.Add(new Chunk { Tag = System.Text.Encoding.Latin1.GetString(b, p, 4), Info = info, Body = b.AsSpan(p + 16, (int)len - 16).ToArray() });
            if (last != 0) break;
            p += (int)len;
        }
        var hdrs = new Dictionary<int, (int top, int left, int bottom, int right)>();
        foreach (var c in Chunks)
        {
            if (c.Tag == "CTAB")
            {
                int cnt = (int)(c.Info >> 8 & 0xff);
                var t = new uint[Math.Max(cnt, 1)];
                for (int i = 0; i < cnt && i * 4 + 4 <= c.Body.Length; i++)
                    t[i] = 0xFF000000u | (uint)c.Body[i * 4 + 1] << 16 | (uint)c.Body[i * 4 + 2] << 8 | c.Body[i * 4 + 3];
                Ctabs[(int)(c.Info & 0xff)] = t;
            }
            else if (c.Tag == "IHDR" && c.Body.Length >= 12)
                hdrs[(int)(c.Info & 0xffff)] = (Be.S16(c.Body, 4), Be.S16(c.Body, 6), Be.S16(c.Body, 8), Be.S16(c.Body, 10));
        }
        foreach (var c in Chunks)
        {
            if (c.Tag != "CSTM" && c.Tag != "BSTM") continue;
            int idx = (int)(c.Info & 0xffff);
            if (!hdrs.TryGetValue(idx, out var h)) continue;
            Frames.Add(new Frame { Index = idx, Left = h.left, Top = h.top, W = Math.Max(0, h.right - h.left), H = Math.Max(0, h.bottom - h.top), Ctab = (int)(c.Info >> 16 & 0xff), Data = c });
        }
    }

    public static bool Looks(byte[] d) => d.Length >= 16 && (d.AsSpan(0, 4).SequenceEqual("CTAB"u8) || d.AsSpan(0, 4).SequenceEqual("IHDR"u8) || d.AsSpan(0, 4).SequenceEqual("CSTM"u8));

    /// <summary>The frame as the game draws it (Vol 1's row decoder 0x4415b4, quirks and all).</summary>
    public Picture Decode(Frame f) => Run(f, true, out _);

    /// <summary>Why the game would draw this frame wrong or crash on it (null: it's fine).</summary>
    public string Check(Frame f)
    {
        Run(f, true, out var problem);
        return problem;
    }

    /// <summary>Decodes a frame. As the exe: a literal run (op 7) always writes a pair before it
    /// counts, so a count of 1 draws two pixels (and, for byte literals, reads two bytes) and 0
    /// draws 256: the rest of the strip is then read out of step. Otherwise the counts are taken as
    /// written (how this tool's first encoder meant them; used to repair its pictures).</summary>
    Picture Run(Frame f, bool asExe, out string problem)
    {
        problem = null;
        string first = null;
        var pal = Ctabs.TryGetValue(f.Ctab, out var t) ? t : new uint[1];
        var p = new Picture { W = f.W, H = f.H, Px = new uint[f.W * f.H] };
        var body = f.Data.Body;
        var rows = new List<uint[]>();
        var row = new uint[f.W];
        int x = 0, y = 0, q = 0;
        uint Col(int i) => i < pal.Length ? pal[i] : 0xFFFF00FFu;
        void Put(uint c, int n)
        {
            for (; n > 0; n--, x++)
            {
                if (x >= 0 && x < f.W) row[x] = c;
                else first ??= $"row {y} runs past the picture's width ({f.W})";
            }
        }
        int B()
        {
            if (q < body.Length) return body[q++];
            first ??= "the picture's data ends too soon";
            q++;
            return 0;
        }
        // Op 7 as the exe runs it: pairs first, then the count (a byte) checked.
        void Literals(int count, bool bytes)
        {
            if (!asExe)
            {
                if (bytes) for (int i = 0; i < count; i++) Put(Col(B()), 1);
                else for (int i = 0; i < count; i += 2) { int v = B(); Put(Col(v >> 4), 1); if (i + 1 < count) Put(Col(v & 0xf), 1); }
                return;
            }
            if (count < 2) first ??= $"row {y} has a literal run of {count} (the game reads it as {(count == 0 ? 256 : 2)})";
            int c = (count - 1) & 0xff;
            while (true)
            {
                if (bytes) { Put(Col(B()), 1); Put(Col(B()), 1); }
                else { int v = B(); Put(Col(v >> 4), 1); Put(Col(v & 0xf), 1); }
                if (c > 2) { c -= 2; continue; }
                if (c == 2) Put(Col(bytes ? B() : B() >> 4), 1);
                break;
            }
        }
        void EndRow()
        {
            if (y < f.H) Array.Copy(row, 0, p.Px, y * f.W, f.W);
            rows.Add(row);
            row = new uint[f.W];
            y++;
            x = 0;
        }
        while (q < body.Length && first == null)
        {
            int b = body[q++], op = b & 0xf, n = b >> 4;
            switch (op)
            {
                case 0:
                    if (n == 0) { problem = first; return p; }
                    if (n == 3) { int src = B() << 8; src |= B(); if (src < rows.Count) row = (uint[])rows[src].Clone(); }
                    EndRow();
                    break;
                case 1: x += n != 0 ? n : B(); break;
                case 2: Put(Col(n), B()); break;
                case 3: case 4: case 5: Put(Col(n), op - 2); break;
                case 6: { int c = B(); Put(Col(c), n != 0 ? n : B()); break; }
                case 7: { int cnt = B(); Literals(cnt, asExe ? n == 1 : n != 0); break; }
                case 8: { int cnt = n != 0 ? n : B(); int v = B(); for (int i = 0; i < cnt; i++) Put(Col((i & 1) != 0 ? v & 0xf : v >> 4), 1); break; }
                case 9: { int cnt = n != 0 ? n : B(); int a = B(), c = B(); for (int i = 0; i < cnt; i++) Put(Col((i & 1) != 0 ? c : a), 1); break; }
                default: first ??= $"unknown drawing code {b:x2} in row {y}"; break;
            }
        }
        problem = first ?? (q >= body.Length ? "the picture's data has no end mark" : null);
        return p;
    }

    /// <summary>Re-encodes every frame the game would draw wrong (or crash on), from the picture this
    /// tool meant to write. Returns how many it fixed.</summary>
    public int Repair()
    {
        int n = 0;
        foreach (var f in Frames)
            if (Check(f) != null)
            {
                var pic = Run(f, false, out var old);
                if (old != null) continue;  // not something this tool wrote: leave it
                ReplaceFrame(f, pic);
                n++;
            }
        return n;
    }

    /// <summary>Re-encodes a frame from a picture of its size (colours from the frame's own table):
    /// skips, runs of one colour (op 6), and byte literals (op 7) of at least two pixels, since the
    /// game's decoder can't take a literal of one (see Run).</summary>
    public void ReplaceFrame(Frame f, Picture pic) =>
        f.Data.Body = EncodeRows(pic, Ctabs.TryGetValue(f.Ctab, out var t) ? t : new uint[] { 0xFF000000u });

    public static byte[] EncodeRows(Picture pic, uint[] pal)
    {
        var q = new Quantizer(pal);
        var o = new List<byte>();
        for (int y = 0; y < pic.H; y++)
        {
            bool Opaque(int x) => pic.Px[y * pic.W + x] >> 24 >= 128;
            var idx = new int[pic.W];
            for (int x = 0; x < pic.W; x++) idx[x] = Opaque(x) ? q.Index(pic.Px[y * pic.W + x]) : -1;
            int RunAt(int x) { int r = 1; while (x + r < pic.W && r < 255 && idx[x + r] == idx[x]) r++; return r; }
            int at = 0;
            while (at < pic.W)
            {
                int skip = 0;
                while (at + skip < pic.W && idx[at + skip] < 0) skip++;
                if (at + skip >= pic.W) break;  // the rest of the row is transparent
                while (skip > 0)
                {
                    int k = Math.Min(skip, 255);
                    if (k < 16) o.Add((byte)(k << 4 | 1));
                    else { o.Add(1); o.Add((byte)k); }
                    skip -= k;
                    at += k;
                }
                // Opaque pixels up to the next transparent one.
                int end = at;
                while (end < pic.W && idx[end] >= 0) end++;
                while (at < end)
                {
                    int run = Math.Min(RunAt(at), end - at);
                    if (run >= 3 || end - at == 1)
                    {
                        // A run of one colour (also a lone pixel): op 6, colour byte, count.
                        if (run < 16) { o.Add((byte)(run << 4 | 6)); o.Add((byte)idx[at]); }
                        else { o.Add(6); o.Add((byte)idx[at]); o.Add((byte)run); }
                        at += run;
                        continue;
                    }
                    // Literals until a run of three or more starts, never fewer than two.
                    int lit = 0;
                    while (at + lit < end && lit < 254 && (lit < 2 || Math.Min(RunAt(at + lit), end - at - lit) < 3)) lit++;
                    if (end - at - lit == 1 && lit < 254) lit++;  // don't leave a lone pixel behind
                    if (lit < 2) lit = Math.Min(2, end - at);
                    o.Add(0x17);
                    o.Add((byte)lit);
                    for (int k = 0; k < lit; k++) o.Add((byte)idx[at + k]);
                    at += lit;
                }
            }
            o.Add(0x10);
        }
        o.Add(0x00);
        return o.ToArray();
    }

    /// <summary>A new strip: its frames' rows, one colour table (at most 255 colours) and their sizes,
    /// in the originals' order.</summary>
    public static byte[] Build(Chunk[] rows, List<(int w, int h)> sizes, uint[] pal)
    {
        var o = new List<byte>(rows.Sum(r => r.Body.Length + 16) + sizes.Count * 28 + pal.Length * 4 + 64);
        void Put(string tag, uint info, byte[] body, bool last = false)
        {
            o.AddRange(System.Text.Encoding.Latin1.GetBytes(tag));
            Be.Put32(o, info);
            Be.Put32(o, last ? 1u : 0u);
            Be.Put32(o, (uint)(body.Length + 16));
            o.AddRange(body);
        }
        Put("RLID", 0, new byte[] { 0, 0, 0, 2, 0, 0, 0, 0, 0, 3, 0x12, 0x0e, 0, 0, 0, 0 });
        foreach (var r in rows) Put(r.Tag, r.Info, r.Body);
        Put("CTAB", (uint)pal.Length << 8 | 1, pal.SelectMany(c => new byte[] { 0, (byte)(c >> 16), (byte)(c >> 8), (byte)c }).ToArray());
        for (int i = 0; i < sizes.Count; i++)
        {
            var b = new List<byte>();
            Be.Put32(b, 2);
            Be.Put16(b, 0); Be.Put16(b, 0); Be.Put16(b, sizes[i].h); Be.Put16(b, sizes[i].w);
            Put("IHDR", (uint)i, b.ToArray(), i == sizes.Count - 1);
        }
        return o.ToArray();
    }

    public byte[] ToBytes()
    {
        var o = new List<byte>();
        for (int i = 0; i < Chunks.Count; i++)
        {
            var c = Chunks[i];
            o.AddRange(System.Text.Encoding.Latin1.GetBytes(c.Tag));
            Be.Put32(o, c.Info);
            Be.Put32(o, i == Chunks.Count - 1 ? 1u : 0u);
            Be.Put32(o, (uint)(c.Body.Length + 16));
            o.AddRange(c.Body);
        }
        return o.ToArray();
    }
}
