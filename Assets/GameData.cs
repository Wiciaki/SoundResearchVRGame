using UnityEngine;

/// <summary>Shared runtime references between the research scripts.</summary>
public static class GameData
{
    /// <summary>XR camera transform (set by GyroscopeDataReader on the camera).</summary>
    public static Transform playerHead;

    /// <summary>CharacterController transform (set by SimpleCapsuleWithStickMovement).</summary>
    public static Transform playerBody;

    /// <summary>True while the player is inside the sound zone of at least one obstacle.</summary>
    public static bool isHitting;
}
