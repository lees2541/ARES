using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DungeonProto.TileGen.Core;

namespace DungeonProto.TileGen.EditorTools
{
    /// <summary>
    /// 그레이박스 시험 세트를 만든다. GreyboxCatalog 에 글로 적어 둔 정의로 조각 프리팹(기본 도형),
    /// 소켓, 조각 묶음, 구간 규칙, 던전 흐름 에셋과 시험 씬을 만든다.
    /// 다시 실행하면 같은 이름의 에셋을 정의대로 덮어쓴다. 정의에 없는 조각(담당자가 손으로 만든 것)은 건드리지 않는다.
    /// 조각을 손으로 만들 때 참고할 본보기이기도 하다: 프리팹을 열어 문 자리와 막음이 어떻게 들어 있는지 보면 된다.
    /// </summary>
    public static class TileGenGreybox
    {
        public const string PrefabRoot = "Assets/Prototype/Prefabs/TileGen";
        public const string SettingsRoot = "Assets/Prototype/Settings/TileGen";
        public const string MaterialRoot = "Assets/Prototype/Materials/TileGen";
        public const string ScenePath = "Assets/Prototype/Scenes/TileGenPrototype.unity";
        const string ProtoMaterials = "Assets/Prototype/Materials";
        const string CommonFolder = "Common";

        const float WallThickness = 0.2f;

        class Materials
        {
            public Material wall, ceiling, frame, blocker, prop, propDark, machine, portal;
            public readonly Dictionary<string, Material> floors = new Dictionary<string, Material>();
            public Material Floor(string zone) => floors.TryGetValue(zone, out Material m) ? m : floors[""];
        }

        [MenuItem("Tools/Dungeon Prototype/Tile Gen/Build Greybox Set")]
        public static void BuildMenu() => Debug.Log(Build());

        /// <summary>그레이박스 세트를 만들고 무엇을 만들었는지 글로 돌려준다.</summary>
        public static string Build()
        {
            CatalogDef c = GreyboxCatalog.Build();
            Materials mats = BuildMaterials();

            // 소켓
            var sockets = new Dictionary<string, DoorSocket>();
            foreach (SocketDef def in c.sockets)
            {
                var socket = LoadOrCreate<DoorSocket>($"{SettingsRoot}/{Folder(def.zone)}/Socket_{def.name}.asset");
                socket.label = def.label;
                socket.size = new Vector2(def.width, def.height);
                socket.gizmoColor = def.name == "Open" ? new Color(1f, 0.9f, 0.2f) : string.IsNullOrEmpty(def.zone) ? new Color(0.2f, 0.9f, 1f) : new Color(0.8f, 0.5f, 1f);
                EditorUtility.SetDirty(socket);
                sockets[def.name] = socket;
            }
            foreach (SocketDef def in c.sockets)
            {
                var also = new List<DoorSocket>();
                foreach (string other in def.alsoMatches)
                    if (sockets.TryGetValue(other, out DoorSocket o)) also.Add(o);
                sockets[def.name].alsoMatches = also.ToArray();
            }

            // 미로 모듈 안에 무작위로 놓을 옷장 (기본 도형)
            GameObject[] wardrobes =
            {
                BuildProp("Prop_Wardrobe_A", GreyboxCatalog.ZoneWardrobe, new Vector3(1.0f, 2.0f, 0.6f), mats.prop),
                BuildProp("Prop_Wardrobe_B", GreyboxCatalog.ZoneWardrobe, new Vector3(1.2f, 1.8f, 0.6f), mats.propDark),
            };

            // 조각
            var tiles = new Dictionary<string, DungeonTile>();
            foreach (TileDef def in c.tiles)
                tiles[def.name] = BuildTile(def, sockets, mats, wardrobes);

            // 조각 묶음
            var sets = new Dictionary<string, TileSet>();
            foreach (SetDef def in c.sets)
            {
                string zone = def.entries.Count > 0 ? c.tiles[c.TileIndex(def.entries[0].tile)].zone : "";
                var set = LoadOrCreate<TileSet>($"{SettingsRoot}/{Folder(zone)}/{def.name}.asset");
                set.entries = new List<TileSetEntry>();
                foreach (SetEntryDef e in def.entries)
                    set.entries.Add(new TileSetEntry { tile = tiles[e.tile], mainWeight = e.mainWeight, branchWeight = e.branchWeight });
                EditorUtility.SetDirty(set);
                sets[def.name] = set;
            }

            // 구간 규칙
            var archetypes = new Dictionary<string, PathArchetype>();
            foreach (ArchetypeDef def in c.archetypes)
            {
                var a = LoadOrCreate<PathArchetype>($"{SettingsRoot}/{Folder(def.zone)}/{def.name}.asset");
                a.zone = def.zone;
                a.tileSets = Pick(sets, def.sets);
                a.branchCapSets = Pick(sets, def.capSets);
                a.branchCount = new Vector2Int(def.branchCountMin, def.branchCountMax);
                a.branchDepth = new Vector2Int(def.branchDepthMin, def.branchDepthMax);
                a.straighten = def.straighten;
                a.subBranchChance = def.subBranchChance;
                a.keepDeadEnds = def.keepDeadEnds;
                EditorUtility.SetDirty(a);
                archetypes[def.name] = a;
            }

            // 던전 흐름
            foreach (FlowDef def in c.flows)
            {
                var flow = LoadOrCreate<DungeonFlow>($"{SettingsRoot}/{CommonFolder}/{def.name}.asset");
                flow.length = new Vector2Int(def.lengthMin, def.lengthMax);
                flow.connectionChance = def.connectionChance;
                flow.openZones = def.openZones;
                flow.trimCorridorEnds = def.trimCorridorEnds;
                flow.steps = new List<FlowStep>();
                foreach (StepDef s in def.steps)
                {
                    var step = new FlowStep
                    {
                        label = s.label,
                        type = s.isNode ? FlowStepType.Node : FlowStepType.Line,
                        zone = s.zone,
                        portalBefore = s.portalBefore,
                        lineLength = s.length,
                    };
                    if (s.isNode)
                    {
                        step.nodeTileSets = Pick(sets, s.sets);
                        if (!string.IsNullOrEmpty(s.branchArchetype)) step.nodeBranchArchetype = archetypes[s.branchArchetype];
                    }
                    else
                    {
                        step.archetypes = Pick(archetypes, s.archetypes);
                    }
                    flow.steps.Add(step);
                }
                flow.injected = new List<InjectedTile>();
                foreach (InjectedDef inj in def.injected)
                {
                    flow.injected.Add(new InjectedTile
                    {
                        label = inj.label, zone = inj.zone, tileSets = Pick(sets, inj.sets),
                        depthRange = new Vector2(inj.depthMin, inj.depthMax), onMainPath = inj.onMainPath, required = inj.required,
                    });
                }
                EditorUtility.SetDirty(flow);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return $"[TileGen] 그레이박스 세트: 소켓 {sockets.Count}, 조각 {tiles.Count}, 조각 묶음 {sets.Count}, 구간 규칙 {archetypes.Count}, 던전 흐름 {c.flows.Count}";
        }

        public static string SampleFlowPath => $"{SettingsRoot}/{CommonFolder}/{GreyboxCatalog.SampleFlow}.asset";

        /// <summary>시험 씬을 만든다. 생성기, 조명, 걸어 볼 캐릭터가 들어 있고 플레이를 시작하면 맵을 만든다.</summary>
        [MenuItem("Tools/Dungeon Prototype/Tile Gen/Create Test Scene")]
        public static void CreateTestSceneMenu()
        {
            // 열려 있는 씬에 저장하지 않은 변경이 있으면 먼저 묻는다
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Debug.Log(CreateTestScene());
        }

        public static string CreateTestScene()
        {
            if (AssetDatabase.LoadAssetAtPath<DungeonFlow>(SampleFlowPath) == null) Build();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 에셋은 새 씬을 연 뒤에 불러온다. 씬을 바꾸면 Unity 가 쓰이지 않는 에셋을 내려서,
            // 그 전에 불러 둔 참조는 비어 버린다 (생성기의 던전 흐름 칸이 빈 채로 저장됐다)
            var flow = AssetDatabase.LoadAssetAtPath<DungeonFlow>(SampleFlowPath);
            Materials mats = BuildMaterials();

            var lightGo = new GameObject("Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(55f, -30f, 0f);

            var genGo = new GameObject("TileDungeon");
            var gen = genGo.AddComponent<TileDungeonGenerator>();
            gen.flow = flow;
            gen.seed = 3;
            gen.generateOnAwake = true;
            gen.fallbackBlockerMaterial = mats.blocker;
            gen.portalMaterial = mats.portal;

            CreateWalker(gen);

            EnsureFolder("Assets/Prototype/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            return $"[TileGen] 시험 씬을 만들었다: {ScenePath}";
        }

        static void CreateWalker(TileDungeonGenerator gen)
        {
            var p = new GameObject("Walker");
            var cc = p.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = 0.35f;
            cc.center = new Vector3(0f, 0.9f, 0f);

            Transform camRoot = new GameObject("CameraRoot").transform;
            camRoot.SetParent(p.transform, false);
            camRoot.localPosition = new Vector3(0f, 1.65f, 0f);

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(camRoot, false);
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.fieldOfView = 70f;
            camGo.AddComponent<AudioListener>();

            var flashGo = new GameObject("Flashlight");
            flashGo.transform.SetParent(camGo.transform, false);
            var fl = flashGo.AddComponent<Light>();
            fl.type = LightType.Spot;
            fl.range = 28f;
            fl.spotAngle = 60f;
            fl.intensity = 4f;

            var walker = p.AddComponent<TileGenWalker>();
            walker.cameraRoot = camRoot;
            walker.flashlight = fl;
            walker.generator = gen;
        }

        // ------------------------------------------------------------ 조각 프리팹

        static DungeonTile BuildTile(TileDef def, Dictionary<string, DoorSocket> sockets, Materials mats, GameObject[] wardrobes)
        {
            float w = def.cellsX * TileStandard.CellSize;
            float d = def.cellsZ * TileStandard.CellSize;
            float h = def.levels * TileStandard.LevelHeight;

            var root = new GameObject(def.name);
            try
            {
                var tile = root.AddComponent<DungeonTile>();
                tile.zone = def.zone;
                tile.kind = def.kind;
                tile.cells = new Vector3Int(def.cellsX, def.levels, def.cellsZ);
                tile.allowRotation = def.allowRotation;
                tile.repeat = def.repeat;

                // 바닥과 천장. 걷는 바닥의 윗면이 높이 0 이다
                Box(root.transform, "Floor", new Vector3(w * 0.5f, -0.1f, d * 0.5f), Quaternion.identity, new Vector3(w, 0.2f, d), mats.Floor(def.zone));
                Ceiling(root.transform, w, d, h, mats.ceiling);

                // 벽: 변마다 칸 하나씩. 문 자리가 있는 칸은 소켓 크기만큼 비운다
                Transform walls = new GameObject("Walls").transform;
                walls.SetParent(root.transform, false);
                for (int side = 0; side < 4; side++)
                {
                    int count = (side == TileStandard.North || side == TileStandard.South) ? def.cellsX : def.cellsZ;
                    for (int cell = 0; cell < count; cell++)
                    {
                        Vec3 at = TileStandard.DoorwayPosition(def.cellsX, def.cellsZ, side, cell, 0);
                        var pos = new Vector3(at.x, at.y, at.z);
                        Quaternion rot = Quaternion.Euler(0f, 90f * side, 0f);
                        DoorDef door = def.doors.Find(x => x.side == side && x.cell == cell && x.level == 0);
                        if (door == null)
                        {
                            WallPiece(walls, "Wall", pos, rot, 0f, TileStandard.CellSize, 0f, h, mats.wall);
                            continue;
                        }

                        DoorSocket socket = sockets[door.socket];
                        float half = socket.size.x * 0.5f;
                        float sideWidth = TileStandard.CellSize * 0.5f - half;
                        if (sideWidth > 0.01f)
                        {
                            WallPiece(walls, "Wall", pos, rot, -(half + sideWidth * 0.5f), sideWidth, 0f, h, mats.wall);
                            WallPiece(walls, "Wall", pos, rot, half + sideWidth * 0.5f, sideWidth, 0f, h, mats.wall);
                        }
                        if (h - socket.size.y > 0.01f)
                            WallPiece(walls, "Wall_Top", pos, rot, 0f, socket.size.x, socket.size.y, h, mats.wall);

                        BuildDoorway(root.transform, door, socket, pos, rot, mats);
                    }
                }

                if (def.playerSpawn)
                {
                    var spawn = new GameObject("PlayerSpawn").AddComponent<SpawnMarker>();
                    spawn.kind = SpawnKind.PlayerSpawn;
                    spawn.transform.SetParent(root.transform, false);
                    spawn.transform.localPosition = new Vector3(w * 0.5f, 0.05f, d * 0.5f);
                }

                // 모듈 구석에 무작위로 놓이는 옷장 자리. 구석은 문 자리(변의 가운데) 앞을 가리지 않는다
                Vector3[] corners =
                {
                    new Vector3(0.8f, 0f, 0.8f), new Vector3(w - 0.8f, 0f, d - 0.8f), new Vector3(0.8f, 0f, d - 0.8f), new Vector3(w - 0.8f, 0f, 0.8f),
                };
                for (int i = 0; i < def.propSlots && i < corners.Length; i++)
                {
                    var slot = new GameObject($"PropSlot_{i + 1}").AddComponent<TileRandomPrefab>();
                    slot.transform.SetParent(root.transform, false);
                    slot.transform.localPosition = corners[i];
                    slot.prefabs = wardrobes;
                    slot.emptyChance = 0.3f;
                    slot.randomQuarterTurn = true;
                }

                Decorate(def, root.transform, w, d, mats);

                string folder = $"{PrefabRoot}/{Folder(def.zone)}";
                EnsureFolder(folder);
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, $"{folder}/{def.name}.prefab");
                return saved.GetComponent<DungeonTile>();
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static void BuildDoorway(Transform root, DoorDef door, DoorSocket socket, Vector3 pos, Quaternion rot, Materials mats)
        {
            string sideName = door.side == TileStandard.North ? "N" : door.side == TileStandard.East ? "E" : door.side == TileStandard.South ? "S" : "W";
            var go = new GameObject($"Doorway_{sideName}{door.cell}");
            go.transform.SetParent(root, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            var doorway = go.AddComponent<TileDoorway>();
            doorway.socket = socket;
            doorway.role = door.role;

            float sw = socket.size.x, sh = socket.size.y;

            // 막혔을 때 켜는 것: 구멍을 메우는 벽. 경계 안쪽에 둔다
            GameObject blocker = Box(go.transform, "Blocker", new Vector3(0f, sh * 0.5f, -WallThickness * 0.5f), Quaternion.identity, new Vector3(sw, sh, WallThickness), mats.blocker);
            blocker.SetActive(false);
            doorway.unusedObjects = new[] { blocker };

            // 이어졌을 때 켜는 것: 문틀. 한 칸이 통째로 트이는 소켓에는 문틀을 두지 않는다
            if (sw < TileStandard.CellSize - 0.01f)
            {
                var frame = new GameObject("Frame");
                frame.transform.SetParent(go.transform, false);
                const float Bar = 0.12f, Depth = 0.3f;
                Box(frame.transform, "Post_L", new Vector3(-(sw * 0.5f - Bar * 0.5f), sh * 0.5f, -Depth * 0.5f), Quaternion.identity, new Vector3(Bar, sh, Depth), mats.frame, false);
                Box(frame.transform, "Post_R", new Vector3(sw * 0.5f - Bar * 0.5f, sh * 0.5f, -Depth * 0.5f), Quaternion.identity, new Vector3(Bar, sh, Depth), mats.frame, false);
                Box(frame.transform, "Top", new Vector3(0f, sh - Bar * 0.5f, -Depth * 0.5f), Quaternion.identity, new Vector3(sw, Bar, Depth), mats.frame, false);
                frame.SetActive(false);
                doorway.usedObjects = new[] { frame };
            }
        }

        /// <summary>조각이 무엇인지 알아볼 수 있을 만큼만 기본 도형을 놓는다. 기획의 장치를 흉내 낸 자리 표시다.</summary>
        static void Decorate(TileDef def, Transform root, float w, float d, Materials mats)
        {
            switch (def.name)
            {
                case "Cafeteria":
                {
                    // 북쪽 변은 카운터. 테이블은 후보를 놓아 두고 몇 개만 남긴다 (TilePropGroup)
                    Box(root, "Counter", new Vector3(w * 0.5f, 0.55f, d - 1.2f), Quaternion.identity, new Vector3(w - 4f, 1.1f, 1f), mats.machine);
                    var group = new GameObject("Tables").AddComponent<TilePropGroup>();
                    group.transform.SetParent(root, false);
                    var tables = new List<GameObject>();
                    for (int x = 0; x < 3; x++)
                        for (int z = 0; z < 2; z++)
                            tables.Add(Box(group.transform, $"Table_{x}{z}", new Vector3(6f + x * 6f, 0.4f, 5f + z * 4f), Quaternion.identity, new Vector3(1.8f, 0.8f, 0.9f), mats.prop));
                    group.objects = tables.ToArray();
                    group.keepCount = new Vector2Int(3, 6);
                    break;
                }
                case "Assembly_Hall":
                    Box(root, "Conveyor", new Vector3(w * 0.5f, 0.45f, d * 0.5f + 3f), Quaternion.identity, new Vector3(w - 8f, 0.9f, 1.2f), mats.machine);
                    break;
                case "Mart_Floor":
                    for (int x = 0; x < 2; x++)
                        for (int z = 0; z < 2; z++)
                            Box(root, $"Shelf_{x}{z}", new Vector3(3f + x * 6f, 1f, 3f + z * 6f), Quaternion.identity, new Vector3(2.5f, 2f, 0.8f), mats.propDark);
                    break;
                case "Mart_Checkout":
                    Box(root, "CheckoutCounter", new Vector3(5.5f, 0.5f, 4.5f), Quaternion.identity, new Vector3(0.8f, 1f, 2.4f), mats.machine);
                    break;
                case "Mart_Tasting":
                    Box(root, "TastingStand", new Vector3(w * 0.5f, 0.5f, d - 1.5f), Quaternion.identity, new Vector3(1.6f, 1f, 0.8f), mats.machine);
                    break;
                case "Ward_Portal":
                    // 포탈이 놓일 자리의 표시. 시험용 포탈과 겹치므로 콜라이더는 넣지 않는다
                    Box(root, "PortalWardrobe", new Vector3(w * 0.5f, 1.1f, d - 0.6f), Quaternion.identity, new Vector3(1.4f, 2.2f, 0.6f), mats.portal, false);
                    break;
                case "WH_Bay":
                case "WH_Hall":
                    Box(root, "Crates", new Vector3(1.4f, 0.6f, 1.4f), Quaternion.identity, new Vector3(1.2f, 1.2f, 1.2f), mats.prop);
                    Box(root, "Crates_2", new Vector3(w - 1.4f, 0.6f, d - 1.4f), Quaternion.identity, new Vector3(1.2f, 1.2f, 1.2f), mats.prop);
                    break;
            }
        }

        static GameObject BuildProp(string name, string zone, Vector3 size, Material mat)
        {
            var root = new GameObject(name);
            try
            {
                // 원점이 바닥 가운데에 오게 한다
                Box(root.transform, "Body", new Vector3(0f, size.y * 0.5f, 0f), Quaternion.identity, size, mat);
                string folder = $"{PrefabRoot}/{Folder(zone)}/Props";
                EnsureFolder(folder);
                return PrefabUtility.SaveAsPrefabAsset(root, $"{folder}/{name}.prefab");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // ------------------------------------------------------------ 기본 도형

        static GameObject Box(Transform parent, string name, Vector3 localPosition, Quaternion localRotation, Vector3 size, Material mat, bool collider = true)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;
            go.transform.localScale = size;
            if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        /// <summary>
        /// 벽 한 장. pos 와 rot 은 칸 변의 가운데와 바깥 방향이고, offset 은 변을 따라 옮기는 거리다.
        /// 벽은 경계선 안쪽에 둔다 (맞닿은 두 조각의 벽이 등을 맞댄다).
        /// </summary>
        static void WallPiece(Transform parent, string name, Vector3 pos, Quaternion rot, float offset, float width, float bottom, float top, Material mat)
        {
            var local = new Vector3(offset, (bottom + top) * 0.5f, -WallThickness * 0.5f);
            Box(parent, name, pos + rot * local, rot, new Vector3(width, top - bottom, WallThickness), mat);
        }

        static void Ceiling(Transform parent, float w, float d, float h, Material mat)
        {
            // 아래에서만 보이는 한 면짜리 판. 위에서 내려다볼 때는 보이지 않아서 맵을 확인하기 쉽다
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "Ceiling";
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(w * 0.5f, h - 0.01f, d * 0.5f);
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            go.transform.localScale = new Vector3(w, d, 1f);
            var renderer = go.GetComponent<MeshRenderer>();
            if (mat != null) renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ------------------------------------------------------------ 에셋

        static Materials BuildMaterials()
        {
            var m = new Materials
            {
                wall = Existing("Proto_Wall"),
                ceiling = Existing("Proto_Ceiling"),
                frame = Existing("Proto_DoorFrame"),
                prop = Existing("Proto_Prop"),
                propDark = Existing("Proto_PropDark"),
                machine = Existing("Proto_Machine"),
                blocker = Colored("TG_Blocker", new Color(0.35f, 0.33f, 0.36f)),
                portal = Colored("TG_Portal", new Color(0.9f, 0.3f, 0.8f)),
            };
            // 구역마다 바닥 색을 달리해서 위에서 봤을 때 구역이 구분되게 한다
            m.floors[""] = Colored("TG_Floor_Common", new Color(0.5f, 0.5f, 0.5f));
            m.floors[GreyboxCatalog.ZoneEntrance] = Colored("TG_Floor_Entrance", new Color(0.45f, 0.55f, 0.65f));
            m.floors[GreyboxCatalog.ZoneWarehouse] = Colored("TG_Floor_Warehouse", new Color(0.55f, 0.45f, 0.35f));
            m.floors[GreyboxCatalog.ZoneAssembly] = Colored("TG_Floor_Assembly", new Color(0.35f, 0.45f, 0.7f));
            m.floors[GreyboxCatalog.ZoneWardrobe] = Colored("TG_Floor_Wardrobe", new Color(0.55f, 0.4f, 0.7f));
            m.floors[GreyboxCatalog.ZoneMart] = Colored("TG_Floor_Mart", new Color(0.4f, 0.65f, 0.4f));
            m.floors[GreyboxCatalog.ZoneCafeteria] = Colored("TG_Floor_Cafeteria", new Color(0.8f, 0.6f, 0.3f));
            return m;
        }

        static Material Existing(string name)
        {
            return AssetDatabase.LoadAssetAtPath<Material>($"{ProtoMaterials}/{name}.mat");
        }

        static Material Colored(string name, Color color)
        {
            EnsureFolder(MaterialRoot);
            string path = $"{MaterialRoot}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) shader = Shader.Find("Standard");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static T LoadOrCreate<T>(string path) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset;
            EnsureFolder(System.IO.Path.GetDirectoryName(path).Replace('\\', '/'));
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        static T[] Pick<T>(Dictionary<string, T> from, string[] names)
        {
            var list = new List<T>();
            foreach (string name in names)
                if (from.TryGetValue(name, out T value)) list.Add(value);
            return list.ToArray();
        }

        static string Folder(string zone) => string.IsNullOrEmpty(zone) ? CommonFolder : zone;

        /// <summary>폴더를 위에서부터 하나씩 만든다. AssetDatabase 로 만들어야 .meta 가 같이 생긴다.</summary>
        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(path);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
