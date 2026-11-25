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

        [Header("얽힘")]
        [Tooltip("조각을 놓을 때, 이미 놓인 조각의 연결부와 더 많이 마주 보는 자리를 고를 확률. 0 이면 처음 맞는 자리에 놓는다. 클수록 마주 보는 연결부가 늘어 고리가 생길 자리가 많아지고, 막히는 연결부가 준다.")]
        [Range(0f, 1f)] public float alignPreference = 0.8f;
        [Tooltip("위에서 자리를 고를 때 견주어 보는 조각 종류의 수. 1 이면 가중치로 뽑힌 조각 하나의 방향만 고른다. 클수록 잘 맞는 조각이 뽑혀 고리가 늘지만, 조각 풀의 가중치에서 멀어진다.")]
        [Range(1, 6)] public int alignCandidates = 3;
        [Tooltip("서로 다른 조각의 연결부 둘 이상이 마주 보는 빈칸을 1칸짜리 조각(복도)으로 메울 확률. 메운 자리가 고리가 된다. 메움 조각은 칸 예산에 넣지 않는다.")]
        [Range(0f, 1f)] public float gapFillChance = 0.5f;
        [Tooltip("이미 놓인 조각끼리 마주 본 연결부를 이을 확률. 클수록 고리가 많아진다.")]
        [Range(0f, 1f)] public float loopChance = 0.7f;
    }
}
