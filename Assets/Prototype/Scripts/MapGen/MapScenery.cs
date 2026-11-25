using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 장면. 가구와 소품을 배치한 묶음 프리팹의 뿌리에 붙인다.
    /// 조각의 장면 자리(MapSlot, Scene)에 들어간다. 원점은 자리의 바닥 가운데이고, size 는 이 장면이 차지하는 상자의 크기다.
    /// 장면 자리의 크기가 size 이상일 때만 들어간다. 같은 껍데기에 장면만 바꿔 넣어 방을 다르게 보이게 한다.
    /// </summary>
    public class MapScenery : MonoBehaviour
    {
        [Tooltip("장면의 크기(m). 가로, 높이, 세로.")]
        public Vector3 size = new Vector3(4f, 3f, 4f);

        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.6f, 0.9f, 0.9f);
            Gizmos.DrawWireCube(new Vector3(0f, size.y * 0.5f, 0f), size);
        }
    }
}
