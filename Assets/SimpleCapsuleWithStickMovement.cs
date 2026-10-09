using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Experiment flow for the sound labyrinth: intro (with loudness calibration),
/// training room (Lab1), measured labyrinth (Lab2), end of session.
/// Locomotion (stick movement, snap turn, gravity) is handled entirely by the
/// XRI locomotion providers on the XR Origin rig; this script does not move the player.
///
/// All measurements are streamed by <see cref="ResearchLogger"/>; this class only
/// tracks maze time/distance for the summary and drives the stage transitions.
/// Conditions (mirrored maze, calibration on/off, minimum training time) come
/// from <see cref="SessionConfig"/>.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class SimpleCapsuleWithStickMovement : MonoBehaviour
{
    [Header("Input")]
    [Tooltip("Input System binding used to confirm (start / next labyrinth / finish). Default: A button on the right controller, as the on-screen instructions say.")]
    [SerializeField] private string confirmBinding = "<XRController>{RightHand}/primaryButton";

    [Header("Labyrinths")]
    [SerializeField] private GameObject lab1;
    [SerializeField] private GameObject lab2;
    [SerializeField] private GameObject startPanel;
    [SerializeField] private GameObject measurePanel;

    private const string CalibrationHint =
        "Głośność szumu: Y głośniej, X ciszej. Dalej: A";

    // --- Measurement ---
    public static bool isMeasuring = false;
    private float mazeTime = 0f;
    private float mazeDistance = 0f;
    private float totalDistance = 0f;
    private Vector3 lastPos;
    private double trainingStart = double.NaN;

    // --- State ---
    private CharacterController body;
    private SessionConfig cfg;
    private InputAction confirmAction;
    private VolumeCalibration calibration;
    private readonly List<Collider> trainingFinish = new();
    private readonly List<Collider> mazeFinish = new();
    private bool started = false;
    private bool onFinish = false;
    private bool sessionEnded = false;

    private void Awake()
    {
        body = GetComponent<CharacterController>();
        GameData.playerBody = transform;

        if (!lab1 || !lab2) { Debug.LogError("Assign Lab1 and Lab2!", this); enabled = false; return; }

        // Dedicated action so the confirm button is not shared with XRI grab/select (grip).
        confirmAction = new InputAction("ResearchConfirm", InputActionType.Button, confirmBinding);
#if UNITY_EDITOR
        confirmAction.AddBinding("<Keyboard>/space");
#endif

        if (!TryGetComponent<PhysicalContactLogger>(out _))
            gameObject.AddComponent<PhysicalContactLogger>();

        // Touch the logger early so meta.json exists before anything else happens.
        var logger = ResearchLogger.Instance;
        cfg = logger.Config;

        AudioListener.volume = cfg.startVolume;

        if (cfg.headPushback && !TryGetComponent<HeadCollisionPushback>(out _))
            gameObject.AddComponent<HeadCollisionPushback>();

        if (cfg.mazeMirror)
        {
            Transform map = lab1.transform.parent ? lab1.transform.parent : lab1.transform;
            float cx = MazeMirror.Apply(map, transform);
            logger.MirrorPlaneX = cx;
            logger.LogEvent("maze_mirror", "", "", cx);
        }
    }

    private void OnEnable() => confirmAction?.Enable();
    private void OnDisable() => confirmAction?.Disable();
    private void OnDestroy() => confirmAction?.Dispose();

    private void Start()
    {
        lab1.SetActive(true);
        lab2.SetActive(false);
        if (startPanel) startPanel.SetActive(true);
        if (measurePanel) measurePanel.SetActive(false);
        lastPos = GameData.playerHead ? GameData.playerHead.position : transform.position;

        CollectFinishZones();
        LayoutWriter.Write(lab1.transform.parent, lab1, lab2, trainingFinish, mazeFinish, transform.position);

        ResearchLogger.Instance.SetStage("intro");

        if (cfg.volumeCalibration && GameData.playerHead)
        {
            calibration = VolumeCalibration.Begin(gameObject, GameData.playerHead, cfg);
            AppendCalibrationHint();
        }
        else
        {
            ResearchLogger.Instance.LogEvent("volume_fixed", "", "", AudioListener.volume);
        }
    }

    private void Update()
    {
        if (sessionEnded) return;

        // Distance travelled (horizontal) for the whole session and for the maze stage.
        // Measured on the head: physical walking moves the camera, not the XR Origin root.
        Vector3 current = GameData.playerHead ? GameData.playerHead.position : transform.position;
        float step = Vector3.Distance(new Vector3(current.x, 0, current.z), new Vector3(lastPos.x, 0, lastPos.z));
        lastPos = current;
        totalDistance += step;
        if (isMeasuring)
        {
            mazeDistance += step;
            mazeTime += Time.unscaledDeltaTime;
        }

        bool nowOnFinish = IsInFinishZone();
        if (nowOnFinish != onFinish)
        {
            onFinish = nowOnFinish;
            ResearchLogger.Instance.LogEvent(onFinish ? "finish_enter" : "finish_exit");
        }

        if (!confirmAction.WasPressedThisFrame()) return;
        ResearchLogger.Instance.LogEvent("confirm_press", onFinish ? "on_finish" : "off_finish");

        if (!started)
        {
            started = true;
            if (calibration) { calibration.End(); calibration = null; }
            if (startPanel) startPanel.SetActive(false);
            lab1.SetActive(true);
            lab2.SetActive(false);
            trainingStart = ResearchLogger.Instance.Now;
            ResearchLogger.Instance.SetStage("training");
            return;
        }

        if (!onFinish) return;

        if (lab1.activeInHierarchy)
        {
            double trained = ResearchLogger.Instance.Now - trainingStart;
            if (trained < cfg.minTrainingSeconds)
            {
                ResearchLogger.Instance.LogEvent("confirm_ignored", "training_too_short", "", (float)trained);
                return;
            }
            ResearchLogger.Instance.TrainingSeconds = (float)trained;
            lab1.SetActive(false);
            lab2.SetActive(true);
            if (measurePanel) measurePanel.SetActive(false);
            StartMeasurement();
        }
        else if (lab2.activeInHierarchy)
        {
            EndSession();
        }
    }

    /// <summary>
    /// Training finish = Finish-tagged colliders under Lab1. Maze finish = every other
    /// Finish-tagged collider in the scene (in Map.prefab the maze finish plane is a
    /// sibling of Lab2, not a child, so searching only under Lab2 found nothing).
    /// </summary>
    private void CollectFinishZones()
    {
        foreach (var col in FindObjectsByType<Collider>(FindObjectsInactive.Include))
        {
            if (!col.CompareTag("Finish")) continue;
            if (col.transform.IsChildOf(lab1.transform)) trainingFinish.Add(col);
            else mazeFinish.Add(col);
        }
        if (trainingFinish.Count == 0) Debug.LogWarning("No Finish zone found under Lab1.", this);
        if (mazeFinish.Count == 0) Debug.LogWarning("No maze Finish zone found in the scene.", this);
    }

    /// <summary>True when the body capsule (driven by XRI to follow the head) stands over the finish zone of the current stage.</summary>
    private bool IsInFinishZone()
    {
        var zones = lab2.activeInHierarchy ? mazeFinish : trainingFinish;
        Vector3 p = body.bounds.center;
        foreach (var zone in zones)
        {
            if (!zone || !zone.enabled || !zone.gameObject.activeInHierarchy) continue;
            Bounds b = zone.bounds;
            if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z)
                return true;
        }
        return false;
    }

    private void AppendCalibrationHint()
    {
        if (!startPanel) return;
        var text = startPanel.GetComponentInChildren<TMP_Text>(true);
        if (!text || text.text.Contains("głośniej")) return;
        // Replace the last line ("Wciśnij przycisk A ...") with one of similar length so the
        // panel layout (line count and wrapping) stays exactly as designed in the prefab.
        int cut = text.text.LastIndexOf('\n');
        text.text = cut > 0
            ? text.text.Substring(0, cut + 1) + CalibrationHint
            : text.text + "\n" + CalibrationHint;
    }

    private void StartMeasurement()
    {
        isMeasuring = true;
        mazeTime = 0f;
        mazeDistance = 0f;
        lastPos = GameData.playerHead ? GameData.playerHead.position : transform.position;
        CollisionSound.ResetCounters();
        ResearchLogger.Instance.SetStage("maze");
    }

    private void EndSession()
    {
        isMeasuring = false;
        sessionEnded = true;
        ResearchLogger.Instance.SetStage("finished");
        ResearchLogger.Instance.EndSession(true, mazeTime, mazeDistance, totalDistance);

#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
