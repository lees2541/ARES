using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DungeonProto.MapGen.EditorTools
{
    public enum IssueLevel { Error, Warning, Info }

    public struct ModuleIssue
    {
        public IssueLevel level;
        public string message;
        public ModuleIssue(IssueLevel level, string message) { this.level = level; this.message = message; }
    }

    /// <summary>
    /// 조각 검사. 조각 프리팹이 "조각 제작 규격"(Docs/02_시스템/프로토타입-던전-생성.md)을 지켰는지 본다.
    /// 프리팹을 미리보기 씬에 잠깐 만들어 크기와 충돌을 재므로 열려 있는 씬은 건드리지 않는다.
    /// 메뉴: Tools > Dungeon Prototype > Map Gen > Validate ...
    /// </summary>
    public static class MapModuleValidator
    {
        static readonly Collider[] overlapBuffer = new Collider[16];
        static readonly RaycastHit[] rayBuffer = new RaycastHit[32];

        // ───────────────────────────────── 메뉴

        [MenuItem(MapGenAssets.MenuRoot + "Validate Selected Modules")]
        static void ValidateSelectedMenu()
        {
            var prefabs = Selection.gameObjects
                .Select(FindPrefabAsset)
                .Where(p => p != null && p.GetComponent<MapModule>() != null)
                .Distinct().ToList();
            if (prefabs.Count == 0) { Debug.LogWarning("[MapGen] 고른 것 가운데 맵 조각(MapModule) 프리팹이 없습니다."); return; }
            Debug.Log(Report(prefabs));
        }

        [MenuItem(MapGenAssets.MenuRoot + "Validate All Modules")]
        static void ValidateAllMenu() => Debug.Log(ValidateAll());

        /// <summary>프로젝트의 모든 맵 조각을 검사하고 결과를 글로 돌려준다.</summary>
        public static string ValidateAll() => Report(FindAllModulePrefabs());

        public static List<GameObject> FindAllModulePrefabs()
        {
            return AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prototype", "Assets/Test" })
                .Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(p => p != null && p.GetComponent<MapModule>() != null)
                .OrderBy(p => AssetDatabase.GetAssetPath(p))
                .ToList();
        }

        static GameObject FindPrefabAsset(GameObject go)
        {
            if (go == null) return null;
            if (PrefabUtility.IsPartOfPrefabAsset(go)) return go.transform.root.gameObject;
            var stage = PrefabStageUtility.GetPrefabStage(go);
            if (stage != null) return AssetDatabase.LoadAssetAtPath<GameObject>(stage.assetPath);
            var source = PrefabUtility.GetCorrespondingObjectFromSource(PrefabUtility.GetNearestPrefabInstanceRoot(go));
            return source;
        }

        public static string Report(IEnumerable<GameObject> prefabs)
        {
            var sb = new StringBuilder();
            int modules = 0, failed = 0;
            foreach (var prefab in prefabs)
            {
                modules++;
                var issues = Validate(prefab);
                int errors = issues.Count(i => i.level == IssueLevel.Error);
                int warnings = issues.Count(i => i.level == IssueLevel.Warning);
                if (errors > 0) failed++;
                sb.AppendLine($"{(errors > 0 ? "[실패]" : "[통과]")} {AssetDatabase.GetAssetPath(prefab)} — 오류 {errors}, 경고 {warnings}");
                foreach (var issue in issues)
                    sb.AppendLine("    " + Prefix(issue.level) + issue.message);
            }
            sb.Insert(0, $"[MapGen] 조각 검사: {modules}개 가운데 {modules - failed}개 통과, {failed}개 실패\n");
            return sb.ToString();
        }

        static string Prefix(IssueLevel level)
        {
            switch (level)
            {
                case IssueLevel.Error: return "오류: ";
                case IssueLevel.Warning: return "경고: ";
                default: return "정보: ";
            }
        }

        // ───────────────────────────────── 검사

        public static List<ModuleIssue> Validate(GameObject prefab)
        {
            var issues = new List<ModuleIssue>();
            if (prefab == null) { issues.Add(new ModuleIssue(IssueLevel.Error, "프리팹이 없다.")); return issues; }
            var assetModule = prefab.GetComponent<MapModule>();
            if (assetModule == null) { issues.Add(new ModuleIssue(IssueLevel.Error, "뿌리에 MapModule 이 없다.")); return issues; }

            // 1. 뿌리
            var root = prefab.transform;
            if (root.localRotation != Quaternion.identity) Add(issues, IssueLevel.Error, "뿌리의 회전이 0 이 아니다.");
            if ((root.localScale - Vector3.one).sqrMagnitude > 1e-6f) Add(issues, IssueLevel.Error, "뿌리의 크기가 1 이 아니다.");
            if (root.localPosition.sqrMagnitude > 1e-6f) Add(issues, IssueLevel.Warning, "뿌리의 위치가 0 이 아니다. 놓을 때는 무시되지만 0 으로 두는 편이 헷갈리지 않는다.");
            if (assetModule.grid == null) Add(issues, IssueLevel.Warning, "격자 규격(Grid)이 비어 있어 기본값을 쓴다.");

            // 2. 발자국
            if (!CheckCells(assetModule, issues)) return issues;

            // 3. 변
            CheckEdges(assetModule, issues);

            // 4 ~ : 미리보기 씬에 만들어 놓고 잰다
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                Physics.SyncTransforms();
                var module = instance.GetComponent<MapModule>();
                var physics = scene.GetPhysicsScene();

                CheckBounds(module, instance, issues);
                CheckMaterials(instance, issues);
                var colliders = instance.GetComponentsInChildren<Collider>(false);
                if (colliders.Length == 0)
                {
                    Add(issues, IssueLevel.Error, "콜라이더가 없다. 바닥과 벽에 콜라이더를 넣어야 걸을 수 있다.");
                }
                else
                {
                    CheckFloor(module, physics, issues);
                    CheckEdgeClearance(module, physics, issues);
                }

                int markers = instance.GetComponentsInChildren<SpawnMarker>(true).Length;
                var slots = instance.GetComponentsInChildren<MapSlot>(true);
                int scenes = slots.Count(s => s.kind == MapSlotKind.Scene);
                int supports = slots.Count(s => s.kind == MapSlotKind.Support);
                module.GetCellRange(out _, out var size);
                Add(issues, IssueLevel.Info,
                    $"칸 {module.cells.Count}개 ({size.x} × {size.z}칸, {size.y}층, {size.x * module.CellSize:0.##} × {size.z * module.CellSize:0.##} m), " +
                    $"변: {DescribeEdges(module)}, 표식 {markers}, 장면 자리 {scenes}, 지지대 자리 {supports}");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
            return issues;
        }

        static void Add(List<ModuleIssue> issues, IssueLevel level, string message) => issues.Add(new ModuleIssue(level, message));

        static string DescribeEdges(MapModule module)
        {
            var faces = new List<KeyValuePair<Vector3Int, EdgeDir>>();
            module.GetOuterFaces(faces);
            int wall = 0, barrier = 0, socket = 0, open = 0;
            foreach (var f in faces)
            {
                switch (module.KindAt(f.Key, f.Value))
                {
                    case EdgeKind.Wall: wall++; break;
                    case EdgeKind.Barrier: barrier++; break;
                    case EdgeKind.Socket: socket++; break;
                    default: open++; break;
                }
            }
            return $"벽 {wall}, 가로막이 {barrier}, 연결부 {socket}, 개방 {open}";
        }

        static bool CheckCells(MapModule module, List<ModuleIssue> issues)
        {
            if (module.cells == null || module.cells.Count == 0)
            {
                Add(issues, IssueLevel.Error, "발자국이 비어 있다.");
                return false;
            }
            if (module.cells.Distinct().Count() != module.cells.Count) Add(issues, IssueLevel.Error, "발자국에 같은 칸이 두 번 들어 있다.");
            module.GetCellRange(out var min, out _);
            if (min != Vector3Int.zero)
                Add(issues, IssueLevel.Error, $"발자국이 (0, 0, 0)에서 시작하지 않는다. 가장 작은 칸이 ({min.x}, {min.y}, {min.z})이다.");

            // 칸들이 서로 붙어 있는지 (위아래 포함)
            var set = new HashSet<Vector3Int>(module.cells);
            var seen = new HashSet<Vector3Int>();
            var queue = new Queue<Vector3Int>();
            queue.Enqueue(module.cells[0]); seen.Add(module.cells[0]);
            var steps = new[] { new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0), new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1), new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0) };
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                foreach (var s in steps)
                    if (set.Contains(c + s) && seen.Add(c + s)) queue.Enqueue(c + s);
            }
            if (seen.Count != set.Count) Add(issues, IssueLevel.Error, $"발자국이 떨어져 있다. 붙어 있는 칸 {seen.Count}개, 전체 {set.Count}개.");
            return true;
        }

        static void CheckEdges(MapModule module, List<ModuleIssue> issues)
        {
            int stale = 0;
            for (int i = 0; i < module.edges.Count; i++)
            {
                var e = module.edges[i];
                if (!module.IsOuterFace(e.cell, e.dir) || e.kind == EdgeKind.Wall) { stale++; continue; }
                for (int j = 0; j < i; j++)
                    if (module.edges[j].cell == e.cell && module.edges[j].dir == e.dir) { stale++; break; }
                if (e.kind == EdgeKind.Socket)
                {
                    string where = EdgeName(e.cell, e.dir);
                    if (e.socket == null) Add(issues, IssueLevel.Error, $"{where}: 연결부인데 유형이 비어 있다.");
                    else if (e.socket.width > module.CellSize) Add(issues, IssueLevel.Error, $"{where}: 연결부 '{e.socket.label}'의 폭({e.socket.width:0.##} m)이 칸({module.CellSize:0.##} m)보다 넓다.");
                }
            }
            if (stale > 0) Add(issues, IssueLevel.Warning, $"바깥쪽 변이 아니거나 겹친 변의 값이 {stale}개 있다. 인스펙터의 '변 정리'로 지운다.");
        }

        public static string EdgeName(Vector3Int cell, EdgeDir dir)
        {
            string d = dir == EdgeDir.East ? "동(+X)" : dir == EdgeDir.North ? "북(+Z)" : dir == EdgeDir.West ? "서(-X)" : "남(-Z)";
            return $"{cell.y}층 ({cell.x}, {cell.z}) {d}";
        }

        static void CheckBounds(MapModule module, GameObject instance, List<ModuleIssue> issues)
        {
            float tol = module.grid != null ? module.grid.overhangTolerance : 0.05f;
            var foot = module.GetFootprintBounds();
            bool has = false; Bounds all = new Bounds();
            string worstName = null; float worst = 0f;

            void Consider(Bounds b, string name)
            {
                if (b.size == Vector3.zero) return;
                if (!has) { all = b; has = true; } else all.Encapsulate(b);
                float over = Mathf.Max(
                    Mathf.Max(foot.min.x - b.min.x, b.max.x - foot.max.x),
                    Mathf.Max(foot.min.z - b.min.z, b.max.z - foot.max.z));
                if (over > worst) { worst = over; worstName = name; }
            }

            foreach (var r in instance.GetComponentsInChildren<Renderer>(false)) Consider(r.bounds, r.name);
            foreach (var c in instance.GetComponentsInChildren<Collider>(false)) Consider(c.bounds, c.name + " (콜라이더)");

            if (!has) { Add(issues, IssueLevel.Error, "보이는 것이 하나도 없다."); return; }
            if (worst > tol)
                Add(issues, IssueLevel.Error,
                    $"발자국 밖으로 {worst:0.##} m 나간다 (가장 많이 나간 것: {worstName}). 조각의 범위 x {all.min.x:0.##} ~ {all.max.x:0.##}, z {all.min.z:0.##} ~ {all.max.z:0.##}, 발자국 x 0 ~ {foot.max.x:0.##}, z 0 ~ {foot.max.z:0.##}.");
            if (all.min.y < -1f)
                Add(issues, IssueLevel.Warning, $"바닥 아래로 {-all.min.y:0.##} m 내려간다.");

            // 사각형이 아닌 발자국: 비어 있어야 할 칸에 물체가 걸쳐 있는지
            module.GetCellRange(out var min, out var size);
            if (module.cells.Count < size.x * size.y * size.z)
            {
                var renderers = instance.GetComponentsInChildren<Renderer>(false);
                for (int y = 0; y < size.y; y++)
                    for (int z = 0; z < size.z; z++)
                        for (int x = 0; x < size.x; x++)
                        {
                            var c = new Vector3Int(x, y, z);
                            if (module.HasCell(c)) continue;
                            // 그 칸의 맨 아래층부터 비어 있을 때만 본다 (위층만 빈 것은 흔하다)
                            if (y > 0 && module.HasCell(new Vector3Int(x, y - 1, z))) continue;
                            var box = new Bounds(module.CellMin(c) + new Vector3(module.CellSize, module.LevelHeight, module.CellSize) * 0.5f,
                                new Vector3(module.CellSize - 0.4f, module.LevelHeight - 0.4f, module.CellSize - 0.4f));
                            var hit = renderers.FirstOrDefault(r => r.bounds.Intersects(box));
                            if (hit != null)
                                Add(issues, IssueLevel.Warning, $"발자국에 없는 칸 {y}층 ({x}, {z})에 '{hit.name}'이(가) 걸쳐 있다.");
                        }
            }
        }

        static void CheckMaterials(GameObject instance, List<ModuleIssue> issues)
        {
            var broken = new HashSet<string>();
            var notUrp = new HashSet<string>();
            foreach (var r in instance.GetComponentsInChildren<Renderer>(false))
            {
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader") { broken.Add(r.name); continue; }
                    string shader = m.shader.name;
                    if (shader == "Standard" || shader.StartsWith("Standard (") || shader.StartsWith("Legacy Shaders/")) notUrp.Add(m.name);
                }
            }
            if (broken.Count > 0) Add(issues, IssueLevel.Error, "머티리얼이 없거나 셰이더가 깨진 것: " + string.Join(", ", broken.Take(6)) + (broken.Count > 6 ? " 외" : ""));
            if (notUrp.Count > 0) Add(issues, IssueLevel.Warning, "URP용이 아닌 머티리얼(분홍색으로 나온다): " + string.Join(", ", notUrp.Take(6)) + (notUrp.Count > 6 ? " 외" : ""));
        }

        /// <summary>칸마다 바닥이 층 높이에 있는지 본다. 칸의 가운데와 네 귀퉁이 쪽을 위에서 아래로 쏜다.</summary>
        static void CheckFloor(MapModule module, PhysicsScene physics, List<ModuleIssue> issues)
        {
            float tol = module.grid != null ? module.grid.floorTolerance : 0.3f;
            float cs = module.CellSize;
            var offsets = new[] { Vector2.zero, new Vector2(-0.25f, -0.25f), new Vector2(0.25f, -0.25f), new Vector2(-0.25f, 0.25f), new Vector2(0.25f, 0.25f) };
            int upperWithout = 0, upperTotal = 0;
            foreach (var cell in module.cells)
            {
                if (cell.y > 0) upperTotal++;
                float floorY = cell.y * module.LevelHeight;
                int found = 0; float nearest = float.MaxValue;
                foreach (var o in offsets)
                {
                    var origin = module.CellCenterOnFloor(cell) + new Vector3(o.x * cs, module.LevelHeight - 0.05f, o.y * cs);
                    int n = physics.Raycast(origin, Vector3.down, rayBuffer, module.LevelHeight + tol + 0.5f);
                    bool ok = false;
                    for (int i = 0; i < n; i++)
                    {
                        float dy = rayBuffer[i].point.y - floorY;
                        if (Mathf.Abs(dy) < Mathf.Abs(nearest)) nearest = dy;
                        if (Mathf.Abs(dy) <= tol) ok = true;
                    }
                    if (ok) found++;
                }
                if (found > 0) continue;
                string near = nearest == float.MaxValue ? "아래에 아무것도 없다" : $"가장 가까운 면이 층 높이보다 {nearest:+0.##;-0.##} m";
                if (cell.y == 0) Add(issues, IssueLevel.Error, $"0층 ({cell.x}, {cell.z}) 칸에 바닥이 없다 ({near}). 바닥의 윗면은 높이 0 에 와야 한다.");
                else upperWithout++;
            }
            if (upperWithout > 0)
                Add(issues, IssueLevel.Info, $"위층 칸 {upperTotal}개 가운데 {upperWithout}개에는 층 높이의 바닥이 없다. 뚫려 있는 곳이면 괜찮다.");
        }

        /// <summary>연결부 구멍과 개방 변이 실제로 비어 있는지, 벽과 가로막이가 실제로 막혀 있는지 본다.</summary>
        static void CheckEdgeClearance(MapModule module, PhysicsScene physics, List<ModuleIssue> issues)
        {
            var grid = module.grid;
            float clearDepth = grid != null ? grid.clearDepth : 1f;
            float openHeight = grid != null ? grid.openClearHeight : 2f;
            float corner = grid != null ? grid.cornerAllowance : 0.3f;
            float cs = module.CellSize;
            var sockets = MapGenAssets.AllSocketTypes();
            float widest = sockets.Count > 0 ? Mathf.Min(cs - 0.2f, sockets.Max(s => s.width)) : Mathf.Min(cs - 0.2f, 3f);

            var faces = new List<KeyValuePair<Vector3Int, EdgeDir>>();
            module.GetOuterFaces(faces);
            foreach (var f in faces)
            {
                var edge = module.FindEdge(f.Key, f.Value);
                var kind = edge != null ? edge.kind : EdgeKind.Wall;
                module.GetEdgeFrame(f.Key, f.Value, out var center, out var along, out var outward);
                var rot = Quaternion.LookRotation(outward, Vector3.up);
                string where = EdgeName(f.Key, f.Value);

                if (kind == EdgeKind.Socket && edge.socket != null)
                {
                    // 구멍: 폭 × 높이, 경계에서 안쪽으로 clearDepth
                    string blocker = Overlap(physics, center - outward * (clearDepth * 0.5f) + Vector3.up * (0.15f + (edge.socket.height - 0.2f) * 0.5f),
                        new Vector3(edge.socket.width * 0.5f - 0.05f, (edge.socket.height - 0.2f) * 0.5f, clearDepth * 0.5f), rot);
                    if (blocker != null) Add(issues, IssueLevel.Error, $"{where}: 연결부 '{edge.socket.label}'의 구멍({edge.socket.width:0.##} × {edge.socket.height:0.##} m)이나 그 앞 {clearDepth:0.##} m가 막혀 있다 ('{blocker}').");
                }
                else if (kind == EdgeKind.Open)
                {
                    // 변 전체: 경계선 바로 안쪽. 양 끝(모서리)은 옆 변의 벽이 끝나는 자리라 뺀다
                    string blocker = Overlap(physics, center - outward * 0.2f + Vector3.up * (0.15f + (openHeight - 0.15f) * 0.5f),
                        new Vector3(Mathf.Max(0.1f, cs * 0.5f - corner), (openHeight - 0.15f) * 0.5f, 0.15f), rot);
                    if (blocker != null) Add(issues, IssueLevel.Error, $"{where}: 개방 변인데 경계에 물체가 있다 ('{blocker}').");
                    else
                    {
                        // 가운데: 옆 조각의 문이 여기로 열릴 수 있으므로 안쪽까지 비어 있어야 한다
                        blocker = Overlap(physics, center - outward * (clearDepth * 0.5f) + Vector3.up * (0.15f + (openHeight - 0.15f) * 0.5f),
                            new Vector3(widest * 0.5f, (openHeight - 0.15f) * 0.5f, clearDepth * 0.5f), rot);
                        if (blocker != null) Add(issues, IssueLevel.Error, $"{where}: 개방 변의 가운데 앞 {clearDepth:0.##} m가 막혀 있다 ('{blocker}'). 옆 조각의 문이 이쪽으로 열릴 수 있다.");
                    }
                }
                else if (f.Key.y == 0 || kind == EdgeKind.Wall)
                {
                    // 벽, 가로막이: 경계에서 안쪽 1.2 m 사이에 막는 것이 있는지 세 군데에서 본다.
                    // 위층의 가로막이는 난간이나 계단 입구라서 보지 않는다.
                    int through = 0;
                    for (int i = -1; i <= 1; i++)
                    {
                        var probe = center + along * (i * cs * 0.3f) - outward * 0.6f + Vector3.up * 1f;
                        if (Overlap(physics, probe, new Vector3(0.15f, 0.25f, 0.6f), rot) == null) through++;
                    }
                    if (through > 0)
                        Add(issues, IssueLevel.Warning, $"{where}: {(kind == EdgeKind.Wall ? "벽으로" : "가로막이로")} 적혀 있는데 높이 1 m에서 막힌 것이 없는 자리가 있다 (세 군데 가운데 {through}군데).");
                }
            }
        }

        static string Overlap(PhysicsScene physics, Vector3 center, Vector3 halfExtents, Quaternion rotation)
        {
            // 맞닿기만 한 것은 겹친 것으로 치지 않도록 조금 줄인다
            halfExtents = Vector3.Max(halfExtents - Vector3.one * 0.02f, Vector3.one * 0.01f);
            int n = physics.OverlapBox(center, halfExtents, overlapBuffer, rotation, ~0, QueryTriggerInteraction.Ignore);
            return n > 0 ? overlapBuffer[0].name : null;
        }
    }
}
