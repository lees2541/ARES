using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonProto.MapGen.EditorTools
{
    /// <summary>
    /// 맵 생성 프로토타입이 쓰는 공용 에셋(격자 규격, 연결부 유형)의 자리와, 조각 틀을 만드는 기능.
    /// 메뉴: Tools > Dungeon Prototype > Map Gen
    /// </summary>
    public static class MapGenAssets
    {
        public const string MenuRoot = "Tools/Dungeon Prototype/Map Gen/";
        public const string SettingsFolder = "Assets/Prototype/Settings/MapGen";
        public const string PrefabFolder = "Assets/Prototype/Prefabs/MapGen";
        public const string GridPath = SettingsFolder + "/MapGrid.asset";
        public const string NarrowDoorPath = SettingsFolder + "/Socket_NarrowDoor.asset";
        public const string WideDoorPath = SettingsFolder + "/Socket_WideDoor.asset";
        public const string CatwalkPath = SettingsFolder + "/Socket_Catwalk.asset";
        public const string PassagePath = SettingsFolder + "/Socket_Passage.asset";

        /// <summary>공용 격자 규격. 없으면 만든다.</summary>
        public static MapGrid Grid
        {
            get
            {
                var grid = AssetDatabase.LoadAssetAtPath<MapGrid>(GridPath);
                if (grid == null) { EnsureDefaults(); grid = AssetDatabase.LoadAssetAtPath<MapGrid>(GridPath); }
                return grid;
            }
        }

        public static SocketType NarrowDoor => LoadSocket(NarrowDoorPath);
        public static SocketType WideDoor => LoadSocket(WideDoorPath);
        public static SocketType Catwalk => LoadSocket(CatwalkPath);
        public static SocketType Passage => LoadSocket(PassagePath);

        static SocketType LoadSocket(string path)
        {
            var s = AssetDatabase.LoadAssetAtPath<SocketType>(path);
            if (s == null) { EnsureDefaults(); s = AssetDatabase.LoadAssetAtPath<SocketType>(path); }
            return s;
        }

        /// <summary>프로젝트에 있는 연결부 유형 전부. 폭이 좁은 것부터.</summary>
        public static List<SocketType> AllSocketTypes()
        {
            return AssetDatabase.FindAssets("t:SocketType")
                .Select(g => AssetDatabase.LoadAssetAtPath<SocketType>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(s => s != null)
                .OrderBy(s => s.width).ThenBy(s => s.name)
                .ToList();
        }

        /// <summary>폴더가 없으면 위에서부터 차례로 만든다.</summary>
        public static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            var parts = folder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        /// <summary>격자 규격과 연결부 유형 두 가지를 기본값으로 만든다. 이미 있는 것은 건드리지 않는다.</summary>
        [MenuItem(MenuRoot + "Create Default Assets")]
        public static string EnsureDefaults()
        {
            EnsureFolder(SettingsFolder);
            var created = new List<string>();

            if (AssetDatabase.LoadAssetAtPath<MapGrid>(GridPath) == null)
            {
                AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<MapGrid>(), GridPath);
                created.Add(GridPath);
            }
            // 구멍 크기는 임시 값이다. SciFi 팩의 문 달린 벽(외문 1.52 × 2.32 m, 양문 2.9 × 2.32 m)에 맞췄다.
            if (AssetDatabase.LoadAssetAtPath<SocketType>(NarrowDoorPath) == null)
            {
                var s = ScriptableObject.CreateInstance<SocketType>();
                s.label = "좁은 문"; s.width = 1.5f; s.height = 2.3f; s.gizmoColor = new Color(0.2f, 0.7f, 1f);
                AssetDatabase.CreateAsset(s, NarrowDoorPath);
                created.Add(NarrowDoorPath);
            }
            if (AssetDatabase.LoadAssetAtPath<SocketType>(WideDoorPath) == null)
            {
                var s = ScriptableObject.CreateInstance<SocketType>();
                s.label = "넓은 문"; s.width = 2.9f; s.height = 2.3f; s.gizmoColor = new Color(0.4f, 0.4f, 1f);
                AssetDatabase.CreateAsset(s, WideDoorPath);
                created.Add(WideDoorPath);
            }
            // 위층 길(캣워크)의 끝. 캣워크는 폭이 2 m라 4 m 변 전체가 아니라 가운데만 이어진다.
            if (AssetDatabase.LoadAssetAtPath<SocketType>(CatwalkPath) == null)
            {
                var s = ScriptableObject.CreateInstance<SocketType>();
                s.label = "윗길"; s.width = 1.6f; s.height = 2.2f; s.gizmoColor = new Color(1f, 0.75f, 0.2f);
                AssetDatabase.CreateAsset(s, CatwalkPath);
                created.Add(CatwalkPath);
            }
            // 칸막이 벽에 난 통로. 2 m 폭의 벽 판 하나를 뺀 구멍이다. 좁은 문과도 이어진다.
            if (AssetDatabase.LoadAssetAtPath<SocketType>(PassagePath) == null)
            {
                var s = ScriptableObject.CreateInstance<SocketType>();
                s.label = "통로"; s.width = 2f; s.height = 2.6f; s.gizmoColor = new Color(0.3f, 0.9f, 0.9f);
                var narrow = AssetDatabase.LoadAssetAtPath<SocketType>(NarrowDoorPath);
                if (narrow != null) s.alsoMatches.Add(narrow);
                AssetDatabase.CreateAsset(s, PassagePath);
                created.Add(PassagePath);
            }
            if (created.Count > 0) AssetDatabase.SaveAssets();
            string msg = created.Count == 0 ? "기본 에셋이 이미 있습니다." : "만든 에셋: " + string.Join(", ", created);
            Debug.Log("[MapGen] " + msg);
            return msg;
        }

        /// <summary>
        /// 조각 틀을 만든다. MapModule 이 붙은 빈 프리팹이고, 발자국은 상자 모양, 변은 전부 벽이다.
        /// 열려 있는 씬은 건드리지 않는다. 만든 프리팹의 경로를 돌려준다.
        /// </summary>
        public static string CreateModulePrefab(string folder, string name, int sizeX, int levels, int sizeZ)
        {
            EnsureFolder(folder);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name + ".prefab");
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var go = new GameObject(name);
                SceneManager.MoveGameObjectToScene(go, scene);
                var module = go.AddComponent<MapModule>();
                module.grid = Grid;
                module.FillBox(sizeX, levels, sizeZ);
                PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
            return path;
        }

        [MenuItem(MenuRoot + "New Module...")]
        static void OpenNewModuleWindow() => NewModuleWindow.Open();
    }

    /// <summary>조각 틀 만들기 창. 이름과 칸 수를 넣으면 빈 조각 프리팹을 만든다.</summary>
    public class NewModuleWindow : EditorWindow
    {
        string moduleName = "Module_New";
        string folder = MapGenAssets.PrefabFolder;
        int sizeX = 2, sizeZ = 2, levels = 1;

        public static void Open()
        {
            var w = GetWindow<NewModuleWindow>(true, "새 맵 조각");
            w.minSize = new Vector2(380f, 190f);
        }

        void OnGUI()
        {
            var grid = MapGenAssets.Grid;
            EditorGUILayout.HelpBox(
                $"칸 {grid.cellSize:0.##} m, 층 {grid.levelHeight:0.##} m. 방은 2 × 2칸부터 만들고, 1칸짜리는 복도 같은 통로에만 씁니다.",
                MessageType.Info);
            moduleName = EditorGUILayout.TextField("이름", moduleName);
            folder = EditorGUILayout.TextField("폴더", folder);
            sizeX = Mathf.Max(1, EditorGUILayout.IntField("가로 칸 수 (X)", sizeX));
            sizeZ = Mathf.Max(1, EditorGUILayout.IntField("세로 칸 수 (Z)", sizeZ));
            levels = Mathf.Max(1, EditorGUILayout.IntField("층 수", levels));
            EditorGUILayout.LabelField("크기", $"{sizeX * grid.cellSize:0.##} × {sizeZ * grid.cellSize:0.##} m, 높이 {levels * grid.levelHeight:0.##} m");

            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(moduleName) || !folder.StartsWith("Assets/")))
            {
                if (GUILayout.Button("조각 틀 만들기"))
                {
                    string path = MapGenAssets.CreateModulePrefab(folder, moduleName.Trim(), sizeX, levels, sizeZ);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    Selection.activeObject = prefab;
                    EditorGUIUtility.PingObject(prefab);
                    Debug.Log("[MapGen] 조각 틀을 만들었습니다: " + path + " (프리팹을 열어 바닥과 벽을 넣고, 씬 화면의 점을 눌러 변의 값을 정합니다)");
                }
            }
        }
    }
}
