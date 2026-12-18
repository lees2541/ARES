using System.Collections.Generic;

namespace DungeonProto.DungeonGen.Layout
{
    // 배치 계산에 넣는 값. Unity 타입을 쓰지 않는다. 그래야 씬 없이 계산만 따로 돌릴 수 있다
    // (Docs/02_시스템/던전-생성기.md 의 "같은 시드는 같은 맵").
    // 에셋(DungeonDefinition, ZoneDefinition, 조각 프리팹)에서 이 값을 만드는 곳은 DungeonLayoutSource 다.

    public enum LayoutZoneType { Base, Theme, Special }

    /// <summary>조각의 종류. 값의 순서는 <c>TileKind</c> 와 같다.</summary>
    public enum LayoutTileKind { Start, Corridor, Room, DeadEnd, ZoneEntrance, Special, LevelChange, Antechamber }

    /// <summary>조각이 놓일 수 있는 층의 조건. 값의 순서는 <c>TileLevelRule</c> 과 같다.</summary>
    public enum LayoutLevelRule { Any, TopOnly, BottomOnly }

    /// <summary>소켓이 쓰일 수 있는 곳의 제한. 값의 순서는 <c>SocketUse</c> 와 같다.</summary>
    public enum LayoutSocketUse { Any, NotOnMainPath, LoopOnly, EntryOnly }

    /// <summary>구역이 놓이는 층. 값의 순서는 <c>ZoneLevelPlacement</c> 와 같다.</summary>
    public enum LayoutZoneLevels
    {
        Any,
        /// <summary>맨 위: 이 구역의 조각 위에는 다른 구역의 조각이 놓이지 않는다.</summary>
        Top,
        /// <summary>맨 아래: 이 구역의 조각 아래에는 다른 구역의 조각이 놓이지 않는다.</summary>
        Bottom,
        /// <summary>기본 구역과 같은 층: 구역의 조각이 모두 붙은 자리의 기본 구역과 같은 층에 놓인다.</summary>
        SameAsBase,
        /// <summary>기본 구역보다 위: 입구 조각을 뺀 구역의 조각이 붙은 자리의 기본 구역보다 위층에 놓인다.</summary>
        AboveBase,
        /// <summary>기본 구역보다 아래.</summary>
        BelowBase,
    }

    /// <summary>
    /// 조각 안의 소켓 하나. 자리는 칸을 <see cref="DungeonSpec.unitsPerCell"/> 로 나눈 눈금의 정수로 적는다
    /// (조각의 원점이 0,0 이고 겉 크기는 +X, +Z 로 뻗는다). 소켓은 조각의 테두리(벽) 위라면 벽을 따라 어느 눈금에나 있을 수 있다.
    /// 예: 눈금이 칸마다 2개일 때 2x1칸 조각의 남쪽 변 첫 칸 가운데는 (1, 0), 동쪽 변 가운데는 (4, 1).
    /// </summary>
    public sealed class SocketSpec
    {
        /// <summary>눈금 단위의 자리.</summary>
        public int hx, hz;
        /// <summary>소켓이 보는 방향(조각의 바깥). (1,0), (-1,0), (0,1), (0,-1) 중 하나.</summary>
        public int dx, dz;
        /// <summary>조각 안에서 몇 층째 높이인지. 0이 바닥.</summary>
        public int level;
        /// <summary>소켓 유형의 번호. 같은 번호끼리만 붙는다.</summary>
        public int typeId;
        /// <summary>출입구로 쓰이는지 (서로 다른 구역을 잇는다). 출입 소켓과 겸용 소켓이 참이다.</summary>
        public bool entrance;
        /// <summary>겸용 소켓인지: 출입구로도 쓰이고 같은 구역의 조각과 잇는 데도 쓰인다. entrance 가 참일 때만 뜻이 있다.</summary>
        public bool dual;
        /// <summary>이 소켓에서 가지나 고리가 뻗을 가능성의 무게. 1이 기본, 0이면 뻗지 않는다.</summary>
        public double chance = 1.0;
        /// <summary>반드시 이어져야 하는 소켓인지. 막힌 채로 끝나면 문제로 적는다.</summary>
        public bool required;
        public LayoutSocketUse use = LayoutSocketUse.Any;
        /// <summary>조각 프리팹 안에서 몇 번째 소켓인지. 씬에 놓을 때 실제 소켓을 찾는 데 쓴다.</summary>
        public int sourceIndex;
        /// <summary>
        /// 중개 방의 기본 구역 쪽 소켓인지: 중개 방에 놓인 연결 소켓이 참이다. 기본 구역 조각의 같은 연결 소켓과만 이어지고,
        /// 자기 구역의 조각과는 이어지지 않는다. 중개 방의 출입 소켓(겸용 포함)은 구역 쪽이고 그 구역의 입구 조각과 이어진다.
        /// </summary>
        public bool baseSide;

        /// <summary>
        /// 위아래 방향: 0은 벽 소켓, -1은 바닥 소켓(아래를 본다), +1은 천장 소켓(위를 본다). 0이 아니면 dx, dz 는 0이다.
        /// 바닥·천장 소켓의 자리(hx, hz)는 칸의 가운데이고, level 은 조각 안에서 그 면의 높이다:
        /// 바닥 소켓은 그 층의 번호, 천장 소켓은 그 층의 번호 + 1. 위 조각의 바닥 소켓과 바로 아래 조각의 천장 소켓이 같은 높이에서 만난다.
        /// </summary>
        public int dy;
        /// <summary>한 방향(내려가기만): 이 소켓으로 이어진 곳은 위에서 아래로만 지날 수 있다. 바닥·천장 소켓에서만 뜻이 있다.</summary>
        public bool oneWay;

        /// <summary>같은 구역의 조각과 잇는 연결 소켓으로 쓰이는지 (연결 소켓과 겸용 소켓). 중개 방의 기본 구역 쪽 소켓은 아니다.</summary>
        public bool IsConnect => (!entrance || dual) && !baseSide;
        /// <summary>바닥·천장 소켓인지.</summary>
        public bool IsVertical => dy != 0;
        /// <summary>이 소켓이 놓인 바닥의 층 (조각 안에서). 천장 소켓은 그 아래 층이다.</summary>
        public int FloorLevel => dy > 0 ? level - 1 : level;
    }

    /// <summary>소켓 유형 하나에 거는 값. 번호는 <see cref="SocketSpec.typeId"/> 와 같다.</summary>
    public sealed class SocketTypeSpec
    {
        public int id;
        public string name = "";
        /// <summary>던전 하나에서 이 소켓이 이어지는 곳의 최소와 최대. 0이면 제한이 없다.</summary>
        public int minLinks, maxLinks;
    }

    public sealed class TileSpec
    {
        public int id;
        public string name = "";
        public int zoneId;
        public LayoutTileKind kind = LayoutTileKind.Room;
        /// <summary>겉 크기(칸). width 는 +X, depth 는 +Z.</summary>
        public int width = 1, depth = 1;
        public bool allowRotation = true;
        public bool oncePerDungeon;
        public bool edgeOnly;
        public double mainWeight = 1.0, branchWeight = 1.0;
        public readonly List<SocketSpec> sockets = new List<SocketSpec>();

        /// <summary>조각이 차지하는 층 수 (1 이상). 놓인 층부터 위로 이만큼을 차지한다.</summary>
        public int levels = 1;
        /// <summary>뽑힐 확률의 무게. 주 경로 배수, 가지 배수와 곱한다. 0이면 놓이지 않는다.</summary>
        public double chance = 1.0;
        /// <summary>던전 하나에 놓이는 개수의 최소와 최대. 0이면 제한이 없다. oncePerDungeon 은 최대 1과 같다.</summary>
        public int minCount, maxCount;
        public LayoutLevelRule levelRule = LayoutLevelRule.Any;
        /// <summary>바로 위층, 바로 아래층의 같은 칸에 다른 구역의 조각이 놓이지 않아야 하는지.</summary>
        public bool needEmptyAbove, needEmptyBelow;
        /// <summary>시작 조각에서의 거리(조각 수)의 최소와 최대. 0이면 제한이 없다.</summary>
        public int minDistance, maxDistance;
        /// <summary>같은 조각, 같은 이름표를 가진 조각과 바로 이어지지 않는다.</summary>
        public bool noRepeatSelf, noRepeatTag;
        /// <summary>같은 조각, 같은 이름표를 가진 조각의 바로 뒤에 놓일 때 뽑힐 무게에 곱하는 배수. 1이면 영향이 없다.</summary>
        public double repeatSelfWeight = 1.0, repeatTagWeight = 1.0;
        /// <summary>이웃과 이어지는 소켓 수의 최소와 최대. 0이면 제한이 없다.</summary>
        public int minOpen, maxOpen;
        /// <summary>출입구(다른 구역과 이어지는 곳)로 열리는 소켓 수의 최소와 최대. 0이면 제한이 없다.</summary>
        public int minEntranceLinks, maxEntranceLinks;
        public readonly List<string> tags = new List<string>();

        /// <summary>던전에 놓일 수 있는 최대 개수. 0이면 제한이 없다.</summary>
        public int MaxCount => oncePerDungeon ? (maxCount > 0 ? System.Math.Min(1, maxCount) : 1) : maxCount;
        public int Levels => levels < 1 ? 1 : levels;
    }

    public sealed class ZoneSpec
    {
        public int id;
        public string name = "";
        public LayoutZoneType type = LayoutZoneType.Theme;
        public bool edgeOnly;
        public int minEntrances = 1, maxEntrances = 1;
        /// <summary>근처에 생성되어야 하는 구역의 번호.</summary>
        public readonly List<int> related = new List<int>();
        public int maxTilesBetweenRelated = 6;
        public int tileCountMin = 6, tileCountMax = 9;
        public int branchCountMin = 1, branchCountMax = 2;
        public int branchDepthMin = 1, branchDepthMax = 3;
        public double straightness = 0.5;
        public double loopChance = 0.7;
        public readonly List<TileSpec> tiles = new List<TileSpec>();

        /// <summary>등장 풀 안에서 뽑히는 무게. 1이 기본.</summary>
        public double appearChance = 1.0;
        public LayoutZoneLevels levelPlacement = LayoutZoneLevels.Any;
        /// <summary>다른 구역과 위아래로 겹쳐도 되는지. 끄면 이 구역이 차지한 칸에는 어느 층에도 다른 구역이 놓이지 않는다.</summary>
        public bool allowOverlap = true;
        /// <summary>구역 안에서 층이 바뀌어도 되는지. 끄면 입구 조각을 뺀 구역의 조각이 모두 같은 층에 놓인다.</summary>
        public bool allowLevelChange = true;
        /// <summary>시작 조각에서 이 구역의 첫 조각까지의 거리(조각 수)의 최소와 최대. 0이면 제한이 없다.</summary>
        public int minDistance, maxDistance;
        /// <summary>붙이는 순서. 0이면 자동(조각 수의 최소가 큰 구역부터), 1 이상이면 작은 수부터 먼저 붙인다.</summary>
        public int attachOrder;
        /// <summary>떨어뜨릴 구역의 번호와, 그 구역과의 사이에 있어야 하는 조각 수의 최소.</summary>
        public readonly List<int> apart = new List<int>();
        public int minTilesApart = 4;
    }

    /// <summary>등장 풀: 구역 여럿을 묶고, 그 가운데 정한 수만큼만 던전에 등장시킨다.</summary>
    public sealed class PoolSpec
    {
        public string name = "";
        public readonly List<int> zones = new List<int>();
        public int min = 1, max = 1;
    }

    public sealed class DungeonSpec
    {
        public string name = "";
        public readonly List<ZoneSpec> zones = new List<ZoneSpec>();

        /// <summary>
        /// 칸 한 변을 몇 눈금으로 나누는지. 소켓의 자리는 이 눈금으로 적는다. 짝수여야 한다 (칸 변의 가운데가 눈금 위에 오게).
        /// 칸 8 m 에 소켓 자리 단위가 0.5 m 면 16 이다.
        /// </summary>
        public int unitsPerCell = 2;

        /// <summary>주 경로의 수. 시작 조각에서 서로 다른 쪽으로 나간다.</summary>
        public int mainPathCount = 2;
        /// <summary>주 경로 하나에 놓는 기본 구역 조각 수 (시작 조각과 끝의 목표는 빼고).</summary>
        public int mainPathLengthMin = 5, mainPathLengthMax = 7;
        /// <summary>쓸 수 있는 층의 범위. 0이 시작 조각의 층.</summary>
        public int levelMin = 0, levelMax = 0;
        /// <summary>기본 구역의 가지.</summary>
        public int branchCountMin = 3, branchCountMax = 5;
        public int branchDepthMin = 1, branchDepthMax = 3;
        public double straightness = 0.6;
        public double loopChance = 0.7;
        /// <summary>한두 칸 차이로 이어지지 못한 두 소켓을 짧은 통로로 잇는다 (이음 통로).</summary>
        public bool useBridges = true;
        public int maxBridgeCells = 2;
        /// <summary>배치가 끝난 뒤, 아직 열리지 않은 "들어오기만" 소켓을 같은 층의 다른 열린 소켓까지 이음 통로로 이을 확률 (소켓마다). 0이면 하지 않는다.</summary>
        public double entryLinkChance = 0.0;
        /// <summary>위의 이어 주기에 쓰는 이음 통로의 최대 길이(칸).</summary>
        public int entryLinkCells = 4;
        /// <summary>맵 크기 한계. 시작 조각에서 이 칸 수보다 멀리 놓지 않는다.</summary>
        public int maxExtentCells = 40;
        /// <summary>문제가 없는 배치가 나올 때까지 다시 해 보는 횟수.</summary>
        public int maxAttempts = 24;

        /// <summary>기본 구역이 "층 이동" 조각으로 층을 바꾸는지.</summary>
        public bool useBaseLevelChange = true;
        /// <summary>출입 소켓과 안쪽 소켓이 다른 층에 있는 구역 입구(층을 바꾸는 구역 입구)를 쓰는지.</summary>
        public bool useLevelChangingEntrances = true;
        /// <summary>바닥·천장 소켓으로 위아래 조각을 잇는지. 끄면 그런 소켓은 이어지지 않고 막힌다.</summary>
        public bool useVerticalSockets = true;
        /// <summary>등장 풀. 풀에 넣지 않은 구역은 항상 등장한다.</summary>
        public readonly List<PoolSpec> pools = new List<PoolSpec>();
        /// <summary>소켓 유형마다의 값 (없으면 제한이 없다).</summary>
        public readonly List<SocketTypeSpec> socketTypes = new List<SocketTypeSpec>();
    }
}
