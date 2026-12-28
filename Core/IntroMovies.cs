namespace YDKJModTool.Core;

/// <summary>The openings a video can take the place of. In every game but Vol 1 they are animations
/// of their own that the exe plays from start to end:
/// Sports opens with one of four (one per ball, INTRO1.SRF 8008..8308, each with a sting) while the
/// host starts to talk (group Ma01); the later games show their big logo after the players have been
/// introduced (TITLE.SRF 8400.., held on its first frame until its shout starts). Vol 1's is frames
/// 2-27 of the one animation that has the whole title (INTRO1.SRF 9000), so a video is added after
/// that animation's own frames and the mod's code is told to start there (0x423a98).</summary>
public static class IntroMovies
{
    public const int StripId = 9900;  // Vol 1: the added frames' strip
    const int Own = 744, First = Own + 2;  // Vol 1: the title's own frames; where added ones start

    public static List<SegueMovie.Slot> For(Workspace ws)
    {
        var l = new List<SegueMovie.Slot>();
        void Logo(int n, int of, string group, int line, double step = SegueMovie.StepMs) =>
            l.Add(new() { Label = of > 1 ? $"Big logo {n} of {of}" : "Big logo", File = "TITLE.SRF", AnimId = 8400 + (of > 1 ? n - 1 : n), SndType = group, SndId = line, Step = step, Pause = true });
        switch (ws.Game.Key)
        {
            case "vol1":
                l.Add(new() { Label = "Opening", File = "INTRO1.SRF", AnimId = 9000, SndType = "Ma01", SndId = 1, OnlyLine = true, Appended = true, Start = First });
                break;
            case "sports":
                foreach (var (id, sting, i) in new[] { (8008, "Ma97", 1), (8108, "Ma99", 2), (8208, "Ma98", 3), (8308, "Ma00", 4) })
                    l.Add(new() { Label = $"Opening {i} of 4", File = "INTRO1.SRF", AnimId = id, SndType = "Ma01", SndId = 1, OnlyLine = true, Quiet = new[] { sting }, Step = id == 8108 ? SegueMovie.StepMs : 100000 / 1200 });
                break;
            case "vol2": for (int i = 1; i <= 4; i++) Logo(i, 4, "Mh51", i); break;
            case "movies": Logo(0, 1, "Mh51", 1); break;
            case "tv": Logo(0, 1, "Mh51", 1, 100); break;
            case "vol3": Logo(3, 1, "Mh19", 1); break;
        }
        return l;
    }

    public static string When(string game) => game switch
    {
        "vol1" => "The game starts with this. A video's sound takes the place of the host's opening talk (and of all its variations).",
        "sports" => "The game starts with one of these four, picked by chance. A video's sound takes the place of the host's opening talk, in all four.",
        "vol2" => "Shown after the players have been introduced, one of the four each game. The game's music goes on under it.",
        _ => "Shown after the players have been introduced. The game's music goes on under it.",
    };

    // Vol 1 0x423a98: "push 2" (the frame), then the same pointer loaded twice (mov eax,[0x450e5c]). Without
    // the second load there is room to push any frame number.
    static readonly byte[] Asis = Convert.FromHexString("6A028D83D2070000506A00A15C0E450050A15C0E45008B00FF5014".ToUpperInvariant());

    static byte[] Patched()
    {
        var b = new List<byte> { 0x68 };
        b.AddRange(BitConverter.GetBytes(First));
        b.AddRange(Convert.FromHexString("8D83D2070000506A00A15C0E4500508B009090FF5014"));
        return b.ToArray();
    }

    /// <summary>Whether Vol 1's code starts the opening at the added frames.</summary>
    public static bool IsPatched(Workspace ws) => ws.Game.Key == "vol1" && GameFonts.Code(ws) is { } code && File.ReadAllBytes(code).AsSpan().IndexOf(Patched()) >= 0;

    public static void Patch(Workspace ws, bool on)
    {
        if (ws.Game.Key != "vol1" || ws.ReadOnly || IsPatched(ws) == on) return;
        var path = GameFonts.Code(ws) ?? throw new FileNotFoundException("The game's .jbg file is missing.");
        var d = File.ReadAllBytes(path);
        byte[] from = on ? Asis : Patched(), to = on ? Patched() : Asis;
        int at = d.AsSpan().IndexOf(from);
        if (at < 0 || from.Length != to.Length) throw new InvalidDataException($"{Path.GetFileName(path)} isn't the version of the game this tool knows, so its opening can't be changed.");
        to.CopyTo(d, at);
        SrfArchive.SafeWrite(path, d);
    }

    /// <summary>Where Vol 1's opening starts now (its own, or the added frames).</summary>
    public static int StartNow(Workspace ws, SegueMovie.Slot slot) => slot.Appended && !IsPatched(ws) ? 2 : slot.Start;
}
