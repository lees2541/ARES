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

            // 1. 위에서 봤을 때 겹치지 않는다. 층과 맵 크기 한계 안에 있다. 한 번만 놓는 조각은 한 번만
            var occupied = new Dictionary<long, int>();
            var onceSeen = new HashSet<int>();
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
                if (tile.spec.oncePerDungeon && !onceSeen.Add(tile.spec.id))
                    problems.Add($"{Name(tile)}: 한 번만 놓는 조각이 두 번 놓였습니다.");
                for (int x = 0; x < tile.Width; x++)
                {
                    for (int z = 0; z < tile.Depth; z++)
                    {
                        long key = LayoutMath.CellKey(tile.cellX + x, tile.cellZ + z);
                        if (occupied.TryGetValue(key, out int other))
                            problems.Add($"{Name(tile)} 과 {Name(tiles[other])} 이 칸 ({tile.cellX + x}, {tile.cellZ + z}) 에서 겹칩니다.");
                        else occupied[key] = i;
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
                    // 소켓은 조각의 테두리에서 바깥을 봐야 한다
                    int minHX = tile.cellX * units, maxHX = (tile.cellX + tile.Width) * units, minHZ = tile.cellZ * units, maxHZ = (tile.cellZ + tile.Depth) * units;
                    bool onEdge = (rdx > 0 && tile.socketX[s] == maxHX) || (rdx < 0 && tile.socketX[s] == minHX)
                        || (rdz > 0 && tile.socketZ[s] == maxHZ) || (rdz < 0 && tile.socketZ[s] == minHZ);
                    if (!onEdge) problems.Add($"{Name(tile)}: 소켓 {s} 가 조각의 테두리에서 바깥을 보고 있지 않습니다.");
                }
            }

            // 2. 이어진 소켓은 같은 종류, 같은 자리, 같은 층에서 마주 본다. 연결 소켓은 같은 구역끼리, 출입 소켓은 기본 구역과 다른 구역 사이만
            var adjacency = new List<int>[tiles.Count];
            for (int i = 0; i < tiles.Count; i++) adjacency[i] = new List<int>();
            var entranceCount = new Dictionary<int, int>();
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
                if (a.linkTile[c.socketA] != b.index || b.linkTile[c.socketB] != a.index || a.linkSocket[c.socketA] != c.socketB || b.linkSocket[c.socketB] != c.socketA)
                    problems.Add($"{where}: 연결 기록이 어긋났습니다.");
                if (a.showsFrame[c.socketA] == b.showsFrame[c.socketB]) problems.Add($"{where}: 문틀을 켜는 쪽이 하나가 아닙니다.");
                if (sa.entrance != sb.entrance) problems.Add($"{where}: 연결 소켓과 출입 소켓이 이어졌습니다.");
                else if (!sa.entrance)
                {
                    if (a.zoneId != b.zoneId) problems.Add($"{where}: 서로 다른 구역이 연결 소켓으로 이어졌습니다.");
                }
                else
                {
                    bool aBase = baseZone != null && a.zoneId == baseZone.id, bBase = baseZone != null && b.zoneId == baseZone.id;
                    if (aBase == bBase) problems.Add($"{where}: 출입 소켓은 기본 구역과 다른 구역 사이에만 쓸 수 있습니다.");
                    else
                    {
                        int zone = aBase ? b.zoneId : a.zoneId;
                        entranceCount.TryGetValue(zone, out int n);
                        entranceCount[zone] = n + 1;
                        PlacedTile other = aBase ? b : a;
                        int otherSocket = aBase ? c.socketB : c.socketA;
                        if (!other.showsFrame[otherSocket]) problems.Add($"{where}: 출입 소켓의 문틀을 기본 구역 쪽이 켰습니다.");
                    }
                }
                adjacency[c.tileA].Add(c.tileB);
                adjacency[c.tileB].Add(c.tileA);
            }
            int linked = 0;
            for (int i = 0; i < tiles.Count; i++) linked += tiles[i].ConnectionCount;
            if (linked != result.connections.Count * 2) problems.Add("이어진 소켓의 수와 연결 기록의 수가 다릅니다.");

            // 3. 모든 조각이 시작 조각에서 닿는다
            int startIndex = -1, startCount = 0;
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i].role == TileRole.Start) { if (startIndex < 0) startIndex = i; startCount++; }
            if (startCount != 1) problems.Add($"시작 조각이 {startCount}개입니다.");
            if (startIndex >= 0)
            {
                int[] distance = Distances(adjacency, new List<int> { startIndex });
                for (int i = 0; i < tiles.Count; i++)
                    if (distance[i] < 0) problems.Add($"{Name(tiles[i])}: 시작 조각에서 닿지 않습니다.");
            }

            // 4. 가장자리 전용 조각의 뒤쪽은 맵 끝까지 비어 있다
            for (int i = 0; i < tiles.Count; i++)
            {
                PlacedTile tile = tiles[i];
                ZoneSpec zone = zoneById[tile.zoneId];
                bool edge = tile.spec.edgeOnly || (zone.type == LayoutZoneType.Special && zone.edgeOnly);
                if (!edge) continue;
                if (tile.edgeDX == 0 && tile.edgeDZ == 0) { problems.Add($"{Name(tile)}: 가장자리 전용인데 뒤쪽 방향이 없습니다."); continue; }
                bool blocked = false;
                for (int step = 1; step <= extent * 2 + 16 && !blocked; step++)
                {
                    if (tile.edgeDX != 0)
                    {
                        int x = tile.edgeDX > 0 ? tile.cellX + tile.Width - 1 + step : tile.cellX - step;
                        for (int z = 0; z < tile.Depth && !blocked; z++) blocked = occupied.ContainsKey(LayoutMath.CellKey(x, tile.cellZ + z));
                    }
                    else
                    {
                        int z = tile.edgeDZ > 0 ? tile.cellZ + tile.Depth - 1 + step : tile.cellZ - step;
                        for (int x = 0; x < tile.Width && !blocked; x++) blocked = occupied.ContainsKey(LayoutMath.CellKey(tile.cellX + x, z));
                    }
                }
                if (blocked) problems.Add($"{Name(tile)}: 가장자리 전용인데 뒤쪽에 다른 조각이 있습니다.");
            }

            // 5. 구역마다: 출입구 수, 연관 구역과의 거리
            for (int z = 0; z < spec.zones.Count; z++)
            {
                ZoneSpec zone = spec.zones[z];
                if (zone == baseZone || result.CountZone(zone.id) == 0) continue;
                entranceCount.TryGetValue(zone.id, out int entrances);
                int min = Math.Max(1, zone.minEntrances), max = Math.Max(min, zone.maxEntrances);
                if (zone.type == LayoutZoneType.Special) { min = 1; max = Math.Max(1, max); }
                if (entrances < min || entrances > max)
                    problems.Add($"구역 \"{zone.name}\": 출입구가 {entrances}곳입니다 (설정 {min}~{max}).");

                for (int r = 0; r < zone.related.Count; r++)
                {
                    if (!zoneById.TryGetValue(zone.related[r], out ZoneSpec other) || result.CountZone(other.id) == 0) continue;
                    var sources = new List<int>();
                    for (int i = 0; i < tiles.Count; i++) if (tiles[i].zoneId == zone.id) sources.Add(i);
                    int[] distance = Distances(adjacency, sources);
                    int nearest = -1;
                    for (int i = 0; i < tiles.Count; i++)
                        if (tiles[i].zoneId == other.id && distance[i] >= 0 && (nearest < 0 || distance[i] < nearest)) nearest = distance[i];
                    if (nearest < 0) continue;
                    int between = nearest - 1;
                    if (between > zone.maxTilesBetweenRelated)
                        problems.Add($"구역 \"{zone.name}\"과 연관 구역 \"{other.name}\" 사이에 조각이 {between}개입니다 (상한 {zone.maxTilesBetweenRelated}).");
                }
            }

            // 6. 막다른 통로가 남지 않았다
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i].spec.kind == LayoutTileKind.Corridor && tiles[i].role != TileRole.Start && tiles[i].ConnectionCount <= 1)
                    problems.Add($"{Name(tiles[i])}: 막다른 통로가 남았습니다.");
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
