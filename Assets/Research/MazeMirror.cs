using UnityEngine;
using TMPro;

/// <summary>
/// Mirrors the whole map left-right at runtime (condition <c>mazeMirror</c>).
/// A mirrored maze has identical difficulty but swaps every left turn for a right
/// turn, which counterbalances side bias in zone_enter left/right counts and in
/// the spatial-perception questionnaire items.
///
/// Implementation: the map is re-parented under a pivot scaled (-1, 1, 1) placed on
/// the plane x = centre of the map, so the outer walls land on themselves and the
/// floor still covers everything. Text panels get their x scale flipped back so
/// they stay readable. The player start is reflected across the same plane.
/// Analysis can un-mirror positions with x2 = 2 * mirrorPlaneX - x and yaw2 = -yaw.
/// </summary>
public static class MazeMirror
{
    /// <returns>World x of the mirror plane.</returns>
    public static float Apply(Transform map, Transform player)
    {
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        foreach (var col in map.GetComponentsInChildren<Collider>(true))
        {
            if (col.GetComponentInParent<Canvas>()) continue;   // UI panels sit at odd places
            float x = col.transform.position.x;
            if (x < min) min = x;
            if (x > max) max = x;
        }
        float cx = float.IsInfinity(min) ? map.position.x : 0.5f * (min + max);

        var pivot = new GameObject("MirrorPivot").transform;
        pivot.SetParent(map.parent, false);
        pivot.position = new Vector3(cx, 0f, 0f);
        pivot.rotation = Quaternion.identity;
        map.SetParent(pivot, true);
        pivot.localScale = new Vector3(-1f, 1f, 1f);

        foreach (var text in map.GetComponentsInChildren<TMP_Text>(true))
        {
            var s = text.rectTransform.localScale;
            s.x = -s.x;
            text.rectTransform.localScale = s;
        }

        if (player)
        {
            Vector3 p = player.position;
            player.position = new Vector3(2f * cx - p.x, p.y, p.z);
            Vector3 e = player.eulerAngles;
            player.rotation = Quaternion.Euler(e.x, -e.y, -e.z);
        }

        Debug.Log($"[MazeMirror] Map mirrored about x = {cx:0.##}");
        return cx;
    }
}
