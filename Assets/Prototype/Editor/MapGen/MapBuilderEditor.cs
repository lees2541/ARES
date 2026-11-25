using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DungeonProto.MapGen.EditorTools
{
    /// <summary>MapBuilder 의 인스펙터. Generate / New Seed / Clear 버튼과 마지막으로 지은 지형의 값을 보여 준다.</summary>
    [CustomEditor(typeof(MapBuilder))]
    public class MapBuilderEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var builder = (MapBuilder)target;
            if (builder.settings == null)
            {
                EditorGUILayout.HelpBox("던전 설정(Settings)을 연결하세요. 그레이박스 설정은 Tools > Dungeon Prototype > Map Gen > Build Greybox Set 으로 만듭니다.", MessageType.Warning);
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("시드", builder.settings.seed.ToString());
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Generate")) Run(builder, false);
                if (GUILayout.Button("New Seed")) Run(builder, true);
                if (GUILayout.Button("Clear"))
                {
                    builder.Clear();
                    MarkDirty(builder);
                }
            }

            var layout = builder.LastLayout;
            if (layout == null)
            {
                EditorGUILayout.HelpBox("Generate 를 누르면 설정의 시드로 맵을 만들어 씬에 짓습니다. 그대로 씬을 저장하면 맵도 함께 저장됩니다 (Play 하면 다시 만듭니다).", MessageType.Info);
                return;
            }
            EditorGUILayout.HelpBox(layout.Describe() + $"\n짓기 {builder.LastBuildMs:0} ms", layout.Valid ? MessageType.Info : MessageType.Warning);
        }

        static void Run(MapBuilder builder, bool newSeed)
        {
            if (newSeed)
            {
                Undo.RecordObject(builder.settings, "새 시드");
                builder.settings.seed = Random.Range(1, 999999);
                EditorUtility.SetDirty(builder.settings);
            }
            builder.Generate();
            MarkDirty(builder);
        }

        static void MarkDirty(MapBuilder builder)
        {
            if (!Application.isPlaying) EditorSceneManager.MarkSceneDirty(builder.gameObject.scene);
        }
    }
}
