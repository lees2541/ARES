using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 지형 생성기. 던전 설정과 시드로 MapLayout 을 만든다. 씬의 오브젝트는 만들지 않는 계산이다.
    /// 같은 설정과 같은 시드는 같은 지형을 만든다 (시드 기반 System.Random 만 쓴다).
    ///
    /// 순서: 입구 → 구역마다 관문과 주 경로(뼈대) → 구역마다 곁가지와 고리 잇기 → 고리 → 닫기 → 값 계산과 검증.
    /// 검증에서 떨어지면 다음 시도용 시드로 다시 만든다.
    /// 조각은 바닥 층에 놓는다. 걷는 묶음은 조각 하나를 한 덩어리로 본다.
    /// 구역과 구역은 관문으로만 이어진다. 관문은 구역에 처음 놓는 조각을 다른 구역의 빈 변에 붙여서 만든다.
    /// 설계는 Docs/02_시스템/프로토타입-던전-생성.md "생성 순서"에 있다.
    /// </summary>
    public static class MapLayoutGenerator
    {
        class ShapeFace
        {
            public Vector3Int cell; public EdgeDir dir; public EdgeKind kind; public SocketType socket; public int group;
        }

        /// <summary>조각을 한 방향으로 돌려 놓은 모양. 칸은 가장 작은 칸이 (0, 0, 0)이 되게 옮겨 둔다.</summary>
        class ModuleShape
        {
            public MapModule prefab; public int zoneIndex; public int entryIndex; public int rotation;
            /// <summary>윗길 조각이면 true. 위층에 놓고, 구역의 칸 예산에 넣지 않는다.</summary>
            public bool upper;
            public readonly List<Vector3Int> cells = new List<Vector3Int>();
            public readonly List<ShapeFace> faces = new List<ShapeFace>();
            public Vector3Int pivot;
        }

        struct FaceKey : IEquatable<FaceKey>
        {
            public Vector3Int cell; public int dir;
            public FaceKey(Vector3Int c, int d) { cell = c; dir = d; }
            public bool Equals(FaceKey o) => cell == o.cell && dir == o.dir;
            public override bool Equals(object obj) => obj is FaceKey k && Equals(k);
            public override int GetHashCode() => cell.GetHashCode() * 5 + dir;
        }

        /// <summary>구역 하나를 채우는 동안의 상태.</summary>
        class ZoneState
        {
            public int index; public ZoneSettings settings;
            public List<ModuleShape[]> shapes; public int[] counts;
            public int cells, modules;
            public int budget, budgetMin, budgetMax, pathLength;
            /// <summary>이 구역에 처음 놓인 조각 (입구, 또는 관문으로 들어온 조각). 아직 없으면 -1, 놓지 못했으면 -2.</summary>
            public int firstModule = -1;
            /// <summary>잇는 길에 놓을 1칸짜리 조각 (조각 풀에서의 순서).</summary>
            public readonly List<int> linkSingles = new List<int>();
            public System.Random linkRng; public int linkTarget, linksMade;
            /// <summary>윗길 조각을 네 방향으로 돌린 모양, 그리고 지금까지 깐 윗길의 칸 수.</summary>
            public readonly List<ModuleShape[]> upperShapes = new List<ModuleShape[]>();
            public int upperCells;
        }

        class Context
        {
            public MapLayout layout; public MapGenSettings settings;
            public Vector3Int size; public System.Random rng;
            public ZoneState[] zones;
            /// <summary>지금 채우는 구역.</summary>
            public ZoneState Z;
            /// <summary>구역 쌍마다 더 낼 수 있는 관문의 수.</summary>
            public int[,] gatesLeft;
            public readonly Dictionary<FaceKey, int> faceAt = new Dictionary<FaceKey, int>();

            public int ZoneOfFace(PlacedFace f) => layout.modules[f.module].zoneIndex;
        }

        static readonly Vector3Int[] Steps =
        {
            new Vector3Int(1, 0, 0), new Vector3Int(0, 0, 1), new Vector3Int(-1, 0, 0), new Vector3Int(0, 0, -1),
        };

        public static Vector3Int Step(EdgeDir dir) => Steps[(int)dir];
        public static EdgeDir Opposite(EdgeDir dir) => (EdgeDir)(((int)dir + 2) % 4);

        // ───────────────────────────────── 진입점

        /// <summary>지형을 만든다. 검증을 통과할 때까지 시도하고, 끝내 통과하지 못하면 마지막 시도를 problems 와 함께 돌려준다.</summary>
        public static MapLayout Generate(MapGenSettings settings, int seed)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            MapLayout layout = null;
            int attempts = settings != null ? Mathf.Max(1, settings.maxAttempts) : 1;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                layout = GenerateOnce(settings, seed, attempt);
                if (layout.Valid) break;
            }
            layout.stats.generateMs = (float)watch.Elapsed.TotalMilliseconds;
            return layout;
        }

        /// <summary>시도 한 번. 검증 결과는 layout.problems 에 담긴다.</summary>
        public static MapLayout GenerateOnce(MapGenSettings settings, int seed, int attempt)
        {
            var layout = new MapLayout { settings = settings, seed = seed, attempt = attempt };
            if (settings == null) { layout.problems.Add("던전 설정이 없다."); return layout; }
            if (settings.entrance == null) { layout.problems.Add("입구 조각이 비어 있다."); return layout; }
            if (settings.zones.Count == 0 || settings.zones[0] == null) { layout.problems.Add("구역 설정이 없다."); return layout; }

            var ctx = new Context
            {
                layout = layout, settings = settings,
                size = Vector3Int.Max(settings.sizeInCells, Vector3Int.one),
                rng = new System.Random(Mix(seed, attempt, 1)),
            };

            // 구역마다 조각을 네 방향으로 돌린 모양을 미리 만든다
            int zoneCount = settings.zones.Count;
            ctx.zones = new ZoneState[zoneCount];
            for (int z = 0; z < zoneCount; z++)
            {
                var zs = settings.zones[z];
                if (zs == null) { layout.problems.Add($"구역 {z}의 설정이 비어 있다."); return layout; }
                var state = new ZoneState { index = z, settings = zs, shapes = new List<ModuleShape[]>(), counts = new int[zs.modules.Count] };
                for (int e = 0; e < zs.modules.Count; e++)
                {
                    var entry = zs.modules[e];
                    if (entry == null || entry.prefab == null) { state.shapes.Add(null); continue; }
                    var four = new ModuleShape[4];
                    for (int r = 0; r < 4; r++) four[r] = BuildShape(entry.prefab, z, e, r);
                    state.shapes.Add(four);
                    if (four[0].cells.Count == 1 && (zs.loopLinkPieces.Count == 0 || zs.loopLinkPieces.Contains(entry.prefab))) state.linkSingles.Add(e);
                }
                for (int u = 0; u < zs.upperPathPieces.Count; u++)
                {
                    var up = zs.upperPathPieces[u];
                    if (up == null || up.cells.Count != 1) continue;
                    var four = new ModuleShape[4];
                    for (int r = 0; r < 4; r++) { four[r] = BuildShape(up, z, -1, r); four[r].upper = true; }
                    state.upperShapes.Add(four);
                }
                state.budgetMin = Mathf.Min(zs.cellBudget.x, zs.cellBudget.y);
                state.budgetMax = Mathf.Max(zs.cellBudget.x, zs.cellBudget.y);
                ctx.zones[z] = state;
            }

            // 구역 사이의 관문. 적지 않았으면 구역을 순서대로 하나씩 잇는다 (0 → 1 → 2 ...)
            var gates = new List<ZoneGate>();
            if (settings.gates != null)
                foreach (var g in settings.gates)
                    if (g != null && g.from != g.to && g.from >= 0 && g.to >= 0 && g.from < zoneCount && g.to < zoneCount) gates.Add(g);
            if (gates.Count == 0)
                for (int z = 1; z < zoneCount; z++) gates.Add(new ZoneGate { from = z - 1, to = z, count = 1 });
            ctx.gatesLeft = new int[zoneCount, zoneCount];
            foreach (var g in gates)
            {
                ctx.gatesLeft[g.from, g.to] += Mathf.Max(1, g.count);
                ctx.gatesLeft[g.to, g.from] += Mathf.Max(1, g.count);
            }

            // 1. 입구: 범위의 남쪽 가운데. 첫 구역에 속한다
            StartZone(ctx, 0);
            var entrance = BuildShape(settings.entrance, 0, -1, 0);
            GetSize(entrance, out var entranceSize);
            var entranceOrigin = new Vector3Int(Mathf.Max(0, (ctx.size.x - entranceSize.x) / 2), 0, 0);
            if (!Fits(ctx, entrance, entranceOrigin)) { layout.problems.Add("입구 조각이 범위에 들어가지 않는다."); return layout; }
            ctx.zones[0].firstModule = Place(ctx, entrance, entranceOrigin, -1);

            // 2. 뼈대: 구역마다 주 경로를 놓는다. 다음 구역은 이미 놓인 구역의 먼 쪽에 관문을 내고 거기서 시작한다.
            //    곁가지보다 먼저 모든 구역의 주 경로를 놓아야, 앞 구역이 자리를 다 차지하기 전에 뒤 구역이 제 자리를 잡는다.
            var order = new List<int> { 0 };
            GrowMainPath(ctx);
            bool progressed = true;
            while (progressed)
            {
                progressed = false;
                foreach (var g in gates)
                {
                    int from = g.from, to = g.to;
                    if (ctx.zones[from].firstModule < 0 && ctx.zones[to].firstModule >= 0) { from = g.to; to = g.from; }
                    if (ctx.zones[from].firstModule < 0 || ctx.zones[to].firstModule != -1) continue;
                    StartZone(ctx, to);
                    if (!PlaceGate(ctx, from, to))
                    {
                        layout.problems.Add($"구역 '{ctx.zones[from].settings.label}'에서 '{ctx.zones[to].settings.label}'(으)로 가는 관문을 놓지 못했다.");
                        ctx.zones[to].firstModule = -2;   // 다시 시도하지 않는다
                        continue;
                    }
                    order.Add(to);
                    GrowMainPath(ctx);
                    progressed = true;
                }
            }
            for (int z = 0; z < zoneCount; z++)
                if (ctx.zones[z].firstModule == -1) layout.problems.Add($"구역 '{ctx.zones[z].settings.label}'에 닿는 관문이 설정에 없다.");

            // 3. 살: 구역마다 곁가지를 뻗고, 그 도중에 고리 잇기를 한다
            for (int i = 0; i < order.Count; i++) { ctx.Z = ctx.zones[order[i]]; GrowBranches(ctx, seed, attempt); }

            // 3-2. 윗길: 바닥 층을 다 놓은 뒤, 위층 연결부(계단실, 엘리베이터, 복층 조각)에서 시작해 위층 길을 깐다
            for (int i = 0; i < order.Count; i++) LayUpperPaths(ctx, ctx.zones[order[i]], new System.Random(Mix(seed, attempt, 6 + order[i] * 16)));

            // 4 ~ 5. 고리와 닫기. 먼저 여러 연결부가 마주 보는 빈칸을 메우고, 맞닿은 조각끼리의 변을 정한다.
            // 그다음 고리 잇기에서 못 채운 몫과 구역 사이에 더 낼 관문을 마저 시도하고, 남은 변을 닫는다.
            for (int i = 0; i < order.Count; i++) { ctx.Z = ctx.zones[order[i]]; FillGaps(ctx); }
            var loopRng = new System.Random(Mix(seed, attempt, 2));
            ResolveFaces(ctx, loopRng, false);
            for (int i = 0; i < order.Count; i++)
            {
                var Z = ctx.zones[order[i]];
                while (Z.linksMade < Z.linkTarget && TryLink(ctx, Z.linkRng, Z, Z.index, Z.index)) Z.linksMade++;
            }
            LinkExtraGates(ctx, gates, new System.Random(Mix(seed, attempt, 5)));
            ResolveFaces(ctx, loopRng, true);

            // 6. 값 계산과 검증
            Measure(ctx);
            Validate(ctx);
            layout.hash = Hash(layout);
            return layout;
        }

        /// <summary>구역을 채우기 시작한다. 칸 예산과 주 경로의 길이를 뽑는다.</summary>
        static void StartZone(Context ctx, int z)
        {
            var Z = ctx.zones[z];
            ctx.Z = Z;
            Z.budget = ctx.rng.Next(Z.budgetMin, Z.budgetMax + 1);
            int pathMin = Mathf.Min(Z.settings.mainPathLength.x, Z.settings.mainPathLength.y);
            int pathMax = Mathf.Max(Z.settings.mainPathLength.x, Z.settings.mainPathLength.y);
            Z.pathLength = ctx.rng.Next(pathMin, pathMax + 1);
        }

        /// <summary>
        /// 관문. to 구역의 첫 조각을 from 구역의 빈 변에 붙인다. from 구역의 들머리에서 먼 조각의 변부터 본다.
        /// 붙인 두 변이 관문이 된다. 놓지 못했으면 false.
        /// </summary>
        static bool PlaceGate(Context ctx, int from, int to)
        {
            var layout = ctx.layout;
            var depth = ModuleDistances(layout, ctx.zones[from].firstModule);
            var faces = new List<int>();
            for (int i = 0; i < layout.faces.Count; i++)
            {
                var f = layout.faces[i];
                if (f.cell.y == 0 && layout.modules[f.module].zoneIndex == from && IsAttachable(ctx, i)) faces.Add(i);
            }
            Shuffle(faces, ctx.rng);   // 같은 깊이끼리의 순서를 섞는다
            var sorted = new List<int>(faces);
            sorted.Sort((a, b) =>
            {
                int byDepth = depth[layout.faces[b].module].CompareTo(depth[layout.faces[a].module]);
                return byDepth != 0 ? byDepth : faces.IndexOf(a).CompareTo(faces.IndexOf(b));
            });
            ctx.Z = ctx.zones[to];
            // 구역의 첫 조각은 갈 곳이 여럿 남는 것이어야 구역이 자란다 (startFreeFaces). 그런 자리가 없으면 아무 조각이나 놓는다
            int need = Mathf.Max(0, ctx.Z.settings.startFreeFaces);
            for (int pass = need > 0 ? 0 : 1; pass < 2; pass++)
                for (int i = 0; i < sorted.Count; i++)
                {
                    int placed = TryAttach(ctx, sorted[i], pass == 0 ? need : 0);
                    if (placed < 0) continue;
                    var f = layout.faces[sorted[i]];
                    f.gate = true; layout.faces[f.other].gate = true;
                    ctx.Z.firstModule = placed;
                    ctx.gatesLeft[from, to]--; ctx.gatesLeft[to, from]--;
                    return true;
                }
            return false;
        }

        /// <summary>이 자리에 놓으면, 붙이는 변 말고 빈칸을 보는 지나갈 수 있는 변이 몇 개 남는지.</summary>
        static int FreeFacesAfter(Context ctx, ModuleShape shape, Vector3Int origin, int attachFace)
        {
            int free = 0;
            for (int i = 0; i < shape.faces.Count; i++)
            {
                if (i == attachFace) continue;
                var sf = shape.faces[i];
                if (!IsPassable(sf.kind) || sf.cell.y != 0) continue;
                var n = origin + sf.cell + Steps[(int)sf.dir];
                if (InBounds(ctx, n) && !ctx.layout.occupancy.ContainsKey(n)) free++;
            }
            return free;
        }

        /// <summary>start 조각에서 다른 조각까지 거치는 조각 수 (지금까지 이어진 길로). 닿지 않으면 -1.</summary>
        static int[] ModuleDistances(MapLayout layout, int start)
        {
            int count = layout.modules.Count;
            var links = new List<int>[count];
            for (int i = 0; i < count; i++) links[i] = new List<int>();
            for (int i = 0; i < layout.faces.Count; i++)
            {
                var f = layout.faces[i];
                if (!f.Passable || f.other < 0) continue;
                int o = layout.faces[f.other].module;
                if (o != f.module && !links[f.module].Contains(o)) links[f.module].Add(o);
            }
            var dist = new int[count];
            for (int i = 0; i < count; i++) dist[i] = -1;
            if (start < 0 || start >= count) return dist;
            dist[start] = 0;
            var queue = new Queue<int>(); queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int m = queue.Dequeue();
                for (int i = 0; i < links[m].Count; i++)
                {
                    int o = links[m][i];
                    if (dist[o] >= 0) continue;
                    dist[o] = dist[m] + 1;
                    queue.Enqueue(o);
                }
            }
            return dist;
        }

        /// <summary>주 경로: 마지막에 놓은 조각의 빈 변에서 다음 조각을 잇는다. 막히면 붙은 조각으로 되돌아간다 (구역 밖으로는 가지 않는다).</summary>
        static void GrowMainPath(Context ctx)
        {
            var layout = ctx.layout; var Z = ctx.Z;
            var candidates = new List<int>();
            int current = Z.firstModule, backtracks = 0;
            for (int step = 0; step < Z.pathLength && Z.cells < Z.budget; step++)
            {
                candidates.Clear();
                for (int i = 0; i < layout.faces.Count; i++)
                    if (layout.faces[i].module == current && IsAttachable(ctx, i)) candidates.Add(i);
                Shuffle(candidates, ctx.rng);
                int placed = -1;
                // 입구에 처음 붙는 조각도 구역의 첫 조각이다. 갈 곳이 여럿 남는 것을 먼저 찾는다
                int need = Z.index == 0 && Z.modules == 1 ? Mathf.Max(0, Z.settings.startFreeFaces) : 0;
                for (int i = 0; need > 0 && i < candidates.Count && placed < 0; i++)
                    placed = TryAttach(ctx, candidates[i], need);
                for (int i = 0; i < candidates.Count && placed < 0; i++)
                    placed = TryAttach(ctx, candidates[i]);
                if (placed >= 0) { current = placed; continue; }
                int parent = layout.modules[current].parent;
                if (parent < 0 || layout.modules[parent].zoneIndex != Z.index || backtracks++ >= 8) break;
                current = parent;
                step--;
            }
        }

        /// <summary>
        /// 곁가지: 구역의 칸 예산을 채울 때까지 빈 변을 무작위로 골라 잇는다. 변마다 한 번만 시도하므로 반드시 끝난다.
        /// 뻗는 도중에 고리 잇기도 한다. 다 뻗은 뒤에는 빈 곳을 본 변이 거의 남지 않아서 이을 것이 없다.
        /// 칸 예산의 35 % 를 넘긴 뒤부터 고르게 나눠 시도한다. 이을 곳이 없었으면 조각을 조금 더 놓은 뒤에 다시 본다.
        /// 이은 길의 옆 변에서도 곁가지가 뻗는다.
        /// </summary>
        static void GrowBranches(Context ctx, int seed, int attempt)
        {
            var layout = ctx.layout; var Z = ctx.Z; var zone = Z.settings;
            var pool = new List<int>();
            for (int i = 0; i < layout.faces.Count; i++)
                if (ctx.ZoneOfFace(layout.faces[i]) == Z.index && IsAttachable(ctx, i)) pool.Add(i);
            Z.linkRng = new System.Random(Mix(seed, attempt, 4 + Z.index * 16));
            int linkLo = Mathf.Max(0, Mathf.Min(zone.loopLinks.x, zone.loopLinks.y)), linkHi = Mathf.Max(zone.loopLinks.x, zone.loopLinks.y);
            Z.linkTarget = linkHi > 0 && Z.linkSingles.Count > 0 ? Z.linkRng.Next(linkLo, linkHi + 1) : 0;
            layout.stats.loopLinkTarget += Z.linkTarget;
            float nextLinkAt = Z.budget * 0.35f;
            while (Z.cells < Z.budget && pool.Count > 0)
            {
                if (Z.linksMade < Z.linkTarget && Z.cells >= nextLinkAt)
                {
                    int beforeLink = layout.faces.Count;
                    if (TryLink(ctx, Z.linkRng, Z, Z.index, Z.index))
                    {
                        Z.linksMade++;
                        for (int i = beforeLink; i < layout.faces.Count; i++) if (IsAttachable(ctx, i)) pool.Add(i);
                        nextLinkAt = Mathf.Max(Z.cells + 1, Z.budget * (0.35f + 0.65f * Z.linksMade / Z.linkTarget));
                    }
                    else nextLinkAt = Z.cells + LinkRetryCells;
                    continue;
                }
                int k = ctx.rng.Next(pool.Count);
                int face = pool[k];
                pool[k] = pool[pool.Count - 1];
                pool.RemoveAt(pool.Count - 1);
                if (!IsAttachable(ctx, face)) continue;
                int before = layout.faces.Count;
                if (TryAttach(ctx, face) < 0) continue;
                for (int i = before; i < layout.faces.Count; i++) if (IsAttachable(ctx, i)) pool.Add(i);
            }
        }

        /// <summary>
        /// 구역 사이에 관문을 더 낸다 (설정의 관문 수가 2 이상인 쌍). 두 구역의 빈 변을 1칸짜리 조각의 줄로 잇는다.
        /// 맞닿은 변끼리 바로 이어지는 경우는 ResolveFaces 가 먼저 처리한다. 자리가 없으면 내지 않는다.
        /// </summary>
        static void LinkExtraGates(Context ctx, List<ZoneGate> gates, System.Random rng)
        {
            foreach (var g in gates)
            {
                if (ctx.zones[g.from].firstModule < 0 || ctx.zones[g.to].firstModule < 0) continue;
                int guard = 0;
                while (ctx.gatesLeft[g.from, g.to] > 0 && guard++ < 8)
                {
                    // 길에 놓는 조각은 들어가는 쪽 구역의 것을 먼저 쓰고, 안 되면 나오는 쪽 구역의 것을 쓴다
                    bool made = TryLink(ctx, rng, ctx.zones[g.to], g.from, g.to) || TryLink(ctx, rng, ctx.zones[g.from], g.to, g.from);
                    if (!made) break;
                    ctx.gatesLeft[g.from, g.to]--; ctx.gatesLeft[g.to, g.from]--;
                }
            }
        }

        // ───────────────────────────────── 윗길

        /// <summary>
        /// 윗길 얹기. 위층 연결부(계단실, 엘리베이터, 복층 조각의 위층 변)에서 시작해 1칸짜리 윗길 조각을 위층에 이어 깐다.
        /// 아래 칸의 조각이 "위에 길을 얹을 수 있음"인 칸 위에만 깐다. 구역 설정의 upperPathCells 만큼 깔면 멈춘다.
        /// 위층의 길은 모두 오르내리는 곳에서 뻗으므로 반드시 그곳에 닿는다.
        /// 갈림이 많고 서로 이어지도록, 갈 곳이 남는 모양과 다른 길에 닿는 모양을 먼저 고른다. 위층도 하나의 맵처럼 길이 나게 하려는 것이다 (PM 방향).
        /// </summary>
        static void LayUpperPaths(Context ctx, ZoneState Z, System.Random rng)
        {
            var zone = Z.settings; var layout = ctx.layout;
            if (Z.upperShapes.Count == 0 || Z.firstModule < 0) return;
            int lo = Mathf.Max(0, Mathf.Min(zone.upperPathCells.x, zone.upperPathCells.y)), hi = Mathf.Max(zone.upperPathCells.x, zone.upperPathCells.y);
            if (hi <= 0) return;
            int target = rng.Next(lo, hi + 1);
            var pool = new List<int>();
            for (int i = 0; i < layout.faces.Count; i++) if (IsUpperAttachable(ctx, i, Z.index)) pool.Add(i);
            while (Z.upperCells < target && pool.Count > 0)
            {
                int k = rng.Next(pool.Count);
                int face = pool[k];
                pool[k] = pool[pool.Count - 1];
                pool.RemoveAt(pool.Count - 1);
                if (!IsUpperAttachable(ctx, face, Z.index)) continue;
                int before = layout.faces.Count;
                if (!TryLayUpper(ctx, Z, face, rng)) continue;
                for (int i = before; i < layout.faces.Count; i++) if (IsUpperAttachable(ctx, i, Z.index)) pool.Add(i);
            }
        }

        /// <summary>위층 칸 c 에 윗길을 깔 수 있는지. 비어 있고, 바로 아래 칸에 같은 구역의 "위에 길을 얹을 수 있음" 조각이 있어야 한다.</summary>
        static bool CanCarryUpper(Context ctx, Vector3Int c, int zoneIndex)
        {
            if (c.y < 1 || !InBounds(ctx, c) || ctx.layout.occupancy.ContainsKey(c)) return false;
            if (!ctx.layout.occupancy.TryGetValue(new Vector3Int(c.x, c.y - 1, c.z), out int below)) return false;
            var m = ctx.layout.modules[below];
            return m.zoneIndex == zoneIndex && m.prefab != null && m.prefab.allowUpperPath;
        }

        static bool IsUpperAttachable(Context ctx, int faceIndex, int zoneIndex)
        {
            var f = ctx.layout.faces[faceIndex];
            if (f.cell.y < 1 || f.result != FaceResult.Pending || !IsPassable(f.kind)) return false;
            var t = f.cell + Steps[(int)f.dir];
            return ctx.ZoneOfFace(f) == zoneIndex && CanCarryUpper(ctx, t, zoneIndex) && !WallBetweenBelow(ctx, f.cell, (int)f.dir);
        }

        /// <summary>
        /// 위층 칸 c 에서 dir 쪽으로 나가는 것을 아래층의 벽이 막는지. 아래 칸의 조각이 그쪽 변을 벽으로 적었으면 막힌 것으로 본다
        /// (창고의 벽은 지붕까지 닿는다). 위아래가 같은 조각(계단실, 엘리베이터, 복층 홀)이면 그 조각이 알아서 비워 둔 것이라 보지 않는다.
        /// </summary>
        static bool WallBelow(Context ctx, Vector3Int c, int dir)
        {
            var ground = new Vector3Int(c.x, c.y - 1, c.z);
            if (!ctx.layout.occupancy.TryGetValue(ground, out int below)) return false;
            if (ctx.layout.occupancy.TryGetValue(c, out int here) && here == below) return false;
            return ctx.faceAt.TryGetValue(new FaceKey(ground, dir), out int fi) && ctx.layout.faces[fi].kind == EdgeKind.Wall;
        }

        /// <summary>위층 칸 c 에서 dir 쪽의 옆 칸으로 건너가는 길을 아래층의 벽이 막는지 (양쪽 칸 모두 본다).</summary>
        static bool WallBetweenBelow(Context ctx, Vector3Int c, int dir) =>
            WallBelow(ctx, c, dir) || WallBelow(ctx, c + Steps[dir], (dir + 2) % 4);

        /// <summary>위층 변 하나에 윗길 조각을 붙인다. 붙였으면 true.</summary>
        static bool TryLayUpper(Context ctx, ZoneState Z, int faceIndex, System.Random rng)
        {
            var layout = ctx.layout;
            var f = layout.faces[faceIndex];
            var target = f.cell + Steps[(int)f.dir];
            int facing = (int)Opposite(f.dir);
            ModuleShape best = null; int bestFace = -1; float bestScore = float.MinValue;
            for (int e = 0; e < Z.upperShapes.Count; e++)
                for (int r = 0; r < 4; r++)
                {
                    var shape = Z.upperShapes[e][r];
                    int gi = -1;
                    for (int i = 0; i < shape.faces.Count; i++) if ((int)shape.faces[i].dir == facing) { gi = i; break; }
                    if (gi < 0 || !Compatible(f.kind, f.socket, shape.faces[gi].kind, shape.faces[gi].socket)) continue;
                    float score = (float)rng.NextDouble() * 0.4f;
                    int exits = 0;
                    for (int i = 0; i < shape.faces.Count; i++)
                    {
                        if (i == gi) continue;
                        var sf = shape.faces[i];
                        if (!IsPassable(sf.kind)) continue;
                        exits++;
                        var n = target + Steps[(int)sf.dir];
                        if (WallBetweenBelow(ctx, target, (int)sf.dir)) score -= 0.7f;   // 아래층의 벽이 가로막는다
                        else if (ctx.faceAt.TryGetValue(new FaceKey(n, ((int)sf.dir + 2) % 4), out int hi2))
                        {
                            // 다른 길이나 오르내리는 곳의 남은 연결부에 닿는다 (고리가 된다). 막힌 변을 보면 난간으로 막힌다
                            var h = layout.faces[hi2];
                            score += h.result == FaceResult.Pending && Compatible(sf.kind, sf.socket, h.kind, h.socket) ? 1.2f : -0.7f;
                        }
                        else score += CanCarryUpper(ctx, n, Z.index) ? 0.5f : -0.7f;
                    }
                    if (exits == 0) score -= 0.3f;   // 끝 조각은 다른 모양이 다 막힐 때만 쓴다
                    if (score > bestScore) { bestScore = score; best = shape; bestFace = gi; }
                }
            if (best == null) return false;
            int faceBase = layout.faces.Count;
            Place(ctx, best, target, f.module);
            var placed = layout.faces[faceBase + bestFace];
            f.result = placed.result = FaceResult.Connected;
            f.other = faceBase + bestFace; placed.other = faceIndex;
            f.treeLink = placed.treeLink = true;
            return true;
        }

        // ───────────────────────────────── 모양

        static Vector3Int RotateCell(Vector3Int c, int rotation)
        {
            switch (rotation & 3)
            {
                case 1: return new Vector3Int(c.z, c.y, -c.x - 1);
                case 2: return new Vector3Int(-c.x - 1, c.y, -c.z - 1);
                case 3: return new Vector3Int(-c.z - 1, c.y, c.x);
                default: return c;
            }
        }

        /// <summary>돌린 뒤의 방향. 한 번 돌리면 동 → 남 → 서 → 북 → 동 이다 (위에서 볼 때 시계 방향).</summary>
        static EdgeDir RotateDir(EdgeDir dir, int rotation) => (EdgeDir)(((int)dir + 3 * (rotation & 3)) % 4);

        static ModuleShape BuildShape(MapModule prefab, int zoneIndex, int entryIndex, int rotation)
        {
            var shape = new ModuleShape { prefab = prefab, zoneIndex = zoneIndex, entryIndex = entryIndex, rotation = rotation };
            int minX = int.MaxValue, minZ = int.MaxValue;
            for (int i = 0; i < prefab.cells.Count; i++)
            {
                var rc = RotateCell(prefab.cells[i], rotation);
                minX = Mathf.Min(minX, rc.x); minZ = Mathf.Min(minZ, rc.z);
            }
            var shift = new Vector3Int(-minX, 0, -minZ);
            shape.pivot = shift;
            for (int i = 0; i < prefab.cells.Count; i++)
                shape.cells.Add(RotateCell(prefab.cells[i], rotation) + shift);

            var outer = new List<KeyValuePair<Vector3Int, EdgeDir>>();
            prefab.GetOuterFaces(outer);
            for (int i = 0; i < outer.Count; i++)
            {
                var edge = prefab.FindEdge(outer[i].Key, outer[i].Value);
                shape.faces.Add(new ShapeFace
                {
                    cell = RotateCell(outer[i].Key, rotation) + shift,
                    dir = RotateDir(outer[i].Value, rotation),
                    kind = edge != null ? edge.kind : EdgeKind.Wall,
                    socket = edge != null ? edge.socket : null,
                    group = edge != null ? edge.walkGroup : 0,
                });
            }
            return shape;
        }

        static void GetSize(ModuleShape shape, out Vector3Int size)
        {
            var max = Vector3Int.zero;
            for (int i = 0; i < shape.cells.Count; i++) max = Vector3Int.Max(max, shape.cells[i]);
            size = max + Vector3Int.one;
        }

        // ───────────────────────────────── 놓기

        static bool InBounds(Context ctx, Vector3Int c) =>
            c.x >= 0 && c.y >= 0 && c.z >= 0 && c.x < ctx.size.x && c.y < ctx.size.y && c.z < ctx.size.z;

        static bool Fits(Context ctx, ModuleShape shape, Vector3Int origin)
        {
            for (int i = 0; i < shape.cells.Count; i++)
            {
                var c = origin + shape.cells[i];
                if (!InBounds(ctx, c) || ctx.layout.occupancy.ContainsKey(c)) return false;
            }
            return true;
        }

        static int Place(Context ctx, ModuleShape shape, Vector3Int origin, int parent)
        {
            var layout = ctx.layout;
            int index = layout.modules.Count;
            var placed = new PlacedModule
            {
                prefab = shape.prefab, entryIndex = shape.entryIndex, zoneIndex = shape.zoneIndex,
                origin = origin, rotation = shape.rotation, pivotCell = origin + shape.pivot, parent = parent,
            };
            for (int i = 0; i < shape.cells.Count; i++)
            {
                var c = origin + shape.cells[i];
                placed.cells.Add(c);
                layout.occupancy[c] = index;
            }
            layout.modules.Add(placed);
            for (int i = 0; i < shape.faces.Count; i++)
            {
                var sf = shape.faces[i];
                var face = new PlacedFace { module = index, cell = origin + sf.cell, dir = sf.dir, kind = sf.kind, socket = sf.socket, walkGroup = sf.group };
                ctx.faceAt[new FaceKey(face.cell, (int)face.dir)] = layout.faces.Count;
                layout.faces.Add(face);
            }
            var Z = ctx.zones[shape.zoneIndex];
            if (shape.upper) Z.upperCells += shape.cells.Count;
            else { Z.cells += shape.cells.Count; Z.modules++; }
            if (shape.entryIndex >= 0) Z.counts[shape.entryIndex]++;
            return index;
        }

        /// <summary>다른 조각을 붙일 수 있는 변인지. 연결부나 개방이고, 아직 정해지지 않았고, 앞 칸이 범위 안의 빈 칸이어야 한다.</summary>
        static bool IsAttachable(Context ctx, int faceIndex)
        {
            var f = ctx.layout.faces[faceIndex];
            if (f.result != FaceResult.Pending) return false;
            if (f.kind != EdgeKind.Socket && f.kind != EdgeKind.Open) return false;
            var t = f.cell + Steps[(int)f.dir];
            return InBounds(ctx, t) && !ctx.layout.occupancy.ContainsKey(t);
        }

        /// <summary>두 변이 이어질 수 있는지. 개방끼리, 맞는 유형의 연결부끼리, 연결부와 개방은 이어진다.</summary>
        static bool Compatible(EdgeKind a, SocketType sa, EdgeKind b, SocketType sb)
        {
            bool aPass = a == EdgeKind.Socket || a == EdgeKind.Open;
            bool bPass = b == EdgeKind.Socket || b == EdgeKind.Open;
            if (!aPass || !bPass) return false;
            if (a == EdgeKind.Socket && b == EdgeKind.Socket) return sa != null && sa.Matches(sb);
            return true;
        }

        /// <summary>
        /// 변 하나에 지금 채우는 구역의 조각을 붙여 본다. 붙였으면 새 조각의 번호, 못 붙였으면 -1.
        /// minFreeFaces 가 0 보다 크면, 놓은 뒤에도 빈칸을 보는 변이 그만큼 남는 자리만 고른다.
        /// </summary>
        static int TryAttach(Context ctx, int faceIndex, int minFreeFaces = 0)
        {
            var layout = ctx.layout; var Z = ctx.Z; var zone = Z.settings;
            var f = layout.faces[faceIndex];
            var target = f.cell + Steps[(int)f.dir];
            var facing = Opposite(f.dir);

            // 이번에는 "연결부가 더 많이 맞는 자리"를 고를지, 처음 맞는 자리에 놓을지
            bool pickBest = ctx.rng.NextDouble() < zone.alignPreference;

            // 조각은 가중치로 정한 순서대로 본다. 들어갈 수 있는 조각을 alignCandidates 종류까지 견주어
            // 점수가 가장 높은 자리에 놓는다. 종류를 전부 견주면 변이 많이 열린 조각(트인 바닥)이 늘 이겨서
            // 조각 풀의 가중치가 무너지므로, 견주는 종류의 수를 값으로 둔다.
            int kinds = pickBest ? Mathf.Max(1, zone.alignCandidates) : 1;
            ModuleShape bestShape = null; var bestOrigin = Vector3Int.zero; int bestFace = -1; float bestScore = float.MinValue;
            int compared = 0;
            var order = BuildOrder(ctx);
            for (int o = 0; o < order.Count && compared < kinds; o++)
            {
                var four = Z.shapes[order[o]];
                bool fitted = false;
                int firstRotation = ctx.rng.Next(4);
                for (int rr = 0; rr < 4; rr++)
                {
                    var shape = four[(firstRotation + rr) & 3];
                    if (Z.cells + shape.cells.Count > Z.budgetMax) break;
                    int firstFace = ctx.rng.Next(shape.faces.Count);
                    for (int gg = 0; gg < shape.faces.Count; gg++)
                    {
                        int gi = (firstFace + gg) % shape.faces.Count;
                        var g = shape.faces[gi];
                        if (g.dir != facing || !Compatible(f.kind, f.socket, g.kind, g.socket)) continue;
                        // 조각은 언제나 바닥 층에 놓고, 바닥 층의 변으로만 붙인다. 위층 연결부끼리 붙이면 계단실이나 엘리베이터가
                        // 아래층 입구가 막힌 채 놓인다. 위층은 윗길 얹기와 닫는 단계가 잇는다.
                        if (g.cell.y != 0) continue;
                        var origin = target - g.cell;
                        if (origin.y != 0) continue;
                        if (!Fits(ctx, shape, origin)) continue;
                        if (minFreeFaces > 0 && FreeFacesAfter(ctx, shape, origin, gi) < minFreeFaces) continue;
                        // 곧은 통로 조각이 한 줄로 너무 길게 이어지지 않게 한다
                        if (zone.maxStraightRun > 0 && IsStraightPiece(shape, (int)facing) && StraightRunBehind(ctx, f) >= zone.maxStraightRun) continue;
                        if (!pickBest) return Attach(ctx, faceIndex, shape, origin, gi);

                        // 먼저 뽑힌 종류일수록 조금 유리하게 하고, 같은 점수끼리는 난수로 가른다
                        float score = Score(ctx, shape, origin, gi) - compared * 0.15f + (float)ctx.rng.NextDouble() * 0.2f;
                        if (score > bestScore) { bestScore = score; bestShape = shape; bestOrigin = origin; bestFace = gi; }
                        fitted = true;
                    }
                }
                if (fitted) compared++;
            }
            return bestShape != null ? Attach(ctx, faceIndex, bestShape, bestOrigin, bestFace) : -1;
        }

        /// <summary>
        /// 1칸짜리이고, dir 쪽과 그 맞은편이 모두 트여서 길이 곧게 지나가는 조각인지.
        /// 옆이 더 트인 조각(세 갈래, 네 갈래)도 곧게 지나가면 친다. 옆이 막히면 곧은 복도로 보이기 때문이다.
        /// </summary>
        static bool IsStraightPiece(ModuleShape shape, int dir)
        {
            if (shape.cells.Count != 1) return false;
            bool front = false, back = false;
            for (int i = 0; i < shape.faces.Count; i++)
            {
                if (!IsPassable(shape.faces[i].kind)) continue;
                if ((int)shape.faces[i].dir == dir) front = true;
                if ((int)shape.faces[i].dir == (dir + 2) % 4) back = true;
            }
            return front && back;
        }

        /// <summary>변 f 의 조각에서 뒤로 거슬러 가며, 길이 곧게 지나가는 1칸짜리 조각이 한 줄로 몇 개 이어져 있는지 센다.</summary>
        static int StraightRunBehind(Context ctx, PlacedFace f)
        {
            var layout = ctx.layout;
            int run = 0; int dir = (int)f.dir; int module = f.module;
            for (int guard = 0; guard < 32; guard++)
            {
                var pm = layout.modules[module];
                if (pm.cells.Count != 1) break;
                bool front = false; PlacedFace back = null;
                for (int d = 0; d < 4; d++)
                {
                    if (!ctx.faceAt.TryGetValue(new FaceKey(pm.cells[0], d), out int fi) || !IsPassable(layout.faces[fi].kind)) continue;
                    if (d == dir) front = true;
                    if (d == (dir + 2) % 4) back = layout.faces[fi];
                }
                if (!front || back == null) break;
                run++;
                if (!back.Passable || back.other < 0) break;
                module = layout.faces[back.other].module;
            }
            return run;
        }

        /// <summary>
        /// 고리를 만드는 메움. 빈칸 하나를 같은 구역의 서로 다른 조각의 연결부(또는 개방 변) 둘 이상이 보고 있으면,
        /// 그 칸에 1칸짜리 조각을 놓아 그것들을 잇는다. 둘 이상 맞는 조각과 방향이 있을 때만 놓는다.
        /// </summary>
        static void FillGaps(Context ctx)
        {
            var Z = ctx.Z; var zone = Z.settings; var layout = ctx.layout;
            if (zone.gapFillChance <= 0f) return;
            var singles = new List<int>();
            for (int e = 0; e < Z.shapes.Count; e++)
                if (Z.shapes[e] != null && Z.shapes[e][0].cells.Count == 1) singles.Add(e);
            if (singles.Count == 0) return;

            var facing = new int[4];
            for (int y = 0; y < 1; y++)   // 1칸짜리 조각은 바닥 층에만 놓을 수 있다
                for (int z = 0; z < ctx.size.z; z++)
                    for (int x = 0; x < ctx.size.x; x++)
                    {
                        var c = new Vector3Int(x, y, z);
                        if (layout.occupancy.ContainsKey(c)) continue;
                        int found = 0, firstModule = -1; bool distinct = false;
                        for (int d = 0; d < 4; d++)
                        {
                            facing[d] = -1;
                            if (!ctx.faceAt.TryGetValue(new FaceKey(c + Steps[d], (d + 2) % 4), out int fi)) continue;
                            var nf = layout.faces[fi];
                            if (ctx.ZoneOfFace(nf) != Z.index) continue;
                            if (nf.result != FaceResult.Pending || (nf.kind != EdgeKind.Socket && nf.kind != EdgeKind.Open)) continue;
                            facing[d] = fi; found++;
                            if (firstModule < 0) firstModule = nf.module; else if (nf.module != firstModule) distinct = true;
                        }
                        if (found < 2 || !distinct) continue;
                        if (ctx.rng.NextDouble() >= zone.gapFillChance) continue;

                        ModuleShape best = null; float bestScore = float.MinValue;
                        for (int s = 0; s < singles.Count; s++)
                        {
                            int e = singles[s];
                            var entry = zone.modules[e];
                            if (entry.maxCount > 0 && Z.counts[e] >= entry.maxCount) continue;
                            for (int r = 0; r < 4; r++)
                            {
                                var shape = Z.shapes[e][r];
                                int matches = 0; float score = 0f;
                                for (int d = 0; d < 4; d++)
                                {
                                    ShapeFace own = null;
                                    for (int i = 0; i < shape.faces.Count; i++) if ((int)shape.faces[i].dir == d) { own = shape.faces[i]; break; }
                                    var other = facing[d] >= 0 ? layout.faces[facing[d]] : null;
                                    bool ownPass = own != null && (own.kind == EdgeKind.Socket || own.kind == EdgeKind.Open);
                                    if (other != null && ownPass && Compatible(own.kind, own.socket, other.kind, other.socket)) { matches++; score += 1f; continue; }
                                    if (own != null && own.kind == EdgeKind.Socket) score -= 0.6f;       // 내 연결부가 막힌다
                                    if (other != null && other.kind == EdgeKind.Socket) score -= 0.6f;   // 옆 조각의 연결부가 막힌다
                                }
                                if (matches < 2) continue;
                                score += (float)ctx.rng.NextDouble() * 0.2f;
                                if (score > bestScore) { bestScore = score; best = shape; }
                            }
                        }
                        if (best == null) continue;

                        int faceBase = layout.faces.Count;
                        int parent = -1;
                        int index = Place(ctx, best, c, -1);
                        for (int i = 0; i < best.faces.Count; i++)
                        {
                            int d = (int)best.faces[i].dir;
                            if (facing[d] < 0) continue;
                            var own = layout.faces[faceBase + i];
                            var other = layout.faces[facing[d]];
                            if (!Compatible(own.kind, own.socket, other.kind, other.socket)) continue;
                            bool bothOpen = own.kind == EdgeKind.Open && other.kind == EdgeKind.Open;
                            own.result = other.result = bothOpen ? FaceResult.OpenLink : FaceResult.Connected;
                            own.other = facing[d]; other.other = faceBase + i;
                            if (parent < 0) { parent = other.module; own.treeLink = other.treeLink = true; }
                        }
                        layout.modules[index].parent = parent;
                        layout.stats.gapFills++;
                    }
        }

        /// <summary>조각을 놓고 붙인 변끼리 잇는다. 새 조각의 번호를 돌려준다.</summary>
        static int Attach(Context ctx, int faceIndex, ModuleShape shape, Vector3Int origin, int shapeFace)
        {
            var layout = ctx.layout;
            var f = layout.faces[faceIndex];
            int faceBase = layout.faces.Count;
            int index = Place(ctx, shape, origin, f.module);
            var placedFace = layout.faces[faceBase + shapeFace];
            bool bothOpen = f.kind == EdgeKind.Open && placedFace.kind == EdgeKind.Open;
            f.result = placedFace.result = bothOpen ? FaceResult.OpenLink : FaceResult.Connected;
            f.other = faceBase + shapeFace; placedFace.other = faceIndex;
            f.treeLink = placedFace.treeLink = true;
            return index;
        }

        /// <summary>
        /// 이 자리에 놓았을 때 이미 놓인 조각들과 얼마나 잘 맞는지.
        /// 붙이는 변 말고도 마주 보게 되는 변이 이어질 수 있으면 점수를 주고(고리가 생길 자리),
        /// 연결부가 벽이나 맞지 않는 유형을 보게 되면 점수를 깎는다(막음이 생길 자리).
        /// 다른 구역의 조각과는 이어지지 않으므로 맞지 않는 것으로 친다.
        /// </summary>
        static float Score(Context ctx, ModuleShape shape, Vector3Int origin, int attachFace)
        {
            var layout = ctx.layout;
            float score = 0f;
            for (int i = 0; i < shape.faces.Count; i++)
            {
                if (i == attachFace) continue;
                var sf = shape.faces[i];
                var n = origin + sf.cell + Steps[(int)sf.dir];
                if (!layout.occupancy.ContainsKey(n)) continue;
                if (!ctx.faceAt.TryGetValue(new FaceKey(n, (int)Opposite(sf.dir)), out int gi)) continue;
                var g = layout.faces[gi];
                if (ctx.ZoneOfFace(g) == shape.zoneIndex && Compatible(sf.kind, sf.socket, g.kind, g.socket))
                {
                    // 문이 이어질 자리를 높이 친다. 트인 변끼리는 조금만 친다 (트인 바닥이 뭉치기만 하는 것을 막는다)
                    score += sf.kind == EdgeKind.Open && g.kind == EdgeKind.Open ? 0.1f : 1f;
                }
                else
                {
                    if (sf.kind == EdgeKind.Socket) score -= 0.6f;
                    if (g.kind == EdgeKind.Socket) score -= 0.6f;
                }
            }
            return score;
        }

        /// <summary>조각을 시도할 순서. 아직 최소 개수를 못 채운 조각이 먼저이고, 나머지는 가중치대로 섞는다.</summary>
        static List<int> BuildOrder(Context ctx)
        {
            var Z = ctx.Z; var zone = Z.settings;
            var order = new List<int>();
            var rest = new List<int>();
            for (int e = 0; e < zone.modules.Count; e++)
            {
                var entry = zone.modules[e];
                if (Z.shapes[e] == null) continue;
                if (entry.maxCount > 0 && Z.counts[e] >= entry.maxCount) continue;
                // 반드시 나와야 하는 조각은 먼저 시도한다. 다만 구역의 들머리에 바로 붙지 않도록 조각이 몇 개 놓인 뒤부터다
                if (Z.counts[e] < entry.minCount && Z.modules >= RequiredAfterModules) order.Add(e);
                else if (entry.weight > 0f) rest.Add(e);
            }
            while (rest.Count > 0)
            {
                float total = 0f;
                for (int i = 0; i < rest.Count; i++) total += zone.modules[rest[i]].weight;
                double pick = ctx.rng.NextDouble() * total;
                int chosen = rest.Count - 1;
                for (int i = 0; i < rest.Count; i++)
                {
                    pick -= zone.modules[rest[i]].weight;
                    if (pick <= 0.0) { chosen = i; break; }
                }
                order.Add(rest[chosen]);
                rest.RemoveAt(chosen);
            }
            return order;
        }

        /// <summary>고리 잇기에서 이을 곳을 못 찾았을 때, 이만큼의 칸이 더 놓인 뒤에 다시 시도한다.</summary>
        const int LinkRetryCells = 6;

        /// <summary>반드시 나와야 하는 조각을 먼저 시도하기 시작하는 시점 (그때까지 구역에 놓인 조각 수).</summary>
        const int RequiredAfterModules = 4;

        static void Shuffle(List<int> list, System.Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int t = list[i]; list[i] = list[j]; list[j] = t;
            }
        }

        // ───────────────────────────────── 고리와 닫기

        /// <summary>
        /// 아직 정해지지 않은 변을 정한다.
        /// 이미 놓인 조각끼리 마주 본 변은 개방끼리면 열고, 연결부가 끼어 있으면 확률(loopChance)로 잇는다. 이것이 고리가 된다.
        /// 다른 구역의 조각과는 잇지 않는다. 설정에서 관문을 더 낼 수 있는 구역 쌍이면 관문으로 잇는다.
        /// 빈 곳을 본 연결부는 막고, 빈 곳을 본 개방 변과 가로막이에는 벽을 세운다.
        /// closeVoid 가 false 면 맞닿은 조각끼리의 변만 정하고, 빈 곳을 본 변은 남겨 둔다 (고리 잇기가 쓴다).
        /// </summary>
        static void ResolveFaces(Context ctx, System.Random loopRng, bool closeVoid)
        {
            var layout = ctx.layout;
            for (int i = 0; i < layout.faces.Count; i++)
            {
                var f = layout.faces[i];
                if (f.result != FaceResult.Pending) continue;
                var n = f.cell + Steps[(int)f.dir];
                if (!layout.occupancy.TryGetValue(n, out int neighbor) || neighbor == f.module
                    || !ctx.faceAt.TryGetValue(new FaceKey(n, (int)Opposite(f.dir)), out int gi))
                {
                    if (!closeVoid) continue;
                    // 위층에서는 벽을 세우지 않는다 (허공이거나 난간이다)
                    f.result = f.kind == EdgeKind.Wall ? FaceResult.Wall
                        : f.kind == EdgeKind.Socket ? FaceResult.Blocked
                        : f.cell.y > 0 ? FaceResult.Barrier : FaceResult.Closure;
                    continue;
                }
                var g = layout.faces[gi];
                f.other = gi; g.other = i;
                int zf = ctx.ZoneOfFace(f), zg = ctx.ZoneOfFace(g);
                bool bothOpen = f.kind == EdgeKind.Open && g.kind == EdgeKind.Open;
                // 위층의 변은 아래층의 벽이 가로막으면 잇지 않는다
                bool walled = f.cell.y > 0 && WallBetweenBelow(ctx, f.cell, (int)f.dir);
                if (!walled && Compatible(f.kind, f.socket, g.kind, g.socket))
                {
                    if (zf == zg && !TooStraight(ctx, f, g, ctx.zones[zf].settings.maxStraightRun))
                    {
                        if (bothOpen) { f.result = g.result = FaceResult.OpenLink; continue; }
                        if (loopRng.NextDouble() < ctx.zones[zf].settings.loopChance) { f.result = g.result = FaceResult.Connected; continue; }
                    }
                    else if (ctx.gatesLeft[zf, zg] > 0 && f.cell.y == 0)
                    {
                        // 맞닿은 두 구역 사이에 관문을 하나 더 낸다
                        f.result = g.result = bothOpen ? FaceResult.OpenLink : FaceResult.Connected;
                        f.gate = g.gate = true;
                        ctx.gatesLeft[zf, zg]--; ctx.gatesLeft[zg, zf]--;
                        continue;
                    }
                    else if (bothOpen)
                    {
                        // 서로 다른 구역의 트인 변이 맞닿았다. 한쪽이 벽을 세운다
                        f.result = f.cell.y > 0 ? FaceResult.Barrier : FaceResult.Closure;
                        g.result = FaceResult.Faced;
                        continue;
                    }
                }
                f.result = Alone(f.kind);
                g.result = Alone(g.kind);
            }
        }

        /// <summary>
        /// 길 잇기 한 번. 빈 곳을 본 채 남아 있는 연결부(또는 개방 변) 둘을 골라, 그 사이의 빈칸에 1칸짜리 조각을 줄지어 놓아 잇는다.
        /// zoneA 의 변에서 시작해 zoneB 의 변에 닿는다. 길에 놓는 조각은 pieces 구역의 것이다.
        ///
        /// 같은 구역 안(zoneA == zoneB)에서는 고리 잇기다. 조각을 가지처럼 뻗어 놓기만 하면 맵이 나무 모양이 되어,
        /// 갈림에서 들어간 길로 되돌아 나와야 한다. 이미 가까이 이어진 두 곳은 잇지 않고(loopLinkMinDetour),
        /// 멀리 돌아가야 했던 두 곳을 먼저 잇는다. 그래야 돌아가는 길이 생긴다.
        /// 구역이 다르면 관문을 하나 더 내는 것이다. 이었으면 true.
        /// </summary>
        static bool TryLink(Context ctx, System.Random rng, ZoneState pieces, int zoneA, int zoneB)
        {
            var zone = pieces.settings; var layout = ctx.layout;
            if (pieces.linkSingles.Count == 0) return false;
            int maxCells = Mathf.Max(1, zone.loopLinkMaxCells);
            int minDetour = Mathf.Max(2, zone.loopLinkMinDetour);

            // 지금까지 이어진 조각 사이의 길
            int count = layout.modules.Count;
            var links = new List<int>[count];
            for (int i = 0; i < count; i++) links[i] = new List<int>();
            for (int i = 0; i < layout.faces.Count; i++)
            {
                var f = layout.faces[i];
                if (!f.Passable || f.other < 0) continue;
                int o = layout.faces[f.other].module;
                if (o != f.module && !links[f.module].Contains(o)) links[f.module].Add(o);
            }

            var open = new List<int>();
            for (int i = 0; i < layout.faces.Count; i++)
                if (layout.faces[i].cell.y == 0 && ctx.ZoneOfFace(layout.faces[i]) == zoneA && IsAttachable(ctx, i)) open.Add(i);
            if (open.Count < (zoneA == zoneB ? 2 : 1)) return false;
            Shuffle(open, rng);

            var dist = new int[count];
            var moduleQueue = new Queue<int>();
            var cellQueue = new Queue<Vector3Int>();
            var cameFrom = new Dictionary<Vector3Int, Vector3Int>();
            var steps = new Dictionary<Vector3Int, int>();
            var path = new List<Vector3Int>();
            var plan = new List<ModuleShape>();
            var bestPath = new List<Vector3Int>();
            var bestPlan = new List<ModuleShape>();
            float bestScore = float.MinValue; int bestA = -1, bestB = -1;

            for (int oi = 0; oi < open.Count; oi++)
            {
                int ai = open[oi];
                var a = layout.faces[ai];

                // a 의 조각에서 다른 조각까지 거치는 조각 수
                for (int i = 0; i < count; i++) dist[i] = -1;
                dist[a.module] = 0;
                moduleQueue.Clear(); moduleQueue.Enqueue(a.module);
                while (moduleQueue.Count > 0)
                {
                    int m = moduleQueue.Dequeue();
                    for (int i = 0; i < links[m].Count; i++)
                    {
                        int o = links[m][i];
                        if (dist[o] >= 0) continue;
                        dist[o] = dist[m] + 1;
                        moduleQueue.Enqueue(o);
                    }
                }

                // a 앞의 빈칸에서 빈칸을 따라 퍼지면서, 다른 조각의 남은 변이 보고 있는 칸을 찾는다
                var start = a.cell + Steps[(int)a.dir];
                cameFrom.Clear(); steps.Clear(); cellQueue.Clear();
                steps[start] = 1; cellQueue.Enqueue(start);
                while (cellQueue.Count > 0)
                {
                    var c = cellQueue.Dequeue();
                    int length = steps[c];
                    for (int d = 0; d < 4; d++)
                    {
                        var n = c + Steps[d];
                        if (ctx.faceAt.TryGetValue(new FaceKey(n, (d + 2) % 4), out int bi))
                        {
                            var b = layout.faces[bi];
                            if (b.module == a.module || ctx.ZoneOfFace(b) != zoneB || !IsAttachable(ctx, bi)) continue;
                            int detour = dist[b.module] < 0 ? 99 : dist[b.module];
                            if (detour < minDetour) continue;
                            float score = Mathf.Min(detour, 14) - length * 0.75f + (float)rng.NextDouble() * 2f;
                            if (score <= bestScore) continue;
                            path.Clear();
                            for (var p = c; ; p = cameFrom[p]) { path.Add(p); if (p == start) break; }
                            path.Reverse();
                            if (zone.maxStraightRun > 0 && LongestStraightInPath(ctx, a, b, path) > zone.maxStraightRun) continue;
                            if (!PlanLink(pieces, a, b, path, plan, rng)) continue;
                            bestScore = score; bestA = ai; bestB = bi;
                            bestPath.Clear(); bestPath.AddRange(path);
                            bestPlan.Clear(); bestPlan.AddRange(plan);
                            continue;
                        }
                        if (length >= maxCells || steps.ContainsKey(n)) continue;
                        if (!InBounds(ctx, n) || layout.occupancy.ContainsKey(n)) continue;
                        steps[n] = length + 1; cameFrom[n] = c;
                        cellQueue.Enqueue(n);
                    }
                }
            }
            if (bestA < 0) return false;

            // 놓고 잇는다: a ↔ 첫 조각, 조각 ↔ 조각, 끝 조각 ↔ b
            int previousFace = bestA;
            int parent = layout.faces[bestA].module;
            for (int i = 0; i < bestPath.Count; i++)
            {
                var cell = bestPath[i];
                int inDir = (int)Opposite(layout.faces[previousFace].dir);
                int outDir = i + 1 < bestPath.Count ? DirBetween(cell, bestPath[i + 1]) : (int)Opposite(layout.faces[bestB].dir);
                int faceBase = layout.faces.Count;
                int index = Place(ctx, bestPlan[i], cell, parent);
                int inFace = -1, outFace = -1;
                for (int k = 0; k < bestPlan[i].faces.Count; k++)
                {
                    if ((int)bestPlan[i].faces[k].dir == inDir) inFace = faceBase + k;
                    if ((int)bestPlan[i].faces[k].dir == outDir) outFace = faceBase + k;
                }
                Join(ctx, previousFace, inFace);
                if (i + 1 == bestPath.Count) Join(ctx, outFace, bestB);
                previousFace = outFace;
                parent = index;
            }
            layout.stats.loopLinks++;
            layout.stats.loopLinkCells += bestPath.Count;
            return true;
        }

        /// <summary>
        /// 잇는 길에서 곧게 이어지는 칸의 가장 긴 줄. 길의 양 끝에 이미 놓여 있는 곧은 조각의 줄도 더한다.
        /// 곧은 통로의 상한(maxStraightRun)을 잇는 길에도 지키게 하려는 것이다.
        /// </summary>
        static int LongestStraightInPath(Context ctx, PlacedFace a, PlacedFace b, List<Vector3Int> path)
        {
            int best = 0, run = 0;
            int prevDir = (int)a.dir;
            for (int i = 0; i < path.Count; i++)
            {
                bool last = i + 1 == path.Count;
                int next = last ? ((int)b.dir + 2) % 4 : DirBetween(path[i], path[i + 1]);
                if (next != prevDir) run = 0;
                else
                {
                    run = i == 0 ? StraightRunBehind(ctx, a) + 1 : run + 1;
                    if (last) run += StraightRunBehind(ctx, b);
                }
                best = Mathf.Max(best, run);
                prevDir = next;
            }
            return best;
        }

        /// <summary>마주 본 두 변을 이으면 곧은 통로의 상한을 넘는지. 양쪽에 이미 놓인 곧은 조각의 줄을 더해 본다.</summary>
        static bool TooStraight(Context ctx, PlacedFace f, PlacedFace g, int cap) =>
            cap > 0 && f.cell.y == 0 && StraightRunBehind(ctx, f) + StraightRunBehind(ctx, g) > cap;

        /// <summary>붙어 있는 두 칸 사이의 방향 (from 에서 to 로).</summary>
        static int DirBetween(Vector3Int from, Vector3Int to)
        {
            var d = to - from;
            for (int i = 0; i < 4; i++) if (Steps[i] == d) return i;
            return 0;
        }

        static ShapeFace FaceToward(ModuleShape shape, int dir)
        {
            for (int i = 0; i < shape.faces.Count; i++) if ((int)shape.faces[i].dir == dir) return shape.faces[i];
            return null;
        }

        static bool IsPassable(EdgeKind kind) => kind == EdgeKind.Socket || kind == EdgeKind.Open;

        /// <summary>마주 본 두 변을 잇는다 (고리로 이은 것이라 treeLink 는 두지 않는다). 구역이 다르면 관문이다.</summary>
        static void Join(Context ctx, int faceA, int faceB)
        {
            var layout = ctx.layout;
            var a = layout.faces[faceA]; var b = layout.faces[faceB];
            bool bothOpen = a.kind == EdgeKind.Open && b.kind == EdgeKind.Open;
            a.result = b.result = bothOpen ? FaceResult.OpenLink : FaceResult.Connected;
            a.other = faceB; b.other = faceA;
            if (ctx.ZoneOfFace(a) != ctx.ZoneOfFace(b)) a.gate = b.gate = true;
        }

        /// <summary>
        /// 잇는 길(칸의 줄)에 놓을 1칸짜리 조각과 방향을 칸마다 고른다. 놓을 수 없으면 false.
        /// 길을 따라 앞뒤로 지나갈 수 있어야 하고, 앞뒤의 변과 맞아야 한다. 옆이 막힌 것(확률 loopLinkSideChance 로는 옆이 하나 트인 것),
        /// 앞뒤와 같은 종류(개방끼리, 연결부끼리)인 것, 앞 칸과 같은 조각인 것을 먼저 고른다.
        /// </summary>
        static bool PlanLink(ZoneState pieces, PlacedFace a, PlacedFace b, List<Vector3Int> path, List<ModuleShape> plan, System.Random rng)
        {
            var zone = pieces.settings;
            plan.Clear();
            EdgeKind prevKind = a.kind; SocketType prevSocket = a.socket; int prevEntry = -1;
            int prevDir = (int)a.dir;   // 앞 변이 보는 방향. 이 칸에서 보면 반대쪽이 들어오는 변이다
            for (int i = 0; i < path.Count; i++)
            {
                int inDir = (prevDir + 2) % 4;
                bool last = i + 1 == path.Count;
                int outDir = last ? ((int)b.dir + 2) % 4 : DirBetween(path[i], path[i + 1]);
                ModuleShape best = null; float bestScore = float.MinValue; ShapeFace bestOut = null;
                int wantSides = rng.NextDouble() < zone.loopLinkSideChance ? 1 : 0;
                for (int s = 0; s < pieces.linkSingles.Count; s++)
                {
                    int e = pieces.linkSingles[s];
                    var entry = zone.modules[e];
                    if (entry.maxCount > 0)
                    {
                        int used = pieces.counts[e];
                        for (int k = 0; k < plan.Count; k++) if (plan[k].entryIndex == e) used++;
                        if (used >= entry.maxCount) continue;
                    }
                    for (int r = 0; r < 4; r++)
                    {
                        var shape = pieces.shapes[e][r];
                        var fin = FaceToward(shape, inDir); var fout = FaceToward(shape, outDir);
                        if (fin == null || fout == null || !IsPassable(fin.kind) || !IsPassable(fout.kind)) continue;
                        if (!Compatible(fin.kind, fin.socket, prevKind, prevSocket)) continue;
                        if (last && !Compatible(fout.kind, fout.socket, b.kind, b.socket)) continue;
                        float score = (float)rng.NextDouble() * 0.2f;
                        if (fin.kind == prevKind) score += 1f;
                        if (last && fout.kind == b.kind) score += 1f;
                        if (e == prevEntry) score += 0.25f;
                        int sides = 0;
                        for (int k = 0; k < shape.faces.Count; k++)
                        {
                            var side = shape.faces[k];
                            if (side != fin && side != fout && IsPassable(side.kind)) sides++;
                        }
                        score -= Mathf.Abs(sides - wantSides) * 0.75f;
                        if (score > bestScore) { bestScore = score; best = shape; bestOut = fout; }
                    }
                }
                if (best == null) return false;
                plan.Add(best);
                prevKind = bestOut.kind; prevSocket = bestOut.socket; prevEntry = best.entryIndex; prevDir = outDir;
            }
            return true;
        }

        static FaceResult Alone(EdgeKind kind)
        {
            switch (kind)
            {
                case EdgeKind.Wall: return FaceResult.Wall;
                case EdgeKind.Barrier: return FaceResult.Barrier;
                case EdgeKind.Socket: return FaceResult.Blocked;
                default: return FaceResult.Faced;
            }
        }

        // ───────────────────────────────── 값과 검증

        static void Measure(Context ctx)
        {
            var layout = ctx.layout;
            var stats = layout.stats;
            int count = layout.modules.Count;
            var links = new List<int>[count];
            for (int i = 0; i < count; i++) links[i] = new List<int>();
            for (int i = 0; i < layout.faces.Count; i++)
            {
                var f = layout.faces[i];
                if (f.kind == EdgeKind.Socket) { stats.sockets++; if (f.result == FaceResult.Blocked) stats.blockedSockets++; }
                if (f.result == FaceResult.Closure) stats.closures++;
                if (!f.Passable || f.other < 0) continue;
                if (f.gate && f.other > i) stats.gates++;
                int other = layout.faces[f.other].module;
                if (other != f.module && !links[f.module].Contains(other)) links[f.module].Add(other);
            }

            // 입구에서 너비 우선으로 깊이를 잰다
            var queue = new Queue<int>();
            layout.modules[0].depth = 0;
            queue.Enqueue(0);
            while (queue.Count > 0)
            {
                int m = queue.Dequeue();
                for (int i = 0; i < links[m].Count; i++)
                {
                    int o = links[m][i];
                    if (layout.modules[o].depth >= 0) continue;
                    layout.modules[o].depth = layout.modules[m].depth + 1;
                    queue.Enqueue(o);
                }
            }

            int pairs = 0, total = 0;
            for (int i = 0; i < count; i++)
            {
                pairs += links[i].Count;
                stats.deepest = Mathf.Max(stats.deepest, layout.modules[i].depth);
                if (layout.modules[i].prefab != null && layout.modules[i].prefab.isLandmark) stats.landmarks++;
            }
            stats.zoneCells = new int[ctx.zones.Length];
            stats.zoneModules = new int[ctx.zones.Length];
            for (int z = 0; z < ctx.zones.Length; z++)
            {
                stats.zoneCells[z] = ctx.zones[z].cells; stats.zoneModules[z] = ctx.zones[z].modules;
                stats.upperCells += ctx.zones[z].upperCells;
                total += ctx.zones[z].cells;
            }
            stats.modules = count;
            stats.cells = total;
            stats.links = pairs / 2;
            stats.moduleLoops = stats.links - (count - 1);
            for (int i = 1; i < count; i++) if (links[i].Count == 1) stats.moduleDeadEnds++;
            for (int i = 0; i < count; i++) if (links[i].Count >= 3) stats.junctions++;
            stats.loopModules = CountLoopModules(links);
            stats.loopSize = AverageLoopSize(links);

            // 고리와 막다른 끝은 "공간" 단위로 센다. 개방 변으로 트여 이어진 조각들은 한 공간으로 묶고,
            // 공간과 공간을 잇는 문(이어진 연결부)만 길로 친다. 트인 바닥끼리 맞닿은 것을 고리로 세지 않기 위해서다.
            var space = new int[count];
            for (int i = 0; i < count; i++) space[i] = i;
            int Find(int x) { while (space[x] != x) { space[x] = space[space[x]]; x = space[x]; } return x; }
            for (int i = 0; i < layout.faces.Count; i++)
            {
                var f = layout.faces[i];
                if (f.result != FaceResult.OpenLink || f.other < 0) continue;
                int a = Find(f.module), b = Find(layout.faces[f.other].module);
                if (a != b) space[Mathf.Max(a, b)] = Mathf.Min(a, b);
            }
            var doorCount = new int[count];
            int doors = 0, spaces = 0;
            for (int i = 0; i < layout.faces.Count; i++)
            {
                var f = layout.faces[i];
                if (f.result != FaceResult.Connected || f.other < i) continue;   // 쌍마다 한 번만
                doors++;
                doorCount[Find(f.module)]++;
                doorCount[Find(layout.faces[f.other].module)]++;
            }
            int entranceSpace = Find(0);
            for (int i = 0; i < count; i++)
            {
                if (Find(i) != i) continue;
                spaces++;
                if (i != entranceSpace && doorCount[i] == 1) stats.deadEnds++;
            }
            stats.spaces = spaces;
            stats.doors = doors;
            stats.loops = doors - (spaces - 1);
        }

        /// <summary>
        /// 고리 위에 있는 조각을 센다. 끊으면 맵이 둘로 갈리는 이음(외길)이 아닌 이음을 하나라도 가진 조각이다.
        /// 깊이 우선으로 돌면서, 아래쪽에서 위로 돌아오는 다른 길이 있는지를 본다.
        /// </summary>
        static int CountLoopModules(List<int>[] links)
        {
            int n = links.Length;
            var found = new int[n]; var low = new int[n]; var onLoop = new bool[n];
            int timer = 0;
            void Visit(int u, int parent)
            {
                found[u] = low[u] = ++timer;
                for (int i = 0; i < links[u].Count; i++)
                {
                    int v = links[u][i];
                    if (v == parent) continue;
                    if (found[v] != 0)
                    {
                        // 이미 지난 조각으로 돌아가는 길: 둘 다 고리 위에 있다
                        low[u] = Mathf.Min(low[u], found[v]);
                        onLoop[u] = onLoop[v] = true;
                        continue;
                    }
                    Visit(v, u);
                    low[u] = Mathf.Min(low[u], low[v]);
                    if (low[v] <= found[u]) onLoop[u] = onLoop[v] = true;   // u - v 를 끊어도 v 쪽에서 돌아올 길이 있다
                }
            }
            for (int i = 0; i < n; i++) if (found[i] == 0) Visit(i, -1);
            int total = 0;
            for (int i = 0; i < n; i++) if (onLoop[i]) total++;
            return total;
        }

        /// <summary>
        /// 고리의 크기(평균). 이음 하나를 빼고 그 양 끝을 잇는 가장 짧은 길을 찾는다. 길이 있으면 그 이음은 고리 위에 있고,
        /// 길의 조각 수가 그 이음을 지나는 가장 작은 고리의 크기다. 고리 위의 이음마다 재서 평균한다. 고리가 없으면 0.
        /// </summary>
        static float AverageLoopSize(List<int>[] links)
        {
            int n = links.Length;
            var dist = new int[n]; var stamp = new int[n];
            var queue = new Queue<int>();
            int mark = 0, loops = 0; long sum = 0;
            for (int u = 0; u < n; u++)
            {
                for (int k = 0; k < links[u].Count; k++)
                {
                    int v = links[u][k];
                    if (v <= u) continue;   // 이음마다 한 번만
                    mark++;
                    queue.Clear();
                    stamp[u] = mark; dist[u] = 0; queue.Enqueue(u);
                    int found = -1;
                    while (queue.Count > 0 && found < 0)
                    {
                        int a = queue.Dequeue();
                        for (int i = 0; i < links[a].Count; i++)
                        {
                            int b = links[a][i];
                            if (a == u && b == v) continue;   // 뺀 이음
                            if (stamp[b] == mark) continue;
                            stamp[b] = mark; dist[b] = dist[a] + 1;
                            if (b == v) { found = dist[b]; break; }
                            queue.Enqueue(b);
                        }
                    }
                    if (found < 0) continue;   // 외길이다
                    loops++; sum += found + 1;   // 돌아오는 길의 이음 수 + 뺀 이음 = 한 바퀴의 조각 수
                }
            }
            return loops > 0 ? (float)sum / loops : 0f;
        }

        static void Validate(Context ctx)
        {
            var layout = ctx.layout; var settings = ctx.settings; var stats = layout.stats;
            int unreachable = 0;
            for (int i = 0; i < layout.modules.Count; i++) if (layout.modules[i].depth < 0) unreachable++;
            if (unreachable > 0) layout.problems.Add($"입구에서 닿지 않는 조각이 {unreachable}개 있다.");
            bool many = ctx.zones.Length > 1;
            for (int z = 0; z < ctx.zones.Length; z++)
            {
                var Z = ctx.zones[z];
                if (Z.firstModule < 0) continue;   // 놓지 못한 구역은 이미 적었다
                string who = many ? $"구역 '{Z.settings.label}'의 " : "";
                if (Z.cells < Z.budgetMin) layout.problems.Add($"{who}칸 수 {Z.cells}이(가) 구역 예산의 최소값 {Z.budgetMin}보다 적다.");
                for (int e = 0; e < Z.settings.modules.Count; e++)
                {
                    var entry = Z.settings.modules[e];
                    if (entry != null && entry.prefab != null && Z.counts[e] < entry.minCount)
                        layout.problems.Add($"{who}조각 '{entry.prefab.name}'이(가) {Z.counts[e]}개뿐이다. 최소 {entry.minCount}개가 나와야 한다.");
                }
            }
            if (stats.loops < settings.minLoops) layout.problems.Add($"고리 {stats.loops}개가 최소값 {settings.minLoops}보다 적다.");
            if (settings.minLoopModuleRatio > 0f && stats.LoopModuleRatio < settings.minLoopModuleRatio)
                layout.problems.Add($"고리 위의 조각 비율 {stats.LoopModuleRatio * 100f:0}%가 최소값 {settings.minLoopModuleRatio * 100f:0}%보다 낮다.");
            if (settings.maxDeadEnds > 0 && stats.deadEnds > settings.maxDeadEnds) layout.problems.Add($"막다른 끝 {stats.deadEnds}개가 최대값 {settings.maxDeadEnds}보다 많다.");
            if (settings.maxBlockedSocketRatio < 1f && stats.BlockedSocketRatio > settings.maxBlockedSocketRatio)
                layout.problems.Add($"막힌 연결부 비율 {stats.BlockedSocketRatio * 100f:0}%가 최대값 {settings.maxBlockedSocketRatio * 100f:0}%보다 높다.");
        }

        // ───────────────────────────────── 시드와 요약값

        /// <summary>시드에서 단계별 시드를 만든다. 지형과 고리(나중에는 장면)의 난수를 갈라 쓰기 위해서다.</summary>
        public static int Mix(int seed, int attempt, int stream)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)seed) * 16777619u;
                h = (h ^ (uint)attempt) * 16777619u;
                h = (h ^ (uint)stream) * 16777619u;
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
                return (int)h;
            }
        }

        static uint Hash(MapLayout layout)
        {
            unchecked
            {
                uint h = 2166136261u;
                void Add(int v) { h = (h ^ (uint)v) * 16777619u; }
                for (int i = 0; i < layout.modules.Count; i++)
                {
                    var m = layout.modules[i];
                    string name = m.prefab != null ? m.prefab.name : "";
                    for (int c = 0; c < name.Length; c++) Add(name[c]);
                    Add(m.origin.x); Add(m.origin.y); Add(m.origin.z); Add(m.rotation);
                }
                for (int i = 0; i < layout.faces.Count; i++) Add((int)layout.faces[i].result);
                return h;
            }
        }
    }
}
