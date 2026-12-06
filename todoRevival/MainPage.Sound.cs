using Windows.UI.Xaml;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private void PlayCompletionSound()
        {
            ElementSoundPlayer.Play(ElementSoundKind.Invoke);
        }
    }
}
