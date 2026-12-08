using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DungeonProto.TileGen.Core;

namespace DungeonProto.TileGen.EditorTools
{
    /// <summary>
    /// 한 번에 돌리는 확인 절차. 그레이박스 세트를 만들고, 조각을 검사하고, 시드 묶음 시험을 돌리고,
    /// 시험 씬에서 맵을 하나 만들어 위에서 본 그림을 저장한다. 결과는 프로젝트의 Logs/TileGen/ 에 남는다 (Git 에 올라가지 않는다. Temp 는 에디터가 끝날 때 지워져서 쓰지 않는다).
    /// 창 없는 에디터에서는 -executeMethod DungeonProto.TileGen.EditorTools.TileGenVerify.RunFromCommandLine 으로 부른다.
    /// </summary>
    public static class TileGenVerify
    {
        public const string OutputFolder = "Logs/TileGen";

        [MenuItem("Tools/Dungeon Prototype/Tile Gen/Run Full Check")]
        public static void RunMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Debug.Log(RunAll());
        }

        public static void RunFromCommandLine()
        {
            int code = 0;
            try
            {
                string report = RunAll();
                Debug.Log(report);
                // 조각 검사의 요약 줄에는 언제나 "오류 0건"이 있으므로, 문제 줄의 "오류:"만 센다
                if (report.Contains("문제:") || report.Contains("오류:")) code = 2;
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                code = 1;
            }
            EditorApplication.Exit(code);
        }

        public static string RunAll()
        {
            Directory.CreateDirectory(OutputFolder);
            var sb = new StringBuilder();
            sb.AppendLine(TileGenGreybox.Build());
            sb.AppendLine(TileValidator.ValidateAll());

            var flow = AssetDatabase.LoadAssetAtPath<DungeonFlow>(TileGenGreybox.SampleFlowPath);
            sb.AppendLine(TileGenBatchTest.Run(flow, 200));

            sb.AppendLine(TileGenGreybox.CreateTestScene());
            var gen = Object.FindAnyObjectByType<TileDungeonGenerator>();
            foreach (int seed in new[] { 3, 7 })
            {
                gen.seed = seed;
                if (!gen.Generate()) { sb.AppendLine($"문제: 시드 {seed}로 씬에 맵을 만들지 못했다."); continue; }
                sb.AppendLine("  " + gen.LastSummary);
                sb.AppendLine(CheckScene(gen));
                foreach (string path in CaptureTopDown(gen, $"{OutputFolder}/seed{seed}"))
                    sb.AppendLine("  그림: " + path);
            }
            string inside = CaptureFromSpawn(gen, $"{OutputFolder}/seed{gen.seed}_inside.png");
            if (inside != null) sb.AppendLine("  그림: " + inside);

            // 시험 씬은 비운 채로 저장한다. 맵은 플레이를 시작할 때 만든다
            gen.Clear();
            gen.seed = 3;
            EditorSceneManager.SaveScene(gen.gameObject.scene);

            string report = sb.ToString();
            File.WriteAllText($"{OutputFolder}/report.txt", report, Encoding.UTF8);
            return report;
        }

        /// <summary>씬에 놓인 결과가 지형 계산과 맞는지 본다: 이어진 문 자리끼리 같은 자리에서 마주 보는지.</summary>
        static string CheckScene(TileDungeonGenerator gen)
        {
            int connected = 0, wrong = 0, blocked = 0;
            foreach (DungeonTile tile in gen.Tiles)
            {
                foreach (TileDoorway door in tile.Doorways)
                {
                    if (!door.Connected) { blocked++; continue; }
                    connected++;
                    TileDoorway other = door.ConnectedTo;
                    bool samePlace = (door.transform.position - other.transform.position).magnitude < 0.02f;
                    bool facing = Vector3.Dot(door.transform.forward, other.transform.forward) < -0.999f;
                    if (!samePlace || !facing) wrong++;
                }
            }
            string head = wrong == 0 ? "  씬 확인" : "  문제: 씬 확인";
            return $"{head}: 조각 {gen.Tiles.Count}, 이어진 문 자리 {connected}, 막은 문 자리 {blocked}, 어긋난 이음 {wrong}";
        }

        /// <summary>포탈로만 이어지는 덩어리마다 위에서 내려다본 그림을 저장한다.</summary>
        public static List<string> CaptureTopDown(TileDungeonGenerator gen, string pathPrefix, int longSide = 2048)
        {
            var saved = new List<string>();
            DungeonLayout layout = gen.LastLayout;
            if (layout == null) return saved;

            var islands = new SortedDictionary<int, Bounds>();
            for (int i = 0; i < layout.tiles.Count; i++)
            {
                DungeonTile tile = gen.Tiles[i];
                Vector3 size = tile.Size;
                var b = new Bounds(tile.transform.TransformPoint(size * 0.5f), Vector3.zero);
                b.Encapsulate(tile.transform.TransformPoint(Vector3.zero));
                b.Encapsulate(tile.transform.TransformPoint(size));
                int island = layout.tiles[i].island;
                if (islands.TryGetValue(island, out Bounds all)) { all.Encapsulate(b); islands[island] = all; }
                else islands[island] = b;
            }

            foreach (KeyValuePair<int, Bounds> pair in islands)
            {
                Bounds b = pair.Value;
                float margin = 4f;
                float width = b.size.x + margin * 2f, depth = b.size.z + margin * 2f;
                int w = width >= depth ? longSide : Mathf.Max(256, Mathf.RoundToInt(longSide * width / depth));
                int h = depth >= width ? longSide : Mathf.Max(256, Mathf.RoundToInt(longSide * depth / width));

                var camGo = new GameObject("TileGenCaptureCamera");
                try
                {
                    var cam = camGo.AddComponent<Camera>();
                    cam.orthographic = true;
                    cam.orthographicSize = Mathf.Max(depth * 0.5f, width * 0.5f * h / w);
                    cam.transform.SetPositionAndRotation(new Vector3(b.center.x, b.max.y + 50f, b.center.z), Quaternion.Euler(90f, 0f, 0f));
                    cam.nearClipPlane = 1f;
                    cam.farClipPlane = 200f;
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.08f, 0.09f, 0.11f);
                    string path = $"{pathPrefix}_top{pair.Key}.png";
                    Render(cam, w, h, path);
                    saved.Add(path);
                }
                finally
                {
                    Object.DestroyImmediate(camGo);
                }
            }
            return saved;
        }

        /// <summary>플레이어 시작 자리에서 사람 눈높이로 본 그림을 저장한다.</summary>
        public static string CaptureFromSpawn(TileDungeonGenerator gen, string path)
        {
            SpawnMarker spawn = null;
            foreach (SpawnMarker m in gen.GetComponentsInChildren<SpawnMarker>())
                if (m.kind == SpawnKind.PlayerSpawn) { spawn = m; break; }
            if (spawn == null) return null;

            var camGo = new GameObject("TileGenCaptureCamera");
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = 75f;
                cam.nearClipPlane = 0.05f;
                // 방의 뒤쪽 구석에서 문 쪽을 본다
                cam.transform.SetPositionAndRotation(spawn.transform.position + Vector3.up * 1.65f - spawn.transform.forward * 4f - spawn.transform.right * 3f,
                    Quaternion.LookRotation(spawn.transform.forward * 5f + spawn.transform.right * 2f + Vector3.down * 0.4f));
                Render(cam, 1600, 900, path);
                return path;
            }
            finally
            {
                Object.DestroyImmediate(camGo);
            }
        }

        static void Render(Camera cam, int width, int height, string path)
        {
            var rt = new RenderTexture(width, height, 24);
            RenderTexture previous = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                // 두 번 그린다. 맵을 만든 직후의 첫 그림에는 재질의 색이 아직 넘어가지 않아
                // 구역의 바닥 색이 뒤섞여 나왔다 (URP, 창 없는 에디터에서 확인)
                cam.Render();
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = previous;
                rt.Release();
                Object.DestroyImmediate(rt);
            }
        }
    }
}
