using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;

namespace todoRevival
{
    internal static class PeriodicSync
    {
        private const string TaskName = "TodoRevival.TickTickPeriodicSync";
        private static readonly SemaphoreSlim RunLock = new SemaphoreSlim(1, 1);

        public static async Task RegisterAsync()
        {
            try
            {
                foreach (var registered in BackgroundTaskRegistration.AllTasks)
                {
                    if (registered.Value.Name == TaskName) return;
                }

                var access = await BackgroundExecutionManager.RequestAccessAsync();
                if (access != BackgroundAccessStatus.AlwaysAllowed &&
                    access != BackgroundAccessStatus.AllowedSubjectToSystemPolicy)
                    return;

                var builder = new BackgroundTaskBuilder { Name = TaskName };
                builder.SetTrigger(new TimeTrigger(15, false));
                builder.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
                builder.Register();
            }
            catch (Exception error)
            {
                // Background execution is optional; registration failures must not
                // prevent the main page from finishing its launch on older devices.
                System.Diagnostics.Debug.WriteLine("Periodic sync registration failed: " + error);
            }
        }

        public static void Unregister()
        {
            foreach (var registered in BackgroundTaskRegistration.AllTasks)
                if (registered.Value.Name == TaskName) registered.Value.Unregister(true);
        }

        public static async Task RunAsync()
        {
            if (!await RunLock.WaitAsync(0)) return;
            try
            {
                var client = new TickTickClient();
                if (!client.IsConnected) return;

                var store = new LocalStore(client.CacheFile);
                var state = await store.LoadAsync();
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
                {
                    var sync = new TickTickSync(client, () => store.SaveAsync(state), timeout.Token);
                    await sync.RunAsync(state, _ => { });
                }

                await store.SaveAsync(state);
                TaskNotifications.Update(state);
            }
            finally { RunLock.Release(); }
        }
    }
}
