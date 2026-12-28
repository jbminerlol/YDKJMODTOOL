using System.Drawing.Text;
using System.Runtime.InteropServices;
using YDKJModTool.Core;

namespace YDKJModTool.UI;

/// <summary>Vol 1 and Sports: the four TrueType fonts the game writes its text with. Each can be
/// previewed, exported, replaced with any TrueType font, or put back.</summary>
sealed class FontsPage : UserControl
{
    const string Sample = "YOU DON'T KNOW JACK\nThe quick brown fox jumps over the lazy dog.\n0123456789  $1,000  ?!&'\"";
    // What the game writes: ASCII and the curly quotes the question texts use.
    const string Needed = " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~‘’“”";

    readonly Context ctx;
    readonly ListView list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
    readonly Label info = new() { Dock = DockStyle.Top, AutoSize = false, Height = 60, Padding = new Padding(4, 6, 4, 0) };
    readonly Label note = new() { Dock = DockStyle.Top, AutoSize = false, Height = 44, Padding = new Padding(4, 4, 4, 0) };
    readonly PictureBox preview = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(0, 0, 0x44), SizeMode = PictureBoxSizeMode.Normal };
    readonly FlowLayoutPanel buttons;
    bool has;

    public FontsPage(Context c)
    {
        ctx = c;
        Dock = DockStyle.Fill;
        list.Columns.Add("Font", 170);
        list.Columns.Add("File", 110);
        list.Columns.Add("Now", 260);
        list.SelectedIndexChanged += (_, _) => ShowSel();
        var left = new Panel { Dock = DockStyle.Left, Width = 560 };
        left.Controls.Add(list);
        buttons = Ui.Row(Ui.Btn("Replace with my font (.ttf)...", (_, _) => Replace()), Ui.Btn("Put the original back", (_, _) => Restore()),
            Ui.Btn("Export .ttf...", (_, _) => Export()));
        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0) };
        right.Controls.Add(preview);
        right.Controls.Add(note);
        right.Controls.Add(buttons);
        Controls.Add(right);
        Controls.Add(new Splitter { Dock = DockStyle.Left });
        Controls.Add(left);
        Controls.Add(info);
    }

    public void LoadGame()
    {
        has = ctx.Ws != null && GameFonts.Has(ctx.Ws);
        info.Text = has
            ? "The game writes its text (questions, answers, categories, names) with these four fonts. A font you put in gets a name of its own, " +
              "written into the font and the mod's exe, so Windows doesn't confuse it with the real Jack fonts. Pick a TrueType (.ttf) font that has every letter."
            : "This game draws its letters from pictures (FONTS.SRF), not TrueType fonts: open FONTS.SRF on \"Sounds, pictures & files\" to see them. Only Vol. 1 XL and Sports use .ttf fonts.";
        buttons.Enabled = has;
        Fill();
    }

    void Fill()
    {
        list.BeginUpdate();
        list.Items.Clear();
        if (has)
            foreach (var s in GameFonts.Slots)
            {
                string now;
                try
                {
                    var family = Ttf.Family(File.ReadAllBytes(GameFonts.FileOf(ctx.Ws, s)));
                    now = GameFonts.IsReplaced(ctx.Ws, s) ? $"your font ({family})" : $"original ({family})";
                }
                catch (Exception e) { now = e.Message; }
                list.Items.Add(new ListViewItem(new[] { s.Label, Path.GetFileName(GameFonts.FileOf(ctx.Ws, s)), now }) { Tag = s });
            }
        list.EndUpdate();
        if (list.Items.Count > 0) list.Items[0].Selected = true;
        else ShowSel();
    }

    GameFonts.Slot Sel() => list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as GameFonts.Slot : null;

    void ShowSel()
    {
        var old = preview.Image;
        preview.Image = null;
        old?.Dispose();
        note.Text = "";
        var s = Sel();
        if (s == null) return;
        try
        {
            var data = File.ReadAllBytes(GameFonts.FileOf(ctx.Ws, s));
            preview.Image = Render(data, Math.Max(400, preview.Width), Math.Max(200, preview.Height));
            var missing = Ttf.Missing(data, Needed);
            note.Text = missing.Count == 0 ? $"{s.Label}: has every letter the game uses."
                : $"{s.Label}: no letter for {string.Join(" ", missing.Take(30))}{(missing.Count > 30 ? " ..." : "")} (the game shows a box or nothing there).";
        }
        catch (Exception e) { note.Text = e.Message; }
    }

    /// <summary>The sample text in a font (white on the game's blue).</summary>
    public static Bitmap Render(byte[] font, int w, int h)
    {
        var mem = Marshal.AllocCoTaskMem(font.Length);
        try
        {
            Marshal.Copy(font, 0, mem, font.Length);
            using var fonts = new PrivateFontCollection();
            fonts.AddMemoryFont(mem, font.Length);
            var bm = new Bitmap(w, h);
            using var g = Graphics.FromImage(bm);
            g.Clear(Color.FromArgb(0, 0, 0x44));
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var fam = fonts.Families[0];
            var style = new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic, FontStyle.Bold | FontStyle.Italic }.First(fam.IsStyleAvailable);
            using var f = new Font(fam, 30, style, GraphicsUnit.Pixel);
            g.DrawString(Sample, f, Brushes.White, new RectangleF(12, 12, w - 24, h - 24));
            return bm;
        }
        finally { Marshal.FreeCoTaskMem(mem); }
    }

    void Replace()
    {
        var s = Sel();
        if (s == null || !ctx.CanEdit()) return;
        using var d = new OpenFileDialog { Filter = "TrueType fonts|*.ttf|All files|*.*" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var missing = Ttf.Missing(File.ReadAllBytes(d.FileName), Needed);
            if (missing.Count > 0 && MessageBox.Show(this, $"{Path.GetFileName(d.FileName)} has no letter for {string.Join(" ", missing.Take(30))}. Use it anyway?",
                    "Replace font", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            GameFonts.Replace(ctx.Ws, s, d.FileName);
            Fill();
            Select(s);
            ctx.Status($"{s.Label} is now {Path.GetFileName(d.FileName)} (as \"{s.ModName}\"). It's saved already; Run game to see it.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't use that font"); }
    }

    void Restore()
    {
        var s = Sel();
        if (s == null || !ctx.CanEdit()) return;
        var original = ctx.Original?.Invoke();
        if (original == null) { MessageBox.Show(this, "The original game wasn't found."); return; }
        try
        {
            GameFonts.Restore(ctx.Ws, original, s);
            Fill();
            Select(s);
            ctx.Status($"{s.Label} is the game's own font again.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't put the font back"); }
    }

    void Export()
    {
        var s = Sel();
        if (s == null) return;
        using var d = new SaveFileDialog { Filter = "TrueType font|*.ttf", FileName = s.File };
        if (d.ShowDialog(this) == DialogResult.OK) File.Copy(GameFonts.FileOf(ctx.Ws, s), d.FileName, true);
    }

    void Select(GameFonts.Slot s)
    {
        foreach (ListViewItem it in list.Items) it.Selected = it.Tag == s;
    }

    public IEnumerable<string> SelfCheck()
    {
        if (!has) yield break;
        foreach (ListViewItem it in list.Items)
        {
            it.Selected = true;
            ShowSel();
            if (preview.Image == null) yield return $"font {it.Text} doesn't preview: {note.Text}";
        }
    }
}
