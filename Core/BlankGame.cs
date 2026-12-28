namespace YDKJModTool.Core;

/// <summary>Turns a fresh mod into a game "from scratch": every question the game can do without is
/// deleted, and the few it needs (asked for by name, or to fill every slot of its game layouts) are
/// blanked to placeholders with their host's lines silenced, ready to be written. Each keeps a category
/// title of its own, since a game never offers two categories with the same title.</summary>
public static class BlankGame
{
    /// <summary>What a from-scratch copy of a game is made of: the original's files to leave out, and
    /// the ones written in their blank form (by their path in the original).</summary>
    public sealed class Plan
    {
        public readonly HashSet<string> LeaveOut = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, byte[]> Written = new(StringComparer.OrdinalIgnoreCase);
        public int Deleted, Kept;
    }

    /// <summary>Works the blank game out in memory from the original; nothing is written.</summary>
    public static Plan Prepare(Workspace original, Action<string> progress = null)
    {
        var plan = new Plan();
        var set = new QuestionSet(original);
        progress?.Invoke("Working out which questions the game needs...");
        var drop = set.PlanDelete(set.Items.ToList()).Ok;
        foreach (var q in drop) plan.LeaveOut.Add(set.FileOf(q));
        set.Drop(drop);
        int n = 0;
        foreach (var q in set.Items.ToList())
        {
            if (++n % 20 == 0) progress?.Invoke($"Blanking {n} of {set.Items.Count} questions...");
            var path = set.FileOf(q);
            plan.LeaveOut.Remove(path);
            if (BlankFile(set, q) is { } f) plan.Written[path] = f.ToBytes();
        }
        plan.Written[set.Headers.Path] = set.Headers.ToBytes();
        // The exe's own question list and play history start out empty, so it builds them anew.
        foreach (var f in Directory.EnumerateFiles(original.Root, "*.win", SearchOption.AllDirectories))
            if (Path.GetFileName(f).ToLowerInvariant() is "cdqlist.win" or "bigqfile.win") plan.Written[f] = Array.Empty<byte>();
        plan.Deleted = drop.Count;
        plan.Kept = set.Items.Count;
        return plan;
    }

    /// <summary>A question to copy for a new one of a kind (Question.TypeName): "preferred" if it's of
    /// that kind, else one that stands alone (not half of a two-part category, not asked for by name
    /// by a game layout), so the copy fits the same slots of the game's layouts.</summary>
    public static Question TemplateFor(QuestionSet set, string kind, Question preferred = null)
    {
        if (preferred != null && preferred.TypeName == kind && set.Linked(preferred).Count == 0) return preferred;
        var forced = set.Forced();
        return set.Items.FirstOrDefault(q => q.TypeName == kind && set.Linked(q).Count == 0 && q.LeadsTo.Length == 0 && q.Follows.Length == 0 && !forced.ContainsKey(q.Id))
               ?? set.Items.FirstOrDefault(q => q.TypeName == kind);
    }

    /// <summary>Adds a blank question of a kind: a copy of TemplateFor's, blanked to placeholders.</summary>
    public static Question AddBlank(QuestionSet set, string kind, string id, Question preferred = null)
    {
        var from = TemplateFor(set, kind, preferred) ?? throw new InvalidOperationException($"This game has no {kind} question to start from.");
        var q = set.Duplicate(from, id, true);
        BlankQuestion(set, q);
        set.Headers.Dirty = true;
        set.Headers.Save();
        return q;
    }

    /// <summary>Blanks one question (its title, texts, pictures and host's lines) to placeholders; the
    /// caller saves QHeaders.srf.</summary>
    public static void BlankQuestion(QuestionSet set, Question q) => BlankFile(set, q)?.Save();

    static SrfArchive BlankFile(QuestionSet set, Question q)
    {
        string title = $"New category {q.Id}";
        q.Title = title;
        var path = set.FileOf(q);
        if (!File.Exists(path)) return null;
        var f = SrfArchive.Load(path);
        void S(uint id, string s) { if (f.Find("STR ", id) != null) f.Set("STR ", id, StrRes.Write(s)); }
        // Nothing of the old question stays: every text is emptied first (except ones that are only
        // digits, which are settings, like a Jack Attack's "1234765"), then the parts the game shows
        // get placeholders below.
        foreach (var r in f.OfType("STR ").ToList())
            if (StrRes.Read(r.Data) is { Length: > 0 } s && !s.All(char.IsDigit)) f.Set("STR ", r.Id, StrRes.Write(""));
        switch (q.Type)
        {
            case 0: case 1: case 5: case 10:
                S(1, title);
                S(2, "Write your question here.");
                for (uint i = 0; i < 4; i++) S(3 + i, $"Answer {i + 1}");
                // The caller (Fiber Optic Field Trip, Celebrity Collect Call) and a What's his name's clues.
                foreach (var r in f.OfType("STR ").Where(r => r.Id is >= 7 and <= 10).ToList())
                    if (q.TextLabel(r.Id, set.Ws.Game.Key) is var l && !l.StartsWith("Text ")) f.Set("STR ", r.Id, StrRes.Write($"({l})"));
                q.Correct = 1;
                if (f.Find("Wrds", QuestionContent.Id) != null) QuestionContent.SetSpellings(f, QuestionContent.SpellingsFor("Answer 1"));
                break;
            case 2:
                QuestionContent.SetText(f, "Gibr", "Write the gibberish here");
                QuestionContent.SetText(f, "Ansr", "Write the answer here");
                QuestionContent.SetText(f, "Gory", title);
                for (int i = 1; i <= 3; i++) QuestionContent.SetText(f, $"Hnt{i}", $"Hint {i}");
                QuestionContent.SetSpellings(f, QuestionContent.SpellingsFor("Write the answer here"));
                break;
            case 4:
                QuestionContent.SetWords(f, "Root", Enumerable.Range(1, 7).Select(i => $"Clue {i}"));
                QuestionContent.SetWords(f, "Mtch", Enumerable.Range(1, 7).Select(i => $"Match {i}"));
                QuestionContent.SetWords(f, "Dcoy", Enumerable.Range(1, 20).Select(i => $"Decoy {i}"));
                break;
            case 3:
            case 12:
            {
                uint strId = q.Type == 3 ? 3u : 2u, ansId = q.Type == 3 ? 4u : 3u;
                int labels = q.Type == 3 ? 2 : 3;
                S(1, title);
                if (q.Type == 3) S(2, "Choice 1 or Choice 2?");
                var strs = QuestionContent.PStrings(f, strId);
                var fresh = Enumerable.Range(1, labels).Select(i => $"Choice {i}").Concat(Enumerable.Range(1, 7).Select(i => $"Item {i}")).ToList();
                fresh.AddRange(strs.Skip(fresh.Count));
                QuestionContent.SetPStrings(f, strId, fresh);
                QuestionContent.SetAnswers(f, ansId, Enumerable.Range(0, 7).Select(i => i % labels + 1).ToList());
                break;
            }
            default:
                S(1, title);
                break;
        }
        // The host's lines would still read the old question: a moment of silence each.
        var quiet = Snd.EncodeIma4(new short[Snd.Rate / 4]);
        foreach (var r in f.Resources.ToList())
            if (r.Data.Length >= 20 && Be.U16(r.Data, 0) == 1 && !Off4.Looks(r.Data) && Snd.Decode(r.Data, out _) != null)
                f.Set(r.Type, r.Id, quiet);
            else if (BlankPictures(r.Type, r.Data, set.Ws.Game.Palette) is { } blank)
                f.Set(r.Type, r.Id, blank);
        return f;
    }

    /// <summary>The pictures of a Picture or Guest question (the later games' off4, Vol 1's RLEP) as
    /// plain black ones of the same size, so the game still finds a picture where it wants one; null
    /// when the resource holds no pictures. Font letters are left alone.</summary>
    static byte[] BlankPictures(string type, byte[] d, uint[] palette)
    {
        Picture Black(int w, int h) => new() { W = w, H = h, Px = Enumerable.Repeat(0xFF000000u, Math.Max(0, w * h)).ToArray() };
        if (type == "RLEP")
        {
            var rl = new Rlep(d);
            if (rl.Frames.Count == 0) return null;
            foreach (var fr in rl.Frames) rl.ReplaceFrame(fr, Black(fr.W, fr.H));
            return rl.ToBytes();
        }
        if (palette == null || !Off4.Looks(d)) return null;
        var o = new Off4(d);
        bool any = false;
        for (int i = 0; i < o.Images.Count; i++)
        {
            var e = o.Images[i];
            if (e.Glyph || e.W <= 0 || e.H <= 0) continue;
            d = o.Replace(i, Off4.Encode(Black(e.W, e.H), palette));
            o = new Off4(d);
            any = true;
        }
        return any ? d : null;
    }
}
