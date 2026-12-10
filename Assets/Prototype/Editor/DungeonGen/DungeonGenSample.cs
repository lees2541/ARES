using UnityEditor;
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>
    /// 예시 던전을 만든다. 생성기와 "씬에 가져오기"를 조각이 아직 없을 때도 바로 걸어 볼 수 있게 하는 그레이박스 묶음이다.
    /// 내 PC 전용 자리(<see cref="DungeonGenProject.LocalRoot"/>, .gitignore 대상)에 만들어지므로 Git 에 올라가지 않는다.
    /// 조각은 관리 툴의 "조각 생성"과 같은 방법으로 만든다 (바닥판, 둘레 벽, 모든 칸 변에 소켓).
    /// </summary>
    public static class DungeonGenSample
    {
        public const string Code = "Sample";

        /// <summary>예시 던전이 이미 있으면 그것을, 없으면 null.</summary>
        public static DungeonDefinition Find()
        {
            return AssetDatabase.LoadAssetAtPath<DungeonDefinition>(DungeonGenProject.LocalRoot + "/Dungeons/" + Code + "/" + Code + ".asset");
        }

        /// <summary>예시 던전을 만든다. 이미 있으면 그대로 돌려준다 (다시 만들려면 폴더를 지운다).</summary>
        public static DungeonDefinition Create()
        {
            DungeonDefinition existing = Find();
            if (existing != null) return existing;

            DungeonGenSettings settings = DungeonGenProject.EnsureSettings();
            SocketType door = Socket("Door"), wide = Socket("WidePassage"), entrance = Socket("ZoneEntrance");
            if (door == null || entrance == null)
            {
                Debug.LogError("기본 소켓(Door, ZoneEntrance)을 찾지 못해 예시 던전을 만들지 못했다.");
                return null;
            }
            if (wide == null) wide = door;

            DungeonDefinition dungeon = DungeonGenProject.CreateDungeon("예시 던전 (내 PC 전용)", Code, true);

            ZoneDefinition hall = DungeonGenProject.CreateZone(dungeon, "예시 기본 구역", "SampleBase", ZoneType.Base, new Color(0.55f, 0.6f, 0.66f));
            Make(hall, TileKind.Start, 2, 2, door, entrance);
            Make(hall, TileKind.Corridor, 1, 1, door, entrance, 1.5f);
            Make(hall, TileKind.Corridor, 1, 2, door, entrance);
            Make(hall, TileKind.Room, 2, 2, door, entrance);
            Make(hall, TileKind.Room, 2, 3, door, entrance, 0.7f);
            Make(hall, TileKind.Room, 3, 3, door, entrance, 0.4f);
            Make(hall, TileKind.DeadEnd, 1, 1, door, entrance);
            Make(hall, TileKind.DeadEnd, 2, 2, door, entrance);
            Make(hall, TileKind.ZoneEntrance, 1, 1, door, entrance);
            Make(hall, TileKind.ZoneEntrance, 2, 1, door, entrance);

            ZoneDefinition a = DungeonGenProject.CreateZone(dungeon, "예시 테마 A", "SampleA", ZoneType.Theme, new Color(0.95f, 0.6f, 0.25f));
            ZoneDefinition b = DungeonGenProject.CreateZone(dungeon, "예시 테마 B", "SampleB", ZoneType.Theme, new Color(0.62f, 0.45f, 0.85f));
            ZoneDefinition c = DungeonGenProject.CreateZone(dungeon, "예시 테마 C (출입구 둘)", "SampleC", ZoneType.Theme, new Color(0.3f, 0.7f, 0.75f));
            foreach (ZoneDefinition zone in new[] { a, b, c })
            {
                // 테마 구역 안쪽은 넓은 통로로 잇는다 (기본 구역의 문과 다른 소켓도 섞어 쓸 수 있다는 예)
                SocketType inner = zone == b ? wide : door;
                Make(zone, TileKind.ZoneEntrance, 2, 2, inner, entrance);
                Make(zone, TileKind.Corridor, 1, 1, inner, entrance);
                Make(zone, TileKind.Room, 2, 2, inner, entrance);
                Make(zone, TileKind.Room, 2, 3, inner, entrance, 0.6f);
                Make(zone, TileKind.DeadEnd, 1, 1, inner, entrance);
            }
            c.minEntrances = 2;
            c.maxEntrances = 2;
            EditorUtility.SetDirty(c);

            // 주 경로 두 개의 목표가 될 가장자리 전용 특수 구역 둘
            ZoneDefinition goal1 = DungeonGenProject.CreateZone(dungeon, "예시 목표 1", "SampleGoal1", ZoneType.Special, new Color(0.95f, 0.8f, 0.3f));
            ZoneDefinition goal2 = DungeonGenProject.CreateZone(dungeon, "예시 목표 2", "SampleGoal2", ZoneType.Special, new Color(0.85f, 0.4f, 0.5f));
            goal1.edgeOnly = true;
            goal2.edgeOnly = true;
            EditorUtility.SetDirty(goal1);
            EditorUtility.SetDirty(goal2);
            Make(goal1, TileKind.Special, 3, 3, door, entrance);
            Make(goal2, TileKind.Special, 2, 2, door, entrance);

            DungeonGenProject.SyncZones(dungeon);
            EditorUtility.SetDirty(dungeon);
            AssetDatabase.SaveAssets();
            return dungeon;
        }

        static SocketType Socket(string code)
        {
            return AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/" + code + ".asset");
        }

        static void Make(ZoneDefinition zone, TileKind kind, int width, int depth, SocketType connect, SocketType entrance, float weight = 1f)
        {
            var footprint = new Vector2Int(width, depth);
            DungeonTile tile = TileFactory.Create(new TileCreateOptions
            {
                zone = zone, kind = kind, footprint = footprint, ceiling = false,
                sockets = TileFactory.DefaultSlots(kind, footprint, connect, entrance),
            });
            if (tile == null) return;
            ZoneTileEntry entry = zone.FindEntry(tile);
            if (entry != null && !Mathf.Approximately(weight, 1f))
            {
                entry.mainWeight = weight;
                entry.branchWeight = weight;
                EditorUtility.SetDirty(zone);
            }
        }
    }
}
