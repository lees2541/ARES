using UnityEngine;

namespace DungeonProto.Expedition
{
    /// <summary>포탈을 탔을 때 순서가 맞았는지를 플레이어에게 얼마나 알려 줄지.</summary>
    public enum SequenceFeedback
    {
        /// <summary>알려 주지 않는다. 탈출했을 때만 안다.</summary>
        None,
        /// <summary>맞았는지 틀렸는지만 알려 준다 (화면 색과 글).</summary>
        ResultOnly,
        /// <summary>맞았는지와 몇 번째까지 맞췄는지를 알려 준다.</summary>
        ResultAndProgress,
    }

    /// <summary>핀을 실제 시야의 웨이포인트로 언제 보여 줄지.</summary>
    public enum WaypointMode
    {
        /// <summary>보여 주지 않는다. 지도에만 나온다.</summary>
        Off,
        /// <summary>출력한 지도를 손에 들고 있을 때만 보인다.</summary>
        WhileHoldingMap,
        /// <summary>출력한 지도를 갖고 있으면 (들고 있지 않아도) 보인다.</summary>
        WhileCarryingMap,
    }

    /// <summary>
    /// 포탈 탈출 · 기지 · 지도 작성기 프로토타입의 값 전부. 값은 전부 프로토타입의 임시 값이다.
    /// 설계와 임시 가정은 Docs/02_시스템/프로토타입-포탈-기지-지도.md 에 있다.
    /// </summary>
    [CreateAssetMenu(menuName = "Dungeon Prototype/Expedition/Expedition Settings", fileName = "Expedition_")]
    public class ExpeditionSettings : ScriptableObject
    {
        [Header("포탈")]
        [Tooltip("맵 전체에 놓을 포탈의 수.")]
        [Min(1)] public int portalCount = 5;
        [Tooltip("구역 하나에 놓을 포탈 수의 범위 (최소, 최대). 구역 수가 모자라 전체 수를 채울 수 없으면 최대를 넘겨서 채운다.")]
        public Vector2Int portalsPerZone = new Vector2Int(1, 2);
        [Tooltip("포탈은 칸이 이만큼 이상인 조각(방)에 먼저 놓는다. 그런 조각이 없는 구역에서는 아무 조각에나 놓는다.")]
        [Min(1)] public int portalMinModuleCells = 4;
        [Tooltip("포탈끼리 떨어져 있어야 하는 거리(칸). 자리가 없으면 줄여서 놓는다.")]
        [Min(0)] public int portalSpacingCells = 4;
        [Tooltip("포탈은 벽에 등을 붙여 세운다. 벽에서 문틀까지의 거리(m).")]
        [Range(0.2f, 1f)] public float portalWallGap = 0.4f;
        [Tooltip("포탈 앞에 이만큼(m)은 비어 있어야 한다. 좁은 통로의 옆벽에 놓여 길을 막는 것을 막는다.")]
        [Min(0.5f)] public float portalFrontClear = 2f;
        [Tooltip("포탈이 보내는 자리는 그 포탈에서 이만큼(칸) 넘게 떨어진 곳에서 고른다. 자리가 없으면 줄여서 고른다.")]
        [Min(0)] public int destinationMinDistanceCells = 6;
        [Tooltip("포탈이 보내는 자리는 어떤 포탈에서든 이만큼(칸) 넘게 떨어져 있어야 한다. 도착하자마자 다른 포탈에 들어가는 것을 막는다.")]
        [Min(1)] public int destinationPortalClearCells = 2;
        [Tooltip("탈출하려면 차례로 타야 하는 포탈의 수. 0 이면 포탈 전부다.")]
        [Min(0)] public int sequenceLength;
        [Tooltip("포탈을 타거나 기지를 드나든 뒤 이 시간(초) 동안은 포탈이 반응하지 않는다.")]
        [Min(0f)] public float teleportCooldown = 1f;
        [Tooltip("포탈을 탔을 때 순서가 맞았는지를 얼마나 알려 줄지.")]
        public SequenceFeedback sequenceFeedback = SequenceFeedback.ResultAndProgress;
        [Tooltip("포탈마다 색을 다르게 한다. 끄면 모두 같은 색이라 자리로만 구분해야 한다.")]
        public bool distinctPortalColors;
        public Color portalColor = new Color(0.7f, 0.35f, 1f);
        [Tooltip("포탈 문틀의 안쪽 폭과 높이(m).")]
        public Vector2 portalSize = new Vector2(1.3f, 2.2f);

        [Header("기지")]
        [Tooltip("기지 방의 안쪽 크기(m). x = 가로, y = 높이, z = 세로.")]
        public Vector3 baseSize = new Vector3(10f, 3.4f, 8f);
        [Tooltip("기지를 맵의 서쪽 끝에서 이만큼(m) 떨어뜨려 짓는다.")]
        [Min(4f)] public float baseGap = 24f;
        [Tooltip("기지 벽에 거는 큰 지도의 한 변의 길이(m).")]
        [Min(0.5f)] public float boardSize = 3f;
        [Tooltip("기지 조명의 밝기와 닿는 거리(m).")]
        public float baseLightIntensity = 14f;
        public float baseLightRange = 14f;
        public Material baseFloorMaterial;
        public Material baseWallMaterial;
        public Material baseDeviceMaterial;

        [Header("지도 작성기")]
        [Tooltip("지도 작성기가 주변을 기록하는 거리(m). 이 안에서 눈에 보이는 칸이 기록된다.")]
        [Min(1f)] public float recordRadius = 9f;
        [Tooltip("기록을 살피는 간격(초).")]
        [Min(0.05f)] public float recordInterval = 0.2f;
        [Tooltip("기지에 업데이트(백업)하면 작성기에 담긴 기록을 비운다. 끄면 작성기에 계속 쌓인다.")]
        public bool clearRecorderOnUpload = true;
        [Tooltip("작성기의 화면에 지금 기록 중인 지도를 보여 준다.")]
        public bool recorderScreenShowsMap = true;
        [Tooltip("작성기의 화면에 내 위치를 보여 준다.")]
        public bool recorderShowsPlayer = true;
        [Tooltip("기지에서 업데이트하려면 작성기를 손에 들고 있어야 한다.")]
        public bool uploadNeedsRecorderInHand = true;

        [Header("지도 그림")]
        [Tooltip("지도 그림에서 칸 하나의 크기(픽셀).")]
        [Range(6, 32)] public int pixelsPerCell = 16;
        [Tooltip("기록한 칸에 포탈이 있으면 지도에 표시한다.")]
        public bool showPortalsOnMap = true;
        public Color mapBackground = new Color(0.07f, 0.08f, 0.1f);
        public Color mapWallColor = new Color(0.92f, 0.93f, 0.95f);
        public Color mapFloorColor = new Color(0.3f, 0.36f, 0.42f);
        [Tooltip("바닥 색에 구역의 색을 섞는 정도. 0 이면 구역을 구분하지 않는다.")]
        [Range(0f, 1f)] public float mapZoneTint = 0.45f;
        public Color mapPortalColor = new Color(0.85f, 0.4f, 1f);
        public Color mapPinColor = new Color(1f, 0.3f, 0.25f);
        public Color mapPlayerColor = new Color(0.3f, 1f, 0.5f);
        [Tooltip("손에 든 지도와 작성기 화면의 밝기. 어두운 맵에서도 읽을 수 있게 스스로 빛난다.")]
        [Range(0.1f, 2f)] public float heldMapBrightness = 0.9f;

        [Header("핀과 웨이포인트")]
        [Tooltip("꽂을 수 있는 핀의 수.")]
        [Min(1)] public int maxPins = 8;
        [Tooltip("이 거리(m) 안에 있는 핀을 다시 찍으면 그 핀을 뽑는다.")]
        [Min(0.1f)] public float pinRemoveDistance = 2.5f;
        [Tooltip("핀을 실제 시야의 웨이포인트로 언제 보여 줄지. 출력한 지도에 찍혀 있는 핀만 보인다.")]
        public WaypointMode waypointMode = WaypointMode.WhileCarryingMap;
        [Tooltip("웨이포인트가 벽을 투과해서 보인다. 끄면 가려진 것은 보이지 않는다.")]
        public bool waypointsThroughWalls = true;
        [Tooltip("웨이포인트로 쓸 프리팹 (Hovl Studio 의 Way points, Loop version 폴더의 것). 비우면 단순한 기둥으로 대신한다.")]
        public GameObject waypointPrefab;
        [Tooltip("웨이포인트의 크기 배율.")]
        [Min(0.1f)] public float waypointScale = 1f;
        [Tooltip("멀리 있는 웨이포인트를 거리에 맞춰 키워서 화면에서 비슷한 크기로 보이게 한다. 0 이면 키우지 않는다. 값은 '이 거리(m)부터 키운다'이다.")]
        [Min(0f)] public float waypointGrowDistance = 12f;
        [Tooltip("대신 쓰는 기둥의 색.")]
        public Color waypointColor = new Color(0.2f, 0.95f, 1f);

        [Header("시험용")]
        [Tooltip("시험용 글쇠를 켠다. F5 기지로 돌아가기, F6 다음 차례의 포탈 앞으로 가기, F7 작성기에 맵 전체를 기록하기, F8 포탈의 차례 보기.")]
        public bool debugKeys = true;
        [Tooltip("시험용: 시작할 때부터 포탈의 차례를 보여 준다 (포탈 위에 타는 차례의 숫자가 뜨고 벽 너머로도 보인다). 플레이 중에는 F8 로 켜고 끈다.")]
        public bool debugShowSequence;
    }
}
