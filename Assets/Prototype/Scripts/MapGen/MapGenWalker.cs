using UnityEngine;
using UnityEngine.InputSystem;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 생성된 맵을 걸어서 둘러보기 위한 간단한 1인칭 이동. 게임 규칙은 들어 있지 않다.
    /// 시작할 때 맵의 플레이어 시작 표식(SpawnMarker, PlayerSpawn)으로 옮겨 간다.
    /// 조작: WASD 이동, 마우스 시점, Shift 달리기, Space 점프, F 손전등, Tab 위에서 보기, 클릭하면 커서 잠금, Esc 잠금 해제.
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
            var spawn = SpawnMarker.FindFirst(SpawnKind.PlayerSpawn);
            if (spawn != null)
            {
                controller.enabled = false;
                transform.position = spawn.transform.position + Vector3.up * 0.1f;
                yaw = spawn.transform.eulerAngles.y;
                controller.enabled = true;
            }
            ShowOverview(false);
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
