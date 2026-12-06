using System;
using System.Reflection;
using System.Linq;
using System.Threading.Tasks;
using todoRevival;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Automation.Provider;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using System.Runtime.InteropServices.WindowsRuntime;

namespace SyncVerification
{
    internal static class UiRegressionTests
    {
        internal static async Task RunAsync(TickTickClient client, MockTickTick server)
        {
            await new LocalStore(client.CacheFile).SaveAsync(LocalStore.CreateState());
            var popup = new Popup { Child = new Border { Width = 1, Height = 1 } };
            popup.IsOpen = true;
            var page = new MainPage(client);
            Window.Current.Content = page;
            try
            {
                await Task.Delay(1500);
                var method = typeof(MainPage).GetMethod("SynchronizeAsync", BindingFlags.Instance | BindingFlags.NonPublic);
                await (Task)method.Invoke(page, null);
                var cache = (LocalState)typeof(MainPage).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(page);
                if (cache.Tasks.Count == 0) throw new Exception("Popup prevented data synchronization");
                var root = (Grid)page.FindName("Root");
                typeof(MainPage).GetMethod("ShowListOptions", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, null);
                page.UpdateLayout();
                var surface = (Grid)page.FindName("OptionsDismissSurface");
                if (surface.ActualHeight < root.ActualHeight - 1 || surface.ActualWidth < root.ActualWidth - 1)
                    throw new Exception("Menu dismissal surface does not cover the window");
                typeof(MainPage).GetMethod("DismissOptions", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, null);
                if (((Grid)page.FindName("OptionsLayer")).Visibility != Visibility.Collapsed)
                    throw new Exception("Menu did not close");
                var input = (TextBox)page.FindName("NewTaskTitle");
                input.Text = "automatically uploaded";
                await (Task)typeof(MainPage).GetMethod("AddTaskAsync", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, null);
                var added = cache.Tasks.Single(t => t.Title == "automatically uploaded");
                if (added.Due?.Date != DateTime.Today || !TaskData.IsOnMyDay(added))
                    throw new Exception("Adding in Today did not schedule the task for today");
                if (added.RemoteId == null || added.CreatePending || input.Text != "")
                    throw new Exception("Task addition did not automatically upload");
                await (Task)method.Invoke(page, null);
                if (cache.Tasks.Count(t => t.Title == "automatically uploaded") != 1)
                    throw new Exception("Automatically uploaded task was duplicated");
                if (((Button)page.FindName("SuggestionsButton")).Visibility != Visibility.Visible)
                    throw new Exception("Today suggestions are missing");
                cache.CompletionSound = true;
                var toggle = typeof(MainPage).GetMethod("ToggleCompletion", BindingFlags.Instance | BindingFlags.NonPublic);
                toggle.Invoke(page, new object[] { added });
                var player = (Windows.Media.Playback.MediaPlayer)typeof(MainPage).GetField("completionPlayer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(page);
                if (player == null) throw new Exception("Completion did not start the sound player");
                var ended = new TaskCompletionSource<bool>();
                player.MediaEnded += (s, e) => ended.TrySetResult(true);
                player.MediaFailed += (s, e) => ended.TrySetException(new Exception("Completion audio failed: " + e.Error + " " + e.ExtendedErrorCode + " " + e.ErrorMessage));
                if (await Task.WhenAny(ended.Task, Task.Delay(8000)) != ended.Task)
                    throw new Exception("Completion audio did not finish playback");
                await ended.Task;
                await WaitForSend(added, page);
                toggle.Invoke(page, new object[] { added });
                await WaitForSend(added, page);
                await Task.Delay(100);
                if (player.PlaybackSession.PlaybackState == Windows.Media.Playback.MediaPlaybackState.Playing)
                    throw new Exception("Reopening a task played a sound");
                added.Notes = "automatic note update";
                added.Important = true;
                added.Steps.Add(new TaskStep { Title = "automatic step" });
                typeof(MainPage).GetMethod("Changed", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, null);
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (TaskData.IsDirty(added) && DateTime.UtcNow < deadline) await Task.Delay(100);
                if (TaskData.IsDirty(added) || added.Steps.Single().RemoteId == null)
                    throw new Exception("Edits were not automatically synchronized");
                // Exercise the real date dialog and its automatic-send timer.
                var collections = server.CollectionReads;
                var editing = (Task)typeof(MainPage).GetMethod("EditDateAsync", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, new object[] { added, false });
                await Task.Delay(200);
                var dialog = VisualTreeHelper.GetOpenPopups(Window.Current).SelectMany(p => Descendants(p.Child)).OfType<ContentDialog>().First();
                Descendants(dialog).OfType<DatePicker>().First().Date = DateTimeOffset.Now.AddDays(2);
                var save = Descendants(dialog).OfType<Button>().First(b => b.Content as string == L.Get("Save"));
                ((IInvokeProvider)new ButtonAutomationPeer(save).GetPattern(PatternInterface.Invoke)).Invoke();
                await editing;
                await WaitForSend(added, page);
                if (server.CollectionReads != collections || !added.Due.HasValue)
                    throw new Exception("Date selection triggered a full synchronization");
                var destination = new TaskList { Title = "UI destination" };
                cache.Lists.Add(destination);
                await new TickTickSync(client, () => Task.CompletedTask, System.Threading.CancellationToken.None).SendChangesAsync(cache, text => { });
                collections = server.CollectionReads;
                typeof(MainPage).GetMethod("RefreshTask", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, new object[] { added, (Action)(() => added.ListId = destination.Id) });
                var deadlineMove = DateTime.UtcNow.AddSeconds(10);
                while ((TaskData.HasPendingChanges(added, cache) || IsSyncing(page)) && DateTime.UtcNow < deadlineMove) await Task.Delay(100);
                if (TaskData.HasPendingChanges(added, cache) || IsSyncing(page) || server.CollectionReads != collections)
                    throw new Exception("Moving a task through the UI triggered a full synchronization");
                // Opening the emoji chooser should use a native flyout and expose a clear action.
                typeof(MainPage).GetField("currentListId", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(page, destination.Id);
                ListPresentation.SetTitle(destination, "🎅 Christmas");
                root.Width = 360; root.Height = 640;
                root.Background = page.Background;
                root.HorizontalAlignment = HorizontalAlignment.Left; root.VerticalAlignment = VerticalAlignment.Top;
                page.UpdateLayout();
                typeof(MainPage).GetMethod("RenderList", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, null);
                if (((Button)page.FindName("SuggestionsButton")).Visibility != Visibility.Collapsed)
                    throw new Exception("Suggestions appeared outside Today");
                typeof(MainPage).GetMethod("ListEmoji_Click", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, new object[] { null, null });
                await Task.Delay(100);
                if (typeof(MainPage).GetField("listEmojiFlyout", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(page) == null)
                    throw new Exception("List emoji flyout did not open");
                var emojiFlyout = (Flyout)typeof(MainPage).GetField("listEmojiFlyout", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(page);
                ((StackPanel)emojiFlyout.Content).Background = page.Background;
                await Capture((FrameworkElement)emojiFlyout.Content, "emoji-palette.png");
                emojiFlyout.Hide();
                await Capture(root, "custom-list-mobile.png");
                typeof(MainPage).GetField("currentListId", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(page, "tasks");
                typeof(MainPage).GetMethod("RenderList", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, null);
                await Capture(root, "tasks-mobile.png");
                await CheckAdaptiveLayout(page, root, cache, added, destination);
                var view = Windows.UI.ViewManagement.ApplicationView.GetForCurrentView();
                var supported = Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily == "Windows.Desktop" && view.IsViewModeSupported(Windows.UI.ViewManagement.ApplicationViewMode.CompactOverlay);
                if ((((ToggleButton)page.FindName("AlwaysOnTopButton")).Visibility == Visibility.Visible) != supported)
                    throw new Exception("Always on top visibility does not match device support");
                if (supported)
                {
                    var changeMode = typeof(MainPage).GetMethod("ToggleAlwaysOnTopAsync", BindingFlags.Instance | BindingFlags.NonPublic);
                    try
                    {
                        root.Width = double.NaN; root.Height = double.NaN;
                        await (Task)changeMode.Invoke(page, null);
                        if (view.ViewMode != Windows.UI.ViewManagement.ApplicationViewMode.CompactOverlay) throw new Exception("Always on top did not enter compact overlay");
                        await Task.Delay(200); page.UpdateLayout();
                        var titleHeight = Windows.ApplicationModel.Core.CoreApplication.GetCurrentView().TitleBar.Height;
                        var toolbar = (FrameworkElement)page.FindName("HeaderToolbar");
                        if (root.Margin.Top < titleHeight || toolbar.TransformToVisual(page).TransformPoint(new Windows.Foundation.Point()).Y < titleHeight)
                            throw new Exception("Compact overlay toolbar overlaps the system caption");
                        var preferences = (Windows.UI.ViewManagement.ViewModePreferences)typeof(MainPage).GetMethod("CompactWindowPreferences", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
                        if (preferences.CustomSize.Height != 500 || preferences.CustomSize.Width != 360)
                            throw new Exception("Compact overlay did not request the taller window size");
                        await Capture(page, "compact-overlay.png");
                        await (Task)changeMode.Invoke(page, null);
                        if (view.ViewMode != Windows.UI.ViewManagement.ApplicationViewMode.Default) throw new Exception("Always on top did not restore normal mode");
                        if (root.Margin.Top != 0) throw new Exception("Normal mode retained the compact caption inset");
                    }
                    finally { await view.TryEnterViewModeAsync(Windows.UI.ViewManagement.ApplicationViewMode.Default); }
                }
            }
            finally { popup.IsOpen = false; Window.Current.Content = new TextBlock(); }
        }

        private static bool IsSyncing(MainPage page) { return (bool)typeof(MainPage).GetField("isSyncing", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(page); }

        private static async Task CheckAdaptiveLayout(MainPage page, Grid root, LocalState cache, TaskItem task, TaskList list)
        {
            var render = typeof(MainPage).GetMethod("RenderList", BindingFlags.Instance | BindingFlags.NonPublic);
            var layout = typeof(MainPage).GetMethod("ApplyLayout", BindingFlags.Instance | BindingFlags.NonPublic);
            var title = list.Title; list.Title = "A long list title for intermediate window sizes";
            typeof(MainPage).GetField("currentListId", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(page, list.Id);
            foreach (var width in new[] { 360, 719, 720, 800, 899, 900, 1000, 1100, 1280 })
            {
                root.Width = width; root.Height = 700; page.UpdateLayout(); layout.Invoke(page, null); render.Invoke(page, null); page.UpdateLayout();
                CheckHeader(page, root, width);
                var navigation = (SplitView)page.FindName("NavigationShell");
                var menu = (FrameworkElement)page.FindName("MenuToggle");
                if (menu.Visibility == Visibility.Visible)
                {
                    var closedY = menu.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point()).Y;
                    navigation.IsPaneOpen = true; page.UpdateLayout();
                    var openedY = ((FrameworkElement)page.FindName("DrawerMenuToggle")).TransformToVisual(root).TransformPoint(new Windows.Foundation.Point()).Y;
                    if (Math.Abs(closedY - openedY) > 1) throw new Exception("Hamburger shifts vertically at width " + width);
                    navigation.IsPaneOpen = false;
                }
                if (width == 900) { await Task.Delay(250); page.UpdateLayout(); await Capture(root, "intermediate-window.png"); }
            }
            root.Width = 1100; page.UpdateLayout();
            typeof(MainPage).GetMethod("ShowDetail", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, new object[] { task });
            page.UpdateLayout(); CheckHeader(page, root, 1100);
            cache.Theme = "Light";
            var theme = typeof(MainPage).GetMethod("ApplyTheme", BindingFlags.Instance | BindingFlags.NonPublic);
            theme.Invoke(page, null);
            var statusColor = typeof(MainPage).GetProperty("PhoneStatusBarColor", BindingFlags.Instance | BindingFlags.NonPublic);
            var light = (Windows.UI.Color)statusColor.GetValue(page);
            cache.Theme = "Dark"; theme.Invoke(page, null); render.Invoke(page, null);
            typeof(MainPage).GetMethod("RenderDetail", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, null);
            var dark = (Windows.UI.Color)statusColor.GetValue(page);
            if (dark.R + dark.G + dark.B >= light.R + light.G + light.B) throw new Exception("Dark status bar is not darker than the accent");
            var inputs = Descendants((DependencyObject)page.FindName("DetailScreen")).OfType<TextBox>().ToList();
            inputs.Insert(0, (TextBox)page.FindName("NewTaskTitle"));
            foreach (var input in inputs)
            {
                input.Focus(FocusState.Programmatic); page.UpdateLayout(); await Task.Delay(50);
                var border = Descendants(input).OfType<Border>().FirstOrDefault(b => b.Name == "BorderElement");
                var background = border?.Background as SolidColorBrush;
                if (background == null || background.Color.A != 0) throw new Exception("Dark focused input has an opaque background");
                var content = Descendants(input).OfType<ScrollViewer>().FirstOrDefault(s => s.Name == "ContentElement");
                var foreground = content?.Foreground as SolidColorBrush;
                if (foreground != null && foreground.Color.R + foreground.Color.G + foreground.Color.B < 240)
                    throw new Exception("Dark input text is unreadable: " + input.Name + " / " + input.PlaceholderText + " / " + foreground.Color);
            }
            await Capture(root, "dark-focused-input.png");
            cache.Theme = "Light"; theme.Invoke(page, null); list.Title = title;
            typeof(MainPage).GetMethod("CloseDetail", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, null);
            render.Invoke(page, null);
        }

        private static void CheckHeader(MainPage page, Grid root, int width)
        {
            var heading = (FrameworkElement)page.FindName("ListHeading"); var toolbar = (FrameworkElement)page.FindName("HeaderToolbar");
            var h = heading.TransformToVisual(root).TransformBounds(new Windows.Foundation.Rect(0, 0, heading.ActualWidth, heading.ActualHeight));
            var firstAction = (FrameworkElement)page.FindName("SyncButton");
            if (firstAction.Visibility != Visibility.Visible) firstAction = (FrameworkElement)page.FindName("MoreButton");
            var a = firstAction.TransformToVisual(root).TransformBounds(new Windows.Foundation.Rect(0, 0, toolbar.ActualWidth - firstAction.Margin.Left, firstAction.ActualHeight));
            if (h.Width < 80 || h.Left < 0 || h.Right > root.ActualWidth + 1 || h.Bottom > a.Top + 1 && h.Top < a.Bottom - 1 && h.Right > a.Left + 1)
                throw new Exception("Header title overlaps actions or collapses at width " + width);
        }

        private static async Task WaitForSend(TaskItem task, MainPage page)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while ((TaskData.IsDirty(task) || IsSyncing(page)) && DateTime.UtcNow < deadline) await Task.Delay(100);
            if (TaskData.IsDirty(task) || IsSyncing(page)) throw new Exception("UI edit was not sent");
        }

        private static async Task Capture(FrameworkElement element, string name)
        {
            element.UpdateLayout();
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(element);
            var pixels = (await bitmap.GetPixelsAsync()).ToArray();
            var file = await ApplicationData.Current.LocalFolder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
            using (var stream = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
                await encoder.FlushAsync();
            }
        }

        private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            if (root == null) yield break;
            yield return root;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
    }
}
