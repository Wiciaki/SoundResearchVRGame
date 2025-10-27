using Oculus.Interaction;
using Oculus.Platform.Samples.VrHoops;
using System.Text;
using UnityEngine;
using UnityEngine.XR;

public class GyroscopeDataReader : MonoBehaviour
{
    private InputDevice headDevice;
    private float timer = 0;
    private float frequency = 1f;

    void Start()
    {
        GameData.data = new StringBuilder();
        var devices = new System.Collections.Generic.List<InputDevice>();
        InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.HeadMounted, devices);
        if (devices.Count > 0)
        {
            headDevice = devices[0];
        }
        else
        {
            Debug.LogError("Not found VR!");
        }

        GameData.playerHead = transform;
    }

    void Update()
    {
        if (!headDevice.isValid) return;

        if (headDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rotation))
        {
            if (timer >= 0)
            {
                timer -= Time.deltaTime;
                if (timer <= 0)
                {
                    GameData.gyroscope = rotation.eulerAngles;
                    GameData.data.AppendLine($"{rotation.eulerAngles}");

                    timer = frequency;
                }
            }
            GameData.playerHeadPosition = transform.position;
        }
    }
}
