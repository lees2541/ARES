using System.IO;
using DungeonProto.DungeonGen.Layout;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>
    /// 생성한 던전을 고른 씬에 가져온다 (관리 창의 "씬에 가져오기" 탭이 부른다).
    ///
    /// 만든 맵은 씬 파일에 저장하지 않는다. 그래서 누가 가져와도 Git 에 올라가지 않는다.
    /// 대신 "어느 씬에, 어느 던전을, 어느 시드로" 가져왔는지를 UserSettings/DungeonGenImport.json 에 적어 두고
    /// (이 폴더도 Git 에 올라가지 않는다) 그 씬을 열 때마다 같은 시드로 다시 만든다.
    /// 그 씬에서 Play 를 누르면 같은 맵을 다시 만들고, 시작 지점에 확인용 1인칭 이동(<see cref="DungeonWalker"/>)을 놓는다.
    /// </summary>
    [InitializeOnLoad]
    public static class DungeonSceneImport
    {
        [System.Serializable]
        class State
        {
            public string sceneGuid = "";
            public string dungeonGuid = "";
            public int seed;
            public bool tintFloors = true;
        }

        const string StateFile = "UserSettings/DungeonGenImport.json";
        const HideFlags UnsavedFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

        static State state = new State();

        /// <summary>가장 최근에 만든 배치의 결과. 스크립트를 다시 컴파일하면 비워진다.</summary>
        public static LayoutResult LastResult { get; private set; }
        /// <summary>가장 최근에 읽은 던전의 조각 표 (구역 이름, 읽으며 알게 된 것).</summary>
        public static DungeonLayoutSource LastSource { get; private set; }

        static DungeonSceneImport()
        {
            Load();
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosing += OnSceneClosing;
            if (!Application.isBatchMode) RestoreOnNextTick();
        }

        // ───────── 지금 상태 ─────────

        public static bool HasImport => !string.IsNullOrEmpty(state.sceneGuid) && !string.IsNullOrEmpty(state.dungeonGuid);
        public static string ScenePath => string.IsNullOrEmpty(state.sceneGuid) ? "" : AssetDatabase.GUIDToAssetPath(state.sceneGuid);
        public static int Seed => state.seed;
        public static bool TintFloors => state.tintFloors;

        public static DungeonDefinition Dungeon
        {
            get
            {
                if (string.IsNullOrEmpty(state.dungeonGuid)) return null;
                return AssetDatabase.LoadAssetAtPath<DungeonDefinition>(AssetDatabase.GUIDToAssetPath(state.dungeonGuid));
            }
        }

        // ───────── 가져오기와 지우기 ─────────

        /// <summary>
        /// 고른 씬에 던전을 만든다. 씬이 열려 있지 않으면 연다 (고친 씬이 있으면 저장할지 먼저 묻는다).
        /// 이미 가져온 것이 있으면 지우고 새로 만든다. 실패하면 false 와 이유를 돌려준다.
        /// </summary>
        public static bool Import(SceneAsset sceneAsset, DungeonDefinition dungeon, int seed, bool tintFloors, out string error)
        {
            error = "";
            if (EditorApplication.isPlayingOrWillChangePlaymode) { error = "Play 중에는 가져올 수 없습니다. Play를 끄고 다시 시도하세요."; return false; }
            if (sceneAsset == null) { error = "씬을 먼저 선택하세요."; return false; }
            if (dungeon == null) { error = "던전을 먼저 선택하세요."; return false; }

            // 조각이 하나도 놓이지 않는 던전이면 씬을 건드리기 전에 알린다
            DungeonLayoutSource source = DungeonLayoutSource.Build(dungeon, DungeonGenProject.Settings);
            LayoutResult trial = LayoutGenerator.Generate(source.spec, seed);
            if (trial.tiles.Count == 0)
            {
                LastResult = trial;
                LastSource = source;
                error = string.Join("\n", trial.problems);
                return false;
            }

            string path = AssetDatabase.GetAssetPath(sceneAsset);
            Scene scene = SceneManager.GetSceneByPath(path);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) { error = "취소했습니다. 씬을 열지 않았습니다."; return false; }
                DestroyAllRoots();
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            }
            DestroyAllRoots();

            state.sceneGuid = AssetDatabase.AssetPathToGUID(path);
            state.dungeonGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(dungeon));
            state.seed = seed;
            state.tintFloors = tintFloors;
            Save();

            return BuildInto(scene, dungeon, seed, tintFloors, out _, out error) != null;
        }

        /// <summary>가져온 던전을 씬에서 지우고, 다시 만들지 않게 한다.</summary>
        public static void Clear()
        {
            DestroyAllRoots();
            state = new State();
            Save();
            LastResult = null;
            LastSource = null;
        }

        /// <summary>
        /// 던전을 지우기 전에 부른다: 이 던전으로 만든 맵을 열린 씬에서 지우고, 가져온 것이 이 던전이면 다시 만들지 않게 한다.
        /// 다른 던전을 가져온 것은 그대로 둔다.
        /// </summary>
        public static void Forget(DungeonDefinition dungeon)
        {
            if (dungeon == null) return;
            if (HasImport && Dungeon == dungeon)
            {
                Clear();
                return;
            }
            foreach (GeneratedDungeon root in Resources.FindObjectsOfTypeAll<GeneratedDungeon>())
            {
                if (root == null || EditorUtility.IsPersistent(root)) continue;
                if (root.dungeon == dungeon) Object.DestroyImmediate(root.gameObject);
            }
        }

        /// <summary>
        /// 씬에 던전을 만든다 (어디에 가져왔는지는 기록하지 않는다. 자체 점검도 이것을 쓴다).
        /// 편집 중에 만든 것에는 "저장하지 않음" 표시를 붙여 씬 파일에 들어가지 않게 한다.
        /// </summary>
        public static GeneratedDungeon BuildInto(Scene scene, DungeonDefinition dungeon, int seed, bool tintFloors, out LayoutResult result, out string error)
        {
            error = "";
            DungeonLayoutSource source = DungeonLayoutSource.Build(dungeon, DungeonGenProject.Settings);
            result = LayoutGenerator.Generate(source.spec, seed);
            LastResult = result;
            LastSource = source;
            if (result.tiles.Count == 0)
            {
                error = string.Join("\n", result.problems);
                return null;
            }

            // 새 오브젝트는 "활성 씬"에 생기므로, 고른 씬이 활성 씬이 아니면 만드는 동안만 바꿔 둔다
            Scene previous = SceneManager.GetActiveScene();
            bool switched = previous != scene && SceneManager.SetActiveScene(scene);
            GeneratedDungeon root;
            try
            {
                root = DungeonSceneBuilder.Build(dungeon, source, result, tintFloors);
            }
            finally
            {
                if (switched) SceneManager.SetActiveScene(previous);
            }
            if (root.gameObject.scene != scene) SceneManager.MoveGameObjectToScene(root.gameObject, scene);
            if (!Application.isPlaying)
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    t.gameObject.hideFlags = UnsavedFlags;
            }
            return root;
        }

        /// <summary>씬에 있는 생성된 던전 (없으면 null).</summary>
        public static GeneratedDungeon FindRoot(Scene scene)
        {
            foreach (GeneratedDungeon root in Resources.FindObjectsOfTypeAll<GeneratedDungeon>())
            {
                if (root == null || EditorUtility.IsPersistent(root)) continue;
                if (root.gameObject.scene == scene) return root;
            }
            return null;
        }

        public static void DestroyRoots(Scene scene)
        {
            foreach (GeneratedDungeon root in Resources.FindObjectsOfTypeAll<GeneratedDungeon>())
            {
                if (root == null || EditorUtility.IsPersistent(root)) continue;
                if (root.gameObject.scene == scene) Object.DestroyImmediate(root.gameObject);
            }
        }

        static void DestroyAllRoots()
        {
            foreach (GeneratedDungeon root in Resources.FindObjectsOfTypeAll<GeneratedDungeon>())
            {
                if (root == null || EditorUtility.IsPersistent(root)) continue;
                Object.DestroyImmediate(root.gameObject);
            }
        }

        // ───────── 씬을 열 때, Play 를 누를 때 ─────────

        static Scene ImportScene()
        {
            string path = ScenePath;
            return string.IsNullOrEmpty(path) ? default : SceneManager.GetSceneByPath(path);
        }

        /// <summary>가져온 씬이 열려 있는데 던전이 없으면 다시 만든다 (씬을 다시 열었을 때, Play 를 끝냈을 때, 에디터를 다시 켰을 때).</summary>
        static void RestoreIfMissing()
        {
            if (!HasImport || EditorApplication.isPlayingOrWillChangePlaymode) return;
            Scene scene = ImportScene();
            if (!scene.IsValid() || !scene.isLoaded || FindRoot(scene) != null) return;
            DungeonDefinition dungeon = Dungeon;
            if (dungeon == null) return;
            if (BuildInto(scene, dungeon, state.seed, state.tintFloors, out _, out string error) == null && !string.IsNullOrEmpty(error))
                Debug.LogWarning("던전을 다시 만들지 못했다: " + error);
        }

        /// <summary>
        /// 다음 에디터 틱에 <see cref="RestoreIfMissing"/> 을 한 번 부른다.
        /// EditorApplication.delayCall 은 에디터가 맨 앞 창이 아닐 때(다른 프로그램을 보고 있을 때) 불리지 않아, 에디터로 돌아올 때까지 맵이 다시 만들어지지 않았다.
        /// update 는 그때도 불린다.
        /// </summary>
        static void RestoreOnNextTick()
        {
            EditorApplication.update -= RestoreOnce;
            EditorApplication.update += RestoreOnce;
        }

        static void RestoreOnce()
        {
            EditorApplication.update -= RestoreOnce;
            RestoreIfMissing();
        }

        static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            if (!HasImport || scene.path != ScenePath) return;
            RestoreOnNextTick();
        }

        static void OnSceneClosing(Scene scene, bool removingScene)
        {
            // "저장하지 않음" 표시가 붙은 것은 씬을 닫아도 남으므로 직접 지운다
            DestroyRoots(scene);
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            switch (change)
            {
                case PlayModeStateChange.ExitingEditMode:
                    // 편집 중에 만들어 둔 것은 지우고, Play 에 들어가서 새로 만든다
                    DestroyAllRoots();
                    break;
                case PlayModeStateChange.EnteredPlayMode:
                    BuildForPlay();
                    break;
                case PlayModeStateChange.EnteredEditMode:
                    RestoreOnNextTick();
                    break;
            }
        }

        static void BuildForPlay()
        {
            if (!HasImport) return;
            Scene scene = ImportScene();
            if (!scene.IsValid() || !scene.isLoaded) return;
            DungeonDefinition dungeon = Dungeon;
            if (dungeon == null) return;
            DestroyRoots(scene);
            GeneratedDungeon root = BuildInto(scene, dungeon, state.seed, state.tintFloors, out _, out string error);
            if (root == null)
            {
                Debug.LogWarning("던전을 만들지 못했다: " + error);
                return;
            }

            // 씬에 이미 있는 것을 보고 겹치지 않게 한다: 소리를 듣는 것은 하나만, 빛이 없으면 임시 조명
            bool hasListener = false, hasLight = false;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go == root.gameObject) continue;
                if (go.GetComponentInChildren<AudioListener>(false) != null) hasListener = true;
                if (go.GetComponentInChildren<Light>(false) != null) hasLight = true;
            }
            if (!hasLight)
            {
                var lightObject = new GameObject("임시 조명 (씬에 빛이 없어서)");
                lightObject.transform.SetParent(root.transform, false);
                lightObject.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.1f;
            }
            DungeonWalker walker = DungeonWalker.Spawn(root.startPosition, root.startYaw, !hasListener);
            if (walker.gameObject.scene != scene) SceneManager.MoveGameObjectToScene(walker.gameObject, scene);
        }

        // ───────── 기록 ─────────

        static void Load()
        {
            state = new State();
            try
            {
                if (File.Exists(StateFile)) JsonUtility.FromJsonOverwrite(File.ReadAllText(StateFile), state);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("UserSettings/DungeonGenImport.json 을 읽지 못했다: " + e.Message);
                state = new State();
            }
        }

        static void Save()
        {
            try
            {
                Directory.CreateDirectory("UserSettings");
                File.WriteAllText(StateFile, JsonUtility.ToJson(state, true));
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("UserSettings/DungeonGenImport.json 에 쓰지 못했다: " + e.Message);
            }
        }
    }
}
