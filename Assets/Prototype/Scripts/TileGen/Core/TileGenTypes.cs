using System;
using System.Collections.Generic;

namespace DungeonProto.TileGen.Core
{
    /// <summary>
    /// 조각 잇기 생성기의 계산 부분이 쓰는 자료형. Unity 타입을 쓰지 않는다.
    /// 그래서 씬 없이 시드 수백 개를 돌려 볼 수 있고, 같은 입력이면 어느 컴퓨터에서나 같은 지형이 나온다.
    /// Unity 쪽 에셋(DungeonFlow, TileSet, DungeonTile)은 FlowCompiler 가 이 자료형으로 옮긴다.
    /// </summary>
    public struct Vec3
    {
        public float x, y, z;

        public Vec3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.x - b.x, a.y - b.y, a.z - b.z);

        /// <summary>Y축으로 90도씩 quarterTurns 번 돌린다. Unity 의 Quaternion.Euler(0, 90 * n, 0) 과 같은 방향이다.</summary>
        public Vec3 Rotated(int quarterTurns)
        {
            switch (((quarterTurns % 4) + 4) % 4)
            {
                case 1: return new Vec3(z, y, -x);
                case 2: return new Vec3(-x, y, -z);
                case 3: return new Vec3(-z, y, x);
                default: return this;
            }
        }

        public override string ToString() => $"({x:0.##}, {y:0.##}, {z:0.##})";
    }

    /// <summary>문 자리를 주 경로가 어떻게 지나는지. 지정하지 않으면 어느 쪽으로도 쓴다.</summary>
    public enum DoorwayRole
    {
        /// <summary>들어올 때도 나갈 때도 쓴다.</summary>
        Any,
        /// <summary>들어오는 문 자리. 이 값이 하나라도 있는 조각은 반드시 이 문 자리로 들어온다.</summary>
        EntranceOnly,
        /// <summary>나가는 문 자리. 이 값이 하나라도 있는 조각은 주 경로가 반드시 이 문 자리로 나간다.</summary>
        ExitOnly,
    }

    /// <summary>같은 조각이 되풀이되는 것을 어디까지 허용하는지.</summary>
    public enum TileRepeat
    {
        Allow,
        /// <summary>같은 조각끼리 바로 이어 붙이지 않는다.</summary>
        NoImmediateRepeat,
        /// <summary>던전에 한 번만 나온다.</summary>
        OncePerDungeon,
    }

    /// <summary>조각의 종류. 조각 연결 규칙(어떤 종류끼리 붙어도 되는지)과 가지 다듬기에 쓴다.</summary>
    public enum TileKind
    {
        Room,
        Corridor,
        /// <summary>구역의 입구, 출구, 기준점처럼 사람이 자리를 정해 주는 조각.</summary>
        Special,
    }

    public static class TileKindInfo
    {
        public const int Count = 3;
    }

    /// <summary>문 자리 하나. 위치는 조각 원점 기준이고, 방향은 0:+Z, 1:+X, 2:-Z, 3:-X 다.</summary>
    public class DoorwayShape
    {
        public Vec3 localPosition;
        public int direction;
        public int socket;
        public DoorwayRole role;
    }

    /// <summary>조각 하나의 모양. 겹침은 경계 상자로만 판정한다.</summary>
    public class TileShape
    {
        public int id;
        public string name = "";
        /// <summary>조각이 스스로 적어 둔 구역. 비어 있으면 놓인 자리(구간, 노드)의 구역을 따른다.</summary>
        public string zone = "";
        public TileKind kind;
        public Vec3 boundsMin;
        public Vec3 boundsMax;
        public DoorwayShape[] doorways = Array.Empty<DoorwayShape>();
        public bool allowRotation = true;
        public TileRepeat repeat;

        public bool HasRole(DoorwayRole role)
        {
            for (int i = 0; i < doorways.Length; i++)
                if (doorways[i].role == role) return true;
            return false;
        }
    }

    /// <summary>조각 묶음의 한 줄. 조각과 뽑힐 확률.</summary>
    public class TileChoice
    {
        public int tile;
        /// <summary>주 경로에서 뽑힐 가중치. 0 이면 주 경로에는 나오지 않는다.</summary>
        public float mainWeight = 1f;
        /// <summary>가지 경로에서 뽑힐 가중치. 0 이면 가지에는 나오지 않는다.</summary>
        public float branchWeight = 1f;
        /// <summary>경로의 시작(0)부터 끝(1)까지 가중치에 곱하는 값의 표본. 비어 있으면 1 이다.</summary>
        public float[] depthScale;

        public float ScaleAt(float depth)
        {
            if (depthScale == null || depthScale.Length == 0) return 1f;
            if (depthScale.Length == 1) return depthScale[0];
            float t = Math.Max(0f, Math.Min(1f, depth)) * (depthScale.Length - 1);
            int i = Math.Min((int)t, depthScale.Length - 2);
            float f = t - i;
            return depthScale[i] * (1f - f) + depthScale[i + 1] * f;
        }
    }

    /// <summary>구간 규칙. 한 구간에서 쓸 조각과 가지치기 방식.</summary>
    public class ArchetypeSpec
    {
        public string name = "";
        public string zone = "";
        public TileChoice[] tiles = Array.Empty<TileChoice>();
        /// <summary>가지의 마지막에 놓을 조각. 비어 있으면 tiles 에서 뽑는다.</summary>
        public TileChoice[] branchCapTiles = Array.Empty<TileChoice>();
        public int branchCountMin;
        public int branchCountMax = 1;
        public int branchDepthMin = 1;
        public int branchDepthMax = 3;
        /// <summary>길이 직진을 고를 확률 (0 ~ 1).</summary>
        public float straighten;
        /// <summary>가지에 놓인 조각에서 가지가 한 번 더 날 확률 (0 ~ 1). 미로 같은 구간에 쓴다.</summary>
        public float subBranchChance;
        /// <summary>이 구간의 가지는 통로로 끝나도 잘라 내지 않는다. 막다른 길이 필요한 미로에 쓴다.</summary>
        public bool keepDeadEnds;
    }

    /// <summary>던전 흐름의 한 단계. 노드는 사람이 고른 조각 하나, 선은 구간 규칙으로 채우는 구간이다.</summary>
    public class FlowStepSpec
    {
        public bool isNode;
        public string label = "";
        public string zone = "";
        // 노드
        public TileChoice[] nodeTiles = Array.Empty<TileChoice>();
        /// <summary>앞 조각과 걸어서 이어지지 않는다. 떨어진 자리에서 새로 시작하고 포탈로 잇는다.</summary>
        public bool portalBefore;
        /// <summary>노드에서 가지를 낼 때 쓰는 구간 규칙. 비어 있으면 가지를 내지 않는다.</summary>
        public ArchetypeSpec nodeBranchArchetype;
        // 선
        /// <summary>다른 선과 견준 상대 길이.</summary>
        public float lineLength = 1f;
        public ArchetypeSpec[] archetypes = Array.Empty<ArchetypeSpec>();
    }

    /// <summary>무작위에 맡기지 않고 끼워 넣는 특별 조각.</summary>
    public class InjectedTileSpec
    {
        public string label = "";
        public string zone = "";
        public TileChoice[] tiles = Array.Empty<TileChoice>();
        /// <summary>놓일 수 있는 깊이 범위. 0 은 주 경로의 시작, 1 은 끝.</summary>
        public float depthMin;
        public float depthMax = 1f;
        /// <summary>true 면 주 경로의 한 칸을 차지하고, false 면 주 경로 조각 옆에 가지로 붙는다.</summary>
        public bool onMainPath;
        /// <summary>놓지 못하면 던전 전체를 다시 만든다.</summary>
        public bool required = true;
    }

    public class FlowSpec
    {
        public string name = "";
        /// <summary>주 경로의 조각 수 (최소, 최대).</summary>
        public int lengthMin = 8;
        public int lengthMax = 12;
        public FlowStepSpec[] steps = Array.Empty<FlowStepSpec>();
        public InjectedTileSpec[] injected = Array.Empty<InjectedTileSpec>();
        /// <summary>서로 다른 길의 문 자리가 맞닿았을 때 이어 줄 확률 (0 ~ 1). 고리는 여기서 생긴다.</summary>
        public float connectionChance = 0.5f;
        /// <summary>
        /// 맞닿은 문 자리를 서로 다른 구역 사이에서도 이어도 되는 구역(열린 구역)의 이름.
        /// 여기에 없는 구역(닫힌 구역)은 주 경로와 가지가 낸 길로만 드나든다. 같은 구역 안에서는 언제나 이을 수 있다.
        /// </summary>
        public string[] openZones = Array.Empty<string>();
        /// <summary>가지 끝에 남은 통로 조각을 잘라 낸다.</summary>
        public bool trimCorridorEnds = true;
        /// <summary>붙으면 안 되는 종류 쌍. [a, b] 와 [b, a] 를 같이 채운다. null 이면 전부 허용.</summary>
        public bool[,] forbiddenKinds;
        /// <summary>소켓끼리 이어질 수 있는지. null 이면 같은 번호끼리만 이어진다.</summary>
        public bool[,] socketMatch;

        public bool SocketsMatch(int a, int b)
        {
            if (socketMatch == null) return a == b;
            if (a < 0 || b < 0 || a >= socketMatch.GetLength(0) || b >= socketMatch.GetLength(1)) return false;
            return socketMatch[a, b] || socketMatch[b, a];
        }

        public bool IsOpenZone(string zone)
        {
            if (openZones == null) return false;
            for (int i = 0; i < openZones.Length; i++)
                if (openZones[i] == zone) return true;
            return false;
        }

        public bool KindsAllowed(TileKind a, TileKind b)
        {
            if (forbiddenKinds == null) return true;
            return !forbiddenKinds[(int)a, (int)b] && !forbiddenKinds[(int)b, (int)a];
        }
    }

    public class GeneratorOptions
    {
        public int seed;
        /// <summary>던전 흐름에 적은 길이에 곱하는 값. 흐름을 고치지 않고 던전 크기만 바꾼다.</summary>
        public float lengthMultiplier = 1f;
        /// <summary>실패하면 처음부터 다시 만드는 횟수의 상한.</summary>
        public int maxAttempts = 20;
        /// <summary>한 번의 시도에서 조각을 대 보는 횟수의 상한. 넘으면 그 시도를 버린다.</summary>
        public int maxTrialsPerAttempt = 20000;
        /// <summary>이어지지 않은 두 조각 사이에 비워 둘 최소 간격(m). 격자에 맞춘 조각끼리 맞닿게 하려면 0 으로 둔다.</summary>
        public float padding;
        /// <summary>위에서 봤을 때 겹치는 자리에는 위나 아래로도 다른 조각을 놓지 않는다.</summary>
        public bool disallowOverhangs = true;
        /// <summary>맞닿은 면을 겹침으로 보지 않도록 경계 상자를 줄여서 견주는 값(m).</summary>
        public float overlapTolerance = 0.05f;
        /// <summary>포탈로만 이어지는 덩어리 사이의 간격(m).</summary>
        public float islandSpacing = 400f;
    }
}
