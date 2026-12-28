using System.Runtime.InteropServices;

namespace YDKJModTool.Core;

/// <summary>Audio files in and out: WAV directly; MP3, M4A/AAC, WMA, FLAC (and WAV) through Windows
/// Media Foundation, which ships with Windows.</summary>
public static class AudioFile
{
    public sealed class Pcm
    {
        public short[] Samples = Array.Empty<short>();  // interleaved
        public int Channels = 1, Rate = 44100;
        public double Seconds => Samples.Length / (double)Channels / Rate;
    }

    public static Pcm Load(string path)
    {
        if (path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            try { return ReadWav(File.ReadAllBytes(path)); } catch (NotSupportedException) { }
        }
        return MediaFoundation.Decode(path);
    }

    public static Pcm ReadWav(byte[] d)
    {
        if (d.Length < 12 || BitConverter.ToUInt32(d, 0) != 0x46464952 || BitConverter.ToUInt32(d, 8) != 0x45564157)
            throw new NotSupportedException("not a RIFF WAVE file");
        int p = 12, fmt = 0, ch = 0, rate = 0, bits = 0;
        while (p + 8 <= d.Length)
        {
            uint id = BitConverter.ToUInt32(d, p);
            int len = BitConverter.ToInt32(d, p + 4);
            if (id == 0x20746d66)  // "fmt "
            {
                fmt = BitConverter.ToUInt16(d, p + 8);
                ch = BitConverter.ToUInt16(d, p + 10);
                rate = BitConverter.ToInt32(d, p + 12);
                bits = BitConverter.ToUInt16(d, p + 22);
                if (fmt == 0xFFFE && len >= 40) fmt = BitConverter.ToUInt16(d, p + 32);
            }
            else if (id == 0x61746164)  // "data"
            {
                len = Math.Min(len, d.Length - p - 8);
                var pcm = new Pcm { Channels = ch, Rate = rate };
                int bps = bits / 8, n = len / bps;
                pcm.Samples = new short[n];
                for (int i = 0; i < n; i++)
                {
                    int o = p + 8 + i * bps;
                    pcm.Samples[i] = (fmt, bits) switch
                    {
                        (1, 16) => BitConverter.ToInt16(d, o),
                        (1, 8) => (short)((d[o] - 128) << 8),
                        (1, 24) => (short)(d[o + 1] | d[o + 2] << 8),
                        (1, 32) => (short)(BitConverter.ToInt32(d, o) >> 16),
                        (3, 32) => (short)Math.Clamp(BitConverter.ToSingle(d, o) * 32767f, -32768f, 32767f),
                        _ => throw new NotSupportedException($"WAV format {fmt}/{bits}-bit"),
                    };
                }
                return pcm;
            }
            p += 8 + len + (len & 1);
        }
        throw new NotSupportedException("WAV without data");
    }

    public static byte[] WavBytes(short[] samples, int channels, int rate)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(0x46464952u); w.Write(36 + samples.Length * 2); w.Write(0x45564157u);
        w.Write(0x20746d66u); w.Write(16); w.Write((ushort)1); w.Write((ushort)channels); w.Write(rate);
        w.Write(rate * channels * 2); w.Write((ushort)(channels * 2)); w.Write((ushort)16);
        w.Write(0x61746164u); w.Write(samples.Length * 2);
        foreach (var s in samples) w.Write(s);
        return ms.ToArray();
    }

    public static short[] ToMono(Pcm p)
    {
        if (p.Channels == 1) return p.Samples;
        int n = p.Samples.Length / p.Channels;
        var o = new short[n];
        for (int i = 0; i < n; i++)
        {
            int sum = 0;
            for (int c = 0; c < p.Channels; c++) sum += p.Samples[i * p.Channels + c];
            o[i] = (short)(sum / p.Channels);
        }
        return o;
    }

    /// <summary>Windowed-sinc resampling (Lanczos, 16 taps a side) of mono samples.</summary>
    public static short[] Resample(short[] x, int from, int to)
    {
        if (from == to || x.Length == 0) return x;
        double ratio = (double)to / from, cutoff = Math.Min(1.0, ratio);
        int taps = 16, n = (int)(x.Length * ratio);
        var y = new short[n];
        Parallel.For(0, n, i =>
        {
            double t = i / ratio;
            int c = (int)Math.Floor(t);
            double sum = 0, wsum = 0;
            for (int k = c - taps + 1; k <= c + taps; k++)
            {
                double d = (t - k) * cutoff;
                double w = Sinc(d) * Sinc(d / taps);
                double v = k >= 0 && k < x.Length ? x[k] : 0;
                sum += v * w;
                wsum += w;
            }
            y[i] = (short)Math.Clamp(Math.Round(wsum != 0 ? sum / wsum : 0), -32768, 32767);
        });
        return y;
    }

    static double Sinc(double v) => Math.Abs(v) < 1e-9 ? 1 : Math.Sin(Math.PI * v) / (Math.PI * v);

    /// <summary>Scales the loudest sample to about -1 dBFS (so imported clips sit level with Jack).</summary>
    public static void Normalize(short[] x, double peak = 0.89)
    {
        int max = 1;
        foreach (var s in x) max = Math.Max(max, Math.Abs((int)s));
        double g = 32767 * peak / max;
        for (int i = 0; i < x.Length; i++) x[i] = (short)Math.Clamp(Math.Round(x[i] * g), -32768, 32767);
    }
}

/// <summary>Minimal Media Foundation source reader: decodes any audio file Windows can play to
/// 16-bit PCM.</summary>
static class MediaFoundation
{
    const int MF_VERSION = 0x20070;
    const uint FIRST_AUDIO = 0xFFFFFFFD, ALL_STREAMS = 0xFFFFFFFE;
    static readonly Guid MT_MAJOR = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
        AUDIO = new("73647561-0000-0010-8000-00AA00389B71"), PCM = new("00000001-0000-0010-8000-00AA00389B71"),
        CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"), RATE = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba"),
        BITS = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");

    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFShutdown();
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateMediaType(out IMFMediaType t);
    [DllImport("mfreadwrite.dll", ExactSpelling = true)]
    static extern int MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr attr, out IMFSourceReader r);

    public static AudioFile.Pcm Decode(string path)
    {
        Check(MFStartup(MF_VERSION, 0), "Media Foundation is not available");
        try
        {
            Check(MFCreateSourceReaderFromURL(path, IntPtr.Zero, out var reader), "Windows cannot decode this audio file");
            try
            {
                reader.SetStreamSelection(ALL_STREAMS, false);
                reader.SetStreamSelection(FIRST_AUDIO, true);
                Check(MFCreateMediaType(out var want), "MFCreateMediaType");
                want.SetGUID(MT_MAJOR, AUDIO);
                want.SetGUID(MT_SUBTYPE, PCM);
                want.SetUINT32(BITS, 16);
                Check(reader.SetCurrentMediaType(FIRST_AUDIO, IntPtr.Zero, want), "No PCM output for this file");
                Marshal.ReleaseComObject(want);
                Check(reader.GetCurrentMediaType(FIRST_AUDIO, out var got), "GetCurrentMediaType");
                got.GetUINT32(CHANNELS, out int ch);
                got.GetUINT32(RATE, out int rate);
                Marshal.ReleaseComObject(got);
                var all = new List<short>();
                while (true)
                {
                    Check(reader.ReadSample(FIRST_AUDIO, 0, out _, out int flags, out _, out var sample), "ReadSample");
                    if (sample != null)
                    {
                        sample.ConvertToContiguousBuffer(out var buf);
                        buf.Lock(out IntPtr p, out _, out int len);
                        var tmp = new short[len / 2];
                        Marshal.Copy(p, tmp, 0, tmp.Length);
                        all.AddRange(tmp);
                        buf.Unlock();
                        Marshal.ReleaseComObject(buf);
                        Marshal.ReleaseComObject(sample);
                    }
                    if ((flags & 2) != 0) break;  // end of stream
                }
                return new AudioFile.Pcm { Samples = all.ToArray(), Channels = Math.Max(1, ch), Rate = rate > 0 ? rate : 44100 };
            }
            finally { Marshal.ReleaseComObject(reader); }
        }
        finally { MFShutdown(); }
    }

    static void Check(int hr, string what)
    {
        if (hr < 0) throw new InvalidDataException($"{what} (0x{hr:X8}).");
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(uint stream, out bool selected);
        [PreserveSig] int SetStreamSelection(uint stream, bool selected);
        [PreserveSig] int GetNativeMediaType(uint stream, uint index, out IMFMediaType type);
        [PreserveSig] int GetCurrentMediaType(uint stream, out IMFMediaType type);
        [PreserveSig] int SetCurrentMediaType(uint stream, IntPtr reserved, IMFMediaType type);
        [PreserveSig] int SetCurrentPosition(ref Guid format, IntPtr position);
        [PreserveSig] int ReadSample(uint stream, int control, out int actualStream, out int flags, out long timestamp, out IMFSample sample);
    }

    // IMFAttributes methods (30) come first in the vtable of media types and samples.
    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaType
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        [PreserveSig] int GetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out int value);
        void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString();
        void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems();
        [PreserveSig] int SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, int value);
        void SetUINT64(); void SetDouble();
        [PreserveSig] int SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, [In, MarshalAs(UnmanagedType.LPStruct)] Guid value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSample
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64();
        void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem();
        void DeleteAllItems(); void SetUINT32(); void SetUINT64(); void SetDouble(); void SetGUID(); void SetString();
        void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex();
        void CopyAllItems();
        void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime(); void GetSampleDuration();
        void SetSampleDuration(); void GetBufferCount(); void GetBufferByIndex();
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr buffer, out int maxLength, out int currentLength);
        [PreserveSig] int Unlock();
    }
}
