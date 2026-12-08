using UnityEngine;
using DungeonProto.TileGen.Core;

namespace DungeonProto.TileGen
{
    /// <summary>
    /// 조각. 방 하나 또는 통로 하나다. 조각 프리팹의 뿌리 오브젝트에 붙인다.
    /// 원점은 조각의 (-X, -Z) 모서리 바닥이고, 조각은 원점에서 +X, +Z 쪽으로 칸 수만큼 뻗는다.
    /// 생성기는 이 상자로만 겹침을 판정하므로 내용물이 상자 밖으로 나가면 안 된다.
    /// </summary>
    [DisallowMultipleComponent]
    public class DungeonTile : MonoBehaviour
    {
        [Tooltip("이 조각이 속한 구역의 이름. 비워 두면 놓인 자리(구간, 노드)의 구역을 따른다")]
        public string zone = "";

        [Tooltip("Room: 방. Corridor: 통로(가지 끝에 남으면 잘라 낸다). Special: 입구, 출구처럼 자리를 정해 주는 조각")]
        public TileKind kind = TileKind.Room;

        [Tooltip("조각의 크기를 칸 수로 적는다 (X, 층, Z). 한 칸은 4 m, 한 층은 4 m 다")]
        public Vector3Int cells = new Vector3Int(1, 1, 1);

        [Tooltip("생성기가 90도씩 돌려 놓아도 되는지")]
        public bool allowRotation = true;

        [Tooltip("같은 조각이 되풀이되는 것을 어디까지 허용하는지")]
        public TileRepeat repeat = TileRepeat.Allow;

        [Header("생성 결과 (생성기가 채운다)")]
        [Tooltip("지형에서의 번호. 프리팹에서는 -1")]
        public int placedIndex = -1;
        public string placedZone = "";
        [Tooltip("던전 흐름의 노드이거나 끼워 넣은 특별 조각이면 그 이름")]
        public string placedLabel = "";
        public bool onMainPath;
        [Tooltip("주 경로의 시작(0)부터 끝(1)까지에서의 위치")]
        public float depth;

        /// <summary>조각의 크기(m). 원점에서 이만큼 뻗는다.</summary>
        public Vector3 Size => new Vector3(
            Mathf.Max(1, cells.x) * TileStandard.CellSize,
            Mathf.Max(1, cells.y) * TileStandard.LevelHeight,
            Mathf.Max(1, cells.z) * TileStandard.CellSize);

        /// <summary>문 자리 목록. 하이어라키에 놓인 차례이고, 프리팹과 그 복제본에서 같은 차례다.</summary>
        public TileDoorway[] Doorways => GetComponentsInChildren<TileDoorway>(true);

        void OnDrawGizmos()
        {
            Vector3 size = Size;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 1f, 1f, 0.35f);
            Gizmos.DrawWireCube(size * 0.5f, size);
            Gizmos.matrix = Matrix4x4.identity;
        }

        void OnDrawGizmosSelected()
        {
            // 칸의 경계를 바닥에 그린다. 문 자리는 이 선이 만나는 변의 가운데에 온다
            Vector3 size = Size;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.9f, 0.2f, 0.6f);
            for (int x = 0; x <= cells.x; x++)
                Gizmos.DrawLine(new Vector3(x * TileStandard.CellSize, 0.02f, 0f), new Vector3(x * TileStandard.CellSize, 0.02f, size.z));
            for (int z = 0; z <= cells.z; z++)
                Gizmos.DrawLine(new Vector3(0f, 0.02f, z * TileStandard.CellSize), new Vector3(size.x, 0.02f, z * TileStandard.CellSize));
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
