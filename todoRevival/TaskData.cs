using System;
using System.Globalization;
using System.Linq;
using Windows.Data.Json;

namespace todoRevival
{
    internal static class TaskData
    {
        public static bool IsOnMyDay(TaskItem task)
        {
            var today = DateTime.Today;
            var original = Original(task);
            if (original.GetNamedNumber("status", 0) == -1) return false;
            var start = Date(Text(original, "startDate"));
            var first = start.HasValue && !task.ScheduleChanged && !Changed(task, "due")
                ? (original.GetNamedBoolean("isAllDay", false) ? start.Value.Date : start.Value.ToLocalTime().Date)
                : task.Due?.Date;
            var last = task.Due?.Date ?? first;
            return first.HasValue && (first.Value <= today && last >= today || !task.Completed && last < today);
        }
        public static void SetMyDay(TaskItem task, bool included)
        {
            task.MyDay = null; task.MyDayExcluded = null;
            task.Due = included ? (DateTimeOffset?)new DateTimeOffset(DateTime.Today) : null;
            task.ScheduleChanged = true;
            if (!included) task.Reminder = null;
        }
        public static string Text(JsonObject value, string name, string fallback = null)
        {
            IJsonValue item;
            return value.TryGetValue(name, out item) && item.ValueType == JsonValueType.String ? item.GetString() : fallback;
        }
        public static IJsonValue String(string value) { return value == null ? JsonValue.CreateNullValue() : JsonValue.CreateStringValue(value); }
        public static JsonObject Fields(TaskItem task)
        {
            return new JsonObject {
                { "title", String(task.Title ?? "") }, { "completed", JsonValue.CreateBooleanValue(task.Completed) },
                { "important", JsonValue.CreateBooleanValue(task.Important) }, { "notes", String(task.Notes ?? "") },
                { "due", String(task.Due?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) },
                { "reminder", String(task.Reminder?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)) }, { "repeat", String(task.Repeat) }
            };
        }
        public static JsonObject StepFields(TaskStep step) { return new JsonObject { { "title", String(step.Title ?? "") }, { "completed", JsonValue.CreateBooleanValue(step.Completed) } }; }
        public static bool IsStepDirty(TaskStep step) { return step.Deleted ? !step.DeleteAcknowledged : step.RemoteId == null || step.SyncedFields != StepFields(step).Stringify(); }
        public static bool IsDirty(TaskItem task) { return task.Deleted ? !task.DeleteAcknowledged : task.RemoteId == null || task.CreatePending || task.ScheduleChanged || task.SyncedFields != Fields(task).Stringify() || task.Steps.Any(IsStepDirty); }
        public static bool HasPendingChanges(TaskItem task, LocalState state)
        {
            if (state.Lists.Any(l => l.Id == task.ListId && l.Deleted)) return false;
            return IsDirty(task) || !task.Deleted && task.RemoteId != null && state.Lists.Any(l => l.Id == task.ListId && l.RemoteId != task.RemoteListId);
        }
        public static bool IsListDirty(TaskList list)
        {
            if (list.Id == "myday" || list.Id == "important" || list.Id == "planned" || list.RemoteReadOnly || list.WellknownListName == "inbox") return false;
            return list.Deleted ? !list.DeleteAcknowledged : list.CreatePending || list.RemoteId == null && list.Id != "tasks" || list.SyncedTitle != null && list.Title != list.SyncedTitle;
        }
        public static JsonObject Original(TaskItem task) { return string.IsNullOrEmpty(task.CloudData) ? new JsonObject() : JsonObject.Parse(task.CloudData); }
        public static bool Changed(TaskItem task, string field)
        {
            var baseline = string.IsNullOrEmpty(task.SyncedFields) ? new JsonObject() : JsonObject.Parse(task.SyncedFields);
            return !baseline.ContainsKey(field) || baseline[field].Stringify() != Fields(task)[field].Stringify();
        }
        public static DateTimeOffset? Date(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            DateTimeOffset date;
            // TickTick offsets use +0900, while .NET's round-trip format uses +09:00.
            if (value.Length >= 5 && (value[value.Length - 5] == '+' || value[value.Length - 5] == '-') && value[value.Length - 3] != ':')
                value = value.Insert(value.Length - 2, ":");
            return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ? (DateTimeOffset?)date : null;
        }
        public static string WireDate(DateTimeOffset value) { return value.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture).Remove(22, 1); }
        public static void Apply(TaskItem task, JsonObject remote)
        {
            task.Title = Text(remote, "title", ""); task.Completed = remote.GetNamedNumber("status", 0) == 2;
            task.Important = remote.GetNamedNumber("priority", 0) == 5;
            task.Notes = Text(remote, Text(remote, "kind") == "CHECKLIST" ? "desc" : "content", "");
            var due = Date(Text(remote, "dueDate"));
            task.Due = due.HasValue ? (DateTimeOffset?)(remote.GetNamedBoolean("isAllDay", false) ? new DateTimeOffset(DateTime.SpecifyKind(due.Value.Date, DateTimeKind.Unspecified)) : new DateTimeOffset(due.Value.ToLocalTime().Date)) : null;
            task.Reminder = ReadReminder(remote); task.Repeat = ReadRepeat(Text(remote, "repeatFlag"));
            var created = Date(Text(remote, "createdTime")); if (created.HasValue) task.Created = created.Value;
            task.CloudData = remote.Stringify(); task.SyncedFields = Fields(task).Stringify(); task.CreatePending = false; task.ScheduleChanged = false;
        }
        public static DateTimeOffset? ReadReminder(JsonObject remote)
        {
            var start = Date(Text(remote, "startDate")) ?? Date(Text(remote, "dueDate"));
            if (!start.HasValue) return null;
            foreach (var value in remote.GetNamedArray("reminders", new JsonArray()))
            {
                var trigger = value.GetString();
                if (!trigger.StartsWith("TRIGGER:", StringComparison.Ordinal)) continue;
                try { return (start.Value + System.Xml.XmlConvert.ToTimeSpan(trigger.Substring(8))).ToLocalTime(); } catch (FormatException) { }
            }
            return null;
        }
        public static string RepeatRule(TaskItem task)
        {
            switch (task.Repeat)
            {
                case null: case "": return "";
                case "毎日": return "RRULE:FREQ=DAILY;INTERVAL=1";
                case "平日": return "RRULE:FREQ=WEEKLY;INTERVAL=1;BYDAY=MO,TU,WE,TH,FR";
                case "毎週": return "RRULE:FREQ=WEEKLY;INTERVAL=1";
                case "毎月": return "RRULE:FREQ=MONTHLY;INTERVAL=1";
                case "毎年": return "RRULE:FREQ=YEARLY;INTERVAL=1";
                default: return Text(Original(task), "repeatFlag", "");
            }
        }
        private static string ReadRepeat(string rule)
        {
            if (string.IsNullOrEmpty(rule)) return null;
            switch (rule)
            {
                case "RRULE:FREQ=DAILY;INTERVAL=1": return "毎日";
                case "RRULE:FREQ=WEEKLY;INTERVAL=1;BYDAY=MO,TU,WE,TH,FR": return "平日";
                case "RRULE:FREQ=WEEKLY;INTERVAL=1": return "毎週";
                case "RRULE:FREQ=MONTHLY;INTERVAL=1": return "毎月";
                case "RRULE:FREQ=YEARLY;INTERVAL=1": return "毎年";
                default: return "カスタム";
            }
        }
    }
}
