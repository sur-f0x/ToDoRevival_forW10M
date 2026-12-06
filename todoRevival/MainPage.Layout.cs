using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private bool desktopLayout;
        private bool wideLayout;
        private bool? inlineNavigation;

        private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            try
            {
                UpdateAlwaysOnTopButton();
                var previousDesktopLayout = desktopLayout;
                OptionsLayer.Visibility = Visibility.Collapsed;
                ApplyLayout();
                if (loaded && previousDesktopLayout != desktopLayout)
                {
                    RenderList();
                    if (selectedTask != null) RenderDetail();
                }
            }
            catch (Exception error) { ShowError("Layout failed:\n" + error); }
        }

        private void CloseNavigationOverlay()
        {
            if (NavigationShell.DisplayMode == SplitViewDisplayMode.Overlay) NavigationShell.IsPaneOpen = false;
        }

        private void ApplyLayout()
        {
            UpdateWindowInsets();
            if (Root.ActualWidth <= 0) return;
            desktopLayout = Root.ActualWidth >= 720;
            wideLayout = Root.ActualWidth >= 1100;
            var inline = Root.ActualWidth >= 900;
            if (inlineNavigation != inline)
            {
                NavigationShell.DisplayMode = inline ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
                NavigationShell.IsPaneOpen = inline;
                inlineNavigation = inline;
            }
            NavigationShell.OpenPaneLength = desktopLayout ? 280 : Math.Min(340, Root.ActualWidth * 0.775);
            ProfileName.MaxWidth = Math.Max(80, NavigationShell.OpenPaneLength - 60 - (desktopLayout ? 0 : 36));
            DrawerToggleRow.Height = new GridLength(inline ? 0 : 44);
            DrawerMenuToggle.Visibility = inline ? Visibility.Collapsed : Visibility.Visible;
            MenuToggleColumn.Width = new GridLength(inline ? 0 : 48);
            MenuToggle.Visibility = inline ? Visibility.Collapsed : Visibility.Visible;
            ProfileRow.Height = new GridLength(desktopLayout ? 70 : 57);
            DesktopSearch.Visibility = desktopLayout ? Visibility.Visible : Visibility.Collapsed;
            SearchButton.Visibility = desktopLayout ? Visibility.Collapsed : Visibility.Visible;
            SearchButtonColumn.Width = new GridLength(desktopLayout ? 0 : 36);

            var contentWidth = Root.ActualWidth - (inline ? 280 : 0) - (wideLayout && selectedTask != null ? 360 : 0);
            var roomyHeader = desktopLayout && inline && contentWidth >= 720;
            var pageInset = desktopLayout ? (roomyHeader ? 48 : 24) : 24;
            ListHeaderRow.Height = new GridLength(desktopLayout ? (roomyHeader ? 118 : 132) : 158);
            ComposerRow.Height = new GridLength(desktopLayout ? 96 : 0);
            Grid.SetRowSpan(ArtworkHost, desktopLayout ? 3 : 1);
            ArtworkViewbox.Stretch = desktopLayout ? Stretch.UniformToFill : Stretch.Fill;
            Grid.SetRowSpan(HeaderToolbar, roomyHeader ? 2 : 1);
            Grid.SetRow(ListHeading, roomyHeader ? 0 : 1);
            Grid.SetRowSpan(ListHeading, roomyHeader ? 2 : 1);
            HeaderToolbar.Margin = roomyHeader ? new Thickness(0, 24, 32, 0) : new Thickness(0, 0, desktopLayout ? 16 : 0, 0);
            var toolbarSpace = SyncColumn.Width.Value + SuggestionsColumn.Width.Value + AlwaysOnTopColumn.Width.Value + 52 + 32 + 16;
            ListHeading.Margin = desktopLayout ? new Thickness(pageInset, 0, roomyHeader ? toolbarSpace : pageInset, roomyHeader ? 20 : 14) : new Thickness(14, 0, 14, 14);
            ListTitle.FontSize = desktopLayout ? 28 : 38;
            ListSubtitle.FontSize = desktopLayout ? 14 : 18;
            TaskScrollViewer.Margin = desktopLayout ? new Thickness(pageInset, 0, pageInset, 0) : new Thickness(24, 52, 24, 0);
            RuledPaper.Visibility = desktopLayout ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetRow(AddTaskHost, desktopLayout ? 2 : 1);
            AddTaskHost.Height = desktopLayout ? 48 : 52;
            AddTaskHost.Margin = desktopLayout ? new Thickness(pageInset, 0, pageInset, 0) : new Thickness(24, 0, 24, 0);
            AddTaskHost.VerticalAlignment = desktopLayout ? VerticalAlignment.Center : VerticalAlignment.Top;
            AddTaskHost.Padding = new Thickness(desktopLayout ? 12 : 0, 0, desktopLayout ? 12 : 0, 0);
            AddTaskHost.CornerRadius = new CornerRadius(desktopLayout ? 3 : 0);
            AddTaskHost.Background = desktopLayout ? PageBrush : null;

            DetailColumn.Width = new GridLength(wideLayout && selectedTask != null ? 360 : 0);
            Grid.SetColumn(DetailScreen, wideLayout ? 1 : 0);
            DetailScreen.BorderBrush = LineBrush;
            DetailScreen.BorderThickness = new Thickness(wideLayout ? 1 : 0, 0, 0, 0);
            DetailHeading.Padding = desktopLayout ? new Thickness(12, 0, 12, 6) : new Thickness(16, 44, 16, 6);
            DetailHeading.Margin = desktopLayout ? new Thickness(12, 44, 12, 0) : new Thickness(0);
            DetailHeading.BorderBrush = LineBrush;
            DetailHeading.BorderThickness = new Thickness(desktopLayout ? 1 : 0);
            DetailCardsHost.Padding = desktopLayout ? new Thickness(12, 8, 12, 0) : new Thickness(7, 8, 7, 0);
            DesktopDetailClose.Visibility = desktopLayout ? Visibility.Visible : Visibility.Collapsed;
            DetailBackButton.Visibility = desktopLayout ? Visibility.Collapsed : Visibility.Visible;
        }

    }
}
