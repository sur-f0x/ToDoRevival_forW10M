using System;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private Windows.Media.Playback.MediaPlayer completionPlayer;

        private void PlayCompletionSound()
        {
            if (completionPlayer == null)
            {
                completionPlayer = new Windows.Media.Playback.MediaPlayer
                {
                    AutoPlay = false,
                    AudioCategory = Windows.Media.Playback.MediaPlayerAudioCategory.SoundEffects,
                    Volume = 1
                };
                completionPlayer.CommandManager.IsEnabled = false;
                completionPlayer.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/Complete.wav"));
            }
            completionPlayer.PlaybackSession.Position = TimeSpan.Zero;
            completionPlayer.Play();
        }

    }
}
