using System.Drawing.Imaging;
using YDKJModTool.Core;

namespace YDKJModTool.UI;

/// <summary>A segue's or an intro's animation as a whole: preview it, replace it with a video or with
/// pictures, export it as full pictures (or as one), put the original back.</summary>
sealed class MoviePanel : FlowLayoutPanel
{
    readonly Context ctx;
    readonly CheckBox level = new() { Text = "Level the volume", Checked = true, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    readonly PictureBox screen = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(0, 0, 0x44), Width = 480, Height = 360 };
    readonly System.Windows.Forms.Timer beat = new();
    IEnumerator<Picture> playing;
    SrfArchive arch;
    SegueMovie.Slot slot;
    Action changed;

    public MoviePanel(Context c)
    {
        ctx = c;
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoSize = true;
        Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(640, 0), Padding = new Padding(0, 8, 0, 2),
            Text = "The whole animation, put together as the game shows it. Replace it with any video (.mp4 and whatever else Windows plays; its sound comes along; up to " +
                   $"{SegueMovie.MaxSeconds} seconds) or with .png pictures: one, one per frame, or the one big PNG exported here after editing it.",
        });
        Controls.Add(Ui.Row(Ui.Btn("Import video or pictures...", async (_, _) => await Import()), level, Ui.Btn("Preview", (_, _) => Play()), Ui.Btn("Stop", (_, _) => { Halt(); Player.Stop(); })));
        Controls.Add(Ui.Row(Ui.Btn("Export full pictures (PNG)...", async (_, _) => await Export(false)), Ui.Btn("Export all as one PNG...", async (_, _) => await Export(true)),
            Ui.Btn("Put the original back", (_, _) => Restore())));
        Controls.Add(screen);
        beat.Tick += (_, _) => Beat();
    }

    public void Show(SrfArchive a, SegueMovie.Slot s, Action onChanged)
    {
        Halt();
        (arch, slot, changed) = (a, s, onChanged);
        Still();
    }

    int Start => IntroMovies.StartNow(ctx.Ws, slot);

    void Put(Picture p)
    {
        var old = screen.Image;
        screen.Image = p?.ToBitmap();
        old?.Dispose();
    }

    void Halt()
    {
        beat.Stop();
        playing?.Dispose();
        playing = null;
    }

    // A frame from the middle.
    void Still()
    {
        try { Put(slot.Anim(arch) is { } anim ? SegueMovie.Assemble(arch, anim, ctx.Ws.Game.Palette, Start).Skip(SegueMovie.FrameCount(anim, Start) / 2).FirstOrDefault() : null); }
        catch (Exception e) { ctx.Status(e.Message); }
    }

    void Play()
    {
        Halt();
        if (slot?.Anim(arch) is not { } anim) return;
        playing = SegueMovie.Assemble(arch, anim, ctx.Ws.Game.Palette, Start).GetEnumerator();
        if (slot.Sound(arch) is { } s) Player.PlaySnd(s.Data);
        beat.Interval = (int)slot.Step;
        beat.Start();
    }

    void Beat()
    {
        try
        {
            if (playing != null && Parent != null && playing.MoveNext()) { Put(playing.Current); return; }
        }
        catch (Exception e) { ctx.Status(e.Message); }
        Halt();
    }

    // Vol 1's opening needs its code changed along with INTRO1.SRF, so both are written at once.
    void Commit(bool custom)
    {
        if (!slot.Appended) return;
        arch.Save();
        IntroMovies.Patch(ctx.Ws, custom);
    }

    async Task Import()
    {
        if (slot == null || !ctx.CanEdit()) return;
        using var d = new OpenFileDialog
        {
            Multiselect = true,
            Filter = "Videos and pictures|*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.webm;*.png;*.bmp;*.gif;*.jpg;*.jpeg|Videos|*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.webm|Pictures|*.png;*.bmp;*.gif;*.jpg;*.jpeg|All files|*.*",
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        Halt();
        Player.Stop();
        var (a, s, pal, files, loud) = (arch, slot, ctx.Ws.Game.Palette, d.FileNames, level.Checked);
        try
        {
            string what = await ctx.Work(progress => SegueMovie.Import(pal, a, s, files, loud, progress));
            Commit(true);
            changed?.Invoke();
            ctx.Status($"{s.Label} is now {what}. {(s.Appended ? "It's saved." : "Click Save to keep it.")}");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't import that"); }
    }

    void Restore()
    {
        if (slot == null || !ctx.CanEdit()) return;
        if (ctx.Original() is not { } original) { MessageBox.Show(this, "The original game wasn't found."); return; }
        try
        {
            Halt();
            SegueMovie.Restore(arch, SrfArchive.Load(original.Resolve(slot.File)), slot);
            Commit(false);
            changed?.Invoke();
            ctx.Status($"{slot.Label} is the game's own again. {(slot.Appended ? "It's saved." : "Click Save to keep it.")}");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't put it back"); }
    }

    async Task Export(bool one)
    {
        if (slot?.Anim(arch) is not { } anim) return;
        string name = Ui.SafeName(slot.Label).Replace(' ', '_'), to;
        if (one)
        {
            using var d = new SaveFileDialog { Filter = "PNG|*.png", FileName = name + ".png" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            to = d.FileName;
        }
        else
        {
            using var d = new FolderBrowserDialog { Description = "Save the animation's pictures (one full 640 x 480 PNG per frame) into:" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            to = d.SelectedPath;
        }
        var (a, pal, start) = (arch, ctx.Ws.Game.Palette, Start);
        int count = SegueMovie.FrameCount(anim, start);
        try
        {
            ctx.Status(await ctx.Work(progress =>
            {
                if (one)
                {
                    using var sheet = SegueMovie.Sheet(SegueMovie.Assemble(a, anim, pal, start), count);
                    sheet.Save(to, ImageFormat.Png);
                    bool full = sheet.Width % SegueMovie.W == 0 && sheet.Height % SegueMovie.H == 0;
                    return $"Saved all {count} frames as one PNG ({sheet.Width} x {sheet.Height})." + (full ? " Edit it and import it here to put it back." : " It's too long to keep full size: to edit it, export its full pictures instead.");
                }
                int n = 0;
                foreach (var f in SegueMovie.Assemble(a, anim, pal, start))
                {
                    using var bm = f.ToBitmap();
                    bm.Save(Path.Combine(to, $"{name}_{++n:000}.png"), ImageFormat.Png);
                    if (n % 20 == 0) progress($"Saving {n} of {count} pictures...");
                }
                return $"Saved {n} full pictures.";
            }));
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't export that"); }
    }
}

/// <summary>The game's openings (IntroMovies), each with the movie controls.</summary>
sealed class IntroPage : UserControl
{
    readonly Context ctx;
    readonly ListBox list = new() { Dock = DockStyle.Left, Width = 220, IntegralHeight = false };
    readonly Label when = new() { AutoSize = true, MaximumSize = new Size(640, 0), Padding = new Padding(0, 6, 0, 0) };
    readonly MoviePanel movies;

    public IntroPage(Context c)
    {
        ctx = c;
        Dock = DockStyle.Fill;
        movies = new MoviePanel(c);
        var right = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8, 0, 0, 0) };
        right.Controls.Add(when);
        right.Controls.Add(movies);
        Controls.Add(right);
        Controls.Add(list);
        list.SelectedIndexChanged += (_, _) => Open();
    }

    public void LoadGame()
    {
        list.Items.Clear();
        foreach (var s in IntroMovies.For(ctx.Ws)) list.Items.Add(s);
        when.Text = IntroMovies.When(ctx.Ws.Game.Key);
        if (list.Items.Count > 0) list.SelectedIndex = 0;
    }

    void Open()
    {
        if (list.SelectedItem is not SegueMovie.Slot s) return;
        try { movies.Show(ctx.Cache.Get(ctx.Ws.Resolve(s.File)), s, Open); }
        catch (Exception e) { ctx.Status(e.Message); }
    }

    public IEnumerable<string> SelfCheck()
    {
        foreach (SegueMovie.Slot s in list.Items)
        {
            var a = ctx.Cache.Get(ctx.Ws.Resolve(s.File));
            if (s.Anim(a) is not { } anim) { yield return $"{s.Label}: no animation {s.AnimId}"; continue; }
            int start = IntroMovies.StartNow(ctx.Ws, s), n = SegueMovie.FrameCount(anim, start);
            if (n < 2 || SegueMovie.Assemble(a, anim, ctx.Ws.Game.Palette, start).All(p => p.Px.All(x => x == 0))) yield return $"{s.Label}: shows nothing ({n} frames)";
            if (s.Sound(a) == null) yield return $"{s.Label}: no sound {s.SndType} {s.SndId}";
            Console.WriteLine($"   {s.Label}: {n} frames, {s.SndType} {s.SndId}");
        }
    }
}
