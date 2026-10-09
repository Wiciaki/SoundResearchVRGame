using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Intro-screen loudness calibration. A reference obstacle sound plays
/// <c>soundMinDistance</c> in front of the participant (the loudest level they will
/// hear in the maze) and the left controller adjusts the master volume:
/// Y = louder, X = quieter (editor: = and -). Every change and the final value are
/// logged, so the chosen level is a per-participant covariate.
/// </summary>
public sealed class VolumeCalibration : MonoBehaviour
{
    public const string UpBinding = "<XRController>{LeftHand}/secondaryButton";   // Y
    public const string DownBinding = "<XRController>{LeftHand}/primaryButton";   // X
    public const float Step = 0.05f, Min = 0.2f, Max = 1f;

    private InputAction up, down;
    private AudioSource reference;
    private int changes;

    public static VolumeCalibration Begin(GameObject host, Transform head, SessionConfig cfg)
    {
        var c = host.AddComponent<VolumeCalibration>();
        c.CreateReference(head, cfg);
        return c;
    }

    private void Awake()
    {
        up = new InputAction("VolumeUp", InputActionType.Button, UpBinding);
        down = new InputAction("VolumeDown", InputActionType.Button, DownBinding);
#if UNITY_EDITOR
        up.AddBinding("<Keyboard>/equals");
        down.AddBinding("<Keyboard>/minus");
#endif
        up.Enable();
        down.Enable();
    }

    private void CreateReference(Transform head, SessionConfig cfg)
    {
        Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;

        var go = new GameObject("CalibrationSource");
        go.transform.position = head.position + fwd * cfg.soundMinDistance;
        reference = go.AddComponent<AudioSource>();
        reference.clip = WhiteNoiseClip.Get(cfg.noiseSeed, cfg.noiseAmplitude, 4f, cfg.noiseColor);
        reference.loop = true;
        reference.playOnAwake = false;
        reference.spatialBlend = 1f;
        reference.spatialize = cfg.spatialize;
        reference.dopplerLevel = 0f;
        reference.spread = 0f;
        reference.rolloffMode = AudioRolloffMode.Linear;
        reference.minDistance = cfg.soundMinDistance;
        reference.maxDistance = cfg.soundMaxDistance;
        reference.Play();

        ResearchLogger.Instance.LogEvent("calibration_start", "", "", AudioListener.volume, go.transform.position);
    }

    private void Update()
    {
        float delta = 0f;
        if (up.WasPressedThisFrame()) delta += Step;
        if (down.WasPressedThisFrame()) delta -= Step;
        if (delta == 0f) return;

        float v = Mathf.Clamp(Mathf.Round((AudioListener.volume + delta) / Step) * Step, Min, Max);
        if (Mathf.Approximately(v, AudioListener.volume)) return;
        AudioListener.volume = v;
        changes++;
        ResearchLogger.Instance.LogEvent("volume_change", delta > 0 ? "up" : "down", "", v);
    }

    /// <summary>Stop the reference sound, log the final level and remove the component.</summary>
    public void End()
    {
        ResearchLogger.Instance.LogEvent("calibration_end", "", $"changes={changes}", AudioListener.volume);
        if (reference) Destroy(reference.gameObject);
        Destroy(this);
    }

    private void OnDestroy()
    {
        up?.Dispose();
        down?.Dispose();
        if (reference) Destroy(reference.gameObject);
    }
}
