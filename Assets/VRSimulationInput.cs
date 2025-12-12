#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(PlayerInput))]
public class VRSimulationInput : MonoBehaviour
{
    private InputAction keyboardMove;
    private InputAction keyboardA;
    private InputAction keyboardSnapLeft;
    private InputAction keyboardSnapRight;

    private InputAction xrMove;
    private InputAction xrPrimaryButton;
    private InputAction xrSecondaryAxis;

    private void Awake()
    {
        var playerInput = GetComponent<PlayerInput>();
        var actions = playerInput.actions;

        // Keyboard actions (added to XR Device Controller Controls)
        keyboardMove = actions["KeyboardMove"];
        keyboardA = actions["KeyboardA"];
        keyboardSnapLeft = actions["KeyboardSnapLeft"];
        keyboardSnapRight = actions["KeyboardSnapRight"];

        // Real XR actions (from headset/controllers)
        xrMove = actions["Axis 2D"];
        xrPrimaryButton = actions["Primary Button"];
        xrSecondaryAxis = actions["Secondary 2D Axis Touch"];
    }

    private void OnEnable()
    {
        keyboardMove.Enable();
        keyboardA.Enable();
        keyboardSnapLeft.Enable();
        keyboardSnapRight.Enable();
    }

    private void OnDisable()
    {
        keyboardMove.Disable();
        keyboardA.Disable();
        keyboardSnapLeft.Disable();
        keyboardSnapRight.Disable();
    }

    private void Update()
    {
        // Forward keyboard input to XR actions
        ForwardValue(keyboardMove, xrMove);
        ForwardValue(keyboardA, xrPrimaryButton);

        // For snap turn: convert Q/E to left/right on secondary axis
        Vector2 snap = Vector2.zero;
        if (keyboardSnapLeft.IsPressed()) snap.x = -1f;
        if (keyboardSnapRight.IsPressed()) snap.x = 1f;
        ForwardValue(new InputAction("temp", InputActionType.Value), xrSecondaryAxis, snap);
    }

    private void ForwardValue(InputAction from, InputAction to, object value = null)
    {
        if (from == null || to == null) return;

        object val = value ?? from.ReadValueAsObject();
        //to.ChangePhase(InputActionPhase.Performed);
        //to.ApplyBindingOverride(0, val);
    }
}
#endif