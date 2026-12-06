using System;
using System.Globalization;

namespace todoRevival
{
    internal static class ListPresentation
    {
        // Characters supported by the Windows 10 Mobile emoji font.
        public static readonly string[] Emojis = {
            "🏗", "🏢", "📤", "📥", "🔧", "📱", "📁", "📞", "🔒", "🍿", "🎞", "🛒",
            "🛍", "👪", "💫", "✈", "🏖", "🐠", "🚢", "🏫", "🎓", "🙋", "✅", "🏡",
            "📕", "📰", "📅", "🎵", "💵", "🎁", "🎄", "🎅", "💡", "🏥", "😊", "❤"
        };

        public static bool CanEdit(TaskList list)
        {
            return list != null && !list.RemoteReadOnly && list.Id != "tasks" && list.Id != "myday" && list.Id != "important" && list.Id != "planned" &&
                (string.IsNullOrEmpty(list.WellknownListName) || list.WellknownListName == "none");
        }

        public static string Emoji(string title)
        {
            if (string.IsNullOrEmpty(title)) return "";
            var category = CharUnicodeInfo.GetUnicodeCategory(title, 0);
            var first = char.ConvertToUtf32(title, 0);
            if (category != UnicodeCategory.OtherSymbol && first != 0x2705 && first != 0x2764 && first != 0x2708) return "";
            // Include variation selectors, skin tones, flags, keycaps and ZWJ sequences.
            var length = char.IsHighSurrogate(title[0]) ? 2 : 1;
            while (length < title.Length)
            {
                var next = char.ConvertToUtf32(title, length);
                if (next == 0xFE0F || next == 0xFE0E || next == 0x20E3 || next >= 0x1F3FB && next <= 0x1F3FF ||
                    first >= 0x1F1E6 && first <= 0x1F1FF && next >= 0x1F1E6 && next <= 0x1F1FF)
                    length += char.IsHighSurrogate(title[length]) ? 2 : 1;
                else if (next == 0x200D && length + 1 < title.Length)
                {
                    length++;
                    length += char.IsHighSurrogate(title[length]) ? 2 : 1;
                }
                else break;
            }
            return title.Substring(0, length);
        }

        public static string Name(string title)
        {
            var emoji = Emoji(title);
            return string.IsNullOrEmpty(emoji) ? title ?? "" : title.Substring(emoji.Length).TrimStart();
        }

        public static string Compose(string emoji, string name) { return string.IsNullOrEmpty(emoji) ? name.Trim() : emoji + " " + name.Trim(); }

        public static void SetTitle(TaskList list, string title)
        {
            if (list.RemoteId != null && list.SyncedTitle == null) list.SyncedTitle = list.Title;
            list.Title = title;
        }
    }
}
