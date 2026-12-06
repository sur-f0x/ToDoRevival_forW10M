using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private Flyout listEmojiFlyout;

        private async void ListTitle_Click(object sender, RoutedEventArgs e) { await RenameListAsync(CurrentList); }

        private void ListEmoji_Click(object sender, RoutedEventArgs e)
        {
            var list = CurrentList;
            if (!ListPresentation.CanEdit(list) || isSyncing) return;
            ShowEmojiPicker(ListEmojiButton, ListPresentation.Emoji(list.Title), emoji =>
            {
                ListPresentation.SetTitle(list, ListPresentation.Compose(emoji, ListPresentation.Name(list.Title)));
                Changed(); RenderList();
            });
        }

        private void ShowEmojiPicker(FrameworkElement anchor, string selected, Action<string> choose)
        {
            listEmojiFlyout?.Hide();
            lastEditUtc = DateTime.UtcNow;
            var content = new StackPanel();
            var grid = new Grid();
            for (var i = 0; i < 6; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            for (var i = 0; i < (ListPresentation.Emojis.Length + 5) / 6; i++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            var flyout = new Flyout { Content = content };
            listEmojiFlyout = flyout;
            flyout.Closed += (s, e) => { if (listEmojiFlyout == flyout) listEmojiFlyout = null; lastEditUtc = DateTime.UtcNow; };
            Action<string> select = emoji => { flyout.Hide(); choose(emoji); };
            for (var i = 0; i < ListPresentation.Emojis.Length; i++)
            {
                var emoji = ListPresentation.Emojis[i];
                var button = Button(new TextBlock { Text = emoji, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 24,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, () => select(emoji), L.Format("ChooseEmoji", emoji));
                button.BorderThickness = new Thickness(emoji == selected ? 2 : 0);
                button.BorderBrush = Accent;
                Grid.SetColumn(button, i % 6); Grid.SetRow(button, i / 6);
                grid.Children.Add(button);
            }
            content.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var clearLabel = Label(L.Get("ClearEmoji"), 16, Accent);
            clearLabel.HorizontalAlignment = HorizontalAlignment.Center;
            clearLabel.FontWeight = Windows.UI.Text.FontWeights.SemiBold;
            content.Children.Add(Button(clearLabel, () => select(""), L.Get("ClearEmoji")));
            flyout.ShowAt(anchor);
        }

        private async Task RenameListAsync(TaskList list)
        {
            if (!ListPresentation.CanEdit(list) || isSyncing || accountBusy) return;
            DismissOptions();
            var emoji = ListPresentation.Emoji(list.Title);
            var name = ThemedInput(new TextBox { Text = ListPresentation.Name(list.Title), PlaceholderText = L.Get("ListName"), MaxLength = 100 });
            var content = new StackPanel();
            var emojiLabel = new TextBlock { Text = string.IsNullOrEmpty(emoji) ? "☺" : emoji, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 28 };
            Button emojiButton = null;
            emojiButton = Button(emojiLabel, () => ShowEmojiPicker(emojiButton, emoji, value =>
            {
                emoji = value; emojiLabel.Text = string.IsNullOrEmpty(value) ? "☺" : value;
            }), L.Get("ListEmoji"));
            content.Children.Add(emojiButton);
            content.Children.Add(name);
            var dialog = new ContentDialog { Title = L.Get("RenameList"), Content = content, PrimaryButtonText = L.Get("Save"), SecondaryButtonText = L.Get("Cancel"), RequestedTheme = RequestedTheme };
            dialog.PrimaryButtonClick += (s, e) => { if (string.IsNullOrWhiteSpace(name.Text)) { e.Cancel = true; name.Focus(FocusState.Programmatic); } };
            var result = await ShowDialogAsync(dialog);
            listEmojiFlyout?.Hide();
            if (result != ContentDialogResult.Primary) return;
            ListPresentation.SetTitle(list, ListPresentation.Compose(emoji, name.Text));
            Changed(); RenderList();
        }

        private async Task DeleteListAsync(TaskList list)
        {
            if (!ListPresentation.CanEdit(list) || isSyncing || accountBusy) return;
            DismissOptions();
            if (state.Tasks.Any(t => t.MoveSourceId != null && (t.MoveSourceListId == list.RemoteId || t.ListId == list.Id)))
            { ShowError(L.Get("ListMoveInProgress")); return; }
            var dialog = new ContentDialog { Title = L.Get("DeleteListTitle"), Content = L.Format("DeleteListMessage", list.Title),
                PrimaryButtonText = L.Get("Delete"), SecondaryButtonText = L.Get("Cancel"), RequestedTheme = RequestedTheme };
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
            if (cloud.IsConnected && (list.RemoteId != null || list.CreatePending)) list.Deleted = true;
            else { state.Tasks.RemoveAll(t => t.ListId == list.Id); state.Lists.Remove(list); }
            currentListId = "tasks";
            selectedTask = null; keyboardTask = null;
            DetailScreen.Visibility = Visibility.Collapsed;
            Changed(); ApplyLayout(); RenderList(); UpdateNotifications();
        }
    }
}
