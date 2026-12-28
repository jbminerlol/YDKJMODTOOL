using YDKJModTool.Core;

namespace YDKJModTool;

static class Program
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool FreeConsole();

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 1 && args[0] == "--selftest")
            return SelfTest.Run(args.Length > 1 ? args[1] : null, args.Length > 2 && args[2] != "-" ? args[2] : null, args.Length > 3 ? args[3] : null);
        if (args.Length >= 4 && args[0] == "--e2e")
            return SelfTest.EndToEnd(args[1], args[2], args[3]);
        if (args.Length >= 2 && args[0] == "--addblank")
            return SelfTest.AddBlanks(args[1], args.Length > 2 ? args[2] : "vol1");
        if (args.Length >= 4 && args[0] == "--introtest")
            return SelfTest.Intro(args[1], args[2], args[3]);
        if (args.Length >= 4 && args[0] == "--seguetest")
            return SelfTest.Segue(args[1], args[2], args[3]);
        if (args.Length >= 2 && args[0] == "--custommod")
            return SelfTest.CustomMod(args[1]);
        if (args.Length >= 1 && args[0] == "--modchecktest")
            return SelfTest.ModCheckTest();
        if (args.Length >= 1 && args[0] == "--blanktest")
            return SelfTest.Blank(args.Length > 1 ? args[1] : null);
        if (args.Length >= 3 && args[0] == "--checkmod")
            return SelfTest.CheckMod(args[1], args[2], args.Length > 3 && args[3] == "--repair");
        if (args.Length >= 2 && args[0] == "--fonttest")
            return SelfTest.Fonts(args[1]);
        if (args.Length >= 1 && args[0] == "--qtest")
            return SelfTest.AddDelete(args.Length > 1 ? args[1] : null, args.Length > 2 ? args[2] : null);
        // Started through "dotnet YDKJModTool.dll" (so security software that blocks unsigned programs
        // lets it write files): drop the console window dotnet opened.
        if (args.Length == 0 || !args[0].StartsWith("--")) FreeConsole();
        ApplicationConfiguration.Initialize();
        // One window at a time: two would each keep their own copy of a game's files and save over
        // each other's changes.
        string key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(Workspace.ToolDir.ToLowerInvariant())));
        using var single = new Mutex(true, "YDKJModTool-" + key, out bool first);
        if (!first && !(args.Length >= 1 && args[0] == "--uitest"))
        {
            MessageBox.Show("YDKJ Mod Tool is already open. Use that window (two windows would save over each other's changes).", "YDKJ Mod Tool");
            return 1;
        }
        if (args.Length >= 1 && args[0] == "--uitest")
        {
            using var f = new UI.MainForm { ShowInTaskbar = false, Opacity = 0 };
            f.Show();
            var problems = f.UiTest();
            foreach (var p in problems) Console.WriteLine("FAIL " + p);
            Console.WriteLine(problems.Count == 0 ? "RESULT OK" : $"RESULT {problems.Count} FAILED");
            f.Close();
            return problems.Count == 0 ? 0 : 1;
        }
        Application.Run(new UI.MainForm());
        return 0;
    }
}

/// <summary>Format checks against the real games (YDKJModTool --selftest gamesRoot [audio file]):
/// every SRF reads and rewrites byte for byte, every sound decodes, pictures decode and re-encode to
/// the same pixels, and an imported audio file round-trips.</summary>
static class SelfTest
{
    /// <summary>--e2e game audio modName: makes a mod of a game, rewrites its first Shortie (category,
    /// question text, Jack reading the question = the audio file) and saves it.</summary>
    public static int EndToEnd(string gameKey, string audio, string modName)
    {
        var root = Workspace.FindGamesRoot(null);
        var original = Workspace.Originals(root).FirstOrDefault(w => w.Game.Key == gameKey);
        if (original == null) { Console.WriteLine("game not found"); return 1; }
        var ws = Workspace.Mods().FirstOrDefault(w => w.ModName == modName && w.Game.Key == gameKey)
                 ?? Workspace.CreateMod(original, modName, Console.WriteLine);
        var set = new QuestionSet(ws);
        var q = set.Items.First(x => x.Type == 0 && x.Format == 1);
        q.Title = "Modded Category";
        set.Headers.Dirty = true;
        set.Headers.Save();
        var file = SrfArchive.Load(set.FileOf(q));
        file.Set("STR ", 1, StrRes.Write("Modded Category"));
        file.Set("STR ", 2, StrRes.Write("This question was changed by the YDKJ Mod Tool. Which answer is right?"));
        for (uint i = 0; i < 4; i++) file.Set("STR ", 3 + i, StrRes.Write(i == 3 ? "This one (answer 4)" : $"Not this one ({i + 1})"));
        q.Correct = 4;
        set.Headers.Dirty = true;
        set.Headers.Save();
        var old = file.Get("snd ", 3) ?? file.Resources.First(r => r.Data.Length > 20 && Be.U16(r.Data, 0) == 1 && r.Id == 3).Data;
        var type = file.Resources.First(r => r.Id == 3 && r.Data.Length > 20 && Be.U16(r.Data, 0) == 1).Type;
        file.Set(type, 3, Snd.FromFile(audio, true, old));
        file.Save();
        var back = SrfArchive.Load(set.FileOf(q));
        var snd = Snd.Decode(back.Get(type, 3), out var info);
        Console.WriteLine($"mod {ws.Root}");
        Console.WriteLine($"question {q.Id}: title \"{new QuestionSet(ws).Items.First(x => x.Id == q.Id).Title}\", text \"{StrRes.Read(back.Get("STR ", 2))}\", sound {type} 3 {info.Seconds:0.00}s {info.Encoding}");
        return snd == null ? 1 : 0;
    }

    /// <summary>--qtest [gamesRoot] [audio]: in a scratch copy of each game's files, adds a question (a
    /// silenced copy of a Shortie) and deletes it again, checking the headers, the exe's list and the
    /// files after each step; with an audio file, also adds and deletes a line of a sound group and a
    /// segue take.</summary>
    public static int AddDelete(string root, string audio)
    {
        root = Workspace.FindGamesRoot(root);
        int fails = 0;
        void Fail(string s) { fails++; Console.WriteLine("FAIL " + s); }
        string scratch = Path.Combine(Workspace.ToolDir, "qtest-scratch");
        foreach (var orig in Workspace.Originals(root))
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            var ws = new Workspace { Game = orig.Game, Root = scratch, ModName = "qtest" };
            Directory.CreateDirectory(ws.DataDir);
            var src = orig.Resolve("QHeaders.srf");
            if (!File.Exists(src)) { Console.WriteLine($"{orig.Game.Key}: no QHeaders.srf, skipped"); continue; }
            File.Copy(src, Path.Combine(ws.DataDir, "QHeaders.srf"));
            var tmpl = orig.Resolve("GameTmpl.srf");
            if (File.Exists(tmpl)) File.Copy(tmpl, Path.Combine(ws.DataDir, "GameTmpl.srf"));
            var origSet = new QuestionSet(orig);
            var pick = origSet.Items.FirstOrDefault(x => x.Type == 0 && File.Exists(origSet.FileOf(x)) && origSet.Linked(x).Count == 0 && origSet.ForcedBy(x).Count == 0);
            if (pick == null) { Fail($"{orig.Game.Key}: no Shortie to copy"); continue; }
            var qfile = origSet.FileOf(pick);
            var to = Path.Combine(ws.DataDir, Path.GetRelativePath(orig.DataDir, qfile));
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(qfile, to);

            var set = new QuestionSet(ws);
            int before = set.Items.Count;
            uint UsedCount(QuestionSet s, uint id, out bool has)
            {
                var d = s.Headers.Get("Used", 1);
                has = false;
                uint n = 0;
                for (int p = 0; d != null && p + 8 <= d.Length && Be.U32(d, p) != 0; p += 8, n++) has |= Be.U32(d, p) == id;
                return n;
            }
            uint usedBefore = UsedCount(set, 0, out _);
            string newId = set.FreeId();
            var q = set.Duplicate(set.Items.First(x => x.Id == pick.Id), newId, true);

            var re = new QuestionSet(ws);
            var back = re.Items.FirstOrDefault(x => x.Id == newId);
            uint usedAfter = UsedCount(re, q.Header.Id, out bool listed);
            string newFile = re.FileOf(back ?? q);
            if (back == null) Fail($"{orig.Game.Key}: {newId} not in QHeaders after adding");
            else
            {
                if (back.Title != pick.Title || back.Correct != pick.Correct || back.Type != pick.Type) Fail($"{orig.Game.Key}: {newId} header isn't a copy of {pick.Id}");
                if (!back.File.EndsWith(newId + Path.GetExtension(qfile), StringComparison.OrdinalIgnoreCase)) Fail($"{orig.Game.Key}: {newId} file path is {back.File}");
            }
            if (re.Items.Count != before + 1) Fail($"{orig.Game.Key}: {re.Items.Count} questions after adding, expected {before + 1}");
            if (re.Headers.Get("Used", 1) != null && (!listed || usedAfter != usedBefore + 1)) Fail($"{orig.Game.Key}: 'Used' list not updated ({usedBefore} -> {usedAfter}, listed {listed})");
            if (!File.Exists(newFile)) Fail($"{orig.Game.Key}: {newFile} not written");
            else
            {
                var a = SrfArchive.Load(newFile);
                var o = SrfArchive.Load(qfile);
                int loud = a.Resources.Count(r => r.Data.Length >= 20 && Be.U16(r.Data, 0) == 1 && !Off4.Looks(r.Data) && Snd.Decode(r.Data, out var i) != null && i.Seconds > 0.3);
                if (loud > 0) Fail($"{orig.Game.Key}: {loud} voice clips not silenced");
                if (!a.OfType("STR ").Select(r => StrRes.Read(r.Data)).SequenceEqual(o.OfType("STR ").Select(r => StrRes.Read(r.Data)))) Fail($"{orig.Game.Key}: texts not copied");
            }

            re.Delete(back ?? q);
            var gone = new QuestionSet(ws);
            uint usedEnd = UsedCount(gone, q.Header.Id, out bool still);
            if (gone.Items.Any(x => x.Id == newId) || gone.Items.Count != before) Fail($"{orig.Game.Key}: {newId} still in QHeaders after deleting");
            if (still || (gone.Headers.Get("Used", 1) != null && usedEnd != usedBefore)) Fail($"{orig.Game.Key}: 'Used' list not restored ({usedEnd}, listed {still})");
            if (File.Exists(newFile)) Fail($"{orig.Game.Key}: {Path.GetFileName(newFile)} not deleted");
            if (!File.Exists(to)) Fail($"{orig.Game.Key}: deleting {newId} took {pick.Id}'s file too");
            Console.WriteLine($"{orig.Game.Key}: added {newId} as a copy of {pick.Id} ({before} -> {before + 1} questions, 'Used' {usedBefore} -> {usedAfter}), deleted it ({gone.Items.Count}, 'Used' {usedEnd})");
            // Several at once: three new questions, then two more by their files (QHeaders.srf stays).
            var many = new QuestionSet(ws);
            var three = Enumerable.Range(0, 3).Select(_ => many.Duplicate(many.Items.First(x => x.Id == pick.Id), many.FreeId(), true)).ToList();
            var p3 = many.PlanDelete(three);
            var files3 = three.Select(many.FileOf).ToList();
            if (p3.Ok.Count != 3) Fail($"{orig.Game.Key}: only {p3.Ok.Count} of 3 copies can go: {string.Join("; ", p3.Blocked.Select(b => b.why))}");
            many.Delete(p3.Ok);
            var after3 = new QuestionSet(ws);
            if (after3.Items.Count != before || files3.Any(File.Exists) || UsedCount(after3, 0, out _) != usedBefore) Fail($"{orig.Game.Key}: deleting 3 at once left {after3.Items.Count} questions");
            var two = Enumerable.Range(0, 2).Select(_ => after3.Duplicate(after3.Items.First(x => x.Id == pick.Id), after3.FreeId(), true)).ToList();
            var fp = after3.PlanFileDelete(two.Select(after3.FileOf).Append(after3.Ws.Resolve("QHeaders.srf")));
            if (fp.Files.Count != 2 || fp.Questions.Count != 2 || fp.Blocked.Count != 1) Fail($"{orig.Game.Key}: file plan {fp.Files.Count} files, {fp.Questions.Count} questions, {fp.Blocked.Count} kept");
            after3.Delete(fp.Questions);
            var afterFiles = new QuestionSet(ws);
            if (afterFiles.Items.Count != before || fp.Files.Any(File.Exists) || !File.Exists(afterFiles.Ws.Resolve("QHeaders.srf")) || !File.Exists(to))
                Fail($"{orig.Game.Key}: deleting 2 files left {afterFiles.Items.Count} questions");
            Console.WriteLine($"   deleted 3 questions at once, then 2 by their files (QHeaders.srf kept): {afterFiles.Items.Count} questions");
            fails += Plans(origSet);
            fails += ContentRoundTrip(origSet);
            if (audio != null) fails += GroupsAndTakes(orig, scratch, audio);
        }
        if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
        Console.WriteLine(fails == 0 ? "RESULT OK" : $"RESULT {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>--addblank name [game]: in the mod "name" of a game (made if needed), one new blank
    /// question of every kind (as "Add question..." makes it), each filled in like a player would; a
    /// Shortie also gets difficulty 3 and its own reveal lead-in (clip 11, switch 0x02) if the layouts
    /// allow it. The mod must pass the crash check, with the game's saved question list emptied.</summary>
    public static int AddBlanks(string name, string game)
    {
        int fails = 0;
        var orig = Workspace.Originals(Workspace.FindGamesRoot(null)).First(w => w.Game.Key == game);
        var ws = Workspace.Mods().FirstOrDefault(w => w.ModName == name && w.Game.Key == game) ?? Workspace.CreateMod(orig, name, null);
        var set = new QuestionSet(ws);
        foreach (var kind in set.Items.Select(q => q.TypeName).Distinct().ToList())
        {
            var q = BlankGame.AddBlank(set, kind, set.FreeId("YAA"));
            var f = SrfArchive.Load(set.FileOf(q));
            switch (q.Type)
            {
                case 2:
                    QuestionContent.SetText(f, "Gibr", "Knew Gibber Ritch");
                    QuestionContent.SetText(f, "Ansr", "New gibberish");
                    QuestionContent.SetSpellings(f, QuestionContent.SpellingsFor("New gibberish"));
                    break;
                case 4:
                    QuestionContent.SetWords(f, "Root", Enumerable.Range(1, 7).Select(i => $"New clue {i}"));
                    QuestionContent.SetWords(f, "Mtch", Enumerable.Range(1, 7).Select(i => $"New match {i}"));
                    break;
                case 3:
                case 12:
                {
                    uint strId = q.Type == 3 ? 3u : 2u, ansId = q.Type == 3 ? 4u : 3u;
                    int labels = q.Type == 3 ? 2 : 3;
                    var strs = QuestionContent.PStrings(f, strId);
                    for (int i = 0; i < labels; i++) strs[i] = $"New choice {i + 1}";
                    for (int i = 0; i < 7; i++) strs[labels + i] = $"New item {i + 1}";
                    QuestionContent.SetPStrings(f, strId, strs);
                    QuestionContent.SetAnswers(f, ansId, Enumerable.Range(0, 7).Select(i => (i + 1) % labels + 1).ToList());
                    break;
                }
                default:
                    f.Set("STR ", 2, StrRes.Write($"A brand new {kind} question?"));
                    break;
            }
            string extra = "";
            if (q.Type == 0 && q.Format == 1)
            {
                // Difficulty 3 (when the layouts allow it) and its own reveal lead-in, clip 11.
                if (set.DifficultyProblem(q, 3) is string why) extra += $" difficulty kept: {why}";
                else { q.Header.Data[8] = 3; extra += " difficulty 3"; }
                f.Set("snd ", 11, Snd.FromFile(@"F:\AI BS\testaudio\heyhowyoudoin.wav", true, f.OfType("snd ").First().Data));
                q.Flags |= 0x02;
                set.Headers.Dirty = true;
                set.Headers.Save();
                extra += ", own reveal lead-in";
            }
            f.Save();
            Console.WriteLine($"{q.TypeName.ToUpperInvariant().Replace(' ', '_')} {q.Id} ({q.Title}){extra}");
        }
        if (!QuestionCache.Stale(ws, new QuestionSet(ws)) && QuestionCache.CachedIds(ws, new QuestionSet(ws).Headers) is { Count: > 0 }) { fails++; Console.WriteLine("FAIL the saved question list wasn't emptied"); }
        var issues = ModCheck.Run(ws, orig);
        foreach (var i in issues) { fails++; Console.WriteLine("FAIL " + i.What); }
        Console.WriteLine($"MOD {Path.GetDirectoryName(ws.Root)}");
        Console.WriteLine(fails == 0 ? "RESULT OK" : $"RESULT {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>--introtest game "video or picture" name: a mod "name" of a game all of whose openings
    /// (IntroMovies) are the video; it must pass the crash check, and putting the original back must
    /// give the original's files and code again (tried on a copy in memory). Leaves the mod.</summary>
    public static int Intro(string game, string file, string name)
    {
        int fails = 0;
        void Fail(string s) { fails++; Console.WriteLine("FAIL " + s); }
        var orig = Workspace.Originals(Workspace.FindGamesRoot(null)).First(w => w.Game.Key == game);
        var ws = Workspace.Mods().FirstOrDefault(w => w.ModName == name && w.Game.Key == game) ?? Workspace.CreateMod(orig, name, null);
        var slots = IntroMovies.For(ws);
        var a = SrfArchive.Load(ws.Resolve(slots[0].File));
        foreach (var s in slots) Console.WriteLine($"{s.Label}: {SegueMovie.Import(ws.Game.Palette, a, s, new[] { file }, true)}");
        a.Save();
        IntroMovies.Patch(ws, true);
        foreach (var s in slots)
        {
            var anim = s.Anim(a);
            int start = IntroMovies.StartNow(ws, s), n = SegueMovie.FrameCount(anim, start);
            Console.WriteLine($"   {n} frames from {start}, {s.SndType} lines: {a.OfType(s.SndType).Count()}");
            if (n < 1 || SegueMovie.Assemble(a, anim, ws.Game.Palette, start).Skip(n / 2).First().Px.All(x => x == 0)) Fail($"{s.Label} shows nothing");
        }
        foreach (var i in ModCheck.Run(ws, orig)) Fail(i.What);
        var o = SrfArchive.Load(orig.Resolve(slots[0].File));
        foreach (var s in slots) SegueMovie.Restore(a, o, s);
        foreach (var r in o.Resources) if (a.Get(r.Type, r.Id) is not { } d || !d.AsSpan().SequenceEqual(r.Data)) Fail($"{r.Type} {r.Id} isn't put back");
        if (a.Resources.Count != o.Resources.Count) Fail($"{a.Resources.Count} resources after putting back, the original has {o.Resources.Count}");
        if (game == "vol1")
        {
            IntroMovies.Patch(ws, false);
            if (!File.ReadAllBytes(GameFonts.Code(ws)).AsSpan().SequenceEqual(File.ReadAllBytes(GameFonts.Code(orig)))) Fail("the code isn't put back");
            IntroMovies.Patch(ws, true);
        }
        Console.WriteLine($"MOD {ws.Root}");
        Console.WriteLine(fails == 0 ? "RESULT OK" : $"RESULT {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>--seguetest game "video or picture" name: a mod "name" of a game whose question 1
    /// segues (every take) are the video, and their full pictures read back; the mod must pass the
    /// crash check. Leaves the mod (and sheet.png with every eighth frame) for playing it.</summary>
    public static int Segue(string game, string file, string name)
    {
        var orig = Workspace.Originals(Workspace.FindGamesRoot(null)).First(w => w.Game.Key == game);
        var ws = Workspace.Mods().FirstOrDefault(w => w.ModName == name && w.Game.Key == game) ?? Workspace.CreateMod(orig, name, null);
        var a = SrfArchive.Load(ws.Resolve("QNumbers.srf"));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var takes = SegueTakes.Slots(game, 1);
        Console.WriteLine($"{takes[0]}: {SegueMovie.Import(ws.Game.Palette, a, SegueMovie.Slot.Of(takes[0]), new[] { file }, true)}, {sw.ElapsedMilliseconds} ms");
        foreach (var t in takes.Skip(1)) SegueTakes.CopyTo(a, t, takes[0]);
        a.Save();
        a = SrfArchive.Load(a.Path);
        var anim = SegueTakes.Anim(a, takes[0]);
        int n = SegueMovie.FrameCount(anim);
        var some = SegueMovie.Assemble(a, anim, ws.Game.Palette).Where((_, i) => i % 24 == 0).ToList();
        using (var sheet = SegueMovie.Sheet(some, some.Count)) sheet.Save(Path.Combine(Path.GetDirectoryName(ws.Root), "sheet.png"));
        var issues = ModCheck.Run(ws, orig);
        foreach (var i in issues) Console.WriteLine("ISSUE " + i.What);
        Console.WriteLine($"{n} frames; {some.Count(p => p.Px.Any(x => x != 0))} of {some.Count} sampled frames show something; MOD {ws.Root}");
        Console.WriteLine(issues.Count == 0 && n > 0 ? "RESULT OK" : "RESULT FAILED");
        return issues.Count == 0 ? 0 : 1;
    }

    /// <summary>--custommod name: a mod of Vol 1 with a custom Shortie (new id, own category,
    /// question, answers, answer 2 right) and a rewritten Jack Attack, made the way the tool's pages
    /// make them; prints their ids for playing it in the port. The mod must pass the crash check.</summary>
    public static int CustomMod(string name)
    {
        var orig = Workspace.Originals(Workspace.FindGamesRoot(null)).First(w => w.Game.Key == "vol1");
        var existing = Workspace.Mods().FirstOrDefault(w => w.ModName == name && w.Game.Key == "vol1");
        var ws = existing ?? Workspace.CreateMod(orig, name, null);
        var set = new QuestionSet(ws);
        var template = set.Items.First(q => q.Type == 0 && q.Format == 1 && set.Linked(q).Count == 0);
        var q = set.Duplicate(template, set.FreeId("XAA"), true);
        q.Title = "Custom Category";
        set.Headers.Dirty = true;
        q.Correct = 2;
        set.Headers.Save();
        var f = SrfArchive.Load(set.FileOf(q));
        f.Set("STR ", 1, StrRes.Write("Custom Category"));
        f.Set("STR ", 2, StrRes.Write("Which of these was written in the YDKJ Mod Tool?"));
        string[] answers = { "Not this one", "This custom answer", "Nope", "Also nope" };
        for (uint i = 0; i < 4; i++) f.Set("STR ", 3 + i, StrRes.Write(answers[i]));
        f.Save();
        var ja = set.Items.First(x => x.Type == 4);
        var jf = SrfArchive.Load(set.FileOf(ja));
        QuestionContent.SetWords(jf, "Root", Enumerable.Range(1, 7).Select(i => $"Custom clue {i}"));
        QuestionContent.SetWords(jf, "Mtch", Enumerable.Range(1, 7).Select(i => $"Custom match {i}"));
        QuestionContent.SetWords(jf, "Dcoy", Enumerable.Range(1, 20).Select(i => $"Custom decoy {i}"));
        jf.Save();
        ja.Title = "Custom Theme";
        var gib = set.Items.First(x => x.Type == 2);
        var gf = SrfArchive.Load(set.FileOf(gib));
        QuestionContent.SetText(gf, "Gibr", "Ware Sick Hasty Mod Tool");
        QuestionContent.SetText(gf, "Ansr", "Where is the mod tool");
        QuestionContent.SetText(gf, "Gory", "Custom Gibberish");
        for (int i = 1; i <= 3; i++) QuestionContent.SetText(gf, $"Hnt{i}", $"Custom hint {i}");
        QuestionContent.SetSpellings(gf, QuestionContent.SpellingsFor("Where is the mod tool"));
        gf.Save();
        gib.Title = "Custom Gibberish";
        set.Headers.Dirty = true;
        set.Headers.Save();
        var issues = ModCheck.Run(ws, orig);
        foreach (var i in issues) Console.WriteLine("ISSUE " + i.What);
        Console.WriteLine($"MOD {Path.GetDirectoryName(ws.Root)}");
        Console.WriteLine($"SHORTIE {q.Id}");
        Console.WriteLine($"JACKATTACK {ja.Id}");
        Console.WriteLine($"GIBBERISH {gib.Id}");
        return issues.Count == 0 ? 0 : 1;
    }

    /// <summary>--modchecktest: in a scratch mod of Vol 1 (its files copied, so their dates match the
    /// original's), one number picture gets the literal run of one that crashed the exe; the check
    /// must find it (and only it among the pictures), and the repair must fix it.</summary>
    public static int ModCheckTest()
    {
        int fails = 0;
        void Fail(string s) { fails++; Console.WriteLine("FAIL " + s); }
        var orig = Workspace.Originals(Workspace.FindGamesRoot(null)).First(w => w.Game.Key == "vol1");
        string scratch = Path.Combine(Workspace.ToolDir, "modchecktest-scratch");
        if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
        var mod = new Workspace { Game = orig.Game, Root = Path.Combine(scratch, orig.Game.Folder), ModName = "modchecktest" };
        Directory.CreateDirectory(mod.Root);
        foreach (var name in new[] { "QHeaders.srf", "GameTmpl.srf", "QNumbers.srf", "TITLE.SRF" })
            File.Copy(orig.Resolve(name), Path.Combine(mod.Root, Path.GetFileName(orig.Resolve(name))));
        var path = mod.Resolve("QNumbers.srf");
        var a = SrfArchive.Load(path);
        var rl = new Rlep(a.Get("RLEP", unchecked((uint)-1000)));
        rl.Frames[0].Data.Body = new byte[] { 0x17, 1, 1, 0x10, 0x00 };  // a literal of one pixel, then the end
        a.Set("RLEP", unchecked((uint)-1000), rl.ToBytes());
        a.Save();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var issues = ModCheck.Run(mod, orig);
        var pics = issues.Where(i => i.What.Contains("RLEP")).ToList();
        Console.WriteLine($"check: {sw.ElapsedMilliseconds} ms, {issues.Count} issue(s): {string.Join(" / ", pics.Select(i => i.What))}");
        if (pics.Count != 1 || !pics[0].What.Contains("RLEP -1000")) Fail("the broken picture wasn't found (or others were)");
        ModCheck.Repair(pics);
        var again = ModCheck.Run(mod, orig).Where(i => i.What.Contains("RLEP")).ToList();
        if (again.Count > 0) Fail($"still broken after the repair: {again[0].What}");
        var fixedRl = new Rlep(SrfArchive.Load(path).Get("RLEP", unchecked((uint)-1000)));
        if (fixedRl.Check(fixedRl.Frames[0]) != null) Fail("the repaired frame doesn't pass the exe's rules");
        Directory.Delete(scratch, true);
        Console.WriteLine(fails == 0 ? "RESULT OK" : $"RESULT {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>--blanktest: a game "from scratch" (BlankGame) on a scratch copy of each game's
    /// questions: what's left must have its files, fill every layout as fully as the original does,
    /// keep titles apart, and say nothing of the old questions.</summary>
    public static int Blank(string only)
    {
        int fails = 0;
        void Fail(string s) { fails++; Console.WriteLine("FAIL " + s); }
        string scratch = Path.Combine(Workspace.ModsDir, $"blanktest-{Environment.ProcessId}");
        foreach (var orig in Workspace.Originals(Workspace.FindGamesRoot(null)).Where(w => only == null || w.Game.Key == only))
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            var origSet = new QuestionSet(orig);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var plan = BlankGame.Prepare(orig);
            var ws = Workspace.CreateMod(orig, Path.GetFileName(scratch), null, plan);
            int deleted = plan.Deleted, kept = plan.Kept;
            long made = sw.ElapsedMilliseconds;
            foreach (var issue in ModCheck.Run(ws, orig)) Fail($"{orig.Game.Key}: {issue.What}");
            if (ws.SrfFiles().Select(f => Path.GetRelativePath(ws.DataDir, f)).Any(f => f.EndsWith(".tmp"))) Fail($"{orig.Game.Key}: temporary files left");
            var set = new QuestionSet(ws);
            var gone = origSet.Items.Where(q => !set.Items.Any(x => x.Id == q.Id)).ToList();
            if (deleted + kept != origSet.Items.Count || set.Items.Count != kept) Fail($"{orig.Game.Key}: {deleted} deleted + {kept} kept of {origSet.Items.Count}");
            if (origSet.StarvedBy(gone) is { Count: > 0 } starved) Fail($"{orig.Game.Key}: the blank game starves {string.Join(", ", starved)}");
            if (set.Items.Any(q => !File.Exists(set.FileOf(q)))) Fail($"{orig.Game.Key}: a kept question has no file");
            if (set.Items.Select(q => q.Title).Distinct().Count() != set.Items.Count) Fail($"{orig.Game.Key}: two kept questions share a title");
            int loud = 0, oldText = 0, pics = 0, unblank = 0;
            var textTypes = new HashSet<string> { "STR ", "Gibr", "Ansr", "Gory", "Hnt1", "Hnt2", "Hnt3", "Root", "Mtch", "Dcoy", "STR#", "Wrds" };
            foreach (var q in set.Items)
            {
                var f = SrfArchive.Load(set.FileOf(q));
                var o = SrfArchive.Load(origSet.FileOf(origSet.Items.First(x => x.Id == q.Id)));
                loud += f.Resources.Count(r => r.Data.Length >= 20 && Be.U16(r.Data, 0) == 1 && !Off4.Looks(r.Data) && Snd.Decode(r.Data, out var i) != null && i.Seconds > 0.3);
                // Nothing of the old question may be left: every text, list and spelling differs from
                // the original's (but empty ones and the digit-only settings)...
                foreach (var r in o.Resources.Where(r => textTypes.Contains(r.Type)))
                {
                    string s = MacRoman.Decode(r.Data).Trim();
                    if (r.Type == "STR " && (s.Length == 0 || s.All(char.IsDigit))) continue;
                    if (r.Data.All(b => b == 0)) continue;
                    if (f.Get(r.Type, r.Id) is { } now && now.AsSpan().SequenceEqual(r.Data)) { oldText++; if (oldText <= 3) Console.WriteLine($"   left: {q.Id} {r.Type.Trim()} {r.Id} \"{s}\""); }
                }
                // ...and every picture is plain black.
                foreach (var r in f.Resources)
                {
                    if (r.Type == "RLEP")
                    {
                        var rl = new Rlep(r.Data);
                        foreach (var fr in rl.Frames) { pics++; if (rl.Check(fr) != null || rl.Decode(fr).Px.Any(p => p != 0xFF000000u)) unblank++; }
                    }
                    else if (orig.Game.Palette != null && Off4.Looks(r.Data) && !(r.Data.Length >= 20 && Be.U16(r.Data, 0) == 1 && Snd.Decode(r.Data, out _) != null))
                    {
                        var o4 = new Off4(r.Data);
                        for (int i = 0; i < o4.Images.Count; i++)
                        {
                            if (o4.Images[i].Glyph || o4.Images[i].W <= 0 || o4.Images[i].H <= 0) continue;
                            pics++;
                            if (o4.Decode(i, orig.Game.Palette).Px.Any(p => (p & 0xFFFFFF) != 0 && p >> 24 != 0)) unblank++;
                        }
                    }
                }
            }
            if (loud > 0) Fail($"{orig.Game.Key}: {loud} host lines not silenced");
            if (oldText > 0) Fail($"{orig.Game.Key}: {oldText} old texts left in kept questions");
            if (unblank > 0) Fail($"{orig.Game.Key}: {unblank} of {pics} pictures not blanked");
            var kinds = string.Join(", ", set.Items.GroupBy(q => q.TypeName).Select(g => $"{g.Count()} {g.Key}"));
            Console.WriteLine($"{orig.Game.Key}: from scratch in {made} ms: {deleted} deleted, {kept} blank kept ({kinds}), {pics} pictures blacked out");
        }
        if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
        Console.WriteLine(fails == 0 ? "RESULT OK" : $"RESULT {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>--checkmod "mods folder\mod name" game [--repair]: what in a mod would crash the
    /// game (and, with --repair, fixes it).</summary>
    public static int CheckMod(string modDir, string gameKey, bool repair)
    {
        var original = Workspace.Originals(Workspace.FindGamesRoot(null)).FirstOrDefault(w => w.Game.Key == gameKey);
        if (original == null) { Console.WriteLine("game not found"); return 1; }
        var mod = new Workspace { Game = original.Game, Root = Path.Combine(modDir, original.Game.Folder), ModName = Path.GetFileName(modDir) };
        var issues = ModCheck.Run(mod, original, Console.WriteLine);
        foreach (var i in issues) Console.WriteLine($"{(i.Fix != null ? "fixable" : "manual ")}  {i.What}");
        if (repair && issues.Count > 0)
        {
            var left = ModCheck.Repair(issues);
            var again = ModCheck.Run(mod, original);
            Console.WriteLine($"repaired {issues.Count - left.Count}; {again.Count} problem(s) left");
            foreach (var i in again) Console.WriteLine($"  left: {i.What}");
            return again.Count == 0 ? 0 : 1;
        }
        Console.WriteLine(issues.Count == 0 ? "RESULT OK" : $"RESULT {issues.Count} PROBLEM(S)");
        return issues.Count == 0 ? 0 : 1;
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int AddFontResourceEx(string file, uint flags, IntPtr reserved);
    [System.Runtime.InteropServices.DllImport("gdi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool RemoveFontResourceEx(string file, uint flags, IntPtr reserved);
    [System.Runtime.InteropServices.DllImport("gdi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr CreateFont(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr obj);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetTextFace(IntPtr dc, int n, System.Text.StringBuilder face);

    /// <summary>The face Windows gives the exe when it asks for "name" (with "file" added privately).</summary>
    static string WindowsFace(string file, string name)
    {
        AddFontResourceEx(file, 0x10, IntPtr.Zero);
        var dc = CreateCompatibleDC(IntPtr.Zero);
        var font = CreateFont(-24, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, name);
        var old = SelectObject(dc, font);
        var sb = new System.Text.StringBuilder(64);
        GetTextFace(dc, 64, sb);
        SelectObject(dc, old);
        DeleteObject(font);
        DeleteDC(dc);
        RemoveFontResourceEx(file, 0x10, IntPtr.Zero);
        return sb.ToString();
    }

    /// <summary>--fonttest someFont.ttf: in a scratch copy of Vol 1 and Sports (fonts and code), puts
    /// the font in place of each of the game's four and back, checking the file, the name the exe asks
    /// for, and that Windows hands out the new font under that name.</summary>
    public static int Fonts(string ttf)
    {
        int fails = 0;
        void Fail(string s) { fails++; Console.WriteLine("FAIL " + s); }
        string scratch = Path.Combine(Workspace.ToolDir, "fonttest-scratch");
        if (WindowsFace(ttf, "JmodNoSuchFont") == "JmodNoSuchFont") Fail("Windows answers any name: the check below proves nothing");
        foreach (var orig in Workspace.Originals(Workspace.FindGamesRoot(null)).Where(GameFonts.Has))
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            var ws = new Workspace { Game = orig.Game, Root = scratch, ModName = "fonttest" };
            Directory.CreateDirectory(GameFonts.Folder(ws));
            foreach (var s in GameFonts.Slots) File.Copy(GameFonts.FileOf(orig, s), Path.Combine(GameFonts.Folder(ws), Path.GetFileName(GameFonts.FileOf(orig, s))));
            File.Copy(GameFonts.Code(orig), Path.Combine(scratch, Path.GetFileName(GameFonts.Code(orig))));
            var code = File.ReadAllBytes(GameFonts.Code(ws));
            foreach (var s in GameFonts.Slots)
            {
                string file = GameFonts.FileOf(ws, s);
                if (Ttf.Family(File.ReadAllBytes(file)) != s.Name) Fail($"{orig.Game.Key}: {s.File} is \"{Ttf.Family(File.ReadAllBytes(file))}\", not {s.Name}");
                GameFonts.Replace(ws, s, ttf);
                var put = File.ReadAllBytes(file);
                string face = WindowsFace(file, s.ModName);
                using (var bm = UI.FontsPage.Render(put, 300, 100)) { }
                if (Ttf.Family(put) != s.ModName) Fail($"{orig.Game.Key}: {s.Label} renamed to \"{Ttf.Family(put)}\"");
                if (!GameFonts.IsReplaced(ws, s)) Fail($"{orig.Game.Key}: the exe doesn't ask for {s.ModName}");
                if (face != s.ModName) Fail($"{orig.Game.Key}: Windows gives \"{face}\" for {s.ModName}");
                var missing = Ttf.Missing(put, "ABCabc123?");
                GameFonts.Restore(ws, orig, s);
                if (GameFonts.IsReplaced(ws, s) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(File.ReadAllBytes(GameFonts.FileOf(orig, s)))) Fail($"{orig.Game.Key}: {s.Label} not put back");
                Console.WriteLine($"{orig.Game.Key}: {s.Label} -> {Ttf.Family(File.ReadAllBytes(ttf))} as \"{face}\" ({put.Length} bytes{(missing.Count > 0 ? $", missing {string.Join("", missing)}" : "")}), put back");
            }
            if (!File.ReadAllBytes(GameFonts.Code(ws)).AsSpan().SequenceEqual(code)) Fail($"{orig.Game.Key}: the exe isn't the same after putting every font back");
        }
        if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
        Console.WriteLine(fails == 0 ? "RESULT OK" : $"RESULT {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>Delete plans on the original's questions (nothing is written): any 50 at once, and
    /// every question. Whatever the plan lets go must leave every layout as full as before, and
    /// deleting everything must keep enough to play.</summary>
    static int Plans(QuestionSet set)
    {
        int fails = 0;
        void Fail(string s) { fails++; Console.WriteLine("FAIL " + s); }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var some = set.Items.Where((q, i) => i % (set.Items.Count / 50) == 0).Take(50).ToList();
        var a = set.PlanDelete(some);
        long t1 = sw.ElapsedMilliseconds;
        var all = set.PlanDelete(set.Items);
        long t2 = sw.ElapsedMilliseconds - t1;
        if (a.Ok.Count + a.Blocked.Count != some.Count || all.Ok.Count + all.Blocked.Count != set.Items.Count) Fail($"{set.Ws.Game.Key}: plans lose questions");
        if (all.Blocked.Count == 0) Fail($"{set.Ws.Game.Key}: deleting every question is allowed");
        foreach (var (name, p) in new[] { ("50 picked", a), ("all", all) })
            if (set.StarvedBy(p.Ok) is { Count: > 0 } starved) Fail($"{set.Ws.Game.Key}: the {name} plan starves {string.Join(", ", starved)}");
        if (set.StarvedBy(all.Ok.Concat(all.Blocked.Where(b => b.why.StartsWith("the game needs")).Take(1).Select(b => b.q))).Count == 0)
            Fail($"{set.Ws.Game.Key}: a question kept for the layouts isn't needed");
        var files = set.PlanFileDelete(new[] { set.FileOf(set.Items[0]), set.Ws.Resolve("QHeaders.srf"), set.Ws.Resolve("QNumbers.srf") });
        if (files.Blocked.Count(b => b.why.StartsWith("the game loads")) != 2) Fail($"{set.Ws.Game.Key}: QHeaders/QNumbers could be deleted");
        Console.WriteLine($"   {set.Layouts().Count} layouts; 50 picked: {a.Ok.Count} can go ({t1} ms); all {set.Items.Count}: {all.Ok.Count} can go, {all.Blocked.Count} kept ({t2} ms)" +
                          $"{(a.Blocked.Count > 0 ? $"; e.g. {a.Blocked[0].q.Id}: {a.Blocked[0].why}" : "")}");
        return fails;
    }

    /// <summary>Every part the kind editors show (Gibberish, Jack Attack, Dis or Dat, ThreeSome), read
    /// and written back unchanged, must come out byte for byte the same (in memory; nothing is saved).</summary>
    static int ContentRoundTrip(QuestionSet set)
    {
        int fails = 0, parts = 0, files = 0;
        void Fail(string s) { fails++; if (fails <= 12) Console.WriteLine("FAIL " + s); }
        foreach (var q in set.Items.Where(q => q.Type is 2 or 3 or 4 or 12))
        {
            var path = set.FileOf(q);
            if (!File.Exists(path)) continue;
            var f = SrfArchive.Load(path);
            files++;
            void Same(string type, uint id, Action write)
            {
                var before = f.Get(type, id);
                if (before == null) return;
                parts++;
                write();
                if (!f.Get(type, id).AsSpan().SequenceEqual(before)) Fail($"{set.Ws.Game.Key} {q.Id} {type.Trim()} {id} changes when written back ({before.Length} -> {f.Get(type, id).Length} bytes)");
                f.Set(type, id, before);
            }
            switch (q.Type)
            {
                case 2:
                    foreach (var t in new[] { "Gibr", "Ansr", "Gory", "Hnt1", "Hnt2", "Hnt3" })
                        Same(t, QuestionContent.Id, () => QuestionContent.SetText(f, t, QuestionContent.Text(f, t)));
                    Same("Wrds", QuestionContent.Id, () => QuestionContent.SetSpellings(f, QuestionContent.Spellings(f)));
                    break;
                case 4:
                    foreach (var (t, n) in new[] { ("Root", 7), ("Mtch", 7), ("Dcoy", 20) })
                        Same(t, QuestionContent.Id, () => QuestionContent.SetWords(f, t, QuestionContent.Words(f, t, n)));
                    break;
                case 3:
                case 12:
                    uint s = q.Type == 3 ? 3u : 2u, an = q.Type == 3 ? 4u : 3u;
                    Same("STR#", s, () => QuestionContent.SetPStrings(f, s, QuestionContent.PStrings(f, s)));
                    Same("ANS#", an, () => QuestionContent.SetAnswers(f, an, QuestionContent.Answers(f, an, 7)));
                    break;
            }
        }
        Console.WriteLine($"   {files} Gibberish/Jack Attack/Dis or Dat/ThreeSome files: {parts} parts read and written back{(fails == 0 ? " unchanged" : $", {fails} changed")}");
        return fails;
    }

    static int GroupsAndTakes(Workspace orig, string scratch, string audio)
    {
        int fails = 0;
        void Fail(string s) { fails++; Console.WriteLine("FAIL " + s); }
        string Copy(string file)
        {
            var to = Path.Combine(scratch, "groups", Path.GetFileName(file));
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(file, to, true);
            return to;
        }
        string key = orig.Game.Key;

        // A sound group the game picks from at random: add a line, then delete one of the originals.
        var src = orig.Resolve("JACKSND1.SRF");
        var path = Copy(src);
        var a = SrfArchive.Load(path);
        var type = a.Types.FirstOrDefault(t => SoundGroups.IsGroup(t) && !SoundGroups.AskedByNumber(t) && a.OfType(t).Count() >= 2);
        if (type == null) Fail($"{key}: no random sound group in {Path.GetFileName(src)}");
        else
        {
            int n = a.OfType(type).Count();
            var added = SoundGroups.Add(a, type, audio, true);
            a.Save();
            var b = SrfArchive.Load(path);
            if (b.OfType(type).Count() != n + 1 || Snd.Decode(b.Get(type, added.Id), out _) == null) Fail($"{key}: {type} line {added.Id} not added");
            var first = b.OfType(type).First();
            SoundGroups.Delete(b, first);
            b.Save();
            var c = SrfArchive.Load(path);
            if (c.OfType(type).Count() != n || c.Find(type, first.Id) != null || c.Find(type, added.Id) == null) Fail($"{key}: {type} line {first.Id} not deleted");
            var asked = c.Types.FirstOrDefault(SoundGroups.AskedByNumber);
            if (asked != null && SoundGroups.DeleteProblem(c, c.OfType(asked).First()) == null) Fail($"{key}: {asked} lets a line be deleted");
            Console.WriteLine($"   group {type} in {Path.GetFileName(src)}: {n} lines, added {added.Id} ({n + 1}), deleted {first.Id} ({c.OfType(type).Count()}){(asked != null ? $"; {asked} is kept whole" : "")}");
        }

        // Segue takes: delete take 1 of question 5 (it plays take 2), then give it its own audio again.
        path = Copy(orig.Resolve("QNumbers.srf"));
        a = SrfArchive.Load(path);
        var take = SegueTakes.Slots(key, 5).First(t => t.Index == 1);
        int distinct = SegueTakes.Distinct(key, a, 5);
        if (SegueTakes.DeleteProblem(key, a, take) is string p) { Fail($"{key}: can't delete {take}: {p}"); return fails; }
        var keep = SegueTakes.Delete(key, a, take);
        a.Save();
        a = SrfArchive.Load(path);
        if (SegueTakes.SameAs(key, a, take).All(t => t.Index != keep.Index) || SegueTakes.Distinct(key, a, 5) != distinct - 1
            || !SegueTakes.Anim(a, take).Data.AsSpan().SequenceEqual(SegueTakes.Anim(a, keep).Data))
            Fail($"{key}: {take} doesn't play take {keep.Index} after deleting");
        if (SegueTakes.DeleteProblem(key, a, keep) == null) Fail($"{key}: take {keep.Index} can be deleted though take 1 plays it");
        SegueTakes.Add(key, a, take, audio, true);
        a.Save();
        a = SrfArchive.Load(path);
        if (SegueTakes.SameAs(key, a, take).Count != 0 || SegueTakes.Distinct(key, a, 5) != distinct || Snd.Decode(SegueTakes.Sound(a, take).Data, out var info) == null)
            Fail($"{key}: {take} has no audio of its own after adding");
        else Console.WriteLine($"   segue {take}: {distinct} takes, deleted (plays take {keep.Index}), added back with {info.Seconds:0.00}s of audio");
        return fails;
    }

    public static int Run(string root, string audio, string only = null)
    {
        root = Workspace.FindGamesRoot(root);
        if (root == null) { Console.WriteLine("No games found"); return 1; }
        int fails = 0;
        void Fail(string s) { fails++; if (fails < 40) Console.WriteLine("FAIL " + s); }
        foreach (var ws in Workspace.Originals(root).Where(w => only == null || w.Game.Key == only))
        {
            int files = 0, same = 0, sounds = 0, badSnd = 0, pics = 0, picOk = 0, strs = 0, exeFrames = 0;
            foreach (var f in ws.SrfFiles())
            {
                SrfArchive a;
                byte[] orig = File.ReadAllBytes(f);
                try { a = SrfArchive.Parse(orig); }
                catch (Exception e) { Fail($"{f}: {e.Message}"); continue; }
                files++;
                var re = SrfArchive.Parse(a.ToBytes());
                if (re.Resources.Count == a.Resources.Count && re.Resources.Zip(a.Resources).All(x => x.First.Type == x.Second.Type && x.First.Id == x.Second.Id && x.First.Data.AsSpan().SequenceEqual(x.Second.Data))) same++;
                foreach (var r in a.Resources)
                {
                    if (r.Type == "STR ") strs++;
                    if (r.Data.Length >= 20 && Be.U16(r.Data, 0) == 1 && !Off4.Looks(r.Data))
                    {
                        sounds++;
                        if (Snd.Decode(r.Data, out _) == null) { badSnd++; Console.WriteLine($"  not a sound: {Path.GetFileName(f)} {r.Type} {r.Id} ({r.Data.Length} bytes)"); }
                    }
                    if (pics < 1500 && ws.Game.Palette != null && Off4.Looks(r.Data))
                    {
                        var o = new Off4(r.Data);
                        for (int i = 0; i < o.Images.Count && i < 3; i++)
                        {
                            if (o.Images[i].Glyph || o.Images[i].W <= 0) continue;
                            pics++;
                            var p = o.Decode(i, ws.Game.Palette);
                            if (o.Check(i) is string origBad) Fail($"{Path.GetFileName(f)} off4 {r.Id} image {i} (original): {origBad}");
                            var mine4 = new Off4(o.Replace(i, Off4.Encode(p, ws.Game.Palette)));
                            if (mine4.Check(i) is string bad4) Fail($"{Path.GetFileName(f)} off4 {r.Id} image {i} re-encoded: {bad4}");
                            var back = mine4.Decode(i, ws.Game.Palette);
                            if (back.Px.AsSpan().SequenceEqual(p.Px)) picOk++;
                            else Fail($"{Path.GetFileName(f)} off4 {r.Id} image {i} differs after re-encoding");
                        }
                    }
                    if (ws.Game.Palette == null && r.Type == "RLEP")
                    {
                        var rl = new Rlep(r.Data);
                        // Every original frame must be one the game's decoder takes as is.
                        foreach (var fr in rl.Frames)
                        {
                            exeFrames++;
                            if (rl.Check(fr) is string why) Fail($"{Path.GetFileName(f)} RLEP {r.Id} frame {fr.Index}: {why}");
                        }
                        if (pics >= 400) continue;
                        if (!rl.ToBytes().AsSpan().SequenceEqual(r.Data)) Fail($"{Path.GetFileName(f)} RLEP {r.Id} doesn't rewrite the same");
                        foreach (var fr in rl.Frames.Take(3))
                        {
                            pics++;
                            var p = rl.Decode(fr);
                            rl.ReplaceFrame(fr, p);
                            var back = new Rlep(rl.ToBytes());
                            var fr2 = back.Frames.First(x => x.Index == fr.Index);
                            if (back.Check(fr2) is string bad) Fail($"{Path.GetFileName(f)} RLEP {r.Id} frame {fr.Index} re-encoded: {bad}");
                            else if (back.Decode(fr2).Px.AsSpan().SequenceEqual(p.Px)) picOk++;
                            else Fail($"{Path.GetFileName(f)} RLEP {r.Id} frame {fr.Index} differs after re-encoding");
                        }
                    }
                }
            }
            var qs = new QuestionSet(ws);
            int missing = qs.Items.Count(q => !File.Exists(qs.FileOf(q)));
            Console.WriteLine($"{ws.Game.Key}: {files} srf ({same} read back the same), {sounds} sounds ({badSnd} unreadable), {strs} texts, " +
                              $"{picOk}/{pics} pictures re-encode, {(exeFrames > 0 ? $"{exeFrames} strip frames checked as the exe reads them, " : "")}{qs.Items.Count} questions ({missing} files missing)");
            if (same != files) Fail($"{ws.Game.Key}: {files - same} SRF files don't read back the same");
            if (badSnd > 0) Fail($"{ws.Game.Key}: {badSnd} sounds unreadable");
        }
        if (audio != null)
        {
            var snd = Snd.FromFile(audio, true);
            var back = Snd.Decode(snd, out var info);
            var src = AudioFile.Load(audio);
            double expect = (double)src.Samples.Length / src.Channels / src.Rate;
            Console.WriteLine($"audio: {Path.GetFileName(audio)} {expect:0.00}s -> snd {snd.Length} bytes, {info.Encoding} {info.Rate} Hz {info.Seconds:0.00}s");
            if (back == null || Math.Abs(info.Seconds - expect) > 0.05) Fail("imported audio doesn't round-trip");
        }
        Console.WriteLine(fails == 0 ? "RESULT OK" : $"RESULT {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }
}
