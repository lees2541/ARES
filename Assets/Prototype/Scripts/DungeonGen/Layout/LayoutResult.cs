using System.Collections.Generic;

namespace DungeonProto.DungeonGen.Layout
{
    /// <summary>배치 안에서 조각이 맡은 자리.</summary>
    public enum TileRole
    {
        Start,
        /// <summary>주 경로 위의 기본 구역 조각.</summary>
        MainPath,
        /// <summary>기본 구역 쪽 "구역 입구" 조각 (다른 구역이 붙는 자리).</summary>
        BaseEntrance,
        /// <summary>주 경로나 가지의 끝에 놓인 목표 (가장자리 전용 특수 구역).</summary>
        Goal,
        /// <summary>테마 구역 쪽 "구역 입구" 조각.</summary>
        ZoneEntrance,
        /// <summary>테마 구역 안쪽 조각.</summary>
        ZoneInterior,
        /// <summary>목표가 아닌 특수 구역 조각.</summary>
        Special,
        /// <summary>기본 구역의 가지.</summary>
        Branch,
        /// <summary>가지나 주 경로의 끝을 막는 막다른 방.</summary>
        DeadEnd,
        /// <summary>이음 통로.</summary>
        Bridge,
        /// <summary>중개 방: 기본 구역과 구역의 입구 조각 사이에 놓이는 그 구역의 작은 방.</summary>
        Antechamber,
    }

    /// <summary>놓인 조각 하나.</summary>
    public sealed class PlacedTile
    {
        public int index;
        public TileSpec spec;
        public int zoneId;
        /// <summary>위에서 봤을 때 조각이 차지하는 칸의 가장 작은 모서리.</summary>
        public int cellX, cellZ;
        /// <summary>조각이 놓인 층. 0이 시작 조각의 층.</summary>
        public int level;
        /// <summary>회전. Unity의 Y축 회전 90도 x rotation 과 같다.</summary>
        public int rotation;
        public TileRole role;
        /// <summary>어느 주 경로에 딸렸는지. 없으면 -1.</summary>
        public int pathIndex = -1;
        /// <summary>주 경로 위에서 몇 번째인지 (0이 시작 조각 바로 다음).</summary>
        public int depth;
        /// <summary>가장자리 전용 조각일 때, 이 방향으로 맵 끝까지 다른 조각이 없어야 한다. 아니면 (0,0).</summary>
        public int edgeDX, edgeDZ;
        /// <summary>시작 조각에서 이 조각까지 거쳐야 하는 조각 수 (시작 조각이 0). 이어진 길 가운데 가장 짧은 것으로 센다.</summary>
        public int startDistance;
        /// <summary>
        /// 구역 안에서의 깊이: 그 구역의 출입구마다 잰 거리(조각 수) 가운데 가장 작은 값. 출입구가 있는 조각이 0이다.
        /// 기본 구역의 조각은 -1.
        /// </summary>
        public int zoneDepth = -1;

        // 소켓마다의 값 (spec.sockets 와 같은 순서). 자리는 눈금(DungeonSpec.unitsPerCell) 단위의 맵 좌표다
        public int[] socketX, socketZ, socketDX, socketDZ, socketLevel;
        /// <summary>이어진 상대 조각의 번호. 이어지지 않았으면 -1 (막음을 놓는 자리).</summary>
        public int[] linkTile;
        public int[] linkSocket;
        /// <summary>이어진 자리에서 이쪽 조각의 문틀을 켜는지.</summary>
        public bool[] showsFrame;

        internal bool removed;

        /// <summary>조각이 차지하는 층 수. level 부터 위로 이만큼이다.</summary>
        public int Levels => spec.Levels;
        /// <summary>조각이 차지하는 가장 높은 층.</summary>
        public int TopLevel => level + spec.Levels - 1;

        /// <summary>회전을 반영한 가로(+X) 칸 수.</summary>
        public int Width => (rotation & 1) == 0 ? spec.width : spec.depth;
        /// <summary>회전을 반영한 세로(+Z) 칸 수.</summary>
        public int Depth => (rotation & 1) == 0 ? spec.depth : spec.width;

        /// <summary>이 조각의 소켓 가운데 other 조각과 이어진 것의 번호. 이어져 있지 않으면 -1.</summary>
        public int SocketTo(PlacedTile other)
        {
            if (other == null || linkTile == null) return -1;
            for (int s = 0; s < linkTile.Length; s++)
                if (linkTile[s] == other.index) return s;
            return -1;
        }

        /// <summary>조각 프리팹의 원점이 놓이는 칸 좌표 (칸 크기를 곱하면 월드 좌표).</summary>
        public int OriginX => cellX + LayoutMath.OriginOffsetX(spec, rotation);
        public int OriginZ => cellZ + LayoutMath.OriginOffsetZ(spec, rotation);

        public int ConnectionCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < linkTile.Length; i++) if (linkTile[i] >= 0) n++;
                return n;
            }
        }
    }

    /// <summary>이어진 소켓 한 쌍.</summary>
    public sealed class LayoutConnection
    {
        public int tileA, socketA, tileB, socketB;
        /// <summary>출입 소켓으로 이어졌는지 (서로 다른 구역 사이).</summary>
        public bool entrance;
        /// <summary>나중에 고리로 이어진 것인지 (처음 뻗을 때 이어진 것이 아니다).</summary>
        public bool loop;
        /// <summary>바닥·천장 소켓으로 위아래 조각이 이어진 것인지.</summary>
        public bool vertical;
        /// <summary>한 방향(내려가기만)인지. 참이면 위 조각(<see cref="upperTile"/>)에서 아래 조각으로만 지날 수 있다.</summary>
        public bool oneWay;
        /// <summary>위아래로 이어진 곳에서 위에 놓인 조각의 번호. 벽 소켓으로 이어졌으면 -1.</summary>
        public int upperTile = -1;
    }

    /// <summary>배치 계산의 결과. 이것만 있으면 씬에 조각을 놓을 수 있다.</summary>
    public sealed class LayoutResult
    {
        public int seed;
        /// <summary>몇 번째 시도에서 나온 배치인지 (0부터).</summary>
        public int attempt;
        public readonly List<PlacedTile> tiles = new List<PlacedTile>();
        public readonly List<LayoutConnection> connections = new List<LayoutConnection>();
        /// <summary>규칙을 지키지 못한 것. 비어 있으면 문제 없는 배치다.</summary>
        public readonly List<string> problems = new List<string>();
        /// <summary>알아 둘 것 (조각이 없어 건너뛴 구역 등). 문제로 세지 않는다.</summary>
        public readonly List<string> notes = new List<string>();

        public int loopCount;
        public int bridgeCount;
        public int minCellX, minCellZ, maxCellX, maxCellZ;
        /// <summary>조각이 차지한 층의 범위.</summary>
        public int minLevel, maxLevel;
        /// <summary>등장 풀에서 뽑히지 않아 이번 던전에 나오지 않은 구역의 번호.</summary>
        public readonly List<int> absentZones = new List<int>();
        /// <summary>위에서 보아 다른 구역과 겹친 칸의 수 (위아래로 놓인 곳).</summary>
        public int stackedCells;

        public bool Ok => problems.Count == 0 && tiles.Count > 0;

        public int CountZone(int zoneId)
        {
            int n = 0;
            for (int i = 0; i < tiles.Count; i++) if (tiles[i].zoneId == zoneId) n++;
            return n;
        }

        /// <summary>주 경로의 수 (주 경로 조각에 적힌 번호 가운데 가장 큰 것 + 1).</summary>
        public int MainPathCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < tiles.Count; i++)
                    if (tiles[i].role == TileRole.MainPath && tiles[i].pathIndex + 1 > n) n = tiles[i].pathIndex + 1;
                return n;
            }
        }

        /// <summary>
        /// 주 경로 하나를 지나는 조각을 차례대로 into 에 담는다: 시작 조각, 주 경로 조각들, 그리고 끝에 놓인 것
        /// (목표가 있으면 기본 구역의 "구역 입구"와 목표, 없으면 막다른 방). 이웃한 두 조각은 서로 이어져 있다.
        /// 미리보기에서 주 경로의 선을 그릴 때 쓴다. 그 경로에 조각이 없으면 아무것도 담지 않는다.
        /// </summary>
        public void MainPathTiles(int pathIndex, List<PlacedTile> into)
        {
            into.Clear();
            PlacedTile start = null, goal = null;
            for (int i = 0; i < tiles.Count; i++)
            {
                PlacedTile t = tiles[i];
                if (t.role == TileRole.Start && start == null) start = t;
                if (t.pathIndex != pathIndex) continue;
                if (t.role == TileRole.MainPath) into.Add(t);
                else if (t.role == TileRole.Goal) goal = t;
            }
            if (start == null || into.Count == 0) { into.Clear(); return; }
            into.Sort((a, b) => a.depth.CompareTo(b.depth));
            PlacedTile last = into[into.Count - 1];
            into.Insert(0, start);

            if (goal != null)
            {
                // 목표는 기본 구역의 "구역 입구" 조각이나 자기 구역의 중개 방에 붙어 있다
                for (int s = 0; s < goal.linkTile.Length; s++)
                {
                    int other = goal.linkTile[s];
                    if (other < 0 || other >= tiles.Count) continue;
                    if (tiles[other].role != TileRole.BaseEntrance && tiles[other].role != TileRole.Antechamber) continue;
                    if (tiles[other].SocketTo(last) >= 0) into.Add(tiles[other]);
                    break;
                }
                into.Add(goal);
                return;
            }
            for (int i = 0; i < tiles.Count; i++)
            {
                PlacedTile t = tiles[i];
                if (t.role != TileRole.DeadEnd || t.pathIndex != pathIndex || t.SocketTo(last) < 0) continue;
                into.Add(t);
                break;
            }
        }
    }

    /// <summary>
    /// 배치가 끝난 뒤 조각마다 재는 값: 시작에서의 거리, 구역 안에서의 깊이, 층의 범위, 위아래로 겹친 칸의 수.
    /// 생성기가 마지막에 부른다. 조각을 뺀 뒤(다듬기) 다시 재야 맞으므로 따로 둔다.
    /// </summary>
    public static class LayoutMeasure
    {
        /// <summary>baseZoneId 는 기본 구역의 번호. 기본 구역의 조각은 깊이가 -1이다.</summary>
        public static void Fill(LayoutResult result, int baseZoneId)
        {
            List<PlacedTile> tiles = result.tiles;
            int count = tiles.Count;
            result.stackedCells = 0;
            if (count == 0) { result.minLevel = result.maxLevel = 0; return; }

            // 1. 시작에서의 거리: 이어진 길 가운데 가장 짧은 것 (닿지 않는 조각은 -1)
            int start = 0;
            for (int i = 0; i < count; i++) if (tiles[i].role == TileRole.Start) { start = i; break; }
            var distance = new int[count];
            var queue = new List<int>(count);
            for (int i = 0; i < count; i++) distance[i] = -1;
            distance[start] = 0;
            queue.Add(start);
            for (int head = 0; head < queue.Count; head++)
            {
                PlacedTile at = tiles[queue[head]];
                for (int s = 0; s < at.linkTile.Length; s++)
                {
                    int next = at.linkTile[s];
                    if (next < 0 || next >= count || distance[next] >= 0) continue;
                    // 한 방향 소켓은 위에서 아래로만 지난다
                    if (!LayoutMath.CanPass(tiles, at, s)) continue;
                    distance[next] = distance[at.index] + 1;
                    queue.Add(next);
                }
            }
            for (int i = 0; i < count; i++) tiles[i].startDistance = distance[i];

            // 2. 구역 안에서의 깊이: 출입구(다른 구역과 이어진 소켓)가 있는 조각이 0이고, 같은 구역 안으로만 따라가며 센다
            queue.Clear();
            for (int i = 0; i < count; i++)
            {
                PlacedTile tile = tiles[i];
                tile.zoneDepth = -1;
                if (tile.zoneId == baseZoneId) continue;
                for (int s = 0; s < tile.linkTile.Length; s++)
                {
                    int other = tile.linkTile[s];
                    if (other < 0 || other >= count || tiles[other].zoneId == tile.zoneId) continue;
                    tile.zoneDepth = 0;
                    queue.Add(i);
                    break;
                }
            }
            for (int head = 0; head < queue.Count; head++)
            {
                PlacedTile at = tiles[queue[head]];
                for (int s = 0; s < at.linkTile.Length; s++)
                {
                    int next = at.linkTile[s];
                    if (next < 0 || next >= count || !LayoutMath.CanPass(tiles, at, s)) continue;
                    PlacedTile other = tiles[next];
                    if (other.zoneId != at.zoneId || other.zoneDepth >= 0) continue;
                    other.zoneDepth = at.zoneDepth + 1;
                    queue.Add(next);
                }
            }

            // 3. 층의 범위와, 위에서 보아 조각이 둘 이상 놓인 칸의 수
            var cells = new Dictionary<long, int>();
            result.minLevel = tiles[0].level;
            result.maxLevel = tiles[0].TopLevel;
            for (int i = 0; i < count; i++)
            {
                PlacedTile tile = tiles[i];
                if (tile.level < result.minLevel) result.minLevel = tile.level;
                if (tile.TopLevel > result.maxLevel) result.maxLevel = tile.TopLevel;
                for (int x = 0; x < tile.Width; x++)
                {
                    for (int z = 0; z < tile.Depth; z++)
                    {
                        long key = LayoutMath.CellKey(tile.cellX + x, tile.cellZ + z);
                        cells.TryGetValue(key, out int n);
                        cells[key] = n + 1;
                        if (n == 1) result.stackedCells++;
                    }
                }
            }
        }
    }

    /// <summary>회전과 좌표 계산.</summary>
    public static class LayoutMath
    {
        /// <summary>
        /// (x, z)를 Y축으로 90도 x r 만큼 돌린다. Unity의 Y축 회전과 같은 방향이다 (앞 +Z 가 오른쪽 +X 로 간다).
        /// </summary>
        public static void Rotate(int x, int z, int r, out int rx, out int rz)
        {
            switch (r & 3)
            {
                case 1: rx = z; rz = -x; break;
                case 2: rx = -x; rz = -z; break;
                case 3: rx = -z; rz = x; break;
                default: rx = x; rz = z; break;
            }
        }

        /// <summary>돌린 조각의 원점이 차지하는 칸의 가장 작은 모서리에서 얼마나 떨어져 있는지 (칸).</summary>
        public static int OriginOffsetX(TileSpec spec, int r)
        {
            switch (r & 3)
            {
                case 2: return spec.width;
                case 3: return spec.depth;
                default: return 0;
            }
        }

        public static int OriginOffsetZ(TileSpec spec, int r)
        {
            switch (r & 3)
            {
                case 1: return spec.width;
                case 2: return spec.depth;
                default: return 0;
            }
        }

        /// <summary>내림 나눗셈. 음수도 아래쪽으로 내린다.</summary>
        public static int FloorDiv(int v, int n) => v >= 0 ? v / n : -((-v + n - 1) / n);

        /// <summary>0 이상 n 미만의 나머지.</summary>
        public static int Mod(int v, int n) => v - FloorDiv(v, n) * n;

        public static long CellKey(int x, int z) => ((long)(x + 100000) << 32) | (uint)(z + 100000);

        /// <summary>소켓 자리의 열쇠 (자리, 방향, 층). 맞은편 소켓을 찾을 때는 방향을 뒤집어 만든다.</summary>
        public static long SocketKey(int x, int z, int dx, int dz, int level) => SocketKey(x, z, dx, dz, 0, level);

        /// <summary>바닥·천장 소켓까지 다루는 열쇠. dy 가 0이 아니면 위(+1)나 아래(-1)를 보는 소켓이고 level 은 그 면의 높이다.</summary>
        public static long SocketKey(int x, int z, int dx, int dz, int dy, int level)
        {
            int dir = dy > 0 ? 4 : dy < 0 ? 5 : dx > 0 ? 0 : dx < 0 ? 1 : dz > 0 ? 2 : 3;
            return ((long)(x + 100000) << 40) | ((long)(z + 100000) << 16) | ((long)((level + 512) & 0x1FFF) << 3) | (uint)dir;
        }

        /// <summary>
        /// from 조각의 소켓 socket 으로 이어진 조각으로 건너갈 수 있는지. 이어져 있지 않으면 거짓이다.
        /// 한 방향(내려가기만) 소켓으로 이어진 곳은 위에서 아래로만 지난다: 아래 조각의 천장 소켓에서 위로는 가지 못한다.
        /// </summary>
        public static bool CanPass(List<PlacedTile> tiles, PlacedTile from, int socket)
        {
            int other = from.linkTile[socket];
            if (other < 0 || other >= tiles.Count) return false;
            SocketSpec mine = from.spec.sockets[socket];
            if (mine.dy <= 0) return true;
            int otherSocket = from.linkSocket[socket];
            List<SocketSpec> theirs = tiles[other].spec.sockets;
            return !(mine.oneWay || (otherSocket >= 0 && otherSocket < theirs.Count && theirs[otherSocket].oneWay));
        }

        /// <summary>
        /// 소켓 바로 앞(조각의 바깥)의 칸. 소켓의 가운데가 칸 변 하나의 안쪽에 있으면 칸 하나, 두 칸 변이 만나는 자리에 있으면 둘이다.
        /// units 는 칸 한 변의 눈금 수다.
        /// </summary>
        public static int FrontCells(int sx, int sz, int dx, int dz, int units, int[] outX, int[] outZ)
        {
            if (dz != 0)
            {
                int z = dz > 0 ? FloorDiv(sz, units) : FloorDiv(sz, units) - 1;
                if (Mod(sx, units) != 0) { outX[0] = FloorDiv(sx, units); outZ[0] = z; return 1; }
                outX[0] = FloorDiv(sx, units) - 1; outZ[0] = z;
                outX[1] = FloorDiv(sx, units); outZ[1] = z;
                return 2;
            }
            int x = dx > 0 ? FloorDiv(sx, units) : FloorDiv(sx, units) - 1;
            if (Mod(sz, units) != 0) { outX[0] = x; outZ[0] = FloorDiv(sz, units); return 1; }
            outX[0] = x; outZ[0] = FloorDiv(sz, units) - 1;
            outX[1] = x; outZ[1] = FloorDiv(sz, units);
            return 2;
        }
    }
}
