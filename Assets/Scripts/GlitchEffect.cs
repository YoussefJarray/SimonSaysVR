using UnityEngine;
using UnityEngine.UI;

/// Plays a sequence of static/noise textures on a RawImage to simulate CRT glitch.
/// Drop on the same GameObject as your RawImage (gesture/state/timer screen canvas).
[RequireComponent(typeof(RawImage))]
public class GlitchEffect : MonoBehaviour
{
    [Header("Frames")]
    [Tooltip("PNG frames of TV static/noise. Drag all frames here in order.")]
    public Texture[] frames;

    [Header("Playback")]
    [Range(1f, 60f)] public float frameRate = 15f;   // frames per second
    public bool loop = true;
    public bool playOnStart = true;

    [Header("Random Glitch Bursts")]
    public bool enableBursts = true;
    [Range(0f, 1f)] public float burstChancePerSecond = 0.3f;
    [Range(0.05f, 1f)] public float burstDuration = 0.15f;

    RawImage _image;
    int _index;
    float _timer;
    bool _bursting;
    float _burstTimer;

    void Awake()
    {
        _image = GetComponent<RawImage>();
        if (_image == null) enabled = false;
    }

    void Start()
    {
        if (playOnStart && frames != null && frames.Length > 0)
            _image.texture = frames[0];
    }

    void Update()
    {
        if (frames == null || frames.Length == 0) return;

        // Normal frame advance
        _timer += Time.deltaTime;
        float interval = 1f / frameRate;
        if (_timer >= interval)
        {
            _timer = 0f;
            _index = (_index + 1) % frames.Length;
            if (!_bursting)
                _image.texture = frames[_index];
        }

        // Random burst
        if (enableBursts && !_bursting && Random.value < burstChancePerSecond * Time.deltaTime)
        {
            _bursting = true;
            _burstTimer = burstDuration;
            // Flash to a random noise frame
            _image.texture = frames[Random.Range(0, frames.Length)];
        }

        if (_bursting)
        {
            _burstTimer -= Time.deltaTime;
            if (_burstTimer <= 0f)
            {
                _bursting = false;
                // Resume normal playback
                _image.texture = frames[_index];
            }
        }
    }

    // Call from other scripts to trigger a glitch burst manually
    public void TriggerBurst(float duration = -1f)
    {
        if (frames == null || frames.Length == 0) return;
        _bursting = true;
        _burstTimer = duration > 0f ? duration : burstDuration;
        _image.texture = frames[Random.Range(0, frames.Length)];
    }

    public void SetFrameRate(float fps) => frameRate = Mathf.Max(1f, fps);
    public void SetFrames(Texture[] newFrames) { frames = newFrames; _index = 0; }
}