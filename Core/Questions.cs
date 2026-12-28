namespace YDKJModTool.Core;

/// <summary>A question: its header in QHeaders.srf ('qhdr', one resource per question, id = "AAA\0")
/// and its own SRF file, which holds its texts ('STR ', C strings in Mac Roman) and voice clips.
/// Header: +0x02 id (4) +0x06 set +0x07 intro +0x08 difficulty +0x09 type +0x0a topic +0x0b format
/// +0x10 category title (64) +0x50 file ("*QFold1:AAA.srf", 64) +0x92 correct answer (1-4).</summary>
public sealed class Question
{
    public SrfArchive.Resource Header;
    public string Id => MacRoman.Decode(Header.Data, 2, 4);
    public int Type => Header.Data.Length > 9 ? Header.Data[9] : 0;
    public int Format => Header.Data.Length > 0xb ? Header.Data[0xb] : 0;
    public int Difficulty => Header.Data.Length > 8 ? Header.Data[8] : 0;

    /// <summary>Header +0x94: which of the question's own clips a Shortie plays instead of the
    /// host's generic lines (all six games: Vol 1 0x435ef8, Vol 2 shortie.cpp loadSounds).</summary>
    public int Flags
    {
        get => Header.Data.Length > 0x94 ? Header.Data[0x94] : 0;
        set { if (Header.Data.Length > 0x94) Header.Data[0x94] = (byte)value; }
    }

    public bool HasFlags => Header.Data.Length > 0x94 && IsShortie;

    /// <summary>The switches of Flags: the bit, the clip it plays, and what it is.</summary>
    public static readonly (int bit, uint clip, string label)[] LineFlags =
    {
        (0x80, 2, "Its own extra lead-in (clip 2), not the host's usual one"),
        (0x20, 7, "Unique dialogue for answer 1 (clip 7)"),
        (0x10, 8, "Unique dialogue for answer 2 (clip 8)"),
        (0x08, 9, "Unique dialogue for answer 3 (clip 9)"),
        (0x04, 10, "Unique dialogue for answer 4 (clip 10)"),
        (0x40, 6, "A line after any answer (clip 6)"),
        (0x02, 11, "Its own reveal lead-in (clip 11), not \"the answer was...\""),
        (0x01, 12, "Its own reveal of the right answer (clip 12), in place of the answer's line"),
    };
    public char Set => (char)Header.Data[6];
    public char Topic => (char)Header.Data[0xa];
    public int Size => Be.U16(Header.Data, 0);
    public string LeadsTo => Header.Data.Length >= 0x9e ? MacRoman.Decode(Header.Data, 0x96, 4) : "";
    public string Follows => Header.Data.Length >= 0x9e ? MacRoman.Decode(Header.Data, 0x9a, 4) : "";
    public string File => MacRoman.Decode(Header.Data, 0x50, 64);

    public string Title
    {
        get => MacRoman.Decode(Header.Data, 0x10, 64);
        set => PutString(0x10, 64, value);
    }

    public int Correct
    {
        get => Header.Data.Length > 0x92 ? Header.Data[0x92] : 0;
        set { if (Header.Data.Length > 0x92) Header.Data[0x92] = (byte)value; }
    }

    void PutString(int at, int size, string s)
    {
        var b = MacRoman.Encode(s);
        int n = Math.Min(b.Length, size - 1);
        Array.Clear(Header.Data, at, size);
        Array.Copy(b, 0, Header.Data, at, n);
    }

    public string TypeName => Type switch
    {
        0 => Format switch
        {
            2 => "Fill in the blank",
            3 => "What's his name",
            4 => "Picture",
            5 => "Audio",
            6 => "Guest",
            _ => "Shortie",
        },
        1 => "Shortie (part 2)",
        2 => "Gibberish",
        3 => "Dis or Dat",
        4 => "Jack Attack",
        5 => "Fiber Optic Field Trip",
        10 => "Celebrity Collect Call",
        12 => "ThreeSome",
        _ => $"Type {Type}",
    };

    public bool IsShortie => Type == 0 || Type == 1 || Type == 5 || Type == 10;

    /// <summary>What a question file's texts are, for the kinds whose layout is known ("game" picks
    /// between the two Fiber Optic Field Trip layouts: Vol 1 and Sports have a place first).</summary>
    public string TextLabel(uint id, string game = null)
    {
        bool early = game is "vol1" or "sports";
        if (IsShortie)
        {
            string caller = Type switch
            {
                5 when early => id switch { 7 => "Field trip: the place", 8 => "Caller's town", 9 => "Caller's area code", 10 => "Caller's name", _ => null },
                5 => id switch { 7 => "Caller's town", 8 => "Caller's area code", 9 => "Caller's name", _ => null },
                10 => id switch { 7 => "Caller's town", 8 => "Caller's area code", 9 => "Celebrity's name", _ => null },
                0 when Format == 3 => id is >= 7 and <= 10 ? $"Clue {id - 6}" : null,
                _ => null,
            };
            if (caller != null) return caller;
            return id switch
            {
                1 => "Category title (question screen)",
                2 => "Question",
                3 => "Answer 1",
                4 => "Answer 2",
                5 => "Answer 3",
                6 => "Answer 4",
                0x12 or 0x13 => "Alternate title",
                0x14 => "Gag text",
                _ => $"Text {id}",
            };
        }
        return (Type, id) switch
        {
            (3, 1) or (12, 1) => "Category title",
            (3, 2) => "Question line",
            _ => $"Text {id}",
        };
    }

    public string SoundLabel(uint id)
    {
        if (IsShortie)
            return id switch
            {
                1 => "Host reads the category",
                2 => "Extra lead-in",
                3 => "Host reads the question",
                5 => "Host reads the answers",
                6 => "Response (any answer)",
                7 => "Response to answer 1",
                8 => "Response to answer 2",
                9 => "Response to answer 3",
                10 => "Response to answer 4",
                11 or 12 => "Reveal / extra",
                0x12 or 0x13 => "Alternate title",
                _ => $"Clip {id}",
            };
        return (Type, id) switch
        {
            (4, 2) => "Host reads the theme",
            (12, 1) => "Host reads the title",
            _ => $"Clip {id}",
        };
    }

    public override string ToString() => $"{Id}  {Title}";
}

public sealed class QuestionSet
{
    public SrfArchive Headers;
    public readonly List<Question> Items = new();
    public readonly Workspace Ws;

    public QuestionSet(Workspace ws, Func<string, SrfArchive> open = null)
    {
        Ws = ws;
        var path = ws.Resolve("QHeaders.srf");
        if (!System.IO.File.Exists(path)) return;
        Headers = open != null ? open(path) : SrfArchive.Load(path);
        foreach (var r in Headers.OfType("qhdr"))
            if (r.Data.Length >= 0x93) Items.Add(new Question { Header = r });
        Items.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
    }

    public string FileOf(Question q) => Ws.Resolve(q.File);

    public bool IdFree(string id) => Items.All(q => !string.Equals(q.Id, id, StringComparison.OrdinalIgnoreCase));

    // The exes read their question list from 'Used' 1 (id, u16, u16 per question, ending in a zero
    // entry) into a table of 1300 (e.g. ydkj32v2.jbg 0x42dfe0: +0x98c..+0x5ad2, 16 bytes each), and
    // the later games skip the ids in 'Nuke' 128 (u32 count, ids).
    public const int MaxQuestions = 1300;

    /// <summary>Whether the question list's end entry carries its last index (as every original's
    /// does; this tool wrote zeros there before 7 Nov 2026).</summary>
    public bool ListEndOk()
    {
        var d = Headers.Get("Used", 1);
        if (d == null) return true;
        int n = UsedIds().Count;
        return n * 8 + 8 > d.Length || (Be.U16(d, n * 8 + 4) == Math.Max(0, n - 1) && Be.U16(d, n * 8 + 6) == Math.Max(0, n - 1));
    }

    public void RewriteList()
    {
        SetUsed(UsedIds());
        Headers.Save();
    }

    /// <summary>The ids the exe reads as its question list ('Used' 1).</summary>
    public List<uint> ListedIds() => Headers.Get("Used", 1) != null ? UsedIds() : Items.Select(q => q.Header.Id).ToList();

    List<uint> UsedIds()
    {
        var l = new List<uint>();
        var d = Headers.Get("Used", 1);
        if (d == null) return l;
        for (int p = 0; p + 8 <= d.Length; p += 8)
        {
            uint id = Be.U32(d, p);
            if (id == 0) break;
            l.Add(id);
        }
        return l;
    }

    void SetUsed(List<uint> ids)
    {
        if (Headers.Get("Used", 1) == null) return;
        var o = new byte[(ids.Count + 1) * 8];
        for (int i = 0; i < ids.Count; i++) Be.Put32(o, i * 8, ids[i]);
        // The end entry carries the last index twice, as in every original (Vol 1: 1203 ids, 1202).
        Be.Put16(o, ids.Count * 8 + 4, Math.Max(0, ids.Count - 1));
        Be.Put16(o, ids.Count * 8 + 6, Math.Max(0, ids.Count - 1));
        Headers.Set("Used", 1, o);
    }

    void RemoveNuke(uint id)
    {
        var d = Headers.Get("Nuke", 128);
        if (d == null || d.Length < 4) return;
        var ids = new List<uint>();
        for (int p = 4; p + 4 <= d.Length; p += 4) ids.Add(Be.U32(d, p));
        if (!ids.Remove(id)) return;
        var o = new byte[4 + ids.Count * 4];
        Be.Put32(o, 0, (uint)ids.Count);
        for (int i = 0; i < ids.Count; i++) Be.Put32(o, 4 + i * 4, ids[i]);
        Headers.Set("Nuke", 128, o);
    }

    public bool IsNuked(Question q)
    {
        var d = Headers.Get("Nuke", 128);
        if (d == null) return false;
        for (int p = 4; p + 4 <= d.Length; p += 4)
            if (Be.U32(d, p) == q.Header.Id) return true;
        return false;
    }

    /// <summary>Questions this one is linked to as the other half of a two-part category (the later
    /// games: header +0x96 leads to, +0x9a follows).</summary>
    public List<Question> Linked(Question q)
    {
        var l = new List<Question>();
        string Link(Question x, int at) => x.Header.Data.Length >= at + 4 ? MacRoman.Decode(x.Header.Data, at, 4) : "";
        foreach (var x in Items)
            if (x != q && (Link(x, 0x96) == q.Id || Link(x, 0x9a) == q.Id || Link(q, 0x96) == x.Id || Link(q, 0x9a) == x.Id))
                l.Add(x);
        return l;
    }

    /// <summary>A question slot of a game layout: questions given by id, or what kind it wants.</summary>
    public sealed class Slot
    {
        public string[] Forced = new string[3];
        public char Set, Intro, Difficulty, Topic, Format;
        public int Type;
    }

    public sealed class Layout
    {
        public string Name;
        public List<Slot> Slots = new();
    }

    List<Layout> layouts;

    /// <summary>The game layouts of GameTmpl.srf ('GT07', 'GT21', 'jt07', ...: u32 count, then 20
    /// bytes a slot: three forced ids, set, intro, type, difficulty, topic, format).</summary>
    public List<Layout> Layouts()
    {
        if (layouts != null) return layouts;
        layouts = new List<Layout>();
        var path = Ws.Resolve("GameTmpl.srf");
        if (!System.IO.File.Exists(path)) return layouts;
        foreach (var r in SrfArchive.Load(path).Resources)
        {
            if (r.Type.Length != 4 || !char.IsLetter(r.Type[0]) || !char.IsLetter(r.Type[1]) || !char.IsDigit(r.Type[2]) || !char.IsDigit(r.Type[3])
                || r.Type.StartsWith("TC") || r.Data.Length < 4) continue;
            var l = new Layout { Name = $"{r.Type} #{r.Id}" };
            uint n = Be.U32(r.Data, 0);
            for (int i = 0; i < n && 4 + (i + 1) * 20 <= r.Data.Length; i++)
            {
                int p = 4 + i * 20;
                var s = new Slot { Set = (char)r.Data[p + 12], Intro = (char)r.Data[p + 13], Type = r.Data[p + 14], Difficulty = (char)r.Data[p + 15], Topic = (char)r.Data[p + 16], Format = (char)r.Data[p + 17] };
                for (int k = 0; k < 3; k++) s.Forced[k] = MacRoman.Decode(r.Data, p + k * 4, 4);
                l.Slots.Add(s);
            }
            layouts.Add(l);
        }
        return layouts;
    }

    /// <summary>Layouts that ask for questions by id: id -> layouts.</summary>
    public Dictionary<string, List<string>> Forced()
    {
        var d = new Dictionary<string, List<string>>();
        foreach (var l in Layouts())
            foreach (var s in l.Slots)
                foreach (var id in s.Forced.Where(x => x.Length > 0))
                {
                    if (!d.TryGetValue(id, out var by)) d[id] = by = new List<string>();
                    if (!by.Contains(l.Name)) by.Add(l.Name);
                }
        return d;
    }

    public List<string> ForcedBy(Question q) => Forced().TryGetValue(q.Id, out var l) ? l : new List<string>();

    bool Early => Ws.Game.Key is "vol1" or "sports";

    /// <summary>Whether the exe would offer a question for a slot, on its most relaxed pass, which
    /// drops only the intro (Vol 1 0x41f3f0, Sports 0x41c0ec, Vol 2 0x42efbc; Movies 0x4162d8's
    /// format rule). With no question at all for a slot the exe reads through a null header.</summary>
    bool Fits(Question q, Slot s, Slot next, Dictionary<string, Question> byId)
    {
        if (q.Type != s.Type || q.Header.Data.Length < 0x90) return false;
        if (s.Topic != '*' && s.Topic != q.Topic) return false;
        if (Early)
        {
            if (q.Set == 'f') return false;
            if (s.Set != '*' && s.Set != q.Set) return false;
            if (s.Difficulty != '*' && s.Difficulty != (char)q.Difficulty) return false;
            return s.Format == '*' || s.Format == (char)q.Format;
        }
        if (s.Set != '*' && s.Set != q.Set) return false;
        if (s.Difficulty != '*' && s.Type is not (2 or 5 or 10) && s.Difficulty != (char)q.Difficulty) return false;
        if (Ws.Game.Key == "vol2") { if (s.Format != '*' && s.Format != (char)q.Format) return false; }
        else if (s.Format != (char)q.Format)
        {
            if (q.Type != 0 ? s.Format != '*' : s.Format != '*' && !(s.Format == 'v' && q.Format != 1)) return false;
        }
        if (q.Type == 0 && q.Size >= 0x98 && q.Follows.Length > 0) return false;  // a second part comes after its first
        if (q.Type == 0 && q.Size >= 0x98 && q.LeadsTo.Length > 0)
            return byId.TryGetValue(q.LeadsTo, out var second) && next != null && second.Type == next.Type;
        return true;
    }

    // Every slot takes up to three different titles (the board's three categories).
    const int Offers = 3;

    /// <summary>One layout's slots matched to titles: every slot wants Offers different titles, a title
    /// is used once in a game. Kept a maximum matching while questions are taken away, so a removal
    /// that costs a slot an offer shows at once (and is undone).</summary>
    sealed class Matcher
    {
        public Layout Layout;
        public int[][] Titles;  // slot -> title indices that fit it
        public int[][] Alive;   // slot -> questions left under each of those titles
        int[] offerSlot, match, owner;
        // Titles left per slot, and how many earlier slots of the game could use them up: each game
        // takes one title away per slot played, and the exe crashes on a slot with none left.
        int[] live, earlier, least;
        bool[] seen;
        List<(int[] a, int i, int old)> log;

        public Matcher(Layout layout, List<Dictionary<int, int>> slots, int titleCount)
        {
            Layout = layout;
            Titles = slots.Select(s => s.Keys.ToArray()).ToArray();
            Alive = slots.Select(s => s.Values.ToArray()).ToArray();
            live = Alive.Select(x => x.Length).ToArray();
            earlier = slots.Select((s, i) => slots.Take(i).Count(e => e.Keys.Any(s.ContainsKey))).ToArray();
            least = live.Select((n, i) => Math.Min(1, n - earlier[i])).ToArray();
            offerSlot = Enumerable.Range(0, slots.Count * Offers).Select(u => u / Offers).ToArray();
            match = Enumerable.Repeat(-1, offerSlot.Length).ToArray();
            owner = Enumerable.Repeat(-1, titleCount).ToArray();
            seen = new bool[titleCount];
            for (int u = 0; u < offerSlot.Length; u++) { Array.Clear(seen); Augment(u); }
        }

        void Set(int[] a, int i, int v) { log?.Add((a, i, a[i])); a[i] = v; }

        /// <summary>How many offers the slots get (the matching's size).</summary>
        public int Size => match.Count(t => t >= 0);

        bool Augment(int u)
        {
            int s = offerSlot[u];
            for (int p = 0; p < Titles[s].Length; p++)
            {
                int t = Titles[s][p];
                if (Alive[s][p] <= 0 || seen[t]) continue;
                seen[t] = true;
                if (owner[t] < 0 || Augment(owner[t])) { Set(owner, t, u); Set(match, u, t); return true; }
            }
            return false;
        }

        /// <summary>Takes questions away (slot, title position); false, with nothing changed, when the
        /// slots can't get as many offers as before.</summary>
        public bool Remove(List<(int slot, int pos)> refs)
        {
            log = new List<(int[] a, int i, int old)>();
            int lost = 0;
            bool short_ = false;
            foreach (var (s, p) in refs)
            {
                Set(Alive[s], p, Alive[s][p] - 1);
                if (Alive[s][p] == 0)
                {
                    Set(live, s, live[s] - 1);
                    if (live[s] - earlier[s] < least[s]) short_ = true;
                }
                int t = Titles[s][p];
                if (Alive[s][p] == 0 && owner[t] >= 0 && offerSlot[owner[t]] == s)
                {
                    Set(match, owner[t], -1);
                    Set(owner, t, -1);
                    lost++;
                }
            }
            for (int u = 0; u < match.Length && lost > 0; u++)
                if (match[u] < 0) { Array.Clear(seen); if (Augment(u)) lost--; }
            if (short_) lost++;
            if (lost > 0)
                for (int i = log.Count - 1; i >= 0; i--) log[i].a[log[i].i] = log[i].old;
            log = null;
            return lost == 0;
        }

        /// <summary>Puts back questions a successful Remove took (the matching stays a maximum one).</summary>
        public void Restore(List<(int slot, int pos)> refs)
        {
            foreach (var (s, p) in refs) if (Alive[s][p]++ == 0) live[s]++;
        }
    }

    /// <summary>A matcher per layout, and where each question counts in them. Slots given by id, and
    /// Vol 2's Fiber Optic / Celebrity Collect Call slots (filled from their setup), don't count.</summary>
    (List<Matcher> matchers, Dictionary<Question, List<(Matcher m, int slot, int pos)>> refs) BuildMatchers()
    {
        var byId = Items.GroupBy(q => q.Id).ToDictionary(g => g.Key, g => g.First());
        var listed = new HashSet<uint>(ListedIds());  // the exe only offers what's in its list
        var titleIndex = new Dictionary<string, int>();
        foreach (var q in Items) titleIndex.TryAdd(q.Title, titleIndex.Count);
        var matchers = new List<Matcher>();
        var refs = new Dictionary<Question, List<(Matcher, int, int)>>();
        foreach (var l in Layouts())
        {
            var slots = new List<Dictionary<int, int>>();
            var members = new List<List<(Question q, int title)>>();
            for (int i = 0; i < l.Slots.Count; i++)
            {
                var s = l.Slots[i];
                if (s.Forced.Any(f => f.Length > 0 && byId.ContainsKey(f))) continue;
                if (!Early && s.Type is 6 or 11 or 0x2a) continue;
                var next = i + 1 < l.Slots.Count ? l.Slots[i + 1] : null;
                var fit = Items.Where(q => listed.Contains(q.Header.Id) && !IsNuked(q) && Fits(q, s, next, byId)).Select(q => (q, titleIndex[q.Title])).ToList();
                var counts = new Dictionary<int, int>();
                foreach (var (_, t) in fit) counts[t] = counts.GetValueOrDefault(t) + 1;
                slots.Add(counts);
                members.Add(fit);
            }
            var m = new Matcher(l, slots, titleIndex.Count);
            matchers.Add(m);
            for (int s = 0; s < members.Count; s++)
            {
                var pos = m.Titles[s].Select((t, p) => (t, p)).ToDictionary(x => x.t, x => x.p);
                foreach (var (q, t) in members[s])
                {
                    if (!refs.TryGetValue(q, out var l2)) refs[q] = l2 = new List<(Matcher, int, int)>();
                    l2.Add((m, s, pos[t]));
                }
            }
        }
        return (matchers, refs);
    }

    /// <summary>What deleting some questions together would do: the ones that can go, and the ones that
    /// can't without breaking the game (asked for by name, half of a two-part category whose other
    /// half stays, or needed to fill a game layout's slots as fully as before).</summary>
    public sealed class DeletePlan
    {
        public readonly List<Question> Ok = new();
        public readonly List<(Question q, string why)> Blocked = new();
    }

    public DeletePlan PlanDelete(IEnumerable<Question> questions)
    {
        var plan = new DeletePlan();
        var forced = Forced();
        var chosen = questions.Distinct().ToList();
        foreach (var q in chosen)
        {
            var linked = Linked(q).Where(x => !chosen.Contains(x)).ToList();
            if (forced.TryGetValue(q.Id, out var by)) plan.Blocked.Add((q, $"the game layout(s) {string.Join(", ", by)} ask for it by name"));
            else if (linked.Count > 0) plan.Blocked.Add((q, $"it's half of a two-part category with {string.Join(", ", linked.Select(x => x.Id))} (delete both together)"));
            else plan.Ok.Add(q);
        }
        // Two-part halves go together: drop a half whose partner was blocked.
        bool again = true;
        while (again)
        {
            again = false;
            foreach (var q in plan.Ok.ToList())
                if (Linked(q).FirstOrDefault(x => plan.Blocked.Any(b => b.q == x)) is { } partner)
                {
                    plan.Ok.Remove(q);
                    plan.Blocked.Add((q, $"its other half {partner.Id} can't be deleted"));
                    again = true;
                }
        }
        if (plan.Ok.Count == 0) return plan;

        // Every layout must still fill its slots as fully as now: take the questions away one at a
        // time (two-part halves together) and keep any whose loss would cost a layout an offer.
        var (_, refs) = BuildMatchers();
        var gone = new HashSet<Question>();
        foreach (var q in plan.Ok.ToList())
        {
            if (!plan.Ok.Contains(q) || gone.Contains(q)) continue;
            var unit = new List<Question> { q };
            unit.AddRange(Linked(q).Where(x => x != q && plan.Ok.Contains(x) && !gone.Contains(x)));
            var byMatcher = unit.SelectMany(x => refs.GetValueOrDefault(x) ?? new()).GroupBy(r => r.m).ToList();
            var done = new List<(Matcher m, List<(int, int)> r)>();
            Matcher starved = null;
            foreach (var g in byMatcher)
            {
                var r = g.Select(x => (x.slot, x.pos)).ToList();
                if (!g.Key.Remove(r)) { starved = g.Key; break; }
                done.Add((g.Key, r));
            }
            if (starved == null) { gone.UnionWith(unit); continue; }
            foreach (var (m, r) in done) m.Restore(r);
            foreach (var x in unit)
            {
                plan.Ok.Remove(x);
                plan.Blocked.Add((x, $"the game needs it to fill the layout {starved.Layout.Name} (not enough other {x.TypeName} questions that fit)"));
            }
        }
        return plan;
    }

    /// <summary>The layouts that couldn't fill their slots as fully without these questions (checked
    /// all at once, from scratch).</summary>
    public List<string> StarvedBy(IEnumerable<Question> going)
    {
        var (matchers, refs) = BuildMatchers();
        var all = going.Distinct().SelectMany(q => refs.GetValueOrDefault(q) ?? new()).GroupBy(r => r.m);
        return all.Where(g => !g.Key.Remove(g.Select(x => (x.slot, x.pos)).ToList())).Select(g => g.Key.Layout.Name).ToList();
    }

    /// <summary>Why a question can't take a new difficulty (null: it can). The difficulty decides
    /// which layout slots it fits, so it can't leave a layout less full than it is now.</summary>
    public string DifficultyProblem(Question q, int difficulty)
    {
        if (difficulty == q.Difficulty) return null;
        if (difficulty < 1 || difficulty > 3) return "The difficulty is 1, 2 or 3.";
        var before = BuildMatchers().matchers.ToDictionary(m => m.Layout.Name, m => m.Size);
        byte old = q.Header.Data[8];
        q.Header.Data[8] = (byte)difficulty;
        try
        {
            var worse = BuildMatchers().matchers.Where(m => m.Size < before[m.Layout.Name]).Select(m => m.Layout.Name).ToList();
            return worse.Count == 0 ? null
                : $"The game needs {q.Id} at difficulty {old} to fill {(worse.Count == 1 ? "the layout" : "the layouts")} {string.Join(", ", worse.Take(4))}{(worse.Count > 4 ? ", ..." : "")}: there aren't enough other {q.TypeName} questions of that difficulty.";
        }
        finally { q.Header.Data[8] = old; }
    }

    /// <summary>Why a question can't be deleted (empty: it can).</summary>
    public List<string> DeleteProblems(Question q) => PlanDelete(new[] { q }).Blocked.Select(b => $"{q.Id}: {b.why}").ToList();

    /// <summary>Removes a question from the game: its header, its place in the exe's list (and the
    /// "nuked" list), and its file.</summary>
    public void Delete(Question q) => Delete(new[] { q });

    /// <summary>Removes questions from the game together (QHeaders.srf is written once); returns the
    /// files that went with them.</summary>
    public List<string> Delete(IEnumerable<Question> questions)
    {
        var qs = questions.Distinct().ToList();
        var files = qs.Select(FileOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Drop(qs);
        Headers.Save();
        QuestionCache.Reset(Ws);  // the exe's saved question list no longer matches
        var gone = new List<string>();
        foreach (var file in files)
            if (System.IO.File.Exists(file) && !Items.Any(x => string.Equals(FileOf(x), file, StringComparison.OrdinalIgnoreCase)))
            {
                // A file that can't be deleted (security software) does no harm: nothing lists it now.
                try { System.IO.File.Delete(file); gone.Add(file); }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
            }
        return gone;
    }

    /// <summary>Takes questions out of the headers and the exe's lists, in memory only.</summary>
    public void Drop(IEnumerable<Question> questions)
    {
        var used = UsedIds();
        bool usedChanged = false;
        foreach (var q in questions.Distinct().ToList())
        {
            Headers.Resources.Remove(q.Header);
            usedChanged |= used.Remove(q.Header.Id);
            RemoveNuke(q.Header.Id);
            Items.Remove(q);
        }
        if (usedChanged) SetUsed(used);
        Headers.Dirty = true;
    }

    /// <summary>What deleting game files would do. Only a question's own file can go, with its
    /// question(s), and only when they can (see PlanDelete); every other file is loaded by the exe
    /// by name, so it stays.</summary>
    public sealed class FilePlan
    {
        public readonly List<string> Files = new();
        public readonly List<Question> Questions = new();
        public readonly List<(string file, string why)> Blocked = new();
    }

    public FilePlan PlanFileDelete(IEnumerable<string> files)
    {
        var plan = new FilePlan();
        var byFile = Items.GroupBy(q => Path.GetFullPath(FileOf(q)), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var chosen = files.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var asked = new List<Question>();
        foreach (var f in chosen)
            if (byFile.TryGetValue(f, out var qs)) asked.AddRange(qs);
            else plan.Blocked.Add((f, "the game loads it itself (it isn't a question's file); replace what's in it instead"));
        var q = PlanDelete(asked);
        foreach (var f in chosen.Where(byFile.ContainsKey))
        {
            var blocked = q.Blocked.FirstOrDefault(b => byFile[f].Contains(b.q));
            if (blocked.q != null) plan.Blocked.Add((f, $"its question {blocked.q.Id} can't go: {blocked.why}"));
            else { plan.Files.Add(f); plan.Questions.AddRange(byFile[f]); }
        }
        return plan;
    }

    /// <summary>Puts a question of the original game back: its header, its file, and its place in the
    /// exe's list (and the "nuked" list, if the original has it there).</summary>
    public void Restore(QuestionSet original, Question q)
    {
        if (!IdFree(q.Id)) return;
        var file = original.FileOf(q);
        var to = Ws.Resolve(q.File);
        Directory.CreateDirectory(Path.GetDirectoryName(to));
        if (System.IO.File.Exists(file)) System.IO.File.Copy(file, to, true);
        Headers.Set("qhdr", q.Header.Id, (byte[])q.Header.Data.Clone());
        var mine = new Question { Header = Headers.Find("qhdr", q.Header.Id) };
        var used = UsedIds();
        if (Headers.Get("Used", 1) != null && !used.Contains(q.Header.Id))
        {
            int at = used.FindIndex(x => x > q.Header.Id);
            used.Insert(at < 0 ? used.Count : at, q.Header.Id);
            SetUsed(used);
        }
        if (original.IsNuked(q) && !IsNuked(mine))
        {
            var d = Headers.Get("Nuke", 128) ?? new byte[4];
            var o = new byte[d.Length + 4];
            d.CopyTo(o, 0);
            Be.Put32(o, d.Length, q.Header.Id);
            Be.Put32(o, 0, Be.U32(d, 0) + 1);
            Headers.Set("Nuke", 128, o);
        }
        Items.Add(mine);
        Items.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        Headers.Save();
        QuestionCache.Reset(Ws);  // the exe's saved question list no longer matches
    }

    /// <summary>The first three-letter id not taken, starting at "start".</summary>
    public string FreeId(string start = "ZZA")
    {
        for (int i = 0; i < 26 * 26 * 26; i++)
        {
            int v = (((start[0] - 'A') * 26 + (start[1] - 'A')) * 26 + (start[2] - 'A') + i) % (26 * 26 * 26);
            string id = $"{(char)('A' + v / 676)}{(char)('A' + v / 26 % 26)}{(char)('A' + v % 26)}";
            if (IdFree(id)) return id;
        }
        return null;
    }

    /// <summary>A copy of a question under a new id (its file copied next to the original's), for
    /// writing a new question over it. With silence, its voice clips become a moment of silence.</summary>
    public Question Duplicate(Question src, string newId, bool silence = false)
    {
        if (Items.Count >= MaxQuestions) throw new InvalidOperationException($"The game can hold at most {MaxQuestions} questions; delete some first.");
        newId = newId.ToUpperInvariant();
        if (newId.Length != 3 || !newId.All(c => c >= 'A' && c <= 'Z')) throw new ArgumentException("The id must be three letters (A-Z).");
        if (!IdFree(newId)) throw new ArgumentException($"There is already a question {newId}.");
        string oldFile = FileOf(src);
        if (!System.IO.File.Exists(oldFile)) throw new FileNotFoundException("The question's file is missing", oldFile);
        string newFile = Path.Combine(Path.GetDirectoryName(oldFile), newId + Path.GetExtension(oldFile));
        System.IO.File.Copy(oldFile, newFile, false);
        var data = (byte[])src.Header.Data.Clone();
        var idBytes = MacRoman.Encode(newId);
        Array.Copy(idBytes, 0, data, 2, 3);
        string gamePath = src.File;
        int colon = gamePath.LastIndexOf(':');
        gamePath = (colon >= 0 ? gamePath[..(colon + 1)] : "*") + newId + Path.GetExtension(oldFile);
        var q = new Question { Header = new SrfArchive.Resource { Type = "qhdr", Id = SrfArchive.TextId(newId), Data = data } };
        Array.Clear(data, 0x50, 64);
        Array.Copy(MacRoman.Encode(gamePath), 0, data, 0x50, Math.Min(63, gamePath.Length));
        Headers.Set("qhdr", q.Header.Id, data);
        q.Header = Headers.Find("qhdr", q.Header.Id);
        var used = UsedIds();
        if (!used.Contains(q.Header.Id))
        {
            int at = used.FindIndex(x => x > q.Header.Id);
            used.Insert(at < 0 ? used.Count : at, q.Header.Id);
            SetUsed(used);
        }
        Items.Add(q);
        Items.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        Headers.Save();
        QuestionCache.Reset(Ws);  // the exe's saved question list no longer matches
        if (silence)
        {
            var f = SrfArchive.Load(newFile);
            var quiet = Snd.EncodeIma4(new short[Snd.Rate / 4]);
            foreach (var r in f.Resources.ToList())
                if (r.Data.Length >= 20 && Be.U16(r.Data, 0) == 1 && !Off4.Looks(r.Data) && Snd.Decode(r.Data, out _) != null)
                    f.Set(r.Type, r.Id, quiet);
            f.Save();
        }
        return q;
    }
}

/// <summary>Text resources ('STR '): a C string in Mac Roman, line breaks as CR.</summary>
public static class StrRes
{
    public static string Read(byte[] d) => MacRoman.Decode(d);
    public static byte[] Write(string s)
    {
        var b = MacRoman.Encode(s);
        var o = new byte[b.Length + 1];
        b.CopyTo(o, 0);
        return o;
    }
}

/// <summary>YDKJ.SET (key=value lines, kept in the data folder).</summary>
public static class SettingsFile
{
    public static List<(string key, string value)> Read(string path)
    {
        var l = new List<(string, string)>();
        if (!System.IO.File.Exists(path)) return l;
        foreach (var line in System.IO.File.ReadAllLines(path))
        {
            int eq = line.IndexOf('=');
            if (eq > 0) l.Add((line[..eq], line[(eq + 1)..]));
        }
        return l;
    }

    public static void Write(string path, IEnumerable<(string key, string value)> items) =>
        System.IO.File.WriteAllText(path, string.Concat(items.Where(i => i.key.Length > 0).Select(i => $"{i.key}={i.value}\r\n")));
}

/// <summary>HiScore.dkj (the later four games): BE u32 count, then per entry a Pascal-string name, BE
/// i32 score and a Pascal-string date (m/d/yy).</summary>
public static class HighScores
{
    public static List<(string name, int score, string date)> Read(string path)
    {
        var l = new List<(string, int, string)>();
        if (!System.IO.File.Exists(path)) return l;
        var b = System.IO.File.ReadAllBytes(path);
        if (b.Length < 4) return l;
        uint n = Be.U32(b, 0);
        int p = 4;
        string P()
        {
            if (p >= b.Length) return "";
            int len = b[p++];
            var s = MacRoman.Decode(b.AsSpan(p, Math.Min(len, b.Length - p)).ToArray());
            p += len;
            return s;
        }
        for (uint i = 0; i < n && i < 10 && p < b.Length; i++)
        {
            string name = P();
            int score = p + 4 <= b.Length ? (int)Be.U32(b, p) : 0;
            p += 4;
            l.Add((name, score, P()));
        }
        return l;
    }

    public static void Write(string path, IEnumerable<(string name, int score, string date)> items)
    {
        var o = new List<byte> { 0, 0, 0, 0 };
        uint n = 0;
        void P(string s)
        {
            var b = MacRoman.Encode(s);
            int len = Math.Min(b.Length, 255);
            o.Add((byte)len);
            o.AddRange(b.Take(len));
        }
        foreach (var (name, score, date) in items.Take(10))
        {
            if (string.IsNullOrEmpty(name)) continue;
            n++;
            P(name);
            Be.Put32(o, (uint)score);
            P(string.IsNullOrEmpty(date) ? DateTime.Now.ToString("M/d/yy") : date);
        }
        o[0] = (byte)(n >> 24); o[1] = (byte)(n >> 16); o[2] = (byte)(n >> 8); o[3] = (byte)n;
        System.IO.File.WriteAllBytes(path, o.ToArray());
    }
}
