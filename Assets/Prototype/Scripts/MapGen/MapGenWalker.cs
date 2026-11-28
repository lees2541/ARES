using UnityEngine;
using UnityEngine.InputSystem;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 생성된 맵을 걸어서 둘러보기 위한 간단한 1인칭 이동. 게임 규칙은 들어 있지 않다.
    /// 시작할 때 맵의 플레이어 시작 표식(SpawnMarker, PlayerSpawn)으로 옮겨 간다.
    /// 조작: WASD 이동, 마우스 시점, Shift 달리기, Space 점프, F 손전등 켜고 끄기, Tab 위에서 보기, 클릭하면 커서 잠금, Esc 잠금 해제.
    /// 손전등은 시작할 때 켜져 있다. 맵이 어두울 때(MapBuilder 의 darkAtmosphere) 이것으로 다닌다.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    [DefaultExecutionOrder(100)]
    public class MapGenWalker : MonoBehaviour
    {
        public Transform cameraPivot;
        public Camera walkCamera;
        public Light flashlight;
        [Tooltip("Tab 으로 바꿔 보는 카메라 (위에서 내려다보기). 없어도 된다.")]
        public Camera overviewCamera;

        [Header("손전등 (시작할 때 이 값으로 맞춘다)")]
        public bool flashlightOnAtStart = true;
        public float flashlightRange = 28f;
        [Range(10f, 120f)] public float flashlightAngle = 68f;
        [Tooltip("URP에서는 빛이 거리의 제곱으로 약해져서 값이 커야 한다. 8 에서는 거의 보이지 않았고 120 에서 20 m 앞까지 보였다.")]
        public float flashlightIntensity = 120f;
        public Color flashlightColor = new Color(1f, 0.96f, 0.86f);
        [Tooltip("손전등이 그림자를 만든다. 선반과 가구의 그림자가 생겨 공간이 나뉘어 보인다.")]
        public bool flashlightShadows = true;

        [Header("이동")]
        public float walkSpeed = 4.5f;
        public float sprintSpeed = 8f;
        public float jumpHeight = 1f;
        public float gravity = -20f;
        public float mouseSensitivity = 0.12f;

        CharacterController controller;
        float yaw, pitch, verticalVelocity;

        void Awake()
        {
            controller = GetComponent<CharacterController>();
            yaw = transform.eulerAngles.y;
        }

        void Start()
        {
            // MapBuilder 가 먼저 맵을 지으므로(실행 순서가 앞이다) 여기서는 시작 표식이 있다
            Respawn();
            ShowOverview(false);

            if (flashlight != null)
            {
                flashlight.type = LightType.Spot;
                flashlight.range = flashlightRange;
                flashlight.spotAngle = flashlightAngle;
                flashlight.innerSpotAngle = flashlightAngle * 0.55f;
                flashlight.intensity = flashlightIntensity;
                flashlight.color = flashlightColor;
                flashlight.shadows = flashlightShadows ? LightShadows.Soft : LightShadows.None;
                flashlight.enabled = flashlightOnAtStart;
            }
        }

        /// <summary>
        /// 맵의 플레이어 시작 표식으로 옮긴다. 플레이 중에 맵을 다시 만든 뒤에도 부른다 (MapGenTuner).
        /// 엘리베이터가 태우는 동안 꺼 둔 이동(CharacterController)도 다시 켠다.
        /// </summary>
        public void Respawn()
        {
            if (controller == null) controller = GetComponent<CharacterController>();
            var spawn = SpawnMarker.FindFirst(SpawnKind.PlayerSpawn);
            controller.enabled = false;
            if (spawn != null)
            {
                transform.position = spawn.transform.position + Vector3.up * 0.1f;
                yaw = spawn.transform.eulerAngles.y;
                pitch = 0f;
            }
            verticalVelocity = 0f;
            controller.enabled = true;
        }

        /// <summary>
        /// 주어진 자리로 바로 옮긴다 (포탈, 기지 출입). yawDegrees 는 바라볼 방향(도)이고, 위아래 시선은 정면으로 돌린다.
        /// </summary>
        public void Teleport(Vector3 position, float yawDegrees)
        {
            if (controller == null) controller = GetComponent<CharacterController>();
            controller.enabled = false;
            transform.position = position;
            yaw = yawDegrees;
            pitch = 0f;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            if (cameraPivot != null) cameraPivot.localRotation = Quaternion.identity;
            verticalVelocity = 0f;
            controller.enabled = true;
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null) return;

            if (mouse != null && mouse.leftButton.wasPressedThisFrame) Cursor.lockState = CursorLockMode.Locked;
            if (keyboard.escapeKey.wasPressedThisFrame) Cursor.lockState = CursorLockMode.None;
            if (keyboard.tabKey.wasPressedThisFrame && overviewCamera != null) ShowOverview(!overviewCamera.enabled);
            if (flashlight != null && keyboard.fKey.wasPressedThisFrame) flashlight.enabled = !flashlight.enabled;

            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                var delta = mouse.delta.ReadValue();
                yaw += delta.x * mouseSensitivity;
                pitch = Mathf.Clamp(pitch - delta.y * mouseSensitivity, -85f, 85f);
            }
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            if (cameraPivot != null) cameraPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);

            float x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
            float z = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
            var input = Vector3.ClampMagnitude(new Vector3(x, 0f, z), 1f);
            float speed = keyboard.leftShiftKey.isPressed ? sprintSpeed : walkSpeed;
            var move = transform.TransformDirection(input) * speed;

            if (controller.isGrounded)
            {
                verticalVelocity = -2f;   // 바닥에 붙어 있게 살짝 누른다
                if (keyboard.spaceKey.wasPressedThisFrame) verticalVelocity = Mathf.Sqrt(2f * jumpHeight * -gravity);
            }
            verticalVelocity += gravity * Time.deltaTime;
            move.y = verticalVelocity;
            controller.Move(move * Time.deltaTime);
        }

        void ShowOverview(bool on)
        {
            if (overviewCamera != null) overviewCamera.enabled = on;
            if (walkCamera != null) walkCamera.enabled = !on;
        }
    }
}
