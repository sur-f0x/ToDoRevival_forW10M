using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private void RenderNavigation()
        {
            UpdateAccountLabels();
            NavigationRows.Children.Clear();
            foreach (var list in state.Lists.Where(l => !l.Deleted))
            {
                if (list.Id == "important" && !state.ShowImportant || list.Id == "planned" && !state.ShowPlanned) continue;
                var glyph = "\uE8FD";
                switch (list.Id)
                {
                    case "myday": glyph = "\uE706"; break;
                    case "important": glyph = "\uE734"; break;
                    case "planned": glyph = "\uE787"; break;
                    case "tasks": glyph = "\uE80F"; break;
                }
                var row = ActionRow(glyph, L.ListName(list), () =>
                {
                    currentListId = list.Id;
                    search = null;
                    CloseNavigationOverlay();
                    selectedTask = null;
                    DetailScreen.Visibility = Visibility.Collapsed;
                    ApplyLayout();
                    RenderList();
                    TaskScrollViewer.ChangeView(null, 0, null, true);
                }, null, desktopLayout ? 40 : 46);
                var grid = (Grid)row.Content;
                if (desktopLayout)
                {
                    row.MinHeight = 40;
                    grid.ColumnDefinitions[0].Width = new GridLength(32);
                    ((TextBlock)grid.Children[1]).FontSize = 14;
                    ((FontIcon)grid.Children[0]).FontSize = 18;
                }
                ((FontIcon)grid.Children[0]).Foreground = Brush(list.Id == "tasks" ? "#CE3100" : "#106FE5");
                var emoji = ListPresentation.CanEdit(list) ? ListPresentation.Emoji(list.Title) : "";
                if (!string.IsNullOrEmpty(emoji))
                {
                    grid.Children.RemoveAt(0);
                    grid.Children.Insert(0, new TextBlock { Text = emoji, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 22, VerticalAlignment = VerticalAlignment.Center });
                    ((TextBlock)grid.Children[1]).Text = ListPresentation.Name(list.Title);
                }
                var activeListIds = new HashSet<string>(state.Lists.Where(l => !l.Deleted).Select(l => l.Id));
                var count = state.Tasks.Count(t => !t.Deleted && !t.Completed && activeListIds.Contains(t.ListId) && (list.Id == "myday" ? TaskData.IsOnMyDay(t) :
                    list.Id == "important" ? t.Important : list.Id == "planned" ? t.Due.HasValue : t.ListId == list.Id));
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                if (count > 0)
                {
                    var number = Label(count.ToString(), 14, Muted);
                    Grid.SetColumn(number, 2);
                    grid.Children.Add(number);
                }
                if (currentListId == list.Id && search == null)
                {
                    row.Background = Brush(IsDark ? "#252525" : "#F5F6F7");
                    grid.BorderBrush = Accent;
                    grid.BorderThickness = new Thickness(3, 0, 0, 0);
                    grid.Padding = new Thickness(13, 0, 14, 0);
                    ((TextBlock)grid.Children[1]).FontWeight = Windows.UI.Text.FontWeights.SemiBold;
                }
                NavigationRows.Children.Add(row);
                if (list.Id == "tasks") NavigationRows.Children.Add(new Border { Child = Separator(10, 10), Margin = new Thickness(16, 0, 16, 0) });
            }
        }

        private async void NewList_Click(object sender, RoutedEventArgs e)
        {
            if (isSyncing) return;
            var input = ThemedInput(new TextBox { PlaceholderText = L.Get("ListName"), MaxLength = 100 });
            var dialog = new ContentDialog { Title = L.Get("NewList"), Content = input, PrimaryButtonText = L.Get("Create"), SecondaryButtonText = L.Get("Cancel"), RequestedTheme = RequestedTheme };
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(input.Text)) return;
            var list = new TaskList { Title = input.Text.Trim() };
            state.Lists.Add(list);
            currentListId = list.Id;
            search = null;
            CloseNavigationOverlay();
            Changed();
            selectedTask = null;
            DetailScreen.Visibility = Visibility.Collapsed;
            ApplyLayout();
            RenderList();
            TaskScrollViewer.ChangeView(null, 0, null, true);
        }

        private async void Search_Click(object sender, RoutedEventArgs e)
        {
            var input = ThemedInput(new TextBox { PlaceholderText = L.Get("SearchTasks"), Text = search ?? "" });
            var dialog = new ContentDialog { Title = L.Get("Search"), Content = input, PrimaryButtonText = L.Get("Search"), SecondaryButtonText = L.Get("Cancel"), RequestedTheme = RequestedTheme };
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
            search = input.Text.Trim();
            CloseNavigationOverlay();
            RenderList();
            TaskScrollViewer.ChangeView(null, 0, null, true);
        }

        private void DesktopSearch_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            search = string.IsNullOrWhiteSpace(args.QueryText) ? null : args.QueryText.Trim();
            CloseNavigationOverlay();
            RenderList();
            TaskScrollViewer.ChangeView(null, 0, null, true);
        }

        private void ShowOptions(double width = 296, FrameworkElement anchor = null)
        {
            lastEditUtc = DateTime.UtcNow;
            SortPanel.Visibility = Visibility.Collapsed;
            OptionsContent.Children.Clear();
            OptionsPanel.HorizontalAlignment = HorizontalAlignment.Left;
            OptionsPanel.Width = Math.Min(width, Math.Max(200, Root.ActualWidth - 12));
            anchor = anchor ?? MoreButton;
            var position = anchor.TransformToVisual(Root).TransformPoint(new Windows.Foundation.Point(anchor.ActualWidth, anchor.ActualHeight));
            var left = Math.Max(0, Math.Min(position.X - OptionsPanel.Width, Root.ActualWidth - OptionsPanel.Width));
            var top = Math.Max(0, Math.Min(position.Y, Math.Max(0, Root.ActualHeight - 320)));
            OptionsPanel.Margin = new Thickness(left, top, 0, 0);
            OptionsPanel.MaxHeight = Math.Max(100, Root.ActualHeight - top - 8);
            OptionsLayer.Visibility = Visibility.Visible;
        }

        private void DismissOptions()
        {
            SortPanel.Visibility = Visibility.Collapsed;
            OptionsLayer.Visibility = Visibility.Collapsed;
        }

        private void DismissOptions_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            DismissOptions();
            e.Handled = true;
        }
        private void More_Click(object sender, RoutedEventArgs e) { ShowListOptions(); }

        private void ShowListOptions()
        {
            ShowOptions();
            if (ListPresentation.CanEdit(CurrentList))
                OptionsContent.Children.Add(ActionRow("\uE70F", L.Get("RenameList"), async () => await RenameListAsync(CurrentList)));
            var sort = ActionRow("\uE8CB", L.Get("Sort"), ShowSort);
            var sortRow = (Grid)sort.Content;
            sortRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            var arrow = Icon("\uE76C", Muted, 16);
            Grid.SetColumn(arrow, 2);
            sortRow.Children.Add(arrow);
            OptionsContent.Children.Add(sort);
            OptionsContent.Children.Add(new Border { Child = Label(L.Get("Theme"), 16), Margin = new Thickness(16, 8, 0, 10) });
            var picker = new Grid { Margin = new Thickness(12, 0, 12, 12) };
            for (var column = 0; column < 5; column++) picker.ColumnDefinitions.Add(new ColumnDefinition());
            for (var row = 0; row < 3; row++) picker.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var i = 0; i < 11; i++)
            {
                var index = i;
                var color = i < 5 ? i : CurrentList.Color;
                var picture = i < 5 || i == 10 ? 0 : i - 4;
                var art = new Canvas { Width = 360, Height = 158 };
                DrawArtwork(art, color, picture);
                var selected = i < 5 ? CurrentList.Color == color : CurrentList.Picture == picture;
                var swatch = new Border { Padding = new Thickness(2), BorderThickness = new Thickness(2), BorderBrush = selected ? Accent : new SolidColorBrush(Colors.Transparent),
                    Child = new Border { BorderThickness = new Thickness(2), BorderBrush = PageBrush, Child = new Viewbox { Stretch = Stretch.Fill, Child = art } } };
                var button = Button(swatch, () =>
                {
                    if (index < 5) { CurrentList.Color = color; CurrentList.HasCustomColor = true; }
                    else CurrentList.Picture = picture;
                    Changed(); RenderList(); ShowListOptions();
                }, i < 5 ? L.Format("ThemeColorFormat", i + 1) : L.Format("BackgroundFormat", picture));
                button.Height = Math.Max(40, (OptionsPanel.Width - 24) / 5);
                button.Margin = new Thickness(0, 0, 2, 2);
                Grid.SetColumn(button, i % 5);
                Grid.SetRow(button, i / 5);
                picker.Children.Add(button);
            }
            OptionsContent.Children.Add(picker);
            OptionsContent.Children.Add(ActionRow("\uE73E", CurrentList.HideCompleted ? L.Get("ShowCompleted") : L.Get("HideCompleted"), () =>
            {
                CurrentList.HideCompleted = !CurrentList.HideCompleted;
                Changed(); RenderList(); OptionsLayer.Visibility = Visibility.Collapsed;
            }, null, 62));
            if (ListPresentation.CanEdit(CurrentList))
                OptionsContent.Children.Add(ActionRow("\uE74D", L.Get("DeleteList"), async () => await DeleteListAsync(CurrentList), Brush("#E33828")));
        }

        private void ShowSort()
        {
            SortContent.Children.Clear();
            SortPanel.Width = Math.Min(252, Math.Max(180, Root.ActualWidth - 56));
            SortPanel.HorizontalAlignment = HorizontalAlignment.Left;
            SortPanel.Margin = new Thickness(OptionsPanel.Margin.Left + OptionsPanel.Width - SortPanel.Width, OptionsPanel.Margin.Top, 0, 0);
            SortPanel.MaxHeight = OptionsPanel.MaxHeight;
            SortPanel.Visibility = Visibility.Visible;
            var sorts = new[] { "重要度", "期限日", "完了済み", "アルファベット順", "作成日" };
            var glyphs = new[] { "\uE734", "\uE787", "\uE73E", "\uE8D3", "\uE823" };
            for (var i = 0; i < sorts.Length; i++)
            {
                var sort = sorts[i];
                SortContent.Children.Add(ActionRow(glyphs[i], L.Value(sort), () =>
                {
                    CurrentList.Sort = sort;
                    Changed(); RenderList(); OptionsLayer.Visibility = Visibility.Collapsed;
                }, CurrentList.Sort == sort ? Accent : null, 45));
            }
        }

        private void Profile_Click(object sender, RoutedEventArgs e)
        {
            ShowOptions(Math.Min(NavigationShell.OpenPaneLength - 24, 296), ProfileButton);
            OptionsContent.Children.Add(ActionRow("\uE713", L.Get("Settings"), ShowSettings));
            OptionsContent.Children.Add(Separator());
            var signout = ActionRow("\uE8AC", L.Get("SignOut"), async () => { OptionsLayer.Visibility = Visibility.Collapsed; await SignOutAsync(); }, Brush("#E33828"));
            signout.IsEnabled = cloud.IsConnected;
            OptionsContent.Children.Add(signout);
        }

        private void Suggestions_Click(object sender, RoutedEventArgs e)
        {
            if (currentListId != "myday" || search != null) return;
            ShowOptions();
            OptionsContent.Children.Add(new Border { Child = Label(L.Get("SuggestionsToday"), 20), Padding = new Thickness(16, 12, 16, 12) });
            var suggestions = state.Tasks.Where(t => !t.Deleted && !t.Completed && !TaskData.IsOnMyDay(t) && state.Lists.Any(l => l.Id == t.ListId && !l.Deleted))
                .OrderBy(t => t.Due ?? DateTimeOffset.MaxValue).ThenByDescending(t => t.Important).Take(8).ToList();
            if (suggestions.Count == 0)
                OptionsContent.Children.Add(new Border { Child = Label(L.Get("NoSuggestions"), 14, Muted), Padding = new Thickness(16) });
            foreach (var task in suggestions)
                OptionsContent.Children.Add(ActionRow("\uE710", task.Title, () =>
                {
                    TaskData.SetMyDay(task, true); Changed(); RenderList(); Suggestions_Click(null, null);
                }, Accent));
        }

    }
}
