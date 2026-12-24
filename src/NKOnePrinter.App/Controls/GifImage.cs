using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NKOnePrinter.App.Controls
{
    /// <summary>
    /// Plays a GIF from the app's resources in a loop. WPF shows only the first frame of a GIF, and its video player needs a file on disk
    /// and codecs that some Windows editions lack. Expects frames that are drawn over the previous one, as ffmpeg writes them.
    /// </summary>
    public class GifImage : Image
    {
        public static readonly DependencyProperty PathProperty = DependencyProperty.Register("Path", typeof(string), typeof(GifImage),
            new PropertyMetadata(null, (d, e) => ((GifImage)d).Load()));

        private readonly DispatcherTimer _timer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly List<Frame> _frames = new List<Frame>();
        private WriteableBitmap _canvas;
        private int _next;

        public GifImage()
        {
            _timer.Tick += (s, e) => ShowNext();
            IsVisibleChanged += (s, e) => _timer.IsEnabled = IsVisible && _frames.Count > 1;
            Unloaded += (s, e) => _timer.Stop();
        }

        public string Path { get { return (string)GetValue(PathProperty); } set { SetValue(PathProperty, value); } }

        private void Load()
        {
            _timer.Stop();
            _frames.Clear();
            _next = 0;
            Source = null;
            if (string.IsNullOrEmpty(Path)) return;

            using (var stream = Application.GetResourceStream(new Uri(Path)).Stream)
            {
                foreach (var frame in new GifBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames)
                {
                    var info = frame.Metadata as BitmapMetadata;
                    _frames.Add(new Frame
                    {
                        Picture = frame,
                        Left = Read(info, "/imgdesc/Left"),
                        Top = Read(info, "/imgdesc/Top"),
                        // GIF counts time in hundredths of a second.
                        Duration = TimeSpan.FromMilliseconds(Math.Max(2, Read(info, "/grctlext/Delay")) * 10)
                    });
                }
            }
            // The first frame always covers the whole picture.
            _canvas = new WriteableBitmap(_frames[0].Picture.PixelWidth, _frames[0].Picture.PixelHeight, 96, 96, PixelFormats.Pbgra32, null);
            Source = _canvas;
            ShowNext();
            _timer.IsEnabled = IsVisible && _frames.Count > 1;
        }

        private void ShowNext()
        {
            var frame = _frames[_next];
            Draw(new FormatConvertedBitmap(frame.Picture, PixelFormats.Pbgra32, null, 0), frame.Left, frame.Top);
            _timer.Interval = frame.Duration;
            _next = (_next + 1) % _frames.Count;
        }

        /// <summary>Copies what is not transparent, because a transparent pixel means "same as before".</summary>
        private void Draw(BitmapSource part, int left, int top)
        {
            var area = new Int32Rect(left, top, part.PixelWidth, part.PixelHeight);
            int stride = area.Width * 4;
            var above = new int[area.Width * area.Height];
            var below = new int[above.Length];
            part.CopyPixels(above, stride, 0);
            _canvas.CopyPixels(area, below, stride, 0);
            for (int i = 0; i < above.Length; i++)
            {
                if (above[i] == 0) above[i] = below[i];
            }
            _canvas.WritePixels(area, above, stride, 0);
        }

        private static int Read(BitmapMetadata info, string query)
        {
            object value = info != null && info.ContainsQuery(query) ? info.GetQuery(query) : null;
            return value == null ? 0 : Convert.ToInt32(value);
        }

        private class Frame
        {
            public BitmapSource Picture;
            public int Left;
            public int Top;
            public TimeSpan Duration;
        }
    }
}
