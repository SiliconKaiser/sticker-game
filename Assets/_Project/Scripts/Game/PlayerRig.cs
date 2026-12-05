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
        public readonly InputAction Toss = new InputAction("Toss", InputActionType.Button, "<Keyboard>/g");
        /// <summary>Toggles crouching. Not Ctrl: Ctrl+W closes the browser tab in the web build.</summary>
        public readonly InputAction Crouch = new InputAction("Crouch", InputActionType.Button, "<Keyboard>/c");
        /// <summary>Shows or hides the debug overlay.</summary>
        public readonly InputAction Debug = new InputAction("Debug", InputActionType.Button, "<Keyboard>/backquote");
        /// <summary>Pauses (freeing the mouse); on a controller, Start also resumes.</summary>
        public readonly InputAction Release = new InputAction("Release cursor", InputActionType.Button, "<Keyboard>/escape");
        public readonly InputAction[] Slots = new InputAction[5];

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
            Click.AddBinding("<Gamepad>/rightTrigger");
            Inspect.AddBinding("<Gamepad>/leftTrigger");
            RotateLeft.AddBinding("<Gamepad>/leftShoulder");
            RotateRight.AddBinding("<Gamepad>/rightShoulder");
            CyclePrevious.AddBinding("<Gamepad>/dpad/left");
            CycleNext.AddBinding("<Gamepad>/dpad/right");
            Toss.AddBinding("<Gamepad>/buttonWest");
            Crouch.AddBinding("<Gamepad>/buttonEast");
            Crouch.AddBinding("<Gamepad>/rightStickPress");
            Debug.AddBinding("<Gamepad>/select");
            Release.AddBinding("<Gamepad>/start");
            for (int i = 0; i < Slots.Length; i++)
                Slots[i] = new InputAction($"Slot {i + 1}", InputActionType.Button, $"<Keyboard>/{i + 1}");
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
            yield return Toss;
            yield return Crouch;
            yield return Debug;
            yield return Release;
            foreach (InputAction slot in Slots)
                yield return slot;
        }
    }

    /// <summary>First-person body: a character controller, the camera, and the hand anchor held items hang from.</summary>
    public sealed class PlayerRig : MonoBehaviour
    {
        const float EyeHeight = 1.55f;
        const float BodyHeight = 1.6f;
        const float CrouchEyeHeight = 0.85f;
        const float CrouchBodyHeight = 0.95f;
        /// <summary>How fast the eyes move between standing and crouching, in m/s.</summary>
        const float CrouchSpeed = 3.5f;
        const float Speed = 2.2f;
        const float CrouchMoveSpeed = 1.1f;

        public Camera Camera { get; private set; }
        public CharacterController Controller { get; private set; }
        /// <summary>Held items hang here; the game moves it between the hand pose and the inspect pose.</summary>
        public Transform Hand { get; private set; }
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }
        public Vector3 Velocity { get; private set; }
        public bool Crouching { get; private set; }

        float _fallSpeed;
        float _eyeHeight = EyeHeight;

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

        /// <summary>Crouches, or stands up again when there's room above.</summary>
        public void ToggleCrouch()
        {
            if (!Crouching)
            {
                Crouching = true;
                SetBodyHeight(CrouchBodyHeight);
                return;
            }
            float radius = Controller.radius;
            Vector3 bottom = transform.position + Vector3.up * (radius + 0.05f);
            Vector3 top = transform.position + Vector3.up * (BodyHeight - radius);
            foreach (Collider other in Physics.OverlapCapsule(bottom, top, radius * 0.95f, ~0, QueryTriggerInteraction.Ignore))
                if (other != Controller && !other.TryGetComponent(out PieceView _))
                    return;
            Crouching = false;
            SetBodyHeight(BodyHeight);
        }

        void SetBodyHeight(float height)
        {
            Controller.height = height;
            Controller.center = new Vector3(0f, height / 2f, 0f);
        }

        public void Move(Vector2 input, float deltaTime)
        {
            float targetEye = Crouching ? CrouchEyeHeight : EyeHeight;
            _eyeHeight = Mathf.MoveTowards(_eyeHeight, targetEye, CrouchSpeed * deltaTime);
            Camera.transform.localPosition = new Vector3(0f, _eyeHeight, 0f);

            float speed = Crouching ? CrouchMoveSpeed : Speed;
            Vector3 forward = Quaternion.Euler(0f, Yaw, 0f) * Vector3.forward;
            Vector3 right = Quaternion.Euler(0f, Yaw, 0f) * Vector3.right;
            Vector3 horizontal = (forward * input.y + right * input.x) * speed;
            if (horizontal.sqrMagnitude > speed * speed)
                horizontal = horizontal.normalized * speed;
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
