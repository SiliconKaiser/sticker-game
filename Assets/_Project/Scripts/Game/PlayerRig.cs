using UnityEngine;
using UnityEngine.InputSystem;

namespace StickerGame.Game
{
    /// <summary>Keyboard, mouse and gamepad bindings, defined in code.</summary>
    public sealed class Controls
    {
        public readonly InputAction Move = new InputAction("Move", InputActionType.Value);
        /// <summary>Mouse movement, in pixels this frame.</summary>
        public readonly InputAction Look = new InputAction("Look", InputActionType.Value, "<Mouse>/delta");
        /// <summary>Right stick deflection (a turn rate, unlike <see cref="Look"/>).</summary>
        public readonly InputAction LookStick = new InputAction("Look stick", InputActionType.Value, "<Gamepad>/rightStick");
        public readonly InputAction Click = new InputAction("Click", InputActionType.Button, "<Mouse>/leftButton");
        public readonly InputAction Inspect = new InputAction("Inspect", InputActionType.Button, "<Mouse>/rightButton");
        public readonly InputAction RotateLeft = new InputAction("Rotate left", InputActionType.Button, "<Keyboard>/q");
        public readonly InputAction RotateRight = new InputAction("Rotate right", InputActionType.Button, "<Keyboard>/e");
        public readonly InputAction CyclePrevious = new InputAction("Previous", InputActionType.Button, "<Keyboard>/z");
        public readonly InputAction CycleNext = new InputAction("Next", InputActionType.Button, "<Keyboard>/x");
        public readonly InputAction Scroll = new InputAction("Scroll", InputActionType.Value, "<Mouse>/scroll/y");
        /// <summary>Drops the held item (lets it fall a little forward).</summary>
        public readonly InputAction Drop = new InputAction("Drop", InputActionType.Button, "<Keyboard>/g");
        /// <summary>Shows or hides the debug overlay.</summary>
        public readonly InputAction Debug = new InputAction("Debug", InputActionType.Button, "<Keyboard>/backquote");
        /// <summary>Opens the pause menu (freeing the mouse); on a controller, Start also closes it.</summary>
        public readonly InputAction Pause = new InputAction("Pause", InputActionType.Button, "<Keyboard>/escape");

        // Menu navigation (pause menu).
        /// <summary>Moves the menu focus (up/down) and changes the focused value (left/right).</summary>
        public readonly InputAction Navigate = new InputAction("Navigate", InputActionType.Value);
        public readonly InputAction Submit = new InputAction("Submit", InputActionType.Button, "<Keyboard>/enter");
        /// <summary>Back one page (Escape also opens and, on the main page, closes the menu).</summary>
        public readonly InputAction Cancel = new InputAction("Cancel", InputActionType.Button, "<Keyboard>/escape");
        public readonly InputAction TabPrevious = new InputAction("Previous tab", InputActionType.Button, "<Gamepad>/leftShoulder");
        public readonly InputAction TabNext = new InputAction("Next tab", InputActionType.Button, "<Gamepad>/rightShoulder");

        /// <summary>The mouse and keyboard bindings as the menu lists them; keep in step with the bindings below.</summary>
        public static readonly (string Action, string Input)[] KeyboardMap =
        {
            ("Move", "WASD / arrow keys"),
            ("Look", "Mouse"),
            ("Pick up / Place", "Left click"),
            ("Rotate", "Q / E"),
            ("Cycle pieces", "Z / X or scroll wheel"),
            ("Inspect", "Right mouse button (hold)"),
            ("Drop", "G"),
            ("Pause", "Esc / P")
        };

        /// <summary>The controller bindings as the menu lists them (Xbox names); keep in step with the bindings below.</summary>
        public static readonly (string Action, string Input)[] PadMap =
        {
            ("Move", "Left stick"),
            ("Look", "Right stick"),
            ("Pick up / Place", "A"),
            ("Rotate", "LB / RB"),
            ("Cycle pieces", "LT / RT"),
            ("Inspect", "Y (hold; right stick tilts)"),
            ("Drop", "X"),
            ("Pause", "Start")
        };

        public Controls()
        {
            Move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            Move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            Move.AddBinding("<Gamepad>/leftStick");
            Click.AddBinding("<Gamepad>/buttonSouth");
            Inspect.AddBinding("<Gamepad>/buttonNorth");
            RotateLeft.AddBinding("<Gamepad>/leftShoulder");
            RotateRight.AddBinding("<Gamepad>/rightShoulder");
            CyclePrevious.AddBinding("<Gamepad>/leftTrigger");
            CycleNext.AddBinding("<Gamepad>/rightTrigger");
            Drop.AddBinding("<Gamepad>/buttonWest");
            Debug.AddBinding("<Gamepad>/select");
            Pause.AddBinding("<Keyboard>/p");
            Pause.AddBinding("<Gamepad>/start");
            Navigate.AddBinding("<Gamepad>/dpad");
            Navigate.AddBinding("<Gamepad>/leftStick");
            Navigate.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            Submit.AddBinding("<Keyboard>/numpadEnter");
            Submit.AddBinding("<Keyboard>/space");
            Submit.AddBinding("<Gamepad>/buttonSouth");
            Cancel.AddBinding("<Gamepad>/buttonEast");
            foreach (InputAction action in All())
                action.Enable();
        }

        public void Dispose()
        {
            foreach (InputAction action in All())
                action.Dispose();
        }

        System.Collections.Generic.IEnumerable<InputAction> All()
        {
            yield return Move;
            yield return Look;
            yield return LookStick;
            yield return Click;
            yield return Inspect;
            yield return RotateLeft;
            yield return RotateRight;
            yield return CyclePrevious;
            yield return CycleNext;
            yield return Scroll;
            yield return Drop;
            yield return Debug;
            yield return Pause;
            yield return Navigate;
            yield return Submit;
            yield return Cancel;
            yield return TabPrevious;
            yield return TabNext;
        }
    }

    /// <summary>First-person body: a character controller, the camera, and the hand anchor held items hang from.</summary>
    public sealed class PlayerRig : MonoBehaviour
    {
        const float EyeHeight = 1.55f;
        const float BodyHeight = 1.6f;
        const float Speed = 2.2f;

        public Camera Camera { get; private set; }
        public CharacterController Controller { get; private set; }
        /// <summary>Held items hang here; the game moves it between the hand pose and the inspect pose.</summary>
        public Transform Hand { get; private set; }
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }
        public Vector3 Velocity { get; private set; }

        float _fallSpeed;

        public static PlayerRig Create(Vector3 position, float yaw)
        {
            var go = new GameObject("Player");
            var rig = go.AddComponent<PlayerRig>();
            rig.Controller = go.AddComponent<CharacterController>();
            rig.Controller.height = BodyHeight;
            rig.Controller.radius = 0.22f;
            rig.Controller.center = new Vector3(0f, BodyHeight / 2f, 0f);
            rig.Controller.stepOffset = 0.2f;
            rig.Controller.skinWidth = 0.02f;

            var cameraGo = new GameObject("Camera");
            cameraGo.transform.SetParent(go.transform, false);
            cameraGo.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
            rig.Camera = cameraGo.AddComponent<Camera>();
            rig.Camera.fieldOfView = 70f;
            // As far out as the hand allows (held stickers are 0.4 m or more away; the body keeps 0.22 m from walls):
            // depth precision near the floor and walls depends on it, and stickers sit only 1 mm off them.
            rig.Camera.nearClipPlane = 0.1f;
            rig.Camera.farClipPlane = 30f;
            rig.Camera.clearFlags = CameraClearFlags.SolidColor;
            rig.Camera.backgroundColor = new Color(0.1f, 0.1f, 0.12f);
            cameraGo.tag = "MainCamera";
            cameraGo.AddComponent<AudioListener>();

            // A faint light from the player's head, so glossy and holographic stickers catch highlights up close.
            var headLight = new GameObject("Head light").AddComponent<Light>();
            headLight.transform.SetParent(cameraGo.transform, false);
            headLight.transform.localPosition = new Vector3(0.15f, 0.25f, -0.1f);
            headLight.type = LightType.Point;
            headLight.color = new Color(1f, 0.97f, 0.92f);
            headLight.intensity = 0.5f;
            headLight.range = 2.5f;
            headLight.shadows = LightShadows.None;

            rig.Hand = new GameObject("Hand").transform;
            rig.Hand.SetParent(cameraGo.transform, false);

            rig.SetPose(position, yaw, 8f);
            return rig;
        }

        public void SetPose(Vector3 position, float yaw, float pitch)
        {
            Controller.enabled = false;
            transform.position = position;
            Controller.enabled = true;
            Yaw = yaw;
            Pitch = pitch;
            ApplyLook();
        }

        /// <summary>Turns the view toward a world point.</summary>
        public void LookAt(Vector3 point)
        {
            Vector3 direction = point - Camera.transform.position;
            Yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            Pitch = -Mathf.Atan2(direction.y, new Vector2(direction.x, direction.z).magnitude) * Mathf.Rad2Deg;
            ApplyLook();
        }

        /// <summary>Turns the view: x to the right, y up, in degrees.</summary>
        public void Turn(Vector2 degrees)
        {
            Yaw += degrees.x;
            Pitch = Mathf.Clamp(Pitch - degrees.y, -85f, 85f);
            ApplyLook();
        }

        public void Move(Vector2 input, float deltaTime)
        {
            Vector3 forward = Quaternion.Euler(0f, Yaw, 0f) * Vector3.forward;
            Vector3 right = Quaternion.Euler(0f, Yaw, 0f) * Vector3.right;
            Vector3 horizontal = (forward * input.y + right * input.x) * Speed;
            if (horizontal.sqrMagnitude > Speed * Speed)
                horizontal = horizontal.normalized * Speed;
            _fallSpeed = Controller.isGrounded ? -1f : _fallSpeed - 9.81f * deltaTime;
            Controller.Move((horizontal + Vector3.up * _fallSpeed) * deltaTime);
            Velocity = horizontal;
        }

        void ApplyLook()
        {
            transform.rotation = Quaternion.Euler(0f, Yaw, 0f);
            Camera.transform.localRotation = Quaternion.Euler(Pitch, 0f, 0f);
        }
    }
}
