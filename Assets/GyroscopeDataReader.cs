
using System.Text;
using UnityEngine;
using UnityEngine.XR;

public class GyroscopeDataReader : MonoBehaviour
{
    private bool headDevice;
    private float timer = 0;
    private float frequency = 1f;

    void Awake()
    {
        GameData.playerHead = transform;
        headDevice = true;

        if (GameData.dataGyroscope == null)
            GameData.dataGyroscope = new();
    }

    void Update()
    {
        if(GameData.isHitting && timer <= 0)
                    timer = frequency;

        if (!headDevice) return;

        if (headDevice)
        {
            if (timer >= 0)
            {
                timer -= Time.deltaTime;
                if (timer <= 0)
                {
                    GameData.gyroscope = transform.rotation.eulerAngles;
                    GameData.dataGyroscope.AppendLine($"{transform.rotation.eulerAngles}");

                    timer = frequency;
                }
            }
            GameData.playerHeadPosition = transform.position;
        }
    }
}
