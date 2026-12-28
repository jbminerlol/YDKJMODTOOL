namespace YDKJModTool.Core;

/// <summary>The parts of a question file that aren't plain 'STR ' texts, as the exes read them (the
/// port's gibberish.cpp, jackattack.cpp, disordat.cpp, threesome.cpp):
/// a text resource ('Gibr', 'Ansr', 'Gory', 'Hnt1'..'Hnt3', id 128) is one C string;
/// a word list ('Root', 'Mtch', 'Dcoy', id 128) is C strings one after another;
/// 'Wrds' 128 (accepted spellings) is u8 words, then per word u8 spellings and that many C strings;
/// 'STR#' is u16 count and that many Pascal strings; 'ANS#' is u32 count and a byte (1-3) each.
/// All text is Mac Roman.</summary>
public static class QuestionContent
{
    public const uint Id = 128;

    public static string Text(SrfArchive f, string type) => f.Get(type, Id) is { } d ? MacRoman.Decode(d) : "";
    public static void SetText(SrfArchive f, string type, string s) => f.Set(type, Id, StrRes.Write(s));

    public static List<string> Words(SrfArchive f, string type, int n)
    {
        var l = new List<string>();
        var d = f.Get(type, Id) ?? Array.Empty<byte>();
        int p = 0;
        while (p < d.Length && l.Count < n)
        {
            int e = p;
            while (e < d.Length && d[e] != 0) e++;
            l.Add(MacRoman.Decode(d, p, e - p));
            p = e + 1;
        }
        while (l.Count < n) l.Add("");
        return l;
    }

    public static void SetWords(SrfArchive f, string type, IEnumerable<string> words)
    {
        var o = new List<byte>();
        foreach (var w in words) { o.AddRange(MacRoman.Encode(w)); o.Add(0); }
        f.Set(type, Id, o.ToArray());
    }

    /// <summary>Accepted spellings, one word of the answer a line: "spelling | spelling | ...".</summary>
    public static string Spellings(SrfArchive f)
    {
        var d = f.Get("Wrds", Id);
        if (d == null || d.Length == 0) return "";
        var lines = new List<string>();
        int p = 1;
        for (int i = 0; i < d[0] && p < d.Length; i++)
        {
            int n = d[p++];
            var v = new List<string>();
            for (int k = 0; k < n && p < d.Length; k++)
            {
                int e = p;
                while (e < d.Length && d[e] != 0) e++;
                v.Add(MacRoman.Decode(d, p, e - p));
                p = e + 1;
            }
            lines.Add(string.Join(" | ", v));
        }
        return string.Join("\r\n", lines);
    }

    /// <summary>Writes spellings from Spellings' text. Kept exactly as written, so the game's own data
    /// comes back the same: a space is dropped only next to a "|", and an empty line is a word with no
    /// spellings (some originals have those).</summary>
    public static void SetSpellings(SrfArchive f, string text)
    {
        static List<string> Split(string line)
        {
            var parts = line.Split('|');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0 && parts[i].StartsWith(' ')) parts[i] = parts[i][1..];
                if (i < parts.Length - 1 && parts[i].EndsWith(' ')) parts[i] = parts[i][..^1];
            }
            return parts.Where(s => s.Length > 0).Take(255).ToList();
        }
        var words = text.Length == 0 ? new List<List<string>>() : text.Replace("\r\n", "\n").Split('\n').Select(Split).Take(255).ToList();
        var o = new List<byte> { (byte)words.Count };
        foreach (var v in words)
        {
            o.Add((byte)v.Count);
            foreach (var s in v) { o.AddRange(MacRoman.Encode(s)); o.Add(0); }
        }
        f.Set("Wrds", Id, o.ToArray());
    }

    /// <summary>Spellings made from an answer: each word (as the exe splits it: letters, digits, &amp;
    /// and $; apostrophes dropped) as written and in lower case.</summary>
    public static string SpellingsFor(string answer)
    {
        var words = new List<string>();
        var w = new System.Text.StringBuilder();
        foreach (char c in answer + " ")
        {
            if (char.IsLetterOrDigit(c) || c == '&' || c == '$') w.Append(c);
            else if (c == '\'' || c == '’') continue;
            else if (w.Length > 0) { words.Add(w.ToString()); w.Clear(); }
        }
        return string.Join("\r\n", words.Select(x => x == x.ToLowerInvariant() ? x : $"{x} | {x.ToLowerInvariant()}"));
    }

    public static List<string> PStrings(SrfArchive f, uint id)
    {
        var l = new List<string>();
        var d = f.Get("STR#", id);
        if (d == null || d.Length < 2) return l;
        int n = Be.U16(d, 0), p = 2;
        for (int i = 0; i < n && p < d.Length; i++)
        {
            int len = d[p++];
            l.Add(MacRoman.Decode(d.AsSpan(p, Math.Min(len, d.Length - p)).ToArray()));
            p += len;
        }
        return l;
    }

    public static void SetPStrings(SrfArchive f, uint id, IList<string> strings)
    {
        var o = new List<byte>();
        Be.Put16(o, strings.Count);
        foreach (var s in strings)
        {
            var b = MacRoman.Encode(s);
            int len = Math.Min(b.Length, 255);
            o.Add((byte)len);
            o.AddRange(b.Take(len));
        }
        f.Set("STR#", id, o.ToArray());
    }

    public static List<int> Answers(SrfArchive f, uint id, int n)
    {
        var d = f.Get("ANS#", id) ?? Array.Empty<byte>();
        return Enumerable.Range(0, n).Select(i => 4 + i < d.Length ? d[4 + i] : 1).ToList();
    }

    public static void SetAnswers(SrfArchive f, uint id, IList<int> answers)
    {
        var o = new byte[4 + answers.Count];
        Be.Put32(o, 0, (uint)answers.Count);
        for (int i = 0; i < answers.Count; i++) o[4 + i] = (byte)answers[i];
        f.Set("ANS#", id, o);
    }
}
