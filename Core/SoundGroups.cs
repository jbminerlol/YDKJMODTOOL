namespace YDKJModTool.Core;

/// <summary>Sound groups: resource type 'M' + letter + two digits (media id = letter * 100 + digits,
/// e.g. Ma13 = 13, Mc01 = 201). Where a game wants "one of the host's lines for X" it counts the group's
/// resources in its open files and plays a random one (Vol 1 0x4395bc), so lines can be added to a
/// group and taken out of it. Some groups are also asked for line by line (a round's music, a joke's
/// punch line): those keep every line.</summary>
public static class SoundGroups
{
    public static bool IsGroup(string type) =>
        type.Length == 4 && type[0] == 'M' && type[1] >= 'a' && type[1] <= 'z' && char.IsDigit(type[2]) && char.IsDigit(type[3]);

    public static int MediaId(string type) => (type[1] - 'a') * 100 + (type[2] - '0') * 10 + (type[3] - '0');

    // Media ids the exes load with a given line number instead of a random one: the port's call sites
    // (LoadSoundById and its wrappers) with a variant other than -1, all six games.
    static readonly HashSet<int> ByNumber = new()
    {
        0x1b, 0x23, 0x28, 0x30, 0x61, 0x62, 0x63, 0xb8, 0xb9, 0x10e, 0x10f, 0x12f, 0x156, 0x172, 0x173, 0x174, 0x191, 0x19d,
        0x19e, 0x1a4, 0x1a5, 0x1a6, 0x1a7, 0x208, 0x209, 0x280, 0x2d3, 0x2d5, 0x2e4, 0x2e5, 0x2e6, 0x2ef, 0x334, 0x335, 0x398,
        0x39e, 0x461, 0x488, 0x578, 0x579, 0x57b, 0x5bb, 0x5bc, 0x5bd, 0x5c7, 0x5c8,
    };

    public static bool AskedByNumber(string type) => ByNumber.Contains(MediaId(type));

    /// <summary>Adds a line to a group (id after the group's last), in the format of its first line.</summary>
    public static SrfArchive.Resource Add(SrfArchive a, string type, string audio, bool normalize)
    {
        var lines = a.OfType(type).ToList();
        if (lines.Count == 0) throw new InvalidOperationException($"This file has no group {type}.");
        var snd = Snd.FromFile(audio, normalize, lines[0].Data);
        uint id = lines.Max(r => r.Id) + 1;
        a.Set(type, id, snd);
        return a.Find(type, id);
    }

    /// <summary>Why a line can't be taken out of its group (null: it can).</summary>
    public static string DeleteProblem(SrfArchive a, SrfArchive.Resource r)
    {
        if (!IsGroup(r.Type)) return "Only lines of a sound group (types like Ma13) can be deleted.";
        if (AskedByNumber(r.Type)) return $"The game asks for the lines of {r.Type} one by one, so it needs all of them. Replace this one instead.";
        if (a.OfType(r.Type).Count() <= 1) return $"It's the last line of {r.Type}; the game stops with an error if a group is empty. Replace it instead.";
        return null;
    }

    public static void Delete(SrfArchive a, SrfArchive.Resource r)
    {
        var problem = DeleteProblem(a, r);
        if (problem != null) throw new InvalidOperationException(problem);
        a.Resources.Remove(r);
        a.Dirty = true;
    }
}

/// <summary>The "question N" segues in QNumbers.srf: for every number the exe picks one of a fixed set
/// of takes, each an animation (the number) and the host saying it. The number of takes is built into
/// the exe, so a take can't be added past them; a take is "deleted" by making it a copy of another take
/// of the same number (the game then always plays that one), and "added" back by giving it its own audio.</summary>
public static class SegueTakes
{
    public sealed class Take
    {
        public int Number, Index, AnimId, SndId;
        public override string ToString() => $"question {Number} take {Index}";
    }

    /// <summary>The takes the exe chooses from for question "n" (Vol 1 0x434bf8, Sports 0x432f34, Vol 2,
    /// Movies 0x431eec and the later games).</summary>
    public static List<Take> Slots(string game, int n)
    {
        var l = new List<Take>();
        void T(int take, int anim, int snd) => l.Add(new Take { Number = n, Index = take, AnimId = anim, SndId = snd });
        switch (game)
        {
            case "vol1":
                T(1, -n * 1000, n * 1000);
                T(2, 22000 + n * 10, n * 1000 + 1);
                break;
            case "sports":
                for (int v = 0; v < (n > 6 ? 2 : 3); v++) T(v + 1, -(v + 1) * 1000 - n * 10, n * 1000 + v);
                break;
            default:
                T(1, -(n * 10 + 1000), n * 1000 + 2);
                T(2, -(n * 10 + 2000), n * 1000 + 3);
                if (game == "vol2" && n < 7) T(3, -(n * 10 + 3000), n * 1000 + 4);
                if (game == "movies" && n == 4) T(3, -3040, 4004);
                break;
        }
        return l;
    }

    public static List<Take> All(string game, SrfArchive a)
    {
        var nums = a.OfType("snd ").Select(r => (int)r.Id).Where(id => id >= 1000 && id < 21000).Select(id => id / 1000).Distinct().OrderBy(n => n);
        return nums.SelectMany(n => Slots(game, n)).ToList();
    }

    // Vol 1's animations are 'off3' with their art strips ('RLEP') under the same id (and the next).
    static IEnumerable<SrfArchive.Resource> Pictures(SrfArchive a, int id) => a.Resources.Where(r => (int)r.Id == id && r.Type != "snd ");
    public static SrfArchive.Resource Anim(SrfArchive a, Take t) =>
        Pictures(a, t.AnimId).OrderBy(r => r.Type == "off3" || r.Type == "off4" ? 0 : 1).FirstOrDefault();
    public static SrfArchive.Resource Sound(SrfArchive a, Take t) => a.Find("snd ", (uint)t.SndId);

    public static Take Of(string game, SrfArchive a, SrfArchive.Resource r) =>
        All(game, a).FirstOrDefault(t => r.Type == "snd " ? t.SndId == (int)r.Id : t.AnimId == (int)r.Id);

    public static bool Missing(SrfArchive a, Take t) => Sound(a, t) == null || Anim(a, t) == null;

    /// <summary>The other takes of its number that say the same thing (a deleted take is a copy).</summary>
    public static List<Take> SameAs(string game, SrfArchive a, Take t)
    {
        var mine = Sound(a, t);
        if (mine == null || Anim(a, t) == null) return new List<Take>();
        return Slots(game, t.Number).Where(o => o.Index != t.Index && !Missing(a, o) && Sound(a, o).Data.AsSpan().SequenceEqual(mine.Data)).ToList();
    }

    /// <summary>How many different things the host can say for question "n".</summary>
    public static int Distinct(string game, SrfArchive a, int n)
    {
        var l = new List<byte[]>();
        foreach (var t in Slots(game, n))
            if (!Missing(a, t) && !l.Any(d => d.AsSpan().SequenceEqual(Sound(a, t).Data))) l.Add(Sound(a, t).Data);
        return l.Count;
    }

    public static string DeleteProblem(string game, SrfArchive a, Take t)
    {
        if (Missing(a, t)) return $"Take {t.Index} of question {t.Number} isn't in the game.";
        if (SameAs(game, a, t).Count > 0) return $"Take {t.Index} of question {t.Number} already plays the same as take {SameAs(game, a, t)[0].Index}.";
        if (Distinct(game, a, t.Number) <= 1) return $"It's the last take of question {t.Number}; replace its audio instead.";
        return null;
    }

    /// <summary>Makes a take a copy of another take of its number, so the game only plays the others.</summary>
    public static Take Delete(string game, SrfArchive a, Take t)
    {
        var problem = DeleteProblem(game, a, t);
        if (problem != null) throw new InvalidOperationException(problem);
        var keep = Slots(game, t.Number).First(o => o.Index != t.Index && !Missing(a, o));
        CopyFrom(a, t, keep);
        return keep;
    }

    /// <summary>Gives a deleted (or missing) take its own audio; its number animation is another take's.</summary>
    public static void Add(string game, SrfArchive a, Take t, string audio, bool normalize)
    {
        if (!Missing(a, t) && SameAs(game, a, t).Count == 0) throw new InvalidOperationException($"Take {t.Index} of question {t.Number} already has its own audio; replace it instead.");
        var from = Slots(game, t.Number).FirstOrDefault(o => o.Index != t.Index && !Missing(a, o)) ?? throw new InvalidOperationException($"Question {t.Number} has no take to copy the number from.");
        if (Anim(a, t) == null) CopyFrom(a, t, from, sound: false);
        a.Set("snd ", (uint)t.SndId, Snd.FromFile(audio, normalize, (Sound(a, t) ?? Sound(a, from)).Data));
    }

    public static void CopyTo(SrfArchive a, Take t, Take from) => CopyFrom(a, t, from);

    static void CopyFrom(SrfArchive a, Take t, Take from, bool sound = true)
    {
        foreach (var r in Pictures(a, from.AnimId).ToList())
            a.Set(r.Type, (uint)t.AnimId, (byte[])r.Data.Clone());
        if (sound) a.Set("snd ", (uint)t.SndId, (byte[])Sound(a, from).Data.Clone());
    }
}
