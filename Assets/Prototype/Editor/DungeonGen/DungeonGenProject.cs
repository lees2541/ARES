using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
#if UNITY_2021_2_OR_NEWER
using UnityEditor.SceneManagement;
#else
using UnityEditor.Experimental.SceneManagement;
#endif
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>
    /// 던전 생성기 데이터(규격, 소켓, 던전, 구역)를 찾고 만드는 곳. 폴더와 파일 이름을 여기서 정한다.
    /// <code>
    /// &lt;루트&gt;/DungeonGenSettings.asset
    /// &lt;루트&gt;/Sockets/                               공통 소켓: 소켓 유형, 소켓 프리팹, 기본 막음
    /// &lt;던전&gt;/Zones/&lt;구역&gt;/Sockets/              그 구역 그룹의 소켓 (그 구역의 조각에서만 고른다)
    /// &lt;루트&gt;/Dungeons/&lt;던전&gt;/                       던전 설정
    /// &lt;루트&gt;/Dungeons/&lt;던전&gt;/Zones/&lt;구역&gt;/          구역 설정
    /// &lt;루트&gt;/Dungeons/&lt;던전&gt;/Zones/&lt;구역&gt;/Tiles/    조각 프리팹
    /// </code>
    /// 루트는 DungeonGenSettings 에셋이 놓인 폴더다. 폴더를 통째로 옮기면 루트가 바뀐다.
    /// </summary>
    public static class DungeonGenProject
    {
        public const string DefaultRoot = "Assets/Prototype/DungeonGen";
        /// <summary>
        /// 내 PC 에만 두는 던전의 자리 (예시 던전 등). Assets/Test 는 .gitignore 대상이라 Git 에 올라가지 않는다.
        /// 여기에 만든 던전도 관리 창의 던전 목록에 나온다.
        /// </summary>
        public const string LocalRoot = "Assets/Test/DungeonGen";
        const string SettingsFile = "DungeonGenSettings.asset";
        const string ProtoMaterials = "Assets/Prototype/Materials";

        static DungeonGenSettings cachedSettings;

        // ───────── 규격과 루트 ─────────

        /// <summary>규격 에셋. 없으면 null.</summary>
        public static DungeonGenSettings Settings
        {
            get
            {
                if (cachedSettings != null) return cachedSettings;
                string[] guids = AssetDatabase.FindAssets("t:DungeonGenSettings");
                if (guids.Length == 0) return null;
                cachedSettings = AssetDatabase.LoadAssetAtPath<DungeonGenSettings>(AssetDatabase.GUIDToAssetPath(guids[0]));
                return cachedSettings;
            }
        }

        /// <summary>루트 폴더. 규격 에셋이 없으면 기본 위치.</summary>
        public static string Root
        {
            get
            {
                DungeonGenSettings s = Settings;
                if (s == null) return DefaultRoot;
                return Path.GetDirectoryName(AssetDatabase.GetAssetPath(s)).Replace('\\', '/');
            }
        }

        public static string SocketsFolder => Root + "/Sockets";
        public static string DungeonsFolder => Root + "/Dungeons";
        public static string DungeonFolder(DungeonDefinition dungeon) => FolderOf(dungeon);
        public static string ZoneFolder(ZoneDefinition zone) => FolderOf(zone);
        public static string TilesFolder(ZoneDefinition zone) => FolderOf(zone) + "/Tiles";
        /// <summary>구역 그룹의 소켓이 들어가는 폴더. 구역 폴더 안에 있어서 구역을 맡은 사람이 고친다.</summary>
        public static string ZoneSocketsFolder(ZoneDefinition zone) => FolderOf(zone) + "/Sockets";

        static string FolderOf(Object asset) => Path.GetDirectoryName(AssetDatabase.GetAssetPath(asset)).Replace('\\', '/');

        /// <summary>규격 에셋과 처음 넣어 둘 소켓 셋을 만든다. 이미 있으면 그대로 둔다.</summary>
        public static DungeonGenSettings EnsureSettings()
        {
            DungeonGenSettings s = Settings;
            if (s == null)
            {
                EnsureFolder(DefaultRoot);
                s = ScriptableObject.CreateInstance<DungeonGenSettings>();
                AssetDatabase.CreateAsset(s, DefaultRoot + "/" + SettingsFile);
                cachedSettings = s;
            }
            if (s.floorMaterial == null) s.floorMaterial = AssetDatabase.LoadAssetAtPath<Material>(ProtoMaterials + "/Proto_Floor.mat");
            if (s.wallMaterial == null) s.wallMaterial = AssetDatabase.LoadAssetAtPath<Material>(ProtoMaterials + "/Proto_Wall.mat");
            EditorUtility.SetDirty(s);

            if (CommonSockets().Count == 0)
            {
                CreateSocket("문", "Door", SocketKind.Connect, 2f, 2.6f, new Color(0.5f, 0.82f, 0.54f, 0.4f));
                CreateSocket("넓은 통로", "WidePassage", SocketKind.Connect, 4f, 3.2f, new Color(0.2f, 0.82f, 0.88f, 0.4f));
                CreateSocket("구역 입구", "ZoneEntrance", SocketKind.Entrance, 4f, 3.2f, new Color(1f, 0.54f, 0.82f, 0.4f));
            }
            AssetDatabase.SaveAssets();
            return s;
        }

        // ───────── 찾기 ─────────

        /// <summary>소켓 전부. 공통 소켓 다음에 구역 그룹의 소켓이 경로 순으로 온다.</summary>
        public static List<SocketType> Sockets()
        {
            List<SocketType> list = CommonSockets();
            foreach (string folder in new[] { DungeonsFolder, LocalRoot + "/Dungeons" })
                foreach (SocketType t in FindAll<SocketType>(folder))
                    if (!list.Contains(t)) list.Add(t);
            return list;
        }

        /// <summary>공통 소켓: 모든 구역이 함께 쓴다 (&lt;루트&gt;/Sockets/).</summary>
        public static List<SocketType> CommonSockets() => FindAll<SocketType>(SocketsFolder);

        /// <summary>구역 그룹의 소켓: 그 구역 폴더의 Sockets/ 에 있는 것.</summary>
        public static List<SocketType> ZoneSockets(ZoneDefinition zone)
        {
            return zone != null ? FindAll<SocketType>(ZoneSocketsFolder(zone)) : new List<SocketType>();
        }

        /// <summary>
        /// 구역에서 고를 수 있는 소켓: 공통 소켓 다음에 그 구역 그룹의 소켓.
        /// 조각을 만들거나 조각의 소켓을 고칠 때 창은 이 목록만 보여 준다. zone 이 null 이면 공통 소켓만.
        /// </summary>
        public static List<SocketType> SocketsFor(ZoneDefinition zone)
        {
            List<SocketType> list = CommonSockets();
            foreach (SocketType t in ZoneSockets(zone))
                if (!list.Contains(t)) list.Add(t);
            return list;
        }

        /// <summary>소켓이 속한 구역 그룹. 공통 소켓이면 null. 소켓 파일이 놓인 폴더로 정해진다.</summary>
        public static ZoneDefinition SocketZone(SocketType socket)
        {
            if (socket == null) return null;
            string path = AssetDatabase.GetAssetPath(socket);
            if (string.IsNullOrEmpty(path)) return null;
            string folder = Path.GetDirectoryName(path).Replace('\\', '/');
            if (Path.GetFileName(folder) != "Sockets") return null;
            string zoneFolder = Path.GetDirectoryName(folder).Replace('\\', '/');
            foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(ZoneDefinition), new[] { zoneFolder }))
            {
                string zonePath = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetDirectoryName(zonePath).Replace('\\', '/') != zoneFolder) continue;
                var zone = AssetDatabase.LoadAssetAtPath<ZoneDefinition>(zonePath);
                if (zone != null) return zone;
            }
            return null;
        }

        /// <summary>그룹의 이름: 공통 소켓이면 "공통", 아니면 구역의 이름.</summary>
        public static string SocketGroupLabel(SocketType socket)
        {
            ZoneDefinition zone = SocketZone(socket);
            return zone != null ? zone.Label : "공통";
        }

        /// <summary>던전 전부. 루트의 것 다음에 내 PC 전용(<see cref="LocalRoot"/>)의 것이 온다.</summary>
        public static List<DungeonDefinition> Dungeons()
        {
            List<DungeonDefinition> list = FindAll<DungeonDefinition>(DungeonsFolder);
            foreach (DungeonDefinition local in FindAll<DungeonDefinition>(LocalRoot + "/Dungeons"))
                if (!list.Contains(local)) list.Add(local);
            return list;
        }

        /// <summary>내 PC 전용 던전인지 (Git 에 올라가지 않는 자리에 있는지).</summary>
        public static bool IsLocal(Object asset)
        {
            return asset != null && AssetDatabase.GetAssetPath(asset).StartsWith(LocalRoot + "/");
        }

        /// <summary>던전의 구역. 유형(기본, 테마, 특수) 순, 그 안에서는 이름 순.</summary>
        public static List<ZoneDefinition> Zones(DungeonDefinition dungeon)
        {
            var list = dungeon != null ? FindAll<ZoneDefinition>(DungeonFolder(dungeon)) : new List<ZoneDefinition>();
            list.Sort((a, b) => a.zoneType != b.zoneType
                ? a.zoneType.CompareTo(b.zoneType)
                : string.CompareOrdinal(a.codeName, b.codeName));
            return list;
        }

        static List<T> FindAll<T>(string folder) where T : Object
        {
            var list = new List<T>();
            if (!AssetDatabase.IsValidFolder(folder)) return list;
            string[] guids = AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { folder });
            foreach (string guid in guids)
            {
                T asset = AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset != null && !list.Contains(asset)) list.Add(asset);
            }
            list.Sort((a, b) => string.CompareOrdinal(AssetDatabase.GetAssetPath(a), AssetDatabase.GetAssetPath(b)));
            return list;
        }

        /// <summary>루트 아래의 조각 프리팹 전부 (구역의 목록에 없는 것도 포함).</summary>
        public static List<DungeonTile> AllTiles()
        {
            var list = new List<DungeonTile>();
            var folders = new List<string>();
            if (AssetDatabase.IsValidFolder(Root)) folders.Add(Root);
            if (AssetDatabase.IsValidFolder(LocalRoot)) folders.Add(LocalRoot);
            if (folders.Count == 0) return list;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", folders.ToArray()))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (go == null) continue;
                var tile = go.GetComponent<DungeonTile>();
                if (tile != null) list.Add(tile);
            }
            return list;
        }

        /// <summary>이 소켓 유형을 쓰는 조각과, 조각마다 쓰는 곳의 수.</summary>
        public static List<KeyValuePair<DungeonTile, int>> TilesUsing(SocketType socket)
        {
            var result = new List<KeyValuePair<DungeonTile, int>>();
            foreach (DungeonTile tile in AllTiles())
            {
                int count = 0;
                foreach (TileSocket s in tile.Sockets)
                    if (s.type == socket) count++;
                if (count > 0) result.Add(new KeyValuePair<DungeonTile, int>(tile, count));
            }
            return result;
        }

        // ───────── 만들기 ─────────

        public static DungeonDefinition CreateDungeon(string displayName, string codeName) => CreateDungeon(displayName, codeName, false);

        /// <summary>던전을 만든다. local 을 켜면 내 PC 전용 자리(<see cref="LocalRoot"/>)에 만든다.</summary>
        public static DungeonDefinition CreateDungeon(string displayName, string codeName, bool local)
        {
            codeName = CodeName(codeName, "Dungeon");
            string folder = (local ? LocalRoot + "/Dungeons" : DungeonsFolder) + "/" + codeName;
            string path = folder + "/" + codeName + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<DungeonDefinition>(path);
            if (existing != null) return existing;
            EnsureFolder(folder);
            var dungeon = ScriptableObject.CreateInstance<DungeonDefinition>();
            dungeon.displayName = string.IsNullOrEmpty(displayName) ? codeName : displayName;
            dungeon.codeName = codeName;
            AssetDatabase.CreateAsset(dungeon, path);
            AssetDatabase.SaveAssets();
            return dungeon;
        }

        public static ZoneDefinition CreateZone(DungeonDefinition dungeon, string displayName, string codeName, ZoneType type, Color color)
        {
            codeName = CodeName(codeName, "Zone");
            string folder = DungeonFolder(dungeon) + "/Zones/" + codeName;
            string path = folder + "/" + codeName + ".asset";
            var zone = AssetDatabase.LoadAssetAtPath<ZoneDefinition>(path);
            if (zone == null)
            {
                EnsureFolder(folder);
                zone = ScriptableObject.CreateInstance<ZoneDefinition>();
                zone.displayName = string.IsNullOrEmpty(displayName) ? codeName : displayName;
                zone.codeName = codeName;
                zone.zoneType = type;
                zone.color = color;
                AssetDatabase.CreateAsset(zone, path);
            }
            SyncZones(dungeon);
            AssetDatabase.SaveAssets();
            return zone;
        }

        /// <summary>던전의 구역 목록을 폴더의 내용과 맞춘다.</summary>
        public static void SyncZones(DungeonDefinition dungeon)
        {
            List<ZoneDefinition> found = Zones(dungeon);
            bool same = found.Count == dungeon.zones.Count;
            for (int i = 0; same && i < found.Count; i++) same = found[i] == dungeon.zones[i];
            if (same) return;
            dungeon.zones = found;
            EditorUtility.SetDirty(dungeon);
        }

        /// <summary>구역을 지운다. 폴더째 휴지통으로 보낸다 (조각 프리팹 포함).</summary>
        public static void DeleteZone(DungeonDefinition dungeon, ZoneDefinition zone)
        {
            string folder = ZoneFolder(zone);
            AssetDatabase.MoveAssetToTrash(folder);
            if (dungeon != null) SyncZones(dungeon);
            AssetDatabase.SaveAssets();
        }

        /// <summary>던전 폴더 안의 조각 프리팹 수 (구역의 목록에 없는 것도 센다). 던전을 지울 때 무엇이 함께 지워지는지 알리는 데 쓴다.</summary>
        public static int TileCountIn(DungeonDefinition dungeon)
        {
            if (dungeon == null) return 0;
            string prefix = DungeonFolder(dungeon) + "/";
            int count = 0;
            foreach (DungeonTile tile in AllTiles())
                if (AssetDatabase.GetAssetPath(tile).StartsWith(prefix)) count++;
            return count;
        }

        /// <summary>
        /// 던전을 폴더째 지울 수 있는지 본다. 던전 설정 파일이 던전 폴더(&lt;루트&gt;/Dungeons/&lt;던전&gt;/) 바로 안에 있을 때만 된다.
        /// 파일이 다른 자리로 옮겨져 있으면 그 폴더에 무엇이 더 들어 있는지 알 수 없으므로 지우지 않는다.
        /// </summary>
        public static bool CanDeleteDungeon(DungeonDefinition dungeon, out string reason)
        {
            reason = "";
            if (dungeon == null || !EditorUtility.IsPersistent(dungeon)) { reason = "던전 설정 파일을 찾지 못했습니다."; return false; }
            string folder = DungeonFolder(dungeon);
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            if (parent != DungeonsFolder && parent != LocalRoot + "/Dungeons")
            {
                reason = "던전 설정 파일이 던전 폴더 밖에 있습니다: " + AssetDatabase.GetAssetPath(dungeon) + "\n" +
                         "던전 폴더(Dungeons/<던전>/) 바로 안에 있는 던전만 삭제할 수 있습니다.";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 던전을 지운다: 던전 폴더를 통째로 휴지통으로 보낸다 (던전 설정, 구역 설정, 조각 프리팹).
        /// 이 던전의 조각이나 구역을 다른 던전의 구역이 쓰고 있었으면 그 목록에서 뺀다. 씬에 가져온 이 던전의 맵도 지운다.
        /// 지울 수 없는 자리에 있거나(<see cref="CanDeleteDungeon"/>) 지우지 못하면 false.
        /// </summary>
        public static bool DeleteDungeon(DungeonDefinition dungeon)
        {
            if (!CanDeleteDungeon(dungeon, out _)) return false;
            string folder = DungeonFolder(dungeon);
            string prefix = folder + "/";

            // 폴더를 지운 뒤에는 목록의 줄이 무엇이었는지 가릴 수 없으므로, 다른 던전이 쓰던 것을 먼저 찾아 둔다
            var tileUses = new List<KeyValuePair<ZoneDefinition, ZoneTileEntry>>();
            var zoneUses = new List<KeyValuePair<ZoneDefinition, ZoneDefinition>>();
            foreach (DungeonDefinition other in Dungeons())
            {
                if (other == dungeon) continue;
                foreach (ZoneDefinition zone in Zones(other))
                {
                    if (AssetDatabase.GetAssetPath(zone).StartsWith(prefix)) continue;
                    foreach (ZoneTileEntry e in zone.tiles)
                        if (e != null && e.tile != null && AssetDatabase.GetAssetPath(e.tile).StartsWith(prefix))
                            tileUses.Add(new KeyValuePair<ZoneDefinition, ZoneTileEntry>(zone, e));
                    foreach (ZoneDefinition related in zone.relatedZones)
                        if (related != null && AssetDatabase.GetAssetPath(related).StartsWith(prefix))
                            zoneUses.Add(new KeyValuePair<ZoneDefinition, ZoneDefinition>(zone, related));
                }
            }

            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.assetPath.StartsWith(prefix)) UnityEditor.SceneManagement.StageUtility.GoToMainStage();
            DungeonSceneImport.Forget(dungeon);

            if (!AssetDatabase.MoveAssetToTrash(folder)) return false;
            foreach (KeyValuePair<ZoneDefinition, ZoneTileEntry> pair in tileUses)
            {
                pair.Key.tiles.Remove(pair.Value);
                EditorUtility.SetDirty(pair.Key);
            }
            foreach (KeyValuePair<ZoneDefinition, ZoneDefinition> pair in zoneUses)
            {
                pair.Key.relatedZones.Remove(pair.Value);
                EditorUtility.SetDirty(pair.Key);
            }
            AssetDatabase.SaveAssets();
            return true;
        }

        /// <summary>
        /// 조각을 지운다: 프리팹 파일을 휴지통으로 보내고, 이 조각이 올라 있던 모든 구역의 조각 목록에서 뺀다.
        /// "기존 프리팹 등록"으로 조각에 담아 둔 원본 프리팹은 남는다. 프리팹 에셋이 아니거나 지우지 못하면 false.
        /// </summary>
        public static bool DeleteTile(DungeonTile tile) => DeleteTileCore(tile);

        static readonly System.Text.RegularExpressions.Regex FileNameRule = new System.Text.RegularExpressions.Regex(@"^[A-Za-z0-9][A-Za-z0-9_\-]*$");

        /// <summary>
        /// 조각의 파일 이름으로 쓸 수 있는지. 영문, 숫자, 밑줄, 붙임표만 쓰고(Assets 안의 이름은 영어로 쓴다),
        /// 같은 폴더에 같은 이름의 프리팹이 없어야 한다. 쓸 수 없으면 reason 에 까닭을 적는다.
        /// </summary>
        public static bool CanRenameTile(DungeonTile tile, string newName, out string reason)
        {
            reason = null;
            newName = (newName ?? "").Trim();
            if (tile == null || !EditorUtility.IsPersistent(tile)) { reason = "프리팹 파일이 아닙니다."; return false; }
            string path = AssetDatabase.GetAssetPath(tile);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".prefab")) { reason = "프리팹 파일이 아닙니다."; return false; }
            if (newName.Length == 0) { reason = "이름이 비어 있습니다."; return false; }
            if (newName.Length > 64) { reason = "이름이 너무 깁니다 (64자까지)."; return false; }
            if (!FileNameRule.IsMatch(newName)) { reason = "파일 이름에는 영문, 숫자, 밑줄(_), 붙임표(-)만 쓸 수 있습니다."; return false; }
            if (newName == Path.GetFileNameWithoutExtension(path)) { reason = "지금 이름과 같습니다."; return false; }
            string folder = Path.GetDirectoryName(path).Replace('\\', '/');
            string target = folder + "/" + newName + ".prefab";
            // 대소문자만 다른 이름으로 바꾸는 것은 같은 파일이므로 막지 않는다
            if (!string.Equals(target, path, System.StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            {
                reason = "같은 이름의 조각이 이미 있습니다.";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 조각의 프리팹 파일 이름을 바꾼다. 파일의 GUID 는 그대로라서 구역의 조각 목록과 씬의 참조는 깨지지 않는다.
        /// 바꾸지 못하면 false 이고 error 에 까닭을 적는다.
        /// </summary>
        public static bool RenameTile(DungeonTile tile, string newName, out string error)
        {
            newName = (newName ?? "").Trim();
            if (!CanRenameTile(tile, newName, out error)) return false;
            string path = AssetDatabase.GetAssetPath(tile);
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.assetPath == path) UnityEditor.SceneManagement.StageUtility.GoToMainStage();
            string failed = AssetDatabase.RenameAsset(path, newName);
            if (!string.IsNullOrEmpty(failed)) { error = failed; return false; }
            AssetDatabase.SaveAssets();
            return true;
        }

        static bool DeleteTileCore(DungeonTile tile)
        {
            if (tile == null || !EditorUtility.IsPersistent(tile)) return false;
            string path = AssetDatabase.GetAssetPath(tile);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".prefab")) return false;

            // 파일을 지운 뒤에는 목록의 줄이 어느 조각이었는지 가릴 수 없으므로 먼저 찾아 둔다
            var listed = new List<KeyValuePair<ZoneDefinition, ZoneTileEntry>>();
            foreach (DungeonDefinition dungeon in Dungeons())
                foreach (ZoneDefinition zone in Zones(dungeon))
                    foreach (ZoneTileEntry e in zone.tiles)
                        if (e != null && e.tile == tile) listed.Add(new KeyValuePair<ZoneDefinition, ZoneTileEntry>(zone, e));

            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.assetPath == path) UnityEditor.SceneManagement.StageUtility.GoToMainStage();

            if (!AssetDatabase.MoveAssetToTrash(path)) return false;
            foreach (KeyValuePair<ZoneDefinition, ZoneTileEntry> pair in listed)
            {
                pair.Key.tiles.Remove(pair.Value);
                EditorUtility.SetDirty(pair.Key);
            }
            AssetDatabase.SaveAssets();
            return true;
        }

        /// <summary>
        /// 소켓 유형과 그 소켓 프리팹, 기본 막음을 만든다.
        /// zone 을 주면 그 구역 그룹의 소켓이 되어 구역 폴더의 Sockets/ 에 들어가고, null 이면 공통 소켓이다.
        /// 출입구로 쓰이는 소켓(출입 소켓, 겸용 소켓)도 구역 그룹으로 만들 수 있다: 그 구역의 중개 방과 입구 조각을 잇는 데 쓴다.
        /// 기본 구역의 "구역 입구" 조각과 함께 쓸 출입 소켓은 공통으로 만든다 (구역 그룹의 소켓은 다른 구역의 조각에서 고를 수 없다).
        /// alsoEntrance 를 켜면 연결 소켓이면서 출입구로도 쓰이는 겸용 소켓이 된다 (kind 가 연결일 때만).
        /// </summary>
        public static SocketType CreateSocket(string displayName, string codeName, SocketKind kind, float width, float height, Color color, ZoneDefinition zone = null, bool alsoEntrance = false,
            SocketFace face = SocketFace.Wall)
        {
            alsoEntrance = alsoEntrance && kind == SocketKind.Connect;
            codeName = CodeName(codeName, "Socket");
            string socketsFolder = zone != null ? ZoneSocketsFolder(zone) : SocketsFolder;
            EnsureFolder(socketsFolder);
            string path = socketsFolder + "/" + codeName + ".asset";
            var socket = AssetDatabase.LoadAssetAtPath<SocketType>(path);
            if (socket == null)
            {
                socket = ScriptableObject.CreateInstance<SocketType>();
                socket.displayName = string.IsNullOrEmpty(displayName) ? codeName : displayName;
                socket.kind = kind;
                socket.alsoEntrance = alsoEntrance;
                socket.face = face;
                socket.width = width;
                // 바닥·천장 소켓은 정사각형 구멍이라 높이를 쓰지 않는다. 너비와 같게 적어 둔다
                socket.height = face == SocketFace.FloorCeiling ? width : height;
                socket.color = color;
                AssetDatabase.CreateAsset(socket, path);
            }
            RebuildSocketAssets(socket);
            AssetDatabase.SaveAssets();
            return socket;
        }

        /// <summary>
        /// 소켓 유형의 값(크기, 색)을 소켓 프리팹과 재질, 기본 막음에 반영한다.
        /// 조각 안의 소켓은 이 프리팹의 인스턴스라서 함께 바뀐다.
        /// </summary>
        public static void RebuildSocketAssets(SocketType socket)
        {
            DungeonGenSettings s = Settings;
            float thickness = s != null ? s.socketThickness : 0.2f;
            string code = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(socket));
            string folder = FolderOf(socket);

            // 반투명 재질
            string matPath = folder + "/Socket_" + code + "_Mat.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = NewTransparentMaterial();
                AssetDatabase.CreateAsset(mat, matPath);
            }
            SetColor(mat, socket.color);
            EditorUtility.SetDirty(mat);

            // 소켓 프리팹: 위치가 소켓 아래쪽 가운데, +Z 가 조각의 바깥. 상자는 조각 안쪽으로 두께만큼 들어간다.
            string prefabPath = folder + "/Socket_" + code + ".prefab";
            GameObject root = File.Exists(prefabPath) ? PrefabUtility.LoadPrefabContents(prefabPath) : new GameObject("Socket_" + code);
            try
            {
                var comp = root.GetComponent<TileSocket>();
                if (comp == null) comp = root.AddComponent<TileSocket>();
                comp.type = socket;
                Transform visual = root.transform.Find(TileSocket.VisualName);
                if (visual == null)
                {
                    GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.name = TileSocket.VisualName;
                    Object.DestroyImmediate(cube.GetComponent<Collider>());
                    cube.tag = "EditorOnly";
                    visual = cube.transform;
                    visual.SetParent(root.transform, false);
                }
                // 바닥·천장 소켓: 위치가 구멍의 가운데, +Z 가 아래(바닥)나 위(천장). 상자는 구멍 크기의 납작한 판이다
                visual.localPosition = socket.IsVertical ? new Vector3(0f, 0f, -thickness * 0.5f) : new Vector3(0f, socket.height * 0.5f, -thickness * 0.5f);
                visual.localRotation = Quaternion.identity;
                visual.localScale = socket.IsVertical ? new Vector3(socket.width, socket.width, thickness) : new Vector3(socket.width, socket.height, thickness);
                var renderer = visual.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = mat;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                socket.socketPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                UnloadOrDestroy(root);
            }

            // 기본 막음: 소켓 구멍을 채우는 벽. 이미 다른 것을 넣어 두었으면 건드리지 않는다.
            string blockerPath = folder + "/Blocker_" + code + ".prefab";
            var defaultBlocker = AssetDatabase.LoadAssetAtPath<GameObject>(blockerPath);
            if (socket.blockerPrefab == null || socket.blockerPrefab == defaultBlocker)
            {
                GameObject blockerRoot = File.Exists(blockerPath) ? PrefabUtility.LoadPrefabContents(blockerPath) : new GameObject("Blocker_" + code);
                try
                {
                    // 벽 소켓은 구멍을 채우는 벽("Wall"), 바닥·천장 소켓은 구멍을 메우는 판("Floor": 구역 색을 칠할 때 바닥과 함께 칠해진다)
                    string pieceName = socket.IsVertical ? "Floor" : "Wall";
                    Transform wall = blockerRoot.transform.Find(pieceName);
                    if (wall == null)
                    {
                        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        cube.name = pieceName;
                        wall = cube.transform;
                        wall.SetParent(blockerRoot.transform, false);
                    }
                    if (socket.IsVertical)
                    {
                        // 판은 소켓의 바깥쪽(+Z)으로 바닥 판 두께만큼: 바닥 소켓에서는 바닥 판의 자리다.
                        // 천장 소켓에서는 씬에 놓을 때 천장 판의 자리로 내려 놓는다 (DungeonSceneBuilder)
                        float slabT = s != null ? s.floorThickness : 0.2f;
                        wall.localPosition = new Vector3(0f, 0f, slabT * 0.5f);
                        wall.localScale = new Vector3(socket.width, socket.width, slabT);
                        if (s != null && s.floorMaterial != null) wall.GetComponent<MeshRenderer>().sharedMaterial = s.floorMaterial;
                    }
                    else
                    {
                        float wallT = s != null ? s.wallThickness : 0.2f;
                        wall.localPosition = new Vector3(0f, socket.height * 0.5f, -wallT * 0.5f);
                        wall.localScale = new Vector3(socket.width, socket.height, wallT);
                        if (s != null && s.wallMaterial != null) wall.GetComponent<MeshRenderer>().sharedMaterial = s.wallMaterial;
                    }
                    socket.blockerPrefab = PrefabUtility.SaveAsPrefabAsset(blockerRoot, blockerPath);
                }
                finally
                {
                    UnloadOrDestroy(blockerRoot);
                }
            }
            EditorUtility.SetDirty(socket);
        }

        /// <summary>소켓 하나에 딸린 파일 이름들 (소켓 유형, 소켓 프리팹, 재질, 기본 막음).</summary>
        static string[] SocketFiles(string code)
        {
            return new[] { code + ".asset", "Socket_" + code + ".prefab", "Socket_" + code + "_Mat.mat", "Blocker_" + code + ".prefab" };
        }

        /// <summary>
        /// 소켓을 다른 그룹으로 옮길 수 있는지 본다. zone 이 null 이면 공통으로 옮기는 것이다.
        /// 구역 그룹으로 옮길 때는 다른 구역의 조각이 그 소켓을 쓰고 있으면 안 된다 (출입 소켓도 같다).
        /// </summary>
        public static bool CanMoveSocket(SocketType socket, ZoneDefinition zone, out string reason)
        {
            reason = "";
            if (socket == null || !EditorUtility.IsPersistent(socket)) { reason = "소켓 파일을 찾지 못했습니다."; return false; }
            if (SocketZone(socket) == zone) { reason = "이미 그 그룹에 있습니다."; return false; }
            string code = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(socket));
            string target = zone != null ? ZoneSocketsFolder(zone) : SocketsFolder;
            foreach (string file in SocketFiles(code))
            {
                if (File.Exists(target + "/" + file))
                {
                    reason = "옮길 그룹에 같은 영문 이름의 소켓이 있습니다: " + code;
                    return false;
                }
            }
            if (zone != null)
            {
                var others = new List<string>();
                foreach (KeyValuePair<DungeonTile, int> use in TilesUsing(socket))
                    if (use.Key != null && use.Key.zone != zone) others.Add(use.Key.name);
                if (others.Count > 0)
                {
                    reason = "다른 구역의 조각 " + others.Count + "개가 이 소켓을 쓰고 있습니다: " +
                             string.Join(", ", others.GetRange(0, Mathf.Min(others.Count, 5))) + (others.Count > 5 ? " 외" : "");
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 소켓을 다른 그룹으로 옮긴다 (소켓 유형, 소켓 프리팹, 재질, 기본 막음 파일을 함께 옮긴다). zone 이 null 이면 공통으로.
        /// 파일의 GUID 는 그대로라서 이 소켓을 쓰는 조각은 바뀌지 않는다. 옮길 수 없으면 false.
        /// </summary>
        public static bool MoveSocket(SocketType socket, ZoneDefinition zone)
        {
            if (!CanMoveSocket(socket, zone, out string reason))
            {
                Debug.LogWarning("[DungeonGen] 소켓을 옮기지 못했습니다: " + reason);
                return false;
            }
            string code = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(socket));
            string from = FolderOf(socket);
            string target = zone != null ? ZoneSocketsFolder(zone) : SocketsFolder;
            EnsureFolder(target);
            foreach (string file in SocketFiles(code))
            {
                if (!File.Exists(from + "/" + file)) continue;
                string error = AssetDatabase.MoveAsset(from + "/" + file, target + "/" + file);
                if (!string.IsNullOrEmpty(error))
                {
                    Debug.LogWarning("[DungeonGen] 소켓 파일을 옮기지 못했습니다: " + file + " (" + error + ")");
                    return false;
                }
            }
            RemoveEmptySocketsFolder(from);
            AssetDatabase.SaveAssets();
            return true;
        }

        /// <summary>구역 그룹의 Sockets 폴더가 비었으면 지운다 (빈 폴더와 그 .meta 가 Git 에 남지 않게). 공통 폴더는 두고 본다.</summary>
        static void RemoveEmptySocketsFolder(string folder)
        {
            if (folder == SocketsFolder || Path.GetFileName(folder) != "Sockets" || !AssetDatabase.IsValidFolder(folder)) return;
            if (AssetDatabase.FindAssets("", new[] { folder }).Length > 0) return;
            AssetDatabase.DeleteAsset(folder);
        }

        /// <summary>소켓 유형과 그 프리팹, 재질, 기본 막음을 휴지통으로 보낸다. 쓰는 조각이 있으면 지우지 않고 false.</summary>
        public static bool DeleteSocket(SocketType socket)
        {
            if (TilesUsing(socket).Count > 0) return false;
            string code = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(socket));
            string folder = FolderOf(socket);
            foreach (string file in new[] { "Socket_" + code + ".prefab", "Socket_" + code + "_Mat.mat", "Blocker_" + code + ".prefab", code + ".asset" })
            {
                // 소켓 유형 파일을 마지막에 지운다 (프리팹과 재질이 그것을 가리킨다)
                string path = folder + "/" + file;
                if (File.Exists(path)) AssetDatabase.MoveAssetToTrash(path);
            }
            RemoveEmptySocketsFolder(folder);
            AssetDatabase.SaveAssets();
            return true;
        }

        // ───────── 도우미 ─────────

        /// <summary>
        /// 조각이 저장된 프리팹 에셋의 경로. 에셋 자체, 프리팹 편집 화면에 열린 것, 씬에 놓인 인스턴스 모두에서 찾는다. 없으면 빈 문자열.
        /// </summary>
        public static string AssetPathOf(GameObject tileRoot)
        {
            if (tileRoot == null) return "";
            if (EditorUtility.IsPersistent(tileRoot)) return AssetDatabase.GetAssetPath(tileRoot);
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot == tileRoot) return stage.assetPath;
            if (PrefabUtility.IsPartOfPrefabInstance(tileRoot))
                return PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(tileRoot);
            return "";
        }

        /// <summary>LoadPrefabContents 로 연 것은 닫고, 새로 만든 것은 지운다.</summary>
        public static void UnloadOrDestroy(GameObject root)
        {
            if (root == null) return;
            if (EditorSceneManagerUtil.IsPreviewSceneObject(root)) PrefabUtility.UnloadPrefabContents(root);
            else Object.DestroyImmediate(root);
        }

        static Material NewTransparentMaterial()
        {
            // 프로토타입의 유리 재질이 이미 반투명으로 맞춰져 있으니 그것을 본뜬다
            var glass = AssetDatabase.LoadAssetAtPath<Material>(ProtoMaterials + "/Proto_Glass.mat");
            if (glass != null) return new Material(glass);

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var mat = new Material(shader);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return mat;
        }

        static void SetColor(Material mat, Color color)
        {
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        }

        /// <summary>폴더가 없으면 위에서부터 차례로 만든다.</summary>
        public static void EnsureFolder(string path)
        {
            path = path.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        /// <summary>파일 이름에 쓸 수 있게 영문자와 숫자만 남긴다. 남는 것이 없으면 fallback.</summary>
        public static string CodeName(string text, string fallback)
        {
            var sb = new StringBuilder();
            bool upper = true;
            foreach (char c in text ?? "")
            {
                bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                bool digit = c >= '0' && c <= '9';
                if (letter || (digit && sb.Length > 0))
                {
                    sb.Append(upper && letter ? char.ToUpperInvariant(c) : c);
                    upper = false;
                }
                else upper = true;
            }
            return sb.Length > 0 ? sb.ToString() : fallback;
        }
    }

    /// <summary>
    /// 받아 온(pull) 조각이 구역의 조각 표에 "(삭제된 조각)"으로 뜨는 것을 스스로 고친다.
    /// 에디터가 켜진 채로 새 조각 프리팹과 그것을 가리키는 구역 설정이 한꺼번에 들어오면,
    /// 메모리의 구역 설정이 그 조각을 "없는 것"으로 든 채 남는다 (참조 자체는 맞는데 C# 쪽 오브젝트만 낡은 상태).
    /// 구역 설정을 다시 임포트해도 풀리지 않고(임포트 결과가 같아 메모리를 다시 읽지 않는다), 메모리에서 값을 한 번 썼다가 다시 읽히면 풀린다.
    /// 그래서 파일에는 조각이 적혀 있고 그 프리팹도 있는데 메모리에서만 비어 있는 줄을 찾아, 그 구역 설정을 메모리에서 다시 읽힌다.
    /// 구역 설정 파일은 고치지 않고 저장할 것으로 표시하지도 않는다. 정말 지워진 조각의 줄은 건드리지 않는다.
    /// </summary>
    public sealed class ZoneTileLinkRepair : AssetPostprocessor
    {
        /// <summary>에셋이 들어올 때와 관리 창이 앞에 올 때 스스로 고칠지. 자체 점검이 "받은 직후"를 볼 때만 끈다.</summary>
        public static bool Auto = true;

        static bool queued;
        /// <summary>다시 읽혀도 풀리지 않은 구역 설정. 새 프리팹이 들어오기 전에는 다시 시도하지 않는다.</summary>
        static readonly HashSet<string> gaveUp = new HashSet<string>();
        static readonly Regex TileLine = new Regex(@"^\s*-\s*tile:\s*\{fileID:\s*(-?\d+)(?:,\s*guid:\s*([0-9a-fA-F]{32}))?", RegexOptions.Multiline);

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            bool relevant = false;
            foreach (string path in imported)
            {
                if (path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
                {
                    gaveUp.Clear();
                    relevant = true;
                }
                else if (path.EndsWith(".asset", System.StringComparison.OrdinalIgnoreCase)) relevant = true;
            }
            if (relevant) Schedule();
        }

        /// <summary>다음 에디터 틱에 한 번 고치고, 고친 것이 있으면 열려 있는 관리 창을 다시 그린다. 임포트가 다 끝난 뒤에 보려고 미룬다.</summary>
        public static void Schedule()
        {
            if (queued || !Auto) return;
            queued = true;
            EditorApplication.delayCall += () =>
            {
                queued = false;
                if (!Auto || RepairAll() == 0) return;
                foreach (DungeonGenWindow window in Resources.FindObjectsOfTypeAll<DungeonGenWindow>()) window.ReloadAfterRepair();
            };
        }

        /// <summary>관리 창이 목록을 읽기 직전에 부른다. 자동으로 고치기가 켜져 있을 때만 고친다.</summary>
        public static int RepairNow() => Auto ? RepairAll() : 0;

        /// <summary>모든 구역을 보고, 받은 조각이 빈 줄로 남은 구역 설정을 메모리에서 다시 읽힌다. 고친 구역 수를 돌려준다.</summary>
        public static int RepairAll()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return 0;
            var folders = new List<string>();
            if (AssetDatabase.IsValidFolder(DungeonGenProject.Root)) folders.Add(DungeonGenProject.Root);
            if (AssetDatabase.IsValidFolder(DungeonGenProject.LocalRoot)) folders.Add(DungeonGenProject.LocalRoot);
            if (folders.Count == 0) return 0;

            int repaired = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:ZoneDefinition", folders.ToArray()))
            {
                string zonePath = AssetDatabase.GUIDToAssetPath(guid);
                if (gaveUp.Contains(zonePath)) continue;
                var zone = AssetDatabase.LoadAssetAtPath<ZoneDefinition>(zonePath);
                if (!HasStaleTiles(zone, zonePath)) continue;

                // 값을 한 번 썼다가 그대로 다시 읽힌다. 참조가 지금 있는 프리팹으로 다시 이어진다. 파일과 저장 표시는 그대로다
                EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(zone), zone);
                if (HasStaleTiles(zone, zonePath))
                {
                    gaveUp.Add(zonePath);
                    Debug.LogWarning($"[던전 생성기] 받은 조각을 다시 읽지 못했습니다: {zonePath}. 구역 폴더를 우클릭해 Reimport 해 주세요.");
                }
                else repaired++;
            }
            return repaired;
        }

        /// <summary>
        /// 메모리에서는 비어 있는데 구역 설정 파일에는 적혀 있고 그 프리팹 파일도 있는 조각이 있는지.
        /// 저장하지 않은 변경이 있는 구역, 파일과 줄 수가 다른 구역은 보지 않는다 (메모리 쪽이 더 새것일 수 있다).
        /// </summary>
        static bool HasStaleTiles(ZoneDefinition zone, string zonePath)
        {
            if (zone == null || zone.tiles == null) return false;
            bool anyEmpty = false;
            foreach (ZoneTileEntry e in zone.tiles)
                if (e == null || e.tile == null) { anyEmpty = true; break; }
            if (!anyEmpty || EditorUtility.IsDirty(zone) || !File.Exists(zonePath)) return false;

            MatchCollection rows = TileLine.Matches(File.ReadAllText(zonePath));
            if (rows.Count != zone.tiles.Count) return false;
            for (int i = 0; i < rows.Count; i++)
            {
                ZoneTileEntry e = zone.tiles[i];
                if (e != null && e.tile != null) continue;
                Group guid = rows[i].Groups[2];
                if (!guid.Success || !long.TryParse(rows[i].Groups[1].Value, out long fileId) || fileId == 0) continue;
                string tilePath = AssetDatabase.GUIDToAssetPath(guid.Value);
                if (!string.IsNullOrEmpty(tilePath) && File.Exists(tilePath)) return true; // 정말 지워진 조각이면 파일이 없다
            }
            return false;
        }
    }

    /// <summary>프리팹 내용을 연 미리보기 씬의 오브젝트인지 가린다.</summary>
    static class EditorSceneManagerUtil
    {
        public static bool IsPreviewSceneObject(GameObject go)
        {
            return go != null && UnityEditor.SceneManagement.EditorSceneManager.IsPreviewSceneObject(go);
        }
    }
}
