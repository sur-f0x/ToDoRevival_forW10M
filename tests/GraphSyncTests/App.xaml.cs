using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using todoRevival;
using Windows.ApplicationModel.Activation;
using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace SyncVerification
{
    sealed partial class App : Application
    {
        private string results = "";
        public App()
        {
            InitializeComponent();
            UnhandledException += (s, e) =>
            {
                e.Handled = true;
                System.IO.File.WriteAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "results.txt"), "FAIL (UI event)\n" + results + e.Exception);
                Exit();
            };
        }
        protected override async void OnLaunched(LaunchActivatedEventArgs args)
        {
            Window.Current.Content = new TextBlock { Text = "Verifying TickTick integration…" }; Window.Current.Activate();
            var reportPath = System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "results.txt");
            System.IO.File.WriteAllText(reportPath, "RUNNING"); new TickTickClient().SignOut();
            try
            {
                await LocalizationTests.RunAsync(); results += "OK English/Japanese UI and legacy local values\n";
                await Test("create task and checklist without reading collections", async (server, client, state, sync) =>
                {
                    await sync(); for (var i = 0; i < 100; i++) server.Seed("other " + i);
                    var task = new TaskItem { Title = "created", ListId = state.Lists.Single(l => l.RemoteId == "default").Id, Notes = "note", Important = true, Steps = { new TaskStep { Title = "step", Completed = true } } };
                    state.Tasks.Add(task); var reads = server.CollectionReads; await Send(client, state);
                    Check(task.RemoteId != null && task.Steps.Single().RemoteId != null && !TaskData.IsDirty(task) && server.TaskPosts == 1 && server.CollectionReads == reads, "Create lost checklist or fetched unrelated tasks");
                    var remote = server.Tasks["default"][task.RemoteId]; Check(remote.GetNamedString("desc") == "note" && remote.GetNamedNumber("priority") == 5, "Create mapping failed");
                });
                await Test("minimal edits preserve unrelated remote metadata", async (server, client, state, sync) =>
                {
                    var remote = server.Seed("initial"); remote["priority"] = JsonValue.CreateNumberValue(3); remote["tags"] = new JsonArray { MockTickTick.S("keep") };
                    remote["repeatFlag"] = MockTickTick.S("RRULE:FREQ=DAILY;INTERVAL=2"); await sync();
                    var task = state.Tasks.Single(); task.Notes = "edited"; remote["title"] = MockTickTick.S("other device");
                    var reads = server.CollectionReads; await Send(client, state);
                    Check(task.Title == "other device" && remote.GetNamedNumber("priority") == 3 && remote.GetNamedArray("tags").Count == 1 && remote.GetNamedString("repeatFlag").EndsWith("2") && server.CollectionReads == reads, "Unmodified fields were overwritten");
                });
                await Test("checklist add edit delete merges other-device changes", async (server, client, state, sync) =>
                {
                    var remote = server.Seed("checklist"); remote["kind"] = MockTickTick.S("CHECKLIST");
                    remote.GetNamedArray("items").Add(JsonObject.Parse("{\"id\":\"old-step\",\"title\":\"old\",\"status\":0,\"timeZone\":\"Asia/Tokyo\"}"));
                    await sync(); var task = state.Tasks.Single(); var step = task.Steps.Single(); step.Title = "renamed";
                    remote.GetNamedArray("items")[0].GetObject()["status"] = JsonValue.CreateNumberValue(1); task.Steps.Add(new TaskStep { Title = "new" });
                    var reads = server.CollectionReads; await Send(client, state);
                    Check(step.Completed && task.Steps.Count == 2 && server.CollectionReads == reads, "Checklist merge failed");
                    step.Deleted = true; await Send(client, state); Check(remote.GetNamedArray("items").Count == 1 && !TaskData.IsDirty(task), "Step deletion failed");
                });
                await Test("completion, reopening and lost completion response", async (server, client, state, sync) =>
                {
                    server.Seed("finish"); await sync(); var task = state.Tasks.Single(); task.Completed = true; server.LoseCompletionResponse = true;
                    try { await Send(client, state); } catch (HttpRequestException) { }
                    await Send(client, state); Check(server.CompletionPatches == 1 && !TaskData.IsDirty(task), "Completion replayed");
                    task.Completed = false; await Send(client, state); Check(!task.Completed && server.Tasks["default"][task.RemoteId].GetNamedNumber("status") == 0, "Reopen failed");
                });
                await Test("lost creation response is never posted twice and can be linked explicitly", async (server, client, state, sync) =>
                {
                    await sync(); var task = new TaskItem { Title = "recover", ListId = state.Lists.Single(l => l.RemoteId == "default").Id }; state.Tasks.Add(task); server.LoseTaskCreateResponse = true;
                    try { await Send(client, state); } catch (HttpRequestException) { }
                    Check(task.CreatePending && task.RemoteId == null, "Unknown create was not recorded");
                    for (var i = 0; i < 3; i++) await new TickTickSync(client, () => Task.CompletedTask, CancellationToken.None).SendChangesAsync(state, _ => { });
                    Check(server.TaskPosts == 1, "Manual sending duplicated the task");
                    await new TickTickSync(client, () => Task.CompletedTask, CancellationToken.None).RunAsync(state, _ => { });
                    var remote = server.Tasks["default"].Values.Single();
                    await new TickTickSync(client, () => Task.CompletedTask, CancellationToken.None).LinkCreatedTaskAsync(state, task, remote.GetNamedString("id"));
                    await Send(client, state);
                    Check(server.TaskPosts == 1 && state.Tasks.Count == 1 && !TaskData.IsDirty(task), "Recovery duplicated or lost the task");
                });
                await Test("empty create acknowledgement retains unknown state without replay", async (server, client, state, sync) =>
                {
                    await sync(); var task = new TaskItem { Title = "empty response", ListId = state.Lists.Single(l => l.RemoteId == "default").Id }; state.Tasks.Add(task); server.EmptyCreateResponse = true;
                    await new TickTickSync(client, () => Task.CompletedTask, CancellationToken.None).SendChangesAsync(state, _ => { });
                    await new TickTickSync(client, () => Task.CompletedTask, CancellationToken.None).SendChangesAsync(state, _ => { });
                    Check(task.CreatePending && server.TaskPosts == 1 && server.Tasks["default"].Count == 1, "Empty acknowledgement caused another POST");
                    await new TickTickSync(client, () => Task.CompletedTask, CancellationToken.None).LinkCreatedTaskAsync(state, task, server.Tasks["default"].Values.Single().GetNamedString("id"));
                    task.Notes = "updated"; server.EmptyUpdateResponse = true; await Send(client, state);
                    Check(!TaskData.IsDirty(task) && server.TaskPosts == 1, "Empty update acknowledgement caused creation");
                });
                await Test("default Tasks resolves Inbox without creating a project and preserves the old project", async (server, client, state, sync) =>
                {
                    server.InboxProjectId = "inbox-real"; server.AddProject(server.InboxProjectId, "Inbox");
                    var inboxTask = server.Seed("Inbox discovery", server.InboxProjectId); inboxTask["startDate"] = MockTickTick.S(TaskData.WireDate(DateTimeOffset.Now));
                    var oldRemote = server.Seed("Old project task");
                    var oldList = state.Lists.Single(l => l.Id == "tasks"); oldList.RemoteId = "default"; oldList.Title = "Todo Revival"; oldList.SyncedTitle = oldList.Title;
                    var existing = new TaskItem { ListId = oldList.Id, RemoteId = oldRemote.GetNamedString("id"), RemoteListId = "default" }; TaskData.Apply(existing, oldRemote); state.Tasks.Add(existing);
                    var added = new TaskItem { Title = "New Inbox task" }; state.Tasks.Add(added);
                    await sync();
                    Check(server.ProjectPosts == 0 && oldList.RemoteId == server.InboxProjectId && added.RemoteListId == server.InboxProjectId && existing.RemoteListId == "default" && existing.ListId != "tasks" && server.Tasks["default"].Count == 1, "Inbox migration created a project or moved existing data");
                    var reads = server.CollectionReads; await Send(client, state);
                    Check(server.TaskPosts == 1 && server.CollectionReads == reads, "Clean Inbox task was recreated");
                });
                await Test("unknown Inbox blocks creation instead of creating Todo Revival", async (server, client, state, sync) =>
                {
                    state.Tasks.Add(new TaskItem { Title = "Wait for Inbox" });
                    await new TickTickSync(client, () => Task.CompletedTask, CancellationToken.None).SendChangesAsync(state, _ => { });
                    Check(server.ProjectPosts == 0 && server.TaskPosts == 0 && state.Tasks.Single().RemoteId == null, "Unknown Inbox created a project");
                });
                await Test("lost and rejected edits keep pending local content", async (server, client, state, sync) =>
                {
                    server.Seed("original"); await sync(); var task = state.Tasks.Single(); task.Title = "changed"; server.LoseUpdateResponse = true;
                    try { await Send(client, state); } catch (HttpRequestException) { }
                    await Send(client, state); Check(task.Title == "changed" && !TaskData.IsDirty(task), "Lost edit recovery failed");
                    task.Notes = "retained"; task.Steps.Add(new TaskStep { Title = "retry step" }); server.RejectUpdate = true;
                    var status = await new TickTickSync(client, () => Task.CompletedTask, CancellationToken.None).SendChangesAsync(state, _ => { });
                    Check(!status.StartsWith(L.Get("Synced")) && TaskData.IsDirty(task) && task.Notes == "retained", "Rejection lost content"); await Send(client, state);
                });
                await Test("native move preserves ID and metadata after lost response", async (server, client, state, sync) =>
                {
                    var remote = server.Seed("move"); remote["attachments"] = new JsonArray { MockTickTick.S("preserve") }; remote["repeatFlag"] = MockTickTick.S("RRULE:FREQ=DAILY;INTERVAL=2");
                    await sync(); var task = state.Tasks.Single(); var id = task.RemoteId; var list = new TaskList { Title = "Destination" }; state.Lists.Add(list); task.ListId = list.Id;
                    var reads = server.CollectionReads; server.LoseMoveResponse = true;
                    try { await Send(client, state); } catch (HttpRequestException) { }
                    await Send(client, state);
                    Check(task.RemoteId == id && server.Moves == 1 && server.TaskPosts == 0 && task.RemoteListId == list.RemoteId && remote.GetNamedArray("attachments").Count == 1 && server.CollectionReads == reads, "Move was not targeted or lost metadata");
                });
                await Test("task deletion is targeted and acknowledged once", async (server, client, state, sync) =>
                {
                    server.Seed("delete"); await sync(); var task = state.Tasks.Single(); task.Deleted = true; var before = server.Requests; var reads = server.CollectionReads;
                    await Send(client, state); Check(server.Requests - before == 1 && task.DeleteAcknowledged && server.CollectionReads == reads, "Delete was not targeted");
                    before = server.Requests; await Send(client, state); Check(server.Requests == before, "Delete repeated");
                });
                await Test("project names, emoji, deletion and unknown creation", async (server, client, state, sync) =>
                {
                    var list = new TaskList { Title = "Project" }; state.Lists.Add(list); await Send(client, state); ListPresentation.SetTitle(list, "🎅 Holiday"); var reads = server.CollectionReads;
                    await Send(client, state); Check(server.Projects[list.RemoteId].GetNamedString("name") == "🎅 Holiday" && server.CollectionReads == reads, "Rename used wrong API");
                    list.Deleted = true; server.FailDelete = true; try { await Send(client, state); } catch (ServiceException error) when (error.Status == 503) { }
                    Check(!list.DeleteAcknowledged, "Failed delete was acknowledged"); await Send(client, state); Check(list.DeleteAcknowledged, "Delete retry failed");
                    var uncertain = new TaskList { Title = "Unknown" }; state.Lists.Add(uncertain); server.LoseProjectCreateResponse = true;
                    try { await Send(client, state); } catch (HttpRequestException) { }
                    var count = server.ProjectPosts; await new TickTickSync(client, () => Task.CompletedTask, CancellationToken.None).SendChangesAsync(state, _ => { });
                    Check(uncertain.CreatePending && server.ProjectPosts == count, "Unknown project creation was repeated");
                });
                await Test("completed history is split at the 200-item API limit", async (server, client, state, sync) =>
                {
                    for (var i = 0; i < 205; i++) { var item = server.Seed("completed " + i); item["status"] = JsonValue.CreateNumberValue(2); item["completedTime"] = MockTickTick.S(TaskData.WireDate(DateTimeOffset.Now.AddDays(-i))); }
                    await sync(); Check(state.Tasks.Count == 205 && state.Tasks.All(t => t.Completed), "Completed history was truncated");
                });
                await Test("dates, relative reminders, recurrence and local views", async (server, client, state, sync) =>
                {
                    var remote = server.Seed("dated"); await sync(); var task = state.Tasks.Single(); task.Due = new DateTimeOffset(DateTime.Today.AddDays(1)); task.Reminder = new DateTimeOffset(DateTime.Today.AddHours(9)); task.Repeat = "毎週";
                    await Send(client, state); Check(task.Due.Value.Date == DateTime.Today.AddDays(1) && task.Reminder == new DateTimeOffset(DateTime.Today.AddHours(9)) && task.Repeat == "毎週", "Date/reminder conversion failed");
                    var before = server.Requests; TaskData.SetMyDay(task, false); await Send(client, state); Check(!TaskData.IsOnMyDay(task) && server.Requests > before && !remote.ContainsKey("startDate") || !TaskData.IsOnMyDay(task) && server.Requests > before && remote["startDate"].ValueType == JsonValueType.Null, "Removing Today did not synchronize the date");
                    remote.Remove("createdTime"); var imported = new TaskItem { Created = DateTimeOffset.MinValue }; TaskData.Apply(imported, remote); Check(imported.Created == DateTimeOffset.MinValue, "Unknown creation date was fabricated");
                });
                await Test("token destination and expired-token handling", async (server, client, state, sync) =>
                {
                    var rejected = false; try { await client.SendAsync("GET", "https://example.invalid/open/v1/project", null, CancellationToken.None); } catch (InvalidOperationException) { rejected = true; }
                    Check(rejected, "Bearer destination not checked"); server.Unauthorized = true;
                    try { await client.SendAsync("GET", "project", null, CancellationToken.None); throw new Exception("401 was accepted"); } catch (ServiceException error) when (error.Status == 401) { }
                    await Task.CompletedTask;
                });
                await Test("Today follows task dates instead of creation, reminders or local flags", async (server, client, state, sync) =>
                {
                    var task = new TaskItem { Created = DateTimeOffset.Now, Reminder = DateTimeOffset.Now, MyDay = DateTime.Today.ToString("yyyy-MM-dd") };
                    Check(!TaskData.IsOnMyDay(task), "Undated task appeared because it was created or reminded today");
                    task.Due = DateTime.Today; task.MyDayExcluded = task.MyDay;
                    Check(TaskData.IsOnMyDay(task), "Old My Day exclusion hid a dated task");
                    task.Due = DateTime.Today.AddDays(-1); Check(TaskData.IsOnMyDay(task), "Overdue task disappeared");
                    task.Completed = true; Check(!TaskData.IsOnMyDay(task), "Old completed task appeared today");
                    var remote = server.Seed("ongoing"); remote["startDate"] = MockTickTick.S(TaskData.WireDate(DateTimeOffset.Now.AddDays(-1)));
                    remote["dueDate"] = MockTickTick.S(TaskData.WireDate(DateTimeOffset.Now.AddDays(1)));
                    TaskData.Apply(task, remote); Check(TaskData.IsOnMyDay(task), "Ongoing date range missing");
                    remote["startDate"] = MockTickTick.S(TaskData.WireDate(DateTimeOffset.Now.AddDays(1)));
                    TaskData.Apply(task, remote); Check(!TaskData.IsOnMyDay(task), "Future task appeared today");
                    await sync(); task = state.Tasks.Single(); var reads = server.CollectionReads;
                    TaskData.SetMyDay(task, true); await Send(client, state);
                    Check(TaskData.IsOnMyDay(task) && TaskData.Date(TaskData.Text(remote, "startDate")).Value.Date == DateTime.Today && server.CollectionReads == reads, "Add to Today did not update TickTick date individually");
                    TaskData.SetMyDay(task, false); await Send(client, state);
                    Check(!TaskData.IsOnMyDay(task) && TaskData.Date(TaskData.Text(remote, "startDate")) == null && server.CollectionReads == reads, "Remove Today left its start date behind");
                    remote["startDate"] = MockTickTick.S(TaskData.WireDate(DateTimeOffset.Now));
                    await sync(); Check(TaskData.IsOnMyDay(task), "Start-only task missing");
                    TaskData.SetMyDay(task, false); await Send(client, state);
                    Check(!TaskData.IsOnMyDay(task) && TaskData.Date(TaskData.Text(remote, "startDate")) == null, "Start-only task date was not cleared");
                });
                await Test("Inbox omitted from project collection is discovered, edited and completed", async (server, client, state, sync) =>
                {
                    server.InboxProjectId = "inbox-real-id"; server.AddProject(server.InboxProjectId, "Inbox");
                    var remote = server.Seed("Inbox today", server.InboxProjectId);
                    remote["startDate"] = MockTickTick.S(TaskData.WireDate(DateTimeOffset.Now));
                    remote["dueDate"] = remote["startDate"];
                    var undated = server.Seed("Undated inbox", server.InboxProjectId);
                    await sync(); var task = state.Tasks.Single(t => t.RemoteId == remote.GetNamedString("id"));
                    var list = state.Lists.Single(l => l.WellknownListName == "inbox");
                    Check(TaskData.IsOnMyDay(task) && !ListPresentation.CanEdit(list) && state.Tasks.Count == 2, "Inbox discovery lost tasks or allowed deletion of Inbox");
                    var reads = server.CollectionReads; task.Notes = "Inbox edit"; await Send(client, state);
                    task.Completed = true; await Send(client, state);
                    Check(remote.GetNamedString("content") == "Inbox edit" && remote.GetNamedNumber("status") == 2 && server.CollectionReads == reads, "Inbox updates did not use real project ID individually");
                    await sync(); Check(state.Tasks.Count == 2 && state.Lists.Contains(list), "Empty dated Inbox lost its cached identity");
                });
                await Test("UWP automatic edits, date dialog, move, sound and menus", async (server, client, state, sync) => { server.Seed("UI sync"); server.InboxProjectId = "ui-inbox"; server.AddProject(server.InboxProjectId, "Inbox"); var inbox = server.Seed("Inbox discovery", server.InboxProjectId); inbox["startDate"] = MockTickTick.S(TaskData.WireDate(DateTimeOffset.Now)); await UiRegressionTests.RunAsync(client, server); });
                results = "PASS\n" + results;
            }
            catch (Exception error) { results = "FAIL\n" + results + error; }
            System.IO.File.WriteAllText(reportPath, results); Exit();
        }
        private static void Check(bool passed, string message) { if (!passed) throw new Exception(message); }
        private static async Task Send(TickTickClient client, LocalState state)
        { var result = await new TickTickSync(client, () => Task.CompletedTask, CancellationToken.None).SendChangesAsync(state, _ => { }); Check(result.StartsWith(L.Get("Synced")), result); }
        private async Task Test(string name, Func<MockTickTick, TickTickClient, LocalState, Func<Task>, Task> body)
        {
            var server = new MockTickTick(); var client = new TickTickClient(server);
            try
            {
                await client.ConnectAsync("fake-token", CancellationToken.None); var state = LocalStore.CreateState(); var store = new LocalStore("test-" + Guid.NewGuid().ToString("N") + ".json");
                Func<Task> sync = async () => { var status = await new TickTickSync(client, () => store.SaveAsync(state), CancellationToken.None).RunAsync(state, _ => { }); Check(status.StartsWith(L.Get("Synced")), status); };
                System.IO.File.WriteAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "results.txt"), "RUNNING: " + name + "\n" + results);
                await body(server, client, state, sync); await store.SaveAsync(state);
                Check((await store.LoadAsync()).Tasks.Select(t => t.RemoteId).SequenceEqual(state.Tasks.Select(t => t.RemoteId)), "Persisted mappings changed"); results += "OK " + name + "\n";
            }
            finally { client.SignOut(); }
        }
    }
}
