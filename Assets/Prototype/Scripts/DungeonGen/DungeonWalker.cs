using UnityEngine;
using UnityEngine.InputSystem;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 생성한 던전을 Play 에서 걸어 보는 확인용 1인칭 이동. 게임의 플레이어가 아니다 (게임 규칙, 네트워크 없음).
    /// WASD 이동, 마우스로 둘러보기, Shift 달리기, Space 점프, F 손전등, Esc 마우스 풀기 (화면을 누르면 다시 잡는다).
    /// 숫자 키·휠로 아이템 슬롯을 고르고 E 로 쓴다 (확인용, <see cref="WalkerItemBar"/>).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class DungeonWalker : MonoBehaviour
    {
        public float walkSpeed = 4.5f;
        public float runSpeed = 9f;
        public float jumpHeight = 1.1f;
        public float gravity = 20f;
        [Tooltip("마우스 감도 (도/픽셀)")]
        public float lookSensitivity = 0.12f;
        public float eyeHeight = 1.65f;

        CharacterController controller;
        Transform head;
        Light flashlight;
        float pitch, verticalSpeed;
        Vector3 respawnPosition;
        float respawnYaw;

        /// <summary>참이면 이 컴포넌트가 걷기와 중력을 멈춘다 (둘러보기는 그대로). 사다리를 오르는 동안 <see cref="WalkerLadderTool"/> 이 켠다.</summary>
        [System.NonSerialized] public bool movementSuspended;
        /// <summary>눈(카메라)의 Transform.</summary>
        public Transform Head => head;
        public CharacterController Controller => controller;

        /// <summary>걸어 다닐 사람을 만든다. 씬에 소리를 듣는 것이 이미 있으면 addListener 를 끈다.</summary>
        public static DungeonWalker Spawn(Vector3 position, float yaw, bool addListener)
        {
            var go = new GameObject("Dungeon Walker (확인용)");
            go.transform.SetPositionAndRotation(position + Vector3.up * 0.1f, Quaternion.Euler(0f, yaw, 0f));
            var controller = go.AddComponent<CharacterController>();
            controller.height = 1.8f;
            controller.radius = 0.35f;
            controller.center = new Vector3(0f, 0.9f, 0f);
            controller.stepOffset = 0.4f;
            controller.slopeLimit = 50f;
            var walker = go.AddComponent<DungeonWalker>();
            walker.BuildHead(addListener);
            walker.respawnPosition = go.transform.position;
            walker.respawnYaw = yaw;
            // 확인용 아이템: 붙인 순서대로 슬롯에 들어간다 (숫자 키·휠로 고르고 E 로 쓴다)
            go.AddComponent<WalkerLadderTool>();
            go.AddComponent<WalkerItemBar>();
            return walker;
        }

        void BuildHead(bool addListener)
        {
            var headObject = new GameObject("Head");
            head = headObject.transform;
            head.SetParent(transform, false);
            head.localPosition = new Vector3(0f, eyeHeight, 0f);
            var cam = headObject.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 400f;
            cam.fieldOfView = 70f;
            cam.depth = 100f; // 씬에 다른 카메라가 있어도 이 화면이 위에 보인다
            headObject.tag = "MainCamera";
            if (addListener) headObject.AddComponent<AudioListener>();

            flashlight = headObject.AddComponent<Light>();
            flashlight.type = LightType.Spot;
            flashlight.range = 30f;
            flashlight.spotAngle = 70f;
            flashlight.intensity = 3f;
            flashlight.enabled = false;
        }

        void Awake()
        {
            controller = GetComponent<CharacterController>();
        }

        void Start()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void OnDestroy()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void Update()
        {
            if (head == null) return;
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;

            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else if (mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 delta = mouse.delta.ReadValue();
                transform.Rotate(0f, delta.x * lookSensitivity, 0f);
                pitch = Mathf.Clamp(pitch - delta.y * lookSensitivity, -88f, 88f);
                head.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }

            if (movementSuspended)
            {
                // 사다리를 오르는 동안: 이동과 중력은 WalkerLadderTool 이 맡는다
                verticalSpeed = 0f;
                if (keyboard != null && keyboard.fKey.wasPressedThisFrame && flashlight != null) flashlight.enabled = !flashlight.enabled;
                return;
            }

            float x = 0f, z = 0f;
            bool run = false, jump = false;
            if (keyboard != null)
            {
                if (keyboard.aKey.isPressed) x -= 1f;
                if (keyboard.dKey.isPressed) x += 1f;
                if (keyboard.sKey.isPressed) z -= 1f;
                if (keyboard.wKey.isPressed) z += 1f;
                run = keyboard.leftShiftKey.isPressed;
                jump = keyboard.spaceKey.wasPressedThisFrame;
                if (keyboard.fKey.wasPressedThisFrame && flashlight != null) flashlight.enabled = !flashlight.enabled;
            }

            Vector3 move = transform.right * x + transform.forward * z;
            if (move.sqrMagnitude > 1f) move.Normalize();
            move *= run ? runSpeed : walkSpeed;

            if (controller.isGrounded)
            {
                verticalSpeed = -1f;
                if (jump) verticalSpeed = Mathf.Sqrt(2f * gravity * jumpHeight);
            }
            else verticalSpeed -= gravity * Time.deltaTime;
            move.y = verticalSpeed;
            controller.Move(move * Time.deltaTime);

            // 맵 밖으로 떨어지면 시작 자리로 돌아온다
            if (transform.position.y < respawnPosition.y - 60f)
            {
                controller.enabled = false;
                transform.SetPositionAndRotation(respawnPosition, Quaternion.Euler(0f, respawnYaw, 0f));
                controller.enabled = true;
                verticalSpeed = 0f;
            }
        }
    }
}
