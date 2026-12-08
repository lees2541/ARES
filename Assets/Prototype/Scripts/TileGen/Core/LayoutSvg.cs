using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DungeonProto.TileGen.Core
{
    /// <summary>
    /// 지형을 위에서 본 그림(SVG)으로 그린다. 씬에 짓지 않고도 결과를 눈으로 볼 때 쓴다.
    /// 조각은 구역 색의 네모, 주 경로는 굵은 선, 이어진 문 자리는 흰 틈, 고리는 파란 틈, 막힌 문 자리는 붉은 줄, 포탈은 점선이다.
    /// 포탈 너머의 덩어리는 멀리 떨어져 있으므로 가까이 당겨서 그린다.
    /// </summary>
    public static class LayoutSvg
    {
        static readonly string[] Palette =
        {
            "#8aa0b8", "#d9a05b", "#7fb77e", "#c97b84", "#9b8bc4", "#5fb3b3", "#c9b458", "#a3a3a3",
        };

        public static string Render(DungeonLayout layout, TileShape[] shapes, float pixelsPerMeter = 6f)
        {
            var ci = CultureInfo.InvariantCulture;
            var zones = new List<string>();
            foreach (var t in layout.tiles)
                if (!zones.Contains(t.zone)) zones.Add(t.zone);
            zones.Sort(string.CompareOrdinal);

            // 덩어리마다 범위를 재고, 옆으로 나란히 당겨 놓는다
            int islandCount = Math.Max(1, layout.stats.islands);
            var min = new Vec3[islandCount];
            var max = new Vec3[islandCount];
            for (int i = 0; i < islandCount; i++)
            {
                min[i] = new Vec3(float.MaxValue, 0f, float.MaxValue);
                max[i] = new Vec3(float.MinValue, 0f, float.MinValue);
            }
            foreach (var t in layout.tiles)
            {
                int k = Math.Min(t.island, islandCount - 1);
                min[k].x = Math.Min(min[k].x, t.worldMin.x); min[k].z = Math.Min(min[k].z, t.worldMin.z);
                max[k].x = Math.Max(max[k].x, t.worldMax.x); max[k].z = Math.Max(max[k].z, t.worldMax.z);
            }
            const float gap = 12f, margin = 8f, legend = 22f;
            var shiftX = new float[islandCount];
            float cursor = margin, height = 0f;
            for (int i = 0; i < islandCount; i++)
            {
                if (min[i].x > max[i].x) continue;
                shiftX[i] = cursor - min[i].x;
                cursor += max[i].x - min[i].x + gap;
                height = Math.Max(height, max[i].z - min[i].z);
            }
            float width = cursor - gap + margin;
            float totalHeight = height + margin * 2f + legend;

            float s = pixelsPerMeter;
            // 화면의 Y 는 아래로 자라므로 Z 를 뒤집는다
            Func<PlacedTile, float, float> X = (t, wx) => (wx + shiftX[Math.Min(t.island, islandCount - 1)]) * s;
            Func<PlacedTile, float, float> Y = (t, wz) => (margin + (max[Math.Min(t.island, islandCount - 1)].z - wz)) * s;

            var sb = new StringBuilder();
            sb.Append(string.Format(ci, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{0:0}\" height=\"{1:0}\" viewBox=\"0 0 {0:0} {1:0}\" font-family=\"sans-serif\">\n", width * s, totalHeight * s));
            sb.Append("<rect width=\"100%\" height=\"100%\" fill=\"#1d2026\"/>\n");

            foreach (var t in layout.tiles)
            {
                string color = Palette[Math.Max(0, zones.IndexOf(t.zone)) % Palette.Length];
                float x = X(t, t.worldMin.x), y = Y(t, t.worldMax.z);
                float w = (t.worldMax.x - t.worldMin.x) * s, h = (t.worldMax.z - t.worldMin.z) * s;
                string stroke = t.onMainPath ? "#ffffff" : "#1d2026";
                float sw = t.onMainPath ? 2.2f : 1.2f;
                string opacity = t.onMainPath ? "1" : "0.72";
                sb.Append(string.Format(ci, "<rect x=\"{0:0.#}\" y=\"{1:0.#}\" width=\"{2:0.#}\" height=\"{3:0.#}\" fill=\"{4}\" fill-opacity=\"{5}\" stroke=\"{6}\" stroke-width=\"{7:0.#}\"/>\n",
                    x + 1f, y + 1f, w - 2f, h - 2f, color, opacity, stroke, sw));
                if (!string.IsNullOrEmpty(t.label))
                    sb.Append(string.Format(ci, "<text x=\"{0:0.#}\" y=\"{1:0.#}\" font-size=\"{2:0.#}\" text-anchor=\"middle\" fill=\"#101216\" font-weight=\"bold\">{3}</text>\n",
                        x + w / 2f, y + h / 2f + 4f, Math.Max(9f, s * 1.6f), Escape(t.label)));
            }

            // 문 자리
            foreach (var t in layout.tiles)
            {
                var shape = shapes[t.tile];
                for (int d = 0; d < shape.doorways.Length; d++)
                {
                    Vec3 p = t.position + shape.doorways[d].localPosition.Rotated(t.rotation);
                    int dir = (shape.doorways[d].direction + t.rotation) & 3;
                    bool alongX = dir == 0 || dir == 2; // 문 자리가 Z 를 보면 틈은 X 방향으로 길다
                    float half = 1.2f;
                    float x1 = X(t, alongX ? p.x - half : p.x), x2 = X(t, alongX ? p.x + half : p.x);
                    float y1 = Y(t, alongX ? p.z : p.z - half), y2 = Y(t, alongX ? p.z : p.z + half);
                    string color;
                    float sw;
                    switch (t.linkKind[d])
                    {
                        case DoorwayLink.Path: color = "#ffffff"; sw = 5f; break;
                        case DoorwayLink.Loop: color = "#4aa3ff"; sw = 5f; break;
                        default: color = "#b3261e"; sw = 2.5f; break;
                    }
                    sb.Append(string.Format(ci, "<line x1=\"{0:0.#}\" y1=\"{1:0.#}\" x2=\"{2:0.#}\" y2=\"{3:0.#}\" stroke=\"{4}\" stroke-width=\"{5:0.#}\"/>\n", x1, y1, x2, y2, color, sw));
                }
            }

            // 주 경로 (조각의 가운데를 잇는다)
            PlacedTile prev = null;
            var main = new List<PlacedTile>();
            foreach (var t in layout.tiles)
                if (t.onMainPath) main.Add(t);
            main.Sort((a, b) => a.pathIndex.CompareTo(b.pathIndex));
            foreach (var t in main)
            {
                if (prev != null)
                {
                    bool portal = prev.island != t.island;
                    sb.Append(string.Format(ci, "<line x1=\"{0:0.#}\" y1=\"{1:0.#}\" x2=\"{2:0.#}\" y2=\"{3:0.#}\" stroke=\"{4}\" stroke-width=\"{5}\" stroke-opacity=\"0.85\"{6}/>\n",
                        X(prev, (prev.worldMin.x + prev.worldMax.x) / 2f), Y(prev, (prev.worldMin.z + prev.worldMax.z) / 2f),
                        X(t, (t.worldMin.x + t.worldMax.x) / 2f), Y(t, (t.worldMin.z + t.worldMax.z) / 2f),
                        portal ? "#ff6ad5" : "#101216", portal ? "2.5" : "1.6", portal ? " stroke-dasharray=\"8 6\"" : ""));
                }
                prev = t;
            }

            // 범례
            float lx = margin * s, ly = (totalHeight - legend + 6f) * s;
            for (int i = 0; i < zones.Count; i++)
            {
                layout.stats.tilesPerZone.TryGetValue(zones[i], out int n);
                sb.Append(string.Format(ci, "<rect x=\"{0:0.#}\" y=\"{1:0.#}\" width=\"14\" height=\"14\" fill=\"{2}\"/>\n", lx, ly, Palette[i % Palette.Length]));
                string text = $"{(zones[i].Length == 0 ? "(구역 없음)" : zones[i])} {n}";
                sb.Append(string.Format(ci, "<text x=\"{0:0.#}\" y=\"{1:0.#}\" font-size=\"13\" fill=\"#e6e6e6\">{2}</text>\n", lx + 19f, ly + 12f, Escape(text)));
                lx += 30f + text.Length * 8.5f;
            }
            string summary = $"시드 {layout.seed} · 조각 {layout.stats.tileCount} · 주 경로 {layout.stats.mainPathLength} · 고리 {layout.stats.loops} · 막다른 끝 {layout.stats.deadEnds} · 흰 틈: 이어짐, 파란 틈: 고리, 붉은 줄: 막힘, 분홍 점선: 포탈";
            sb.Append(string.Format(ci, "<text x=\"{0:0.#}\" y=\"{1:0.#}\" font-size=\"13\" fill=\"#e6e6e6\">{2}</text>\n", margin * s, ly + 36f, Escape(summary)));
            sb.Append("</svg>\n");
            return sb.ToString();
        }

        static string Escape(string text)
        {
            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
