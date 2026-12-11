using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>조각의 네 변. 원점이 모서리이고 겉 크기가 +X, +Z 로 뻗으므로 남쪽은 z = 0, 서쪽은 x = 0 이다.</summary>
    public enum TileEdge { South, East, North, West }

    /// <summary>소켓을 놓는 자리 하나: 어느 변의 몇 번째 칸인지, 몇 층째 높이인지, 어떤 소켓인지.</summary>
    public struct SocketSlot
    {
        public TileEdge edge;
        /// <summary>그 변에서 몇 번째 칸인지. 남·북쪽 변은 +X 방향으로, 동·서쪽 변은 +Z 방향으로 센다.</summary>
        public int index;
        /// <summary>조각 안에서 몇 층째 높이인지. 0이 바닥.</summary>
        public int level;
        public SocketType type;

        public SocketSlot(TileEdge edge, int index, int level, SocketType type)
        {
            this.edge = edge; this.index = index; this.level = level; this.type = type;
        }
    }

    /// <summary>벽에 뚫는 자리 하나. 소켓이 놓인 곳마다 하나씩 생긴다.</summary>
    public struct WallOpening
    {
        public TileEdge edge;
        /// <summary>변을 따라간 거리(m). 구멍의 가운데.</summary>
        public float along;
        /// <summary>조각 안에서 몇 층째 높이인지. 0이 바닥.</summary>
        public int level;
        public float width, height;
    }

    /// <summary>"조각 생성"에 넣는 값.</summary>
    public class TileCreateOptions
    {
        public ZoneDefinition zone;
        public TileKind kind = TileKind.Room;
        public Vector2Int footprint = new Vector2Int(1, 1);
        public string displayName;
        /// <summary>조각의 짧은 설명. 비워도 된다.</summary>
        public string description;
        public List<SocketSlot> sockets = new List<SocketSlot>();
        public bool ceiling;
        /// <summary>조각이 차지하는 층 수. 0 이면 소켓이 놓인 가장 높은 층에 맞춘다.</summary>
        public int levels;
    }

    /// <summary>겉 크기를 바꾼 결과.</summary>
    public struct ResizeResult
    {
        /// <summary>바뀐 것이 있는지.</summary>
        public bool changed;
        /// <summary>새 테두리의 벽으로 따라 옮긴 소켓 수 (북쪽과 동쪽 벽의 소켓).</summary>
        public int movedSockets;
        /// <summary>새 테두리에 들어가지 않아 제자리에 남은 소켓 수. 옮기거나 지워야 한다.</summary>
        public int strandedSockets;
        /// <summary>툴이 만든 바닥, 천장, 벽을 새 크기로 다시 만들었는지.</summary>
        public bool rebuilt;
    }

    /// <summary>기존 프리팹을 조각으로 등록할 때, 원본을 겉 크기의 어디에 맞출지.</summary>
    public enum RegisterAlign
    {
        /// <summary>원본의 가운데를 겉 크기의 가운데에.</summary>
        Center,
        /// <summary>원본의 가장 작은 모서리를 원점에.</summary>
        Corner,
        /// <summary>원본의 원점을 조각의 원점에 그대로.</summary>
        Keep,
    }

    /// <summary>"기존 프리팹 등록"에 넣는 값.</summary>
    public class TileRegisterOptions
    {
        public GameObject source;
        public ZoneDefinition zone;
        public TileKind kind = TileKind.Room;
        public Vector2Int footprint = new Vector2Int(1, 1);
        public string displayName;
        /// <summary>조각의 짧은 설명. 비워도 된다.</summary>
        public string description;
        public RegisterAlign align = RegisterAlign.Center;
        public List<SocketSlot> sockets = new List<SocketSlot>();
    }

    /// <summary>
    /// 조각 프리팹을 만들고 등록한다. 관리 창의 "조각 생성"과 "기존 프리팹 등록"이 이것을 부른다.
    /// 만든 조각은 구역의 Tiles 폴더에 자동으로 정한 이름으로 저장되고 구역의 조각 목록에 올라간다.
    /// </summary>
    public static class TileFactory
    {
        public const string GeometryName = "Geometry";
        public const string SocketsName = "Sockets";
        public const string MarkersName = "Markers";
        public const string WallsName = "Walls";
        public const string CeilingName = "Ceiling";
        const string LandingPrefix = "Landing_";

        // ───────── 자리 계산 ─────────

        /// <summary>그 변에 칸 변이 몇 개인지.</summary>
        public static int EdgeCells(TileEdge edge, Vector2Int footprint)
        {
            return edge == TileEdge.South || edge == TileEdge.North ? footprint.x : footprint.y;
        }

        /// <summary>변의 바깥 방향 (조각 기준).</summary>
        public static Vector3 Outward(TileEdge edge)
        {
            switch (edge)
            {
                case TileEdge.South: return Vector3.back;
                case TileEdge.North: return Vector3.forward;
                case TileEdge.East: return Vector3.right;
                default: return Vector3.left;
            }
        }

        /// <summary>소켓의 앞(+Z)이 그 변의 바깥을 보게 하는 회전.</summary>
        public static Quaternion EdgeRotation(TileEdge edge)
        {
            switch (edge)
            {
                case TileEdge.South: return Quaternion.Euler(0f, 180f, 0f);
                case TileEdge.North: return Quaternion.identity;
                case TileEdge.East: return Quaternion.Euler(0f, 90f, 0f);
                default: return Quaternion.Euler(0f, 270f, 0f);
            }
        }

        /// <summary>변 위의 한 점. along 은 변을 따라간 거리, inward 는 테두리에서 조각 안쪽으로 들어간 거리.</summary>
        public static Vector3 EdgePoint(TileEdge edge, float along, float inward, float y, Vector2 sizeMeters)
        {
            switch (edge)
            {
                case TileEdge.South: return new Vector3(along, y, inward);
                case TileEdge.North: return new Vector3(along, y, sizeMeters.y - inward);
                case TileEdge.East: return new Vector3(sizeMeters.x - inward, y, along);
                default: return new Vector3(inward, y, along);
            }
        }

        /// <summary>남·북쪽 변이면 true (변이 X 방향으로 뻗는다).</summary>
        public static bool AlongX(TileEdge edge) => edge == TileEdge.South || edge == TileEdge.North;

        /// <summary>변의 길이(m).</summary>
        public static float EdgeLength(TileEdge edge, Vector2 sizeMeters) => AlongX(edge) ? sizeMeters.x : sizeMeters.y;

        /// <summary>
        /// 소켓의 가운데를 벽을 따라 놓을 수 있는 가장 가까운 자리로 맞춘다.
        /// 자리 단위(<see cref="DungeonGenSettings.SocketUnit"/>)의 눈금 위에 놓고, 소켓이 벽 끝에서 margin 보다 가까워지지 않게 한다.
        /// </summary>
        public static float SnapAlong(float along, float width, float edgeLength, float unit, float margin)
        {
            float half = width * 0.5f + margin;
            float min = Mathf.Ceil((half - 0.001f) / unit) * unit;
            float max = Mathf.Floor((edgeLength - half + 0.001f) / unit) * unit;
            if (min > max) return Mathf.Round(edgeLength * 0.5f / unit) * unit;
            return Mathf.Clamp(Mathf.Round(along / unit) * unit, min, max);
        }

        /// <summary>
        /// 테두리를 시계 방향(위에서 볼 때)으로 돌며 잰 자리를 칸 한 변으로 나눈 나머지(m).
        /// 조각을 돌려도 바뀌지 않는 값이다. 마주 보는 두 소켓은 이 값의 합이 칸 한 변(또는 0)일 때만 같은 자리에서 만난다.
        /// 칸 변의 가운데(칸의 절반)는 자기 자신과 짝이 된다.
        /// </summary>
        public static float ClockwiseOffset(TileEdge edge, float along, Vector2 sizeMeters, float cell)
        {
            float c = edge == TileEdge.North || edge == TileEdge.West ? along : EdgeLength(edge, sizeMeters) - along;
            return Mathf.Repeat(c, cell);
        }

        /// <summary>소켓이 놓인 자리를 읽는다: 어느 벽의 어디(m)에, 몇 층째에 있는지. 벽 바깥을 똑바로 보지 않으면 false.</summary>
        public static bool TryReadPlace(DungeonTile tile, TileSocket socket, float levelHeight, out TileEdge edge, out float along, out int level)
        {
            bool ok = TileValidator.TryReadSocket(tile, socket, out edge, out Vector3 p);
            along = AlongX(edge) ? p.x : p.z;
            level = Mathf.RoundToInt(p.y / levelHeight);
            return ok;
        }

        /// <summary>그 자리에 놓으면 같은 벽, 같은 층의 다른 소켓과 겹치는지. ignore 번째 소켓은 빼고 본다.</summary>
        public static bool OverlapsOther(DungeonTile tile, int ignore, TileEdge edge, float along, int level, float width)
        {
            DungeonGenSettings s = SettingsOf(tile);
            float levelHeight = s != null ? s.levelHeight : 4f;
            TileSocket[] sockets = tile.Sockets;
            for (int i = 0; i < sockets.Length; i++)
            {
                if (i == ignore || sockets[i].type == null) continue;
                if (!TryReadPlace(tile, sockets[i], levelHeight, out TileEdge e, out float a, out int l)) continue;
                if (e == edge && l == level && Mathf.Abs(a - along) < (width + sockets[i].type.width) * 0.5f - 0.01f) return true;
            }
            return false;
        }

        static DungeonGenSettings SettingsOf(DungeonTile tile) => tile.settings != null ? tile.settings : DungeonGenProject.Settings;

        // ───────── 바닥·천장 소켓의 자리 ─────────

        /// <summary>
        /// 바닥·천장 소켓으로 다룰 소켓인지: 유형의 붙는 면이 바닥·천장이거나, 소켓이 위나 아래를 보고 있다.
        /// 이런 소켓은 벽 소켓의 자리 계산(벽 위, 벽을 따라간 거리)에서 뺀다.
        /// </summary>
        public static bool IsVertical(DungeonTile tile, TileSocket socket)
        {
            if (tile == null || socket == null) return false;
            if (socket.type != null && socket.type.IsVertical) return true;
            return Mathf.Abs(tile.transform.InverseTransformDirection(socket.transform.forward).y) > 0.5f;
        }

        /// <summary>바닥·천장 소켓의 회전: 앞(+Z)이 아래(바닥 소켓)나 위(천장 소켓)를 본다.</summary>
        public static Quaternion VerticalRotation(bool up) => Quaternion.LookRotation(up ? Vector3.up : Vector3.down, Vector3.forward);

        /// <summary>바닥·천장 소켓이 놓이는 높이의 면: 바닥 소켓은 0, 천장 소켓은 조각의 층 수 (면 × 층 높이가 높이다).</summary>
        public static int VerticalPlane(DungeonTile tile, bool up, DungeonGenSettings s) => up ? LevelsOf(tile, s) : 0;

        /// <summary>바닥·천장 소켓의 자리(구멍의 가운데). 조각 기준.</summary>
        public static Vector3 VerticalPoint(Vector2Int cell, int plane, DungeonGenSettings s)
            => new Vector3((cell.x + 0.5f) * s.cellSize, plane * s.levelHeight, (cell.y + 0.5f) * s.cellSize);

        /// <summary>
        /// 바닥·천장 소켓이 놓인 자리를 읽는다: 어느 칸에, 위를 보는지(천장 소켓), 어느 면에. 가장 가까운 칸과 면으로 읽는다.
        /// 아래나 위를 똑바로 보지 않으면 false (자리는 그래도 채운다).
        /// </summary>
        public static bool TryReadVertical(DungeonTile tile, TileSocket socket, DungeonGenSettings s, out Vector2Int cell, out bool up, out int plane)
        {
            Vector3 p = tile.transform.InverseTransformPoint(socket.transform.position);
            Vector3 f = tile.transform.InverseTransformDirection(socket.transform.forward);
            float cellSize = s != null ? s.cellSize : 8f, levelHeight = s != null ? s.levelHeight : 4f;
            cell = new Vector2Int(
                Mathf.Clamp(Mathf.FloorToInt(p.x / cellSize), 0, Mathf.Max(0, tile.footprint.x - 1)),
                Mathf.Clamp(Mathf.FloorToInt(p.z / cellSize), 0, Mathf.Max(0, tile.footprint.y - 1)));
            plane = Mathf.RoundToInt(p.y / levelHeight);
            if (Mathf.Abs(f.y) > 0.5f) up = f.y > 0f;
            else up = plane > 0; // 옆을 보고 있으면 높이로 어림한다
            return Mathf.Abs(f.y) > 0.999f;
        }

        /// <summary>그 칸의 그 면(바닥이나 천장)에 이미 다른 바닥·천장 소켓이 있는지. ignore 번째 소켓은 빼고 본다.</summary>
        public static bool VerticalTaken(DungeonTile tile, int ignore, Vector2Int cell, bool up)
        {
            DungeonGenSettings s = SettingsOf(tile);
            TileSocket[] sockets = tile.Sockets;
            for (int i = 0; i < sockets.Length; i++)
            {
                if (i == ignore || !IsVertical(tile, sockets[i])) continue;
                TryReadVertical(tile, sockets[i], s, out Vector2Int c, out bool u, out _);
                if (c == cell && u == up) return true;
            }
            return false;
        }

        /// <summary>바닥·천장 소켓의 구멍(한 변 width)이 칸 안에 들어가는지: 둘레 벽의 두께만큼은 남아야 한다.</summary>
        public static bool VerticalFits(SocketType type, DungeonGenSettings s)
            => type != null && s != null && type.width <= s.cellSize - s.wallThickness * 2f + 0.001f;

        static string VerticalName(Vector2Int cell, bool up) => "Socket_" + (up ? "C" : "F") + cell.x + "_" + cell.y;

        /// <summary>소켓 자리(소켓 아래쪽 가운데)의 위치. 조각 기준.</summary>
        public static Vector3 SlotPosition(SocketSlot slot, Vector2Int footprint, float cell, float levelHeight)
        {
            Vector2 size = new Vector2(footprint.x * cell, footprint.y * cell);
            return EdgePoint(slot.edge, (slot.index + 0.5f) * cell, 0f, slot.level * levelHeight, size);
        }

        static string EdgeLetter(TileEdge edge)
        {
            switch (edge)
            {
                case TileEdge.South: return "S";
                case TileEdge.North: return "N";
                case TileEdge.East: return "E";
                default: return "W";
            }
        }

        public static string SlotName(SocketSlot slot)
        {
            string n = "Socket_" + EdgeLetter(slot.edge) + slot.index;
            return slot.level != 0 ? n + "_L" + slot.level : n;
        }

        /// <summary>
        /// 종류에 맞는 처음 소켓 배치. 일반 조각은 모든 칸 변에 두고, 막다른 방은 하나만,
        /// 구역 입구는 남쪽 가운데에 출입 소켓을, 특수는 출입 소켓 하나만, 층 이동은 북쪽을 한 층 위에 둔다.
        /// 중개 방은 북쪽에 출입 소켓(구역 쪽)을, 나머지 세 변에 연결 소켓(기본 구역 쪽)을 둔다.
        /// </summary>
        public static List<SocketSlot> DefaultSlots(TileKind kind, Vector2Int footprint, SocketType connect, SocketType entrance)
        {
            var list = new List<SocketSlot>();
            int southMid = (footprint.x - 1) / 2;
            if (kind == TileKind.DeadEnd)
            {
                if (connect != null) list.Add(new SocketSlot(TileEdge.South, southMid, 0, connect));
                return list;
            }
            if (kind == TileKind.Special)
            {
                if (entrance != null) list.Add(new SocketSlot(TileEdge.South, southMid, 0, entrance));
                return list;
            }
            if (kind == TileKind.Antechamber)
            {
                foreach (TileEdge edge in new[] { TileEdge.South, TileEdge.East, TileEdge.West })
                    for (int i = 0; connect != null && i < EdgeCells(edge, footprint); i++) list.Add(new SocketSlot(edge, i, 0, connect));
                if (entrance != null) list.Add(new SocketSlot(TileEdge.North, (footprint.x - 1) / 2, 0, entrance));
                return list;
            }
            foreach (TileEdge edge in new[] { TileEdge.South, TileEdge.East, TileEdge.North, TileEdge.West })
            {
                int n = EdgeCells(edge, footprint);
                for (int i = 0; i < n; i++)
                {
                    if (kind == TileKind.ZoneEntrance && edge == TileEdge.South)
                    {
                        // 남쪽 변은 다른 구역을 향한다. 가운데에 출입 소켓만 둔다
                        if (i == southMid && entrance != null) list.Add(new SocketSlot(edge, i, 0, entrance));
                        continue;
                    }
                    if (connect == null) continue;
                    int level = kind == TileKind.LevelChange && edge == TileEdge.North ? 1 : 0;
                    list.Add(new SocketSlot(edge, i, level, connect));
                }
            }
            return list;
        }

        // ───────── 이름 ─────────

        /// <summary>자동으로 정하는 파일 이름. 예: Mart_Room_2x3_02</summary>
        public static string NextTileName(ZoneDefinition zone, TileKind kind, Vector2Int footprint)
        {
            string code = string.IsNullOrEmpty(zone.codeName) ? zone.name : zone.codeName;
            string stem = code + "_" + kind + "_" + footprint.x + "x" + footprint.y + "_";
            string folder = DungeonGenProject.TilesFolder(zone);
            for (int n = 1; n < 1000; n++)
            {
                string name = stem + n.ToString("00");
                if (!File.Exists(folder + "/" + name + ".prefab")) return name;
            }
            return stem + System.Guid.NewGuid().ToString("N").Substring(0, 6);
        }

        // ───────── 조각 생성 ─────────

        /// <summary>
        /// 조각을 새로 만든다: 평평한 바닥판, 둘레 벽(소켓 자리는 뚫는다), 소켓, 필요하면 천장과 플레이어 시작 표식.
        /// 만든 것은 출발점이다. 테두리와 소켓 자리만 지키면 안쪽은 자유롭게 고쳐도 된다.
        /// </summary>
        public static DungeonTile Create(TileCreateOptions o)
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            if (s == null || o.zone == null) return null;

            string name = NextTileName(o.zone, o.kind, o.footprint);
            var root = new GameObject(name);
            try
            {
                int topLevel = 0;
                foreach (SocketSlot slot in o.sockets) topLevel = Mathf.Max(topLevel, slot.level);
                int levels = Mathf.Clamp(Mathf.Max(o.levels, topLevel + 1), 1, MaxLevels);
                FillTileComponent(root.AddComponent<DungeonTile>(), s, o.zone, o.kind, o.footprint, o.displayName, o.description, levels);

                Vector2 size = new Vector2(o.footprint.x * s.cellSize, o.footprint.y * s.cellSize);
                float height = WallTop(s, levels);

                Transform geometry = NewChild(root.transform, GeometryName);
                AddBox(geometry, "Floor", new Vector3(size.x * 0.5f, -s.floorThickness * 0.5f, size.y * 0.5f),
                    new Vector3(size.x, s.floorThickness, size.y), s.floorMaterial);
                List<WallOpening> openings = ToOpenings(o.sockets, s.cellSize);
                BuildWalls(NewChild(geometry, WallsName), o.footprint, openings, s, height);
                BuildLandings(geometry, o.footprint, openings, s);
                if (o.ceiling)
                    AddBox(geometry, CeilingName, new Vector3(size.x * 0.5f, CeilingCenterY(s, height), size.y * 0.5f),
                        new Vector3(size.x, s.floorThickness, size.y), s.wallMaterial);

                AddSockets(root.transform, o.footprint, o.sockets, s);
                if (o.kind == TileKind.Start) AddPlayerStart(root.transform, size);

                return SaveTile(root, o.zone, name);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // ───────── 기존 프리팹 등록 ─────────

        /// <summary>
        /// 이미 만들어 둔 프리팹을 조각으로 등록한다. 원본은 옮기거나 바꾸지 않고, 원본을 담은 새 조각 프리팹을 구역의 Tiles 폴더에 만든다.
        /// 원본이 이미 조각(DungeonTile)이면 새로 만들지 않고 구역의 목록에만 올린다.
        /// </summary>
        public static DungeonTile RegisterExisting(TileRegisterOptions o)
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            if (s == null || o.zone == null || o.source == null) return null;

            var already = o.source.GetComponent<DungeonTile>();
            if (already != null && EditorUtility.IsPersistent(o.source))
            {
                string path = AssetDatabase.GetAssetPath(o.source);
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var tile = contents.GetComponent<DungeonTile>();
                    tile.zone = o.zone;
                    if (tile.settings == null) tile.settings = s;
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
                var saved = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<DungeonTile>();
                AddToZone(o.zone, saved);
                AssetDatabase.SaveAssets();
                return saved;
            }

            string name = NextTileName(o.zone, o.kind, o.footprint);
            var root = new GameObject(name);
            try
            {
                var made = root.AddComponent<DungeonTile>();
                FillTileComponent(made, s, o.zone, o.kind, o.footprint, o.displayName, o.description, 1);
                Vector2 size = new Vector2(o.footprint.x * s.cellSize, o.footprint.y * s.cellSize);

                Transform geometry = NewChild(root.transform, GeometryName);
                GameObject instance = EditorUtility.IsPersistent(o.source)
                    ? (GameObject)PrefabUtility.InstantiatePrefab(o.source)
                    : Object.Instantiate(o.source);
                instance.name = o.source.name;
                instance.transform.SetParent(geometry, false);
                if (!EditorUtility.IsPersistent(o.source))
                {
                    instance.transform.localPosition = Vector3.zero;
                    instance.transform.localRotation = o.source.transform.rotation;
                }

                if (o.align != RegisterAlign.Keep && TileValidator.TryContentBounds(root.transform, out Bounds b))
                {
                    Vector3 shift = o.align == RegisterAlign.Center
                        ? new Vector3(size.x * 0.5f - b.center.x, 0f, size.y * 0.5f - b.center.z)
                        : new Vector3(-b.min.x, 0f, -b.min.z);
                    instance.transform.localPosition += shift;
                }

                AddSockets(root.transform, o.footprint, o.sockets, s);
                if (o.kind == TileKind.Start && root.GetComponentInChildren<SpawnMarker>(true) == null)
                    AddPlayerStart(root.transform, size);
                // 층 수는 원본의 높이와 소켓이 놓인 층에서 잰다
                made.levels = MeasureLevels(made, s);

                return SaveTile(root, o.zone, name);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>프리팹의 크기를 재서 들어갈 수 있는 가장 작은 겉 크기(칸)를 돌려준다.</summary>
        public static Vector2Int SuggestFootprint(GameObject source, float cell)
        {
            if (source == null || !TileValidator.TryContentBounds(source.transform, out Bounds b)) return new Vector2Int(1, 1);
            int w = Mathf.Max(1, Mathf.CeilToInt(b.size.x / cell - 0.01f));
            int d = Mathf.Max(1, Mathf.CeilToInt(b.size.z / cell - 0.01f));
            return new Vector2Int(w, d);
        }

        // ───────── 구역의 목록 ─────────

        /// <summary>구역의 조각 목록에 올린다. 이미 있으면 false.</summary>
        public static bool AddToZone(ZoneDefinition zone, DungeonTile tile)
        {
            if (zone == null || tile == null || zone.FindEntry(tile) != null) return false;
            Undo.RecordObject(zone, "조각을 구역에 올리기");
            zone.tiles.Add(new ZoneTileEntry { tile = tile });
            EditorUtility.SetDirty(zone);
            return true;
        }

        // ───────── 만든 조각 고치기 ─────────

        /// <summary>
        /// 조각을 고친다. 열려 있는 조각(씬, 프리팹 편집 화면)은 그 자리에서 되돌리기(Undo)와 함께 고치고,
        /// 프리팹 에셋은 내용을 열어 고친 뒤 저장한다. edit 는 (조각, 되돌리기를 남길지)를 받아 바꾼 것이 있으면 true 를 돌려준다.
        /// </summary>
        public static bool EditTile(DungeonTile tile, System.Func<DungeonTile, bool, bool> edit)
        {
            if (tile == null) return false;
            // 편집본은 저장 전의 임시 내용이라 되돌리기(Undo)를 남기지 않는다. "되돌리기" 버튼으로 통째로 버린다
            if (!EditorUtility.IsPersistent(tile)) return edit(tile, !IsDraft(tile));

            string path = AssetDatabase.GetAssetPath(tile);
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var inner = contents.GetComponent<DungeonTile>();
                if (inner == null || !edit(inner, false)) return false;
                PrefabUtility.SaveAsPrefabAsset(contents, path);
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        // ───────── 편집본: 저장을 눌러야 파일에 적는 고치기 ─────────

        /// <summary>지금 열려 있는 편집본의 맨 위 물체. 없으면 null. 한 번에 하나만 둔다.</summary>
        public static GameObject DraftRoot { get; private set; }

        /// <summary>tile 이 편집본(또는 그 안의 것)인지.</summary>
        public static bool IsDraft(DungeonTile tile)
        {
            return tile != null && DraftRoot != null && tile.transform.root.gameObject == DraftRoot;
        }

        /// <summary>
        /// 조각 프리팹의 편집본을 연다. 편집본은 프리팹의 내용을 따로 읽어 둔 것이라, 이것을 고쳐도 파일은 그대로다.
        /// 고치는 함수(<see cref="MoveSocket"/> 등)에 편집본을 넘기면 저장하지 않고 편집본만 바꾼다.
        /// <see cref="SaveDraft"/> 로 파일에 적거나 <see cref="DropDraft"/> 로 버린다. 앞서 열어 둔 편집본은 버린다.
        /// </summary>
        public static DungeonTile BeginDraft(DungeonTile asset)
        {
            DropDraft();
            if (asset == null || !EditorUtility.IsPersistent(asset)) return null;
            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) return null;
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            var inner = contents != null ? contents.GetComponent<DungeonTile>() : null;
            if (inner == null)
            {
                if (contents != null) PrefabUtility.UnloadPrefabContents(contents);
                return null;
            }
            DraftRoot = contents;
            return inner;
        }

        /// <summary>스크립트를 다시 읽은 뒤에도 남아 있는 편집본을 다시 잡는다 (관리 창이 기억해 둔 것).</summary>
        public static void AdoptDraft(GameObject root)
        {
            if (root != null && root != DraftRoot) DraftRoot = root;
        }

        /// <summary>편집본을 조각 프리팹 파일에 적고 닫는다. 적지 못하면 편집본을 그대로 두고 false 를 돌려준다.</summary>
        public static bool SaveDraft(DungeonTile asset)
        {
            if (DraftRoot == null || asset == null) return false;
            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) return false;
            PrefabUtility.SaveAsPrefabAsset(DraftRoot, path, out bool saved);
            if (!saved) return false;
            DropDraft();
            return true;
        }

        /// <summary>편집본을 버린다. 파일은 바뀌지 않는다.</summary>
        public static void DropDraft()
        {
            if (DraftRoot != null) PrefabUtility.UnloadPrefabContents(DraftRoot);
            DraftRoot = null;
        }

        /// <summary>설명의 최대 길이(글자). 표와 미리보기에 한두 줄로 보이는 짧은 글이다.</summary>
        public const int DescriptionMaxLength = 200;

        /// <summary>설명을 저장할 모양으로 다듬는다: 앞뒤 빈칸을 떼고, 줄바꿈을 통일하고, 너무 길면 자른다.</summary>
        public static string CleanDescription(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            return text.Length > DescriptionMaxLength ? text.Substring(0, DescriptionMaxLength) : text;
        }

        /// <summary>
        /// 조각의 설명을 바꾼다 (조각이 어떤 곳인지 적는 짧은 글. 생성 결과에는 영향이 없다).
        /// 바뀐 것이 있으면 true. 프리팹 에셋이면 저장까지 한다.
        /// </summary>
        public static bool SetDescription(DungeonTile tile, string description)
        {
            string cleaned = CleanDescription(description);
            return EditTile(tile, (t, undo) =>
            {
                if ((t.description ?? "") == cleaned) return false;
                if (undo) Undo.RecordObject(t, "조각의 설명");
                t.description = cleaned;
                if (undo) EditorUtility.SetDirty(t);
                return true;
            });
        }

        /// <summary>
        /// 소켓을 가장 가까운 올바른 자리로 옮긴다 (가장 가까운 벽, 벽을 따라 자리 단위의 눈금, 층 높이의 배수, 바깥을 보는 방향).
        /// 옮긴 소켓의 수를 돌려준다.
        /// </summary>
        public static int SnapSockets(DungeonTile tile)
        {
            int moved = 0;
            EditTile(tile, (t, undo) => (moved = SnapSocketsCore(t, undo)) > 0);
            return moved;
        }

        static int SnapSocketsCore(DungeonTile tile, bool undo)
        {
            DungeonGenSettings s = SettingsOf(tile);
            if (s == null) return 0;
            Vector2 size = new Vector2(tile.footprint.x * s.cellSize, tile.footprint.y * s.cellSize);
            int moved = 0;
            foreach (TileSocket socket in tile.Sockets)
            {
                if (IsVertical(tile, socket))
                {
                    if (socket.type == null || !socket.type.IsVertical) continue; // 벽 소켓이 누운 것은 검사가 알린다
                    TryReadVertical(tile, socket, s, out Vector2Int cell, out bool up, out _);
                    Vector3 at = tile.transform.TransformPoint(VerticalPoint(cell, VerticalPlane(tile, up, s), s));
                    Quaternion facing = tile.transform.rotation * VerticalRotation(up);
                    if ((socket.transform.position - at).sqrMagnitude < 1e-8f && Quaternion.Angle(socket.transform.rotation, facing) < 0.01f)
                        continue;
                    PlaceVertical(tile, socket, cell, up, s, undo, "소켓 자리 맞추기");
                    moved++;
                    continue;
                }
                Vector3 p = tile.transform.InverseTransformPoint(socket.transform.position);
                TileEdge edge = NearestEdge(p, size);
                float width = socket.type != null ? socket.type.width : 0f;
                float along = SnapAlong(AlongX(edge) ? p.x : p.z, width, EdgeLength(edge, size), s.SocketUnit, 0f);
                int level = Mathf.RoundToInt(p.y / s.levelHeight);
                Vector3 worldPos = tile.transform.TransformPoint(EdgePoint(edge, along, 0f, level * s.levelHeight, size));
                Quaternion worldRot = tile.transform.rotation * EdgeRotation(edge);
                if ((socket.transform.position - worldPos).sqrMagnitude < 1e-8f && Quaternion.Angle(socket.transform.rotation, worldRot) < 0.01f)
                    continue;
                Place(tile, socket, edge, along, level, s, undo, "소켓 자리 맞추기");
                moved++;
            }
            return moved;
        }

        /// <summary>
        /// index 번째 소켓(<see cref="DungeonTile.Sockets"/> 의 순서)을 그 벽의 그 자리, 그 층으로 옮긴다.
        /// 자리는 눈금에 맞추고 벽 끝에서 벽 두께만큼 띄운다. 다른 소켓과 겹치면 옮기지 않고 false.
        /// </summary>
        public static bool MoveSocket(DungeonTile tile, int index, TileEdge edge, float along, int level)
        {
            return EditTile(tile, (t, undo) =>
            {
                DungeonGenSettings s = SettingsOf(t);
                TileSocket[] sockets = t.Sockets;
                if (s == null || index < 0 || index >= sockets.Length || sockets[index].type == null) return false;
                TileSocket socket = sockets[index];
                if (IsVertical(t, socket)) return false; // 바닥·천장 소켓은 MoveVerticalSocket 으로 옮긴다
                Vector2 size = new Vector2(t.footprint.x * s.cellSize, t.footprint.y * s.cellSize);
                along = SnapAlong(along, socket.type.width, EdgeLength(edge, size), s.SocketUnit, s.wallThickness);
                if (!LevelInRange(t, level)) return false; // 조각의 층 수 밖
                if (OverlapsOther(t, index, edge, along, level, socket.type.width)) return false;
                Place(t, socket, edge, along, level, s, undo, "소켓 옮기기");
                return true;
            });
        }

        /// <summary>
        /// 소켓 하나를 더한다. 그 벽, 그 층에서 비어 있는 자리 중 벽의 가운데에 가장 가까운 곳(칸 변의 가운데를 먼저)에 놓는다.
        /// 더한 소켓이 <see cref="DungeonTile.Sockets"/> 의 몇 번째인지 돌려준다. 놓을 자리가 없으면 -1.
        /// 벽은 뚫지 않는다 (<see cref="RebuildWalls"/> 가 한다).
        /// </summary>
        public static int AddSocket(DungeonTile tile, SocketType type, TileEdge edge, int level)
        {
            if (type == null || type.socketPrefab == null || type.IsVertical) return -1;
            int added = -1;
            EditTile(tile, (t, undo) =>
            {
                DungeonGenSettings s = SettingsOf(t);
                if (s == null || !LevelInRange(t, level) || !FindFreeAlong(t, type, edge, level, s, out float along)) return false;
                // 새 소켓을 먼저 만든 뒤에 목록을 읽는다 (한 줄에 쓰면 목록이 먼저 읽혀 새 소켓이 빠진다)
                TileSocket made = NewSocket(t, type, edge, along, level, s, undo, null, -1);
                added = System.Array.IndexOf(t.Sockets, made);
                return true;
            });
            return added;
        }

        /// <summary>
        /// 소켓 하나를 그 벽의 그 자리(벽의 한쪽 끝에서 소켓 가운데까지, m), 그 층에 더한다.
        /// 자리는 눈금에 맞추고 벽 끝에서 벽 두께만큼 띄운다. 다른 소켓과 겹치면 더하지 않는다.
        /// 더한 소켓이 <see cref="DungeonTile.Sockets"/> 의 몇 번째인지 돌려준다. 더하지 못하면 -1. 벽은 뚫지 않는다.
        /// </summary>
        public static int AddSocketAt(DungeonTile tile, SocketType type, TileEdge edge, float along, int level)
        {
            if (type == null || type.socketPrefab == null || type.IsVertical || !CanEditSocketList(tile)) return -1;
            int added = -1;
            EditTile(tile, (t, undo) =>
            {
                DungeonGenSettings s = SettingsOf(t);
                if (s == null || !LevelInRange(t, level)) return false;
                Vector2 size = new Vector2(t.footprint.x * s.cellSize, t.footprint.y * s.cellSize);
                along = SnapAlong(along, type.width, EdgeLength(edge, size), s.SocketUnit, s.wallThickness);
                if (OverlapsOther(t, -1, edge, along, level, type.width)) return false;
                // 새 소켓을 먼저 만든 뒤에 목록을 읽는다 (한 줄에 쓰면 목록이 먼저 읽혀 새 소켓이 빠진다)
                TileSocket made = NewSocket(t, type, edge, along, level, s, undo, null, -1);
                added = System.Array.IndexOf(t.Sockets, made);
                return true;
            });
            return added;
        }

        /// <summary>
        /// 바닥·천장 소켓 하나를 그 칸의 바닥(up 이 false)이나 천장(true)에 더한다. 자리는 칸의 가운데이고,
        /// 높이는 조각의 바닥(0)이나 맨 위(층 수 × 층 높이)다. 그 자리에 이미 바닥·천장 소켓이 있거나, 구멍이 칸보다 크거나,
        /// 옛 형식의 조각이면 더하지 않는다. 더한 소켓이 <see cref="DungeonTile.Sockets"/> 의 몇 번째인지 돌려준다. 더하지 못하면 -1.
        /// 바닥과 천장의 판은 뚫지 않는다 (<see cref="RebuildWalls"/> 가 한다).
        /// </summary>
        public static int AddVerticalSocket(DungeonTile tile, SocketType type, Vector2Int cell, bool up)
        {
            if (type == null || type.socketPrefab == null || !type.IsVertical || !CanEditSocketList(tile) || tile.IsOldFormat) return -1;
            int added = -1;
            EditTile(tile, (t, undo) =>
            {
                DungeonGenSettings s = SettingsOf(t);
                if (s == null || !VerticalFits(type, s) || !CellInRange(t, cell) || VerticalTaken(t, -1, cell, up)) return false;
                TileSocket made = NewVerticalSocket(t, type, cell, up, s, undo, null, -1);
                added = System.Array.IndexOf(t.Sockets, made);
                return true;
            });
            return added;
        }

        /// <summary>index 번째 소켓(바닥·천장 소켓)을 그 칸의 바닥이나 천장으로 옮긴다. 그 자리에 다른 바닥·천장 소켓이 있으면 옮기지 않고 false.</summary>
        public static bool MoveVerticalSocket(DungeonTile tile, int index, Vector2Int cell, bool up)
        {
            return EditTile(tile, (t, undo) =>
            {
                DungeonGenSettings s = SettingsOf(t);
                TileSocket[] sockets = t.Sockets;
                if (s == null || t.IsOldFormat || index < 0 || index >= sockets.Length) return false;
                TileSocket socket = sockets[index];
                if (socket.type == null || !socket.type.IsVertical || !CellInRange(t, cell) || VerticalTaken(t, index, cell, up)) return false;
                PlaceVertical(t, socket, cell, up, s, undo, "소켓 옮기기");
                return true;
            });
        }

        static bool CellInRange(DungeonTile tile, Vector2Int cell)
            => cell.x >= 0 && cell.y >= 0 && cell.x < tile.footprint.x && cell.y < tile.footprint.y;

        /// <summary>
        /// 소켓을 더하고 지우고 유형을 바꿀 수 있는 조각인지. 씬에 놓은 조각(프리팹 인스턴스)은 프리팹에서 고친다
        /// (그 조각 하나만 소켓이 달라지는 것을 막으려고).
        /// </summary>
        public static bool CanEditSocketList(DungeonTile tile)
        {
            if (tile == null) return false;
            return EditorUtility.IsPersistent(tile) || !PrefabUtility.IsPartOfPrefabInstance(tile.gameObject);
        }

        /// <summary>
        /// index 번째 소켓(<see cref="DungeonTile.Sockets"/> 의 순서)을 지운다. 벽의 구멍은 그대로 둔다 (<see cref="RebuildWalls"/> 가 메운다).
        /// 다른 프리팹 안에 들어 있는 소켓(조각이 품은 프리팹의 일부)은 지우지 않고 false.
        /// </summary>
        public static bool RemoveSocket(DungeonTile tile, int index)
        {
            if (!CanEditSocketList(tile)) return false;
            return EditTile(tile, (t, undo) =>
            {
                TileSocket[] sockets = t.Sockets;
                if (index < 0 || index >= sockets.Length || !IsOwnSocket(t, sockets[index])) return false;
                DestroySocket(sockets[index], undo, "소켓 삭제");
                return true;
            });
        }

        /// <summary>
        /// index 번째 소켓의 유형을 바꾼다. 유형마다 소켓 프리팹이 달라서, 같은 자리에 새 유형의 소켓을 놓고 먼저 있던 것을 지운다.
        /// 목록에서의 순서, 손으로 붙인 이름, 따로 정한 막음 벽은 그대로 둔다.
        /// 새 유형의 너비 때문에 다른 소켓과 겹치면 바꾸지 않고 false.
        /// </summary>
        public static bool ChangeSocketType(DungeonTile tile, int index, SocketType type)
        {
            if (type == null || type.socketPrefab == null || !CanEditSocketList(tile)) return false;
            return EditTile(tile, (t, undo) =>
            {
                DungeonGenSettings s = SettingsOf(t);
                TileSocket[] sockets = t.Sockets;
                if (s == null || index < 0 || index >= sockets.Length) return false;
                TileSocket old = sockets[index];
                if (old.type == type || !IsOwnSocket(t, old)) return false;
                // 벽 소켓은 벽 소켓으로, 바닥·천장 소켓은 바닥·천장 소켓으로만 바꾼다
                bool vertical = IsVertical(t, old);
                if (vertical != type.IsVertical) return false;

                Vector2 size = new Vector2(t.footprint.x * s.cellSize, t.footprint.y * s.cellSize);
                Vector3 p = t.transform.InverseTransformPoint(old.transform.position);
                TileEdge edge = NearestEdge(p, size);
                int level = Mathf.RoundToInt(p.y / s.levelHeight);
                float along = 0f;
                Vector2Int cell = default;
                bool up = false;
                if (vertical)
                {
                    TryReadVertical(t, old, s, out cell, out up, out _);
                    if (!VerticalFits(type, s) || VerticalTaken(t, index, cell, up)) return false;
                }
                else
                {
                    along = SnapAlong(AlongX(edge) ? p.x : p.z, type.width, EdgeLength(edge, size), s.SocketUnit, s.wallThickness);
                    if (OverlapsOther(t, index, edge, along, level, type.width)) return false;
                }

                string keepName = AutoNamed.IsMatch(old.name) ? null : old.name;
                // 소켓마다 정한 값은 새 소켓으로 옮긴다. 역할(연결, 출입구, 겸용)은 소켓 유형이 정하므로 옮길 것이 없다
                GameObject keepBlocker = old.blockerOverride;
                bool keepOverride = old.overrideChance, keepRequired = old.required;
                float keepChance = old.chance;
                SocketUse keepUse = old.use;
                bool keepOneWay = old.oneWay;
                var keepLinked = new List<GameObject>(old.showWhenLinked ?? new List<GameObject>());
                var keepBlocked = new List<GameObject>(old.showWhenBlocked ?? new List<GameObject>());
                Transform parent = old.transform.parent;
                int sibling = old.transform.GetSiblingIndex();
                DestroySocket(old, undo, "소켓 유형 바꾸기");
                TileSocket made = vertical
                    ? NewVerticalSocket(t, type, cell, up, s, undo, parent, sibling)
                    : NewSocket(t, type, edge, along, level, s, undo, parent, sibling);
                if (keepName != null) made.name = keepName;
                made.blockerOverride = keepBlocker;
                made.overrideChance = keepOverride;
                made.chance = keepChance;
                made.required = keepRequired;
                made.use = keepUse;
                made.oneWay = keepOneWay && vertical;
                made.showWhenLinked = keepLinked;
                made.showWhenBlocked = keepBlocked;
                // 소켓은 소켓 프리팹의 인스턴스다. 바꾼 값을 알려 두지 않으면 저장할 때 빠진다
                if (PrefabUtility.IsPartOfPrefabInstance(made)) PrefabUtility.RecordPrefabInstancePropertyModifications(made);
                return true;
            });
        }

        /// <summary>조각이 직접 가진 소켓인지. 조각이 품은 다른 프리팹의 안쪽에 있는 소켓은 그 프리팹에서 고쳐야 한다.</summary>
        static bool IsOwnSocket(DungeonTile tile, TileSocket socket)
        {
            GameObject go = socket.gameObject;
            if (go == tile.gameObject) return false;
            return !PrefabUtility.IsPartOfPrefabInstance(go) || PrefabUtility.IsOutermostPrefabInstanceRoot(go);
        }

        static void DestroySocket(TileSocket socket, bool undo, string undoName)
        {
            if (undo)
            {
                Undo.SetCurrentGroupName(undoName);
                Undo.DestroyObjectImmediate(socket.gameObject);
            }
            else Object.DestroyImmediate(socket.gameObject);
        }

        /// <summary>
        /// 소켓 프리팹을 조각에 넣어 그 자리에 놓는다. parent 가 null 이면 조각의 Sockets 아래 맨 끝에,
        /// 아니면 그 부모의 sibling 번째에 넣는다 (목록에서의 순서를 지키려고).
        /// </summary>
        static TileSocket NewSocket(DungeonTile t, SocketType type, TileEdge edge, float along, int level, DungeonGenSettings s,
            bool undo, Transform parent, int sibling)
        {
            TileSocket socket = InstantiateSocket(t, type, undo, parent, sibling);
            Place(t, socket, edge, along, level, s, false, "소켓 추가");
            socket.name = AutoSocketName(t, socket, edge, along, level, s.cellSize);
            return socket;
        }

        /// <summary>바닥·천장 소켓의 프리팹을 조각에 넣어 그 칸의 바닥이나 천장에 놓는다.</summary>
        static TileSocket NewVerticalSocket(DungeonTile t, SocketType type, Vector2Int cell, bool up, DungeonGenSettings s,
            bool undo, Transform parent, int sibling)
        {
            TileSocket socket = InstantiateSocket(t, type, undo, parent, sibling);
            PlaceVertical(t, socket, cell, up, s, false, "소켓 추가");
            return socket;
        }

        static TileSocket InstantiateSocket(DungeonTile t, SocketType type, bool undo, Transform parent, int sibling)
        {
            if (parent == null)
            {
                parent = t.transform.Find(SocketsName);
                if (parent == null)
                {
                    parent = NewChild(t.transform, SocketsName);
                    if (undo) Undo.RegisterCreatedObjectUndo(parent.gameObject, "소켓 추가");
                }
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(type.socketPrefab, parent);
            if (undo) Undo.RegisterCreatedObjectUndo(go, "소켓 추가");
            if (sibling >= 0) go.transform.SetSiblingIndex(sibling);
            var socket = go.GetComponent<TileSocket>();
            go.name = "Socket_New";
            return socket;
        }

        static bool FindFreeAlong(DungeonTile tile, SocketType type, TileEdge edge, int level, DungeonGenSettings s, out float along)
        {
            Vector2 size = new Vector2(tile.footprint.x * s.cellSize, tile.footprint.y * s.cellSize);
            float length = EdgeLength(edge, size), unit = s.SocketUnit, middle = length * 0.5f;
            var candidates = new List<float>();
            for (int i = 0; i < EdgeCells(edge, tile.footprint); i++) candidates.Add((i + 0.5f) * s.cellSize);
            candidates.Sort((a, b) => Mathf.Abs(a - middle).CompareTo(Mathf.Abs(b - middle)));
            var steps = new List<float>();
            for (float a = 0f; a <= length + 0.001f; a += unit) steps.Add(a);
            steps.Sort((a, b) => Mathf.Abs(a - middle).CompareTo(Mathf.Abs(b - middle)));
            candidates.AddRange(steps);
            foreach (float candidate in candidates)
            {
                along = SnapAlong(candidate, type.width, length, unit, s.wallThickness);
                if (Mathf.Abs(along - candidate) > 0.001f) continue;
                if (!OverlapsOther(tile, -1, edge, along, level, type.width)) return true;
            }
            along = 0f;
            return false;
        }

        /// <summary>소켓을 그 자리에 놓고, 툴이 붙인 이름이면 자리에 맞게 다시 붙인다.</summary>
        static void Place(DungeonTile tile, TileSocket socket, TileEdge edge, float along, int level, DungeonGenSettings s, bool undo, string undoName)
        {
            Vector2 size = new Vector2(tile.footprint.x * s.cellSize, tile.footprint.y * s.cellSize);
            Vector3 worldPos = tile.transform.TransformPoint(EdgePoint(edge, along, 0f, level * s.levelHeight, size));
            Quaternion worldRot = tile.transform.rotation * EdgeRotation(edge);
            if (undo) Undo.RecordObject(socket.transform, undoName);
            socket.transform.SetPositionAndRotation(worldPos, worldRot);
            if (undo) EditorUtility.SetDirty(socket.transform);

            if (!AutoNamed.IsMatch(socket.name)) return; // 손으로 붙인 이름은 그대로 둔다
            string name = AutoSocketName(tile, socket, edge, along, level, s.cellSize);
            if (socket.name == name) return;
            if (undo) Undo.RecordObject(socket.gameObject, undoName);
            socket.name = name;
            if (undo) EditorUtility.SetDirty(socket.gameObject);
        }

        /// <summary>바닥·천장 소켓을 그 칸의 바닥이나 천장(칸의 가운데)에 놓고, 툴이 붙인 이름이면 자리에 맞게 다시 붙인다.</summary>
        static void PlaceVertical(DungeonTile tile, TileSocket socket, Vector2Int cell, bool up, DungeonGenSettings s, bool undo, string undoName)
        {
            Vector3 worldPos = tile.transform.TransformPoint(VerticalPoint(cell, VerticalPlane(tile, up, s), s));
            Quaternion worldRot = tile.transform.rotation * VerticalRotation(up);
            if (undo) Undo.RecordObject(socket.transform, undoName);
            socket.transform.SetPositionAndRotation(worldPos, worldRot);
            if (undo) EditorUtility.SetDirty(socket.transform);

            if (!AutoNamed.IsMatch(socket.name)) return; // 손으로 붙인 이름은 그대로 둔다
            string name = VerticalName(cell, up);
            if (socket.name == name) return;
            if (undo) Undo.RecordObject(socket.gameObject, undoName);
            socket.name = name;
            if (undo) EditorUtility.SetDirty(socket.gameObject);
        }

        // 툴이 붙인 이름: 벽 소켓은 Socket_S0, Socket_N1_L1, 바닥·천장 소켓은 Socket_F0_0(바닥), Socket_C1_0(천장)
        static readonly Regex AutoNamed = new Regex(@"^Socket_([SENW]\d+(_L-?\d+)?(_\d+)?|[FC]\d+_\d+|New)$");

        /// <summary>자리에서 나오는 소켓 이름. 예: Socket_S0, Socket_N1_L1. 같은 이름이 이미 있으면 _2, _3 을 붙인다.</summary>
        static string AutoSocketName(DungeonTile tile, TileSocket socket, TileEdge edge, float along, int level, float cell)
        {
            int index = Mathf.Clamp(Mathf.FloorToInt(along / cell), 0, EdgeCells(edge, tile.footprint) - 1);
            string stem = SlotName(new SocketSlot(edge, index, level, null));
            string name = stem;
            TileSocket[] all = tile.Sockets;
            for (int n = 2; n < 100; n++)
            {
                bool taken = false;
                foreach (TileSocket other in all)
                    if (other != socket && other.name == name) { taken = true; break; }
                if (!taken) break;
                name = stem + "_" + n;
            }
            return name;
        }

        /// <summary>툴이 만든 둘레 벽(Geometry/Walls)이 있고, 다시 만들 수 있는 조각인지. 씬에 놓은 조각(프리팹 인스턴스)은 프리팹에서 고친다.</summary>
        public static bool CanRebuildWalls(DungeonTile tile)
        {
            if (tile == null || tile.transform.Find(GeometryName + "/" + WallsName) == null) return false;
            return EditorUtility.IsPersistent(tile) || !PrefabUtility.IsPartOfPrefabInstance(tile.gameObject);
        }

        /// <summary>
        /// 툴이 만든 둘레 벽(Geometry/Walls)과 위층 소켓 앞 발판(Geometry/Landing_*)을 지우고 지금 소켓 자리에 맞춰 다시 만든다.
        /// 그 벽을 손으로 고친 것은 사라진다. 천장(Geometry/Ceiling)이 있으면 벽 높이에 맞춰 옮긴다. 그 밖의 것은 건드리지 않는다.
        /// </summary>
        public static bool RebuildWalls(DungeonTile tile)
        {
            if (!CanRebuildWalls(tile)) return false;
            return EditTile(tile, (t, undo) => RebuildWallsCore(t, SettingsOf(t), undo));
        }

        /// <summary>열어 둔 조각의 둘레 벽, 발판, 천장을 지금의 겉 크기, 층 수, 소켓 자리에 맞춰 다시 만든다.</summary>
        static bool RebuildWallsCore(DungeonTile t, DungeonGenSettings s, bool undo)
        {
            {
                Transform geometry = t.transform.Find(GeometryName);
                Transform walls = geometry != null ? geometry.Find(WallsName) : null;
                if (s == null || walls == null) return false;

                List<WallOpening> openings = ReadOpenings(t, s);
                float height = WallTop(s, LevelsOf(t, s));

                var old = new List<GameObject>();
                foreach (Transform child in walls) old.Add(child.gameObject);
                foreach (Transform child in geometry)
                    if (child.name.StartsWith(LandingPrefix)) old.Add(child.gameObject);
                foreach (GameObject go in old)
                {
                    if (undo) Undo.DestroyObjectImmediate(go);
                    else Object.DestroyImmediate(go);
                }

                BuildWalls(walls, t.footprint, openings, s, height);
                BuildLandings(geometry, t.footprint, openings, s);
                if (undo)
                {
                    foreach (Transform child in walls) Undo.RegisterCreatedObjectUndo(child.gameObject, "벽 다시 만들기");
                    foreach (Transform child in geometry)
                        if (child.name.StartsWith(LandingPrefix)) Undo.RegisterCreatedObjectUndo(child.gameObject, "벽 다시 만들기");
                }

                foreach (Transform ceiling in geometry)
                {
                    if (ceiling.name != CeilingName) continue;
                    Vector3 p = ceiling.localPosition;
                    float y = CeilingCenterY(s, height);
                    if (Mathf.Abs(p.y - y) > 0.001f)
                    {
                        if (undo) Undo.RecordObject(ceiling, "벽 다시 만들기");
                        ceiling.localPosition = new Vector3(p.x, y, p.z);
                    }
                }
                RebuildSlabs(t, geometry, s, undo);
                return true;
            }
        }

        /// <summary>
        /// 툴이 만든 바닥 판(Geometry/Floor)과 천장 판(Geometry/Ceiling)을 바닥·천장 소켓의 자리에 맞춰 다시 만든다:
        /// 소켓이 있는 칸은 구멍(소켓 너비의 정사각형)을 남기고 네 조각으로, 나머지는 줄마다 한 장으로 만든다. 이름은 그대로 Floor, Ceiling 이다.
        /// 바닥·천장 소켓이 없고 판이 한 장이면 건드리지 않는다 (손으로 고친 판을 지키려고). 소켓을 지워 구멍이 필요 없어지면 한 장으로 되돌린다.
        /// 판이 없는 조각(직접 만든 지형)은 건드리지 않는다. 바꾼 것이 있으면 true.
        /// </summary>
        static bool RebuildSlabs(DungeonTile t, Transform geometry, DungeonGenSettings s, bool undo)
        {
            if (geometry == null || s == null) return false;
            var floorHoles = new List<KeyValuePair<Vector2Int, float>>();
            var ceilingHoles = new List<KeyValuePair<Vector2Int, float>>();
            foreach (TileSocket socket in t.Sockets)
            {
                if (socket.type == null || !socket.type.IsVertical) continue;
                if (!TryReadVertical(t, socket, s, out Vector2Int cell, out bool up, out _)) continue;
                // 겉 크기 밖에 남은 소켓(겉 크기를 줄인 뒤)은 가장 가까운 칸으로 읽히므로, 구멍을 내지 않게 뺀다
                Vector3 p = t.transform.InverseTransformPoint(socket.transform.position);
                if (p.x < 0f || p.z < 0f || p.x > t.footprint.x * s.cellSize || p.z > t.footprint.y * s.cellSize) continue;
                (up ? ceilingHoles : floorHoles).Add(new KeyValuePair<Vector2Int, float>(cell, socket.type.width));
            }
            float wallTop = WallTop(s, LevelsOf(t, s));
            bool floor = RebuildSlab(t, geometry, "Floor", floorHoles, -s.floorThickness * 0.5f, s, s.floorMaterial, undo);
            bool ceiling = RebuildSlab(t, geometry, CeilingName, ceilingHoles, CeilingCenterY(s, wallTop), s, s.wallMaterial, undo);
            return floor || ceiling;
        }

        static bool RebuildSlab(DungeonTile t, Transform geometry, string name, List<KeyValuePair<Vector2Int, float>> holes,
            float centerY, DungeonGenSettings s, Material fallback, bool undo)
        {
            var old = new List<GameObject>();
            foreach (Transform child in geometry)
                if (child.name == name) old.Add(child.gameObject);
            if (old.Count == 0) return false;                       // 판이 없는 조각
            if (holes.Count == 0 && old.Count == 1) return false;   // 한 장 그대로

            var renderer = old[0].GetComponent<MeshRenderer>();
            Material material = renderer != null && renderer.sharedMaterial != null ? renderer.sharedMaterial : fallback;
            float thickness = Mathf.Max(0.01f, s.floorThickness);
            foreach (GameObject go in old)
            {
                if (undo) Undo.DestroyObjectImmediate(go);
                else Object.DestroyImmediate(go);
            }

            int before = geometry.childCount;
            float cell = s.cellSize;
            Vector2Int fp = t.footprint;
            if (holes.Count == 0)
                AddBox(geometry, name, new Vector3(fp.x * cell * 0.5f, centerY, fp.y * cell * 0.5f), new Vector3(fp.x * cell, thickness, fp.y * cell), material);
            else
            {
                for (int z = 0; z < fp.y; z++)
                {
                    int runStart = 0;
                    for (int x = 0; x <= fp.x; x++)
                    {
                        float hole = x < fp.x ? HoleAt(holes, x, z) : 0f;
                        if (x < fp.x && hole <= 0f) continue;
                        // 구멍이 없는 칸이 이어진 곳은 한 장으로
                        if (x > runStart)
                            AddBox(geometry, name, new Vector3((runStart + x) * cell * 0.5f, centerY, (z + 0.5f) * cell),
                                new Vector3((x - runStart) * cell, thickness, cell), material);
                        runStart = x + 1;
                        if (x >= fp.x) break;
                        // 구멍이 있는 칸: 구멍의 남쪽, 북쪽, 서쪽, 동쪽에 한 조각씩
                        float w = Mathf.Min(hole, cell), m = (cell - w) * 0.5f;
                        float x0 = x * cell, z0 = z * cell;
                        AddBox(geometry, name, new Vector3(x0 + cell * 0.5f, centerY, z0 + m * 0.5f), new Vector3(cell, thickness, m), material);
                        AddBox(geometry, name, new Vector3(x0 + cell * 0.5f, centerY, z0 + cell - m * 0.5f), new Vector3(cell, thickness, m), material);
                        AddBox(geometry, name, new Vector3(x0 + m * 0.5f, centerY, z0 + cell * 0.5f), new Vector3(m, thickness, w), material);
                        AddBox(geometry, name, new Vector3(x0 + cell - m * 0.5f, centerY, z0 + cell * 0.5f), new Vector3(m, thickness, w), material);
                    }
                }
            }
            if (undo)
                for (int i = before; i < geometry.childCount; i++)
                    Undo.RegisterCreatedObjectUndo(geometry.GetChild(i).gameObject, "벽 다시 만들기");
            return true;
        }

        static float HoleAt(List<KeyValuePair<Vector2Int, float>> holes, int x, int z)
        {
            float width = 0f;
            foreach (KeyValuePair<Vector2Int, float> hole in holes)
                if (hole.Key.x == x && hole.Key.y == z) width = Mathf.Max(width, hole.Value);
            return width;
        }

        // ───────── 층 수, 겉 크기, 형식 ─────────

        /// <summary>소켓을 놓을 수 있는 층인지: 0(바닥)부터 조각의 층 수 바로 아래까지. 옛 형식의 조각은 층 수가 없어 위쪽을 막지 않는다.</summary>
        public static bool LevelInRange(DungeonTile tile, int level)
            => level >= 0 && tile != null && (tile.IsOldFormat || level < Mathf.Max(1, tile.levels));

        /// <summary>조각 하나가 가질 수 있는 층 수의 최대.</summary>
        public const int MaxLevels = 8;

        /// <summary>겉 크기 한 변의 최대(칸).</summary>
        public const int MaxFootprint = 16;

        /// <summary>층 수가 levels 인 조각에서 툴이 만드는 벽의 윗면 높이(m). 조각의 내용은 이 높이를 넘지 않는다.</summary>
        public static float WallTop(DungeonGenSettings s, int levels)
        {
            return (Mathf.Max(1, levels) - 1) * s.levelHeight + Mathf.Min(s.wallHeight, s.levelHeight);
        }

        /// <summary>
        /// 툴이 만드는 천장 판의 가운데 높이. 위에 다른 조각이 쌓이면 그 조각의 바닥 판이 벽의 윗면 바로 아래에 오므로,
        /// 천장 판은 그 바닥 판의 바로 아래에서 끝나게 둔다 (같은 자리에 두 판이 겹쳐 깜빡이지 않게).
        /// </summary>
        static float CeilingCenterY(DungeonGenSettings s, float wallTop) => wallTop - s.floorThickness * 1.5f;

        /// <summary>벽 소켓이 놓인 가장 높은 층 (0이 바닥). 소켓이 없으면 0.</summary>
        public static int TopSocketLevel(DungeonTile tile, DungeonGenSettings s)
        {
            float levelHeight = s != null ? s.levelHeight : 4f;
            int top = 0;
            foreach (TileSocket socket in tile.Sockets)
            {
                if (IsVertical(tile, socket)) continue; // 바닥·천장 소켓은 조각의 바닥과 맨 위에 놓여 층 수를 따라간다
                top = Mathf.Max(top, Mathf.RoundToInt(tile.transform.InverseTransformPoint(socket.transform.position).y / levelHeight));
            }
            return top;
        }

        /// <summary>
        /// 조각이 차지하는 층 수. 새 형식의 조각은 적어 둔 값, 옛 형식의 조각은 소켓이 놓인 가장 높은 층에서 센다
        /// (옛 형식에는 층 수가 없었다).
        /// </summary>
        public static int LevelsOf(DungeonTile tile, DungeonGenSettings s = null)
        {
            if (tile == null) return 1;
            int bySockets = TopSocketLevel(tile, s ?? SettingsOf(tile)) + 1;
            return tile.IsOldFormat ? bySockets : Mathf.Max(1, tile.levels);
        }

        /// <summary>조각의 내용과 소켓에서 층 수를 잰다: 소켓이 놓인 가장 높은 층과 내용의 높이를 모두 담는 가장 작은 층 수.</summary>
        public static int MeasureLevels(DungeonTile tile, DungeonGenSettings s)
        {
            if (s == null) return 1;
            int levels = TopSocketLevel(tile, s) + 1;
            if (TileValidator.TryContentBounds(tile.transform, out Bounds b))
                levels = Mathf.Max(levels, Mathf.CeilToInt((b.max.y - 0.02f) / s.levelHeight));
            return Mathf.Clamp(levels, 1, MaxLevels);
        }

        /// <summary>
        /// 조각 한 가지 값을 고친다. apply 가 조각의 값을 바꾼다. 열려 있는 조각은 되돌리기(Undo)와 함께, 프리팹 에셋은 저장까지 한다.
        /// 옛 형식의 조각은 고치지 않는다 (먼저 <see cref="UpgradeFormat"/> 으로 옮긴다).
        /// </summary>
        public static bool SetValues(DungeonTile tile, string undoName, System.Action<DungeonTile> apply)
        {
            if (tile == null || tile.IsOldFormat || apply == null) return false;
            return EditTile(tile, (t, undo) =>
            {
                if (undo) Undo.RecordObject(t, undoName);
                apply(t);
                CleanValues(t);
                if (undo) EditorUtility.SetDirty(t);
                return true;
            });
        }

        /// <summary>값을 저장할 수 있는 범위로 다듬는다. 최소가 최대보다 큰 것 같은 어긋남은 그대로 두고 검사가 알린다.</summary>
        static void CleanValues(DungeonTile t)
        {
            t.levels = Mathf.Clamp(t.levels, 1, MaxLevels);
            t.chance = Mathf.Max(0f, t.chance);
            t.minCount = Mathf.Max(0, t.minCount);
            t.maxCount = Mathf.Max(0, t.maxCount);
            t.minDistanceFromStart = Mathf.Max(0, t.minDistanceFromStart);
            t.maxDistanceFromStart = Mathf.Max(0, t.maxDistanceFromStart);
            t.minOpenSockets = Mathf.Max(0, t.minOpenSockets);
            t.maxOpenSockets = Mathf.Max(0, t.maxOpenSockets);
            t.minEntranceLinks = Mathf.Max(0, t.minEntranceLinks);
            t.maxEntranceLinks = Mathf.Max(0, t.maxEntranceLinks);
            t.displayName = (t.displayName ?? "").Trim();
            t.tags = CleanTags(t.tags);
        }

        /// <summary>이름표를 다듬는다: 앞뒤 빈칸을 떼고, 빈 것과 겹치는 것(대소문자 무시)을 뺀다.</summary>
        public static List<string> CleanTags(IEnumerable<string> tags)
        {
            var list = new List<string>();
            if (tags == null) return list;
            foreach (string raw in tags)
            {
                string tag = (raw ?? "").Trim();
                if (tag.Length == 0) continue;
                if (list.Exists(x => string.Equals(x, tag, System.StringComparison.OrdinalIgnoreCase))) continue;
                list.Add(tag);
            }
            return list;
        }

        /// <summary>쉼표로 나눠 적은 이름표를 목록으로 바꾼다.</summary>
        public static List<string> ParseTags(string text) => CleanTags((text ?? "").Split(',', ';', '\n'));

        /// <summary>
        /// index 번째 소켓(<see cref="DungeonTile.Sockets"/> 의 순서)의 값을 고친다 (역할, 확률, 필수 연결 등. 자리와 유형은 따로 고친다).
        /// 조각이 품은 다른 프리팹 안의 소켓은 그 프리팹에서 고친다.
        /// </summary>
        public static bool SetSocketValues(DungeonTile tile, int index, string undoName, System.Action<DungeonTile, TileSocket> apply)
        {
            if (tile == null || apply == null) return false;
            return EditTile(tile, (t, undo) =>
            {
                TileSocket[] sockets = t.Sockets;
                if (index < 0 || index >= sockets.Length || !IsOwnSocket(t, sockets[index])) return false;
                TileSocket socket = sockets[index];
                if (undo) Undo.RecordObject(socket, undoName);
                apply(t, socket);
                socket.chance = Mathf.Max(0f, socket.chance);
                socket.showWhenLinked = CleanObjects(t, socket.showWhenLinked);
                socket.showWhenBlocked = CleanObjects(t, socket.showWhenBlocked);
                if (undo) EditorUtility.SetDirty(socket);
                // 소켓은 소켓 프리팹의 인스턴스다. 바꾼 값을 알려 두지 않으면 저장할 때 빠진다
                if (PrefabUtility.IsPartOfPrefabInstance(socket)) PrefabUtility.RecordPrefabInstancePropertyModifications(socket);
                return true;
            });
        }

        /// <summary>빈 것, 겹치는 것, 조각 밖의 물체를 뺀다.</summary>
        static List<GameObject> CleanObjects(DungeonTile tile, List<GameObject> objects)
        {
            var list = new List<GameObject>();
            if (objects == null) return list;
            foreach (GameObject go in objects)
                if (go != null && go != tile.gameObject && go.transform.IsChildOf(tile.transform) && !list.Contains(go)) list.Add(go);
            return list;
        }

        /// <summary>조각 안의 물체를 가리키는 경로 (조각의 가장 위 오브젝트 기준). 조각 밖이면 null.</summary>
        public static string PathInTile(DungeonTile tile, Transform target)
        {
            if (tile == null || target == null || target == tile.transform || !target.IsChildOf(tile.transform)) return null;
            string path = target.name;
            for (Transform p = target.parent; p != null && p != tile.transform; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        /// <summary>
        /// 소켓의 상태에 따라 켤 수 있는 조각 안의 물체들의 경로. 소켓과 그 아래, 툴이 만든 벽의 낱장은 뺀다.
        /// 깊이 3 까지만 본다 (조각이 품은 프리팹의 안쪽까지 다 늘어놓지 않게).
        /// </summary>
        public static List<string> ToggleCandidates(DungeonTile tile)
        {
            var list = new List<string>();
            if (tile != null) CollectCandidates(tile, tile.transform, 0, list);
            return list;
        }

        static void CollectCandidates(DungeonTile tile, Transform parent, int depth, List<string> list)
        {
            foreach (Transform child in parent)
            {
                if (depth == 0 && (child.name == SocketsName || child.name == MarkersName)) continue;
                if (child.GetComponent<TileSocket>() != null) continue;
                bool toolWalls = depth == 1 && parent.name == GeometryName && child.name == WallsName;
                if (depth > 0 || child.name != GeometryName) list.Add(PathInTile(tile, child));
                if (depth < 2 && !toolWalls) CollectCandidates(tile, child, depth + 1, list);
            }
        }

        /// <summary>
        /// 조각의 층 수를 바꾼다. 툴이 만든 둘레 벽이 있으면 새 높이로 다시 만들고 천장을 옮긴다 (그 벽을 손으로 고친 것은 사라진다).
        /// 소켓이 놓인 층보다 작게는 줄이지 못한다 (error 에 까닭을 적는다).
        /// </summary>
        public static bool SetLevels(DungeonTile tile, int levels, out string error)
        {
            error = null;
            if (tile == null) return false;
            if (tile.IsOldFormat) { error = "옛 형식의 조각입니다. 먼저 조각 형식을 갱신하세요."; return false; }
            levels = Mathf.Clamp(levels, 1, MaxLevels);
            int top = TopSocketLevel(tile, SettingsOf(tile));
            if (levels < top + 1)
            {
                error = $"층 {top}에 소켓이 있어 {levels}층으로 줄일 수 없습니다. 소켓을 먼저 아래층으로 옮기세요.";
                return false;
            }
            return EditTile(tile, (t, undo) =>
            {
                if (t.levels == levels) return false;
                if (undo) Undo.RecordObject(t, "조각의 층 수");
                t.levels = levels;
                if (undo) EditorUtility.SetDirty(t);
                // 천장 소켓은 조각의 맨 위에 놓인다. 층 수가 바뀌면 새 맨 위로 따라간다
                DungeonGenSettings settings = SettingsOf(t);
                if (settings != null)
                    foreach (TileSocket socket in t.Sockets)
                    {
                        if (socket.type == null || !socket.type.IsVertical || !IsOwnSocket(t, socket)) continue;
                        TryReadVertical(t, socket, settings, out Vector2Int cell, out bool up, out _);
                        if (up) PlaceVertical(t, socket, cell, true, settings, undo, "조각의 층 수");
                    }
                bool canRebuild = !PrefabUtility.IsPartOfPrefabInstance(t.gameObject) || EditorUtility.IsPersistent(t);
                if (canRebuild) RebuildWallsCore(t, settings, undo);
                return true;
            });
        }

        /// <summary>
        /// 조각의 겉 크기(칸)를 바꾼다. 원점(남서쪽 모서리)은 그대로 두고 북쪽과 동쪽으로 늘이거나 줄인다.
        /// 북쪽과 동쪽 벽의 소켓은 새 벽으로 따라 옮기고, 새 테두리에 들어가지 않는 소켓은 제자리에 남겨 수를 돌려준다.
        /// 툴이 만든 바닥, 천장, 둘레 벽이 있으면 새 크기로 다시 만든다 (손으로 만든 지형은 건드리지 않는다).
        /// </summary>
        public static ResizeResult SetFootprint(DungeonTile tile, Vector2Int footprint)
        {
            var result = new ResizeResult();
            if (tile == null || tile.IsOldFormat) return result;
            footprint = new Vector2Int(Mathf.Clamp(footprint.x, 1, MaxFootprint), Mathf.Clamp(footprint.y, 1, MaxFootprint));
            EditTile(tile, (t, undo) =>
            {
                DungeonGenSettings s = SettingsOf(t);
                if (s == null || t.footprint == footprint) return false;
                Vector2 oldSize = new Vector2(t.footprint.x * s.cellSize, t.footprint.y * s.cellSize);
                Vector2 newSize = new Vector2(footprint.x * s.cellSize, footprint.y * s.cellSize);

                // 소켓의 자리를 옛 크기 기준으로 먼저 읽어 둔다 (벽 위에 똑바로 놓인 것만)
                var onWall = new List<KeyValuePair<TileSocket, WallOpening>>();
                foreach (TileSocket socket in t.Sockets)
                {
                    if (socket.type == null || !IsOwnSocket(t, socket)) continue;
                    if (!TryReadPlace(t, socket, s.levelHeight, out TileEdge edge, out float along, out int level)) continue;
                    Vector3 p = t.transform.InverseTransformPoint(socket.transform.position);
                    Vector3 wall = EdgePoint(edge, along, 0f, p.y, oldSize);
                    if ((wall - p).sqrMagnitude > 0.02f * 0.02f) continue;
                    onWall.Add(new KeyValuePair<TileSocket, WallOpening>(socket,
                        new WallOpening { edge = edge, along = along, level = level, width = socket.type.width }));
                }

                if (undo) Undo.RecordObject(t, "겉 크기 바꾸기");
                t.footprint = footprint;
                if (undo) EditorUtility.SetDirty(t);

                foreach (TileSocket socket in t.Sockets)
                {
                    if (!IsVertical(t, socket)) continue;
                    Vector3 p = t.transform.InverseTransformPoint(socket.transform.position);
                    if (p.x > newSize.x || p.z > newSize.y) result.strandedSockets++;
                }

                foreach (KeyValuePair<TileSocket, WallOpening> pair in onWall)
                {
                    WallOpening o = pair.Value;
                    if (o.along + o.width * 0.5f > EdgeLength(o.edge, newSize) + 0.001f) { result.strandedSockets++; continue; }
                    if (o.edge != TileEdge.North && o.edge != TileEdge.East) continue; // 남쪽과 서쪽 벽은 제자리다
                    Place(t, pair.Key, o.edge, o.along, o.level, s, undo, "겉 크기 바꾸기");
                    result.movedSockets++;
                }

                Transform geometry = t.transform.Find(GeometryName);
                bool canRebuild = !PrefabUtility.IsPartOfPrefabInstance(t.gameObject) || EditorUtility.IsPersistent(t);
                if (geometry != null && canRebuild)
                {
                    bool floor = ResizeSlab(geometry.Find("Floor"), oldSize, newSize, undo);
                    bool ceiling = ResizeSlab(geometry.Find(CeilingName), oldSize, newSize, undo);
                    bool walls = geometry.Find(WallsName) != null && RebuildWallsCore(t, s, undo);
                    // 구멍이 뚫려 여러 장으로 나뉜 판은 통째로 다시 만든다 (둘레 벽이 없는 조각도)
                    bool slabs = !walls && RebuildSlabs(t, geometry, s, undo);
                    result.rebuilt = floor || ceiling || walls || slabs;
                }
                result.changed = true;
                return true;
            });
            return result;
        }

        /// <summary>툴이 만든 바닥 판이나 천장 판을 새 겉 크기로 맞춘다. 크기가 옛 겉 크기와 다르면 손으로 고친 것으로 보고 두지 않는다.</summary>
        static bool ResizeSlab(Transform slab, Vector2 oldSize, Vector2 newSize, bool undo)
        {
            if (slab == null) return false;
            Vector3 scale = slab.localScale, p = slab.localPosition;
            if (Mathf.Abs(scale.x - oldSize.x) > 0.01f || Mathf.Abs(scale.z - oldSize.y) > 0.01f) return false;
            if (undo) Undo.RecordObject(slab, "겉 크기 바꾸기");
            slab.localScale = new Vector3(newSize.x, scale.y, newSize.y);
            slab.localPosition = new Vector3(newSize.x * 0.5f, p.y, newSize.y * 0.5f);
            return true;
        }

        /// <summary>
        /// 옛 형식의 조각을 지금 형식(<see cref="DungeonTile.CurrentFormat"/>)으로 옮긴다. 새로 생긴 값은 조각에서 재서 채운다:
        /// 층 수는 소켓이 놓인 층과 내용의 높이에서, 최대 개수는 옛 "한 번만"에서. 지형은 건드리지 않는다.
        /// 옮겼으면 true 이고 note 에 무엇을 채웠는지 적는다. 이미 지금 형식이면 false.
        /// </summary>
        public static bool UpgradeFormat(DungeonTile tile, out string note)
        {
            string made = null;
            bool done = EditTile(tile, (t, undo) =>
            {
                if (!t.IsOldFormat) return false;
                DungeonGenSettings s = SettingsOf(t);
                if (undo) Undo.RecordObject(t, "조각 형식 갱신");
                t.levels = MeasureLevels(t, s);
                bool once = t.oncePerDungeon;
                if (once) t.maxCount = 1;
                t.oncePerDungeon = false;
                t.formatVersion = DungeonTile.CurrentFormat;
                CleanValues(t);
                if (undo) EditorUtility.SetDirty(t);
                made = $"층 수 {t.levels}" + (once ? ", 최대 개수 1 (\"한 번만\"을 옮김)" : "");
                if (s != null && TileValidator.TryContentBounds(t.transform, out Bounds b) && b.min.y < -s.floorThickness - 0.02f)
                    made += $", 바닥 판 아래로 {-s.floorThickness - b.min.y:0.##} m 내려간 내용이 있음";
                return true;
            });
            note = made;
            return done;
        }

        /// <summary>구역의 조각 목록에 옛 형식의 조각이 몇 개인지.</summary>
        public static int CountOldFormat(ZoneDefinition zone)
        {
            int n = 0;
            if (zone != null)
                foreach (ZoneTileEntry e in zone.tiles)
                    if (e != null && e.tile != null && e.tile.IsOldFormat) n++;
            return n;
        }

        /// <summary>구역의 옛 형식 조각을 모두 지금 형식으로 옮긴다. 조각마다 "이름: 채운 값" 한 줄을 돌려준다.</summary>
        public static List<string> UpgradeZone(ZoneDefinition zone)
        {
            var notes = new List<string>();
            if (zone == null) return notes;
            foreach (ZoneTileEntry e in zone.tiles)
            {
                if (e == null || e.tile == null || !e.tile.IsOldFormat) continue;
                string name = e.tile.name;
                if (UpgradeFormat(e.tile, out string note)) notes.Add(name + ": " + note);
                else notes.Add(name + ": 옮기지 못했습니다");
            }
            if (notes.Count > 0) AssetDatabase.SaveAssets();
            return notes;
        }

        /// <summary>조각의 소켓에서 벽에 뚫을 자리를 읽는다. 벽 위에 똑바로 놓이지 않은 소켓은 뺀다.</summary>
        static List<WallOpening> ReadOpenings(DungeonTile tile, DungeonGenSettings s)
        {
            var list = new List<WallOpening>();
            foreach (TileSocket socket in tile.Sockets)
            {
                if (socket.type == null) continue;
                if (!TryReadPlace(tile, socket, s.levelHeight, out TileEdge edge, out float along, out int level)) continue;
                list.Add(new WallOpening { edge = edge, along = along, level = level, width = socket.type.width, height = socket.type.height });
            }
            return list;
        }

        static List<WallOpening> ToOpenings(List<SocketSlot> slots, float cell)
        {
            var list = new List<WallOpening>();
            foreach (SocketSlot slot in slots)
            {
                if (slot.type == null) continue;
                list.Add(new WallOpening { edge = slot.edge, along = (slot.index + 0.5f) * cell, level = slot.level, width = slot.type.width, height = slot.type.height });
            }
            return list;
        }

        public static TileEdge NearestEdge(Vector3 local, Vector2 sizeMeters)
        {
            float south = Mathf.Abs(local.z), north = Mathf.Abs(local.z - sizeMeters.y);
            float west = Mathf.Abs(local.x), east = Mathf.Abs(local.x - sizeMeters.x);
            float min = Mathf.Min(Mathf.Min(south, north), Mathf.Min(west, east));
            if (min == south) return TileEdge.South;
            if (min == north) return TileEdge.North;
            return min == west ? TileEdge.West : TileEdge.East;
        }

        // ───────── 안쪽 ─────────

        static void FillTileComponent(DungeonTile tile, DungeonGenSettings s, ZoneDefinition zone, TileKind kind, Vector2Int footprint, string displayName, string description, int levels)
        {
            tile.formatVersion = DungeonTile.CurrentFormat;
            tile.settings = s;
            tile.zone = zone;
            tile.kind = kind;
            tile.footprint = footprint;
            tile.levels = Mathf.Clamp(levels, 1, MaxLevels);
            tile.displayName = (displayName ?? "").Trim();
            tile.description = CleanDescription(description);
            // 특수 조각은 구역 전체라서 던전에 한 번만 놓이고(최대 개수 1), 구역이 가장자리 전용이면 조각도 그렇다
            tile.maxCount = kind == TileKind.Special ? 1 : 0;
            tile.edgeOnly = kind == TileKind.Special && zone.edgeOnly;
        }

        static DungeonTile SaveTile(GameObject root, ZoneDefinition zone, string name)
        {
            string folder = DungeonGenProject.TilesFolder(zone);
            DungeonGenProject.EnsureFolder(folder);
            string path = folder + "/" + name + ".prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path);
            if (saved == null) return null;
            var tile = saved.GetComponent<DungeonTile>();
            AddToZone(zone, tile);
            AssetDatabase.SaveAssets();
            return tile;
        }

        static Transform NewChild(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        static void AddBox(Transform parent, string name, Vector3 center, Vector3 size, Material material)
        {
            if (size.x < 0.001f || size.y < 0.001f || size.z < 0.001f) return;
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = center;
            cube.transform.localScale = size;
            if (material != null) cube.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        /// <summary>변을 따라 [a0, a1], 안쪽으로 [in0, in1], 높이 [y0, y1] 인 상자.</summary>
        static void AddEdgeBox(Transform parent, string name, TileEdge edge, Vector2 size,
            float a0, float a1, float in0, float in1, float y0, float y1, Material material)
        {
            if (a1 - a0 < 0.001f || in1 - in0 < 0.001f || y1 - y0 < 0.001f) return;
            Vector3 center = EdgePoint(edge, (a0 + a1) * 0.5f, (in0 + in1) * 0.5f, (y0 + y1) * 0.5f, size);
            bool alongX = AlongX(edge);
            Vector3 scale = alongX ? new Vector3(a1 - a0, y1 - y0, in1 - in0) : new Vector3(in1 - in0, y1 - y0, a1 - a0);
            AddBox(parent, name, center, scale, material);
        }

        static readonly TileEdge[] AllEdges = { TileEdge.South, TileEdge.East, TileEdge.North, TileEdge.West };

        /// <summary>
        /// 둘레 벽. 벽은 겉 크기 안쪽에 서고, 소켓이 있는 곳은 소켓 크기만큼 뚫는다.
        /// 막힌 곳은 칸 경계에서 나눠 한 칸에 한 장씩 만든다 (칸 단위로 지우거나 바꾸기 쉽게).
        /// </summary>
        static void BuildWalls(Transform parent, Vector2Int footprint, List<WallOpening> openings, DungeonGenSettings s, float height)
        {
            float cell = s.cellSize, t = s.wallThickness;
            Vector2 size = new Vector2(footprint.x * cell, footprint.y * cell);
            var here = new List<WallOpening>();
            var gaps = new List<Vector2>(); // 뚫는 구간 (x 가 시작, y 가 끝). 같은 자리의 위아래층 소켓은 한 구간이 된다
            var inGap = new List<WallOpening>();
            var cuts = new List<float>(); // 뚫는 구간을 세로로 나누는 자리 (소켓의 양쪽 가장자리)
            var used = new Dictionary<int, int>();
            foreach (TileEdge edge in AllEdges)
            {
                // 동·서쪽 벽은 모서리에서 남·북쪽 벽의 두께만큼 줄인다 (모서리가 겹치지 않게)
                float e0 = AlongX(edge) ? 0f : t;
                float e1 = EdgeLength(edge, size) - e0;
                string stem = "Wall_" + EdgeLetter(edge);

                here.Clear();
                foreach (WallOpening o in openings)
                    if (o.edge == edge && o.width > 0.001f) here.Add(o);
                here.Sort((x, y) => (x.along - x.width * 0.5f).CompareTo(y.along - y.width * 0.5f));
                gaps.Clear();
                foreach (WallOpening o in here)
                {
                    float a0 = Mathf.Max(e0, o.along - o.width * 0.5f), a1 = Mathf.Min(e1, o.along + o.width * 0.5f);
                    if (a1 - a0 < 0.001f) continue;
                    if (gaps.Count > 0 && a0 <= gaps[gaps.Count - 1].y + 0.001f)
                        gaps[gaps.Count - 1] = new Vector2(gaps[gaps.Count - 1].x, Mathf.Max(gaps[gaps.Count - 1].y, a1));
                    else gaps.Add(new Vector2(a0, a1));
                }

                used.Clear();
                float cursor = e0;
                for (int g = 0; g <= gaps.Count; g++)
                {
                    float end = g < gaps.Count ? gaps[g].x : e1;
                    // 막힌 구간을 칸 경계에서 나눈다
                    while (end - cursor > 0.001f)
                    {
                        int i = Mathf.FloorToInt((cursor + 0.001f) / cell);
                        float pieceEnd = Mathf.Min(end, (i + 1) * cell);
                        used.TryGetValue(i, out int count);
                        used[i] = count + 1;
                        AddEdgeBox(parent, stem + i + (count > 0 ? "_" + (count + 1) : ""), edge, size, cursor, pieceEnd, 0f, t, 0f, height, s.wallMaterial);
                        cursor = pieceEnd;
                    }
                    if (g == gaps.Count) break;

                    // 뚫는 구간: 소켓의 가장자리마다 세로로 나누고, 나눈 줄마다 소켓이 없는 높이만 채운다.
                    // 같은 층의 소켓이 맞붙어 있거나 위아래층 소켓이 엇갈려 있어도 서로의 자리를 막지 않는다
                    float m0 = gaps[g].x, m1 = gaps[g].y;
                    inGap.Clear();
                    cuts.Clear();
                    cuts.Add(m0);
                    cuts.Add(m1);
                    foreach (WallOpening o in here)
                    {
                        float o0 = o.along - o.width * 0.5f, o1 = o.along + o.width * 0.5f;
                        if (o1 <= m0 + 0.001f || o0 >= m1 - 0.001f) continue;
                        inGap.Add(o);
                        cuts.Add(Mathf.Clamp(o0, m0, m1));
                        cuts.Add(Mathf.Clamp(o1, m0, m1));
                    }
                    inGap.Sort((x, y) => x.level.CompareTo(y.level));
                    cuts.Sort();
                    string gapStem = stem + "_Opening" + (g + 1);
                    int column = 0;
                    for (int c = 0; c + 1 < cuts.Count; c++)
                    {
                        float c0 = cuts[c], c1 = cuts[c + 1];
                        if (c1 - c0 < 0.001f) continue;
                        string columnStem = gapStem + (column > 0 ? "_" + (column + 1) : "");
                        column++;
                        float middle = (c0 + c1) * 0.5f, top = 0f;
                        int part = 0;
                        foreach (WallOpening o in inGap)
                        {
                            if (middle < o.along - o.width * 0.5f || middle > o.along + o.width * 0.5f) continue;
                            float y0 = o.level * s.levelHeight;
                            AddEdgeBox(parent, columnStem + "_Under" + part, edge, size, c0, c1, 0f, t, top, y0, s.wallMaterial);
                            top = Mathf.Max(top, Mathf.Min(y0 + o.height, height));
                            part++;
                        }
                        AddEdgeBox(parent, columnStem + "_Top", edge, size, c0, c1, 0f, t, top, height, s.wallMaterial);
                    }
                    cursor = m1;
                }
            }
        }

        /// <summary>
        /// 위층 소켓 앞의 발판. 소켓 자리의 바닥 높이가 소켓 높이와 같아야 해서 만들어 둔다. 계단이나 경사는 직접 만든다.
        /// 소켓이 걸친 칸 변의 폭만큼 만든다.
        /// </summary>
        static void BuildLandings(Transform geometry, Vector2Int footprint, List<WallOpening> openings, DungeonGenSettings s)
        {
            float cell = s.cellSize, t = s.wallThickness;
            Vector2 size = new Vector2(footprint.x * cell, footprint.y * cell);
            var used = new HashSet<string>();
            foreach (WallOpening o in openings)
            {
                if (o.level <= 0) continue;
                float length = EdgeLength(o.edge, size);
                int first = Mathf.Clamp(Mathf.FloorToInt((o.along - o.width * 0.5f + 0.001f) / cell), 0, EdgeCells(o.edge, footprint) - 1);
                int last = Mathf.Clamp(Mathf.CeilToInt((o.along + o.width * 0.5f - 0.001f) / cell), first + 1, EdgeCells(o.edge, footprint));
                float y = o.level * s.levelHeight;
                string name = LandingPrefix + EdgeLetter(o.edge) + first + "_L" + o.level;
                for (int n = 2; !used.Add(name); n++) name = LandingPrefix + EdgeLetter(o.edge) + first + "_L" + o.level + "_" + n;
                AddEdgeBox(geometry, name, o.edge, size,
                    Mathf.Max(t, first * cell + t), Mathf.Min(length - t, last * cell - t), t, t + s.socketClearDepth,
                    y - s.floorThickness, y, s.floorMaterial);
            }
        }

        static void AddSockets(Transform root, Vector2Int footprint, List<SocketSlot> slots, DungeonGenSettings s)
        {
            Transform parent = NewChild(root, SocketsName);
            foreach (SocketSlot slot in slots)
            {
                if (slot.type == null || slot.type.socketPrefab == null) continue;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(slot.type.socketPrefab, parent);
                go.name = SlotName(slot);
                go.transform.localPosition = SlotPosition(slot, footprint, s.cellSize, s.levelHeight);
                go.transform.localRotation = EdgeRotation(slot.edge);
            }
        }

        /// <summary>플레이어 시작 표식. 프로토타입에 이미 있는 SpawnMarker 를 쓴다.</summary>
        static void AddPlayerStart(Transform root, Vector2 size)
        {
            Transform markers = NewChild(root, MarkersName);
            var go = new GameObject("PlayerStart");
            go.transform.SetParent(markers, false);
            go.transform.localPosition = new Vector3(size.x * 0.5f, 0f, size.y * 0.5f);
            go.AddComponent<SpawnMarker>().kind = SpawnKind.PlayerSpawn;
        }
    }
}
