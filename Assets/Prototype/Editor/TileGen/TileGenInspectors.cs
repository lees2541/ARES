using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DungeonProto.TileGen.EditorTools
{
    /// <summary>생성기 인스펙터에 생성, 새 시드, 지우기 버튼을 단다.</summary>
    [CustomEditor(typeof(TileDungeonGenerator))]
    public class TileDungeonGeneratorEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var gen = (TileDungeonGenerator)target;
            EditorGUILayout.Space();
            if (!string.IsNullOrEmpty(gen.LastSummary)) EditorGUILayout.HelpBox(gen.LastSummary, MessageType.None);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Generate")) Regenerate(gen, gen.seed);
                if (GUILayout.Button("New Seed")) Regenerate(gen, new System.Random().Next(1, 999999));
                if (GUILayout.Button("Clear"))
                {
                    gen.Clear();
                    MarkDirty(gen);
                }
            }
        }

        static void Regenerate(TileDungeonGenerator gen, int seed)
        {
            Undo.RecordObject(gen, "Tile Gen Seed");
            bool keep = gen.randomizeSeed;
            gen.randomizeSeed = false; // 버튼으로 고른 시드를 그대로 쓴다
            gen.seed = seed;
            gen.Generate();
            gen.randomizeSeed = keep;
            MarkDirty(gen);
        }

        static void MarkDirty(TileDungeonGenerator gen)
        {
            if (Application.isPlaying) return;
            EditorUtility.SetDirty(gen);
            EditorSceneManager.MarkSceneDirty(gen.gameObject.scene);
        }
    }

    /// <summary>조각 인스펙터에 검사 결과를 보여 준다.</summary>
    [CustomEditor(typeof(DungeonTile))]
    public class DungeonTileEditor : Editor
    {
        List<string> problems;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var tile = (DungeonTile)target;
            EditorGUILayout.Space();
            Vector3 size = tile.Size;
            EditorGUILayout.LabelField($"크기 {size.x} x {size.y} x {size.z} m, 문 자리 {tile.Doorways.Length}개", EditorStyles.miniLabel);
            if (GUILayout.Button("조각 검사")) problems = TileValidator.Validate(tile);
            if (problems == null) return;
            if (problems.Count == 0) EditorGUILayout.HelpBox("문제가 없다.", MessageType.Info);
            foreach (string p in problems)
                EditorGUILayout.HelpBox(p, p.StartsWith("오류") ? MessageType.Error : MessageType.Warning);
        }
    }
}
