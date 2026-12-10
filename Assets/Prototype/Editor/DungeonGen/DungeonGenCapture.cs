using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>
    /// 관리 창의 화면을 그림 파일로 남긴다 (Logs/DungeonGen/window_*.png). 화면을 보여 주며 확인받을 때 쓴다.
    /// 임시 던전을 만들어 창을 채운 뒤 찍고 지운다. 창이 화면에 보여야 하므로 창 없는(batchmode) 에디터에서는 쓸 수 없다.
    /// <c>-executeMethod DungeonProto.DungeonGen.EditorTools.DungeonGenCapture.RunFromCommandLine</c>
    /// </summary>
    public static class DungeonGenCapture
    {
        const string TempCode = "CaptureTemp";
        static DungeonGenWindow window;
        static EditorWindow popup;
        static DungeonDefinition dungeon;
        static ZoneDefinition baseZone;
        static int step;
        static double next;
        static bool exitWhenDone;

        public static void RunFromCommandLine()
        {
            exitWhenDone = true;
            Run();
        }

        public static void Run()
        {
            DungeonGenProject.EnsureSettings();
            Cleanup();
            SocketType door = AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/Door.asset");
            SocketType wide = AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/WidePassage.asset");
            SocketType entrance = AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/ZoneEntrance.asset");

            dungeon = DungeonGenProject.CreateDungeon("화면 확인용 던전", TempCode);
            baseZone = DungeonGenProject.CreateZone(dungeon, "창고 (예시)", "DemoBase", ZoneType.Base, new Color(0.55f, 0.6f, 0.66f));
            ZoneDefinition theme = DungeonGenProject.CreateZone(dungeon, "마트 (예시)", "DemoTheme", ZoneType.Theme, new Color(0.95f, 0.6f, 0.25f));
            DungeonGenProject.CreateZone(dungeon, "카페테리아 (예시)", "DemoSpecial", ZoneType.Special, new Color(0.95f, 0.8f, 0.3f));
            Make(baseZone, TileKind.Start, 2, 2, door, entrance, "입장 로비");
            Make(baseZone, TileKind.Corridor, 1, 2, door, entrance, "");
            Make(baseZone, TileKind.Room, 2, 3, wide, entrance, "하역장");
            Make(baseZone, TileKind.DeadEnd, 1, 1, door, entrance, "");
            Make(baseZone, TileKind.ZoneEntrance, 2, 2, door, entrance, "");
            Make(baseZone, TileKind.LevelChange, 2, 2, door, entrance, "계단실");
            Make(theme, TileKind.ZoneEntrance, 2, 3, wide, entrance, "마트 입구");

            DungeonGenWindow.Open();
            window = EditorWindow.GetWindow<DungeonGenWindow>();
            window.position = new Rect(60f, 60f, 1280f, 720f);
            var so = new SerializedObject(window);
            so.FindProperty("dungeon").objectReferenceValue = dungeon;
            so.FindProperty("zone").objectReferenceValue = baseZone;
            so.FindProperty("tileAsset").objectReferenceValue = baseZone.tiles[2].tile;
            so.FindProperty("tab").intValue = 0;
            so.ApplyModifiedPropertiesWithoutUndo();

            // 소켓 하나를 벽을 따라 옮기고 벽을 다시 만든 조각을, 그 소켓을 선택한 상태로 보여 준다
            DungeonTile shown = baseZone.tiles[2].tile;
            TileFactory.MoveSocket(shown, 0, TileEdge.South, 3f, 0);
            TileFactory.RebuildWalls(shown);
            window.OnTileAdded(baseZone, shown);
            window.SelectSocket(shown, 0);
            window.Focus();

            Directory.CreateDirectory("Logs/DungeonGen");
            step = 0;
            next = EditorApplication.timeSinceStartup + 4.0;
            EditorApplication.update += Tick;
        }

        static void Make(ZoneDefinition zone, TileKind kind, int w, int d, SocketType connect, SocketType entrance, string displayName)
        {
            var f = new Vector2Int(w, d);
            TileFactory.Create(new TileCreateOptions
            {
                zone = zone, kind = kind, footprint = f, displayName = displayName,
                sockets = TileFactory.DefaultSlots(kind, f, connect, entrance),
            });
        }

        static void Tick()
        {
            if (EditorApplication.timeSinceStartup < next) return;
            next = EditorApplication.timeSinceStartup + 1.5;
            try
            {
                switch (step++)
                {
                    case 0: Shot(window, "window_1_zones.png"); BeginDrag(); break;
                    case 1: Shot(window, "window_7_drag.png"); EndDrag(); break;
                    case 2: Shot(window, "window_8_dragged.png"); SetTab(1); break;
                    case 3: Shot(window, "window_2_sockets.png"); SetTab(2); break;
                    case 4: Shot(window, "window_5_dungeon.png"); SetTab(3); break;
                    case 5: Shot(window, "window_6_import.png"); SetTab(0); break;
                    case 6:
                        TileCreateWindow.Open(window, dungeon, baseZone);
                        popup = EditorWindow.GetWindow<TileCreateWindow>(true, "조각 생성", true);
                        popup.position = new Rect(120f, 80f, 440f, 600f);
                        break;
                    case 7: Shot(popup, "window_3_create.png"); popup.Close(); ShowMall(); break;
                    case 8: if (mallShown) Shot(window, "window_4_mall.png"); break;
                    default:
                        EditorApplication.update -= Tick;
                        window.Close();
                        Cleanup();
                        Debug.Log("관리 창 화면을 Logs/DungeonGen 에 저장했다.");
                        if (exitWhenDone) EditorApplication.Exit(0);
                        break;
                }
            }
            catch (System.Exception e)
            {
                EditorApplication.update -= Tick;
                Debug.LogException(e);
                Cleanup();
                if (exitWhenDone) EditorApplication.Exit(1);
            }
        }

        static bool mallShown;

        // ── 미리보기에서 소켓 끌기를 흉내 낸다 (마우스 이벤트를 창에 보낸다). 결과는 Logs/DungeonGen/dragcheck.txt

        static Vector2 dragFrom;
        static string dragBefore;

        static string PlaceOf(DungeonTile tile, int index)
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            bool ok = TileFactory.TryReadPlace(tile, tile.Sockets[index], s.levelHeight, out TileEdge edge, out float along, out int level);
            return $"{tile.Sockets[index].name}: {edge} {along:0.###} m, level {level}{(ok ? "" : " (not on a wall)")}";
        }

        static void Send(EventType type, Vector2 at)
        {
            var e = new Event { type = type, mousePosition = at, button = 0, clickCount = 1 };
            try { window.SendEvent(e); }
            catch (ExitGUIException) { }
        }

        static void BeginDrag()
        {
            DungeonTile tile = baseZone.tiles[2].tile;
            dragBefore = PlaceOf(tile, 0);
            if (window.SocketPointsInWindow.Length == 0)
            {
                File.WriteAllText("Logs/DungeonGen/dragcheck.txt", "FAIL  the preview did not report socket positions\n");
                return;
            }
            dragFrom = window.SocketPointsInWindow[0];
            Send(EventType.MouseDown, dragFrom);
            Send(EventType.MouseDrag, dragFrom + new Vector2(18f, 0f));
            Send(EventType.MouseDrag, dragFrom + new Vector2(36f, 3f));
            window.Repaint();
        }

        static void EndDrag()
        {
            if (dragBefore == null || window.SocketPointsInWindow.Length == 0) return;
            Send(EventType.MouseUp, dragFrom + new Vector2(36f, 3f));
            DungeonTile tile = baseZone.tiles[2].tile;
            string after = PlaceOf(tile, 0);
            bool moved = after != dragBefore && after.Contains("South") && !after.Contains("not on a wall");
            File.WriteAllText("Logs/DungeonGen/dragcheck.txt",
                (moved ? "OK    " : "FAIL  ") + "dragging a socket in the preview moves it along the wall\n  before: " + dragBefore + "\n  after:  " + after + "\n");
            window.Repaint();
        }

        /// <summary>실제 데이터(복합 쇼핑몰)가 있으면 그것을 고른 모습도 찍는다.</summary>
        static void ShowMall()
        {
            var mall = AssetDatabase.LoadAssetAtPath<DungeonDefinition>(DungeonGenProject.DungeonsFolder + "/Mall/Mall.asset");
            mallShown = mall != null;
            if (!mallShown) return;
            window.SelectDungeon(mall);
            window.Focus();
        }

        static void SetTab(int tab)
        {
            var so = new SerializedObject(window);
            so.FindProperty("tab").intValue = tab;
            so.ApplyModifiedPropertiesWithoutUndo();
            window.Repaint();
        }

        static void Shot(EditorWindow target, string file)
        {
            target.Focus();
            Rect r = target.position;
            float ppp = EditorGUIUtility.pixelsPerPoint;
            int w = Mathf.RoundToInt(r.width * ppp), h = Mathf.RoundToInt(r.height * ppp);
            Color[] pixels = InternalEditorUtility.ReadScreenPixel(r.position * ppp, w, h);
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.SetPixels(pixels);
            tex.Apply();
            File.WriteAllBytes("Logs/DungeonGen/" + file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        static void Cleanup()
        {
            string folder = DungeonGenProject.DungeonsFolder + "/" + TempCode;
            if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            AssetDatabase.SaveAssets();
        }
    }
}
