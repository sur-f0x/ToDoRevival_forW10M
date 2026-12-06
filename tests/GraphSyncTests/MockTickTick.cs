using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using todoRevival;
using Windows.Data.Json;

namespace SyncVerification
{
    internal sealed class MockTickTick : HttpMessageHandler
    {
        internal readonly Dictionary<string, JsonObject> Projects = new Dictionary<string, JsonObject>();
        internal readonly Dictionary<string, Dictionary<string, JsonObject>> Tasks = new Dictionary<string, Dictionary<string, JsonObject>>();
        internal int Requests, CollectionReads, TaskPosts, CompletionPatches, Moves, ProjectPosts;
        internal bool LoseTaskCreateResponse, LoseUpdateResponse, LoseMoveResponse, LoseCompletionResponse, LoseProjectCreateResponse;
        internal bool RejectUpdate, FailDelete, Unauthorized;
        internal bool EmptyCreateResponse, EmptyUpdateResponse;
        internal string InboxProjectId;
        private int sequence;
        internal static JsonValue S(string text) { return JsonValue.CreateStringValue(text); }
        public MockTickTick() { AddProject("default", "Existing project"); }
        internal void AddProject(string id, string name)
        {
            Projects[id] = new JsonObject { { "id", S(id) }, { "name", S(name) }, { "kind", S("TASK") }, { "permission", S("write") } };
            Tasks[id] = new Dictionary<string, JsonObject>();
        }
        internal JsonObject Seed(string title, string project = "default")
        {
            var task = new JsonObject { { "id", S("task" + (++sequence)) }, { "projectId", S(project) }, { "title", S(title) },
                { "content", S("") }, { "desc", S("") }, { "kind", S("TEXT") }, { "status", JsonValue.CreateNumberValue(0) },
                { "priority", JsonValue.CreateNumberValue(0) }, { "items", new JsonArray() }, { "reminders", new JsonArray() },
                { "createdTime", S(TaskData.WireDate(DateTimeOffset.Now)) } };
            Tasks[project][task.GetNamedString("id")] = task; return task;
        }
        private static HttpResponseMessage Reply(int status, IJsonValue body = null)
        { return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body?.Stringify() ?? "") }; }
        private static JsonArray Array(IEnumerable<JsonObject> objects) { var result = new JsonArray(); foreach (var item in objects) result.Add(item); return result; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Requests++;
            if (request.RequestUri.Host != "api.ticktick.com" || !request.RequestUri.AbsolutePath.StartsWith("/open/v1/")) throw new Exception("Unexpected API destination");
            if (Unauthorized || request.Headers.Authorization?.Parameter != "fake-token") return Reply(401);
            var path = request.RequestUri.AbsolutePath.Substring("/open/v1/".Length).Split('/').Select(Uri.UnescapeDataString).ToArray();
            var method = request.Method.Method;
            var raw = request.Content == null ? null : JsonValue.Parse(await request.Content.ReadAsStringAsync());
            var body = raw?.ValueType == JsonValueType.Object ? raw.GetObject() : null;
            if (path.Length == 1 && path[0] == "task" && method == "POST")
            {
                if (body.ContainsKey("id")) throw new Exception("Create must use the server-assigned ID");
                var task = Seed(body.GetNamedString("title"), body.GetNamedString("projectId"));
                foreach (var pair in body) task[pair.Key] = pair.Value;
                foreach (var checklistEntry in task.GetNamedArray("items")) checklistEntry.GetObject()["id"] = S("server-step-" + (++sequence));
                TaskPosts++;
                if (LoseTaskCreateResponse) { LoseTaskCreateResponse = false; throw new HttpRequestException("Lost create response after commit"); }
                if (EmptyCreateResponse) { EmptyCreateResponse = false; return Reply(200); }
                return Reply(200, task);
            }
            if (path.Length == 2 && path[0] == "task" && method == "POST" && Tasks.Values.Any(p => p.ContainsKey(path[1])))
            {
                if (RejectUpdate) { RejectUpdate = false; return Reply(403); }
                var task = Tasks[body.GetNamedString("projectId")][path[1]];
                foreach (var pair in body) task[pair.Key] = pair.Value;
                if (LoseUpdateResponse) { LoseUpdateResponse = false; throw new HttpRequestException("Lost update response after commit"); }
                if (EmptyUpdateResponse) { EmptyUpdateResponse = false; return Reply(200); }
                return Reply(200, task);
            }
            if (path.Length == 1 && path[0] == "project")
            {
                if (method == "GET") { CollectionReads++; return Reply(200, Array(Projects.Values.Where(p => p.GetNamedString("id") != InboxProjectId))); }
                var id = "project" + (++sequence); ProjectPosts++; AddProject(id, body.GetNamedString("name"));
                if (LoseProjectCreateResponse) { LoseProjectCreateResponse = false; throw new HttpRequestException("Lost project response after commit"); }
                return Reply(200, Projects[id]);
            }
            if (path.Length == 2 && path[0] == "task" && path[1] == "undone")
            {
                CollectionReads++;
                var start = TaskData.Date(body.GetNamedString("startDate")).Value;
                var end = TaskData.Date(body.GetNamedString("endDate")).Value;
                return Reply(200, Array(Tasks.Where(p => p.Key == InboxProjectId).SelectMany(p => p.Value.Values)
                    .Where(t => t.GetNamedNumber("status") == 0 && TaskData.Date(TaskData.Text(t, "startDate")) >= start && TaskData.Date(TaskData.Text(t, "startDate")) <= end)));
            }
            if (path.Length == 2 && path[0] == "task" && path[1] == "filter")
            {
                CollectionReads++; var projects = body.GetNamedArray("projectIds").Select(p => p.GetString());
                return Reply(200, Array(Tasks.Where(p => projects.Contains(p.Key)).SelectMany(p => p.Value.Values).Where(t => t.GetNamedNumber("status") == 0).Take(200)));
            }
            if (path.Length == 2 && path[0] == "task" && path[1] == "batch")
            {
                if (RejectUpdate) { RejectUpdate = false; return Reply(403); }
                var tags = new JsonObject(); var errors = new JsonObject();
                foreach (var value in body.GetNamedArray("add", new JsonArray()))
                {
                    var task = JsonObject.Parse(value.Stringify()); var project = task.GetNamedString("projectId"); var id = task.GetNamedString("id");
                    if (Tasks.Values.Any(list => list.ContainsKey(id))) { errors[id] = S("EXISTED"); continue; }
                    TaskPosts++; task["status"] = JsonValue.CreateNumberValue(0); task["createdTime"] = S(TaskData.WireDate(DateTimeOffset.Now));
                    if (!task.ContainsKey("items")) task["items"] = new JsonArray();
                    Tasks[project][id] = task; tags[id] = S("new");
                    if (LoseTaskCreateResponse) { LoseTaskCreateResponse = false; throw new HttpRequestException("Lost task response after commit"); }
                }
                foreach (var value in body.GetNamedArray("update", new JsonArray()))
                {
                    var update = value.GetObject(); var project = update.GetNamedString("projectId"); var id = update.GetNamedString("id");
                    JsonObject task; if (!Tasks[project].TryGetValue(id, out task)) { errors[id] = S("NOT_EXISTED"); continue; }
                    foreach (var pair in update) task[pair.Key] = pair.Value;
                    tags[id] = S("updated");
                    if (LoseUpdateResponse) { LoseUpdateResponse = false; throw new HttpRequestException("Lost update response after commit"); }
                }
                return Reply(200, new JsonObject { { "id2etag", tags }, { "id2error", errors } });
            }
            if (path.Length == 2 && path[0] == "task" && path[1] == "move")
            {
                var moves = new JsonArray();
                foreach (var value in raw.GetArray())
                {
                    var move = value.GetObject(); var id = move.GetNamedString("taskId"); var from = move.GetNamedString("fromProjectId"); var to = move.GetNamedString("toProjectId");
                    JsonObject task; if (!Tasks[from].TryGetValue(id, out task)) return Reply(404);
                    Tasks[from].Remove(id); task["projectId"] = S(to); Tasks[to][id] = task; Moves++; moves.Add(new JsonObject { { "id", S(id) }, { "etag", S("moved") } });
                }
                if (LoseMoveResponse) { LoseMoveResponse = false; throw new HttpRequestException("Lost move response after commit"); }
                return Reply(200, moves);
            }
            if (path.Length == 2 && path[0] == "task" && path[1] == "completed")
            {
                CollectionReads++; var projects = body.GetNamedArray("projectIds").Select(v => v.GetString());
                var start = TaskData.Date(body.GetNamedString("startDate")).Value; var end = TaskData.Date(body.GetNamedString("endDate")).Value;
                return Reply(200, Array(projects.SelectMany(p => Tasks[p].Values).Where(t => t.GetNamedNumber("status", 0) == 2 &&
                    TaskData.Date(TaskData.Text(t, "completedTime")) >= start && TaskData.Date(TaskData.Text(t, "completedTime")) <= end).Take(200)));
            }
            if (path[0] != "project" || path.Length < 2 || !Projects.ContainsKey(path[1])) return Reply(404);
            var projectId = path[1];
            if (path.Length == 2)
            {
                if (method == "GET") return Reply(200, Projects[projectId]);
                if (method == "DELETE") { if (FailDelete) { FailDelete = false; return Reply(503); } Projects.Remove(projectId); Tasks.Remove(projectId); return Reply(200); }
                foreach (var pair in body) Projects[projectId][pair.Key] = pair.Value; return Reply(200, Projects[projectId]);
            }
            if (path.Length == 3 && path[2] == "data")
            { CollectionReads++; return Reply(200, new JsonObject { { "project", Projects[projectId] }, { "tasks", Array(Tasks[projectId].Values.Where(t => t.GetNamedNumber("status", 0) != 2)) } }); }
            if (path.Length < 4 || path[2] != "task") return Reply(404);
            JsonObject item; if (!Tasks[projectId].TryGetValue(path[3], out item)) return Reply(404);
            if (method == "GET") return Reply(200, item);
            if (method == "DELETE") { if (FailDelete) { FailDelete = false; return Reply(503); } Tasks[projectId].Remove(path[3]); return Reply(200); }
            if (path.Length == 5 && path[4] == "complete")
            {
                CompletionPatches++; item["status"] = JsonValue.CreateNumberValue(2); item["completedTime"] = S(TaskData.WireDate(DateTimeOffset.Now));
                if (LoseCompletionResponse) { LoseCompletionResponse = false; throw new HttpRequestException("Lost completion response after commit"); } return Reply(200);
            }
            throw new Exception("Unexpected method or endpoint");
        }
    }
}
