using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 등장 풀: 구역 여럿을 묶고, 그 가운데 정한 수만큼만 던전에 등장시킨다.
    /// 최소 1, 최대 1이면 묶은 구역 가운데 하나가 반드시 나온다. 어느 구역이 뽑히는지는 구역의 등장 확률이 무게다.
    /// </summary>
    [System.Serializable]
    public class ZonePool
    {
        public string name = "풀";
        public List<ZoneDefinition> zones = new List<ZoneDefinition>();
        [Tooltip("이 풀에서 등장하는 구역 수의 최소")]
        public int min = 1;
        [Tooltip("이 풀에서 등장하는 구역 수의 최대")]
        public int max = 1;
    }

    /// <summary>
    /// 던전 하나. 이 던전에 쓰는 구역과 생성 설정(주 경로, 층, 가지, 고리, 이음 통로, 맵 크기 한계)을 묶는다.
    /// 설정의 숫자는 아직 정해진 값이 아니다. 시험하며 맞추는 처음 값이다 (Docs/02_시스템/던전-생성기.md 의 "임시 가정").
    /// </summary>
    public class DungeonDefinition : ScriptableObject
    {
        [Tooltip("화면에 보이는 이름")]
        public string displayName = "던전";

        [Tooltip("폴더 이름에 쓰는 영문 이름 (예: Mall)")]
        public string codeName = "Dungeon";

        [Tooltip("이 던전의 구역. 툴이 구역을 만들고 지울 때 맞춘다.")]
        public List<ZoneDefinition> zones = new List<ZoneDefinition>();

        [Header("주 경로")]
        [Tooltip("주 경로의 수. 시작 조각에서 서로 다른 쪽으로 나간다 (둘이면 서로 반대 방향).")]
        public int mainPathCount = 2;
        [Tooltip("주 경로 하나에 놓는 기본 구역 조각 수의 최소 (시작 조각과 끝의 목표는 빼고)")]
        public int mainPathLengthMin = 5;
        public int mainPathLengthMax = 7;

        [Header("층")]
        [Tooltip("쓸 수 있는 층의 범위. 0이 시작 조각의 층. 둘이 같으면 층 이동 조각을 쓰지 않는다.")]
        public int levelMin = 0;
        public int levelMax = 0;
        [Tooltip("기본 구역이 \"층 이동\" 조각으로 층을 바꾼다.")]
        public bool useBaseLevelChange = true;
        [Tooltip("출입 소켓과 안쪽 소켓이 다른 층에 있는 구역 입구(층을 바꾸는 구역 입구)를 쓴다. 구역이 기본 구역의 위나 아래에 놓일 수 있다.")]
        public bool useLevelChangingEntrances = true;
        [Tooltip("바닥·천장 소켓으로 위아래 조각을 잇는다 (중개 방에서 아래로 떨어지는 구역 입구 등).")]
        public bool useVerticalSockets = true;

        [Header("등장 풀")]
        [Tooltip("구역 여럿을 묶고 그 가운데 정한 수만큼만 등장시킨다. 풀에 넣지 않은 구역은 항상 나온다. 구역 하나는 풀 하나에만 넣는다.")]
        public List<ZonePool> pools = new List<ZonePool>();

        [Header("기본 구역의 가지")]
        public int branchCountMin = 3;
        public int branchCountMax = 5;
        public int branchDepthMin = 1;
        public int branchDepthMax = 3;

        [Header("길의 모양")]
        [Tooltip("곧게 뻗는 정도. 1에 가까울수록 주 경로가 곧다.")]
        [Range(0f, 1f)] public float straightness = 0.6f;
        [Tooltip("이미 놓인 두 조각의 소켓이 마주 볼 때 이을 확률 (기본 구역). 높을수록 길이 여러 갈래가 된다.")]
        [Range(0f, 1f)] public float loopChance = 0.7f;
        [Tooltip("한두 칸 차이로 이어지지 못한 두 소켓을 짧은 통로로 잇는다 (이음 통로).")]
        public bool useBridges = true;
        [Tooltip("이음 통로의 최대 길이(칸)")]
        public int maxBridgeCells = 2;
        [Tooltip("배치가 끝난 뒤, 아직 열리지 않은 \"들어오기만\" 소켓을 같은 층의 다른 열린 소켓까지 이음 통로로 이을 확률 (소켓마다). 0이면 하지 않는다.")]
        [Range(0f, 1f)] public float entryLinkChance = 0f;
        [Tooltip("위의 이어 주기에 쓰는 이음 통로의 최대 길이(칸)")]
        public int entryLinkCells = 4;

        [Header("크기 한계")]
        [Tooltip("시작 조각에서 이 칸 수보다 멀리 놓지 않는다.")]
        public int maxExtentCells = 40;
        [Tooltip("규칙을 다 지킨 배치가 나올 때까지 다시 해 보는 횟수")]
        public int maxAttempts = 24;

        public string Label => string.IsNullOrEmpty(displayName) ? name : displayName;
    }
}
