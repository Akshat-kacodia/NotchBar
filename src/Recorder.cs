using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace NotchBar
{
    // Records one monitor to an MP4 (H.264 and AAC) with Windows' own Media Foundation encoder.
    // Everything runs on a single thread, so video, sound and the file writer never race each other.
    class Recorder
    {
        const int Fps = 30, Rate = 48000;

        public readonly string FilePath;
        public string Warning;
        readonly Native.RECT area;
        readonly bool system, mic;
        readonly Stopwatch clock = new Stopwatch();
        readonly Thread thread;
        volatile bool stop;
        public event Action<Exception> Finished;

        public TimeSpan Elapsed { get { return clock.Elapsed; } }

        public Recorder(string file, Native.RECT monitor, bool systemSound, bool microphone)
        {
            FilePath = file; area = monitor; system = systemSound; mic = microphone;
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.AboveNormal;
            thread.SetApartmentState(ApartmentState.MTA);
        }

        public void Start() { thread.Start(); }
        public void Stop() { stop = true; }
        public void Wait(int ms) { if (thread.IsAlive) thread.Join(ms); }

        // ---------- Media Foundation ----------
        // Interfaces list only the leading methods that are used; gaps keep the others in their right slots.

        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAttributes
        {
            void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9();
            void a10(); void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18();
            void SetUINT32(ref Guid k, uint v);
        }

        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMediaType
        {
            void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9();
            void a10(); void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18();
            void SetUINT32(ref Guid k, uint v); void SetUINT64(ref Guid k, ulong v); void a21(); void SetGUID(ref Guid k, ref Guid v);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISample
        {
            void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void a10();
            void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18(); void a19(); void a20();
            void a21(); void a22(); void a23(); void a24(); void a25(); void a26(); void a27(); void a28(); void a29(); void a30();
            void GetFlags(out uint f); void SetFlags(uint f); void GetTime(out long t); void SetTime(long t); void GetDuration(out long d); void SetDuration(long d);
            void GetBufferCount(out uint n); void GetBufferByIndex(uint i, out IBuffer b); void ConvertToContiguousBuffer(out IBuffer b); void AddBuffer(IBuffer b);
        }

        [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IBuffer { void Lock(out IntPtr p, out uint max, out uint cur); void Unlock(); void GetCurrentLength(out uint n); void SetCurrentLength(uint n); }

        [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISinkWriter
        {
            void AddStream(IMediaType t, out uint index); void SetInputMediaType(uint index, IMediaType t, IAttributes p);
            void BeginWriting(); void WriteSample(uint index, ISample s); void SendStreamTick(uint index, long t); void PlaceMarker(uint index, IntPtr p);
            void NotifyEndOfSegment(uint index); void Flush(uint index); void Finish();
        }

        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFStartup(uint version, uint flags);
        [DllImport("mfplat.dll")] static extern int MFShutdown();
        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateAttributes(out IAttributes a, uint size);
        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateMediaType(out IMediaType t);
        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateSample(out ISample s);
        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateMemoryBuffer(uint size, out IBuffer b);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void MFCreateSinkWriterFromURL(string url, IntPtr stream, IAttributes a, out ISinkWriter w);

        static readonly Guid Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
            Bitrate = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"),
            FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"),
            PixelAspect = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Stride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
            Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), SampleRate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"),
            Bits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), BytesPerSecond = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731"),
            BlockAlign = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d"),
            UseHardware = new Guid("a634a91c-822b-41b9-a494-4de4643612b0"), NoThrottle = new Guid("08b845d8-2b74-4afe-9d53-be16d2d5ae4f"),
            Video = Format(0x73646976), Audio = Format(0x73647561), H264 = Format(0x34363248), Rgb32 = Format(22), Aac = Format(0x1610), Pcm = Format(1);

        static Guid Format(uint code) { return new Guid(code, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71); }

        static void Set(IMediaType t, Guid k, Guid v) { t.SetGUID(ref k, ref v); }
        static void Set(IMediaType t, Guid k, uint v) { t.SetUINT32(ref k, v); }
        static void Set(IMediaType t, Guid k, uint high, uint low) { t.SetUINT64(ref k, ((ulong)high << 32) | low); }

        static IMediaType VideoType(Guid format, int w, int h)
        {
            IMediaType t;
            MFCreateMediaType(out t);
            Set(t, Major, Video); Set(t, Subtype, format); Set(t, Interlace, 2);
            Set(t, FrameSize, (uint)w, (uint)h); Set(t, FrameRate, Fps, 1); Set(t, PixelAspect, 1, 1);
            return t;
        }

        static IMediaType AudioType(Guid format)
        {
            IMediaType t;
            MFCreateMediaType(out t);
            Set(t, Major, Audio); Set(t, Subtype, format); Set(t, Channels, 2); Set(t, SampleRate, Rate); Set(t, Bits, 16);
            return t;
        }

        static ISinkWriter Open(string file, int w, int h, bool sound, bool hardware, out uint video, out uint audio)
        {
            IAttributes a;
            MFCreateAttributes(out a, 2);
            Guid k = UseHardware; a.SetUINT32(ref k, hardware ? 1u : 0u);
            k = NoThrottle; a.SetUINT32(ref k, 1);
            ISinkWriter wr;
            MFCreateSinkWriterFromURL(file, IntPtr.Zero, a, out wr);
            try
            {
                var o = VideoType(H264, w, h);
                Set(o, Bitrate, (uint)Math.Max(6000000, Math.Min(24000000, (long)w * h * Fps / 9)));
                wr.AddStream(o, out video);
                var i = VideoType(Rgb32, w, h);
                Set(i, Stride, unchecked((uint)(-w * 4)));      // rows are stored bottom to top
                wr.SetInputMediaType(video, i, null);
                audio = 0;
                if (sound)
                {
                    var ao = AudioType(Aac); Set(ao, BytesPerSecond, 20000);
                    wr.AddStream(ao, out audio);
                    var ai = AudioType(Pcm); Set(ai, BlockAlign, 4); Set(ai, BytesPerSecond, Rate * 4);
                    wr.SetInputMediaType(audio, ai, null);
                }
                wr.BeginWriting();
                return wr;
            }
            catch { Marshal.FinalReleaseComObject(wr); throw; }
        }

        // ---------- Screen ----------

        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPels, biYPels, biClrUsed, biClrImportant, colors;
        }
        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public Native.POINT pt; }
        [StructLayout(LayoutKind.Sequential)] struct ICONINFO { [MarshalAs(UnmanagedType.Bool)] public bool fIcon; public int x, y; public IntPtr mask, color; }
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO c);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr h, out ICONINFO i);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, uint step, IntPtr brush, uint flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint op);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] static extern void CopyMemory(IntPtr to, IntPtr from, UIntPtr n);
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

        void DrawCursor(IntPtr dc)
        {
            var c = new CURSORINFO(); c.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
            if (!GetCursorInfo(ref c) || c.flags != 1) return;
            ICONINFO i;
            if (!GetIconInfo(c.hCursor, out i)) return;
            if (i.mask != IntPtr.Zero) DeleteObject(i.mask);
            if (i.color != IntPtr.Zero) DeleteObject(i.color);
            DrawIconEx(dc, c.pt.X - area.Left - i.x, c.pt.Y - area.Top - i.y, c.hCursor, 0, 0, 0, IntPtr.Zero, 3);
        }

        static int References(object o) { return Marshal.Release(Marshal.GetIUnknownForObject(o)); }

        // ---------- The recording itself ----------

        void Run()
        {
            Exception error = null;
            bool started = false;
            timeBeginPeriod(1);
            try { Native.SetThreadExecutionState(0x80000003); MFStartup(0x20070, 0); started = true; Record(); }
            catch (Exception ex) { error = ex; Log.Error("recording", ex); }
            finally
            {
                clock.Stop();
                if (started) MFShutdown();
                timeEndPeriod(1);
                Native.SetThreadExecutionState(0x80000000);
            }
            if (Finished != null) Finished(error);
        }

        void Record()
        {
            int w = (area.Right - area.Left) & ~1, h = (area.Bottom - area.Top) & ~1;
            uint size = (uint)(w * h * 4), video, audio;
            var sources = new List<SoundSource>();
            IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), bmp = IntPtr.Zero, old = IntPtr.Zero, bits;
            ISinkWriter writer = null;
            try
            {
                if (system) AddSource(sources, true);
                if (mic) AddSource(sources, false);
                bool sound = sources.Count > 0;
                try { writer = Open(FilePath, w, h, sound, true, out video, out audio); }
                catch (Exception ex)
                {
                    Log.Error("hardware encoder, trying software", ex);
                    writer = Open(FilePath, w, h, sound, false, out video, out audio);
                }

                var bi = new BITMAPINFO();
                bi.biSize = 40; bi.biWidth = w; bi.biHeight = h; bi.biPlanes = 1; bi.biBitCount = 32;
                bmp = CreateDIBSection(screen, ref bi, 0, out bits, IntPtr.Zero, 0);
                if (bmp == IntPtr.Zero) throw new InvalidOperationException("Not enough memory to capture the screen");
                old = SelectObject(dc, bmp);

                // A frame buffer is reused only once the encoder has let go of it. If none is free, the frame is
                // skipped, so a slow encoder costs smoothness rather than memory.
                var pool = new IBuffer[5]; var rest = new int[pool.Length];
                for (int i = 0; i < pool.Length; i++)
                {
                    MFCreateMemoryBuffer(size, out pool[i]);
                    pool[i].SetCurrentLength(size);
                    rest[i] = References(pool[i]);
                }

                long frames = 0, skipped = 0, soundFrames = 0;
                double next = 0, diskCheck = 5;
                foreach (var s in sources) s.Start();
                clock.Start();
                Log.Write("recording " + w + "x" + h + ", sound sources " + sources.Count);
                while (!stop)
                {
                    double t = clock.Elapsed.TotalSeconds;
                    if (sound) WriteSound(writer, audio, sources, t, ref soundFrames);
                    if (t >= diskCheck)
                    {
                        diskCheck = t + 5;
                        if (new DriveInfo(Path.GetPathRoot(FilePath)).AvailableFreeSpace < 500L * 1024 * 1024) { Warning = "Stopped because the disk is almost full"; break; }
                    }
                    if (t < next) { Thread.Sleep(1); continue; }
                    next = Math.Max(next + 1.0 / Fps, t - 0.5 / Fps);

                    int free = -1;
                    for (int i = 0; i < pool.Length && free < 0; i++) if (References(pool[i]) <= rest[i]) free = i;
                    if (free < 0) { skipped++; continue; }
                    // While the screen is locked this fails and the last picture is simply repeated.
                    if (BitBlt(dc, 0, 0, w, h, screen, area.Left, area.Top, 0x00CC0020)) DrawCursor(dc);
                    GdiFlush();
                    IntPtr p; uint max, cur;
                    pool[free].Lock(out p, out max, out cur);
                    CopyMemory(p, bits, (UIntPtr)size);
                    pool[free].Unlock();
                    Write(writer, video, pool[free], (long)(t * 1e7), 10000000 / Fps);
                    frames++;
                }
                clock.Stop();
                Log.Write("recorded " + clock.Elapsed.TotalSeconds.ToString("0.0") + "s, " + frames + " frames, " + skipped + " skipped");
                if (frames > 0) writer.Finish();
                foreach (var b in pool) Marshal.ReleaseComObject(b);
            }
            finally
            {
                foreach (var s in sources) s.Dispose();
                if (writer != null) Marshal.FinalReleaseComObject(writer);
                if (old != IntPtr.Zero) SelectObject(dc, old);
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen);
            }
        }

        static void Write(ISinkWriter w, uint stream, IBuffer b, long time, long length)
        {
            ISample s;
            MFCreateSample(out s);
            try { s.AddBuffer(b); s.SetTime(time); s.SetDuration(length); w.WriteSample(stream, s); }
            finally { Marshal.ReleaseComObject(s); }
        }

        void AddSource(List<SoundSource> list, bool loopback)
        {
            try { list.Add(new SoundSource(loopback)); }
            catch (Exception ex)
            {
                Log.Error(loopback ? "system sound" : "microphone", ex);
                Warning = loopback ? "Laptop sound could not be recorded" : "The microphone could not be recorded";
            }
        }

        // Sound is written up to a moment ago, by the same clock as the video, with silence wherever a source has nothing.
        static void WriteSound(ISinkWriter w, uint stream, List<SoundSource> sources, double t, ref long done)
        {
            foreach (var s in sources) s.Pull();
            long n = (long)((t - SoundSource.Delay) * Rate) - done;
            if (n < Rate / 50) return;
            if (n > Rate) n = Rate;
            var mix = new int[n * 2];
            foreach (var s in sources) s.Mix(mix);
            var pcm = new short[mix.Length];
            for (int i = 0; i < mix.Length; i++) pcm[i] = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, mix[i]));
            IBuffer b;
            MFCreateMemoryBuffer((uint)(pcm.Length * 2), out b);
            try
            {
                IntPtr p; uint max, cur;
                b.Lock(out p, out max, out cur);
                Marshal.Copy(pcm, 0, p, pcm.Length);
                b.Unlock();
                b.SetCurrentLength((uint)(pcm.Length * 2));
                Write(w, stream, b, done * 10000000 / Rate, n * 10000000 / Rate);
            }
            finally { Marshal.ReleaseComObject(b); }
            done += n;
        }

        // What the laptop is playing, or the default microphone, as 48 kHz stereo.
        class SoundSource : IDisposable
        {
            public const double Delay = 0.06;
            const int Ready = (int)(Rate * Delay) * 2;

            [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
            [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IEnumerator { void a1(); void GetDefaultAudioEndpoint(int flow, int role, out IDevice d); }
            [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IDevice { void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
            [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IClient
            {
                void Initialize(int share, uint flags, long buffer, long period, ref WaveFormat f, IntPtr session);
                void a2(); void a3(); void a4(); void a5(); void a6(); void a7();
                void Start(); void Stop(); void Reset(); void a11();
                void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            }
            [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface ICapture
            {
                [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong pos, out ulong time);
                [PreserveSig] int ReleaseBuffer(uint frames);
                [PreserveSig] int GetNextPacketSize(out uint frames);
            }
            [StructLayout(LayoutKind.Sequential, Pack = 2)] struct WaveFormat { public ushort Tag, Channels; public uint Rate, Bytes; public ushort Align, Bits, Extra; }

            readonly IClient client;
            readonly ICapture capture;
            readonly Queue<short> queue = new Queue<short>();
            short[] chunk = new short[0];
            bool primed;

            public SoundSource(bool loopback)
            {
                object en = new Enumerator(), o; IDevice d;
                ((IEnumerator)en).GetDefaultAudioEndpoint(loopback ? 0 : 1, loopback ? 1 : 0, out d);
                var iid = typeof(IClient).GUID;
                d.Activate(ref iid, 23, IntPtr.Zero, out o);
                client = (IClient)o;
                var f = new WaveFormat(); f.Tag = 1; f.Channels = 2; f.Rate = Rate; f.Bits = 16; f.Align = 4; f.Bytes = Rate * 4;
                // Windows converts from whatever the device really uses.
                client.Initialize(0, 0x88000000 | (loopback ? 0x20000u : 0), 10000000, 0, ref f, IntPtr.Zero);
                iid = typeof(ICapture).GUID;
                client.GetService(ref iid, out o);
                capture = (ICapture)o;
            }

            public void Start() { client.Start(); }

            public void Pull()
            {
                uint n, flags; IntPtr p; ulong a, b;
                while (capture.GetNextPacketSize(out n) == 0 && n > 0 && capture.GetBuffer(out p, out n, out flags, out a, out b) == 0)
                {
                    int count = (int)n * 2;
                    if (chunk.Length < count) chunk = new short[count];
                    if ((flags & 2) != 0) Array.Clear(chunk, 0, count); else Marshal.Copy(p, chunk, 0, count);
                    capture.ReleaseBuffer(n);
                    for (int i = 0; i < count; i++) queue.Enqueue(chunk[i]);
                }
            }

            public void Mix(int[] into)
            {
                if (!primed && queue.Count < Ready) return;
                primed = true;
                // Never let a source drift far behind the picture.
                if (queue.Count > into.Length + Rate / 2) while (queue.Count > into.Length + Ready) queue.Dequeue();
                int n = Math.Min(into.Length, queue.Count);
                for (int i = 0; i < n; i++) into[i] += queue.Dequeue();
                if (n < into.Length) primed = false;
            }

            public void Dispose()
            {
                try { client.Stop(); } catch { }
                Marshal.ReleaseComObject(capture); Marshal.ReleaseComObject(client);
            }
        }
    }

    // The Record page and what the pill shows while recording.
    partial class Bar
    {
        Recorder recorder;
        DateTime? recordAt;     // end of the countdown
        bool saving;
        string recordKey;
        TextBlock recClock, recStatus, recLabel;
        Button recButton;

        static string RecordDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "NotchBar"); } }

        bool RecordBusy { get { return recorder != null || recordAt != null; } }

        string RecordText()
        {
            if (recordAt != null) return "Recording in " + Math.Max(1, (int)Math.Ceiling((recordAt.Value - DateTime.UtcNow).TotalSeconds));
            return saving ? "Saving video" : Clock(recorder.Elapsed);
        }

        void ToggleRecording()
        {
            if (saving) return;
            if (recordAt != null) { recordAt = null; HideFromCapture(false); RefreshRecord(); UpdatePill(); return; }
            if (recorder != null)
            {
                saving = true;
                recorder.Stop();
                RefreshRecord(); UpdatePill();
                return;
            }
            recordAt = DateTime.UtcNow.AddSeconds(3);
            if (open) CloseBar(); else UpdatePill();
            var at = recordAt;
            Later(3000, () => { if (recordAt == at) StartRecording(); });
        }

        void StartRecording()
        {
            recordAt = null;
            try
            {
                Directory.CreateDirectory(RecordDir);
                Native.POINT p;
                Native.GetCursorPos(out p);
                string file = Path.Combine(RecordDir, "Recording " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".mp4");
                var r = new Recorder(file, Native.Monitor(p).rcMonitor, cfg.RecordSystem, cfg.RecordMic);
                r.Finished += e => Dispatcher.BeginInvoke(new Action(() => RecordingDone(r, e)));
                recorder = r;
                if (!open) HideFromCapture(true);
                r.Start();
            }
            catch (Exception ex) { Log.Error("record start", ex); recorder = null; Tell("Recording could not start", ex.Message); }
            UpdatePill();
        }

        void RecordingDone(Recorder r, Exception error)
        {
            recorder = null; saving = false;
            HideFromCapture(false);
            RefreshRecord();
            pillState = null;
            if (error != null) { UpdatePill(); Tell("Recording failed", error.Message); return; }
            if (r.Warning != null) Tell("Recording saved", r.Warning);
            AddFiles(new[] { r.FilePath });
            OpenFor(7, "files");
        }

        void Tell(string head, string text) { if (Notice != null) Notice(head, text); }

        // Keeps the pill out of the video. The open bar is left visible, so it can be shown in demos.
        void HideFromCapture(bool on)
        {
            if (!Native.SetWindowDisplayAffinity(hwnd, on ? 0x11u : 0u) && on) Log.Write("pill cannot be hidden from recordings, error " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }

        FrameworkElement BuildRecord()
        {
            var left = Ui.MakeCard(Ui.Col(
                Switch("Record laptop sound", () => cfg.RecordSystem, v => cfg.RecordSystem = v),
                Switch("Record my microphone", () => cfg.RecordMic, v => cfg.RecordMic = v),
                Ui.Text("Records the whole screen your mouse is on.", 12, Ui.Dim, false).M(0, 12, 0, 0),
                Ui.Text("Saved in Videos \u203A NotchBar and added to Files.", 12, Ui.Dim, false).M(0, 4, 0, 0),
                Ui.Text(recordKey == null ? "" : "Start or stop from anywhere: " + recordKey, 12, Ui.Dim, false).M(0, 4, 0, 0)), 16);
            recClock = Ui.Text("0:00", 40, Ui.White, true);
            recStatus = Ui.Text("", 12, Ui.Dim, false).M(0, 0, 0, 14);
            recLabel = Ui.Text("", 14, Ui.White, true);
            recButton = Ui.Button(recLabel, 19, Ui.RecordRed, "Start or stop recording", ToggleRecording);
            recButton.Width = 150; recButton.Height = 38;
            recClock.HorizontalAlignment = recStatus.HorizontalAlignment = HorizontalAlignment.Center;
            var col = Ui.Col(recClock, recStatus, recButton);
            col.VerticalAlignment = VerticalAlignment.Center;
            RefreshRecord();
            return Ui.Columns("*", "10", "300").Add(left).Add(Ui.MakeCard(col, 16).At(0, 2));
        }

        void RefreshRecord()
        {
            if (recClock == null) return;
            recClock.Text = recorder != null ? Clock(recorder.Elapsed) : "0:00";
            recStatus.Text = saving ? "Saving video" : recorder != null ? "Recording" : recordAt != null ? RecordText() : "Starts after a 3 second countdown";
            recLabel.Text = RecordBusy ? "Stop" : "Start recording";
            recButton.IsEnabled = !saving;
            recButton.Background = RecordBusy ? Ui.CardHi : Ui.RecordRed;
        }
    }
}
