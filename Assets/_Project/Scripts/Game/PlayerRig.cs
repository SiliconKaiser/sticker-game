using UnityEngine;
using UnityEngine.InputSystem;

namespace StickerGame.Game
{
    /// <summary>Keyboard and mouse bindings, defined in code.</summary>
    public sealed class Controls
    {
        public readonly InputAction Move = new InputAction("Move", InputActionType.Value);
        public readonly InputAction Look = new InputAction("Look", InputActionType.Value, "<Mouse>/delta");
        public readonly InputAction Click = new InputAction("Click", InputActionType.Button, "<Mouse>/leftButton");
        public readonly InputAction Inspect = new InputAction("Inspect", InputActionType.Button, "<Mouse>/rightButton");
        public readonly InputAction RotateLeft = new InputAction("Rotate left", InputActionType.Button, "<Keyboard>/q");
        public readonly InputAction RotateRight = new InputAction("Rotate right", InputActionType.Button, "<Keyboard>/e");
        public readonly InputAction CyclePrevious = new InputAction("Previous", InputActionType.Button, "<Keyboard>/z");
        public readonly InputAction CycleNext = new InputAction("Next", InputActionType.Button, "<Keyboard>/x");
        public readonly InputAction Scroll = new InputAction("Scroll", InputActionType.Value, "<Mouse>/scroll/y");
        public readonly InputAction Toss = new InputAction("Toss", InputActionType.Button, "<Keyboard>/g");
        public readonly InputAction Help = new InputAction("Help", InputActionType.Button, "<Keyboard>/h");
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
            yield return Click;
            yield return Inspect;
            yield return RotateLeft;
            yield return RotateRight;
            yield return CyclePrevious;
            yield return CycleNext;
            yield return Scroll;
            yield return Toss;
            yield return Help;
            yield return Release;
            foreach (InputAction slot in Slots)
                yield return slot;
        }
    }

    /// <summary>First-person body: a character controller, the camera, and the hand anchor held items hang from.</summary>
    public sealed class PlayerRig : MonoBehaviour
    {
        const float EyeHeight = 1.55f;
        const float Speed = 2.2f;
        const float LookDegreesPerPixel = 0.09f;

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
            rig.Controller.height = 1.6f;
            rig.Controller.radius = 0.22f;
            rig.Controller.center = new Vector3(0f, 0.8f, 0f);
            rig.Controller.stepOffset = 0.2f;
            rig.Controller.skinWidth = 0.02f;

            var cameraGo = new GameObject("Camera");
            cameraGo.transform.SetParent(go.transform, false);
            cameraGo.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
            rig.Camera = cameraGo.AddComponent<Camera>();
            rig.Camera.fieldOfView = 70f;
            rig.Camera.nearClipPlane = 0.03f;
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

        public void Look(Vector2 mouseDelta)
        {
            Yaw += mouseDelta.x * LookDegreesPerPixel;
            Pitch = Mathf.Clamp(Pitch - mouseDelta.y * LookDegreesPerPixel, -85f, 85f);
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
