using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Input;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace todoRevival
{
    public sealed class TaskMenuItem : MenuFlyoutItem
    {
        public static readonly DependencyProperty ShortcutProperty = DependencyProperty.Register("Shortcut", typeof(string), typeof(TaskMenuItem), new PropertyMetadata(""));
        public string Shortcut { get { return (string)GetValue(ShortcutProperty); } set { SetValue(ShortcutProperty, value); } }
    }

    public sealed partial class MainPage
    {
        private TaskItem keyboardTask;
        private bool deleteInProgress;
        private MenuFlyout taskContextMenu;

        private void AttachTaskMenu(FrameworkElement row, TaskItem task, Action pointerPressed, Action holdingStarted)
        {
            row.IsHoldingEnabled = true;
            row.PointerPressed += (s, e) => pointerPressed?.Invoke();
            row.GotFocus += (s, e) => keyboardTask = task;
            row.RightTapped += (s, e) => { ShowTaskMenu(row, task, e.GetPosition(row)); e.Handled = true; };
            row.Holding += (s, e) =>
            {
                if (e.HoldingState != HoldingState.Started) return;
                holdingStarted?.Invoke();
                ShowTaskMenu(row, task, e.GetPosition(row));
                e.Handled = true;
            };
        }

        private bool IsTaskMenuOpenFor(TaskItem task)
        {
            return taskContextMenu != null && taskContextMenu.Items.Count > 0 && keyboardTask == task;
        }

        private TaskMenuItem MenuItem(string text, string glyph, Action action, string shortcut = "", bool destructive = false)
        {
            var item = new TaskMenuItem { Text = text, Icon = Icon(glyph, null, 16), Shortcut = shortcut,
                Style = (Style)Resources["TaskMenuItemStyle"] };
            if (destructive)
            {
                item.Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(Colors.Red);
                item.Icon.Foreground = item.Foreground;
            }
            item.Click += (s, e) => action();
            return item;
        }

        private void ShowTaskMenu(FrameworkElement row, TaskItem task, Point point)
        {
            lastEditUtc = DateTime.UtcNow;
            keyboardTask = task;
            var menu = new MenuFlyout();
            var presenterStyle = new Style(typeof(MenuFlyoutPresenter));
            presenterStyle.Setters.Add(new Setter(Control.BackgroundProperty, PageBrush));
            presenterStyle.Setters.Add(new Setter(Control.BorderBrushProperty, LineBrush));
            menu.MenuFlyoutPresenterStyle = presenterStyle;
            taskContextMenu = menu;
            menu.Closed += (s, e) => { if (taskContextMenu == menu) taskContextMenu = null; };
            menu.Items.Add(MenuItem(TaskData.IsOnMyDay(task) ? L.Get("MenuRemoveMyDay") : L.Get("MenuAddMyDay"), "\uE706", () =>
                RefreshTask(task, () => TaskData.SetMyDay(task, !TaskData.IsOnMyDay(task)))));
            menu.Items.Add(MenuItem(task.Important ? L.Get("UnmarkImportant") : L.Get("MarkImportant"), "\uE734", () =>
                RefreshTask(task, () => task.Important = !task.Important)));
            menu.Items.Add(MenuItem(task.Completed ? L.Get("MarkNotCompleted") : L.Get("MarkCompleted"), "\uE930", () => ToggleCompletion(task), "Ctrl+D"));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MenuItem(L.Get("DueToday"), "\uE787", () => RefreshTask(task, () => task.Due = DateTime.Today)));
            menu.Items.Add(MenuItem(L.Get("DueTomorrow"), "\uE8F5", () => RefreshTask(task, () => task.Due = DateTime.Today.AddDays(1))));
            menu.Items.Add(MenuItem(L.Get("PickDate"), "\uE787", async () => await EditDateAsync(task, false)));
            menu.Items.Add(new MenuFlyoutSeparator());
            var move = new MenuFlyoutSubItem { Text = L.Get("MoveTask"), Icon = Icon("\uE8DE", null, 16) };
            foreach (var list in state.Lists.Where(l => !l.Deleted && l.Id != "myday" && l.Id != "important" && l.Id != "planned"))
            {
                var target = list;
                var item = MenuItem(L.ListName(list), "\uE8FD", () => RefreshTask(task, () => task.ListId = target.Id));
                item.IsEnabled = task.ListId != list.Id && !list.RemoteReadOnly;
                move.Items.Add(item);
            }
            menu.Items.Add(move);
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MenuItem(L.Get("DeleteTask"), "\uE74D", async () => await DeleteTaskAsync(task), "Delete", true));
            menu.ShowAt(row, point);
        }

        private void RefreshTask(TaskItem task, Action change)
        {
            change();
            Changed();
            RenderList();
            if (selectedTask == task) RenderDetail();
        }

        private async Task DeleteTaskAsync(TaskItem task)
        {
            if (task == null || task.Deleted || deleteInProgress) return;
            deleteInProgress = true;
            try
            {
                if (state.ConfirmDelete)
                {
                    var dialog = new ContentDialog { Title = L.Get("ConfirmDeleteTask"), Content = task.Title,
                        PrimaryButtonText = L.Get("Delete"), SecondaryButtonText = L.Get("Cancel"), RequestedTheme = RequestedTheme };
                    if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
                }
                if (cloud.IsConnected && (task.RemoteId != null || task.CreatePending || task.MoveSourceId != null)) task.Deleted = true;
                else state.Tasks.Remove(task);
                Changed();
                if (keyboardTask == task) keyboardTask = null;
                if (selectedTask == task) CloseDetail();
                else RenderList();
            }
            finally { deleteInProgress = false; }
        }

        private async void ContextKeyDown(CoreWindow sender, KeyEventArgs e)
        {
            if (e.VirtualKey == VirtualKey.Escape && OptionsLayer.Visibility == Visibility.Visible)
            {
                if (SortPanel.Visibility == Visibility.Visible) SortPanel.Visibility = Visibility.Collapsed;
                else DismissOptions();
                e.Handled = true;
                return;
            }
            if (e.KeyStatus.WasKeyDown || isSyncing || accountBusy || SettingsScreen.Visibility == Visibility.Visible || OptionsLayer.Visibility == Visibility.Visible) return;
            var focused = FocusManager.GetFocusedElement();
            if (focused is TextBox || focused is PasswordBox || focused is RichEditBox) return;
            var task = keyboardTask ?? selectedTask;
            if (task == null || task.Deleted || !state.Tasks.Contains(task)) return;
            if (task != selectedTask && !VisibleTasks().Contains(task)) return;
            var control = (sender.GetKeyState(VirtualKey.Control) & CoreVirtualKeyStates.Down) != 0;
            if (e.VirtualKey == VirtualKey.D && control) { e.Handled = true; taskContextMenu?.Hide(); ToggleCompletion(task); }
            else if (e.VirtualKey == VirtualKey.Delete) { e.Handled = true; taskContextMenu?.Hide(); await DeleteTaskAsync(task); }
        }
    }
}
