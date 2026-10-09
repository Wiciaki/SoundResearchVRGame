using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Logs real physical contacts of the player's CharacterController with obstacles.
/// This is separate from "zone_enter" (coming within soundMinDistance of a source):
/// zone_enter measures how close the participant got, contact measures an actual bump.
/// Added at runtime by SimpleCapsuleWithStickMovement; must live on the CharacterController object.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PhysicalContactLogger : MonoBehaviour
{
    [Tooltip("Seconds before the same collider can be logged again (sliding along a wall is one contact).")]
    public float perColliderCooldown = 1.0f;

    [Tooltip("Surface normals pointing up more than this are treated as floor and ignored.")]
    public float floorNormalY = 0.7f;

    private readonly Dictionary<Collider, double> lastHit = new();

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (!hit.collider || hit.normal.y > floorNormalY) return;

        var logger = ResearchLogger.Instance;
        double now = logger.Now;
        bool seen = lastHit.TryGetValue(hit.collider, out double t);
        lastHit[hit.collider] = now;
        if (seen && now - t < perColliderCooldown) return;

        float az = float.NaN;
        var head = GameData.playerHead;
        if (head)
        {
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            Vector3 to = Vector3.ProjectOnPlane(hit.point - head.position, Vector3.up);
            if (fwd.sqrMagnitude > 1e-6f && to.sqrMagnitude > 1e-6f)
                az = Vector3.SignedAngle(fwd, to, Vector3.up);
        }

        logger.LogContact(hit.collider.name, hit.point, az);
    }
}
