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
                FillTileComponent(root.AddComponent<DungeonTile>(), s, o.zone, o.kind, o.footprint, o.displayName, o.description);

                Vector2 size = new Vector2(o.footprint.x * s.cellSize, o.footprint.y * s.cellSize);
                int topLevel = 0;
                foreach (SocketSlot slot in o.sockets) topLevel = Mathf.Max(topLevel, slot.level);
                float height = topLevel * s.levelHeight + s.wallHeight;

                Transform geometry = NewChild(root.transform, GeometryName);
                AddBox(geometry, "Floor", new Vector3(size.x * 0.5f, -s.floorThickness * 0.5f, size.y * 0.5f),
                    new Vector3(size.x, s.floorThickness, size.y), s.floorMaterial);
                List<WallOpening> openings = ToOpenings(o.sockets, s.cellSize);
                BuildWalls(NewChild(geometry, WallsName), o.footprint, openings, s, height);
                BuildLandings(geometry, o.footprint, openings, s);
                if (o.ceiling)
                    AddBox(geometry, CeilingName, new Vector3(size.x * 0.5f, height - s.floorThickness * 0.5f, size.y * 0.5f),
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
                FillTileComponent(root.AddComponent<DungeonTile>(), s, o.zone, o.kind, o.footprint, o.displayName, o.description);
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

        // ───────── 만든 조각 고치기 ─────────

        /// <summary>
        /// 조각을 고친다. 열려 있는 조각(씬, 프리팹 편집 화면)은 그 자리에서 되돌리기(Undo)와 함께 고치고,
        /// 프리팹 에셋은 내용을 열어 고친 뒤 저장한다. edit 는 (조각, 되돌리기를 남길지)를 받아 바꾼 것이 있으면 true 를 돌려준다.
        /// </summary>
        public static bool EditTile(DungeonTile tile, System.Func<DungeonTile, bool, bool> edit)
        {
            if (tile == null) return false;
            if (!EditorUtility.IsPersistent(tile)) return edit(tile, true);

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
                Vector2 size = new Vector2(t.footprint.x * s.cellSize, t.footprint.y * s.cellSize);
                along = SnapAlong(along, socket.type.width, EdgeLength(edge, size), s.SocketUnit, s.wallThickness);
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
            if (type == null || type.socketPrefab == null) return -1;
            int added = -1;
            EditTile(tile, (t, undo) =>
            {
                DungeonGenSettings s = SettingsOf(t);
                if (s == null || !FindFreeAlong(t, type, edge, level, s, out float along)) return false;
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
            if (type == null || type.socketPrefab == null || !CanEditSocketList(tile)) return -1;
            int added = -1;
            EditTile(tile, (t, undo) =>
            {
                DungeonGenSettings s = SettingsOf(t);
                if (s == null) return false;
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

                Vector2 size = new Vector2(t.footprint.x * s.cellSize, t.footprint.y * s.cellSize);
                Vector3 p = t.transform.InverseTransformPoint(old.transform.position);
                TileEdge edge = NearestEdge(p, size);
                int level = Mathf.RoundToInt(p.y / s.levelHeight);
                float along = SnapAlong(AlongX(edge) ? p.x : p.z, type.width, EdgeLength(edge, size), s.SocketUnit, s.wallThickness);
                if (OverlapsOther(t, index, edge, along, level, type.width)) return false;

                string keepName = AutoNamed.IsMatch(old.name) ? null : old.name;
                GameObject keepBlocker = old.blockerOverride;
                Transform parent = old.transform.parent;
                int sibling = old.transform.GetSiblingIndex();
                DestroySocket(old, undo, "소켓 유형 바꾸기");
                TileSocket made = NewSocket(t, type, edge, along, level, s, undo, parent, sibling);
                if (keepName != null) made.name = keepName;
                if (keepBlocker != null)
                {
                    made.blockerOverride = keepBlocker;
                    // 소켓은 소켓 프리팹의 인스턴스다. 바꾼 값을 알려 두지 않으면 저장할 때 빠진다
                    if (PrefabUtility.IsPartOfPrefabInstance(made)) PrefabUtility.RecordPrefabInstancePropertyModifications(made);
                }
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
            Place(t, socket, edge, along, level, s, false, "소켓 추가");
            go.name = AutoSocketName(t, socket, edge, along, level, s.cellSize);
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

        static readonly Regex AutoNamed = new Regex(@"^Socket_([SENW]\d+(_L-?\d+)?(_\d+)?|New)$");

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
            return EditTile(tile, (t, undo) =>
            {
                DungeonGenSettings s = SettingsOf(t);
                Transform geometry = t.transform.Find(GeometryName);
                Transform walls = geometry != null ? geometry.Find(WallsName) : null;
                if (s == null || walls == null) return false;

                List<WallOpening> openings = ReadOpenings(t, s);
                int topLevel = 0;
                foreach (WallOpening o in openings) topLevel = Mathf.Max(topLevel, o.level);
                float height = topLevel * s.levelHeight + s.wallHeight;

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

                Transform ceiling = geometry.Find(CeilingName);
                if (ceiling != null)
                {
                    Vector3 p = ceiling.localPosition;
                    float y = height - s.floorThickness * 0.5f;
                    if (Mathf.Abs(p.y - y) > 0.001f)
                    {
                        if (undo) Undo.RecordObject(ceiling, "벽 다시 만들기");
                        ceiling.localPosition = new Vector3(p.x, y, p.z);
                    }
                }
                return true;
            });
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

        static void FillTileComponent(DungeonTile tile, DungeonGenSettings s, ZoneDefinition zone, TileKind kind, Vector2Int footprint, string displayName, string description)
        {
            tile.settings = s;
            tile.zone = zone;
            tile.kind = kind;
            tile.footprint = footprint;
            tile.displayName = displayName ?? "";
            tile.description = CleanDescription(description);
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
