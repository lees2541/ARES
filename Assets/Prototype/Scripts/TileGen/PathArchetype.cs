using UnityEngine;

namespace DungeonProto.TileGen
{
    /// <summary>
    /// 구간 규칙. 던전 흐름의 한 구간(선)에서 쓸 조각 묶음과 가지치기 방식이다.
    /// 구역마다 하나 이상 만든다.
    /// </summary>
    [CreateAssetMenu(menuName = "Dungeon Prototype/Tile Gen/Path Archetype", fileName = "Arch_New")]
    public class PathArchetype : ScriptableObject
    {
        [Tooltip("이 구간에 놓이는 조각의 구역 이름")]
        public string zone = "";

        [Tooltip("이 구간에서 뽑을 조각 묶음")]
        public TileSet[] tileSets = new TileSet[0];

        [Tooltip("가지의 마지막에 놓을 조각 묶음 (막다른 방). 비워 두면 위 묶음에서 뽑는다")]
        public TileSet[] branchCapSets = new TileSet[0];

        [Header("가지")]
        [Tooltip("주 경로 조각 하나에서 나는 가지의 수 (최소, 최대)")]
        public Vector2Int branchCount = new Vector2Int(0, 1);

        [Tooltip("가지 하나의 조각 수 (최소, 최대)")]
        public Vector2Int branchDepth = new Vector2Int(1, 3);

        [Tooltip("가지에 놓인 조각에서 가지가 한 번 더 날 확률. 미로 같은 구간에 쓴다")]
        [Range(0f, 1f)] public float subBranchChance;

        [Tooltip("켜면 이 구간의 가지는 통로로 끝나도 잘라 내지 않는다. 막다른 길이 필요한 미로에 쓴다")]
        public bool keepDeadEnds;

        [Header("모양")]
        [Tooltip("길이 직진을 고를 확률. 높을수록 곧게 뻗는다")]
        [Range(0f, 1f)] public float straighten;
    }
}
