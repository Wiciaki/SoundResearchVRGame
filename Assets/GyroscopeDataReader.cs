using UnityEngine;

/// <summary>
/// Sits on the XR camera (head). Publishes the head transform for the other
/// scripts; the actual pose sampling is done by <see cref="ResearchLogger"/>
/// at a fixed rate with timestamps, in trajectory.csv.
/// (Class name kept so the existing scene reference stays valid.)
/// </summary>
public class GyroscopeDataReader : MonoBehaviour
{
    private void Awake()
    {
        GameData.playerHead = transform;
    }

    private void OnDestroy()
    {
        if (GameData.playerHead == transform) GameData.playerHead = null;
    }
}
