using System.Drawing.Imaging;
using YDKJModTool.Core;

namespace YDKJModTool.UI;

/// <summary>Every SRF file of the game and everything in it: sounds (play, export, replace with your
/// own audio), pictures (view, export PNG, replace), texts, and raw data. In segue mode it shows only
/// QNumbers.srf, the "question N" intros between questions: the host's takes and the number animations,
/// by question number.</summary>
sealed class FilesPage : UserControl
{
    readonly Context ctx;
    readonly bool segues;
    readonly TextBox filter = new() { Dock = DockStyle.Top, PlaceholderText = "Filter files..." };
    readonly ListBox fileList = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly ListView res = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
    readonly Panel detail = new() { Dock = DockStyle.Fill, AutoScroll = true };
    readonly Label detailTitle = new() { Dock = DockStyle.Top, Height = 24, Padding = new Padding(4, 4, 0, 0), Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold) };
    List<string> allFiles = new();
    SrfArchive arch;
    string archPath, archRel;

    // Picture view
    readonly ComboBox frames = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    readonly PictureBox pic = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(40, 40, 60), Width = 640, Height = 480 };
    readonly CheckBox normalize = new() { Text = "Level the volume", Checked = true, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    readonly TextBox textEdit = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = 640, Height = 200 };

    public FilesPage(Context c, bool segueMode = false)
    {
        ctx = c;
        segues = segueMode;
        movies = new MoviePanel(c);
        Dock = DockStyle.Fill;
        var left = new Panel { Dock = DockStyle.Left, Width = 260 };
        left.Controls.Add(fileList);
        left.Controls.Add(filter);
        filter.TextChanged += (_, _) => FillFiles();
        fileList.SelectionMode = SelectionMode.MultiExtended;
        fileList.SelectedIndexChanged += (_, _) => { if (fileList.SelectedItem as string != archRel) OpenFile(fileList.SelectedItem as string); };
        fileList.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.A)
            {
                fileList.BeginUpdate();
                for (int i = 0; i < fileList.Items.Count; i++) fileList.SetSelected(i, true);
                fileList.EndUpdate();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Delete) { DeleteFiles(); e.Handled = true; }
        };
        left.Controls.Add(Ui.Row(Ui.Btn("Delete selected files...", (_, _) => DeleteFiles())));

        if (segues)
        {
            res.Columns.Add("Question", 70);
            res.Columns.Add("What", 200);
            res.Columns.Add("Id", 70);
        }
        else
        {
            res.Columns.Add("Type", 50);
            res.Columns.Add("Id", 80);
            res.Columns.Add("What", 90);
            res.Columns.Add("Size", 70);
        }
        res.SelectedIndexChanged += (_, _) => ShowRes();
        res.DoubleClick += (_, _) => { var r = Sel(); if (r != null && IsSound(r)) Player.PlaySnd(r.Data); };
        var mid = new Panel { Dock = DockStyle.Left, Width = segues ? 380 : 310 };
        mid.Controls.Add(res);
        mid.Controls.Add(Ui.Row(Ui.Btn("Export all sounds...", (_, _) => ExportAllSounds()), Ui.Btn("Export all pictures...", (_, _) => ExportAllPictures())));
        if (!segues) mid.Controls.Add(Ui.Row(Ui.Btn("Export every picture in the game...", (_, _) => ExportGamePictures())));

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0) };
        right.Controls.Add(detail);
        right.Controls.Add(detailTitle);
        frames.SelectedIndexChanged += (_, _) => ShowFrame();
        textEdit.TextChanged += (_, _) => TextTyped();
        Controls.Add(right);
        Controls.Add(new Splitter { Dock = DockStyle.Left });
        Controls.Add(mid);
        if (!segues)
        {
            Controls.Add(new Splitter { Dock = DockStyle.Left });
            Controls.Add(left);
        }
    }

    public void LoadGame()
    {
        var data = ctx.Ws.DataDir;
        allFiles = ctx.Ws.SrfFiles().Select(f => Path.GetRelativePath(data, f)).ToList();
        FillFiles();
        res.Items.Clear();
        detail.Controls.Clear();
        detailTitle.Text = "";
        if (segues)
        {
            var q = allFiles.FirstOrDefault(f => string.Equals(Path.GetFileName(f), "QNumbers.srf", StringComparison.OrdinalIgnoreCase));
            if (q != null) OpenFile(q);
            else detailTitle.Text = "This game has no QNumbers.srf.";
        }
    }

    /// <summary>Which question a QNumbers resource belongs to, and what it is.</summary>
    (int n, string what) Segue(SrfArchive.Resource r)
    {
        int id = (int)r.Id;
        bool early = ctx.Ws.Game.Key is "vol1" or "sports";
        if (IsSound(r)) return (id / 1000, $"The host says it, take {id % 1000 + (early ? 1 : -1)}");
        string kind = r.Type == "off3" ? "number animation" : "number pictures";
        if (id < 0)
        {
            int a = -id;
            if (a >= 10000 || ctx.Ws.Game.Key == "vol1") return (a / 1000, $"{kind}, take {a % 1000 + 1}");
            return ((a % 1000) / 10, $"{kind}, take {a / 1000}");
        }
        if (id >= 22000 && id < 23000) return ((id - 22000) / 10, $"{kind}, take {2 + id % 10}");
        return (99, $"{kind} (extra)");
    }

    void FillFiles()
    {
        fileList.BeginUpdate();
        fileList.Items.Clear();
        foreach (var f in allFiles)
            if (filter.Text.Length == 0 || f.Contains(filter.Text, StringComparison.OrdinalIgnoreCase)) fileList.Items.Add(f);
        fileList.EndUpdate();
    }

    static bool IsSound(SrfArchive.Resource r) => r.Data.Length >= 20 && Be.U16(r.Data, 0) == 1 && !Off4.Looks(r.Data) && Snd.Decode(r.Data, out _) != null;

    string Kind(SrfArchive.Resource r)
    {
        if (r.Type == "STR ") return "text";
        if (r.Type == "qhdr") return "question";
        if (IsSound(r)) return "sound";
        if (r.Type == "off4" || (ctx.Ws.Game.Palette != null && Off4.Looks(r.Data))) return "pictures";
        if (r.Type == "RLEP") return "pictures";
        if (r.Type == "off3") return "animation";
        return "data";
    }

    void OpenFile(string rel)
    {
        res.Items.Clear();
        detail.Controls.Clear();
        detailTitle.Text = "";
        archRel = rel;
        if (rel == null) return;
        archPath = Path.Combine(ctx.Ws.DataDir, rel);
        try { arch = ctx.Cache.Get(archPath); }
        catch (Exception e) { detailTitle.Text = e.Message; arch = null; return; }
        res.BeginUpdate();
        if (segues)
        {
            foreach (var (r, sg) in arch.Resources.Select(r => (r, Segue(r))).OrderBy(x => x.Item2.n).ThenBy(x => x.Item2.what))
            {
                var take = SegueTakes.Of(ctx.Ws.Game.Key, arch, r);
                var same = take == null ? null : SegueTakes.SameAs(ctx.Ws.Game.Key, arch, take);
                string what = same?.Count > 0 ? $"{sg.what} (same as take {same[0].Index})" : sg.what;
                res.Items.Add(new ListViewItem(new[] { sg.n == 99 ? "-" : sg.n.ToString(), what, ((int)r.Id).ToString() }) { Tag = r });
            }
        }
        else
            foreach (var r in arch.Resources)
            {
                string id = SrfArchive.IdText(r.Id) is string t && r.Type == "qhdr" ? t : ((int)r.Id).ToString();
                res.Items.Add(new ListViewItem(new[] { r.Type, id, Kind(r), r.Data.Length.ToString("N0") }) { Tag = r });
            }
        res.EndUpdate();
        ctx.Status($"{rel}: {arch.Resources.Count} resources");
    }

    SrfArchive.Resource Sel() => res.SelectedItems.Count > 0 ? res.SelectedItems[0].Tag as SrfArchive.Resource : null;

    // The text shown in textEdit (its edits go straight into it).
    (SrfArchive arch, SrfArchive.Resource r) textRes;

    void TextTyped()
    {
        var (a, r) = textRes;
        if (a == null || r == null || ctx.Ws.ReadOnly) return;
        var data = StrRes.Write(textEdit.Text.Replace("\r\n", "\n"));
        if (data.AsSpan().SequenceEqual(r.Data)) return;
        a.Set(r.Type, r.Id, data);
        ctx.Status("Text changed. Click Save to keep it.");
    }

    void ShowRes()
    {
        var r = Sel();
        detail.Controls.Clear();
        if (r == null) return;
        string kind = Kind(r);
        detailTitle.Text = $"{Path.GetFileName(archPath)}  {r.Type} {r.Id}  ({kind})";
        var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        switch (kind)
        {
            case "sound":
                Snd.Decode(r.Data, out var si);
                flow.Controls.Add(new Label { Text = $"{si.Encoding}, {si.Rate} Hz, {(si.Channels == 1 ? "mono" : "stereo")}, {si.Seconds:0.00} seconds", AutoSize = true });
                flow.Controls.Add(Ui.Row(Ui.Btn("Play", (_, _) => Player.PlaySnd(r.Data)), Ui.Btn("Stop", (_, _) => Player.Stop()),
                    Ui.Btn("Replace with my audio...", (_, _) => ReplaceSound(r)), normalize, Ui.Btn("Export WAV...", (_, _) => ExportSound(r))));
                if (SoundGroups.IsGroup(r.Type)) AddGroupControls(flow, r);
                break;
            case "text":
                textRes = default;  // filling the box isn't an edit
                textEdit.Text = StrRes.Read(r.Data).Replace("\n", "\r\n");
                textEdit.ReadOnly = ctx.Ws.ReadOnly;
                textRes = (arch, r);
                flow.Controls.Add(textEdit);
                flow.Controls.Add(new Label { Text = ctx.Ws.ReadOnly ? "The original game is read only: make a mod to change this text." : "Changes count as you type; click Save to keep them.", AutoSize = true });
                break;
            case "pictures":
                frames.Items.Clear();
                if (r.Type == "RLEP" || (ctx.Ws.Game.Palette == null))
                {
                    var rl = new Rlep(r.Data);
                    foreach (var f in rl.Frames) frames.Items.Add(new PicRef { Res = r, Frame = f.Index, Label = $"frame {f.Index}  ({f.W}x{f.H})" });
                }
                else
                {
                    var o = new Off4(r.Data);
                    for (int i = 0; i < o.Images.Count; i++)
                        frames.Items.Add(new PicRef { Res = r, Frame = i, Label = $"image {i + 1}  ({o.Images[i].W}x{o.Images[i].H}){(o.Images[i].Glyph ? "  letter" : "")}" });
                }
                flow.Controls.Add(Ui.Row(new Label { Text = "Picture:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, frames,
                    Ui.Btn("Export PNG...", (_, _) => ExportPicture()), Ui.Btn("Replace with PNG...", (_, _) => ReplacePicture())));
                flow.Controls.Add(pic);
                if (frames.Items.Count > 0) frames.SelectedIndex = 0;
                break;
            default:
                flow.Controls.Add(new Label { Text = $"{r.Data.Length:N0} bytes", AutoSize = true });
                flow.Controls.Add(Ui.Row(Ui.Btn("Export raw...", (_, _) => ExportRaw(r)), Ui.Btn("Replace raw...", (_, _) => ReplaceRaw(r))));
                break;
        }
        if (segues && SegueTakes.Of(ctx.Ws.Game.Key, arch, r) is { } take) AddTakeControls(flow, take);
        detail.Controls.Add(flow);
    }

    static Label Note(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(640, 0), Padding = new Padding(0, 8, 0, 2) };

    // A line of a sound group: the game plays a random one, so lines can be added and deleted.
    void AddGroupControls(FlowLayoutPanel flow, SrfArchive.Resource r)
    {
        var lines = arch.OfType(r.Type).ToList();
        string note = $"Line {lines.IndexOf(r) + 1} of {lines.Count} in group {r.Type}. ";
        note += SoundGroups.AskedByNumber(r.Type)
            ? "The game asks for this group's lines one by one, so you can replace them but not add or delete any."
            : "The game plays a random line of the group, so a line you add gets played too.";
        flow.Controls.Add(Note(note));
        if (SoundGroups.AskedByNumber(r.Type)) return;
        flow.Controls.Add(Ui.Row(Ui.Btn("Add a line to this group...", (_, _) => AddGroupLine(r.Type)), Ui.Btn("Delete this line", (_, _) => DeleteGroupLine(r))));
    }

    void AddGroupLine(string type)
    {
        if (!ctx.CanEdit()) return;
        using var d = new OpenFileDialog { Filter = Ui.AudioFilter, Multiselect = true };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SrfArchive.Resource added = null;
            foreach (var f in d.FileNames) added = SoundGroups.Add(arch, type, f, normalize.Checked);
            Reopen(added);
            ctx.Status($"Added {d.FileNames.Length} line(s) to {type}; it has {arch.OfType(type).Count()} now. Click Save to keep it.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't add the line"); }
    }

    void DeleteGroupLine(SrfArchive.Resource r)
    {
        if (!ctx.CanEdit()) return;
        var problem = SoundGroups.DeleteProblem(arch, r);
        if (problem != null) { MessageBox.Show(this, problem, "Delete line", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        if (MessageBox.Show(this, $"Delete line {r.Id} of {r.Type}? The game won't play it any more.", "Delete line", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Player.Stop();
        SoundGroups.Delete(arch, r);
        Reopen(arch.OfType(r.Type).FirstOrDefault());
        ctx.Status($"Deleted line {r.Id} of {r.Type}; {arch.OfType(r.Type).Count()} left. Click Save to keep it.");
    }

    // A segue take: the exe picks one of a fixed set, so deleting one makes it play the same as another.
    void AddTakeControls(FlowLayoutPanel flow, SegueTakes.Take take)
    {
        string game = ctx.Ws.Game.Key;
        var all = SegueTakes.Slots(game, take.Number);
        var same = SegueTakes.SameAs(game, arch, take);
        string note = $"Question {take.Number} has {all.Count} takes (the game picks one). This is take {take.Index}";
        note += SegueTakes.Missing(arch, take) ? ", which isn't on this disc: the game plays another take instead."
            : same.Count > 0 ? $"; it says the same as take {same[0].Index} (deleted, or a copy)." : " with its own audio.";
        flow.Controls.Add(Note(note));
        if (SegueTakes.Missing(arch, take) || same.Count > 0)
            flow.Controls.Add(Ui.Row(Ui.Btn("Add this take with my audio...", (_, _) => AddTake(take))));
        else
            flow.Controls.Add(Ui.Row(Ui.Btn("Delete this take", (_, _) => DeleteTake(take))));
        movies.Show(arch, SegueMovie.Slot.Of(take), () => Reopen(SegueTakes.Anim(arch, take)));
        flow.Controls.Add(movies);
    }

    readonly MoviePanel movies;

    void AddTake(SegueTakes.Take take)
    {
        if (!ctx.CanEdit()) return;
        using var d = new OpenFileDialog { Filter = Ui.AudioFilter };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SegueTakes.Add(ctx.Ws.Game.Key, arch, take, d.FileName, normalize.Checked);
            Reopen(SegueTakes.Sound(arch, take));
            ctx.Status($"Question {take.Number} take {take.Index} now says {Path.GetFileName(d.FileName)}. Click Save to keep it.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't add the take"); }
    }

    void DeleteTake(SegueTakes.Take take)
    {
        if (!ctx.CanEdit()) return;
        string game = ctx.Ws.Game.Key;
        var problem = SegueTakes.DeleteProblem(game, arch, take);
        if (problem != null) { MessageBox.Show(this, problem, "Delete take", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        if (MessageBox.Show(this, $"Delete take {take.Index} of question {take.Number}? The game picks its takes itself, so this one will play another take instead (number and voice).",
                "Delete take", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Player.Stop();
        var keep = SegueTakes.Delete(game, arch, take);
        Reopen(SegueTakes.Sound(arch, take));
        ctx.Status($"Question {take.Number} take {take.Index} now plays the same as take {keep.Index}. Click Save to keep it.");
    }

    // Deletes the selected files that can go without breaking the game: a question's own file goes
    // with its question(s); files the exe loads by name stay.
    void DeleteFiles()
    {
        var rels = fileList.SelectedItems.Cast<string>().ToList();
        if (rels.Count == 0 || !ctx.CanEdit()) return;
        var data = ctx.Ws.DataDir;
        var set = new QuestionSet(ctx.Ws, ctx.Cache.Get);
        QuestionSet.FilePlan plan;
        Cursor = Cursors.WaitCursor;
        try { plan = set.PlanFileDelete(rels.Select(r => Path.Combine(data, r))); }
        finally { Cursor = Cursors.Default; }
        string Rel(string f) => Path.GetRelativePath(data, f);
        string kept = plan.Blocked.Count == 0 ? "" :
            $"{plan.Blocked.Count} can't go without breaking the game, so they stay:\n" +
            string.Join("\n", plan.Blocked.Take(12).Select(b => $"  {Rel(b.file)}: {b.why}")) +
            (plan.Blocked.Count > 12 ? $"\n  ... and {plan.Blocked.Count - 12} more" : "");
        if (plan.Files.Count == 0)
        {
            MessageBox.Show(this, $"{(rels.Count == 1 ? "This file" : "None of these files")} can be deleted.\n\n{kept}", "Delete files", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string msg = $"Delete {(plan.Files.Count == 1 ? Rel(plan.Files[0]) : $"{plan.Files.Count} files")}? " +
                     $"{(plan.Questions.Count == 1 ? $"Question {plan.Questions[0].Id} goes" : $"Their {plan.Questions.Count} questions go")} with them.";
        if (kept.Length > 0) msg += "\n\n" + kept;
        if (MessageBox.Show(this, msg, "Delete files", MessageBoxButtons.YesNo, kept.Length > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            Player.Stop();
            ctx.Cache.SaveAll();
            set.Delete(plan.Questions);
            foreach (var f in plan.Files) ctx.Cache.Forget(f);
            LoadGame();
            ctx.QuestionsChanged();
            ctx.Status($"Deleted {plan.Files.Count} file(s) and {plan.Questions.Count} question(s){(plan.Blocked.Count > 0 ? $"; kept {plan.Blocked.Count} the game needs" : "")}.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't delete the files"); }
    }

    // Lists the file again (resources came or went) and selects one.
    void Reopen(SrfArchive.Resource select)
    {
        OpenFile(archRel);
        foreach (ListViewItem it in res.Items)
            if (it.Tag == select) { it.Selected = true; it.EnsureVisible(); }
    }

    sealed class PicRef
    {
        public SrfArchive.Resource Res;
        public int Frame;
        public string Label;
        public override string ToString() => Label;
    }

    Picture Decode(PicRef p)
    {
        if (p.Res.Type == "RLEP")
        {
            var rl = new Rlep(p.Res.Data);
            return rl.Decode(rl.Frames.First(f => f.Index == p.Frame));
        }
        return new Off4(p.Res.Data).Decode(p.Frame, ctx.Ws.Game.Palette ?? Palettes.Vol2);
    }

    void ShowFrame()
    {
        if (frames.SelectedItem is not PicRef p) return;
        var old = pic.Image;
        try
        {
            var bm = Decode(p).ToBitmap();
            pic.Image = bm;
            pic.SizeMode = bm.Width <= 640 && bm.Height <= 480 ? PictureBoxSizeMode.CenterImage : PictureBoxSizeMode.Zoom;
        }
        catch (Exception e) { ctx.Status(e.Message); }
        old?.Dispose();
    }

    void ExportPicture()
    {
        if (frames.SelectedItem is not PicRef p) return;
        using var d = new SaveFileDialog { Filter = "PNG|*.png", FileName = $"{Path.GetFileNameWithoutExtension(archPath)}_{p.Res.Type.Trim()}{p.Res.Id}_{p.Frame}.png" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        using var bm = Decode(p).ToBitmap();
        bm.Save(d.FileName, ImageFormat.Png);
    }

    void ReplacePicture()
    {
        if (frames.SelectedItem is not PicRef p || !ctx.CanEdit()) return;
        using var d = new OpenFileDialog { Filter = "Pictures|*.png;*.bmp;*.gif;*.jpg|All files|*.*" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            Picture img;
            using (var bm = new Bitmap(d.FileName)) img = Picture.FromBitmap(bm);
            var orig = Decode(p);
            bool scaled = img.W != orig.W || img.H != orig.H;
            if (scaled) img = img.Resized(orig.W, orig.H);
            if (p.Res.Type == "RLEP")
            {
                var rl = new Rlep(p.Res.Data);
                rl.ReplaceFrame(rl.Frames.First(f => f.Index == p.Frame), img);
                arch.Set(p.Res.Type, p.Res.Id, rl.ToBytes());
            }
            else
            {
                var o = new Off4(p.Res.Data);
                if (o.Images[p.Frame].Glyph) { MessageBox.Show(this, "That's a letter of a font; those can't be replaced here."); return; }
                arch.Set(p.Res.Type, p.Res.Id, o.Replace(p.Frame, Off4.Encode(img, ctx.Ws.Game.Palette)));
            }
            ShowFrame();
            ctx.Status($"Picture replaced{(scaled ? $" (scaled to {orig.W}x{orig.H})" : "")}, matched to the game's colours. Click Save to keep it.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't use that picture"); }
    }

    void ReplaceSound(SrfArchive.Resource r)
    {
        if (!ctx.CanEdit()) return;
        using var d = new OpenFileDialog { Filter = Ui.AudioFilter };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            arch.Set(r.Type, r.Id, Snd.FromFile(d.FileName, normalize.Checked, r.Data));
            ShowRes();
            ctx.Status($"{r.Type} {r.Id} replaced with {Path.GetFileName(d.FileName)}. Click Save to keep it.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't use that audio file"); }
    }

    void ExportSound(SrfArchive.Resource r)
    {
        using var d = new SaveFileDialog { Filter = "WAV|*.wav", FileName = $"{Path.GetFileNameWithoutExtension(archPath)}_{r.Type.Trim()}{r.Id}.wav" };
        if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(d.FileName, Snd.ToWav(r.Data));
    }

    void ExportAllSounds()
    {
        if (arch == null) return;
        using var d = new FolderBrowserDialog { Description = "Export every sound of this file as WAV into:" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        int n = 0;
        foreach (var r in arch.Resources.Where(IsSound))
        {
            File.WriteAllBytes(Path.Combine(d.SelectedPath, $"{Path.GetFileNameWithoutExtension(archPath)}_{r.Type.Trim()}{r.Id}.wav"), Snd.ToWav(r.Data));
            n++;
        }
        ctx.Status($"Exported {n} sounds.");
    }

    void ExportAllPictures()
    {
        if (arch == null) return;
        using var d = new FolderBrowserDialog { Description = "Export every picture of this file as PNG into:" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        int n = 0;
        string stem = Path.GetFileNameWithoutExtension(archPath);
        foreach (var r in arch.Resources.Where(r => Kind(r) == "pictures"))
        {
            if (r.Type == "RLEP")
            {
                var rl = new Rlep(r.Data);
                foreach (var f in rl.Frames)
                {
                    using var bm = rl.Decode(f).ToBitmap();
                    bm.Save(Path.Combine(d.SelectedPath, $"{stem}_RLEP{r.Id}_{f.Index}.png"), ImageFormat.Png);
                    n++;
                }
            }
            else
            {
                var o = new Off4(r.Data);
                for (int i = 0; i < o.Images.Count; i++)
                {
                    if (o.Images[i].Glyph || o.Images[i].W <= 0) continue;
                    using var bm = o.Decode(i, ctx.Ws.Game.Palette).ToBitmap();
                    bm.Save(Path.Combine(d.SelectedPath, $"{stem}_{r.Type.Trim()}{r.Id}_{i}.png"), ImageFormat.Png);
                    n++;
                }
            }
        }
        ctx.Status($"Exported {n} pictures.");
    }

    void ExportGamePictures()
    {
        if (ctx.Ws == null) return;
        using var d = new FolderBrowserDialog { Description = "Export every picture of the whole game as PNG (one folder per file) into:" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        int n = 0, files = 0;
        Cursor = Cursors.WaitCursor;
        try
        {
            foreach (var path in ctx.Ws.SrfFiles())
            {
                SrfArchive a;
                try { a = ctx.Cache.Get(path); } catch { continue; }
                string sub = Path.Combine(d.SelectedPath, Path.ChangeExtension(Path.GetRelativePath(ctx.Ws.DataDir, path), null));
                foreach (var r in a.Resources)
                {
                    try
                    {
                        if (r.Type == "RLEP")
                        {
                            var rl = new Rlep(r.Data);
                            foreach (var f in rl.Frames)
                            {
                                if (f.W <= 0 || f.H <= 0) continue;
                                Directory.CreateDirectory(sub);
                                using var bm = rl.Decode(f).ToBitmap();
                                bm.Save(Path.Combine(sub, $"RLEP{(int)r.Id}_{f.Index}.png"), ImageFormat.Png);
                                n++;
                            }
                        }
                        else if (ctx.Ws.Game.Palette != null && (r.Type == "off4" || Off4.Looks(r.Data)) && !IsSound(r))
                        {
                            var o = new Off4(r.Data);
                            for (int i = 0; i < o.Images.Count; i++)
                            {
                                if (o.Images[i].Glyph || o.Images[i].W <= 0 || o.Images[i].H <= 0) continue;
                                Directory.CreateDirectory(sub);
                                using var bm = o.Decode(i, ctx.Ws.Game.Palette).ToBitmap();
                                bm.Save(Path.Combine(sub, $"{r.Type.Trim()}{(int)r.Id}_{i}.png"), ImageFormat.Png);
                                n++;
                            }
                        }
                    }
                    catch { }
                }
                if (++files % 20 == 0) { ctx.Status($"Exporting pictures: {files} files, {n} pictures..."); Application.DoEvents(); }
            }
        }
        finally { Cursor = Cursors.Default; }
        ctx.Status($"Exported {n} pictures from {files} files. To change one, open its file (the folder name) here and use Replace with PNG.");
    }

    void ExportRaw(SrfArchive.Resource r)
    {
        using var d = new SaveFileDialog { FileName = $"{Path.GetFileNameWithoutExtension(archPath)}_{r.Type.Trim()}{r.Id}.bin" };
        if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(d.FileName, r.Data);
    }

    void ReplaceRaw(SrfArchive.Resource r)
    {
        if (!ctx.CanEdit()) return;
        using var d = new OpenFileDialog();
        if (d.ShowDialog(this) != DialogResult.OK) return;
        arch.Set(r.Type, r.Id, File.ReadAllBytes(d.FileName));
        ShowRes();
        ctx.Status($"{r.Type} {r.Id} replaced. Click Save to keep it.");
    }

    public IEnumerable<string> SegueCheck()
    {
        if (res.Items.Count == 0) { yield return "no segues listed"; yield break; }
        var nums = res.Items.Cast<ListViewItem>().Select(i => i.SubItems[0].Text).Where(t => t != "-").Select(int.Parse).ToList();
        if (nums.Min() < 1 || nums.Max() > 21) yield return $"segue numbers out of range ({nums.Min()}..{nums.Max()})";
        Console.WriteLine($"   segues: {res.Items.Count} entries for questions {nums.Min()}-{nums.Max()}");
        foreach (ListViewItem it in res.Items) { it.Selected = true; ShowRes(); it.Selected = false; }
    }

    public IEnumerable<string> SelfCheck()
    {
        if (allFiles.Count == 0) { yield return "no SRF files"; yield break; }
        // Open a few files and show one of each kind.
        var seen = new HashSet<string>();
        foreach (var f in allFiles.Take(12))
        {
            OpenFile(f);
            foreach (ListViewItem it in res.Items)
            {
                string k = it.SubItems[2].Text;
                if (!seen.Add(k)) continue;
                it.Selected = true;
                ShowRes();
                it.Selected = false;
            }
        }
        if (!seen.Contains("sound")) yield return "no sounds found in the first files";
    }
}
