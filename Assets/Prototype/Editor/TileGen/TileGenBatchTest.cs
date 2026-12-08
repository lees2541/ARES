using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using DungeonProto.TileGen.Core;

namespace DungeonProto.TileGen.EditorTools
{
    /// <summary>
    /// 시드 묶음 시험. 씬에 조각을 놓지 않고 지형 계산만 시드 여러 개로 돌려서, 생성이 얼마나 자주 실패하는지와
    /// 맵의 크기, 고리, 막다른 끝이 어떻게 나오는지 본다. 조각이나 던전 흐름을 고친 뒤에 돌려 본다.
    /// </summary>
    public static class TileGenBatchTest
    {
        [MenuItem("Tools/Dungeon Prototype/Tile Gen/Batch Test (200 seeds)")]
        public static void RunMenu()
        {
            DungeonFlow flow = FindFlow();
            if (flow == null) { Debug.LogWarning("[TileGen] 던전 흐름 에셋을 고르거나, 씬의 생성기에 던전 흐름을 넣은 뒤 실행한다."); return; }
            Debug.Log(Run(flow, 200));
        }

        /// <summary>고른 던전 흐름, 없으면 씬의 생성기가 쓰는 흐름, 그것도 없으면 그레이박스 시험 흐름.</summary>
        public static DungeonFlow FindFlow()
        {
            if (Selection.activeObject is DungeonFlow selected) return selected;
            var gen = Object.FindAnyObjectByType<TileDungeonGenerator>();
            if (gen != null && gen.flow != null) return gen.flow;
            return AssetDatabase.LoadAssetAtPath<DungeonFlow>(TileGenGreybox.SampleFlowPath);
        }

        /// <summary>시드 1 부터 count 까지 돌리고 결과를 글로 돌려준다.</summary>
        public static string Run(DungeonFlow flow, int count)
        {
            CompiledFlow compiled = FlowCompiler.Compile(flow);
            var sb = new StringBuilder();
            if (!compiled.Ok)
            {
                sb.AppendLine($"[TileGen] 던전 흐름 '{(flow != null ? flow.name : "(없음)")}': 설정 문제로 시험하지 못했다.");
                foreach (string p in compiled.problems) sb.AppendLine("  " + p);
                return sb.ToString();
            }

            int ok = 0, attempts = 0, maxAttempts = 0;
            int tileMin = int.MaxValue, tileMax = 0, loopMin = int.MaxValue, loopMax = 0;
            long tileSum = 0, loopSum = 0, deadEndSum = 0;
            var failed = new List<int>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int seed = 1; seed <= count; seed++)
            {
                DungeonLayout layout = LayoutGenerator.Generate(compiled.spec, compiled.shapes, new GeneratorOptions { seed = seed });
                if (layout == null || !layout.valid) { failed.Add(seed); continue; }
                ok++;
                attempts += layout.attempts;
                maxAttempts = Mathf.Max(maxAttempts, layout.attempts);
                LayoutStats s = layout.stats;
                tileMin = Mathf.Min(tileMin, s.tileCount); tileMax = Mathf.Max(tileMax, s.tileCount); tileSum += s.tileCount;
                loopMin = Mathf.Min(loopMin, s.loops); loopMax = Mathf.Max(loopMax, s.loops); loopSum += s.loops;
                deadEndSum += s.deadEnds;
            }
            watch.Stop();

            // 같은 시드가 같은 지형을 만드는지
            long a = LayoutGenerator.Generate(compiled.spec, compiled.shapes, new GeneratorOptions { seed = 1 }).Fingerprint();
            long b = LayoutGenerator.Generate(compiled.spec, compiled.shapes, new GeneratorOptions { seed = 1 }).Fingerprint();

            sb.AppendLine($"[TileGen] 던전 흐름 '{flow.name}', 조각 {compiled.shapes.Length}종, 시드 {count}개: 성공 {ok}, 실패 {failed.Count}, 시드당 {watch.Elapsed.TotalMilliseconds / Mathf.Max(1, count):0.0} ms");
            if (ok > 0)
            {
                sb.AppendLine($"  평균 시도 {attempts / (float)ok:0.00}, 최대 시도 {maxAttempts}");
                sb.AppendLine($"  조각 {tileMin}~{tileMax} (평균 {tileSum / (float)ok:0.0}), 고리 {loopMin}~{loopMax} (평균 {loopSum / (float)ok:0.0}), 막다른 끝 평균 {deadEndSum / (float)ok:0.0}");
            }
            sb.AppendLine(a == b ? "  같은 시드는 같은 지형을 만들었다." : "  문제: 같은 시드가 다른 지형을 만들었다.");
            if (failed.Count > 0) sb.AppendLine("  실패한 시드: " + string.Join(", ", failed.GetRange(0, Mathf.Min(20, failed.Count))));
            return sb.ToString();
        }
    }
}
