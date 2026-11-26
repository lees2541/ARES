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

        static void Line(StringBuilder sb, string label, IEnumerable<float> values)
        {
            var list = values.ToList();
            sb.AppendLine($"  {label}: 최소 {list.Min():0.#}, 평균 {list.Average():0.#}, 최대 {list.Max():0.#}");
        }
    }
}
