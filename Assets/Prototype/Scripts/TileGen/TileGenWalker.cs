using UnityEngine;
using UnityEngine.InputSystem;

namespace DungeonProto.TileGen
{
    /// <summary>
    /// 조각 잇기 맵을 걸어 보는 시험용 1인칭 컨트롤러. 플레이어 시작 표식(SpawnMarker, PlayerSpawn)에서 시작한다.
    /// WASD 이동, Shift 달리기, Space 점프, F 손전등, R 새 시드로 다시 생성, Esc 커서.
    /// 게임의 플레이어가 아니라 맵을 확인하는 도구다.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class TileGenWalker : MonoBehaviour
    {
        public Transform cameraRoot;
        public Light flashlight;
        [Tooltip("R 키로 다시 생성할 생성기. 비워 두면 다시 생성하지 않는다")]
        public TileDungeonGenerator generator;

        public float walkSpeed = 4f;
        public float sprintSpeed = 8f;
        public float jumpHeight = 1.1f;
        public float gravity = -22f;
        public float mouseSensitivity = 0.1f;

        CharacterController cc;
        float pitch, vy;

        void Start()
        {
            cc = GetComponent<CharacterController>();
            MoveToSpawn();
            SetCursorLocked(true);
        }

        /// <summary>플레이어 시작 표식으로 옮긴다.</summary>
        public void MoveToSpawn()
        {
            SpawnMarker spawn = SpawnMarker.FindFirst(SpawnKind.PlayerSpawn);
            if (spawn == null) return;
            cc.enabled = false;
            transform.SetPositionAndRotation(spawn.transform.position, Quaternion.Euler(0f, spawn.transform.eulerAngles.y, 0f));
            cc.enabled = true;
            vy = 0f;
        }

        static void SetCursorLocked(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        void Update()
        {
            Keyboard kb = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (kb == null || mouse == null) return;
            float dt = Time.deltaTime;
            bool locked = Cursor.lockState == CursorLockMode.Locked;

            if (kb.escapeKey.wasPressedThisFrame) SetCursorLocked(false);
            if (!locked && mouse.leftButton.wasPressedThisFrame) { SetCursorLocked(true); return; }

            if (locked && cameraRoot != null)
            {
                Vector2 d = mouse.delta.ReadValue() * mouseSensitivity;
                transform.Rotate(0f, d.x, 0f);
                pitch = Mathf.Clamp(pitch - d.y, -85f, 85f);
                cameraRoot.localEulerAngles = new Vector3(pitch, 0f, 0f);
            }

            if (kb.rKey.wasPressedThisFrame && generator != null)
            {
                generator.seed = new System.Random().Next(1, 999999);
                if (generator.Generate()) MoveToSpawn();
                return;
            }

            float mx = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
            float mz = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
            Vector3 move = Vector3.ClampMagnitude(transform.right * mx + transform.forward * mz, 1f);
            move *= kb.leftShiftKey.isPressed ? sprintSpeed : walkSpeed;

            if (cc.isGrounded)
            {
                if (vy < 0f) vy = -2f;
                if (kb.spaceKey.wasPressedThisFrame) vy = Mathf.Sqrt(jumpHeight * -2f * gravity);
            }
            vy += gravity * dt;
            move.y = vy;
            cc.Move(move * dt);

            if (kb.fKey.wasPressedThisFrame && flashlight != null) flashlight.enabled = !flashlight.enabled;
        }

        void OnGUI()
        {
            GUI.Label(new Rect(12, 10, 700, 22), "WASD 이동 | Shift 달리기 | Space 점프 | F 손전등 | R 새 시드 | Esc 커서");
            if (generator != null) GUI.Label(new Rect(12, 30, 900, 22), generator.LastSummary);
        }
    }
}
