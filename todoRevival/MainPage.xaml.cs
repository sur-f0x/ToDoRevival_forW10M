using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace todoRevival
{
    public sealed partial class MainPage : Page
    {
        private LocalStore store = new LocalStore();
        private readonly DispatcherTimer saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private readonly DispatcherTimer dateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        private LocalState state = LocalStore.CreateState();
        private string currentListId = "myday";
        private string search;
        private TaskItem selectedTask;
        private bool loaded;
        private string pendingTaskId;
        private string pendingCompleteTaskId;
        private string renderedDay;
        private Brush Accent { get { return Brush("#4C59FF"); } }
        private Brush Muted { get { return Brush("#777777"); } }
        private bool IsDark { get { return state.Theme == "Dark" || state.Theme == "Default" &&
            Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.UI.Xaml.FrameworkElement", "ActualTheme") && ActualTheme == ElementTheme.Dark; } }
        private Brush PageBrush { get { return Brush(IsDark ? "#000000" : "#FFFFFF"); } }
        private Brush LineBrush { get { return Brush(IsDark ? "#333333" : "#EBEBEB"); } }
        private TaskList CurrentList { get { return state.Lists.FirstOrDefault(l => !l.Deleted && l.Id == currentListId) ?? state.Lists.First(l => l.Id == "tasks"); } }
        private static string Today { get { return DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); } }

        public MainPage() : this(new TickTickClient())
        {
        }

        internal MainPage(TickTickClient client)
        {
            cloud = client;
            InitializeComponent();
            Root.Language = L.Culture.Name;
            InitializeCloud();
            ElementSoundPlayer.State = ElementSoundPlayerState.Off;
            Root.IsHitTestVisible = false;
            RequestedTheme = ElementTheme.Light;
            saveTimer.Tick += async (s, e) => { saveTimer.Stop(); await SaveAsync(); };
            dateTimer.Tick += (s, e) =>
            {
                if (renderedDay != Today)
                {
                    RenderList();
                    if (selectedTask != null) RenderDetail();
                }
            };
            Loaded += Page_Loaded;
            Unloaded += (s, e) =>
            {
                ReleaseWindowChrome();
                dateTimer.Stop();
                cloudTimer.Stop();
                editSyncTimer.Stop();
                syncCancellation?.Cancel();
                Application.Current.Resuming -= Cloud_Resuming;
                Window.Current.CoreWindow.KeyDown -= ContextKeyDown;
                SystemNavigationManager.GetForCurrentView().BackRequested -= BackRequested;
            };
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            if (loaded) return;
            var stage = "loading task cache";
            try
            {
                try { await LoadAccountCacheAsync(); }
                catch (Exception error) { ShowError(L.Get("LoadFailed") + error.Message); }
                loaded = true;
                stage = "initializing window chrome";
                InitializeWindowChrome();
                stage = "applying theme";
                ApplyTheme();
                stage = "rendering task list";
                RenderList();
                stage = "initializing completion sound";
                await PrimeCompletionSoundAsync();
                Root.IsHitTestVisible = true;
                dateTimer.Start();
                cloudTimer.Start();
                Window.Current.CoreWindow.KeyDown += ContextKeyDown;
                SystemNavigationManager.GetForCurrentView().BackRequested += BackRequested;
                if (pendingTaskId != null) OpenTask(pendingTaskId);
                if (pendingCompleteTaskId != null) CompleteTaskFromNotification(pendingCompleteTaskId);
                UpdateNotifications();
                if (cloud.IsConnected)
                {
                    stage = "registering background sync";
                    await PeriodicSync.RegisterAsync();
                    stage = "synchronizing tasks";
                    await SynchronizeAsync();
                }
            }
            catch (Exception error)
            {
                loaded = true;
                Root.IsHitTestVisible = true;
                ShowError("Startup failed during " + stage + ":\n" + error);
            }
        }

        public void OpenTask(string id)
        {
            if (!loaded) { pendingTaskId = id; return; }
            var task = state.Tasks.FirstOrDefault(t => !t.Deleted && t.Id == id);
            if (task != null) ShowDetail(task);
            pendingTaskId = null;
        }

        public void CompleteTaskFromNotification(string id)
        {
            if (!loaded) { pendingCompleteTaskId = id; return; }
            var task = state.Tasks.FirstOrDefault(t => !t.Deleted && t.Id == id && !t.Completed);
            pendingCompleteTaskId = null;
            if (task != null) ToggleCompletion(task);
        }

        public async Task SaveAsync()
        {
            saveTimer.Stop();
            if (!loaded) return;
            try
            {
                await store.SaveAsync(state);
                SaveError.Visibility = Visibility.Collapsed;
                UpdateNotifications();
            }
            catch (Exception error) { ShowError(L.Get("SaveFailed") + error.Message); }
        }

        public async Task SuspendAsync()
        {
            editSyncTimer.Stop();
            syncCancellation?.Cancel();
            await SaveAsync();
        }

        private void UpdateNotifications()
        {
            try { TaskNotifications.Update(state); }
            catch (Exception error) { ShowError(L.Get("NotificationsFailed") + error.Message); }
        }

        private void ShowError(string message)
        {
            SaveErrorText.Text = message;
            SaveError.Visibility = Visibility.Visible;
        }

        private void Changed()
        {
            lastEditUtc = DateTime.UtcNow;
            editSyncTimer.Stop();
            if (cloud.IsConnected) editSyncTimer.Start();
            saveTimer.Stop();
            saveTimer.Start();
        }

        private static SolidColorBrush Brush(string hex)
        {
            return new SolidColorBrush(Color.FromArgb(255, Convert.ToByte(hex.Substring(1, 2), 16),
                Convert.ToByte(hex.Substring(3, 2), 16), Convert.ToByte(hex.Substring(5, 2), 16)));
        }

        private FontIcon Icon(string glyph, Brush foreground = null, double size = 22)
        {
            var icon = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = glyph, FontSize = size };
            if (foreground != null) icon.Foreground = foreground;
            return icon;
        }

        private Button Button(UIElement content, Action action, string name = null)
        {
            var button = new Button { Style = (Style)Resources["PlainButton"], Content = content, ElementSoundMode = ElementSoundMode.Off };
            if (name != null) AutomationProperties.SetName(button, name);
            button.Click += (s, e) => action();
            return button;
        }

        private TextBlock Label(string text, double size = 16, Brush foreground = null)
        {
            var label = new TextBlock { Text = text ?? "", FontSize = size, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap };
            if (foreground != null) label.Foreground = foreground;
            return label;
        }

        private Button ActionRow(string glyph, string text, Action action, Brush foreground = null, double height = 48)
        {
            var grid = new Grid { MinHeight = height, Padding = new Thickness(16, 0, 14, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(Icon(glyph, foreground ?? Muted));
            var label = Label(text, desktopLayout ? 14 : 16, foreground);
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);
            return Button(grid, action, text);
        }

        private Border Separator(double top = 0, double bottom = 0)
        {
            return new Border { Height = 1, Background = LineBrush, Margin = new Thickness(0, top, 0, bottom) };
        }

        private IEnumerable<TaskItem> VisibleTasks()
        {
            var activeLists = new HashSet<string>(state.Lists.Where(l => !l.Deleted).Select(l => l.Id));
            IEnumerable<TaskItem> tasks = state.Tasks.Where(t => !t.Deleted && activeLists.Contains(t.ListId));
            if (search != null)
                tasks = tasks.Where(t => (t.Title ?? "").IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                    (t.Notes ?? "").IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0);
            else
            {
                switch (currentListId)
                {
                    case "myday": tasks = tasks.Where(TaskData.IsOnMyDay); break;
                    case "important": tasks = tasks.Where(t => t.Important); break;
                    case "planned": tasks = tasks.Where(t => t.Due.HasValue); break;
                    default: tasks = tasks.Where(t => t.ListId == currentListId); break;
                }
            }
            if (CurrentList.HideCompleted) tasks = tasks.Where(t => !t.Completed);
            switch (CurrentList.Sort)
            {
                case "重要度": return tasks.OrderByDescending(t => t.Important);
                case "期限日": return tasks.OrderBy(t => t.Due ?? DateTimeOffset.MaxValue);
                case "完了済み": return tasks.OrderBy(t => t.Completed);
                case "アルファベット順": return tasks.OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase);
                case "作成日": return tasks.OrderByDescending(t => t.Created);
                default: return tasks.OrderBy(t => t.Completed).ThenBy(t => t.Created);
            }
        }

        private void RenderList()
        {
            renderedDay = Today;
            ListTitle.Text = search == null ? L.ListName(CurrentList) : L.Get("Search");
            SuggestionsButton.Visibility = currentListId == "myday" && search == null ? Visibility.Visible : Visibility.Collapsed;
            SuggestionsColumn.Width = new GridLength(SuggestionsButton.Visibility == Visibility.Visible ? 50 : 0);
            UpdateAlwaysOnTopButton();
            var editableTitle = search == null && ListPresentation.CanEdit(CurrentList);
            ListTitleButton.IsHitTestVisible = editableTitle;
            var emoji = editableTitle ? ListPresentation.Emoji(CurrentList.Title) : "";
            ListEmojiButton.Visibility = editableTitle ? Visibility.Visible : Visibility.Collapsed;
            ListEmoji.Text = string.IsNullOrEmpty(emoji) ? "☺" : emoji;
            AutomationProperties.SetName(ListEmojiButton, L.Get("ListEmoji"));
            if (editableTitle) ListTitle.Text = ListPresentation.Name(CurrentList.Title);
            ListSubtitle.Text = search ?? (currentListId == "myday" ? DateTime.Now.ToString(L.Get("HeaderDateFormat"), L.Culture) : "");
            ListSubtitle.Visibility = string.IsNullOrEmpty(ListSubtitle.Text) ? Visibility.Collapsed : Visibility.Visible;
            DrawArtwork(HeaderArtwork, CurrentList.Color, CurrentList.Picture);
            TaskRows.Children.Clear();
            foreach (var task in VisibleTasks())
            {
                var suppressClickAfterHold = false;
                var row = new Grid { MinHeight = 52, Background = PageBrush, BorderBrush = LineBrush,
                    BorderThickness = new Thickness(0, 0, 0, desktopLayout ? 0 : 1),
                    CornerRadius = new CornerRadius(desktopLayout ? 3 : 0),
                    Padding = new Thickness(desktopLayout ? 12 : 0, 0, desktopLayout ? 8 : 0, 0),
                    Margin = new Thickness(0, 0, 0, desktopLayout ? 6 : 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                row.Children.Add(CompletionButton(task, () => suppressClickAfterHold || IsTaskMenuOpenFor(task)));
                var description = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) };
                var title = Label(task.Title, desktopLayout ? 14 : 16, task.Completed ? Muted : null);
                description.Children.Add(title);
                var metadata = new List<string>();
                if (desktopLayout) metadata.Add(L.ListName(state.Lists.First(l => l.Id == task.ListId)));
                var activeSteps = task.Steps.Where(s => !s.Deleted).ToList();
                if (activeSteps.Count > 0) metadata.Add(activeSteps.Count(s => s.Completed) + "/" + activeSteps.Count);
                if (task.Due.HasValue) metadata.Add(task.Due.Value.ToString(L.Get("ShortDateFormat"), L.Culture));
                if (task.Reminder.HasValue) metadata.Add(L.Get("Reminder"));
                if (metadata.Count > 0) description.Children.Add(Label(string.Join(" · ", metadata), 11, Muted));
                var open = Button(description, () => { if (!suppressClickAfterHold && !IsTaskMenuOpenFor(task)) ShowDetail(task); }, L.Format("TaskDetailsFormat", task.Title));
                Grid.SetColumn(open, 1);
                row.Children.Add(open);
                var important = Button(Icon(task.Important ? "\uE735" : "\uE734", task.Important ? Accent : Muted, 22),
                    () =>
                    {
                        if (suppressClickAfterHold || IsTaskMenuOpenFor(task)) return;
                        task.Important = !task.Important; Changed(); RenderList();
                        if (selectedTask == task) RenderDetail();
                    }, L.Get("ToggleImportance"));
                Grid.SetColumn(important, 2);
                row.Children.Add(important);
                AttachTaskMenu(row, task, () => suppressClickAfterHold = false, () => suppressClickAfterHold = true);
                TaskRows.Children.Add(row);
            }
            RenderNavigation();
            DrawPaper();
        }

        private Button CompletionButton(TaskItem task, Func<bool> suppress = null)
        {
            var circle = new Grid { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            circle.Children.Add(new Ellipse { Stroke = task.Completed ? Accent : Muted, StrokeThickness = 2,
                Fill = task.Completed ? Accent : new SolidColorBrush(Colors.Transparent) });
            if (task.Completed) circle.Children.Add(Icon("\uE73E", new SolidColorBrush(Colors.White), 12));
            return Button(circle,
                () => { if (suppress == null || !suppress()) ToggleCompletion(task); }, task.Completed ? L.Get("ReopenTask") : L.Get("CompleteTask"));
        }

        private void ToggleCompletion(TaskItem task)
        {
            task.Completed = !task.Completed;
            var playCompletionSound = task.Completed && state.CompletionSound;
            if (task.Completed)
            {
                if (!cloud.IsConnected && !string.IsNullOrEmpty(task.Repeat)) CreateNextOccurrence(task);
            }
            Changed();
            RenderList();
            if (selectedTask == task) RenderDetail();
            if (playCompletionSound) PlayCompletionSound();
        }

        private void CreateNextOccurrence(TaskItem task)
        {
            var nextDue = NextDate(task.Due ?? DateTimeOffset.Now, task.Repeat);
            // Reopening and completing an occurrence must not create a second successor.
            if (!string.IsNullOrEmpty(task.NextOccurrenceId)) return;
            var next = new TaskItem { ListId = task.ListId, Title = task.Title,
                Important = task.Important, Notes = task.Notes, Repeat = task.Repeat, Due = nextDue,
                Reminder = task.Reminder.HasValue ? (DateTimeOffset?)NextDate(task.Reminder.Value, task.Repeat) : null };
            next.Steps = task.Steps.Where(s => !s.Deleted).Select(s => new TaskStep { Title = s.Title }).ToList();
            task.NextOccurrenceId = next.Id;
            state.Tasks.Add(next);
        }

        private static DateTimeOffset NextDate(DateTimeOffset date, string repeat)
        {
            switch (repeat)
            {
                case "毎週": return date.AddDays(7);
                case "毎月": return date.AddMonths(1);
                case "毎年": return date.AddYears(1);
                case "平日":
                    do { date = date.AddDays(1); } while (date.DayOfWeek == DayOfWeek.Saturday || date.DayOfWeek == DayOfWeek.Sunday);
                    return date;
                default: return date.AddDays(1);
            }
        }

        private async Task AddTaskAsync()
        {
            if (isSyncing || accountBusy) return;
            var title = NewTaskTitle.Text.Trim();
            if (title.Length == 0) { NewTaskTitle.Focus(FocusState.Programmatic); return; }
            var virtualList = currentListId == "myday" || currentListId == "important" || currentListId == "planned";
            var task = new TaskItem { Title = title, ListId = virtualList ? "tasks" : currentListId,
                Important = currentListId == "important",
                Due = currentListId == "planned" || currentListId == "myday" ? (DateTimeOffset?)DateTimeOffset.Now.Date : null };
            state.Tasks.Add(task);
            NewTaskTitle.Text = "";
            Changed();
            RenderList();
            if (cloud.IsConnected) await RunSynchronizationAsync(task);
        }

        private async void AddTask_Click(object sender, RoutedEventArgs e) { await AddTaskAsync(); }
        private void NewTaskTitle_GotFocus(object sender, RoutedEventArgs e)
        {
            AddTaskIcon.Glyph = "\uEA3A";
            AddTaskIcon.Foreground = Brush("#BFBFBF");
            NewTaskPlaceholder.Foreground = Muted;
        }

        private void NewTaskTitle_LostFocus(object sender, RoutedEventArgs e)
        {
            AddTaskIcon.Glyph = "\uE710";
            AddTaskIcon.Foreground = Accent;
            NewTaskPlaceholder.Foreground = Accent;
        }

        private void NewTaskTitle_TextChanged(object sender, TextChangedEventArgs e)
        {
            lastEditUtc = DateTime.UtcNow;
            if (NewTaskPlaceholder != null)
                NewTaskPlaceholder.Visibility = NewTaskTitle.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        private async void NewTaskTitle_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) { e.Handled = true; await AddTaskAsync(); }
        }

        private void BackRequested(object sender, BackRequestedEventArgs e)
        {
            if (isSyncing) { syncCancellation?.Cancel(); e.Handled = true; return; }
            if (accountBusy) { accountCancellation?.Cancel(); e.Handled = true; return; }
            if (OptionsLayer.Visibility == Visibility.Visible && SortPanel.Visibility == Visibility.Visible) SortPanel.Visibility = Visibility.Collapsed;
            else if (OptionsLayer.Visibility == Visibility.Visible) OptionsLayer.Visibility = Visibility.Collapsed;
            else if (SettingsScreen.Visibility == Visibility.Visible) SettingsBack_Click(null, null);
            else if (NavigationShell.IsPaneOpen && NavigationShell.DisplayMode == SplitViewDisplayMode.Overlay) CloseNavigationOverlay();
            else if (DetailScreen.Visibility == Visibility.Visible) CloseDetail();
            else if (search != null) { search = null; RenderList(); }
            else return;
            e.Handled = true;
        }

    }
}
