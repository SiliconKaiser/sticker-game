using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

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
        /// <summary>Held: brings the held item close to look at it.</summary>
        public readonly InputAction Inspect = new InputAction("Inspect", InputActionType.Button, "<Keyboard>/leftShift");
        public readonly InputAction RotateLeft = new InputAction("Rotate left", InputActionType.Button, "<Keyboard>/q");
        public readonly InputAction RotateRight = new InputAction("Rotate right", InputActionType.Button, "<Keyboard>/e");
        public readonly InputAction CyclePrevious = new InputAction("Previous", InputActionType.Button, "<Keyboard>/z");
        public readonly InputAction CycleNext = new InputAction("Next", InputActionType.Button, "<Keyboard>/x");
        public readonly InputAction Scroll = new InputAction("Scroll", InputActionType.Value, "<Mouse>/scroll/y");
        /// <summary>Drops the held item (lets it fall a little forward): the only way to put one down, besides the wall.</summary>
        public readonly InputAction Drop = new InputAction("Drop", InputActionType.Button, "<Mouse>/rightButton");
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

        /// <summary>
        /// The bindings as the menu lists them and the hints name them: action, mouse and keyboard, controller (Xbox).
        /// Each is a list of alternatives, each a line of <see cref="Prompts"/> parts (icons, and text such as
        /// "(hold)"); the first alternative is the one hints show. Keep in step with the bindings below.
        /// </summary>
        public static readonly (string Action, string[][] Keyboard, string[][] Pad)[] Map =
        {
            ("Move", new[] { new[] { "[keyboard_w]", "[keyboard_a]", "[keyboard_s]", "[keyboard_d]" }, new[] { "[keyboard_arrows]" } },
                new[] { new[] { "[xbox_stick_l]" } }),
            ("Look", new[] { new[] { "[mouse_move]" } }, new[] { new[] { "[xbox_stick_r]" } }),
            ("Pick up / Place", new[] { new[] { "[mouse_left]" } }, new[] { new[] { "[xbox_button_a]" } }),
            ("Rotate", new[] { new[] { "[keyboard_q]", "[keyboard_e]" } }, new[] { new[] { "[xbox_lb]", "[xbox_rb]" } }),
            ("Cycle pieces", new[] { new[] { "[keyboard_z]", "[keyboard_x]" }, new[] { "[mouse_scroll]" } },
                new[] { new[] { "[xbox_lt]", "[xbox_rt]" } }),
            ("Inspect", new[] { new[] { "[keyboard_shift]", " (hold)" } }, new[] { new[] { "[xbox_button_y]" } }),
            ("Drop", new[] { new[] { "[mouse_right]" } }, new[] { new[] { "[xbox_button_x]" } }),
            ("Pause", new[] { new[] { "[keyboard_escape]" }, new[] { "[keyboard_p]" } }, new[] { new[] { "[xbox_button_menu]" } })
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
            Inspect.AddBinding("<Keyboard>/rightShift");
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

    /// <summary>
    /// First-person body: a character controller, the camera, and the hand anchor held items hang from. Held items are
    /// on their own layer, drawn by an overlay camera (the same view, depth cleared) after the room, so they stay whole
    /// even with the player's nose against a wall; they're lit by the room like everything else. That camera keeps its
    /// own field of view (HeldFieldOfView), so the held stack looks the same at any field of view the player picks.
    /// </summary>
    public sealed class PlayerRig : MonoBehaviour
    {
        /// <summary>The layer of held items (an unnamed user layer; only the cameras' masks use it).</summary>
        public const int HeldLayer = 8;

        const float EyeHeight = 1.55f;
        const float BodyHeight = 1.6f;
        const float Speed = 2.2f;
        /// <summary>The view can turn straight up, and down to 10° short of straight down (not at the feet).</summary>
        const float MinPitch = -90f, MaxPitch = 80f;

        public Camera Camera { get; private set; }
        /// <summary>Draws only the held items, over the room.</summary>
        public Camera HeldCamera { get; private set; }
        public CharacterController Controller { get; private set; }
        /// <summary>The held items' camera's vertical field of view, whatever the view's is.</summary>
        public const float HeldFieldOfView = 70f;
        /// <summary>
        /// Held items hang here: at eye height, turning with the body but not tilting with the view, so looking down
        /// raises the held stack on screen and shows it from above.
        /// </summary>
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
            // As far out as the body allows (it keeps 0.22 m from walls; held stickers have their own camera): depth
            // precision near the floor and walls depends on it, and stickers sit only 1 mm off them.
            rig.Camera.nearClipPlane = 0.1f;
            rig.Camera.farClipPlane = 30f;
            rig.Camera.clearFlags = CameraClearFlags.SolidColor;
            rig.Camera.backgroundColor = new Color(0.1f, 0.1f, 0.12f);
            rig.Camera.cullingMask = ~(1 << HeldLayer);
            // The room's colour grade (a global volume baked into the scene with the room's look) applies to this view.
            rig.Camera.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            cameraGo.tag = "MainCamera";
            cameraGo.AddComponent<AudioListener>();

            var heldGo = new GameObject("Held camera");
            heldGo.transform.SetParent(cameraGo.transform, false);
            rig.HeldCamera = heldGo.AddComponent<Camera>();
            rig.HeldCamera.cullingMask = 1 << HeldLayer;
            rig.HeldCamera.nearClipPlane = 0.02f;
            rig.HeldCamera.fieldOfView = HeldFieldOfView;
            rig.HeldCamera.farClipPlane = 3f;
            rig.HeldCamera.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Overlay;
            rig.Camera.GetUniversalAdditionalCameraData().cameraStack.Add(rig.HeldCamera);
            rig.SetFieldOfView(70f);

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
            rig.Hand.SetParent(go.transform, false);
            rig.Hand.localPosition = new Vector3(0f, EyeHeight, 0f);

            rig.SetPose(position, yaw, 8f);
            return rig;
        }

        /// <summary>The room view's vertical field of view, in degrees (the held items' stays HeldFieldOfView).</summary>
        public void SetFieldOfView(float degrees)
        {
            Camera.fieldOfView = degrees;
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

        /// <summary>Sets where the view points, in degrees (the pitch is limited as for <see cref="Turn"/>).</summary>
        public void SetLook(float yaw, float pitch)
        {
            Yaw = yaw;
            Pitch = Mathf.Clamp(pitch, MinPitch, MaxPitch);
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
            Pitch = Mathf.Clamp(Pitch - degrees.y, MinPitch, MaxPitch);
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
