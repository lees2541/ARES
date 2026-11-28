using System.Collections.Generic;
using DungeonProto.MapGen;
using UnityEngine;

namespace DungeonProto.Expedition
{
    /// <summary>포탈 하나의 자리와 보내는 자리 (칸 단위, 던전 좌표).</summary>
    public class PortalSpot
    {
        public int index;
        public int zoneIndex;
        /// <summary>포탈이 놓인 칸.</summary>
        public Vector3Int cell;
        /// <summary>이 포탈이 보내는 칸. 맵 안의 무작위 자리이지만 같은 맵에서는 늘 같다.</summary>
        public Vector3Int destinationCell;
    }

    /// <summary>
    /// 포탈 배치. 지형(MapLayout)과 설정으로 포탈의 자리, 보내는 자리, 탈출하려면 타야 하는 차례를 정한다.
    /// 씬의 오브젝트는 만들지 않는다. 같은 지형과 같은 설정이면 결과가 같다.
    /// </summary>
    public class PortalPlan
    {
        public readonly List<PortalSpot> portals = new List<PortalSpot>();
        /// <summary>탈출하려면 차례로 타야 하는 포탈의 번호.</summary>
        public int[] sequence = new int[0];
        /// <summary>배치하면서 규칙을 지키지 못한 것 (구역 수가 모자라 최대를 넘겼다 등). 비어 있으면 규칙대로 놓였다.</summary>
        public readonly List<string> notes = new List<string>();

        const int RandomStream = 11;   // 지형·윗길·모양의 난수와 갈라 쓴다

        public static PortalPlan Generate(MapLayout layout, ExpeditionSettings settings)
        {
            var plan = new PortalPlan();
            if (layout == null || settings == null || layout.modules.Count == 0) return plan;
            var rng = new System.Random(MapLayoutGenerator.Mix(layout.seed, layout.attempt, RandomStream));
            int zoneCount = Mathf.Max(1, layout.settings.zones.Count);

            // 구역마다 포탈을 놓을 수 있는 칸: 바닥 층, 입구 조각 제외. 방(칸이 많은 조각)의 칸을 따로 모은다
            var roomCells = new List<Vector3Int>[zoneCount];
            var anyCells = new List<Vector3Int>[zoneCount];
            var allCells = new List<Vector3Int>();
            for (int z = 0; z < zoneCount; z++) { roomCells[z] = new List<Vector3Int>(); anyCells[z] = new List<Vector3Int>(); }
            for (int i = 0; i < layout.modules.Count; i++)
            {
                var m = layout.modules[i];
                if (i == 0 || m.depth < 0) continue;   // 입구 조각(늘 첫째다), 닿지 못하는 조각
                int z = Mathf.Clamp(m.zoneIndex, 0, zoneCount - 1);
                int ground = 0;
                for (int c = 0; c < m.cells.Count; c++) if (m.cells[c].y == 0) ground++;
                for (int c = 0; c < m.cells.Count; c++)
                {
                    if (m.cells[c].y != 0) continue;
                    anyCells[z].Add(m.cells[c]);
                    allCells.Add(m.cells[c]);
                    if (ground >= settings.portalMinModuleCells) roomCells[z].Add(m.cells[c]);
                }
            }

            // 구역마다 몇 개 놓을지
            int total = settings.portalCount;
            int perMin = Mathf.Max(0, settings.portalsPerZone.x), perMax = Mathf.Max(perMin, settings.portalsPerZone.y);
            var usable = new List<int>();
            for (int z = 0; z < zoneCount; z++) if (anyCells[z].Count > 0) usable.Add(z);
            if (usable.Count == 0) { plan.notes.Add("포탈을 놓을 칸이 없다."); return plan; }
            Shuffle(usable, rng);
            var counts = new int[zoneCount];
            int left = total;
            for (int pass = 0; pass < perMin && left > 0; pass++)
                for (int k = 0; k < usable.Count && left > 0; k++) { counts[usable[k]]++; left--; }
            if (left == 0 && perMin * usable.Count > total) plan.notes.Add($"구역이 {usable.Count}개라 구역마다 {perMin}개씩 놓으면 {total}개를 넘는다. 일부 구역에만 놓았다.");
            bool overMax = false;
            while (left > 0)
            {
                var open = new List<int>();
                for (int k = 0; k < usable.Count; k++) if (counts[usable[k]] < perMax) open.Add(usable[k]);
                if (open.Count == 0)
                {
                    if (!overMax) plan.notes.Add($"구역이 {usable.Count}개라 구역마다 최대 {perMax}개로는 {total}개를 채울 수 없다. 최대를 넘겨서 놓았다.");
                    overMax = true;
                    open.AddRange(usable);
                }
                counts[open[rng.Next(open.Count)]]++;
                left--;
            }

            // 포탈의 자리
            var portalCells = new List<Vector3Int>();
            for (int z = 0; z < zoneCount; z++)
            {
                for (int n = 0; n < counts[z]; n++)
                {
                    var pool = roomCells[z].Count > 0 ? roomCells[z] : anyCells[z];
                    if (!PickApart(pool, portalCells, settings.portalSpacingCells, rng, out var cell) &&
                        !PickApart(anyCells[z], portalCells, settings.portalSpacingCells, rng, out cell))
                    {
                        plan.notes.Add($"구역 {z}에 포탈을 놓을 빈칸이 모자라 하나를 놓지 못했다.");
                        continue;
                    }
                    portalCells.Add(cell);
                    plan.portals.Add(new PortalSpot { index = plan.portals.Count, zoneIndex = z, cell = cell });
                }
            }

            // 보내는 자리: 그 포탈에서 멀고, 어떤 포탈과도 붙어 있지 않은 칸
            for (int i = 0; i < plan.portals.Count; i++)
            {
                var p = plan.portals[i];
                p.destinationCell = p.cell;
                for (int far = settings.destinationMinDistanceCells; far >= 0; far--)
                {
                    if (PickDestination(allCells, portalCells, p.cell, far, settings.destinationPortalClearCells, rng, out var dest))
                    {
                        if (far < settings.destinationMinDistanceCells) plan.notes.Add($"포탈 {i}의 보내는 자리를 {far}칸 거리에서 골랐다 (설정은 {settings.destinationMinDistanceCells}칸).");
                        p.destinationCell = dest;
                        break;
                    }
                }
            }

            // 차례
            var order = new List<int>();
            for (int i = 0; i < plan.portals.Count; i++) order.Add(i);
            Shuffle(order, rng);
            int length = settings.sequenceLength > 0 ? Mathf.Min(settings.sequenceLength, order.Count) : order.Count;
            plan.sequence = order.GetRange(0, length).ToArray();
            return plan;
        }

        /// <summary>칸 사이의 거리 (가로·세로 가운데 큰 쪽).</summary>
        public static int CellDistance(Vector3Int a, Vector3Int b) => Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.z - b.z));

        /// <summary>이미 고른 칸들에서 spacing 칸 넘게 떨어진 칸을 고른다. 없으면 간격을 줄여 가며 다시 본다.</summary>
        static bool PickApart(List<Vector3Int> pool, List<Vector3Int> taken, int spacing, System.Random rng, out Vector3Int cell)
        {
            cell = default;
            if (pool.Count == 0) return false;
            var fits = new List<Vector3Int>();
            for (int gap = spacing; gap >= 1; gap--)
            {
                fits.Clear();
                for (int i = 0; i < pool.Count; i++)
                {
                    bool ok = true;
                    for (int t = 0; t < taken.Count && ok; t++) if (CellDistance(pool[i], taken[t]) < gap) ok = false;
                    if (ok) fits.Add(pool[i]);
                }
                if (fits.Count > 0) { cell = fits[rng.Next(fits.Count)]; return true; }
            }
            return false;
        }

        static bool PickDestination(List<Vector3Int> pool, List<Vector3Int> portalCells, Vector3Int from, int minDistance, int clear, System.Random rng, out Vector3Int cell)
        {
            cell = default;
            var fits = new List<Vector3Int>();
            for (int i = 0; i < pool.Count; i++)
            {
                if (CellDistance(pool[i], from) < minDistance) continue;
                bool ok = true;
                for (int t = 0; t < portalCells.Count && ok; t++) if (CellDistance(pool[i], portalCells[t]) < clear) ok = false;
                if (ok) fits.Add(pool[i]);
            }
            if (fits.Count == 0) return false;
            cell = fits[rng.Next(fits.Count)];
            return true;
        }

        static void Shuffle<T>(List<T> list, System.Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
