using UnityEngine;

#if UNITY_ANDROID && !UNITY_EDITOR
using System;
#endif

public class AndroidTTS : MonoBehaviour, ITTS
{
    private volatile bool initialized = false;
    private bool speaking = false; // used by the non-Android fallback only

#if UNITY_ANDROID && !UNITY_EDITOR

    private AndroidJavaObject textToSpeech;
    private AndroidJavaObject activity;

    private volatile bool initFailed = false;
    private bool settingsApplied = false;

    // Rate/pitch/message requested before the engine finished starting up.
    // Android's TTS engine initializes asynchronously, so anything called
    // before onInit() would otherwise be silently dropped.
    private float rate = 1f;
    private float pitch = 1f;
    private string pendingMessage;

    // Java's isSpeaking() can briefly be false right after speak(), so we
    // treat the first moments after a speak call as "speaking".
    private float lastSpeakTime = -10f;
    private const float StartGraceSeconds = 0.3f;

#endif

    public bool IsSpeaking
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR

            if (initFailed)
                return false;

            // Waiting for the engine to start counts as "about to speak"
            if (!initialized || textToSpeech == null)
                return pendingMessage != null;

            if (Time.unscaledTime - lastSpeakTime < StartGraceSeconds)
                return true;

            try
            {
                return textToSpeech.Call<bool>("isSpeaking");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AndroidTTS] isSpeaking failed: " + e.Message);
                return false;
            }

#else
            return speaking;
#endif
        }
    }

    public void Initialize()
    {
#if UNITY_ANDROID && !UNITY_EDITOR

        try
        {
            AndroidJavaClass unityPlayer =
                new AndroidJavaClass("com.unity3d.player.UnityPlayer");

            activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");

            textToSpeech = new AndroidJavaObject(
                "android.speech.tts.TextToSpeech",
                activity,
                new TTSInitListener(this)
            );
        }
        catch (Exception e)
        {
            initFailed = true;
            Debug.LogError("Android TTS initialization failed:\n" + e);
        }

#else

        initialized = true;

#endif
    }

    public void Speak(string message)
    {
#if UNITY_ANDROID && !UNITY_EDITOR

        if (initFailed || string.IsNullOrWhiteSpace(message))
            return;

        // Engine not ready yet: remember the message and say it as soon as it is
        if (!initialized || textToSpeech == null)
        {
            pendingMessage = message;
            return;
        }

        SpeakNow(message);

#else

        Debug.Log("[AndroidTTS] " + message);

#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR

    private void SpeakNow(string message)
    {
        try
        {
            // QUEUE_FLUSH = 0. An empty Bundle avoids passing a null argument
            // through JNI, which can make method lookup fail.
            using (AndroidJavaObject bundle = new AndroidJavaObject("android.os.Bundle"))
            {
                textToSpeech.Call<int>("speak", message, 0, bundle, "BraillePlaySpeech");
            }

            lastSpeakTime = Time.unscaledTime;
        }
        catch (Exception e)
        {
            Debug.LogError("[AndroidTTS] speak failed:\n" + e);
        }
    }

    private void Update()
    {
        if (initFailed)
        {
            pendingMessage = null;
            return;
        }

        if (!initialized || textToSpeech == null)
            return;

        // Runs once on the main thread after the engine reports ready
        if (!settingsApplied)
        {
            settingsApplied = true;
            ApplyLanguageAndVoiceSettings();
        }

        if (pendingMessage != null)
        {
            string message = pendingMessage;
            pendingMessage = null;
            SpeakNow(message);
        }
    }

    private void ApplyLanguageAndVoiceSettings()
    {
        try
        {
            using (AndroidJavaClass locale = new AndroidJavaClass("java.util.Locale"))
            using (AndroidJavaObject us = locale.GetStatic<AndroidJavaObject>("US"))
            {
                textToSpeech.Call<int>("setLanguage", us);
            }

            textToSpeech.Call<int>("setSpeechRate", rate);
            textToSpeech.Call<int>("setPitch", pitch);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[AndroidTTS] Applying settings failed: " + e.Message);
        }
    }

#endif

    public void Stop()
    {
#if UNITY_ANDROID && !UNITY_EDITOR

        pendingMessage = null;
        lastSpeakTime = -10f;

        if (textToSpeech != null && initialized)
        {
            try
            {
                // stop() returns int, so it must be called as Call<int>
                textToSpeech.Call<int>("stop");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AndroidTTS] stop failed: " + e.Message);
            }
        }

#endif

        speaking = false;
    }

    public void Shutdown()
    {
#if UNITY_ANDROID && !UNITY_EDITOR

        pendingMessage = null;

        if (textToSpeech != null)
        {
            try
            {
                textToSpeech.Call<int>("stop");
                textToSpeech.Call("shutdown"); // returns void
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AndroidTTS] shutdown failed: " + e.Message);
            }

            textToSpeech.Dispose();
            textToSpeech = null;
        }

#endif

        speaking = false;
    }

    public void SetRate(float value)
    {
#if UNITY_ANDROID && !UNITY_EDITOR

        rate = value;

        if (initialized && textToSpeech != null)
        {
            try { textToSpeech.Call<int>("setSpeechRate", rate); }
            catch (Exception e) { Debug.LogWarning("[AndroidTTS] setSpeechRate failed: " + e.Message); }
        }

#endif
    }

    public void SetPitch(float value)
    {
#if UNITY_ANDROID && !UNITY_EDITOR

        pitch = value;

        if (initialized && textToSpeech != null)
        {
            try { textToSpeech.Call<int>("setPitch", pitch); }
            catch (Exception e) { Debug.LogWarning("[AndroidTTS] setPitch failed: " + e.Message); }
        }

#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR

    // Called from the Android callback thread: only flip flags here.
    // The actual Java calls happen in Update() on Unity's main thread.
    public void OnInitialized()
    {
        initialized = true;
        Debug.Log("Android TTS Ready");
    }

    public void OnInitFailed()
    {
        initFailed = true;
        Debug.LogError("Android TTS failed to initialize.");
    }

    private class TTSInitListener : AndroidJavaProxy
    {
        private AndroidTTS owner;

        public TTSInitListener(AndroidTTS owner)
            : base("android.speech.tts.TextToSpeech$OnInitListener")
        {
            this.owner = owner;
        }

        public void onInit(int status)
        {
            if (status == 0)
                owner.OnInitialized();
            else
                owner.OnInitFailed();
        }
    }

#endif
}