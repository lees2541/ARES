using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 던전 설정. 생성기에 넣는 값 전부다. 같은 설정과 같은 시드는 같은 지형을 만든다.
    /// 1단계에서는 구역을 하나만 쓴다 (zones 의 첫 항목).
    /// </summary>
    [CreateAssetMenu(menuName = "Dungeon Prototype/Map Gen/Map Gen Settings", fileName = "MapGen_")]
    public class MapGenSettings : ScriptableObject
    {
        public MapGrid grid;
        public int seed = 1234;

        [Header("범위")]
        [Tooltip("던전이 들어갈 수 있는 범위(칸). x = 가로, y = 층 수, z = 세로.")]
        public Vector3Int sizeInCells = new Vector3Int(24, 1, 24);
        [Tooltip("입구 조각. 범위의 남쪽 가운데에 놓는다.")]
        public MapModule entrance;

        [Header("구역")]
        public List<ZoneSettings> zones = new List<ZoneSettings>();

        [Header("검증")]
        [Tooltip("검증에서 떨어졌을 때 다시 만들어 보는 횟수의 상한.")]
        [Min(1)] public int maxAttempts = 20;
        [Tooltip("고리 수의 최소값. 이보다 적으면 다시 만든다.")]
        [Min(0)] public int minLoops;
        [Tooltip("고리 위에 있는 조각의 비율의 최소값. 이보다 낮으면 다시 만든다. 0 이면 보지 않는다. 이 비율이 낮은 맵은 나무 모양이라, 갈림에서 들어간 길로 되돌아 나와야 한다.")]
        [Range(0f, 1f)] public float minLoopModuleRatio;
        [Tooltip("막다른 끝 수의 최대값. 0 이면 보지 않는다.")]
        [Min(0)] public int maxDeadEnds;
        [Tooltip("막힌 연결부 비율의 최대값. 1 이면 보지 않는다.")]
        [Range(0f, 1f)] public float maxBlockedSocketRatio = 1f;

        [Header("짓기 (그레이박스)")]
        [Tooltip("빈 곳을 향한 개방 변에 세우는 벽의 높이(m).")]
        [Min(0.5f)] public float closureWallHeight = 3f;
        public Material closureMaterial;
        public Material blockerMaterial;

        public float CellSize => grid != null ? grid.cellSize : MapGrid.DefaultCellSize;
        public float LevelHeight => grid != null ? grid.levelHeight : MapGrid.DefaultLevelHeight;
    }
}
