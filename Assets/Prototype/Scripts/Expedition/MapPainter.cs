using System.Collections.Generic;
using DungeonProto.MapGen;
using UnityEngine;

namespace DungeonProto.Expedition
{
    /// <summary>
    /// 지도 그림의 틀. 지형이 차지한 범위를 정사각형 그림에 맞추고, 칸 · 맵 좌표(m) · 그림 좌표(0 ~ 1) 사이를 바꾼다.
    /// 그림의 오른쪽이 동(+X), 위쪽이 북(+Z)이다. 벽 지도, 작성기 화면, 출력 지도가 같은 틀을 쓴다.
    /// </summary>
    public class MapFrame
    {
        public readonly MapLayout layout;
        public readonly float cellSize, levelHeight;
        /// <summary>그림의 왼쪽 아래 모서리에 오는 칸.</summary>
        public readonly Vector2Int minCell;
        /// <summary>그림 한 변의 칸 수.</summary>
        public readonly int side;
        /// <summary>칸과 방향으로 변을 찾는 표. 값은 길이 4의 배열(동·북·서·남)이고, 바깥쪽 변이 아닌 자리는 null 이다.</summary>
        public readonly Dictionary<Vector3Int, PlacedFace[]> faces = new Dictionary<Vector3Int, PlacedFace[]>();

        public MapFrame(MapLayout layout)
        {
            this.layout = layout;
            cellSize = layout.settings.CellSize;
            levelHeight = layout.settings.LevelHeight;
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            foreach (var c in layout.occupancy.Keys)
            {
                if (c.x < minX) minX = c.x; if (c.x > maxX) maxX = c.x;
                if (c.z < minZ) minZ = c.z; if (c.z > maxZ) maxZ = c.z;
            }
            if (minX > maxX) { minX = maxX = minZ = maxZ = 0; }
            int w = maxX - minX + 1, d = maxZ - minZ + 1;
            side = Mathf.Max(w, d) + 2;   // 가장자리에 한 칸씩 여백
            minCell = new Vector2Int(minX - (side - w) / 2, minZ - (side - d) / 2);

            for (int i = 0; i < layout.faces.Count; i++)
            {
                var f = layout.faces[i];
                if (!faces.TryGetValue(f.cell, out var list)) { list = new PlacedFace[4]; faces.Add(f.cell, list); }
                list[(int)f.dir] = f;
            }
        }

        /// <summary>맵 좌표(m)를 그림 좌표(0 ~ 1)로.</summary>
        public Vector2 MapToUv(Vector3 mapPosition) =>
            new Vector2((mapPosition.x / cellSize - minCell.x) / side, (mapPosition.z / cellSize - minCell.y) / side);

        /// <summary>그림 좌표(0 ~ 1)를 맵 좌표(m)로. 높이는 바닥 층이다.</summary>
        public Vector3 UvToMap(Vector2 uv) =>
            new Vector3((uv.x * side + minCell.x) * cellSize, 0f, (uv.y * side + minCell.y) * cellSize);

        public Vector3Int CellAt(Vector3 mapPosition) =>
            new Vector3Int(Mathf.FloorToInt(mapPosition.x / cellSize), Mathf.Max(0, Mathf.FloorToInt((mapPosition.y + 0.5f) / levelHeight)), Mathf.FloorToInt(mapPosition.z / cellSize));

        /// <summary>칸의 가운데 (맵 좌표, 그 층의 바닥 높이).</summary>
        public Vector3 CellCenter(Vector3Int cell) =>
            new Vector3((cell.x + 0.5f) * cellSize, cell.y * levelHeight, (cell.z + 0.5f) * cellSize);
    }

    /// <summary>
    /// 기록된 지도를 그림(Texture2D)으로 그린다. 밝혀진 칸의 바닥, 벽과 출입구, 위층 길, 포탈, 핀, 내 위치.
    /// 벽은 지형의 변에서 읽는다: 지나갈 수 있는 변은 트고, 나머지는 선을 긋는다.
    /// </summary>
    public static class MapPainter
    {
        /// <summary>그릴 것을 고르는 값.</summary>
        public struct Options
        {
            public bool showPortals;
            public bool showPlayer;
            /// <summary>내 위치 (맵 좌표)와 바라보는 방향(도, 북이 0, 시계 방향).</summary>
            public Vector3 playerPosition;
            public float playerYaw;
            /// <summary>종이처럼 밝은 바탕에 그린다 (출력 지도).</summary>
            public bool paper;
        }

        static Color32[] buffer;
        static int size;

        /// <summary>그림 한 변의 픽셀 수.</summary>
        public static int TextureSize(MapFrame frame, ExpeditionSettings settings) => frame.side * settings.pixelsPerCell;

        public static Texture2D CreateTexture(MapFrame frame, ExpeditionSettings settings)
        {
            int s = TextureSize(frame, settings);
            return new Texture2D(s, s, TextureFormat.RGBA32, false) { name = "Map", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        }

        /// <summary>지도를 그림에 그린다. 그림의 크기는 CreateTexture 로 만든 것이어야 한다.</summary>
        public static void Paint(Texture2D texture, MapFrame frame, ExpeditionSettings settings, MapKnowledge known, IList<MapPin> pins, PortalPlan plan, Options options)
        {
            int ppc = settings.pixelsPerCell;
            size = frame.side * ppc;
            if (texture.width != size || texture.height != size) texture.Reinitialize(size, size);
            if (buffer == null || buffer.Length != size * size) buffer = new Color32[size * size];

            Color background = options.paper ? new Color(0.86f, 0.83f, 0.74f) : settings.mapBackground;
            Color wall = options.paper ? new Color(0.12f, 0.12f, 0.14f) : settings.mapWallColor;
            Color floorBase = options.paper ? new Color(0.97f, 0.95f, 0.88f) : settings.mapFloorColor;
            var bg = (Color32)background;
            for (int i = 0; i < buffer.Length; i++) buffer[i] = bg;

            var layout = frame.layout;
            var zones = layout.settings.zones;
            int line = Mathf.Max(1, ppc / 8);

            // 바닥 층을 먼저, 위층을 그 위에 겹쳐 그린다
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var cell in known.cells)
                {
                    if ((cell.y == 0) != (pass == 0)) continue;
                    if (!layout.occupancy.TryGetValue(cell, out int moduleIndex)) continue;
                    var module = layout.modules[moduleIndex];
                    var zone = module.zoneIndex >= 0 && module.zoneIndex < zones.Count ? zones[module.zoneIndex] : null;
                    Color floor = zone != null ? Color.Lerp(floorBase, zone.color * (options.paper ? 1f : 0.7f), settings.mapZoneTint) : floorBase;
                    int x0 = (cell.x - frame.minCell.x) * ppc, y0 = (cell.z - frame.minCell.y) * ppc;
                    if (pass == 0) Fill(x0, y0, ppc, ppc, floor, 1f);
                    else
                    {
                        // 위층 길: 가운데 띠만 밝게 겹친다. 아래층의 벽이 가려지지 않는다
                        int inset = ppc / 4;
                        Fill(x0 + inset, y0 + inset, ppc - inset * 2, ppc - inset * 2, Color.Lerp(floor, Color.white, 0.55f), 0.8f);
                    }

                    frame.faces.TryGetValue(cell, out var cellFaces);
                    for (int d = 0; d < 4; d++)
                    {
                        var dir = (EdgeDir)d;
                        var step = MapLayoutGenerator.Step(dir);
                        if (layout.occupancy.TryGetValue(cell + step, out int other) && other == moduleIndex) continue;   // 같은 조각의 안쪽
                        var face = cellFaces != null ? cellFaces[d] : null;
                        if (face != null && face.result == FaceResult.OpenLink) continue;   // 트인 변
                        float gap = 0f;
                        if (face != null && face.result == FaceResult.Connected)
                            gap = Mathf.Clamp01((face.socket != null ? face.socket.width : frame.cellSize * 0.5f) / frame.cellSize);
                        if (pass == 1 && gap <= 0f && (face == null || face.kind == EdgeKind.Barrier)) { EdgeLine(x0, y0, ppc, dir, 1, 0f, wall, 0.5f); continue; }
                        EdgeLine(x0, y0, ppc, dir, line, gap, wall, 1f);
                    }
                }
            }

            if (options.showPortals && plan != null)
            {
                for (int i = 0; i < plan.portals.Count; i++)
                {
                    if (!known.Contains(plan.portals[i].cell)) continue;
                    var p = ToPixel(frame, frame.CellCenter(plan.portals[i].cell));
                    Diamond(p.x, p.y, Mathf.Max(3, ppc * 2 / 5), settings.mapPortalColor, options.paper ? Color.black : Color.white);
                }
            }

            if (pins != null)
            {
                for (int i = 0; i < pins.Count; i++)
                {
                    var p = ToPixel(frame, pins[i].position);
                    int r = Mathf.Max(3, ppc * 2 / 5);
                    Disc(p.x, p.y, r + 1, options.paper ? Color.black : Color.white);
                    Disc(p.x, p.y, r, settings.mapPinColor);
                    Disc(p.x, p.y, Mathf.Max(1, r / 3), Color.white);
                }
            }

            if (options.showPlayer)
            {
                var p = ToPixel(frame, options.playerPosition);
                int r = Mathf.Max(3, ppc / 3);
                Disc(p.x, p.y, r, settings.mapPlayerColor);
                // 바라보는 쪽으로 짧은 선
                float rad = options.playerYaw * Mathf.Deg2Rad;
                for (int k = 0; k < r * 2 + 2; k++)
                    Disc(p.x + Mathf.RoundToInt(Mathf.Sin(rad) * k), p.y + Mathf.RoundToInt(Mathf.Cos(rad) * k), Mathf.Max(1, r / 3), settings.mapPlayerColor);
            }

            texture.SetPixels32(buffer);
            texture.Apply(false);
        }

        static Vector2Int ToPixel(MapFrame frame, Vector3 mapPosition)
        {
            var uv = frame.MapToUv(mapPosition);
            return new Vector2Int(Mathf.RoundToInt(uv.x * size), Mathf.RoundToInt(uv.y * size));
        }

        static void Plot(int x, int y, Color32 c, float alpha)
        {
            if (x < 0 || y < 0 || x >= size || y >= size) return;
            int i = y * size + x;
            buffer[i] = alpha >= 1f ? c : Color32.Lerp(buffer[i], c, alpha);
        }

        static void Fill(int x0, int y0, int w, int h, Color color, float alpha)
        {
            var c = (Color32)color;
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++) Plot(x, y, c, alpha);
        }

        /// <summary>칸의 한 변에 선을 긋는다. gap 은 가운데를 비우는 비율이다 (출입구).</summary>
        static void EdgeLine(int x0, int y0, int ppc, EdgeDir dir, int thickness, float gap, Color color, float alpha)
        {
            var c = (Color32)color;
            int gapFrom = Mathf.RoundToInt(ppc * (0.5f - gap * 0.5f)), gapTo = Mathf.RoundToInt(ppc * (0.5f + gap * 0.5f));
            for (int t = 0; t < ppc; t++)
            {
                if (gap > 0f && t >= gapFrom && t < gapTo) continue;
                for (int k = 0; k < thickness; k++)
                {
                    switch (dir)
                    {
                        case EdgeDir.East: Plot(x0 + ppc - 1 - k, y0 + t, c, alpha); break;
                        case EdgeDir.West: Plot(x0 + k, y0 + t, c, alpha); break;
                        case EdgeDir.North: Plot(x0 + t, y0 + ppc - 1 - k, c, alpha); break;
                        default: Plot(x0 + t, y0 + k, c, alpha); break;
                    }
                }
            }
        }

        static void Disc(int cx, int cy, int r, Color color)
        {
            var c = (Color32)color;
            for (int y = -r; y <= r; y++)
                for (int x = -r; x <= r; x++)
                    if (x * x + y * y <= r * r) Plot(cx + x, cy + y, c, 1f);
        }

        static void Diamond(int cx, int cy, int r, Color color, Color outline)
        {
            var c = (Color32)color; var o = (Color32)outline;
            for (int y = -r - 1; y <= r + 1; y++)
                for (int x = -r - 1; x <= r + 1; x++)
                {
                    int m = Mathf.Abs(x) + Mathf.Abs(y);
                    if (m <= r) Plot(cx + x, cy + y, c, 1f);
                    else if (m == r + 1) Plot(cx + x, cy + y, o, 1f);
                }
        }
    }
}
