using YDKJModTool.Core;

namespace YDKJModTool.UI;

/// <summary>YDKJ.SET (the game's settings: volume, games played, ...) and, in the later four games, the
/// high-score list HiScore.dkj. Both live in the game's data folder.</summary>
sealed class SettingsPage : UserControl
{
    readonly Context ctx;
    readonly DataGridView set = Grid("Setting", "Value");
    readonly DataGridView scores = Grid("Name", "Score ($)", "Date (m/d/yy)");
    readonly GroupBox scoreBox = new() { Text = "High scores (HiScore.dkj)", Dock = DockStyle.Fill };
    readonly Label setInfo = new() { Dock = DockStyle.Top, Height = 40, Padding = new Padding(4) };

    static DataGridView Grid(params string[] cols)
    {
        var g = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = true, AllowUserToDeleteRows = true, RowHeadersVisible = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
        foreach (var c in cols) g.Columns.Add(c.Replace(" ", ""), c);
        return g;
    }

    public SettingsPage(Context c)
    {
        ctx = c;
        Dock = DockStyle.Fill;
        var setBox = new GroupBox { Text = "Settings (YDKJ.SET)", Dock = DockStyle.Left, Width = 520 };
        setBox.Controls.Add(set);
        setBox.Controls.Add(setInfo);
        setBox.Controls.Add(Ui.Row(Ui.Btn("Save settings", (_, _) => SaveSettings()), Ui.Btn("Reload", (_, _) => LoadGame())));
        scoreBox.Controls.Add(scores);
        scoreBox.Controls.Add(Ui.Row(Ui.Btn("Save high scores", (_, _) => SaveScores()), Ui.Btn("Clear list", (_, _) => scores.Rows.Clear())));
        foreach (var g in new[] { set, scores }) g.CellBeginEdit += (_, e) => { if (ctx.Ws != null && ctx.Ws.ReadOnly) { e.Cancel = true; ctx.CanEdit(); } };
        Controls.Add(scoreBox);
        Controls.Add(new Splitter { Dock = DockStyle.Left });
        Controls.Add(setBox);
    }

    string SetPath => ctx.Ws.Resolve("YDKJ.SET");
    string ScorePath => ctx.Ws.Resolve("HiScore.dkj");

    public void LoadGame()
    {
        set.Rows.Clear();
        foreach (var (k, v) in SettingsFile.Read(SetPath)) set.Rows.Add(k, v);
        setInfo.Text = File.Exists(SetPath) ? $"{Path.GetFileName(SetPath)} in the data folder. The game writes this as you play (volume, games played, ...)."
                                            : "The game hasn't written YDKJ.SET yet; it does once you play. You can add settings here.";
        scores.Rows.Clear();
        scoreBox.Enabled = ctx.Ws.Game.HasHighScores;
        scoreBox.Text = ctx.Ws.Game.HasHighScores ? "High scores (HiScore.dkj)" : "High scores (this game has no high-score list)";
        if (ctx.Ws.Game.HasHighScores)
            foreach (var (n, s, d) in HighScores.Read(ScorePath)) scores.Rows.Add(n, s.ToString(), d);
    }

    void SaveSettings()
    {
        if (!ctx.CanEdit()) return;
        set.EndEdit();
        var items = set.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow)
            .Select(r => ((r.Cells[0].Value as string ?? "").Trim(), (r.Cells[1].Value as string ?? "").Trim()));
        SettingsFile.Write(SetPath, items);
        ctx.Status("Settings saved.");
    }

    void SaveScores()
    {
        if (!ctx.CanEdit()) return;
        scores.EndEdit();
        var items = new List<(string, int, string)>();
        foreach (DataGridViewRow r in scores.Rows)
        {
            if (r.IsNewRow) continue;
            string name = (r.Cells[0].Value as string ?? "").Trim();
            if (name.Length == 0) continue;
            if (!int.TryParse((r.Cells[1].Value as string ?? "0").Replace(",", "").Replace("$", "").Trim(), out int score))
            {
                MessageBox.Show(this, $"\"{r.Cells[1].Value}\" isn't a number.");
                return;
            }
            items.Add((name, score, (r.Cells[2].Value as string ?? "").Trim()));
        }
        items.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        HighScores.Write(ScorePath, items);
        LoadGame();
        ctx.Status($"High scores saved ({Math.Min(items.Count, 10)} entries).");
    }
}
