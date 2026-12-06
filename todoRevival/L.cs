using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Windows.ApplicationModel.Resources;
using Windows.Globalization;

namespace todoRevival
{
    internal static class L
    {
        // Keep persisted sort/recurrence values independent of the display language.
        // These tokens also preserve compatibility with existing Japanese caches.
        private static readonly Dictionary<string, string> ValueKeys = new Dictionary<string, string>
        {
            { "重要度", "SortImportance" }, { "期限日", "DueDate" }, { "完了済み", "SortCompleted" },
            { "アルファベット順", "SortAlphabetical" }, { "作成日", "SortCreated" },
            { "カスタム", "RepeatCustom" }, { "繰り返さない", "RepeatNone" }, { "毎日", "RepeatDaily" },
            { "平日", "RepeatWeekdays" }, { "毎週", "RepeatWeekly" }, { "毎月", "RepeatMonthly" }, { "毎年", "RepeatYearly" }
        };

        public static CultureInfo Culture
        {
            get { return new CultureInfo(ApplicationLanguages.Languages.FirstOrDefault() ?? "en-US"); }
        }

        public static string Get(string key)
        {
            return ResourceLoader.GetForViewIndependentUse().GetString(key);
        }

        public static string Format(string key, params object[] arguments)
        {
            return string.Format(Culture, Get(key), arguments);
        }

        public static string Value(string value)
        {
            string key;
            return value != null && ValueKeys.TryGetValue(value, out key) ? Get(key) : value;
        }

        public static string ListName(TaskList list)
        {
            switch (list.Id)
            {
                case "myday": return Get("MyDay");
                case "important": return Get("Important");
                case "planned": return Get("Planned");
                case "tasks": return Get("Tasks");
                default: return list.Title;
            }
        }
    }
}
