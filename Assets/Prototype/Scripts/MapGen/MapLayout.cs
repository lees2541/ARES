using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>놓인 조각 하나.</summary>
    public class PlacedModule
    {
        public MapModule prefab;
        /// <summary>구역의 조각 풀에서의 순서. 입구는 -1.</summary>
        public int entryIndex;
        public int zoneIndex;
        /// <summary>돌린 뒤의 발자국에서 가장 작은 칸이 놓인 칸.</summary>
        public Vector3Int origin;
        /// <summary>90도 단위 회전 횟수 (0 ~ 3). 위에서 볼 때 시계 방향이다.</summary>
        public int rotation;
        /// <summary>뿌리(원점)가 올 자리. 칸 단위이고, 돌리면 원점이 발자국의 다른 모서리로 가기 때문에 origin 과 다를 수 있다.</summary>
        public Vector3Int pivotCell;
        /// <summary>이 조각이 차지한 칸 (던전 좌표).</summary>
        public readonly List<Vector3Int> cells = new List<Vector3Int>();
        /// <summary>입구에서 몇 조각을 거쳐 닿는지. 닿지 못하면 -1.</summary>
        public int depth = -1;
        /// <summary>이 조각이 붙은 조각 (주 경로와 곁가지의 부모). 입구는 -1.</summary>
        public int parent = -1;
    }

    /// <summary>변 하나를 어떻게 처리했는지.</summary>
    public enum FaceResult
    {
        /// <summary>아직 정하지 않았다.</summary>
        Pending,
        /// <summary>조각의 벽이 그대로 경계다. 할 일이 없다.</summary>
        Wall,
        /// <summary>가로막이를 그대로 둔다.</summary>
        Barrier,
        /// <summary>연결부를 이었다. 지나갈 수 있다.</summary>
        Connected,
        /// <summary>개방 변끼리 맞닿아 열려 있다. 지나갈 수 있다.</summary>
        OpenLink,
        /// <summary>연결부를 막음으로 닫는다.</summary>
        Blocked,
        /// <summary>개방 변이 옆 조각의 벽이나 막힌 연결부를 보고 있다. 할 일이 없다.</summary>
        Faced,
        /// <summary>빈 곳을 보고 있어서 벽을 세운다.</summary>
        Closure,
    }

    /// <summary>놓인 조각의 바깥쪽 변 하나 (던전 좌표).</summary>
    public class PlacedFace
    {
        public int module;
        public Vector3Int cell;
        public EdgeDir dir;
        public EdgeKind kind;
        public SocketType socket;
        public int walkGroup;
        public FaceResult result = FaceResult.Pending;
        /// <summary>맞닿은 변의 번호. 없으면 -1.</summary>
        public int other = -1;
        /// <summary>조각을 놓을 때 이은 변(주 경로, 곁가지)이면 true. 고리로 이은 변은 false.</summary>
        public bool treeLink;
        /// <summary>구역과 구역을 잇는 관문이면 true.</summary>
        public bool gate;

        public bool Passable => result == FaceResult.Connected || result == FaceResult.OpenLink;
    }

    /// <summary>지형의 값. "길 잃기를 다루는 값"을 포함한다.</summary>
    public class MapStats
    {
        public int modules, cells;
        /// <summary>서로 이어진 조각 쌍의 수 (문과 트인 변 모두).</summary>
        public int links;
        /// <summary>공간의 수. 개방 변으로 트여 이어진 조각들을 한 공간으로 센다.</summary>
        public int spaces;
        /// <summary>이어진 문(연결부)의 수.</summary>
        public int doors;
        /// <summary>고리의 수. 문 수 - (공간 수 - 1). 다른 길로 같은 곳에 돌아올 수 있는 경우의 수다.</summary>
        public int loops;
        /// <summary>문이 하나뿐인 공간의 수 (입구가 있는 공간 제외).</summary>
        public int deadEnds;
        /// <summary>조각 기준 고리. 이어진 조각 쌍 - (조각 수 - 1). 트인 변으로 이어진 통로망의 고리까지 센다.</summary>
        public int moduleLoops;
        /// <summary>이어진 조각이 하나뿐인 조각의 수 (입구 제외).</summary>
        public int moduleDeadEnds;
        /// <summary>
        /// 고리 위에 있는 조각의 수. 그 조각을 지나 다른 길로 돌아올 수 있다는 뜻이다.
        /// 나머지 조각은 들어간 길로 되돌아 나와야 한다. 이 비율이 낮으면 길이 한 방향으로만 나 있다고 느낀다.
        /// </summary>
        public int loopModules;
        /// <summary>갈림의 수. 이어진 조각이 셋 이상인 조각이다. 어느 쪽으로 갈지 골라야 하는 곳이다.</summary>
        public int junctions;
        /// <summary>
        /// 고리의 크기(평균). 고리 위의 이음마다, 그 이음을 지나 다른 길로 제자리에 돌아오는 가장 짧은 한 바퀴의 조각 수를 재서 평균한 값이다.
        /// 작으면 방 두세 개를 도는 고리이고, 크면 멀리 돌아와야 하는 고리다. 고리가 없으면 0 이다.
        /// </summary>
        public float loopSize;
        /// <summary>고리 잇기로 놓은 길의 수와 그 길에 쓴 칸의 수.</summary>
        public int loopLinks, loopLinkCells;
        /// <summary>
        /// 고리 잇기로 만들려고 한 길의 수 (구역마다 설정의 범위에서 뽑은 값의 합).
        /// 놓인 수가 이보다 훨씬 적으면 수를 늘려도 소용이 없다. 이을 자리가 모자란 것이다.
        /// </summary>
        public int loopLinkTarget;
        /// <summary>구역과 구역을 잇는 관문의 수.</summary>
        public int gates;
        /// <summary>기준점 조각의 수.</summary>
        public int landmarks;
        /// <summary>윗길(위층 길)로 깐 칸의 수.</summary>
        public int upperCells;
        /// <summary>구역마다의 칸 수와 조각 수 (던전 설정의 구역 순서).</summary>
        public int[] zoneCells = new int[0], zoneModules = new int[0];
        public int sockets, blockedSockets;
        /// <summary>입구에서 가장 먼 조각까지 거치는 조각 수.</summary>
        public int deepest;
        public int closures;
        /// <summary>고리를 만들려고 빈칸에 메워 넣은 조각의 수.</summary>
        public int gapFills;
        public float generateMs;

        public float BlockedSocketRatio => sockets > 0 ? (float)blockedSockets / sockets : 0f;
        public float LoopModuleRatio => modules > 0 ? (float)loopModules / modules : 0f;

        public override string ToString()
        {
            string zones = zoneCells.Length > 1 ? $"구역별 칸 {string.Join(" / ", zoneCells)}, 관문 {gates}, " : "";
            return $"조각 {modules}, 칸 {cells}, {zones}공간 {spaces}, 문 {doors}, 고리 {loops} (조각 기준 {moduleLoops}), 막다른 끝 {deadEnds} (조각 기준 {moduleDeadEnds}), " +
                   $"고리 위의 조각 {loopModules} ({LoopModuleRatio * 100f:0}%), 갈림 {junctions}, 고리 크기 {loopSize:0.0}, 고리 잇기 {loopLinks} (목표 {loopLinkTarget}), 윗길 {upperCells}칸, " +
                   $"연결부 {sockets} (막힘 {blockedSockets}, {BlockedSocketRatio * 100f:0}%), 가장 깊은 곳 {deepest}, 벽 세움 {closures}, 계산 {generateMs:0.0} ms";
        }
    }

    /// <summary>
    /// 생성 결과인 지형. 놓인 조각과 변의 처리, 값을 담는다. 씬의 오브젝트는 만들지 않는다.
    /// MapLayoutGenerator 가 만들고 MapBuilder 가 씬에 짓는다. 만든 뒤에는 고치지 않는다.
    /// </summary>
    public class MapLayout
    {
        public MapGenSettings settings;
        public int seed;
        /// <summary>몇 번째 시도에서 나온 것인지 (0 부터).</summary>
        public int attempt;
        public readonly List<PlacedModule> modules = new List<PlacedModule>();
        public readonly List<PlacedFace> faces = new List<PlacedFace>();
        public readonly Dictionary<Vector3Int, int> occupancy = new Dictionary<Vector3Int, int>();
        public readonly MapStats stats = new MapStats();
        /// <summary>검증에서 걸린 것. 비어 있으면 통과다.</summary>
        public readonly List<string> problems = new List<string>();
        /// <summary>지형의 요약값. 같은 설정과 시드면 같아야 한다.</summary>
        public uint hash;

        public bool Valid => problems.Count == 0;

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append($"시드 {seed} (시도 {attempt + 1}번째), 요약값 {hash:X8}\n{stats}");
            foreach (var p in problems) sb.Append("\n검증: " + p);
            return sb.ToString();
        }
    }
}
