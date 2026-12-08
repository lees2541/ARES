using System;
using System.Collections.Generic;

namespace DungeonProto.TileGen.Core
{
    /// <summary>
    /// 조각 잇기 생성기의 계산 부분. 던전 흐름(FlowSpec)과 시드로 지형(DungeonLayout)을 만든다.
    /// DunGen 의 생성 순서를 참고했다: 주 경로를 먼저 놓고(막히면 되돌아간다), 가지를 붙이고(실패하면 그 가지만 포기한다),
    /// 맞닿은 문 자리를 이어 고리를 만들고, 남은 문 자리는 막힘으로 둔다.
    /// 조각 두 개는 문 자리가 서로 마주 볼 때만 붙고, 겹침은 경계 상자로 판정한다.
    /// 무작위는 전부 시드에서 나온 System.Random 하나로 뽑는다. Unity 오브젝트는 만들지 않는다.
    /// </summary>
    public static class LayoutGenerator
    {
        /// <summary>
        /// 지형을 만든다. 실패하면 시도 번호를 바꿔 처음부터 다시 만든다.
        /// 끝까지 실패하면 valid 가 false 인 마지막 결과를 돌려준다 (problems 에 이유가 있다).
        /// tiles 는 TileShape.id 가 배열의 자리와 같아야 한다.
        /// </summary>
        public static DungeonLayout Generate(FlowSpec flow, TileShape[] tiles, GeneratorOptions options)
        {
            if (options == null) options = new GeneratorOptions();
            DungeonLayout last = null;
            int attempts = Math.Max(1, options.maxAttempts);
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                var run = new Run(flow, tiles, options, attempt);
                var layout = run.Execute();
                layout.seed = options.seed;
                layout.attempts = attempt + 1;
                if (layout.valid) return layout;
                last = layout;
                if (run.hopeless) break; // 설정이 잘못된 것이라 다시 해도 같다
            }
            return last;
        }

        /// <summary>시도마다 쓰는 난수의 씨앗. 같은 시드와 같은 시도 번호면 같은 값이다.</summary>
        public static int AttemptSeed(int seed, int attempt)
        {
            unchecked { return (int)((uint)seed * 2654435761u + (uint)attempt * 40503u + 1u); }
        }

        /// <summary>조각 하나의 난수 씨앗. 소품처럼 길과 상관없는 무작위에 쓴다. 길을 뽑는 난수와 갈라 쓴다.</summary>
        public static int TileSeed(int seed, int tileIndex)
        {
            unchecked { return (int)((uint)seed * 2246822519u + (uint)(tileIndex + 1) * 3266489917u + 374761393u); }
        }

        class Slot
        {
            public int step;
            public bool isNode;
            public bool portalBefore;
            public string zone = "";
            public string label = "";
            public bool injected;
            public ArchetypeSpec archetype;       // 선이면 고른 구간 규칙, 노드면 가지용 구간 규칙 (없을 수 있다)
            public TileChoice[] choices;
        }

        struct Candidate
        {
            public TileShape shape;
            public int prevDoorway, newDoorway, rotation;
            public Vec3 origin;
        }

        class Run
        {
            readonly FlowSpec flow;
            readonly TileShape[] shapes;
            readonly GeneratorOptions opt;
            readonly Random rng;
            readonly DungeonLayout layout = new DungeonLayout();
            readonly List<PlacedTile> placed;
            readonly HashSet<int> usedOnce = new HashSet<int>();
            readonly List<Slot> slots = new List<Slot>();
            readonly List<bool> removed = new List<bool>();
            readonly List<bool> keepAsDeadEnd = new List<bool>();
            int[] mainTiles;
            int trials;
            int islands = 1;
            int deepestSlot;
            bool aborted;
            public bool hopeless;

            public Run(FlowSpec flow, TileShape[] shapes, GeneratorOptions opt, int attempt)
            {
                this.flow = flow;
                this.shapes = shapes;
                this.opt = opt;
                rng = new Random(AttemptSeed(opt.seed, attempt));
                placed = layout.tiles;
            }

            public DungeonLayout Execute()
            {
                if (!Plan()) return layout;

                mainTiles = new int[slots.Count];
                if (!PlaceMain(0))
                {
                    layout.problems.Add(aborted
                        ? $"조각을 대 보는 횟수의 상한({opt.maxTrialsPerAttempt})을 넘었다. 주 경로의 {deepestSlot + 1}번째 칸까지 갔다."
                        : $"주 경로를 끝까지 놓지 못했다. {slots.Count}칸 가운데 {deepestSlot + 1}번째 칸({Describe(slots[Math.Min(deepestSlot, slots.Count - 1)])})에서 막혔다.");
                    layout.stats.trials = trials;
                    return layout;
                }

                if (!PlaceInjectedBranches())
                {
                    layout.stats.trials = trials;
                    return layout;
                }

                PlaceBranches();
                ConnectLoops();
                for (int i = 0; i < placed.Count; i++) removed.Add(false);
                if (flow.trimCorridorEnds) Trim();
                Finish();
                layout.valid = true;
                return layout;
            }

            /// <summary>노드와 끼워 넣은 조각만 이름을 갖는다. 구간을 채운 조각은 이름이 없다.</summary>
            static string LabelOf(Slot s) => s.isNode || s.injected ? s.label : "";

            static string Describe(Slot s)
            {
                string kind = s.isNode ? "노드" : "구간";
                string name = !string.IsNullOrEmpty(s.label) ? s.label : (s.archetype != null ? s.archetype.name : "");
                return $"{kind} {name}".Trim();
            }

            bool Fail(string message)
            {
                hopeless = true;
                layout.problems.Add(message);
                return false;
            }

            // ------------------------------------------------------------------ 계획

            /// <summary>던전 흐름을 주 경로의 칸 목록으로 편다. 노드는 한 칸, 선은 상대 길이만큼 칸을 나눠 갖는다.</summary>
            bool Plan()
            {
                var steps = flow.steps;
                if (steps == null || steps.Length == 0) return Fail("던전 흐름에 단계가 없다.");
                if (!steps[0].isNode) return Fail("던전 흐름은 노드(시작 조각)로 시작해야 한다.");
                if (!steps[steps.Length - 1].isNode) return Fail("던전 흐름은 노드(목표 조각)로 끝나야 한다.");
                for (int i = 0; i < shapes.Length; i++)
                    if (shapes[i] == null || shapes[i].id != i) return Fail($"조각 목록의 {i}번 자리가 비었거나 id 가 자리와 다르다.");

                int nodeCount = 0;
                var lines = new List<int>();
                float totalLength = 0f;
                for (int i = 0; i < steps.Length; i++)
                {
                    var s = steps[i];
                    if (s.isNode)
                    {
                        if (s.nodeTiles == null || s.nodeTiles.Length == 0) return Fail($"노드 '{s.label}'에 조각이 없다.");
                        nodeCount++;
                    }
                    else
                    {
                        if (s.archetypes == null || s.archetypes.Length == 0) return Fail($"{i + 1}번째 단계(선)에 구간 규칙이 없다.");
                        foreach (var a in s.archetypes)
                            if (a == null || a.tiles == null || a.tiles.Length == 0) return Fail($"구간 규칙 '{a?.name}'에 조각이 없다.");
                        if (s.lineLength <= 0f) continue;
                        lines.Add(i);
                        totalLength += s.lineLength;
                    }
                }

                int lo = Math.Min(flow.lengthMin, flow.lengthMax);
                int hi = Math.Max(flow.lengthMin, flow.lengthMax);
                int target = (int)Math.Round(rng.Next(lo, hi + 1) * Math.Max(0.01f, opt.lengthMultiplier));
                int lineTiles = Math.Max(lines.Count, target - nodeCount);

                // 선마다 한 칸씩 주고, 남은 칸을 상대 길이대로 나눈다 (나머지는 소수점이 큰 선부터)
                var perLine = new int[steps.Length];
                int spare = lineTiles - lines.Count;
                int given = 0;
                var fractions = new List<KeyValuePair<int, float>>();
                foreach (int li in lines)
                {
                    float exact = spare * steps[li].lineLength / totalLength;
                    int whole = (int)Math.Floor(exact);
                    perLine[li] = 1 + whole;
                    given += whole;
                    fractions.Add(new KeyValuePair<int, float>(li, exact - whole));
                }
                fractions.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : a.Key.CompareTo(b.Key));
                for (int k = 0; given < spare && fractions.Count > 0; k = (k + 1) % fractions.Count, given++)
                    perLine[fractions[k].Key]++;

                for (int i = 0; i < steps.Length; i++)
                {
                    var s = steps[i];
                    if (s.isNode)
                    {
                        slots.Add(new Slot
                        {
                            step = i, isNode = true, portalBefore = s.portalBefore && slots.Count > 0,
                            zone = s.zone ?? "", label = s.label ?? "",
                            archetype = s.nodeBranchArchetype, choices = s.nodeTiles,
                        });
                    }
                    else if (perLine[i] > 0)
                    {
                        var archetype = s.archetypes[rng.Next(s.archetypes.Length)];
                        string zone = !string.IsNullOrEmpty(s.zone) ? s.zone : (archetype.zone ?? "");
                        for (int n = 0; n < perLine[i]; n++)
                            slots.Add(new Slot { step = i, zone = zone, label = s.label ?? "", archetype = archetype, choices = archetype.tiles });
                    }
                }

                // 주 경로에 끼워 넣는 특별 조각은 깊이 범위 안의 칸 하나를 차지한다
                if (flow.injected != null)
                {
                    foreach (var inj in flow.injected)
                    {
                        if (inj == null || !inj.onMainPath) continue;
                        if (inj.tiles == null || inj.tiles.Length == 0) return Fail($"끼워 넣을 조각 '{inj.label}'에 조각이 없다.");
                        var free = new List<int>();
                        for (int i = 0; i < slots.Count; i++)
                        {
                            float depth = SlotDepth(i);
                            if (!slots[i].isNode && !slots[i].injected && depth >= inj.depthMin && depth <= inj.depthMax) free.Add(i);
                        }
                        if (free.Count == 0)
                        {
                            if (!inj.required) continue;
                            layout.problems.Add($"끼워 넣을 조각 '{inj.label}'이 들어갈 주 경로 칸이 없다 (깊이 {inj.depthMin:0.##} ~ {inj.depthMax:0.##}).");
                            return false;
                        }
                        var slot = slots[free[rng.Next(free.Count)]];
                        slot.injected = true;
                        slot.choices = inj.tiles;
                        slot.label = inj.label ?? "";
                        if (!string.IsNullOrEmpty(inj.zone)) slot.zone = inj.zone;
                    }
                }
                return true;
            }

            float SlotDepth(int i) => slots.Count <= 1 ? 0f : i / (float)(slots.Count - 1);

            // ------------------------------------------------------------------ 주 경로

            /// <summary>주 경로의 i번째 칸을 놓고 다음 칸으로 간다. 다음 칸이 막히면 이 칸을 다른 후보로 바꿔 본다.</summary>
            bool PlaceMain(int i)
            {
                if (i == slots.Count) return true;
                if (i > deepestSlot) deepestSlot = i;
                var slot = slots[i];
                float depth = SlotDepth(i);
                bool needExit = i < slots.Count - 1 && !slots[i + 1].portalBefore;
                var order = Order(slot.choices, true, depth);

                if (i == 0 || slot.portalBefore)
                {
                    // 시작 조각, 또는 포탈 너머의 첫 조각: 앞 조각에 붙이지 않고 떨어진 자리에 놓는다
                    int island = i == 0 ? 0 : islands;
                    var origin = new Vec3(island * opt.islandSpacing, 0f, 0f);
                    foreach (var choice in order)
                    {
                        var shape = shapes[choice.tile];
                        if (!RepeatOk(shape, null)) continue;
                        if (needExit && !HasExit(shape, -1)) continue;
                        int rot = shape.allowRotation ? rng.Next(4) : 0;
                        if (++trials > opt.maxTrialsPerAttempt) { aborted = true; return false; }
                        if (Overlaps(shape, origin, rot, -1)) continue;

                        int idx = Place(shape, origin, rot, -1, -1, -1, slot.zone, true, i, 0, depth, island, LabelOf(slot), slot.injected);
                        mainTiles[i] = idx;
                        if (i > 0)
                        {
                            islands++;
                            layout.portals.Add(new PortalLink { fromTile = mainTiles[i - 1], toTile = idx });
                        }
                        if (PlaceMain(i + 1)) return true;
                        if (i > 0)
                        {
                            islands--;
                            layout.portals.RemoveAt(layout.portals.Count - 1);
                        }
                        Unplace(idx);
                        if (aborted) return false;
                    }
                    return false;
                }

                int prevIdx = mainTiles[i - 1];
                var prevSlot = slots[i - 1];
                float straighten = prevSlot.archetype != null && !prevSlot.isNode ? prevSlot.archetype.straighten : 0f;
                var doors = ExitDoors(placed[prevIdx], true, straighten);
                foreach (var c in Candidates(prevIdx, doors, order, needExit))
                {
                    int idx = Place(c.shape, c.origin, c.rotation, prevIdx, c.prevDoorway, c.newDoorway,
                        slot.zone, true, i, 0, depth, placed[prevIdx].island, LabelOf(slot), slot.injected);
                    mainTiles[i] = idx;
                    if (PlaceMain(i + 1)) return true;
                    Unplace(idx);
                    if (aborted) return false;
                }
                return false;
            }

            // ------------------------------------------------------------------ 가지

            /// <summary>가지로 끼워 넣는 특별 조각을 먼저 놓는다. 보통 가지보다 먼저 해야 자리가 남아 있다.</summary>
            bool PlaceInjectedBranches()
            {
                if (flow.injected == null) return true;
                foreach (var inj in flow.injected)
                {
                    if (inj == null || inj.onMainPath) continue;
                    if (inj.tiles == null || inj.tiles.Length == 0) return Fail($"끼워 넣을 조각 '{inj.label}'에 조각이 없다.");

                    var hosts = new List<int>();
                    for (int i = 0; i < slots.Count; i++)
                    {
                        float depth = SlotDepth(i);
                        if (depth >= inj.depthMin && depth <= inj.depthMax) hosts.Add(i);
                    }
                    Shuffle(hosts);

                    bool done = false;
                    foreach (int si in hosts)
                    {
                        int hostIdx = mainTiles[si];
                        var host = placed[hostIdx];
                        var order = Order(inj.tiles, false, SlotDepth(si));
                        var doors = ExitDoors(host, false, 0f);
                        foreach (var c in Candidates(hostIdx, doors, order, false))
                        {
                            string zone = !string.IsNullOrEmpty(inj.zone) ? inj.zone : host.zone;
                            Place(c.shape, c.origin, c.rotation, hostIdx, c.prevDoorway, c.newDoorway,
                                zone, false, host.pathIndex, 1, host.depth, host.island, inj.label ?? "", true);
                            done = true;
                            break;
                        }
                        if (done || aborted) break;
                    }

                    if (!done && inj.required)
                    {
                        layout.problems.Add($"끼워 넣을 조각 '{inj.label}'을 놓을 자리가 없다 (깊이 {inj.depthMin:0.##} ~ {inj.depthMax:0.##}).");
                        return false;
                    }
                }
                return true;
            }

            void PlaceBranches()
            {
                for (int i = 0; i < slots.Count; i++)
                {
                    var arch = slots[i].archetype;
                    if (arch == null) continue;
                    int count = NextInRange(arch.branchCountMin, arch.branchCountMax);
                    for (int c = 0; c < count && !aborted; c++)
                        GrowBranch(mainTiles[i], arch, NextInRange(arch.branchDepthMin, arch.branchDepthMax), 0);
                }
            }

            /// <summary>root 에서 조각을 length 개까지 한 줄로 잇는다. 자리가 없으면 거기서 끝낸다.</summary>
            void GrowBranch(int rootIdx, ArchetypeSpec arch, int length, int level)
            {
                if (length < 1) return;
                var chain = new List<int>();
                int cur = rootIdx;
                for (int d = 1; d <= length && !aborted; d++)
                {
                    bool last = d == length;
                    var from = placed[cur];
                    var doors = ExitDoors(from, false, cur == rootIdx ? 0f : arch.straighten);
                    if (doors.Count == 0) break;

                    float t = length <= 1 ? 1f : (d - 1) / (float)(length - 1);
                    bool useCap = last && arch.branchCapTiles != null && arch.branchCapTiles.Length > 0;
                    var order = Order(useCap ? arch.branchCapTiles : arch.tiles, false, t);

                    int newIdx = -1;
                    // 가지의 중간에는 더 이어 갈 수 있는 조각을 먼저 찾는다. 없으면 막다른 조각으로 끝낸다
                    foreach (var c in Candidates(cur, doors, order, !last))
                    {
                        newIdx = PlaceBranchTile(c, cur, arch);
                        break;
                    }
                    if (newIdx < 0 && !last && !aborted)
                    {
                        foreach (var c in Candidates(cur, doors, order, false))
                        {
                            newIdx = PlaceBranchTile(c, cur, arch);
                            break;
                        }
                    }
                    if (newIdx < 0) break;
                    chain.Add(newIdx);
                    cur = newIdx;
                    if (!HasExit(shapes[placed[newIdx].tile], FirstLinkedDoorway(placed[newIdx]))) break;
                }

                if (level < 2 && arch.subBranchChance > 0f)
                {
                    foreach (int idx in chain)
                    {
                        if (aborted) break;
                        if (rng.NextDouble() < arch.subBranchChance)
                            GrowBranch(idx, arch, Math.Max(1, NextInRange(arch.branchDepthMin, arch.branchDepthMax) - 1), level + 1);
                    }
                }
            }

            int PlaceBranchTile(Candidate c, int fromIdx, ArchetypeSpec arch)
            {
                var from = placed[fromIdx];
                string zone = !string.IsNullOrEmpty(arch.zone) ? arch.zone : from.zone;
                int idx = Place(c.shape, c.origin, c.rotation, fromIdx, c.prevDoorway, c.newDoorway,
                    zone, false, from.pathIndex, from.branchDepth + 1, from.depth, from.island, "", false);
                keepAsDeadEnd[idx] = arch.keepDeadEnds;
                return idx;
            }

            static int FirstLinkedDoorway(PlacedTile p)
            {
                for (int i = 0; i < p.linkTile.Length; i++)
                    if (p.linkTile[i] >= 0) return i;
                return -1;
            }

            // ------------------------------------------------------------------ 후보 찾기

            /// <summary>
            /// prev 조각의 문 자리(prevDoors)에 붙일 수 있는 (조각, 문 자리, 회전)을 차례로 내놓는다.
            /// 새 조각을 돌려 한쪽 문 자리를 prev 의 문 자리에 맞대 보고, 이미 놓인 조각과 겹치지 않으면 후보다.
            /// needExit 이면 들어온 문 자리 말고 나갈 문 자리가 하나 더 있는 조각만 내놓는다.
            /// </summary>
            IEnumerable<Candidate> Candidates(int prevIdx, List<int> prevDoors, List<TileChoice> order, bool needExit)
            {
                var prev = placed[prevIdx];
                var prevShape = shapes[prev.tile];
                foreach (var choice in order)
                {
                    var shape = shapes[choice.tile];
                    if (!RepeatOk(shape, prevShape)) continue;
                    if (!flow.KindsAllowed(prevShape.kind, shape.kind)) continue;
                    var entrances = EntranceDoors(shape);
                    foreach (int pd in prevDoors)
                    {
                        if (prev.linkTile[pd] >= 0) continue;
                        var a = prevShape.doorways[pd];
                        int aDir = (a.direction + prev.rotation) & 3;
                        Vec3 aPos = prev.position + a.localPosition.Rotated(prev.rotation);
                        foreach (int nd in entrances)
                        {
                            var b = shape.doorways[nd];
                            if (!flow.SocketsMatch(a.socket, b.socket)) continue;
                            // 새 조각의 문 자리가 prev 의 문 자리와 마주 보게 돌린다
                            int rot = (aDir + 2 - b.direction + 4) & 3;
                            if (!shape.allowRotation && rot != 0) continue;
                            if (needExit && !HasExit(shape, nd)) continue;
                            Vec3 origin = aPos - b.localPosition.Rotated(rot);
                            if (++trials > opt.maxTrialsPerAttempt) { aborted = true; yield break; }
                            if (Overlaps(shape, origin, rot, prevIdx)) continue;
                            yield return new Candidate { shape = shape, prevDoorway = pd, newDoorway = nd, rotation = rot, origin = origin };
                            // 놓았다가 거둔 뒤에 다시 불리면 다음 후보로 간다
                        }
                    }
                }
            }

            /// <summary>가중치대로 섞은 조각의 차례. 가중치가 0 인 조각은 빠진다.</summary>
            List<TileChoice> Order(TileChoice[] choices, bool mainPath, float depth)
            {
                var keyed = new List<KeyValuePair<double, int>>();
                for (int i = 0; i < choices.Length; i++)
                {
                    var c = choices[i];
                    if (c == null || c.tile < 0 || c.tile >= shapes.Length) continue;
                    float w = (mainPath ? c.mainWeight : c.branchWeight) * c.ScaleAt(depth);
                    if (w <= 0f) continue;
                    double key = -Math.Log(1.0 - rng.NextDouble()) / w;
                    keyed.Add(new KeyValuePair<double, int>(key, i));
                }
                keyed.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Value.CompareTo(b.Value));
                var result = new List<TileChoice>(keyed.Count);
                foreach (var k in keyed) result.Add(choices[k.Value]);
                return result;
            }

            /// <summary>
            /// 조각에서 나갈 때 쓸 수 있는 빈 문 자리. 주 경로는 "나가는 문 자리"가 지정돼 있으면 그것만 쓴다.
            /// straighten 의 확률로, 들어온 방향 그대로 나가는 문 자리를 맨 앞에 둔다.
            /// </summary>
            List<int> ExitDoors(PlacedTile p, bool mainPath, float straighten)
            {
                var shape = shapes[p.tile];
                bool onlyExits = mainPath && shape.HasRole(DoorwayRole.ExitOnly);
                var doors = new List<int>();
                for (int i = 0; i < shape.doorways.Length; i++)
                {
                    if (p.linkTile[i] >= 0) continue;
                    var role = shape.doorways[i].role;
                    if (role == DoorwayRole.EntranceOnly) continue;
                    if (onlyExits && role != DoorwayRole.ExitOnly) continue;
                    if (!mainPath && role == DoorwayRole.ExitOnly) continue; // 나가는 문 자리는 주 경로의 것이다
                    doors.Add(i);
                }
                Shuffle(doors);

                if (straighten > 0f && p.parent >= 0 && rng.NextDouble() < straighten)
                {
                    int entered = -1;
                    for (int i = 0; i < p.linkTile.Length; i++)
                        if (p.linkTile[i] == p.parent && p.linkKind[i] == DoorwayLink.Path) { entered = i; break; }
                    if (entered >= 0)
                    {
                        int travel = (shape.doorways[entered].direction + p.rotation + 2) & 3;
                        for (int k = 0; k < doors.Count; k++)
                        {
                            if (((shape.doorways[doors[k]].direction + p.rotation) & 3) != travel) continue;
                            int d = doors[k];
                            doors.RemoveAt(k);
                            doors.Insert(0, d);
                            break;
                        }
                    }
                }
                return doors;
            }

            /// <summary>조각으로 들어올 때 쓸 수 있는 문 자리. "들어오는 문 자리"가 지정돼 있으면 그것만 쓴다.</summary>
            List<int> EntranceDoors(TileShape shape)
            {
                bool onlyEntrances = shape.HasRole(DoorwayRole.EntranceOnly);
                var doors = new List<int>();
                for (int i = 0; i < shape.doorways.Length; i++)
                {
                    var role = shape.doorways[i].role;
                    if (role == DoorwayRole.ExitOnly) continue;
                    if (onlyEntrances && role != DoorwayRole.EntranceOnly) continue;
                    doors.Add(i);
                }
                Shuffle(doors);
                return doors;
            }

            /// <summary>entered 로 들어왔을 때 나갈 문 자리가 남아 있는지. "나가는 문 자리"가 지정된 조각은 그것이 남아 있어야 한다.</summary>
            static bool HasExit(TileShape shape, int entered)
            {
                bool onlyExits = shape.HasRole(DoorwayRole.ExitOnly);
                for (int i = 0; i < shape.doorways.Length; i++)
                {
                    if (i == entered) continue;
                    var role = shape.doorways[i].role;
                    if (role == DoorwayRole.EntranceOnly) continue;
                    if (onlyExits && role != DoorwayRole.ExitOnly) continue;
                    return true;
                }
                return false;
            }

            bool RepeatOk(TileShape shape, TileShape prevShape)
            {
                if (shape.repeat == TileRepeat.OncePerDungeon && usedOnce.Contains(shape.id)) return false;
                if (shape.repeat == TileRepeat.NoImmediateRepeat && prevShape != null && prevShape.id == shape.id) return false;
                return true;
            }

            static void WorldBounds(TileShape shape, Vec3 origin, int rot, out Vec3 min, out Vec3 max)
            {
                Vec3 a = origin + shape.boundsMin.Rotated(rot);
                Vec3 b = origin + shape.boundsMax.Rotated(rot);
                min = new Vec3(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));
                max = new Vec3(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));
            }

            /// <summary>경계 상자가 이미 놓인 조각과 겹치는지. 붙이는 상대(parentIdx)와는 맞닿아도 된다.</summary>
            bool Overlaps(TileShape shape, Vec3 origin, int rot, int parentIdx)
            {
                WorldBounds(shape, origin, rot, out var min, out var max);
                float tol = opt.overlapTolerance;
                for (int i = 0; i < placed.Count; i++)
                {
                    var q = placed[i];
                    float shrink = i == parentIdx ? tol : tol - opt.padding;
                    if (min.x + shrink >= q.worldMax.x || max.x - shrink <= q.worldMin.x) continue;
                    if (min.z + shrink >= q.worldMax.z || max.z - shrink <= q.worldMin.z) continue;
                    if (!opt.disallowOverhangs && (min.y + shrink >= q.worldMax.y || max.y - shrink <= q.worldMin.y)) continue;
                    return true;
                }
                return false;
            }

            // ------------------------------------------------------------------ 놓기와 거두기

            int Place(TileShape shape, Vec3 origin, int rot, int parentIdx, int parentDoorway, int ownDoorway,
                string zone, bool onMainPath, int pathIndex, int branchDepth, float depth, int island, string label, bool injected)
            {
                WorldBounds(shape, origin, rot, out var min, out var max);
                int n = shape.doorways.Length;
                var p = new PlacedTile
                {
                    index = placed.Count,
                    tile = shape.id,
                    position = origin,
                    rotation = rot,
                    zone = !string.IsNullOrEmpty(shape.zone) ? shape.zone : (zone ?? ""),
                    onMainPath = onMainPath,
                    pathIndex = pathIndex,
                    branchDepth = branchDepth,
                    depth = depth,
                    parent = parentIdx,
                    island = island,
                    label = label ?? "",
                    injected = injected,
                    worldMin = min,
                    worldMax = max,
                    linkTile = new int[n],
                    linkDoorway = new int[n],
                    linkKind = new DoorwayLink[n],
                };
                for (int i = 0; i < n; i++) { p.linkTile[i] = -1; p.linkDoorway[i] = -1; }
                placed.Add(p);
                keepAsDeadEnd.Add(false);
                if (parentIdx >= 0) Link(parentIdx, parentDoorway, p.index, ownDoorway, DoorwayLink.Path);
                if (shape.repeat == TileRepeat.OncePerDungeon) usedOnce.Add(shape.id);
                return p.index;
            }

            /// <summary>마지막에 놓은 조각을 거둔다 (되돌아가기).</summary>
            void Unplace(int idx)
            {
                var p = placed[idx];
                for (int i = 0; i < p.linkTile.Length; i++)
                    if (p.linkTile[i] >= 0) Unlink(idx, i);
                usedOnce.Remove(p.tile);
                placed.RemoveAt(idx);
                keepAsDeadEnd.RemoveAt(idx);
            }

            void Link(int tileA, int doorA, int tileB, int doorB, DoorwayLink kind)
            {
                var a = placed[tileA];
                var b = placed[tileB];
                a.linkTile[doorA] = tileB; a.linkDoorway[doorA] = doorB; a.linkKind[doorA] = kind;
                b.linkTile[doorB] = tileA; b.linkDoorway[doorB] = doorA; b.linkKind[doorB] = kind;
            }

            void Unlink(int tile, int door)
            {
                var a = placed[tile];
                int otherTile = a.linkTile[door];
                int otherDoor = a.linkDoorway[door];
                a.linkTile[door] = -1; a.linkDoorway[door] = -1; a.linkKind[door] = DoorwayLink.None;
                if (otherTile < 0 || otherTile >= placed.Count) return;
                var b = placed[otherTile];
                b.linkTile[otherDoor] = -1; b.linkDoorway[otherDoor] = -1; b.linkKind[otherDoor] = DoorwayLink.None;
            }

            // ------------------------------------------------------------------ 고리, 다듬기, 마무리

            /// <summary>서로 다른 조각의 빈 문 자리가 같은 자리에서 마주 보고 있으면 정해 둔 확률로 잇는다.</summary>
            void ConnectLoops()
            {
                if (flow.connectionChance <= 0f) return;
                var buckets = new Dictionary<long, List<KeyValuePair<int, int>>>();
                var keys = new List<long>();
                foreach (var p in placed)
                {
                    var shape = shapes[p.tile];
                    for (int d = 0; d < shape.doorways.Length; d++)
                    {
                        if (p.linkTile[d] >= 0 || shape.doorways[d].role != DoorwayRole.Any) continue;
                        Vec3 w = p.position + shape.doorways[d].localPosition.Rotated(p.rotation);
                        long key = Quantize(w.x) * 73856093L ^ Quantize(w.y) * 19349663L ^ Quantize(w.z) * 83492791L;
                        if (!buckets.TryGetValue(key, out var list))
                        {
                            list = new List<KeyValuePair<int, int>>();
                            buckets[key] = list;
                            keys.Add(key);
                        }
                        list.Add(new KeyValuePair<int, int>(p.index, d));
                    }
                }

                foreach (long key in keys)
                {
                    var list = buckets[key];
                    for (int i = 0; i < list.Count; i++)
                    {
                        for (int j = i + 1; j < list.Count; j++)
                        {
                            var a = placed[list[i].Key];
                            var b = placed[list[j].Key];
                            int da = list[i].Value, db = list[j].Value;
                            if (a.index == b.index || a.linkTile[da] >= 0 || b.linkTile[db] >= 0) continue;
                            var sa = shapes[a.tile];
                            var sb = shapes[b.tile];
                            Vec3 wa = a.position + sa.doorways[da].localPosition.Rotated(a.rotation);
                            Vec3 wb = b.position + sb.doorways[db].localPosition.Rotated(b.rotation);
                            if (Math.Abs(wa.x - wb.x) > 0.1f || Math.Abs(wa.y - wb.y) > 0.1f || Math.Abs(wa.z - wb.z) > 0.1f) continue;
                            int dirA = (sa.doorways[da].direction + a.rotation) & 3;
                            int dirB = (sb.doorways[db].direction + b.rotation) & 3;
                            if (((dirA + 2) & 3) != dirB) continue;
                            if (!flow.SocketsMatch(sa.doorways[da].socket, sb.doorways[db].socket)) continue;
                            if (!flow.KindsAllowed(sa.kind, sb.kind)) continue;
                            if (a.zone != b.zone && !(flow.IsOpenZone(a.zone) && flow.IsOpenZone(b.zone))) continue;
                            if (rng.NextDouble() >= flow.connectionChance) continue;
                            Link(a.index, da, b.index, db, DoorwayLink.Loop);
                        }
                    }
                }
            }

            static long Quantize(float v) => (long)Math.Round(v * 10f);

            /// <summary>가지 끝에 남은 통로 조각을 잘라 낸다. 통로로 끝나는 막다른 길을 없앤다.</summary>
            void Trim()
            {
                bool changed = true;
                while (changed)
                {
                    changed = false;
                    for (int i = placed.Count - 1; i >= 0; i--)
                    {
                        var p = placed[i];
                        if (removed[i] || p.onMainPath || p.injected || keepAsDeadEnd[i]) continue;
                        if (shapes[p.tile].kind != TileKind.Corridor) continue;
                        if (p.ConnectionCount > 1) continue;
                        for (int d = 0; d < p.linkTile.Length; d++)
                            if (p.linkTile[d] >= 0) Unlink(i, d);
                        removed[i] = true;
                        layout.stats.trimmedTiles++;
                        changed = true;
                    }
                }
            }

            void Finish()
            {
                // 잘라 낸 조각을 빼고 번호를 다시 매긴다
                var remap = new int[placed.Count];
                var kept = new List<PlacedTile>();
                for (int i = 0; i < placed.Count; i++)
                {
                    if (removed[i]) { remap[i] = -1; continue; }
                    remap[i] = kept.Count;
                    kept.Add(placed[i]);
                }
                foreach (var p in kept)
                {
                    p.index = remap[p.index];
                    p.parent = p.parent >= 0 ? remap[p.parent] : -1;
                    for (int d = 0; d < p.linkTile.Length; d++)
                        if (p.linkTile[d] >= 0) p.linkTile[d] = remap[p.linkTile[d]];
                }
                for (int i = 0; i < layout.portals.Count; i++)
                {
                    var portal = layout.portals[i];
                    layout.portals[i] = new PortalLink { fromTile = remap[portal.fromTile], toTile = remap[portal.toTile] };
                }
                placed.Clear();
                placed.AddRange(kept);

                var stats = layout.stats;
                stats.tileCount = placed.Count;
                stats.mainPathLength = slots.Count;
                stats.islands = islands;
                stats.trials = trials;
                int first = remap[mainTiles[0]];
                int goal = remap[mainTiles[slots.Count - 1]];
                foreach (var p in placed)
                {
                    if (!p.onMainPath) stats.branchTiles++;
                    stats.tilesPerZone.TryGetValue(p.zone, out int n);
                    stats.tilesPerZone[p.zone] = n + 1;
                    int links = 0;
                    for (int d = 0; d < p.linkTile.Length; d++)
                    {
                        if (p.linkTile[d] < 0) { stats.blockedDoorways++; continue; }
                        links++;
                        int other = p.linkTile[d];
                        if (other < p.index || (other == p.index && p.linkDoorway[d] < d)) continue;
                        bool cross = placed[other].zone != p.zone;
                        layout.connections.Add(new LayoutConnection
                        {
                            tileA = p.index, doorwayA = d, tileB = other, doorwayB = p.linkDoorway[d],
                            kind = p.linkKind[d], crossZone = cross,
                        });
                        if (cross) stats.crossZoneConnections++;
                    }
                    if (links <= 1 && p.index != first && p.index != goal) stats.deadEnds++;
                }
                stats.connections = layout.connections.Count;
                stats.loops = stats.connections - (stats.tileCount - stats.islands);
            }

            // ------------------------------------------------------------------ 난수 도우미

            int NextInRange(int min, int max)
            {
                int lo = Math.Min(min, max), hi = Math.Max(min, max);
                return rng.Next(lo, hi + 1);
            }

            void Shuffle(List<int> list)
            {
                for (int i = list.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    int t = list[i]; list[i] = list[j]; list[j] = t;
                }
            }
        }
    }
}
