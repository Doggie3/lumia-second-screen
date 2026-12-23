using System;
using System.Globalization;
using System.IO;
using System.IO.IsolatedStorage;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Phone.Controls;

namespace LumiaSecondScreen
{
    public partial class MainPage
    {
        private static void NativeLog(string message)
        {
            try
            {
                var store = IsolatedStorageFile.GetUserStoreForApplication();
                using (var writer = new StreamWriter(store.OpenFile("native-diag.log", FileMode.Append, FileAccess.Write), Encoding.UTF8))
                {
                    writer.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + message);
                }
            }
            catch { }
        }

        private void StartNativeViewer()
        {
            StopNativeViewer();
            int generation = _nativeGeneration;
            NativeLog("StartNativeViewer gen=" + generation + " host=" + GetNativeHostForLog() + " orientation=" + Orientation);
            _nativeActive = true;
            _nativeConnected = false;
            _nativeTouching = false;
            _nativeRequestSerial = 0;
            _nativeLastMoveUtc = DateTime.MinValue;
            _browserReady = false;
            _browser.Visibility = Visibility.Collapsed;
            _nativeFrame.Source = null;
            _nativeFrame.Visibility = Visibility.Visible;
            _menuButton.Visibility = Visibility.Collapsed;
            _overlay.Visibility = Visibility.Visible;
            _overlayPanel.Visibility = Visibility.Visible;
            _setupPanel.Visibility = Visibility.Collapsed;
            _retry.Visibility = Visibility.Collapsed;
            _progress.Visibility = Visibility.Visible;
            _title.Text = "正在连接电脑…";
            _detail.Text = IntroDetail;

            if (BuildNativeUri("/snapshot.jpg", "") == null)
            {
                _nativeActive = false;
                ShowSetup("配对地址不完整", "请粘贴电脑端主机窗口显示的完整地址（包含 http:// 和 k= 配对码）。");
                return;
            }

            ReportNativeOrientation();
            RunNativeStreamLoopAsync(generation);
        }

        private void StopNativeViewer()
        {
            if (_nativeActive) NativeLog("StopNativeViewer gen=" + _nativeGeneration);
            _nativeGeneration++;
            _nativeActive = false;
            _nativeConnected = false;
            _nativeTouching = false;
            WebClient download = _nativeDownload;
            _nativeDownload = null;
            if (download != null)
            {
                try { download.CancelAsync(); } catch { }
            }
            if (_nativeFrame != null)
            {
                _nativeFrame.Visibility = Visibility.Collapsed;
                _nativeFrame.Source = null;
            }
        }

        private async Task RunNativeLoopAsync(int generation)
        {
            int failures = 0;
            while (_viewerActive && _nativeActive && generation == _nativeGeneration)
            {
                bool failed = false;
                try
                {
                    string suffix = "n=" + (++_nativeRequestSerial).ToString(CultureInfo.InvariantCulture);
                    Uri frameUri = BuildNativeUri("/snapshot.jpg", suffix);
                    if (_nativeRequestSerial <= 12) NativeLog("open " + _nativeRequestSerial + " uri=" + (frameUri == null ? "null" : frameUri.AbsolutePath));
                    Stream stream = await OpenNativeStreamAsync(frameUri);
                    if (generation != _nativeGeneration || !_viewerActive || !_nativeActive) return;
                    if (_nativeRequestSerial <= 12) NativeLog("stream ready " + _nativeRequestSerial + " type=" + stream.GetType().Name + " readable=" + stream.CanRead);

                    var bitmap = new BitmapImage();
                    if (_nativeRequestSerial <= 12) NativeLog("before SetSource " + _nativeRequestSerial);
                    bitmap.SetSource(stream);
                    _nativeFrame.Source = bitmap;
                    _nativeFrame.Visibility = Visibility.Visible;
                    if (_nativeRequestSerial <= 12) NativeLog("assigned frame " + _nativeRequestSerial);
                    await Task.Delay(1);
                    if (generation != _nativeGeneration || !_viewerActive || !_nativeActive) return;

                    _overlay.Visibility = Visibility.Collapsed;
                    _menuButton.Visibility = Visibility.Visible;
                    if (!_nativeConnected)
                    {
                        _nativeConnected = true;
                        ReportNativeOrientation();
                    }
                    failures = 0;
                    // Start the next download immediately; WebClient does the wait asynchronously,
                    // so the UI thread can draw the bitmap while the next JPEG is in flight.
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    if (generation != _nativeGeneration || !_viewerActive || !_nativeActive) return;
                    NativeLog("loop exception " + ex.GetType().Name + ": " + ex.Message + " | " + ex.StackTrace);
                    failures++;
                    failed = true;
                    _progress.Visibility = Visibility.Collapsed;
                    _overlay.Visibility = Visibility.Visible;
                    _title.Text = "暂时连不上电脑";
                    _detail.Text = "请确认电脑端「Lumia 副屏」仍在运行，手机和电脑在同一个 Wi-Fi。";
                    _retry.Visibility = Visibility.Visible;
                    _menuButton.Visibility = Visibility.Collapsed;
                }
                if (failed) await Task.Delay(Math.Min(2000, 350 + failures * 250));
            }
        }

        private Task<Stream> OpenNativeStreamAsync(Uri uri)
        {
            var completion = new TaskCompletionSource<Stream>();
            var client = new WebClient();
            _nativeDownload = client;
            client.OpenReadCompleted += delegate(object sender, OpenReadCompletedEventArgs args)
            {
                if (_nativeRequestSerial <= 12) NativeLog("OpenReadCompleted canceled=" + args.Cancelled + " error=" + (args.Error == null ? "" : args.Error.Message));
                if (object.ReferenceEquals(_nativeDownload, client)) _nativeDownload = null;
                if (args.Cancelled) completion.TrySetCanceled();
                else if (args.Error != null) completion.TrySetException(args.Error);
                else completion.TrySetResult(args.Result);
            };
            try
            {
                client.OpenReadAsync(uri);
            }
            catch (Exception ex)
            {
                if (object.ReferenceEquals(_nativeDownload, client)) _nativeDownload = null;
                completion.TrySetException(ex);
            }
            return completion.Task;
        }

        private Task<Stream> OpenNativeLiveStreamAsync(Uri uri)
        {
            var completion = new TaskCompletionSource<Stream>();
            var client = new WebClient { AllowReadStreamBuffering = false };
            _nativeDownload = client;
            client.OpenReadCompleted += delegate(object sender, OpenReadCompletedEventArgs args)
            {
                NativeLog("Live OpenReadCompleted canceled=" + args.Cancelled + " error=" + (args.Error == null ? "" : args.Error.Message));
                if (args.Cancelled)
                {
                    if (object.ReferenceEquals(_nativeDownload, client)) _nativeDownload = null;
                    completion.TrySetCanceled();
                }
                else if (args.Error != null)
                {
                    if (object.ReferenceEquals(_nativeDownload, client)) _nativeDownload = null;
                    completion.TrySetException(args.Error);
                }
                else
                {
                    completion.TrySetResult(args.Result);
                }
            };
            try
            {
                client.OpenReadAsync(uri);
            }
            catch (Exception ex)
            {
                if (object.ReferenceEquals(_nativeDownload, client)) _nativeDownload = null;
                completion.TrySetException(ex);
            }
            return completion.Task;
        }

        private async Task RunNativeStreamLoopAsync(int generation)
        {
            int failures = 0;
            while (_viewerActive && _nativeActive && generation == _nativeGeneration)
            {
                bool failed = false;
                Stream stream = null;
                try
                {
                    Uri uri = BuildNativeUri("/stream", "");
                    NativeLog("live stream open " + (uri == null ? "null" : uri.AbsolutePath));
                    stream = await OpenNativeLiveStreamAsync(uri);
                    if (generation != _nativeGeneration || !_viewerActive || !_nativeActive) return;
                    NativeLog("live stream ready");

                    var accumulator = new MemoryStream(131072);
                    var readBuffer = new byte[32768];
                    byte[] latestJpeg = null;
                    while (_viewerActive && _nativeActive && generation == _nativeGeneration)
                    {
                        int read = await ReadNativeStreamAsync(stream, readBuffer, 0, readBuffer.Length);
                        if (read <= 0) throw new IOException("Stream ended.");
                        accumulator.Write(readBuffer, 0, read);
                        byte[] candidate;
                        while (NativeTryTakeFrame(accumulator, out candidate)) latestJpeg = candidate;
                        if (latestJpeg == null) continue;

                        var bitmap = new BitmapImage();
                        var jpegStream = new MemoryStream(latestJpeg);
                        bitmap.SetSource(jpegStream);
                        _nativeFrame.Source = bitmap;
                        _nativeFrame.Visibility = Visibility.Visible;
                        _overlay.Visibility = Visibility.Collapsed;
                        _menuButton.Visibility = Visibility.Visible;
                        if (!_nativeConnected)
                        {
                            _nativeConnected = true;
                            ReportNativeOrientation();
                            NativeLog("live first frame");
                        }
                        failures = 0;
                        latestJpeg = null;
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    if (generation != _nativeGeneration || !_viewerActive || !_nativeActive) return;
                    NativeLog("live loop exception " + ex.GetType().Name + ": " + ex.Message);
                    failures++;
                    failed = true;
                    _progress.Visibility = Visibility.Collapsed;
                    _overlay.Visibility = Visibility.Visible;
                    _title.Text = "暂时连不上电脑";
                    _detail.Text = "请确认电脑端「Lumia 副屏」仍在运行，手机和电脑在同一个 Wi-Fi。";
                    _retry.Visibility = Visibility.Visible;
                    _menuButton.Visibility = Visibility.Collapsed;
                }
                finally
                {
                    if (stream != null) { try { stream.Dispose(); } catch { } }
                }
                if (failed) await Task.Delay(Math.Min(2000, 350 + failures * 250));
            }
        }

        private static Task<int> ReadNativeStreamAsync(Stream stream, byte[] buffer, int offset, int count)
        {
            var completion = new TaskCompletionSource<int>();
            try
            {
                stream.BeginRead(buffer, offset, count, delegate(IAsyncResult result)
                {
                    try { completion.TrySetResult(stream.EndRead(result)); }
                    catch (Exception ex) { completion.TrySetException(ex); }
                }, null);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
            return completion.Task;
        }

        private static bool NativeTryTakeFrame(MemoryStream accumulator, out byte[] jpeg)
        {
            jpeg = null;
            byte[] data = accumulator.GetBuffer();
            int length = (int)accumulator.Length;
            int headerEnd = -1;
            for (int i = 0; i <= length - 4; i++)
            {
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10)
                {
                    headerEnd = i;
                    break;
                }
            }
            if (headerEnd < 0) return false;

            string header = Encoding.UTF8.GetString(data, 0, headerEnd);
            int contentLength = -1;
            string[] lines = header.Split(new[] { "\r\n" }, StringSplitOptions.None);
            foreach (string line in lines)
            {
                if (!line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) continue;
                int.TryParse(line.Substring("Content-Length:".Length).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength);
                break;
            }
            if (contentLength <= 0 || contentLength > 2 * 1024 * 1024) throw new InvalidDataException("Invalid multipart JPEG length.");
            int payloadStart = headerEnd + 4;
            if (length < payloadStart + contentLength + 2) return false;

            jpeg = new byte[contentLength];
            Buffer.BlockCopy(data, payloadStart, jpeg, 0, contentLength);
            int remainderStart = payloadStart + contentLength + 2;
            int remainder = length - remainderStart;
            if (remainder > 0) Buffer.BlockCopy(data, remainderStart, data, 0, remainder);
            accumulator.SetLength(remainder);
            accumulator.Position = remainder;
            return true;
        }

        private string GetNativeHostForLog()
        {
            try { Uri uri; return Uri.TryCreate(_hostUrl, UriKind.Absolute, out uri) ? uri.Host + ":" + uri.Port : "invalid"; }
            catch { return "invalid"; }
        }

        private Uri BuildNativeUri(string path, string extraQuery)
        {
            Uri original;
            if (!Uri.TryCreate(_hostUrl, UriKind.Absolute, out original)) return null;
            string token = GetNativeQueryValue(original, "k");
            if (string.IsNullOrEmpty(token)) return null;
            string query = "k=" + Uri.EscapeDataString(token);
            if (!string.IsNullOrEmpty(extraQuery))
            {
                query += extraQuery[0] == '&' ? extraQuery : "&" + extraQuery;
            }
            try
            {
                return new UriBuilder(original) { Path = path, Query = query }.Uri;
            }
            catch
            {
                return null;
            }
        }

        private static string GetNativeQueryValue(Uri uri, string key)
        {
            string query = uri.Query ?? "";
            if (query.StartsWith("?")) query = query.Substring(1);
            string[] pairs = query.Split('&');
            foreach (string pair in pairs)
            {
                int equals = pair.IndexOf('=');
                string name = equals >= 0 ? pair.Substring(0, equals) : pair;
                if (name != key) continue;
                string value = equals >= 0 ? pair.Substring(equals + 1) : "";
                try { return Uri.UnescapeDataString(value.Replace("+", " ")); }
                catch { return value; }
            }
            return null;
        }

        private void ReportNativeOrientation()
        {
            if (!_nativeActive) return;
            bool landscape = Orientation == PageOrientation.LandscapeLeft || Orientation == PageOrientation.LandscapeRight;
            Uri uri = BuildNativeUri("/api/client", "o=" + (landscape ? "landscape" : "portrait"));
            if (uri == null) return;
            try
            {
                var client = new WebClient();
                client.DownloadStringCompleted += delegate { };
                client.DownloadStringAsync(uri);
            }
            catch { }
        }

        private void OnPageOrientationChanged(object sender, OrientationChangedEventArgs e)
        {
            ReportNativeOrientation();
        }

        private void OnNativeTouchFrame(object sender, TouchFrameEventArgs e)
        {
            if (!_viewerActive || !_nativeActive || !_nativeConnected) return;
            if (_overlay.Visibility == Visibility.Visible) return;
            TouchPoint point = e.GetPrimaryTouchPoint(_nativeFrame);
            if (point == null) return;
            double width = _nativeFrame.ActualWidth;
            double height = _nativeFrame.ActualHeight;
            if (width <= 0 || height <= 0) return;

            if (!_nativeTouching)
            {
                if (point.Action != TouchAction.Down) return;
                TouchPoint menuPoint = e.GetPrimaryTouchPoint(_menuButton);
                if (menuPoint != null && menuPoint.Position.X >= 0 && menuPoint.Position.Y >= 0 &&
                    menuPoint.Position.X <= _menuButton.ActualWidth && menuPoint.Position.Y <= _menuButton.ActualHeight) return;
                if (point.Position.X < 0 || point.Position.Y < 0 || point.Position.X > width || point.Position.Y > height) return;
                _nativeTouching = true;
                _nativeLastMoveUtc = DateTime.MinValue;
                SendNativeTouch("down", point.Position.X / width, point.Position.Y / height);
                return;
            }

            if (point.Action == TouchAction.Move)
            {
                DateTime now = DateTime.UtcNow;
                if ((now - _nativeLastMoveUtc).TotalMilliseconds < 32) return;
                _nativeLastMoveUtc = now;
                SendNativeTouch("move", point.Position.X / width, point.Position.Y / height);
            }
            else if (point.Action == TouchAction.Up)
            {
                _nativeTouching = false;
                SendNativeTouch("up", point.Position.X / width, point.Position.Y / height);
            }
        }

        private void SendNativeTouch(string action, double x, double y)
        {
            Uri uri = BuildNativeUri("/touch", "");
            if (uri == null) return;
            if (x < 0) x = 0; if (x > 1) x = 1;
            if (y < 0) y = 0; if (y > 1) y = 1;
            string body = "x=" + x.ToString("F5", CultureInfo.InvariantCulture)
                + "&y=" + y.ToString("F5", CultureInfo.InvariantCulture)
                + "&action=" + action;
            try
            {
                var client = new WebClient();
                client.Headers[HttpRequestHeader.ContentType] = "application/x-www-form-urlencoded";
                client.UploadStringAsync(uri, "POST", body);
            }
            catch { }
        }
    }
}
