using System.Diagnostics;
using YDKJModTool.Core;

namespace YDKJModTool.UI;

/// <summary>What the pages share: the game being worked on and its open archives.</summary>
sealed class Context
{
    public Workspace Ws;
    public readonly ArchiveCache Cache = new();
    public Action<string> Status = _ => { };
    public Func<IWin32Window> Owner;
    public Func<Workspace> Original;  // the original install of the game being worked on
    public Func<Func<Action<string>, string>, Task<string>> Work;  // runs slow work off the window's thread
    public Action QuestionsChanged = () => { };  // questions came or went outside the Questions tab

    /// <summary>Edits go to modded copies only; an original is read only.</summary>
    public bool CanEdit()
    {
        if (Ws == null) return false;
        if (!Ws.ReadOnly) return true;
        MessageBox.Show(Owner(), "This is the original game, which the tool never changes.\n\nClick \"New mod...\" to make a modded copy of it, then edit the copy.",
            "YDKJ Mod Tool", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }
}

public sealed class MainForm : Form
{
    readonly Context ctx = new();
    readonly ComboBox games = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
    readonly Label banner = new() { Dock = DockStyle.Top, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };
    readonly StatusStrip status = new();
    readonly ToolStripStatusLabel statusText = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    readonly QuestionsPage questions;
    readonly FilesPage files;
    readonly SettingsPage settings;
    readonly FilesPage segues;
    readonly FontsPage fonts;
    readonly IntroPage intros;
    string gamesRoot;

    public MainForm()
    {
        Text = "YDKJ Mod Tool - JBMinerlol made this tool";
        Width = 1280;
        Height = 820;
        StartPosition = FormStartPosition.CenterScreen;
        ctx.Status = s => statusText.Text = s;
        ctx.Owner = () => this;
        ctx.Original = () => ctx.Ws == null ? null : Workspace.Originals(gamesRoot).FirstOrDefault(w => w.Game == ctx.Ws.Game);
        status.Items.Add(statusText);

        var top = Ui.Row(new Label { Text = "Game:", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, games,
            Ui.Btn("New mod...", async (_, _) => await NewMod()),
            Ui.Btn("Save", (_, _) => SaveAll()),
            Ui.Btn("Run game", async (_, _) => await RunGame()),
            mineFirst,
            Ui.Btn("Check mod", async (_, _) => await CheckMod(false)),
            Ui.Btn("Open folder", (_, _) => OpenFolder()),
            Ui.Btn("Games folder...", (_, _) => PickGamesRoot()),
            Ui.Btn("Help", (_, _) => Help()));
        questions = new QuestionsPage(ctx);
        files = new FilesPage(ctx);
        settings = new SettingsPage(ctx);
        segues = new FilesPage(ctx, true);
        fonts = new FontsPage(ctx);
        intros = new IntroPage(ctx);
        ctx.QuestionsChanged = () => questions.LoadGame();
        ctx.Work = work => Busy(work);
        tabs.TabPages.Add(new TabPage("Questions") { Controls = { questions } });
        tabs.TabPages.Add(new TabPage("Segues (question numbers)") { Controls = { segues } });
        tabs.TabPages.Add(new TabPage("Intro") { Controls = { intros } });
        tabs.TabPages.Add(new TabPage("Sounds, pictures & files") { Controls = { files } });
        tabs.TabPages.Add(new TabPage("Fonts") { Controls = { fonts } });
        tabs.TabPages.Add(new TabPage("Settings & high scores") { Controls = { settings } });
        Controls.Add(tabs);
        Controls.Add(banner);
        Controls.Add(top);
        Controls.Add(status);

        games.SelectedIndexChanged += (_, _) => Open(games.SelectedItem as Workspace);
        FormClosing += (_, e) =>
        {
            if (busy)
            {
                MessageBox.Show(this, "The tool is still working (see the bottom of the window). Close it when that's done.", "YDKJ Mod Tool");
                e.Cancel = true;
                return;
            }
            if (Unsaved())
            {
                var r = MessageBox.Show(this, "Save your changes first?", "YDKJ Mod Tool", MessageBoxButtons.YesNoCancel);
                if (r == DialogResult.Cancel) e.Cancel = true;
                else if (r == DialogResult.Yes) SaveAll();
            }
            Player.Stop();
        };
        gamesRoot = Workspace.FindGamesRoot(ReadConfig());
        Reload(null);
    }

    bool busy;
    // "Run game" makes the game offer the mod's own questions first (QuestionCache.PreferMine).
    readonly CheckBox mineFirst = new() { Text = "My questions first", AutoSize = true, Checked = true, Padding = new Padding(0, 6, 0, 0) };

    /// <summary>Runs slow work (copying a game, checking or repairing a mod, a game from scratch) off
    /// the window's thread, so the window keeps answering Windows while it runs; the controls are off
    /// meanwhile and the work's progress shows at the bottom.</summary>
    async Task<T> Busy<T>(Func<Action<string>, T> work)
    {
        busy = true;
        foreach (Control c in Controls) if (c != status) c.Enabled = false;
        UseWaitCursor = true;
        try
        {
            return await Task.Run(() => work(s => { if (IsHandleCreated) BeginInvoke((Action)(() => ctx.Status(s))); }));
        }
        finally
        {
            foreach (Control c in Controls) c.Enabled = true;
            UseWaitCursor = false;
            busy = false;
        }
    }

    // Whether anything isn't saved yet, counting an edit still open in a table.
    bool Unsaved()
    {
        questions.Commit();
        return ctx.Cache.Dirty.Any();
    }

    static string ConfigPath => Path.Combine(Workspace.ToolDir, "games-folder.txt");
    static string ReadConfig() => File.Exists(ConfigPath) ? File.ReadAllText(ConfigPath).Trim() : null;

    void Reload(Workspace select)
    {
        var list = Workspace.Mods().Concat(Workspace.Originals(gamesRoot)).ToList();
        games.Items.Clear();
        foreach (var w in list) games.Items.Add(w);
        int i = select == null ? -1 : list.FindIndex(w => w.Root == select.Root);
        if (games.Items.Count > 0) games.SelectedIndex = Math.Max(0, i);
        else
        {
            banner.Text = "No games found. Click \"Games folder...\" and pick the folder that holds YDKJVOL1XL, YDKJ_VOL2, ...";
            banner.BackColor = Color.MistyRose;
        }
    }

    void Open(Workspace ws)
    {
        if (ws == null || ws == ctx.Ws) return;
        if (Unsaved() && MessageBox.Show(this, "Save the changes to the current game first?", "YDKJ Mod Tool", MessageBoxButtons.YesNo) == DialogResult.Yes)
            SaveAll();
        Player.Stop();
        ctx.Cache.Clear();
        ctx.Ws = ws;
        banner.Text = ws.ReadOnly
            ? $"{ws.Game.Name}: the original (read only). Click \"New mod...\" to make a copy you can change."
            : $"Mod \"{ws.ModName}\": {ws.Game.Name}, in {ws.Root}. Run the game from here with \"Run game\".";
        banner.BackColor = ws.ReadOnly ? Color.LightYellow : Color.Honeydew;
        Cursor = Cursors.WaitCursor;
        try
        {
            questions.LoadGame();
            files.LoadGame();
            settings.LoadGame();
            segues.LoadGame();
            fonts.LoadGame();
            intros.LoadGame();
            ctx.Status($"{ws}");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't open the game"); }
        finally { Cursor = Cursors.Default; }
    }

    // A new mod: a copy of the game picked as its base, as it is or "from scratch" (BlankGame).
    async Task NewMod()
    {
        var originals = Workspace.Originals(gamesRoot).ToList();
        if (originals.Count == 0) { MessageBox.Show(this, "No original games were found."); return; }
        using var f = new Form { Text = "New mod", Width = 520, Height = 300, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var nameBox = new TextBox { Text = "My Jack Mod", Left = 12, Top = 30, Width = 480 };
        var baseBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 12, Top = 82, Width = 480 };
        foreach (var o in originals) baseBox.Items.Add(o);
        baseBox.SelectedIndex = Math.Max(0, originals.FindIndex(o => o.Game == ctx.Ws?.Game));
        var scratch = new CheckBox
        {
            Text = "Start from scratch: no questions of the original. The game keeps only the few it can't run without, " +
                   "blanked for you to write (their host's lines silenced); add the rest with \"Add question...\".",
            Left = 12, Top = 116, Width = 480, Height = 54,
        };
        var ok = new Button { Text = "Make it", DialogResult = DialogResult.OK, Left = 336, Top = 214, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 417, Top = 214, Width = 75 };
        f.Controls.AddRange(new Control[]
        {
            new Label { Text = "A name for your mod:", Left = 12, Top = 10, AutoSize = true }, nameBox,
            new Label { Text = "Game to use as its base (the mod is a full copy of it):", Left = 12, Top = 62, AutoSize = true }, baseBox,
            scratch, ok, cancel,
        });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        if (f.ShowDialog(this) != DialogResult.OK) return;
        var name = Ui.SafeName(nameBox.Text);
        if (string.IsNullOrEmpty(name)) return;
        var original = (Workspace)baseBox.SelectedItem;
        bool fromScratch = scratch.Checked;
        try
        {
            var (ws, done) = await Busy(progress =>
            {
                var blank = fromScratch ? BlankGame.Prepare(original, progress) : null;
                var ws = Workspace.CreateMod(original, name, progress, blank);
                string done = $"Made the mod \"{name}\" of {original.Game.Name} ({ws.Root}).";
                if (fromScratch)
                {
                    done = $"Made \"{name}\" from scratch on {original.Game.Name}: {blank.Deleted} questions left out, {blank.Kept} blank ones kept that the game needs. " +
                           "Write those (search \"New category\"), then add your own with \"Add question...\".";
                }
                return (ws, done);
            });
            Reload(ws);
            ctx.Status(done);
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't make the mod"); }
    }

    void SaveAll()
    {
        if (ctx.Ws == null || ctx.Ws.ReadOnly) return;
        try
        {
            questions.Commit();
            int n = ctx.Cache.SaveAll();
            ctx.Status(n == 0 ? "Nothing to save." : $"Saved {n} file(s).");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't save"); }
    }

    /// <summary>Checks the mod for anything that would crash the game and offers to repair it.
    /// Returns false when the user cancels (or, before running, wants to stop).</summary>
    async Task<bool> CheckMod(bool beforeRun)
    {
        if (ctx.Ws == null) return false;
        if (ctx.Ws.ReadOnly)
        {
            if (!beforeRun) MessageBox.Show(this, "This is the original game; there's nothing to check.", "Check mod");
            return true;
        }
        if (Unsaved()) SaveAll();
        var mod = ctx.Ws;
        var original = ctx.Original();
        List<ModCheck.Issue> issues;
        try
        {
            ctx.Status("Checking the mod for anything that would crash the game...");
            issues = await Busy(progress => ModCheck.Run(mod, original, progress));
        }
        catch (Exception e)
        {
            MessageBox.Show(this, e.Message, "Couldn't check the mod");
            return beforeRun;
        }
        if (issues.Count == 0)
        {
            ctx.Status("Checked the mod: nothing in it should crash the game.");
            if (!beforeRun) MessageBox.Show(this, "Nothing in this mod should crash the game.", "Check mod");
            return true;
        }
        string list = string.Join("\n", issues.Take(15).Select(i => "- " + i.What)) + (issues.Count > 15 ? $"\n- ... and {issues.Count - 15} more" : "");
        var answer = MessageBox.Show(this,
            $"{issues.Count} thing(s) in this mod would make the game crash or stop:\n\n{list}\n\nRepair them now? (Pictures are re-encoded the way the game reads them, and anything the game needs comes back from the original.)" +
            (beforeRun ? "\n\nYes: repair, then run. No: run anyway. Cancel: don't run." : ""),
            "Check mod", beforeRun ? MessageBoxButtons.YesNoCancel : MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer == DialogResult.Cancel) return false;
        if (answer == DialogResult.No) return beforeRun;
        ctx.Status("Repairing the mod...");
        var left = await Busy(_ => ModCheck.Repair(issues));
        // The repair wrote files the pages may have open: read everything again.
        var ws = ctx.Ws;
        ctx.Ws = null;
        Open(ws);
        if (left.Count > 0)
        {
            MessageBox.Show(this, "These couldn't be repaired automatically:\n\n" + string.Join("\n", left.Take(15).Select(i => "- " + i.What)), "Check mod", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return !beforeRun || MessageBox.Show(this, "Run the game anyway?", "Check mod", MessageBoxButtons.YesNo) == DialogResult.Yes;
        }
        ctx.Status($"Repaired {issues.Count} problem(s); the mod should run now.");
        return true;
    }

    async Task RunGame()
    {
        if (ctx.Ws == null || busy) return;
        if (Unsaved()) SaveAll();
        if (!await CheckMod(true)) return;
        if (mineFirst.Checked && !ctx.Ws.ReadOnly)
        {
            try
            {
                var mod = ctx.Ws;
                var original = ctx.Original();
                int n = await Busy(_ => QuestionCache.PreferMine(mod, original));
                if (n > 0) ctx.Status($"The game offers your {n} question(s) first.");
            }
            catch (Exception e) { MessageBox.Show(this, e.Message, "My questions first"); }
        }
        var exe = Directory.GetFiles(ctx.Ws.Root).FirstOrDefault(f => string.Equals(Path.GetFileName(f), ctx.Ws.Game.Exe, StringComparison.OrdinalIgnoreCase));
        if (exe == null) { MessageBox.Show(this, $"{ctx.Ws.Game.Exe} isn't in {ctx.Ws.Root}."); return; }
        try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = ctx.Ws.Root, UseShellExecute = true }); }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Couldn't start the game"); return; }
        await BringGameToFront(ctx.Ws.Root);
    }

    /// <summary>The games stand still while another window is the active one, and the exe is only a
    /// launcher for the real one (a .jbg), which Windows then doesn't always make active. Finds its
    /// window (up to 20 seconds) and activates it.</summary>
    async Task BringGameToFront(string root)
    {
        ctx.Status("Starting the game...");
        for (int i = 0; i < 80; i++)
        {
            await Task.Delay(250);
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    IntPtr w;
                    try
                    {
                        if (p.MainWindowHandle == IntPtr.Zero || !(p.MainModule?.FileName ?? "").StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                        w = p.MainWindowHandle;
                    }
                    catch { continue; }  // a process of someone else's
                    SetForegroundWindow(w);
                    ctx.Status("The game is running. (It stands still while another window is active: click it to go on.)");
                    return;
                }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);

    void OpenFolder()
    {
        if (ctx.Ws != null) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ctx.Ws.Root}\"") { UseShellExecute = true });
    }

    void PickGamesRoot()
    {
        using var d = new FolderBrowserDialog { Description = "The folder that holds your games (YDKJVOL1XL, YDKJ_VOL2, YDKJ_MOVIES, ...)", SelectedPath = gamesRoot ?? "" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        gamesRoot = d.SelectedPath;
        File.WriteAllText(ConfigPath, gamesRoot);
        Reload(null);
    }

    void Help() => MessageBox.Show(this,
        "JBMinerlol made this tool.\n\n" +
        "YDKJ Mod Tool changes the original You Don't Know Jack games (Vol. 1 XL, Sports, Vol. 2, Movies, TV, Vol. 3).\n\n" +
        "1. Pick a game and click \"New mod...\": the tool copies the whole game (exe and all) into its \"Modded Games\" folder. Your real game folders are never changed.\n" +
        "2. Edit the copy: questions (category titles, question and answers, which answer is right; add new ones or delete them), any sound or line of the host's (replace it with your own WAV or MP3; where the game picks a random line of a group, add lines or delete them), the segues between questions (the host announcing each question number and the big number animations; delete a take or add it back with your audio), pictures (export to PNG, edit, put back), the fonts of Vol. 1 XL and Sports, settings and high scores.\n" +
        "3. Click Save, then \"Run game\" to play your mod with the game's own exe.\n\n" +
        "Sounds you import are converted to the games' format (22 kHz mono IMA4). Pictures are matched to the game's colours; a replacement must keep its size (it is scaled if not).",
        "YDKJ Mod Tool");

    /// <summary>Paints every page for every game (no window shown); returns the problems.</summary>
    public List<string> UiTest()
    {
        var problems = new List<string>();
        foreach (var w in games.Items.Cast<Workspace>().ToList())
        {
            try
            {
                Open(w);
                foreach (TabPage t in tabs.TabPages)
                {
                    tabs.SelectedTab = t;
                    using var bmp = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
                    DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                }
                problems.AddRange(questions.SelfCheck().Select(p => $"{w}: {p}"));
                problems.AddRange(files.SelfCheck().Select(p => $"{w}: {p}"));
                problems.AddRange(segues.SegueCheck().Select(p => $"{w}: {p}"));
                problems.AddRange(intros.SelfCheck().Select(p => $"{w}: {p}"));
                problems.AddRange(fonts.SelfCheck().Select(p => $"{w}: {p}"));
                Console.WriteLine($"ok {w}");
            }
            catch (Exception e) { problems.Add($"{w}: {e.GetType().Name} {e.Message}"); }
        }
        return problems;
    }
}
