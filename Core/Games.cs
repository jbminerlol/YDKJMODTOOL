namespace YDKJModTool.Core;

/// <summary>The six classic games: where they live and what they keep where.</summary>
public sealed class GameInfo
{
    public string Key, Name, Folder, DataSub, Exe;
    public uint[] Palette;  // null: Vol 1 (its art carries its own colour tables)
    public bool HasHighScores;

    public static readonly GameInfo[] All =
    {
        new() { Key = "vol1", Name = "You Don't Know Jack (Vol. 1 XL)", Folder = "YDKJVOL1XL", DataSub = "", Exe = "YDKJV1.EXE" },
        new() { Key = "sports", Name = "You Don't Know Jack Sports", Folder = "YDKJ_SPORTS", DataSub = "Locker", Exe = "YDKJVS.EXE", Palette = Palettes.Sports },
        new() { Key = "vol2", Name = "You Don't Know Jack Volume 2", Folder = "YDKJ_VOL2", DataSub = "j2Itms", Exe = "YDKJV2.EXE", Palette = Palettes.Vol2, HasHighScores = true },
        new() { Key = "movies", Name = "You Don't Know Jack Movies", Folder = "YDKJ_MOVIES", DataSub = "Props", Exe = "YDKJVM.EXE", Palette = Palettes.Movies, HasHighScores = true },
        new() { Key = "tv", Name = "You Don't Know Jack Television", Folder = "YDKJ_TV", DataSub = "Stuff", Exe = "YDKJVT.EXE", Palette = Palettes.TV, HasHighScores = true },
        new() { Key = "vol3", Name = "You Don't Know Jack Volume 3", Folder = "YDKJ_VOL3", DataSub = "J3Items", Exe = "YDKJV3.EXE", Palette = Palettes.Vol3, HasHighScores = true },
    };

    public override string ToString() => Name;
}

/// <summary>A game to work on: an original install (read only) or a modded copy of one in the tool's
/// "Modded Games" folder (laid out like the originals: Modded Games\&lt;mod&gt;\&lt;game folder&gt;).</summary>
public sealed class Workspace
{
    public GameInfo Game;
    public string Root;      // the game's folder (exe + data)
    public string ModName;   // null for an original
    public bool ReadOnly => ModName == null;
    public string DataDir => Game.DataSub.Length == 0 ? Root : FindChild(Root, Game.DataSub);

    public override string ToString() => ModName == null ? $"{Game.Name} (original)" : $"{ModName}: {Game.Name}";

    public static string ToolDir => AppContext.BaseDirectory;
    public static string ModsDir => Path.Combine(ToolDir, "Modded Games");

    /// <summary>The folder that holds the original games: the setting, else the first parent of the tool
    /// that has one of them.</summary>
    public static string FindGamesRoot(string setting)
    {
        if (!string.IsNullOrEmpty(setting) && Directory.Exists(setting)) return setting;
        for (var d = new DirectoryInfo(ToolDir); d != null; d = d.Parent)
            if (GameInfo.All.Any(g => Directory.Exists(Path.Combine(d.FullName, g.Folder)))) return d.FullName;
        return null;
    }

    public static IEnumerable<Workspace> Originals(string gamesRoot)
    {
        if (gamesRoot == null) yield break;
        foreach (var g in GameInfo.All)
        {
            var dir = Path.Combine(gamesRoot, g.Folder);
            if (Directory.Exists(dir)) yield return new Workspace { Game = g, Root = dir };
        }
    }

    public static IEnumerable<Workspace> Mods()
    {
        if (!Directory.Exists(ModsDir)) yield break;
        foreach (var m in Directory.GetDirectories(ModsDir).OrderBy(x => x))
            foreach (var g in GameInfo.All)
            {
                var dir = Path.Combine(m, g.Folder);
                if (Directory.Exists(dir)) yield return new Workspace { Game = g, Root = dir, ModName = Path.GetFileName(m) };
            }
    }

    /// <summary>A child folder by name, ignoring case (the discs mix cases).</summary>
    public static string FindChild(string dir, string name)
    {
        if (Directory.Exists(dir))
            foreach (var d in Directory.GetDirectories(dir))
                if (string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase)) return d;
        return Path.Combine(dir, name);
    }

    /// <summary>A file in the data folder by its game path ("QFold21:FAA.srf" or "TITLE.SRF").</summary>
    public string Resolve(string gamePath)
    {
        var parts = gamePath.TrimStart('*').Split(':', StringSplitOptions.RemoveEmptyEntries);
        string dir = DataDir;
        for (int i = 0; i < parts.Length - 1; i++) dir = FindChild(dir, parts[i]);
        string file = parts.Length > 0 ? parts[^1] : "";
        if (Directory.Exists(dir))
            foreach (var f in Directory.GetFiles(dir))
                if (string.Equals(Path.GetFileName(f), file, StringComparison.OrdinalIgnoreCase)) return f;
        return Path.Combine(dir, file);
    }

    // What belongs to the PC port in the Vol 1 folder (not part of the original game).
    static readonly HashSet<string> PortOnly = new(StringComparer.OrdinalIgnoreCase) { "port", "YDKJ_Port.exe", "YDKJ_Random.exe", "SDL3.dll" };

    /// <summary>Copies an original game into Modded Games\&lt;name&gt;\&lt;folder&gt;.
    /// "blank" (BlankGame.Plan) makes it a game from scratch: its files are left out or written in
    /// their blank form, so nothing is deleted or overwritten afterwards (security software stops an
    /// unsigned program that does that to many files).</summary>
    public static Workspace CreateMod(Workspace original, string name, Action<string> progress, BlankGame.Plan blank = null)
    {
        var dest = Path.Combine(ModsDir, name, original.Game.Folder);
        if (Directory.Exists(dest)) throw new IOException($"The mod \"{name}\" already has {original.Game.Name}.");
        var files = new List<string>();
        void Walk(string d)
        {
            foreach (var f in Directory.GetFiles(d))
                if (!(d == original.Root && PortOnly.Contains(Path.GetFileName(f)))) files.Add(f);
            foreach (var s in Directory.GetDirectories(d))
                if (!(d == original.Root && PortOnly.Contains(Path.GetFileName(s)))) Walk(s);
        }
        Walk(original.Root);
        int n = 0;
        try
        {
            foreach (var f in files)
            {
                if (++n % 50 == 0) progress?.Invoke($"Copying {original.Game.Name}: {n} of {files.Count} files");
                if (blank != null && blank.LeaveOut.Contains(f)) continue;
                var to = Path.Combine(dest, Path.GetRelativePath(original.Root, f));
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                if (blank != null && blank.Written.TryGetValue(f, out var bytes)) File.WriteAllBytes(to, bytes);
                else File.Copy(f, to);
            }
        }
        catch
        {
            // Don't leave half a game behind under that name (the folder is this call's own).
            try { Directory.Delete(dest, true); } catch { }
            throw;
        }
        return new Workspace { Game = original.Game, Root = dest, ModName = name };
    }

    public IEnumerable<string> SrfFiles() =>
        Directory.Exists(DataDir)
            ? Directory.EnumerateFiles(DataDir, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".srf", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            : Enumerable.Empty<string>();
}
