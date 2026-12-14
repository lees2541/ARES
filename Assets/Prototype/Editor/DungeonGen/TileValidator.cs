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
                issues.Add(new TileIssue(IssueLevel.Warning, "규격이 연결되지 않았습니다. 관리 창에서 등록하면 연결됩니다.", tile));
            if (s == null) return issues;

            float cell = s.cellSize;
            Vector2 size = new Vector2(tile.footprint.x * cell, tile.footprint.y * cell);

            // 구역
            if (tile.zone == null)
                issues.Add(new TileIssue(IssueLevel.Error, "구역이 지정되지 않았습니다.", tile));
            else
            {
                string path = DungeonGenProject.AssetPathOf(tile.gameObject);
                if (!string.IsNullOrEmpty(path) && !ZoneListsPath(tile.zone, path))
                    issues.Add(new TileIssue(IssueLevel.Warning, $"구역 \"{tile.zone.Label}\"의 조각 목록에 없습니다. 목록에 올려야 던전에 쓰입니다.", tile.zone));
            }

            // 형식
            if (tile.IsOldFormat)
                issues.Add(new TileIssue(IssueLevel.Warning, "옛 형식의 조각입니다. 조각 표 위의 \"조각 형식 갱신\"을 누르면 층 수 같은 새 값이 채워집니다.", tile));

            // 겉 크기: 칸의 배수면 자유다 (프리셋은 고르기 쉽게 둔 것)
            if (tile.footprint.x < 1 || tile.footprint.y < 1)
                issues.Add(new TileIssue(IssueLevel.Error, "겉 크기는 가로세로 1칸 이상이어야 합니다.", tile));
            else if (tile.footprint.x > TileFactory.MaxFootprint || tile.footprint.y > TileFactory.MaxFootprint)
                issues.Add(new TileIssue(IssueLevel.Error, $"겉 크기는 한 변이 {TileFactory.MaxFootprint}칸을 넘을 수 없습니다.", tile));

            // 내용이 겉 크기와 층 수 안에 있는지
            int levels = TileFactory.LevelsOf(tile, s);
            if (TryContentBounds(tile.transform, out Bounds b))
            {
                float over = Mathf.Max(Mathf.Max(-b.min.x, b.max.x - size.x), Mathf.Max(-b.min.z, b.max.z - size.y));
                if (over > PosTolerance)
                    issues.Add(new TileIssue(IssueLevel.Error, $"내용이 겉 크기 밖으로 {over:0.##} m 나갔습니다. 벽과 물체를 겉 크기 안쪽으로 옮기세요.", tile));
                // 높이는 새 형식의 조각만 본다 (옛 형식에는 층 수가 없다)
                if (!tile.IsOldFormat)
                {
                    float top = levels * s.levelHeight;
                    if (b.max.y - top > PosTolerance)
                        issues.Add(new TileIssue(IssueLevel.Error,
                            $"내용이 층 수({levels}층, {top:0.##} m)보다 {b.max.y - top:0.##} m 높습니다. 층 수를 늘리거나 내용을 낮추세요.", tile));
                    if (-s.floorThickness - b.min.y > PosTolerance)
                        issues.Add(new TileIssue(IssueLevel.Error,
                            $"내용이 바닥 판 아래로 {-s.floorThickness - b.min.y:0.##} m 내려갔습니다. 꺼진 바닥은 층 수를 늘리고 소켓을 위층에 두어 만드세요.", tile));
                }
            }
            else
                issues.Add(new TileIssue(IssueLevel.Warning, "조각이 비어 있습니다. 메시와 콜라이더가 없습니다.", tile));

            CheckSockets(tile, s, size, issues);
            CheckKind(tile, issues);
            if (!tile.IsOldFormat) CheckValues(tile, s, levels, issues);
            CheckBaking(tile, issues);
            return issues;
        }

        /// <summary>새 형식의 조각에 적는 값(층 수, 등장, 배치 조건, 소켓 수, 소켓마다의 값)이 서로 어긋나지 않는지 본다.</summary>
        static void CheckValues(DungeonTile tile, DungeonGenSettings s, int levels, List<TileIssue> issues)
        {
            if (tile.levels < 1 || tile.levels > TileFactory.MaxLevels)
                issues.Add(new TileIssue(IssueLevel.Error, $"층 수는 1에서 {TileFactory.MaxLevels} 사이여야 합니다 (지금 {tile.levels}).", tile));
            if (tile.chance < 0f)
                issues.Add(new TileIssue(IssueLevel.Error, "확률은 0 이상이어야 합니다.", tile));
            if (tile.maxCount > 0 && tile.minCount > tile.maxCount)
                issues.Add(new TileIssue(IssueLevel.Error, $"최소 개수({tile.minCount})가 최대 개수({tile.maxCount})보다 큽니다.", tile));
            if (tile.minCount > 0 && tile.chance <= 0f)
                issues.Add(new TileIssue(IssueLevel.Error, "최소 개수가 있는데 확률이 0입니다. 놓일 수 없습니다.", tile));
            if (tile.maxDistanceFromStart > 0 && tile.minDistanceFromStart > tile.maxDistanceFromStart)
                issues.Add(new TileIssue(IssueLevel.Error, "시작에서의 거리의 최소가 최대보다 큽니다.", tile));
            if (tile.kind == TileKind.Start && (tile.minDistanceFromStart > 0 || tile.maxDistanceFromStart > 0))
                issues.Add(new TileIssue(IssueLevel.Warning, "\"시작\" 조각에는 시작에서의 거리 조건이 쓰이지 않습니다.", tile));
            if (tile.noRepeatTag && (tile.tags == null || tile.tags.Count == 0))
                issues.Add(new TileIssue(IssueLevel.Info, "\"같은 이름표가 연달아 놓이지 않음\"을 켰는데 이름표가 없습니다.", tile));
            if (!Mathf.Approximately(tile.repeatTagWeight, 1f) && (tile.tags == null || tile.tags.Count == 0))
                issues.Add(new TileIssue(IssueLevel.Info, "\"같은 이름표\"의 연달아 배수를 바꿨는데 이름표가 없습니다.", tile));
            // 생성기는 최소 개수를 채우려고 통로, 방, 막다른 방, 층 이동 조각만 더 놓는다
            if (tile.kind == TileKind.Start && tile.minCount > 1)
                issues.Add(new TileIssue(IssueLevel.Error, "\"시작\" 조각은 던전에 하나만 놓입니다. 최소 개수를 1 이하로 두세요.", tile));
            if ((tile.kind == TileKind.ZoneEntrance || tile.kind == TileKind.Special || tile.kind == TileKind.Antechamber) && tile.minCount > 0)
                issues.Add(new TileIssue(IssueLevel.Warning, "\"구역 입구\", \"특수\", \"중개 방\" 조각은 최소 개수를 채우려고 더 놓지 않습니다. 못 채운 던전은 문제로 적히고 다시 만들어집니다.", tile));

            TileSocket[] sockets = tile.Sockets;
            int entranceCapable = 0;
            foreach (TileSocket socket in sockets)
            {
                if (socket.type == null) continue;
                string label = socket.name;
                if (socket.ActsAsEntrance) entranceCapable++;

                bool vertical = TileFactory.IsVertical(tile, socket);
                if (socket.oneWay && !vertical)
                    issues.Add(new TileIssue(IssueLevel.Info, $"{label}: \"내려가기만\"은 바닥·천장 소켓에서만 쓰입니다.", socket));
                int level = Mathf.RoundToInt(tile.transform.InverseTransformPoint(socket.transform.position).y / s.levelHeight);
                if (level >= levels && !vertical)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 층 {level}에 있는데 조각의 층 수는 {levels}입니다. 층 수를 늘리거나 소켓을 아래층으로 옮기세요.", socket));

                if (socket.overrideChance && socket.chance < 0f)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 확률은 0 이상이어야 합니다.", socket));
                if (socket.required && socket.Chance <= 0f)
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{label}: 필수 연결인데 확률이 0입니다.", socket));
                if (socket.required && !socket.ActsAsConnect)
                    issues.Add(new TileIssue(IssueLevel.Info, $"{label}: 출입 소켓의 필수 연결은 생성기가 따로 채우지 않습니다. 막힌 던전은 문제로 적히고 다시 만들어집니다.", socket));
                if (socket.use != SocketUse.Any && !socket.ActsAsConnect)
                    issues.Add(new TileIssue(IssueLevel.Info, $"{label}: 쓰임 제한은 같은 구역의 조각과 이을 때만 적용됩니다. 출입 소켓에는 쓰이지 않습니다.", socket));
                CheckToggleList(tile, socket, socket.showWhenLinked, "이어졌을 때 켤 물체", issues);
                CheckToggleList(tile, socket, socket.showWhenBlocked, "막혔을 때 켤 물체", issues);
                if (socket.showWhenLinked != null && socket.showWhenBlocked != null)
                    foreach (GameObject go in socket.showWhenLinked)
                        if (go != null && socket.showWhenBlocked.Contains(go))
                        {
                            issues.Add(new TileIssue(IssueLevel.Warning, $"{label}: \"{go.name}\"이(가) 이어졌을 때와 막혔을 때 양쪽에 있습니다.", socket));
                            break;
                        }
            }

            if (tile.maxOpenSockets > 0 && tile.minOpenSockets > tile.maxOpenSockets)
                issues.Add(new TileIssue(IssueLevel.Error, "열리는 소켓 수의 최소가 최대보다 큽니다.", tile));
            if (tile.minOpenSockets > sockets.Length)
                issues.Add(new TileIssue(IssueLevel.Error, $"열리는 소켓 수의 최소({tile.minOpenSockets})가 소켓 수({sockets.Length})보다 큽니다.", tile));
            if (tile.maxEntranceLinks > 0 && tile.minEntranceLinks > tile.maxEntranceLinks)
                issues.Add(new TileIssue(IssueLevel.Error, "출입구로 열리는 수의 최소가 최대보다 큽니다.", tile));
            if (tile.minEntranceLinks > entranceCapable)
                issues.Add(new TileIssue(IssueLevel.Error, $"출입구로 열리는 수의 최소({tile.minEntranceLinks})가 출입구가 될 수 있는 소켓 수({entranceCapable})보다 큽니다.", tile));
        }

        static void CheckToggleList(DungeonTile tile, TileSocket socket, List<GameObject> list, string title, List<TileIssue> issues)
        {
            if (list == null) return;
            foreach (GameObject go in list)
            {
                if (go == null)
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{socket.name}: \"{title}\"에 빈 줄이 있습니다.", socket));
                else if (go == tile.gameObject || !go.transform.IsChildOf(tile.transform))
                    issues.Add(new TileIssue(IssueLevel.Error, $"{socket.name}: \"{title}\"의 \"{go.name}\"이(가) 이 조각 안의 물체가 아닙니다.", socket));
                else continue;
                return;
            }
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
                issues.Add(new TileIssue(IssueLevel.Error, "소켓이 없습니다. 소켓이 있어야 다른 조각과 이어집니다.", tile));
                return;
            }

            float cell = s.cellSize, unit = s.SocketUnit;
            var covered = new HashSet<int>();
            var placed = new List<PlacedSocket>();
            List<Bounds> solids = CollectSolids(tile);

            var verticalTaken = new List<Vector3Int>(); // 바닥·천장 소켓이 놓인 칸과 면
            var foreignGroups = new HashSet<SocketType>(); // 같은 소켓을 여러 곳에 썼어도 한 번만 알린다
            foreach (TileSocket socket in sockets)
            {
                string label = socket.name;
                if (socket.type == null)
                {
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 소켓 유형이 비어 있습니다.", socket));
                    continue;
                }
                if (tile.zone != null && foreignGroups.Add(socket.type))
                {
                    ZoneDefinition group = DungeonGenProject.SocketZone(socket.type);
                    if (group != null && group != tile.zone)
                        issues.Add(new TileIssue(IssueLevel.Warning,
                            $"\"{socket.type.Label}\"은 구역 \"{group.Label}\" 그룹의 소켓입니다. 이 구역에서는 공통 소켓과 이 구역 그룹의 소켓을 씁니다.", socket));
                }
                if (socket.type.socketPrefab != null)
                {
                    if (!IsInstanceOf(socket.gameObject, socket.type.socketPrefab))
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{label}: \"{socket.type.Label}\" 소켓 프리팹의 인스턴스가 아닙니다. 소켓 설정을 바꿔도 반영되지 않습니다.", socket));
                }
                Vector3 scale = socket.transform.lossyScale;
                if (Mathf.Abs(scale.x - 1f) > 0.001f || Mathf.Abs(scale.y - 1f) > 0.001f || Mathf.Abs(scale.z - 1f) > 0.001f)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 소켓의 Scale이 바뀌었습니다. 크기는 소켓 탭에서 바꾸세요.", socket));

                if (TileFactory.IsVertical(tile, socket))
                {
                    CheckVerticalSocket(tile, socket, s, size, verticalTaken, issues);
                    continue;
                }

                if (!TryReadSocket(tile, socket, out TileEdge edge, out Vector3 p))
                {
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 소켓의 앞(파란 화살표)이 벽 바깥을 똑바로 향하지 않습니다.", socket));
                    continue;
                }

                bool alongX = TileFactory.AlongX(edge);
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
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 벽(겉 크기의 테두리)에서 {Mathf.Abs(off):0.##} m 떨어져 있습니다.", socket));
                    continue;
                }

                // 벽을 따라간 자리: 벽 안이면 어디든 되지만, 맞닿는 조각과 정확히 만나도록 자리 단위의 눈금 위에 둔다
                float length = TileFactory.EdgeLength(edge, size);
                float along = alongX ? p.x : p.z;
                float half = socket.type.width * 0.5f;
                bool onStep = Mathf.Abs(along / unit - Mathf.Round(along / unit)) * unit <= PosTolerance;
                if (socket.type.width > length + PosTolerance)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 소켓(너비 {socket.type.width:0.##} m)이 이 벽보다 넓습니다.", socket));
                else if (along - half < -PosTolerance || along + half > length + PosTolerance)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 소켓이 벽 끝을 넘어갑니다.", socket));
                else if (!onStep)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 벽을 따라 {unit:0.##} m 간격에 맞지 않습니다. \"소켓 자리 맞추기\"를 누르거나 미리보기에서 끌어 옮기세요.", socket));
                else
                    covered.Add((int)edge * 1000 + Mathf.Clamp(Mathf.FloorToInt(along / cell), 0, TileFactory.EdgeCells(edge, tile.footprint) - 1));

                // 높이: 층 높이의 배수
                float levelF = p.y / s.levelHeight;
                int level = Mathf.RoundToInt(levelF);
                if (Mathf.Abs(levelF - level) * s.levelHeight > PosTolerance)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 높이 {p.y:0.##} m가 층 높이({s.levelHeight:0.##} m)의 배수가 아닙니다.", socket));

                foreach (PlacedSocket other in placed)
                    if (other.edge == edge && other.level == level && Mathf.Abs(other.along - along) < (other.socket.type.width + socket.type.width) * 0.5f - PosTolerance)
                    {
                        issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 같은 벽, 같은 층의 소켓 {other.socket.name}과(와) 겹칩니다.", socket));
                        break;
                    }
                placed.Add(new PlacedSocket { socket = socket, edge = edge, along = along, level = level, onStep = onStep });

                // 소켓 자리와 그 앞
                var zone = new Bounds();
                Vector3 a = TileFactory.EdgePoint(edge, along - half + 0.05f, 0.02f, p.y + 0.05f, size);
                Vector3 c = TileFactory.EdgePoint(edge, along + half - 0.05f, s.socketClearDepth, p.y + socket.type.height - 0.05f, size);
                zone.SetMinMax(Vector3.Min(a, c), Vector3.Max(a, c));
                int blocked = 0;
                foreach (Bounds solid in solids)
                    if (solid.Intersects(zone)) blocked++;
                if (blocked > 0)
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{label}: 소켓 앞 {s.socketClearDepth:0.#} m 안에 콜라이더가 {blocked}개 있습니다. 소켓 앞은 비워 두세요.", socket));
            }

            CheckPartners(tile, s, size, placed, issues);

            int total = 2 * (tile.footprint.x + tile.footprint.y);
            int empty = total - covered.Count;
            if (empty > 0 && tile.kind != TileKind.DeadEnd && tile.kind != TileKind.Special)
                issues.Add(new TileIssue(IssueLevel.Info, $"소켓이 없는 칸 변이 {empty}곳 있습니다. 소켓이 많을수록 길이 여러 갈래로 이어집니다.", tile));
        }

        /// <summary>
        /// 바닥·천장 소켓 하나를 본다: 칸의 가운데, 조각의 바닥(바닥 소켓)이나 맨 위(천장 소켓)에서 아래나 위를 똑바로 볼 것,
        /// 구멍이 칸 안에 들어갈 것, 같은 칸의 같은 면에 하나만 있을 것. 이어질 곳이 없는 자리도 알린다.
        /// </summary>
        static void CheckVerticalSocket(DungeonTile tile, TileSocket socket, DungeonGenSettings s, Vector2 size, List<Vector3Int> taken, List<TileIssue> issues)
        {
            string label = socket.name;
            if (!socket.type.IsVertical)
            {
                issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 벽 소켓이 위나 아래를 보고 있습니다. 벽에 다시 놓거나 바닥·천장 소켓으로 바꾸세요.", socket));
                return;
            }
            if (tile.IsOldFormat)
            {
                issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 옛 형식의 조각에는 바닥·천장 소켓을 둘 수 없습니다. 먼저 조각 형식을 갱신하세요.", socket));
                return;
            }
            if (!TileFactory.TryReadVertical(tile, socket, s, out Vector2Int cell, out bool up, out _))
            {
                issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 바닥·천장 소켓의 앞(파란 화살표)이 아래나 위를 똑바로 향하지 않습니다. \"소켓 자리 맞추기\"를 누르세요.", socket));
                return;
            }
            string side = up ? "천장" : "바닥";
            Vector3 p = tile.transform.InverseTransformPoint(socket.transform.position);
            Vector3 want = TileFactory.VerticalPoint(cell, TileFactory.VerticalPlane(tile, up, s), s);
            if (p.x < 0f || p.z < 0f || p.x > size.x || p.z > size.y)
                issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 겉 크기 밖에 있습니다.", socket));
            else if (Mathf.Abs(p.x - want.x) > PosTolerance || Mathf.Abs(p.z - want.z) > PosTolerance)
                issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 칸의 가운데에 있지 않습니다. \"소켓 자리 맞추기\"를 누르세요.", socket));
            if (Mathf.Abs(p.y - want.y) > PosTolerance)
                issues.Add(new TileIssue(IssueLevel.Error,
                    up ? $"{label}: 천장 소켓은 조각의 맨 위({want.y:0.##} m)에 둡니다 (지금 {p.y:0.##} m). \"소켓 자리 맞추기\"를 누르세요."
                       : $"{label}: 바닥 소켓은 조각의 바닥(높이 0)에 둡니다 (지금 {p.y:0.##} m). \"소켓 자리 맞추기\"를 누르세요.", socket));
            if (!TileFactory.VerticalFits(socket.type, s))
                issues.Add(new TileIssue(IssueLevel.Error,
                    $"{label}: 구멍(한 변 {socket.type.width:0.##} m)이 칸에서 둘레 벽을 뺀 자리({s.cellSize - s.wallThickness * 2f:0.##} m)보다 큽니다.", socket));
            var key = new Vector3Int(cell.x, cell.y, up ? 1 : 0);
            if (taken.Contains(key))
                issues.Add(new TileIssue(IssueLevel.Error, $"{label}: 같은 칸의 {side}에 바닥·천장 소켓이 둘 있습니다.", socket));
            else taken.Add(key);

            // 같은 구역의 조각끼리는 위아래로 겹쳐 놓이지 않는다 (중개 방만 예외). 그래서 연결 소켓은 기본 구역의 조각과 중개 방 사이에서만 이어진다
            if (tile.zone != null && tile.zone.zoneType != ZoneType.Base && tile.kind != TileKind.Antechamber && !socket.type.IsEntrance)
                issues.Add(new TileIssue(IssueLevel.Warning,
                    $"{label}: 이어질 곳이 없습니다. 같은 구역의 조각끼리는 위아래로 겹쳐 놓이지 않습니다. {side}의 연결 소켓은 기본 구역의 조각과 중개 방에, 출입 소켓은 중개 방과 구역의 입구 조각에 둡니다.", socket));
        }

        struct PlacedSocket
        {
            public TileSocket socket;
            public TileEdge edge;
            public float along;
            public int level;
            public bool onStep;
        }

        /// <summary>
        /// 칸 변의 가운데가 아닌 소켓에 짝이 있는지 본다. 조각은 칸 단위로 놓이므로, 그런 소켓은 맞은편 조각의 같은 자리에 같은 소켓이 있어야 이어진다.
        /// 연결 소켓은 같은 구역의 조각에서, 출입 소켓은 기본 구역과 다른 구역 사이에서 짝을 찾는다. 돌려 놓지 못하는 조각의 방향은 따지지 않는다.
        /// </summary>
        static void CheckPartners(DungeonTile tile, DungeonGenSettings s, Vector2 size, List<PlacedSocket> placed, List<TileIssue> issues)
        {
            float cell = s.cellSize;
            List<KeyValuePair<SocketType, float>> connect = null, entrance = null;
            foreach (PlacedSocket own in placed)
            {
                if (!own.onStep) continue;
                float m = TileFactory.ClockwiseOffset(own.edge, own.along, size, cell);
                if (Mathf.Abs(m - cell * 0.5f) <= PosTolerance) continue; // 칸 변의 가운데는 어느 조각과도 만난다
                if (tile.zone == null) continue;

                // 중개 방은 출입 소켓(겸용 포함)이 구역 쪽이고 나머지가 기본 구역 쪽이다
                bool isEntrance = tile.kind == TileKind.Antechamber ? own.socket.type.IsEntrance : own.socket.type.kind == SocketKind.Entrance;
                List<KeyValuePair<SocketType, float>> pool;
                if (isEntrance) pool = entrance ?? (entrance = CollectOffsets(tile, s, placed, size, true));
                else pool = connect ?? (connect = CollectOffsets(tile, s, placed, size, false));

                float want = Mathf.Repeat(cell - m, cell);
                bool found = false;
                foreach (KeyValuePair<SocketType, float> other in pool)
                    if (other.Key == own.socket.type && Mathf.Abs(Mathf.DeltaAngle(other.Value / cell * 360f, want / cell * 360f)) / 360f * cell <= PosTolerance) { found = true; break; }
                if (!found)
                    issues.Add(new TileIssue(IssueLevel.Warning,
                        $"{own.socket.name}: 맞는 짝이 없습니다. 칸 변의 가운데가 아닌 소켓은 맞은편 조각의 같은 자리에 같은 소켓이 있어야 이어집니다.", own.socket));
            }
        }

        /// <summary>짝이 될 수 있는 소켓들의 (유형, 시계 방향 자리). 연결 소켓은 같은 구역(이 조각 포함), 출입 소켓은 구역 유형이 맞는 다른 구역에서 모은다.</summary>
        static List<KeyValuePair<SocketType, float>> CollectOffsets(DungeonTile tile, DungeonGenSettings s, List<PlacedSocket> placed, Vector2 size, bool entrance)
        {
            var list = new List<KeyValuePair<SocketType, float>>();
            float cell = s.cellSize;
            string selfPath = DungeonGenProject.AssetPathOf(tile.gameObject);
            var zones = new List<ZoneDefinition>();
            bool room = tile.kind == TileKind.Antechamber;
            if (room || entrance)
            {
                // 중개 방과 그 구역의 입구 조각은 출입 소켓끼리 만난다. 중개 방의 나머지 소켓은 기본 구역 조각의 연결 소켓과 만난다
                foreach (ZoneTileEntry e in tile.zone.tiles)
                {
                    if (!entrance || e == null || e.tile == null || (e.tile.kind == TileKind.Antechamber) == room) continue;
                    if (!string.IsNullOrEmpty(selfPath) && AssetDatabase.GetAssetPath(e.tile) == selfPath) continue;
                    Vector2 otherSize = new Vector2(e.tile.footprint.x * cell, e.tile.footprint.y * cell);
                    foreach (TileSocket socket in e.tile.Sockets)
                    {
                        if (socket.type == null || !socket.type.IsEntrance) continue;
                        if (!TileFactory.TryReadPlace(e.tile, socket, s.levelHeight, out TileEdge edge, out float along, out _)) continue;
                        list.Add(new KeyValuePair<SocketType, float>(socket.type, TileFactory.ClockwiseOffset(edge, along, otherSize, cell)));
                    }
                }
            }
            if (room)
            {
                if (entrance) return list;
                foreach (DungeonDefinition dungeon in DungeonGenProject.Dungeons())
                {
                    if (!dungeon.zones.Contains(tile.zone)) continue;
                    foreach (ZoneDefinition z in dungeon.zones)
                        if (z != null && z != tile.zone && z.zoneType == ZoneType.Base) zones.Add(z);
                }
            }
            else if (!entrance)
            {
                zones.Add(tile.zone);
                // 이 조각을 두 번 놓으면 자기 자신과도 이어진다. 저장하지 않은 지금 상태로 본다
                foreach (PlacedSocket own in placed)
                    if (own.socket.type.kind != SocketKind.Entrance)
                        list.Add(new KeyValuePair<SocketType, float>(own.socket.type, TileFactory.ClockwiseOffset(own.edge, own.along, size, cell)));
            }
            else
            {
                bool selfBase = tile.zone.zoneType == ZoneType.Base;
                foreach (DungeonDefinition dungeon in DungeonGenProject.Dungeons())
                {
                    if (!dungeon.zones.Contains(tile.zone)) continue;
                    foreach (ZoneDefinition z in dungeon.zones)
                        if (z != null && z != tile.zone && (z.zoneType == ZoneType.Base) != selfBase) zones.Add(z);
                }
            }
            foreach (ZoneDefinition zone in zones)
                foreach (ZoneTileEntry e in zone.tiles)
                {
                    if (e == null || e.tile == null) continue;
                    if (!string.IsNullOrEmpty(selfPath) && AssetDatabase.GetAssetPath(e.tile) == selfPath) continue;
                    Vector2 otherSize = new Vector2(e.tile.footprint.x * cell, e.tile.footprint.y * cell);
                    // 다른 구역의 중개 방은 그 구역 안에서만 출입 소켓을 쓴다
                    if (entrance && e.tile.kind == TileKind.Antechamber) continue;
                    foreach (TileSocket socket in e.tile.Sockets)
                    {
                        if (socket.type == null || (socket.type.kind == SocketKind.Entrance) != entrance) continue;
                        if (!TileFactory.TryReadPlace(e.tile, socket, s.levelHeight, out TileEdge edge, out float along, out _)) continue;
                        list.Add(new KeyValuePair<SocketType, float>(socket.type, TileFactory.ClockwiseOffset(edge, along, otherSize, cell)));
                    }
                }
            return list;
        }

        static void CheckKind(DungeonTile tile, List<TileIssue> issues)
        {
            TileSocket[] sockets = tile.Sockets;
            int entrance = 0;
            var levels = new HashSet<int>();
            float levelHeight = tile.settings != null ? tile.settings.levelHeight : 4f;
            int dual = 0; // 겸용 소켓: 연결 소켓이면서 출입구로도 쓰인다. 통로나 방 조각에도 둘 수 있다
            foreach (TileSocket socket in sockets)
            {
                if (socket.type != null && socket.type.kind == SocketKind.Entrance) entrance++;
                else if (socket.IsDual) dual++;
                if (TileFactory.IsVertical(tile, socket)) continue; // 바닥·천장 소켓은 층을 오가는 조각의 표시가 아니다
                levels.Add(Mathf.RoundToInt(tile.transform.InverseTransformPoint(socket.transform.position).y / levelHeight));
            }

            bool mayHaveEntrance = tile.kind == TileKind.ZoneEntrance || tile.kind == TileKind.Special || tile.kind == TileKind.Antechamber;
            if (entrance > 0 && !mayHaveEntrance)
                issues.Add(new TileIssue(IssueLevel.Error, "출입 소켓은 \"구역 입구\", \"특수\", \"중개 방\" 조각에만 둘 수 있습니다. 다른 조각에서는 연결과 출입구를 모두 켠 소켓(겸용)을 쓰세요.", tile));
            if (tile.kind == TileKind.Antechamber)
            {
                // 중개 방: 연결 소켓은 기본 구역 쪽, 출입 소켓(겸용 포함)은 구역 쪽이다
                if (tile.footprint.x != 1 || tile.footprint.y != 1)
                    issues.Add(new TileIssue(IssueLevel.Error, $"\"중개 방\"은 1 x 1칸이어야 합니다 (지금 {tile.footprint.x} x {tile.footprint.y}칸).", tile));
                if (tile.zone != null && tile.zone.zoneType == ZoneType.Base)
                    issues.Add(new TileIssue(IssueLevel.Error, "\"중개 방\"은 기본 구역에 둘 수 없습니다. 기본 구역과 이어 줄 구역에 만드세요.", tile));
                if (entrance + dual == 0)
                    issues.Add(new TileIssue(IssueLevel.Error, "\"중개 방\"에 구역 쪽 소켓이 없습니다. 이 구역의 입구 조각과 이어질 출입 소켓을 추가하세요.", tile));
                if (sockets.Length - entrance - dual == 0)
                    issues.Add(new TileIssue(IssueLevel.Error, "\"중개 방\"에 기본 구역 쪽 소켓이 없습니다. 기본 구역의 조각이 쓰는 연결 소켓을 추가하세요.", tile));
            }
            if (entrance + dual == 0 && tile.kind == TileKind.ZoneEntrance)
                issues.Add(new TileIssue(IssueLevel.Error, "\"구역 입구\" 조각에는 출입 소켓이 필요합니다.", tile));
            if (entrance + dual == 0 && tile.kind == TileKind.Special && sockets.Length > 0)
                issues.Add(new TileIssue(IssueLevel.Warning, "\"특수\" 조각에 출입 소켓이 없습니다. 기본 구역과 이으려면 출입 소켓을 추가하세요.", tile));
            if (tile.kind == TileKind.DeadEnd && sockets.Length != 1)
                issues.Add(new TileIssue(IssueLevel.Error, $"\"막다른 방\"은 소켓이 하나여야 합니다 (지금 {sockets.Length}개).", tile));
            if (tile.kind == TileKind.LevelChange && levels.Count < 2)
                issues.Add(new TileIssue(IssueLevel.Warning, "\"층 이동\" 조각인데 소켓이 모두 같은 층에 있습니다.", tile));
            // 구역 입구는 출입 소켓과 안쪽 소켓이 다른 층에 있어도 된다 (층을 바꾸는 구역 입구)
            if (tile.kind != TileKind.LevelChange && tile.kind != TileKind.Special && tile.kind != TileKind.ZoneEntrance && tile.kind != TileKind.Antechamber && levels.Count > 1)
                issues.Add(new TileIssue(IssueLevel.Info, "소켓이 여러 층에 있습니다. 층을 오가는 조각이면 종류를 \"층 이동\"으로 바꾸세요.", tile));

            if (tile.kind == TileKind.Start)
            {
                bool found = false;
                foreach (SpawnMarker m in tile.GetComponentsInChildren<SpawnMarker>(true))
                    if (m.kind == SpawnKind.PlayerSpawn) found = true;
                if (!found)
                    issues.Add(new TileIssue(IssueLevel.Error, "\"시작\" 조각에 플레이어 시작 표식(SpawnMarker, PlayerSpawn)이 없습니다.", tile));
            }
        }

        static void CheckBaking(DungeonTile tile, List<TileIssue> issues)
        {
            bool anyCollider = false;
            foreach (Collider c in tile.GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger && !UnderSocket(c.transform)) { anyCollider = true; break; }
            if (!anyCollider)
                issues.Add(new TileIssue(IssueLevel.Warning, "콜라이더가 없습니다. 바닥, 벽, 큰 물건에 콜라이더를 넣으세요.", tile));

            foreach (Light light in tile.GetComponentsInChildren<Light>(true))
                if (light.lightmapBakeType != LightmapBakeType.Realtime)
                {
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{light.name}: 굽는 조명입니다. 조각의 조명은 실시간(Realtime)만 씁니다.", light));
                    break;
                }

            foreach (Component c in tile.GetComponentsInChildren<Component>(true))
                if (c != null && c.GetType().Name == "NavMeshSurface")
                {
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{c.name}: NavMeshSurface가 있습니다. NavMesh는 던전을 만든 뒤 한 번에 굽습니다.", c));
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
                issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 출입구 수의 최소가 최대보다 큽니다.", zone));
            if (zone.zoneType == ZoneType.Base && zone.edgeOnly)
                issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 기본 구역은 가장자리 전용으로 둘 수 없습니다.", zone));

            if (zone.appearChance < 0f)
                issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 등장 확률은 0 이상이어야 합니다.", zone));
            if (zone.maxDistanceFromStart > 0 && zone.minDistanceFromStart > zone.maxDistanceFromStart)
                issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 시작에서의 거리의 최소가 최대보다 큽니다.", zone));
            if (zone.zoneType == ZoneType.Base)
            {
                if (zone.levelPlacement == ZoneLevelPlacement.SameAsBase || zone.levelPlacement == ZoneLevelPlacement.AboveBase || zone.levelPlacement == ZoneLevelPlacement.BelowBase)
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 기본 구역에는 \"기본 구역과 같은 층, 위, 아래\"가 쓰이지 않습니다. \"어디든\", \"맨 위\", \"맨 아래\" 가운데서 고르세요.", zone));
                if (zone.minDistanceFromStart > 0 || zone.maxDistanceFromStart > 0 || zone.attachOrder > 0)
                    issues.Add(new TileIssue(IssueLevel.Info, $"{z}: 기본 구역에는 시작에서의 거리와 붙이는 순서가 쓰이지 않습니다.", zone));
            }
            if (zone.apartZones != null)
                foreach (ZoneDefinition other in zone.apartZones)
                {
                    if (other == null) continue;
                    if (other == zone) issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 떨어뜨릴 구역에 자기 자신이 있습니다.", zone));
                    else if (zone.relatedZones != null && zone.relatedZones.Contains(other))
                        issues.Add(new TileIssue(IssueLevel.Error, $"{z}: \"{other.Label}\"이(가) 근처에 둘 구역과 떨어뜨릴 구역 양쪽에 있습니다.", zone));
                    else if (other.zoneType == ZoneType.Base)
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 기본 구역과는 떨어뜨릴 수 없습니다. 시작에서의 거리로 정하세요.", zone));
                }

            int start = 0, entrance = 0, special = 0, count = 0, dualCapable = 0, levelChanging = 0, rooms = 0;
            var listed = new HashSet<string>();
            for (int i = 0; i < zone.tiles.Count; i++)
            {
                ZoneTileEntry e = zone.tiles[i];
                if (e == null || e.tile == null)
                {
                    issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 조각 목록 {i + 1}번째 줄이 비어 있습니다 (삭제된 조각). 목록에서 빼세요.", zone));
                    continue;
                }
                count++;
                listed.Add(AssetDatabase.GetAssetPath(e.tile));
                if (e.tile.zone != zone)
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 조각 \"{e.tile.name}\"에 지정된 구역이 이 구역이 아닙니다.", e.tile));
                if (e.mainWeight < 0f || e.branchWeight < 0f)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 조각 \"{e.tile.name}\"의 가중치가 음수입니다.", zone));
                if (e.tile.kind == TileKind.Start) start++;
                if (e.tile.kind == TileKind.ZoneEntrance) entrance++;
                if (e.tile.kind == TileKind.Special) special++;
                if (e.tile.kind == TileKind.Antechamber) rooms++;
                if (e.tile.kind != TileKind.ZoneEntrance && e.tile.kind != TileKind.Special && e.tile.kind != TileKind.Start && e.tile.kind != TileKind.Antechamber && HasDualSocket(e.tile)) dualCapable++;
                if ((e.tile.kind == TileKind.ZoneEntrance || e.tile.kind == TileKind.Special || e.tile.kind == TileKind.Antechamber) && SocketsOnSeveralLevels(e.tile)) levelChanging++;
            }

            // 기본 구역보다 위나 아래에 놓으려면 층을 바꾸는 구역 입구가 이 구역이나 기본 구역에 있어야 한다
            if (zone.zoneType != ZoneType.Base && (zone.levelPlacement == ZoneLevelPlacement.AboveBase || zone.levelPlacement == ZoneLevelPlacement.BelowBase) && dungeon != null)
            {
                string where = zone.levelPlacement == ZoneLevelPlacement.AboveBase ? "위" : "아래";
                if (dungeon.levelMin == dungeon.levelMax)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 기본 구역보다 {where}에 놓으려면 던전 설정의 층 범위가 두 층 이상이어야 합니다.", dungeon));
                if (!dungeon.useLevelChangingEntrances)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 기본 구역보다 {where}에 놓으려면 던전 설정의 \"층을 바꾸는 구역 입구 쓰기\"를 켜야 합니다.", dungeon));
                int baseChanging = 0;
                foreach (ZoneDefinition other in DungeonGenProject.Zones(dungeon))
                {
                    if (other.zoneType != ZoneType.Base) continue;
                    foreach (ZoneTileEntry e in other.tiles)
                        if (e != null && e.tile != null && e.tile.kind == TileKind.ZoneEntrance && SocketsOnSeveralLevels(e.tile)) baseChanging++;
                }
                if (levelChanging + baseChanging == 0)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{z}: 기본 구역보다 {where}에 놓으려면 층을 바꾸는 구역 입구(출입 소켓과 안쪽 소켓이 다른 층에 있는 \"구역 입구\" 조각)가 이 구역이나 기본 구역에 있어야 합니다.", zone));
            }

            string folder = DungeonGenProject.TilesFolder(zone);
            if (AssetDatabase.IsValidFolder(folder))
                foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (go != null && go.GetComponent<DungeonTile>() != null && !listed.Contains(path))
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 폴더의 조각 \"{go.name}\"이(가) 목록에 없습니다. 목록에 올려야 던전에 쓰입니다.", go));
                }

            if (count == 0)
            {
                issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 조각이 없습니다.", zone));
                return issues;
            }
            switch (zone.zoneType)
            {
                case ZoneType.Base:
                    if (start == 0)
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: \"시작\" 조각이 없습니다. 입장 지점이 될 조각을 만드세요.", zone));
                    // 중개 방이 있는 구역은 기본 구역의 "구역 입구" 조각 없이 붙는다
                    if (entrance == 0 && dungeon != null && HasZonesWithoutAntechamber(dungeon, zone))
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: \"구역 입구\" 조각이 없습니다. 중개 방이 없는 구역을 붙이려면 필요합니다.", zone));
                    break;
                case ZoneType.Theme:
                    if (entrance == 0 && dualCapable == 0)
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: \"구역 입구\" 조각이 없습니다. 기본 구역과 이어지려면 필요합니다.", zone));
                    break;
                case ZoneType.Special:
                    if (special == 0)
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: \"특수\" 조각이 없습니다. 특수 구역은 조각 하나가 구역 전체입니다.", zone));
                    if (special + rooms != count)
                        issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 특수 구역에 \"특수\"와 \"중개 방\"이 아닌 조각이 있습니다.", zone));
                    break;
            }
            if (rooms > 0 && zone.zoneType != ZoneType.Base) CheckAntechambers(zone, z, dungeon, issues);
            return issues;
        }

        /// <summary>
        /// 중개 방이 실제로 이어질 수 있는지 본다: 구역 쪽 소켓과 같은 출입 소켓을 가진 입구 조각이 이 구역에 있는지,
        /// 기본 구역 쪽 소켓과 같은 연결 소켓을 가진 조각이 기본 구역에 있는지.
        /// </summary>
        static void CheckAntechambers(ZoneDefinition zone, string z, DungeonDefinition dungeon, List<TileIssue> issues)
        {
            var entryTypes = new HashSet<SocketType>();
            foreach (ZoneTileEntry e in zone.tiles)
            {
                if (e == null || e.tile == null || e.tile.kind == TileKind.Antechamber || e.tile.kind == TileKind.Start) continue;
                foreach (TileSocket socket in e.tile.Sockets)
                    if (socket.type != null && socket.type.IsEntrance) entryTypes.Add(socket.type);
            }
            HashSet<SocketType> baseTypes = null;
            if (dungeon != null)
            {
                baseTypes = new HashSet<SocketType>();
                foreach (ZoneDefinition other in DungeonGenProject.Zones(dungeon))
                {
                    if (other.zoneType != ZoneType.Base) continue;
                    foreach (ZoneTileEntry e in other.tiles)
                    {
                        if (e == null || e.tile == null) continue;
                        foreach (TileSocket socket in e.tile.Sockets)
                            if (socket.type != null && socket.type.kind == SocketKind.Connect) baseTypes.Add(socket.type);
                    }
                }
            }
            int rooms = 0, twoWayRooms = 0;
            foreach (ZoneTileEntry e in zone.tiles)
            {
                if (e == null || e.tile == null || e.tile.kind != TileKind.Antechamber) continue;
                bool zoneSide = false, baseSide = baseTypes == null;
                bool zoneTwoWay = false, baseTwoWay = false; // 오갈 수 있는 소켓이 양쪽에 하나씩은 있어야 돌아올 길이 된다
                foreach (TileSocket socket in e.tile.Sockets)
                {
                    if (socket.type == null) continue;
                    bool drop = socket.oneWay && TileFactory.IsVertical(e.tile, socket);
                    if (socket.type.IsEntrance) { zoneSide |= entryTypes.Contains(socket.type); zoneTwoWay |= !drop; }
                    else
                    {
                        if (baseTypes != null) baseSide |= baseTypes.Contains(socket.type);
                        baseTwoWay |= !drop;
                    }
                }
                rooms++;
                if (zoneTwoWay && baseTwoWay) twoWayRooms++;
                if (!zoneSide)
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 중개 방 \"{e.tile.name}\"의 구역 쪽 소켓과 같은 출입 소켓을 가진 입구 조각이 없습니다. 이 구역의 \"구역 입구\"나 \"특수\" 조각에 같은 출입 소켓을 두세요.", e.tile));
                if (!baseSide)
                    issues.Add(new TileIssue(IssueLevel.Warning, $"{z}: 중개 방 \"{e.tile.name}\"의 기본 구역 쪽 소켓과 같은 연결 소켓을 가진 조각이 기본 구역에 없습니다.", e.tile));
            }
            if (rooms > 0 && twoWayRooms == 0)
                issues.Add(new TileIssue(IssueLevel.Warning,
                    $"{z}: 중개 방이 모두 \"내려가기만\" 소켓으로만 이어집니다. 들어가면 시작 지점으로 돌아올 길이 없어 던전이 만들어지지 않습니다. 오갈 수 있는 소켓을 가진 중개 방을 하나 더 두세요.", zone));
        }

        static bool HasAntechamber(ZoneDefinition zone)
        {
            foreach (ZoneTileEntry e in zone.tiles)
                if (e != null && e.tile != null && e.tile.kind == TileKind.Antechamber) return true;
            return false;
        }

        /// <summary>던전에 중개 방이 없는 다른 구역이 있는지. 그런 구역은 기본 구역의 "구역 입구" 조각이 있어야 붙는다.</summary>
        static bool HasZonesWithoutAntechamber(DungeonDefinition dungeon, ZoneDefinition self)
        {
            foreach (ZoneDefinition z in dungeon.zones)
                if (z != null && z != self && z.zoneType != ZoneType.Base && !HasAntechamber(z)) return true;
            return false;
        }

        static bool HasDualSocket(DungeonTile tile)
        {
            foreach (TileSocket socket in tile.Sockets) if (socket.IsDual) return true;
            return false;
        }

        /// <summary>소켓이 둘 이상의 층에 있는지 (층을 바꾸는 구역 입구인지 볼 때 쓴다).</summary>
        static bool SocketsOnSeveralLevels(DungeonTile tile)
        {
            float levelHeight = tile.settings != null ? tile.settings.levelHeight : 4f;
            int first = int.MinValue;
            foreach (TileSocket socket in tile.Sockets)
            {
                if (TileFactory.IsVertical(tile, socket)) continue;
                int level = Mathf.RoundToInt(tile.transform.InverseTransformPoint(socket.transform.position).y / levelHeight);
                if (first == int.MinValue) first = level;
                else if (level != first) return true;
            }
            return false;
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
                issues.Add(new TileIssue(IssueLevel.Error, $"던전 \"{dungeon.Label}\": 기본 구역은 하나여야 합니다 (지금 {baseZones}개).", dungeon));

            if (dungeon.levelMin != dungeon.levelMax && !dungeon.useBaseLevelChange && !dungeon.useLevelChangingEntrances && !dungeon.useVerticalSockets)
                issues.Add(new TileIssue(IssueLevel.Warning, $"던전 \"{dungeon.Label}\": 층 범위가 여러 층인데 층을 바꾸는 방법이 모두 꺼져 있습니다. 모든 조각이 한 층에 놓입니다.", dungeon));

            if (!dungeon.useVerticalSockets)
            {
                int vertical = 0;
                foreach (ZoneDefinition z in DungeonGenProject.Zones(dungeon))
                    foreach (ZoneTileEntry e in z.tiles)
                    {
                        if (e == null || e.tile == null) continue;
                        foreach (TileSocket socket in e.tile.Sockets)
                            if (TileFactory.IsVertical(e.tile, socket)) vertical++;
                    }
                if (vertical > 0)
                    issues.Add(new TileIssue(IssueLevel.Info, $"던전 \"{dungeon.Label}\": \"바닥·천장 소켓\"이 꺼져 있어 바닥·천장 소켓 {vertical}개가 쓰이지 않습니다 (모두 막힙니다).", dungeon));
            }

            // 등장 풀
            var pooled = new HashSet<ZoneDefinition>();
            if (dungeon.pools != null)
                for (int p = 0; p < dungeon.pools.Count; p++)
                {
                    ZonePool pool = dungeon.pools[p];
                    if (pool == null) continue;
                    string name = $"등장 풀 \"{(string.IsNullOrEmpty(pool.name) ? $"풀 {p + 1}" : pool.name)}\"";
                    int zones = 0, drawable = 0;
                    if (pool.zones != null)
                        foreach (ZoneDefinition zone in pool.zones)
                        {
                            if (zone == null) { issues.Add(new TileIssue(IssueLevel.Warning, $"{name}: 빈 줄이 있습니다.", dungeon)); continue; }
                            if (!dungeon.zones.Contains(zone)) { issues.Add(new TileIssue(IssueLevel.Error, $"{name}: \"{zone.Label}\"은(는) 이 던전의 구역이 아닙니다.", dungeon)); continue; }
                            if (zone.zoneType == ZoneType.Base) { issues.Add(new TileIssue(IssueLevel.Error, $"{name}: 기본 구역은 풀에 넣을 수 없습니다.", dungeon)); continue; }
                            if (!pooled.Add(zone)) { issues.Add(new TileIssue(IssueLevel.Error, $"{name}: \"{zone.Label}\"이(가) 다른 풀에도 있습니다. 구역 하나는 풀 하나에만 넣습니다.", dungeon)); continue; }
                            zones++;
                            if (zone.appearChance > 0f && zone.tiles.Count > 0) drawable++;
                        }
                    if (zones == 0) issues.Add(new TileIssue(IssueLevel.Warning, $"{name}: 구역이 없습니다.", dungeon));
                    if (pool.min < 0 || pool.max < 0) issues.Add(new TileIssue(IssueLevel.Error, $"{name}: 등장 수는 0 이상이어야 합니다.", dungeon));
                    if (pool.min > pool.max) issues.Add(new TileIssue(IssueLevel.Error, $"{name}: 등장 수의 최소({pool.min})가 최대({pool.max})보다 큽니다.", dungeon));
                    if (zones > 0 && pool.min > drawable)
                        issues.Add(new TileIssue(IssueLevel.Error, $"{name}: 최소 {pool.min}곳이 나와야 하는데, 조각이 있고 등장 확률이 0보다 큰 구역이 {drawable}곳입니다.", dungeon));
                }
            return issues;
        }

        public static List<TileIssue> ValidateSocket(SocketType socket)
        {
            var issues = new List<TileIssue>();
            if (socket == null) return issues;
            string n = $"소켓 \"{socket.Label}\"";
            DungeonGenSettings s = DungeonGenProject.Settings;
            if (socket.IsVertical)
            {
                if (socket.width <= 0f)
                    issues.Add(new TileIssue(IssueLevel.Error, $"{n}: 구멍의 한 변은 0보다 커야 합니다.", socket));
                else if (s != null && !TileFactory.VerticalFits(socket, s))
                    issues.Add(new TileIssue(IssueLevel.Error, $"{n}: 구멍(한 변 {socket.width:0.##} m)이 칸에서 둘레 벽을 뺀 자리({s.cellSize - s.wallThickness * 2f:0.##} m)보다 큽니다.", socket));
            }
            else if (socket.width <= 0f || socket.height <= 0f)
                issues.Add(new TileIssue(IssueLevel.Error, $"{n}: 너비와 높이는 0보다 커야 합니다.", socket));
            if (socket.socketPrefab == null)
                issues.Add(new TileIssue(IssueLevel.Error, $"{n}: 소켓 프리팹이 없습니다. 소켓 탭에서 \"변경 적용\"을 누르면 만들어집니다.", socket));
            else if (!SocketAssetsUpToDate(socket))
                issues.Add(new TileIssue(IssueLevel.Warning, $"{n}: 바꾼 설정이 적용되지 않았습니다. 소켓 탭에서 \"변경 적용\"을 누르세요.", socket));
            if (socket.blockerPrefab == null)
                issues.Add(new TileIssue(IssueLevel.Warning, $"{n}: 막혔을 때 놓을 프리팹이 비어 있습니다.", socket));
            if (s != null && !socket.IsVertical && socket.height > s.wallHeight)
                issues.Add(new TileIssue(IssueLevel.Warning, $"{n}: 높이가 기본 벽 높이({s.wallHeight:0.##} m)보다 높습니다.", socket));
            if (socket.defaultChance < 0f)
                issues.Add(new TileIssue(IssueLevel.Error, $"{n}: 확률은 0 이상이어야 합니다.", socket));
            if (socket.minLinks < 0 || socket.maxLinks < 0)
                issues.Add(new TileIssue(IssueLevel.Error, $"{n}: 이어지는 수는 0 이상이어야 합니다.", socket));
            else if (socket.maxLinks > 0 && socket.minLinks > socket.maxLinks)
                issues.Add(new TileIssue(IssueLevel.Error, $"{n}: 던전에서 이어지는 수의 최소({socket.minLinks})가 최대({socket.maxLinks})보다 큽니다.", socket));
            if (socket.alsoEntrance && socket.kind != SocketKind.Connect)
                issues.Add(new TileIssue(IssueLevel.Info, $"{n}: 출입 소켓에는 겸용 표시가 필요 없습니다. 소켓 탭의 \"역할\"을 다시 고르면 정리됩니다.", socket));
            return issues;
        }

        /// <summary>소켓 프리팹의 반투명 상자가 소켓 유형의 크기와 같은지.</summary>
        public static bool SocketAssetsUpToDate(SocketType socket)
        {
            if (socket.socketPrefab == null) return false;
            Transform visual = socket.socketPrefab.transform.Find(TileSocket.VisualName);
            if (visual == null) return false;
            Vector3 scale = visual.localScale;
            float visualHeight = socket.IsVertical ? socket.width : socket.height;
            if (Mathf.Abs(scale.x - socket.width) > 0.001f || Mathf.Abs(scale.y - visualHeight) > 0.001f) return false;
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
            foreach (SocketType socket in DungeonGenProject.CommonSockets()) issues.AddRange(ValidateSocket(socket));
            if (dungeon == null) return issues;
            // 구역 그룹의 소켓은 이 던전의 것만 본다
            foreach (ZoneDefinition zone in DungeonGenProject.Zones(dungeon))
                foreach (SocketType socket in DungeonGenProject.ZoneSockets(zone)) issues.AddRange(ValidateSocket(socket));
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
