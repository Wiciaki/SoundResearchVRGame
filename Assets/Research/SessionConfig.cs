using System;
using System.IO;
using UnityEngine;

/// <summary>
/// Per-session parameters read from persistentDataPath/session_config.json.
/// The experimenter edits this file between participants; no rebuild needed.
/// On Quest: adb push session_config.json /sdcard/Android/data/&lt;package&gt;/files/
/// (see Tools/Push-SessionConfig.ps1).
///
/// Experimental factors live here so that a condition is fully described by the
/// file and echoed into meta.json: sonification, spatialization, maze mirroring,
/// calibration and feedback settings.
/// </summary>
[Serializable]
public class SessionConfig
{
    public string participantId = "P000";
    public string condition = "default";
    public string notes = "";

    [Header("Logging")]
    public float trajectoryHz = 20f;

    [Header("Sound condition")]
    [Tooltip("continuous = steady noise; pulsed = noise bursts whose rate rises as the obstacle gets closer (parking-sensor style).")]
    public string sonification = "continuous";
    [Tooltip("Route sources through the spatializer plugin (HRTF) when one is selected in Project Settings > Audio. false = plain Unity stereo panning.")]
    public bool spatialize = true;
    [Tooltip("Pulse rate at soundMaxDistance (pulsed mode only).")]
    public float pulseMinHz = 1.5f;
    [Tooltip("Pulse rate at soundMinDistance (pulsed mode only).")]
    public float pulseMaxHz = 8f;

    [Header("Audio")]
    [Tooltip("white = flat spectrum (2023 stimulus); pink = -3 dB/octave, less hiss.")]
    public string noiseColor = "white";
    public int noiseSeed = 12345;
    [Range(0f, 1f)] public float noiseAmplitude = 0.5f;
    public bool randomizeNoisePhase = true;
    public float soundMinDistance = 1.2f;
    public float soundMaxDistance = 2.5f;

    [Header("Maze")]
    [Tooltip("Mirror the whole map left-right (counterbalances side bias). The player start is mirrored too.")]
    public bool mazeMirror = false;

    [Header("Procedure")]
    [Tooltip("Let the participant set the master volume on the intro screen (Y louder / X quieter on the left controller).")]
    public bool volumeCalibration = true;
    [Tooltip("Master volume (AudioListener.volume) at start; the fixed level when calibration is off.")]
    [Range(0.2f, 1f)] public float startVolume = 0.7f;
    [Tooltip("Vibrate the controller on the side of the obstacle when entering its zone during training.")]
    public bool trainingHaptics = true;
    [Tooltip("Same haptic cue in the measured maze (makes haptics an experimental factor).")]
    public bool mazeHaptics = false;
    [Tooltip("The confirm button is ignored on the training finish zone before this many seconds of training.")]
    public float minTrainingSeconds = 0f;
    [Tooltip("Push the XR Origin back when the head (physical walking, simulator) enters an obstacle; each push is logged as a contact.")]
    public bool headPushback = true;

    public const string SonificationContinuous = "continuous";
    public const string SonificationPulsed = "pulsed";

    public bool Pulsed => sonification == SonificationPulsed;

    public const string FileName = "session_config.json";

    public static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

    public static SessionConfig LoadOrCreate()
    {
        var cfg = new SessionConfig();
        try
        {
            if (File.Exists(FilePath))
            {
                JsonUtility.FromJsonOverwrite(File.ReadAllText(FilePath), cfg);
                Debug.Log($"[SessionConfig] Loaded {FilePath}");
            }
            else
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(cfg, true));
                Debug.LogWarning($"[SessionConfig] No config found, wrote defaults to {FilePath}");
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[SessionConfig] Failed to read/write config: {e.Message}");
        }

        if (string.IsNullOrWhiteSpace(cfg.participantId)) cfg.participantId = "P000";
        cfg.trajectoryHz = Mathf.Clamp(cfg.trajectoryHz, 1f, 90f);
        cfg.noiseAmplitude = Mathf.Clamp01(cfg.noiseAmplitude);
        if (cfg.soundMaxDistance <= cfg.soundMinDistance) cfg.soundMaxDistance = cfg.soundMinDistance + 0.1f;

        cfg.sonification = (cfg.sonification ?? "").Trim().ToLowerInvariant();
        if (cfg.sonification != SonificationContinuous && cfg.sonification != SonificationPulsed)
        {
            Debug.LogWarning($"[SessionConfig] Unknown sonification '{cfg.sonification}', using '{SonificationContinuous}'");
            cfg.sonification = SonificationContinuous;
        }
        cfg.noiseColor = (cfg.noiseColor ?? "").Trim().ToLowerInvariant();
        if (cfg.noiseColor != WhiteNoiseClip.White && cfg.noiseColor != WhiteNoiseClip.Pink)
        {
            Debug.LogWarning($"[SessionConfig] Unknown noiseColor '{cfg.noiseColor}', using '{WhiteNoiseClip.White}'");
            cfg.noiseColor = WhiteNoiseClip.White;
        }
        cfg.pulseMinHz = Mathf.Clamp(cfg.pulseMinHz, 0.2f, 20f);
        cfg.pulseMaxHz = Mathf.Clamp(cfg.pulseMaxHz, cfg.pulseMinHz, 20f);
        cfg.startVolume = Mathf.Clamp(cfg.startVolume, 0.2f, 1f);
        cfg.minTrainingSeconds = Mathf.Max(0f, cfg.minTrainingSeconds);
        return cfg;
    }
}
