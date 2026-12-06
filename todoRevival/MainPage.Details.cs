using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private void ShowDetail(TaskItem task)
        {
            selectedTask = task;
            keyboardTask = task;
            CloseNavigationOverlay();
            OptionsLayer.Visibility = Visibility.Collapsed;
            DetailScreen.Visibility = Visibility.Visible;
            ApplyLayout();
            RenderDetail();
        }

        private void RenderDetail()
        {
            var task = selectedTask;
            DetailHeading.Children.Clear();
            DetailCards.Children.Clear();
            var heading = new Grid { MinHeight = 48 };
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(39) });
            heading.ColumnDefinitions.Add(new ColumnDefinition());
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            heading.Children.Add(CompletionButton(task));
            var title = ThemedInput(new TextBox { Style = (Style)Resources["Editor"], Text = task.Title, FontSize = desktopLayout ? 16 : 20,
                FontWeight = Windows.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLength = 1000 });
            title.TextChanged += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(title.Text)) return;
                task.Title = title.Text.Trim(); Changed();
                if (desktopLayout) RenderList();
            };
            Grid.SetColumn(title, 1);
            heading.Children.Add(title);
            var star = Button(Icon(task.Important ? "\uE735" : "\uE734", task.Important ? Accent : Muted, 24),
                () => { task.Important = !task.Important; Changed(); RenderDetail(); }, L.Get("ToggleImportance"));
            Grid.SetColumn(star, 2);
            heading.Children.Add(star);
            DetailHeading.Children.Add(heading);
            foreach (var step in task.Steps.Where(s => !s.Deleted))
            {
                var row = new Grid { MinHeight = 42 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(39) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
                row.Children.Add(Button(Icon(step.Completed ? "\uE73E" : "\uEA3A", step.Completed ? Accent : Muted, 18),
                    () => { step.Completed = !step.Completed; Changed(); RenderDetail(); }, L.Get("ToggleStep")));
                var editor = ThemedInput(new TextBox { Style = (Style)Resources["Editor"], Text = step.Title, FontSize = 14, MaxLength = 500 });
                editor.TextChanged += (s, e) =>
                {
                    if (!string.IsNullOrWhiteSpace(editor.Text)) { step.Title = editor.Text.Trim(); Changed(); }
                };
                Grid.SetColumn(editor, 1);
                row.Children.Add(editor);
                var remove = Button(Icon("\uE711", Muted, 12), () => {
                    if (cloud.IsConnected && (step.RemoteId != null || step.CreatePending)) step.Deleted = true;
                    else task.Steps.Remove(step);
                    Changed(); RenderDetail();
                }, L.Get("DeleteStep"));
                Grid.SetColumn(remove, 2);
                row.Children.Add(remove);
                DetailHeading.Children.Add(row);
            }
            var addStep = new Grid { MinHeight = 48 };
            addStep.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(39) });
            addStep.ColumnDefinitions.Add(new ColumnDefinition());
            var stepInput = ThemedInput(new TextBox { Style = (Style)Resources["Editor"], PlaceholderText = L.Get("AddStep"), Foreground = Accent, MaxLength = 500 });
            Action add = () =>
            {
                if (string.IsNullOrWhiteSpace(stepInput.Text)) { stepInput.Focus(FocusState.Programmatic); return; }
                task.Steps.Add(new TaskStep { Title = stepInput.Text.Trim() }); Changed(); RenderDetail();
            };
            addStep.Children.Add(Button(Icon("\uE710", Accent), add, L.Get("AddStepAction")));
            stepInput.KeyDown += (s, e) => { if (e.Key == VirtualKey.Enter) { add(); e.Handled = true; } };
            Grid.SetColumn(stepInput, 1);
            addStep.Children.Add(stepInput);
            DetailHeading.Children.Add(addStep);

            var myDay = new Grid();
            myDay.ColumnDefinitions.Add(new ColumnDefinition());
            myDay.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TaskData.IsOnMyDay(task) ? 44 : 0) });
            myDay.Children.Add(ActionRow("\uE706", TaskData.IsOnMyDay(task) ? L.Get("AddedToMyDay") : L.Get("AddToMyDay"), () =>
            {
                TaskData.SetMyDay(task, true); Changed(); RenderDetail();
            }, Accent));
            var removeDay = Button(Icon("\uE711", Muted, 14), () => { TaskData.SetMyDay(task, false); Changed(); RenderDetail(); }, L.Get("RemoveFromMyDay"));
            Grid.SetColumn(removeDay, 1);
            myDay.Children.Add(removeDay);
            DetailCards.Children.Add(Card(myDay));

            var schedule = new StackPanel();
            schedule.Children.Add(ActionRow("\uE823", task.Reminder.HasValue ? task.Reminder.Value.ToString(L.Get("ReminderDateFormat"), L.Culture) : L.Get("RemindMe"),
                async () => await EditDateAsync(task, true), task.Reminder.HasValue ? Accent : Muted));
            schedule.Children.Add(new Border { Child = Separator(), Margin = new Thickness(48, 0, 0, 0) });
            schedule.Children.Add(ActionRow("\uE787", task.Due.HasValue ? task.Due.Value.ToString(L.Get("DueDateFormat"), L.Culture) : L.Get("AddDueDate"),
                async () => await EditDateAsync(task, false), task.Due.HasValue ? Accent : Muted));
            schedule.Children.Add(new Border { Child = Separator(), Margin = new Thickness(48, 0, 0, 0) });
            Button repeatButton = null;
            repeatButton = ActionRow("\uE8EE", string.IsNullOrEmpty(task.Repeat) ? L.Get("Repeat") : L.Value(task.Repeat), () => ShowRepeat(task, repeatButton),
                string.IsNullOrEmpty(task.Repeat) ? Muted : Accent);
            schedule.Children.Add(repeatButton);
            DetailCards.Children.Add(Card(schedule));
            var notes = ThemedInput(new TextBox { Style = (Style)Resources["Editor"], PlaceholderText = L.Get("AddNote"), Text = task.Notes ?? "",
                TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 76, Padding = new Thickness(16), MaxLength = 20000 });
            notes.TextChanged += (s, e) => { task.Notes = notes.Text; Changed(); };
            DetailCards.Children.Add(Card(notes));
            var elapsed = DateTimeOffset.Now - task.Created;
            CreatedLabel.Text = task.Created == DateTimeOffset.MinValue ? L.Get("TickTickCreatedUnknown") : elapsed.TotalHours < 1 ? L.Get("CreatedRecently") : L.Format("CreatedDateFormat", task.Created.ToLocalTime().ToString(L.Get("ShortDateFormat"), L.Culture));
            if (desktopLayout) RenderList();
        }

        private Border Card(UIElement content)
        {
            return new Border { Child = content, Background = PageBrush, BorderBrush = LineBrush,
                BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 7) };
        }

        private async Task EditDateAsync(TaskItem task, bool reminder)
        {
            var existing = reminder ? task.Reminder : task.Due;
            var initial = existing ?? DateTimeOffset.Now.AddHours(1);
            var date = new DatePicker { Date = initial, HorizontalAlignment = HorizontalAlignment.Stretch, ElementSoundMode = ElementSoundMode.Off };
            var time = new TimePicker { Time = initial.TimeOfDay, ClockIdentifier = "24HourClock", HorizontalAlignment = HorizontalAlignment.Stretch, ElementSoundMode = ElementSoundMode.Off };
            var content = new StackPanel();
            content.Children.Add(date);
            if (reminder) content.Children.Add(time);
            var validation = Label("", 13, Brush("#B3261E"));
            content.Children.Add(validation);
            var dialog = new ContentDialog { Title = reminder ? L.Get("ReminderDate") : L.Get("DueDate"), Content = content,
                PrimaryButtonText = L.Get("Save"), SecondaryButtonText = L.Get("Clear"), CloseButtonText = L.Get("Cancel"), RequestedTheme = RequestedTheme };
            DateTimeOffset chosen = initial;
            dialog.PrimaryButtonClick += (s, e) =>
            {
                var day = date.Date.Date;
                var local = DateTime.SpecifyKind(day + (reminder ? time.Time : TimeSpan.Zero), DateTimeKind.Unspecified);
                chosen = new DateTimeOffset(local);
                if (reminder && chosen <= DateTimeOffset.Now)
                {
                    validation.Text = L.Get("FutureDateRequired");
                    e.Cancel = true;
                }
            };
            var result = await ShowDialogAsync(dialog);
            if (result == ContentDialogResult.None) return;
            if (reminder) task.Reminder = result == ContentDialogResult.Primary ? (DateTimeOffset?)chosen : null;
            else task.Due = result == ContentDialogResult.Primary ? (DateTimeOffset?)chosen : null;
            Changed();
            RenderList();
            if (selectedTask == task) RenderDetail();
        }

        private void ShowRepeat(TaskItem task, FrameworkElement anchor)
        {
            ShowOptions(252, anchor);
            foreach (var value in new[] { "繰り返さない", "毎日", "平日", "毎週", "毎月", "毎年" })
                OptionsContent.Children.Add(ActionRow("\uE8EE", L.Value(value), () =>
                {
                    task.Repeat = value == "繰り返さない" ? null : value;
                    if (task.Repeat != null && !task.Due.HasValue) task.Due = DateTimeOffset.Now.Date;
                    Changed(); RenderDetail(); OptionsLayer.Visibility = Visibility.Collapsed;
                }, task.Repeat == value ? Accent : null, 44));
        }

        private void DetailBack_Click(object sender, RoutedEventArgs e) { CloseDetail(); }
        private void CloseDetail()
        {
            selectedTask = null;
            DetailScreen.Visibility = Visibility.Collapsed;
            ApplyLayout();
            RenderList();
        }

        private async void DeleteTask_Click(object sender, RoutedEventArgs e)
        {
            await DeleteTaskAsync(selectedTask);
        }

    }
}
