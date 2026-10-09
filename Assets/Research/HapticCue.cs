using UnityEngine.XR;

/// <summary>
/// Minimal controller vibration through the XR input subsystem (works with OpenXR on Quest).
/// Used as training feedback: the controller on the side of the obstacle buzzes.
/// </summary>
public static class HapticCue
{
    /// <summary>Buzz the controller on the side given by the azimuth (negative = left). Near zero buzzes both.</summary>
    public static void Side(float azimuthDeg, float amplitude = 0.6f, float seconds = 0.15f)
    {
        if (float.IsNaN(azimuthDeg) || (azimuthDeg >= -10f && azimuthDeg <= 10f))
        {
            Pulse(XRNode.LeftHand, amplitude, seconds);
            Pulse(XRNode.RightHand, amplitude, seconds);
        }
        else if (azimuthDeg < 0f) Pulse(XRNode.LeftHand, amplitude, seconds);
        else Pulse(XRNode.RightHand, amplitude, seconds);
    }

    public static void Pulse(XRNode node, float amplitude, float seconds)
    {
        var device = InputDevices.GetDeviceAtXRNode(node);
        if (!device.isValid) return;
        if (device.TryGetHapticCapabilities(out HapticCapabilities caps) && caps.supportsImpulse)
            device.SendHapticImpulse(0, amplitude, seconds);
    }
}
