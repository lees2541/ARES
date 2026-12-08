using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using DungeonProto.TileGen.Core;

namespace DungeonProto.TileGen.EditorTools
{
    /// <summary>
    /// 조각 검사 도구. 조각 프리팹이 공통 규격(칸 4 m, 문 자리의 위치와 방향, 상자 밖으로 나가지 않기)을 지키는지 본다.
    /// 조각을 넘기기 전에 메뉴 Tools > Dungeon Prototype > Tile Gen > Validate 로 돌린다.
    /// "오류"는 생성기가 조각을 잘못 붙이게 만드는 것이고, "주의"는 규칙에서 벗어났지만 생성은 되는 것이다.
    /// </summary>
    public static class TileValidator
    {
        public const string TileFolder = "Assets/Prototype/Prefabs/TileGen";
        const float Tolerance = 0.02f;
        /// <summary>바닥판은 높이 0 아래로 이만큼까지 내려가도 된다.</summary>
        const float FloorDepth = 1f;

        [MenuItem("Tools/Dungeon Prototype/Tile Gen/Validate Selected Tiles")]
        public static void ValidateSelectedMenu()
        {
            var tiles = new List<DungeonTile>();
            foreach (GameObject go in Selection.gameObjects)
            {
                DungeonTile tile = go.GetComponent<DungeonTile>();
                if (tile != null) tiles.Add(tile);
            }
            if (tiles.Count == 0) { Debug.LogWarning("[TileGen] 조각(DungeonTile)이 붙은 프리팹이나 오브젝트를 고른 뒤 실행한다."); return; }
            Debug.Log(Report(tiles));
        }

        [MenuItem("Tools/Dungeon Prototype/Tile Gen/Validate All Tiles")]
        public static void ValidateAllMenu() => Debug.Log(ValidateAll());

        /// <summary>조각 폴더의 조각을 전부 검사하고 결과를 글로 돌려준다.</summary>
        public static string ValidateAll()
        {
            var tiles = new List<DungeonTile>();
            if (AssetDatabase.IsValidFolder(TileFolder))
            {
                foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { TileFolder }))
                {
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                    DungeonTile tile = go != null ? go.GetComponent<DungeonTile>() : null;
                    if (tile != null) tiles.Add(tile);
                }
            }
            return Report(tiles);
        }

        static string Report(List<DungeonTile> tiles)
        {
            var sb = new StringBuilder();
            int errors = 0, warnings = 0, clean = 0;
            foreach (DungeonTile tile in tiles)
            {
                List<string> problems = Validate(tile);
                if (problems.Count == 0) { clean++; continue; }
                foreach (string p in problems)
                {
                    if (p.StartsWith("오류")) errors++; else warnings++;
                    sb.AppendLine($"  {tile.name}: {p}");
                }
            }
            sb.Insert(0, $"[TileGen] 조각 검사: {tiles.Count}개 중 문제 없음 {clean}개, 오류 {errors}건, 주의 {warnings}건\n");
            return sb.ToString();
        }

        /// <summary>조각 하나를 검사한다. 문제마다 "오류: …" 또는 "주의: …" 한 줄을 돌려준다.</summary>
        public static List<string> Validate(DungeonTile tile)
        {
            var problems = new List<string>();
            Transform root = tile.transform;
            Vector3 size = tile.Size;

            if (tile.cells.x < 1 || tile.cells.y < 1 || tile.cells.z < 1)
                problems.Add("오류: 칸 수는 1 이상이어야 한다.");

            // 프리팹 에셋의 뿌리는 위치와 회전이 0, 크기가 1 이어야 한다 (씬에 놓인 조각은 생성기가 옮긴 것이라 보지 않는다)
            if (PrefabUtility.IsPartOfPrefabAsset(tile))
            {
                if (root.localPosition != Vector3.zero || root.localRotation != Quaternion.identity || root.localScale != Vector3.one)
                    problems.Add("오류: 뿌리 오브젝트의 위치와 회전은 0, 크기는 1 이어야 한다.");
            }

            if (tile.kind == TileKind.Room && (tile.cells.x < 2 || tile.cells.z < 2))
                problems.Add("주의: 방은 2 x 2칸부터 만든다. 1칸짜리는 통로와 미로 모듈에만 쓴다.");

            TileDoorway[] doors = tile.Doorways;
            if (doors.Length == 0) problems.Add("오류: 문 자리가 없다.");

            for (int i = 0; i < doors.Length; i++)
            {
                TileDoorway door = doors[i];
                string who = $"문 자리 {i + 1} ({door.name})";
                if (door.socket == null) problems.Add($"오류: {who}에 소켓이 없다.");

                Vector3 f = root.InverseTransformDirection(door.transform.forward);
                float along = Mathf.Max(Mathf.Abs(f.x), Mathf.Abs(f.z));
                if (along < 0.999f) { problems.Add($"오류: {who}의 파란 축(Z)이 조각의 네 변 중 하나를 똑바로 향해야 한다."); continue; }

                Vector3 p = door.LocalPositionIn(root);
                int dir = door.DirectionIn(root);

                // 바깥 면 위에 있는지
                float face = dir == 0 ? size.z : dir == 1 ? size.x : 0f;
                float onAxis = (dir == 0 || dir == 2) ? p.z : p.x;
                if (Mathf.Abs(onAxis - face) > Tolerance)
                    problems.Add($"오류: {who}는 조각의 바깥 면 위에 있어야 하고 바깥을 향해야 한다 (지금은 면에서 {Mathf.Abs(onAxis - face):0.##} m 떨어져 있다).");

                // 칸 변의 가운데인지: (k + 0.5) x 4 m
                float side = (dir == 0 || dir == 2) ? p.x : p.z;
                float sideLength = (dir == 0 || dir == 2) ? size.x : size.z;
                float cell = side / TileStandard.CellSize - 0.5f;
                if (Mathf.Abs(cell - Mathf.Round(cell)) * TileStandard.CellSize > Tolerance || side < 0f || side > sideLength)
                    problems.Add($"오류: {who}는 칸 변의 가운데에 있어야 한다 (변을 따라 2, 6, 10 … m 자리. 지금은 {side:0.##} m).");

                // 높이: 층의 바닥
                float level = p.y / TileStandard.LevelHeight;
                if (Mathf.Abs(level - Mathf.Round(level)) * TileStandard.LevelHeight > Tolerance || p.y < -Tolerance || p.y > size.y - TileStandard.LevelHeight + Tolerance)
                    problems.Add($"오류: {who}의 높이는 층의 바닥이어야 한다 (0, 4, 8 … m. 지금은 {p.y:0.##} m).");

                for (int j = 0; j < i; j++)
                    if (doors[j].DirectionIn(root) == dir && (doors[j].LocalPositionIn(root) - p).sqrMagnitude < Tolerance * Tolerance)
                        problems.Add($"오류: {who}가 문 자리 {j + 1}과 같은 자리에 있다.");
            }

            // 내용물이 상자 밖으로 나가지 않는지. 꺼 둔 오브젝트(막음, 후보 소품)도 본다
            var min = new Vector3(-Tolerance, -FloorDepth, -Tolerance);
            var max = new Vector3(size.x + Tolerance, size.y + Tolerance, size.z + Tolerance);
            int outside = 0;
            string firstOutside = "";
            foreach (MeshFilter mf in tile.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                if (Inside(root, mf.transform, mf.sharedMesh.bounds, min, max)) continue;
                if (outside++ == 0) firstOutside = mf.name;
            }
            foreach (BoxCollider box in tile.GetComponentsInChildren<BoxCollider>(true))
            {
                if (Inside(root, box.transform, new Bounds(box.center, box.size), min, max)) continue;
                if (outside++ == 0) firstOutside = box.name;
            }
            if (outside > 0)
                problems.Add($"오류: 내용물 {outside}개가 조각의 상자({size.x} x {size.y} x {size.z} m) 밖으로 나갔다 (예: {firstOutside}). 생성기는 상자로만 겹침을 판정한다.");

            if (tile.GetComponentsInChildren<Collider>(true).Length == 0)
                problems.Add("주의: 콜라이더가 없다. 걷는 바닥과 벽에 콜라이더를 넣는다.");

            return problems;
        }

        static bool Inside(Transform root, Transform t, Bounds local, Vector3 min, Vector3 max)
        {
            Matrix4x4 m = root.worldToLocalMatrix * t.localToWorldMatrix;
            Vector3 c = local.center, e = local.extents;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    c.x + ((i & 1) == 0 ? -e.x : e.x),
                    c.y + ((i & 2) == 0 ? -e.y : e.y),
                    c.z + ((i & 4) == 0 ? -e.z : e.z));
                Vector3 p = m.MultiplyPoint3x4(corner);
                if (p.x < min.x || p.y < min.y || p.z < min.z || p.x > max.x || p.y > max.y || p.z > max.z) return false;
            }
            return true;
        }
    }
}
