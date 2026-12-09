using System.Collections.Generic;
using System.IO;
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

    /// <summary>"조각 생성"에 넣는 값.</summary>
    public class TileCreateOptions
    {
        public ZoneDefinition zone;
        public TileKind kind = TileKind.Room;
        public Vector2Int footprint = new Vector2Int(1, 1);
        public string displayName;
        public List<SocketSlot> sockets = new List<SocketSlot>();
        public bool ceiling;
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
                FillTileComponent(root.AddComponent<DungeonTile>(), s, o.zone, o.kind, o.footprint, o.displayName);

                Vector2 size = new Vector2(o.footprint.x * s.cellSize, o.footprint.y * s.cellSize);
                int topLevel = 0;
                foreach (SocketSlot slot in o.sockets) topLevel = Mathf.Max(topLevel, slot.level);
                float height = topLevel * s.levelHeight + s.wallHeight;

                Transform geometry = NewChild(root.transform, GeometryName);
                AddBox(geometry, "Floor", new Vector3(size.x * 0.5f, -s.floorThickness * 0.5f, size.y * 0.5f),
                    new Vector3(size.x, s.floorThickness, size.y), s.floorMaterial);
                BuildWalls(NewChild(geometry, "Walls"), o.footprint, o.sockets, s, height);
                BuildLandings(geometry, o.footprint, o.sockets, s);
                if (o.ceiling)
                    AddBox(geometry, "Ceiling", new Vector3(size.x * 0.5f, height - s.floorThickness * 0.5f, size.y * 0.5f),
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
                FillTileComponent(root.AddComponent<DungeonTile>(), s, o.zone, o.kind, o.footprint, o.displayName);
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

        // ───────── 열려 있는 조각 고치기 ─────────

        /// <summary>
        /// 씬이나 프리팹 편집 화면에 열려 있는 조각의 소켓을 가장 가까운 올바른 자리로 옮긴다
        /// (가장 가까운 변, 칸 변의 가운데, 층 높이의 배수, 바깥을 보는 방향). 옮긴 소켓의 수를 돌려준다.
        /// </summary>
        public static int SnapSockets(DungeonTile tile)
        {
            DungeonGenSettings s = tile.settings != null ? tile.settings : DungeonGenProject.Settings;
            float cell = s != null ? s.cellSize : 8f;
            float levelHeight = s != null ? s.levelHeight : 4f;
            Vector2 size = new Vector2(tile.footprint.x * cell, tile.footprint.y * cell);
            int moved = 0;
            foreach (TileSocket socket in tile.Sockets)
            {
                Vector3 p = tile.transform.InverseTransformPoint(socket.transform.position);
                TileEdge edge = NearestEdge(p, size);
                bool alongX = edge == TileEdge.South || edge == TileEdge.North;
                int cells = EdgeCells(edge, tile.footprint);
                int span = socket.type != null ? Mathf.Clamp(Mathf.CeilToInt(socket.type.width / cell - 0.001f), 1, cells) : 1;
                float along = alongX ? p.x : p.z;
                int start = Mathf.Clamp(Mathf.RoundToInt(along / cell - span * 0.5f), 0, cells - span);
                float y = Mathf.Round(p.y / levelHeight) * levelHeight;
                Vector3 target = EdgePoint(edge, (start + span * 0.5f) * cell, 0f, y, size);
                Vector3 worldPos = tile.transform.TransformPoint(target);
                Quaternion worldRot = tile.transform.rotation * EdgeRotation(edge);
                if ((socket.transform.position - worldPos).sqrMagnitude < 1e-8f && Quaternion.Angle(socket.transform.rotation, worldRot) < 0.01f)
                    continue;
                Undo.RecordObject(socket.transform, "소켓 자리 맞추기");
                socket.transform.SetPositionAndRotation(worldPos, worldRot);
                EditorUtility.SetDirty(socket.transform);
                moved++;
            }
            return moved;
        }

        /// <summary>열려 있는 조각에 소켓 하나를 더한다. 벽은 뚫지 않으므로 그 자리의 벽은 직접 고친다.</summary>
        public static TileSocket AddSocket(DungeonTile tile, SocketSlot slot)
        {
            if (slot.type == null || slot.type.socketPrefab == null) return null;
            DungeonGenSettings s = tile.settings != null ? tile.settings : DungeonGenProject.Settings;
            float cell = s != null ? s.cellSize : 8f;
            float levelHeight = s != null ? s.levelHeight : 4f;
            Transform parent = tile.transform.Find(SocketsName);
            if (parent == null)
            {
                parent = NewChild(tile.transform, SocketsName);
                Undo.RegisterCreatedObjectUndo(parent.gameObject, "소켓 추가");
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(slot.type.socketPrefab, parent);
            go.name = SlotName(slot);
            go.transform.localPosition = parent.InverseTransformPoint(
                tile.transform.TransformPoint(SlotPosition(slot, tile.footprint, cell, levelHeight)));
            go.transform.rotation = tile.transform.rotation * EdgeRotation(slot.edge);
            Undo.RegisterCreatedObjectUndo(go, "소켓 추가");
            return go.GetComponent<TileSocket>();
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

        static void FillTileComponent(DungeonTile tile, DungeonGenSettings s, ZoneDefinition zone, TileKind kind, Vector2Int footprint, string displayName)
        {
            tile.settings = s;
            tile.zone = zone;
            tile.kind = kind;
            tile.footprint = footprint;
            tile.displayName = displayName ?? "";
            // 특수 조각은 구역 전체라서 던전에 한 번만 놓이고, 구역이 가장자리 전용이면 조각도 그렇다
            tile.oncePerDungeon = kind == TileKind.Special;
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
            bool alongX = edge == TileEdge.South || edge == TileEdge.North;
            Vector3 scale = alongX ? new Vector3(a1 - a0, y1 - y0, in1 - in0) : new Vector3(in1 - in0, y1 - y0, a1 - a0);
            AddBox(parent, name, center, scale, material);
        }

        static readonly TileEdge[] AllEdges = { TileEdge.South, TileEdge.East, TileEdge.North, TileEdge.West };

        /// <summary>둘레 벽. 칸 변마다 한 장씩 만들고, 소켓이 있는 칸 변은 소켓 크기만큼 뚫는다. 벽은 겉 크기 안쪽에 선다.</summary>
        static void BuildWalls(Transform parent, Vector2Int footprint, List<SocketSlot> slots, DungeonGenSettings s, float height)
        {
            float cell = s.cellSize, t = s.wallThickness;
            Vector2 size = new Vector2(footprint.x * cell, footprint.y * cell);
            var here = new List<SocketSlot>();
            foreach (TileEdge edge in AllEdges)
            {
                int cells = EdgeCells(edge, footprint);
                bool alongX = edge == TileEdge.South || edge == TileEdge.North;
                for (int i = 0; i < cells; i++)
                {
                    // 동·서쪽 벽은 모서리에서 남·북쪽 벽의 두께만큼 줄인다 (모서리가 겹치지 않게)
                    float a0 = i * cell + (!alongX && i == 0 ? t : 0f);
                    float a1 = (i + 1) * cell - (!alongX && i == cells - 1 ? t : 0f);
                    string stem = "Wall_" + EdgeLetter(edge) + i;

                    here.Clear();
                    foreach (SocketSlot slot in slots)
                        if (slot.edge == edge && slot.index == i && slot.type != null) here.Add(slot);
                    if (here.Count == 0)
                    {
                        AddEdgeBox(parent, stem, edge, size, a0, a1, 0f, t, 0f, height, s.wallMaterial);
                        continue;
                    }

                    here.Sort((x, y) => x.level.CompareTo(y.level));
                    float c = (i + 0.5f) * cell;
                    float widest = 0f;
                    foreach (SocketSlot slot in here) widest = Mathf.Max(widest, slot.type.width);
                    widest = Mathf.Min(widest, a1 - a0);
                    float m0 = c - widest * 0.5f, m1 = c + widest * 0.5f;

                    AddEdgeBox(parent, stem + "_A", edge, size, a0, m0, 0f, t, 0f, height, s.wallMaterial);
                    AddEdgeBox(parent, stem + "_B", edge, size, m1, a1, 0f, t, 0f, height, s.wallMaterial);

                    float cursor = 0f;
                    for (int k = 0; k < here.Count; k++)
                    {
                        SocketSlot slot = here[k];
                        float y0 = slot.level * s.levelHeight;
                        float y1 = Mathf.Min(y0 + slot.type.height, height);
                        float half = Mathf.Min(slot.type.width, widest) * 0.5f;
                        AddEdgeBox(parent, stem + "_Under" + k, edge, size, m0, m1, 0f, t, cursor, y0, s.wallMaterial);
                        AddEdgeBox(parent, stem + "_SideA" + k, edge, size, m0, c - half, 0f, t, y0, y1, s.wallMaterial);
                        AddEdgeBox(parent, stem + "_SideB" + k, edge, size, c + half, m1, 0f, t, y0, y1, s.wallMaterial);
                        cursor = Mathf.Max(cursor, y1);
                    }
                    AddEdgeBox(parent, stem + "_Top", edge, size, m0, m1, 0f, t, cursor, height, s.wallMaterial);
                }
            }
        }

        /// <summary>위층 소켓 앞의 발판. 소켓 자리의 바닥 높이가 소켓 높이와 같아야 해서 만들어 둔다. 계단이나 경사는 직접 만든다.</summary>
        static void BuildLandings(Transform geometry, Vector2Int footprint, List<SocketSlot> slots, DungeonGenSettings s)
        {
            float cell = s.cellSize, t = s.wallThickness;
            Vector2 size = new Vector2(footprint.x * cell, footprint.y * cell);
            foreach (SocketSlot slot in slots)
            {
                if (slot.level <= 0 || slot.type == null) continue;
                float y = slot.level * s.levelHeight;
                AddEdgeBox(geometry, "Landing_" + EdgeLetter(slot.edge) + slot.index + "_L" + slot.level, slot.edge, size,
                    slot.index * cell + t, (slot.index + 1) * cell - t, t, t + s.socketClearDepth,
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
