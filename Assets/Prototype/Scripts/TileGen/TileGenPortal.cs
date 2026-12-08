using UnityEngine;

namespace DungeonProto.TileGen
{
    /// <summary>
    /// 포탈(시험용). 걸어서 이어지지 않는 두 조각을 잇는다. 닿은 캐릭터를 도착 지점으로 옮긴다.
    /// 던전 흐름에서 "포탈로 잇기"를 켠 자리에 생성기가 만든다. 포탈의 실제 모양과 규칙은 구역 담당자가 따로 만든다.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class TileGenPortal : MonoBehaviour
    {
        public Vector3 targetPosition;
        public float targetYaw;

        // 도착하자마자 도착 지점의 포탈이 다시 보내지 않게 한다
        static float lastTeleportTime = -10f;
        const float Cooldown = 1f;

        void OnTriggerEnter(Collider other)
        {
            if (Time.time - lastTeleportTime < Cooldown) return;
            var cc = other.GetComponent<CharacterController>();
            if (cc == null) return;
            lastTeleportTime = Time.time;
            cc.enabled = false; // 켜 둔 채로 옮기면 CharacterController 가 제자리로 되돌린다
            cc.transform.SetPositionAndRotation(targetPosition, Quaternion.Euler(0f, targetYaw, 0f));
            cc.enabled = true;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.3f, 0.8f);
            Gizmos.DrawLine(transform.position + Vector3.up, targetPosition + Vector3.up);
        }
    }
}
