using UnityEngine;

namespace DungeonProto.DungeonGen
{
    /// <summary>소켓의 유형. 연결 소켓은 같은 구역의 조각끼리, 출입 소켓은 기본 구역과 테마 구역 사이를 잇는다.</summary>
    public enum SocketKind
    {
        /// <summary>연결 소켓: 같은 구역끼리.</summary>
        Connect,
        /// <summary>출입 소켓: 서로 다른 구역끼리. "구역 입구" 조각에만 둔다.</summary>
        Entrance,
    }

    /// <summary>소켓이 붙는 면.</summary>
    public enum SocketFace
    {
        /// <summary>벽: 조각의 테두리에서 옆 조각과 만난다.</summary>
        Wall,
        /// <summary>바닥·천장: 칸의 가운데에서 바로 아래나 위의 조각과 만난다. 위 조각의 바닥에 놓은 것이 아래 조각의 천장에 놓은 같은 소켓과 붙는다.</summary>
        FloorCeiling,
    }

    /// <summary>
    /// 소켓 한 종류의 설정. 같은 SocketType 끼리만 붙는다.
    /// 관리 툴의 소켓 탭에서 만들고 고친다. 손으로 값을 고친 뒤에는 툴에서 "바꾼 내용 적용"을 눌러야 소켓 프리팹에 반영된다.
    /// </summary>
    public class SocketType : ScriptableObject
    {
        [Tooltip("화면에 보이는 이름")]
        public string displayName = "소켓";

        public SocketKind kind = SocketKind.Connect;

        [Tooltip("붙는 면. 벽 소켓은 옆 조각과, 바닥·천장 소켓은 바로 아래나 위의 조각과 만난다. 소켓을 만들 때 정하고 나중에 바꾸지 않는다.")]
        public SocketFace face = SocketFace.Wall;

        [Tooltip("겸용 소켓: 연결 소켓이면서 다른 구역을 붙이는 출입구로도 쓰인다 (한 번에 한 가지로만 쓰인다). 유형이 연결일 때만 뜻이 있다. 소켓 탭의 \"역할\"에서 연결과 출입구를 모두 켜면 켜진다.")]
        public bool alsoEntrance;

        [Tooltip("너비(m). 바닥·천장 소켓은 정사각형 구멍의 한 변이다.")]
        public float width = 2f;

        [Tooltip("높이(m). 바닥·천장 소켓에서는 쓰지 않는다.")]
        public float height = 2.6f;

        [Tooltip("씬에서 보이는 반투명 상자의 색")]
        public Color color = new Color(0.2f, 0.82f, 0.88f, 0.4f);

        [Tooltip("다른 조각과 이어졌을 때 켤 것 (문틀 등). 두 조각 중 한쪽 것만 켠다. 비워 두면 아무것도 놓지 않는다.")]
        public GameObject connectedPrefab;

        [Tooltip("어디와도 이어지지 않았을 때 놓을 프리팹 (막는 벽, 바닥·천장 소켓은 구멍을 메우는 판). 조각의 소켓마다 다른 것으로 바꿀 수 있다.")]
        public GameObject blockerPrefab;

        [Tooltip("조각에 놓는 소켓 프리팹. 툴이 만든다.")]
        public GameObject socketPrefab;

        [Header("등장")]
        [Tooltip("이 소켓에서 가지나 고리가 뻗을 가능성의 무게. 1이 기본이다. 조각 안의 소켓마다 다른 값으로 바꿀 수 있다.")]
        public float defaultChance = 1f;

        [Tooltip("던전 하나에서 이 소켓이 이어지는 곳의 최소 수. 0이면 제한이 없다.")]
        public int minLinks;

        [Tooltip("던전 하나에서 이 소켓이 이어지는 곳의 최대 수. 0이면 제한이 없다.")]
        public int maxLinks;

        public string Label => string.IsNullOrEmpty(displayName) ? name : displayName;

        /// <summary>같은 구역의 조각과 잇는 연결 소켓으로 쓰이는지 (연결 소켓이거나 겸용 소켓).</summary>
        public bool IsConnect => kind == SocketKind.Connect;

        /// <summary>다른 구역을 붙이는 출입구로 쓰이는지 (출입 소켓이거나 겸용 소켓).</summary>
        public bool IsEntrance => kind == SocketKind.Entrance || alsoEntrance;

        /// <summary>겸용 소켓인지: 연결 소켓이면서 출입구로도 쓰인다.</summary>
        public bool IsDual => kind == SocketKind.Connect && alsoEntrance;

        /// <summary>바닥·천장 소켓인지.</summary>
        public bool IsVertical => face == SocketFace.FloorCeiling;
    }
}
