using UnityEngine;
using System;
using System.Collections;

public class TTSManager : MonoBehaviour
{
    public static TTSManager Instance { get; private set; }

    /// <summary>Fires with the exact text every time Speak() is called - lets any scene's speech-bubble UI react without TTSManager knowing UI exists.</summary>
    public event Action<string> OnSpeak;

    [Header("Settings")]
    [Range(0.5f, 2f)]
    public float speechRate = 1f;
    [Range(0.5f, 2f)]
    public float pitch = 1f;

    [Tooltip("Off by default (per-scene setup). Tick this so speech survives scene transitions instead of getting cut off mid-utterance when the scene that created it unloads.")]
    public bool dontDestroyOnLoad = false;

    public bool debugLogs = true;

    private ITTS platformTTS;
    private Coroutine speakCoroutine;
    private bool initialized = false;

    public bool IsInitialized => initialized;

    public bool IsSpeaking
    {
        get
        {
            if (platformTTS == null)
                return false;
            return platformTTS.IsSpeaking;
        }
    }

    public void ShowCaption(string text)
    {
        if (!string.IsNullOrWhiteSpace(text)) OnSpeak?.Invoke(text);
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        if (dontDestroyOnLoad)
        {
            if (transform.parent != null)
            {
                Debug.LogWarning("[TTSManager] Had a parent, which breaks DontDestroyOnLoad. Detaching to scene root.");
                transform.SetParent(null);
            }

            DontDestroyOnLoad(gameObject);
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        if (platformTTS != null)
        {
            try
            {
                platformTTS.Shutdown();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[TTS] Shutdown failed: " + e.Message);
            }
        }
    }

    private void Initialize()
    {
        if (initialized)
            return;

#if UNITY_ANDROID && !UNITY_EDITOR
        platformTTS = gameObject.AddComponent<AndroidTTS>();
#else
        platformTTS = gameObject.AddComponent<WindowsTTS>();
#endif

        try
        {
            platformTTS.Initialize();
            platformTTS.SetRate(speechRate);
            platformTTS.SetPitch(pitch);
        }
        catch (Exception e)
        {
            Debug.LogError("[TTS] Initialization error:\n" + e);
        }

        initialized = true;

        if (debugLogs)
            Debug.Log("[TTS] Initialized");
    }

    /// <summary>
    /// Starts the platform TTS engine early without speaking. Android's engine
    /// starts asynchronously, so call this in a scene that loads before the
    /// first spoken line (e.g. the main menu) or at the start of a scene.
    /// </summary>
    public void Warmup()
    {
        if (!initialized)
            Initialize();
    }

    public void Speak(string message)
    {
        Speak(message, true);
    }

    public void Speak(string message, bool interrupt)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        if (!initialized)
            Initialize();

        if (interrupt)
            StopSpeaking();

        if (speakCoroutine != null)
            StopCoroutine(speakCoroutine);

        speakCoroutine = StartCoroutine(SpeakRoutine(message));
    }

    /// <summary>
    /// Speaks a message and waits until it finishes, with timeouts so a
    /// failing or silent TTS engine can never block the calling coroutine.
    /// </summary>
    public IEnumerator SpeakAndWait(string message, float maxSeconds = 8f)
    {
        if (string.IsNullOrWhiteSpace(message))
            yield break;

        Speak(message);

        float t = 0f;

        // Wait for speech to actually start (max 1.5s)
        while (!IsSpeaking && t < 1.5f)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }

        // Wait for it to finish (bounded)
        while (IsSpeaking && t < maxSeconds)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    IEnumerator SpeakRoutine(string message)
    {
        yield return null;

        if (debugLogs)
            Debug.Log("[TTS] " + message);

        OnSpeak?.Invoke(message);

        try
        {
            platformTTS.Speak(message);
        }
        catch (Exception e)
        {
            // A TTS failure must never stop the calling flow
            Debug.LogError("[TTS] Speak failed:\n" + e);
        }
    }

    public void StopSpeaking()
    {
        if (!initialized)
            return;

        if (speakCoroutine != null)
        {
            StopCoroutine(speakCoroutine);
            speakCoroutine = null;
        }

        try
        {
            platformTTS.Stop();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[TTS] Stop failed: " + e.Message);
        }
    }

    public void SetSpeechRate(float rate)
    {
        speechRate = Mathf.Clamp(rate, 0.5f, 2f);
        if (platformTTS != null)
            platformTTS.SetRate(speechRate);
    }

    public void SetPitch(float value)
    {
        pitch = Mathf.Clamp(value, 0.5f, 2f);
        if (platformTTS != null)
            platformTTS.SetPitch(pitch);
    }
}