using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.TileGen
{
    public enum FlowStepType
    {
        /// <summary>사람이 고른 조각 하나 (입구, 출구, 고정된 방).</summary>
        Node,
        /// <summary>구간 규칙으로 채우는 구간.</summary>
        Line,
    }

    /// <summary>던전 흐름의 한 단계.</summary>
    [Serializable]
    public class FlowStep
    {
        [Tooltip("사람이 읽는 이름 (예: 마트 입구)")]
        public string label = "";
        public FlowStepType type = FlowStepType.Line;

        [Header("노드일 때")]
        [Tooltip("이 노드의 구역 이름")]
        public string zone = "";
        [Tooltip("이 자리에 놓을 조각의 묶음. 보통 조각 하나만 든 묶음이다")]
        public TileSet[] nodeTileSets = new TileSet[0];
        [Tooltip("켜면 앞 조각과 걸어서 이어지지 않는다. 떨어진 자리에서 새로 시작하고 포탈로 잇는다")]
        public bool portalBefore;
        [Tooltip("이 노드에서 가지를 낼 때 쓰는 구간 규칙. 비워 두면 가지를 내지 않는다")]
        public PathArchetype nodeBranchArchetype;

        [Header("선일 때")]
        [Tooltip("다른 선과 견준 상대 길이")]
        [Min(0.01f)] public float lineLength = 1f;
        [Tooltip("이 구간에 쓸 구간 규칙. 여러 개면 생성할 때마다 하나를 고른다")]
        public PathArchetype[] archetypes = new PathArchetype[0];
    }

    /// <summary>무작위에 맡기지 않고 끼워 넣는 특별 조각.</summary>
    [Serializable]
    public class InjectedTile
    {
        public string label = "";
        public string zone = "";
        public TileSet[] tileSets = new TileSet[0];
        [Tooltip("놓일 수 있는 깊이 범위. 0 은 주 경로의 시작, 1 은 끝")]
        public Vector2 depthRange = new Vector2(0f, 1f);
        [Tooltip("켜면 주 경로의 한 칸을 차지하고, 끄면 주 경로 조각 옆에 가지로 붙는다")]
        public bool onMainPath;
        [Tooltip("켜면 놓지 못했을 때 던전 전체를 다시 만든다")]
        public bool required = true;
    }

    /// <summary>
    /// 던전 흐름. 던전 전체의 뼈대다. 노드(사람이 고른 조각 하나)와 선(구간 규칙으로 채우는 구간)을 차례로 적는다.
    /// 첫 단계와 마지막 단계는 노드여야 한다 (시작 조각과 목표 조각).
    /// </summary>
    [CreateAssetMenu(menuName = "Dungeon Prototype/Tile Gen/Dungeon Flow", fileName = "Flow_New")]
    public class DungeonFlow : ScriptableObject
    {
        [Tooltip("주 경로의 조각 수 (최소, 최대). 노드도 한 칸씩 차지한다")]
        public Vector2Int length = new Vector2Int(8, 12);

        public List<FlowStep> steps = new List<FlowStep>();

        [Tooltip("던전에 꼭 있어야 하는 특별 조각")]
        public List<InjectedTile> injected = new List<InjectedTile>();

        [Header("고리와 다듬기")]
        [Tooltip("서로 다른 길의 문 자리가 맞닿았을 때 이어 줄 확률. 고리(돌아가는 길)는 여기서 생긴다")]
        [Range(0f, 1f)] public float connectionChance = 0.5f;

        [Tooltip("열린 구역의 이름. 열린 구역끼리는 맞닿은 문 자리가 구역을 넘어 이어진다. 여기에 없는 구역(닫힌 구역)은 주 경로와 가지가 낸 길로만 드나든다")]
        public string[] openZones = new string[0];

        [Tooltip("가지 끝에 남은 통로 조각을 잘라 낸다")]
        public bool trimCorridorEnds = true;
    }
}
