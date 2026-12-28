using System.Media;
using YDKJModTool.Core;

namespace YDKJModTool.UI;

/// <summary>Plays a game sound (or a WAV) through Windows.</summary>
static class Player
{
    static SoundPlayer current;
    static MemoryStream stream;

    public static void PlaySnd(byte[] snd)
    {
        var wav = Snd.ToWav(snd);
        if (wav == null) { MessageBox.Show("This sound can't be decoded.", "YDKJ Mod Tool"); return; }
        PlayWav(wav);
    }

    public static void PlayWav(byte[] wav)
    {
        Stop();
        stream = new MemoryStream(wav);
        current = new SoundPlayer(stream);
        current.Play();
    }

    public static void Stop()
    {
        current?.Stop();
        current?.Dispose();
        stream?.Dispose();
        current = null;
        stream = null;
    }
}

/// <summary>Open archives, shared by the pages, written back by Save.</summary>
sealed class ArchiveCache
{
    readonly Dictionary<string, SrfArchive> open = new(StringComparer.OrdinalIgnoreCase);
    public SrfArchive Get(string path)
    {
        if (!open.TryGetValue(path, out var a)) open[path] = a = SrfArchive.Load(path);
        return a;
    }
    public IEnumerable<SrfArchive> Dirty => open.Values.Where(a => a.Dirty);
    public void Forget(string path) => open.Remove(path);
    public void Clear() => open.Clear();
    public int SaveAll()
    {
        int n = 0;
        foreach (var a in Dirty.ToList()) { a.Save(); n++; }
        return n;
    }
}

static class Ui
{
    public static readonly string AudioFilter =
        "Audio files|*.wav;*.mp3;*.m4a;*.aac;*.wma;*.flac|All files|*.*";

    public static Button Btn(string text, EventHandler click, int width = 0)
    {
        var b = new Button { Text = text, AutoSize = width == 0, Height = 28, Margin = new Padding(3) };
        if (width > 0) b.Width = width;
        b.Click += click;
        return b;
    }

    public static FlowLayoutPanel Row(params Control[] cs)
    {
        var p = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(2) };
        p.Controls.AddRange(cs);
        return p;
    }

    public static string Ask(IWin32Window owner, string title, string prompt, string initial = "")
    {
        using var f = new Form { Text = title, Width = 420, Height = 160, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var l = new Label { Text = prompt, Left = 12, Top = 12, Width = 380 };
        var t = new TextBox { Text = initial, Left = 12, Top = 36, Width = 380 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 236, Top = 72, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 317, Top = 72, Width = 75 };
        f.Controls.AddRange(new Control[] { l, t, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        return f.ShowDialog(owner) == DialogResult.OK ? t.Text.Trim() : null;
    }

    public static string SafeName(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Trim();
    }

    public static string Seconds(byte[] snd)
    {
        if (Snd.Decode(snd, out var info) == null) return "?";
        return $"{info.Seconds:0.0}s";
    }
}
