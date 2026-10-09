using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

/// <summary>
/// Writes the world-space footprint of every collider that matters for navigation to
/// <c>layout.csv</c> in the session folder: obstacles of both rooms, the outer walls,
/// the finish zones and the player start. The analysis script uses it to draw
/// trajectories on the map and to compute the shortest possible path (route efficiency).
///
/// Written after any maze mirroring, so coordinates match trajectory.csv directly.
/// Shapes are described from collider parameters, not from bounds, because the maze
/// room is still inactive at this point and inactive colliders have no valid bounds.
/// </summary>
public static class LayoutWriter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Write(Transform mapRoot, GameObject lab1, GameObject lab2,
        IEnumerable<Collider> trainingFinish, IEnumerable<Collider> mazeFinish, Vector3 playerStart)
    {
        var sb = new StringBuilder();
        sb.AppendLine("group,name,shape,x,z,yaw_deg,size_x,size_z,radius");
        sb.AppendLine(string.Join(",", "start", "player", "point", F(playerStart.x), F(playerStart.z), "0", "", "", ""));

        var finishSet = new HashSet<Collider>();
        foreach (var c in trainingFinish) { finishSet.Add(c); Append(sb, "finish_training", c); }
        foreach (var c in mazeFinish) { finishSet.Add(c); Append(sb, "finish_maze", c); }

        if (mapRoot)
        {
            foreach (var c in mapRoot.GetComponentsInChildren<Collider>(true))
            {
                if (finishSet.Contains(c)) continue;
                if (c.isTrigger) continue;                               // enlarged sound triggers
                if (c.GetComponentInParent<Canvas>()) continue;          // UI panels
                string group = "static";
                if (lab1 && c.transform.IsChildOf(lab1.transform)) group = "training";
                else if (lab2 && c.transform.IsChildOf(lab2.transform)) group = "maze";
                Append(sb, group, c);
            }
        }

        ResearchLogger.Instance.WriteFile("layout.csv", sb.ToString());
    }

    private static void Append(StringBuilder sb, string group, Collider c)
    {
        Transform t = c.transform;
        Vector3 s = t.lossyScale;
        float yaw = t.eulerAngles.y;

        switch (c)
        {
            case BoxCollider b:
            {
                Vector3 center = t.TransformPoint(b.center);
                float sx = Mathf.Abs(b.size.x * s.x), sz = Mathf.Abs(b.size.z * s.z);
                sb.AppendLine(string.Join(",", group, Csv(c.name), "box", F(center.x), F(center.z), F(yaw), F(sx), F(sz), ""));
                break;
            }
            case CapsuleCollider cap:
            {
                Vector3 center = t.TransformPoint(cap.center);
                float r = cap.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
                sb.AppendLine(string.Join(",", group, Csv(c.name), "circle", F(center.x), F(center.z), F(yaw), "", "", F(r)));
                break;
            }
            case SphereCollider sp:
            {
                Vector3 center = t.TransformPoint(sp.center);
                float r = sp.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
                sb.AppendLine(string.Join(",", group, Csv(c.name), "circle", F(center.x), F(center.z), F(yaw), "", "", F(r)));
                break;
            }
            default:
            {
                // Mesh or other: axis-aligned bounds are the best we can do.
                Bounds bd = c.bounds;
                sb.AppendLine(string.Join(",", group, Csv(c.name), "box", F(bd.center.x), F(bd.center.z), "0", F(bd.size.x), F(bd.size.z), ""));
                break;
            }
        }
    }

    private static string F(float v) => v.ToString("0.###", Inv);
    private static string Csv(string s) => s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
