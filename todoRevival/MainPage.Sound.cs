using Windows.UI.Xaml;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private Windows.UI.Xaml.DispatcherTimer completionSoundStartTimer;
        private Windows.UI.Xaml.DispatcherTimer completionSoundTimer;

        private void PlayCompletionSound()
        {
            if (completionSoundStartTimer == null)
            {
                completionSoundStartTimer = new Windows.UI.Xaml.DispatcherTimer { Interval = System.TimeSpan.FromMilliseconds(80) };
                completionSoundStartTimer.Tick += (s, e) =>
                {
                    completionSoundStartTimer.Stop();
                    ElementSoundPlayer.State = ElementSoundPlayerState.On;
                    ElementSoundPlayer.Play(ElementSoundKind.Invoke);
                    StopCompletionSoundSoon();
                };
            }
            completionSoundStartTimer.Stop();
            completionSoundStartTimer.Start();
        }

        private void StopCompletionSoundSoon()
        {
            if (completionSoundTimer == null)
            {
                completionSoundTimer = new Windows.UI.Xaml.DispatcherTimer { Interval = System.TimeSpan.FromMilliseconds(350) };
                completionSoundTimer.Tick += (s, e) =>
                {
                    completionSoundTimer.Stop();
                    ElementSoundPlayer.State = ElementSoundPlayerState.Off;
                };
            }
            completionSoundTimer.Stop();
            completionSoundTimer.Start();
        }
    }
}
