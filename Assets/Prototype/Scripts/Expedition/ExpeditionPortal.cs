using UnityEngine;

namespace DungeonProto.Expedition
{
    /// <summary>
    /// 포탈 하나의 씬 오브젝트. 문틀 모양이고, 안으로 걸어 들어가면 ExpeditionGame 이 처리한다.
    /// 물리 이벤트를 쓰지 않고 "플레이어가 문틀 안의 상자에 들어왔는가"를 ExpeditionGame 이 매 프레임 본다.
    /// 로컬 +Z 가 문을 지나는 방향이고, 원점은 문턱의 가운데(바닥 높이)다.
    /// </summary>
    public class ExpeditionPortal : MonoBehaviour
    {
        /// <summary>PortalPlan 에서의 번호. 기지에서 던전으로 들어가는 문은 -1 이다.</summary>
        public int index = -1;
        /// <summary>들어온 것으로 치는 상자의 크기 (폭, 높이, 깊이).</summary>
        public Vector3 enterSize = new Vector3(1.3f, 2.2f, 0.7f);
        /// <summary>이 포탈이 보내는 자리와 바라볼 방향(도).</summary>
        public Vector3 destination;
        public float destinationYaw;

        /// <summary>주어진 자리(발 위치)가 문틀 안에 있는지.</summary>
        public bool Contains(Vector3 worldFeet)
        {
            var local = transform.InverseTransformPoint(worldFeet);
            return Mathf.Abs(local.x) <= enterSize.x * 0.5f && local.y >= -0.5f && local.y <= enterSize.y && Mathf.Abs(local.z) <= enterSize.z * 0.5f;
        }

        /// <summary>
        /// 문틀을 만든다: 빛나는 기둥 둘과 윗막이, 안쪽의 반투명한 면, 같은 색의 빛.
        /// 기둥에는 콜라이더를 두어 옆으로 비껴 들어가지 못하게 한다.
        /// </summary>
        public static ExpeditionPortal Create(Transform parent, string name, Vector3 worldPosition, float yaw, Vector2 size, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(worldPosition, Quaternion.Euler(0f, yaw, 0f));
            var portal = go.AddComponent<ExpeditionPortal>();
            portal.enterSize = new Vector3(size.x, size.y, 0.7f);

            const float t = 0.18f;
            var frame = ExpeditionVisuals.Emissive(color);
            foreach (float side in new[] { -1f, 1f })
                ExpeditionVisuals.Box(go.transform, "Post", new Vector3(side * (size.x * 0.5f + t * 0.5f), (size.y + t) * 0.5f, 0f), new Vector3(t, size.y + t, t), frame);
            ExpeditionVisuals.Box(go.transform, "Lintel", new Vector3(0f, size.y + t * 0.5f, 0f), new Vector3(size.x, t, t), frame);
            ExpeditionVisuals.Quad(go.transform, "Surface", new Vector3(0f, size.y * 0.5f, 0f), size, ExpeditionVisuals.Overlay(new Color(color.r, color.g, color.b, 0.35f)));
            ExpeditionVisuals.PointLight(go.transform, new Vector3(0f, size.y * 0.6f, 0f), color, 7f, 6f);
            return portal;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.8f, 0.4f, 1f, 0.8f);
            Gizmos.DrawWireCube(new Vector3(0f, enterSize.y * 0.5f, 0f), enterSize);
            Gizmos.matrix = Matrix4x4.identity;
            Gizmos.DrawLine(transform.position + Vector3.up, destination + Vector3.up);
            Gizmos.DrawWireSphere(destination + Vector3.up, 0.4f);
        }
    }
}
