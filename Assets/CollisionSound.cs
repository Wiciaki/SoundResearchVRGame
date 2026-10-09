using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drives the sound-emitting obstacles of one labyrinth and detects "zone entries":
/// the moment the participant comes within <c>soundMinDistance</c> of an obstacle
/// (full volume), with hysteresis out to <c>soundMaxDistance</c> (silence).
///
/// Each obstacle gets its own emitter object (the AudioSource serialized on the
/// obstacle is only a template and is disabled). Every frame the emitter is moved
/// to the point of the obstacle's physical collider nearest to the participant, at
/// ear height. So a long wall sounds equally loud along its whole face, a wide
/// cylinder is heard from its surface rather than its axis, and the distance the
/// rolloff uses is the real horizontal gap to the obstacle, not the gap to its centre
/// plus the vertical offset to the floor.
///
/// Every emitter plays the same procedurally generated noise, so there is no loop
/// seam. Each starts at a random phase so 200+ sources do not add up coherently.
///
/// Sonification (session_config.json):
///   continuous  steady noise, loudness by distance only (the 2023 behaviour)
///   pulsed      noise bursts; the burst rate rises from pulseMinHz at soundMaxDistance
///               to pulseMaxHz at soundMinDistance (parking-sensor metaphor)
///
/// Zone entries and exits are streamed to <see cref="ResearchLogger"/>; this class
/// keeps only the counters needed by the UI/summary.
/// </summary>
public class CollisionSound : MonoBehaviour
{
    [Header("Audio")]
    [Tooltip("Template sources. Leave empty to use every AudioSource under this object.")]
    [SerializeField] private AudioSource[] audioSources;

    [Header("Detection parameters (overridden by session_config.json when present)")]
    [SerializeField, Range(0.1f, 5f)] private float minDistance = 1.2f;
    [SerializeField, Range(1f, 10f)] private float maxDistance = 2.5f;

    private struct SoundSource
    {
        public Transform tf;        // the obstacle
        public Collider col;        // its physical collider
        public Transform emitter;   // runtime object carrying the playing AudioSource
        public AudioSource audio;
        public string name;
        public bool inside;
        public float phase;         // pulsed mode: 0..1 within the current burst cycle
        public bool pulsing;        // pulsed mode: volume is currently being modulated
    }

    /// <summary>The CollisionSound of the currently active labyrinth (null if none).</summary>
    public static CollisionSound Active { get; private set; }

    /// <summary>Number of zone entries since the last <see cref="ResetCounters"/>.</summary>
    public static int Counter { get; private set; }

    // Live readouts for the trajectory log
    public string NearestName { get; private set; } = "";
    public float NearestDistance { get; private set; } = float.NaN;
    public float NearestAzimuthDeg { get; private set; } = float.NaN;
    public int InsideCount { get; private set; }

    private Transform playerTf;
    private Transform headTf;
    private Transform emitterRoot;
    private readonly List<SoundSource> sources = new();
    private SessionConfig cfg;
    private bool initialised;

    private void OnEnable()
    {
        Active = this;
        HideInvisibleRenderers();
        if (emitterRoot) emitterRoot.gameObject.SetActive(true);
    }

    private bool renderersChecked;

    /// <summary>
    /// Obstacles meant to be invisible use a transparent material with alpha 0. A renderer
    /// with such a material still draws for the first frame after SetActive (and shows a
    /// placeholder while the editor compiles the shader), which reveals the maze layout for
    /// a split second. Disabling those renderers makes the invisibility independent of shaders.
    /// Runs in OnEnable, i.e. synchronously inside SetActive(true), before any rendering.
    /// </summary>
    private void HideInvisibleRenderers()
    {
        if (renderersChecked) return;
        renderersChecked = true;
        int hidden = 0;
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials;
            if (mats == null || mats.Length == 0) continue;
            bool invisible = true;
            foreach (var m in mats)
            {
                if (!m || !m.HasProperty("_BaseColor") && !m.HasProperty("_Color")) { invisible = false; break; }
                Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color;
                if (c.a > 0.001f) { invisible = false; break; }
            }
            if (invisible) { r.enabled = false; hidden++; }
        }
        if (hidden > 0) Debug.Log($"[{name}] {hidden} fully transparent renderers disabled");
    }

    private void OnDisable()
    {
        if (Active == this) Active = null;
        if (emitterRoot) emitterRoot.gameObject.SetActive(false);
        GameData.isHitting = false;
    }

    private void Start()
    {
        cfg = ResearchLogger.Instance.Config;
        minDistance = cfg.soundMinDistance;
        maxDistance = cfg.soundMaxDistance;

        playerTf = GameData.playerBody;
        if (!playerTf) playerTf = GameObject.Find("PlayerController")?.transform;
        if (!playerTf)
        {
            var cc = FindAnyObjectByType<CharacterController>();
            if (cc) playerTf = cc.transform;
        }
        if (!playerTf)
        {
            Debug.LogError($"[{name}] Player (CharacterController) not found", this);
            enabled = false;
            return;
        }

        headTf = GameData.playerHead;
        if (!headTf)
        {
            Debug.LogError($"[{name}] GameData.playerHead is not set (is GyroscopeDataReader on the camera?)", this);
            enabled = false;
            return;
        }

        if (audioSources == null || audioSources.Length == 0)
            audioSources = GetComponentsInChildren<AudioSource>(true);

        AudioClip noise = WhiteNoiseClip.Get(cfg.noiseSeed, cfg.noiseAmplitude, 4f, cfg.noiseColor);
        var rng = new System.Random(cfg.noiseSeed);
        float headY = headTf.position.y;

        emitterRoot = new GameObject(name + "_Emitters").transform;
        emitterRoot.SetParent(transform.parent, false);   // outside the (possibly mirrored) obstacle hierarchy

        foreach (var template in audioSources)
        {
            if (!template) continue;
            Collider col = PhysicalCollider(template.gameObject);
            if (!col)
            {
                Debug.LogWarning($"[{name}] {template.name} has an AudioSource but no Collider, skipped", template);
                continue;
            }

            // The serialized source stays as a silent template; a dedicated emitter does the playing.
            template.Stop();
            template.enabled = false;

            var go = new GameObject(template.gameObject.name);
            go.transform.SetParent(emitterRoot, false);
            var p = template.transform.position;
            go.transform.position = new Vector3(p.x, headY, p.z);

            var src = go.AddComponent<AudioSource>();
            src.clip = noise;
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.spatialize = cfg.spatialize;   // effective only when a spatializer plugin is selected
            src.dopplerLevel = 0f;             // no pitch wobble on a noise source while walking
            src.spread = 0f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = minDistance;
            src.maxDistance = maxDistance;
            src.priority = template.priority;
            src.volume = 1f;
            src.Play();
            if (cfg.randomizeNoisePhase)
                src.timeSamples = rng.Next(noise.samples);

            sources.Add(new SoundSource
            {
                tf = template.transform,
                col = col,
                emitter = go.transform,
                audio = src,
                name = template.gameObject.name,
                inside = false,
                phase = (float)rng.NextDouble(),
                pulsing = false
            });
        }

        if (sources.Count == 0)
            Debug.LogWarning($"[{name}] No valid AudioSource with Collider found.", this);

        initialised = true;
    }

    /// <summary>The non-trigger collider of an obstacle (the prefab also has an enlarged trigger).</summary>
    private static Collider PhysicalCollider(GameObject go)
    {
        Collider any = null;
        foreach (var c in go.GetComponents<Collider>())
        {
            if (!c.isTrigger) return c;
            any ??= c;
        }
        return any;
    }

    private void Update()
    {
        if (!initialised) return;

        // Use the HEAD for everything horizontal. The XR Origin root (playerTf) only moves with
        // stick locomotion; physical walking and the device simulator move the camera inside
        // the tracking space while the root stays put. The root supplies only the floor height.
        Vector3 headPos = headTf.position;
        float headY = headPos.y;
        float bodyY = playerTf.position.y;
        Vector3 probe = new Vector3(headPos.x, bodyY, headPos.z);
        int insideCount = 0;
        float bestDist = float.PositiveInfinity;
        int bestIdx = -1;
        bool pulsed = cfg.Pulsed;
        float dt = Time.unscaledDeltaTime;

        for (int i = 0; i < sources.Count; i++)
        {
            SoundSource src = sources[i];
            bool changed = false;

            // The prefab places obstacles at arbitrary heights and relies on this script to
            // bring them to the player's level, so the collider is where the body is.
            Vector3 op = src.tf.position;
            if (Mathf.Abs(op.y - bodyY) > 0.01f)
                src.tf.position = new Vector3(op.x, bodyY, op.z);

            // Nearest point of the obstacle to the participant (horizontal): distance for the
            // zone logic, and (at ear height) the position the sound comes from.
            Vector3 closest = src.col.ClosestPoint(probe);
            float dist = Vector3.Distance(new Vector3(closest.x, 0f, closest.z), new Vector3(probe.x, 0f, probe.z));
            Vector3 emitterPos = new Vector3(closest.x, headY, closest.z);
            src.emitter.position = emitterPos;

            if (dist < bestDist) { bestDist = dist; bestIdx = i; }

            if (!src.inside && dist <= minDistance)
            {
                src.inside = true;
                changed = true;
                Counter++;
                float az = Azimuth(emitterPos);
                ResearchLogger.Instance.LogZoneEnter(src.name, az, emitterPos);
                if (HapticsEnabled) HapticCue.Side(az);
            }
            else if (src.inside && dist > maxDistance)
            {
                src.inside = false;
                changed = true;
                ResearchLogger.Instance.LogZoneExit(src.name, emitterPos);
            }

            if (src.inside) insideCount++;

            if (pulsed)
            {
                // Modulate only sources that can be heard; others keep volume 1 (silenced by rolloff).
                if (dist < maxDistance + 0.5f)
                {
                    float t = Mathf.InverseLerp(minDistance, maxDistance, dist);
                    float rate = Mathf.Lerp(cfg.pulseMaxHz, cfg.pulseMinHz, t);
                    src.phase = Mathf.Repeat(src.phase + rate * dt, 1f);
                    float env = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * src.phase));
                    src.audio.volume = env * env;
                    src.pulsing = true;
                    changed = true;
                }
                else if (src.pulsing)
                {
                    src.audio.volume = 1f;
                    src.pulsing = false;
                    changed = true;
                }
            }

            if (changed) sources[i] = src;
        }

        InsideCount = insideCount;
        GameData.isHitting = insideCount > 0;

        if (bestIdx >= 0)
        {
            NearestName = sources[bestIdx].name;
            NearestDistance = bestDist;
            NearestAzimuthDeg = Azimuth(sources[bestIdx].emitter.position);
        }
        else
        {
            NearestName = "";
            NearestDistance = float.NaN;
            NearestAzimuthDeg = float.NaN;
        }
    }

    private bool HapticsEnabled =>
        ResearchLogger.Instance.Stage == "training" ? cfg.trainingHaptics : cfg.mazeHaptics;

    /// <summary>Signed horizontal angle from head forward to the point: negative = left, positive = right.</summary>
    private float Azimuth(Vector3 worldPoint)
    {
        Vector3 fwd = Vector3.ProjectOnPlane(headTf.forward, Vector3.up);
        Vector3 to = Vector3.ProjectOnPlane(worldPoint - headTf.position, Vector3.up);
        if (fwd.sqrMagnitude < 1e-6f || to.sqrMagnitude < 1e-6f) return 0f;
        return Vector3.SignedAngle(fwd, to, Vector3.up);
    }

    public static void ResetCounters()
    {
        Counter = 0;
    }
}
