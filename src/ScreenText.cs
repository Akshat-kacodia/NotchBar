using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace NotchBar
{
    // Windows' own offline text recognition, reached by reflection so no Windows SDK is needed to build.
    static class Ocr
    {
        static MethodInfo asTask, asRandom;

        static Type Find(string name)
        {
            foreach (var home in new[] { "Windows.Foundation", name.Substring(0, name.LastIndexOf('.')) })
            {
                var t = Type.GetType(name + ", " + home + ", ContentType=WindowsRuntime", false);
                if (t != null) return t;
            }
            throw new NotSupportedException(name + " is not available on this version of Windows");
        }

        // Calls an async method and returns its result, along with the type it was declared to have.
        static object Call(Type t, object o, string name, out Type result, params object[] args)
        {
            var m = t.GetMethods().First(x => x.Name == name && x.GetParameters().Length == args.Length);
            result = m.ReturnType.GetGenericArguments()[0];
            var task = (Task)asTask.MakeGenericMethod(result).Invoke(null, new[] { m.Invoke(o, args) });
            if (!task.Wait(15000)) throw new TimeoutException("Text recognition took too long");
            return task.GetType().GetProperty("Result").GetValue(task, null);
        }

        // Takes a PNG and returns the text line by line. Call from a background thread.
        public static string Read(Stream png)
        {
            if (asTask == null)
            {
                var asm = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
                asRandom = asm.GetType("System.IO.WindowsRuntimeStreamExtensions").GetMethod("AsRandomAccessStream", new[] { typeof(Stream) });
                asTask = asm.GetType("System.WindowsRuntimeSystemExtensions").GetMethods().First(m =>
                    m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1 &&
                    m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
            }
            Type engineType = Find("Windows.Media.Ocr.OcrEngine"), decoderType, bitmapType, resultType;
            var engine = engineType.GetMethod("TryCreateFromUserProfileLanguages").Invoke(null, null);
            if (engine == null) throw new NotSupportedException("Windows has no text recognition for your language");
            var decoder = Call(Find("Windows.Graphics.Imaging.BitmapDecoder"), null, "CreateAsync", out decoderType, asRandom.Invoke(null, new object[] { png }));
            var bitmap = Call(decoderType, decoder, "GetSoftwareBitmapAsync", out bitmapType);
            var result = Call(engineType, engine, "RecognizeAsync", out resultType, bitmap);
            var lines = resultType.GetProperty("Lines");
            var one = lines.PropertyType.GetGenericArguments()[0];
            var b = new StringBuilder();
            try
            {
                var list = lines.GetValue(result, null);
                int n = (int)typeof(IReadOnlyCollection<>).MakeGenericType(one).GetProperty("Count").GetValue(list, null);
                for (int i = 0; i < n; i++)
                    b.AppendLine((string)one.GetProperty("Text").GetValue(lines.PropertyType.GetProperty("Item").GetValue(list, new object[] { i }), null));
            }
            catch (Exception ex)
            {
                // Same words, only without the line breaks.
                Log.Error("text lines", ex);
                return (string)resultType.GetProperty("Text").GetValue(result, null);
            }
            return b.ToString().TrimEnd();
        }
    }

    // A still picture of the screen on which an area can be marked.
    class AreaPicker : Window
    {
        readonly BitmapSource shot;
        readonly double scale;
        readonly RectangleGeometry hole = new RectangleGeometry();
        readonly Rectangle frame = new Rectangle();
        readonly FrameworkElement hint;
        Point from;
        bool marking;
        public event Action<BitmapSource> Picked;

        public AreaPicker(BitmapSource picture, Native.RECT screen, double dpi)
        {
            shot = picture; scale = dpi;
            double w = picture.PixelWidth / dpi, h = picture.PixelHeight / dpi;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual; Background = Brushes.Black; Cursor = Cursors.Cross;
            Left = screen.Left / dpi; Top = screen.Top / dpi; Width = w; Height = h;

            var image = new Image(); image.Source = picture; image.Width = w; image.Height = h; image.Stretch = Stretch.Fill;
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            var shade = new GeometryGroup();        // everything except the marked area is darkened
            shade.Children.Add(new RectangleGeometry(new Rect(0, 0, w, h))); shade.Children.Add(hole);
            var dark = new System.Windows.Shapes.Path(); dark.Data = shade; dark.Fill = new SolidColorBrush(Color.FromArgb(105, 0, 0, 0));
            frame.Stroke = Ui.White; frame.StrokeThickness = 1.5; frame.RadiusX = frame.RadiusY = 3; frame.Visibility = Visibility.Hidden;
            var tip = new Border(); tip.Background = Ui.Solid; tip.CornerRadius = new CornerRadius(14); tip.Padding = new Thickness(16, 8, 16, 9);
            tip.Child = Ui.Text("Drag over the text you want to copy. Esc to cancel.", 14, Ui.White, true);
            tip.HorizontalAlignment = HorizontalAlignment.Center; tip.VerticalAlignment = VerticalAlignment.Top; tip.Margin = new Thickness(0, 40, 0, 0);
            hint = tip;
            var marks = new Canvas(); marks.Children.Add(image); marks.Children.Add(dark); marks.Children.Add(frame);
            Content = new Grid().Add(marks).Add(tip);

            KeyDown += (o, e) => { if (e.Key == Key.Escape) Close(); };
            MouseRightButtonUp += (o, e) => Close();
            MouseLeftButtonDown += (o, e) => { from = e.GetPosition(this); marking = CaptureMouse(); hint.Visibility = Visibility.Hidden; };
            MouseMove += (o, e) => { if (marking) Mark(new Rect(from, e.GetPosition(this))); };
            MouseLeftButtonUp += (o, e) =>
            {
                if (!marking) return;
                marking = false;
                var r = new Rect(from, e.GetPosition(this));
                ReleaseMouseCapture();
                Finish(r);
            };
        }

        void Mark(Rect r)
        {
            hole.Rect = r;
            Canvas.SetLeft(frame, r.X); Canvas.SetTop(frame, r.Y); frame.Width = r.Width; frame.Height = r.Height;
            frame.Visibility = Visibility.Visible;
        }

        void Finish(Rect r)
        {
            int x = (int)Math.Max(0, r.X * scale), y = (int)Math.Max(0, r.Y * scale);
            int w = Math.Min(shot.PixelWidth - x, (int)(r.Width * scale)), h = Math.Min(shot.PixelHeight - y, (int)(r.Height * scale));
            Close();
            if (w < 8 || h < 8 || Picked == null) return;
            var part = new CroppedBitmap(shot, new Int32Rect(x, y, w, h));
            part.Freeze();
            Picked(part);
        }
    }

    partial class Bar
    {
        AreaPicker picker;

        void CopyScreenText()
        {
            CloseBar();
            // Wait for the bar to slide away, so it is not in the picture.
            Later(330, () =>
            {
                if (picker != null) return;
                Native.POINT p;
                Native.GetCursorPos(out p);
                var m = Native.Monitor(p).rcMonitor;
                picker = new AreaPicker(Shot(m), m, scale);
                picker.Closed += (o, e) => picker = null;
                picker.Picked += ReadArea;
                picker.Show();
                picker.Activate();
            });
        }

        static BitmapSource Shot(Native.RECT r)
        {
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            using (var b = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(r.Left, r.Top, 0, 0, b.Size);
                var d = b.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat);
                try
                {
                    var s = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, d.Scan0, d.Stride * h, d.Stride);
                    s.Freeze();
                    return s;
                }
                finally { b.UnlockBits(d); }
            }
        }

        void ReadArea(BitmapSource part)
        {
            Task.Run(() =>
            {
                string text = null, problem = null;
                try
                {
                    // Recognition limits the picture size, and reads small areas better when enlarged.
                    double side = Math.Max(part.PixelWidth, part.PixelHeight), k = side > 2500 ? 2500 / side : side < 1100 ? 2 : 1;
                    BitmapSource b = k == 1 ? part : new TransformedBitmap(part, new ScaleTransform(k, k));
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(b));
                    var png = new MemoryStream();
                    enc.Save(png);
                    png.Position = 0;
                    text = Ocr.Read(png);
                    Log.Write("screen text: " + text.Length + " characters");
                }
                catch (Exception ex) { Log.Error("screen text", ex); problem = "Text could not be read"; }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (string.IsNullOrWhiteSpace(text)) { Say(problem ?? "No text found", "Try a slightly larger area"); return; }
                    Clipboard.SetDataObject(text, true);
                    Say("Text copied", text.Split('\n')[0].Trim());
                }));
            });
        }

        // A pop-up in the pill, or a Windows notification when pop-ups are off.
        void Say(string head, string text) { if (cfg.Popups) Pop(Ui.Letters, head, text, false); else Tell(head, text); }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern string SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token);

        // Opens the Downloads folder with the newest finished file selected.
        void ShowLatestDownload()
        {
            string dir = SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero);
            var unfinished = new[] { ".crdownload", ".part", ".tmp", ".download", ".ini" };
            var newest = new DirectoryInfo(dir).GetFiles()
                .Where(f => (f.Attributes & FileAttributes.Hidden) == 0 && !unfinished.Contains(f.Extension.ToLowerInvariant()))
                .OrderByDescending(f => f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc).FirstOrDefault();
            if (newest == null) Sys.Open(dir, null); else Sys.Open("explorer.exe", "/select,\"" + newest.FullName + "\"");
            CloseBar(false);
        }
    }
}
