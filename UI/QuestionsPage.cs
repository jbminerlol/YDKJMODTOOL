using YDKJModTool.Core;

namespace YDKJModTool.UI;

/// <summary>Every question of the game: the category title on the board, which answer is right, the
/// question file's texts (question, answers, ...), the parts of the other kinds (Gibberish, Jack Attack,
/// Dis or Dat, ThreeSome) and the host's lines for it.</summary>
sealed class QuestionsPage : UserControl
{
    readonly Context ctx;
    QuestionSet set;
    Question cur;
    SrfArchive file;
    bool loading;

    readonly TextBox filter = new() { Dock = DockStyle.Top, PlaceholderText = "Search questions (id, title or type)..." };
    readonly ListView list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true };
    readonly Label info = new() { Dock = DockStyle.Top, AutoSize = false, Height = 22, Padding = new Padding(4, 4, 0, 0) };
    readonly TextBox title = new() { Width = 420 };
    readonly CheckBox sameTitle = new() { Text = "same title on the question screen", AutoSize = true, Checked = true, Padding = new Padding(0, 4, 0, 0) };
    // The question and its four answers (texts 2-6 of a Shortie's file), with the right one.
    readonly TextBox question = new() { Multiline = true, Height = 54, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical };
    readonly TextBox[] answers = Enumerable.Range(0, 4).Select(_ => new TextBox { Dock = DockStyle.Fill }).ToArray();
    readonly RadioButton[] rights = Enumerable.Range(0, 4).Select(i => new RadioButton { Text = "right", AutoSize = true }).ToArray();
    readonly GroupBox qaBox = new() { Text = "Question and answers (pick which answer is right)", Dock = DockStyle.Top, Height = 220 };
    // The question's difficulty (its value) and, for Shorties, which of its own clips the game plays.
    readonly GroupBox linesBox = new() { Text = "Value and the host's lines", Dock = DockStyle.Top, Height = 132 };
    readonly ComboBox difficulty = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 50, Items = { "1", "2", "3" } };
    readonly Label value = new() { AutoSize = true, Padding = new Padding(0, 6, 12, 0) };
    readonly CheckBox[] lineFlags = Question.LineFlags.Select(l => new CheckBox { Text = l.label, AutoSize = true, Tag = l }).ToArray();
    // The editor of a kind that isn't a Shortie (KindEditors), in place of qaBox.
    readonly GroupBox kindBox = new() { Dock = DockStyle.Top, Visible = false };
    bool kindShown;  // kindBox in use (Visible reads false while the tab is hidden)
    readonly DataGridView texts = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, SelectionMode = DataGridViewSelectionMode.CellSelect,
    };
    readonly ListView sounds = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
    readonly CheckBox normalize = new() { Text = "Level the volume", Checked = true, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };

    public QuestionsPage(Context c)
    {
        ctx = c;
        Dock = DockStyle.Fill;
        list.Columns.Add("Id", 50);
        list.Columns.Add("Kind", 130);
        list.Columns.Add("Category title", 260);
        var left = new Panel { Dock = DockStyle.Left, Width = 470 };
        left.Controls.Add(list);
        left.Controls.Add(filter);
        filter.TextChanged += (_, _) => Fill();
        list.SelectedIndexChanged += (_, _) => ShowSelection();
        list.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.A)
            {
                list.BeginUpdate();
                foreach (ListViewItem it in list.Items) it.Selected = true;
                list.EndUpdate();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Delete) { Delete(); e.Handled = true; }
        };

        title.TextChanged += (_, _) => TitleChanged();
        var qa = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 5 };
        qa.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        qa.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        qa.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
        qa.Controls.Add(new Label { Text = "Question:", AutoSize = true, Padding = new Padding(0, 4, 0, 0) }, 0, 0);
        qa.Controls.Add(question, 1, 0);
        qa.SetColumnSpan(question, 2);
        question.TextChanged += (_, _) => FieldEdited(2, question);
        for (int i = 0; i < 4; i++)
        {
            int k = i;
            qa.Controls.Add(new Label { Text = $"Answer {i + 1}:", AutoSize = true, Padding = new Padding(0, 4, 0, 0) }, 0, i + 1);
            qa.Controls.Add(answers[i], 1, i + 1);
            qa.Controls.Add(rights[i], 2, i + 1);
            answers[i].TextChanged += (_, _) => FieldEdited((uint)(3 + k), answers[k]);
            rights[i].CheckedChanged += (_, _) => RightChanged(k);
        }
        qaBox.Controls.Add(qa);

        texts.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "#", Width = 40, ReadOnly = true });
        texts.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "What", Width = 200, ReadOnly = true });
        texts.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Text (edit here)", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, DefaultCellStyle = { WrapMode = DataGridViewTriState.True } });
        texts.CellBeginEdit += (_, e) => { if (!ctx.CanEdit()) e.Cancel = true; };
        texts.CellEndEdit += (_, e) => TextEdited(e.RowIndex);

        sounds.Columns.Add("#", 50);
        sounds.Columns.Add("What", 220);
        sounds.Columns.Add("Length", 70);
        sounds.DoubleClick += (_, _) => PlaySel();

        var head = Ui.Row(new Label { Text = "Category title (board):", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, title, sameTitle,
            Ui.Btn("Add question...", (_, _) => Duplicate()), Ui.Btn("Delete selected...", (_, _) => Delete()));
        var textBox = new GroupBox { Text = "All texts in the question's file", Dock = DockStyle.Fill };
        textBox.Controls.Add(texts);
        var sndBox = new GroupBox { Text = "The host's lines for this question (double-click to play)", Dock = DockStyle.Bottom, Height = 260 };
        sndBox.Controls.Add(sounds);
        sndBox.Controls.Add(Ui.Row(Ui.Btn("Play", (_, _) => PlaySel()), Ui.Btn("Stop", (_, _) => Player.Stop()),
            Ui.Btn("Replace with my audio...", (_, _) => ReplaceSel()), normalize, Ui.Btn("Export WAV...", (_, _) => ExportSel())));
        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0) };
        right.Controls.Add(textBox);
        right.Controls.Add(sndBox);
        right.Controls.Add(kindBox);
        right.Controls.Add(qaBox);
        var lines = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, AutoScroll = true };
        lines.Controls.Add(new Label { Text = "Difficulty:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        lines.Controls.Add(difficulty);
        lines.Controls.Add(value);
        lines.SetFlowBreak(value, true);
        foreach (var box in lineFlags)
        {
            box.Width = 360;
            box.AutoSize = false;
            box.CheckedChanged += (_, _) => FlagChanged(box);
            lines.Controls.Add(box);
        }
        difficulty.SelectedIndexChanged += (_, _) => DifficultyChanged();
        linesBox.Controls.Add(lines);
        right.Controls.Add(linesBox);
        right.Controls.Add(head);
        right.Controls.Add(info);
        Controls.Add(right);
        Controls.Add(new Splitter { Dock = DockStyle.Left });
        Controls.Add(left);
    }

    public void LoadGame()
    {
        set = new QuestionSet(ctx.Ws, ctx.Cache.Get);
        cur = null;
        file = null;
        Fill();
        Show(null);
    }

    void Fill()
    {
        list.BeginUpdate();
        list.Items.Clear();
        string f = filter.Text.Trim();
        foreach (var q in set?.Items ?? new List<Question>())
        {
            if (f.Length > 0 && !(q.Id.Contains(f, StringComparison.OrdinalIgnoreCase) || q.Title.Contains(f, StringComparison.OrdinalIgnoreCase) || q.TypeName.Contains(f, StringComparison.OrdinalIgnoreCase)))
                continue;
            list.Items.Add(new ListViewItem(new[] { q.Id, q.TypeName, q.Title.Replace('\n', ' ') }) { Tag = q });
        }
        list.EndUpdate();
        ctx.Status($"{set?.Items.Count ?? 0} questions");
    }

    List<Question> Selected() => list.SelectedItems.Cast<ListViewItem>().Select(i => (Question)i.Tag).ToList();

    void ShowSelection()
    {
        var sel = Selected();
        Show(sel.Count == 1 ? sel[0] : null);
        if (sel.Count > 1) info.Text = $"{sel.Count} questions selected. Click \"Delete selected...\" (or press Delete) to delete them together; pick one to edit it.";
    }

    void Show(Question q)
    {
        loading = true;
        cur = q;
        file = null;
        texts.Rows.Clear();
        sounds.Items.Clear();
        title.Text = q?.Title ?? "";
        title.Enabled = q != null;
        question.Text = "";
        for (int i = 0; i < 4; i++) { answers[i].Text = ""; rights[i].Checked = false; }
        if (q != null)
        {
            var path = set.FileOf(q);
            info.Text = $"{q.Id}: {q.TypeName}, difficulty {q.Difficulty}, file {Path.GetRelativePath(ctx.Ws.DataDir, path)}";
            if (File.Exists(path))
            {
                file = ctx.Cache.Get(path);
                FillTexts(q);
                if (q.IsShortie)
                {
                    question.Text = Str(2);
                    for (int i = 0; i < 4; i++) answers[i].Text = Str((uint)(3 + i));
                }
                FillSounds(q);
            }
            else info.Text += "  (missing!)";
            if (q.Correct >= 1 && q.Correct <= 4) rights[q.Correct - 1].Checked = true;
        }
        else info.Text = "Pick a question.";
        qaBox.Enabled = q != null && q.IsShortie && file != null;
        qaBox.Text = q?.Type is 5 or 10 ? $"{q.TypeName}: question and answers (pick which answer is right; the caller is in the texts below)"
            : q == null || q.IsShortie ? "Question and answers (pick which answer is right)" : $"Question and answers (a {q.TypeName} keeps its texts differently: edit them below)";
        ShowKindEditor(q);
        ShowLines(q);
        loading = false;
    }

    void FillSounds(Question q)
    {
        sounds.Items.Clear();
        foreach (var r in file.Resources.Where(r => r.Data.Length >= 20 && Be.U16(r.Data, 0) == 1).OrderBy(r => r.Id))
        {
            string what = q.SoundLabel(r.Id);
            // A clip a switch turns off isn't played: the host's usual line is.
            if (q.HasFlags && Question.LineFlags.FirstOrDefault(l => l.clip == r.Id) is { bit: > 0 } lf && (q.Flags & lf.bit) == 0)
                what += " (off: not played)";
            sounds.Items.Add(new ListViewItem(new[] { r.Id.ToString(), what, Ui.Seconds(r.Data) }) { Tag = r });
        }
    }

    void ShowLines(Question q)
    {
        linesBox.Visible = q != null;
        if (q == null) return;
        difficulty.SelectedIndex = q.Difficulty is >= 1 and <= 3 ? q.Difficulty - 1 : -1;
        ShowValue(q);
        foreach (var c in lineFlags)
        {
            var l = ((int bit, uint clip, string label))c.Tag;
            c.Visible = q.HasFlags;
            c.Checked = (q.Flags & l.bit) != 0;
        }
        linesBox.Height = q.HasFlags ? 132 : 52;
    }

    void ShowValue(Question q) => value.Text = q.Type is 5 or 10 ? "(this kind is always worth $5,000)"
        : q.IsShortie ? $"worth ${q.Difficulty * 1000:N0} in round 1, ${q.Difficulty * 2000:N0} in round 2"
        : "(which slots of the game it can fill)";

    void DifficultyChanged()
    {
        if (loading || cur == null || difficulty.SelectedIndex < 0) return;
        int d = difficulty.SelectedIndex + 1;
        void Back() { loading = true; difficulty.SelectedIndex = cur.Difficulty is >= 1 and <= 3 ? cur.Difficulty - 1 : -1; loading = false; }
        if (d == cur.Difficulty) return;
        if (!ctx.CanEdit()) { Back(); return; }
        string problem;
        Cursor = Cursors.WaitCursor;
        try { problem = set.DifficultyProblem(cur, d); }
        finally { Cursor = Cursors.Default; }
        if (problem != null)
        {
            MessageBox.Show(this, problem, "Difficulty", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Back();
            return;
        }
        cur.Header.Data[8] = (byte)d;
        set.Headers.Dirty = true;
        ShowValue(cur);
        info.Text = $"{cur.Id}: {cur.TypeName}, difficulty {cur.Difficulty}, file {Path.GetRelativePath(ctx.Ws.DataDir, set.FileOf(cur))}";
        ctx.Status($"{cur.Id} is now difficulty {d}. Click Save to keep it.");
    }

    // Turning on one of the question's own clips needs the clip: the game plays it with no fallback.
    void FlagChanged(CheckBox c)
    {
        if (loading || cur == null || file == null) return;
        var l = ((int bit, uint clip, string label))c.Tag;
        void Back() { loading = true; c.Checked = (cur.Flags & l.bit) != 0; loading = false; }
        if (!ctx.CanEdit()) { Back(); return; }
        if (c.Checked && file.Get("snd ", l.clip) == null)
        {
            if (MessageBox.Show(this, $"{cur.Id} has no clip {l.clip} yet, and the game would stop when it tries to play it. Pick the audio for it now?",
                    "The host's lines", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) { Back(); return; }
            using var d = new OpenFileDialog { Filter = Ui.AudioFilter };
            if (d.ShowDialog(this) != DialogResult.OK) { Back(); return; }
            try
            {
                var like = file.OfType("snd ").FirstOrDefault()?.Data;
                file.Set("snd ", l.clip, Snd.FromFile(d.FileName, normalize.Checked, like));
            }
            catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't use that audio file"); Back(); return; }
        }
        cur.Flags = c.Checked ? cur.Flags | l.bit : cur.Flags & ~l.bit;
        set.Headers.Dirty = true;
        FillSounds(cur);
        ctx.Status($"{cur.Id}: {(c.Checked ? "plays" : "no longer plays")} clip {l.clip}{(c.Checked ? "" : " (the host's usual line instead)")}. Click Save to keep it.");
    }

    void FillTexts(Question q)
    {
        texts.Rows.Clear();
        foreach (var r in file.OfType("STR ").OrderBy(r => r.Id))
            texts.Rows.Add(r.Id.ToString(), q.TextLabel(r.Id, ctx.Ws.Game.Key), StrRes.Read(r.Data));
    }

    // Gibberish, Jack Attack, Dis or Dat and ThreeSome get their own editor in place of the Shortie one.
    void ShowKindEditor(Question q)
    {
        foreach (Control c in kindBox.Controls) c.Dispose();
        kindBox.Controls.Clear();
        int h = 0;
        var ed = q != null && file != null
            ? KindEditors.Build(q, file, ctx.Ws.ReadOnly, what =>
            {
                ctx.Status($"{q.Id}: changed {what}. Click Save to keep it.");
                if (q.Type == 3) FillTexts(q);
            }, out h)
            : null;
        if (ed == null)
        {
            kindBox.Visible = kindShown = false;
            qaBox.Visible = true;
            return;
        }
        kindBox.Text = $"{q.TypeName}{(ctx.Ws.ReadOnly ? " (the original game is read only: click \"New mod...\" to edit a copy)" : "")}";
        kindBox.Height = h;
        kindBox.Controls.Add(ed);
        kindBox.Visible = kindShown = true;
        qaBox.Visible = false;
    }

    string Str(uint id) { var d = file?.Get("STR ", id); return d == null ? "" : StrRes.Read(d).Replace("\n", "\r\n"); }

    void FieldEdited(uint id, TextBox box)
    {
        if (loading || cur == null || file == null) return;
        if (!ctx.CanEdit()) { loading = true; box.Text = Str(id); loading = false; return; }
        string text = box.Text.Replace("\r\n", "\n");
        file.Set("STR ", id, StrRes.Write(text));
        foreach (DataGridViewRow row in texts.Rows)
            if ((string)row.Cells[0].Value == id.ToString()) row.Cells[2].Value = text;
        ctx.Status($"{cur.Id}: changed {cur.TextLabel(id, ctx.Ws.Game.Key).ToLowerInvariant()}. Click Save to keep it.");
    }

    void RightChanged(int k)
    {
        if (loading || cur == null || !rights[k].Checked) return;
        if (!ctx.CanEdit())
        {
            loading = true;
            for (int i = 0; i < 4; i++) rights[i].Checked = i == cur.Correct - 1;
            loading = false;
            return;
        }
        cur.Correct = k + 1;
        set.Headers.Dirty = true;
        ctx.Status($"{cur.Id}: answer {k + 1} is now the right one. The host's own lines for the answers (\"Response to answer N\") still say what they said; replace them below if they give it away. Click Save to keep it.");
    }

    void TitleChanged()
    {
        if (loading || cur == null) return;
        if (!ctx.CanEdit()) { loading = true; title.Text = cur.Title; loading = false; return; }
        cur.Title = title.Text;
        set.Headers.Dirty = true;
        if (sameTitle.Checked && file?.Find("STR ", 1) != null && cur.IsShortie)
        {
            file.Set("STR ", 1, StrRes.Write(title.Text));
            foreach (DataGridViewRow row in texts.Rows)
                if ((string)row.Cells[0].Value == "1") row.Cells[2].Value = title.Text;
        }
        if (list.SelectedItems.Count > 0) list.SelectedItems[0].SubItems[2].Text = title.Text;
    }

    void TextEdited(int row)
    {
        if (row < 0 || file == null || cur == null) return;
        uint id = uint.Parse((string)texts.Rows[row].Cells[0].Value);
        string text = texts.Rows[row].Cells[2].Value as string ?? "";
        file.Set("STR ", id, StrRes.Write(text));
        loading = true;
        if (id == 2) question.Text = Str(2);
        if (id >= 3 && id <= 6) answers[id - 3].Text = Str(id);
        loading = false;
        ctx.Status($"{cur.Id}: changed {cur.TextLabel(id, ctx.Ws.Game.Key).ToLowerInvariant()}. Click Save to keep it.");
    }

    SrfArchive.Resource SelSound() => sounds.SelectedItems.Count > 0 ? sounds.SelectedItems[0].Tag as SrfArchive.Resource : null;

    void PlaySel() { var r = SelSound(); if (r != null) Player.PlaySnd(r.Data); }

    void ExportSel()
    {
        var r = SelSound();
        if (r == null) return;
        using var d = new SaveFileDialog { Filter = "WAV|*.wav", FileName = $"{cur.Id}_{r.Id}.wav" };
        if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(d.FileName, Snd.ToWav(r.Data));
    }

    void ReplaceSel()
    {
        var r = SelSound();
        if (r == null || !ctx.CanEdit()) return;
        using var d = new OpenFileDialog { Filter = Ui.AudioFilter };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            file.Set(r.Type, r.Id, Snd.FromFile(d.FileName, normalize.Checked, r.Data));
            sounds.SelectedItems[0].SubItems[2].Text = Ui.Seconds(r.Data);
            ctx.Status($"{cur.Id}: {cur.SoundLabel(r.Id).ToLowerInvariant()} replaced with {Path.GetFileName(d.FileName)}. Click Save to keep it.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't use that audio file"); }
    }

    // A new question starts as a copy of the selected one (same kind, difficulty and category set), so
    // the game treats it like its own; then it gets rewritten.
    // Adds a question of any kind the game has: blank (placeholders to write, the host silent) or a
    // copy of the selected one. It's made from a question of that kind, so the game treats it like one.
    void Duplicate()
    {
        if (!ctx.CanEdit()) return;
        var kinds = set.Items.GroupBy(q => q.TypeName).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
        using var f = new Form { Text = "Add question", Width = 500, Height = 290, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 110, Top = 12, Width = 360 };
        kind.Items.AddRange(kinds.ToArray());
        kind.SelectedItem = cur?.TypeName ?? kinds.FirstOrDefault();
        var blank = new RadioButton { Text = "Start blank: placeholder texts to write, the host's lines silent", Left = 12, Top = 48, Width = 460, Checked = true };
        var copy = new RadioButton { Text = cur != null ? $"Copy of the selected question {cur.Id} \"{cur.Title.Replace('\n', ' ')}\"" : "Copy of the selected question (pick one first)", Left = 12, Top = 74, Width = 460, Enabled = cur != null };
        var quiet = new CheckBox { Text = "Silence the copied lines (so the host doesn't read the old question)", Left = 30, Top = 100, Width = 440, Checked = true, Enabled = false };
        copy.CheckedChanged += (_, _) => { quiet.Enabled = copy.Checked; if (copy.Checked && cur != null) kind.SelectedItem = cur.TypeName; };
        kind.SelectedIndexChanged += (_, _) => { if (copy.Checked && cur != null && (string)kind.SelectedItem != cur.TypeName) blank.Checked = true; };
        var t = new TextBox { Text = set.FreeId() ?? "", Left = 110, Top = 136, Width = 80, CharacterCasing = CharacterCasing.Upper, MaxLength = 3 };
        var ok = new Button { Text = "Add", DialogResult = DialogResult.OK, Left = 314, Top = 196, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 395, Top = 196, Width = 75 };
        f.Controls.AddRange(new Control[]
        {
            new Label { Text = "Kind:", Left = 12, Top = 15, AutoSize = true }, kind, blank, copy, quiet,
            new Label { Text = "Its id:", Left = 12, Top = 139, AutoSize = true }, t,
            new Label { Text = "(three letters A-Z, not used yet)", Left = 198, Top = 139, AutoSize = true },
            ok, cancel,
        });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        if (f.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            ctx.Cache.SaveAll();
            var q = copy.Checked ? set.Duplicate(cur, t.Text.Trim(), quiet.Checked) : BlankGame.AddBlank(set, (string)kind.SelectedItem, t.Text.Trim(), cur);
            filter.Text = "";
            Fill();
            list.SelectedItems.Clear();
            foreach (ListViewItem it in list.Items)
                if (it.Tag == q) { it.Selected = true; it.EnsureVisible(); }
            ctx.Status($"Added {q.TypeName} {q.Id} ({set.Items.Count} of at most {QuestionSet.MaxQuestions}). Write it (category title at the top, then its parts), record the host's lines below if you like, then Save.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't add the question"); }
    }

    // Deletes the selected questions, except any the game can't do without (they stay, with why).
    void Delete()
    {
        var sel = Selected();
        if (sel.Count == 0 || !ctx.CanEdit()) return;
        QuestionSet.DeletePlan plan;
        Cursor = Cursors.WaitCursor;
        try { plan = set.PlanDelete(sel); }
        finally { Cursor = Cursors.Default; }
        string kept = plan.Blocked.Count == 0 ? "" :
            $"{plan.Blocked.Count} can't go without breaking the game, so they stay:\n" +
            string.Join("\n", plan.Blocked.Take(12).Select(b => $"  {b.q.Id} \"{b.q.Title.Replace('\n', ' ')}\": {b.why}")) +
            (plan.Blocked.Count > 12 ? $"\n  ... and {plan.Blocked.Count - 12} more" : "");
        if (plan.Ok.Count == 0)
        {
            MessageBox.Show(this, (sel.Count == 1 ? "This question" : "None of these") + $" can be deleted.\n\n{kept}\n\nYou can rewrite a question instead.",
                "Delete questions", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string msg = plan.Ok.Count == 1
            ? $"Delete question {plan.Ok[0].Id} \"{plan.Ok[0].Title.Replace('\n', ' ')}\" ({plan.Ok[0].TypeName})? Its file goes too."
            : $"Delete {plan.Ok.Count} questions and their files?";
        if (kept.Length > 0) msg += "\n\n" + kept;
        if (MessageBox.Show(this, msg, "Delete questions", MessageBoxButtons.YesNo, kept.Length > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            ctx.Cache.SaveAll();
            foreach (var path in set.Delete(plan.Ok)) ctx.Cache.Forget(path);
            Fill();
            Show(null);
            ctx.Status($"Deleted {plan.Ok.Count} question(s){(plan.Blocked.Count > 0 ? $", kept {plan.Blocked.Count} the game needs" : "")}. The game has {set.Items.Count} questions.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't delete the questions"); }
    }

    /// <summary>Ends any edit still open in a table (the texts, a Jack Attack's clues, a Dis or Dat's
    /// items), so it counts before saving, running or closing.</summary>
    public void Commit()
    {
        texts.EndEdit();
        void Walk(Control c)
        {
            if (c is DataGridView g) g.EndEdit();
            foreach (Control k in c.Controls) Walk(k);
        }
        Walk(kindBox);
    }

    public IEnumerable<string> SelfCheck()
    {
        if (set?.Headers == null) yield return "no QHeaders.srf";
        else if (set.Items.Count == 0) yield return "no questions";
        else
        {
            Show(set.Items[0]);
            if (texts.Rows.Count == 0) yield return $"question {set.Items[0].Id} shows no texts";
            // One question of every kind: the kinds with their own editor must show it.
            foreach (var q in set.Items.GroupBy(x => x.Type).Select(g => g.First()))
            {
                Show(q);
                bool own = q.Type is 2 or 3 or 4 or 12;
                if (own != kindShown || (own && kindBox.Controls.Count == 0)) yield return $"{q.Id} ({q.TypeName}): {(own ? "no" : "an unexpected")} editor of its own";
                else Console.WriteLine($"   {q.Id} {q.TypeName}: {(own ? "own editor" : "question and answers")}");
            }
            Show(null);
        }
    }
}
