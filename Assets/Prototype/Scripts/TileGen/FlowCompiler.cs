using System.Collections.Generic;
using UnityEngine;
using DungeonProto.TileGen.Core;

namespace DungeonProto.TileGen
{
    /// <summary>에셋으로 적은 던전 흐름을 계산 부분이 쓰는 자료형으로 옮긴 결과.</summary>
    public class CompiledFlow
    {
        public FlowSpec spec;
        /// <summary>조각의 모양. 배열의 자리가 조각의 id 다.</summary>
        public TileShape[] shapes = new TileShape[0];
        /// <summary>shapes 와 같은 차례의 조각 프리팹.</summary>
        public DungeonTile[] prefabs = new DungeonTile[0];
        public DoorSocket[] sockets = new DoorSocket[0];
        /// <summary>설정에서 찾은 문제. 하나라도 있으면 생성하지 않는다.</summary>
        public readonly List<string> problems = new List<string>();
        public bool Ok => problems.Count == 0 && spec != null;
    }

    /// <summary>
    /// 던전 흐름 에셋(DungeonFlow, PathArchetype, TileSet, DungeonTile)을 계산 부분의 자료형(FlowSpec, TileShape)으로 옮긴다.
    /// 계산 부분은 Unity 타입을 모르므로, 조각 프리팹의 문 자리 위치와 방향을 여기서 읽어 넘긴다.
    /// </summary>
    public static class FlowCompiler
    {
        class Context
        {
            public readonly CompiledFlow result = new CompiledFlow();
            public readonly List<TileShape> shapes = new List<TileShape>();
            public readonly List<DungeonTile> prefabs = new List<DungeonTile>();
            public readonly Dictionary<DungeonTile, int> tileIds = new Dictionary<DungeonTile, int>();
            public readonly List<DoorSocket> sockets = new List<DoorSocket>();
            public readonly Dictionary<DoorSocket, int> socketIds = new Dictionary<DoorSocket, int>();
            public readonly Dictionary<PathArchetype, ArchetypeSpec> archetypes = new Dictionary<PathArchetype, ArchetypeSpec>();
        }

        public static CompiledFlow Compile(DungeonFlow flow)
        {
            var ctx = new Context();
            var result = ctx.result;
            if (flow == null)
            {
                result.problems.Add("던전 흐름이 비어 있다.");
                return result;
            }

            var spec = new FlowSpec
            {
                name = flow.name,
                lengthMin = Mathf.Max(2, Mathf.Min(flow.length.x, flow.length.y)),
                lengthMax = Mathf.Max(2, Mathf.Max(flow.length.x, flow.length.y)),
                connectionChance = flow.connectionChance,
                openZones = flow.openZones ?? new string[0],
                trimCorridorEnds = flow.trimCorridorEnds,
            };

            if (flow.steps == null || flow.steps.Count < 2)
                result.problems.Add($"던전 흐름 '{flow.name}': 단계가 둘 이상 있어야 한다 (시작 노드와 목표 노드).");
            else
            {
                if (flow.steps[0].type != FlowStepType.Node) result.problems.Add($"던전 흐름 '{flow.name}': 첫 단계는 노드여야 한다 (시작 조각).");
                if (flow.steps[flow.steps.Count - 1].type != FlowStepType.Node) result.problems.Add($"던전 흐름 '{flow.name}': 마지막 단계는 노드여야 한다 (목표 조각).");
            }

            var steps = new List<FlowStepSpec>();
            if (flow.steps != null)
            {
                for (int i = 0; i < flow.steps.Count; i++)
                {
                    FlowStep s = flow.steps[i];
                    string where = $"던전 흐름 '{flow.name}'의 {i + 1}번째 단계 '{s.label}'";
                    var step = new FlowStepSpec
                    {
                        isNode = s.type == FlowStepType.Node,
                        label = s.label ?? "",
                        zone = s.zone ?? "",
                        portalBefore = s.portalBefore,
                        lineLength = Mathf.Max(0.01f, s.lineLength),
                    };
                    if (step.isNode)
                    {
                        step.nodeTiles = Choices(ctx, s.nodeTileSets, where);
                        if (step.nodeTiles.Length == 0) result.problems.Add($"{where}: 노드에 놓을 조각이 없다.");
                        if (s.nodeBranchArchetype != null) step.nodeBranchArchetype = Archetype(ctx, s.nodeBranchArchetype);
                    }
                    else
                    {
                        var list = new List<ArchetypeSpec>();
                        if (s.archetypes != null)
                            foreach (PathArchetype a in s.archetypes)
                                if (a != null) list.Add(Archetype(ctx, a));
                        if (list.Count == 0) result.problems.Add($"{where}: 선에 구간 규칙이 없다.");
                        step.archetypes = list.ToArray();
                    }
                    steps.Add(step);
                }
            }
            spec.steps = steps.ToArray();

            var injected = new List<InjectedTileSpec>();
            if (flow.injected != null)
            {
                foreach (InjectedTile inj in flow.injected)
                {
                    string where = $"던전 흐름 '{flow.name}'의 특별 조각 '{inj.label}'";
                    var one = new InjectedTileSpec
                    {
                        label = inj.label ?? "",
                        zone = inj.zone ?? "",
                        tiles = Choices(ctx, inj.tileSets, where),
                        depthMin = Mathf.Clamp01(Mathf.Min(inj.depthRange.x, inj.depthRange.y)),
                        depthMax = Mathf.Clamp01(Mathf.Max(inj.depthRange.x, inj.depthRange.y)),
                        onMainPath = inj.onMainPath,
                        required = inj.required,
                    };
                    if (one.tiles.Length == 0) result.problems.Add($"{where}: 놓을 조각이 없다.");
                    injected.Add(one);
                }
            }
            spec.injected = injected.ToArray();

            spec.socketMatch = SocketMatrix(ctx);
            result.spec = spec;
            result.shapes = ctx.shapes.ToArray();
            result.prefabs = ctx.prefabs.ToArray();
            result.sockets = ctx.sockets.ToArray();
            return result;
        }

        /// <summary>조각 프리팹 하나의 모양을 읽는다. 조각 검사 도구도 이 값을 쓴다.</summary>
        public static TileShape ToShape(DungeonTile prefab, int id, System.Func<DoorSocket, int> socketIndex)
        {
            Transform root = prefab.transform;
            TileDoorway[] doors = prefab.Doorways;
            Vector3 size = prefab.Size;
            var shape = new TileShape
            {
                id = id,
                name = prefab.name,
                zone = prefab.zone ?? "",
                kind = prefab.kind,
                boundsMin = new Vec3(0f, 0f, 0f),
                boundsMax = new Vec3(size.x, size.y, size.z),
                allowRotation = prefab.allowRotation,
                repeat = prefab.repeat,
                doorways = new DoorwayShape[doors.Length],
            };
            for (int d = 0; d < doors.Length; d++)
            {
                Vector3 p = doors[d].LocalPositionIn(root);
                shape.doorways[d] = new DoorwayShape
                {
                    localPosition = new Vec3(p.x, p.y, p.z),
                    direction = doors[d].DirectionIn(root),
                    socket = socketIndex(doors[d].socket),
                    role = doors[d].role,
                };
            }
            return shape;
        }

        static ArchetypeSpec Archetype(Context ctx, PathArchetype a)
        {
            if (ctx.archetypes.TryGetValue(a, out ArchetypeSpec known)) return known;
            string where = $"구간 규칙 '{a.name}'";
            var spec = new ArchetypeSpec
            {
                name = a.name,
                zone = a.zone ?? "",
                tiles = Choices(ctx, a.tileSets, where),
                branchCapTiles = Choices(ctx, a.branchCapSets, where),
                branchCountMin = Mathf.Max(0, Mathf.Min(a.branchCount.x, a.branchCount.y)),
                branchCountMax = Mathf.Max(0, Mathf.Max(a.branchCount.x, a.branchCount.y)),
                branchDepthMin = Mathf.Max(1, Mathf.Min(a.branchDepth.x, a.branchDepth.y)),
                branchDepthMax = Mathf.Max(1, Mathf.Max(a.branchDepth.x, a.branchDepth.y)),
                straighten = a.straighten,
                subBranchChance = a.subBranchChance,
                keepDeadEnds = a.keepDeadEnds,
            };
            if (spec.tiles.Length == 0) ctx.result.problems.Add($"{where}: 조각 묶음이 비어 있다.");
            ctx.archetypes[a] = spec;
            return spec;
        }

        static TileChoice[] Choices(Context ctx, TileSet[] sets, string where)
        {
            var list = new List<TileChoice>();
            if (sets == null) return list.ToArray();
            foreach (TileSet set in sets)
            {
                if (set == null) { ctx.result.problems.Add($"{where}: 비어 있는 조각 묶음 칸이 있다."); continue; }
                foreach (TileSetEntry e in set.entries)
                {
                    if (e == null || e.tile == null) { ctx.result.problems.Add($"조각 묶음 '{set.name}': 비어 있는 조각 칸이 있다."); continue; }
                    var choice = new TileChoice { tile = TileId(ctx, e.tile), mainWeight = Mathf.Max(0f, e.mainWeight), branchWeight = Mathf.Max(0f, e.branchWeight) };
                    if (e.useDepthCurve && e.depthScale != null)
                    {
                        // 곡선은 Unity 타입이라 넘길 수 없다. 9개 표본으로 옮긴다
                        const int Samples = 9;
                        choice.depthScale = new float[Samples];
                        for (int i = 0; i < Samples; i++)
                            choice.depthScale[i] = Mathf.Max(0f, e.depthScale.Evaluate(i / (float)(Samples - 1)));
                    }
                    list.Add(choice);
                }
            }
            return list.ToArray();
        }

        static int TileId(Context ctx, DungeonTile prefab)
        {
            if (ctx.tileIds.TryGetValue(prefab, out int id)) return id;
            id = ctx.shapes.Count;
            ctx.tileIds[prefab] = id;
            TileShape shape = ToShape(prefab, id, socket => SocketId(ctx, socket));
            for (int d = 0; d < shape.doorways.Length; d++)
                if (shape.doorways[d].socket < 0) ctx.result.problems.Add($"조각 '{prefab.name}': {d + 1}번째 문 자리에 소켓이 없다.");
            if (shape.doorways.Length == 0) ctx.result.problems.Add($"조각 '{prefab.name}': 문 자리가 없다.");
            ctx.shapes.Add(shape);
            ctx.prefabs.Add(prefab);
            return id;
        }

        static int SocketId(Context ctx, DoorSocket socket)
        {
            if (socket == null) return -1;
            if (ctx.socketIds.TryGetValue(socket, out int id)) return id;
            id = ctx.sockets.Count;
            ctx.socketIds[socket] = id;
            ctx.sockets.Add(socket);
            return id;
        }

        static bool[,] SocketMatrix(Context ctx)
        {
            // alsoMatches 에만 적힌 소켓도 번호를 받아야 하므로 먼저 전부 등록한다
            for (int i = 0; i < ctx.sockets.Count; i++)
            {
                DoorSocket[] also = ctx.sockets[i].alsoMatches;
                if (also == null) continue;
                foreach (DoorSocket other in also) SocketId(ctx, other);
            }
            int n = ctx.sockets.Count;
            var m = new bool[n, n];
            for (int i = 0; i < n; i++)
            {
                m[i, i] = true;
                DoorSocket[] also = ctx.sockets[i].alsoMatches;
                if (also == null) continue;
                foreach (DoorSocket other in also)
                {
                    if (other == null) continue;
                    int j = ctx.socketIds[other];
                    m[i, j] = true;
                    m[j, i] = true;
                }
            }
            return m;
        }
    }
}
