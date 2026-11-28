using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DungeonProto.MapGen.EditorTools
{
    /// <summary>
    /// 시드 일괄 시험. 시드 여러 개로 지형을 만들어 검증 통과율, 시도 횟수, 값의 분포, 걸린 시간을 낸다.
    /// 씬에 짓지 않고 계산만 한다. 메뉴: Tools > Dungeon Prototype > Map Gen > Run Seed Batch Test
    /// </summary>
    public static class MapGenBatchTest
    {
        [MenuItem(MapGenAssets.MenuRoot + "Run Seed Batch Test")]
        static void RunMenu()
        {
            var settings = Selection.activeObject as MapGenSettings
                ?? AssetDatabase.LoadAssetAtPath<MapGenSettings>(MapGenGreybox.SettingsPath);
            if (settings == null) { Debug.LogWarning("[MapGen] 던전 설정을 고르거나 그레이박스 설정을 먼저 만드세요."); return; }
            Debug.Log(Run(settings, 200, 1));
        }

        /// <summary>firstSeed 부터 count 개의 시드를 돌린다. 앞의 몇 개는 두 번 만들어 요약값이 같은지도 본다.</summary>
        public static string Run(MapGenSettings settings, int count, int firstSeed)
        {
            var layouts = new List<MapLayout>();
            int repeatChecked = 0, repeatSame = 0;
            for (int i = 0; i < count; i++)
            {
                var layout = MapLayoutGenerator.Generate(settings, firstSeed + i);
                layouts.Add(layout);
                if (i < 20)
                {
                    repeatChecked++;
                    if (MapLayoutGenerator.Generate(settings, firstSeed + i).hash == layout.hash) repeatSame++;
                }
            }

            var valid = layouts.Where(l => l.Valid).ToList();
            var sb = new StringBuilder();
            sb.AppendLine($"[MapGen] 시드 일괄 시험: {settings.name}, 시드 {firstSeed} ~ {firstSeed + count - 1}");
            sb.AppendLine($"  검증 통과 {valid.Count} / {count}");
            sb.AppendLine($"  같은 시드로 두 번 만들었을 때 요약값이 같은 것 {repeatSame} / {repeatChecked}");
            sb.AppendLine($"  서로 다른 지형(요약값 기준) {layouts.Select(l => l.hash).Distinct().Count()} / {count}");
            sb.AppendLine($"  시도 횟수: 평균 {layouts.Average(l => l.attempt + 1):0.00}, 최대 {layouts.Max(l => l.attempt + 1)}");
            sb.AppendLine($"  계산 시간: 평균 {layouts.Average(l => l.stats.generateMs):0.0} ms, 최대 {layouts.Max(l => l.stats.generateMs):0.0} ms");
            if (valid.Count > 0)
            {
                Line(sb, "조각 수", valid.Select(l => (float)l.stats.modules));
                Line(sb, "칸 수", valid.Select(l => (float)l.stats.cells));
                Line(sb, "고리", valid.Select(l => (float)l.stats.loops));
                Line(sb, "막다른 끝", valid.Select(l => (float)l.stats.deadEnds));
                Line(sb, "공간", valid.Select(l => (float)l.stats.spaces));
                Line(sb, "고리 (조각 기준)", valid.Select(l => (float)l.stats.moduleLoops));
                Line(sb, "막다른 끝 (조각 기준)", valid.Select(l => (float)l.stats.moduleDeadEnds));
                Line(sb, "고리 위의 조각(%)", valid.Select(l => l.stats.LoopModuleRatio * 100f));
                Line(sb, "고리 잇기", valid.Select(l => (float)l.stats.loopLinks));
                Line(sb, "갈림", valid.Select(l => (float)l.stats.junctions));
                Line(sb, "고리 크기", valid.Select(l => l.stats.loopSize));
                if (valid.Any(l => l.stats.upperCells > 0))
                {
                    Line(sb, "윗길(칸)", valid.Select(l => (float)l.stats.upperCells));
                    sb.AppendLine($"  윗길이 깔린 맵 {valid.Count(l => l.stats.upperCells > 0)} / {valid.Count}");
                }
                int zoneCount = settings.zones.Count;
                if (zoneCount > 1)
                {
                    Line(sb, "관문", valid.Select(l => (float)l.stats.gates));
                    for (int z = 0; z < zoneCount; z++)
                    {
                        int zi = z;
                        Line(sb, $"구역 '{settings.zones[z].label}'의 칸 수", valid.Select(l => (float)l.stats.zoneCells[zi]));
                    }
                }
                Line(sb, "가장 깊은 곳", valid.Select(l => (float)l.stats.deepest));
                Line(sb, "막힌 연결부(%)", valid.Select(l => l.stats.BlockedSocketRatio * 100f));
                Line(sb, "벽 세움", valid.Select(l => (float)l.stats.closures));

                // 조각별 등장 횟수 (통과한 지형 하나당 평균)
                var usage = new Dictionary<string, int>();
                foreach (var l in valid)
                    foreach (var m in l.modules)
                    {
                        string name = m.prefab != null ? m.prefab.name : "(없음)";
                        usage[name] = usage.TryGetValue(name, out int n) ? n + 1 : 1;
                    }
                sb.AppendLine("  조각별 평균 등장 횟수: " + string.Join(", ", usage.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {(float)k.Value / valid.Count:0.0}")));
            }
            var failed = layouts.Where(l => !l.Valid).Take(5).ToList();
            foreach (var l in failed) sb.AppendLine($"  실패 시드 {l.seed}: {string.Join(" / ", l.problems)}");
            return sb.ToString();
        }

        [MenuItem(MapGenAssets.MenuRoot + "Compare Tunings")]
        static void CompareMenu()
        {
            var settings = Selection.activeObject as MapGenSettings
                ?? AssetDatabase.LoadAssetAtPath<MapGenSettings>(MapGenGreybox.SettingsPath);
            if (settings == null) { Debug.LogWarning("[MapGen] 던전 설정을 고르거나 그레이박스 설정을 먼저 만드세요."); return; }
            if (EditorApplication.isPlaying) { Debug.LogWarning("[MapGen] 플레이 중에는 돌리지 않는다."); return; }
            Debug.Log(CompareTunings(settings, MapGenTuning.DefaultPresets(), 50, 1, 5));
        }

        /// <summary>
        /// 값 묶음마다 시드 여러 개를 돌려 길 잃기 값을 견준다 (5단계). 결과는 마크다운 표다.
        /// 값은 검증을 통과한 지형의 평균이다. 앞의 sightSeeds 개는 미리보기 씬에 지어서 시야도 잰다 (0 이면 재지 않는다).
        /// 설정 에셋은 고치지 않는다.
        /// </summary>
        public static string CompareTunings(MapGenSettings settings, IList<MapGenTuning> tunings, int count, int firstSeed, int sightSeeds)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[MapGen] 값 묶음 견주기: {settings.name}, 시드 {firstSeed} ~ {firstSeed + count - 1}, 시야는 앞의 {sightSeeds}개");
            sb.AppendLine("| 값 묶음 | 통과 | 시도 | 조각 | 칸 | 고리 위의 조각 | 막다른 조각 | 갈림 | 고리 크기 | 고리 잇기 | 가장 깊은 곳 | 윗길 칸 | 바닥 시야 | 멀리 트인 방향 | 윗길 위 시야 | 구역별 시야 |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            var work = MapGenTuning.CreateWork(settings);
            try
            {
                for (int t = 0; t < tunings.Count; t++)
                {
                    tunings[t].Apply(settings, work);
                    var valid = new List<MapLayout>();
                    float attempts = 0f;
                    double ground = 0, far = 0, upper = 0; int sightMaps = 0, upperMaps = 0;
                    var zoneSight = new double[settings.zones.Count];
                    for (int i = 0; i < count; i++)
                    {
                        var layout = MapLayoutGenerator.Generate(work, firstSeed + i);
                        attempts += layout.attempt + 1;
                        if (!layout.Valid) continue;
                        valid.Add(layout);
                        if (i >= sightSeeds) continue;
                        var sight = MeasureSight(layout);
                        ground += sight.groundAverage; far += sight.groundLongShare; sightMaps++;
                        for (int z = 0; z < zoneSight.Length && z < sight.zoneAverage.Length; z++) zoneSight[z] += sight.zoneAverage[z];
                        if (sight.upperPoints > 0) { upper += sight.upperAverage; upperMaps++; }
                    }
                    sb.Append($"| {tunings[t].label} | {valid.Count} / {count} | {attempts / count:0.0}번 |");
                    if (valid.Count == 0) { sb.AppendLine(" - | - | - | - | - | - | - | - | - | - | - | - | - |"); continue; }
                    sb.Append($" {valid.Average(l => l.stats.modules):0} | {valid.Average(l => l.stats.cells):0} | {valid.Average(l => l.stats.LoopModuleRatio) * 100f:0} % |");
                    sb.Append($" {valid.Average(l => l.stats.moduleDeadEnds):0.0} | {valid.Average(l => l.stats.junctions):0.0} | {valid.Average(l => l.stats.loopSize):0.0} |");
                    sb.Append($" {valid.Average(l => l.stats.loopLinks):0.0} | {valid.Average(l => l.stats.deepest):0.0} | {valid.Average(l => l.stats.upperCells):0.0} |");
                    sb.Append(sightMaps > 0 ? $" {ground / sightMaps:0.0} m | {far / sightMaps * 100.0:0} % |" : " - | - |");
                    sb.Append(upperMaps > 0 ? $" {upper / upperMaps:0.0} m |" : " - |");
                    sb.AppendLine(sightMaps > 0 ? " " + string.Join(" / ", zoneSight.Select(v => (v / sightMaps).ToString("0.0"))) + " m |" : " - |");
                }
            }
            finally { MapGenTuning.DestroyWork(work); }
            return sb.ToString();
        }

        /// <summary>지형을 미리보기 씬에 지어 시야를 잰다. 열려 있는 씬은 건드리지 않는다.</summary>
        public static MapSight MeasureSight(MapLayout layout, float maxDistance = 40f, float longDistance = 16f)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                var go = new GameObject("MapGen");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
                var builder = go.AddComponent<MapBuilder>();
                builder.settings = layout.settings;
                builder.buildCeiling = false;
                builder.Build(layout);
                Physics.SyncTransforms();
                return MapSightProbe.Measure(layout, go.transform, scene.GetPhysicsScene(), maxDistance, longDistance);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
        }

        static void Line(StringBuilder sb, string label, IEnumerable<float> values)
        {
            var list = values.ToList();
            sb.AppendLine($"  {label}: 최소 {list.Min():0.#}, 평균 {list.Average():0.#}, 최대 {list.Max():0.#}");
        }
    }
}
