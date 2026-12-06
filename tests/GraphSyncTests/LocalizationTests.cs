using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using todoRevival;
using Windows.ApplicationModel.Resources.Core;
using Windows.Globalization;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;

namespace SyncVerification
{
    internal static class LocalizationTests
    {
        internal static async Task RunAsync()
        {
            var resources = ResourceManager.Current.MainResourceMap.GetSubtree("Resources");
            foreach (var language in new[] { "en-US", "ja-JP", "fr-FR" })
            {
                var context = new ResourceContext { Languages = new[] { language } };
                var expected = language == "ja-JP" ? "今日の予定" : "My Day";
                Check(resources.GetValue("MyDay", context).ValueAsString == expected, "Resource language fallback failed: " + language);
            }

            var original = ApplicationLanguages.PrimaryLanguageOverride;
            try
            {
                foreach (var language in new[] { "en-US", "ja-JP" })
                {
                    ApplicationLanguages.PrimaryLanguageOverride = language;
                    ResourceContext.GetForViewIndependentUse().Reset();
                    ResourceContext.GetForCurrentView().Reset();
                    await Task.Delay(200);
                    var japanese = language == "ja-JP";
                    Check(L.Get("MyDay") == (japanese ? "今日の予定" : "My Day"), "Code resources selected the wrong language");
                    Check(L.Value("毎週") == (japanese ? "毎週" : "Weekly"), "Persisted recurrence label was not localized");
                    Check(L.Value("期限日") == (japanese ? "期限日" : "Due date"), "Persisted sort label was not localized");
                    Check(L.ListName(new TaskList { Id = "myday", Title = "今日の予定" }) == L.Get("MyDay"), "Legacy built-in list was not localized");
                    Check(L.ListName(new TaskList { Id = "custom", Title = "日本語のリスト" }) == "日本語のリスト", "User list title was changed");
                    var task = new TaskItem { Title = "日本語のタスク", Repeat = "毎週" };
                    var fields = TaskData.Fields(task).Stringify();
                    L.Value(task.Repeat);
                    Check(TaskData.Fields(task).Stringify() == fields, "Translation changed saved task fields");
                    var page = new MainPage();
                    Window.Current.Content = page;
                    await Task.Delay(250);
                    page.UpdateLayout();
                    Check(((TextBlock)page.FindName("NewTaskPlaceholder")).Text == L.Get("AddTask"), "XAML text was not localized");
                    Check(AutomationProperties.GetName((DependencyObject)page.FindName("MenuToggle")) == L.Get("OpenNavigation"), "Accessibility name was not localized");
                    Check(((TextBlock)page.FindName("ListTitle")).Text == L.Get("MyDay"), "Dynamic header was not localized");
                    typeof(MainPage).GetMethod("ShowSettings", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, null);
                    Check(((StackPanel)page.FindName("SettingsContent")).Children.OfType<TextBlock>().Any(t => t.Text == L.Get("General")), "Dynamic settings were not localized");
                    var date = new DateTimeOffset(2026, 11, 17, 13, 30, 0, TimeSpan.Zero);
                    var formatted = date.ToString(L.Get("HeaderDateFormat"), L.Culture);
                    Check(formatted.Contains(japanese ? "11月" : "November"), "Date language did not follow app language");
                    Window.Current.Content = new TextBlock();
                }
            }
            finally
            {
                Window.Current.Content = new TextBlock();
                ApplicationLanguages.PrimaryLanguageOverride = original;
                ResourceContext.GetForViewIndependentUse().Reset();
                ResourceContext.GetForCurrentView().Reset();
            }
        }

        private static void Check(bool passed, string message)
        {
            if (!passed) throw new Exception(message);
        }
    }
}
