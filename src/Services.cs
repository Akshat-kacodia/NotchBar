using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace NotchBar
{
    public class Plan
    {
        public string Date { get; set; }
        public string Text { get; set; }
        public int Alerted { get; set; }          // 0 none, 1 early reminder shown, 2 finished
    }

    public class Spot { public double X { get; set; } public double Y { get; set; } }    // top centre

    public class FocusDay { public int Minutes { get; set; } public int Sessions { get; set; } public Dictionary<string, int> Tasks { get; set; } }

    public class PinnedClip { public string Text { get; set; } public string File { get; set; } }

    public class Settings
    {
        public string City { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public int Trigger { get; set; }          // percent of the top edge that opens the bar
        public bool ShowPill { get; set; }
        public bool PauseInFullscreen { get; set; }
        public int FocusMinutes { get; set; }
        public string Notes { get; set; }
        public List<string> Files { get; set; }
        public List<string> Pinned { get; set; }  // null until the first app scan picks defaults
        public List<Plan> Plans { get; set; }
        public int RemindBefore { get; set; }
        public List<PinnedClip> Clips { get; set; }
        public bool Glass { get; set; }
        public bool Popups { get; set; }
        public bool Lyrics { get; set; }
        public bool Dock { get; set; }
        public bool FocusBreaks { get; set; }
        public bool FocusRepeat { get; set; }
        public bool FocusBlock { get; set; }
        public bool FocusSetup { get; set; }      // the starting block list has been filled in
        public int FocusGoal { get; set; }        // minutes a day
        public string FocusSound { get; set; }
        public List<string> FocusRecent { get; set; }
        public string FocusTask { get; set; }
        public List<string> BlockedApps { get; set; }
        public List<string> BlockedSites { get; set; }
        public Dictionary<string, FocusDay> FocusLog { get; set; }
        public bool RecordSystem { get; set; }
        public bool RecordMic { get; set; }
        public bool WidgetClock { get; set; }
        public bool WidgetWeather { get; set; }
        public bool WidgetPlan { get; set; }
        public int WidgetSize { get; set; }       // percent
        public bool WidgetLock { get; set; }
        public Dictionary<string, Spot> Spots { get; set; }   // widgets the user has moved

        public Settings()
        {
            City = "Delhi"; Lat = 28.65; Lon = 77.23;
            Trigger = 35; ShowPill = true; PauseInFullscreen = true; FocusMinutes = 25; Notes = "";
            Files = new List<string>(); Plans = new List<Plan>(); Clips = new List<PinnedClip>(); RemindBefore = 10; Glass = true; Popups = true; Lyrics = true;
            FocusGoal = 120; FocusSound = "Off"; FocusRecent = new List<string>();
            FocusBreaks = true; BlockedApps = new List<string>(); BlockedSites = new List<string>(); FocusLog = new Dictionary<string, FocusDay>();
            RecordSystem = true;
            Dock = WidgetClock = WidgetWeather = WidgetPlan = true; WidgetSize = 100; Spots = new Dictionary<string, Spot>();
        }

        static string FilePath { get { return Path.Combine(Log.Dir, "settings.json"); } }

        public static Settings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    byte[] raw = File.ReadAllBytes(FilePath);
                    var s = new JavaScriptSerializer().Deserialize<Settings>(Vault.OpenText(raw));
                    if (s != null)
                    {
                        if (s.Files == null) s.Files = new List<string>();
                        if (s.Plans == null) s.Plans = new List<Plan>();
                        if (s.BlockedApps == null) s.BlockedApps = new List<string>();
                        if (s.BlockedSites == null) s.BlockedSites = new List<string>();
                        if (s.FocusRecent == null) s.FocusRecent = new List<string>();
                        if (s.FocusLog == null) s.FocusLog = new Dictionary<string, FocusDay>();
                        if (s.Spots == null) s.Spots = new Dictionary<string, Spot>();
                        if (s.Clips == null) s.Clips = new List<PinnedClip>();
                        if (!Vault.IsLocked(raw)) s.Save();      // saved by an older version: lock it now
                        return s;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("settings load", ex);
                try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
            }
            return new Settings();
        }

        public void Save()
        {
            try
            {
                Vault.Save(FilePath, Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this)));
            }
            catch (Exception ex) { Log.Error("settings save", ex); }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        // The app was once called TopBar. Carries "Start with Windows" over to the new name.
        public static void MoveOldStartup()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null || k.GetValue("TopBar") == null) return;
                    k.DeleteValue("TopBar", false);
                }
                RunAtStartup = true;
            }
            catch (Exception ex) { Log.Error("startup entry", ex); }
        }

        public static bool RunAtStartup
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("NotchBar") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue("NotchBar", "\"" + Assembly.GetExecutingAssembly().Location + "\" --startup");
                    else k.DeleteValue("NotchBar", false);
                }
            }
        }
    }

    class MediaInfo
    {
        public bool Has, Playing;
        public string Title = "", Artist = "", App = "", AppId = "", Album = "";
        public bool CanShuffle, CanRepeat, CanSeek, Shuffle;
        public int Repeat;      // 0 off, 1 this song, 2 the whole list
        public TimeSpan Position, Length;
        public DateTime At;
        public BitmapSource Art;

        public TimeSpan Now()
        {
            var p = Playing ? Position + (DateTime.UtcNow - At) : Position;
            if (p < TimeSpan.Zero) p = TimeSpan.Zero;
            return Length > TimeSpan.Zero && p > Length ? Length : p;
        }
    }

    // Windows' own "now playing" session, reached by reflection so no Windows SDK is needed to build.
    class MediaService
    {
        const string NS = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType=WindowsRuntime";
        object manager;
        Type managerType;
        MethodInfo asTask, asStream;
        class ArtSlot { public string Key; public BitmapSource Art; public int Tries; public uint Hash; public bool Found; }
        readonly Dictionary<string, ArtSlot> covers = new Dictionary<string, ArtSlot>();     // one for each player
        bool modesFailed, musicFailed;
        int round; string runningApp = "";
        public Func<string, bool> IsMusicApp;       // decides from an app id
        volatile bool broken;
        readonly object gate = new object();
        public volatile bool Active = true;
        public event Action<MediaInfo> Changed;         // whatever Windows considers current
        public event Action<MediaInfo> MusicChanged;    // only music apps, even while something else is current

        public void Start()
        {
            var t = new Thread(Loop);
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        void Loop()
        {
            try
            {
                Init();
                Log.Write("media: ready");
            }
            catch (Exception ex) { Log.Error("media init", ex); broken = true; return; }
            string lastErr = null;
            while (true)
            {
                if (Active)
                {
                    try { ReadAll(); }
                    catch (Exception ex)
                    {
                        if (lastErr != ex.Message) Log.Error("media read", ex);
                        lastErr = ex.Message;
                    }
                }
                Thread.Sleep(900);
            }
        }

        void Init()
        {
            var asm = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            asTask = asm.GetType("System.WindowsRuntimeSystemExtensions").GetMethods().First(m =>
                m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1 &&
                m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
            asStream = asm.GetType("System.IO.WindowsRuntimeStreamExtensions").GetMethods().First(m =>
                m.Name == "AsStreamForRead" && m.GetParameters().Length == 1);
            managerType = Type.GetType(NS, true);
            manager = Await(managerType.GetMethod("RequestAsync").Invoke(null, null), managerType);
        }

        object Await(object op, Type result)
        {
            var task = (Task)asTask.MakeGenericMethod(result).Invoke(null, new[] { op });
            if (!task.Wait(4000)) throw new TimeoutException("Windows media call timed out");
            return task.GetType().GetProperty("Result").GetValue(task, null);
        }

        // Runs an async WinRT method and unwraps its result type from the declared signature.
        object CallAsync(Type t, object o, string name, params object[] args)
        {
            var m = t.GetMethods().First(x => x.Name == name && x.GetParameters().Length == args.Length);
            // Windows' own option types are passed as plain numbers.
            var p = m.GetParameters();
            for (int i = 0; i < args.Length; i++) if (p[i].ParameterType.IsEnum) args[i] = Enum.ToObject(p[i].ParameterType, args[i]);
            return Await(m.Invoke(o, args), m.ReturnType.GetGenericArguments()[0]);
        }

        static object Get(Type t, object o, string prop) { return t.GetProperty(prop).GetValue(o, null); }
        static Type PT(Type t, string prop) { return t.GetProperty(prop).PropertyType; }

        object Session(out Type st)
        {
            var m = managerType.GetMethod("GetCurrentSession");
            st = m.ReturnType;
            return m.Invoke(manager, null);
        }

        // The music app's own session: the one playing if there are several.
        object MusicSession(out Type st)
        {
            var m = managerType.GetMethod("GetSessions");
            st = m.ReturnType.GetGenericArguments()[0];
            var list = m.Invoke(manager, null);
            if (list == null || IsMusicApp == null) return null;
            int n = (int)typeof(IReadOnlyCollection<>).MakeGenericType(st).GetProperty("Count").GetValue(list, null);
            object first = null;
            for (int i = 0; i < n; i++)
            {
                var s = m.ReturnType.GetProperty("Item").GetValue(list, new object[] { i });
                if (s == null || !IsMusicApp((string)Get(st, s, "SourceAppUserModelId") ?? "")) continue;
                if (first == null) first = s;
                var pb = st.GetMethod("GetPlaybackInfo");
                var state = pb.Invoke(s, null);
                if (state != null && Get(pb.ReturnType, state, "PlaybackStatus").ToString() == "Playing") return s;
            }
            return first;
        }

        void ReadAll()
        {
            MediaInfo any, music;
            lock (gate)
            {
                Type st, mt;
                object s = Session(out st), m = null;
                mt = st;
                try { m = MusicSession(out mt); }
                catch (Exception ex) { if (!musicFailed) Log.Error("music app", ex); musicFailed = true; }
                any = Read(st, s);
                string id = m == null ? null : (string)Get(mt, m, "SourceAppUserModelId") ?? "";
                music = m == null ? new MediaInfo() : any.Has && any.AppId == id ? any : Read(mt, m);
            }
            if (!music.Has)
            {
                // Nothing played yet, but the app may still be open.
                if (round % 4 == 0) runningApp = Logic.RunningMusicApp();
                round++;
                music.App = runningApp;
            }
            if (Changed != null) Changed(any);
            if (MusicChanged != null) MusicChanged(music);
        }

        MediaInfo Read(Type st, object s)
        {
            var info = new MediaInfo();
            info.At = DateTime.UtcNow;
            if (s == null) return info;

            var pm = st.GetMethod("TryGetMediaPropertiesAsync");
            Type mt = pm.ReturnType.GetGenericArguments()[0];
            var props = Await(pm.Invoke(s, null), mt);
            if (props == null) return info;
            info.Title = (string)Get(mt, props, "Title") ?? "";
            info.Artist = (string)Get(mt, props, "Artist") ?? "";
            info.Album = (string)Get(mt, props, "AlbumTitle") ?? "";
            info.AppId = (string)Get(st, s, "SourceAppUserModelId") ?? "";
            info.App = FriendlyApp(info.AppId);
            info.Has = info.Title.Length > 0;

            var bm = st.GetMethod("GetPlaybackInfo");
            var pb = bm.Invoke(s, null);
            info.Playing = pb != null && Get(bm.ReturnType, pb, "PlaybackStatus").ToString() == "Playing";

            if (pb != null) try
            {
                Type bt = bm.ReturnType, ct = PT(bt, "Controls");
                var c = Get(bt, pb, "Controls");
                info.CanShuffle = (bool)Get(ct, c, "IsShuffleEnabled"); info.CanRepeat = (bool)Get(ct, c, "IsRepeatEnabled");
                info.CanSeek = (bool)Get(ct, c, "IsPlaybackPositionEnabled");
                object on = Get(bt, pb, "IsShuffleActive"), mode = Get(bt, pb, "AutoRepeatMode");
                info.Shuffle = on != null && (bool)on;
                info.Repeat = mode == null ? 0 : Convert.ToInt32(mode);
            }
            catch (Exception ex) { if (!modesFailed) Log.Error("player options", ex); modesFailed = true; }     // extras only

            var tm = st.GetMethod("GetTimelineProperties");
            var tl = tm.Invoke(s, null);
            if (tl != null)
            {
                info.Position = (TimeSpan)Get(tm.ReturnType, tl, "Position");
                info.Length = (TimeSpan)Get(tm.ReturnType, tl, "EndTime");
                var upd = ((DateTimeOffset)Get(tm.ReturnType, tl, "LastUpdatedTime")).UtcDateTime;
                if (upd.Year > 2000 && upd <= info.At) info.At = upd;
            }

            // Players often publish the cover a moment after the title, so re-read it a few times.
            string key = info.Title + "|" + info.Artist;
            // The old cover stays until then, so the change can fade.
            ArtSlot slot;
            if (!covers.TryGetValue(info.AppId, out slot)) covers[info.AppId] = slot = new ArtSlot();
            if (key != slot.Key) { slot.Key = key; slot.Tries = 0; slot.Found = false; }
            if (slot.Tries < 3)
            {
                slot.Tries++;
                try { var a = ReadArt(mt, props, slot, info.AppId); if (a != null) { slot.Art = a; slot.Found = true; } }
                catch (Exception ex) { Log.Error("album art", ex); }
                if (slot.Tries == 3 && !slot.Found) { slot.Art = null; slot.Hash = 0; }
            }
            info.Art = slot.Art;
            return info;
        }

        BitmapSource ReadArt(Type mt, object props, ArtSlot slot, string app)
        {
            var r = Get(mt, props, "Thumbnail");
            if (r == null) return null;
            var stream = CallAsync(PT(mt, "Thumbnail"), r, "OpenReadAsync");
            if (stream == null) return null;
            try
            {
                using (var net = (Stream)asStream.Invoke(null, new[] { stream }))
                using (var ms = new MemoryStream())
                {
                    net.CopyTo(ms);
                    if (ms.Length == 0) return null;
                    // The same picture again keeps the same object, so nothing flickers.
                    uint hash = 2166136261;
                    foreach (byte x in ms.ToArray()) hash = unchecked((hash ^ x) * 16777619);
                    if (hash == slot.Hash && slot.Art != null) return slot.Art;
                    ms.Position = 0;
                    BitmapSource b = Decode(ms, 0);
                    int w = b.PixelWidth, h = b.PixelHeight, side = Math.Max(w, h);
                    Log.Write("cover from " + app + ": " + w + "x" + h);
                    if (side > 700) { ms.Position = 0; b = Decode(ms, 480); }
                    else if (side < 236) b = Enlarge(b, 320.0 / side);
                    slot.Hash = hash;
                    return b;
                }
            }
            finally { var d = stream as IDisposable; if (d != null) d.Dispose(); }
        }

        static BitmapSource Decode(Stream s, int width)
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            if (width > 0) b.DecodePixelWidth = width;
            b.StreamSource = s;
            b.EndInit();
            b.Freeze();
            return b;
        }

        static BitmapSource Enlarge(BitmapSource b, double k)
        {
            int w = b.PixelWidth, h = b.PixelHeight, nw = (int)Math.Round(w * k), nh = Math.Max(1, (int)Math.Round(h * k));
            var px = new byte[w * h * 4];
            new FormatConvertedBitmap(b, System.Windows.Media.PixelFormats.Bgr32, null, 0).CopyPixels(px, w * 4, 0);
            var r = BitmapSource.Create(nw, nh, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, Pixels.Enlarge(px, w, h, nw, nh), nw * 4);
            r.Freeze();
            return r;
        }

        static string FriendlyApp(string id)
        {
            string l = id.ToLowerInvariant();
            if (Logic.MusicName(id).Length > 0) return Logic.MusicName(id);
            foreach (var n in new[] { "Chrome", "Edge", "Firefox", "Brave", "VLC", "Opera" })
                if (l.Contains(n.ToLowerInvariant())) return n;
            return "";
        }

        void Command(string method, byte fallbackKey, params object[] args) { Send(false, method, fallbackKey, args); }
        // For the music app, whichever player Windows considers current.
        public void Music(string method, params object[] args) { Send(true, method, 0, args); }

        void Send(bool music, string method, byte fallbackKey, object[] args)
        {
            Task.Run(() =>
            {
                try
                {
                    if (!broken && manager != null)
                    {
                        lock (gate)
                        {
                            Type st;
                            var s = music ? MusicSession(out st) : Session(out st);
                            if (s != null && (bool)CallAsync(st, s, method, args)) return;
                        }
                    }
                }
                catch (Exception ex) { Log.Error(method, ex); }
                if (fallbackKey != 0) Native.Key(fallbackKey);
            });
        }

        public void Toggle() { Command("TryTogglePlayPauseAsync", 0xB3); }
        public void Next() { Command("TrySkipNextAsync", 0xB0); }
        public void Previous() { Command("TrySkipPreviousAsync", 0xB1); }
        public void Seek(TimeSpan t) { Command("TryChangePlaybackPositionAsync", 0, t.Ticks); }
    }

    static class Volume
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumerator { void EnumAudioEndpoints(int a, int b, out IntPtr c); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice { 
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int OpenPropertyStore(int access, out IStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore
        {
            void GetCount(out uint n); void GetAt(uint i, out PropKey k);
            [PreserveSig] int GetValue(ref PropKey k, out PropValue v);
        }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMeter { [PreserveSig] int GetPeakValue(out float peak); }
        [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Id; public uint Pid; }
        [StructLayout(LayoutKind.Sequential)] struct PropValue { public ushort Type, R1, R2, R3; public IntPtr P, P2; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropValue v);
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEndpoint
        {
            void RegisterControlChangeNotify(IntPtr n); void UnregisterControlChangeNotify(IntPtr n);
            void GetChannelCount(out int n);
            void SetMasterVolumeLevel(float db, ref Guid ctx); void SetMasterVolumeLevelScalar(float v, ref Guid ctx);
            void GetMasterVolumeLevel(out float db); void GetMasterVolumeLevelScalar(out float v);
            void SetChannelVolumeLevel(uint c, float db, ref Guid ctx); void SetChannelVolumeLevelScalar(uint c, float v, ref Guid ctx);
            void GetChannelVolumeLevel(uint c, out float db); void GetChannelVolumeLevelScalar(uint c, out float v);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid ctx); void GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }

        // Opened fresh each time so switching to headphones is picked up.
        static T With<T>(Func<IEndpoint, T> f, T fail)
        {
            object en = null, ep = null; IDevice dev = null;
            try
            {
                en = new Enumerator();
                if (((IEnumerator)en).GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return fail;
                var iid = typeof(IEndpoint).GUID;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out ep) != 0) return fail;
                return f((IEndpoint)ep);
            }
            catch (Exception ex) { Log.Error("volume", ex); return fail; }
            finally
            {
                if (ep != null) Marshal.ReleaseComObject(ep);
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (en != null) Marshal.ReleaseComObject(en);
            }
        }

        static T WithDevice<T>(Func<IDevice, T> f, T fail)
        {
            object en = null; IDevice dev = null;
            try
            {
                en = new Enumerator();
                return ((IEnumerator)en).GetDefaultAudioEndpoint(0, 1, out dev) == 0 && dev != null ? f(dev) : fail;
            }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (en != null) Marshal.ReleaseComObject(en);
            }
        }

        public static string DeviceId() { return WithDevice(d => { string id; return d.GetId(out id) == 0 ? id : null; }, (string)null); }

        // Such as "Headphones (WH-1000XM4)".
        public static string DeviceName()
        {
            return WithDevice(d =>
            {
                IStore s;
                if (d.OpenPropertyStore(0, out s) != 0) return null;
                try
                {
                    var k = new PropKey(); k.Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"); k.Pid = 14;
                    PropValue v;
                    if (s.GetValue(ref k, out v) != 0) return null;
                    try { return v.Type == 31 ? Marshal.PtrToStringUni(v.P) : null; }
                    finally { PropVariantClear(ref v); }
                }
                finally { Marshal.ReleaseComObject(s); }
            }, (string)null);
        }

        static IMeter meter;
        static int meterAt;

        // Loudness of the current output, 0 to 1. Reopened every few seconds to follow device changes.
        public static double Peak()
        {
            if (meter == null || Environment.TickCount - meterAt > 3000)
            {
                CloseMeter();
                meterAt = Environment.TickCount;
                meter = WithDevice(d => { object o; var iid = typeof(IMeter).GUID; return d.Activate(ref iid, 23, IntPtr.Zero, out o) == 0 ? (IMeter)o : null; }, (IMeter)null);
            }
            float p = 0;
            return meter != null && meter.GetPeakValue(out p) == 0 ? p : 0;
        }

        public static void CloseMeter()
        {
            if (meter != null) Marshal.ReleaseComObject(meter);
            meter = null;
        }

        public static double Level
        {
            get { return With(e => { float v; e.GetMasterVolumeLevelScalar(out v); return (double)v; }, -1.0); }
            set { With(e => { var g = Guid.Empty; e.SetMasterVolumeLevelScalar((float)Math.Max(0, Math.Min(1, value)), ref g); return 0; }, 0); }
        }
        public static bool Muted
        {
            get { return With(e => { bool m; e.GetMute(out m); return m; }, false); }
            set { With(e => { var g = Guid.Empty; e.SetMute(value, ref g); return 0; }, 0); }
        }
    }

    static class Brightness
    {
        static int wanted = -1;
        static int running;

        // -1 when the display has no software brightness (most external monitors).
        public static int Read()
        {
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                    foreach (ManagementObject o in s.Get()) return Convert.ToInt32(o["CurrentBrightness"]);
            }
            catch (Exception ex) { Log.Error("brightness read", ex); }
            return -1;
        }

        public static void Set(int v)
        {
            Interlocked.Exchange(ref wanted, v);
            if (Interlocked.CompareExchange(ref running, 1, 0) != 0) return;
            Task.Run(() =>
            {
                try
                {
                    int v2;
                    while ((v2 = Interlocked.Exchange(ref wanted, -1)) >= 0)
                        using (var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods"))
                            foreach (ManagementObject o in s.Get()) o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)v2 });
                }
                catch (Exception ex) { Log.Error("brightness set", ex); }
                finally { Interlocked.Exchange(ref running, 0); }
            });
        }
    }

    static class Sys
    {
        static long lastIdle, lastTotal;

        public static int Cpu()
        {
            long i, k, u;
            if (!Native.GetSystemTimes(out i, out k, out u)) return 0;
            long total = k + u, dt = total - lastTotal, di = i - lastIdle;
            lastTotal = total; lastIdle = i;
            return dt <= 0 ? 0 : (int)Math.Max(0, Math.Min(100, 100 - di * 100 / dt));
        }

        public static int Ram()
        {
            var m = new Native.MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            return Native.GlobalMemoryStatusEx(ref m) ? (int)m.dwMemoryLoad : 0;
        }

        // Percent, or -1 without a battery.
        public static int Battery(out bool charging)
        {
            Native.SYSTEM_POWER_STATUS s;
            charging = false;
            if (!Native.GetSystemPowerStatus(out s) || s.BatteryLifePercent > 100) return -1;
            charging = s.ACLineStatus == 1;
            return s.BatteryLifePercent;
        }

        const string Theme = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        public static bool DarkMode
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(Theme)) return k != null && Convert.ToInt32(k.GetValue("AppsUseLightTheme", 1)) == 0; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Theme))
                {
                    k.SetValue("AppsUseLightTheme", value ? 0 : 1, RegistryValueKind.DWord);
                    k.SetValue("SystemUsesLightTheme", value ? 0 : 1, RegistryValueKind.DWord);
                }
                Task.Run(() => { IntPtr r; Native.SendMessageTimeout((IntPtr)0xFFFF, 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 500, out r); });
            }
        }

        public static void Open(string target, string args)
        {
            try
            {
                var p = new System.Diagnostics.ProcessStartInfo(target, args ?? "");
                p.UseShellExecute = true;
                var proc = System.Diagnostics.Process.Start(p);
                if (proc != null) proc.Dispose();
            }
            catch (Exception ex) { Log.Error("open " + target, ex); }
        }
    }

    class WeatherInfo { public int Temp, High, Low, Code; public bool Day; }

    static class Weather
    {
        static Dictionary<string, object> Fetch(string url)
        {
            using (var c = new WebClient())
            {
                c.Encoding = Encoding.UTF8;
                return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(c.DownloadString(url));
            }
        }

        static int Num(object o)
        {
            var l = o as System.Collections.IList;
            return (int)Math.Round(Convert.ToDouble(l != null ? l[0] : o, CultureInfo.InvariantCulture));
        }

        public static WeatherInfo Get(double lat, double lon)
        {
            var j = Fetch(string.Format(CultureInfo.InvariantCulture,
                "https://api.open-meteo.com/v1/forecast?latitude={0:0.###}&longitude={1:0.###}&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1", lat, lon));
            var cur = (Dictionary<string, object>)j["current"];
            var day = (Dictionary<string, object>)j["daily"];
            var w = new WeatherInfo();
            w.Temp = Num(cur["temperature_2m"]); w.Code = Num(cur["weather_code"]); w.Day = Num(cur["is_day"]) == 1;
            w.High = Num(day["temperature_2m_max"]); w.Low = Num(day["temperature_2m_min"]);
            return w;
        }

        public static bool Find(string city, out string name, out double lat, out double lon)
        {
            name = null; lat = lon = 0;
            var j = Fetch("https://geocoding-api.open-meteo.com/v1/search?count=1&name=" + Uri.EscapeDataString(city));
            object r;
            if (!j.TryGetValue("results", out r)) return false;
            var l = r as System.Collections.IList;
            if (l == null || l.Count == 0) return false;
            var d = (Dictionary<string, object>)l[0];
            name = (string)d["name"];
            lat = Convert.ToDouble(d["latitude"], CultureInfo.InvariantCulture);
            lon = Convert.ToDouble(d["longitude"], CultureInfo.InvariantCulture);
            return true;
        }

        public static string Describe(int c)
        {
            if (c == 0) return "Clear sky";
            if (c <= 2) return "Partly cloudy";
            if (c == 3) return "Overcast";
            if (c <= 48) return "Fog";
            if (c <= 57) return "Drizzle";
            if (c <= 67) return "Rain";
            if (c <= 77) return "Snow";
            if (c <= 82) return "Showers";
            if (c <= 86) return "Snow showers";
            return "Thunderstorm";
        }
    }

    class AppEntry { public string Name, Id, Exe; }

    // Installed apps, including Store apps, from Windows' own Applications folder. Runs on one STA thread.
    class AppIndex
    {
        public List<AppEntry> All = new List<AppEntry>();
        readonly System.Collections.Concurrent.BlockingCollection<Action> work = new System.Collections.Concurrent.BlockingCollection<Action>();
        readonly Dictionary<string, BitmapSource> icons = new Dictionary<string, BitmapSource>();

        public AppIndex()
        {
            var t = new Thread(() => { foreach (var a in work.GetConsumingEnumerable()) try { a(); } catch (Exception ex) { Log.Error("shell", ex); } });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public void Scan(Action<List<AppEntry>> done)
        {
            work.Add(() =>
            {
                var list = new List<AppEntry>();
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                foreach (dynamic it in shell.NameSpace("shell:AppsFolder").Items())
                {
                    string n = it.Name, id = it.Path;
                    if (string.IsNullOrEmpty(n) || n.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                    var e = new AppEntry(); e.Name = n; e.Id = id;
                    // The program a shortcut points to, used to match open windows to apps.
                    try { object target = it.ExtendedProperty("System.Link.TargetParsingPath"); e.Exe = target as string; } catch { }
                    list.Add(e);
                }
                list = list.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                Log.Write("apps: " + list.Count);
                done(list);
            });
        }

        public void Image(string path, int px, bool iconOnly, Action<BitmapSource> done)
        {
            work.Add(() =>
            {
                BitmapSource b;
                string key = path + "|" + px;
                if (!icons.TryGetValue(key, out b))
                {
                    b = Native.ShellImage(path, px, iconOnly);
                    if (b != null) icons[key] = b;
                }
                if (b != null) done(b);
            });
        }

        public static string ShellPath(string id) { return @"shell:AppsFolder\" + id; }
        public static void Launch(string id) { Sys.Open("explorer.exe", "\"" + ShellPath(id) + "\""); }
    }
}
