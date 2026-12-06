using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.Core;
using Windows.Foundation.Metadata;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private CoreApplicationViewTitleBar systemTitleBar;
        private UISettings systemColors;
        private bool windowChromeActive;

        private void InitializeWindowChrome()
        {
            if (windowChromeActive) return;
            windowChromeActive = true;
            if (Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily == "Windows.Desktop")
            {
                systemTitleBar = CoreApplication.GetCurrentView().TitleBar;
                systemTitleBar.LayoutMetricsChanged += TitleBarMetricsChanged;
                systemTitleBar.IsVisibleChanged += TitleBarMetricsChanged;
            }
            systemColors = new UISettings();
            systemColors.ColorValuesChanged += SystemColorsChanged;
            if (ApiInformation.IsEventPresent("Windows.UI.Xaml.FrameworkElement", "ActualThemeChanged"))
                ActualThemeChanged += PageThemeChanged;
            UpdatePhoneStatusBar();
        }

        private void ReleaseWindowChrome()
        {
            windowChromeActive = false;
            if (systemTitleBar != null)
            {
                systemTitleBar.LayoutMetricsChanged -= TitleBarMetricsChanged;
                systemTitleBar.IsVisibleChanged -= TitleBarMetricsChanged;
            }
            if (systemColors != null) systemColors.ColorValuesChanged -= SystemColorsChanged;
            if (ApiInformation.IsEventPresent("Windows.UI.Xaml.FrameworkElement", "ActualThemeChanged"))
                ActualThemeChanged -= PageThemeChanged;
        }

        private void TitleBarMetricsChanged(CoreApplicationViewTitleBar sender, object args) { ApplyLayout(); }
        private void PageThemeChanged(FrameworkElement sender, object args) { UpdatePhoneStatusBar(); ApplyInputThemes(Root); }

        private T ThemedInput<T>(T input) where T : Control
        {
            input.ElementSoundMode = ElementSoundMode.Off;
            ApplyInputTheme(input);
            return input;
        }

        private void ApplyInputTheme(Control input)
        {
            // Scope overrides to the input, preserving the native template, IME,
            // selection and clear/reveal controls on both Mobile and desktop.
            var backgrounds = new[] { "TextControlBackgroundFocused", "TextControlBackgroundPointerOver", "SystemControlBackgroundChromeWhiteBrush" };
            var foregrounds = new[] { "TextControlForegroundFocused", "SystemControlForegroundChromeBlackHighBrush" };
            foreach (var key in backgrounds)
                if (IsDark) input.Resources[key] = new SolidColorBrush(Colors.Transparent); else input.Resources.Remove(key);
            foreach (var key in foregrounds)
                if (IsDark) input.Resources[key] = new SolidColorBrush(Colors.White); else input.Resources.Remove(key);
        }

        private void ApplyInputThemes(DependencyObject parent)
        {
            var input = parent as Control;
            if (input is TextBox || input is PasswordBox) ApplyInputTheme(input);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) ApplyInputThemes(VisualTreeHelper.GetChild(parent, i));
        }

        private async void SystemColorsChanged(UISettings sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { if (windowChromeActive) UpdatePhoneStatusBar(); });
        }

        private Color PhoneStatusBarColor
        {
            get { return (systemColors ?? new UISettings()).GetColorValue(IsDark ? UIColorType.AccentDark2 : UIColorType.Accent); }
        }

        private void UpdatePhoneStatusBar()
        {
            if (!windowChromeActive || !ApiInformation.IsTypePresent("Windows.UI.ViewManagement.StatusBar")) return;
            ApplyPhoneStatusBar();
        }

        private void ApplyPhoneStatusBar()
        {
            var bar = StatusBar.GetForCurrentView();
            bar.BackgroundColor = PhoneStatusBarColor;
            bar.BackgroundOpacity = 1;
            var background = PhoneStatusBarColor;
            bar.ForegroundColor = background.R * 0.299 + background.G * 0.587 + background.B * 0.114 > 160 ? Colors.Black : Colors.White;
        }

        private void UpdateWindowInsets()
        {
            // Compact overlay caption controls are drawn over the client area,
            // including when they are temporarily hidden by Windows.
            var compact = SupportsAlwaysOnTop && ApplicationView.GetForCurrentView().ViewMode == ApplicationViewMode.CompactOverlay;
            Root.Margin = new Thickness(0, compact ? Math.Max(32, systemTitleBar?.Height ?? 32) : 0, 0, 0);
        }

        private static ViewModePreferences CompactWindowPreferences()
        {
            var preferences = ViewModePreferences.CreateDefault(ApplicationViewMode.CompactOverlay);
            preferences.ViewSizePreference = ViewSizePreference.Custom;
            preferences.CustomSize = new Windows.Foundation.Size(360, 500);
            return preferences;
        }
        private bool SupportsAlwaysOnTop
        {
            get
            {
                if (Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily != "Windows.Desktop" ||
                    !ApiInformation.IsPropertyPresent("Windows.UI.ViewManagement.ApplicationView", "ViewMode") ||
                    !ApiInformation.IsMethodPresent("Windows.UI.ViewManagement.ApplicationView", "IsViewModeSupported") ||
                    !ApiInformation.IsTypePresent("Windows.UI.ViewManagement.ViewModePreferences"))
                    return false;
                try
                {
                    return ApplicationView.GetForCurrentView().IsViewModeSupported(ApplicationViewMode.CompactOverlay);
                }
                catch { return false; }
            }
        }

        private void UpdateAlwaysOnTopButton()
        {
            if (AlwaysOnTopButton == null) return;
            var supported = SupportsAlwaysOnTop;
            AlwaysOnTopButton.Visibility = supported ? Visibility.Visible : Visibility.Collapsed;
            AlwaysOnTopColumn.Width = new GridLength(supported ? 48 : 0);
            var active = supported && Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().ViewMode == Windows.UI.ViewManagement.ApplicationViewMode.CompactOverlay;
            AlwaysOnTopButton.IsChecked = active;
            var label = L.Get(active ? "ExitAlwaysOnTop" : "AlwaysOnTop");
            AutomationProperties.SetName(AlwaysOnTopButton, label);
            ToolTipService.SetToolTip(AlwaysOnTopButton, label);
        }

        private async Task ToggleAlwaysOnTopAsync()
        {
            if (!SupportsAlwaysOnTop) return;
            AlwaysOnTopButton.IsEnabled = false;
            try
            {
                var view = Windows.UI.ViewManagement.ApplicationView.GetForCurrentView();
                var target = view.ViewMode == Windows.UI.ViewManagement.ApplicationViewMode.CompactOverlay
                    ? Windows.UI.ViewManagement.ApplicationViewMode.Default : Windows.UI.ViewManagement.ApplicationViewMode.CompactOverlay;
                var changed = target == Windows.UI.ViewManagement.ApplicationViewMode.CompactOverlay
                    ? await view.TryEnterViewModeAsync(target, CompactWindowPreferences())
                    : await view.TryEnterViewModeAsync(target);
                if (!changed) ShowError(L.Get("AlwaysOnTopFailed"));
            }
            catch (Exception) { ShowError(L.Get("AlwaysOnTopFailed")); }
            finally { AlwaysOnTopButton.IsEnabled = true; UpdateAlwaysOnTopButton(); ApplyLayout(); }
        }

        private async void AlwaysOnTop_Click(object sender, RoutedEventArgs e) { await ToggleAlwaysOnTopAsync(); }
    }
}
