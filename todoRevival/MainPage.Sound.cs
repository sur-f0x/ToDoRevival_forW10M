using Windows.UI.Xaml;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private void PlayCompletionSound()
        {
            ElementSoundPlayer.State = ElementSoundPlayerState.On;
            try { ElementSoundPlayer.Play(ElementSoundKind.Invoke); }
            finally { ElementSoundPlayer.State = ElementSoundPlayerState.Off; }
        }
    }
}
