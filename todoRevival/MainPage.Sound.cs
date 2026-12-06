using Windows.UI.Xaml;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private Windows.UI.Xaml.DispatcherTimer completionSoundTimer;

        private void PlayCompletionSound()
        {
            ElementSoundPlayer.State = ElementSoundPlayerState.On;
            ElementSoundPlayer.Play(ElementSoundKind.Invoke);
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
