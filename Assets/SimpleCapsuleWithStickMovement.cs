using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Experiment flow for the sound labyrinth: start, switching between labyrinths,
/// time and distance measurement and saving the results.
/// Locomotion (stick movement, snap turn, gravity) is handled entirely by the
/// XRI locomotion providers on the XR Origin rig; this script does not move the player.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class SimpleCapsuleWithStickMovement : MonoBehaviour
{
    [Header("Input")]
    [Tooltip("Action path in the project-wide XRI Default Input Actions asset used to confirm (start / next labyrinth).")]
    [SerializeField] private string confirmActionPath = "XRI Right Interaction/Select";

    [Header("Labyrinths")]
    [SerializeField] private GameObject lab1;
    [SerializeField] private GameObject lab2;
    [SerializeField] private GameObject startPanel;
    [SerializeField] private GameObject measurePanel;

    // --- Measurement ---
    public static bool isMeasuring = false;
    private float timeCounter = 0f;
    private float distanceCounter = 0f;
    private Vector3 lastPos;

    // --- State ---
    private CharacterController body;
    private InputAction confirmAction;
    private readonly List<Collider> finishZones = new();
    private bool started = false;
    private bool finished = false;

    private void Awake()
    {
        body = GetComponent<CharacterController>();

        if (!lab1 || !lab2) { Debug.LogError("Assign Lab1 and Lab2!", this); enabled = false; return; }

        var actions = InputSystem.actions;
        if (actions == null)
        {
            Debug.LogError("No project-wide Input Actions asset. Set 'XRI Default Input Actions' in Project Settings > Input System Package.", this);
            enabled = false;
            return;
        }

        confirmAction = actions.FindAction(confirmActionPath, throwIfNotFound: false);
        if (confirmAction == null)
        {
            Debug.LogError($"Action '{confirmActionPath}' not found in '{actions.name}'.", this);
            enabled = false;
            return;
        }
    }

    private void OnEnable()
    {
        // Project-wide actions are already enabled by the Input System; this is a harmless safety net.
        // The action is shared with the XRI interactors, so it is deliberately never disabled here.
        confirmAction?.Enable();
    }

    private void Start()
    {
        lab2.SetActive(false);
        if (startPanel) startPanel.SetActive(true);
        if (measurePanel) measurePanel.SetActive(false);
        lastPos = transform.position;

        CollectFinishZones(lab1);
        CollectFinishZones(lab2);
        if (finishZones.Count == 0)
            Debug.LogWarning("No collider tagged 'Finish' found in Lab1/Lab2.", this);
    }

    private void Update()
    {
        finished = IsInFinishZone();

        if (isMeasuring)
        {
            Vector3 current = transform.position;
            distanceCounter += Vector3.Distance(current, lastPos);
            timeCounter += Time.deltaTime;
            lastPos = current;
        }

        if (!confirmAction.WasPressedThisFrame()) return;

        if (!started)
        {
            started = true;
            if (startPanel) startPanel.SetActive(false);
            lab1.SetActive(true);
            lab2.SetActive(false);
            return;
        }

        if (lab1.activeInHierarchy && finished)
        {
            lab1.SetActive(false);
            lab2.SetActive(true);
            if (measurePanel) measurePanel.SetActive(false);
            StartMeasurement();
        }
        else if (lab2.activeInHierarchy && finished)
        {
            SaveResearch();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }

    private void CollectFinishZones(GameObject lab)
    {
        foreach (var col in lab.GetComponentsInChildren<Collider>(true))
            if (col.CompareTag("Finish")) finishZones.Add(col);
    }

    /// <summary>True when the body capsule (driven by XRI to follow the head) stands over an active Finish zone.</summary>
    private bool IsInFinishZone()
    {
        Vector3 p = body.bounds.center;
        foreach (var zone in finishZones)
        {
            if (!zone || !zone.enabled || !zone.gameObject.activeInHierarchy) continue;
            Bounds b = zone.bounds;
            if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z)
                return true;
        }
        return false;
    }

    private void StartMeasurement()
    {
        isMeasuring = true;
        timeCounter = 0f;
        distanceCounter = 0f;
        lastPos = transform.position;
        CollisionSound.ResetLogs();
    }

    private void SaveResearch()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Czas: {timeCounter:F2} s");
        sb.AppendLine($"Kolizje: {CollisionSound.Counter}");
        sb.AppendLine($"Trasa: {distanceCounter:F2} m");
        sb.AppendLine();
        sb.AppendLine("=== KOLIZJE ===");
        sb.Append(CollisionSound.Collisions);
        sb.AppendLine();
        sb.AppendLine("=== STRONA ===");
        sb.Append(CollisionSound.HitSide);
        sb.AppendLine();
        sb.AppendLine("=== KĄT ===");
        sb.Append(GameData.dataGyroscope);

        string file = $"badanie_{DateTime.UtcNow:yyyy-MM-dd_HH-mm-ss}.txt";
        string path = Path.Combine(Application.persistentDataPath, file);
        File.WriteAllText(path, sb.ToString());
        Debug.Log($"Zapisano: {path}");
    }
}
