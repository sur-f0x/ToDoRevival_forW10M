using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private readonly TickTickClient cloud;
        private readonly DispatcherTimer cloudTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        private CancellationTokenSource syncCancellation;
        private bool isSyncing;
        private DateTime lastEditUtc;
        private string syncStatus = "";
        private DateTime lastFullSyncUtc;
        private int openDialogCount;
        private readonly DispatcherTimer editSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        private void InitializeCloud()
        {
            editSyncTimer.Tick += async (s, e) =>
            {
                editSyncTimer.Stop();
                if (!cloud.IsConnected || !accountCacheReady || accountBusy) return;
                if (isSyncing || openDialogCount > 0 || taskContextMenu != null || listEmojiFlyout != null || OptionsLayer.Visibility == Visibility.Visible)
                {
                    editSyncTimer.Start();
                    return;
                }
                if (HasPendingCloudChanges()) await RunSynchronizationAsync(null, true);
            };
            cloudTimer.Tick += async (s, e) =>
            {
                await SynchronizeAutomaticallyAsync();
            };
            Application.Current.Resuming += Cloud_Resuming;
        }

        private bool HasPendingCloudChanges()
        {
            return state.Tasks.Any(t => TaskData.HasPendingChanges(t, state)) || state.Lists.Any(TaskData.IsListDirty);
        }

        private async void Cloud_Resuming(object sender, object args)
        {
            await SynchronizeAutomaticallyAsync();
        }

        private async Task SynchronizeAutomaticallyAsync()
        {
            if (!CanSynchronizeAutomatically()) return;
            if (HasPendingCloudChanges()) await RunSynchronizationAsync(null, true);
            else if (DateTime.UtcNow - lastFullSyncUtc >= TimeSpan.FromMinutes(5)) await SynchronizeAsync();
        }

        private bool CanSynchronizeAutomatically()
        {
            return loaded && cloud.IsConnected && !isSyncing && !accountBusy && openDialogCount == 0 &&
                taskContextMenu == null && listEmojiFlyout == null && OptionsLayer.Visibility != Visibility.Visible && SettingsScreen.Visibility != Visibility.Visible &&
                DateTime.UtcNow - lastEditUtc > TimeSpan.FromSeconds(10);
        }

        private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
        {
            lastEditUtc = DateTime.UtcNow;
            openDialogCount++;
            try { return await dialog.ShowAsync(); }
            finally { openDialogCount--; lastEditUtc = DateTime.UtcNow; }
        }

        private async Task LoadAccountCacheAsync()
        {
            accountCacheReady = false;
            var nextStore = new LocalStore(cloud.CacheFile);
            LocalState nextState;
            try { nextState = await nextStore.LoadAsync(); }
            catch { store = nextStore; throw; }
            store = nextStore;
            state = nextState;
            accountCacheReady = true;
            currentListId = "myday";
            search = null;
            selectedTask = null;
            keyboardTask = null;
            DetailScreen.Visibility = Visibility.Collapsed;
        }

        private void UpdateAccountLabels()
        {
            ProfileName.Text = cloud.IsConnected ? cloud.AccountName : L.Get("LocalAccount");
            SyncButton.Visibility = cloud.IsConnected ? Visibility.Visible : Visibility.Collapsed;
            SyncColumn.Width = new GridLength(cloud.IsConnected ? 44 : 0);
        }

        private async void Sync_Click(object sender, RoutedEventArgs e) { await RunSynchronizationAsync(null, false, true); }
        private void CancelSync_Click(object sender, RoutedEventArgs e) { syncCancellation?.Cancel(); accountCancellation?.Cancel(); }

        private Task SynchronizeAsync()
        {
            return RunSynchronizationAsync(null);
        }

        private async Task RunSynchronizationAsync(TaskItem newTask, bool changesOnly = false, bool verifyCompleted = false)
        {
            if (!loaded || !cloud.IsConnected || isSyncing || accountBusy) return;
            if (!accountCacheReady) { ShowError(L.Get("AccountCacheUnavailable")); return; }
            isSyncing = true;
            editSyncTimer.Stop();
            saveTimer.Stop();
            syncCancellation = new CancellationTokenSource();
            TaskRows.IsHitTestVisible = false;
            AddTaskHost.IsHitTestVisible = false;
            DetailScreen.IsHitTestVisible = false;
            Header.IsHitTestVisible = false;
            SettingsScreen.IsHitTestVisible = false;
            OptionsLayer.Visibility = Visibility.Collapsed;
            SyncOverlay.Visibility = Visibility.Visible;
            SaveError.Visibility = Visibility.Collapsed;
            try
            {
                await store.SaveAsync(state);
                var sync = new TickTickSync(cloud, () => store.SaveAsync(state), syncCancellation.Token);
                if (changesOnly) syncStatus = await sync.SendChangesAsync(state, text => SyncProgressText.Text = text);
                else if (newTask == null) syncStatus = await sync.RunAsync(state, text => SyncProgressText.Text = text, verifyCompleted);
                else
                {
                    SyncProgressText.Text = L.Get("AddingTask");
                    syncStatus = await sync.UploadNewTaskAsync(state, newTask);
                    if (HasPendingCloudChanges()) editSyncTimer.Start();
                }
                if (!syncStatus.StartsWith(L.Get("Synced"), StringComparison.Ordinal)) ShowError(L.Get("SyncItemsFailed") + syncStatus.Split('\n')[0]);
                else if (!changesOnly && newTask == null) lastFullSyncUtc = DateTime.UtcNow;
            }
            catch (OperationCanceledException) when (syncCancellation.IsCancellationRequested)
            {
                syncStatus = L.Get("SyncCancelled");
            }
            catch (Exception error)
            {
                syncStatus = error.Message;
                ShowError(L.Get("SyncFailed") + error.Message);
            }
            finally
            {
                try { await store.SaveAsync(state); }
                catch (Exception error) { ShowError(L.Get("SyncSaveFailed") + error.Message); }
                isSyncing = false;
                syncCancellation.Dispose();
                syncCancellation = null;
                TaskRows.IsHitTestVisible = true;
                AddTaskHost.IsHitTestVisible = true;
                DetailScreen.IsHitTestVisible = true;
                Header.IsHitTestVisible = true;
                SettingsScreen.IsHitTestVisible = true;
                SyncOverlay.Visibility = Visibility.Collapsed;
                if (!state.Lists.Any(l => !l.Deleted && l.Id == currentListId)) currentListId = "tasks";
                if (selectedTask != null && !state.Tasks.Contains(selectedTask)) CloseDetail();
                ApplyLayout();
                RenderList();
                if (selectedTask != null) RenderDetail();
                if (SettingsScreen.Visibility == Visibility.Visible) RenderSettings();
                UpdateNotifications();
            }
        }

    }
}