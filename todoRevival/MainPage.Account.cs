using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private CancellationTokenSource accountCancellation;
        private bool accountBusy;
        private bool accountCacheReady;

        private void AddAccountSettings()
        {
            SettingsContent.Children.Add(Label("TickTick", 20));
            SettingsContent.Children.Add(new Border { Child = Label(cloud.IsConnected ? cloud.AccountName : L.Get("SignInDescription"), 14, Muted), Margin = new Thickness(0, 12, 0, 12) });
            SettingsContent.Children.Add(new Border { Child = Label(L.Get("MyDayPolicy"), 13, Muted), Margin = new Thickness(0, 0, 0, 12) });
            if (!cloud.IsConnected)
            {
                var token = ThemedInput(new PasswordBox { Header = L.Get("TickTickTokenLabel"), MaxLength = 4096 });
                SettingsContent.Children.Add(token);
                SettingsContent.Children.Add(new Border { Child = Label(L.Get("TickTickTokenHelp"), 13, Muted), Margin = new Thickness(0, 8, 0, 8) });
                SettingsContent.Children.Add(ActionRow("\uE774", L.Get("OpenBrowser"), async () => await Launcher.LaunchUriAsync(new Uri("https://ticktick.com/webapp/"))));
                SettingsContent.Children.Add(ActionRow("\uE77B", L.Get("SignIn"), async () => { var value = token.Password; token.Password = ""; await SignInAsync(value); }));
            }
            else
            {
                if (!string.IsNullOrEmpty(syncStatus)) SettingsContent.Children.Add(Label(syncStatus, 13, Muted));
                SettingsContent.Children.Add(ActionRow("\uE895", L.Get("SyncNow"), async () => await RunSynchronizationAsync(null, false, true)));
                SettingsContent.Children.Add(ActionRow("\uE8B5", L.Get("ImportLocal"), async () => await ImportLocalAsync()));
                if (state.Lists.Any(l => l.CreatePending) || state.Tasks.Any(t => t.CreatePending || t.Steps.Any(s => s.CreatePending)))
                    SettingsContent.Children.Add(ActionRow("\uE777", L.Get("RetryUnknownCreates"), async () => await RetryCreatesAsync()));
                SettingsContent.Children.Add(ActionRow("\uE8AC", L.Get("SignOut"), async () => await SignOutAsync(), Brush("#E33828")));
            }
            SettingsContent.Children.Add(Separator(18, 24));
        }

        private async Task SignInAsync(string token)
        {
            if (accountBusy || isSyncing) return;
            BeginAccountOperation(L.Get("PreparingSignIn"));
            var cancellation = new CancellationTokenSource();
            accountCancellation = cancellation;
            var signedIn = false;
            try
            {
                if (accountCacheReady) await store.SaveAsync(state);
                await cloud.ConnectAsync(token, cancellation.Token);
                signedIn = true;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) { ShowError(L.Get("SignInFailed") + error.Message); }
            finally
            {
                cancellation.Dispose();
                accountCancellation = null;
                if (!signedIn) EndAccountOperation();
            }
            if (!signedIn) return;
            try
            {
                await LoadAccountCacheAsync();
                ApplyTheme(); RenderList(); RenderSettings(); UpdateNotifications();
            }
            catch (Exception error) { ShowError(L.Get("AccountLoadFailed") + error.Message); }
            finally { EndAccountOperation(); }
            if (accountCacheReady) await SynchronizeAsync();
            if (cloud.IsConnected) await PeriodicSync.RegisterAsync();
        }

        private async Task SignOutAsync()
        {
            if (isSyncing || accountBusy) return;
            BeginAccountOperation(L.Get("SigningOut"));
            try
            {
                if (accountCacheReady) await store.SaveAsync(state);
                cloud.SignOut();
                PeriodicSync.Unregister();
                await LoadAccountCacheAsync();
                syncStatus = "";
                ApplyTheme(); RenderList(); RenderSettings(); UpdateNotifications();
            }
            catch (Exception error) { ShowError(L.Get("SignOutFailed") + error.Message); }
            finally { EndAccountOperation(); }
        }

        private void BeginAccountOperation(string text)
        {
            editSyncTimer.Stop();
            accountBusy = true;
            saveTimer.Stop();
            NavigationShell.IsHitTestVisible = false;
            SettingsScreen.IsHitTestVisible = false;
            SyncProgressText.Text = text;
            SyncOverlay.Visibility = Visibility.Visible;
        }

        private void EndAccountOperation()
        {
            accountBusy = false;
            NavigationShell.IsHitTestVisible = true;
            SettingsScreen.IsHitTestVisible = true;
            SyncOverlay.Visibility = Visibility.Collapsed;
        }

        private async Task ImportLocalAsync()
        {
            await ImportCacheAsync("tasks.json");
        }

        private static string LocalRecurrence(TaskItem task)
        {
            if (task.Repeat != "カスタム") return null;
            var rule = TaskData.Text(TaskData.Original(task), "repeatFlag");
            if (string.IsNullOrEmpty(rule)) throw new InvalidOperationException(L.Get("ImportCustomRepeatUnsupported"));
            return new Windows.Data.Json.JsonObject { { "repeatFlag", TaskData.String(rule) } }.Stringify();
        }
        private async Task ImportCacheAsync(string sourceFile)
        {
            if (accountBusy || isSyncing || !cloud.IsConnected || !accountCacheReady) return;
            BeginAccountOperation(L.Get("LoadingLocalData"));
            var imported = false;
            try
            {
                var local = await new LocalStore(sourceFile).LoadAsync();
                // Validate all recurrence conversions before changing the destination cache.
                foreach (var source in local.Tasks.Where(t => !t.Deleted)) LocalRecurrence(source);
                foreach (var list in local.Lists.Where(l => !l.Deleted && l.Id != "myday" && l.Id != "important" && l.Id != "planned"))
                {
                    var listKey = sourceFile + ":" + list.Id;
                    var target = list.Id == "tasks" ? state.Lists.First(l => l.Id == "tasks") : state.Lists.FirstOrDefault(l => l.ImportSourceId == listKey);
                    if (target == null)
                    {
                        target = new TaskList { Title = list.Title, Color = list.Color, Picture = list.Picture, ImportSourceId = listKey };
                        state.Lists.Add(target);
                    }
                    foreach (var task in local.Tasks.Where(t => !t.Deleted && t.ListId == list.Id && !state.Tasks.Any(existing => existing.ImportSourceId == sourceFile + ":" + t.Id)))
                    {
                        state.Tasks.Add(new TaskItem { Title = task.Title, ListId = target.Id, Important = task.Important, Completed = task.Completed,
                            MyDay = task.MyDay, MyDayExcluded = task.MyDayExcluded, Created = task.Created, Due = task.Due, Reminder = task.Reminder, Repeat = task.Repeat, Notes = task.Notes,
                            ImportSourceId = sourceFile + ":" + task.Id, CloudData = LocalRecurrence(task), Steps = task.Steps.Where(s => !s.Deleted).Select(s => new TaskStep { Title = s.Title, Completed = s.Completed }).ToList() });
                    }
                }
                Changed(); RenderList();
                saveTimer.Stop();
                await store.SaveAsync(state);
                imported = true;
            }
            catch (Exception error) { ShowError(L.Get("ImportFailed") + error.Message); }
            finally { EndAccountOperation(); }
            if (imported) await RunSynchronizationAsync(null, true);
        }

        private async Task RetryCreatesAsync()
        {
            if (accountBusy || isSyncing || !cloud.IsConnected) return;
            // Fetch candidates, but never clear unknown-create flags or replay POST.
            await RunSynchronizationAsync(null, false, true);
            foreach (var task in state.Tasks.Where(t => t.CreatePending && t.RemoteId == null).ToList())
            {
                var candidates = state.Tasks.Where(t => t != task && !t.Deleted && t.RemoteId != null &&
                    t.RemoteListId == task.RemoteListId && t.Title == task.Title && !TaskData.IsDirty(t)).ToList();
                if (candidates.Count == 0) { ShowError(task.Title + ": " + L.Get("RecoveryNoCandidates")); continue; }
                var choice = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0, ElementSoundMode = ElementSoundMode.Off };
                foreach (var candidate in candidates) choice.Items.Add(candidate.Title + " · " + candidate.RemoteId);
                choice.SelectedIndex = 0;
                var content = new StackPanel(); content.Children.Add(Label(L.Get("RetryCreatesHelp"), 14)); content.Children.Add(choice);
                var dialog = new ContentDialog { Title = task.Title, Content = content, PrimaryButtonText = L.Get("ConfirmRetry"), SecondaryButtonText = L.Get("Cancel"), RequestedTheme = RequestedTheme };
                if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) continue;
                BeginAccountOperation(L.Get("SyncNow"));
                try
                {
                    var sync = new TickTickSync(cloud, () => store.SaveAsync(state), CancellationToken.None);
                    await sync.LinkCreatedTaskAsync(state, task, candidates[choice.SelectedIndex].RemoteId);
                    RenderList(); RenderSettings();
                }
                catch (Exception error) { ShowError(error.Message); }
                finally { EndAccountOperation(); }
            }
        }
    }
}
