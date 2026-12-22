using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using Microsoft.Phone.Controls;

namespace LumiaSecondScreen
{
    public partial class App : Application
    {
        private PhoneApplicationFrame _frame;

        public App()
        {
            InitializeComponent();
            UnhandledException += OnUnhandledException;
            _frame = new PhoneApplicationFrame();
            _frame.Navigated += OnFrameNavigated;
            _frame.NavigationFailed += OnFrameNavigationFailed;
        }

        private void OnFrameNavigated(object sender, NavigationEventArgs e)
        {
            if (RootVisual != _frame) RootVisual = _frame;
            _frame.Navigated -= OnFrameNavigated;
        }

        private void OnFrameNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            Debug.WriteLine(e.Exception);
        }

        private void OnUnhandledException(object sender, ApplicationUnhandledExceptionEventArgs e)
        {
            Debug.WriteLine(e.ExceptionObject);
        }
    }
}
