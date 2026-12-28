using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace YDKJModTool.Core;

/// <summary>The big number animations of the "question N" segues as whole 640 x 480 pictures: put
/// together from their pieces for export, and made anew from a video or from pictures.
/// An animation is a table of frames (1-based, 15 a second), each a rectangle and a list of images to
/// draw: 'off4' (Sports and later: u32 image table offset, i16 400, i16 words per block, i16 frames,
/// u16 block number per frame, blocks of six i16, then i16 images, i16 opaque images, per image u32
/// offset, i16 width, i16 height, then the images) holds its images itself; Vol 1's 'off3' (i16 300,
/// words, i16 strips, strips of kind/'RLEP' id/first/last image, then frames and blocks alike) takes
/// them from strips. A frame's block is 0 (or another block to share its images), left, top, right,
/// bottom, images; an image's is flags (3: mirrored; 0x1c, 0x20: not an image), its rectangle within
/// the frame, and its number.</summary>
public static class SegueMovie
{
    public const int W = 640, H = 480;
    public const double StepMs = 66;     // the exes' usual beat (100000 / 1500)
    public const int MaxSeconds = 30;

    /// <summary>An animation of the game that a video or pictures can take the place of, with the sound
    /// that starts along with it.</summary>
    public sealed class Slot
    {
        public string Label, File = "QNumbers.srf";
        public int AnimId, SndId;
        public string SndType = "snd ";
        public double Step = StepMs;
        public bool OnlyLine;      // the sound is a random line of a group: a video's becomes the only one
        public string[] Quiet = Array.Empty<string>();  // groups that would sound over a video
        public bool Pause;         // the game holds the first frame until the sound starts
        public int Start = 1;      // its first frame
        public bool Appended;      // Vol 1's opening: see IntroMovies
        public override string ToString() => Label;
        public static Slot Of(SegueTakes.Take t) => new() { Label = t.ToString(), AnimId = t.AnimId, SndId = t.SndId };

        public SrfArchive.Resource Anim(SrfArchive a) => a.Resources.FirstOrDefault(r => (int)r.Id == AnimId && (r.Type == "off4" || r.Type == "off3"));
        public SrfArchive.Resource Sound(SrfArchive a) => a.Find(SndType, (uint)SndId) ?? (OnlyLine ? a.OfType(SndType).FirstOrDefault() : null);
    }

    // ------------------------------------------------------------------ whole pictures out

    sealed class Block { public int Left, Top, Right, Bottom; public List<(int l, int t, int cast, int flags)> Items = new(); }

    static List<Block> Frames(byte[] d, bool off4, out List<(int id, int low, int high)> strips)
    {
        strips = new();
        int p = off4 ? 4 : 0, words = Be.S16(d, p + 2);
        p += 4;
        if (!off4)
        {
            int ns = Be.S16(d, p);
            p += 2;
            for (int i = 0; i < ns; i++, p += 8)
                if (Be.S16(d, p) == 1) strips.Add((Be.S16(d, p + 2), Be.S16(d, p + 4), Be.S16(d, p + 6)));
        }
        int nf = Be.S16(d, p), table = p + 2, blocks = table + nf * 2;
        var l = new List<Block>();
        for (int f = 0; f < nf; f++)
        {
            int n = Be.U16(d, table + f * 2), at = blocks + (n - 1) * words * 2;
            if (n == 0 || at + 12 > d.Length) { l.Add(null); continue; }
            var b = new Block { Left = Be.S16(d, at + 2), Top = Be.S16(d, at + 4), Right = Be.S16(d, at + 6), Bottom = Be.S16(d, at + 8) };
            int first = (Be.U16(d, at) != 0 ? Be.U16(d, at) : n) + 1, count = Be.S16(d, at + 10);
            for (int i = 0; i < count; i++)
            {
                int q = blocks + (first + i - 1) * words * 2;
                if (q + 12 > d.Length) break;
                b.Items.Add((Be.S16(d, q + 2), Be.S16(d, q + 4), Be.S16(d, q + 10), Be.U16(d, q) & 0xff));
            }
            l.Add(b);
        }
        return l;
    }

    /// <summary>Every frame of an animation put together as the game shows it (transparent where it
    /// draws nothing), from "start" on: the game plays up to the next empty frame.</summary>
    public static IEnumerable<Picture> Assemble(SrfArchive a, SrfArchive.Resource anim, uint[] palette, int start = 1)
    {
        bool off4 = anim.Type == "off4";
        var frames = Frames(anim.Data, off4, out var strips);
        var pics = off4 ? new Off4(anim.Data) : null;
        var rleps = strips.Select(s => a.Get("RLEP", unchecked((uint)s.id)) is { } r ? new Rlep(r) : null).ToList();
        var cache = new Dictionary<int, Picture>();
        Picture Image(int cast)
        {
            if (cache.TryGetValue(cast, out var hit)) return hit;
            Picture p = null;
            if (off4) { if (cast >= 1 && cast <= pics.Images.Count) p = pics.Decode(cast - 1, palette); }
            else
                for (int i = 0; i < strips.Count; i++)
                    if (cast >= strips[i].low && cast <= strips[i].high && rleps[i]?.Frames.FirstOrDefault(f => f.Index == cast - strips[i].low) is { } fr) { p = rleps[i].Decode(fr); break; }
            if (cache.Count > 40) cache.Clear();  // a video has a big one per frame
            return cache[cast] = p;
        }
        foreach (var f in frames.Skip(start - 1).TakeWhile(f => f != null))
        {
            var o = new Picture { W = W, H = H, Px = new uint[W * H] };
            if (f != null)
                foreach (var (l, t, cast, flags) in f.Items)
                {
                    if ((flags & 0x3c) != 0 || Image(cast) is not { } img) continue;
                    for (int y = 0; y < img.H; y++)
                        for (int x = 0; x < img.W; x++)
                        {
                            uint c = img.Px[((flags & 2) != 0 ? img.H - 1 - y : y) * img.W + ((flags & 1) != 0 ? img.W - 1 - x : x)];
                            int ox = f.Left + l + x, oy = f.Top + t + y;
                            if (c != 0 && ox >= 0 && ox < W && oy >= 0 && oy < H) o.Px[oy * W + ox] = c;
                        }
                }
            yield return o;
        }
    }

    public static int FrameCount(SrfArchive.Resource anim, int start = 1)
    {
        int at = anim.Type == "off4" ? 8 : 6 + 8 * Be.S16(anim.Data, 4), all = Be.S16(anim.Data, at), n = 0;
        while (start + n <= all && Be.U16(anim.Data, at + (start + n) * 2) != 0) n++;
        return n;
    }

    /// <summary>All frames as one picture, left to right and top to bottom, full size (so it can be
    /// edited and put back) unless that would be too big a picture; then smaller cells.</summary>
    public static Bitmap Sheet(IEnumerable<Picture> frames, int count)
    {
        int cols = (int)Math.Ceiling(Math.Sqrt(count)), rows = (count + cols - 1) / cols, div = 1;
        while ((long)cols * (W / div) * rows * (H / div) > 45_000_000) div *= 2;
        var sheet = new Bitmap(cols * (W / div), rows * (H / div), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.InterpolationMode = div == 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
        int i = 0;
        foreach (var f in frames)
        {
            using var bm = f.ToBitmap();
            g.DrawImage(bm, new Rectangle(i % cols * (W / div), i / cols * (H / div), W / div, H / div));
            i++;
        }
        return sheet;
    }

    // ------------------------------------------------------------------ video or pictures in

    /// <summary>A frame in the game's colours: palette numbers, and which pixels are see-through.</summary>
    sealed class Frame { public int X, Y, W, H, Beats; public byte[] Px; public bool[] Clear; }

    // Nearest palette colour for every 15-bit colour.
    static byte[] Nearest(uint[] pal)
    {
        var lut = new byte[32768];
        Parallel.For(0, 32, r =>
        {
            for (int g = 0; g < 32; g++)
                for (int b = 0; b < 32; b++)
                {
                    int R = r * 255 / 31, G = g * 255 / 31, B = b * 255 / 31, best = 0, bd = int.MaxValue;
                    for (int i = 0; i < pal.Length; i++)
                    {
                        int dr = R - (int)(pal[i] >> 16 & 255), dg = G - (int)(pal[i] >> 8 & 255), db = B - (int)(pal[i] & 255), d = dr * dr * 3 + dg * dg * 4 + db * db * 2;
                        if (d < bd) { bd = d; best = i; }
                    }
                    lut[r << 10 | g << 5 | b] = (byte)best;
                }
        });
        return lut;
    }

    static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

    /// <summary>A picture scaled to fit the screen (its shape kept) and matched to the palette, with a
    /// fine fixed pattern so shades between the palette's few colours still read.</summary>
    static Frame Fit(Picture p, byte[] lut, int beats, double size = 1)
    {
        double k = Math.Min((double)W / p.W, (double)H / p.H) * size;
        int w = Math.Max(1, (int)Math.Round(p.W * k)), h = Math.Max(1, (int)Math.Round(p.H * k));
        var f = new Frame { X = (W - w) / 2, Y = (H - h) / 2, W = w, H = h, Beats = beats, Px = new byte[w * h] };
        bool same = w == p.W && h == p.H;
        for (int y = 0; y < h; y++)
        {
            double sy = Math.Max(0, (y + 0.5) / k - 0.5);
            int y0 = Math.Min(p.H - 1, (int)sy), y1 = Math.Min(p.H - 1, y0 + 1), fy = same ? 0 : (int)((sy - y0) * 256);
            for (int x = 0; x < w; x++)
            {
                double sx = Math.Max(0, (x + 0.5) / k - 0.5);
                int x0 = same ? x : Math.Min(p.W - 1, (int)sx), x1 = Math.Min(p.W - 1, x0 + 1), fx = same ? 0 : (int)((sx - x0) * 256);
                uint a = p.Px[(same ? y : y0) * p.W + x0], b = p.Px[y0 * p.W + x1], c = p.Px[y1 * p.W + x0], d = p.Px[y1 * p.W + x1];
                if (a >> 24 < 128) { (f.Clear ??= new bool[w * h])[y * w + x] = true; continue; }
                int Ch(int s) => same ? (int)(a >> s & 255)
                    : (((int)(a >> s & 255) * (256 - fx) + (int)(b >> s & 255) * fx) * (256 - fy) + ((int)(c >> s & 255) * (256 - fx) + (int)(d >> s & 255) * fx) * fy) >> 16;
                int n = (Bayer[(y & 3) * 4 + (x & 3)] * 2 - 15) * 3 / 2;
                int R = Math.Clamp(Ch(16) + n, 0, 255), G = Math.Clamp(Ch(8) + n, 0, 255), B = Math.Clamp(Ch(0) + n, 0, 255);
                f.Px[y * w + x] = lut[R >> 3 << 10 | G >> 3 << 5 | B >> 3];
            }
        }
        return f;
    }

    static Picture Unfit(Frame f, uint[] pal)
    {
        var p = new Picture { W = f.W, H = f.H, Px = new uint[f.W * f.H] };
        for (int i = 0; i < p.Px.Length; i++) p.Px[i] = f.Clear != null && f.Clear[i] ? 0 : pal[f.Px[i]] | 0xFF000000u;
        return p;
    }

    static readonly HashSet<string> PictureTypes = new(StringComparer.OrdinalIgnoreCase) { ".png", ".bmp", ".gif", ".jpg", ".jpeg" };
    public static bool IsPicture(string path) => PictureTypes.Contains(Path.GetExtension(path));

    /// <summary>Makes a slot's animation (and, from a video, its sound) from a video, or from
    /// one or more pictures: one per frame in name order, or one sheet of 640 x 480 cells as exported.
    /// Returns what was made, for the user.</summary>
    public static string Import(uint[] gamePalette, SrfArchive a, Slot slot, IReadOnlyList<string> paths, bool normalize, Action<string> progress = null)
    {
        double step = slot.Step;
        int maxFrames = (int)(MaxSeconds * 1000 / step);
        // Vol 1's art carries its colours along; its screen has the same palette as Sports.
        bool strips = gamePalette == null;
        var pal = strips ? Palettes.Sports[..255] : gamePalette;
        var lut = Nearest(pal);
        var frames = new List<Frame>();
        void Add(Frame f)
        {
            var last = frames.Count > 0 ? frames[^1] : null;
            if (last != null && last.W == f.W && last.H == f.H && last.Px.AsSpan().SequenceEqual(f.Px) && (last.Clear ?? Array.Empty<bool>()).AsSpan().SequenceEqual(f.Clear ?? Array.Empty<bool>())) last.Beats += f.Beats;
            else frames.Add(f);
        }

        bool video = !paths.All(IsPicture), cut = false;
        string soundNote;
        if (video)
        {
            if (paths.Count != 1) throw new InvalidOperationException("Pick one video, or any number of pictures.");
            // A long video is shown a little smaller, so that its pictures stay a size these games (and
            // small PCs) can take: about 90 MB of pixels, or 40 in Vol 1, whose strips don't pack.
            progress?.Invoke("Reading the video...");
            VideoFile.Read(paths[0], step, maxFrames, null, out int count);
            double size = Math.Min(1, Math.Sqrt((strips ? 40e6 : 90e6) / ((double)W * H * count)));
            int n = 0;
            cut = VideoFile.Read(paths[0], step, maxFrames, (p, beats) =>
            {
                Add(Fit(p, lut, beats, size));
                n += beats;
                if (n % 15 < beats) progress?.Invoke($"Reading the video: {n * step / 1000:0} seconds...");
            }, out _);
            double seconds = frames.Sum(f => f.Beats) * step / 1000;
            var like = (slot.Sound(a) ?? a.OfType(slot.SndType).First()).Data;
            byte[] track;
            try
            {
                track = Snd.FromFile(paths[0], normalize, like, cut ? seconds : double.MaxValue);
                soundNote = " with its sound";
            }
            catch (InvalidDataException)
            {
                track = Snd.EncodeIma4(new short[(int)(seconds * Snd.Rate)]);
                soundNote = " (it has no sound Windows can read, so it's silent)";
            }
            if (slot.OnlyLine) a.Resources.RemoveAll(r => r.Type == slot.SndType && r.Id != (uint)slot.SndId);
            a.Set(slot.SndType, (uint)slot.SndId, track);
            foreach (var type in slot.Quiet)
                foreach (var r in a.OfType(type).ToList()) a.Set(type, r.Id, Snd.EncodeIma4(new short[Snd.Rate / 10]));
        }
        else
        {
            foreach (var path in paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                Picture p;
                using (var bm = new Bitmap(path)) p = Picture.FromBitmap(bm);
                if (p.W % W == 0 && p.H % H == 0 && p.W * p.H > W * H)
                {
                    // A sheet: its cells, without the empty ones at the end.
                    var cells = new List<Picture>();
                    for (int cy = 0; cy < p.H; cy += H)
                        for (int cx = 0; cx < p.W; cx += W)
                        {
                            var c = new Picture { W = W, H = H, Px = new uint[W * H] };
                            for (int y = 0; y < H; y++) Array.Copy(p.Px, (cy + y) * p.W + cx, c.Px, y * W, W);
                            cells.Add(c);
                        }
                    while (cells.Count > 1 && cells[^1].Px.All(x => x >> 24 < 128)) cells.RemoveAt(cells.Count - 1);
                    foreach (var c in cells) Add(Fit(c, lut, 1));
                }
                else Add(Fit(p, lut, 1));
            }
            soundNote = "; its sound is as it was";
        }

        // The last picture stays up while the sound goes on.
        if (!slot.OnlyLine && slot.Sound(a) is { } snd && Snd.Decode(snd.Data, out var info) != null)
        {
            int need = (int)Math.Ceiling(info.Seconds * 1000 / step), have = frames.Sum(f => f.Beats);
            if (need > have) frames[^1].Beats += Math.Min(need, maxFrames * 4) - have;
        }
        int done = 0;
        var images = new byte[frames.Count][];
        var strip = strips ? new Rlep.Chunk[frames.Count] : null;
        Parallel.For(0, frames.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
        {
            var p = Unfit(frames[i], pal);
            if (strips) strip[i] = new Rlep.Chunk { Tag = "CSTM", Info = 0xff010000u | (uint)i, Body = Rlep.EncodeRows(p, pal) };
            else images[i] = Off4.Encode(p, pal);
            int d = Interlocked.Increment(ref done);
            if (d % 10 == 0) progress?.Invoke($"Making the animation: {d} of {frames.Count} pictures...");
        });
        if (strips)
        {
            int stripId = slot.Appended ? IntroMovies.StripId : slot.AnimId;
            a.Set("RLEP", unchecked((uint)stripId), Rlep.Build(strip, frames.Select(f => (f.W, f.H)).ToList(), pal));
            if (slot.Appended) a.Set("off3", (uint)slot.AnimId, Append(a.Get("off3", (uint)slot.AnimId), frames, slot.Start, stripId));
            else a.Set("off3", unchecked((uint)slot.AnimId), Table(frames, null, stripId, slot.Pause));
            images[0] = a.Get("RLEP", unchecked((uint)stripId));
        }
        else a.Set("off4", unchecked((uint)slot.AnimId), images[0] = Table(frames, images, 0, slot.Pause));
        int total = frames.Sum(f => f.Beats);
        long bytes = images[0].Length;
        return $"{(video ? "the video" : frames.Count == 1 ? "the picture" : $"{frames.Count} pictures")} ({total * step / 1000:0.0} seconds, {bytes / 1048576.0:0.0} MB){soundNote}" +
               (cut ? $"; only its first {MaxSeconds} seconds" : "");
    }

    /// <summary>The frame table (and for off4 its images): a block per frame and one for its image;
    /// a picture that stays up is the same block again.</summary>
    static byte[] Table(List<Frame> frames, byte[][] images, int stripId, bool pause)
    {
        if (pause)
        {
            // The first frame alone holds the game's "wait here" mark (kind 4), so it can't be the
            // block of the frames after it too.
            if (frames[0].Beats > 1)
            {
                var f = frames[0];
                frames.Insert(1, new Frame { X = f.X, Y = f.Y, W = f.W, H = f.H, Beats = f.Beats - 1, Px = f.Px, Clear = f.Clear });
                f.Beats = 1;
                if (images != null) images = images.Prepend(images[0]).ToArray();
            }
        }
        int mark = pause ? 1 : 0;
        var o = new List<byte>();
        if (images != null) Be.Put32(o, 0);
        Be.Put16(o, images != null ? 400 : 300);
        Be.Put16(o, 6);
        if (images == null) { Be.Put16(o, 1); Be.Put16(o, 1); Be.Put16(o, stripId); Be.Put16(o, 1); Be.Put16(o, frames.Count); }
        Be.Put16(o, frames.Sum(f => f.Beats));
        for (int i = 0; i < frames.Count; i++)
            for (int k = 0; k < frames[i].Beats; k++) Be.Put16(o, 1 + i * 2 + (i > 0 ? mark : 0));
        for (int i = 0; i < frames.Count; i++)
        {
            var f = frames[i];
            foreach (int v in new[] { 0, f.X, f.Y, f.X + f.W, f.Y + f.H, i == 0 ? 1 + mark : 1, 0x200, 0, 0, f.W, f.H, i + 1 }) Be.Put16(o, v);
            if (i == 0 && pause) foreach (int v in new[] { 0x210, 0, 0, 1, 1, 1 }) Be.Put16(o, v);
        }
        if (images == null) return o.ToArray();
        int table = o.Count, at = table + 4 + 8 * images.Length;
        Be.Put16(o, images.Length);
        Be.Put16(o, images.Length);
        for (int i = 0; i < images.Length; i++)
        {
            Be.Put32(o, (uint)at);
            Be.Put16(o, frames[i].W);
            Be.Put16(o, frames[i].H);
            at += images[i].Length;
        }
        var d = new byte[at];
        o.CopyTo(d);
        Be.Put32(d, 0, (uint)table);
        int p = o.Count;
        foreach (var im in images) { im.CopyTo(d, p); p += im.Length; }
        return d;
    }

    /// <summary>Vol 1: an 'off3' with frames added after its own from number "start" on (an empty one
    /// before them), drawn from one more strip.</summary>
    static byte[] Append(byte[] d, List<Frame> frames, int start, int stripId)
    {
        int ns = Be.S16(d, 4), at = 6 + 8 * ns, nf = Be.S16(d, at), table = at + 2, blocks = table + 2 * nf;
        var strips = new List<byte>(d.Skip(6).Take(8 * ns));
        int own = start - 2, oldFrames = Math.Min(nf, own), size = Be.S16(d, 2) * 2;
        // Put there before: take the earlier ones off again.
        if (ns > 0 && Be.S16(d, 6 + 8 * (ns - 1) + 2) == stripId) { strips.RemoveRange(8 * (ns - 1), 8); ns--; }
        int high = ns > 0 ? Be.S16(strips.ToArray(), 8 * (ns - 1) + 6) : 0;
        int used = 0;
        for (int f = 0; f < oldFrames; f++)
        {
            int n = Be.U16(d, table + f * 2);
            if (n != 0) used = Math.Max(used, Math.Max(n + Be.S16(d, blocks + (n - 1) * size + 10), Be.U16(d, blocks + (n - 1) * size) + Be.S16(d, blocks + (n - 1) * size + 10)));
        }
        var o = new List<byte>(d.Take(4));
        Be.Put16(o, ns + 1);
        o.AddRange(strips);
        Be.Put16(o, 1); Be.Put16(o, stripId); Be.Put16(o, high + 1); Be.Put16(o, high + frames.Count);
        Be.Put16(o, own + 1 + frames.Sum(f => f.Beats));
        o.AddRange(d.Skip(table).Take(2 * oldFrames));
        for (int i = oldFrames; i < own + 1; i++) Be.Put16(o, 0);
        for (int i = 0; i < frames.Count; i++)
            for (int k = 0; k < frames[i].Beats; k++) Be.Put16(o, used + 1 + i * 2);
        o.AddRange(d.Skip(blocks).Take(used * size));
        for (int i = 0; i < frames.Count; i++)
        {
            var f = frames[i];
            foreach (int v in new[] { 0, f.X, f.Y, f.X + f.W, f.Y + f.H, 1, 0x200, 0, 0, f.W, f.H, high + 1 + i }) Be.Put16(o, v);
        }
        return o.ToArray();
    }

    /// <summary>Puts a slot back as it is in the original game.</summary>
    public static void Restore(SrfArchive a, SrfArchive original, Slot slot)
    {
        var anim = slot.Anim(original) ?? throw new InvalidOperationException("The original game doesn't have this one.");
        a.Set(anim.Type, anim.Id, (byte[])anim.Data.Clone());
        foreach (var id in new[] { slot.AnimId, slot.Appended ? IntroMovies.StripId : slot.AnimId }.Distinct())
        {
            if (original.Get("RLEP", unchecked((uint)id)) is { } strip) a.Set("RLEP", unchecked((uint)id), (byte[])strip.Clone());
            else if (a.Find("RLEP", unchecked((uint)id)) is { } added) { a.Resources.Remove(added); a.Dirty = true; }
        }
        var sounds = slot.OnlyLine ? original.OfType(slot.SndType) : original.Resources.Where(r => r.Type == slot.SndType && r.Id == (uint)slot.SndId);
        foreach (var r in sounds.Concat(slot.Quiet.SelectMany(original.OfType)).ToList()) a.Set(r.Type, r.Id, (byte[])r.Data.Clone());
    }
}
