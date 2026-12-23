using System;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace LumiaH264Probe
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.UnhandledException += (s, e) => { System.Diagnostics.Debug.WriteLine(e.Message); };
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.Start(p => new App());
        }

        protected override async void OnLaunched(LaunchActivatedEventArgs e)
        {
            StorageFile marker = null;
            try
            {
                marker = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                    "launched.txt", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(marker, "WinRT 8.1 probe launched " + DateTime.Now.ToString("o") + "\n");
            }
            catch { }

            try
            {
                var page = new MainPage();
                Window.Current.Content = page;
                if (marker != null) await FileIO.AppendTextAsync(marker, "direct content set, type=" + page.GetType().FullName + "\n");
                Window.Current.Activate();
                if (marker != null) await FileIO.AppendTextAsync(marker, "activated\n");
            }
            catch (Exception ex)
            {
                try { if (marker != null) await FileIO.AppendTextAsync(marker, "LAUNCH ERROR: " + ex); } catch { }
            }
        }
    }
}
