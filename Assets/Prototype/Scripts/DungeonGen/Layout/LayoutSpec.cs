using System.Collections.Generic;

namespace DungeonProto.DungeonGen.Layout
{
    // 배치 계산에 넣는 값. Unity 타입을 쓰지 않는다. 그래야 씬 없이 계산만 따로 돌릴 수 있다
    // (Docs/02_시스템/던전-생성기.md 의 "같은 시드는 같은 맵").
    // 에셋(DungeonDefinition, ZoneDefinition, 조각 프리팹)에서 이 값을 만드는 곳은 DungeonLayoutSource 다.

    public enum LayoutZoneType { Base, Theme, Special }

    /// <summary>조각의 종류. 값의 순서는 <c>TileKind</c> 와 같다.</summary>
    public enum LayoutTileKind { Start, Corridor, Room, DeadEnd, ZoneEntrance, Special, LevelChange }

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
        /// <summary>출입 소켓인지 (서로 다른 구역을 잇는다).</summary>
        public bool entrance;
        /// <summary>조각 프리팹 안에서 몇 번째 소켓인지. 씬에 놓을 때 실제 소켓을 찾는 데 쓴다.</summary>
        public int sourceIndex;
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
        /// <summary>맵 크기 한계. 시작 조각에서 이 칸 수보다 멀리 놓지 않는다.</summary>
        public int maxExtentCells = 40;
        /// <summary>문제가 없는 배치가 나올 때까지 다시 해 보는 횟수.</summary>
        public int maxAttempts = 24;
    }
}
