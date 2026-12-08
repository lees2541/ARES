using System.Collections.Generic;

namespace DungeonProto.TileGen.Core
{
    /// <summary>문 자리가 어떻게 처리됐는지.</summary>
    public enum DoorwayLink : byte
    {
        /// <summary>쓰이지 않았다. 막음으로 닫는다.</summary>
        None,
        /// <summary>조각을 이어 붙이면서 쓰였다.</summary>
        Path,
        /// <summary>서로 다른 길의 문 자리가 맞닿아 이어졌다 (고리).</summary>
        Loop,
    }

    /// <summary>지형에 놓인 조각 하나.</summary>
    public class PlacedTile
    {
        public int index;
        /// <summary>TileShape 의 id.</summary>
        public int tile;
        public Vec3 position;
        /// <summary>Y축으로 90도씩 돌린 횟수 (0 ~ 3).</summary>
        public int rotation;
        public string zone = "";
        public bool onMainPath;
        /// <summary>주 경로에서의 차례. 가지 조각은 가지가 나온 주 경로 조각의 차례다.</summary>
        public int pathIndex;
        /// <summary>가지 안에서 몇 번째인지. 주 경로 조각은 0 이다.</summary>
        public int branchDepth;
        /// <summary>주 경로의 시작(0)부터 끝(1)까지에서의 위치.</summary>
        public float depth;
        /// <summary>이 조각을 이어 붙인 조각. 시작 조각과 포탈 너머의 첫 조각은 -1 이다.</summary>
        public int parent = -1;
        /// <summary>포탈로만 이어지는 덩어리의 번호.</summary>
        public int island;
        /// <summary>던전 흐름의 노드이거나 끼워 넣은 특별 조각이면 그 이름.</summary>
        public string label = "";
        public bool injected;

        public Vec3 worldMin;
        public Vec3 worldMax;

        /// <summary>문 자리마다 이어진 조각의 번호. 안 쓰였으면 -1.</summary>
        public int[] linkTile;
        public int[] linkDoorway;
        public DoorwayLink[] linkKind;

        public int ConnectionCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < linkTile.Length; i++)
                    if (linkTile[i] >= 0) n++;
                return n;
            }
        }
    }

    /// <summary>두 문 자리의 이음. 한 쌍에 하나다 (tileA &lt; tileB).</summary>
    public struct LayoutConnection
    {
        public int tileA, doorwayA, tileB, doorwayB;
        public DoorwayLink kind;
        /// <summary>서로 다른 구역을 잇는 이음 (관문).</summary>
        public bool crossZone;
    }

    /// <summary>걸어서 이어지지 않고 포탈로 잇는 두 조각.</summary>
    public struct PortalLink
    {
        public int fromTile, toTile;
    }

    public class LayoutStats
    {
        public int tileCount;
        public int mainPathLength;
        public int branchTiles;
        /// <summary>다른 길로 같은 곳에 돌아올 수 있는 경우의 수. 이음 수 - (조각 수 - 덩어리 수).</summary>
        public int loops;
        /// <summary>이어진 조각이 하나뿐인 조각의 수 (주 경로의 양 끝 제외).</summary>
        public int deadEnds;
        public int connections;
        public int crossZoneConnections;
        public int blockedDoorways;
        public int trimmedTiles;
        public int islands;
        /// <summary>조각을 대 본 횟수 (마지막 시도).</summary>
        public int trials;
        public readonly SortedDictionary<string, int> tilesPerZone = new SortedDictionary<string, int>();
    }

    /// <summary>
    /// 생성 결과 (지형). 씬의 오브젝트는 들어 있지 않다. 같은 흐름과 같은 시드면 같은 값이 나온다.
    /// 용어집의 "지형"에 해당한다.
    /// </summary>
    public class DungeonLayout
    {
        public int seed;
        /// <summary>몇 번째 시도에서 성공했는지 (1부터).</summary>
        public int attempts;
        public bool valid;
        public readonly List<string> problems = new List<string>();
        public readonly List<PlacedTile> tiles = new List<PlacedTile>();
        public readonly List<LayoutConnection> connections = new List<LayoutConnection>();
        public readonly List<PortalLink> portals = new List<PortalLink>();
        public LayoutStats stats = new LayoutStats();

        /// <summary>
        /// 지형을 한 줄로 줄인 값. 같은 시드가 같은 지형을 만드는지 견줄 때 쓴다.
        /// 위치는 cm 로 반올림해서 섞는다.
        /// </summary>
        public long Fingerprint()
        {
            unchecked
            {
                long h = 1469598103934665603L;
                void Mix(long v) { h ^= v; h *= 1099511628211L; }
                Mix(tiles.Count);
                foreach (var t in tiles)
                {
                    Mix(t.tile);
                    Mix(t.rotation);
                    Mix((long)System.Math.Round(t.position.x * 100f));
                    Mix((long)System.Math.Round(t.position.y * 100f));
                    Mix((long)System.Math.Round(t.position.z * 100f));
                    for (int i = 0; i < t.linkTile.Length; i++) Mix(t.linkTile[i] + 1);
                }
                return h;
            }
        }
    }
}
