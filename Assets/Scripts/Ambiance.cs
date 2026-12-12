using UnityEngine;
using UnityEngine.Events;

/// Manages ambient music and sound effects for different game states.
/// Call its public methods from GestureRoundManager events.
[RequireComponent(typeof(AudioSource))]
public class Ambiance : MonoBehaviour
{
    [Header("Music Clips (looped)")]
    [Tooltip("Normal background music during gameplay.")]
    public AudioClip normalMusic;
    [Tooltip("Music when timer is running low (loops).")]
    public AudioClip lowTimeMusic;
    [Tooltip("Music when player loses / game over.")]
    public AudioClip gameOverMusic;

    [Header("Stings / One-shots")]
    [Tooltip("Played when a new round starts.")]
    public AudioClip roundStartSting;
    [Tooltip("Played when player wins a round.")]
    public AudioClip roundWinSting;
    [Tooltip("Played when player fails a round (but game continues).")]
    public AudioClip roundFailSting;
    [Tooltip("Played when player loses the entire game.")]
    public AudioClip gameOverSting;

    [Header("Settings")]
    [Range(0f, 1f)] public float musicVolume = 0.5f;
    [Range(0f, 1f)] public float stingVolume = 0.7f;
    [Range(0f, 1f)] public float gameOverMusicVolume = 0.7f;
    [Tooltip("Crossfade duration between music tracks.")]
    public float crossfadeDuration = 1f;
    [Tooltip("Seconds before timer ends to switch to low-time music.")]
    public float lowTimeThreshold = 10f;

    AudioSource _source;
    Coroutine _crossfade;

    void Awake()
    {
        _source = GetComponent<AudioSource>();
        _source.playOnAwake = false;
        _source.loop = true;
        _source.spatialBlend = 0f; // 2D
    }

    void Start()
    {
        PlayNormal();
    }

    // ─── Music ───

    /// Call when game starts / restarts
    public void PlayNormal()
    {
        if (normalMusic == null) return;
        CrossfadeTo(normalMusic, musicVolume, true);
    }

    /// Call when timer is running low
    public void CheckLowTime(float currentTime)
    {
        if (lowTimeMusic == null) return;

        bool shouldBeLowTime = currentTime <= lowTimeThreshold;
        bool isLowTime = _source.clip == lowTimeMusic;

        if (shouldBeLowTime && !isLowTime)
        {
            CrossfadeTo(lowTimeMusic, musicVolume, true);
        }
        else if (!shouldBeLowTime && isLowTime)
        {
            CrossfadeTo(normalMusic, musicVolume, true);
        }
    }

    /// Call when player loses / game over
    public void OnGameOver()
    {
        if (gameOverMusic == null) return;
        _source.loop = false;
        CrossfadeTo(gameOverMusic, gameOverMusicVolume, false);
    }

    /// Call when game restarts after game over
    public void OnGameRestart()
    {
        _source.loop = true;
        PlayNormal();
    }

    // ─── Stings (one-shots layered over music) ───

    /// Call when a new round starts
    public void OnRoundStart()
    {
        if (roundStartSting != null)
            _source.PlayOneShot(roundStartSting, stingVolume);
    }

    /// Call when player wins a round
    public void OnRoundWin()
    {
        if (roundWinSting != null)
            _source.PlayOneShot(roundWinSting, stingVolume);
    }

    /// Call when player fails a round (but game may continue)
    public void OnRoundFail()
    {
        if (roundFailSting != null)
            _source.PlayOneShot(roundFailSting, stingVolume);
    }

    /// Call when player loses the entire game
    public void OnGameOverSting()
    {
        if (gameOverSting != null)
            _source.PlayOneShot(gameOverSting, stingVolume);
    }

    // ─── Crossfade helper ───

    void CrossfadeTo(AudioClip clip, float targetVolume, bool loop)
    {
        if (_crossfade != null) StopCoroutine(_crossfade);
        _crossfade = StartCoroutine(CrossfadeRoutine(clip, targetVolume, loop));
    }

    System.Collections.IEnumerator CrossfadeRoutine(AudioClip clip, float targetVolume, bool loop)
    {
        float startVolume = _source.volume;
        AudioClip oldClip = _source.clip;

        if (oldClip != clip)
        {
            _source.clip = clip;
            _source.loop = loop;
            _source.volume = 0f;
            _source.Play();
        }

        float t = 0f;
        while (t < crossfadeDuration)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / crossfadeDuration);
            _source.volume = Mathf.Lerp(startVolume, targetVolume, k);
            yield return null;
        }
        _source.volume = targetVolume;
    }

    // ─── Optional UnityEvents for Inspector binding ───

    [System.Serializable] public class MusicEvent : UnityEvent { }

    public MusicEvent onNormalMusicStart;
    public MusicEvent onLowTimeMusicStart;
    public MusicEvent onGameOverMusicStart;
    public MusicEvent onRoundStart;
    public MusicEvent onRoundWin;
    public MusicEvent onRoundFail;
    public MusicEvent onGameOver;
}