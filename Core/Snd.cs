namespace YDKJModTool.Core;

/// <summary>Mac 'snd ' resources (format 1, one bufferCmd) as the games store them: almost all are
/// Apple IMA4 ('ima4', 34-byte packets of 64 samples) at 22050 Hz mono; a few are 16-bit PCM
/// (extended header) or 8-bit (standard header). New sounds are written as IMA4 like the games'.</summary>
public static class Snd
{
    public const int Rate = 22050;

    static readonly short[] Step = {
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
        130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060,
        1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484,
        7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767 };
    static readonly int[] IndexStep = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };

    public sealed class Info
    {
        public int Rate, Channels;
        public string Encoding;
        public double Seconds;
    }

    /// <summary>Decodes to 16-bit samples (interleaved when stereo). Returns null if unreadable.</summary>
    public static short[] Decode(byte[] d, out Info info)
    {
        info = new Info { Rate = Rate, Channels = 1, Encoding = "?" };
        if (d == null || d.Length < 20 || Be.U16(d, 0) != 1) return null;
        int nmods = Be.S16(d, 2);
        int p = 4 + nmods * 6 + 2;
        if (nmods < 0 || nmods > 8 || p + 8 > d.Length) return null;
        uint hu = Be.U32(d, p + 4);
        if (hu > (uint)d.Length - 22) return null;
        int h = (int)hu;
        uint chOrLen = Be.U32(d, h + 4);
        info.Rate = (int)(Be.U32(d, h + 8) >> 16);
        byte enc = d[h + 20];
        short[] s;
        if (enc == 0x00)
        {
            info.Encoding = "8-bit";
            int n = (int)Math.Min(chOrLen, (uint)(d.Length - (h + 22)));
            s = new short[n];
            for (int i = 0; i < n; i++) s[i] = (short)((d[h + 22 + i] - 128) * 256);
        }
        else
        {
            if (h + 64 > d.Length) return null;
            info.Channels = (int)Math.Max(1, chOrLen);
            uint frames = Be.U32(d, h + 22);
            int src = h + 64, avail = d.Length - src;
            if (enc == 0xFF)
            {
                int bits = Be.S16(d, h + 48);
                info.Encoding = bits == 16 ? "16-bit" : "8-bit";
                int n = (int)Math.Min((long)frames * info.Channels, bits == 16 ? avail / 2 : avail);
                s = new short[n];
                for (int i = 0; i < n; i++) s[i] = bits == 16 ? Be.S16(d, src + i * 2) : (short)((d[src + i] - 128) * 256);
            }
            else if (enc == 0xFE)
            {
                info.Encoding = "IMA4";
                int packets = (int)Math.Min((long)frames * info.Channels, avail / 34);
                var tmp = new short[packets * 64];
                for (int k = 0; k < packets; k++) DecodePacket(d, src + k * 34, tmp, k * 64);
                if (info.Channels == 1) s = tmp;
                else
                {
                    int pf = packets / info.Channels;
                    s = new short[pf * 64 * info.Channels];
                    for (int k = 0; k < pf; k++)
                        for (int c = 0; c < info.Channels; c++)
                            for (int i = 0; i < 64; i++)
                                s[(k * 64 + i) * info.Channels + c] = tmp[(k * info.Channels + c) * 64 + i];
                }
            }
            else return null;
        }
        info.Seconds = info.Rate > 0 ? (double)s.Length / info.Channels / info.Rate : 0;
        return s;
    }

    // Like the games' decoder (YDKJ32.jbg 0x4137a0): the predictor starts from the whole header word.
    static void DecodePacket(byte[] d, int p, short[] o, int at)
    {
        ushort hdr = Be.U16(d, p);
        int pred = (short)hdr, idx = Math.Min(hdr & 0x7f, 88);
        for (int i = 0; i < 64; i++)
        {
            int b = d[p + 2 + i / 2], nib = (i & 1) != 0 ? b >> 4 : b & 0xf;
            int step = Step[idx], diff = step >> 3;
            if ((nib & 4) != 0) diff += step;
            if ((nib & 2) != 0) diff += step >> 1;
            if ((nib & 1) != 0) diff += step >> 2;
            pred += (nib & 8) != 0 ? -diff : diff;
            pred = Math.Clamp(pred, -0x7fff, 0x7fff);
            idx = Math.Clamp(idx + IndexStep[nib], 0, 88);
            o[at + i] = (short)pred;
        }
    }

    /// <summary>A new mono IMA4 'snd ' resource at 22050 Hz.</summary>
    public static byte[] EncodeIma4(short[] mono)
    {
        int packets = (mono.Length + 63) / 64;
        var o = new List<byte>();
        // Format 1 header: one data type (sampledSynth, init 0x80 = mono), one command
        // (bufferCmd | dataOffsetFlag = 0x8051, param1 0, param2 = offset of the sound header).
        Be.Put16(o, 1);
        Be.Put16(o, 1);
        Be.Put16(o, 5);
        Be.Put32(o, 0x80);
        Be.Put16(o, 1);
        Be.Put16(o, 0x8051);
        Be.Put16(o, 0);
        Be.Put32(o, 20);
        // Compressed sound header (64 bytes).
        Be.Put32(o, 0);                    // samplePtr
        Be.Put32(o, 1);                    // numChannels
        Be.Put32(o, (uint)Rate << 16);     // sampleRate (Fixed)
        Be.Put32(o, 0);                    // loopStart
        Be.Put32(o, 0);                    // loopEnd
        o.Add(0xFE);                       // encode: compressed
        o.Add(60);                         // baseFrequency
        Be.Put32(o, (uint)packets);        // numFrames (packets)
        o.AddRange(new byte[] { 0x40, 0x0D, 0xAC, 0x44, 0, 0, 0, 0, 0, 0 });  // AIFFSampleRate 22050 (extended)
        Be.Put32(o, 0);                    // markerChunk
        o.AddRange("ima4"u8.ToArray());     // format
        Be.Put32(o, 0);                    // futureUse2
        Be.Put32(o, 0);                    // stateVars
        Be.Put32(o, 0);                    // leftOverSamples
        Be.Put16(o, -1);                   // compressionID: fixed
        Be.Put16(o, 34);                   // packetSize... (the games ignore it)
        Be.Put16(o, 0);                    // snthID
        Be.Put16(o, 16);                   // sampleSize
        int pred = 0, idx = 0;
        var pk = new byte[34];
        for (int k = 0; k < packets; k++)
        {
            // The decoder starts from the whole header word, so keep the predictor's low 7 bits as the
            // index and continue from exactly what it will decode.
            int start = (Math.Clamp(pred, -0x8000, 0x7fff) & ~0x7f) | idx;
            Be.Put16(pk, 0, start);
            int p2 = (short)start, i2 = idx;
            for (int i = 0; i < 64; i++)
            {
                int n = k * 64 + i;
                int x = n < mono.Length ? mono[n] : 0;
                int step = Step[i2], diff = x - p2, nib = 0;
                if (diff < 0) { nib = 8; diff = -diff; }
                int vd = step >> 3;
                if (diff >= step) { nib |= 4; diff -= step; vd += step; }
                if (diff >= step >> 1) { nib |= 2; diff -= step >> 1; vd += step >> 1; }
                if (diff >= step >> 2) { nib |= 1; vd += step >> 2; }
                p2 += (nib & 8) != 0 ? -vd : vd;
                p2 = Math.Clamp(p2, -0x7fff, 0x7fff);
                i2 = Math.Clamp(i2 + IndexStep[nib], 0, 88);
                if ((i & 1) == 0) pk[2 + i / 2] = (byte)nib;
                else pk[2 + i / 2] |= (byte)(nib << 4);
            }
            pred = p2;
            idx = i2;
            o.AddRange(pk);
        }
        return o.ToArray();
    }

    /// <summary>Any audio file (WAV, MP3, ...) as a game sound: mono, 22050 Hz, IMA4. With an
    /// original sound to replace, its own headers are kept (only the length changes).</summary>
    public static byte[] FromFile(string path, bool normalize, byte[] replacing = null, double longest = double.MaxValue)
    {
        var pcm = AudioFile.Load(path);
        var mono = AudioFile.ToMono(pcm);
        if (pcm.Rate != Rate) mono = AudioFile.Resample(mono, pcm.Rate, Rate);
        if (mono.Length > longest * Rate) mono = mono[..(int)(longest * Rate)];
        if (normalize) AudioFile.Normalize(mono);
        var fresh = EncodeIma4(mono);
        return replacing != null ? Like(replacing, fresh) ?? fresh : fresh;
    }

    /// <summary>The fresh mono IMA4 data under the original resource's headers, when that one is a
    /// mono IMA4 sound too.</summary>
    static byte[] Like(byte[] orig, byte[] fresh)
    {
        if (orig.Length < 20 || Be.U16(orig, 0) != 1) return null;
        int p = 4 + Be.S16(orig, 2) * 6 + 2;
        if (p + 8 > orig.Length) return null;
        int h = (int)Be.U32(orig, p + 4);
        if (h + 64 > orig.Length || orig[h + 20] != 0xFE || Be.U32(orig, h + 4) != 1 || Be.U32(orig, h + 8) >> 16 != Rate)
            return null;
        var o = new byte[h + 64 + (fresh.Length - 84)];
        Array.Copy(orig, o, h + 64);
        Array.Copy(fresh, 84, o, h + 64, fresh.Length - 84);
        Be.Put32(o, h + 22, Be.U32(fresh, 20 + 22));
        return o;
    }

    public static byte[] ToWav(byte[] snd)
    {
        var s = Decode(snd, out var info);
        return s == null ? null : AudioFile.WavBytes(s, info.Channels, info.Rate);
    }
}
