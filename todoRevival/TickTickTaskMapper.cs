using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Data.Json;

namespace todoRevival
{
    internal static class TickTickTaskMapper
    {
        private static string NewId() { return Guid.NewGuid().ToString("N").Substring(0, 24); }

        // Checklist mapping reserves IDs on local steps. Persist the state before sending.
        internal static JsonObject CreatePayload(TaskItem task, JsonObject remote, string project, bool creating)
        {
            var view = new TaskItem();
            TaskData.Apply(view, remote);
            var desired = TaskData.Fields(task);
            var current = TaskData.Fields(view);
            JsonObject baseline = null;
            Func<string, bool> locallyChanged = field =>
            {
                if (baseline == null) baseline = string.IsNullOrEmpty(task.SyncedFields) ? new JsonObject() : JsonObject.Parse(task.SyncedFields);
                return !baseline.ContainsKey(field) || baseline[field].Stringify() != desired[field].Stringify();
            };
            Func<string, bool> changed = field => creating
                || (field == "due" && task.ScheduleChanged)
                || (locallyChanged(field) && desired[field].Stringify() != current[field].Stringify());
            var wire = new JsonObject { { "projectId", TaskData.String(project) } };
            if (!creating) wire["id"] = TaskData.String(task.RemoteId);
            if (changed("title")) wire["title"] = TaskData.String(task.Title ?? "");
            if (changed("important")) wire["priority"] = JsonValue.CreateNumberValue(task.Important ? 5 : 0);
            var checklist = task.Steps.Any(s => !s.Deleted) || TaskData.Text(remote, "kind") == "CHECKLIST";
            if (changed("notes")) wire[checklist ? "desc" : "content"] = TaskData.String(task.Notes ?? "");
            if (changed("repeat")) { wire["repeatFlag"] = TaskData.String(TaskData.RepeatRule(task)); if (task.Repeat != "カスタム") wire["repeatFrom"] = TaskData.String("2"); }
            WriteSchedule(wire, task, remote, changed);
            if (creating || task.Steps.Any(TaskData.IsStepDirty))
            {
                wire["items"] = MergeChecklist(task, remote.GetNamedArray("items", new JsonArray()));
                if (checklist && TaskData.Text(remote, "kind") != "CHECKLIST") { wire["kind"] = TaskData.String("CHECKLIST"); wire["desc"] = TaskData.String(locallyChanged("notes") ? task.Notes ?? "" : view.Notes ?? ""); }
            }
            if (creating) wire["kind"] = TaskData.String(checklist ? "CHECKLIST" : "TEXT");
            return wire;
        }

        private static void WriteSchedule(JsonObject wire, TaskItem task, JsonObject remote, Func<string, bool> changed)
        {
            if (changed("due"))
            {
                wire["dueDate"] = task.Due.HasValue ? TaskData.String(TaskData.WireDate(new DateTimeOffset(DateTime.SpecifyKind(task.Due.Value.Date, DateTimeKind.Unspecified)))) : JsonValue.CreateNullValue();
                // A TickTick date is a start/end pair. Do not leave an old start date
                // behind when the user schedules or clears a task in this client.
                wire["startDate"] = wire["dueDate"];
                if (task.Due.HasValue) { wire["isAllDay"] = JsonValue.CreateBooleanValue(true); wire["timeZone"] = TaskData.String(new Windows.Globalization.Calendar().GetTimeZone()); }
            }
            if (changed("reminder") || changed("due") && task.Reminder.HasValue)
            {
                var reminders = new JsonArray();
                if (task.Reminder.HasValue)
                {
                    // Reminder updates may leave startDate untouched. Always send its
                    // IANA time zone too, or TickTick can interpret the trigger as UTC.
                    wire["timeZone"] = TaskData.String(new Windows.Globalization.Calendar().GetTimeZone());
                    var start = changed("due") ? task.Due : TaskData.Date(TaskData.Text(remote, "startDate"));
                    if (!start.HasValue)
                    {
                        start = task.Due.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(task.Due.Value.Date, DateTimeKind.Unspecified)) : task.Reminder.Value;
                        wire["startDate"] = TaskData.String(TaskData.WireDate(start.Value));
                        wire["isAllDay"] = JsonValue.CreateBooleanValue(task.Due.HasValue);
                        wire["timeZone"] = TaskData.String(new Windows.Globalization.Calendar().GetTimeZone());
                    }
                    reminders.Add(TaskData.String("TRIGGER:" + System.Xml.XmlConvert.ToString(task.Reminder.Value - start.Value)));
                }
                wire["reminders"] = reminders;
            }
        }

        private static JsonArray MergeChecklist(TaskItem task, JsonArray remoteItems)
        {
            var items = remoteItems.Select(v => JsonObject.Parse(v.Stringify())).ToList();
            foreach (var step in task.Steps)
            {
                var existing = items.FirstOrDefault(v => TaskData.Text(v, "id") == step.RemoteId);
                if (step.Deleted) { if (existing != null) items.Remove(existing); continue; }
                if (!TaskData.IsStepDirty(step)) continue;
                if (existing == null)
                {
                    if (step.CreatePending) throw new InvalidOperationException(L.Get("UnknownStepCheck"));
                    if (step.RemoteId != null && step.SyncedFields != null) throw new InvalidOperationException(L.Get("DeletedStepEdited"));
                    if (step.RemoteId == null) step.RemoteId = NewId();
                    step.CreatePending = true;
                    existing = new JsonObject { { "id", TaskData.String(step.RemoteId) }, { "sortOrder", JsonValue.CreateNumberValue(items.Count) } }; items.Add(existing);
                }
                var stepBaseline = string.IsNullOrEmpty(step.SyncedFields) ? new JsonObject() : JsonObject.Parse(step.SyncedFields);
                if (!stepBaseline.ContainsKey("title") || stepBaseline["title"].GetString() != step.Title) existing["title"] = TaskData.String(step.Title ?? "");
                if (!stepBaseline.ContainsKey("completed") || stepBaseline["completed"].GetBoolean() != step.Completed) existing["status"] = JsonValue.CreateNumberValue(step.Completed ? 1 : 0);
            }
            var array = new JsonArray();
            foreach (var item in items) array.Add(item);
            return array;
        }

        internal static void ApplyRemote(TaskItem task, JsonObject remote, bool pulling)
        {
            TaskData.Apply(task, remote);
            var steps = new List<TaskStep>();
            foreach (var raw in remote.GetNamedArray("items", new JsonArray()))
            {
                var value = raw.GetObject(); var id = value.GetNamedString("id");
                var step = task.Steps.FirstOrDefault(s => s.RemoteId == id) ?? new TaskStep { RemoteId = id };
                if (!step.Deleted)
                {
                    step.Title = TaskData.Text(value, "title", ""); step.Completed = value.GetNamedNumber("status", 0) == 1;
                    step.SyncedFields = TaskData.StepFields(step).Stringify(); step.CreatePending = false;
                }
                else step.DeleteAcknowledged = true;
                steps.Add(step);
            }
            if (!pulling) foreach (var step in task.Steps.Where(s => s.Deleted && !steps.Contains(s))) { step.DeleteAcknowledged = true; steps.Add(step); }
            task.Steps = steps;
        }
    }
}
