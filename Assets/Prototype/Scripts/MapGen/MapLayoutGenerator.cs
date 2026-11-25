using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 지형 생성기. 던전 설정과 시드로 MapLayout 을 만든다. 씬의 오브젝트는 만들지 않는 계산이다.
    /// 같은 설정과 같은 시드는 같은 지형을 만든다 (시드 기반 System.Random 만 쓴다).
    ///
    /// 순서: 입구 → 주 경로 → 곁가지 → 고리 → 닫기 → 값 계산과 검증. 검증에서 떨어지면 다음 시도용 시드로 다시 만든다.
    /// 1단계: 구역 하나, 조각은 바닥 층에 놓는다. 걷는 묶음은 조각 하나를 한 덩어리로 본다.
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
            public MapModule prefab; public int entryIndex; public int rotation;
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

        class Context
        {
            public MapLayout layout; public MapGenSettings settings; public ZoneSettings zone;
            public Vector3Int size; public System.Random rng;
            public List<ModuleShape[]> shapes; public int[] counts; public int cells; public int budgetMax;
            public readonly Dictionary<FaceKey, int> faceAt = new Dictionary<FaceKey, int>();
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
                layout = layout, settings = settings, zone = settings.zones[0],
                size = Vector3Int.Max(settings.sizeInCells, Vector3Int.one),
                rng = new System.Random(Mix(seed, attempt, 1)),
            };
            var zone = ctx.zone;

            // 조각마다 네 방향으로 돌린 모양을 미리 만든다
            ctx.shapes = new List<ModuleShape[]>();
            for (int e = 0; e < zone.modules.Count; e++)
            {
                var entry = zone.modules[e];
                if (entry == null || entry.prefab == null) { ctx.shapes.Add(null); continue; }
                var four = new ModuleShape[4];
                for (int r = 0; r < 4; r++) four[r] = BuildShape(entry.prefab, e, r);
                ctx.shapes.Add(four);
            }
            ctx.counts = new int[zone.modules.Count];

            int budgetMin = Mathf.Min(zone.cellBudget.x, zone.cellBudget.y);
            ctx.budgetMax = Mathf.Max(zone.cellBudget.x, zone.cellBudget.y);
            int budget = ctx.rng.Next(budgetMin, ctx.budgetMax + 1);
            int pathMin = Mathf.Min(zone.mainPathLength.x, zone.mainPathLength.y);
            int pathMax = Mathf.Max(zone.mainPathLength.x, zone.mainPathLength.y);
            int pathLength = ctx.rng.Next(pathMin, pathMax + 1);

            // 1. 입구: 범위의 남쪽 가운데
            var entrance = BuildShape(settings.entrance, -1, 0);
            GetSize(entrance, out var entranceSize);
            var entranceOrigin = new Vector3Int(Mathf.Max(0, (ctx.size.x - entranceSize.x) / 2), 0, 0);
            if (!Fits(ctx, entrance, entranceOrigin)) { layout.problems.Add("입구 조각이 범위에 들어가지 않는다."); return layout; }
            Place(ctx, entrance, entranceOrigin, -1);

            // 2. 주 경로: 마지막에 놓은 조각의 빈 변에서 다음 조각을 잇는다. 막히면 붙은 조각으로 되돌아간다.
            var candidates = new List<int>();
            int current = 0, backtracks = 0;
            for (int step = 0; step < pathLength && ctx.cells < budget; step++)
            {
                candidates.Clear();
                for (int i = 0; i < layout.faces.Count; i++)
                    if (layout.faces[i].module == current && IsAttachable(ctx, i)) candidates.Add(i);
                Shuffle(candidates, ctx.rng);
                int placed = -1;
                for (int i = 0; i < candidates.Count && placed < 0; i++)
                    placed = TryAttach(ctx, candidates[i]);
                if (placed >= 0) { current = placed; continue; }
                int parent = layout.modules[current].parent;
                if (parent < 0 || backtracks++ >= 8) break;
                current = parent;
                step--;
            }

            // 3. 곁가지: 예산을 채울 때까지 빈 변을 무작위로 골라 잇는다. 변마다 한 번만 시도하므로 반드시 끝난다.
            var pool = new List<int>();
            for (int i = 0; i < layout.faces.Count; i++) if (IsAttachable(ctx, i)) pool.Add(i);
            while (ctx.cells < budget && pool.Count > 0)
            {
                int k = ctx.rng.Next(pool.Count);
                int face = pool[k];
                pool[k] = pool[pool.Count - 1];
                pool.RemoveAt(pool.Count - 1);
                if (!IsAttachable(ctx, face)) continue;
                int before = layout.faces.Count;
                if (TryAttach(ctx, face) < 0) continue;
                for (int i = before; i < layout.faces.Count; i++) if (IsAttachable(ctx, i)) pool.Add(i);
            }

            // 4 ~ 5. 고리와 닫기. 먼저 여러 연결부가 마주 보는 빈칸을 메우고, 남은 변을 정한다.
            FillGaps(ctx);
            ResolveFaces(ctx, new System.Random(Mix(seed, attempt, 2)));

            // 6. 값 계산과 검증
            Measure(ctx);
            Validate(ctx, budgetMin);
            layout.hash = Hash(layout);
            return layout;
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

        static ModuleShape BuildShape(MapModule prefab, int entryIndex, int rotation)
        {
            var shape = new ModuleShape { prefab = prefab, entryIndex = entryIndex, rotation = rotation };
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
                prefab = shape.prefab, entryIndex = shape.entryIndex, zoneIndex = 0,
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
            ctx.cells += shape.cells.Count;
            if (shape.entryIndex >= 0) ctx.counts[shape.entryIndex]++;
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

        /// <summary>변 하나에 조각을 붙여 본다. 붙였으면 새 조각의 번호, 못 붙였으면 -1.</summary>
        static int TryAttach(Context ctx, int faceIndex)
        {
            var layout = ctx.layout;
            var f = layout.faces[faceIndex];
            var target = f.cell + Steps[(int)f.dir];
            var facing = Opposite(f.dir);

            // 이번에는 "연결부가 더 많이 맞는 자리"를 고를지, 처음 맞는 자리에 놓을지
            bool pickBest = ctx.rng.NextDouble() < ctx.zone.alignPreference;

            // 조각은 가중치로 정한 순서대로 본다. 들어갈 수 있는 조각을 alignCandidates 종류까지 견주어
            // 점수가 가장 높은 자리에 놓는다. 종류를 전부 견주면 변이 많이 열린 조각(트인 바닥)이 늘 이겨서
            // 조각 풀의 가중치가 무너지므로, 견주는 종류의 수를 값으로 둔다.
            int kinds = pickBest ? Mathf.Max(1, ctx.zone.alignCandidates) : 1;
            ModuleShape bestShape = null; var bestOrigin = Vector3Int.zero; int bestFace = -1; float bestScore = float.MinValue;
            int compared = 0;
            var order = BuildOrder(ctx);
            for (int o = 0; o < order.Count && compared < kinds; o++)
            {
                var four = ctx.shapes[order[o]];
                bool fitted = false;
                int firstRotation = ctx.rng.Next(4);
                for (int rr = 0; rr < 4; rr++)
                {
                    var shape = four[(firstRotation + rr) & 3];
                    if (ctx.cells + shape.cells.Count > ctx.budgetMax) break;
                    int firstFace = ctx.rng.Next(shape.faces.Count);
                    for (int gg = 0; gg < shape.faces.Count; gg++)
                    {
                        int gi = (firstFace + gg) % shape.faces.Count;
                        var g = shape.faces[gi];
                        if (g.dir != facing || !Compatible(f.kind, f.socket, g.kind, g.socket)) continue;
                        var origin = target - g.cell;
                        if (origin.y != 0) continue;   // 조각은 언제나 바닥 층에 놓는다. 위층 연결부는 위층 변이 있는 조각하고만 맞는다
                        if (!Fits(ctx, shape, origin)) continue;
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
        /// 고리를 만드는 메움. 빈칸 하나를 서로 다른 조각의 연결부(또는 개방 변) 둘 이상이 보고 있으면,
        /// 그 칸에 1칸짜리 조각을 놓아 그것들을 잇는다. 둘 이상 맞는 조각과 방향이 있을 때만 놓는다.
        /// </summary>
        static void FillGaps(Context ctx)
        {
            var zone = ctx.zone; var layout = ctx.layout;
            if (zone.gapFillChance <= 0f) return;
            var singles = new List<int>();
            for (int e = 0; e < ctx.shapes.Count; e++)
                if (ctx.shapes[e] != null && ctx.shapes[e][0].cells.Count == 1) singles.Add(e);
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
                            if (entry.maxCount > 0 && ctx.counts[e] >= entry.maxCount) continue;
                            for (int r = 0; r < 4; r++)
                            {
                                var shape = ctx.shapes[e][r];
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
                if (Compatible(sf.kind, sf.socket, g.kind, g.socket))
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
            var zone = ctx.zone;
            var order = new List<int>();
            var rest = new List<int>();
            for (int e = 0; e < zone.modules.Count; e++)
            {
                var entry = zone.modules[e];
                if (ctx.shapes[e] == null) continue;
                if (entry.maxCount > 0 && ctx.counts[e] >= entry.maxCount) continue;
                // 반드시 나와야 하는 조각은 먼저 시도한다. 다만 입구에 바로 붙지 않도록 조각이 몇 개 놓인 뒤부터다
                if (ctx.counts[e] < entry.minCount && ctx.layout.modules.Count >= RequiredAfterModules) order.Add(e);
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

        /// <summary>반드시 나와야 하는 조각을 먼저 시도하기 시작하는 시점 (그때까지 놓인 조각 수).</summary>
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
        /// 아직 정해지지 않은 변을 모두 정한다.
        /// 이미 놓인 조각끼리 마주 본 변은 개방끼리면 열고, 연결부가 끼어 있으면 확률(loopChance)로 잇는다. 이것이 고리가 된다.
        /// 빈 곳을 본 연결부는 막고, 빈 곳을 본 개방 변과 가로막이에는 벽을 세운다.
        /// </summary>
        static void ResolveFaces(Context ctx, System.Random loopRng)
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
                    // 위층에서는 벽을 세우지 않는다 (허공이거나 난간이다)
                    f.result = f.kind == EdgeKind.Wall ? FaceResult.Wall
                        : f.kind == EdgeKind.Socket ? FaceResult.Blocked
                        : f.cell.y > 0 ? FaceResult.Barrier : FaceResult.Closure;
                    continue;
                }
                var g = layout.faces[gi];
                f.other = gi; g.other = i;
                if (Compatible(f.kind, f.socket, g.kind, g.socket))
                {
                    if (f.kind == EdgeKind.Open && g.kind == EdgeKind.Open) { f.result = g.result = FaceResult.OpenLink; continue; }
                    if (loopRng.NextDouble() < ctx.zone.loopChance) { f.result = g.result = FaceResult.Connected; continue; }
                }
                f.result = Alone(f.kind);
                g.result = Alone(g.kind);
            }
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

            int pairs = 0;
            for (int i = 0; i < count; i++)
            {
                pairs += links[i].Count;
                stats.deepest = Mathf.Max(stats.deepest, layout.modules[i].depth);
            }
            stats.modules = count;
            stats.cells = ctx.cells;
            stats.links = pairs / 2;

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

        static void Validate(Context ctx, int budgetMin)
        {
            var layout = ctx.layout; var settings = ctx.settings; var stats = layout.stats;
            int unreachable = 0;
            for (int i = 0; i < layout.modules.Count; i++) if (layout.modules[i].depth < 0) unreachable++;
            if (unreachable > 0) layout.problems.Add($"입구에서 닿지 않는 조각이 {unreachable}개 있다.");
            if (stats.cells < budgetMin) layout.problems.Add($"칸 수 {stats.cells}이(가) 구역 예산의 최소값 {budgetMin}보다 적다.");
            for (int e = 0; e < ctx.zone.modules.Count; e++)
            {
                var entry = ctx.zone.modules[e];
                if (entry != null && entry.prefab != null && ctx.counts[e] < entry.minCount)
                    layout.problems.Add($"조각 '{entry.prefab.name}'이(가) {ctx.counts[e]}개뿐이다. 최소 {entry.minCount}개가 나와야 한다.");
            }
            if (stats.loops < settings.minLoops) layout.problems.Add($"고리 {stats.loops}개가 최소값 {settings.minLoops}보다 적다.");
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
