using System.Runtime.InteropServices;

namespace YDKJModTool.Core;

/// <summary>Reads a video's pictures through Media Foundation (whatever Windows itself can play:
/// .mp4, .mov, .wmv, .avi, ...).</summary>
static class VideoFile
{
    const uint FIRST_VIDEO = 0xFFFFFFFC, ALL_STREAMS = 0xFFFFFFFE;
    static readonly Guid MT_MAJOR = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
        VIDEO = new("73646976-0000-0010-8000-00AA00389B71"), RGB32 = new("00000016-0000-0010-8000-00AA00389B71"),
        FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d"), STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
        ENABLE_PROCESSING = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");

    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFShutdown();
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateMediaType(out IAttributes t);
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateAttributes(out IAttributes a, int size);
    [DllImport("mfreadwrite.dll", ExactSpelling = true)]
    static extern int MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IAttributes attr, out IReader r);

    /// <summary>Hands the video's pictures to "show" on a fixed beat of "stepMs", each with how many
    /// beats it stays up; stops after "most" beats. Returns whether the video went on after that.
    /// Without "show" the pictures are only counted.</summary>
    public static bool Read(string path, double stepMs, int most, Action<Picture, int> show, out int beats)
    {
        beats = 0;
        Check(MFStartup(0x20070, 0), "Media Foundation is not available");
        try
        {
            Check(MFCreateAttributes(out var attr, 1), "MFCreateAttributes");
            attr.SetUINT32(ENABLE_PROCESSING, 1);  // converts the decoder's own format to RGB
            Check(MFCreateSourceReaderFromURL(path, attr, out var reader), "Windows can't read this video");
            try
            {
                reader.SetStreamSelection(ALL_STREAMS, false);
                Check(reader.SetStreamSelection(FIRST_VIDEO, true), "There is no video in this file");
                Check(MFCreateMediaType(out var want), "MFCreateMediaType");
                want.SetGUID(MT_MAJOR, VIDEO);
                want.SetGUID(MT_SUBTYPE, RGB32);
                Check(reader.SetCurrentMediaType(FIRST_VIDEO, IntPtr.Zero, want), "Windows can't decode this video (for HEVC or AV1, install the codec from the Microsoft Store, or convert it to H.264)");
                int w = 0, h = 0, stride = 0;
                void Format()
                {
                    Check(reader.GetCurrentMediaType(FIRST_VIDEO, out var got), "GetCurrentMediaType");
                    Check(got.GetUINT64(FRAME_SIZE, out long size), "The video has no picture size");
                    w = (int)(size >> 32);
                    h = (int)size;
                    if (got.GetUINT32(STRIDE, out stride) < 0 || stride == 0) stride = w * 4;
                    Marshal.ReleaseComObject(got);
                }
                Format();
                Picture last = null;
                long first = -1;
                bool more = false;
                while (true)
                {
                    Check(reader.ReadSample(FIRST_VIDEO, 0, out _, out int flags, out long time, out var sample), "The video can't be decoded");
                    if ((flags & 0x20) != 0) Format();  // the picture size changed (often right at the start)
                    if (sample != null)
                    {
                        if (first < 0) first = time;
                        // The picture before this one stays up until this one's time.
                        int upTo = Math.Min(most, (int)Math.Ceiling((time - first) / 10000.0 / stepMs));
                        if (last != null && upTo > beats) { show?.Invoke(last, upTo - beats); beats = upTo; }
                        if (beats >= most) { more = true; Marshal.ReleaseComObject(sample); break; }
                        if (show == null)
                        {
                            last ??= new Picture();
                            Marshal.ReleaseComObject(sample);
                            if ((flags & 2) != 0) break;
                            continue;
                        }
                        sample.ConvertToContiguousBuffer(out var buf);
                        buf.Lock(out IntPtr p, out _, out int len);
                        int row = Math.Abs(stride);
                        if (len >= row * h)
                        {
                            var pic = new Picture { W = w, H = h, Px = new uint[w * h] };
                            var line = new int[w];
                            for (int y = 0; y < h; y++)
                            {
                                Marshal.Copy(p + (stride > 0 ? y : h - 1 - y) * row, line, 0, w);
                                for (int x = 0; x < w; x++) pic.Px[y * w + x] = (uint)line[x] | 0xFF000000u;
                            }
                            last = pic;
                        }
                        buf.Unlock();
                        Marshal.ReleaseComObject(buf);
                        Marshal.ReleaseComObject(sample);
                    }
                    if ((flags & 2) != 0) break;  // the end
                }
                if (last == null) throw new InvalidDataException("No pictures could be read from this video.");
                if (beats < most) { show?.Invoke(last, 1); beats++; }
                return more;
            }
            finally { Marshal.ReleaseComObject(reader); }
        }
        finally { MFShutdown(); }
    }

    static void Check(int hr, string what)
    {
        if (hr < 0) throw new InvalidDataException($"{what} (0x{hr:X8}).");
    }

    // IMFAttributes, and the start of IMFMediaType.
    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAttributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        [PreserveSig] int GetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out int value);
        [PreserveSig] int GetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out long value);
        void GetDouble(); void GetGUID(); void GetStringLength(); void GetString();
        void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems();
        [PreserveSig] int SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, int value);
        void SetUINT64(); void SetDouble();
        [PreserveSig] int SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, [In, MarshalAs(UnmanagedType.LPStruct)] Guid value);
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IReader
    {
        [PreserveSig] int GetStreamSelection(uint stream, out bool selected);
        [PreserveSig] int SetStreamSelection(uint stream, bool selected);
        [PreserveSig] int GetNativeMediaType(uint stream, uint index, out IAttributes type);
        [PreserveSig] int GetCurrentMediaType(uint stream, out IAttributes type);
        [PreserveSig] int SetCurrentMediaType(uint stream, IntPtr reserved, IAttributes type);
        [PreserveSig] int SetCurrentPosition(ref Guid format, IntPtr position);
        [PreserveSig] int ReadSample(uint stream, int control, out int actualStream, out int flags, out long timestamp, out ISample sample);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISample
    {
        void A0(); void A1(); void A2(); void A3(); void A4(); void A5(); void A6(); void A7(); void A8(); void A9();
        void B0(); void B1(); void B2(); void B3(); void B4(); void B5(); void B6(); void B7(); void B8(); void B9();
        void C0(); void C1(); void C2(); void C3(); void C4(); void C5(); void C6(); void C7(); void C8(); void C9();
        void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime(); void GetSampleDuration();
        void SetSampleDuration(); void GetBufferCount(); void GetBufferByIndex();
        [PreserveSig] int ConvertToContiguousBuffer(out IBuffer buffer);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IBuffer
    {
        [PreserveSig] int Lock(out IntPtr buffer, out int maxLength, out int currentLength);
        [PreserveSig] int Unlock();
    }
}
