using UnityEngine;
using UnityEngine.Rendering.Universal;

/// Attach to a Light (or Light2D) to make it flicker occasionally.
[RequireComponent(typeof(Light))]
[DisallowMultipleComponent]
public class FlickerLight : MonoBehaviour
{
    [Header("Flicker Settings")]
    [Tooltip("Minimum time between flicker bursts.")]
    public float minInterval = 0.5f;
    [Tooltip("Maximum time between flicker bursts.")]
    public float maxInterval = 3f;
    [Tooltip("How long a flicker burst lasts.")]
    public float burstDuration = 0.15f;
    [Tooltip("Intensity multiplier during flicker (1 = normal, 0 = off).")]
    [Range(0f, 2f)] public float flickerIntensity = 0f;
    [Tooltip("Randomly vary intensity during burst.")]
    [Range(0f, 1f)] public float intensityJitter = 0.3f;
    [Tooltip("Also flicker the light's range (spot/point lights).")]
    public bool flickerRange = false;
    [Range(0f, 1f)] public float rangeJitter = 0.2f;

    [Header("Optional: 2D Light (URP)")]
    public Light2D light2D;

    Light _light;
    float _baseIntensity;
    float _baseRange;
    float _nextFlickerTime;
    bool _flickering;
    float _flickerEndTime;

    void Awake()
    {
        _light = GetComponent<Light>();
        _baseIntensity = _light.intensity;
        _baseRange = _light.range;

        if (light2D == null) light2D = GetComponent<Light2D>();
        if (light2D != null)
        {
            _baseIntensity = light2D.intensity;
        }
    }

    void Start()
    {
        ScheduleNextFlicker();
    }

    void Update()
    {
        if (_flickering)
        {
            if (Time.time >= _flickerEndTime)
            {
                // End flicker
                _flickering = false;
                SetIntensity(_baseIntensity);
                if (flickerRange) SetRange(_baseRange);
                ScheduleNextFlicker();
            }
            else
            {
                // Continue flickering with jitter
                float intensity = _baseIntensity * flickerIntensity * (1f + Random.Range(-intensityJitter, intensityJitter));
                SetIntensity(intensity);
                if (flickerRange)
                {
                    float range = _baseRange * (1f + Random.Range(-rangeJitter, rangeJitter));
                    SetRange(range);
                }
            }
        }
        else
        {
            if (Time.time >= _nextFlickerTime)
            {
                StartFlicker();
            }
        }
    }

    void StartFlicker()
    {
        _flickering = true;
        _flickerEndTime = Time.time + burstDuration;
        // First frame of flicker
        float intensity = _baseIntensity * flickerIntensity * (1f + Random.Range(-intensityJitter, intensityJitter));
        SetIntensity(intensity);
        if (flickerRange)
        {
            float range = _baseRange * (1f + Random.Range(-rangeJitter, rangeJitter));
            SetRange(range);
        }
    }

    void ScheduleNextFlicker()
    {
        _nextFlickerTime = Time.time + Random.Range(minInterval, maxInterval);
    }

    void SetIntensity(float value)
    {
        if (_light != null) _light.intensity = value;
        if (light2D != null) light2D.intensity = value;
    }

    void SetRange(float value)
    {
        if (_light != null) _light.range = value;
        // Light2D doesn't have range in the same way
    }

    void OnValidate()
    {
        if (minInterval < 0f) minInterval = 0f;
        if (maxInterval < minInterval) maxInterval = minInterval;
        if (burstDuration < 0f) burstDuration = 0f;
        if (intensityJitter < 0f) intensityJitter = 0f;
        if (intensityJitter > 1f) intensityJitter = 1f;
        if (rangeJitter < 0f) rangeJitter = 0f;
        if (rangeJitter > 1f) rangeJitter = 1f;
    }
}