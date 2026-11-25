using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>조각의 바깥쪽 변이 어떤 상태인지.</summary>
    public enum EdgeKind
    {
        /// <summary>벽. 지나갈 수 없고 너머가 보이지 않는다. 조각이 자기 벽을 갖고 있다.</summary>
        Wall,
        /// <summary>가로막이. 지나갈 수 없지만 너머가 보인다 (선반, 난간, 울타리).</summary>
        Barrier,
        /// <summary>연결부. 정해진 유형의 출입구가 날 수 있다. 조각은 구멍만 비워 둔다.</summary>
        Socket,
        /// <summary>개방. 변 전체가 트여 있다.</summary>
        Open,
    }

    /// <summary>변이 향하는 쪽. 조각의 로컬 축 기준이다.</summary>
    public enum EdgeDir
    {
        East,   // +X
        North,  // +Z
        West,   // -X
        South,  // -Z
    }

    /// <summary>바깥쪽 변 하나의 값. 벽인 변은 적지 않는다 (적지 않으면 벽이다).</summary>
    [Serializable]
    public class ModuleEdge
    {
        [Tooltip("이 변이 붙은 칸. x = 가로, y = 층, z = 세로.")]
        public Vector3Int cell;
        public EdgeDir dir;
        public EdgeKind kind = EdgeKind.Open;
        [Tooltip("연결부일 때의 유형.")]
        public SocketType socket;
        [Tooltip("걷는 묶음. 조각 안에서 서로 걸어서 닿는 변끼리 같은 번호를 준다.")]
        public int walkGroup;
    }

    /// <summary>
    /// 맵 조각. 조각 프리팹의 뿌리에 붙인다.
    /// 조각이 차지하는 칸(발자국)과 바깥쪽 변의 값을 담고, 씬 화면에 규격을 그린다.
    /// 원점은 발자국 (0, 0, 0) 칸의 모서리, 바닥 높이다. 조각은 +X, +Z, 위쪽으로 뻗는다.
    /// 규격은 Docs/02_시스템/프로토타입-던전-생성.md "조각 제작 규격"에 있다.
    /// </summary>
    [DisallowMultipleComponent]
    public class MapModule : MonoBehaviour
    {
        [Tooltip("이 조각이 맞춘 격자 규격. 비어 있으면 기본값(칸 4 m, 층 4 m)을 쓴다.")]
        public MapGrid grid;

        [Tooltip("발자국. 조각이 차지하는 칸. x = 가로, y = 층, z = 세로.")]
        public List<Vector3Int> cells = new List<Vector3Int> { Vector3Int.zero };

        [Tooltip("벽이 아닌 바깥쪽 변.")]
        public List<ModuleEdge> edges = new List<ModuleEdge>();

        [Tooltip("위가 비어 있어서 위층 길(캣워크)을 얹을 수 있다.")]
        public bool allowUpperPath;

        [Tooltip("기준점. 눈에 띄어서 위치를 알게 해 주는 장소다.")]
        public bool isLandmark;

        public float CellSize => grid != null ? grid.cellSize : MapGrid.DefaultCellSize;
        public float LevelHeight => grid != null ? grid.levelHeight : MapGrid.DefaultLevelHeight;

        // ───────────────────────────────── 발자국

        public bool HasCell(Vector3Int c) => cells.Contains(c);

        public static Vector3Int Step(EdgeDir dir)
        {
            switch (dir)
            {
                case EdgeDir.East: return new Vector3Int(1, 0, 0);
                case EdgeDir.North: return new Vector3Int(0, 0, 1);
                case EdgeDir.West: return new Vector3Int(-1, 0, 0);
                default: return new Vector3Int(0, 0, -1);
            }
        }

        /// <summary>바깥쪽 변인지. 그 방향의 이웃 칸이 발자국에 없으면 바깥쪽이다.</summary>
        public bool IsOuterFace(Vector3Int cell, EdgeDir dir) => HasCell(cell) && !HasCell(cell + Step(dir));

        /// <summary>바깥쪽 변을 모두 돌려준다. 순서는 칸 목록, 방향(동·북·서·남) 순이다.</summary>
        public void GetOuterFaces(List<KeyValuePair<Vector3Int, EdgeDir>> result)
        {
            result.Clear();
            for (int i = 0; i < cells.Count; i++)
                for (int d = 0; d < 4; d++)
                    if (IsOuterFace(cells[i], (EdgeDir)d))
                        result.Add(new KeyValuePair<Vector3Int, EdgeDir>(cells[i], (EdgeDir)d));
        }

        /// <summary>발자국을 상자 모양으로 채운다. 변의 값 가운데 바깥쪽이 아니게 된 것은 지운다.</summary>
        public void FillBox(int sizeX, int levels, int sizeZ)
        {
            cells.Clear();
            for (int y = 0; y < Mathf.Max(1, levels); y++)
                for (int z = 0; z < Mathf.Max(1, sizeZ); z++)
                    for (int x = 0; x < Mathf.Max(1, sizeX); x++)
                        cells.Add(new Vector3Int(x, y, z));
            CleanEdges();
        }

        /// <summary>발자국을 감싸는 칸 범위. size 는 칸 수다.</summary>
        public void GetCellRange(out Vector3Int min, out Vector3Int size)
        {
            if (cells.Count == 0) { min = Vector3Int.zero; size = Vector3Int.zero; return; }
            Vector3Int lo = cells[0], hi = cells[0];
            for (int i = 1; i < cells.Count; i++)
            {
                lo = Vector3Int.Min(lo, cells[i]);
                hi = Vector3Int.Max(hi, cells[i]);
            }
            min = lo;
            size = hi - lo + Vector3Int.one;
        }

        // ───────────────────────────────── 변

        public ModuleEdge FindEdge(Vector3Int cell, EdgeDir dir)
        {
            for (int i = 0; i < edges.Count; i++)
                if (edges[i].cell == cell && edges[i].dir == dir) return edges[i];
            return null;
        }

        public EdgeKind KindAt(Vector3Int cell, EdgeDir dir)
        {
            var e = FindEdge(cell, dir);
            return e != null ? e.kind : EdgeKind.Wall;
        }

        /// <summary>변의 값을 적는다. 벽으로 적으면 목록에서 뺀다.</summary>
        public void SetEdge(Vector3Int cell, EdgeDir dir, EdgeKind kind, SocketType socket = null, int walkGroup = 0)
        {
            var e = FindEdge(cell, dir);
            if (kind == EdgeKind.Wall)
            {
                if (e != null) edges.Remove(e);
                return;
            }
            if (e == null)
            {
                e = new ModuleEdge { cell = cell, dir = dir };
                edges.Add(e);
            }
            e.kind = kind;
            e.socket = kind == EdgeKind.Socket ? socket : null;
            e.walkGroup = walkGroup;
        }

        /// <summary>바깥쪽 변이 아닌 항목, 벽으로 적힌 항목, 겹친 항목을 지운다. 지운 수를 돌려준다.</summary>
        public int CleanEdges()
        {
            int removed = 0;
            for (int i = edges.Count - 1; i >= 0; i--)
            {
                var e = edges[i];
                bool bad = e.kind == EdgeKind.Wall || !IsOuterFace(e.cell, e.dir);
                for (int j = 0; j < i && !bad; j++)
                    if (edges[j].cell == e.cell && edges[j].dir == e.dir) bad = true;
                if (bad) { edges.RemoveAt(i); removed++; }
            }
            return removed;
        }

        // ───────────────────────────────── 좌표 (조각의 로컬 좌표)

        /// <summary>칸의 가장 작은 모서리. 바닥 높이다.</summary>
        public Vector3 CellMin(Vector3Int c) => new Vector3(c.x * CellSize, c.y * LevelHeight, c.z * CellSize);

        public Vector3 CellCenterOnFloor(Vector3Int c) => CellMin(c) + new Vector3(CellSize * 0.5f, 0f, CellSize * 0.5f);

        /// <summary>
        /// 변의 틀. center 는 변의 가운데(바닥 높이), along 은 변을 따라가는 방향, outward 는 조각 바깥을 향하는 방향이다.
        /// </summary>
        public void GetEdgeFrame(Vector3Int cell, EdgeDir dir, out Vector3 center, out Vector3 along, out Vector3 outward)
        {
            var step = Step(dir);
            outward = new Vector3(step.x, 0f, step.z);
            along = new Vector3(-outward.z, 0f, outward.x);
            center = CellCenterOnFloor(cell) + outward * (CellSize * 0.5f);
        }

        /// <summary>발자국을 감싸는 상자 (로컬 좌표). 높이는 층 수만큼이다.</summary>
        public Bounds GetFootprintBounds()
        {
            GetCellRange(out var min, out var size);
            var lo = CellMin(min);
            var ext = new Vector3(size.x * CellSize, size.y * LevelHeight, size.z * CellSize);
            return new Bounds(lo + ext * 0.5f, ext);
        }

        // ───────────────────────────────── 씬 화면 표시

        static readonly Color CellColor = new Color(1f, 1f, 1f, 0.35f);
        static readonly Color WallColor = new Color(0.55f, 0.55f, 0.55f, 0.9f);
        static readonly Color BarrierColor = new Color(1f, 0.6f, 0.1f, 0.95f);
        static readonly Color OpenColor = new Color(0.2f, 0.95f, 0.3f, 0.95f);
        static readonly Color MissingSocketColor = new Color(1f, 0.1f, 0.6f, 1f);

        void OnDrawGizmos()
        {
            if (cells == null || cells.Count == 0) return;
            Gizmos.matrix = transform.localToWorldMatrix;
            float cs = CellSize, lh = LevelHeight;

            // 칸: 바닥 테두리
            Gizmos.color = CellColor;
            for (int i = 0; i < cells.Count; i++)
            {
                var m = CellMin(cells[i]);
                Gizmos.DrawWireCube(m + new Vector3(cs * 0.5f, 0.01f, cs * 0.5f), new Vector3(cs, 0.02f, cs));
            }

            // 바깥쪽 변
            for (int i = 0; i < cells.Count; i++)
            {
                for (int d = 0; d < 4; d++)
                {
                    var cell = cells[i];
                    var dir = (EdgeDir)d;
                    if (!IsOuterFace(cell, dir)) continue;
                    GetEdgeFrame(cell, dir, out var center, out var along, out var outward);
                    var a = center - along * (cs * 0.5f);
                    var b = center + along * (cs * 0.5f);
                    var e = FindEdge(cell, dir);
                    var kind = e != null ? e.kind : EdgeKind.Wall;

                    switch (kind)
                    {
                        case EdgeKind.Wall:
                            Gizmos.color = WallColor;
                            DrawRect(a, b, lh * 0.6f);
                            Gizmos.DrawLine(a, b + Vector3.up * (lh * 0.6f));
                            break;
                        case EdgeKind.Barrier:
                            Gizmos.color = BarrierColor;
                            DrawRect(a, b, 1.1f);
                            Gizmos.DrawLine(a + Vector3.up * 0.55f, b + Vector3.up * 0.55f);
                            break;
                        case EdgeKind.Open:
                            Gizmos.color = OpenColor;
                            Gizmos.DrawLine(a, b);
                            Gizmos.DrawLine(a + Vector3.up * 0.05f, b + Vector3.up * 0.05f);
                            Gizmos.DrawLine(center, center + outward * 0.8f);
                            break;
                        case EdgeKind.Socket:
                            var socket = e.socket;
                            Gizmos.color = socket != null ? socket.gizmoColor : MissingSocketColor;
                            float w = socket != null ? socket.width : 1.5f;
                            float h = socket != null ? socket.height : 2.3f;
                            // 구멍의 규격
                            DrawRect(center - along * (w * 0.5f), center + along * (w * 0.5f), h);
                            // 구멍 옆은 벽
                            Gizmos.DrawLine(a, center - along * (w * 0.5f));
                            Gizmos.DrawLine(center + along * (w * 0.5f), b);
                            Gizmos.DrawLine(center + Vector3.up * 0.1f, center + Vector3.up * 0.1f + outward * 0.8f);
                            break;
                    }
                }
            }
        }

        static void DrawRect(Vector3 a, Vector3 b, float height)
        {
            var up = Vector3.up * height;
            Gizmos.DrawLine(a, b);
            Gizmos.DrawLine(a, a + up);
            Gizmos.DrawLine(b, b + up);
            Gizmos.DrawLine(a + up, b + up);
        }
    }
}
