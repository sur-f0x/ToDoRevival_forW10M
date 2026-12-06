using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private void ShowSettings()
        {
            OptionsLayer.Visibility = Visibility.Collapsed;
            CloseNavigationOverlay();
            SettingsScreen.Visibility = Visibility.Visible;
            RenderSettings();
        }

        private void RenderSettings()
        {
            SettingsContent.Children.Clear();
            AddAccountSettings();
            SettingsContent.Children.Add(Label(L.Get("General"), 20));
            AddToggle(L.Get("ConfirmDelete"), state.ConfirmDelete, value => state.ConfirmDelete = value);
            AddToggle(L.Get("CompletionSound"), state.CompletionSound, value => state.CompletionSound = value);
            SettingsContent.Children.Add(Separator(30, 24));
            SettingsContent.Children.Add(Label(L.Get("Theme"), 20));
            var names = new[] { L.Get("LightTheme"), L.Get("DarkTheme"), L.Get("SystemTheme") };
            var values = new[] { "Light", "Dark", "Default" };
            for (var i = 0; i < names.Length; i++)
            {
                var value = values[i];
                var radio = new RadioButton { Content = names[i], GroupName = "AppTheme", FontSize = 16,
                    MinHeight = 44, IsChecked = state.Theme == value, Margin = new Thickness(0, i == 0 ? 12 : 0, 0, 0) };
                radio.Checked += (s, e) => { state.Theme = value; ApplyTheme(); Changed(); RenderList(); RenderSettings(); };
                SettingsContent.Children.Add(radio);
            }
            SettingsContent.Children.Add(Separator(24, 24));
            SettingsContent.Children.Add(Label(L.Get("SmartLists"), 20));
            AddToggle(L.Get("Important"), state.ShowImportant, value => state.ShowImportant = value, "\uE734");
            AddToggle(L.Get("Planned"), state.ShowPlanned, value => state.ShowPlanned = value, "\uE787");

            var credits = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 36, 0, 12)
            };
            credits.Children.Add(Label("Todo Revival 1.0", 14, Muted));
            credits.Children.Add(Label("2026 Surfox", 12, Muted));
            SettingsContent.Children.Add(credits);
        }

        private void AddToggle(string text, bool value, Action<bool> change, string glyph = null)
        {
            if (glyph == null)
            {
                SettingsContent.Children.Add(new Border { Child = Label(text), Margin = new Thickness(0, 22, 0, 8) });
                var toggle = new ToggleSwitch { IsOn = value, OnContent = L.Get("On"), OffContent = L.Get("Off"), ElementSoundMode = ElementSoundMode.Off };
                toggle.Toggled += (s, e) => { change(toggle.IsOn); Changed(); RenderNavigation(); };
                SettingsContent.Children.Add(toggle);
                return;
            }
            var row = new Grid { Margin = new Thickness(0, 20, 0, 0), MinHeight = 44 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(Icon(glyph, Accent));
            var label = Label(text);
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            var compact = new ToggleSwitch { IsOn = value, OnContent = "", OffContent = "", MinWidth = 44, ElementSoundMode = ElementSoundMode.Off };
            AutomationProperties.SetName(compact, text);
            compact.Toggled += (s, e) => { change(compact.IsOn); Changed(); RenderNavigation(); };
            Grid.SetColumn(compact, 2);
            row.Children.Add(compact);
            SettingsContent.Children.Add(row);
        }

        private void ApplyTheme()
        {
            RequestedTheme = state.Theme == "Dark" ? ElementTheme.Dark : state.Theme == "Default" ? ElementTheme.Default : ElementTheme.Light;
            ApplyInputThemes(Root);
            UpdatePhoneStatusBar();
            ApplyLayout();
        }

        private void SettingsBack_Click(object sender, RoutedEventArgs e)
        {
            SettingsScreen.Visibility = Visibility.Collapsed;
            RenderList();
            if (selectedTask != null) RenderDetail();
        }

    }
}
