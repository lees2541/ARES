using System;
using System.Collections.Generic;

namespace DungeonProto.DungeonGen.Layout
{
    /// <summary>
    /// 시드 여러 개로 배치를 계산해 모은 통계. 조각과 설정을 고친 뒤 "어쩌다 한 번"이 아니라 대체로 어떻게 나오는지 볼 때 쓴다.
    /// 관리 창의 "미리보기" 탭이 이것을 부른다. Unity 타입을 쓰지 않으므로 씬 없이 돌릴 수 있다.
    /// </summary>
    public sealed class LayoutSurvey
    {
        /// <summary>계산한 시드의 수와 첫 시드. 시드는 firstSeed 부터 1씩 올라간다.</summary>
        public int seedCount, firstSeed;
        /// <summary>규칙을 모두 지킨 배치가 나온 시드의 수.</summary>
        public int okCount;
        /// <summary>조각이 하나도 놓이지 않은 시드의 수 (시작 조각이 없는 던전 등).</summary>
        public int emptyCount;

        public int tilesMin, tilesMax, loopsMin, loopsMax;
        public double tilesAvg, loopsAvg, bridgesAvg;
        /// <summary>맵이 차지하는 칸의 범위 (가로, 세로)의 평균과 가장 큰 값.</summary>
        public double widthAvg, depthAvg;
        public int widthMax, depthMax;

        /// <summary>조각 번호(<see cref="TileSpec.id"/>)마다: 이 조각이 한 번이라도 놓인 시드의 수.</summary>
        public int[] tileSeeds = new int[0];
        /// <summary>조각 번호마다: 놓인 횟수의 합.</summary>
        public int[] tilePlacements = new int[0];
        /// <summary>구역 번호(<see cref="ZoneSpec.id"/>)마다: 이 구역의 조각이 하나라도 놓인 시드의 수.</summary>
        public int[] zoneSeeds = new int[0];
        /// <summary>구역 번호마다: 놓인 조각 수의 합.</summary>
        public int[] zonePlacements = new int[0];
        /// <summary>구역 번호마다: 그 구역이 나온 시드에서 놓인 조각 수의 가장 적은 값과 가장 많은 값. 한 번도 안 나왔으면 둘 다 0.</summary>
        public int[] zoneTilesMin = new int[0], zoneTilesMax = new int[0];
        /// <summary>다른 구역과 위아래로 겹친 칸이 하나라도 있는 시드의 수.</summary>
        public int stackedSeeds;
        /// <summary>조각이 차지한 층의 가장 낮은 값과 가장 높은 값 (모든 시드에 걸쳐).</summary>
        public int levelMin, levelMax;

        /// <summary>규칙을 지키지 못한 시드 (앞에서부터 몇 개만).</summary>
        public readonly List<int> failedSeeds = new List<int>();
        /// <summary>
        /// 나온 문제와 그 문제가 나온 시드의 수. 많이 나온 순서.
        /// 조각 번호나 칸 좌표만 다른 문제는 하나로 묶고, 글은 처음 나온 것을 보기로 남긴다.
        /// </summary>
        public readonly List<KeyValuePair<string, int>> problems = new List<KeyValuePair<string, int>>();

        /// <summary>도중에 멈췄는지 (progress 가 false 를 돌려줌). 멈췄으면 seedCount 는 실제로 계산한 수다.</summary>
        public bool cancelled;

        const int MaxFailedSeeds = 12;

        /// <summary>
        /// firstSeed 부터 count 개의 시드로 배치를 계산해 통계를 낸다.
        /// progress 는 시드 하나를 끝낼 때마다 (끝낸 수, 전체 수)로 불리고, false 를 돌려주면 거기서 멈춘다.
        /// </summary>
        public static LayoutSurvey Run(DungeonSpec spec, int firstSeed, int count, Func<int, int, bool> progress = null)
        {
            int tileIds = 0;
            for (int z = 0; z < spec.zones.Count; z++)
                for (int t = 0; t < spec.zones[z].tiles.Count; t++)
                    tileIds = Math.Max(tileIds, spec.zones[z].tiles[t].id + 1);
            int zoneIds = 0;
            for (int z = 0; z < spec.zones.Count; z++) zoneIds = Math.Max(zoneIds, spec.zones[z].id + 1);

            var survey = new LayoutSurvey
            {
                firstSeed = firstSeed,
                tileSeeds = new int[tileIds], tilePlacements = new int[tileIds],
                zoneSeeds = new int[zoneIds], zonePlacements = new int[zoneIds],
                zoneTilesMin = new int[zoneIds], zoneTilesMax = new int[zoneIds],
                tilesMin = int.MaxValue, loopsMin = int.MaxValue,
            };
            var problemCounts = new Dictionary<string, int>();
            var problemExamples = new Dictionary<string, string>();
            var seenTile = new bool[tileIds];
            var seenZone = new bool[zoneIds];
            var zoneNow = new int[zoneIds];
            long tiles = 0, loops = 0, bridges = 0, width = 0, depth = 0;
            int placed = 0; // 조각이 놓인 시드의 수 (평균의 분모)

            count = Math.Max(1, count);
            for (int i = 0; i < count; i++)
            {
                int seed = unchecked(firstSeed + i);
                LayoutResult result = LayoutGenerator.Generate(spec, seed);
                survey.seedCount++;

                if (result.Ok) survey.okCount++;
                else
                {
                    if (survey.failedSeeds.Count < MaxFailedSeeds) survey.failedSeeds.Add(seed);
                    // 같은 문제가 한 배치에 여러 번 나와도 시드 하나로 센다
                    var once = new HashSet<string>();
                    for (int p = 0; p < result.problems.Count; p++)
                    {
                        string kind = ProblemKind(result.problems[p]);
                        if (!once.Add(kind)) continue;
                        problemCounts.TryGetValue(kind, out int n);
                        problemCounts[kind] = n + 1;
                        if (!problemExamples.ContainsKey(kind)) problemExamples[kind] = result.problems[p];
                    }
                }

                if (result.tiles.Count == 0) survey.emptyCount++;
                else
                {
                    placed++;
                    tiles += result.tiles.Count;
                    loops += result.loopCount;
                    bridges += result.bridgeCount;
                    survey.tilesMin = Math.Min(survey.tilesMin, result.tiles.Count);
                    survey.tilesMax = Math.Max(survey.tilesMax, result.tiles.Count);
                    survey.loopsMin = Math.Min(survey.loopsMin, result.loopCount);
                    survey.loopsMax = Math.Max(survey.loopsMax, result.loopCount);
                    int w = result.maxCellX - result.minCellX + 1, d = result.maxCellZ - result.minCellZ + 1;
                    width += w;
                    depth += d;
                    survey.widthMax = Math.Max(survey.widthMax, w);
                    survey.depthMax = Math.Max(survey.depthMax, d);

                    if (result.stackedCells > 0) survey.stackedSeeds++;
                    if (placed == 1) { survey.levelMin = result.minLevel; survey.levelMax = result.maxLevel; }
                    else
                    {
                        survey.levelMin = Math.Min(survey.levelMin, result.minLevel);
                        survey.levelMax = Math.Max(survey.levelMax, result.maxLevel);
                    }

                    Array.Clear(seenTile, 0, seenTile.Length);
                    Array.Clear(seenZone, 0, seenZone.Length);
                    Array.Clear(zoneNow, 0, zoneNow.Length);
                    for (int t = 0; t < result.tiles.Count; t++)
                    {
                        PlacedTile tile = result.tiles[t];
                        int id = tile.spec.id;
                        if (id >= 0 && id < tileIds)
                        {
                            survey.tilePlacements[id]++;
                            if (!seenTile[id]) { seenTile[id] = true; survey.tileSeeds[id]++; }
                        }
                        int zone = tile.zoneId;
                        if (zone >= 0 && zone < zoneIds)
                        {
                            survey.zonePlacements[zone]++;
                            zoneNow[zone]++;
                            if (!seenZone[zone]) { seenZone[zone] = true; survey.zoneSeeds[zone]++; }
                        }
                    }
                    for (int z = 0; z < zoneIds; z++)
                    {
                        if (zoneNow[z] == 0) continue;
                        if (survey.zoneSeeds[z] == 1 || zoneNow[z] < survey.zoneTilesMin[z]) survey.zoneTilesMin[z] = zoneNow[z];
                        if (zoneNow[z] > survey.zoneTilesMax[z]) survey.zoneTilesMax[z] = zoneNow[z];
                    }
                }

                if (progress != null && !progress(i + 1, count))
                {
                    survey.cancelled = i + 1 < count;
                    break;
                }
            }

            if (placed > 0)
            {
                survey.tilesAvg = (double)tiles / placed;
                survey.loopsAvg = (double)loops / placed;
                survey.bridgesAvg = (double)bridges / placed;
                survey.widthAvg = (double)width / placed;
                survey.depthAvg = (double)depth / placed;
            }
            else
            {
                survey.tilesMin = survey.loopsMin = 0;
            }

            foreach (KeyValuePair<string, int> pair in problemCounts)
                survey.problems.Add(new KeyValuePair<string, int>(problemExamples[pair.Key], pair.Value));
            // 많이 나온 문제부터. 같은 수면 글자 순서로 (같은 입력이면 항상 같은 순서가 되게)
            survey.problems.Sort((a, b) => a.Value != b.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
            return survey;
        }

        /// <summary>문제의 글에서 숫자를 지워, 조각 번호나 칸 좌표만 다른 문제를 같은 것으로 본다.</summary>
        static string ProblemKind(string problem)
        {
            var kind = new System.Text.StringBuilder(problem.Length);
            bool inNumber = false;
            for (int i = 0; i < problem.Length; i++)
            {
                char c = problem[i];
                if (c >= '0' && c <= '9')
                {
                    if (!inNumber) kind.Append('#');
                    inNumber = true;
                }
                else
                {
                    kind.Append(c);
                    inNumber = false;
                }
            }
            return kind.ToString();
        }
    }
}
