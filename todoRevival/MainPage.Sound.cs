using System;

namespace todoRevival
{
    public sealed partial class MainPage
    {
        private Windows.Media.Playback.MediaPlayer completionPlayer;
        private bool completionSoundReady;
        private bool completionSoundPending;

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
                completionPlayer.MediaOpened += (s, e) =>
                {
                    completionSoundReady = true;
                    if (completionSoundPending)
                    {
                        completionSoundPending = false;
                        PlayLoadedCompletionSound();
                    }
                };
                completionPlayer.MediaFailed += (s, e) =>
                {
                    completionSoundReady = false;
                    completionSoundPending = false;
                };
                completionPlayer.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/Complete.wav"));
            }
            if (!completionSoundReady)
            {
                completionSoundPending = true;
                return;
            }
            PlayLoadedCompletionSound();
        }

        private void PlayLoadedCompletionSound()
        {
            completionPlayer.PlaybackSession.Position = TimeSpan.Zero;
            completionPlayer.Play();
        }

    }
}
