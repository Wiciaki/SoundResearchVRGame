using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Keeps the participant's head out of obstacles.
///
/// The CharacterController only resolves collisions for stick locomotion (it calls
/// Move). Physical walking, leaning, and the XR Device Simulator move the camera
/// inside the tracking space, so the head can pass straight through walls. This
/// component probes a capsule under the head every frame and, when it overlaps an
/// obstacle, shifts the whole XR Origin by the penetration vector, which pushes the
/// head back out. Each push is logged as a physical contact.
/// Added at runtime by SimpleCapsuleWithStickMovement (config: headPushback).
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class HeadCollisionPushback : MonoBehaviour
{
    [Tooltip("Radius of the probe capsule around the head column.")]
    public float radius = 0.2f;
    [Tooltip("Probe starts this high above the floor so steps and the floor itself are ignored.")]
    public float bottomOffset = 0.3f;
    [Tooltip("Seconds before the same collider is logged again.")]
    public float perColliderCooldown = 1.0f;

    private CharacterController cc;
    private CapsuleCollider probe;
    private readonly Collider[] hits = new Collider[32];
    private readonly Dictionary<Collider, double> lastLogged = new();

    private void Awake()
    {
        cc = GetComponent<CharacterController>();
        var go = new GameObject("HeadProbe");
        go.transform.SetParent(transform, false);
        probe = go.AddComponent<CapsuleCollider>();
        probe.isTrigger = true;     // never touches the CharacterController
        probe.direction = 1;        // Y axis
        probe.radius = radius;
        // Must stay enabled: ComputePenetration only works for colliders that exist in the
        // physics scene. Being a static trigger on the player it generates no events.
        probe.enabled = true;
    }

    private void LateUpdate()
    {
        var head = GameData.playerHead;
        if (!head) return;

        float floorY = transform.position.y;
        float bottom = floorY + bottomOffset;
        float top = head.position.y + 0.1f;
        if (top - bottom < 2f * radius) return;

        Vector3 p1 = new Vector3(head.position.x, bottom + radius, head.position.z);
        Vector3 p2 = new Vector3(head.position.x, top - radius, head.position.z);
        int n = Physics.OverlapCapsuleNonAlloc(p1, p2, radius, hits, ~0, QueryTriggerInteraction.Ignore);
        if (n == 0) return;

        probe.height = top - bottom;
        probe.radius = radius;
        Vector3 probePos = new Vector3(head.position.x, 0.5f * (bottom + top), head.position.z);

        Vector3 push = Vector3.zero;
        double now = ResearchLogger.Instance.Now;
        for (int i = 0; i < n; i++)
        {
            var c = hits[i];
            if (!c || c == cc || c.transform.IsChildOf(transform)) continue;
            if (!Physics.ComputePenetration(probe, probePos, Quaternion.identity,
                    c, c.transform.position, c.transform.rotation, out Vector3 dir, out float dist))
                continue;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-8f) continue;
            push += dir.normalized * dist;

            if (!lastLogged.TryGetValue(c, out double t) || now - t >= perColliderCooldown)
            {
                lastLogged[c] = now;
                float az = float.NaN;
                Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
                Vector3 to = -dir;
                if (fwd.sqrMagnitude > 1e-6f) az = Vector3.SignedAngle(fwd, to, Vector3.up);
                ResearchLogger.Instance.LogContact(c.name, head.position - dir * radius, az);
            }
        }

        if (push.sqrMagnitude > 1e-8f)
            transform.position += push;
    }
}
