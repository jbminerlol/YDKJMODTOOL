using YDKJModTool.Core;

namespace YDKJModTool.UI;

/// <summary>Editors for the question kinds that aren't Shorties: Gibberish, Jack Attack, Dis or Dat
/// and ThreeSome, each showing its parts as the game uses them. Every edit goes straight into the
/// question's file (kept open in the cache until Save).</summary>
static class KindEditors
{
    /// <summary>The editor for a question of this kind, or null (a Shortie-like one).</summary>
    public static Control Build(Question q, SrfArchive file, bool readOnly, Action<string> changed, out int height)
    {
        height = 0;
        switch (q.Type)
        {
            case 2: height = 330; return Gibberish(file, readOnly, changed);
            case 3: height = 300; return Choices(file, readOnly, changed, strId: 3, ansId: 4, labels: 2, both: true, prompt: 2);
            case 4: height = 360; return JackAttack(file, readOnly, changed);
            case 12: height = 300; return Choices(file, readOnly, changed, strId: 2, ansId: 3, labels: 3, both: false, prompt: 0);
            default: return null;
        }
    }

    static TextBox Box(string text, bool readOnly, int lines = 1) => new()
    {
        Text = text.Replace("\n", "\r\n"), ReadOnly = readOnly, Dock = DockStyle.Fill, Multiline = lines > 1,
        Height = lines > 1 ? 16 * lines + 8 : 23, ScrollBars = lines > 1 ? ScrollBars.Vertical : ScrollBars.None,
    };

    static TableLayoutPanel Table(int rows)
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = rows, AutoScroll = true };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return t;
    }

    static void Row(TableLayoutPanel t, int row, string label, Control c)
    {
        t.Controls.Add(new Label { Text = label, AutoSize = false, Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 0) }, 0, row);
        t.Controls.Add(c, 1, row);
    }

    static Control Gibberish(SrfArchive f, bool ro, Action<string> changed)
    {
        var t = Table(8);
        void Text(int row, string label, string type, int lines = 1)
        {
            var b = Box(QuestionContent.Text(f, type), ro, lines);
            b.TextChanged += (_, _) => { if (ro) return; QuestionContent.SetText(f, type, b.Text.Replace("\r\n", "\n")); changed(label.TrimEnd(':').ToLowerInvariant()); };
            Row(t, row, label, b);
        }
        Text(0, "Gibberish (on screen):", "Gibr", 2);
        Text(1, "Answer:", "Ansr");
        Text(2, "Category:", "Gory");
        Text(3, "Hint 1:", "Hnt1");
        Text(4, "Hint 2:", "Hnt2");
        Text(5, "Hint 3:", "Hnt3");
        var sp = Box(QuestionContent.Spellings(f), ro, 5);
        sp.TextChanged += (_, _) => { if (ro) return; QuestionContent.SetSpellings(f, sp.Text); changed("accepted spellings"); };
        Row(t, 6, "Accepted spellings:\n(a line per word of the answer, spellings split by |)", sp);
        t.RowStyles.Clear();
        for (int i = 0; i < 8; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var make = Ui.Btn("Make spellings from the answer", (_, _) =>
        {
            if (ro) return;
            sp.Text = QuestionContent.SpellingsFor(QuestionContent.Text(f, "Ansr"));
        });
        make.Enabled = !ro;
        Row(t, 7, "", new FlowLayoutPanel { AutoSize = true, Controls = { make, new Label { Text = "A typed answer is scored word by word against these spellings.", AutoSize = true, Padding = new Padding(0, 8, 0, 0) } } });
        return t;
    }

    static DataGridView Grid(bool ro) => new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        ReadOnly = ro, SelectionMode = DataGridViewSelectionMode.CellSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        EditMode = DataGridViewEditMode.EditOnEnter,
    };

    static Control JackAttack(SrfArchive f, bool ro, Action<string> changed)
    {
        var roots = QuestionContent.Words(f, "Root", 7);
        var matches = QuestionContent.Words(f, "Mtch", 7);
        var decoys = QuestionContent.Words(f, "Dcoy", 20);
        var g = Grid(ro);
        g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "#", FillWeight = 8, ReadOnly = true });
        g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Clue (stays on screen)", FillWeight = 46 });
        g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Its match (buzz in on this)", FillWeight = 46 });
        for (int i = 0; i < 7; i++) g.Rows.Add((i + 1).ToString(), roots[i], matches[i]);
        g.CellEndEdit += (_, e) =>
        {
            if (ro || e.RowIndex < 0) return;
            var list = e.ColumnIndex == 1 ? roots : matches;
            list[e.RowIndex] = g.Rows[e.RowIndex].Cells[e.ColumnIndex].Value as string ?? "";
            QuestionContent.SetWords(f, e.ColumnIndex == 1 ? "Root" : "Mtch", list);
            changed(e.ColumnIndex == 1 ? $"clue {e.RowIndex + 1}" : $"match {e.RowIndex + 1}");
        };
        var d = Box(string.Join("\n", decoys), ro, 8);
        d.TextChanged += (_, _) =>
        {
            if (ro) return;
            var l = d.Text.Replace("\r\n", "\n").Split('\n').Take(20).ToList();
            while (l.Count < 20) l.Add("");
            QuestionContent.SetWords(f, "Dcoy", l);
            changed("decoys");
        };
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        split.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        split.Controls.Add(new Label { Text = "The theme is the category title above. Seven clues, each with the one word that matches it:", AutoSize = true }, 0, 0);
        split.Controls.Add(new Label { Text = "20 decoys (wrong words), one a line:", AutoSize = true }, 1, 0);
        split.Controls.Add(g, 0, 1);
        split.Controls.Add(d, 1, 1);
        return split;
    }

    /// <summary>Dis or Dat (two choices, or both) and ThreeSome (three): the choices, then seven items
    /// each put in one of them.</summary>
    static Control Choices(SrfArchive f, bool ro, Action<string> changed, uint strId, uint ansId, int labels, bool both, uint prompt)
    {
        var strs = QuestionContent.PStrings(f, strId);
        while (strs.Count < labels + 7) strs.Add("");
        var ans = QuestionContent.Answers(f, ansId, 7);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        if (prompt != 0)
        {
            var p = new TextBox { Text = f.Get("STR ", prompt) is { } pd ? StrRes.Read(pd) : "", ReadOnly = ro, Width = 360 };
            p.TextChanged += (_, _) => { if (ro) return; f.Set("STR ", prompt, StrRes.Write(p.Text)); changed("question line"); };
            top.Controls.Add(new Label { Text = "Question line:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            top.Controls.Add(p);
        }
        var g = Grid(ro);
        string[] Options() => Enumerable.Range(0, labels).Select(i => $"{i + 1}: {strs[i]}").Concat(both ? new[] { "3: both" } : Array.Empty<string>()).ToArray();
        var col = new DataGridViewComboBoxColumn { HeaderText = "Goes in", FillWeight = 35, FlatStyle = FlatStyle.Flat };
        col.Items.AddRange(Options());
        for (int i = 0; i < labels; i++)
        {
            int k = i;
            var b = new TextBox { Text = strs[i], ReadOnly = ro, Width = 160 };
            b.TextChanged += (_, _) =>
            {
                if (ro) return;
                strs[k] = b.Text;
                QuestionContent.SetPStrings(f, strId, strs);
                // Keep the answer column's names in step.
                var opts = Options();
                col.Items.Clear();
                col.Items.AddRange(opts);
                for (int r = 0; r < 7; r++) g.Rows[r].Cells[2].Value = opts[Math.Clamp(ans[r] - 1, 0, opts.Length - 1)];
                changed($"choice {k + 1}");
            };
            top.Controls.Add(new Label { Text = $"Choice {i + 1}:", AutoSize = true, Padding = new Padding(8, 6, 0, 0) });
            top.Controls.Add(b);
        }
        g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "#", FillWeight = 7, ReadOnly = true });
        g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Item", FillWeight = 58 });
        g.Columns.Add(col);
        var opts0 = Options();
        for (int i = 0; i < 7; i++) g.Rows.Add((i + 1).ToString(), strs[labels + i], opts0[Math.Clamp(ans[i] - 1, 0, opts0.Length - 1)]);
        g.CurrentCellDirtyStateChanged += (_, _) => { if (g.IsCurrentCellDirty && g.CurrentCell is DataGridViewComboBoxCell) g.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        g.DataError += (_, e) => e.ThrowException = false;
        g.CellValueChanged += (_, e) =>
        {
            if (ro || e.RowIndex < 0) return;
            if (e.ColumnIndex == 1)
            {
                strs[labels + e.RowIndex] = g.Rows[e.RowIndex].Cells[1].Value as string ?? "";
                QuestionContent.SetPStrings(f, strId, strs);
                changed($"item {e.RowIndex + 1}");
            }
            else if (e.ColumnIndex == 2 && g.Rows[e.RowIndex].Cells[2].Value is string v && v.Length > 0 && v[0] is >= '1' and <= '3')
            {
                int a = v[0] - '0';
                if (ans[e.RowIndex] == a) return;
                ans[e.RowIndex] = a;
                QuestionContent.SetAnswers(f, ansId, ans);
                changed($"item {e.RowIndex + 1}'s answer");
            }
        };
        var panel = new Panel { Dock = DockStyle.Fill };
        panel.Controls.Add(g);
        panel.Controls.Add(top);
        return panel;
    }
}
