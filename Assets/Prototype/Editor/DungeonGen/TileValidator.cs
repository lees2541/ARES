using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    public enum IssueLevel { Info, Warning, Error }

    /// <summary>검사에서 나온 것 하나. context 를 누르면 그 대상을 가리킨다.</summary>
    public struct TileIssue
    {
        public IssueLevel level;
        public string message;
        public Object context;

        public TileIssue(IssueLevel level, string message, Object context)
        {
            this.level = level; this.message = message; this.context = context;
        }
    }

    /// <summary>
    /// 조각, 구역, 소켓이 규칙(Docs/02_시스템/던전-생성기.md)을 지키는지 검사한다.
    /// 오류는 생성기가 그 조각을 쓸 수 없는 것, 경고는 고치는 편이 좋은 것, 알림은 참고다.
    /// 프리팹 에셋과 열려 있는 조각(씬, 프리팹 편집 화면) 둘 다 검사할 수 있다.
    /// </summary>
    public static class TileValidator
    {
        const float PosTolerance = 0.02f;

        // ───────── 조각 ─────────

        public static List<TileIssue> Validate(DungeonTile tile)
        {
            var issues = new List<TileIssue>();
            if (tile == null) return issues;
            DungeonGenSettings s = tile.settings != null ? tile.settings : DungeonGenProject.Settings;
            if (tile.settings == null)
                issues.Add(new TileIssue(IssueLevel.Warning, "규격이 비어 있다. 관리 창에서 조각을 등록하면 채워진다.", tile));
            if (s == null) return issues;

            float cell = s.cellSize;
            Vector2 size = new Vector2(tile.footprint.x * cell, tile.footprint.y * cell);

            // 구역
            if (tile.zone == null)
                issues.Add(new TileIssue(IssueLevel.Error, "구역이 정해지지 않았다.", tile));
            else
            {
                string path = DungeonGenProject.AssetPathOf(tile.gameObject);
                if (!string.IsNullOrEmpty(path) && !ZoneListsPath(tile.zone, path))
                    issues.Add(new TileIssue(IssueLevel.Warning, $"구역 \"{tile.zone.Label}\"의 조각 목록에 없다. 목록에 없으면 생성기가 쓰지 않는다.", tile.zone));
            }

            // 겉 크기
            if (tile.footprint.x < 1 || tile.footprint.y < 1)
                issues.Add(new TileIssue(IssueLevel.Error, "겉 크기는 가로세로 한 칸 이상이어야 한다.", tile));
            else if (tile.kind != TileKind.Special && !s.IsStandardFootprint(tile.footprint))
                issues.Add(new TileIssue(IssueLevel.Error, $"겉 크기 {tile.footprint.x}x{tile.footprint.y}칸은 규격에 없다. 규격에 없는 크기는 특수 조각만 쓸 수 있다.", tile));

            // 내용이 겉 크기 안에 있는지 (위아래는 자유)
            if (TryContentBounds(tile.transform, out Bounds b))
            {
                float over = Mathf.Max(Mathf.Max(-b.min.x, b.max.x - size.x), Mathf.Max(-b.min.z, b.max.z - size.y));
                if (over > PosTolerance)
                    issues.Add(new TileIssue(IssueLevel.Error, $"내용이 겉 크기 밖으로 {over:0.##} m 나갔다. 벽과 물체는 겉 크기 안쪽에 둔다.", tile));
            }
            else
                issues.Add(new TileIssue(IssueLevel.Warning, "보이는 것이나 콜라이더가 없다.", tile));

            CheckSockets(tile, s, size, issues);
            CheckKind(tile, issues);
            CheckBaking(tile, issues);
            return issues;
        }

        static bool ZoneListsPath(ZoneDefinition zone, string path)
        {
            foreach (ZoneTileEntry e in zone.tiles)
                if (e != null && e.tile != null && AssetDatabase.GetAssetPath(e.tile) == path) return true;
            return false;
        }

        /// <summary>소켓이 놓인 변과 자리를 읽는다. 변을 똑바로 보지 않으면 false.</summary>
        public static bool TryReadSocket(DungeonTile tile, TileSocket socket, out TileEdge edge, out Vector3 local)
        {
            local = tile.transform.InverseTransformPoint(socket.transform.position);
            Vector3 forward = tile.transform.InverseTransformDirection(socket.transform.forward);
            edge = TileEdge.South;
            foreach (TileEdge e in new[] { TileEdge.South, TileEdge.East, TileEdge.North, TileEdge.West })
            {
                if (Vector3.Dot(forward, TileFactory.Outward(e)) > 0.999f) { edge = e; return true; }
            }
            return false;
        }

        /// <summary>
        /// go 가 prefab 을 놓은 것(인스턴스)인지 본다.
        /// 조각을 씬에 놓았거나 조각의 변형(Variant)이면 소켓의 바로 위 원본은 조각 프리팹 안의 소켓이고, 그 위에 소켓 프리팹이 있다.
        /// 그래서 바로 위 원본만 보지 않고 원본을 끝까지 따라 올라가며 찾는다.
        /// </summary>
        static bool IsInstanceOf(GameObject go, GameObject prefab)
        {
            for (GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(go); source != null; source = PrefabUtility.GetCorrespondingObjectFromSource(source))
                if (source == prefab) return true;
            return false;
        }

        static void CheckSockets(DungeonTile tile, DungeonGenSettings s, Vector2 size, List<TileIssue> issues)
        {
            TileSocket[] sockets = tile.Sockets;
            if (sockets.Length == 0)
            {
                issues.Add(new TileIssue(IssueLevel.Error, "소켓이 하나도 없다. 다른 조각과 이을 수 없다.", tile));
                return;
            }

            float cell = s.cellSize;
            var covered = new HashSet<int>();
            var taken = new HashSet<string>();
            List<Bounds> solids = CollectSolids(tile);

            foreach (TileSocket socket in sockets)
            {
                string label = socket.name;
                if (socket.type == null)
                {
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 소켓 유형이 비어 있다.", socket));
                    continue;
                }
                if (socket.type.socketPrefab != null)
                {
                    if (!IsInstanceOf(socket.gameObject, socket.type.socketPrefab))
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{label}: \"{socket.type.Label}\" 소켓 프리팹을 놓은 것이 아니다. 소켓 설정을 바꿔도 따라 바뀌지 않는다.", socket));
                }
                Vector3 scale = socket.transform.lossyScale;
                if (Mathf.Abs(scale.x - 1f) > 0.001f || Mathf.Abs(scale.y - 1f) > 0.001f || Mathf.Abs(scale.z - 1f) > 0.001f)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 소켓의 크기(Scale)를 바꾸면 안 된다. 크기는 관리 창의 소켓 탭에서 정한다.", socket));

                if (!TryReadSocket(tile, socket, out TileEdge edge, out Vector3 p))
                {
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 소켓의 앞(파란 화살표)이 변의 바깥을 똑바로 보지 않는다.", socket));
                    continue;
                }

                bool alongX = edge == TileEdge.South || edge == TileEdge.North;
                float off;
                switch (edge)
                {
                    case TileEdge.South: off = p.z; break;
                    case TileEdge.North: off = p.z - size.y; break;
                    case TileEdge.East: off = p.x - size.x; break;
                    default: off = p.x; break;
                }
                if (Mathf.Abs(off) > PosTolerance)
                {
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 겉 크기의 테두리 위에 있지 않다 ({Mathf.Abs(off):0.##} m 벗어남).", socket));
                    continue;
                }

                // 가로 자리: 소켓이 차지하는 칸 변(들)의 가운데
                int cells = TileFactory.EdgeCells(edge, tile.footprint);
                int span = Mathf.Max(1, Mathf.CeilToInt(socket.type.width / cell - 0.001f));
                float along = alongX ? p.x : p.z;
                float startF = along / cell - span * 0.5f;
                int start = Mathf.RoundToInt(startF);
                if (span > cells)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 소켓(너비 {socket.type.width:0.##} m)이 이 변보다 넓다.", socket));
                else if (Mathf.Abs(startF - start) * cell > PosTolerance || start < 0 || start + span > cells)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 가로 자리가 칸 변의 가운데가 아니다.", socket));
                else
                    for (int i = start; i < start + span; i++) covered.Add((int)edge * 1000 + i);

                // 높이: 층 높이의 배수
                float levelF = p.y / s.levelHeight;
                int level = Mathf.RoundToInt(levelF);
                if (Mathf.Abs(levelF - level) * s.levelHeight > PosTolerance)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 높이 {p.y:0.##} m 는 층 높이({s.levelHeight:0.##} m)의 배수가 아니다.", socket));

                if (!taken.Add((int)edge + ":" + Mathf.RoundToInt(along * 10f) + ":" + level))
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 같은 자리에 소켓이 겹쳐 있다.", socket));

                // 소켓 자리와 그 앞
                var zone = new Bounds();
                Vector3 a = TileFactory.EdgePoint(edge, along - socket.type.width * 0.5f + 0.05f, 0.02f, p.y + 0.05f, size);
                Vector3 c = TileFactory.EdgePoint(edge, along + socket.type.width * 0.5f - 0.05f, s.socketClearDepth, p.y + socket.type.height - 0.05f, size);
                zone.SetMinMax(Vector3.Min(a, c), Vector3.Max(a, c));
                int blocked = 0;
                foreach (Bounds solid in solids)
                    if (solid.Intersects(zone)) blocked++;
                if (blocked > 0)
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{label}: 소켓 자리나 그 앞 {s.socketClearDepth:0.#} m 안에 콜라이더가 {blocked}개 있다. 소켓 앞은 비운다.", socket));
            }

            int total = 2 * (tile.footprint.x + tile.footprint.y);
            int empty = total - covered.Count;
            if (empty > 0 && tile.kind != TileKind.DeadEnd && tile.kind != TileKind.Special)
                issues.Add(new TileIssue(IssueLevel.Info, $"소켓이 없는 칸 변이 {empty}곳 있다. 놓을 수 있는 칸 변에는 되도록 다 둔다 (고리가 늘어난다).", tile));
        }

        static void CheckKind(DungeonTile tile, List<TileIssue> issues)
        {
            TileSocket[] sockets = tile.Sockets;
            int entrance = 0;
            var levels = new HashSet<int>();
            float levelHeight = tile.settings != null ? tile.settings.levelHeight : 4f;
            foreach (TileSocket socket in sockets)
            {
                if (socket.type != null && socket.type.kind == SocketKind.Entrance) entrance++;
                levels.Add(Mathf.RoundToInt(tile.transform.InverseTransformPoint(socket.transform.position).y / levelHeight));
            }

            bool mayHaveEntrance = tile.kind == TileKind.ZoneEntrance || tile.kind == TileKind.Special;
            if (entrance > 0 && !mayHaveEntrance)
                issues.Add(new TileIssue(IssueLevel.Error, "출입 소켓은 \"구역 입구\" 조각과 \"특수\" 조각에만 둔다.", tile));
            if (entrance == 0 && tile.kind == TileKind.ZoneEntrance)
                issues.Add(new TileIssue(IssueLevel.Error, "\"구역 입구\" 조각에는 출입 소켓이 있어야 한다.", tile));
            if (entrance == 0 && tile.kind == TileKind.Special && sockets.Length > 0)
                issues.Add(new TileIssue(IssueLevel.Warning, "\"특수\" 조각에 출입 소켓이 없다. 기본 구역과 이으려면 출입 소켓이 필요하다.", tile));
            if (tile.kind == TileKind.DeadEnd && sockets.Length != 1)
                issues.Add(new TileIssue(IssueLevel.Error, $"\"막다른 방\"은 소켓이 하나여야 한다 (지금 {sockets.Length}개).", tile));
            if (tile.kind == TileKind.LevelChange && levels.Count < 2)
                issues.Add(new TileIssue(IssueLevel.Warning, "\"층 이동\" 조각인데 소켓이 모두 같은 층에 있다.", tile));
            if (tile.kind != TileKind.LevelChange && tile.kind != TileKind.Special && levels.Count > 1)
                issues.Add(new TileIssue(IssueLevel.Info, "소켓이 서로 다른 층에 있다. 층을 오가는 조각이면 종류를 \"층 이동\"으로 둔다.", tile));

            if (tile.kind == TileKind.Start)
            {
                bool found = false;
                foreach (SpawnMarker m in tile.GetComponentsInChildren<SpawnMarker>(true))
                    if (m.kind == SpawnKind.PlayerSpawn) found = true;
                if (!found)
                    issues.Add(new TileIssue(IssueLevel.Error, "\"시작\" 조각에 플레이어 시작 표식(SpawnMarker, PlayerSpawn)이 없다.", tile));
            }
        }

        static void CheckBaking(DungeonTile tile, List<TileIssue> issues)
        {
            bool anyCollider = false;
            foreach (Collider c in tile.GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger && !UnderSocket(c.transform)) { anyCollider = true; break; }
            if (!anyCollider)
                issues.Add(new TileIssue(IssueLevel.Warning, "콜라이더가 없다. 바닥, 벽, 큰 물건에는 콜라이더를 둔다.", tile));

            foreach (Light light in tile.GetComponentsInChildren<Light>(true))
                if (light.lightmapBakeType != LightmapBakeType.Realtime)
                {
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{light.name}: 굽는 조명이다. 조각의 조명은 실시간(Realtime)만 쓴다.", light));
                    break;
                }

            foreach (Component c in tile.GetComponentsInChildren<Component>(true))
                if (c != null && c.GetType().Name == "NavMeshSurface")
                {
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{c.name}: NavMeshSurface 가 있다. NavMesh 는 조각에 굽지 않고 던전을 만든 뒤 한 번에 굽는다.", c));
                    break;
                }
        }

        // ───────── 크기 재기 ─────────

        static readonly Vector3[] corners = new Vector3[8];

        /// <summary>
        /// root 기준으로 내용(메시와 상자 콜라이더)이 차지하는 범위. 소켓의 반투명 상자는 뺀다.
        /// 프리팹 에셋에도 쓸 수 있다. 돌려 놓은 물체는 넉넉하게 잡힌다.
        /// </summary>
        public static bool TryContentBounds(Transform root, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            Matrix4x4 toRoot = root.worldToLocalMatrix;
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || UnderSocket(mf.transform)) continue;
                Encapsulate(ref bounds, ref any, toRoot * mf.transform.localToWorldMatrix, mf.sharedMesh.bounds);
            }
            foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (UnderSocket(smr.transform)) continue;
                Encapsulate(ref bounds, ref any, toRoot * smr.transform.localToWorldMatrix, smr.localBounds);
            }
            foreach (BoxCollider box in root.GetComponentsInChildren<BoxCollider>(true))
            {
                if (UnderSocket(box.transform)) continue;
                Encapsulate(ref bounds, ref any, toRoot * box.transform.localToWorldMatrix, new Bounds(box.center, box.size));
            }
            return any;
        }

        /// <summary>조각 기준으로 본 단단한 것(상자 콜라이더)의 범위들. 소켓 앞이 비었는지 볼 때 쓴다.</summary>
        static List<Bounds> CollectSolids(DungeonTile tile)
        {
            var list = new List<Bounds>();
            Matrix4x4 toRoot = tile.transform.worldToLocalMatrix;
            foreach (BoxCollider box in tile.GetComponentsInChildren<BoxCollider>(true))
            {
                if (box.isTrigger || UnderSocket(box.transform)) continue;
                var b = new Bounds();
                bool any = false;
                Encapsulate(ref b, ref any, toRoot * box.transform.localToWorldMatrix, new Bounds(box.center, box.size));
                list.Add(b);
            }
            return list;
        }

        /// <summary>소켓 프리팹에 딸린 것인지. 프리팹 에셋은 꺼진 것으로 취급돼 GetComponentInParent 가 못 찾으므로 직접 올라간다.</summary>
        static bool UnderSocket(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.GetComponent<TileSocket>() != null) return true;
            return false;
        }

        static void Encapsulate(ref Bounds total, ref bool any, Matrix4x4 m, Bounds local)
        {
            Vector3 min = local.min, max = local.max;
            corners[0] = new Vector3(min.x, min.y, min.z); corners[1] = new Vector3(max.x, min.y, min.z);
            corners[2] = new Vector3(min.x, max.y, min.z); corners[3] = new Vector3(max.x, max.y, min.z);
            corners[4] = new Vector3(min.x, min.y, max.z); corners[5] = new Vector3(max.x, min.y, max.z);
            corners[6] = new Vector3(min.x, max.y, max.z); corners[7] = new Vector3(max.x, max.y, max.z);
            for (int i = 0; i < 8; i++)
            {
                Vector3 p = m.MultiplyPoint3x4(corners[i]);
                if (!any) { total = new Bounds(p, Vector3.zero); any = true; }
                else total.Encapsulate(p);
            }
        }

        // ───────── 구역, 던전, 소켓 ─────────

        /// <summary>구역의 설정과 조각 목록을 검사한다. 조각 하나하나의 검사는 넣지 않는다.</summary>
        public static List<TileIssue> ValidateZone(DungeonDefinition dungeon, ZoneDefinition zone)
        {
            var issues = new List<TileIssue>();
            if (zone == null) return issues;
            string z = $"구역 \"{zone.Label}\"";

            if (zone.minEntrances > zone.maxEntrances)
                issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 출입구 수의 최소가 최대보다 크다.", zone));
            if (zone.zoneType == ZoneType.Base && zone.edgeOnly)
                issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 기본 구역은 가장자리 전용이 될 수 없다.", zone));

            int start = 0, entrance = 0, special = 0, count = 0;
            var listed = new HashSet<string>();
            for (int i = 0; i < zone.tiles.Count; i++)
            {
                ZoneTileEntry e = zone.tiles[i];
                if (e == null || e.tile == null)
                {
                    issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 조각 목록의 {i + 1}번째 줄이 비어 있다 (지워진 조각).", zone));
                    continue;
                }
                count++;
                listed.Add(AssetDatabase.GetAssetPath(e.tile));
                if (e.tile.zone != zone)
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 조각 \"{e.tile.name}\"에 적힌 구역이 이 구역이 아니다.", e.tile));
                if (e.mainWeight < 0f || e.branchWeight < 0f)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 조각 \"{e.tile.name}\"의 가중치가 음수다.", zone));
                if (e.tile.kind == TileKind.Start) start++;
                if (e.tile.kind == TileKind.ZoneEntrance) entrance++;
                if (e.tile.kind == TileKind.Special) special++;
            }

            string folder = DungeonGenProject.TilesFolder(zone);
            if (AssetDatabase.IsValidFolder(folder))
                foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (go != null && go.GetComponent<DungeonTile>() != null && !listed.Contains(path))
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 폴더에 있는 조각 \"{go.name}\"이 목록에 없다. 목록에 없으면 생성기가 쓰지 않는다.", go));
                }

            if (count == 0)
            {
                issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 아직 조각이 없다.", zone));
                return issues;
            }
            switch (zone.zoneType)
            {
                case ZoneType.Base:
                    if (start == 0)
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: \"시작\" 조각이 없다. 입장 지점이 될 조각이 필요하다.", zone));
                    if (entrance == 0 && dungeon != null && HasOtherZones(dungeon, zone))
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: \"구역 입구\" 조각이 없다. 다른 구역을 붙일 자리에 놓을 조각이 필요하다.", zone));
                    break;
                case ZoneType.Theme:
                    if (entrance == 0)
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: \"구역 입구\" 조각이 없다. 기본 구역과 이어질 조각이 필요하다.", zone));
                    break;
                case ZoneType.Special:
                    if (special == 0)
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: \"특수\" 조각이 없다. 특수 구역은 조각 하나가 구역 전체다.", zone));
                    if (special != count)
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 특수 구역에 \"특수\"가 아닌 조각이 있다.", zone));
                    break;
            }
            return issues;
        }

        static bool HasOtherZones(DungeonDefinition dungeon, ZoneDefinition self)
        {
            foreach (ZoneDefinition z in dungeon.zones)
                if (z != null && z != self) return true;
            return false;
        }

        public static List<TileIssue> ValidateDungeon(DungeonDefinition dungeon)
        {
            var issues = new List<TileIssue>();
            if (dungeon == null) return issues;
            int baseZones = 0;
            foreach (ZoneDefinition z in DungeonGenProject.Zones(dungeon))
                if (z.zoneType == ZoneType.Base) baseZones++;
            if (baseZones != 1)
                issues.Add(new TileIssue(IssueLevel.Error, $"던전 \"{dungeon.Label}\": 기본 구역은 하나여야 한다 (지금 {baseZones}개).", dungeon));
            return issues;
        }

        public static List<TileIssue> ValidateSocket(SocketType socket)
        {
            var issues = new List<TileIssue>();
            if (socket == null) return issues;
            string n = $"소켓 \"{socket.Label}\"";
            DungeonGenSettings s = DungeonGenProject.Settings;
            if (socket.width <= 0f || socket.height <= 0f)
                issues.Add(new TileIssue(IssueLevel.Error, $"{n}: 너비와 높이는 0보다 커야 한다.", socket));
            if (socket.socketPrefab == null)
                issues.Add(new TileIssue(IssueLevel.Error, $"{n}: 소켓 프리팹이 없다. 소켓 탭에서 \"바꾼 내용 적용\"을 누르면 만들어진다.", socket));
            else if (!SocketAssetsUpToDate(socket))
                issues.Add(new TileIssue(IssueLevel.Warning, $"{n}: 설정을 바꾼 뒤 적용하지 않았다. 소켓 탭에서 \"바꾼 내용 적용\"을 누른다.", socket));
            if (socket.blockerPrefab == null)
                issues.Add(new TileIssue(IssueLevel.Warning, $"{n}: 어디와도 이어지지 않을 때 놓을 프리팹이 비어 있다.", socket));
            if (s != null && socket.height > s.wallHeight)
                issues.Add(new TileIssue(IssueLevel.Warning, $"{n}: 높이가 기본 벽 높이({s.wallHeight:0.##} m)보다 높다.", socket));
            return issues;
        }

        /// <summary>소켓 프리팹의 반투명 상자가 소켓 유형의 크기와 같은지.</summary>
        public static bool SocketAssetsUpToDate(SocketType socket)
        {
            if (socket.socketPrefab == null) return false;
            Transform visual = socket.socketPrefab.transform.Find(TileSocket.VisualName);
            if (visual == null) return false;
            Vector3 scale = visual.localScale;
            if (Mathf.Abs(scale.x - socket.width) > 0.001f || Mathf.Abs(scale.y - socket.height) > 0.001f) return false;
            var renderer = visual.GetComponent<MeshRenderer>();
            if (renderer == null || renderer.sharedMaterial == null) return false;
            Material mat = renderer.sharedMaterial;
            Color c = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : (mat.HasProperty("_Color") ? mat.GetColor("_Color") : socket.color);
            return Mathf.Abs(c.r - socket.color.r) + Mathf.Abs(c.g - socket.color.g) + Mathf.Abs(c.b - socket.color.b) + Mathf.Abs(c.a - socket.color.a) < 0.01f;
        }

        /// <summary>규격, 소켓, 던전의 구역과 조각을 전부 검사한다.</summary>
        public static List<TileIssue> ValidateAll(DungeonDefinition dungeon)
        {
            var issues = new List<TileIssue>();
            foreach (SocketType socket in DungeonGenProject.Sockets()) issues.AddRange(ValidateSocket(socket));
            if (dungeon == null) return issues;
            issues.AddRange(ValidateDungeon(dungeon));
            foreach (ZoneDefinition zone in DungeonGenProject.Zones(dungeon))
            {
                issues.AddRange(ValidateZone(dungeon, zone));
                foreach (ZoneTileEntry e in zone.tiles)
                {
                    if (e == null || e.tile == null) continue;
                    foreach (TileIssue issue in Validate(e.tile))
                        issues.Add(new TileIssue(issue.level, e.tile.name + " · " + issue.message, issue.context));
                }
            }
            return issues;
        }

        public static IssueLevel? Worst(List<TileIssue> issues)
        {
            IssueLevel? worst = null;
            foreach (TileIssue i in issues)
                if (worst == null || i.level > worst.Value) worst = i.level;
            return worst;
        }
    }
}
