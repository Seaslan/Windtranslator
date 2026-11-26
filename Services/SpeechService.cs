using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;
using Windtranslator.Models;

namespace Windtranslator.Services;

public sealed class SpeechOutputService
{
    private SpeechSynthesizer? _synthesizer;
    private MediaPlayer? _player;

    public bool IsSpeaking { get; private set; }
    public SpeechSettings Settings { get; set; } = SpeechSettings.Default;

    public event EventHandler? PlaybackEnded;

    private SpeechSynthesizer Synthesizer => _synthesizer ??= new SpeechSynthesizer();

    public async Task SpeakAsync(string text, string? languageTag)
    {
        Stop();

        var synthesizer = Synthesizer;
        var voice = SpeechSynthesizer.DefaultVoice;
        if (!string.IsNullOrWhiteSpace(languageTag))
        {
            var languagePrefix = languageTag.Split('-')[0];
            voice = SpeechSynthesizer.AllVoices.FirstOrDefault(
                    candidate => string.Equals(candidate.Language, languageTag, StringComparison.OrdinalIgnoreCase))
                ?? SpeechSynthesizer.AllVoices.FirstOrDefault(
                    candidate => candidate.Language.StartsWith(languagePrefix + "-", StringComparison.OrdinalIgnoreCase))
                ?? voice;
        }

        synthesizer.Voice = voice;
        var settings = Settings;
        synthesizer.Options.SpeakingRate = settings.Rate / 100.0;
        synthesizer.Options.AudioPitch = settings.Pitch / 100.0;
        synthesizer.Options.AudioVolume = settings.Volume / 100.0;

        var stream = await synthesizer.SynthesizeTextToStreamAsync(text);
        var player = new MediaPlayer();
        player.MediaEnded += OnMediaEnded;
        player.Source = MediaSource.CreateFromStream(stream, stream.ContentType);
        _player = player;
        IsSpeaking = true;
        player.Play();
    }

    public void Stop()
    {
        IsSpeaking = false;
        _player?.Pause();
        if (_player is not null)
        {
            _player.Source = null;
        }

        _player = null;
    }

    private void OnMediaEnded(MediaPlayer sender, object args)
    {
        IsSpeaking = false;
        if (ReferenceEquals(_player, sender))
        {
            _player = null;
        }

        PlaybackEnded?.Invoke(this, EventArgs.Empty);
    }
}
