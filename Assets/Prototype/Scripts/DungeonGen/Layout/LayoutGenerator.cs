using System;
using System.Collections.Generic;

namespace DungeonProto.DungeonGen.Layout
{
    /// <summary>
    /// 던전의 배치를 계산한다: 어떤 조각을 어느 칸에, 어느 방향으로, 몇 층에 놓고 어느 소켓끼리 잇는지.
    /// Unity 타입을 쓰지 않으므로 씬 없이 계산만 돌릴 수 있다. 같은 시드와 같은 입력이면 항상 같은 결과가 나온다.
    /// 순서는 Docs/02_시스템/던전-생성기.md 의 "뼈대를 먼저 놓고 살을 붙인다"를 따른다:
    /// 시작 조각, 주 경로와 목표, 구역 붙이기, 가지, 고리, 이음 통로, 다듬기.
    /// </summary>
    public sealed class LayoutGenerator
    {
        /// <summary>
        /// 배치를 계산한다. 문제가 없는 배치가 나올 때까지 <see cref="DungeonSpec.maxAttempts"/> 번까지 다시 해 보고,
        /// 끝까지 문제가 남으면 문제가 가장 적은 배치를 돌려준다 (<see cref="LayoutResult.problems"/> 에 남은 문제가 있다).
        /// </summary>
        public static LayoutResult Generate(DungeonSpec spec, int seed)
        {
            LayoutResult best = null;
            int attempts = Math.Max(1, spec.maxAttempts);
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                var generator = new LayoutGenerator(spec);
                LayoutResult result = generator.RunOnce(seed, attempt);
                if (!generator.fatal) LayoutValidator.Validate(spec, result);
                if (best == null || result.problems.Count < best.problems.Count) best = result;
                if (result.Ok || generator.fatal) break;
            }
            return best;
        }

        // ------------------------------------------------------------------ 상태

        struct Strip { public int minX, maxX, minZ, maxZ, minLevel, maxLevel, owner; }

        struct Mark { public int tiles, connections, strips, bridges; }

        struct Cand
        {
            public TileSpec tile;
            public int rot, socket, fromSocket, minX, minZ, level;
        }

        sealed class BridgeTile
        {
            public TileSpec tile;
            public int typeId;
            /// <summary>방향마다의 소켓 번호. 순서는 DirX, DirZ 와 같다.</summary>
            public readonly int[] socketByDir = new int[4];
        }

        static readonly int[] DirX = { 1, -1, 0, 0 };
        static readonly int[] DirZ = { 0, 0, 1, -1 };

        const int FilterAny = 0, FilterNot = 1, FilterOnly = 2;

        readonly DungeonSpec spec;
        readonly Dictionary<int, ZoneSpec> zoneById = new Dictionary<int, ZoneSpec>();
        readonly List<PlacedTile> tiles = new List<PlacedTile>();
        readonly List<LayoutConnection> connections = new List<LayoutConnection>();
        /// <summary>칸마다 그 칸을 차지한 조각의 번호. 다른 구역의 조각은 층이 다르면 같은 칸에 놓일 수 있어서 여럿일 수 있다.</summary>
        readonly Dictionary<long, List<int>> occupied = new Dictionary<long, List<int>>();
        readonly Dictionary<long, long> openSockets = new Dictionary<long, long>();
        readonly List<Strip> strips = new List<Strip>();
        /// <summary>조각 번호마다 지금 놓인 개수.</summary>
        readonly Dictionary<int, int> placedCount = new Dictionary<int, int>();
        /// <summary>소켓 유형마다 지금 이어진 곳의 수와, 유형에 정한 최대 (없으면 제한 없음).</summary>
        readonly Dictionary<int, int> typeLinks = new Dictionary<int, int>();
        readonly Dictionary<int, int> typeMaxLinks = new Dictionary<int, int>();
        /// <summary>구역마다: 붙은 자리의 기본 구역 층, 그 값을 정한 조각의 번호 (되돌릴 때 쓴다).</summary>
        readonly Dictionary<int, int> zoneHostLevel = new Dictionary<int, int>();
        readonly Dictionary<int, int> zoneHostOwner = new Dictionary<int, int>();
        /// <summary>구역마다: 입구 조각이 아닌 첫 조각의 번호 (구역 안의 층 변화를 막을 때 그 층에 맞춘다).</summary>
        readonly Dictionary<int, int> zoneFirstInterior = new Dictionary<int, int>();
        /// <summary>등장 풀에서 뽑히지 않아 이번에는 나오지 않는 구역.</summary>
        readonly HashSet<int> absent = new HashSet<int>();
        readonly List<int> scratch = new List<int>();
        readonly List<string> problems = new List<string>();
        readonly List<string> notes = new List<string>();
        readonly Dictionary<int, BridgeTile> bridgeTiles = new Dictionary<int, BridgeTile>();
        readonly int[] frontX = new int[2], frontZ = new int[2];

        LayoutRandom rng;
        bool fatal;
        int bridgeCount;
        int budget;
        /// <summary>지금 주 경로를 놓고 있는지. "주 경로에 쓰지 않음" 소켓을 거른다.</summary>
        bool growingMain;

        ZoneSpec baseZone;
        readonly List<TileSpec> baseMain = new List<TileSpec>();
        readonly List<TileSpec> baseDead = new List<TileSpec>();
        readonly List<TileSpec> baseEntrances = new List<TileSpec>();

        LayoutGenerator(DungeonSpec spec)
        {
            this.spec = spec;
            for (int i = 0; i < spec.zones.Count; i++) zoneById[spec.zones[i].id] = spec.zones[i];
            for (int i = 0; i < spec.socketTypes.Count; i++)
                if (spec.socketTypes[i].maxLinks > 0) typeMaxLinks[spec.socketTypes[i].id] = spec.socketTypes[i].maxLinks;
        }

        bool UseLevels => spec.levelMax > spec.levelMin;

        /// <summary>칸 한 변의 눈금 수. 소켓의 자리는 이 눈금으로 적혀 있다.</summary>
        int units;

        ZoneSpec ZoneOf(TileSpec tile) => zoneById[tile.zoneId];

        bool IsEdge(TileSpec tile)
        {
            if (tile.edgeOnly) return true;
            // 가장자리 전용 특수 구역의 중개 방은 가장자리 조건에서 뺀다 (그 뒤에 특수 조각이 놓인다)
            if (tile.kind == LayoutTileKind.Antechamber) return false;
            ZoneSpec zone = ZoneOf(tile);
            return zone.type == LayoutZoneType.Special && zone.edgeOnly;
        }

        // ------------------------------------------------------------------ 한 번의 시도

        LayoutResult RunOnce(int seed, int attempt)
        {
            rng = new LayoutRandom(LayoutRandom.Mix(seed, attempt));
            var result = new LayoutResult { seed = seed, attempt = attempt };

            units = Math.Max(2, spec.unitsPerCell);
            if ((units & 1) != 0) units *= 2;
            if (!Prepare())
            {
                fatal = true;
                result.problems.AddRange(problems);
                result.notes.AddRange(notes);
                return result;
            }

            // 1. 시작 조각
            var startTiles = new List<TileSpec>();
            var startWeights = new List<double>();
            for (int i = 0; i < baseZone.tiles.Count; i++)
            {
                TileSpec t = baseZone.tiles[i];
                if (t.kind != LayoutTileKind.Start) continue;
                startTiles.Add(t);
                startWeights.Add(Math.Max(0.01, t.mainWeight) * Math.Max(0.0001, t.chance));
            }
            TileSpec startSpec = rng.WeightedOrder(startTiles, startWeights)[0];
            int startRot = startSpec.allowRotation ? rng.Next(4) : 0;
            PlacedTile start = Place(startSpec, 0, 0, startRot, ClampLevel(0), TileRole.Start, -1, -1, 0, 0);

            // 등장 풀: 풀마다 정한 수만큼만 구역을 뽑는다
            ChoosePools();

            // 구역을 나눈다: 주 경로의 목표가 될 구역과, 경로 옆에 붙일 구역
            var goalZones = new List<ZoneSpec>();
            var attachZones = new List<ZoneSpec>();
            for (int i = 0; i < spec.zones.Count; i++)
            {
                ZoneSpec zone = spec.zones[i];
                if (zone == baseZone || absent.Contains(zone.id)) continue;
                if (zone.type == LayoutZoneType.Base)
                {
                    notes.Add($"구역 \"{zone.name}\": 기본 구역은 하나만 쓸 수 있어 건너뛰었습니다.");
                    continue;
                }
                if (zone.tiles.Count == 0)
                {
                    notes.Add($"구역 \"{zone.name}\": 조각이 없어 건너뛰었습니다.");
                    continue;
                }
                if (zone.type == LayoutZoneType.Special && zone.edgeOnly) goalZones.Add(zone);
                else attachZones.Add(zone);
            }
            rng.Shuffle(goalZones);

            // 2. 주 경로
            int pathCount = Math.Max(1, spec.mainPathCount);
            var pathDirX = new List<int>();
            var pathDirZ = new List<int>();
            ChoosePathDirections(start, pathCount, pathDirX, pathDirZ);
            if (pathDirX.Count == 0) problems.Add("시작 조각에 연결 소켓이 없어 주 경로를 놓지 못했습니다.");

            var pendingGoals = new List<ZoneSpec>();
            for (int p = 0; p < pathDirX.Count; p++)
            {
                ZoneSpec goal = p < goalZones.Count ? goalZones[p] : null;
                int length = rng.Range(Math.Max(1, spec.mainPathLengthMin), Math.Max(1, spec.mainPathLengthMax));
                bool ok = false;
                for (int shrink = 0; shrink < 3 && !ok; shrink++)
                {
                    Mark mark = Snapshot();
                    budget = 600;
                    growingMain = true;
                    ok = ExtendPath(p, pathDirX[p], pathDirZ[p], start, 0, length, goal);
                    growingMain = false;
                    if (!ok)
                    {
                        Rollback(mark);
                        length = Math.Max(1, length * 2 / 3);
                    }
                }
                if (ok) continue;
                problems.Add($"주 경로 {p + 1}: 끝까지 놓지 못했습니다.");
                if (goal != null) pendingGoals.Add(goal);
            }
            for (int i = pathDirX.Count; i < goalZones.Count; i++) pendingGoals.Add(goalZones[i]);

            // 3. 구역 붙이기
            AttachZones(attachZones, Math.Max(1, pathDirX.Count), start);

            // 4. 가지, 그리고 주 경로보다 많은 가장자리 전용 구역
            for (int i = 0; i < pendingGoals.Count; i++)
            {
                if (!PlaceGoalOnBranch(pendingGoals[i], start))
                    problems.Add($"구역 \"{pendingGoals[i].name}\": 가장자리에 놓을 자리를 찾지 못했습니다.");
            }
            GrowBaseBranches(start);

            // 5. 고리
            MakeLoops();

            // 6. 이음 통로
            if (spec.useBridges && spec.maxBridgeCells > 0) MakeBridges();

            // 6-0. "들어오기만" 소켓 이어 주기: 아직 열리지 않은 것을 같은 층의 다른 열린 소켓까지 이음 통로로 잇는다
            if (spec.useBridges && spec.entryLinkChance > 0.0 && spec.entryLinkCells > 0) LinkEntryOnly();

            // 6-1. 조각과 소켓에 건 최소 조건을 채운다: 최소 개수, 반드시 이어져야 하는 소켓, 열리는 소켓 수의 최소
            FillMinimums();

            // 7. 다듬기: 막다른 통로를 잘라 낸다
            Prune();

            Finish(result);
            return result;
        }

        /// <summary>
        /// 등장 풀마다 최소와 최대 사이에서 수를 정하고 그만큼 구역을 뽑는다. 구역의 등장 확률이 뽑히는 무게다.
        /// 뽑히지 않은 구역은 이번 던전에 나오지 않는다. 조각이 없는 구역은 뽑을 것에서 뺀다.
        /// </summary>
        void ChoosePools()
        {
            var inPool = new HashSet<int>();
            for (int p = 0; p < spec.pools.Count; p++)
            {
                PoolSpec pool = spec.pools[p];
                var candidates = new List<ZoneSpec>();
                var weights = new List<double>();
                for (int i = 0; i < pool.zones.Count; i++)
                {
                    if (!zoneById.TryGetValue(pool.zones[i], out ZoneSpec zone) || zone == baseZone || zone.type == LayoutZoneType.Base) continue;
                    if (!inPool.Add(zone.id)) continue; // 구역 하나는 풀 하나에만
                    if (zone.tiles.Count == 0) { absent.Add(zone.id); continue; }
                    candidates.Add(zone);
                    weights.Add(Math.Max(0.0, zone.appearChance));
                }
                int min = Math.Max(0, Math.Min(pool.min, candidates.Count));
                int max = Math.Max(min, Math.Min(pool.max, candidates.Count));
                int count = rng.Range(min, max);
                List<ZoneSpec> order = rng.WeightedOrder(candidates, weights);
                // 확률이 0인 구역은 뽑히지 않는다. 그래서 최소를 못 채울 수 있다
                if (order.Count < min)
                    problems.Add($"등장 풀 \"{pool.name}\": {min}곳이 나와야 하는데 뽑을 수 있는 구역이 {order.Count}곳입니다.");
                var picked = new List<string>();
                for (int i = 0; i < order.Count; i++)
                {
                    if (i < count) picked.Add(order[i].name);
                    else absent.Add(order[i].id);
                }
                for (int i = 0; i < candidates.Count; i++)
                    if (!order.Contains(candidates[i])) absent.Add(candidates[i].id);
                notes.Add(picked.Count > 0
                    ? $"등장 풀 \"{pool.name}\": 구역 {candidates.Count}곳 가운데 {picked.Count}곳이 나왔습니다 ({string.Join(", ", picked)})."
                    : $"등장 풀 \"{pool.name}\": 이번에는 아무 구역도 나오지 않았습니다.");
            }
        }

        bool Prepare()
        {
            for (int i = 0; i < spec.zones.Count; i++)
            {
                ZoneSpec zone = spec.zones[i];
                if (zone.type == LayoutZoneType.Base && zone.tiles.Count > 0) { baseZone = zone; break; }
            }
            if (baseZone == null)
            {
                problems.Add("조각이 있는 기본 구역이 없습니다. 기본 구역에 조각을 먼저 만드세요.");
                return false;
            }
            bool hasStart = false;
            for (int i = 0; i < baseZone.tiles.Count; i++)
            {
                TileSpec t = baseZone.tiles[i];
                switch (t.kind)
                {
                    case LayoutTileKind.Start: hasStart = true; break;
                    case LayoutTileKind.Corridor:
                    case LayoutTileKind.Room: baseMain.Add(t); break;
                    case LayoutTileKind.LevelChange: if (UseLevels && spec.useBaseLevelChange) baseMain.Add(t); break;
                    case LayoutTileKind.DeadEnd: baseDead.Add(t); break;
                    case LayoutTileKind.ZoneEntrance: if (EntranceAllowed(t)) baseEntrances.Add(t); break;
                }
            }
            if (!hasStart)
            {
                problems.Add($"기본 구역 \"{baseZone.name}\"에 \"시작\" 조각이 없습니다.");
                return false;
            }
            if (baseMain.Count == 0)
                problems.Add($"기본 구역 \"{baseZone.name}\"에 통로나 방 조각이 없어 시작 조각만 놓였습니다.");

            for (int i = 0; i < spec.zones.Count; i++)
            {
                BridgeTile bridge = FindBridgeTile(spec.zones[i]);
                if (bridge != null) bridgeTiles[spec.zones[i].id] = bridge;
            }
            return true;
        }

        /// <summary>
        /// 이음 통로로 쓸 조각: 1x1칸 통로이고 네 변 모두의 가운데에 같은 연결 소켓이 바닥 높이에 있는 것.
        /// 구역에 그런 조각이 없으면 그 구역에서는 이음 통로를 만들지 않는다.
        /// </summary>
        BridgeTile FindBridgeTile(ZoneSpec zone)
        {
            for (int i = 0; i < zone.tiles.Count; i++)
            {
                TileSpec t = zone.tiles[i];
                if (t.kind != LayoutTileKind.Corridor || t.width != 1 || t.depth != 1) continue;
                // 개수나 자리에 조건이 걸린 조각은 이음 통로로 쓰지 않는다 (이음 통로는 조건을 따지지 않고 깐다)
                if (t.MaxCount > 0 || t.edgeOnly || t.chance <= 0.0 || t.Levels != 1 || t.levelRule != LayoutLevelRule.Any) continue;
                if (t.minDistance > 0 || t.maxDistance > 0 || t.noRepeatSelf || (t.noRepeatTag && t.tags.Count > 0) || t.maxOpen == 1) continue;
                for (int s = 0; s < t.sockets.Count; s++)
                {
                    SocketSpec first = t.sockets[s];
                    if (!first.IsConnect || first.IsVertical || first.level != 0 || !AtCellCenter(first.hx, first.hz, first.dx)) continue;
                    var bridge = new BridgeTile { tile = t, typeId = first.typeId };
                    bool all = true;
                    for (int d = 0; d < 4 && all; d++)
                    {
                        bridge.socketByDir[d] = -1;
                        for (int k = 0; k < t.sockets.Count; k++)
                        {
                            SocketSpec c = t.sockets[k];
                            if (!c.IsConnect || c.IsVertical || c.level != 0 || c.typeId != first.typeId || !AtCellCenter(c.hx, c.hz, c.dx)) continue;
                            if (c.dx == DirX[d] && c.dz == DirZ[d]) { bridge.socketByDir[d] = k; break; }
                        }
                        if (bridge.socketByDir[d] < 0) all = false;
                    }
                    if (all) return bridge;
                }
            }
            return null;
        }

        /// <summary>소켓이 칸 변의 한가운데에 있는지. 이음 통로는 가운데 소켓끼리만 잇는다. dx 가 0이 아니면 동·서쪽 변의 소켓이다.</summary>
        bool AtCellCenter(int x, int z, int dx) => LayoutMath.Mod(dx != 0 ? z : x, units) == units / 2;

        int ClampLevel(int level) => Math.Min(spec.levelMax, Math.Max(spec.levelMin, level));

        /// <summary>층을 바꾸는 구역 입구인지: 소켓이 바닥(0층)이 아닌 높이에 있는 구역 입구나 특수 조각.</summary>
        static bool ChangesLevel(TileSpec tile)
        {
            // 바닥·천장 소켓은 따로 본다 (던전 설정의 "바닥·천장 소켓")
            for (int s = 0; s < tile.sockets.Count; s++) if (!tile.sockets[s].IsVertical && tile.sockets[s].level != 0) return true;
            return false;
        }

        /// <summary>이 소켓을 쓸 수 있는지. 던전 설정에서 "바닥·천장 소켓"을 끄면 그런 소켓은 이어지지 않는다.</summary>
        bool Usable(SocketSpec socket) => !socket.IsVertical || spec.useVerticalSockets;

        /// <summary>구역 입구로 쓸 수 있는지. 던전 설정에서 "층을 바꾸는 구역 입구"를 끄면 그런 조각은 쓰지 않는다.</summary>
        bool EntranceAllowed(TileSpec tile) => spec.useLevelChangingEntrances || !ChangesLevel(tile);

        readonly Dictionary<int, List<TileSpec>> antechambers = new Dictionary<int, List<TileSpec>>();

        /// <summary>
        /// 구역의 중개 방 조각. 중개 방이 있는 구역은 기본 구역의 "구역 입구" 조각 없이, 기본 구역 조각의 열린 연결 소켓에 중개 방을 놓아 붙인다.
        /// 기본 구역 쪽 소켓(연결 소켓)과 구역 쪽 소켓(출입 소켓)이 모두 있어야 쓴다.
        /// </summary>
        List<TileSpec> Antechambers(ZoneSpec zone)
        {
            if (antechambers.TryGetValue(zone.id, out List<TileSpec> list)) return list;
            list = new List<TileSpec>();
            for (int t = 0; zone != baseZone && t < zone.tiles.Count; t++)
            {
                TileSpec tile = zone.tiles[t];
                if (tile.kind != LayoutTileKind.Antechamber || tile.chance <= 0.0 || !EntranceAllowed(tile)) continue;
                bool baseSide = false, zoneSide = false;
                for (int k = 0; k < tile.sockets.Count; k++)
                {
                    if (!Usable(tile.sockets[k])) continue;
                    if (tile.sockets[k].baseSide) baseSide = true;
                    else if (tile.sockets[k].entrance) zoneSide = true;
                }
                if (baseSide && zoneSide) list.Add(tile);
            }
            antechambers[zone.id] = list;
            return list;
        }

        static bool IsAntechamber(TileSpec tile) => tile.kind == LayoutTileKind.Antechamber;

        bool IsTopOnly(TileSpec tile, ZoneSpec zone) => tile.levelRule == LayoutLevelRule.TopOnly || zone.levelPlacement == LayoutZoneLevels.Top;
        bool IsBottomOnly(TileSpec tile, ZoneSpec zone) => tile.levelRule == LayoutLevelRule.BottomOnly || zone.levelPlacement == LayoutZoneLevels.Bottom;

        int Count(TileSpec tile) => placedCount.TryGetValue(tile.id, out int n) ? n : 0;

        /// <summary>조각이 뽑히는 무게: 확률 x 주 경로(또는 가지) 배수. 최소 개수를 아직 못 채운 조각은 더 자주 뽑는다.</summary>
        double Weight(TileSpec tile, bool main)
        {
            double w = Math.Max(0.0, tile.chance) * (main ? tile.mainWeight : tile.branchWeight);
            if (tile.minCount > 0 && Count(tile) < tile.minCount) w *= 3.0;
            return w;
        }

        static bool SharesTag(TileSpec a, TileSpec b)
        {
            for (int i = 0; i < a.tags.Count; i++)
                for (int k = 0; k < b.tags.Count; k++)
                    if (string.Equals(a.tags[i], b.tags[k], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// from 의 바로 뒤에 tile 이 올 때 뽑힐 무게에 곱하는 배수 ("연달아 배수"). 같은 조각이면 그 조각의 "같은 조각" 배수를,
        /// 이름표가 하나라도 같으면 "같은 이름표" 배수를 곱한다. 둘 다 1이면 1.0 을 곱하므로 배치가 달라지지 않는다.
        /// </summary>
        static double FollowWeight(TileSpec from, TileSpec tile)
        {
            double w = 1.0;
            if (from.id == tile.id) w *= Math.Max(0.0, tile.repeatSelfWeight);
            if (tile.repeatTagWeight != 1.0 && SharesTag(from, tile)) w *= Math.Max(0.0, tile.repeatTagWeight);
            return w;
        }

        /// <summary>두 조각이 바로 이어져도 되는지 ("연달아 놓이지 않음" 조건).</summary>
        static bool MayNeighbor(TileSpec a, TileSpec b)
        {
            if ((a.noRepeatSelf || b.noRepeatSelf) && a.id == b.id) return false;
            if ((a.noRepeatTag || b.noRepeatTag) && SharesTag(a, b)) return false;
            return true;
        }

        static int EntranceLinks(PlacedTile tile, List<PlacedTile> all)
        {
            int n = 0;
            for (int s = 0; s < tile.linkTile.Length; s++)
                if (tile.linkTile[s] >= 0 && all[tile.linkTile[s]].zoneId != tile.zoneId) n++;
            return n;
        }

        /// <summary>이 조각의 소켓 하나를 더 이어도 되는지: 열리는 소켓 수의 최대, 소켓 유형이 던전에서 이어지는 수의 최대.</summary>
        bool HasRoom(PlacedTile tile, int socket)
        {
            if (tile.spec.maxOpen > 0 && tile.ConnectionCount >= tile.spec.maxOpen) return false;
            int type = tile.spec.sockets[socket].typeId;
            if (typeMaxLinks.TryGetValue(type, out int max) && typeLinks.TryGetValue(type, out int n) && n >= max) return false;
            return true;
        }

        /// <summary>이미 놓인 두 조각의 소켓을 같은 구역 안에서 이어도 되는지 (고리, 이음 통로의 끝).</summary>
        bool CanLink(PlacedTile a, int socketA, PlacedTile b, int socketB)
        {
            if (a.index == b.index || a.zoneId != b.zoneId) return false;
            SocketSpec sa = a.spec.sockets[socketA], sb = b.spec.sockets[socketB];
            if (sa.typeId != sb.typeId || !sa.IsConnect || !sb.IsConnect) return false;
            if (a.linkTile[socketA] >= 0 || b.linkTile[socketB] >= 0) return false;
            // "들어오기만" 소켓끼리는 잇지 않는다 (둘 다 바닥에서 올라갈 수 없는 자리라, 이어도 들어갈 길이 생기지 않는다)
            if (sa.use == LayoutSocketUse.EntryOnly && sb.use == LayoutSocketUse.EntryOnly) return false;
            return HasRoom(a, socketA) && HasRoom(b, socketB) && MayNeighbor(a.spec, b.spec);
        }

        /// <summary>
        /// 구역이 붙는 자리의 기본 구역 층. 기본 구역 쪽 "구역 입구" 조각이면 그 조각이 기본 구역의 길과 이어진 소켓의 층이고,
        /// 겸용 소켓으로 바로 붙는 조각이면 그 소켓의 층이다.
        /// </summary>
        int WalkLevel(PlacedTile baseTile, int viaSocket)
        {
            if (baseTile.spec.kind == LayoutTileKind.ZoneEntrance)
            {
                for (int s = 0; s < baseTile.linkTile.Length; s++)
                    if (baseTile.linkTile[s] >= 0 && tiles[baseTile.linkTile[s]].zoneId == baseTile.zoneId) return FloorLevel(baseTile, s);
            }
            return FloorLevel(baseTile, viaSocket);
        }

        /// <summary>놓인 조각의 소켓이 있는 바닥의 층. 천장 소켓은 그 면의 아래 층이다.</summary>
        static int FloorLevel(PlacedTile tile, int socket) => tile.socketLevel[socket] - (tile.spec.sockets[socket].dy > 0 ? 1 : 0);

        /// <summary>구역의 층 조건: 층 배치(기본 구역과 같은 층, 위, 아래)와 구역 안의 층 변화.</summary>
        bool ZoneLevelOk(TileSpec tile, ZoneSpec zone, int level, PlacedTile from, int fromSocket)
        {
            if (zone == baseZone) return true;
            bool entry = tile.kind == LayoutTileKind.ZoneEntrance || tile.kind == LayoutTileKind.Antechamber;
            if (!zoneHostLevel.TryGetValue(zone.id, out int host))
            {
                if (from.zoneId != baseZone.id) return true;
                host = WalkLevel(from, fromSocket);
            }
            switch (zone.levelPlacement)
            {
                case LayoutZoneLevels.SameAsBase: if (level != host) return false; break;
                case LayoutZoneLevels.AboveBase: if (!entry && level <= host) return false; break;
                case LayoutZoneLevels.BelowBase: if (!entry && level >= host) return false; break;
            }
            if (!zone.allowLevelChange && !entry && zoneFirstInterior.TryGetValue(zone.id, out int first) && tiles[first].level != level) return false;
            return true;
        }

        void ChoosePathDirections(PlacedTile start, int pathCount, List<int> outX, List<int> outZ)
        {
            var have = new List<int>();
            for (int d = 0; d < 4; d++)
            {
                for (int s = 0; s < start.spec.sockets.Count; s++)
                {
                    SocketSpec socket = start.spec.sockets[s];
                    if (!socket.IsConnect || socket.use != LayoutSocketUse.Any || socket.chance <= 0.0) continue;
                    if (start.socketDX[s] == DirX[d] && start.socketDZ[s] == DirZ[d]) { have.Add(d); break; }
                }
            }
            if (have.Count == 0) return;
            rng.Shuffle(have);
            // 첫 방향을 고르고, 둘째는 되도록 반대 방향으로 (PM: 입장 지점에서 반대 방향으로 한 번 더)
            var order = new List<int> { have[0] };
            int opposite = have[0] ^ 1;
            if (have.Contains(opposite)) order.Add(opposite);
            for (int i = 1; i < have.Count; i++) if (!order.Contains(have[i])) order.Add(have[i]);
            if (pathCount > order.Count)
                notes.Add($"주 경로 {pathCount}개를 놓으려 했지만 시작 조각의 소켓이 {order.Count}방향뿐이라 같은 방향을 다시 씁니다.");
            for (int p = 0; p < pathCount; p++)
            {
                int d = order[p % order.Count];
                outX.Add(DirX[d]);
                outZ.Add(DirZ[d]);
            }
        }

        // ------------------------------------------------------------------ 주 경로

        bool ExtendPath(int pathIndex, int dirX, int dirZ, PlacedTile from, int step, int length, ZoneSpec goal)
        {
            if (step >= length) return PlacePathEnd(pathIndex, dirX, dirZ, from, length, goal);

            // 첫 걸음은 경로의 방향으로만 나간다. 그 뒤로는 뒤로만 가지 않는다
            List<Cand> cands = step == 0
                ? BuildCandidates(from, baseMain, true, dirX, dirZ, spec.straightness, FilterOnly, dirX, dirZ, 6)
                : BuildCandidates(from, baseMain, true, dirX, dirZ, spec.straightness, FilterNot, -dirX, -dirZ, 6);
            for (int i = 0; i < cands.Count; i++)
            {
                if (budget-- <= 0) return false;
                Mark mark = Snapshot();
                PlacedTile placed = PlaceCandidate(from, cands[i], TileRole.MainPath, pathIndex, step);
                if (ExtendPath(pathIndex, dirX, dirZ, placed, step + 1, length, goal)) return true;
                Rollback(mark);
            }
            return false;
        }

        bool PlacePathEnd(int pathIndex, int dirX, int dirZ, PlacedTile last, int depth, ZoneSpec goal)
        {
            if (goal != null)
                return PlaceGoal(last, goal, FilterNot, -dirX, -dirZ, dirX, dirZ, pathIndex, depth);

            // 목표가 없는 주 경로는 막다른 방으로 끝낸다
            if (baseDead.Count == 0 || last.role == TileRole.Start) return true;
            List<Cand> cands = BuildCandidates(last, baseDead, true, dirX, dirZ, spec.straightness, FilterNot, -dirX, -dirZ, 1);
            if (cands.Count == 0) return false;
            PlaceCandidate(last, cands[0], TileRole.DeadEnd, pathIndex, depth);
            return true;
        }

        /// <summary>
        /// 기본 구역의 "구역 입구" 조각을 놓고 그 출입 소켓에 목표 조각을 붙인다. 목표의 뒤쪽은 맵 끝까지 비어 있어야 한다.
        /// 목표 구역에 중개 방이 있으면 "구역 입구" 조각 대신 그 중개 방을 놓고, 중개 방의 구역 쪽 소켓에 목표 조각을 붙인다.
        /// </summary>
        bool PlaceGoal(PlacedTile last, ZoneSpec goal, int filter, int filterX, int filterZ, int prefX, int prefZ, int pathIndex, int depth)
        {
            List<TileSpec> rooms = Antechambers(goal);
            bool viaRoom = rooms.Count > 0;
            if (!viaRoom && baseEntrances.Count == 0) return false;
            List<Cand> cands = BuildCandidates(last, viaRoom ? rooms : baseEntrances, true, prefX, prefZ, spec.straightness, filter, filterX, filterZ, 8);
            var fits = new List<Cand>();
            for (int i = 0; i < cands.Count; i++)
            {
                Mark mark = Snapshot();
                PlacedTile entrance = PlaceCandidate(last, cands[i], viaRoom ? TileRole.Antechamber : TileRole.BaseEntrance, pathIndex, depth);
                // 경로의 방향을 보는 출입 소켓부터 본다
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int s = 0; s < entrance.spec.sockets.Count; s++)
                    {
                        if (!entrance.spec.sockets[s].entrance || entrance.linkTile[s] >= 0) continue;
                        bool forward = entrance.socketDX[s] == prefX && entrance.socketDZ[s] == prefZ;
                        if (forward != (pass == 0)) continue;
                        if (filter == FilterNot && entrance.socketDX[s] == filterX && entrance.socketDZ[s] == filterZ) continue;
                        fits.Clear();
                        for (int t = 0; t < goal.tiles.Count; t++)
                            if (!IsAntechamber(goal.tiles[t])) CollectFits(entrance, s, goal.tiles[t], fits);
                        if (fits.Count == 0) continue;
                        PlaceCandidate(entrance, PickFit(fits), TileRole.Goal, pathIndex, depth + 1);
                        return true;
                    }
                }
                Rollback(mark);
            }
            return false;
        }

        // ------------------------------------------------------------------ 구역 붙이기

        void AttachZones(List<ZoneSpec> zones, int pathCount, PlacedTile start)
        {
            if (zones.Count == 0) return;
            if (baseEntrances.Count == 0)
            {
                // 중개 방이 있는 구역은 기본 구역의 "구역 입구" 조각 없이 붙는다. 나머지는 붙일 수 없다
                var left = new List<ZoneSpec>();
                var dropped = new List<string>();
                for (int i = 0; i < zones.Count; i++)
                {
                    if (Antechambers(zones[i]).Count > 0) left.Add(zones[i]);
                    else dropped.Add(zones[i].name);
                }
                if (left.Count == 0)
                {
                    problems.Add($"기본 구역 \"{baseZone.name}\"에 \"구역 입구\" 조각이 없어 다른 구역을 붙이지 못했습니다.");
                    return;
                }
                if (dropped.Count > 0)
                    problems.Add($"기본 구역 \"{baseZone.name}\"에 \"구역 입구\" 조각이 없어 중개 방이 없는 구역({string.Join(", ", dropped)})을 붙이지 못했습니다.");
                zones = left;
            }

            // 연관 구역끼리 묶는다
            var groupOf = new int[zones.Count];
            for (int i = 0; i < zones.Count; i++) groupOf[i] = i;
            for (int i = 0; i < zones.Count; i++)
            {
                for (int r = 0; r < zones[i].related.Count; r++)
                {
                    for (int j = 0; j < zones.Count; j++)
                    {
                        if (zones[j].id != zones[i].related[r]) continue;
                        int a = groupOf[i], b = groupOf[j];
                        if (a == b) continue;
                        for (int k = 0; k < zones.Count; k++) if (groupOf[k] == b) groupOf[k] = a;
                    }
                }
            }
            var groups = new List<List<ZoneSpec>>();
            var seen = new List<int>();
            for (int i = 0; i < zones.Count; i++)
            {
                int at = seen.IndexOf(groupOf[i]);
                if (at < 0) { seen.Add(groupOf[i]); groups.Add(new List<ZoneSpec>()); at = groups.Count - 1; }
                groups[at].Add(zones[i]);
            }
            rng.Shuffle(groups);

            // 묶음을 주 경로들에 번갈아 나누고, 같은 주 경로 안에서는 깊이를 띄운다
            var perPath = new List<List<List<ZoneSpec>>>();
            for (int p = 0; p < pathCount; p++) perPath.Add(new List<List<ZoneSpec>>());
            for (int g = 0; g < groups.Count; g++) perPath[g % pathCount].Add(groups[g]);

            var jobs = new List<AttachJob>();
            for (int p = 0; p < pathCount; p++)
            {
                int length = 0;
                for (int i = 0; i < tiles.Count; i++)
                    if (tiles[i].role == TileRole.MainPath && tiles[i].pathIndex == p) length++;
                int count = perPath[p].Count;
                for (int g = 0; g < count; g++)
                {
                    int center = (int)Math.Round((g + 1) * (double)Math.Max(1, length) / (count + 1)) - 1;
                    for (int m = 0; m < perPath[p][g].Count; m++)
                    {
                        int depth = Math.Max(0, Math.Min(Math.Max(0, length - 1), center + m));
                        jobs.Add(new AttachJob { zone = perPath[p][g][m], path = p, depth = depth, sequence = jobs.Count });
                    }
                }
            }

            // 붙이는 순서: 순서를 적은 구역이 먼저(작은 수부터), 나머지는 큰 구역부터. 큰 구역을 나중에 붙이면 자리가 모자라기 쉽다
            jobs.Sort((a, b) =>
            {
                int ka = a.zone.attachOrder > 0 ? a.zone.attachOrder : int.MaxValue, kb = b.zone.attachOrder > 0 ? b.zone.attachOrder : int.MaxValue;
                if (ka != kb) return ka.CompareTo(kb);
                int sa = ZoneSize(a.zone), sb = ZoneSize(b.zone);
                return sa != sb ? sb.CompareTo(sa) : a.sequence.CompareTo(b.sequence);
            });
            for (int j = 0; j < jobs.Count; j++)
            {
                AttachJob job = jobs[j];
                if (!AttachZone(job.zone, job.path, job.depth, true, start) && !AttachZone(job.zone, job.path, job.depth, false, start))
                    problems.Add($"구역 \"{job.zone.name}\": 붙일 자리를 찾지 못했습니다.");
            }
        }

        struct AttachJob { public ZoneSpec zone; public int path, depth, sequence; }

        /// <summary>구역의 크기: 특수 구역은 조각 하나, 테마 구역은 조각 수의 최소.</summary>
        static int ZoneSize(ZoneSpec zone) => zone.type == LayoutZoneType.Special ? 1 : Math.Max(1, zone.tileCountMin);

        bool ZoneDistanceOk(ZoneSpec zone, int distance)
        {
            if (zone.minDistance > 0 && distance < zone.minDistance) return false;
            if (zone.maxDistance > 0 && distance > zone.maxDistance) return false;
            return true;
        }

        /// <summary>두 구역 사이에 있는 조각 수 (가장 짧은 길로). 한쪽이 아직 놓이지 않았으면 -1.</summary>
        int TilesBetween(int zoneA, int zoneB)
        {
            var distance = new int[tiles.Count];
            var queue = new List<int>();
            for (int i = 0; i < tiles.Count; i++)
            {
                distance[i] = -1;
                if (!tiles[i].removed && tiles[i].zoneId == zoneA) { distance[i] = 0; queue.Add(i); }
            }
            if (queue.Count == 0) return -1;
            for (int head = 0; head < queue.Count; head++)
            {
                PlacedTile at = tiles[queue[head]];
                if (at.zoneId == zoneB) return distance[at.index] - 1;
                for (int s = 0; s < at.linkTile.Length; s++)
                {
                    int next = at.linkTile[s];
                    if (next < 0 || distance[next] >= 0) continue;
                    distance[next] = distance[at.index] + 1;
                    queue.Add(next);
                }
            }
            return -1;
        }

        /// <summary>떨어뜨릴 구역과 충분히 떨어져 있는지 (양쪽 어느 구역에 적었든 본다).</summary>
        bool ApartOk(ZoneSpec zone)
        {
            for (int z = 0; z < spec.zones.Count; z++)
            {
                ZoneSpec other = spec.zones[z];
                if (other == zone) continue;
                int need = 0;
                if (zone.apart.Contains(other.id)) need = Math.Max(need, zone.minTilesApart);
                if (other.apart.Contains(zone.id)) need = Math.Max(need, other.minTilesApart);
                if (need <= 0) continue;
                int between = TilesBetween(zone.id, other.id);
                if (between >= 0 && between < need) return false;
            }
            return true;
        }

        bool AttachZone(ZoneSpec zone, int pathIndex, int depth, bool strict, PlacedTile start)
        {
            // 붙일 깊이에 가까운 주 경로 조각부터 본다
            var hosts = new List<PlacedTile>();
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i].role == TileRole.MainPath && tiles[i].pathIndex == pathIndex) hosts.Add(tiles[i]);
            hosts.Sort((a, b) =>
            {
                int da = Math.Abs(a.depth - depth), db = Math.Abs(b.depth - depth);
                return da != db ? da.CompareTo(db) : a.index.CompareTo(b.index);
            });
            // 그 경로에 자리가 없으면 다른 주 경로와 시작 조각에도 붙여 본다
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i].role == TileRole.MainPath && tiles[i].pathIndex != pathIndex) hosts.Add(tiles[i]);
            hosts.Add(start);

            // 출입구로 열려야 하는 조각(출입구로 열리는 수의 최소)을 먼저 본다
            var needing = new List<PlacedTile>();
            for (int h = hosts.Count - 1; h >= 0; h--)
            {
                PlacedTile host = hosts[h];
                if (host.spec.minEntranceLinks <= 0 || EntranceLinks(host, tiles) >= host.spec.minEntranceLinks) continue;
                needing.Insert(0, host);
                hosts.RemoveAt(h);
            }
            hosts.InsertRange(0, needing);

            int tries = 0;
            List<TileSpec> rooms = Antechambers(zone);
            for (int h = 0; h < hosts.Count; h++)
            {
                PlacedTile host = hosts[h];
                if (rooms.Count > 0)
                {
                    // 중개 방이 있는 구역: 기본 구역 조각의 열린 연결 소켓에 중개 방을 놓고, 그 구역 쪽 소켓에서 구역을 키운다
                    if (strict && !ZoneDistanceOk(zone, host.startDistance + 1)) continue;
                    List<Cand> roomCands = RoomCandidates(zone, host, rooms);
                    for (int c = 0; c < roomCands.Count; c++)
                    {
                        Mark mark = Snapshot();
                        PlacedTile room = PlaceCandidate(host, roomCands[c], TileRole.Antechamber, host.pathIndex, host.depth);
                        if (GrowFromAntechamber(zone, room, strict) && (!strict || ApartOk(zone))) return true;
                        Rollback(mark);
                        if (++tries >= 30) return false;
                    }
                    continue;
                }
                // 겸용 소켓이 있는 조각에는 "구역 입구" 조각 없이 구역을 바로 붙인다
                for (int s = 0; s < host.spec.sockets.Count; s++)
                {
                    if (!host.spec.sockets[s].entrance || host.linkTile[s] >= 0) continue;
                    if (strict && !ZoneDistanceOk(zone, host.startDistance + 1)) continue;
                    Mark direct = Snapshot();
                    if (GrowZone(zone, host, s, strict))
                    {
                        if (!strict || ApartOk(zone)) return true;
                        Rollback(direct);
                    }
                    if (++tries >= 30) return false;
                }

                if (strict && !ZoneDistanceOk(zone, host.startDistance + 2)) continue;
                List<Cand> cands = BuildCandidates(host, baseEntrances, false, 0, 0, 0.5, FilterAny, 0, 0, 4);
                for (int c = 0; c < cands.Count; c++)
                {
                    Mark mark = Snapshot();
                    PlacedTile entrance = PlaceCandidate(host, cands[c], TileRole.BaseEntrance, host.pathIndex, host.depth);
                    for (int s = 0; s < entrance.spec.sockets.Count; s++)
                    {
                        if (!entrance.spec.sockets[s].entrance || entrance.linkTile[s] >= 0) continue;
                        Mark inner = Snapshot();
                        if (!GrowZone(zone, entrance, s, strict)) continue;
                        if (!strict || ApartOk(zone)) return true;
                        Rollback(inner);
                    }
                    Rollback(mark);
                    if (++tries >= 30) return false;
                }
            }
            return false;
        }

        /// <summary>
        /// host 에 붙일 중개 방의 후보. 중개 방마다 구역이 놓일 층이 다르면(옆으로, 아래로 떨어지는, 위로 올라가는 중개 방)
        /// 그 층이 host 둘레에서 덜 붐비고 다른 구역이 덜 놓인 것부터 본다. 그래서 옆이 붐비면 위아래로 붙고, 구역이 층마다 고르게 나뉜다.
        /// 모든 중개 방이 같은 층으로 이어지면 전과 같이 확률대로 고른다.
        /// </summary>
        List<Cand> RoomCandidates(ZoneSpec zone, PlacedTile host, List<TileSpec> rooms)
        {
            bool differ = false;
            for (int i = 1; i < rooms.Count && !differ; i++) differ = LandingDelta(rooms[i]) != LandingDelta(rooms[0]);
            if (!differ) return BuildCandidates(host, rooms, false, 0, 0, 0.5, FilterAny, 0, 0, 4);

            var weights = new List<double>(rooms.Count);
            for (int i = 0; i < rooms.Count; i++) weights.Add(Weight(rooms[i], false) * FollowWeight(host.spec, rooms[i]) * LevelRoom(host, host.level + LandingDelta(rooms[i])));
            List<TileSpec> order = rng.WeightedOrder(rooms, weights);
            var result = new List<Cand>();
            var one = new List<TileSpec>(1);
            for (int i = 0; i < order.Count && result.Count < 4; i++)
            {
                one.Clear();
                one.Add(order[i]);
                result.AddRange(BuildCandidates(host, one, false, 0, 0, 0.5, FilterAny, 0, 0, 2));
            }
            return result;
        }

        /// <summary>
        /// 이 중개 방으로 붙은 구역이 기본 구역의 바닥보다 몇 층 위(아래면 음수)에 놓이는지의 어림.
        /// 첫 구역 쪽 소켓과 첫 기본 구역 쪽 소켓으로 센다: 바닥 소켓은 한 층 아래로, 천장 소켓은 한 층 위로 이어진다.
        /// </summary>
        int LandingDelta(TileSpec room)
        {
            int zoneSide = 0, baseSide = 0;
            bool haveZone = false, haveBase = false;
            for (int s = 0; s < room.sockets.Count; s++)
            {
                SocketSpec socket = room.sockets[s];
                if (!Usable(socket)) continue;
                // 소켓 너머의 바닥이 이 조각의 바닥에서 몇 층 위인지
                int beyond = socket.dy < 0 ? socket.level - 1 : socket.level;
                if (socket.baseSide) { if (!haveBase) { baseSide = beyond; haveBase = true; } }
                else if (socket.entrance && !haveZone) { zoneSide = beyond; haveZone = true; }
            }
            return zoneSide - baseSide;
        }

        /// <summary>
        /// host 둘레의 층 level 이 얼마나 비어 있는지 (0~1.1). 층의 범위 밖이면 0이다.
        /// host 에서 3칸 안의 빈칸 비율에, 이미 그 층에 놓인 다른 구역의 수만큼 나눈다.
        /// </summary>
        double LevelRoom(PlacedTile host, int level)
        {
            if (level < spec.levelMin || level > spec.levelMax) return 0.0;
            const int reach = 3;
            int total = 0, used = 0;
            for (int x = host.cellX - reach; x <= host.cellX + host.Width - 1 + reach; x++)
            {
                for (int z = host.cellZ - reach; z <= host.cellZ + host.Depth - 1 + reach; z++)
                {
                    total++;
                    if (!occupied.TryGetValue(LayoutMath.CellKey(x, z), out List<int> list)) continue;
                    for (int i = 0; i < list.Count; i++)
                        if (tiles[list[i]].level <= level && tiles[list[i]].TopLevel >= level) { used++; break; }
                }
            }
            int zonesHere = 0;
            foreach (KeyValuePair<int, int> pair in zoneFirstInterior)
                if (tiles[pair.Value].level <= level && tiles[pair.Value].TopLevel >= level) zonesHere++;
            return (0.1 + (double)(total - used) / total) / (1 + zonesHere);
        }

        /// <summary>놓인 중개 방의 구역 쪽 소켓(출입 소켓) 가운데 하나에서 구역을 키운다. 소켓은 무작위 순서로 본다.</summary>
        bool GrowFromAntechamber(ZoneSpec zone, PlacedTile room, bool strict)
        {
            var sockets = new List<int>();
            for (int s = 0; s < room.spec.sockets.Count; s++)
                if (room.spec.sockets[s].entrance && room.linkTile[s] < 0 && Usable(room.spec.sockets[s])) sockets.Add(s);
            rng.Shuffle(sockets);
            for (int i = 0; i < sockets.Count; i++)
                if (GrowZone(zone, room, sockets[i], strict)) return true;
            return false;
        }

        /// <summary>기본 구역 쪽 구역 입구의 출입 소켓, 또는 중개 방의 구역 쪽 소켓에서 구역을 키운다.</summary>
        bool GrowZone(ZoneSpec zone, PlacedTile baseEntrance, int entranceSocket, bool strict)
        {
            var fits = new List<Cand>();
            bool viaRoom = IsAntechamber(baseEntrance.spec);
            if (zone.type == LayoutZoneType.Special)
            {
                for (int t = 0; t < zone.tiles.Count; t++)
                    if (!IsAntechamber(zone.tiles[t])) CollectFits(baseEntrance, entranceSocket, zone.tiles[t], fits);
                if (fits.Count == 0) return false;
                PlaceCandidate(baseEntrance, PickFit(fits), TileRole.Special, baseEntrance.pathIndex, baseEntrance.depth);
                return true;
            }

            var entries = new List<TileSpec>();
            var interior = new List<TileSpec>();
            var dead = new List<TileSpec>();
            for (int t = 0; t < zone.tiles.Count; t++)
            {
                TileSpec tile = zone.tiles[t];
                switch (tile.kind)
                {
                    case LayoutTileKind.Corridor:
                    case LayoutTileKind.Room: interior.Add(tile); break;
                    case LayoutTileKind.LevelChange: if (UseLevels && zone.allowLevelChange) interior.Add(tile); break;
                    case LayoutTileKind.DeadEnd: dead.Add(tile); break;
                }
                // 구역의 입구가 될 수 있는 조각: "구역 입구" 조각과, 겸용 소켓이 있는 다른 조각 (중개 방은 그 앞에 놓이는 방이라 뺀다)
                if (tile.kind != LayoutTileKind.Special && tile.kind != LayoutTileKind.Start && !IsAntechamber(tile) && HasEntranceSocket(tile)) entries.Add(tile);
            }
            for (int t = 0; t < entries.Count; t++) CollectFits(baseEntrance, entranceSocket, entries[t], fits);
            if (fits.Count == 0) return false;
            fits = OrderFits(fits);

            int dirX = baseEntrance.socketDX[entranceSocket], dirZ = baseEntrance.socketDZ[entranceSocket];
            int entryTries = Math.Min(3, fits.Count);
            for (int f = 0; f < entryTries; f++)
            {
                Mark mark = Snapshot();
                PlacedTile entry = PlaceCandidate(baseEntrance, fits[f], TileRole.ZoneEntrance, baseEntrance.pathIndex, baseEntrance.depth);
                var zoneTiles = new List<PlacedTile> { entry };
                GrowInterior(zone, entry, dirX, dirZ, interior, dead, zoneTiles);
                bool enough = zoneTiles.Count >= Math.Max(1, zone.tileCountMin) || interior.Count == 0;
                if (!enough && strict) { Rollback(mark); continue; }

                // 출입구가 여럿인 구역
                int wanted = rng.Range(Math.Max(1, zone.minEntrances), Math.Max(1, zone.maxEntrances)) - 1;
                for (int e = 0; e < wanted; e++)
                    if (!(viaRoom ? AddExtraAntechamber(zone, zoneTiles, entries) : AddExtraEntrance(zone, zoneTiles, entries))) break;
                return true;
            }
            return false;
        }

        static bool HasEntranceSocket(TileSpec tile)
        {
            for (int s = 0; s < tile.sockets.Count; s++) if (tile.sockets[s].entrance) return true;
            return false;
        }

        /// <summary>후보 가운데 하나를 조각의 확률에 따라 고른다. 한 조각이 여러 방향으로 들어가도 그 조각이 더 자주 뽑히지는 않는다.</summary>
        Cand PickFit(List<Cand> fits) => OrderFits(fits)[0];

        List<Cand> OrderFits(List<Cand> fits)
        {
            var weights = new List<double>(fits.Count);
            for (int i = 0; i < fits.Count; i++)
            {
                int same = 0;
                for (int k = 0; k < fits.Count; k++) if (fits[k].tile == fits[i].tile) same++;
                TileSpec tile = fits[i].tile;
                double weight = Math.Max(0.0001, tile.chance);
                if (tile.minCount > 0 && Count(tile) < tile.minCount) weight *= 3.0;
                weights.Add(weight / same);
            }
            return rng.WeightedOrder(fits, weights);
        }

        void GrowInterior(ZoneSpec zone, PlacedTile entry, int dirX, int dirZ, List<TileSpec> interior, List<TileSpec> dead, List<PlacedTile> zoneTiles)
        {
            if (interior.Count == 0) return;
            int total = rng.Range(Math.Max(1, zone.tileCountMin), Math.Max(1, zone.tileCountMax));
            int remaining = total - 1;

            // 가지의 깊이를 먼저 정하고, 남는 수를 줄기에 쓴다. 줄기가 절반은 되게 가지를 줄인다
            var branchDepths = new List<int>();
            int branchCount = rng.Range(Math.Max(0, zone.branchCountMin), Math.Max(0, zone.branchCountMax));
            int branchSum = 0;
            for (int b = 0; b < branchCount; b++)
            {
                int d = rng.Range(Math.Max(1, zone.branchDepthMin), Math.Max(1, zone.branchDepthMax));
                branchDepths.Add(d);
                branchSum += d;
            }
            while (branchDepths.Count > 0 && remaining - branchSum < (remaining + 1) / 2)
            {
                branchSum -= branchDepths[branchDepths.Count - 1];
                branchDepths.RemoveAt(branchDepths.Count - 1);
            }
            int spineLength = Math.Max(0, remaining - branchSum);

            var spine = new List<PlacedTile> { entry };
            PlacedTile current = entry;
            int lastX = dirX, lastZ = dirZ;
            for (int i = 0; i < spineLength; i++)
            {
                PlacedTile placed = TryExtend(current, interior, true, lastX, lastZ, zone.straightness, TileRole.ZoneInterior, out int usedX, out int usedZ);
                if (placed == null)
                {
                    // 막히면 줄기의 다른 조각에서 이어 간다
                    var others = new List<PlacedTile>(spine);
                    rng.Shuffle(others);
                    for (int o = 0; o < others.Count && placed == null; o++)
                        placed = TryExtend(others[o], interior, true, lastX, lastZ, zone.straightness, TileRole.ZoneInterior, out usedX, out usedZ);
                }
                if (placed == null) break;
                spine.Add(placed);
                zoneTiles.Add(placed);
                current = placed;
                lastX = usedX; lastZ = usedZ;
            }

            for (int b = 0; b < branchDepths.Count; b++)
            {
                var sources = new List<PlacedTile>(spine);
                rng.Shuffle(sources);
                for (int s = 0; s < sources.Count; s++)
                {
                    int grown = GrowChain(sources[s], branchDepths[b], interior, dead, zone.straightness, TileRole.ZoneInterior, zoneTiles);
                    if (grown > 0) break;
                }
            }

            // 최소 조각 수에 못 미치면 아무 데서나 더 붙인다
            int guard = 0;
            while (zoneTiles.Count < zone.tileCountMin && guard++ < 40)
            {
                var sources = new List<PlacedTile>(zoneTiles);
                rng.Shuffle(sources);
                PlacedTile placed = null;
                for (int s = 0; s < sources.Count && placed == null; s++)
                    placed = TryExtend(sources[s], interior, false, 0, 0, 0.5, TileRole.ZoneInterior, out _, out _);
                if (placed == null) break;
                zoneTiles.Add(placed);
            }
        }

        /// <summary>
        /// 구역에 출입구를 하나 더 낸다: 구역 쪽 구역 입구, 그 출입 소켓에 기본 구역 쪽 구역 입구를 붙이고,
        /// 기본 구역 쪽 입구가 이미 있는 기본 구역과 이어지게 한다 (맞닿아 있거나 짧은 통로로).
        /// </summary>
        bool AddExtraEntrance(ZoneSpec zone, List<PlacedTile> zoneTiles, List<TileSpec> entries)
        {
            var hosts = new List<PlacedTile>(zoneTiles);
            rng.Shuffle(hosts);
            var fits = new List<Cand>();
            int tries = 0;
            for (int h = 0; h < hosts.Count; h++)
            {
                List<Cand> cands = BuildCandidates(hosts[h], entries, true, 0, 0, 0.5, FilterAny, 0, 0, 4);
                for (int c = 0; c < cands.Count; c++)
                {
                    Mark mark = Snapshot();
                    PlacedTile zoneEntrance = PlaceCandidate(hosts[h], cands[c], TileRole.ZoneEntrance, hosts[h].pathIndex, hosts[h].depth);
                    for (int s = 0; s < zoneEntrance.spec.sockets.Count; s++)
                    {
                        if (!zoneEntrance.spec.sockets[s].entrance || zoneEntrance.linkTile[s] >= 0) continue;
                        fits.Clear();
                        for (int t = 0; t < baseEntrances.Count; t++) CollectFits(zoneEntrance, s, baseEntrances[t], fits);
                        rng.Shuffle(fits);
                        for (int f = 0; f < fits.Count && f < 4; f++)
                        {
                            Mark inner = Snapshot();
                            PlacedTile baseEntrance = PlaceCandidate(zoneEntrance, fits[f], TileRole.BaseEntrance, hosts[h].pathIndex, hosts[h].depth);
                            if (LinkToBase(baseEntrance))
                            {
                                zoneTiles.Add(zoneEntrance);
                                return true;
                            }
                            Rollback(inner);
                        }
                    }
                    Rollback(mark);
                    if (++tries >= 16) return false;
                }
            }
            return false;
        }

        /// <summary>
        /// 중개 방이 있는 구역에 출입구를 하나 더 낸다: 구역에 가까운 기본 구역 조각에 중개 방을 놓고, 그 구역 쪽 소켓에 구역의 입구 조각을 붙인 뒤,
        /// 그 입구 조각이 이미 놓인 구역 안쪽과 이어지게 한다 (맞닿아 있거나 짧은 통로로).
        /// </summary>
        bool AddExtraAntechamber(ZoneSpec zone, List<PlacedTile> zoneTiles, List<TileSpec> entries)
        {
            List<TileSpec> rooms = Antechambers(zone);
            if (rooms.Count == 0 || zoneTiles.Count == 0) return false;
            // 구역의 가운데에서 가까운 기본 구역 조각부터 본다
            long sumX = 0, sumZ = 0;
            for (int i = 0; i < zoneTiles.Count; i++)
            {
                sumX += zoneTiles[i].cellX * 2 + zoneTiles[i].Width;
                sumZ += zoneTiles[i].cellZ * 2 + zoneTiles[i].Depth;
            }
            long centerX = sumX / zoneTiles.Count, centerZ = sumZ / zoneTiles.Count;
            var hosts = new List<PlacedTile>();
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i].zoneId == baseZone.id && !tiles[i].removed) hosts.Add(tiles[i]);
            hosts.Sort((a, b) =>
            {
                long ax = a.cellX * 2 + a.Width - centerX, az = a.cellZ * 2 + a.Depth - centerZ;
                long bx = b.cellX * 2 + b.Width - centerX, bz = b.cellZ * 2 + b.Depth - centerZ;
                long da = ax * ax + az * az, db = bx * bx + bz * bz;
                return da != db ? da.CompareTo(db) : a.index.CompareTo(b.index);
            });
            var fits = new List<Cand>();
            int tries = 0;
            for (int h = 0; h < hosts.Count && h < 24; h++)
            {
                List<Cand> cands = BuildCandidates(hosts[h], rooms, false, 0, 0, 0.5, FilterAny, 0, 0, 3);
                for (int c = 0; c < cands.Count; c++)
                {
                    Mark mark = Snapshot();
                    PlacedTile room = PlaceCandidate(hosts[h], cands[c], TileRole.Antechamber, hosts[h].pathIndex, hosts[h].depth);
                    for (int s = 0; s < room.spec.sockets.Count; s++)
                    {
                        if (!room.spec.sockets[s].entrance || room.linkTile[s] >= 0) continue;
                        fits.Clear();
                        for (int t = 0; t < entries.Count; t++) CollectFits(room, s, entries[t], fits);
                        rng.Shuffle(fits);
                        for (int f = 0; f < fits.Count && f < 4; f++)
                        {
                            Mark inner = Snapshot();
                            PlacedTile entry = PlaceCandidate(room, fits[f], TileRole.ZoneEntrance, hosts[h].pathIndex, hosts[h].depth);
                            if (LinkToBase(entry))
                            {
                                zoneTiles.Add(entry);
                                return true;
                            }
                            Rollback(inner);
                        }
                    }
                    Rollback(mark);
                    if (++tries >= 16) return false;
                }
            }
            return false;
        }

        /// <summary>조각의 열린 연결 소켓을 같은 구역의 이미 놓인 조각과 잇는다: 맞닿아 있으면 바로, 아니면 짧은 이음 통로로.</summary>
        bool LinkToBase(PlacedTile tile)
        {
            for (int s = 0; s < tile.spec.sockets.Count; s++)
            {
                if (!tile.spec.sockets[s].IsConnect || tile.linkTile[s] >= 0) continue;
                if (FindFacing(tile, s, out PlacedTile other, out int otherSocket) && CanLink(tile, s, other, otherSocket))
                {
                    Connect(tile, s, other, otherSocket, true);
                    return true;
                }
            }
            for (int s = 0; s < tile.spec.sockets.Count; s++)
            {
                if (!tile.spec.sockets[s].IsConnect || tile.linkTile[s] >= 0) continue;
                if (TryBridge(tile, s, spec.maxBridgeCells + 4, false)) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ 가지

        void GrowBaseBranches(PlacedTile start)
        {
            if (baseMain.Count == 0) return;
            int count = rng.Range(Math.Max(0, spec.branchCountMin), Math.Max(0, spec.branchCountMax));
            for (int b = 0; b < count; b++)
            {
                int depth = rng.Range(Math.Max(1, spec.branchDepthMin), Math.Max(1, spec.branchDepthMax));
                List<PlacedTile> sources = BranchSources(start);
                for (int s = 0; s < sources.Count && s < 8; s++)
                {
                    if (GrowChain(sources[s], depth, baseMain, baseDead, spec.straightness, TileRole.Branch, null) > 0) break;
                }
            }
        }

        List<PlacedTile> BranchSources(PlacedTile start)
        {
            var sources = new List<PlacedTile>();
            for (int i = 0; i < tiles.Count; i++)
            {
                if (tiles[i].role == TileRole.MainPath || tiles[i].role == TileRole.Start) sources.Add(tiles[i]);
                // 중개 방의 남은 기본 구역 쪽 소켓에서도 기본 구역의 가지가 뻗을 수 있다 (소켓의 확률이 0이면 뻗지 않는다)
                else if (tiles[i].role == TileRole.Antechamber && FreeBaseSide(tiles[i]) >= 0) sources.Add(tiles[i]);
            }
            rng.Shuffle(sources);
            return sources;
        }

        bool PlaceGoalOnBranch(ZoneSpec goal, PlacedTile start)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                List<PlacedTile> sources = BranchSources(start);
                if (sources.Count == 0) return false;
                Mark mark = Snapshot();
                PlacedTile current = sources[0];
                int depth = rng.Range(Math.Max(1, spec.branchDepthMin), Math.Max(1, spec.branchDepthMax));
                for (int d = 0; d < depth; d++)
                {
                    PlacedTile next = TryExtend(current, baseMain, false, 0, 0, spec.straightness, TileRole.Branch, out _, out _);
                    if (next == null) break;
                    current = next;
                }
                if (PlaceGoal(current, goal, FilterAny, 0, 0, 0, 0, current.pathIndex, current.depth)) return true;
                Rollback(mark);
            }
            return false;
        }

        /// <summary>한 줄로 이어 붙인다. 마지막 칸은 막다른 방이 있으면 그것으로 끝낸다. 놓은 조각 수를 돌려준다.</summary>
        int GrowChain(PlacedTile from, int depth, List<TileSpec> pool, List<TileSpec> dead, double straightness, TileRole role, List<PlacedTile> collect)
        {
            PlacedTile current = from;
            int lastX = 0, lastZ = 0, grown = 0;
            for (int d = 0; d < depth; d++)
            {
                bool end = d == depth - 1 && dead.Count > 0;
                PlacedTile placed = null;
                int usedX = 0, usedZ = 0;
                if (end) placed = TryExtend(current, dead, false, lastX, lastZ, straightness, role == TileRole.Branch ? TileRole.DeadEnd : role, out usedX, out usedZ);
                if (placed == null && !end) placed = TryExtend(current, pool, false, lastX, lastZ, straightness, role, out usedX, out usedZ);
                if (placed == null) break;
                grown++;
                if (collect != null) collect.Add(placed);
                current = placed;
                lastX = usedX; lastZ = usedZ;
            }
            return grown;
        }

        // ------------------------------------------------------------------ 고리와 이음 통로

        void MakeLoops()
        {
            int count = tiles.Count;
            for (int t = 0; t < count; t++)
            {
                PlacedTile tile = tiles[t];
                for (int s = 0; s < tile.spec.sockets.Count; s++)
                {
                    if (tile.linkTile[s] >= 0) continue;
                    // 중개 방의 남은 기본 구역 쪽 소켓: 기본 구역 조각의 소켓과 맞닿아 있으면 기본 구역의 고리 확률로 연다
                    if (tile.spec.sockets[s].baseSide) { OpenBaseSide(tile, s, false); continue; }
                    if (!tile.spec.sockets[s].IsConnect) continue;
                    if (!FindFacing(tile, s, out PlacedTile other, out int otherSocket)) continue;
                    if (other.index < tile.index || !CanLink(tile, s, other, otherSocket)) continue;
                    ZoneSpec zone = zoneById[tile.zoneId];
                    double chance = zone == baseZone ? spec.loopChance : zone.loopChance;
                    // 소켓의 확률은 고리가 뻗을 가능성에도 곱한다 (1보다 크면 1로 본다)
                    chance *= Math.Min(1.0, Math.Max(0.0, tile.spec.sockets[s].chance)) * Math.Min(1.0, Math.Max(0.0, other.spec.sockets[otherSocket].chance));
                    if (rng.Chance(chance)) Connect(tile, s, other, otherSocket, true);
                }
            }
        }

        /// <summary>중개 방의 아직 열리지 않은 기본 구역 쪽 소켓. 없으면 -1.</summary>
        static int FreeBaseSide(PlacedTile tile)
        {
            for (int s = 0; s < tile.spec.sockets.Count; s++)
                if (tile.spec.sockets[s].baseSide && tile.linkTile[s] < 0 && tile.spec.sockets[s].chance > 0.0) return s;
            return -1;
        }

        /// <summary>
        /// 중개 방의 기본 구역 쪽 소켓을 맞닿은 기본 구역 조각의 연결 소켓과 잇는다. force 가 거짓이면 기본 구역의 고리 확률에 소켓의 확률을 곱해 정한다.
        /// </summary>
        bool OpenBaseSide(PlacedTile room, int socket, bool force)
        {
            if (!FindFacing(room, socket, out PlacedTile other, out int otherSocket)) return false;
            SocketSpec mine = room.spec.sockets[socket], theirs = other.spec.sockets[otherSocket];
            if (other.zoneId != baseZone.id || !theirs.IsConnect || other.linkTile[otherSocket] >= 0) return false;
            if (theirs.use == LayoutSocketUse.EntryOnly) return false;
            if (!HasRoom(room, socket) || !HasRoom(other, otherSocket)) return false;
            if (room.spec.maxEntranceLinks > 0 && EntranceLinks(room, tiles) >= room.spec.maxEntranceLinks) return false;
            if (other.spec.maxEntranceLinks > 0 && EntranceLinks(other, tiles) >= other.spec.maxEntranceLinks) return false;
            if (!force)
            {
                double chance = spec.loopChance * Math.Min(1.0, Math.Max(0.0, mine.chance)) * Math.Min(1.0, Math.Max(0.0, theirs.chance));
                if (!rng.Chance(chance)) return false;
            }
            Connect(room, socket, other, otherSocket, true);
            return true;
        }

        void MakeBridges()
        {
            for (int z = 0; z < spec.zones.Count; z++)
            {
                ZoneSpec zone = spec.zones[z];
                if (!bridgeTiles.TryGetValue(zone.id, out BridgeTile bridge)) continue;
                var open = new List<long>();
                int zoneCount = 0;
                int count = tiles.Count;
                for (int t = 0; t < count; t++)
                {
                    PlacedTile tile = tiles[t];
                    if (tile.zoneId != zone.id) continue;
                    zoneCount++;
                    for (int s = 0; s < tile.spec.sockets.Count; s++)
                    {
                        SocketSpec socket = tile.spec.sockets[s];
                        if (tile.linkTile[s] >= 0 || !socket.IsConnect || socket.IsVertical || socket.typeId != bridge.typeId || socket.chance <= 0.0) continue;
                        // "들어오기만" 소켓은 여기서 시작하지 않는다 (닿는 쪽으로는 쓰인다). 따로 이어 준다 (LinkEntryOnly)
                        if (socket.use == LayoutSocketUse.EntryOnly) continue;
                        open.Add(((long)t << 16) | (uint)s);
                    }
                }
                if (zoneCount < 2) continue;
                rng.Shuffle(open);
                double chance = zone == baseZone ? spec.loopChance : zone.loopChance;
                int cap = Math.Max(1, zoneCount / 4), made = 0;
                for (int i = 0; i < open.Count && made < cap; i++)
                {
                    PlacedTile tile = tiles[(int)(open[i] >> 16)];
                    int s = (int)(open[i] & 0xFFFF);
                    if (tile.linkTile[s] >= 0 || !rng.Chance(chance * Math.Min(1.0, tile.spec.sockets[s].chance))) continue;
                    if (TryBridge(tile, s, spec.maxBridgeCells, true)) made++;
                }
            }
        }

        /// <summary>
        /// 아직 열리지 않은 "들어오기만" 소켓마다 확률(entryLinkChance × 소켓의 확률)로, 같은 층의 다른 열린 소켓까지 이음 통로를 깔아 잇는다.
        /// 그런 소켓이 없는 던전에서는 난수를 쓰지 않으므로, 이 쓰임을 쓰지 않는 던전의 결과는 전과 같다.
        /// </summary>
        void LinkEntryOnly()
        {
            int count = tiles.Count;
            for (int t = 0; t < count; t++)
            {
                PlacedTile tile = tiles[t];
                for (int s = 0; s < tile.spec.sockets.Count; s++)
                {
                    SocketSpec socket = tile.spec.sockets[s];
                    if (socket.use != LayoutSocketUse.EntryOnly || tile.linkTile[s] >= 0 || !socket.IsConnect || socket.IsVertical || socket.chance <= 0.0) continue;
                    if (!rng.Chance(spec.entryLinkChance * Math.Min(1.0, socket.chance))) continue;
                    TryBridge(tile, s, spec.entryLinkCells, false);
                }
            }
        }

        /// <summary>
        /// 열린 소켓에서 같은 구역의 다른 열린 소켓까지, 빈칸으로 maxCells 칸 안에 닿으면 1x1 통로를 깔아 잇는다.
        /// 가장 짧은 길을 쓴다. farOnly 를 켜면 이미 바로 옆이거나 한 조각 건너인 조각과는 잇지 않는다 (뜻 없는 작은 고리를 만들지 않는다).
        /// </summary>
        bool TryBridge(PlacedTile from, int socket, int maxCells, bool farOnly)
        {
            if (!bridgeTiles.TryGetValue(from.zoneId, out BridgeTile bridge)) return false;
            SocketSpec fromSocket = from.spec.sockets[socket];
            if (!fromSocket.IsConnect || fromSocket.IsVertical || fromSocket.typeId != bridge.typeId || maxCells <= 0) return false;
            if (from.linkTile[socket] >= 0 || !HasRoom(from, socket) || !MayNeighbor(from.spec, bridge.tile)) return false;
            int level = from.socketLevel[socket];
            if (level < spec.levelMin || level > spec.levelMax) return false;
            if (!ZoneLevelOk(bridge.tile, ZoneOf(bridge.tile), level, from, socket)) return false;
            // 이음 통로의 소켓은 칸 변의 가운데에 있다. 벽을 따라 옮겨 둔 소켓과는 맞지 않는다
            if (!AtCellCenter(from.socketX[socket], from.socketZ[socket], from.socketDX[socket])) return false;
            if (LayoutMath.FrontCells(from.socketX[socket], from.socketZ[socket], from.socketDX[socket], from.socketDZ[socket], units, frontX, frontZ) != 1)
                return false;
            if (!CanPlace(bridge.tile, frontX[0], frontZ[0], 0, level)) return false;

            var nodeX = new List<int> { frontX[0] };
            var nodeZ = new List<int> { frontZ[0] };
            var parent = new List<int> { -1 };
            var depth = new List<int> { 1 };
            var visited = new HashSet<long> { LayoutMath.CellKey(frontX[0], frontZ[0]) };
            var dirs = new List<int> { 0, 1, 2, 3 };
            rng.Shuffle(dirs);

            for (int head = 0; head < nodeX.Count; head++)
            {
                int x = nodeX[head], z = nodeZ[head];
                // 이 칸에 맞닿은 열린 소켓이 있는지
                for (int k = 0; k < 4; k++)
                {
                    int d = dirs[k];
                    int half = units / 2;
                    int ex = units * x + half + DirX[d] * half, ez = units * z + half + DirZ[d] * half;
                    long key = LayoutMath.SocketKey(ex, ez, -DirX[d], -DirZ[d], level);
                    if (!openSockets.TryGetValue(key, out long packed)) continue;
                    PlacedTile target = tiles[(int)(packed >> 16)];
                    int targetSocket = (int)(packed & 0xFFFF);
                    SocketSpec ts = target.spec.sockets[targetSocket];
                    if (target.index == from.index || target.zoneId != from.zoneId || !ts.IsConnect || ts.typeId != bridge.typeId) continue;
                    if (fromSocket.use == LayoutSocketUse.EntryOnly && ts.use == LayoutSocketUse.EntryOnly) continue;
                    if (target.linkTile[targetSocket] >= 0 || !HasRoom(target, targetSocket) || !MayNeighbor(target.spec, bridge.tile)) continue;
                    if (farOnly && IsNear(from, target)) continue;
                    // 통로 하나마다 연결이 하나씩 늘어난다. 소켓 유형이 던전에서 이어지는 수의 최대를 넘기지 않는다
                    if (typeMaxLinks.TryGetValue(bridge.typeId, out int typeMax))
                    {
                        typeLinks.TryGetValue(bridge.typeId, out int typeNow);
                        if (typeNow + depth[head] + 1 > typeMax) continue;
                    }

                    // 길을 거꾸로 따라가 통로를 깐다
                    var path = new List<int>();
                    for (int n = head; n >= 0; n = parent[n]) path.Add(n);
                    path.Reverse();
                    PlacedTile previous = from;
                    int previousSocket = socket;
                    for (int i = 0; i < path.Count; i++)
                    {
                        int n = path[i];
                        PlacedTile piece = Place(bridge.tile, nodeX[n], nodeZ[n], 0, level, TileRole.Bridge, from.pathIndex, from.depth, 0, 0);
                        int backX = previous == from ? -from.socketDX[socket] : nodeX[path[i - 1]] - nodeX[n];
                        int backZ = previous == from ? -from.socketDZ[socket] : nodeZ[path[i - 1]] - nodeZ[n];
                        piece.startDistance = previous.startDistance + 1;
                        Connect(previous, previousSocket, piece, bridge.socketByDir[DirIndex(backX, backZ)], true);
                        previous = piece;
                        if (i + 1 < path.Count)
                            previousSocket = bridge.socketByDir[DirIndex(nodeX[path[i + 1]] - nodeX[n], nodeZ[path[i + 1]] - nodeZ[n])];
                        else
                            previousSocket = bridge.socketByDir[d];
                    }
                    Connect(previous, previousSocket, target, targetSocket, true);
                    bridgeCount++;
                    return true;
                }
                if (depth[head] >= maxCells) continue;
                for (int k = 0; k < 4; k++)
                {
                    int d = dirs[k];
                    int nx = x + DirX[d], nz = z + DirZ[d];
                    long cell = LayoutMath.CellKey(nx, nz);
                    if (visited.Contains(cell) || !CanPlace(bridge.tile, nx, nz, 0, level)) continue;
                    visited.Add(cell);
                    nodeX.Add(nx); nodeZ.Add(nz); parent.Add(head); depth.Add(depth[head] + 1);
                }
            }
            return false;
        }

        /// <summary>두 조각이 바로 이어져 있거나 조각 하나를 사이에 두고 이어져 있는지.</summary>
        bool IsNear(PlacedTile a, PlacedTile b)
        {
            for (int s = 0; s < a.linkTile.Length; s++)
            {
                int n = a.linkTile[s];
                if (n < 0) continue;
                if (n == b.index) return true;
                PlacedTile middle = tiles[n];
                for (int k = 0; k < middle.linkTile.Length; k++)
                    if (middle.linkTile[k] == b.index) return true;
            }
            return false;
        }

        static int DirIndex(int dx, int dz) => dx > 0 ? 0 : dx < 0 ? 1 : dz > 0 ? 2 : 3;

        /// <summary>이 쓰임의 소켓에서는 새 조각을 뻗지 않는다 ("고리에만", "들어오기만").</summary>
        static bool NoGrow(LayoutSocketUse use) => use == LayoutSocketUse.LoopOnly || use == LayoutSocketUse.EntryOnly;

        /// <summary>이 쓰임의 소켓은 주 경로를 잇는 데 쓰지 않는다 ("주 경로에 쓰지 않음", "들어오기만").</summary>
        static bool OffMain(LayoutSocketUse use) => use == LayoutSocketUse.NotOnMainPath || use == LayoutSocketUse.EntryOnly;

        bool FindFacing(PlacedTile tile, int socket, out PlacedTile other, out int otherSocket)
        {
            other = null; otherSocket = -1;
            SocketSpec mine = tile.spec.sockets[socket];
            if (!Usable(mine)) return false;
            long key = LayoutMath.SocketKey(tile.socketX[socket], tile.socketZ[socket], -tile.socketDX[socket], -tile.socketDZ[socket], -mine.dy, tile.socketLevel[socket]);
            if (!openSockets.TryGetValue(key, out long packed)) return false;
            other = tiles[(int)(packed >> 16)];
            otherSocket = (int)(packed & 0xFFFF);
            // 같은 소켓 유형인지만 본다. 이어도 되는지는 CanLink 가 따진다
            return other.index != tile.index && tile.spec.sockets[socket].typeId == other.spec.sockets[otherSocket].typeId;
        }

        // ------------------------------------------------------------------ 최소 조건 채우기

        readonly Dictionary<int, List<TileSpec>[]> growPools = new Dictionary<int, List<TileSpec>[]>();

        /// <summary>구역마다 더 붙일 때 쓰는 조각: [0] 통로와 방(층을 쓰면 층 이동도), [1] 막다른 방.</summary>
        List<TileSpec>[] GrowPools(ZoneSpec zone)
        {
            if (growPools.TryGetValue(zone.id, out List<TileSpec>[] pools)) return pools;
            pools = new[] { new List<TileSpec>(), new List<TileSpec>() };
            if (zone == baseZone)
            {
                pools[0].AddRange(baseMain);
                pools[1].AddRange(baseDead);
            }
            else
            {
                for (int t = 0; t < zone.tiles.Count; t++)
                {
                    TileSpec tile = zone.tiles[t];
                    if (tile.kind == LayoutTileKind.Corridor || tile.kind == LayoutTileKind.Room) pools[0].Add(tile);
                    else if (tile.kind == LayoutTileKind.LevelChange && UseLevels && zone.allowLevelChange) pools[0].Add(tile);
                    else if (tile.kind == LayoutTileKind.DeadEnd) pools[1].Add(tile);
                }
            }
            growPools[zone.id] = pools;
            return pools;
        }

        TileRole GrowRole(TileSpec tile) =>
            tile.zoneId != baseZone.id ? TileRole.ZoneInterior : tile.kind == LayoutTileKind.DeadEnd ? TileRole.DeadEnd : TileRole.Branch;

        /// <summary>
        /// 조각과 소켓에 건 최소 조건을 채워 본다: 조각의 최소 개수, 반드시 이어져야 하는 소켓, 열리는 소켓 수의 최소.
        /// 채우지 못한 것은 배치 검사가 문제로 적고, 생성기는 다시 만든다.
        /// </summary>
        void FillMinimums()
        {
            // 1. 조각의 최소 개수: 그 구역의 조각이 하나라도 놓였을 때만 따진다
            var present = new HashSet<int>();
            for (int i = 0; i < tiles.Count; i++) present.Add(tiles[i].zoneId);
            var fits = new List<Cand>();
            for (int z = 0; z < spec.zones.Count; z++)
            {
                ZoneSpec zone = spec.zones[z];
                if (!present.Contains(zone.id)) continue;
                for (int t = 0; t < zone.tiles.Count; t++)
                {
                    TileSpec tile = zone.tiles[t];
                    if (tile.minCount <= 0 || tile.chance <= 0.0) continue;
                    if (tile.kind == LayoutTileKind.Start || tile.kind == LayoutTileKind.ZoneEntrance || tile.kind == LayoutTileKind.Special) continue;
                    if (tile.kind == LayoutTileKind.Antechamber) continue;
                    for (int guard = 0; Count(tile) < tile.minCount && guard < 8; guard++)
                        if (!ForcePlace(tile, fits)) break;
                }
            }

            // 1-1. 중개 방: 반드시 이어져야 하는 기본 구역 쪽 소켓과 "출입구로 열리는 수의 최소"를 채운다 (기본 구역 쪽 소켓을 더 연다)
            int roomLimit = tiles.Count;
            for (int i = 0; i < roomLimit; i++)
            {
                PlacedTile room = tiles[i];
                if (room.removed || !IsAntechamber(room.spec)) continue;
                for (int s = 0; s < room.spec.sockets.Count; s++)
                {
                    SocketSpec socket = room.spec.sockets[s];
                    if (!socket.baseSide || room.linkTile[s] >= 0) continue;
                    if (!socket.required && EntranceLinks(room, tiles) >= room.spec.minEntranceLinks) continue;
                    FillBaseSide(room, s, fits);
                }
            }

            // 2. 소켓: 반드시 이어져야 하는 소켓을 먼저, 그다음 열리는 소켓 수의 최소
            int limit = tiles.Count + 64;
            for (int i = 0; i < tiles.Count && i < limit; i++)
            {
                PlacedTile tile = tiles[i];
                for (int s = 0; s < tile.spec.sockets.Count; s++)
                    if (tile.linkTile[s] < 0 && tile.spec.sockets[s].required && tile.spec.sockets[s].IsConnect) FillSocket(tile, s, fits);
                if (tile.spec.minOpen <= 0) continue;
                for (int s = 0; s < tile.spec.sockets.Count && tile.ConnectionCount < tile.spec.minOpen; s++)
                    if (tile.linkTile[s] < 0 && tile.spec.sockets[s].IsConnect) FillSocket(tile, s, fits);
            }

            // 3. 소켓 유형이 던전에서 이어지는 수의 최소: 그 소켓이 열려 있는 곳을 더 잇는다
            for (int k = 0; k < spec.socketTypes.Count; k++)
            {
                SocketTypeSpec type = spec.socketTypes[k];
                if (type.minLinks <= 0) continue;
                limit = tiles.Count + 64;
                for (int i = 0; i < tiles.Count && i < limit; i++)
                {
                    typeLinks.TryGetValue(type.id, out int links);
                    if (links >= type.minLinks) break;
                    PlacedTile tile = tiles[i];
                    for (int s = 0; s < tile.spec.sockets.Count; s++)
                    {
                        SocketSpec socket = tile.spec.sockets[s];
                        if (tile.linkTile[s] >= 0 || socket.typeId != type.id || !socket.IsConnect) continue;
                        if (FillSocket(tile, s, fits)) break;
                    }
                }
            }
        }

        /// <summary>조각 하나를 그 구역의 놓인 조각 어딘가에 붙인다.</summary>
        bool ForcePlace(TileSpec tile, List<Cand> fits)
        {
            var sources = new List<PlacedTile>();
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i].zoneId == tile.zoneId && !tiles[i].removed) sources.Add(tiles[i]);
            rng.Shuffle(sources);
            for (int i = 0; i < sources.Count && i < 60; i++)
            {
                PlacedTile source = sources[i];
                for (int s = 0; s < source.spec.sockets.Count; s++)
                {
                    if (source.linkTile[s] >= 0) continue;
                    fits.Clear();
                    CollectFits(source, s, tile, fits);
                    if (fits.Count == 0) continue;
                    PlaceCandidate(source, fits[rng.Next(fits.Count)], GrowRole(tile), source.pathIndex, source.depth);
                    return true;
                }
            }
            return false;
        }

        /// <summary>중개 방의 기본 구역 쪽 소켓 하나를 연다: 맞닿은 기본 구역 조각이 있으면 그것과, 없으면 기본 구역의 막다른 방이나 방을 붙인다.</summary>
        bool FillBaseSide(PlacedTile room, int socket, List<Cand> fits)
        {
            if (OpenBaseSide(room, socket, true)) return true;
            if (NoGrow(room.spec.sockets[socket].use)) return false;
            List<TileSpec>[] pools = GrowPools(baseZone);
            for (int pass = 0; pass < 2; pass++)
            {
                fits.Clear();
                List<TileSpec> pool = pools[pass == 0 ? 1 : 0];
                for (int t = 0; t < pool.Count; t++)
                    if (pass == 0 || pool[t].kind != LayoutTileKind.Corridor) CollectFits(room, socket, pool[t], fits);
                if (fits.Count == 0) continue;
                Cand pick = PickFit(fits);
                PlaceCandidate(room, pick, GrowRole(pick.tile), room.pathIndex, room.depth);
                return true;
            }
            return false;
        }

        /// <summary>열린 소켓 하나를 잇는다: 마주 보는 소켓이 있으면 그것과, 없으면 막다른 방이나 다른 조각을 붙이고, 그것도 안 되면 이음 통로로.</summary>
        bool FillSocket(PlacedTile tile, int socket, List<Cand> fits)
        {
            if (FindFacing(tile, socket, out PlacedTile other, out int otherSocket) && CanLink(tile, socket, other, otherSocket))
            {
                Connect(tile, socket, other, otherSocket, true);
                return true;
            }
            List<TileSpec>[] pools = GrowPools(ZoneOf(tile.spec));
            // 막다른 방을 먼저 쓴다 (통로는 끝에 남으면 다듬을 때 잘려 나간다). 그다음 방
            for (int pass = 0; pass < 2; pass++)
            {
                fits.Clear();
                List<TileSpec> pool = pools[pass == 0 ? 1 : 0];
                for (int t = 0; t < pool.Count; t++)
                    if (pass == 0 || pool[t].kind != LayoutTileKind.Corridor) CollectFits(tile, socket, pool[t], fits);
                if (fits.Count == 0) continue;
                Cand pick = PickFit(fits);
                PlaceCandidate(tile, pick, GrowRole(pick.tile), tile.pathIndex, tile.depth);
                return true;
            }
            return spec.useBridges && TryBridge(tile, socket, Math.Max(1, spec.maxBridgeCells), false);
        }

        // ------------------------------------------------------------------ 다듬기와 마무리

        void Prune()
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < tiles.Count; i++)
                {
                    PlacedTile tile = tiles[i];
                    if (tile.removed || tile.spec.kind != LayoutTileKind.Corridor || tile.role == TileRole.Start) continue;
                    if (tile.ConnectionCount > 1) continue;
                    for (int s = 0; s < tile.linkTile.Length; s++)
                    {
                        if (tile.linkTile[s] < 0) continue;
                        PlacedTile other = tiles[tile.linkTile[s]];
                        int os = tile.linkSocket[s];
                        other.linkTile[os] = -1; other.linkSocket[os] = -1; other.showsFrame[os] = false;
                        tile.linkTile[s] = -1;
                    }
                    tile.removed = true;
                    changed = true;
                }
            }
        }

        void Finish(LayoutResult result)
        {
            var remap = new int[tiles.Count];
            for (int i = 0; i < tiles.Count; i++)
            {
                if (tiles[i].removed) { remap[i] = -1; continue; }
                remap[i] = result.tiles.Count;
                result.tiles.Add(tiles[i]);
            }
            for (int i = 0; i < connections.Count; i++)
            {
                LayoutConnection c = connections[i];
                if (remap[c.tileA] < 0 || remap[c.tileB] < 0) continue;
                c.tileA = remap[c.tileA];
                c.tileB = remap[c.tileB];
                result.connections.Add(c);
            }
            for (int i = 0; i < result.tiles.Count; i++)
            {
                PlacedTile tile = result.tiles[i];
                tile.index = i;
                for (int s = 0; s < tile.linkTile.Length; s++)
                    if (tile.linkTile[s] >= 0) tile.linkTile[s] = remap[tile.linkTile[s]];
                if (i == 0)
                {
                    result.minCellX = tile.cellX; result.minCellZ = tile.cellZ;
                    result.maxCellX = tile.cellX + tile.Width - 1; result.maxCellZ = tile.cellZ + tile.Depth - 1;
                }
                else
                {
                    result.minCellX = Math.Min(result.minCellX, tile.cellX);
                    result.minCellZ = Math.Min(result.minCellZ, tile.cellZ);
                    result.maxCellX = Math.Max(result.maxCellX, tile.cellX + tile.Width - 1);
                    result.maxCellZ = Math.Max(result.maxCellZ, tile.cellZ + tile.Depth - 1);
                }
            }
            result.loopCount = Math.Max(0, result.connections.Count - result.tiles.Count + 1);
            result.bridgeCount = bridgeCount;
            result.problems.AddRange(problems);
            result.notes.AddRange(notes);
            foreach (int zone in absent) result.absentZones.Add(zone);
            result.absentZones.Sort();
            LayoutMeasure.Fill(result, baseZone != null ? baseZone.id : -1);
        }

        // ------------------------------------------------------------------ 후보 찾기와 놓기

        PlacedTile TryExtend(PlacedTile from, List<TileSpec> pool, bool mainWeights, int prefX, int prefZ, double straightness, TileRole role, out int usedX, out int usedZ)
        {
            usedX = 0; usedZ = 0;
            List<Cand> cands = BuildCandidates(from, pool, mainWeights, prefX, prefZ, straightness, FilterAny, 0, 0, 1);
            if (cands.Count == 0) return null;
            usedX = from.socketDX[cands[0].fromSocket];
            usedZ = from.socketDZ[cands[0].fromSocket];
            return PlaceCandidate(from, cands[0], role, from.pathIndex, from.depth);
        }

        /// <summary>
        /// from 의 열린 연결 소켓에 붙일 수 있는 후보를 만든다. 소켓은 선호 방향(prefX, prefZ)을 straightness 만큼 앞세워 고르고,
        /// 조각은 가중치에 따라 고른다. 조각과 소켓의 조합마다 놓을 수 있는 방향 하나를 무작위로 넣는다.
        /// </summary>
        List<Cand> BuildCandidates(PlacedTile from, List<TileSpec> pool, bool mainWeights, int prefX, int prefZ, double straightness,
            int filter, int filterX, int filterZ, int cap)
        {
            var result = new List<Cand>();
            if (pool.Count == 0) return result;

            var sockets = new List<int>();
            var socketWeights = new List<double>();
            for (int s = 0; s < from.spec.sockets.Count; s++)
            {
                SocketSpec socket = from.spec.sockets[s];
                // 중개 방의 기본 구역 쪽 소켓에서는 기본 구역의 조각이 뻗는다 (어떤 조각이 붙는지는 CollectFits 가 가린다)
                if (from.linkTile[s] >= 0 || !(socket.IsConnect || socket.baseSide) || NoGrow(socket.use)) continue;
                if (growingMain && socket.use == LayoutSocketUse.NotOnMainPath) continue;
                if (!Usable(socket)) continue;
                int dx = from.socketDX[s], dz = from.socketDZ[s];
                if (filter == FilterNot && dx == filterX && dz == filterZ) continue;
                if (filter == FilterOnly && (dx != filterX || dz != filterZ)) continue;
                bool preferred = (prefX != 0 || prefZ != 0) && dx == prefX && dz == prefZ;
                sockets.Add(s);
                // 소켓의 확률을 곱한다. 0이면 이 소켓에서는 뻗지 않는다 (WeightedOrder 가 뺀다)
                socketWeights.Add((preferred ? 0.15 + 2.0 * straightness : 0.15 + (1.0 - straightness)) * Math.Max(0.0, socket.chance));
            }
            if (sockets.Count == 0) return result;
            List<int> socketOrder = rng.WeightedOrder(sockets, socketWeights);

            var weights = new List<double>(pool.Count);
            for (int i = 0; i < pool.Count; i++) weights.Add(Weight(pool[i], mainWeights) * FollowWeight(from.spec, pool[i]));
            var fits = new List<Cand>();
            for (int o = 0; o < socketOrder.Count && result.Count < cap; o++)
            {
                List<TileSpec> order = rng.WeightedOrder(pool, weights);
                for (int t = 0; t < order.Count && result.Count < cap; t++)
                {
                    fits.Clear();
                    CollectFits(from, socketOrder[o], order[t], fits);
                    if (fits.Count > 0) result.Add(fits[rng.Next(fits.Count)]);
                }
            }
            return result;
        }

        /// <summary>
        /// from 의 소켓 하나에 조각 하나를 붙일 수 있는 모든 방법(회전, 맞댈 소켓)을 모은다.
        /// 같은 구역의 조각이면 연결 소켓으로, 다른 구역의 조각이면 출입구로 붙인다 (겸용 소켓은 둘 다 된다).
        /// 중개 방은 다르다: 기본 구역 쪽 소켓(연결 소켓)은 기본 구역 조각의 같은 연결 소켓과, 구역 쪽 소켓(출입 소켓)은 자기 구역의 입구 조각의 출입 소켓과 붙는다.
        /// 조각과 소켓에 건 조건(개수, 거리, 이웃, 열리는 수, 층)을 지키는 것만 넣는다.
        /// </summary>
        void CollectFits(PlacedTile from, int fromSocket, TileSpec tile, List<Cand> into)
        {
            if (tile.chance <= 0.0) return;
            int maxCount = tile.MaxCount;
            if (maxCount > 0 && Count(tile) >= maxCount) return;
            SocketSpec target = from.spec.sockets[fromSocket];
            if (!Usable(target)) return;
            // 주 경로는 한 방향(내려가기만) 소켓을 지나지 않는다. 돌아올 길이 끊기기 쉽다
            if (growingMain && target.IsVertical && target.oneWay) return;
            bool sameZone = tile.zoneId == from.zoneId;
            bool fromRoom = IsAntechamber(from.spec), tileRoom = IsAntechamber(tile);
            int link;
            if (sameZone)
            {
                if (fromRoom != tileRoom && target.entrance)
                {
                    // 중개 방의 구역 쪽 소켓과 그 구역의 입구 조각 ("구역 입구", 특수, 겸용 소켓이 있는 조각)
                    if ((fromRoom ? tile.kind : from.spec.kind) == LayoutTileKind.Start) return;
                    if (!EntranceAllowed(tile)) return;
                    link = LinkThreshold;
                }
                else
                {
                    if (!target.IsConnect || NoGrow(target.use)) return;
                    if (growingMain && target.use == LayoutSocketUse.NotOnMainPath) return;
                    link = LinkConnect;
                }
                if (!MayNeighbor(from.spec, tile)) return;
            }
            else
            {
                // 구역끼리는 직접 이어지지 않는다. 한쪽은 기본 구역이어야 한다
                if (from.zoneId != baseZone.id && tile.zoneId != baseZone.id) return;
                if (fromRoom || tileRoom)
                {
                    // 중개 방은 기본 구역 쪽 소켓으로만 기본 구역과 이어진다. 기본 구역 쪽에서는 보통의 연결 소켓이다
                    if (fromRoom ? !target.baseSide : !target.IsConnect) return;
                    if (NoGrow(target.use)) return;
                    if (growingMain && target.use == LayoutSocketUse.NotOnMainPath) return;
                    if (tileRoom && !EntranceAllowed(tile)) return;
                    link = LinkRoomToBase;
                }
                else
                {
                    if (!target.entrance) return;
                    if (!EntranceAllowed(tile)) return;
                    link = LinkEntrance;
                }
                if (from.spec.maxEntranceLinks > 0 && EntranceLinks(from, tiles) >= from.spec.maxEntranceLinks) return;
            }
            if (!HasRoom(from, fromSocket)) return;
            int distance = from.startDistance + 1;
            if (tile.minDistance > 0 && distance < tile.minDistance) return;
            if (tile.maxDistance > 0 && distance > tile.maxDistance) return;

            ZoneSpec zone = ZoneOf(tile);
            int tx = from.socketX[fromSocket], tz = from.socketZ[fromSocket];
            int tdx = from.socketDX[fromSocket], tdz = from.socketDZ[fromSocket];
            int absLevel = from.socketLevel[fromSocket];
            bool edge = IsEdge(tile);
            // 가장자리 전용 조각은 뒤쪽 방향이 있어야 하므로 바닥·천장 소켓으로는 붙이지 않는다
            if (edge && target.IsVertical) return;
            int rotations = tile.allowRotation ? 4 : 1;
            for (int rot = 0; rot < rotations; rot++)
            {
                for (int s = 0; s < tile.sockets.Count; s++)
                {
                    SocketSpec socket = tile.sockets[s];
                    if (socket.typeId != target.typeId) continue;
                    // 바닥 소켓은 천장 소켓과, 벽 소켓은 벽 소켓과 만난다
                    if (socket.dy != -target.dy) continue;
                    if (growingMain && socket.IsVertical && socket.oneWay) continue;
                    if (link == LinkConnect)
                    {
                        if (!socket.IsConnect || socket.use == LayoutSocketUse.LoopOnly) continue;
                        // "들어오기만" 소켓은 새 조각이 붙는 자리로는 쓰인다 (주 경로는 빼고)
                        if (growingMain && OffMain(socket.use)) continue;
                    }
                    else if (link == LinkRoomToBase)
                    {
                        if (tileRoom ? !socket.baseSide : !socket.IsConnect) continue;
                        // "들어오기만" 소켓은 중개 방과 잇지 않는다 (다른 구역으로 이어지는 길은 아직 만들지 않는다)
                        if (NoGrow(socket.use)) continue;
                        // 확률이 0인 기본 구역 쪽 소켓은 열리지 않는다 (구역을 붙일 때도 쓰지 않는다)
                        if (tileRoom && socket.chance <= 0.0) continue;
                    }
                    else if (!socket.entrance) continue;
                    LayoutMath.Rotate(socket.dx, socket.dz, rot, out int rdx, out int rdz);
                    if (rdx != -tdx || rdz != -tdz) continue;
                    LayoutMath.Rotate(socket.hx, socket.hz, rot, out int rx, out int rz);
                    int originHX = tx - rx, originHZ = tz - rz;
                    // 조각은 칸에 맞춰 놓이므로, 두 소켓이 벽을 따라 같은 자리에 있을 때만 맞댈 수 있다
                    if (LayoutMath.Mod(originHX, units) != 0 || LayoutMath.Mod(originHZ, units) != 0) continue;
                    int minX = LayoutMath.FloorDiv(originHX, units) - LayoutMath.OriginOffsetX(tile, rot);
                    int minZ = LayoutMath.FloorDiv(originHZ, units) - LayoutMath.OriginOffsetZ(tile, rot);
                    int level = absLevel - socket.level;
                    if (!CanPlace(tile, minX, minZ, rot, level)) continue;
                    if (!ZoneLevelOk(tile, zone, level, from, fromSocket)) continue;
                    if (edge && !EdgeFree(tile, minX, minZ, rot, level, tdx, tdz, out _)) continue;
                    into.Add(new Cand { tile = tile, rot = rot, socket = s, fromSocket = fromSocket, minX = minX, minZ = minZ, level = level });
                }
            }
        }

        // 두 소켓을 잇는 방식. CollectFits 가 정한다
        const int LinkConnect = 0;    // 같은 구역: 연결 소켓끼리
        const int LinkThreshold = 1;  // 같은 구역: 중개 방의 구역 쪽 소켓과 그 구역 입구 조각의 출입 소켓
        const int LinkEntrance = 2;   // 기본 구역과 다른 구역: 출입 소켓끼리
        const int LinkRoomToBase = 3; // 기본 구역 조각의 연결 소켓과 중개 방의 기본 구역 쪽 소켓

        /// <summary>
        /// 조각을 이 자리, 이 층에 놓을 수 있는지. 같은 구역의 조각과는 위에서 보아 같은 칸을 차지할 수 없다 (층이 달라도).
        /// 다른 구역의 조각과는 차지하는 층이 다르면 같은 칸에 놓일 수 있다.
        /// </summary>
        bool CanPlace(TileSpec tile, int minX, int minZ, int rot, int level)
        {
            if (level < spec.levelMin || level > spec.levelMax) return false;
            int w = (rot & 1) == 0 ? tile.width : tile.depth;
            int d = (rot & 1) == 0 ? tile.depth : tile.width;
            int extent = Math.Max(4, spec.maxExtentCells);
            if (minX < -extent || minZ < -extent || minX + w - 1 > extent || minZ + d - 1 > extent) return false;
            int top = level + tile.Levels - 1;
            for (int i = 0; i < strips.Count; i++)
            {
                Strip strip = strips[i];
                if (level > strip.maxLevel || top < strip.minLevel) continue; // 가장자리는 층마다 따로 본다
                if (minX <= strip.maxX && minX + w - 1 >= strip.minX && minZ <= strip.maxZ && minZ + d - 1 >= strip.minZ) return false;
            }
            ZoneSpec zone = ZoneOf(tile);
            bool topOnly = IsTopOnly(tile, zone), bottomOnly = IsBottomOnly(tile, zone);
            for (int x = 0; x < w; x++)
            {
                for (int z = 0; z < d; z++)
                {
                    if (!occupied.TryGetValue(LayoutMath.CellKey(minX + x, minZ + z), out List<int> list)) continue;
                    for (int i = 0; i < list.Count; i++)
                        if (!CanShareCell(tile, zone, level, top, topOnly, bottomOnly, tiles[list[i]])) return false;
                }
            }
            return true;
        }

        /// <summary>새 조각이 이미 놓인 조각 other 와 같은 칸을 (다른 층에서) 함께 쓸 수 있는지.</summary>
        bool CanShareCell(TileSpec tile, ZoneSpec zone, int level, int top, bool topOnly, bool bottomOnly, PlacedTile other)
        {
            int otherTop = other.TopLevel;
            if (level <= otherTop && top >= other.level) return false; // 차지하는 층이 겹친다
            bool room = IsAntechamber(tile) || IsAntechamber(other.spec);
            // 같은 구역의 조각은 층이 달라도 위에서 보아 겹치지 않는다. 중개 방만 예외다: 자기 구역의 조각 위아래에 놓일 수 있다
            // (중개 방에서 아래로 떨어지거나 위로 올라가 구역에 들어가는 입구)
            if (other.zoneId == tile.zoneId) return room;
            ZoneSpec otherZone = zoneById[other.zoneId];
            // 겹침을 끈 구역의 것이어도 중개 방은 기본 구역의 조각 위아래에 놓일 수 있다 (구역의 문간이다)
            bool gateway = room && (other.zoneId == baseZone.id || tile.zoneId == baseZone.id);
            if (!gateway && (!zone.allowOverlap || !otherZone.allowOverlap)) return false;
            if (level > otherTop)
            {
                // 새 조각이 위에 놓인다
                if (bottomOnly || IsTopOnly(other.spec, otherZone)) return false;
                if (level == otherTop + 1 && (tile.needEmptyBelow || other.spec.needEmptyAbove)) return false;
            }
            else
            {
                if (topOnly || IsBottomOnly(other.spec, otherZone)) return false;
                if (top == other.level - 1 && (tile.needEmptyAbove || other.spec.needEmptyBelow)) return false;
            }
            return true;
        }

        /// <summary>
        /// 조각의 뒤쪽(dirX, dirZ)으로 맵 끝까지, 조각이 차지하는 층에 다른 조각이 없는지. 비어 있으면 그 띠를 돌려준다.
        /// 가장자리는 층마다 따로 본다: 다른 층에 놓인 조각은 막지 않는다.
        /// </summary>
        bool EdgeFree(TileSpec tile, int minX, int minZ, int rot, int level, int dirX, int dirZ, out Strip strip)
        {
            int w = (rot & 1) == 0 ? tile.width : tile.depth;
            int d = (rot & 1) == 0 ? tile.depth : tile.width;
            int extent = Math.Max(4, spec.maxExtentCells) + 8;
            int top = level + tile.Levels - 1;
            strip = new Strip { minX = minX, maxX = minX + w - 1, minZ = minZ, maxZ = minZ + d - 1, minLevel = level, maxLevel = top, owner = -1 };
            if (dirX > 0) { strip.minX = minX + w; strip.maxX = extent; }
            else if (dirX < 0) { strip.maxX = minX - 1; strip.minX = -extent; }
            else if (dirZ > 0) { strip.minZ = minZ + d; strip.maxZ = extent; }
            else { strip.maxZ = minZ - 1; strip.minZ = -extent; }
            for (int x = strip.minX; x <= strip.maxX; x++)
            {
                for (int z = strip.minZ; z <= strip.maxZ; z++)
                {
                    if (!occupied.TryGetValue(LayoutMath.CellKey(x, z), out List<int> list)) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        PlacedTile other = tiles[list[i]];
                        if (other.level <= top && other.TopLevel >= level) return false;
                    }
                }
            }
            return true;
        }

        PlacedTile PlaceCandidate(PlacedTile from, Cand cand, TileRole role, int pathIndex, int depth)
        {
            int edgeX = 0, edgeZ = 0;
            if (IsEdge(cand.tile))
            {
                edgeX = from.socketDX[cand.fromSocket];
                edgeZ = from.socketDZ[cand.fromSocket];
            }
            // 구역의 첫 조각이면 붙은 자리의 기본 구역 층을 적어 둔다 (구역의 층 배치를 따질 때 쓴다)
            bool firstOfZone = cand.tile.zoneId != from.zoneId && cand.tile.zoneId != baseZone.id && !zoneHostLevel.ContainsKey(cand.tile.zoneId);
            int hostLevel = firstOfZone ? WalkLevel(from, cand.fromSocket) : 0;
            PlacedTile placed = Place(cand.tile, cand.minX, cand.minZ, cand.rot, cand.level, role, pathIndex, depth, edgeX, edgeZ);
            placed.startDistance = from.startDistance + 1;
            if (firstOfZone)
            {
                zoneHostLevel[placed.zoneId] = hostLevel;
                zoneHostOwner[placed.zoneId] = placed.index;
            }
            Connect(from, cand.fromSocket, placed, cand.socket, false);
            return placed;
        }

        PlacedTile Place(TileSpec tile, int minX, int minZ, int rot, int level, TileRole role, int pathIndex, int depth, int edgeX, int edgeZ)
        {
            int count = tile.sockets.Count;
            var placed = new PlacedTile
            {
                index = tiles.Count, spec = tile, zoneId = tile.zoneId,
                cellX = minX, cellZ = minZ, level = level, rotation = rot,
                role = role, pathIndex = pathIndex, depth = depth, edgeDX = edgeX, edgeDZ = edgeZ,
                socketX = new int[count], socketZ = new int[count], socketDX = new int[count], socketDZ = new int[count],
                socketLevel = new int[count], linkTile = new int[count], linkSocket = new int[count], showsFrame = new bool[count],
            };
            int originHX = placed.OriginX * units, originHZ = placed.OriginZ * units;
            for (int s = 0; s < count; s++)
            {
                SocketSpec socket = tile.sockets[s];
                LayoutMath.Rotate(socket.hx, socket.hz, rot, out int rx, out int rz);
                LayoutMath.Rotate(socket.dx, socket.dz, rot, out int rdx, out int rdz);
                placed.socketX[s] = originHX + rx;
                placed.socketZ[s] = originHZ + rz;
                placed.socketDX[s] = rdx;
                placed.socketDZ[s] = rdz;
                placed.socketLevel[s] = level + socket.level;
                placed.linkTile[s] = -1;
                placed.linkSocket[s] = -1;
                openSockets[SocketKeyOf(placed, s)] = ((long)placed.index << 16) | (uint)s;
            }
            for (int x = 0; x < placed.Width; x++)
            {
                for (int z = 0; z < placed.Depth; z++)
                {
                    long key = LayoutMath.CellKey(minX + x, minZ + z);
                    if (!occupied.TryGetValue(key, out List<int> list)) occupied[key] = list = new List<int>(2);
                    list.Add(placed.index);
                }
            }
            placedCount[tile.id] = Count(tile) + 1;
            if (tile.kind != LayoutTileKind.ZoneEntrance && tile.kind != LayoutTileKind.Antechamber && !zoneFirstInterior.ContainsKey(tile.zoneId))
                zoneFirstInterior[tile.zoneId] = placed.index;
            if (edgeX != 0 || edgeZ != 0)
            {
                EdgeFree(tile, minX, minZ, rot, level, edgeX, edgeZ, out Strip strip);
                strip.owner = placed.index;
                strips.Add(strip);
            }
            tiles.Add(placed);
            return placed;
        }

        static long SocketKeyOf(PlacedTile tile, int s) =>
            LayoutMath.SocketKey(tile.socketX[s], tile.socketZ[s], tile.socketDX[s], tile.socketDZ[s], tile.spec.sockets[s].dy, tile.socketLevel[s]);

        void Connect(PlacedTile a, int socketA, PlacedTile b, int socketB, bool loop)
        {
            // 서로 다른 구역이 이어지면 출입구다 (겸용 소켓은 같은 구역끼리 이으면 연결, 다른 구역과 이으면 출입구로 쓰인다)
            bool entrance = a.zoneId != b.zoneId;
            int type = a.spec.sockets[socketA].typeId;
            typeLinks[type] = (typeLinks.TryGetValue(type, out int links) ? links : 0) + 1;
            a.linkTile[socketA] = b.index; a.linkSocket[socketA] = socketB;
            b.linkTile[socketB] = a.index; b.linkSocket[socketB] = socketA;
            // 문틀은 한쪽만 켠다. 출입 소켓은 기본 구역이 아닌 쪽 것을 켠다
            bool frameOnA = !entrance || a.zoneId != baseZone.id;
            a.showsFrame[socketA] = frameOnA;
            b.showsFrame[socketB] = !frameOnA;
            openSockets.Remove(SocketKeyOf(a, socketA));
            openSockets.Remove(SocketKeyOf(b, socketB));
            SocketSpec specA = a.spec.sockets[socketA], specB = b.spec.sockets[socketB];
            bool vertical = specA.IsVertical;
            connections.Add(new LayoutConnection
            {
                tileA = a.index, socketA = socketA, tileB = b.index, socketB = socketB, entrance = entrance, loop = loop,
                vertical = vertical, oneWay = vertical && (specA.oneWay || specB.oneWay),
                // 바닥 소켓을 가진 쪽이 위에 놓인 조각이다
                upperTile = !vertical ? -1 : specA.dy < 0 ? a.index : b.index,
            });
        }

        Mark Snapshot() => new Mark { tiles = tiles.Count, connections = connections.Count, strips = strips.Count, bridges = bridgeCount };

        void Rollback(Mark mark)
        {
            for (int i = connections.Count - 1; i >= mark.connections; i--)
            {
                LayoutConnection c = connections[i];
                PlacedTile a = tiles[c.tileA], b = tiles[c.tileB];
                a.linkTile[c.socketA] = -1; a.linkSocket[c.socketA] = -1; a.showsFrame[c.socketA] = false;
                b.linkTile[c.socketB] = -1; b.linkSocket[c.socketB] = -1; b.showsFrame[c.socketB] = false;
                int type = a.spec.sockets[c.socketA].typeId;
                typeLinks[type] = typeLinks[type] - 1;
                openSockets[SocketKeyOf(a, c.socketA)] = ((long)a.index << 16) | (uint)c.socketA;
                openSockets[SocketKeyOf(b, c.socketB)] = ((long)b.index << 16) | (uint)c.socketB;
            }
            connections.RemoveRange(mark.connections, connections.Count - mark.connections);
            for (int i = tiles.Count - 1; i >= mark.tiles; i--)
            {
                PlacedTile tile = tiles[i];
                for (int s = 0; s < tile.linkTile.Length; s++) openSockets.Remove(SocketKeyOf(tile, s));
                for (int x = 0; x < tile.Width; x++)
                {
                    for (int z = 0; z < tile.Depth; z++)
                    {
                        long key = LayoutMath.CellKey(tile.cellX + x, tile.cellZ + z);
                        List<int> list = occupied[key];
                        list.Remove(tile.index);
                        if (list.Count == 0) occupied.Remove(key);
                    }
                }
                placedCount[tile.spec.id] = Count(tile.spec) - 1;
            }
            if (tiles.Count > mark.tiles)
            {
                Forget(zoneHostOwner, mark.tiles, zoneHostLevel);
                Forget(zoneFirstInterior, mark.tiles, null);
            }
            tiles.RemoveRange(mark.tiles, tiles.Count - mark.tiles);
            strips.RemoveRange(mark.strips, strips.Count - mark.strips);
            bridgeCount = mark.bridges;
        }

        /// <summary>되돌린 조각(번호가 from 이상)이 정한 값을 지운다.</summary>
        void Forget(Dictionary<int, int> owners, int from, Dictionary<int, int> alongside)
        {
            scratch.Clear();
            foreach (KeyValuePair<int, int> pair in owners) if (pair.Value >= from) scratch.Add(pair.Key);
            for (int i = 0; i < scratch.Count; i++)
            {
                owners.Remove(scratch[i]);
                if (alongside != null) alongside.Remove(scratch[i]);
            }
        }
    }
}
