using UnityEngine;

namespace DungeonProto.MapGen
{
    public enum MapSlotKind
    {
        /// <summary>장면 자리. 가구와 소품 묶음(장면 프리팹)이 들어간다.</summary>
        Scene,
        /// <summary>지지대 자리. 위층 길을 얹을 때 지지대를 세울 수 있는 곳.</summary>
        Support,
    }

    /// <summary>
    /// 조각 안의 자리 표시. 조각 프리팹 안의 빈 오브젝트에 붙인다.
    /// 자리의 원점은 바닥 가운데이고, size 는 그 자리에 들어갈 수 있는 상자의 크기다.
    /// </summary>
    public class MapSlot : MonoBehaviour
    {
        public MapSlotKind kind = MapSlotKind.Scene;

        [Tooltip("자리의 크기(m). 가로, 높이, 세로.")]
        public Vector3 size = new Vector3(4f, 3f, 4f);

        void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = kind == MapSlotKind.Scene ? new Color(1f, 0.6f, 0.9f, 0.9f) : new Color(1f, 0.9f, 0.3f, 0.9f);
            Gizmos.DrawWireCube(new Vector3(0f, size.y * 0.5f, 0f), size);
        }
    }
}
