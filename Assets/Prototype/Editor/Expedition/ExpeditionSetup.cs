using System.Linq;
using DungeonProto.MapGen;
using DungeonProto.MapGen.EditorTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonProto.Expedition.EditorTools
{
    /// <summary>
    /// 포탈 탈출 · 기지 · 지도 작성기 프로토타입의 설정 에셋과 확인용 씬을 만든다.
    /// 메뉴: Tools > Dungeon Prototype > Expedition
    /// 씬은 맵 생성 프로토타입의 확인용 씬(MapBuilder, 걷는 플레이어, 위에서 보는 카메라)에 ExpeditionGame 을 더한 것이다.
    /// </summary>
    public static class ExpeditionSetup
    {
        public const string MenuRoot = "Tools/Dungeon Prototype/Expedition/";
        public const string SettingsFolder = "Assets/Prototype/Settings/Expedition";
        public const string SettingsPath = SettingsFolder + "/Expedition_Default.asset";
        public const string GreyboxScenePath = "Assets/Prototype/Scenes/ExpeditionPrototype.unity";
        /// <summary>Hovl Studio 의 Way points 에서 기본으로 쓰는 웨이포인트. 에셋이 없는 컴퓨터에서는 기둥으로 대신한다.</summary>
        public const string DefaultWaypointPrefab = "Assets/Hovl Studio/Way points/Prefabs/Loop version/Marker circle pointer cyan.prefab";
        const string MaterialFolder = "Assets/Prototype/Materials/";

        [MenuItem(MenuRoot + "Build Greybox Scene")]
        static void BuildGreyboxMenu()
        {
            var map = AssetDatabase.LoadAssetAtPath<MapGenSettings>(MapGenGreybox.SettingsPath);
            if (map == null) { Debug.LogWarning("[Expedition] 그레이박스 던전 설정이 없습니다. Tools > Dungeon Prototype > Map Gen > Build Greybox Set 을 먼저 실행하세요."); return; }
            Debug.Log("[Expedition] " + EnsureScene(GreyboxScenePath, map));
        }

        /// <summary>기본 설정 에셋. 없으면 만든다. 비어 있는 머티리얼과 웨이포인트 프리팹만 채우고, 이미 있는 값은 건드리지 않는다.</summary>
        public static ExpeditionSettings EnsureSettings()
        {
            MapGenAssets.EnsureFolder(SettingsFolder);
            var settings = AssetDatabase.LoadAssetAtPath<ExpeditionSettings>(SettingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<ExpeditionSettings>();
                AssetDatabase.CreateAsset(settings, SettingsPath);
            }
            if (settings.baseFloorMaterial == null) settings.baseFloorMaterial = LoadMaterial("Proto_Floor");
            if (settings.baseWallMaterial == null) settings.baseWallMaterial = LoadMaterial("Proto_Wall");
            if (settings.baseDeviceMaterial == null) settings.baseDeviceMaterial = LoadMaterial("Proto_Machine");
            if (settings.waypointPrefab == null) settings.waypointPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultWaypointPrefab);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            return settings;
        }

        static Material LoadMaterial(string name) => AssetDatabase.LoadAssetAtPath<Material>(MaterialFolder + name + ".mat");

        /// <summary>
        /// 확인용 씬을 만들거나, 있으면 빠진 것만 채운다. 지금 열려 있는 씬은 그대로 두고, 대상 씬을 잠깐 덧붙여 열어 저장한 뒤 닫는다.
        /// 대상 씬이 이미 열려 있으면 건드리지 않는다. 값 바꿔 걷기 패널(MapGenTuner)은 글쇠가 겹치므로 끈다.
        /// </summary>
        public static string EnsureScene(string path, MapGenSettings mapSettings)
        {
            if (SceneManager.GetSceneByPath(path).isLoaded) return path + " (열려 있어서 건드리지 않음)";
            var settings = EnsureSettings();
            string made = MapGenGreybox.EnsureScene(path, mapSettings);

            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var roots = scene.GetRootGameObjects();
                var builder = roots.Select(r => r.GetComponent<MapBuilder>()).FirstOrDefault(c => c != null);
                var walker = roots.Select(r => r.GetComponent<MapGenWalker>()).FirstOrDefault(c => c != null);
                if (builder != null) builder.tuningPanel = false;

                var game = roots.Select(r => r.GetComponent<ExpeditionGame>()).FirstOrDefault(c => c != null);
                if (game == null)
                {
                    var go = new GameObject("Expedition");
                    SceneManager.MoveGameObjectToScene(go, scene);
                    game = go.AddComponent<ExpeditionGame>();
                }
                if (game.settings == null) game.settings = settings;
                if (game.builder == null) game.builder = builder;
                if (game.walker == null) game.walker = walker;
                EditorSceneManager.SaveScene(scene, path);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
            return made + ", ExpeditionGame 연결. 설정: " + SettingsPath;
        }
    }
}
