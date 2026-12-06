using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace todoRevival
{
    [DataContract]
    public sealed class LocalState
    {
        [DataMember] public List<TaskItem> Tasks { get; set; } = new List<TaskItem>();
        [DataMember] public List<TaskList> Lists { get; set; } = new List<TaskList>();
        [DataMember] public bool ConfirmDelete { get; set; } = true;
        [DataMember] public bool CompletionSound { get; set; } = true;
        [DataMember] public bool ShowImportant { get; set; } = true;
        [DataMember] public bool ShowPlanned { get; set; } = true;
        [DataMember] public string Theme { get; set; } = "Light";
    }

    [DataContract]
    public sealed class TaskList
    {
        [DataMember] public string Id { get; set; } = Guid.NewGuid().ToString("N");
        [DataMember] public string Title { get; set; }
        [DataMember] public int Color { get; set; }
        [DataMember] public int Picture { get; set; }
        [DataMember] public bool HideCompleted { get; set; }
        [DataMember] public string Sort { get; set; }
        [DataMember] public string RemoteId { get; set; }
        [DataMember] public bool CreatePending { get; set; }
        [DataMember] public string ImportSourceId { get; set; }
        [DataMember] public string SyncedTitle { get; set; }
        [DataMember] public string WellknownListName { get; set; }
        [DataMember] public bool Deleted { get; set; }
        [DataMember] public bool DeleteAcknowledged { get; set; }
        [DataMember] public bool HasCustomColor { get; set; }
        [DataMember] public bool RemoteReadOnly { get; set; }
        [DataMember] public DateTimeOffset? CompletedCheckpoint { get; set; }
    }

    [DataContract]
    public sealed class TaskItem
    {
        [DataMember] public string Id { get; set; } = Guid.NewGuid().ToString("N");
        [DataMember] public string ListId { get; set; } = "tasks";
        [DataMember] public string Title { get; set; }
        [DataMember] public bool Completed { get; set; }
        [DataMember] public bool Important { get; set; }
        [DataMember] public string MyDay { get; set; }
        [DataMember] public string MyDayExcluded { get; set; }
        [DataMember] public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
        [DataMember] public DateTimeOffset? Due { get; set; }
        [DataMember] public bool ScheduleChanged { get; set; }
        [DataMember] public DateTimeOffset? Reminder { get; set; }
        [DataMember] public string Repeat { get; set; }
        [DataMember] public string NextOccurrenceId { get; set; }
        [DataMember] public string Notes { get; set; }
        [DataMember] public List<TaskStep> Steps { get; set; } = new List<TaskStep>();
        [DataMember] public string RemoteId { get; set; }
        [DataMember] public string RemoteListId { get; set; }
        [DataMember] public string SyncedFields { get; set; }
        [DataMember] public string CloudData { get; set; }
        [DataMember] public bool Deleted { get; set; }
        [DataMember] public bool DeleteAcknowledged { get; set; }
        [DataMember] public bool CreatePending { get; set; }
        [DataMember] public bool HasAttachments { get; set; }
        [DataMember] public string MoveSourceId { get; set; }
        [DataMember] public string MoveSourceListId { get; set; }
        [DataMember] public string MoveSourceETag { get; set; }
        [DataMember] public string ImportSourceId { get; set; }
        [DataMember] public string CreateRequestId { get; set; }
    }

    [DataContract]
    public sealed class TaskStep
    {
        [DataMember] public string Title { get; set; }
        [DataMember] public bool Completed { get; set; }
        [DataMember] public string RemoteId { get; set; }
        [DataMember] public string SyncedFields { get; set; }
        [DataMember] public bool Deleted { get; set; }
        [DataMember] public bool DeleteAcknowledged { get; set; }
        [DataMember] public bool CreatePending { get; set; }
    }

    internal sealed class LocalStore
    {
        private readonly SemaphoreSlim saveLock = new SemaphoreSlim(1, 1);
        private bool loadFailed;
        private readonly string fileName;

        public LocalStore(string fileName = "tasks.json")
        {
            this.fileName = fileName;
        }

        public async Task<LocalState> LoadAsync()
        {
            try
            {
                var file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(fileName) as StorageFile;
                if (file == null) return CreateState();
                using (var stream = await file.OpenStreamForReadAsync())
                {
                    var state = (LocalState)new DataContractJsonSerializer(typeof(LocalState)).ReadObject(stream);
                    if (state == null || state.Tasks == null || state.Lists == null)
                        throw new InvalidDataException(L.Get("InvalidSavedData"));
                    foreach (var task in state.Tasks)
                        task.Steps = task.Steps ?? new List<TaskStep>();
                    var tasksList = state.Lists.Find(l => l.Id == "tasks");
                    if (tasksList != null && !tasksList.HasCustomColor && tasksList.Color == 0 && tasksList.Picture == 0)
                        tasksList.Color = 1;
                    return state;
                }
            }
            catch
            {
                loadFailed = true;
                throw;
            }
        }

        public async Task SaveAsync(LocalState state)
        {
            if (loadFailed)
                throw new InvalidOperationException(L.Get("OverwriteBlocked"));
            await saveLock.WaitAsync();
            try
            {
                // Serialize a snapshot before yielding so edits cannot change it mid-write.
                byte[] snapshot;
                using (var memory = new MemoryStream())
                {
                    new DataContractJsonSerializer(typeof(LocalState)).WriteObject(memory, state);
                    snapshot = memory.ToArray();
                }
                var file = await ApplicationData.Current.LocalFolder.CreateFileAsync(fileName, CreationCollisionOption.OpenIfExists);
                using (var transaction = await file.OpenTransactedWriteAsync())
                {
                    using (var output = transaction.Stream.AsStreamForWrite())
                    {
                        output.SetLength(0);
                        await output.WriteAsync(snapshot, 0, snapshot.Length);
                        await output.FlushAsync();
                        await transaction.CommitAsync();
                    }
                }
            }
            finally
            {
                saveLock.Release();
            }
        }

        public static LocalState CreateState()
        {
            var state = new LocalState();
            state.Lists.Add(new TaskList { Id = "myday", Title = L.Get("MyDay"), Picture = 1 });
            state.Lists.Add(new TaskList { Id = "important", Title = L.Get("Important") });
            state.Lists.Add(new TaskList { Id = "planned", Title = L.Get("Planned") });
            state.Lists.Add(new TaskList { Id = "tasks", Title = L.Get("Tasks"), Color = 1 });
            return state;
        }
    }
}
