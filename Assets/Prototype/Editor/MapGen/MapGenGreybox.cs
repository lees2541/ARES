using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonProto.MapGen.EditorTools
{
    /// <summary>
    /// 그레이박스 조각 세트와 그것을 쓰는 설정, 확인용 씬을 만든다 (프로토타입 1단계).
    /// 조각은 발자국과 변의 값만으로 상자를 조립한 것이다. 팩이 없는 사람도 생성기를 돌릴 수 있다.
    /// 메뉴: Tools > Dungeon Prototype > Map Gen > Build Greybox Set
    /// 같은 이름의 프리팹과 설정은 덮어쓴다. 조각 목록과 값은 이 파일에 있다.
    /// </summary>
    public static class MapGenGreybox
    {
        public const string Folder = MapGenAssets.PrefabFolder + "/Greybox";
        public const string SettingsPath = MapGenAssets.SettingsFolder + "/MapGen_Greybox.asset";
        public const string ZonePath = MapGenAssets.SettingsFolder + "/Zone_Greybox.asset";
        public const string ScenePath = "Assets/Prototype/Scenes/MapGenPrototype.unity";
        const string MaterialFolder = "Assets/Prototype/Materials/";
        const float WallHeight = 3f, WallThickness = 0.2f;

        class EdgeSpec { public int x, z; public EdgeDir dir; public EdgeKind kind; public SocketType socket; }

        class Spec
        {
            public string name, floor = "Proto_Floor";
            public List<Vector2Int> cells = new List<Vector2Int>();
            public List<EdgeSpec> edges = new List<EdgeSpec>();
            public bool landmark, playerSpawn;
            public float weight = 1f; public int min, max;

            public Spec Rect(int w, int d)
            {
                for (int z = 0; z < d; z++) for (int x = 0; x < w; x++) cells.Add(new Vector2Int(x, z));
                return this;
            }
            public Spec Edge(int x, int z, EdgeDir dir, EdgeKind kind, SocketType socket = null)
            {
                edges.Add(new EdgeSpec { x = x, z = z, dir = dir, kind = kind, socket = socket });
                return this;
            }
        }

        [MenuItem(MapGenAssets.MenuRoot + "Build Greybox Set")]
        static void BuildMenu() => Debug.Log(BuildAll(true));

        /// <summary>그레이박스 조각, 구역 설정, 던전 설정을 만든다. withScene 이면 확인용 씬도 만든다.</summary>
        public static string BuildAll(bool withScene)
        {
            MapGenAssets.EnsureDefaults();
            MapGenAssets.EnsureFolder(Folder);
            var narrow = MapGenAssets.NarrowDoor; var wide = MapGenAssets.WideDoor;
            const EdgeKind S = EdgeKind.Socket, O = EdgeKind.Open;
            const EdgeDir E = EdgeDir.East, N = EdgeDir.North, W = EdgeDir.West, So = EdgeDir.South;

            // 입구: 12 × 12 m. 북쪽 가운데에 넓은 문 하나.
            var entrance = new Spec { name = "GB_Entrance_3x3", floor = "Proto_Extraction", playerSpawn = true }.Rect(3, 3)
                .Edge(1, 2, N, S, wide);

            // 방은 2 × 2칸(8 × 8 m)부터. 1칸짜리는 복도와 트인 바닥뿐이다. 넓은 문은 모서리가 아닌 칸에만 낸다.
            var pool = new List<Spec>
            {
                new Spec { name = "GB_Corridor_I", floor = "Proto_CorridorFloor", weight = 2f }.Rect(1, 1).Edge(0, 0, N, S, narrow).Edge(0, 0, So, S, narrow),
                new Spec { name = "GB_Corridor_L", floor = "Proto_CorridorFloor", weight = 2f }.Rect(1, 1).Edge(0, 0, N, S, narrow).Edge(0, 0, E, S, narrow),
                new Spec { name = "GB_Corridor_T", floor = "Proto_CorridorFloor", weight = 1.5f }.Rect(1, 1).Edge(0, 0, N, S, narrow).Edge(0, 0, E, S, narrow).Edge(0, 0, W, S, narrow),
                new Spec { name = "GB_Corridor_X", floor = "Proto_CorridorFloor", weight = 1f }.Rect(1, 1).Edge(0, 0, N, S, narrow).Edge(0, 0, E, S, narrow).Edge(0, 0, W, S, narrow).Edge(0, 0, So, S, narrow),
                new Spec { name = "GB_Room_2x2", weight = 3f }.Rect(2, 2).Edge(0, 0, So, S, narrow).Edge(1, 1, N, S, narrow).Edge(1, 0, E, S, narrow),
                new Spec { name = "GB_RoomDeadEnd_2x2", weight = 1f }.Rect(2, 2).Edge(0, 0, So, S, narrow),
                new Spec { name = "GB_Room_3x2", weight = 2.5f }.Rect(3, 2).Edge(1, 0, So, S, wide).Edge(1, 1, N, S, narrow).Edge(0, 1, W, S, narrow).Edge(2, 0, E, S, narrow),
                new Spec { name = "GB_Hall_4x4", floor = "Proto_Pad", weight = 1f, landmark = true, min = 1, max = 2 }.Rect(4, 4)
                    .Edge(1, 0, So, S, wide).Edge(2, 3, N, S, wide).Edge(0, 2, W, S, wide).Edge(3, 1, E, S, wide),
                // ㄱ자 방: 16 × 8 m 몸통에 8 × 8 m가 붙은 모양 (12칸)
                new Spec { name = "GB_RoomL_12", weight = 1.5f }.Rect(4, 2).Edge(3, 0, E, S, narrow).Edge(1, 0, So, S, narrow).Edge(0, 3, N, S, narrow),
                new Spec { name = "GB_Open_1x1", floor = "Proto_Ground", weight = 1.5f }.Rect(1, 1).Edge(0, 0, N, O).Edge(0, 0, E, O).Edge(0, 0, W, O).Edge(0, 0, So, O),
                new Spec { name = "GB_Open_2x2", floor = "Proto_Ground", weight = 1.5f }.Rect(2, 2)
                    .Edge(0, 0, So, O).Edge(1, 0, So, O).Edge(0, 1, N, O).Edge(1, 1, N, O).Edge(0, 0, W, O).Edge(0, 1, W, O).Edge(1, 0, E, O).Edge(1, 1, E, O),
            };
            // ㄱ자의 붙은 부분
            var l = pool.First(p => p.name == "GB_RoomL_12");
            l.cells.Add(new Vector2Int(0, 2)); l.cells.Add(new Vector2Int(1, 2)); l.cells.Add(new Vector2Int(0, 3)); l.cells.Add(new Vector2Int(1, 3));

            var entrancePrefab = BuildModule(entrance);
            var built = new List<KeyValuePair<Spec, MapModule>>();
            foreach (var spec in pool) built.Add(new KeyValuePair<Spec, MapModule>(spec, BuildModule(spec)));

            // 구역 설정과 던전 설정. 값은 임시다.
            var zone = AssetDatabase.LoadAssetAtPath<ZoneSettings>(ZonePath);
            if (zone == null) { zone = ScriptableObject.CreateInstance<ZoneSettings>(); AssetDatabase.CreateAsset(zone, ZonePath); }
            zone.label = "그레이박스";
            zone.modules = built.Select(b => new ModuleEntry { prefab = b.Value, weight = b.Key.weight, minCount = b.Key.min, maxCount = b.Key.max }).ToList();
            EditorUtility.SetDirty(zone);

            var settings = AssetDatabase.LoadAssetAtPath<MapGenSettings>(SettingsPath);
            if (settings == null) { settings = ScriptableObject.CreateInstance<MapGenSettings>(); AssetDatabase.CreateAsset(settings, SettingsPath); }
            settings.grid = MapGenAssets.Grid;
            settings.entrance = entrancePrefab;
            settings.zones = new List<ZoneSettings> { zone };
            settings.closureMaterial = LoadMaterial("Proto_Wall");
            settings.blockerMaterial = LoadMaterial("Proto_Crate");
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            string scene = withScene ? EnsureScene(ScenePath, settings) : "(씬은 만들지 않음)";
            return $"[MapGen] 그레이박스 조각 {built.Count + 1}개를 만들었습니다 ({Folder}). 설정: {SettingsPath}. 씬: {scene}";
        }

        static Material LoadMaterial(string name) => AssetDatabase.LoadAssetAtPath<Material>(MaterialFolder + name + ".mat");

        // ───────────────────────────────── 조각 조립

        static MapModule BuildModule(Spec spec)
        {
            string path = Folder + "/" + spec.name + ".prefab";
            var grid = MapGenAssets.Grid;
            float cs = grid.cellSize;
            var floorMat = LoadMaterial(spec.floor); var wallMat = LoadMaterial("Proto_Wall"); var frameMat = LoadMaterial("Proto_DoorFrame");

            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject(spec.name);
                SceneManager.MoveGameObjectToScene(root, scene);
                var module = root.AddComponent<MapModule>();
                module.grid = grid;
                module.isLandmark = spec.landmark;
                module.cells = spec.cells.Select(c => new Vector3Int(c.x, 0, c.y)).ToList();
                foreach (var e in spec.edges) module.SetEdge(new Vector3Int(e.x, 0, e.z), e.dir, e.kind, e.socket);

                var geo = new GameObject("Geometry").transform;
                geo.SetParent(root.transform, false);
                foreach (var c in module.cells)
                    Cube(geo, "Floor", module.CellCenterOnFloor(c) + Vector3.down * 0.1f, Quaternion.identity, new Vector3(cs, 0.2f, cs), floorMat);

                var faces = new List<KeyValuePair<Vector3Int, EdgeDir>>();
                module.GetOuterFaces(faces);
                foreach (var f in faces)
                {
                    var edge = module.FindEdge(f.Key, f.Value);
                    var kind = edge != null ? edge.kind : EdgeKind.Wall;
                    module.GetEdgeFrame(f.Key, f.Value, out var center, out var along, out var outward);
                    var rot = Quaternion.LookRotation(outward, Vector3.up);
                    var inner = center - outward * (WallThickness * 0.5f);   // 벽은 경계선 안쪽에 둔다
                    if (kind == EdgeKind.Wall)
                    {
                        Cube(geo, "Wall", inner + Vector3.up * (WallHeight * 0.5f), rot, new Vector3(cs, WallHeight, WallThickness), wallMat);
                    }
                    else if (kind == EdgeKind.Barrier)
                    {
                        Cube(geo, "Barrier", inner + Vector3.up * 0.55f, rot, new Vector3(cs, 1.1f, 0.1f), frameMat);
                    }
                    else if (kind == EdgeKind.Socket && edge.socket != null)
                    {
                        // 구멍의 양옆과 위를 벽으로 채운다. 구멍 자리는 비운다.
                        float w = edge.socket.width, h = edge.socket.height, side = (cs - w) * 0.5f;
                        if (side > 0.01f)
                        {
                            Cube(geo, "WallL", inner - along * (w * 0.5f + side * 0.5f) + Vector3.up * (WallHeight * 0.5f), rot, new Vector3(side, WallHeight, WallThickness), wallMat);
                            Cube(geo, "WallR", inner + along * (w * 0.5f + side * 0.5f) + Vector3.up * (WallHeight * 0.5f), rot, new Vector3(side, WallHeight, WallThickness), wallMat);
                        }
                        if (WallHeight - h > 0.01f)
                            Cube(geo, "Lintel", inner + Vector3.up * (h + (WallHeight - h) * 0.5f), rot, new Vector3(w, WallHeight - h, WallThickness), frameMat);
                    }
                }

                if (spec.playerSpawn)
                {
                    var marker = new GameObject("PlayerSpawn");
                    marker.transform.SetParent(root.transform, false);
                    module.GetCellRange(out _, out var size);
                    marker.transform.localPosition = new Vector3(size.x * cs * 0.5f, 0f, size.z * cs * 0.5f);
                    marker.AddComponent<SpawnMarker>().kind = SpawnKind.PlayerSpawn;
                }

                var saved = PrefabUtility.SaveAsPrefabAsset(root, path);
                return saved.GetComponent<MapModule>();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        static void Cube(Transform parent, string name, Vector3 center, Quaternion rotation, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = rotation;
            go.transform.localScale = size;
            if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;
        }

        // ───────────────────────────────── 확인용 씬

        /// <summary>
        /// 확인용 씬을 만들거나, 있으면 빠진 것(걷는 플레이어 등)만 채운다.
        /// 지금 열려 있는 씬은 그대로 두고, 대상 씬을 잠깐 덧붙여 열어 저장한 뒤 닫는다.
        /// 대상 씬이 이미 열려 있으면 건드리지 않는다 (작업 중일 수 있다).
        /// </summary>
        public static string EnsureScene(string path, MapGenSettings settings)
        {
            if (SceneManager.GetSceneByPath(path).isLoaded) return path + " (열려 있어서 건드리지 않음)";
            bool exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null;
            var scene = exists
                ? EditorSceneManager.OpenScene(path, OpenSceneMode.Additive)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                var roots = scene.GetRootGameObjects();
                if (!roots.Any(r => r.GetComponentInChildren<Light>() != null && r.GetComponent<MapGenWalker>() == null))
                {
                    var lightGo = new GameObject("Directional Light");
                    SceneManager.MoveGameObjectToScene(lightGo, scene);
                    var light = lightGo.AddComponent<Light>();
                    light.type = LightType.Directional; light.intensity = 1.1f;
                    lightGo.transform.rotation = Quaternion.Euler(50f, 30f, 0f);
                }

                var builder = roots.Select(r => r.GetComponent<MapBuilder>()).FirstOrDefault(c => c != null);
                if (builder == null)
                {
                    var builderGo = new GameObject("MapGen");
                    SceneManager.MoveGameObjectToScene(builderGo, scene);
                    builder = builderGo.AddComponent<MapBuilder>();
                }
                if (builder.settings == null) builder.settings = settings;

                // 위에서 내려다보는 카메라. 플레이 중 Tab 으로 바꿔 본다.
                var overviewGo = roots.FirstOrDefault(r => r.name == "Overview Camera");
                if (overviewGo == null)
                {
                    overviewGo = new GameObject("Overview Camera");
                    SceneManager.MoveGameObjectToScene(overviewGo, scene);
                    overviewGo.AddComponent<Camera>();
                }
                var overview = overviewGo.GetComponent<Camera>();
                overviewGo.tag = "Untagged";
                float w = settings.sizeInCells.x * settings.CellSize, d = settings.sizeInCells.z * settings.CellSize;
                overview.orthographic = true; overview.orthographicSize = Mathf.Max(w, d) * 0.55f; overview.farClipPlane = 300f;
                overviewGo.transform.SetPositionAndRotation(new Vector3(w * 0.5f, 120f, d * 0.5f), Quaternion.Euler(90f, 0f, 0f));

                if (!roots.Any(r => r.GetComponent<MapGenWalker>() != null)) CreateWalker(scene, overview);
                EditorSceneManager.SaveScene(scene, path);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
            return path + (exists ? " (빠진 것만 채움)" : " (새로 만듦)");
        }

        /// <summary>걷는 플레이어: 캐릭터 컨트롤러, 눈높이의 카메라, 손전등.</summary>
        static void CreateWalker(Scene scene, Camera overview)
        {
            var root = new GameObject("Walker");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.transform.position = new Vector3(2f, 0.2f, 2f);
            var cc = root.AddComponent<CharacterController>();
            cc.height = 1.8f; cc.radius = 0.35f; cc.center = new Vector3(0f, 0.9f, 0f);
            cc.stepOffset = 0.4f; cc.slopeLimit = 50f;   // 캣워크 계단의 경사면이 약 37 ~ 42도다
            var walker = root.AddComponent<MapGenWalker>();

            var pivot = new GameObject("CameraPivot");
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.localPosition = new Vector3(0f, 1.6f, 0f);
            pivot.tag = "MainCamera";
            var cam = pivot.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f; cam.farClipPlane = 300f; cam.fieldOfView = 70f;
            pivot.AddComponent<AudioListener>();

            var lightGo = new GameObject("Flashlight");
            lightGo.transform.SetParent(pivot.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Spot; light.range = 30f; light.spotAngle = 75f; light.intensity = 6f;

            walker.cameraPivot = pivot.transform; walker.walkCamera = cam; walker.flashlight = light; walker.overviewCamera = overview;
        }
    }
}
