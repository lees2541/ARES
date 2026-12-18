using System;
using System.Collections.Generic;

namespace DungeonProto.DungeonGen.Layout
{
    /// <summary>
    /// 배치가 규칙을 지키는지 결과만 보고 다시 검사한다 (생성기의 계산을 믿지 않고 처음부터 센다).
    /// 어긴 것은 <see cref="LayoutResult.problems"/> 에 더한다.
    /// </summary>
    public static class LayoutValidator
    {
        public static void Validate(DungeonSpec spec, LayoutResult result)
        {
            List<string> problems = result.problems;
            List<PlacedTile> tiles = result.tiles;
            if (tiles.Count == 0)
            {
                problems.Add("놓인 조각이 없습니다.");
                return;
            }

            var zoneById = new Dictionary<int, ZoneSpec>();
            ZoneSpec baseZone = null;
            for (int i = 0; i < spec.zones.Count; i++)
            {
                zoneById[spec.zones[i].id] = spec.zones[i];
                if (baseZone == null && spec.zones[i].type == LayoutZoneType.Base && spec.zones[i].tiles.Count > 0) baseZone = spec.zones[i];
            }
            int baseId = baseZone != null ? baseZone.id : -1;

            // 1. 조각마다: 번호, 층과 맵 크기 한계, 개수의 최대, 소켓 자리. 칸마다 어떤 조각이 놓였는지 모은다
            var cells = new Dictionary<long, List<int>>();
            var placedCount = new Dictionary<int, int>();
            int extent = Math.Max(4, spec.maxExtentCells);
            int units = Math.Max(2, spec.unitsPerCell);
            if ((units & 1) != 0) units *= 2;
            for (int i = 0; i < tiles.Count; i++)
            {
                PlacedTile tile = tiles[i];
                if (tile.index != i) problems.Add($"조각 {i}: 번호가 어긋났습니다.");
                if (tile.level < spec.levelMin || tile.level > spec.levelMax)
                    problems.Add($"{Name(tile)}: 층 {tile.level} 이 범위({spec.levelMin}~{spec.levelMax}) 밖입니다.");
                if (tile.cellX < -extent || tile.cellZ < -extent || tile.cellX + tile.Width - 1 > extent || tile.cellZ + tile.Depth - 1 > extent)
                    problems.Add($"{Name(tile)}: 맵 크기 한계 밖에 놓였습니다.");
                placedCount.TryGetValue(tile.spec.id, out int placed);
                placedCount[tile.spec.id] = placed + 1;
                int maxCount = tile.spec.MaxCount;
                if (maxCount > 0 && placed + 1 == maxCount + 1)
                    problems.Add($"{Name(tile)}: 최대 {maxCount}개까지 놓는 조각이 더 놓였습니다.");
                if (!spec.useLevelChangingEntrances && tile.zoneId != baseId
                    && (tile.spec.kind == LayoutTileKind.ZoneEntrance || tile.spec.kind == LayoutTileKind.Special || tile.spec.kind == LayoutTileKind.Antechamber)
                    && ChangesLevel(tile.spec))
                    problems.Add($"{Name(tile)}: 층을 바꾸는 구역 입구를 쓰지 않는 던전인데 놓였습니다.");
                if (!spec.useLevelChangingEntrances && tile.zoneId == baseId && tile.spec.kind == LayoutTileKind.ZoneEntrance && ChangesLevel(tile.spec))
                    problems.Add($"{Name(tile)}: 층을 바꾸는 구역 입구를 쓰지 않는 던전인데 놓였습니다.");
                if (!spec.useBaseLevelChange && tile.zoneId == baseId && tile.spec.kind == LayoutTileKind.LevelChange)
                    problems.Add($"{Name(tile)}: 기본 구역의 층 이동 조각을 쓰지 않는 던전인데 놓였습니다.");
                for (int x = 0; x < tile.Width; x++)
                {
                    for (int z = 0; z < tile.Depth; z++)
                    {
                        long key = LayoutMath.CellKey(tile.cellX + x, tile.cellZ + z);
                        if (!cells.TryGetValue(key, out List<int> list)) cells[key] = list = new List<int>(2);
                        list.Add(i);
                    }
                }

                // 소켓 자리가 조각의 자리와 맞는지 다시 계산해 본다
                for (int s = 0; s < tile.spec.sockets.Count; s++)
                {
                    SocketSpec socket = tile.spec.sockets[s];
                    LayoutMath.Rotate(socket.hx, socket.hz, tile.rotation, out int rx, out int rz);
                    LayoutMath.Rotate(socket.dx, socket.dz, tile.rotation, out int rdx, out int rdz);
                    if (tile.socketX[s] != tile.OriginX * units + rx || tile.socketZ[s] != tile.OriginZ * units + rz
                        || tile.socketDX[s] != rdx || tile.socketDZ[s] != rdz || tile.socketLevel[s] != tile.level + socket.level)
                        problems.Add($"{Name(tile)}: 소켓 {s} 의 자리 계산이 어긋났습니다.");
                    if (socket.IsVertical)
                    {
                        // 바닥·천장 소켓은 조각이 차지한 칸의 가운데, 조각이 차지한 층의 바닥이나 천장에 있다
                        bool inside = tile.socketX[s] > tile.cellX * units && tile.socketX[s] < (tile.cellX + tile.Width) * units
                            && tile.socketZ[s] > tile.cellZ * units && tile.socketZ[s] < (tile.cellZ + tile.Depth) * units
                            && LayoutMath.Mod(tile.socketX[s], units) == units / 2 && LayoutMath.Mod(tile.socketZ[s], units) == units / 2;
                        bool onPlane = socket.dy < 0 ? socket.level >= 0 && socket.level < tile.Levels : socket.level >= 1 && socket.level <= tile.Levels;
                        if (!inside || !onPlane || rdx != 0 || rdz != 0) problems.Add($"{Name(tile)}: 바닥·천장 소켓 {s} 가 칸의 가운데, 조각의 바닥이나 천장에 있지 않습니다.");
                        continue;
                    }
                    // 소켓은 조각의 테두리에서 바깥을 봐야 한다
                    int minHX = tile.cellX * units, maxHX = (tile.cellX + tile.Width) * units, minHZ = tile.cellZ * units, maxHZ = (tile.cellZ + tile.Depth) * units;
                    bool onEdge = (rdx > 0 && tile.socketX[s] == maxHX) || (rdx < 0 && tile.socketX[s] == minHX)
                        || (rdz > 0 && tile.socketZ[s] == maxHZ) || (rdz < 0 && tile.socketZ[s] == minHZ);
                    if (!onEdge) problems.Add($"{Name(tile)}: 소켓 {s} 가 조각의 테두리에서 바깥을 보고 있지 않습니다.");
                }
            }

            // 1-1. 겹침: 같은 구역의 조각은 위에서 보아 같은 칸을 차지하지 않는다 (층이 달라도).
            // 다른 구역의 조각은 차지하는 층이 다르면 같은 칸에 놓일 수 있다. 맨 위, 맨 아래, 위아래 비움 조건도 여기서 본다
            var reported = new HashSet<long>();
            foreach (KeyValuePair<long, List<int>> cell in cells)
            {
                List<int> list = cell.Value;
                for (int i = 0; i < list.Count; i++)
                {
                    for (int k = i + 1; k < list.Count; k++)
                    {
                        PlacedTile a = tiles[list[i]], b = tiles[list[k]];
                        if (!reported.Add(((long)a.index << 32) | (uint)b.index)) continue;
                        string problem = StackProblem(a, zoneById[a.zoneId], b, zoneById[b.zoneId]);
                        if (problem != null) problems.Add($"{Name(a)} 과 {Name(b)}: {problem}");
                    }
                }
            }

            // 2. 이어진 소켓은 같은 종류, 같은 자리, 같은 층에서 마주 본다.
            // 같은 구역끼리는 연결 소켓(겸용 포함)으로, 기본 구역과 다른 구역 사이는 출입 소켓(겸용 포함)으로 이어진다.
            // 중개 방은 다르다: 기본 구역 쪽 소켓(연결 소켓)으로 기본 구역 조각의 연결 소켓과, 구역 쪽 소켓(출입 소켓)으로 자기 구역 입구 조각의 출입 소켓과 이어진다
            var countedRooms = new HashSet<int>();
            var adjacency = new List<int>[tiles.Count];
            var forward = new List<int>[tiles.Count];
            var backward = new List<int>[tiles.Count];
            for (int i = 0; i < tiles.Count; i++)
            {
                adjacency[i] = new List<int>();
                forward[i] = new List<int>();
                backward[i] = new List<int>();
            }
            var entranceCount = new Dictionary<int, int>();
            var typeLinks = new Dictionary<int, int>();
            for (int i = 0; i < result.connections.Count; i++)
            {
                LayoutConnection c = result.connections[i];
                PlacedTile a = tiles[c.tileA], b = tiles[c.tileB];
                SocketSpec sa = a.spec.sockets[c.socketA], sb = b.spec.sockets[c.socketB];
                string where = $"{Name(a)} 과 {Name(b)}";
                if (sa.typeId != sb.typeId) problems.Add($"{where}: 서로 다른 소켓이 이어졌습니다.");
                if (a.socketX[c.socketA] != b.socketX[c.socketB] || a.socketZ[c.socketA] != b.socketZ[c.socketB])
                    problems.Add($"{where}: 이어진 소켓의 자리가 다릅니다.");
                if (a.socketDX[c.socketA] != -b.socketDX[c.socketB] || a.socketDZ[c.socketA] != -b.socketDZ[c.socketB])
                    problems.Add($"{where}: 이어진 소켓이 마주 보고 있지 않습니다.");
                if (a.socketLevel[c.socketA] != b.socketLevel[c.socketB]) problems.Add($"{where}: 이어진 소켓의 층이 다릅니다.");
                if (sa.dy != -sb.dy) problems.Add($"{where}: 바닥 소켓과 천장 소켓이 아닌 것끼리 위아래로 이어졌습니다.");
                if (sa.IsVertical)
                {
                    if (!spec.useVerticalSockets) problems.Add($"{where}: 바닥·천장 소켓을 쓰지 않는 던전인데 위아래로 이어졌습니다.");
                    PlacedTile upper = sa.dy < 0 ? a : b;
                    if (!c.vertical || c.upperTile != upper.index || c.oneWay != (sa.oneWay || sb.oneWay))
                        problems.Add($"{where}: 위아래 연결의 기록이 어긋났습니다.");
                    if (!c.loop && c.oneWay && OnMainPath(a) && OnMainPath(b)) problems.Add($"{where}: 한 방향 소켓이 주 경로에 쓰였습니다.");
                }
                else if (c.vertical || c.oneWay || c.upperTile >= 0) problems.Add($"{where}: 위아래 연결의 기록이 어긋났습니다.");
                if (a.linkTile[c.socketA] != b.index || b.linkTile[c.socketB] != a.index || a.linkSocket[c.socketA] != c.socketB || b.linkSocket[c.socketB] != c.socketA)
                    problems.Add($"{where}: 연결 기록이 어긋났습니다.");
                if (a.showsFrame[c.socketA] == b.showsFrame[c.socketB]) problems.Add($"{where}: 문틀을 켜는 쪽이 하나가 아닙니다.");
                typeLinks.TryGetValue(sa.typeId, out int links);
                typeLinks[sa.typeId] = links + 1;

                bool crossing = a.zoneId != b.zoneId;
                if (c.entrance != crossing) problems.Add($"{where}: 출입구인지의 기록이 어긋났습니다.");
                bool aRoom = a.spec.kind == LayoutTileKind.Antechamber, bRoom = b.spec.kind == LayoutTileKind.Antechamber;
                if (!crossing)
                {
                    // 중개 방과 그 구역의 입구 조각은 출입 소켓끼리 이어진다
                    bool threshold = aRoom != bRoom && sa.entrance && sb.entrance;
                    if (!threshold && (!sa.IsConnect || !sb.IsConnect))
                        problems.Add(sa.baseSide || sb.baseSide
                            ? $"{where}: 중개 방의 기본 구역 쪽 소켓이 같은 구역의 조각과 이어졌습니다."
                            : $"{where}: 같은 구역의 조각이 출입 소켓으로 이어졌습니다.");
                    if (threshold && (aRoom ? b : a).spec.kind == LayoutTileKind.Start) problems.Add($"{where}: 중개 방이 시작 조각과 이어졌습니다.");
                    if (!MayNeighbor(a.spec, b.spec)) problems.Add($"{where}: 연달아 놓이지 않아야 하는 조각이 이어졌습니다.");
                    if (!c.loop && (sa.use == LayoutSocketUse.LoopOnly || sb.use == LayoutSocketUse.LoopOnly))
                        problems.Add($"{where}: 고리 전용 소켓이 고리가 아닌 곳에 쓰였습니다.");
                    if (!c.loop && OnMainPath(a) && OnMainPath(b) && (sa.use == LayoutSocketUse.NotOnMainPath || sb.use == LayoutSocketUse.NotOnMainPath))
                        problems.Add($"{where}: 주 경로에 쓰지 않는 소켓이 주 경로에 쓰였습니다.");
                    if (sa.use == LayoutSocketUse.EntryOnly && sb.use == LayoutSocketUse.EntryOnly)
                        problems.Add($"{where}: 들어오기만 하는 소켓끼리 이어졌습니다.");
                    if (!c.loop && OnMainPath(a) && OnMainPath(b) && (sa.use == LayoutSocketUse.EntryOnly || sb.use == LayoutSocketUse.EntryOnly))
                        problems.Add($"{where}: 들어오기만 하는 소켓이 주 경로에 쓰였습니다.");
                }
                else
                {
                    if (aRoom || bRoom)
                    {
                        SocketSpec roomSocket = aRoom ? sa : sb, baseSocket = aRoom ? sb : sa;
                        if (!roomSocket.baseSide || !baseSocket.IsConnect)
                            problems.Add($"{where}: 중개 방은 기본 구역 쪽 소켓으로 기본 구역의 연결 소켓과 이어져야 합니다.");
                    }
                    else if (!sa.entrance || !sb.entrance) problems.Add($"{where}: 서로 다른 구역이 연결 소켓으로 이어졌습니다.");
                    bool aBase = a.zoneId == baseId, bBase = b.zoneId == baseId;
                    if (aBase == bBase) problems.Add($"{where}: 출입구는 기본 구역과 다른 구역 사이에만 낼 수 있습니다.");
                    else
                    {
                        int zone = aBase ? b.zoneId : a.zoneId;
                        // 출입구의 수: 중개 방은 기본 구역 쪽 소켓이 여럿 열려도 출입구 하나로 센다
                        if (!(aRoom || bRoom) || countedRooms.Add(aRoom ? a.index : b.index))
                        {
                            entranceCount.TryGetValue(zone, out int n);
                            entranceCount[zone] = n + 1;
                        }
                        PlacedTile other = aBase ? b : a;
                        int otherSocket = aBase ? c.socketB : c.socketA;
                        if (!other.showsFrame[otherSocket]) problems.Add($"{where}: 출입구의 문틀을 기본 구역 쪽이 켰습니다.");
                    }
                }
                adjacency[c.tileA].Add(c.tileB);
                adjacency[c.tileB].Add(c.tileA);
                // 지나갈 수 있는 방향: 한 방향 소켓은 위 조각에서 아래 조각으로만
                int lower = c.oneWay ? (c.upperTile == c.tileA ? c.tileB : c.tileA) : -1;
                if (lower != c.tileA) { forward[c.tileA].Add(c.tileB); backward[c.tileB].Add(c.tileA); }
                if (lower != c.tileB) { forward[c.tileB].Add(c.tileA); backward[c.tileA].Add(c.tileB); }
            }
            int linked = 0;
            for (int i = 0; i < tiles.Count; i++) linked += tiles[i].ConnectionCount;
            if (linked != result.connections.Count * 2) problems.Add("이어진 소켓의 수와 연결 기록의 수가 다릅니다.");

            // 소켓 유형마다 던전에서 이어진 곳의 수
            for (int i = 0; i < spec.socketTypes.Count; i++)
            {
                SocketTypeSpec type = spec.socketTypes[i];
                typeLinks.TryGetValue(type.id, out int links);
                if (type.maxLinks > 0 && links > type.maxLinks)
                    problems.Add($"소켓 \"{type.name}\": 이어진 곳이 {links}곳입니다 (최대 {type.maxLinks}).");
                if (type.minLinks > 0 && links < type.minLinks)
                    problems.Add($"소켓 \"{type.name}\": 이어진 곳이 {links}곳입니다 (최소 {type.minLinks}).");
            }

            // 3. 모든 조각이 시작 조각에서 닿는다. 시작에서의 거리도 여기서 다시 센다
            int startIndex = -1, startCount = 0;
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i].role == TileRole.Start) { if (startIndex < 0) startIndex = i; startCount++; }
            if (startCount != 1) problems.Add($"시작 조각이 {startCount}개입니다.");
            int[] fromStart = null;
            if (startIndex >= 0)
            {
                fromStart = Distances(forward, new List<int> { startIndex });
                for (int i = 0; i < tiles.Count; i++)
                {
                    if (fromStart[i] < 0) problems.Add($"{Name(tiles[i])}: 시작 조각에서 닿지 않습니다.");
                    else if (tiles[i].startDistance != fromStart[i]) problems.Add($"{Name(tiles[i])}: 시작에서의 거리 기록이 어긋났습니다.");
                }
                // 3-0. 돌아올 길: 한 방향(내려가기만) 소켓으로 들어간 곳에서 시작 조각으로 돌아올 수 있어야 한다. 구역마다 한 줄로 알린다
                int[] toStart = Distances(backward, new List<int> { startIndex });
                var stuck = new Dictionary<int, int>();
                for (int i = 0; i < tiles.Count; i++)
                {
                    if (fromStart[i] < 0 || toStart[i] >= 0) continue;
                    stuck.TryGetValue(tiles[i].zoneId, out int n);
                    stuck[tiles[i].zoneId] = n + 1;
                }
                for (int z = 0; z < spec.zones.Count; z++)
                    if (stuck.TryGetValue(spec.zones[z].id, out int n))
                        problems.Add($"구역 \"{spec.zones[z].name}\": 한 방향(내려가기만) 소켓으로 들어가면 시작 지점으로 돌아올 길이 없습니다 (조각 {n}개). 돌아올 길이 되는 출입구나 소켓을 두세요.");
            }

            // 3-1. 조각에 건 조건: 시작에서의 거리, 열리는 소켓 수, 출입구로 열리는 수, 반드시 이어져야 하는 소켓
            for (int i = 0; i < tiles.Count; i++)
            {
                PlacedTile tile = tiles[i];
                TileSpec t = tile.spec;
                if (fromStart != null && fromStart[i] >= 0)
                {
                    if (t.minDistance > 0 && fromStart[i] < t.minDistance)
                        problems.Add($"{Name(tile)}: 시작에서 {fromStart[i]}번째인데 {t.minDistance}번째부터 놓이는 조각입니다.");
                    if (t.maxDistance > 0 && fromStart[i] > t.maxDistance)
                        problems.Add($"{Name(tile)}: 시작에서 {fromStart[i]}번째인데 {t.maxDistance}번째까지만 놓이는 조각입니다.");
                }
                int open = tile.ConnectionCount;
                if (t.minOpen > 0 && open < t.minOpen) problems.Add($"{Name(tile)}: 열린 소켓이 {open}개입니다 (최소 {t.minOpen}).");
                if (t.maxOpen > 0 && open > t.maxOpen) problems.Add($"{Name(tile)}: 열린 소켓이 {open}개입니다 (최대 {t.maxOpen}).");
                int entrances = 0;
                for (int s = 0; s < tile.linkTile.Length; s++)
                {
                    if (tile.linkTile[s] >= 0 && tiles[tile.linkTile[s]].zoneId != tile.zoneId) entrances++;
                    if (tile.linkTile[s] < 0 && t.sockets[s].required) problems.Add($"{Name(tile)}: 반드시 이어져야 하는 소켓 {s} 가 막혔습니다.");
                }
                if (t.minEntranceLinks > 0 && entrances < t.minEntranceLinks)
                    problems.Add($"{Name(tile)}: 출입구로 열린 소켓이 {entrances}개입니다 (최소 {t.minEntranceLinks}).");
                if (t.maxEntranceLinks > 0 && entrances > t.maxEntranceLinks)
                    problems.Add($"{Name(tile)}: 출입구로 열린 소켓이 {entrances}개입니다 (최대 {t.maxEntranceLinks}).");
            }

            // 3-2. 조각의 최소 개수: 그 구역이 던전에 나왔을 때만 따진다
            for (int z = 0; z < spec.zones.Count; z++)
            {
                ZoneSpec zone = spec.zones[z];
                if (result.CountZone(zone.id) == 0) continue;
                for (int t = 0; t < zone.tiles.Count; t++)
                {
                    TileSpec tile = zone.tiles[t];
                    if (tile.minCount <= 0 || tile.chance <= 0.0) continue;
                    placedCount.TryGetValue(tile.id, out int placed);
                    if (placed < tile.minCount) problems.Add($"조각 \"{tile.name}\": {placed}개 놓였습니다 (최소 {tile.minCount}).");
                }
            }

            // 4. 가장자리 전용 조각의 뒤쪽은 맵 끝까지 비어 있다. 층마다 따로 본다: 조각이 차지하는 층에 놓인 것만 막는다
            for (int i = 0; i < tiles.Count; i++)
            {
                PlacedTile tile = tiles[i];
                ZoneSpec zone = zoneById[tile.zoneId];
                // 가장자리 전용 특수 구역의 중개 방은 가장자리 조건에서 뺀다 (그 뒤에 특수 조각이 놓인다)
                bool edge = tile.spec.edgeOnly || (zone.type == LayoutZoneType.Special && zone.edgeOnly && tile.spec.kind != LayoutTileKind.Antechamber);
                if (!edge) continue;
                if (tile.edgeDX == 0 && tile.edgeDZ == 0) { problems.Add($"{Name(tile)}: 가장자리 전용인데 뒤쪽 방향이 없습니다."); continue; }
                bool blocked = false;
                for (int step = 1; step <= extent * 2 + 16 && !blocked; step++)
                {
                    if (tile.edgeDX != 0)
                    {
                        int x = tile.edgeDX > 0 ? tile.cellX + tile.Width - 1 + step : tile.cellX - step;
                        for (int z = 0; z < tile.Depth && !blocked; z++) blocked = SameLevels(cells, tiles, tile, x, tile.cellZ + z);
                    }
                    else
                    {
                        int z = tile.edgeDZ > 0 ? tile.cellZ + tile.Depth - 1 + step : tile.cellZ - step;
                        for (int x = 0; x < tile.Width && !blocked; x++) blocked = SameLevels(cells, tiles, tile, tile.cellX + x, z);
                    }
                }
                if (blocked) problems.Add($"{Name(tile)}: 가장자리 전용인데 같은 층의 뒤쪽에 다른 조각이 있습니다.");
            }

            // 5. 구역마다: 출입구 수, 조각 수의 최소, 층 배치, 시작에서의 거리, 연관 구역과 떨어뜨릴 구역
            for (int z = 0; z < spec.zones.Count; z++)
            {
                ZoneSpec zone = spec.zones[z];
                int zoneCount = result.CountZone(zone.id);
                if (result.absentZones.Contains(zone.id) && zoneCount > 0)
                    problems.Add($"구역 \"{zone.name}\": 등장 풀에서 뽑히지 않았는데 조각이 놓였습니다.");
                if (zone == baseZone || zoneCount == 0) continue;
                entranceCount.TryGetValue(zone.id, out int entrances);
                int min = Math.Max(1, zone.minEntrances), max = Math.Max(min, zone.maxEntrances);
                if (zone.type == LayoutZoneType.Special) { min = 1; max = Math.Max(1, max); }
                if (entrances < min || entrances > max)
                    problems.Add($"구역 \"{zone.name}\": 출입구가 {entrances}곳입니다 (설정 {min}~{max}).");

                // 조각 수의 최소: 안쪽에 놓을 조각(통로, 방)이 있는 테마 구역만 따진다
                // 중개 방은 구역의 조각 수에 세지 않는다 (구역 앞에 놓이는 방이다)
                int counted = zoneCount;
                for (int i = 0; i < tiles.Count; i++)
                    if (tiles[i].zoneId == zone.id && tiles[i].spec.kind == LayoutTileKind.Antechamber) counted--;
                if (zone.type == LayoutZoneType.Theme && counted < zone.tileCountMin && HasInterior(zone))
                    problems.Add($"구역 \"{zone.name}\": 조각이 {counted}개입니다 (최소 {zone.tileCountMin}).");

                string levelProblem = ZoneLevelProblem(zone, tiles, baseId);
                if (levelProblem != null) problems.Add($"구역 \"{zone.name}\": {levelProblem}");

                var sources = new List<int>();
                int nearestToStart = -1;
                for (int i = 0; i < tiles.Count; i++)
                {
                    if (tiles[i].zoneId != zone.id) continue;
                    sources.Add(i);
                    if (fromStart != null && fromStart[i] >= 0 && (nearestToStart < 0 || fromStart[i] < nearestToStart)) nearestToStart = fromStart[i];
                }
                if (nearestToStart >= 0)
                {
                    if (zone.minDistance > 0 && nearestToStart < zone.minDistance)
                        problems.Add($"구역 \"{zone.name}\": 시작에서 {nearestToStart}번째에 붙었습니다 (최소 {zone.minDistance}).");
                    if (zone.maxDistance > 0 && nearestToStart > zone.maxDistance)
                        problems.Add($"구역 \"{zone.name}\": 시작에서 {nearestToStart}번째에 붙었습니다 (최대 {zone.maxDistance}).");
                }

                if (zone.related.Count == 0 && zone.apart.Count == 0) continue;
                int[] distance = Distances(adjacency, sources);
                for (int o = 0; o < spec.zones.Count; o++)
                {
                    ZoneSpec other = spec.zones[o];
                    if (other == zone || other == baseZone) continue;
                    bool related = zone.related.Contains(other.id), apart = zone.apart.Contains(other.id);
                    if (!related && !apart) continue;
                    int nearest = -1;
                    for (int i = 0; i < tiles.Count; i++)
                        if (tiles[i].zoneId == other.id && distance[i] >= 0 && (nearest < 0 || distance[i] < nearest)) nearest = distance[i];
                    if (nearest < 0) continue;
                    int between = nearest - 1;
                    if (related && between > zone.maxTilesBetweenRelated)
                        problems.Add($"구역 \"{zone.name}\"과 연관 구역 \"{other.name}\" 사이에 조각이 {between}개입니다 (상한 {zone.maxTilesBetweenRelated}).");
                    if (apart && between < zone.minTilesApart)
                        problems.Add($"구역 \"{zone.name}\"과 떨어뜨릴 구역 \"{other.name}\" 사이에 조각이 {between}개입니다 (최소 {zone.minTilesApart}).");
                }
            }

            // 5-1. 등장 풀: 풀마다 나온 구역의 수
            var pooled = new HashSet<int>();
            for (int p = 0; p < spec.pools.Count; p++)
            {
                PoolSpec pool = spec.pools[p];
                int candidates = 0, present = 0;
                for (int i = 0; i < pool.zones.Count; i++)
                {
                    if (!zoneById.TryGetValue(pool.zones[i], out ZoneSpec zone) || zone.type == LayoutZoneType.Base) continue;
                    if (!pooled.Add(zone.id) || zone.tiles.Count == 0) continue;
                    candidates++;
                    if (result.CountZone(zone.id) > 0) present++;
                }
                int min = Math.Max(0, Math.Min(pool.min, candidates)), max = Math.Max(min, Math.Min(pool.max, candidates));
                if (present < min || present > max)
                    problems.Add($"등장 풀 \"{pool.name}\": {present}곳이 나왔습니다 (설정 {min}~{max}).");
            }

            // 6. 막다른 통로가 남지 않았다
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i].spec.kind == LayoutTileKind.Corridor && tiles[i].role != TileRole.Start && tiles[i].ConnectionCount <= 1)
                    problems.Add($"{Name(tiles[i])}: 막다른 통로가 남았습니다.");
        }

        static bool OnMainPath(PlacedTile tile) => tile.role == TileRole.Start || tile.role == TileRole.MainPath;

        static bool ChangesLevel(TileSpec tile)
        {
            // 바닥·천장 소켓은 따로 본다 (던전 설정의 "바닥·천장 소켓")
            for (int s = 0; s < tile.sockets.Count; s++) if (!tile.sockets[s].IsVertical && tile.sockets[s].level != 0) return true;
            return false;
        }

        static bool HasInterior(ZoneSpec zone)
        {
            for (int t = 0; t < zone.tiles.Count; t++)
            {
                TileSpec tile = zone.tiles[t];
                if (tile.chance > 0.0 && (tile.kind == LayoutTileKind.Corridor || tile.kind == LayoutTileKind.Room)) return true;
            }
            return false;
        }

        static bool MayNeighbor(TileSpec a, TileSpec b)
        {
            if ((a.noRepeatSelf || b.noRepeatSelf) && a.id == b.id) return false;
            if (a.noRepeatTag || b.noRepeatTag)
            {
                for (int i = 0; i < a.tags.Count; i++)
                    for (int k = 0; k < b.tags.Count; k++)
                        if (string.Equals(a.tags[i], b.tags[k], StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        /// <summary>칸 (x, z)에 tile 과 같은 층을 차지하는 다른 조각이 있는지.</summary>
        static bool SameLevels(Dictionary<long, List<int>> cells, List<PlacedTile> tiles, PlacedTile tile, int x, int z)
        {
            if (!cells.TryGetValue(LayoutMath.CellKey(x, z), out List<int> list)) return false;
            for (int i = 0; i < list.Count; i++)
            {
                PlacedTile other = tiles[list[i]];
                if (other.index != tile.index && other.level <= tile.TopLevel && other.TopLevel >= tile.level) return true;
            }
            return false;
        }

        /// <summary>위에서 보아 같은 칸을 차지한 두 조각이 규칙을 어겼으면 그 까닭을, 괜찮으면 null 을 돌려준다.</summary>
        static string StackProblem(PlacedTile a, ZoneSpec zoneA, PlacedTile b, ZoneSpec zoneB)
        {
            if (a.level <= b.TopLevel && a.TopLevel >= b.level) return "같은 층에서 겹칩니다.";
            bool room = a.spec.kind == LayoutTileKind.Antechamber || b.spec.kind == LayoutTileKind.Antechamber;
            // 같은 구역의 조각은 층이 달라도 겹치지 않는다. 중개 방만 예외다 (자기 구역의 조각 위아래에 놓일 수 있다)
            if (a.zoneId == b.zoneId) return room ? null : "같은 구역의 조각이 위에서 보아 겹칩니다.";
            // 겹침을 끈 구역의 것이어도 중개 방은 기본 구역의 조각 위아래에 놓일 수 있다
            bool gateway = room && (zoneA.type == LayoutZoneType.Base || zoneB.type == LayoutZoneType.Base);
            if (!gateway && (!zoneA.allowOverlap || !zoneB.allowOverlap)) return "다른 구역과 겹치지 않는 구역인데 위아래로 놓였습니다.";
            PlacedTile upper = a.level > b.level ? a : b, lower = upper == a ? b : a;
            ZoneSpec upperZone = upper == a ? zoneA : zoneB, lowerZone = upper == a ? zoneB : zoneA;
            if (lower.spec.levelRule == LayoutLevelRule.TopOnly || lowerZone.levelPlacement == LayoutZoneLevels.Top) return "맨 위에 놓여야 하는 조각의 위에 다른 조각이 있습니다.";
            if (upper.spec.levelRule == LayoutLevelRule.BottomOnly || upperZone.levelPlacement == LayoutZoneLevels.Bottom) return "맨 아래에 놓여야 하는 조각의 아래에 다른 조각이 있습니다.";
            if (upper.level == lower.TopLevel + 1)
            {
                if (lower.spec.needEmptyAbove) return "바로 위가 비어야 하는 조각의 위에 다른 조각이 있습니다.";
                if (upper.spec.needEmptyBelow) return "바로 아래가 비어야 하는 조각의 아래에 다른 조각이 있습니다.";
            }
            return null;
        }

        /// <summary>
        /// 구역의 층 배치(기본 구역과 같은 층, 위, 아래)와 구역 안의 층 변화를 본다.
        /// 기준은 구역이 붙은 자리의 기본 구역 층이다. 출입구가 여럿이면 그 가운데 하나를 기준으로 조건이 맞으면 된다.
        /// "구역 입구" 조각은 위, 아래 조건과 층 변화 조건에서 뺀다 (층을 바꾸는 자리이기 때문이다).
        /// </summary>
        static string ZoneLevelProblem(ZoneSpec zone, List<PlacedTile> tiles, int baseId)
        {
            if (!zone.allowLevelChange)
            {
                int level = int.MinValue;
                for (int i = 0; i < tiles.Count; i++)
                {
                    PlacedTile tile = tiles[i];
                    if (tile.zoneId != zone.id || tile.spec.kind == LayoutTileKind.ZoneEntrance || tile.spec.kind == LayoutTileKind.Antechamber) continue;
                    if (level == int.MinValue) level = tile.level;
                    else if (tile.level != level) return "층이 바뀌지 않는 구역인데 조각이 여러 층에 놓였습니다.";
                }
            }
            LayoutZoneLevels rule = zone.levelPlacement;
            if (rule != LayoutZoneLevels.SameAsBase && rule != LayoutZoneLevels.AboveBase && rule != LayoutZoneLevels.BelowBase) return null;

            bool anyHost = false;
            for (int i = 0; i < tiles.Count; i++)
            {
                PlacedTile host = tiles[i];
                if (host.zoneId != baseId) continue;
                for (int s = 0; s < host.linkTile.Length; s++)
                {
                    if (host.linkTile[s] < 0 || tiles[host.linkTile[s]].zoneId != zone.id) continue;
                    anyHost = true;
                    int hostLevel = host.socketLevel[s] - (host.spec.sockets[s].dy > 0 ? 1 : 0);
                    if (host.spec.kind == LayoutTileKind.ZoneEntrance)
                    {
                        for (int k = 0; k < host.linkTile.Length; k++)
                            if (host.linkTile[k] >= 0 && tiles[host.linkTile[k]].zoneId == baseId)
                            {
                                hostLevel = host.socketLevel[k] - (host.spec.sockets[k].dy > 0 ? 1 : 0);
                                break;
                            }
                    }
                    bool ok = true;
                    for (int t = 0; t < tiles.Count && ok; t++)
                    {
                        PlacedTile tile = tiles[t];
                        if (tile.zoneId != zone.id) continue;
                        bool entry = tile.spec.kind == LayoutTileKind.ZoneEntrance || tile.spec.kind == LayoutTileKind.Antechamber;
                        if (rule == LayoutZoneLevels.SameAsBase) ok = tile.level == hostLevel;
                        else if (rule == LayoutZoneLevels.AboveBase) ok = entry || tile.level > hostLevel;
                        else ok = entry || tile.level < hostLevel;
                    }
                    if (ok) return null;
                }
            }
            if (!anyHost) return null;
            return rule == LayoutZoneLevels.SameAsBase ? "기본 구역과 같은 층에 놓여야 하는데 다른 층에 놓인 조각이 있습니다."
                : rule == LayoutZoneLevels.AboveBase ? "기본 구역보다 위에 놓여야 하는데 그렇지 않은 조각이 있습니다."
                : "기본 구역보다 아래에 놓여야 하는데 그렇지 않은 조각이 있습니다.";
        }

        static int[] Distances(List<int>[] adjacency, List<int> sources)
        {
            var distance = new int[adjacency.Length];
            for (int i = 0; i < distance.Length; i++) distance[i] = -1;
            var queue = new List<int>(sources);
            for (int i = 0; i < sources.Count; i++) distance[sources[i]] = 0;
            for (int head = 0; head < queue.Count; head++)
            {
                int at = queue[head];
                List<int> next = adjacency[at];
                for (int n = 0; n < next.Count; n++)
                {
                    if (distance[next[n]] >= 0) continue;
                    distance[next[n]] = distance[at] + 1;
                    queue.Add(next[n]);
                }
            }
            return distance;
        }

        static string Name(PlacedTile tile) => $"{tile.spec.name}#{tile.index}";
    }
}
