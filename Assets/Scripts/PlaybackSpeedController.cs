using System;
using UnityEngine;

/// <summary>
/// Global playback-speed controller for the braille controller's speed pot.
/// The ESP32 sends one key per pot position:
///   7 = level 1, 8 = level 2, 9 = level 3, 0 = level 4, - = level 5
/// This script creates itself when the game starts, survives scene changes,
/// and sets AudioSource.pitch on every AudioSource in the scene.
/// No setup needed: just put this file anywhere in Assets.
/// </summary>
public class PlaybackSpeedController : MonoBehaviour
{
    public static PlaybackSpeedController Instance { get; private set; }

    /// <summary>Current speed multiplier (1 = normal). Read it from any script.</summary>
    public static float CurrentSpeed { get; private set; } = 1f;

    /// <summary>Fires whenever the speed changes (argument = new speed).</summary>
    public static event Action<float> OnSpeedChanged;

    [Header("Speed per pot position (levels 1..5)")]
    // Level 1 = Normal, 2 = 1.5x, 3 = 2x, 4 = 2.5x, 5 = 3x
    // NOTE: Unity's AudioSource.pitch is capped at 3, so 3x is the maximum (see MaxSourcePitch).
    [SerializeField] private float[] speeds = { 1f, 1.5f, 2f, 2.5f, 3f };
    [SerializeField] private int startIndex = 0;

    private const float MaxSourcePitch = 3f;

    [Header("Options")]
    [Tooltip("If off, the dot/letter sounds played by BrailleMapping stay at normal speed.")]
    [SerializeField] private bool affectBrailleInputSounds = true;

    [Tooltip("How often (seconds) to re-apply the speed to new or reset AudioSources.")]
    [SerializeField] private float rescanInterval = 0.5f;

    private float nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;
        new GameObject("PlaybackSpeedController").AddComponent<PlaybackSpeedController>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        CurrentSpeed = speeds[Mathf.Clamp(startIndex, 0, speeds.Length - 1)];
    }

    private void Update()
    {
        int level = ReadSpeedKey();

        if (level >= 0 && level < speeds.Length)
        {
            float newSpeed = speeds[level];

            if (!Mathf.Approximately(newSpeed, CurrentSpeed))
            {
                CurrentSpeed = newSpeed;
                OnSpeedChanged?.Invoke(CurrentSpeed);
            }

            ApplyToAll();
        }

        // Catch AudioSources that appear later (temp panned sounds, new scenes)
        // or whose pitch was reset by other scripts.
        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + rescanInterval;
            ApplyToAll();
        }
    }

    private void ApplyToAll()
    {
        // On Unity older than 2021.3.18 use FindObjectsOfType<AudioSource>() instead.
        foreach (AudioSource s in FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
        {
            if (!affectBrailleInputSounds && IsBrailleInputSource(s))
                continue;

            s.pitch = Mathf.Min(CurrentSpeed, MaxSourcePitch);
        }
    }

    private static bool IsBrailleInputSource(AudioSource s)
    {
        BrailleMapping bm = BrailleMapping.Instance;
        if (bm == null) return false;

        // BrailleMapping's own source and the TempPannedAudio children it creates
        return s == bm.audioSource || s.transform.IsChildOf(bm.transform);
    }

    private static int ReadSpeedKey()
    {
        if (Input.GetKeyDown(KeyCode.Alpha7)) return 0;
        if (Input.GetKeyDown(KeyCode.Alpha8)) return 1;
        if (Input.GetKeyDown(KeyCode.Alpha9)) return 2;
        if (Input.GetKeyDown(KeyCode.Alpha0)) return 3;
        if (Input.GetKeyDown(KeyCode.Minus)) return 4;
        return -1;
    }
}