using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 길 잃기를 다루는 값의 묶음 (5단계). 던전 설정과 구역 설정의 값을 "설정대로"에서 얼마나 바꿀지를 담는다.
    /// 설정 에셋은 고치지 않는다. 에셋을 복사한 것(CreateWork)에 덮어써서(Apply) 생성기에 넘긴다.
    /// 배율은 구역마다의 값에 곱한다. 구역마다 값이 달라도 그 차이는 남는다.
    /// 여기의 값과 기본 묶음은 견주어 보려고 둔 임시 값이다. 마음에 드는 범위는 PM이 걸어 보고 정한다.
    /// </summary>
    [Serializable]
    public class MapGenTuning
    {
        public string label = "설정대로";
        [Tooltip("고리 잇기로 만들 길의 수(목표)에 곱한다. 팩 설정에서는 이을 자리가 모자라 목표만큼 놓이지 않으므로, 키워도 달라지지 않고 줄일 때만 듣는다. 0 이면 고리 잇기를 끈다.")]
        [Min(0f)] public float loopLinkScale = 1f;
        [Tooltip("마주 본 연결부를 이을 확률과, 빈칸을 메워 이을 확률에 곱한다 (1 을 넘지는 않는다). 낮추면 막힌 문과 막다른 곳이 늘고 고리가 준다.")]
        [Min(0f)] public float joinChanceScale = 1f;
        [Tooltip("고리 잇기의 '이미 이 조각 수 안으로 갈 수 있는 두 곳은 잇지 않는다'에 더한다. 키우면 크게 도는 고리만 생긴다.")]
        public int detourOffset;
        [Tooltip("고리 잇기에서 잇는 길의 최대 길이(칸)에 더한다. 키우면 더 멀리 떨어진 두 곳도 잇는다. 대신 1칸짜리 통로가 길게 놓인다.")]
        public int linkLengthOffset;
        [Tooltip("갈림 조각(바닥의 출입구가 셋 이상인 조각)의 가중치에 곱한다. 키우면 어느 쪽으로 갈지 골라야 하는 곳이 는다.")]
        [Min(0f)] public float junctionWeightScale = 1f;
        [Tooltip("윗길로 깔 칸 수에 곱한다. 0 이면 윗길을 깔지 않는다.")]
        [Min(0f)] public float upperPathScale = 1f;
        [Tooltip("구역의 칸 예산에 곱한다. 1 보다 크면 던전의 범위도 함께 넓힌다.")]
        [Min(0.1f)] public float sizeScale = 1f;
        [Tooltip("검증의 '고리 위의 조각 비율의 최소값'. 0 보다 작으면 설정대로 둔다. 고리를 줄여 볼 때는 0 으로 낮춰야 검증을 통과한다.")]
        public float minLoopRatio = -1f;

        public void CopyFrom(MapGenTuning other)
        {
            label = other.label;
            loopLinkScale = other.loopLinkScale;
            joinChanceScale = other.joinChanceScale;
            detourOffset = other.detourOffset;
            linkLengthOffset = other.linkLengthOffset;
            junctionWeightScale = other.junctionWeightScale;
            upperPathScale = other.upperPathScale;
            sizeScale = other.sizeScale;
            minLoopRatio = other.minLoopRatio;
        }

        /// <summary>
        /// 설정 에셋을 복사한다 (구역 설정까지). 복사한 것은 저장되지 않는다. 다 쓰면 DestroyWork 로 지운다.
        /// </summary>
        public static MapGenSettings CreateWork(MapGenSettings source)
        {
            var work = UnityEngine.Object.Instantiate(source);
            work.name = source.name;
            work.hideFlags = HideFlags.DontSave;
            for (int z = 0; z < work.zones.Count; z++)
            {
                if (source.zones[z] == null) continue;
                work.zones[z] = UnityEngine.Object.Instantiate(source.zones[z]);
                work.zones[z].name = source.zones[z].name;
                work.zones[z].hideFlags = HideFlags.DontSave;
            }
            return work;
        }

        public static void DestroyWork(MapGenSettings work)
        {
            if (work == null) return;
            for (int z = 0; z < work.zones.Count; z++) Kill(work.zones[z]);
            Kill(work);
        }

        static void Kill(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        /// <summary>
        /// source(에셋)의 값에 이 묶음을 입혀 work(복사한 것)에 적는다. 여러 번 불러도 값이 쌓이지 않는다.
        /// </summary>
        public void Apply(MapGenSettings source, MapGenSettings work)
        {
            work.minLoopModuleRatio = minLoopRatio >= 0f ? Mathf.Clamp01(minLoopRatio) : source.minLoopModuleRatio;
            // 넓이를 키우면 범위도 같은 비율로 넓힌다 (변의 길이는 넓이의 제곱근). 줄일 때는 범위를 그대로 둔다.
            float side = sizeScale > 1f ? Mathf.Sqrt(sizeScale) : 1f;
            work.sizeInCells = new Vector3Int(Mathf.CeilToInt(source.sizeInCells.x * side), source.sizeInCells.y, Mathf.CeilToInt(source.sizeInCells.z * side));

            int zones = Mathf.Min(source.zones.Count, work.zones.Count);
            for (int z = 0; z < zones; z++)
            {
                var b = source.zones[z]; var w = work.zones[z];
                if (b == null || w == null) continue;
                w.loopLinks = Scale(b.loopLinks, loopLinkScale);
                w.loopChance = Mathf.Clamp01(b.loopChance * joinChanceScale);
                w.gapFillChance = Mathf.Clamp01(b.gapFillChance * joinChanceScale);
                w.loopLinkMinDetour = Mathf.Max(2, b.loopLinkMinDetour + detourOffset);
                w.loopLinkMaxCells = Mathf.Max(1, b.loopLinkMaxCells + linkLengthOffset);
                w.upperPathCells = Scale(b.upperPathCells, upperPathScale);
                w.cellBudget = Scale(b.cellBudget, sizeScale);
                int entries = Mathf.Min(b.modules.Count, w.modules.Count);
                for (int e = 0; e < entries; e++)
                {
                    var entry = b.modules[e];
                    if (entry == null || w.modules[e] == null) continue;
                    w.modules[e].weight = entry.weight * (IsJunction(entry.prefab) ? junctionWeightScale : 1f);
                }
            }
        }

        static Vector2Int Scale(Vector2Int range, float scale) =>
            new Vector2Int(Mathf.Max(0, Mathf.RoundToInt(range.x * scale)), Mathf.Max(0, Mathf.RoundToInt(range.y * scale)));

        /// <summary>갈림 조각인지. 바닥 층의 연결부와 개방 변이 셋 이상이면 갈림으로 본다.</summary>
        public static bool IsJunction(MapModule module)
        {
            if (module == null) return false;
            int open = 0;
            for (int i = 0; i < module.edges.Count; i++)
            {
                var e = module.edges[i];
                if (e.cell.y == 0 && (e.kind == EdgeKind.Socket || e.kind == EdgeKind.Open)) open++;
            }
            return open >= 3;
        }

        /// <summary>
        /// 견주어 보려고 둔 기본 묶음. 첫째는 설정 그대로이고, 나머지는 값을 하나씩만 크게 바꾼 것이다.
        /// 하나씩 바꿔야 어느 값이 체감을 바꾸는지 알 수 있다.
        /// </summary>
        public static List<MapGenTuning> DefaultPresets()
        {
            return new List<MapGenTuning>
            {
                new MapGenTuning { label = "설정대로" },
                // 시드 하나로 보면 고리의 양이 크게 흔들린다. 고리가 많은 맵만 나오도록 검증의 최소 비율도 함께 올린다
                new MapGenTuning { label = "고리 많이", joinChanceScale = 1.5f, detourOffset = -2, linkLengthOffset = 4, minLoopRatio = 0.6f },
                new MapGenTuning { label = "고리 적게 (나무 모양)", loopLinkScale = 0f, joinChanceScale = 0.3f, minLoopRatio = 0f },
                new MapGenTuning { label = "작게 도는 고리 (가까운 곳도 잇기)", detourOffset = -3 },
                new MapGenTuning { label = "크게 도는 고리 (멀리 잇기)", linkLengthOffset = 8 },
                new MapGenTuning { label = "갈림 많이", junctionWeightScale = 2.5f },
                new MapGenTuning { label = "갈림 적게", junctionWeightScale = 0.4f },
                new MapGenTuning { label = "윗길 없음", upperPathScale = 0f },
                new MapGenTuning { label = "윗길 많이", upperPathScale = 2f },
                new MapGenTuning { label = "작은 맵", sizeScale = 0.6f },
                new MapGenTuning { label = "큰 맵", sizeScale = 1.4f },
            };
        }
    }
}
