using UnityEngine;

// Plays the background music and fades it in and out as the game moves between screens.
// For now there is one track, the main menu music, which plays on the menu and lobby screens and
// loops. When the group goes into the house it fades out; when they come back it fades in again.
// More tracks can be added later by adding clips here and choosing one in WantedTrack().
public class MusicManager : MonoBehaviour
{
    [SerializeField] private AudioClip menuMusic;
    [SerializeField, Range(0f, 1f)] private float volume = 0.6f;
    [SerializeField] private float fadeInSeconds = 2.0f;
    [SerializeField] private float fadeOutSeconds = 1.5f;

    private AudioSource source;
    private AudioClip playing;   // the track currently loaded in the source
    private float level;         // 0..1 fade multiplier

    private void Awake()
    {
        source = gameObject.AddComponent<AudioSource>();
        source.loop = true;
        source.playOnAwake = false;
        source.spatialBlend = 0f;   // plain 2D sound
        source.volume = 0f;
    }

    // Which track should be heard right now (null = silence).
    private AudioClip WantedTrack()
    {
        return MenuCameraRig.MenuShown ? menuMusic : null;
    }

    private void Update()
    {
        AudioClip wanted = WantedTrack();

        // Switch tracks only once the old one has faded out.
        if (wanted != playing && level <= 0.001f)
        {
            playing = wanted;
            source.clip = playing;
            if (playing != null) source.Play(); else source.Stop();
        }

        // Fade toward full volume if the wanted track is the one playing, otherwise toward silence.
        bool up = wanted != null && wanted == playing;
        float seconds = up ? fadeInSeconds : fadeOutSeconds;
        level = Mathf.MoveTowards(level, up ? 1f : 0f, Time.unscaledDeltaTime / Mathf.Max(0.01f, seconds));
        source.volume = level * level * (3f - 2f * level) * volume;   // eased
    }
}
