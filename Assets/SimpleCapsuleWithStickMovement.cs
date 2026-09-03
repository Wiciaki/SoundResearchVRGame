using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using UnityEditor.Rendering;

using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

[RequireComponent(typeof(CharacterController))]
public class SimpleCapsuleWithStickMovement : MonoBehaviour
{
    [Header("Control")]
    public bool EnableLinearMovement = true;
    public bool EnableRotation = true;
    public bool HMDRotatesPlayer = true;
    public bool RotationEitherThumbstick = false;

    [Header("Parameters")]
    public float RotationAngle = 45.0f;
    public float Speed = 3.0f;
    public float Gravity = -9.81f;
    public float JumpHeight = 1.5f;

    [Header("Labyrinths")]
    [SerializeField] private GameObject lab1;
    [SerializeField] private GameObject lab2;
    [SerializeField] private GameObject startPanel;
    [SerializeField] private GameObject measurePanel;

    // --- Events ---
    public event Action CameraUpdated;
    public event Action PreCharacterMove;

    // --- Components ---
    private Collider controller;
    private Transform xrOrigin;
    [SerializeField] private Transform head;

    // --- State ---
    private bool started = false;
    [SerializeField]private bool finished = false;
    [SerializeField]private float playerHeight;

    // --- Physics ---
    private Vector3 velocity;
    [SerializeField] private Rigidbody rb;

    // --- Measurement ---
    public static bool isMeasuring = false;
    private float timeCounter = 0f;
    private float distanceCounter = 0f;
    private Vector3 lastPos;

    // --- Snap Turn ---
    private bool readyToSnapTurn = true;

    // --- Input Actions (XRI Default Input Actions) ---
    private InputAction moveAction;
    private InputAction primaryButtonAction;
    private InputAction snapTurnAction;

    private void Awake()
    {
        controller = GetComponent<Collider>();
        xrOrigin = transform.parent;

        if (!head) { Debug.LogError("No Head Camera in XR Origin!"); enabled = false; return; }
        if (!lab1 || !lab2) { Debug.LogError("Assign Lab1 and Lab2!"); enabled = false; return; }

        var playerInput = GetComponent<PlayerInput>();
        if (!playerInput) { Debug.LogError("PlayerInput missing!"); enabled = false; return; }

        var actions = playerInput.actions;

        if (actions == null)
        {
            Debug.LogError("PlayerInput.actions is NULL — broken asset reference");
            return;
        }
        Debug.Log($"asset: {actions.name}  ({UnityEditor.AssetDatabase.GetAssetPath(actions)})");
        foreach (var map in actions.actionMaps)
            Debug.Log($"[{map.name}] -> {string.Join(", ", map.actions.Select(a => a.name))}");

        moveAction = actions["XRI Left Locomotion/Move"];
        primaryButtonAction = actions["XRI Right Interaction/Select"];
        snapTurnAction = actions["XRI Right Locomotion/Snap Turn"];
    }

    private void OnEnable()
    {
        moveAction?.Enable();
        primaryButtonAction?.Enable();
        snapTurnAction?.Enable();
    }

    private void OnDisable()
    {
        moveAction?.Disable();
        primaryButtonAction?.Disable();
        snapTurnAction?.Disable();
    }

    private void Start()
    {
        playerHeight = transform.position.y;
        lab2.SetActive(false);
        if (startPanel) startPanel.SetActive(true);
        if (measurePanel) measurePanel.SetActive(false);
        lastPos = transform.position;
    }

    private void Update()
    {
        if(transform.position.y > playerHeight)
            transform.position = new Vector3(transform.position.x, playerHeight, transform.position.z);


        if (isMeasuring)
        {
            Vector3 current = transform.position;
            distanceCounter += Vector3.Distance(current, lastPos);
            timeCounter += Time.deltaTime;
            lastPos = current;
        }
        
        if (!started && primaryButtonAction.WasPressedThisFrame())
        {
            started = true;
            if (startPanel) startPanel.SetActive(false);
            if (!lab1.activeInHierarchy)
            {
                lab1.SetActive(true);
                lab2.SetActive(false);
            }
            return;
        }

        if ( primaryButtonAction.WasPressedThisFrame() && started)
        {
            if (lab1.activeInHierarchy && finished)
            {
                finished = false;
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
                return;
            }
        }

        CameraUpdated?.Invoke();
        PreCharacterMove?.Invoke();
    }

    private void FixedUpdate()
    {
        if (HMDRotatesPlayer) RotatePlayerToHMD();
        if (EnableLinearMovement) StickMovement();
        if (EnableRotation) SnapTurn();
    }

    private void OnTriggerEnter(Collider col)
    {
        if (col.CompareTag("Finish")) finished = true;
    }

    private void OnTriggerExit(Collider col)
    {
        if (col.CompareTag("Finish")) finished = false;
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

    private void RotatePlayerToHMD()
    {
        Vector3 headForward = head.forward;
        headForward.y = 0;
        if (headForward.sqrMagnitude > 0.01f)
        {
            Quaternion target = Quaternion.LookRotation(headForward);
            xrOrigin.rotation = Quaternion.Euler(0, target.eulerAngles.y, 0);
        }
    }

    private void StickMovement()
    {
        Vector2 input = moveAction.ReadValue<Vector2>();
        if (input.sqrMagnitude < 0.01f) return;

        // Flatten head rotation to XZ plane
        Quaternion headRot = head.rotation;
        Vector3 euler = headRot.eulerAngles;
        euler.x = euler.z = 0f;
        Quaternion flatRot = Quaternion.Euler(euler);

        Vector3 moveDir = flatRot * (input.x * Vector3.right + input.y * Vector3.forward);
        rb.MovePosition(rb.position + moveDir * Speed * Time.fixedDeltaTime);
    }

   private void SnapTurn()
    {
        Vector2 snap = snapTurnAction.ReadValue<Vector2>();

        bool left = snap.x < -0.5f ||
                    (RotationEitherThumbstick && moveAction.ReadValue<Vector2>().x < -0.5f);

        bool right = snap.x > 0.5f ||
                     (RotationEitherThumbstick && moveAction.ReadValue<Vector2>().x > 0.5f);

        if (left && readyToSnapTurn)
        {
            readyToSnapTurn = false;
            xrOrigin.RotateAround(head.position, Vector3.up, -RotationAngle);
        }
        else if (right && readyToSnapTurn)
        {
            readyToSnapTurn = false;
            xrOrigin.RotateAround(head.position, Vector3.up, RotationAngle);
        }
        else if (!left && !right)
        {
            readyToSnapTurn = true;
        }
    }
}