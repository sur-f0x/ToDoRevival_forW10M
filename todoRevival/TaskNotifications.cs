using System;
using System.Linq;
using System.Text;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace todoRevival
{
    internal static class TaskNotifications
    {
        public static void Update(LocalState state)
        {
            var notifier = ToastNotificationManager.CreateToastNotifier();
            foreach (var scheduled in notifier.GetScheduledToastNotifications())
                notifier.RemoveFromSchedule(scheduled);

            var activeLists = state.Lists.Where(l => !l.Deleted).Select(l => l.Id).ToList();
            foreach (var task in state.Tasks.Where(t => !t.Deleted && activeLists.Contains(t.ListId) && !t.Completed && t.Reminder > DateTimeOffset.Now)
                .OrderBy(t => t.Reminder).Take(64))
            {
                var document = new XmlDocument();
                // Scheduled toasts do not expose ToastNotification.Priority. The reminder
                // scenario keeps a time-sensitive toast visible until the user acts on it.
                var argument = "task=" + Escape(task.Id);
                document.LoadXml("<toast scenario=\"reminder\" launch=\"" + argument + "\"><visual><binding template=\"ToastGeneric\">" +
                    "<text>" + Escape(task.Title) + "</text><text>Todo Revival</text></binding></visual><actions>" +
                    "<action content=\"" + Escape(L.Get("OpenTask")) + "\" arguments=\"" + argument + "\" activationType=\"foreground\"/>" +
                    "<action content=\"" + Escape(L.Get("MarkCompleted")) + "\" arguments=\"complete=" + Escape(task.Id) + "\" activationType=\"foreground\"/>" +
                    "</actions></toast>");
                // Cancellation uses the returned notification object, so no developer ID is needed.
                notifier.AddToSchedule(new ScheduledToastNotification(document, task.Reminder.Value));
            }

            var pending = state.Tasks.Where(t => !t.Deleted && activeLists.Contains(t.ListId) && !t.Completed).ToList();
            var todayTasks = pending.Where(TaskData.IsOnMyDay)
                .OrderByDescending(t => t.Important).ThenBy(t => t.Due).ThenBy(t => t.Title).ToList();
            var tile = new XmlDocument();
            tile.LoadXml("<tile><visual>" + EmptyTileBinding("TileSmall") +
                TileBinding("TileMedium", todayTasks, 5, "TileMyDayCountShort") +
                TileBinding("TileWide", todayTasks, 5, "TileMyDayCount") +
                "</visual></tile>");
            TileUpdateManager.CreateTileUpdaterForApplication().Update(new TileNotification(tile));
            var badgeUpdater = BadgeUpdateManager.CreateBadgeUpdaterForApplication();
            if (pending.Count == 0) badgeUpdater.Clear();
            else
            {
                var badge = BadgeUpdateManager.GetTemplateContent(BadgeTemplateType.BadgeNumber);
                ((XmlElement)badge.SelectSingleNode("/badge")).SetAttribute("value", pending.Count.ToString());
                badgeUpdater.Update(new BadgeNotification(badge));
            }
        }

        private static string EmptyTileBinding(string size)
        {
            return "<binding template=\"" + size + "\" branding=\"none\"><image src=\"ms-appx:///Assets/SmallTile.png\" placement=\"background\" hint-removeMargin=\"true\"/></binding>";
        }

        private static string TileBinding(string size, System.Collections.Generic.IList<TaskItem> tasks, int limit, string headingResource)
        {
            var content = new StringBuilder();
            content.Append("<binding template=\"").Append(size).Append("\" branding=\"name\"><text hint-style=\"caption\" hint-wrap=\"true\">")
                .Append(Escape(L.Format(headingResource, tasks.Count))).Append("</text>");
            foreach (var task in tasks.Take(limit))
                content.Append("<text hint-style=\"captionSubtle\" hint-wrap=\"true\">○ ").Append(Escape(task.Title)).Append("</text>");
            content.Append("</binding>");
            return content.ToString();
        }

        private static string Escape(string value)
        {
            return (value ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                .Replace("\"", "&quot;").Replace("'", "&apos;");
        }
    }
}
