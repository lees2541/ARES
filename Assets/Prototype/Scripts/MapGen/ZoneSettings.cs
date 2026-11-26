using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>구역의 조각 풀에 든 조각 하나.</summary>
    [Serializable]
    public class ModuleEntry
    {
        public MapModule prefab;
        [Tooltip("뽑힐 가중치. 클수록 자주 나온다.")]
        [Min(0f)] public float weight = 1f;
        [Tooltip("반드시 나와야 하는 수. 못 채우면 검증에서 떨어진다.")]
        [Min(0)] public int minCount;
        [Tooltip("나올 수 있는 최대 수. 0 이면 제한이 없다.")]
        [Min(0)] public int maxCount;
    }

    /// <summary>구역에서 연결부 유형 하나를 어떤 모양으로 보여 줄지.</summary>
    [Serializable]
    public class SocketLook
    {
        public SocketType type;
        [Tooltip("이어진 연결부에 놓는 모양 (문틀 등). 비우면 아무것도 놓지 않는다.")]
        public List<GameObject> connectors = new List<GameObject>();
        [Tooltip("막힌 연결부에 놓는 모양 (닫힌 문, 난간 등). 비우면 상자로 막는다.")]
        public List<GameObject> blockers = new List<GameObject>();
    }

    /// <summary>
    /// 구역 설정. 구역 하나를 어떤 조각으로, 얼마나 넓게, 얼마나 얽히게 채울지 정한다.
    /// 값은 전부 프로토타입의 임시 값이다.
    /// </summary>
    [CreateAssetMenu(menuName = "Dungeon Prototype/Map Gen/Zone Settings", fileName = "Zone_")]
    public class ZoneSettings : ScriptableObject
    {
        public string label = "구역";
        public Color color = new Color(0.6f, 0.8f, 1f);

        [Header("조각 풀")]
        public List<ModuleEntry> modules = new List<ModuleEntry>();

        [Header("넓이와 모양")]
        [Tooltip("이 구역이 차지할 칸 수의 범위 (최소, 최대). 최대에 닿으면 더 놓지 않는다.")]
        public Vector2Int cellBudget = new Vector2Int(120, 180);
        [Tooltip("주 경로에 이어 놓을 조각 수의 범위. 입구에서 한 줄로 뻗는 길이다.")]
        public Vector2Int mainPathLength = new Vector2Int(8, 12);
        [Tooltip("구역의 첫 조각(입구에 붙는 조각, 관문으로 들어온 조각)을 놓은 뒤에도 빈칸을 보는 연결부(또는 개방 변)가 이만큼 남아야 한다. 그런 자리가 없을 때만 아무 조각이나 놓는다. 0 이면 보지 않는다. 첫 조각이 막다른 방이면 구역이 자라지 못한다.")]
        [Min(0)] public int startFreeFaces;
        [Tooltip("길이 곧게 지나가는 1칸짜리 통로 조각(곧은 것, 그리고 곧게 지나가게 놓인 세 갈래와 네 갈래)을 한 줄로 이어 놓을 수 있는 수의 상한. 넘으면 꺾이는 조각이나 방을 놓는다. 0 이면 제한이 없다. 복도가 일자로 길게 뻗는 것을 막는다.")]
        [Min(0)] public int maxStraightRun;

        [Header("얽힘")]
        [Tooltip("조각을 놓을 때, 이미 놓인 조각의 연결부와 더 많이 마주 보는 자리를 고를 확률. 0 이면 처음 맞는 자리에 놓는다. 클수록 마주 보는 연결부가 늘어 고리가 생길 자리가 많아지고, 막히는 연결부가 준다.")]
        [Range(0f, 1f)] public float alignPreference = 0.8f;
        [Tooltip("위에서 자리를 고를 때 견주어 보는 조각 종류의 수. 1 이면 가중치로 뽑힌 조각 하나의 방향만 고른다. 클수록 잘 맞는 조각이 뽑혀 고리가 늘지만, 조각 풀의 가중치에서 멀어진다.")]
        [Range(1, 6)] public int alignCandidates = 3;
        [Tooltip("서로 다른 조각의 연결부 둘 이상이 마주 보는 빈칸을 1칸짜리 조각(복도)으로 메울 확률. 메운 자리가 고리가 된다. 메움 조각은 칸 예산에 넣지 않는다.")]
        [Range(0f, 1f)] public float gapFillChance = 0.5f;
        [Tooltip("고리 잇기로 만들 길의 수의 범위 (최소, 최대). 곁가지를 뻗는 도중에, 빈 곳을 본 채 남은 연결부(또는 개방 변) 둘을 1칸짜리 조각의 줄로 이어 돌아가는 길을 만든다. 둘 다 0 이면 하지 않는다. 잇는 조각도 칸 예산에 들어간다.")]
        public Vector2Int loopLinks = Vector2Int.zero;
        [Tooltip("고리 잇기에서 잇는 길의 최대 길이(칸).")]
        [Range(1, 8)] public int loopLinkMaxCells = 4;
        [Tooltip("고리 잇기에서, 이미 이 조각 수 안으로 갈 수 있는 두 곳은 잇지 않는다. 클수록 크게 도는 고리만 생긴다.")]
        [Min(2)] public int loopLinkMinDetour = 5;
        [Tooltip("고리 잇기의 길에 놓을 1칸짜리 조각. 조각 풀에 든 것이어야 한다. 비우면 조각 풀의 1칸짜리 조각을 모두 쓴다.")]
        public List<MapModule> loopLinkPieces = new List<MapModule>();
        [Tooltip("고리 잇기의 길에서, 칸마다 옆이 하나 트인 조각(세 갈래)을 고를 확률. 트인 옆에서 곁가지가 뻗거나 다른 길과 이어진다. 0 이면 옆이 막힌 조각만 쓴다. 조각 풀에 세 갈래 조각이 있어야 한다.")]
        [Range(0f, 1f)] public float loopLinkSideChance = 0.3f;

        [Header("윗길 (위층 길)")]
        [Tooltip("윗길 얹기에 쓰는 1칸짜리 조각 (곧은 것, 꺾인 것, 세 갈래, 네 갈래, 끝). 위층 연결부(계단실, 엘리베이터, 복층 조각)에서 시작해, 아래 조각이 '위에 길을 얹을 수 있음'인 칸 위에 깐다. 비우면 깔지 않는다.")]
        public List<MapModule> upperPathPieces = new List<MapModule>();
        [Tooltip("윗길로 깔 칸 수의 범위 (최소, 최대). 깔 자리가 모자라면 덜 깔린다. 구역의 칸 예산과는 따로 센다.")]
        public Vector2Int upperPathCells = Vector2Int.zero;

        // 아래 모양 프리팹의 규칙: 원점이 변의 가운데(그 층의 바닥 높이)이고, 로컬 +Z 가 조각 안쪽을 본다. 폭은 한 칸이다.
        [Header("모양 (비우면 상자로 대신한다)")]
        [Tooltip("장면 풀. 조각의 장면 자리(MapSlot)에 들어갈 가구·소품 묶음. 뿌리에 MapScenery 가 있어야 한다.")]
        public List<GameObject> sceneries = new List<GameObject>();
        [Tooltip("장면 자리를 비워 둘 확률.")]
        [Range(0f, 1f)] public float emptySlotChance = 0.2f;
        [Tooltip("빈 곳을 본 변에 세우는 벽.")]
        public List<GameObject> closureWalls = new List<GameObject>();
        [Tooltip("상자로 벽을 세울 때의 높이(m). 0 이면 던전 설정의 값을 쓴다.")]
        [Min(0f)] public float closureWallHeight;
        [Tooltip("연결부 유형별 모양.")]
        public List<SocketLook> socketLooks = new List<SocketLook>();
        [Tooltip("지붕의 높이(m). 0 이면 지붕을 덮지 않는다. 맵 전체를 덮는 판 하나를 이 높이에 둔다.")]
        [Min(0f)] public float ceilingHeight;
        public Material ceilingMaterial;

        public SocketLook FindLook(SocketType type)
        {
            for (int i = 0; i < socketLooks.Count; i++)
                if (socketLooks[i] != null && socketLooks[i].type == type) return socketLooks[i];
            return null;
        }
        [Tooltip("이미 놓인 조각끼리 마주 본 연결부를 이을 확률. 클수록 고리가 많아진다.")]
        [Range(0f, 1f)] public float loopChance = 0.7f;
    }
}
