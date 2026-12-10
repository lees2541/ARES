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

        struct Strip { public int minX, maxX, minZ, maxZ, owner; }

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
        readonly Dictionary<long, int> occupied = new Dictionary<long, int>();
        readonly Dictionary<long, long> openSockets = new Dictionary<long, long>();
        readonly List<Strip> strips = new List<Strip>();
        readonly HashSet<int> usedOnce = new HashSet<int>();
        readonly List<string> problems = new List<string>();
        readonly List<string> notes = new List<string>();
        readonly Dictionary<int, BridgeTile> bridgeTiles = new Dictionary<int, BridgeTile>();
        readonly int[] frontX = new int[2], frontZ = new int[2];

        LayoutRandom rng;
        bool fatal;
        int bridgeCount;
        int budget;

        ZoneSpec baseZone;
        readonly List<TileSpec> baseMain = new List<TileSpec>();
        readonly List<TileSpec> baseDead = new List<TileSpec>();
        readonly List<TileSpec> baseEntrances = new List<TileSpec>();

        LayoutGenerator(DungeonSpec spec)
        {
            this.spec = spec;
            for (int i = 0; i < spec.zones.Count; i++) zoneById[spec.zones[i].id] = spec.zones[i];
        }

        bool UseLevels => spec.levelMax > spec.levelMin;

        /// <summary>칸 한 변의 눈금 수. 소켓의 자리는 이 눈금으로 적혀 있다.</summary>
        int units;

        ZoneSpec ZoneOf(TileSpec tile) => zoneById[tile.zoneId];

        bool IsEdge(TileSpec tile)
        {
            if (tile.edgeOnly) return true;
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
                startWeights.Add(Math.Max(0.01, t.mainWeight));
            }
            TileSpec startSpec = rng.WeightedOrder(startTiles, startWeights)[0];
            int startRot = startSpec.allowRotation ? rng.Next(4) : 0;
            PlacedTile start = Place(startSpec, 0, 0, startRot, ClampLevel(0), TileRole.Start, -1, -1, 0, 0);

            // 구역을 나눈다: 주 경로의 목표가 될 구역과, 경로 옆에 붙일 구역
            var goalZones = new List<ZoneSpec>();
            var attachZones = new List<ZoneSpec>();
            for (int i = 0; i < spec.zones.Count; i++)
            {
                ZoneSpec zone = spec.zones[i];
                if (zone == baseZone) continue;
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
                    ok = ExtendPath(p, pathDirX[p], pathDirZ[p], start, 0, length, goal);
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

            // 7. 다듬기: 막다른 통로를 잘라 낸다
            Prune();

            Finish(result);
            return result;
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
                    case LayoutTileKind.LevelChange: if (UseLevels) baseMain.Add(t); break;
                    case LayoutTileKind.DeadEnd: baseDead.Add(t); break;
                    case LayoutTileKind.ZoneEntrance: baseEntrances.Add(t); break;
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
                if (t.oncePerDungeon || t.edgeOnly) continue;
                for (int s = 0; s < t.sockets.Count; s++)
                {
                    SocketSpec first = t.sockets[s];
                    if (first.entrance || first.level != 0 || !AtCellCenter(first.hx, first.hz, first.dx)) continue;
                    var bridge = new BridgeTile { tile = t, typeId = first.typeId };
                    bool all = true;
                    for (int d = 0; d < 4 && all; d++)
                    {
                        bridge.socketByDir[d] = -1;
                        for (int k = 0; k < t.sockets.Count; k++)
                        {
                            SocketSpec c = t.sockets[k];
                            if (c.entrance || c.level != 0 || c.typeId != first.typeId || !AtCellCenter(c.hx, c.hz, c.dx)) continue;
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

        void ChoosePathDirections(PlacedTile start, int pathCount, List<int> outX, List<int> outZ)
        {
            var have = new List<int>();
            for (int d = 0; d < 4; d++)
            {
                for (int s = 0; s < start.spec.sockets.Count; s++)
                {
                    if (start.spec.sockets[s].entrance) continue;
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

        /// <summary>기본 구역의 "구역 입구" 조각을 놓고 그 출입 소켓에 목표 조각을 붙인다. 목표의 뒤쪽은 맵 끝까지 비어 있어야 한다.</summary>
        bool PlaceGoal(PlacedTile last, ZoneSpec goal, int filter, int filterX, int filterZ, int prefX, int prefZ, int pathIndex, int depth)
        {
            if (baseEntrances.Count == 0) return false;
            List<Cand> cands = BuildCandidates(last, baseEntrances, true, prefX, prefZ, spec.straightness, filter, filterX, filterZ, 8);
            var fits = new List<Cand>();
            for (int i = 0; i < cands.Count; i++)
            {
                Mark mark = Snapshot();
                PlacedTile entrance = PlaceCandidate(last, cands[i], TileRole.BaseEntrance, pathIndex, depth);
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
                        for (int t = 0; t < goal.tiles.Count; t++) CollectFits(entrance, s, goal.tiles[t], fits);
                        if (fits.Count == 0) continue;
                        PlaceCandidate(entrance, fits[rng.Next(fits.Count)], TileRole.Goal, pathIndex, depth + 1);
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
                problems.Add($"기본 구역 \"{baseZone.name}\"에 \"구역 입구\" 조각이 없어 다른 구역을 붙이지 못했습니다.");
                return;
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
                        ZoneSpec zone = perPath[p][g][m];
                        int depth = Math.Max(0, Math.Min(Math.Max(0, length - 1), center + m));
                        if (!AttachZone(zone, p, depth, true, start) && !AttachZone(zone, p, depth, false, start))
                            problems.Add($"구역 \"{zone.name}\": 붙일 자리를 찾지 못했습니다.");
                    }
                }
            }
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

            int tries = 0;
            for (int h = 0; h < hosts.Count; h++)
            {
                List<Cand> cands = BuildCandidates(hosts[h], baseEntrances, false, 0, 0, 0.5, FilterAny, 0, 0, 4);
                for (int c = 0; c < cands.Count; c++)
                {
                    Mark mark = Snapshot();
                    PlacedTile entrance = PlaceCandidate(hosts[h], cands[c], TileRole.BaseEntrance, hosts[h].pathIndex, hosts[h].depth);
                    for (int s = 0; s < entrance.spec.sockets.Count; s++)
                    {
                        if (!entrance.spec.sockets[s].entrance || entrance.linkTile[s] >= 0) continue;
                        if (GrowZone(zone, entrance, s, strict)) return true;
                    }
                    Rollback(mark);
                    if (++tries >= 30) return false;
                }
            }
            return false;
        }

        /// <summary>기본 구역 쪽 구역 입구의 출입 소켓에서 구역을 키운다.</summary>
        bool GrowZone(ZoneSpec zone, PlacedTile baseEntrance, int entranceSocket, bool strict)
        {
            var fits = new List<Cand>();
            if (zone.type == LayoutZoneType.Special)
            {
                for (int t = 0; t < zone.tiles.Count; t++) CollectFits(baseEntrance, entranceSocket, zone.tiles[t], fits);
                if (fits.Count == 0) return false;
                PlaceCandidate(baseEntrance, fits[rng.Next(fits.Count)], TileRole.Special, baseEntrance.pathIndex, baseEntrance.depth);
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
                    case LayoutTileKind.ZoneEntrance: entries.Add(tile); break;
                    case LayoutTileKind.Corridor:
                    case LayoutTileKind.Room: interior.Add(tile); break;
                    case LayoutTileKind.LevelChange: if (UseLevels) interior.Add(tile); break;
                    case LayoutTileKind.DeadEnd: dead.Add(tile); break;
                }
            }
            for (int t = 0; t < entries.Count; t++) CollectFits(baseEntrance, entranceSocket, entries[t], fits);
            if (fits.Count == 0) return false;
            rng.Shuffle(fits);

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
                    if (!AddExtraEntrance(zone, zoneTiles, entries)) break;
                return true;
            }
            return false;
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

        bool LinkToBase(PlacedTile tile)
        {
            for (int s = 0; s < tile.spec.sockets.Count; s++)
            {
                if (tile.spec.sockets[s].entrance || tile.linkTile[s] >= 0) continue;
                if (FindFacing(tile, s, out PlacedTile other, out int otherSocket) && other.zoneId == tile.zoneId)
                {
                    Connect(tile, s, other, otherSocket, true);
                    return true;
                }
            }
            for (int s = 0; s < tile.spec.sockets.Count; s++)
            {
                if (tile.spec.sockets[s].entrance || tile.linkTile[s] >= 0) continue;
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
                if (tiles[i].role == TileRole.MainPath || tiles[i].role == TileRole.Start) sources.Add(tiles[i]);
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
                    if (tile.linkTile[s] >= 0 || tile.spec.sockets[s].entrance) continue;
                    if (!FindFacing(tile, s, out PlacedTile other, out int otherSocket)) continue;
                    if (other.index < tile.index || other.zoneId != tile.zoneId) continue;
                    ZoneSpec zone = zoneById[tile.zoneId];
                    double chance = zone == baseZone ? spec.loopChance : zone.loopChance;
                    if (rng.Chance(chance)) Connect(tile, s, other, otherSocket, true);
                }
            }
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
                        if (tile.linkTile[s] >= 0 || socket.entrance || socket.typeId != bridge.typeId) continue;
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
                    if (tile.linkTile[s] >= 0 || !rng.Chance(chance)) continue;
                    if (TryBridge(tile, s, spec.maxBridgeCells, true)) made++;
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
            if (fromSocket.entrance || fromSocket.typeId != bridge.typeId || maxCells <= 0) return false;
            int level = from.socketLevel[socket];
            if (level < spec.levelMin || level > spec.levelMax) return false;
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
                    if (target.index == from.index || target.zoneId != from.zoneId || ts.entrance || ts.typeId != bridge.typeId) continue;
                    if (farOnly && IsNear(from, target)) continue;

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

        bool FindFacing(PlacedTile tile, int socket, out PlacedTile other, out int otherSocket)
        {
            other = null; otherSocket = -1;
            long key = LayoutMath.SocketKey(tile.socketX[socket], tile.socketZ[socket], -tile.socketDX[socket], -tile.socketDZ[socket], tile.socketLevel[socket]);
            if (!openSockets.TryGetValue(key, out long packed)) return false;
            other = tiles[(int)(packed >> 16)];
            otherSocket = (int)(packed & 0xFFFF);
            SocketSpec a = tile.spec.sockets[socket], b = other.spec.sockets[otherSocket];
            return other.index != tile.index && a.typeId == b.typeId && a.entrance == b.entrance;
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
                if (from.linkTile[s] >= 0 || from.spec.sockets[s].entrance) continue;
                int dx = from.socketDX[s], dz = from.socketDZ[s];
                if (filter == FilterNot && dx == filterX && dz == filterZ) continue;
                if (filter == FilterOnly && (dx != filterX || dz != filterZ)) continue;
                bool preferred = (prefX != 0 || prefZ != 0) && dx == prefX && dz == prefZ;
                sockets.Add(s);
                socketWeights.Add(preferred ? 0.15 + 2.0 * straightness : 0.15 + (1.0 - straightness));
            }
            if (sockets.Count == 0) return result;
            List<int> socketOrder = rng.WeightedOrder(sockets, socketWeights);

            var weights = new List<double>(pool.Count);
            for (int i = 0; i < pool.Count; i++) weights.Add(mainWeights ? pool[i].mainWeight : pool[i].branchWeight);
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

        /// <summary>from 의 소켓 하나에 조각 하나를 붙일 수 있는 모든 방법(회전, 맞댈 소켓)을 모은다.</summary>
        void CollectFits(PlacedTile from, int fromSocket, TileSpec tile, List<Cand> into)
        {
            if (tile.oncePerDungeon && usedOnce.Contains(tile.id)) return;
            SocketSpec target = from.spec.sockets[fromSocket];
            int tx = from.socketX[fromSocket], tz = from.socketZ[fromSocket];
            int tdx = from.socketDX[fromSocket], tdz = from.socketDZ[fromSocket];
            int absLevel = from.socketLevel[fromSocket];
            bool edge = IsEdge(tile);
            int rotations = tile.allowRotation ? 4 : 1;
            for (int rot = 0; rot < rotations; rot++)
            {
                for (int s = 0; s < tile.sockets.Count; s++)
                {
                    SocketSpec socket = tile.sockets[s];
                    if (socket.typeId != target.typeId || socket.entrance != target.entrance) continue;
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
                    if (edge && !EdgeFree(tile, minX, minZ, rot, tdx, tdz, out _)) continue;
                    into.Add(new Cand { tile = tile, rot = rot, socket = s, fromSocket = fromSocket, minX = minX, minZ = minZ, level = level });
                }
            }
        }

        bool CanPlace(TileSpec tile, int minX, int minZ, int rot, int level)
        {
            if (level < spec.levelMin || level > spec.levelMax) return false;
            int w = (rot & 1) == 0 ? tile.width : tile.depth;
            int d = (rot & 1) == 0 ? tile.depth : tile.width;
            int extent = Math.Max(4, spec.maxExtentCells);
            if (minX < -extent || minZ < -extent || minX + w - 1 > extent || minZ + d - 1 > extent) return false;
            for (int i = 0; i < strips.Count; i++)
            {
                Strip strip = strips[i];
                if (minX <= strip.maxX && minX + w - 1 >= strip.minX && minZ <= strip.maxZ && minZ + d - 1 >= strip.minZ) return false;
            }
            for (int x = 0; x < w; x++)
                for (int z = 0; z < d; z++)
                    if (occupied.ContainsKey(LayoutMath.CellKey(minX + x, minZ + z))) return false;
            return true;
        }

        /// <summary>조각의 뒤쪽(dirX, dirZ)으로 맵 끝까지 다른 조각이 없는지. 비어 있으면 그 띠를 돌려준다.</summary>
        bool EdgeFree(TileSpec tile, int minX, int minZ, int rot, int dirX, int dirZ, out Strip strip)
        {
            int w = (rot & 1) == 0 ? tile.width : tile.depth;
            int d = (rot & 1) == 0 ? tile.depth : tile.width;
            int extent = Math.Max(4, spec.maxExtentCells) + 8;
            strip = new Strip { minX = minX, maxX = minX + w - 1, minZ = minZ, maxZ = minZ + d - 1, owner = -1 };
            if (dirX > 0) { strip.minX = minX + w; strip.maxX = extent; }
            else if (dirX < 0) { strip.maxX = minX - 1; strip.minX = -extent; }
            else if (dirZ > 0) { strip.minZ = minZ + d; strip.maxZ = extent; }
            else { strip.maxZ = minZ - 1; strip.minZ = -extent; }
            for (int x = strip.minX; x <= strip.maxX; x++)
                for (int z = strip.minZ; z <= strip.maxZ; z++)
                    if (occupied.ContainsKey(LayoutMath.CellKey(x, z))) return false;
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
            PlacedTile placed = Place(cand.tile, cand.minX, cand.minZ, cand.rot, cand.level, role, pathIndex, depth, edgeX, edgeZ);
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
                for (int z = 0; z < placed.Depth; z++)
                    occupied[LayoutMath.CellKey(minX + x, minZ + z)] = placed.index;
            if (tile.oncePerDungeon) usedOnce.Add(tile.id);
            if (edgeX != 0 || edgeZ != 0)
            {
                EdgeFree(tile, minX, minZ, rot, edgeX, edgeZ, out Strip strip);
                strip.owner = placed.index;
                strips.Add(strip);
            }
            tiles.Add(placed);
            return placed;
        }

        static long SocketKeyOf(PlacedTile tile, int s) =>
            LayoutMath.SocketKey(tile.socketX[s], tile.socketZ[s], tile.socketDX[s], tile.socketDZ[s], tile.socketLevel[s]);

        void Connect(PlacedTile a, int socketA, PlacedTile b, int socketB, bool loop)
        {
            bool entrance = a.spec.sockets[socketA].entrance;
            a.linkTile[socketA] = b.index; a.linkSocket[socketA] = socketB;
            b.linkTile[socketB] = a.index; b.linkSocket[socketB] = socketA;
            // 문틀은 한쪽만 켠다. 출입 소켓은 기본 구역이 아닌 쪽 것을 켠다
            bool frameOnA = !entrance || a.zoneId != baseZone.id;
            a.showsFrame[socketA] = frameOnA;
            b.showsFrame[socketB] = !frameOnA;
            openSockets.Remove(SocketKeyOf(a, socketA));
            openSockets.Remove(SocketKeyOf(b, socketB));
            connections.Add(new LayoutConnection { tileA = a.index, socketA = socketA, tileB = b.index, socketB = socketB, entrance = entrance, loop = loop });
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
                openSockets[SocketKeyOf(a, c.socketA)] = ((long)a.index << 16) | (uint)c.socketA;
                openSockets[SocketKeyOf(b, c.socketB)] = ((long)b.index << 16) | (uint)c.socketB;
            }
            connections.RemoveRange(mark.connections, connections.Count - mark.connections);
            for (int i = tiles.Count - 1; i >= mark.tiles; i--)
            {
                PlacedTile tile = tiles[i];
                for (int s = 0; s < tile.linkTile.Length; s++) openSockets.Remove(SocketKeyOf(tile, s));
                for (int x = 0; x < tile.Width; x++)
                    for (int z = 0; z < tile.Depth; z++)
                        occupied.Remove(LayoutMath.CellKey(tile.cellX + x, tile.cellZ + z));
                if (tile.spec.oncePerDungeon) usedOnce.Remove(tile.spec.id);
            }
            tiles.RemoveRange(mark.tiles, tiles.Count - mark.tiles);
            strips.RemoveRange(mark.strips, strips.Count - mark.strips);
            bridgeCount = mark.bridges;
        }
    }
}
