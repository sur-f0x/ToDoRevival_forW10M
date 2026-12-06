using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace todoRevival
{
    internal sealed class TickTickSync
    {
        private readonly TickTickClient client;
        private readonly Func<Task> save;
        private readonly CancellationToken cancellation;
        private readonly List<string> errors = new List<string>();
        public TickTickSync(TickTickClient client, Func<Task> save, CancellationToken cancellation)
        {
            this.client = client;
            this.save = save;
            this.cancellation = cancellation;
        }
        private static string ProjectPath(string id) { return "project/" + Uri.EscapeDataString(id); }
        private static string TaskPath(string project, string id) { return ProjectPath(project) + "/task/" + Uri.EscapeDataString(id); }
        private string Status { get { return errors.Count == 0 ? L.Format("SyncedAt", DateTime.Now.ToString("t", L.Culture)) : string.Join("\n", errors.Take(6)); } }
        private async Task TryAsync(string name, Func<Task> action)
        {
            cancellation.ThrowIfCancellationRequested();
            try { await action(); }
            catch (OperationCanceledException) { throw; }
            catch (HttpRequestException) { throw; }
            catch (ServiceException error) when (error.Status == 401 || error.Status == 429 || error.Status >= 500) { throw; }
            catch (Exception error) { errors.Add(name + ": " + error.Message); }
        }

        public async Task<string> UploadNewTaskAsync(LocalState state, TaskItem task)
        {
            PrepareInbox(state);
            await SendTaskAsync(state, task);
            await save();
            return Status;
        }

        public async Task<string> SendChangesAsync(LocalState state, Action<string> progress)
        {
            PrepareInbox(state);
            await SendListsAsync(state, progress);
            foreach (var task in state.Tasks.Where(t => TaskData.HasPendingChanges(t, state)).ToList())
            {
                progress(L.Format("SendingItem", task.Title));
                await TryAsync(task.Title, () => SendTaskAsync(state, task));
            }
            await save();
            return Status;
        }

        public async Task<string> RunAsync(LocalState state, Action<string> progress, bool verifyCompleted = false)
        {
            PrepareInbox(state);
            progress(L.Get("FetchingLists"));
            var projects = await client.ArrayAsync("GET", "project", null, cancellation);
            MergeProjects(state, projects);
            await DiscoverInboxAsync(state);
            var knownProjects = RemoveMissingProjects(state, projects);
            var snapshot = await ReadTasksAsync(state, knownProjects, progress, verifyCompleted);
            MergeTasks(state, snapshot.Tasks);
            await RefreshMissingTasksAsync(state, snapshot.Tasks, verifyCompleted);
            // Advance checkpoints only after the corresponding snapshots are applied.
            foreach (var checkpoint in snapshot.CompletedCheckpoints) checkpoint.Key.CompletedCheckpoint = checkpoint.Value;
            await save();
            await SendChangesAsync(state, progress);
            return Status;
        }

        private sealed class RemoteSnapshot
        {
            internal readonly Dictionary<string, JsonObject> Tasks = new Dictionary<string, JsonObject>();
            internal readonly Dictionary<TaskList, DateTimeOffset> CompletedCheckpoints = new Dictionary<TaskList, DateTimeOffset>();
        }

        private static void MergeProjects(LocalState state, JsonArray projects)
        {
            foreach (var item in projects)
            {
                var remote = item.GetObject(); var id = remote.GetNamedString("id");
                var list = state.Lists.FirstOrDefault(l => l.RemoteId == id);
                if (list == null) { list = new TaskList { RemoteId = id }; state.Lists.Add(list); }
                if (list.Deleted) continue;
                var name = TaskData.Text(remote, "name", "");
                if (list.SyncedTitle == null || list.SyncedTitle == list.Title) list.Title = name;
                list.SyncedTitle = name;
                var permission = TaskData.Text(remote, "permission", "write");
                list.RemoteReadOnly = permission == "read" || permission == "comment" || remote.GetNamedBoolean("closed", false);
            }
        }

        private async Task DiscoverInboxAsync(LocalState state)
        {
            // The project collection omits Inbox. The documented inbox alias on
            // undone resolves its real project ID without guessing an account ID.
            var inboxTasks = await client.ArrayAsync("POST", "task/undone", new JsonObject {
                { "projectIds", new JsonArray { TaskData.String("inbox") } },
                { "startDate", TaskData.String(TaskData.WireDate(new DateTimeOffset(DateTime.Today.AddDays(-7)))) },
                { "endDate", TaskData.String(TaskData.WireDate(new DateTimeOffset(DateTime.Today.AddDays(7)).AddSeconds(-1))) }
            }, cancellation);
            foreach (var projectId in inboxTasks.Select(t => t.GetObject().GetNamedString("projectId")).Distinct())
            {
                PrepareInbox(state, projectId);
            }
        }

        private HashSet<string> RemoveMissingProjects(LocalState state, JsonArray projects)
        {
            var knownProjects = new HashSet<string>(projects.Select(p => p.GetObject().GetNamedString("id")));
            foreach (var inbox in state.Lists.Where(l => l.WellknownListName == "inbox" && l.RemoteId != null)) knownProjects.Add(inbox.RemoteId);
            // A missing project is not recreated. Preserve any unsent work for explicit recovery.
            foreach (var list in state.Lists.Where(l => l.RemoteId != null && !knownProjects.Contains(l.RemoteId)).ToList())
            {
                if (list.Deleted && list.DeleteAcknowledged || !TaskData.IsListDirty(list) && !state.Tasks.Any(t => t.ListId == list.Id && TaskData.IsDirty(t)))
                {
                    state.Tasks.RemoveAll(t => t.ListId == list.Id);
                    if (list.Id == "tasks")
                    {
                        list.RemoteId = null;
                        list.SyncedTitle = null;
                    }
                    else state.Lists.Remove(list);
                }
                else errors.Add(list.Title + L.Get("DeletedListPending"));
            }
            return knownProjects;
        }

        private async Task<RemoteSnapshot> ReadTasksAsync(LocalState state, HashSet<string> knownProjects, Action<string> progress, bool verifyCompleted)
        {
            var snapshot = new RemoteSnapshot();
            var all = snapshot.Tasks;
            var completedCheckpoints = snapshot.CompletedCheckpoints;
            foreach (var list in state.Lists.Where(l => !l.Deleted && l.RemoteId != null && knownProjects.Contains(l.RemoteId)).ToList())
            {
                progress(L.Format("SyncingList", L.ListName(list)));
                await TryAsync(list.Title, async () =>
                {
                    JsonArray tasks;
                    if (list.WellknownListName == "inbox")
                    {
                        tasks = await client.ArrayAsync("POST", "task/filter", new JsonObject {
                            { "projectIds", new JsonArray { TaskData.String(list.RemoteId) } }, { "status", new JsonArray { JsonValue.CreateNumberValue(0) } }
                        }, cancellation);
                        if (tasks.Count >= 200) throw new InvalidOperationException(L.Get("InboxLimit"));
                    }
                    else
                    {
                        var projectData = await client.ObjectAsync("GET", ProjectPath(list.RemoteId) + "/data", null, cancellation);
                        tasks = projectData.GetNamedArray("tasks", new JsonArray());
                    }
                    foreach (var raw in tasks) { var task = raw.GetObject(); all[task.GetNamedString("id")] = task; }
                    var end = DateTimeOffset.UtcNow.AddMinutes(1);
                    var start = verifyCompleted ? DateTimeOffset.FromUnixTimeSeconds(0) : list.CompletedCheckpoint?.AddDays(-1) ?? DateTimeOffset.FromUnixTimeSeconds(0);
                    foreach (var task in await CompletedAsync(list.RemoteId, start, end)) all[task.GetNamedString("id")] = task;
                    completedCheckpoints[list] = end;
                });
            }
            return snapshot;
        }

        private static void MergeTasks(LocalState state, Dictionary<string, JsonObject> all)
        {
            foreach (var remote in all.Values)
            {
                var id = remote.GetNamedString("id"); var projectId = remote.GetNamedString("projectId");
                var list = state.Lists.FirstOrDefault(l => !l.Deleted && l.RemoteId == projectId);
                if (list == null) continue;
                var local = state.Tasks.FirstOrDefault(t => t.RemoteId == id || t.RemoteId == null && t.CreateRequestId == id);
                if (local == null)
                {
                    local = new TaskItem { RemoteId = id, RemoteListId = projectId, ListId = list.Id, Created = DateTimeOffset.MinValue };
                    state.Tasks.Add(local); TickTickTaskMapper.ApplyRemote(local, remote, true); continue;
                }
                if (local.Deleted) continue;
                if (local.RemoteId == null) { local.RemoteId = id; local.RemoteListId = projectId; local.CreatePending = false; }
                var previousList = state.Lists.FirstOrDefault(l => l.Id == local.ListId);
                if (local.RemoteListId != projectId && previousList?.RemoteId == local.RemoteListId)
                { local.ListId = list.Id; local.RemoteListId = projectId; }
                if (!TaskData.IsDirty(local)) TickTickTaskMapper.ApplyRemote(local, remote, true);
            }
        }

        private async Task RefreshMissingTasksAsync(LocalState state, Dictionary<string, JsonObject> all, bool verifyCompleted)
        {
            foreach (var task in state.Tasks.Where(t => !t.Deleted && (!t.Completed || verifyCompleted) && t.RemoteId != null && !all.ContainsKey(t.RemoteId) && !TaskData.HasPendingChanges(t, state)).ToList())
            {
                await TryAsync(task.Title, async () =>
                {
                    try { TickTickTaskMapper.ApplyRemote(task, await client.ObjectAsync("GET", TaskPath(task.RemoteListId, task.RemoteId), null, cancellation), true); }
                    catch (ServiceException error) when (error.Status == 404) { state.Tasks.Remove(task); }
                });
            }
        }

        private async Task<List<JsonObject>> CompletedAsync(string projectId, DateTimeOffset start, DateTimeOffset end)
        {
            var values = await client.ArrayAsync("POST", "task/completed", new JsonObject {
                { "projectIds", new JsonArray { TaskData.String(projectId) } },
                { "startDate", TaskData.String(TaskData.WireDate(start)) }, { "endDate", TaskData.String(TaskData.WireDate(end)) }
            }, cancellation);
            if (values.Count < 200) return values.Select(v => v.GetObject()).ToList();
            if (end - start < TimeSpan.FromSeconds(2)) throw new InvalidOperationException(L.Get("TickTickCompletedLimit"));
            var middle = start + TimeSpan.FromTicks((end - start).Ticks / 2);
            var result = await CompletedAsync(projectId, start, middle);
            result.AddRange(await CompletedAsync(projectId, middle, end));
            return result.GroupBy(t => t.GetNamedString("id")).Select(g => g.First()).ToList();
        }

        private async Task EnsureProjectAsync(TaskList list)
        {
            if (list.Deleted || list.RemoteReadOnly) throw new InvalidOperationException(L.Get("TickTickReadOnly"));
            if (list.RemoteId != null) return;
            if (list.Id == "tasks") throw new InvalidOperationException(L.Get("InboxNotResolved"));
            if (list.CreatePending) throw new InvalidOperationException(L.Get("UnknownCreateManual"));
            list.CreatePending = true; await save();
            try
            {
                var name = list.Title;
                var remote = await client.ObjectAsync("POST", "project", new JsonObject { { "name", TaskData.String(name) }, { "kind", TaskData.String("TASK") }, { "viewMode", TaskData.String("list") } }, cancellation);
                list.RemoteId = remote.GetNamedString("id"); list.Title = TaskData.Text(remote, "name", name);
                list.SyncedTitle = list.Title; list.CreatePending = false; await save();
            }
            catch (ServiceException error) when (error.DefinitelyRejected) { list.CreatePending = false; await save(); throw; }
        }

        internal static void PrepareInbox(LocalState state, string projectId = null)
        {
            var target = state.Lists.First(l => l.Id == "tasks");
            // Older builds mapped Tasks to an automatically created project.
            // Keep that project and its existing/uncertain tasks as a regular list.
            if (target.WellknownListName != "inbox" && (target.RemoteId != null || target.CreatePending))
            {
                var previous = state.Lists.FirstOrDefault(l => l != target && target.RemoteId != null && l.RemoteId == target.RemoteId);
                if (previous == null)
                {
                    previous = new TaskList { Title = target.Title, RemoteId = target.RemoteId, SyncedTitle = target.SyncedTitle,
                        CreatePending = target.CreatePending, Color = target.Color, Picture = target.Picture, HasCustomColor = target.HasCustomColor };
                    state.Lists.Add(previous);
                }
                foreach (var task in state.Tasks.Where(t => t.ListId == target.Id && (t.RemoteId != null || t.CreatePending))) task.ListId = previous.Id;
                target.RemoteId = null; target.SyncedTitle = null; target.CreatePending = false;
            }
            projectId = projectId ?? state.Lists.FirstOrDefault(l => l.WellknownListName == "inbox" && l.RemoteId != null)?.RemoteId;
            if (projectId == null) return;
            foreach (var other in state.Lists.Where(l => l != target && l.RemoteId == projectId).ToList())
            {
                foreach (var task in state.Tasks.Where(t => t.ListId == other.Id)) task.ListId = target.Id;
                state.Lists.Remove(other);
            }
            target.RemoteId = projectId; target.WellknownListName = "inbox";
            target.Title = L.Get("Tasks"); target.SyncedTitle = target.Title; target.CreatePending = false;
        }

        public async Task LinkCreatedTaskAsync(LocalState state, TaskItem task, string remoteId)
        {
            if (!task.CreatePending || task.RemoteId != null || string.IsNullOrEmpty(task.RemoteListId)) return;
            var remote = await client.ObjectAsync("GET", TaskPath(task.RemoteListId, remoteId), null, cancellation);
            if (TaskData.Text(remote, "id") != remoteId || TaskData.Text(remote, "projectId") != task.RemoteListId)
                throw new InvalidOperationException(L.Get("TickTickUpdateNotConfirmed"));
            // Linking is explicit: use the selected server object as the baseline,
            // while retaining edits made locally after the original request.
            var view = new TaskItem(); TaskData.Apply(view, remote);
            var imported = state.Tasks.FirstOrDefault(t => t != task && t.RemoteId == remoteId);
            if (imported != null && TaskData.IsDirty(imported)) throw new InvalidOperationException(L.Get("RecoveryPendingEdits"));
            foreach (var step in task.Steps)
            {
                var matches = remote.GetNamedArray("items", new JsonArray()).Select(v => v.GetObject())
                    .Where(v => TaskData.Text(v, "title") == step.Title).ToList();
                if (matches.Count != 1 || task.Steps.Count(s => s.Title == step.Title) != 1)
                    throw new InvalidOperationException(L.Get("UnknownStepCheck"));
            }
            foreach (var step in task.Steps)
            {
                var match = remote.GetNamedArray("items", new JsonArray()).Select(v => v.GetObject()).Single(v => TaskData.Text(v, "title") == step.Title);
                step.RemoteId = TaskData.Text(match, "id"); step.CreatePending = false;
                step.SyncedFields = TaskData.StepFields(new TaskStep { Title = TaskData.Text(match, "title"), Completed = match.GetNamedNumber("status", 0) == 1 }).Stringify();
            }
            if (imported != null)
            {
                state.Tasks.Remove(imported);
            }
            task.RemoteId = remoteId; task.CreateRequestId = null; task.CreatePending = false;
            task.SyncedFields = view.SyncedFields; task.CloudData = remote.Stringify();
            await save();
        }

        private async Task SendListsAsync(LocalState state, Action<string> progress)
        {
            foreach (var list in state.Lists.Where(TaskData.IsListDirty).ToList())
                await TryAsync(list.Title, async () =>
                {
                    progress(L.Format("SendingItem", L.ListName(list)));
                    if (list.Deleted)
                    {
                        if (list.CreatePending) throw new InvalidOperationException(L.Get("UnknownCreateManual"));
                        if (list.RemoteId != null) await client.SendAsync("DELETE", ProjectPath(list.RemoteId), null, cancellation);
                        state.Tasks.RemoveAll(t => t.ListId == list.Id); list.DeleteAcknowledged = true;
                        if (list.RemoteId == null) state.Lists.Remove(list);
                    }
                    else if (list.RemoteId == null) await EnsureProjectAsync(list);
                    else
                    {
                        var remote = await client.ObjectAsync("GET", ProjectPath(list.RemoteId), null, cancellation);
                        if (TaskData.Text(remote, "name") != list.Title)
                            await client.SendAsync("POST", ProjectPath(list.RemoteId), new JsonObject { { "name", TaskData.String(list.Title) } }, cancellation);
                        list.SyncedTitle = list.Title;
                    }
                    await save();
                });
        }

        private async Task SendTaskAsync(LocalState state, TaskItem task)
        {
            if (task.Deleted)
            {
                await DeleteTaskAsync(state, task);
                return;
            }
            var list = state.Lists.First(l => l.Id == task.ListId && !l.Deleted);
            await EnsureProjectAsync(list);
            var remote = task.RemoteId == null
                ? await CreateTaskAsync(task, list)
                : await GetOrNullAsync(task.RemoteListId, task.RemoteId);
            if (task.RemoteListId != list.RemoteId)
                remote = await MoveTaskAsync(task, list.RemoteId, remote);
            await UpdateTaskAsync(task, remote);
        }
        private async Task DeleteTaskAsync(LocalState state, TaskItem task)
        {
            if (task.RemoteId == null && task.CreatePending && task.CreateRequestId == null)
                throw new InvalidOperationException(L.Get("UnknownCreateManual"));
            if (task.RemoteId == null && task.CreatePending && task.CreateRequestId != null)
            {
                var recovered = await GetOrNullAsync(task.RemoteListId, task.CreateRequestId);
                if (recovered != null) task.RemoteId = task.CreateRequestId;
                else throw new InvalidOperationException(L.Get("UnknownCreateManual"));
            }
            if (task.RemoteId != null)
            {
                if (task.MoveSourceId != null)
                {
                    var destination = state.Lists.FirstOrDefault(l => l.Id == task.ListId)?.RemoteId;
                    if (destination != null && destination != task.RemoteListId)
                        await client.SendAsync("DELETE", TaskPath(destination, task.RemoteId), null, cancellation);
                }
                await client.SendAsync("DELETE", TaskPath(task.RemoteListId, task.RemoteId), null, cancellation);
            }
            task.MoveSourceId = null;
            task.MoveSourceListId = null;
            task.DeleteAcknowledged = true;
            task.CreatePending = false;
            await save();
        }

        private async Task<JsonObject> CreateTaskAsync(TaskItem task, TaskList list)
        {
            JsonObject remote;
            if (task.CreatePending) throw new InvalidOperationException(L.Get("UnknownCreateManual"));
            task.RemoteListId = list.RemoteId;
            var payload = TickTickTaskMapper.CreatePayload(task, new JsonObject(), list.RemoteId, true);
            // Create assigns IDs on the server. Never assume a client ID is an
            // idempotency key, and never replay an unacknowledged POST.
            foreach (var item in payload.GetNamedArray("items", new JsonArray())) item.GetObject().Remove("id");
            task.CreatePending = true;
            await save();
            try
            {
                remote = await client.ObjectAsync("POST", "task", payload, cancellation);
            }
            catch (ServiceException error) when (error.DefinitelyRejected)
            {
                task.CreatePending = false;
                foreach (var step in task.Steps) step.CreatePending = false;
                await save();
                throw;
            }
            var assignedId = TaskData.Text(remote, "id");
            var assignedProject = TaskData.Text(remote, "projectId");
            if (string.IsNullOrEmpty(assignedId) || assignedProject != list.RemoteId)
                throw new InvalidOperationException(L.Get("TickTickUpdateNotConfirmed"));
            task.RemoteId = assignedId;
            task.CreateRequestId = null;
            task.CreatePending = false;
            await save();
            var desiredCompleted = task.Completed;
            TickTickTaskMapper.ApplyRemote(task, remote, false);
            task.Completed = desiredCompleted;
            await save();
            return remote;
        }

        private async Task<JsonObject> MoveTaskAsync(TaskItem task, string destinationProjectId, JsonObject remote)
        {
            var moved = await GetOrNullAsync(destinationProjectId, task.RemoteId);
            if (moved == null)
            {
                if (remote == null) throw new InvalidOperationException(L.Get("DeletedTaskEdited"));
                task.MoveSourceId = task.RemoteId;
                task.MoveSourceListId = task.RemoteListId;
                await save();
                await client.SendAsync("POST", "task/move", new JsonArray { new JsonObject {
                    { "fromProjectId", TaskData.String(task.RemoteListId) }, { "toProjectId", TaskData.String(destinationProjectId) }, { "taskId", TaskData.String(task.RemoteId) }
                } }, cancellation);
                moved = await client.ObjectAsync("GET", TaskPath(destinationProjectId, task.RemoteId), null, cancellation);
            }
            task.RemoteListId = destinationProjectId;
            task.MoveSourceId = null;
            task.MoveSourceListId = null;
            await save();
            return moved;
        }

        private async Task UpdateTaskAsync(TaskItem task, JsonObject remote)
        {
            if (remote == null) throw new InvalidOperationException(L.Get("DeletedTaskEdited"));
            var update = TickTickTaskMapper.CreatePayload(task, remote, task.RemoteListId, false);
            var completion = task.Completed;
            if (update.Count > 2)
            {
                await save();
                try
                {
                    await client.ObjectAsync("POST", "task/" + Uri.EscapeDataString(task.RemoteId), update, cancellation);
                }
                catch (ServiceException error) when (error.DefinitelyRejected)
                {
                    foreach (var step in task.Steps.Where(s => s.SyncedFields == null)) step.CreatePending = false;
                    await save(); throw;
                }
                remote = await client.ObjectAsync("GET", TaskPath(task.RemoteListId, task.RemoteId), null, cancellation);
            }
            TickTickTaskMapper.ApplyRemote(task, remote, false);
            task.Completed = completion;
            await save();
            var remoteCompleted = remote.GetNamedNumber("status", 0) == 2;
            if (completion != remoteCompleted)
            {
                if (completion) await client.SendAsync("POST", TaskPath(task.RemoteListId, task.RemoteId) + "/complete", null, cancellation);
                else
                {
                    var reopen = new JsonObject { { "id", TaskData.String(task.RemoteId) }, { "projectId", TaskData.String(task.RemoteListId) }, { "status", JsonValue.CreateNumberValue(0) }, { "completedTime", JsonValue.CreateNullValue() } };
                    await client.ObjectAsync("POST", "task/" + Uri.EscapeDataString(task.RemoteId), reopen, cancellation);
                }
                remote = await client.ObjectAsync("GET", TaskPath(task.RemoteListId, task.RemoteId), null, cancellation);
                if ((remote.GetNamedNumber("status", 0) == 2) != completion) throw new InvalidOperationException(L.Get("TickTickUpdateNotConfirmed"));
                TickTickTaskMapper.ApplyRemote(task, remote, false);
            }
            await save();
        }

        private async Task<JsonObject> GetOrNullAsync(string project, string id)
        {
            try { return await client.ObjectAsync("GET", TaskPath(project, id), null, cancellation); }
            catch (ServiceException error) when (error.Status == 404) { return null; }
        }
    }
}
