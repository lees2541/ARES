using System.Collections.Generic;
using DungeonProto.DungeonGen.Layout;
using UnityEngine;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 에셋(던전 설정, 구역 설정, 조각 프리팹)을 읽어 배치 계산에 넣을 값(<see cref="DungeonSpec"/>)으로 바꾼다.
    /// 배치 결과의 조각 번호에서 실제 프리팹을 찾는 표도 가지고 있다.
    /// </summary>
    public sealed class DungeonLayoutSource
    {
        public readonly DungeonSpec spec = new DungeonSpec();
        public DungeonGenSettings settings;
        /// <summary>구역 번호(ZoneSpec.id) 순서의 구역 설정.</summary>
        public readonly List<ZoneDefinition> zones = new List<ZoneDefinition>();
        /// <summary>조각 번호(TileSpec.id) 순서의 조각 프리팹.</summary>
        public readonly List<DungeonTile> tilePrefabs = new List<DungeonTile>();
        /// <summary>읽으면서 알게 된 것 (규격에 맞지 않아 뺀 소켓 등).</summary>
        public readonly List<string> notes = new List<string>();

        public float CellSize => settings != null ? settings.cellSize : 8f;
        public float LevelHeight => settings != null ? settings.levelHeight : 4f;
        /// <summary>칸 한 변의 눈금 수. 소켓의 자리를 이 눈금으로 읽는다.</summary>
        public int UnitsPerCell => settings != null ? settings.UnitsPerCell : 2;

        public static DungeonLayoutSource Build(DungeonDefinition dungeon, DungeonGenSettings settings)
        {
            var source = new DungeonLayoutSource { settings = settings };
            DungeonSpec spec = source.spec;
            spec.name = dungeon.Label;
            spec.mainPathCount = Mathf.Max(1, dungeon.mainPathCount);
            spec.mainPathLengthMin = Mathf.Max(1, dungeon.mainPathLengthMin);
            spec.mainPathLengthMax = Mathf.Max(spec.mainPathLengthMin, dungeon.mainPathLengthMax);
            spec.levelMin = Mathf.Min(dungeon.levelMin, dungeon.levelMax);
            spec.levelMax = Mathf.Max(dungeon.levelMin, dungeon.levelMax);
            spec.branchCountMin = Mathf.Max(0, dungeon.branchCountMin);
            spec.branchCountMax = Mathf.Max(spec.branchCountMin, dungeon.branchCountMax);
            spec.branchDepthMin = Mathf.Max(1, dungeon.branchDepthMin);
            spec.branchDepthMax = Mathf.Max(spec.branchDepthMin, dungeon.branchDepthMax);
            spec.straightness = Mathf.Clamp01(dungeon.straightness);
            spec.loopChance = Mathf.Clamp01(dungeon.loopChance);
            spec.useBridges = dungeon.useBridges;
            spec.maxBridgeCells = Mathf.Max(0, dungeon.maxBridgeCells);
            spec.entryLinkChance = Mathf.Clamp01(dungeon.entryLinkChance);
            spec.entryLinkCells = Mathf.Max(0, dungeon.entryLinkCells);
            spec.maxExtentCells = Mathf.Max(4, dungeon.maxExtentCells);
            spec.maxAttempts = Mathf.Max(1, dungeon.maxAttempts);
            spec.useBaseLevelChange = dungeon.useBaseLevelChange;
            spec.useLevelChangingEntrances = dungeon.useLevelChangingEntrances;
            spec.useVerticalSockets = dungeon.useVerticalSockets;

            // 조각에 적힌 규격을 쓴다 (넘겨받은 것이 없을 때)
            for (int z = 0; z < dungeon.zones.Count && source.settings == null; z++)
            {
                ZoneDefinition zone = dungeon.zones[z];
                if (zone == null) continue;
                for (int t = 0; t < zone.tiles.Count && source.settings == null; t++)
                    if (zone.tiles[t] != null && zone.tiles[t].tile != null) source.settings = zone.tiles[t].tile.settings;
            }

            spec.unitsPerCell = source.UnitsPerCell;

            var socketTypes = new List<SocketType>();
            int oldFormatTotal = 0;
            var oldFormatZones = new List<string>();
            for (int z = 0; z < dungeon.zones.Count; z++)
            {
                ZoneDefinition zone = dungeon.zones[z];
                if (zone == null) continue;
                var zoneSpec = new ZoneSpec
                {
                    id = source.zones.Count,
                    name = zone.Label,
                    type = (LayoutZoneType)(int)zone.zoneType,
                    edgeOnly = zone.edgeOnly,
                    minEntrances = Mathf.Max(1, zone.minEntrances),
                    maxEntrances = Mathf.Max(Mathf.Max(1, zone.minEntrances), zone.maxEntrances),
                    maxTilesBetweenRelated = Mathf.Max(0, zone.maxTilesBetweenRelated),
                    tileCountMin = Mathf.Max(1, zone.tileCountMin),
                    tileCountMax = Mathf.Max(Mathf.Max(1, zone.tileCountMin), zone.tileCountMax),
                    branchCountMin = Mathf.Max(0, zone.branchCountMin),
                    branchCountMax = Mathf.Max(Mathf.Max(0, zone.branchCountMin), zone.branchCountMax),
                    branchDepthMin = Mathf.Max(1, zone.branchDepthMin),
                    branchDepthMax = Mathf.Max(Mathf.Max(1, zone.branchDepthMin), zone.branchDepthMax),
                    straightness = Mathf.Clamp01(zone.straightness),
                    loopChance = Mathf.Clamp01(zone.loopChance),
                    appearChance = Mathf.Max(0f, zone.appearChance),
                    levelPlacement = (LayoutZoneLevels)(int)zone.levelPlacement,
                    allowOverlap = zone.allowOverlap,
                    allowLevelChange = zone.allowLevelChange,
                    minDistance = Mathf.Max(0, zone.minDistanceFromStart),
                    maxDistance = Mathf.Max(0, zone.maxDistanceFromStart),
                    attachOrder = Mathf.Max(0, zone.attachOrder),
                    minTilesApart = Mathf.Max(0, zone.minTilesApart),
                };
                source.zones.Add(zone);
                spec.zones.Add(zoneSpec);
                int oldFormat = 0;

                for (int t = 0; t < zone.tiles.Count; t++)
                {
                    ZoneTileEntry entry = zone.tiles[t];
                    if (entry == null || entry.tile == null) continue;
                    DungeonTile tile = entry.tile;
                    var tileSpec = new TileSpec
                    {
                        id = source.tilePrefabs.Count,
                        name = tile.name,
                        zoneId = zoneSpec.id,
                        kind = (LayoutTileKind)(int)tile.kind,
                        width = Mathf.Max(1, tile.footprint.x),
                        depth = Mathf.Max(1, tile.footprint.y),
                        allowRotation = tile.allowRotation,
                        oncePerDungeon = tile.OncePerDungeon,
                        edgeOnly = tile.edgeOnly,
                        mainWeight = Mathf.Max(0f, entry.mainWeight),
                        branchWeight = Mathf.Max(0f, entry.branchWeight),
                        levels = Mathf.Max(1, tile.levels),
                        chance = Mathf.Max(0f, tile.chance),
                        minCount = Mathf.Max(0, tile.minCount),
                        maxCount = Mathf.Max(0, tile.maxCount),
                        levelRule = (LayoutLevelRule)(int)tile.levelRule,
                        needEmptyAbove = tile.needEmptyAbove,
                        needEmptyBelow = tile.needEmptyBelow,
                        minDistance = Mathf.Max(0, tile.minDistanceFromStart),
                        maxDistance = Mathf.Max(0, tile.maxDistanceFromStart),
                        noRepeatSelf = tile.noRepeatSelf,
                        noRepeatTag = tile.noRepeatTag,
                        repeatSelfWeight = Mathf.Max(0f, tile.repeatSelfWeight),
                        repeatTagWeight = Mathf.Max(0f, tile.repeatTagWeight),
                        minOpen = Mathf.Max(0, tile.minOpenSockets),
                        maxOpen = Mathf.Max(0, tile.maxOpenSockets),
                        minEntranceLinks = Mathf.Max(0, tile.minEntranceLinks),
                        maxEntranceLinks = Mathf.Max(0, tile.maxEntranceLinks),
                    };
                    if (tile.tags != null)
                        for (int k = 0; k < tile.tags.Count; k++)
                            if (!string.IsNullOrEmpty(tile.tags[k])) tileSpec.tags.Add(tile.tags[k]);
                    source.ReadSockets(tile, tileSpec, socketTypes);
                    // 층 수는 가장 높은 소켓까지는 되어야 한다. 옛 형식의 조각은 층 수를 적지 않았으므로 소켓 높이로 어림한다
                    int topSocket = 0;
                    for (int k = 0; k < tileSpec.sockets.Count; k++) topSocket = Mathf.Max(topSocket, tileSpec.sockets[k].FloorLevel);
                    if (tileSpec.levels < topSocket + 1) tileSpec.levels = topSocket + 1;
                    if (tile.IsOldFormat) oldFormat++;
                    source.tilePrefabs.Add(tile);
                    zoneSpec.tiles.Add(tileSpec);
                }
                if (oldFormat > 0)
                {
                    oldFormatTotal += oldFormat;
                    oldFormatZones.Add($"{zone.Label} {oldFormat}개");
                }
            }
            // 구역마다 한 줄씩 적으면 결과 칸이 알림으로 가득 찬다. 한 줄로 모은다
            if (oldFormatTotal > 0)
                source.notes.Add($"옛 형식의 조각이 {oldFormatTotal}개 있어 층 수를 소켓 높이로 어림했습니다 ({string.Join(", ", oldFormatZones)}). 구역의 조각 표 위 \"조각 형식 갱신\"을 누르세요.");

            for (int i = 0; i < socketTypes.Count; i++)
            {
                SocketType type = socketTypes[i];
                spec.socketTypes.Add(new SocketTypeSpec { id = i, name = type.Label, minLinks = Mathf.Max(0, type.minLinks), maxLinks = Mathf.Max(0, type.maxLinks) });
            }

            // 연관 구역은 구역 번호로 바꿔 적는다
            for (int z = 0; z < source.zones.Count; z++)
            {
                ZoneDefinition zone = source.zones[z];
                if (zone.relatedZones == null) continue;
                for (int r = 0; r < zone.relatedZones.Count; r++)
                {
                    int other = source.zones.IndexOf(zone.relatedZones[r]);
                    if (other >= 0 && other != z && !spec.zones[z].related.Contains(other)) spec.zones[z].related.Add(other);
                }
            }
            // 떨어뜨릴 구역도 구역 번호로 바꿔 적는다
            for (int z = 0; z < source.zones.Count; z++)
            {
                ZoneDefinition zone = source.zones[z];
                if (zone.apartZones == null) continue;
                for (int r = 0; r < zone.apartZones.Count; r++)
                {
                    int other = source.zones.IndexOf(zone.apartZones[r]);
                    if (other >= 0 && other != z && !spec.zones[z].apart.Contains(other)) spec.zones[z].apart.Add(other);
                }
            }
            // 등장 풀
            if (dungeon.pools != null)
            {
                for (int p = 0; p < dungeon.pools.Count; p++)
                {
                    ZonePool pool = dungeon.pools[p];
                    if (pool == null || pool.zones == null) continue;
                    var poolSpec = new PoolSpec
                    {
                        name = string.IsNullOrEmpty(pool.name) ? $"풀 {p + 1}" : pool.name,
                        min = Mathf.Max(0, pool.min),
                        max = Mathf.Max(Mathf.Max(0, pool.min), pool.max),
                    };
                    for (int i = 0; i < pool.zones.Count; i++)
                    {
                        int id = source.zones.IndexOf(pool.zones[i]);
                        if (id >= 0 && !poolSpec.zones.Contains(id)) poolSpec.zones.Add(id);
                    }
                    if (poolSpec.zones.Count > 0) spec.pools.Add(poolSpec);
                }
            }
            return source;
        }

        /// <summary>
        /// 조각 프리팹의 소켓을 눈금 단위의 자리로 읽는다. 테두리(벽) 위에 있지 않거나, 자리 단위나 층 높이에 맞지 않거나,
        /// 바깥을 보지 않는 소켓은 빼고 알린다 (그런 소켓은 관리 툴의 조각 검사에서도 잡힌다).
        /// 바닥·천장 소켓은 칸의 가운데, 층 높이의 배수 높이에서 아래나 위를 보는 것만 읽는다.
        /// </summary>
        void ReadSockets(DungeonTile tile, TileSpec tileSpec, List<SocketType> socketTypes)
        {
            int units = UnitsPerCell;
            float unit = CellSize / units;
            float tolerance = Mathf.Min(0.05f, unit * 0.25f);
            TileSocket[] sockets = tile.Sockets;
            for (int i = 0; i < sockets.Length; i++)
            {
                TileSocket socket = sockets[i];
                if (socket.type == null || !IsActiveUnder(socket.transform, tile.transform)) continue;
                Vector3 p = tile.transform.InverseTransformPoint(socket.transform.position);
                Vector3 f = tile.transform.InverseTransformDirection(socket.transform.forward);
                if (Mathf.Abs(f.y) > 0.5f || socket.type.IsVertical)
                {
                    ReadVerticalSocket(tile, tileSpec, socket, i, p, f, socketTypes);
                    continue;
                }
                int dx = 0, dz = 0;
                if (Mathf.Abs(f.x) > Mathf.Abs(f.z)) dx = f.x > 0f ? 1 : -1; else dz = f.z > 0f ? 1 : -1;
                int hx = Mathf.RoundToInt(p.x / unit), hz = Mathf.RoundToInt(p.z / unit);
                int level = Mathf.RoundToInt(p.y / LevelHeight);
                bool onGrid = Mathf.Abs(p.x - hx * unit) < tolerance && Mathf.Abs(p.z - hz * unit) < tolerance
                    && Mathf.Abs(p.y - level * LevelHeight) < 0.05f;
                bool onEdge = (dx > 0 && hx == tileSpec.width * units) || (dx < 0 && hx == 0) || (dz > 0 && hz == tileSpec.depth * units) || (dz < 0 && hz == 0);
                bool along = dx != 0 ? hz > 0 && hz < tileSpec.depth * units : hx > 0 && hx < tileSpec.width * units;
                if (!onGrid || !onEdge || !along || level < 0)
                {
                    notes.Add($"{tile.name}: 소켓 \"{socket.name}\"의 자리가 규격에 맞지 않아 뺐습니다. 조각 검사에서 확인하세요.");
                    continue;
                }
                int typeId = socketTypes.IndexOf(socket.type);
                if (typeId < 0) { typeId = socketTypes.Count; socketTypes.Add(socket.type); }
                tileSpec.sockets.Add(new SocketSpec
                {
                    hx = hx, hz = hz, dx = dx, dz = dz, level = level,
                    typeId = typeId, entrance = socket.type.IsEntrance, dual = socket.type.IsDual, sourceIndex = i,
                    // 중개 방의 연결 소켓은 기본 구역 쪽이다
                    baseSide = tile.kind == TileKind.Antechamber && !socket.type.IsEntrance,
                    chance = socket.Chance, required = socket.required, use = (LayoutSocketUse)(int)socket.use,
                });
            }
        }

        /// <summary>바닥·천장 소켓 하나를 읽는다. 자리는 칸의 가운데(눈금), 층은 소켓이 놓인 면(바닥이 0, 한 층 위의 면이 1).</summary>
        void ReadVerticalSocket(DungeonTile tile, TileSpec tileSpec, TileSocket socket, int index, Vector3 p, Vector3 f, List<SocketType> socketTypes)
        {
            int units = UnitsPerCell;
            float unit = CellSize / units;
            int dy = f.y > 0f ? 1 : -1;
            int hx = Mathf.RoundToInt(p.x / unit), hz = Mathf.RoundToInt(p.z / unit);
            int plane = Mathf.RoundToInt(p.y / LevelHeight);
            bool straight = Mathf.Abs(f.y) > 0.999f && socket.type.IsVertical;
            bool onGrid = Mathf.Abs(p.x - hx * unit) < 0.05f && Mathf.Abs(p.z - hz * unit) < 0.05f && Mathf.Abs(p.y - plane * LevelHeight) < 0.05f;
            bool centre = hx % units == units / 2 && hz % units == units / 2
                && hx > 0 && hx < tileSpec.width * units && hz > 0 && hz < tileSpec.depth * units;
            bool onPlane = dy < 0 ? plane >= 0 : plane >= 1;
            if (!straight || !onGrid || !centre || !onPlane)
            {
                notes.Add($"{tile.name}: 바닥·천장 소켓 \"{socket.name}\"의 자리가 규격에 맞지 않아 뺐습니다. 조각 검사에서 확인하세요.");
                return;
            }
            int typeId = socketTypes.IndexOf(socket.type);
            if (typeId < 0) { typeId = socketTypes.Count; socketTypes.Add(socket.type); }
            tileSpec.sockets.Add(new SocketSpec
            {
                hx = hx, hz = hz, dx = 0, dz = 0, dy = dy, level = plane, oneWay = socket.oneWay,
                typeId = typeId, entrance = socket.type.IsEntrance, dual = socket.type.IsDual, sourceIndex = index,
                baseSide = tile.kind == TileKind.Antechamber && !socket.type.IsEntrance,
                chance = socket.Chance, required = socket.required, use = (LayoutSocketUse)(int)socket.use,
            });
        }

        static bool IsActiveUnder(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }
    }
}
