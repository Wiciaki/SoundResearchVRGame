using System.Collections.Generic;
using System.Text;
using UnityEngine;

public class CollisionSound : MonoBehaviour
{
    [Header("Audio")]
    [SerializeField] private AudioSource[] audioSources;

    [Header("Detection parameters")]
    [SerializeField, Range(0.1f, 5f)] private float minDistance = 1.2f;
    [SerializeField, Range(1f, 10f)] private float maxDistance = 2.5f;

    [Header("Direction Login")]
    [SerializeField, Range(1, 30)] private int directionSamples = 10;
    [SerializeField, Range(0.1f, 2f)] private float sampleInterval = 0.5f;

    private struct SoundSource
    {
        public GameObject go;
        public Transform tf;
        public Collider col;
        public AudioSource audio;
        public bool wasInside;
    }

    private struct ActiveSample
    {
        public int sourceIndex;
        public float timer;
        public int remainingSamples;
    }

    private Transform playerTf;
    private Transform headTf;
    private readonly List<SoundSource> sources = new();
    private readonly List<ActiveSample> activeSamples = new();
    private readonly HashSet<int> insideThisFrame = new();

    public static readonly StringBuilder Collisions = new();
    public static readonly StringBuilder HitSide = new();
    public static int Counter;

    private void Start()
    {
        if (audioSources == null || audioSources.Length == 0)
        {
            Debug.LogError($"[{name}] No AudioSource in the array!", this);
            enabled = false;
            return;
        }

        playerTf = GameObject.Find("PlayerController")?.transform;
        if (!playerTf)
        {
            Debug.LogError("PlayerController not found");
            enabled = false;
            return;
        }

        headTf = GameData.playerHead;
        if (!headTf)
        {
            Debug.LogError("GameData.playerHead is not set");
            enabled = false;
            return;
        }

        for (int i = 0; i < audioSources.Length; i++)
        {
            var src = audioSources[i];
            if (!src) continue;
            var col = src.GetComponent<Collider>();

            src.spatialBlend = 1f;
            src.minDistance = minDistance;
            src.maxDistance = maxDistance;
            src.Play();

            sources.Add(new SoundSource
            {
                go = src.gameObject,
                tf = src.transform,
                col = col,
                audio = src,
                wasInside = false
            });
        }

        for (int i = 0; i < sources.Count; i++)
        {
            SoundSource src = sources[i];

            if (!Mathf.Approximately(src.tf.position.y, GameData.playerHead.position.y))
                src.tf.position = new Vector3(src.tf.position.x, GameData.playerHead.position.y, src.tf.position.z);
        }

        if (sources.Count == 0)
        {
            Debug.LogWarning($"[{name}] No valid AudioSource found from non-trigger Collider.");
        }
    }

    private void Update()
    {
        if (!SimpleCapsuleWithStickMovement.isMeasuring) return;

        var playerPos = playerTf.position;
        insideThisFrame.Clear();

        // ----------------------------------------------------------
        // 1. Collision check
        // ----------------------------------------------------------
        for (int i = 0; i < sources.Count; i++)
        {
            SoundSource src = sources[i];

            // Match Y to player
            if (!Mathf.Approximately(src.tf.position.y, playerPos.y))
                src.tf.position = new Vector3(src.tf.position.x, playerPos.y, src.tf.position.z);

            float dist = Vector3.Distance(src.col.ClosestPoint(playerPos), playerPos);
            int id = src.go.GetInstanceID();

            bool isInside = dist <= minDistance;
            if (isInside)
            {
                GameData.isHitting = true;
                insideThisFrame.Add(id);

                if (!src.wasInside)
                {
                    src.wasInside = true;
                    sources[i] = src;
                    RegisterNewCollision(i);
                }
            }
            else if (dist > maxDistance && src.wasInside)
            {
                GameData.isHitting = false;

                src.wasInside = false;
                sources[i] = src;
            }
        }
    }

    private void RegisterNewCollision(int sourceIndex)
    {
        SoundSource src = sources[sourceIndex];
        Counter++;
        Collisions.AppendLine($"Collision with {src.go.name}");
        LogSide(src.go.name, src.tf.position);

        activeSamples.Add(new ActiveSample
        {
            sourceIndex = sourceIndex,
            timer = 1f,
            remainingSamples = directionSamples
        });
    }

    private void LogSide(string name, Vector3 sourcePos)
    {
        Vector3 forward = headTf.forward;
        Vector3 toSrc = (sourcePos - headTf.position).normalized;
        float side = Vector3.Cross(forward, toSrc).y;

        string sideText = side > 0.01f ? "Left" : (side < -0.01f ? "Right" : "Center");
        HitSide.AppendLine($"Hit: {name} side: {sideText}");
    }

    public static void ResetLogs()
    {
        Collisions.Clear();
        HitSide.Clear();
        Counter = 0;
    }
}