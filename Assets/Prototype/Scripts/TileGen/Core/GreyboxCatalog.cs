using System;
using System.Collections.Generic;

namespace DungeonProto.TileGen.Core
{
    // 그레이박스 시험 세트의 정의. 조각의 모양(칸 수, 문 자리), 조각 묶음, 구간 규칙, 던전 흐름을 글로 적어 둔다.
    // 에디터 도구(TileGenGreybox)가 이 정의로 프리팹과 에셋을 만들고, Unity 없는 시험도 같은 정의를 쓴다.
    // 구역의 차례와 수치는 생성기를 시험하려고 넣은 예시다. 기획으로 정한 것이 아니다.

    public class SocketDef
    {
        public string name, label;
        /// <summary>구역 안에서만 쓰는 소켓이면 그 구역. 비어 있으면 모든 구역이 함께 쓰는 표준 소켓이다.</summary>
        public string zone = "";
        public float width, height;
        public string[] alsoMatches = Array.Empty<string>();
    }

    public class DoorDef
    {
        public int side, cell, level;
        public string socket;
        public DoorwayRole role;
    }

    public class TileDef
    {
        public string name, zone = "", note = "";
        public TileKind kind;
        public int cellsX = 1, cellsZ = 1, levels = 1;
        public bool allowRotation = true;
        public TileRepeat repeat;
        public readonly List<DoorDef> doors = new List<DoorDef>();
        /// <summary>그레이박스 프리팹에 넣을 소품 자리의 수 (TileRandomPrefab).</summary>
        public int propSlots;
        /// <summary>플레이어 시작 표식을 넣는다.</summary>
        public bool playerSpawn;

        public TileDef Door(int side, int cell, string socket = "Door", DoorwayRole role = DoorwayRole.Any, int level = 0)
        {
            doors.Add(new DoorDef { side = side, cell = cell, level = level, socket = socket, role = role });
            return this;
        }
    }

    public class SetEntryDef
    {
        public string tile;
        public float mainWeight = 1f, branchWeight = 1f;
    }

    public class SetDef
    {
        public string name;
        public readonly List<SetEntryDef> entries = new List<SetEntryDef>();

        public SetDef Add(string tile, float mainWeight = 1f, float branchWeight = 1f)
        {
            entries.Add(new SetEntryDef { tile = tile, mainWeight = mainWeight, branchWeight = branchWeight });
            return this;
        }
    }

    public class ArchetypeDef
    {
        public string name, zone = "";
        public string[] sets = Array.Empty<string>();
        public string[] capSets = Array.Empty<string>();
        public int branchCountMin, branchCountMax = 1, branchDepthMin = 1, branchDepthMax = 3;
        public float straighten, subBranchChance;
        public bool keepDeadEnds;
    }

    public class StepDef
    {
        public bool isNode;
        public string label = "", zone = "";
        public string[] sets = Array.Empty<string>();
        public bool portalBefore;
        public string branchArchetype = "";
        public float length = 1f;
        public string[] archetypes = Array.Empty<string>();
    }

    public class InjectedDef
    {
        public string label = "", zone = "";
        public string[] sets = Array.Empty<string>();
        public float depthMin, depthMax = 1f;
        public bool onMainPath, required = true;
    }

    public class FlowDef
    {
        public string name;
        public int lengthMin = 8, lengthMax = 12;
        public readonly List<StepDef> steps = new List<StepDef>();
        public readonly List<InjectedDef> injected = new List<InjectedDef>();
        public float connectionChance = 0.5f;
        public string[] openZones = Array.Empty<string>();
        public bool trimCorridorEnds = true;

        public FlowDef Node(string label, string zone, string set, bool portalBefore = false, string branchArchetype = "")
        {
            steps.Add(new StepDef { isNode = true, label = label, zone = zone, sets = new[] { set }, portalBefore = portalBefore, branchArchetype = branchArchetype });
            return this;
        }

        public FlowDef Line(string label, float length, params string[] archetypes)
        {
            steps.Add(new StepDef { label = label, length = length, archetypes = archetypes });
            return this;
        }
    }

    public class CatalogDef
    {
        public readonly List<SocketDef> sockets = new List<SocketDef>();
        public readonly List<TileDef> tiles = new List<TileDef>();
        public readonly List<SetDef> sets = new List<SetDef>();
        public readonly List<ArchetypeDef> archetypes = new List<ArchetypeDef>();
        public readonly List<FlowDef> flows = new List<FlowDef>();

        public int SocketIndex(string name) => sockets.FindIndex(s => s.name == name);
        public int TileIndex(string name) => tiles.FindIndex(t => t.name == name);
        public SetDef Set(string name) => sets.Find(s => s.name == name);
        public ArchetypeDef Archetype(string name) => archetypes.Find(a => a.name == name);
        public FlowDef Flow(string name) => flows.Find(f => f.name == name);
    }

    public static class GreyboxCatalog
    {
        // 구역 이름 (임시. 코드 식별자는 용어집에서 아직 정하지 않았다)
        public const string ZoneEntrance = "Entrance";
        public const string ZoneWarehouse = "Warehouse";
        public const string ZoneAssembly = "Assembly";
        public const string ZoneWardrobe = "Wardrobe";
        public const string ZoneMart = "Mart";
        public const string ZoneCafeteria = "Cafeteria";

        public const string SampleFlow = "Flow_MallTest";

        const int N = TileStandard.North, E = TileStandard.East, S = TileStandard.South, W = TileStandard.West;

        public static CatalogDef Build()
        {
            var c = new CatalogDef();

            // ---- 소켓 (문 자리의 규격)
            c.sockets.Add(new SocketDef { name = "Door", label = "문", width = 2f, height = 2.6f });
            c.sockets.Add(new SocketDef { name = "Open", label = "개방", width = 4f, height = 3.2f });
            c.sockets.Add(new SocketDef { name = "Maze", label = "옷장 미로 통로", zone = ZoneWardrobe, width = 2f, height = 2.6f });

            // ---- 조각
            TileDef T(string name, string zone, TileKind kind, int x, int z, string note = "")
            {
                var t = new TileDef { name = name, zone = zone, kind = kind, cellsX = x, cellsZ = z, note = note };
                c.tiles.Add(t);
                return t;
            }

            // 입구와 탈출 지점
            var lobby = T("Start_Lobby", ZoneEntrance, TileKind.Special, 3, 3, "던전 입구. 주 경로의 시작 노드").Door(N, 1);
            lobby.playerSpawn = true;
            T("Goal_Exit", ZoneEntrance, TileKind.Special, 2, 2, "주 경로의 목표 노드").Door(S, 0);

            // 창고·화물 구역 (바탕형): 트인 통로와 넓은 방. 다른 구역이 붙을 문 소켓을 곳곳에 둔다
            T("WH_Aisle_Straight", ZoneWarehouse, TileKind.Corridor, 1, 2).Door(S, 0, "Open").Door(N, 0, "Open");
            T("WH_Aisle_Corner", ZoneWarehouse, TileKind.Corridor, 1, 1).Door(S, 0, "Open").Door(E, 0, "Open");
            T("WH_Aisle_T", ZoneWarehouse, TileKind.Corridor, 1, 1).Door(S, 0, "Open").Door(E, 0, "Open").Door(W, 0, "Open");
            T("WH_Aisle_Cross", ZoneWarehouse, TileKind.Corridor, 1, 1).Door(S, 0, "Open").Door(E, 0, "Open").Door(W, 0, "Open").Door(N, 0, "Open");
            T("WH_DoorAdapter", ZoneWarehouse, TileKind.Corridor, 1, 1, "개방 소켓과 문 소켓을 잇는다").Door(S, 0, "Open").Door(N, 0, "Door");
            T("WH_Bay", ZoneWarehouse, TileKind.Room, 3, 2).Door(S, 1, "Open").Door(N, 1, "Open").Door(E, 0).Door(W, 1).Door(N, 0, "Open").Door(S, 2, "Open");
            T("WH_Hall", ZoneWarehouse, TileKind.Room, 4, 3).Door(S, 1, "Open").Door(N, 2, "Open").Door(E, 1).Door(W, 1).Door(N, 0)
                .Door(S, 3, "Open").Door(E, 0, "Open").Door(W, 2, "Open");
            T("WH_Dock", ZoneWarehouse, TileKind.Room, 2, 2, "가지 끝에 놓는 막다른 방").Door(S, 0, "Open");
            T("WH_Office", ZoneWarehouse, TileKind.Room, 2, 2, "가지 끝에 놓는 막다른 방").Door(S, 1);

            // 조립 시설 (길목형, 고정 조각): 들어오는 문 자리와 나가는 문 자리가 정해져 있다
            T("Assembly_Hall", ZoneAssembly, TileKind.Special, 5, 3, "고정 조각. 나가는 문 자리가 다음 구역으로 가는 관문")
                .Door(W, 1, "Door", DoorwayRole.EntranceOnly).Door(E, 1, "Door", DoorwayRole.ExitOnly);

            // 옷장 전시장 (종점형, 모듈 미로): 입구 공간, 직선·ㄱ자·T자·십자 모듈, 포탈 자리
            T("Ward_Entry", ZoneWardrobe, TileKind.Special, 2, 2, "입구 공간. 수칙을 확인하는 곳")
                .Door(S, 0, "Door", DoorwayRole.EntranceOnly).Door(N, 0, "Maze").Door(N, 1, "Maze");
            T("Ward_Straight", ZoneWardrobe, TileKind.Corridor, 1, 1).Door(S, 0, "Maze").Door(N, 0, "Maze").propSlots = 2;
            T("Ward_Corner", ZoneWardrobe, TileKind.Corridor, 1, 1).Door(S, 0, "Maze").Door(E, 0, "Maze").propSlots = 2;
            T("Ward_T", ZoneWardrobe, TileKind.Corridor, 1, 1).Door(S, 0, "Maze").Door(E, 0, "Maze").Door(W, 0, "Maze").propSlots = 1;
            T("Ward_Cross", ZoneWardrobe, TileKind.Corridor, 1, 1).Door(S, 0, "Maze").Door(E, 0, "Maze").Door(W, 0, "Maze").Door(N, 0, "Maze");
            T("Ward_DeadEnd", ZoneWardrobe, TileKind.Corridor, 1, 1, "막다른 모듈").Door(S, 0, "Maze").propSlots = 3;
            T("Ward_Portal", ZoneWardrobe, TileKind.Special, 1, 1, "정상 포탈 옷장이 있는 모듈. 포탈로 다음 구역에 간다").Door(S, 0, "Maze");

            // 마트 구역 (길목형, 입구 노드 + 구간 + 출구 노드): 안쪽은 트인 소켓으로 이어진다
            T("Mart_Entrance", ZoneMart, TileKind.Special, 2, 2, "입구. 카트 보관소")
                .Door(S, 0, "Door", DoorwayRole.EntranceOnly).Door(N, 0, "Open").Door(N, 1, "Open");
            T("Mart_Aisle", ZoneMart, TileKind.Corridor, 1, 2).Door(S, 0, "Open").Door(N, 0, "Open");
            T("Mart_Cross", ZoneMart, TileKind.Corridor, 1, 1).Door(S, 0, "Open").Door(E, 0, "Open").Door(W, 0, "Open").Door(N, 0, "Open");
            T("Mart_Section", ZoneMart, TileKind.Room, 2, 2, "코너 (음료 존, 야채 존 같은 곳)").Door(S, 0, "Open").Door(N, 1, "Open").Door(E, 0, "Open");
            T("Mart_Floor", ZoneMart, TileKind.Room, 3, 3, "메인 매장").Door(S, 1, "Open").Door(N, 1, "Open").Door(E, 1, "Open").Door(W, 1, "Open");
            T("Mart_Tasting", ZoneMart, TileKind.Room, 2, 2, "시식 코너. 가지 끝").Door(S, 0, "Open");
            T("Mart_Checkout", ZoneMart, TileKind.Special, 2, 2, "출구. 계산대")
                .Door(S, 0, "Open").Door(S, 1, "Open").Door(N, 0, "Door", DoorwayRole.ExitOnly);

            // 카페테리아 (곁방형, 고정 조각, 던전에 하나): 북쪽 변은 카운터라 문 자리가 없다
            var cafe = T("Cafeteria", ZoneCafeteria, TileKind.Special, 6, 4, "완성된 큰 조각 하나. 던전에 한 번만")
                .Door(S, 1).Door(S, 4).Door(E, 1).Door(W, 2);
            cafe.repeat = TileRepeat.OncePerDungeon;

            // ---- 조각 묶음
            SetDef Set(string name) { var s = new SetDef { name = name }; c.sets.Add(s); return s; }

            Set("Set_Start").Add("Start_Lobby");
            Set("Set_Goal").Add("Goal_Exit");
            Set("Set_Warehouse")
                .Add("WH_Aisle_Straight", 2f, 1f).Add("WH_Aisle_Corner", 1f, 1f).Add("WH_Aisle_T", 1.5f, 1f).Add("WH_Aisle_Cross", 1.5f, 1f)
                .Add("WH_DoorAdapter", 1f, 0.5f).Add("WH_Bay", 2f, 1.5f).Add("WH_Hall", 1f, 0.5f);
            Set("Set_WarehouseCaps").Add("WH_Dock").Add("WH_Office");
            Set("Set_Assembly").Add("Assembly_Hall");
            Set("Set_WardEntry").Add("Ward_Entry");
            Set("Set_WardMaze").Add("Ward_Straight", 1f, 1.5f).Add("Ward_Corner", 2f, 2f).Add("Ward_T", 2.5f, 2f).Add("Ward_Cross", 1.5f, 1f);
            Set("Set_WardCaps").Add("Ward_DeadEnd");
            Set("Set_WardPortal").Add("Ward_Portal");
            Set("Set_MartEntrance").Add("Mart_Entrance");
            Set("Set_Mart").Add("Mart_Aisle", 2f, 2f).Add("Mart_Cross", 1.5f, 1f).Add("Mart_Section", 1.5f, 1.5f).Add("Mart_Floor", 1f, 0.5f);
            Set("Set_MartCaps").Add("Mart_Tasting").Add("Mart_Section");
            Set("Set_MartCheckout").Add("Mart_Checkout");
            Set("Set_Cafeteria").Add("Cafeteria");

            // ---- 구간 규칙
            c.archetypes.Add(new ArchetypeDef
            {
                name = "Arch_Warehouse", zone = ZoneWarehouse, sets = new[] { "Set_Warehouse" }, capSets = new[] { "Set_WarehouseCaps" },
                branchCountMin = 0, branchCountMax = 3, branchDepthMin = 2, branchDepthMax = 5, straighten = 0.4f,
                subBranchChance = 0.3f,
            });
            c.archetypes.Add(new ArchetypeDef
            {
                name = "Arch_WardrobeMaze", zone = ZoneWardrobe, sets = new[] { "Set_WardMaze" }, capSets = new[] { "Set_WardCaps" },
                branchCountMin = 1, branchCountMax = 3, branchDepthMin = 2, branchDepthMax = 5, straighten = 0f,
                subBranchChance = 0.7f, keepDeadEnds = true,
            });
            c.archetypes.Add(new ArchetypeDef
            {
                name = "Arch_Mart", zone = ZoneMart, sets = new[] { "Set_Mart" }, capSets = new[] { "Set_MartCaps" },
                branchCountMin = 0, branchCountMax = 2, branchDepthMin = 1, branchDepthMax = 3, straighten = 0.6f,
            });

            // ---- 던전 흐름 (시험용 예시. 구역의 차례는 정해진 것이 아니다)
            var flow = new FlowDef { name = SampleFlow, lengthMin = 34, lengthMax = 42, connectionChance = 0.75f };
            flow.openZones = new[] { ZoneEntrance, ZoneWarehouse, ZoneCafeteria };
            flow.Node("입구", ZoneEntrance, "Set_Start")
                .Line("창고 1", 2f, "Arch_Warehouse")
                .Node("조립 시설", ZoneAssembly, "Set_Assembly")
                .Line("창고 2", 2f, "Arch_Warehouse")
                .Node("옷장 전시장 입구", ZoneWardrobe, "Set_WardEntry")
                .Line("옷장 미로", 2f, "Arch_WardrobeMaze")
                .Node("정상 포탈 옷장", ZoneWardrobe, "Set_WardPortal")
                .Node("마트 입구", ZoneMart, "Set_MartEntrance", portalBefore: true)
                .Line("마트 안쪽", 1.5f, "Arch_Mart")
                .Node("마트 계산대", ZoneMart, "Set_MartCheckout")
                .Line("창고 3", 1.5f, "Arch_Warehouse")
                .Node("탈출 지점", ZoneEntrance, "Set_Goal");
            flow.injected.Add(new InjectedDef
            {
                label = "카페테리아", zone = ZoneCafeteria, sets = new[] { "Set_Cafeteria" },
                depthMin = 0.05f, depthMax = 0.45f, onMainPath = false, required = true,
            });
            c.flows.Add(flow);

            return c;
        }

        /// <summary>정의를 생성기가 쓰는 자료형으로 옮긴다. 조각의 id 는 정의에 적힌 차례다.</summary>
        public static FlowSpec Compile(CatalogDef c, string flowName, out TileShape[] shapes)
        {
            shapes = new TileShape[c.tiles.Count];
            for (int i = 0; i < c.tiles.Count; i++) shapes[i] = ToShape(c, c.tiles[i], i);

            var archetypes = new Dictionary<string, ArchetypeSpec>();
            foreach (var a in c.archetypes)
            {
                archetypes[a.name] = new ArchetypeSpec
                {
                    name = a.name, zone = a.zone,
                    tiles = Choices(c, a.sets), branchCapTiles = Choices(c, a.capSets),
                    branchCountMin = a.branchCountMin, branchCountMax = a.branchCountMax,
                    branchDepthMin = a.branchDepthMin, branchDepthMax = a.branchDepthMax,
                    straighten = a.straighten, subBranchChance = a.subBranchChance, keepDeadEnds = a.keepDeadEnds,
                };
            }

            var def = c.Flow(flowName) ?? throw new ArgumentException($"던전 흐름 '{flowName}'이 정의에 없다.");
            var spec = new FlowSpec
            {
                name = def.name, lengthMin = def.lengthMin, lengthMax = def.lengthMax,
                connectionChance = def.connectionChance, openZones = def.openZones, trimCorridorEnds = def.trimCorridorEnds,
                socketMatch = SocketMatrix(c),
            };

            var steps = new List<FlowStepSpec>();
            foreach (var s in def.steps)
            {
                var step = new FlowStepSpec { isNode = s.isNode, label = s.label, zone = s.zone, portalBefore = s.portalBefore, lineLength = s.length };
                if (s.isNode)
                {
                    step.nodeTiles = Choices(c, s.sets);
                    if (!string.IsNullOrEmpty(s.branchArchetype)) step.nodeBranchArchetype = archetypes[s.branchArchetype];
                }
                else
                {
                    var list = new List<ArchetypeSpec>();
                    foreach (string name in s.archetypes) list.Add(archetypes[name]);
                    step.archetypes = list.ToArray();
                }
                steps.Add(step);
            }
            spec.steps = steps.ToArray();

            var injected = new List<InjectedTileSpec>();
            foreach (var inj in def.injected)
            {
                injected.Add(new InjectedTileSpec
                {
                    label = inj.label, zone = inj.zone, tiles = Choices(c, inj.sets),
                    depthMin = inj.depthMin, depthMax = inj.depthMax, onMainPath = inj.onMainPath, required = inj.required,
                });
            }
            spec.injected = injected.ToArray();
            return spec;
        }

        public static TileShape ToShape(CatalogDef c, TileDef t, int id)
        {
            var shape = new TileShape
            {
                id = id, name = t.name, zone = t.zone, kind = t.kind,
                boundsMin = new Vec3(0f, 0f, 0f),
                boundsMax = TileStandard.BoundsMax(t.cellsX, t.levels, t.cellsZ),
                allowRotation = t.allowRotation, repeat = t.repeat,
                doorways = new DoorwayShape[t.doors.Count],
            };
            for (int d = 0; d < t.doors.Count; d++)
            {
                var door = t.doors[d];
                shape.doorways[d] = new DoorwayShape
                {
                    localPosition = TileStandard.DoorwayPosition(t.cellsX, t.cellsZ, door.side, door.cell, door.level),
                    direction = door.side & 3,
                    socket = c.SocketIndex(door.socket),
                    role = door.role,
                };
            }
            return shape;
        }

        public static bool[,] SocketMatrix(CatalogDef c)
        {
            int n = c.sockets.Count;
            var m = new bool[n, n];
            for (int i = 0; i < n; i++)
            {
                m[i, i] = true;
                foreach (string other in c.sockets[i].alsoMatches)
                {
                    int j = c.SocketIndex(other);
                    if (j >= 0) { m[i, j] = true; m[j, i] = true; }
                }
            }
            return m;
        }

        static TileChoice[] Choices(CatalogDef c, string[] setNames)
        {
            var list = new List<TileChoice>();
            foreach (string setName in setNames)
            {
                var set = c.Set(setName) ?? throw new ArgumentException($"조각 묶음 '{setName}'이 정의에 없다.");
                foreach (var e in set.entries)
                {
                    int tile = c.TileIndex(e.tile);
                    if (tile < 0) throw new ArgumentException($"조각 '{e.tile}'이 정의에 없다.");
                    list.Add(new TileChoice { tile = tile, mainWeight = e.mainWeight, branchWeight = e.branchWeight });
                }
            }
            return list.ToArray();
        }
    }
}
