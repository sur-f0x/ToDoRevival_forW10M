using System;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.Background;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace todoRevival
{
    sealed partial class App : Application
    {
        public App()
        {
            InitializeComponent();
            Suspending += OnSuspending;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            if (!e.PrelaunchActivated) OpenWindow(e.Arguments);
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            var toast = args as ToastNotificationActivatedEventArgs;
            var argument = toast == null ? null : toast.Argument;
            OpenWindow(null);
            if (argument != null && argument.StartsWith("complete=", StringComparison.Ordinal))
            {
                var frame = Window.Current.Content as Frame;
                var page = frame == null ? null : frame.Content as MainPage;
                if (page != null) page.CompleteTaskFromNotification(argument.Substring(9));
            }
            else if (argument != null && argument.StartsWith("task=", StringComparison.Ordinal))
            {
                var frame = Window.Current.Content as Frame;
                var page = frame == null ? null : frame.Content as MainPage;
                if (page != null) page.OpenTask(argument.Substring(5));
            }
        }

        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            var deferral = args.TaskInstance.GetDeferral();
            try { await PeriodicSync.RunAsync(); }
            catch { }
            finally { deferral.Complete(); }
        }

        private void OpenWindow(string arguments)
        {
            var frame = Window.Current.Content as Frame;
            if (frame == null)
            {
                frame = new Frame();
                frame.NavigationFailed += OnNavigationFailed;
                Window.Current.Content = frame;
            }
            if (frame.Content == null) frame.Navigate(typeof(MainPage));
            var page = frame.Content as MainPage;
            if (page != null && arguments != null && arguments.StartsWith("task=", StringComparison.Ordinal))
                page.OpenTask(arguments.Substring(5));
            Window.Current.Activate();
        }

        private void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
        }

        private async void OnSuspending(object sender, SuspendingEventArgs e)
        {
            var deferral = e.SuspendingOperation.GetDeferral();
            try
            {
                var frame = Window.Current.Content as Frame;
                var page = frame == null ? null : frame.Content as MainPage;
                if (page != null) await page.SuspendAsync();
            }
            finally { deferral.Complete(); }
        }
    }
}
