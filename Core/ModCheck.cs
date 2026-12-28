namespace YDKJModTool.Core;

/// <summary>Finds what in a mod would make the game's own exe crash or stop, comparing it with the
/// original install, and repairs it: pictures the exe's decoder can't read (re-encoded from the
/// picture meant), questions a game layout needs (put back from the original), emptied sound groups
/// and lines the game asks for by number, missing segue takes, and fonts the exe can't find.</summary>
public static class ModCheck
{
    public sealed class Issue
    {
        public string What;
        public Action Fix;  // null: can't be repaired automatically
        public override string ToString() => What;
    }

    public static List<Issue> Run(Workspace mod, Workspace original, Action<string> progress = null)
    {
        var issues = new List<Issue>();
        if (mod.ReadOnly || original == null) return issues;
        string Rel(string f) => Path.GetRelativePath(mod.DataDir, f);

        // Files changed from the original (questions' own files included). A mod's copy keeps the
        // original's date, so a file of the same size and date is the original's and isn't read.
        var changed = new List<(string mine, string orig)>();
        foreach (var f in mod.SrfFiles())
        {
            var o = Path.Combine(original.DataDir, Rel(f));
            if (!File.Exists(o)) { changed.Add((f, null)); continue; }
            var a = new FileInfo(f);
            var b = new FileInfo(o);
            if (a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc) continue;
            if (a.Length != b.Length || !File.ReadAllBytes(f).AsSpan().SequenceEqual(File.ReadAllBytes(o))) changed.Add((f, o));
        }
        int n = 0;
        foreach (var (mine, orig) in changed)
        {
            if (++n % 20 == 0) progress?.Invoke($"Checking {n} of {changed.Count} changed files...");
            SrfArchive a;
            try { a = SrfArchive.Load(mine); }
            catch (Exception e) { issues.Add(new Issue { What = $"{Rel(mine)} can't be read ({e.Message})", Fix = orig == null ? null : () => File.Copy(orig, mine, true) }); continue; }
            var o = orig == null ? null : SrfArchive.Load(orig);
            CheckPictures(a, Rel(mine), issues);
            if (mod.Game.Palette != null) CheckOff4(a, o, Rel(mine), mod.Game.Palette, issues);
            if (o != null) CheckGroups(a, o, Rel(mine), issues);
            if (o != null && string.Equals(Path.GetFileName(mine), "QNumbers.srf", StringComparison.OrdinalIgnoreCase)) CheckTakes(mod.Game.Key, a, o, issues);
        }
        CheckQuestions(mod, original, issues);
        CheckFonts(mod, original, issues);
        // Vol 1 with a custom opening: the frames its code starts at must be there.
        if (IntroMovies.IsPatched(mod))
        {
            var slot = IntroMovies.For(mod)[0];
            if (slot.Anim(SrfArchive.Load(mod.Resolve(slot.File))) is not { } anim || SegueMovie.FrameCount(anim, slot.Start) == 0)
                issues.Add(new Issue { What = "the game's code starts a custom opening that isn't in INTRO1.SRF", Fix = () => IntroMovies.Patch(mod, false) });
        }
        return issues;
    }

    /// <summary>Repairs what can be repaired; returns what's left.</summary>
    public static List<Issue> Repair(List<Issue> issues)
    {
        var left = new List<Issue>();
        foreach (var i in issues)
        {
            if (i.Fix == null) { left.Add(i); continue; }
            try { i.Fix(); }
            catch (Exception e) { left.Add(new Issue { What = $"{i.What} (repair failed: {e.Message})" }); }
        }
        return left;
    }

    static void CheckPictures(SrfArchive a, string rel, List<Issue> issues)
    {
        foreach (var r in a.OfType("RLEP").ToList())
        {
            Rlep rl;
            try { rl = new Rlep(r.Data); } catch { continue; }
            var bad = rl.Frames.Select(f => (f, why: rl.Check(f))).Where(x => x.why != null).ToList();
            if (bad.Count == 0) continue;
            var res = r;
            issues.Add(new Issue
            {
                What = $"{rel} picture RLEP {(int)r.Id}: {bad.Count} frame(s) the game can't draw ({bad[0].why}) - this crashes the game",
                Fix = () =>
                {
                    var arch = SrfArchive.Load(a.Path);
                    var fixedRl = new Rlep(arch.Get("RLEP", res.Id));
                    if (fixedRl.Repair() == 0) throw new InvalidDataException("not a picture this tool wrote; replace it again");
                    arch.Set("RLEP", res.Id, fixedRl.ToBytes());
                    arch.Save();
                },
            });
        }
    }

    // The later games' pictures: only resources that differ from the original's are looked at.
    static void CheckOff4(SrfArchive a, SrfArchive o, string rel, uint[] palette, List<Issue> issues)
    {
        foreach (var r in a.Resources.Where(r => r.Type == "off4").ToList())
        {
            if (o?.Get(r.Type, r.Id) is { } was && was.AsSpan().SequenceEqual(r.Data)) continue;
            Off4 pic;
            try { pic = new Off4(r.Data); } catch { continue; }
            var bad = Enumerable.Range(0, pic.Images.Count).Where(i => !pic.Images[i].Glyph).Select(i => pic.Check(i)).Where(w => w != null).ToList();
            if (bad.Count == 0) continue;
            uint id = r.Id;
            issues.Add(new Issue
            {
                What = $"{rel} picture off4 {(int)id}: {bad.Count} image(s) the game can't draw ({bad[0]}) - this freezes or crashes the game",
                Fix = () =>
                {
                    var arch = SrfArchive.Load(a.Path);
                    var fixedPic = new Off4(arch.Get("off4", id)).Repair(palette) ?? throw new InvalidDataException("nothing to repair");
                    arch.Set("off4", id, fixedPic);
                    arch.Save();
                },
            });
        }
    }

    static void CheckGroups(SrfArchive a, SrfArchive o, string rel, List<Issue> issues)
    {
        foreach (var type in o.Types.Where(SoundGroups.IsGroup))
        {
            var mine = a.OfType(type).ToList();
            var need = SoundGroups.AskedByNumber(type)
                ? o.OfType(type).Where(r => a.Find(type, r.Id) == null).ToList()
                : mine.Count == 0 ? o.OfType(type).Take(1).ToList() : new List<SrfArchive.Resource>();
            if (need.Count == 0) continue;
            var path = a.Path;
            issues.Add(new Issue
            {
                What = mine.Count == 0 ? $"{rel}: sound group {type} is empty - the game stops when it needs a line from it"
                                       : $"{rel}: sound group {type} is missing line(s) {string.Join(", ", need.Select(r => r.Id))}, which the game asks for by number",
                Fix = () =>
                {
                    var arch = SrfArchive.Load(path);
                    foreach (var r in need) arch.Set(type, r.Id, (byte[])r.Data.Clone());
                    arch.Save();
                },
            });
        }
    }

    static void CheckTakes(string game, SrfArchive a, SrfArchive o, List<Issue> issues)
    {
        foreach (var t in SegueTakes.All(game, o))
        {
            if (SegueTakes.Missing(o, t) || !SegueTakes.Missing(a, t)) continue;
            var take = t;
            var path = a.Path;
            issues.Add(new Issue
            {
                What = $"QNumbers.srf: {take} is missing",
                Fix = () =>
                {
                    var arch = SrfArchive.Load(path);
                    foreach (var r in o.Resources.Where(r => (int)r.Id == take.AnimId && r.Type != "snd " || r.Type == "snd " && (int)r.Id == take.SndId))
                        if (arch.Find(r.Type, r.Id) == null) arch.Set(r.Type, r.Id, (byte[])r.Data.Clone());
                    arch.Save();
                },
            });
        }
    }

    static void CheckQuestions(Workspace mod, Workspace original, List<Issue> issues)
    {
        var set = new QuestionSet(mod);
        if (set.Headers == null) { issues.Add(new Issue { What = "QHeaders.srf is missing - the game can't start", Fix = () => File.Copy(original.Resolve("QHeaders.srf"), mod.Resolve("QHeaders.srf"), true) }); return; }
        // The exe's saved question list (CDQList.win) must match the questions the mod has, or it
        // offers deleted ones (a "bad disc" error) and never the added ones.
        if (!set.ListEndOk())
            issues.Add(new Issue
            {
                What = "the end of the game's question list (QHeaders.srf 'Used') doesn't give its length the way the originals do",
                Fix = () => new QuestionSet(mod).RewriteList(),
            });
        if (QuestionCache.Stale(mod, set))
            issues.Add(new Issue
            {
                What = "the game's saved question list (CDQList.win) still has the original's questions - it would offer deleted ones (the game says the disc is bad) and never your new ones",
                Fix = () => QuestionCache.Reset(mod),
            });
        var orig = new QuestionSet(original);
        // A Shortie told to play one of its own clips (header +0x94) must have it: the exe plays it
        // with no fallback. Only questions whose switches differ from the original's are opened.
        var origFlags = orig.Items.ToDictionary(q => q.Id, q => q.Flags);
        foreach (var q in set.Items.Where(q => q.HasFlags && (!origFlags.TryGetValue(q.Id, out int of) || of != q.Flags)))
        {
            var path = set.FileOf(q);
            if (!File.Exists(path)) continue;
            var f = SrfArchive.Load(path);
            var missing = Question.LineFlags.Where(l => (q.Flags & l.bit) != 0 && f.Get("snd ", l.clip) == null).ToList();
            if (missing.Count == 0) continue;
            var id = q.Id;
            int bits = missing.Aggregate(0, (b, l) => b | l.bit);
            issues.Add(new Issue
            {
                What = $"question {id} is set to play clip(s) {string.Join(", ", missing.Select(l => l.clip))} that its file doesn't have - the game stops when it gets there",
                Fix = () =>
                {
                    var s = new QuestionSet(mod);
                    var x = s.Items.First(y => y.Id == id);
                    x.Flags &= ~bits;
                    s.Headers.Dirty = true;
                    s.Headers.Save();
                },
            });
        }
        // Questions whose file is gone (deleted half-way): finish deleting them, except any the
        // layouts need, whose file comes back from the original.
        var orphans = set.Items.Where(q => !File.Exists(set.FileOf(q))).ToList();
        if (orphans.Count > 0)
        {
            var ids = orphans.Select(q => q.Id).ToList();
            issues.Add(new Issue
            {
                What = $"{orphans.Count} question(s) have no file ({string.Join(", ", ids.Take(8))}{(ids.Count > 8 ? ", ..." : "")}) - the game crashes if it picks one",
                Fix = () =>
                {
                    var s = new QuestionSet(mod);
                    var mine = s.Items.Where(q => ids.Contains(q.Id)).ToList();
                    var plan = s.PlanDelete(mine);
                    foreach (var (q, _) in plan.Blocked)
                    {
                        var from = orig.Items.FirstOrDefault(x => x.Id == q.Id);
                        if (from == null || !File.Exists(orig.FileOf(from))) throw new FileNotFoundException($"{q.Id} is needed and its file isn't in the original either");
                        Directory.CreateDirectory(Path.GetDirectoryName(s.FileOf(q)));
                        File.Copy(orig.FileOf(from), s.FileOf(q), true);
                    }
                    s.Delete(plan.Ok);
                },
            });
        }
        // Questions the original has and the mod doesn't: the layouts must still fill as fully.
        var have = new HashSet<string>(set.Items.Select(q => q.Id));
        var gone = orig.Items.Where(q => !have.Contains(q.Id)).ToList();
        if (gone.Count == 0) return;
        var needed = orig.PlanDelete(gone).Blocked.Select(b => b.q).ToList();
        if (needed.Count == 0) return;
        issues.Add(new Issue
        {
            What = $"{needed.Count} deleted question(s) are needed to fill the game layouts ({string.Join(", ", needed.Take(8).Select(q => q.Id))}{(needed.Count > 8 ? ", ..." : "")}) - without them the game can come up empty",
            Fix = () =>
            {
                var s = new QuestionSet(mod);
                foreach (var q in needed) s.Restore(orig, q);
            },
        });
    }

    static void CheckFonts(Workspace mod, Workspace original, List<Issue> issues)
    {
        if (!GameFonts.Has(original)) return;
        foreach (var slot in GameFonts.Slots)
        {
            string file = GameFonts.FileOf(mod, slot), want = GameFonts.IsReplaced(mod, slot) ? slot.ModName : slot.Name;
            string family;
            try { family = File.Exists(file) ? Ttf.Family(File.ReadAllBytes(file)) : null; }
            catch { family = null; }
            if (family == want) continue;
            var s = slot;
            issues.Add(new Issue
            {
                What = family == null ? $"font {slot.File} is missing or unreadable - the game won't start" : $"font {slot.File} is \"{family}\" but the game asks for \"{want}\"",
                Fix = () => GameFonts.Restore(mod, original, s),
            });
        }
    }
}
