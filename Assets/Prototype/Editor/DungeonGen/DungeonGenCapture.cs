using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
#if !UNITY_2021_2_OR_NEWER
using UnityEditor.Experimental.SceneManagement;
#endif
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>
    /// 관리 창의 화면을 그림 파일로 남긴다 (Logs/DungeonGen/window_*.png). 화면을 보여 주며 확인받을 때 쓴다.
    /// 임시 던전을 만들어 창을 채운 뒤 찍고 지운다. 창이 그려져야 하므로 창 없는(batchmode) 에디터에서는 쓸 수 없다.
    /// 그림은 화면이 아니라 창에서 바로 읽는다. 다른 프로그램의 창이 위를 덮고 있어도 관리 창만 찍힌다 (창 위쪽의 탭 줄은 찍히지 않는다).
    /// 마우스로 하는 일(소켓 끌기, 지도에서 조각 고르기, 조각 그림에서 클릭으로 소켓을 더하고 바꾸고 지우기, 조각 표에서 더블클릭으로 열기)은
    /// 창에 이벤트를 보내 흉내 낸다. 결과는 dragcheck.txt, previewcheck.txt, clickcheck.txt,
    /// 층이 있는 던전의 화면은 stage2check.txt, 3D 지도의 돌리기·옮기기·확대·선택과 보기 설정은 stage3check.txt,
    /// 그림마다 제 탭에서 찍혔는지는 capturecheck.txt 에 남는다.
    /// <c>-executeMethod DungeonProto.DungeonGen.EditorTools.DungeonGenCapture.RunFromCommandLine</c>
    /// </summary>
    public static class DungeonGenCapture
    {
        const string TempCode = "CaptureTemp";
        /// <summary>층이 있는 화면 확인용 던전 (위층 구역, 등장 풀). 미리보기와 구역·던전 설정의 2단계 화면을 찍는 데 쓴다.</summary>
        const string TempCode3D = "CaptureTemp3D";
        static DungeonDefinition dungeon3D;
        static ZoneDefinition upZone;
        static int stackedTile = -1;
        static Rect WindowRect = new Rect(60f, 60f, 1280f, 720f);
        static readonly System.Text.StringBuilder notes = new System.Text.StringBuilder();
        static DungeonGenWindow window;
        static EditorWindow popup;
        static DungeonDefinition dungeon;
        static ZoneDefinition baseZone;
        static ZoneDefinition themeZone;
        /// <summary>화면 확인용 던전의 마트 (예시) 구역 그룹에 만드는 소켓.</summary>
        static SocketType groupSocket;
        static SocketType dualSocket;
        const string GroupSocketName = "셔터 (예시)";
        /// <summary>겸용 소켓의 예시 (연결 + 출입구). 공통 소켓이라 공통 폴더에 만들고, 끝날 때 파일을 지운다.</summary>
        const string DualSocketName = "하역 문 (예시)";
        const string DualSocketCode = "CaptureDual";
        static int step;
        static double next;
        static bool exitWhenDone;
        static bool thenPlayCheck;

        /// <summary>
        /// 명령줄에 <c>-dungeonGenCaptureAt x,y</c> 를 주면 창을 그 자리에 놓는다. 누가 그 PC 를 쓰는 중이면 그 사람의 마우스가 창에 닿아
        /// 흉내 낸 누르기, 끌기와 섞일 수 있다 (찍는 도중에 탭이 바뀌고 끌던 소켓이 풀린 적이 있다). 쓰지 않는 모니터의 자리를 주면 피할 수 있다.
        /// </summary>
        public static void RunFromCommandLine()
        {
            exitWhenDone = true;
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] != "-dungeonGenCaptureAt") continue;
                string[] xy = args[i + 1].Split(',');
                var culture = System.Globalization.CultureInfo.InvariantCulture;
                if (xy.Length == 2 && float.TryParse(xy[0], System.Globalization.NumberStyles.Float, culture, out float x)
                    && float.TryParse(xy[1], System.Globalization.NumberStyles.Float, culture, out float y))
                    WindowRect = new Rect(x, y, WindowRect.width, WindowRect.height);
            }
            Run();
        }

        /// <summary>
        /// 에디터를 한 번만 열고 확인 세 가지를 이어서 돌린다: 자체 검사(report.txt), 화면 찍기(window_*.png 와 *check.txt), Play 확인(playcheck.txt).
        /// 확인마다 에디터를 따로 띄우면 그 PC 를 쓰는 사람의 화면에 창이 여러 번 떴다 닫힌다. 창이 있는 에디터로 돌린다. 끝나면 에디터가 닫힌다.
        /// <c>-executeMethod DungeonProto.DungeonGen.EditorTools.DungeonGenCapture.RunAllFromCommandLine -dungeonGenCaptureAt x,y</c>
        /// </summary>
        public static void RunAllFromCommandLine()
        {
            try
            {
                OpenSavedScene();
                DungeonGenVerify.Run();
            }
            catch (System.Exception e) { Debug.LogException(e); }
            thenPlayCheck = true;
            RunFromCommandLine();
        }

        /// <summary>
        /// 열린 씬이 저장되지 않은 새 씬이면 내 PC 전용 폴더의 시험 씬(Play 확인이 쓰는 그 씬)을 새로 만들어 연다.
        /// 창 있는 에디터를 명령줄로 띄우면 열린 씬이 저장되지 않은 새 씬이고, 자체 검사의 "씬에 놓기"는 그런 씬 옆에 시험 씬을 열지 않고
        /// 건너뛴다 (메뉴에서 돌릴 때 저장하지 않은 씬을 지키려는 것). 이어 돌릴 때는 지킬 씬이 없으므로 저장된 씬을 먼저 열어 그 검사도 돌게 한다.
        /// </summary>
        static void OpenSavedScene()
        {
            if (!string.IsNullOrEmpty(SceneManager.GetActiveScene().path)) return;
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            DungeonGenProject.EnsureFolder(DungeonGenProject.LocalRoot);
            EditorSceneManager.SaveScene(scene, DungeonGenPlayCheck.ScenePath);
        }

        /// <summary>화면 찍기가 끝난 뒤. 이어서 돌리는 중이면 Play 확인으로 넘어가고(끝나면 Play 확인이 에디터를 닫는다), 아니면 에디터를 닫는다.</summary>
        static void Finished(int exitCode)
        {
            if (thenPlayCheck)
            {
                thenPlayCheck = false;
                DungeonGenPlayCheck.RunFromCommandLine();
            }
            else if (exitWhenDone) EditorApplication.Exit(exitCode);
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
            themeZone = theme;
            // 구역 그룹의 소켓 하나: 마트 (예시) 구역에서만 고른다. 던전 폴더 안에 있어서 끝날 때 던전과 함께 지워진다
            groupSocket = DungeonGenProject.CreateSocket(GroupSocketName, "DemoShutter", SocketKind.Connect, 4f, 3.2f, new Color(0.62f, 0.45f, 0.9f, 0.4f), theme);
            DungeonGenProject.CreateZone(dungeon, "카페테리아 (예시)", "DemoSpecial", ZoneType.Special, new Color(0.95f, 0.8f, 0.3f));
            Make(baseZone, TileKind.Start, 2, 2, door, entrance, "입장 로비", "던전에 들어오는 곳 (화면 확인용 예시 설명)");
            Make(baseZone, TileKind.Corridor, 1, 2, door, entrance, "");
            Make(baseZone, TileKind.Room, 2, 3, wide, entrance, "하역장", "화물을 내리는 넓은 방. 선반 사이로 길이 갈린다 (화면 확인용 예시 설명)");
            Make(baseZone, TileKind.DeadEnd, 1, 1, door, entrance, "");
            Make(baseZone, TileKind.ZoneEntrance, 2, 2, door, entrance, "");
            Make(baseZone, TileKind.LevelChange, 2, 2, door, entrance, "계단실");
            Make(theme, TileKind.ZoneEntrance, 2, 3, wide, entrance, "마트 입구");

            DungeonGenWindow.Open();
            window = EditorWindow.GetWindow<DungeonGenWindow>();
            window.position = WindowRect;
            // 사람이 없는 실행이다. 저장하지 않은 소켓 변경을 두고 떠나도 묻는 창을 띄우지 않고 버리게 한다
            window.Unattended = true;
            saveChecked = false;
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
            notes.Clear();
            step = -1;
            next = EditorApplication.timeSinceStartup + 4.0;
            EditorApplication.update += Tick;
        }

        static void Make(ZoneDefinition zone, TileKind kind, int w, int d, SocketType connect, SocketType entrance, string displayName, string description = "")
        {
            var f = new Vector2Int(w, d);
            TileFactory.Create(new TileCreateOptions
            {
                zone = zone, kind = kind, footprint = f, displayName = displayName, description = description,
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
                    case -1: WarmUp(); break;
                    case 0: Shot(window, "window_1_zones.png", 0); BeginDrag(); break;
                    case 1: Shot(window, "window_7_drag.png", 0); EndDrag(); break;
                    case 2: Shot(window, "window_8_dragged.png", 0); SaveDragged(); SetTab(1); break;
                    case 3: Shot(window, "window_2_sockets.png", 1); ShowSocketGroup(); break;
                    case 4: Shot(window, "window_13_socket_groups.png", 1); GroupCheck(); SetTab(4); break;
                    case 5: Shot(window, "window_6_import.png", 4); ShowTempPreview(); break;
                    case 6: HoverDescribed(); break;
                    case 7: Shot(window, "window_11_preview_description.png", 3); ShowSample(2); break;
                    case 8: Shot(window, "window_5_dungeon.png", 2); SetTab(3); break;
                    case 9: Shot(window, "window_9_preview.png", 3); PreviewCheck(); break;
                    case 10: Shot(window, "window_10_preview_selected.png", 3); window.SelectDungeon(dungeon); break;
                    case 11:
                        TileCreateWindow.Open(window, dungeon, baseZone);
                        popup = EditorWindow.GetWindow<TileCreateWindow>(true, "조각 생성", true);
                        popup.position = new Rect(WindowRect.x + 60f, WindowRect.y + 20f, 440f, 620f);
                        break;
                    case 12: Shot(popup, "window_3_create.png"); popup.Close(); ShowMall(); break;
                    case 13: if (mallShown) Shot(window, "window_4_mall.png", 0); ShowTempTile(3); break;
                    case 14: ClickCheck(); break;
                    case 15:
                        // 두 번에 나눠 한다: 그림을 찍고 저장과 되돌리기를 본 뒤, 다음 차례에 다른 조각으로 떠난 결과를 본다
                        if (!saveChecked)
                        {
                            Shot(window, "window_12_socket_edit.png", 0);
                            SaveCheck();
                            saveChecked = true;
                            step--;
                        }
                        else
                        {
                            LeaveCheck();
                            DoubleClickCheck();
                        }
                        break;
                    case 16: ShowProperties(false); break;
                    case 17: Shot(window, "window_14_tile_properties.png", 0); ShowLowerProperties(); break;
                    case 18: Shot(window, "window_16_tile_properties_lower.png", 0); ShowProperties(true); break;
                    case 19: Shot(window, "window_15_socket_properties.png", 0); ShowRestOfProperties(); break;
                    case 20: Shot(window, "window_17_appear_and_toggles.png", 0); window.ScrollRightPane(0f); ShowSocketRole(); break;
                    case 21: Shot(window, "window_18_socket_role.png", 1); Show3D(); break;
                    case 22: Select3D(); break;
                    case 23: Shot(window, "window_19_preview_3d.png", 3); Show3DLevel(); break;
                    case 24: Shot(window, "window_20_preview_level.png", 3); Show3DZone(); break;
                    case 25: Shot(window, "window_21_zone_levels.png", 0); Show3DDungeon(); break;
                    case 26: Shot(window, "window_22_dungeon_levels_pools.png", 2); Begin3DView(); break;
                    case 27: Mouse3DView(); break;
                    case 28: Shot(window, "window_23_preview_3d_view.png", 3); Spread3DView(); break;
                    case 29: Spread3DCheck(); Shot(window, "window_24_preview_3d_spread.png", 3); ZoneMap3DView(); break;
                    case 30: ZoneMap3DCheck(); Shot(window, "window_25_preview_3d_zone_map.png", 3); Top3DView(); break;
                    case 31: Top3DCheck(); Shot(window, "window_26_preview_3d_top.png", 3); Sample3DView(); break;
                    case 32: Sample3DCheck(); Shot(window, "window_27_preview_3d_sample.png", 3); ShowVertical(); break;
                    case 33: VerticalClickCheck(); break;
                    case 34: Shot(window, "window_28_vertical_floor.png", 0); ShowVerticalCeiling(); break;
                    case 35: VerticalDragCheck(); break;
                    case 36: Shot(window, "window_29_vertical_ceiling.png", 0); ShowVerticalType(); break;
                    case 37: Shot(window, "window_30_socket_face.png", 1); ShowLevels(); break;
                    case 38: LevelCheckLower(); break;
                    case 39: LevelCheckUpper(); Shot(window, "window_31_tile_levels.png", 0); TileValueCheck(); break;
                    case 40: Shot(window, "window_32_tile_pending.png", 0); ApplyCheck(); break;
                    case 41: Shot(window, "window_33_settings_pending.png", 2); ApplyCheckEnd(); FocusShow(); break;
                    case 42: window.Repaint(); break;
                    case 43: FocusCheck(); break;
                    default:
                        EditorApplication.update -= Tick;
                        File.WriteAllText("Logs/DungeonGen/capturecheck.txt",
                            (notes.Length == 0 ? "OK    every picture was taken on the tab it was meant for\n" : notes.ToString())
                            + $"      window at {window.position.x:0}, {window.position.y:0} · {window.position.width:0} x {window.position.height:0} · scale {ScaleOf(window):0.##}\n");
                        window.Close();
                        Cleanup();
                        Debug.Log("관리 창 화면을 Logs/DungeonGen 에 저장했다.");
                        Finished(0);
                        break;
                }
            }
            catch (System.Exception e)
            {
                EditorApplication.update -= Tick;
                Debug.LogException(e);
                File.WriteAllText("Logs/DungeonGen/capturecheck.txt", "FAIL  the capture stopped at step " + (step - 1) + ": " + e.GetType().Name + ": " + e.Message + "\n");
                Cleanup();
                Finished(1);
            }
        }

        static bool mallShown;

        // ── 던전 미리보기: 조각이 넉넉한 예시 던전(내 PC 전용)으로 보여 준다. 결과는 Logs/DungeonGen/previewcheck.txt

        static bool sampleCreated;

        /// <summary>예시 던전을 골라 그 탭을 보여 준다. 예시 던전이 없으면 만들고, 끝날 때 지운다.</summary>
        static void ShowSample(int tab)
        {
            DungeonDefinition sample = DungeonGenSample.Find();
            if (sample == null)
            {
                sample = DungeonGenSample.Create();
                sampleCreated = sample != null;
                // 설명이 지도에서 어떻게 보이는지 찍으려고 시작 조각에 예시 설명을 적는다 (새로 만든 예시 던전에만)
                if (sample != null && sample.zones.Count > 0 && sample.zones[0].tiles.Count > 0 && sample.zones[0].tiles[0].tile != null)
                    TileFactory.SetDescription(sample.zones[0].tiles[0].tile, "던전에 들어오는 곳. 여기서 주 경로가 양쪽으로 뻗는다 (예시 설명)");
            }
            if (sample == null) return;
            window.SelectDungeon(sample);
            var so = new SerializedObject(window);
            so.FindProperty("importSeed").intValue = 7;
            so.FindProperty("tab").intValue = tab;
            so.ApplyModifiedPropertiesWithoutUndo();
            window.Focus();
            window.Repaint();
        }

        static string describedLine = "";

        /// <summary>
        /// 설명을 적은 조각이 있는 화면 확인용 던전을 미리보기 탭에 띄운다. 예시 던전이 전부터 있었으면 거기에는 설명이 없어서,
        /// 마우스를 올렸을 때 설명이 뜨는 모습은 이 던전으로 찍는다.
        /// </summary>
        static void ShowTempPreview()
        {
            // 여기부터 2단계 화면까지는 평면 지도로 확인한다 (그림을 전과 견줄 수 있게). 3D 지도는 맨 끝의 3단계 확인에서 본다
            window.Preview3D = false;
            window.SelectDungeon(dungeon);
            SetTab(3);
            window.Focus();
        }

        /// <summary>설명을 적은 시작 조각(입장 로비)에 마우스를 올린다. 설명 상자는 다음 그림에 찍힌다.</summary>
        static void HoverDescribed()
        {
            Layout.LayoutResult result = window.PreviewResult;
            Vector2[] points = window.PreviewTilePointsInWindow;
            if (result == null || result.tiles.Count == 0 || points.Length != result.tiles.Count)
            {
                describedLine = "FAIL  the preview of the capture dungeon has no tiles to hover\n";
                return;
            }
            int start = result.tiles.FindIndex(t => t.role == Layout.TileRole.Start);
            if (start < 0) start = 0;
            string name = result.tiles[start].spec.name;
            DungeonTile prefab = null;
            foreach (var entry in baseZone.tiles)
                if (entry.tile != null && entry.tile.name == name) prefab = entry.tile;
            bool described = prefab != null && !string.IsNullOrEmpty(prefab.description);
            Send(EventType.MouseMove, points[start]);
            describedLine = (described ? "OK    " : "FAIL  ") + $"the mouse is over a tile that has a description ({name}, {result.tiles.Count} tiles, problems {result.problems.Count})\n";
            window.Repaint();
        }

        /// <summary>미리보기 탭에서 조각 하나를 눌러 고르고, 휠로 확대하고, 다른 조각에 마우스를 올린다 (마우스 이벤트를 창에 보낸다).</summary>
        static void PreviewCheck()
        {
            var lines = new System.Text.StringBuilder();
            void Line(bool ok, string what) => lines.AppendLine((ok ? "OK    " : "FAIL  ") + what);

            Layout.LayoutResult result = window.PreviewResult;
            Line(result != null && result.tiles.Count > 0, $"the preview tab computed a layout ({(result != null ? result.tiles.Count : 0)} tiles, seed {(result != null ? result.seed : 0)}, problems {(result != null ? result.problems.Count : -1)})");
            Vector2[] points = window.PreviewTilePointsInWindow;
            Line(result != null && points.Length == result.tiles.Count && points.Length > 0, $"the map reported where each tile is drawn ({points.Length} points)");
            if (result != null && points.Length == result.tiles.Count && points.Length > 1)
            {
                Rect size = window.position;
                int inside = 0;
                foreach (Vector2 p in points) if (p.x > 0f && p.y > 0f && p.x < size.width && p.y < size.height) inside++;
                Line(inside == points.Length, $"every tile is drawn inside the window at fit zoom ({inside}/{points.Length})");

                int start = result.tiles.FindIndex(t => t.role == Layout.TileRole.Start);
                if (start < 0) start = 0;
                Send(EventType.MouseDown, points[start]);
                Send(EventType.MouseUp, points[start]);
                Line(window.PreviewSelectedIndex == start, $"clicking a tile on the map selects it (clicked {start}, selected {window.PreviewSelectedIndex})");

                float before = window.PreviewZoom;
                var wheel = new Event { type = EventType.ScrollWheel, mousePosition = points[start], delta = new Vector2(0f, -3f) };
                try { window.SendEvent(wheel); } catch (ExitGUIException) { }
                Line(window.PreviewZoom > before, $"the mouse wheel zooms the map ({before:0.##} to {window.PreviewZoom:0.##})");

                // 다른 조각에 마우스를 올려 이름과 설명이 뜨게 한다 (다음 그림에 찍힌다)
                Send(EventType.MouseMove, window.PreviewTilePointsInWindow.Length > start ? window.PreviewTilePointsInWindow[start] : points[start]);
            }
            lines.Append(describedLine);
            File.WriteAllText("Logs/DungeonGen/previewcheck.txt", lines.ToString());
            window.Repaint();
        }

        // ── 미리보기에서 소켓 끌기를 흉내 낸다 (마우스 이벤트를 창에 보낸다). 결과는 Logs/DungeonGen/dragcheck.txt

        static Vector2 dragFrom;
        static string dragBefore;

        static string PlaceOf(DungeonTile tile, int index)
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            bool ok = TileFactory.TryReadPlace(tile, tile.Sockets[index], s.levelHeight, out TileEdge edge, out float along, out int level);
            return $"{tile.Sockets[index].name}: {edge} {along:0.###} m, level {level}{(ok ? "" : " (not on a wall)")}";
        }

        static void Send(EventType type, Vector2 at, int button = 0, int clickCount = 1)
        {
            var e = new Event { type = type, mousePosition = at, button = button, clickCount = clickCount };
            try { window.SendEvent(e); }
            catch (ExitGUIException) { }
        }

        // ── 조각 그림에서 클릭으로 소켓을 더하고 바꾸고 지우기, 조각 표에서 더블클릭으로 열기를 흉내 낸다.
        //    결과는 Logs/DungeonGen/clickcheck.txt

        /// <summary>임시 던전의 기본 구역에서 index 번째 조각을 고른 모습으로 되돌린다 (실제 데이터를 보여 준 뒤에 쓴다).</summary>
        static void ShowTempTile(int index)
        {
            window.SelectDungeon(dungeon);
            var so = new SerializedObject(window);
            so.FindProperty("zone").objectReferenceValue = baseZone;
            so.FindProperty("tileAsset").objectReferenceValue = baseZone.tiles[index].tile;
            so.FindProperty("tab").intValue = 0;
            so.ApplyModifiedPropertiesWithoutUndo();
            window.Focus();
            window.Repaint();
        }

        /// <summary>
        /// 속성 묶음 화면을 찍을 모습으로 만든다. 하역장(예시) 조각에 값을 채워 "선택한 조각"의 묶음을 보여 주고(socketView 가 false),
        /// 그 조각의 첫 소켓을 겸용으로 만들어 "선택한 소켓"의 묶음을 보여 준다(true). 결과는 Logs/DungeonGen/propertycheck.txt
        /// </summary>
        /// <summary>
        /// 조각의 속성 묶음 가운데 아래쪽 넷("배치 조건", "소켓", "이름표", "고급")을 펴고 오른쪽 칸을 끝까지 내린다.
        /// 창 높이가 낮아 위의 두 묶음과 한 그림에 들어가지 않아서 따로 찍는다.
        /// </summary>
        static void ShowLowerProperties()
        {
            var lines = new StringBuilder();
            try
            {
                DungeonTile tile = baseZone.tiles[2].tile;
                bool set = TileFactory.SetValues(tile, "화면 확인", t =>
                {
                    t.levelRule = TileLevelRule.TopOnly; t.needEmptyAbove = true; t.minDistanceFromStart = 2; t.maxOpenSockets = 3;
                });
                lines.AppendLine((set ? "OK    " : "FAIL  ") + "placement values were stored on the tile (top level only, empty above, distance 2~, open sockets ~3)");
                window.SetGroupOpen("tile.basic", false);
                window.SetGroupOpen("tile.appear", false);
                window.SetGroupOpen("tile.place", true);
                window.SetGroupOpen("tile.sockets", true);
                window.SetGroupOpen("tile.tags", true);
                window.SetGroupOpen("tile.advanced", true);
                window.SelectSocket(tile, -1);
                window.ScrollRightPane(100000f);
            }
            catch (System.Exception e)
            {
                lines.AppendLine("FAIL  the lower property groups could not be shown: " + e.GetType().Name + ": " + e.Message);
            }
            File.AppendAllText("Logs/DungeonGen/propertycheck.txt", lines.ToString());
            window.Focus();
            window.Repaint();
        }

        /// <summary>
        /// 앞의 그림들에 들어가지 않은 두 묶음을 보여 준다: 조각의 "등장"(개수 줄)과 소켓의 "상태에 따라 켤 것".
        /// 나머지 묶음은 접고 오른쪽 칸을 끝까지 내린다.
        /// </summary>
        static void ShowRestOfProperties()
        {
            try
            {
                DungeonTile tile = baseZone.tiles[2].tile;
                foreach (string key in new[] { "tile.basic", "tile.place", "tile.sockets", "tile.tags", "tile.advanced", "tile.addsocket", "socket.place", "socket.role", "socket.appear" })
                    window.SetGroupOpen(key, false);
                window.SetGroupOpen("tile.appear", true);
                window.SetGroupOpen("socket.toggles", true);
                window.SelectSocket(tile, 0);
                window.ScrollRightPane(100000f);
            }
            catch (System.Exception e)
            {
                File.AppendAllText("Logs/DungeonGen/propertycheck.txt", "FAIL  the remaining property groups could not be shown: " + e.GetType().Name + ": " + e.Message + "\n");
            }
            window.Focus();
            window.Repaint();
        }

        static void ShowProperties(bool socketView)
        {
            var lines = new StringBuilder();
            try
            {
                ShowTempTile(2);
                DungeonTile tile = baseZone.tiles[2].tile;
                if (!socketView)
                {
                    bool set = TileFactory.SetValues(tile, "화면 확인", t =>
                    {
                        t.chance = 2f; t.maxCount = 3; t.tags = TileFactory.ParseTags("넓음, 예시");
                    });
                    bool raised = TileFactory.SetLevels(tile, 2, out string error);
                    lines.AppendLine((set && raised ? "OK    " : "FAIL  ") + "sample values were stored on the tile (chance 2, max count 3, tags, 2 levels)" + (error != null ? "  " + error : ""));
                    lines.AppendLine((!window.IsGroupOpen("tile.place", false) && window.IsGroupOpen("tile.basic", true) ? "OK    " : "FAIL  ")
                        + "property groups start as designed (basic open, placement closed)");
                    window.SetGroupOpen("tile.basic", true);
                    window.SetGroupOpen("tile.appear", true);
                    window.SetGroupOpen("tile.addsocket", false);
                    window.SelectSocket(tile, -1);
                }
                else
                {
                    // 역할은 소켓을 만들 때 정한다: 연결과 출입구를 모두 켠 소켓을 만들어 첫 소켓에 놓는다
                    dualSocket = DungeonGenProject.CreateSocket(DualSocketName, DualSocketCode, SocketKind.Connect, 4f, 3.2f, new Color(0.95f, 0.45f, 0.75f, 0.4f), null, true);
                    bool dual = dualSocket != null && TileFactory.ChangeSocketType(tile, 0, dualSocket)
                        && TileFactory.SetSocketValues(tile, 0, "화면 확인", (t, so) => { so.overrideChance = true; so.chance = 0.5f; });
                    window.OnTileAdded(baseZone, tile);
                    lines.AppendLine((dual && tile.Sockets[0].IsDual && tile.Sockets[0].ActsAsConnect && tile.Sockets[0].ActsAsEntrance ? "OK    " : "FAIL  ")
                        + "a socket made with both roles (connect + entrance) was placed as the first socket");
                    window.SetGroupOpen("tile.basic", false);
                    window.SetGroupOpen("tile.appear", false);
                    window.SetGroupOpen("tile.place", false);
                    window.SetGroupOpen("tile.sockets", false);
                    window.SetGroupOpen("tile.tags", false);
                    window.SetGroupOpen("tile.advanced", false);
                    // "자리" 는 접어서 "등장", "상태에 따라 켤 것" 이 한 그림에 들어오게 한다
                    window.SetGroupOpen("socket.place", false);
                    // 그림과 탭은 칸 위에 고정돼 있다 (스크롤 밖). 소켓 탭의 맨 위부터 보여 준다
                    window.ScrollRightPane(0f);
                    window.SetGroupOpen("socket.appear", true);
                    window.SetGroupOpen("socket.toggles", true);
                    lines.AppendLine((window.IsGroupOpen("socket.toggles", false) && !window.IsGroupOpen("tile.basic", true) ? "OK    " : "FAIL  ")
                        + "opening and closing a property group is remembered");
                    window.SelectSocket(tile, 0);
                }
            }
            catch (System.Exception e)
            {
                lines.AppendLine("FAIL  the property check stopped: " + e.GetType().Name + ": " + e.Message);
            }
            if (socketView) File.AppendAllText("Logs/DungeonGen/propertycheck.txt", lines.ToString());
            else File.WriteAllText("Logs/DungeonGen/propertycheck.txt", lines.ToString());
            window.Focus();
            window.Repaint();
        }

        static void Click(Vector2 at, int button)
        {
            Send(EventType.MouseDown, at, button);
            Send(EventType.MouseUp, at, button);
        }

        /// <summary>그 벽의 그 자리를 덮고 있는 바닥 층 소켓의 유형 이름. 없으면 "없음".</summary>
        static string TypeAt(DungeonTile tile, TileEdge edge, float along)
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            foreach (TileSocket socket in tile.Sockets)
            {
                if (socket.type == null) continue;
                if (!TileFactory.TryReadPlace(tile, socket, s.levelHeight, out TileEdge e, out float a, out int level)) continue;
                if (e == edge && level == 0 && Mathf.Abs(a - along) < socket.type.width * 0.5f + 0.01f) return socket.type.Label;
            }
            return "없음";
        }

        static void ClickCheck()
        {
            var lines = new System.Text.StringBuilder();
            try
            {
                DungeonTile tile = baseZone.tiles[3].tile; // 막다른 방 1x1: 남쪽에만 소켓이 있어 빈 자리가 세 곳이다
                // 창이 이 조각에서 고르게 하는 소켓과 같은 목록이다: 공통 소켓과 조각이 속한 구역 그룹의 소켓
                List<SocketType> usable = DungeonGenProject.SocketsFor(tile.zone).FindAll(t => t != null && t.socketPrefab != null);
                if (window.EmptySlotPointsInWindow.Length == 0 || !window.TryGetEmptySlot(0, out TileEdge edge, out float along) || usable.Count < 2)
                {
                    lines.AppendLine($"FAIL  the tile picture reported no empty socket place ({window.EmptySlotPointsInWindow.Length} places, {usable.Count} socket types)");
                }
                else
                {
                    Vector2 at = window.EmptySlotPointsInWindow[0];
                    int before = tile.Sockets.Length;
                    string first = usable[0].Label, second = usable[1].Label, last = usable[usable.Count - 1].Label;
                    var steps = new (string what, int button, string expect, int count)[]
                    {
                        ("left click on an empty place adds the first socket type", 0, first, before + 1),
                        ("left click on the selected socket changes it to the next type", 0, second, before + 1),
                        ("right click on the selected socket changes it back to the previous type", 1, first, before + 1),
                        ("right click on the first type removes the socket", 1, "없음", before),
                        ("right click on an empty place adds the last socket type", 1, last, before + 1),
                        ("left click on the last type removes the socket", 0, "없음", before),
                    };
                    // 그림에서 고친 것은 편집본에 들어간다. 창이 보여 주는 조각(ShownTile)에서 읽고, 프리팹 파일은 그대로인지 따로 본다
                    bool fileKept = true;
                    foreach (var step in steps)
                    {
                        Click(at, step.button);
                        DungeonTile shown = window.ShownTile;
                        string got = TypeAt(shown, edge, along);
                        int count = shown.Sockets.Length;
                        bool ok = got == step.expect && count == step.count;
                        fileKept &= tile.Sockets.Length == before && TypeAt(tile, edge, along) == "없음";
                        lines.AppendLine((ok ? "OK    " : "FAIL  ") + step.what + $"  ({edge} {along:0.##} m: {got}, sockets {count})");
                    }
                    lines.AppendLine((fileKept ? "OK    " : "FAIL  ") + "clicks in the tile picture do not change the prefab file (Save was not pressed)");

                    // 선택하지 않은 소켓은 끌어도 옮겨지지 않고, 처음 누를 때 선택만 하며 그 소켓의 정보가 나온다
                    if (window.SocketPointsInWindow.Length > 0)
                    {
                        window.SelectSocket(tile, -1);
                        DungeonTile shown = window.ShownTile;
                        string placeWas = PlaceOf(shown, 0);
                        Vector2 from = window.SocketPointsInWindow[0];
                        Send(EventType.MouseDown, from);
                        Send(EventType.MouseDrag, from + new Vector2(18f, 0f));
                        Send(EventType.MouseUp, from + new Vector2(18f, 0f));
                        bool stayed = PlaceOf(window.ShownTile, 0) == placeWas;
                        lines.AppendLine((stayed ? "OK    " : "FAIL  ") + "dragging a socket that is not selected does not move it (it only selects it)");

                        window.SelectSocket(tile, -1);
                        shown = window.ShownTile;
                        string was = shown.Sockets[0].type.Label;
                        Click(window.SocketPointsInWindow[0], 0);
                        shown = window.ShownTile;
                        bool kept = shown.Sockets.Length == before && shown.Sockets[0].type.Label == was;
                        lines.AppendLine((kept ? "OK    " : "FAIL  ") + "the first click on an unselected socket only selects it");
                        string info = window.SocketInfoPlace ?? "";
                        bool described = info.Contains("변의") && info.Contains("%");
                        lines.AppendLine((described ? "OK    " : "FAIL  ") + "the clicked socket's information shows its place and the ratio along the side"
                            + $"  (\"{info}\")");
                    }

                    // 화면 그림에 담을 모습: 빈 자리에 소켓 하나를 더해 선택해 둔다 (저장 전)
                    Click(at, 0);
                    clickEdge = edge;
                    clickAlong = along;
                    clickAt = at;
                    clickBefore = before;
                    lines.AppendLine($"      left for the picture: {TypeAt(window.ShownTile, edge, along)} at {edge} {along:0.##} m, sockets {window.ShownTile.Sockets.Length}"
                        + $", unsaved {window.HasUnsavedSocketEdits}, in the file {tile.Sockets.Length}");
                }
            }
            catch (System.Exception e)
            {
                lines.AppendLine("FAIL  the click check stopped: " + e.GetType().Name + ": " + e.Message);
            }
            File.WriteAllText("Logs/DungeonGen/clickcheck.txt", lines.ToString());
            window.Repaint();
        }

        static bool saveChecked;
        static TileEdge clickEdge;
        static float clickAlong;
        static Vector2 clickAt;
        static int clickBefore;

        /// <summary>
        /// 저장 줄: "저장"을 눌러야 프리팹 파일에 적히고, "되돌리기"는 저장하지 않은 것을 버린다.
        /// 끝에 저장하지 않은 변경을 둔 채 다른 조각을 골라 둔다. 그 결과는 다음 차례에 <see cref="LeaveCheck"/> 가 본다.
        /// </summary>
        static void SaveCheck()
        {
            var lines = new System.Text.StringBuilder();
            try
            {
                DungeonTile tile = baseZone.tiles[3].tile;
                string path = AssetDatabase.GetAssetPath(tile);
                bool waiting = window.HasUnsavedSocketEdits && tile.Sockets.Length == clickBefore;
                bool saved = window.SaveSocketEdits();
                tile = AssetDatabase.LoadAssetAtPath<DungeonTile>(path);
                string added = TypeAt(tile, clickEdge, clickAlong);
                bool written = waiting && saved && !window.HasUnsavedSocketEdits && tile.Sockets.Length == clickBefore + 1 && added != "없음";
                lines.AppendLine((written ? "OK    " : "FAIL  ") + "the added socket is written to the prefab file only when Save is pressed"
                    + $"  (unsaved before {waiting}, saved {saved}, in the file {tile.Sockets.Length}: {added})");

                // 저장한 소켓(선택된 채다)을 눌러 다음 소켓으로 바꾼 뒤 되돌린다
                Click(clickAt, 0);
                string changed = TypeAt(window.ShownTile, clickEdge, clickAlong);
                bool dirty = window.HasUnsavedSocketEdits && changed != added;
                window.DiscardSocketEdits();
                bool reverted = dirty && !window.HasUnsavedSocketEdits && TypeAt(window.ShownTile, clickEdge, clickAlong) == added
                    && TypeAt(AssetDatabase.LoadAssetAtPath<DungeonTile>(path), clickEdge, clickAlong) == added;
                lines.AppendLine((reverted ? "OK    " : "FAIL  ") + "Revert discards the unsaved socket change and shows the saved tile again"
                    + $"  (changed to {changed}, back to {TypeAt(window.ShownTile, clickEdge, clickAlong)})");

                // 저장하지 않은 변경을 둔 채 다른 조각을 고른다. 사람이 있으면 저장할지 묻고, 이 실행(Unattended)에서는 버린다.
                // 되돌린 뒤에도 그 소켓이 선택된 채라서, 한 번 더 누르면 다음 소켓으로 바뀐다
                Click(clickAt, 0);
                leaveDirty = window.HasUnsavedSocketEdits;
                leaveType = added;
                ShowTempTile(2);
            }
            catch (System.Exception e)
            {
                lines.AppendLine("FAIL  the save check stopped: " + e.GetType().Name + ": " + e.Message);
            }
            File.AppendAllText("Logs/DungeonGen/clickcheck.txt", lines.ToString());
            window.Repaint();
        }

        static bool leaveDirty;
        static string leaveType;

        /// <summary>저장하지 않은 소켓 변경을 둔 채 다른 조각으로 갔을 때: 편집본이 닫히고(이 실행에서는 버림) 프리팹 파일은 저장한 모습 그대로다.</summary>
        static void LeaveCheck()
        {
            string line;
            try
            {
                DungeonTile tile = baseZone.tiles[3].tile;
                string now = TypeAt(tile, clickEdge, clickAlong);
                bool closed = leaveDirty && !window.HasUnsavedSocketEdits && TileFactory.DraftRoot == null && now == leaveType;
                line = (closed ? "OK    " : "FAIL  ") + "leaving a tile with unsaved socket changes closes the draft (unattended: discarded, the file keeps the saved socket)"
                    + $"  (unsaved before leaving {leaveDirty}, after {window.HasUnsavedSocketEdits}, in the file {now})"
                    + (closed ? "" : "  [" + window.DraftDebug + "]") + "\n";
            }
            catch (System.Exception e)
            {
                line = "FAIL  the leave check stopped: " + e.GetType().Name + ": " + e.Message + "\n";
            }
            File.AppendAllText("Logs/DungeonGen/clickcheck.txt", line);
            ShowTempTile(3);
        }

        static void DoubleClickCheck()
        {
            string line;
            try
            {
                DungeonTile tile = baseZone.tiles[0].tile;
                string path = AssetDatabase.GetAssetPath(tile);
                Vector2 at = window.FirstTileNamePointInWindow;
                Click(at, 0);
                Send(EventType.MouseDown, at, 0, 2);
                Send(EventType.MouseUp, at, 0, 2);
                PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
                bool opened = stage != null && stage.assetPath == path;
                line = (opened ? "OK    " : "FAIL  ") + "double-clicking a tile name in the table opens the prefab"
                    + $"  (opened: {(stage != null ? stage.assetPath : "nothing")})\n";
                if (stage != null) StageUtility.GoToMainStage();
            }
            catch (System.Exception e)
            {
                line = "FAIL  the double-click check stopped: " + e.GetType().Name + ": " + e.Message + "\n";
            }
            File.AppendAllText("Logs/DungeonGen/clickcheck.txt", line);
            window.Focus();
            window.Repaint();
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
            string first = window.DiagramCaption ?? "";
            Send(EventType.MouseDrag, dragFrom + new Vector2(36f, 3f));
            dragCaption = window.DiagramCaption ?? "";
            dragCaptionMoved = first != dragCaption;
            window.Repaint();
        }

        static string dragCaption = "";
        static bool dragCaptionMoved;

        static void EndDrag()
        {
            if (dragBefore == null || window.SocketPointsInWindow.Length == 0) return;
            Send(EventType.MouseUp, dragFrom + new Vector2(36f, 3f));
            DungeonTile tile = baseZone.tiles[2].tile;
            // 끈 것은 편집본에 들어간다. 창이 보여 주는 조각에서 읽고, 프리팹 파일은 "저장" 전까지 그대로인지 본다
            string after = PlaceOf(window.ShownTile, 0);
            // 앞 차례의 누르기·끌기와 이 차례의 놓기 사이(1.5초)에 창이 앞에 있고 사람이 PC를 쓰면, 실제 입력이 섞여 끌기가 풀릴 때가 있다
            // (2026-12-14: 창이 앞에 있던 실행에서만 실패했고, 뒤에 있던 실행에서는 끄는 동안 hotControl 과 id 가 그대로였다).
            // 그때는 누르기부터 놓기까지 이 차례 안에서 한 번 더 한다. 끄는 모습의 그림(window_7)은 앞 차례에 이미 찍었다
            bool retried = false;
            if (after == dragBefore && !window.HasUnsavedSocketEdits)
            {
                retried = true;
                window.SelectSocket(tile, 0);
                Send(EventType.MouseDown, dragFrom);
                Send(EventType.MouseDrag, dragFrom + new Vector2(18f, 0f));
                Send(EventType.MouseDrag, dragFrom + new Vector2(36f, 3f));
                Send(EventType.MouseUp, dragFrom + new Vector2(36f, 3f));
                after = PlaceOf(window.ShownTile, 0);
            }
            bool moved = after != dragBefore && after.Contains("South") && !after.Contains("not on a wall");
            string line = dragCaption.Split('\n')[0];
            bool ratio = line.Contains("변의") && line.Contains("%") && dragCaptionMoved;
            bool fileKept = window.HasUnsavedSocketEdits && PlaceOf(tile, 0) == dragBefore;
            dragAfter = after;
            File.WriteAllText("Logs/DungeonGen/dragcheck.txt",
                (moved ? "OK    " : "FAIL  ") + "dragging the selected socket in the tile picture moves it along the wall"
                + (retried ? "  (the drag was released between the two steps; done again in one step)" : "")
                + "\n  before: " + dragBefore + "\n  after:  " + after + "\n"
                + (ratio ? "OK    " : "FAIL  ") + "while dragging, the caption follows the mouse with the place and the ratio along the side\n  caption: " + line + "\n"
                + (fileKept ? "OK    " : "FAIL  ") + "the prefab file is not changed until Save is pressed\n  in the file: " + PlaceOf(tile, 0) + "\n");
            window.Repaint();
        }

        static string dragAfter;

        /// <summary>끌어 옮긴 소켓을 "저장"으로 프리팹 파일에 적는다 (저장 전의 모습을 그림으로 찍은 뒤에 부른다).</summary>
        static void SaveDragged()
        {
            if (dragAfter == null) return;
            bool saved = window.SaveSocketEdits();
            DungeonTile tile = baseZone.tiles[2].tile;
            string inFile = PlaceOf(tile, 0);
            bool written = saved && !window.HasUnsavedSocketEdits && inFile == dragAfter;
            File.AppendAllText("Logs/DungeonGen/dragcheck.txt",
                (written ? "OK    " : "FAIL  ") + "Save writes the moved socket to the prefab file\n  in the file: " + inFile + "\n");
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

        /// <summary>소켓 탭에서 구역 그룹의 소켓이 있는 구역(마트 예시)을 고르고 그 소켓을 선택한 모습을 보여 준다.</summary>
        /// <summary>소켓 탭에서 겸용 소켓(연결 + 출입구)을 골라 "역할" 줄을 보이고, 고른 값이 무엇으로 읽히는지 확인한다.</summary>
        static void ShowSocketRole()
        {
            var lines = new StringBuilder();
            SocketType door = AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/Door.asset");
            SocketType entrance = AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/ZoneEntrance.asset");
            lines.AppendLine((DungeonGenLabels.Role(door) == "연결" && DungeonGenLabels.Role(entrance) == "출입" && DungeonGenLabels.Role(dualSocket) == "겸용" ? "OK    " : "FAIL  ")
                + "socket roles read as connect, entrance and both");
            lines.AppendLine((dualSocket != null && DungeonGenLabels.WithRole(dualSocket) == DualSocketName + " (겸용)" && DungeonGenLabels.WithRole(door) == door.Label ? "OK    " : "FAIL  ")
                + "socket lists show the role beside the name, except for plain connect sockets");
            File.AppendAllText("Logs/DungeonGen/propertycheck.txt", lines.ToString());
            var so = new SerializedObject(window);
            so.FindProperty("zone").objectReferenceValue = baseZone;
            so.FindProperty("socket").objectReferenceValue = dualSocket;
            so.FindProperty("tab").intValue = 1;
            so.ApplyModifiedPropertiesWithoutUndo();
            window.SetGroupOpen("sockettype.basic", true);
            window.Focus();
            window.Repaint();
        }

        static void ShowSocketGroup()
        {
            var so = new SerializedObject(window);
            so.FindProperty("zone").objectReferenceValue = themeZone;
            so.FindProperty("socket").objectReferenceValue = groupSocket;
            so.FindProperty("tab").intValue = 1;
            so.ApplyModifiedPropertiesWithoutUndo();
            window.Focus();
            window.Repaint();
        }

        /// <summary>
        /// 창이 실제로 보여 주는 소켓 목록을 읽어 그룹대로 걸러지는지 본다 (Logs/DungeonGen/groupcheck.txt).
        /// 소켓 탭의 목록과, 조각의 소켓을 고칠 때의 목록을 구역별로 본다. 끝나면 고른 구역을 창고 (예시)로 되돌린다.
        /// </summary>
        static void GroupCheck()
        {
            var lines = new System.Text.StringBuilder();
            try
            {
                void Line(bool ok, string what) => lines.AppendLine((ok ? "OK    " : "FAIL  ") + what);
                if (groupSocket == null)
                    lines.AppendLine("FAIL  the zone group socket was not created");
                else
                {
                    List<string> inTheme = window.VisibleSocketNames();
                    Line(inTheme.Contains(GroupSocketName) && inTheme.Contains("문") && inTheme.Contains("구역 입구"),
                        $"sockets tab with the theme zone picked lists the common sockets and that zone's socket ({string.Join(", ", inTheme)})");
                    Line(window.SelectedSocketName == GroupSocketName, $"the zone group socket stays selected on the sockets tab ({window.SelectedSocketName})");

                    SetZone(baseZone);
                    List<string> inBase = window.VisibleSocketNames();
                    Line(!inBase.Contains(GroupSocketName) && inBase.Contains("문"),
                        $"sockets tab with another zone picked hides that zone's socket ({string.Join(", ", inBase)})");
                    Line(window.SelectedSocketName != GroupSocketName, $"a socket hidden by the zone choice is no longer selected ({window.SelectedSocketName})");

                    List<string> baseTile = window.UsableSocketNames(baseZone.tiles[0].tile);
                    List<string> themeTile = window.UsableSocketNames(themeZone.tiles[0].tile);
                    Line(!baseTile.Contains(GroupSocketName) && baseTile.Contains("문"),
                        $"a tile of another zone cannot pick that zone's socket ({string.Join(", ", baseTile)})");
                    Line(themeTile.Count == baseTile.Count + 1 && themeTile[themeTile.Count - 1] == GroupSocketName,
                        $"a tile of the theme zone picks the common sockets first and its own socket last ({string.Join(", ", themeTile)})");

                    var so = new SerializedObject(window);
                    so.FindProperty("showAllSocketGroups").boolValue = true;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    List<string> all = window.VisibleSocketNames();
                    Line(all.Contains(GroupSocketName), $"\"other zones too\" shows every zone group of the dungeon ({string.Join(", ", all)})");
                    so.Update();
                    so.FindProperty("showAllSocketGroups").boolValue = false;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            catch (System.Exception e)
            {
                lines.AppendLine("FAIL  " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                SetZone(baseZone);
            }
            File.WriteAllText("Logs/DungeonGen/groupcheck.txt", lines.ToString());
        }

        static void SetZone(ZoneDefinition zone)
        {
            var so = new SerializedObject(window);
            so.FindProperty("zone").objectReferenceValue = zone;
            so.ApplyModifiedPropertiesWithoutUndo();
            window.VisibleSocketNames(); // 고른 구역에서 보이지 않게 된 소켓을 선택에서 내리게 한다
            window.Repaint();
        }

        static void SetTab(int tab)
        {
            var so = new SerializedObject(window);
            so.FindProperty("tab").intValue = tab;
            so.ApplyModifiedPropertiesWithoutUndo();
            window.Repaint();
        }

        /// <summary>
        /// 첫 그림을 찍기 전에 창을 한 번 읽어 버리고 창 크기를 다시 맞춘다. 배율이 다른 모니터가 섞인 PC 에서는 창을 연 직후의 크기가
        /// 실행마다 달랐다 (1280x720 으로 열었는데 1356x810 으로 잡힌 적이 있다). 첫 그림과 소켓 끌기가 그 영향을 받지 않게 한 박자 쉰다.
        /// </summary>
        static void WarmUp()
        {
            window.Focus();
            float ppp = ScaleOf(window);
            Texture2D tex = GrabWindow(window, Mathf.RoundToInt(window.position.width * ppp), Mathf.RoundToInt(window.position.height * ppp));
            if (tex != null) Object.DestroyImmediate(tex);
            window.position = WindowRect;
            window.Repaint();
        }

        /// <summary>
        /// 창이 실제로 그려지는 배율. OnGUI 밖에서 읽는 EditorGUIUtility.pixelsPerPoint 는 그 창의 값이 아닐 수 있다.
        /// 배율이 다른 모니터가 섞인 PC 에서 부를 때마다 1 과 1.5 를 오갔고, 그 값으로 찍으면 창이 그림 한쪽 구석에 작게 찍혔다.
        /// 그래서 그 창의 패널에서 읽는다.
        /// </summary>
        static float ScaleOf(EditorWindow target)
        {
            float scale = target.rootVisualElement != null ? target.rootVisualElement.scaledPixelsPerPoint : 0f;
            return scale > 0f ? scale : EditorGUIUtility.pixelsPerPoint;
        }

        /// <summary>창을 그림 파일로 남긴다. expectTab 을 주면 그 탭에서 찍혔는지 보고, 아니면 capturecheck.txt 에 적는다 (찍는 동안 누가 창을 누른 경우).</summary>
        static void Shot(EditorWindow target, string file, int expectTab = -1)
        {
            if (expectTab >= 0)
            {
                int tab = new SerializedObject(window).FindProperty("tab").intValue;
                if (tab != expectTab)
                    notes.AppendLine($"FAIL  {file} was taken on tab {tab}, expected tab {expectTab} (a real click on the window during the capture?)");
            }
            target.Focus();
            Rect r = target.position;
            float ppp = ScaleOf(target);
            int w = Mathf.RoundToInt(r.width * ppp), h = Mathf.RoundToInt(r.height * ppp);
            Texture2D tex = GrabWindow(target, w, h);
            if (tex == null)
            {
                // 창에서 바로 읽지 못하면 화면에서 읽는다. 이때는 다른 창이 위를 덮고 있으면 그 창이 찍힌다
                Debug.LogWarning("관리 창 화면 찍기: 창에서 바로 읽지 못해 화면에서 읽는다 (" + file + ")");
                tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.SetPixels(InternalEditorUtility.ReadScreenPixel(r.position * ppp, w, h));
                tex.Apply();
            }
            File.WriteAllBytes("Logs/DungeonGen/" + file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        /// <summary>
        /// 창이 그린 그림을 창에서 바로 읽는다 (에디터 안쪽의 GUIView.GrabPixels). 화면을 읽는 것이 아니라서
        /// 다른 프로그램의 창이 위를 덮고 있어도 관리 창만 찍힌다. 읽을 수 없으면 null.
        /// </summary>
        static Texture2D GrabWindow(EditorWindow target, int w, int h)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            object view = typeof(EditorWindow).GetField("m_Parent", flags)?.GetValue(target);
            MethodInfo grab = null;
            for (System.Type t = view?.GetType(); t != null && grab == null; t = t.BaseType)
                grab = t.GetMethod("GrabPixels", flags | BindingFlags.DeclaredOnly, null, new[] { typeof(RenderTexture), typeof(Rect) }, null);
            if (grab == null) return null;

            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture before = RenderTexture.active;
            try
            {
                rt.Create();
                grab.Invoke(view, new object[] { rt, new Rect(0f, 0f, w, h) });
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0f, 0f, w, h), 0, 0);
                if (SystemInfo.graphicsUVStartsAtTop)
                {
                    // 이렇게 읽은 그림은 위아래가 뒤집혀 있다 (Direct3D 에서 확인). 줄을 거꾸로 놓는다
                    Color32[] pixels = tex.GetPixels32();
                    var flipped = new Color32[pixels.Length];
                    for (int y = 0; y < h; y++)
                        System.Array.Copy(pixels, y * w, flipped, (h - 1 - y) * w, w);
                    tex.SetPixels32(flipped);
                }
                tex.Apply();
                return tex;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("관리 창 화면 찍기: 창에서 바로 읽지 못했다. " + e.Message);
                return null;
            }
            finally
            {
                RenderTexture.active = before;
                rt.Release();
                Object.DestroyImmediate(rt);
            }
        }

        // ── 2단계 화면: 층이 있는 던전의 미리보기, 구역의 "배치"와 "등장", 던전의 "층"과 "등장 풀". 결과는 Logs/DungeonGen/stage2check.txt

        static void Stage2Line(bool ok, string what) => File.AppendAllText("Logs/DungeonGen/stage2check.txt", (ok ? "OK    " : "FAIL  ") + what + "\n");

        /// <summary>층이 있는 화면 확인용 던전을 만든다: 기본 구역, 기본 구역보다 위에 놓이는 구역, 등장 풀에 든 구역 둘.</summary>
        static DungeonDefinition Create3D(SocketType door, SocketType wide, SocketType entrance)
        {
            DungeonDefinition d = DungeonGenProject.CreateDungeon("화면 확인용 던전 (3D)", TempCode3D);
            ZoneDefinition hall = DungeonGenProject.CreateZone(d, "통로 (예시)", "Demo3Base", ZoneType.Base, new Color(0.55f, 0.6f, 0.66f));
            Make(hall, TileKind.Start, 2, 2, door, entrance, "입장 로비");
            Make(hall, TileKind.Corridor, 1, 2, door, entrance, "");
            Make(hall, TileKind.Corridor, 1, 1, door, entrance, "");
            Make(hall, TileKind.Room, 1, 1, door, entrance, "");
            Make(hall, TileKind.Room, 2, 2, door, entrance, "");
            Make(hall, TileKind.Room, 2, 3, door, entrance, "");
            Make(hall, TileKind.DeadEnd, 1, 1, door, entrance, "");
            Make(hall, TileKind.ZoneEntrance, 2, 2, door, entrance, "");
            Make(hall, TileKind.ZoneEntrance, 1, 1, door, entrance, "");

            upZone = DungeonGenProject.CreateZone(d, "옥상 정원 (예시)", "Demo3Up", ZoneType.Theme, new Color(0.35f, 0.75f, 0.45f));
            // 층을 바꾸는 구역 입구: 출입 소켓은 바닥 층, 구역 안쪽으로 가는 소켓은 한 층 위
            var f = new Vector2Int(2, 3);
            List<SocketSlot> slots = TileFactory.DefaultSlots(TileKind.ZoneEntrance, f, wide, entrance);
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].type == entrance) continue;
                SocketSlot slot = slots[i];
                slot.level = 1;
                slots[i] = slot;
            }
            TileFactory.Create(new TileCreateOptions { zone = upZone, kind = TileKind.ZoneEntrance, footprint = f, displayName = "옥상 계단", sockets = slots, levels = 2 });
            Make(upZone, TileKind.Room, 2, 2, wide, entrance, "정원");
            Make(upZone, TileKind.Corridor, 1, 1, wide, entrance, "");
            Make(upZone, TileKind.DeadEnd, 1, 1, wide, entrance, "");
            upZone.tileCountMin = 5;
            upZone.tileCountMax = 8;
            upZone.levelPlacement = ZoneLevelPlacement.AboveBase;
            upZone.minDistanceFromStart = 2;
            EditorUtility.SetDirty(upZone);

            var pool = new ZonePool { name = "상점", min = 1, max = 1 };
            var colors = new[] { new Color(0.95f, 0.6f, 0.25f), new Color(0.62f, 0.45f, 0.85f) };
            for (int i = 0; i < 2; i++)
            {
                ZoneDefinition shop = DungeonGenProject.CreateZone(d, i == 0 ? "잡화점 (예시)" : "약국 (예시)", i == 0 ? "Demo3ShopA" : "Demo3ShopB", ZoneType.Theme, colors[i]);
                Make(shop, TileKind.ZoneEntrance, 2, 2, wide, entrance, "");
                Make(shop, TileKind.Room, 2, 2, wide, entrance, "");
                Make(shop, TileKind.DeadEnd, 1, 1, wide, entrance, "");
                shop.tileCountMin = 2;
                shop.tileCountMax = 4;
                shop.appearChance = i == 0 ? 2f : 1f;
                EditorUtility.SetDirty(shop);
                pool.zones.Add(shop);
            }
            d.pools.Add(pool);
            d.levelMin = 0;
            d.levelMax = 1;
            DungeonGenProject.SyncZones(d);
            EditorUtility.SetDirty(d);
            AssetDatabase.SaveAssets();
            return d;
        }

        /// <summary>층이 있는 던전을 미리보기 탭에 띄운다. 위아래로 겹친 칸이 가장 많은 시드를 고른다.</summary>
        static void Show3D()
        {
            File.WriteAllText("Logs/DungeonGen/stage2check.txt", "");
            try
            {
                SocketType door = AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/Door.asset");
                SocketType wide = AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/WidePassage.asset");
                SocketType entrance = AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/ZoneEntrance.asset");
                dungeon3D = Create3D(door, wide, entrance);
                List<TileIssue> issues = TileValidator.ValidateAll(dungeon3D);
                int errors = issues.FindAll(i => i.level == IssueLevel.Error).Count;
                Stage2Line(errors == 0, $"the 3D capture dungeon passes the checks without errors ({errors} errors, {issues.Count} lines)" + (errors > 0 ? ": " + issues.Find(i => i.level == IssueLevel.Error).message : ""));

                DungeonLayoutSource source = DungeonLayoutSource.Build(dungeon3D, DungeonGenProject.Settings);
                int best = 1, bestCells = -1, ok = 0;
                for (int seed = 1; seed <= 40; seed++)
                {
                    Layout.LayoutResult r = Layout.LayoutGenerator.Generate(source.spec, seed);
                    if (!r.Ok) continue;
                    ok++;
                    if (r.stackedCells > bestCells) { best = seed; bestCells = r.stackedCells; }
                }
                Stage2Line(ok == 40, $"40 seeds of the 3D capture dungeon follow every rule ({ok}/40)");
                Stage2Line(bestCells > 0, $"a seed where zones sit above each other was found (seed {best}, {bestCells} stacked cells)");

                window.SelectDungeon(dungeon3D);
                var so = new SerializedObject(window);
                so.FindProperty("importSeed").intValue = best;
                so.FindProperty("previewLevel").intValue = int.MinValue;
                so.FindProperty("previewSideScroll").vector2Value = Vector2.zero;
                so.FindProperty("tab").intValue = 3;
                so.ApplyModifiedPropertiesWithoutUndo();
                window.FitPreview(); // 앞의 휠 확대 확인이 남아 있으면 지도가 잘려 찍힌다
            }
            catch (System.Exception e)
            {
                Stage2Line(false, "the 3D capture dungeon could not be shown: " + e.GetType().Name + ": " + e.Message);
            }
            window.Focus();
            window.Repaint();
        }

        /// <summary>겹쳐 놓인 위층 조각을 지도에서 눌러 고른다 (위에 그려진 조각이 눌리는지 본다).</summary>
        static void Select3D()
        {
            try
            {
                Layout.LayoutResult r = window.PreviewResult;
                Vector2[] points = window.PreviewTilePointsInWindow;
                bool ready = r != null && r.tiles.Count > 0 && points.Length == r.tiles.Count;
                Stage2Line(ready, $"the preview tab computed the 3D layout ({(r != null ? r.tiles.Count : 0)} tiles, problems {(r != null ? r.problems.Count : -1)})");
                if (!ready) return;
                Stage2Line(r.minLevel == 0 && r.maxLevel == 1 && r.stackedCells > 0, $"the layout spans levels {r.minLevel}~{r.maxLevel} with {r.stackedCells} stacked cells");
                Stage2Line(r.absentZones.Count == 1, $"one pooled zone is left out this seed ({r.absentZones.Count})");
                int depthTiles = 0, deepest = 0;
                stackedTile = -1;
                for (int i = 0; i < r.tiles.Count; i++)
                {
                    Layout.PlacedTile t = r.tiles[i];
                    if (t.zoneDepth >= 0) { depthTiles++; deepest = Mathf.Max(deepest, t.zoneDepth); }
                    if (stackedTile >= 0 || t.level < 1) continue;
                    // 가운데가 아래층의 다른 조각 위에 있는 위층 조각
                    float cx = t.cellX + t.Width * 0.5f, cz = t.cellZ + t.Depth * 0.5f;
                    foreach (Layout.PlacedTile o in r.tiles)
                        if (o.level < t.level && cx > o.cellX && cx < o.cellX + o.Width && cz > o.cellZ && cz < o.cellZ + o.Depth) { stackedTile = i; break; }
                }
                Stage2Line(depthTiles > 0 && deepest > 0, $"theme zone tiles carry a depth ({depthTiles} tiles, deepest {deepest})");
                Stage2Line(stackedTile >= 0, $"an upper tile whose centre is over a lower tile exists (tile {stackedTile})");
                if (stackedTile < 0) return;
                Send(EventType.MouseDown, points[stackedTile]);
                Send(EventType.MouseUp, points[stackedTile]);
                Stage2Line(window.PreviewSelectedIndex == stackedTile, $"clicking where two tiles overlap selects the upper one (clicked {stackedTile}, selected {window.PreviewSelectedIndex})");
            }
            catch (System.Exception e)
            {
                Stage2Line(false, "the stacked tile could not be selected: " + e.GetType().Name + ": " + e.Message);
            }
            window.Repaint();
        }

        /// <summary>한 층만 보기(위층)로 바꾸고, 여러 시드 통계를 돌려 오른쪽 칸을 끝까지 내린다.</summary>
        static void Show3DLevel()
        {
            try
            {
                var so = new SerializedObject(window);
                so.FindProperty("previewLevel").intValue = 1;
                so.FindProperty("surveyCount").intValue = 40;
                so.FindProperty("previewSideScroll").vector2Value = new Vector2(0f, 100000f);
                so.ApplyModifiedPropertiesWithoutUndo();
                Layout.LayoutSurvey survey = window.RunPreviewSurvey();
                int upId = dungeon3D.zones.IndexOf(upZone);
                Stage2Line(survey != null && survey.okCount == survey.seedCount && survey.stackedSeeds > 0 && upId >= 0 && survey.zoneSeeds[upId] == survey.seedCount,
                    survey == null ? "the survey did not run" : $"the survey of 40 seeds ran (ok {survey.okCount}/{survey.seedCount}, stacked seeds {survey.stackedSeeds}, levels {survey.levelMin}~{survey.levelMax})");
            }
            catch (System.Exception e)
            {
                Stage2Line(false, "the level filter and survey could not be shown: " + e.GetType().Name + ": " + e.Message);
            }
            window.Focus();
            window.Repaint();
        }

        /// <summary>"구역과 조각" 탭에서 위층 구역을 골라 "배치"와 "등장" 묶음을 편다.</summary>
        static void Show3DZone()
        {
            try
            {
                window.SelectDungeon(dungeon3D);
                var so = new SerializedObject(window);
                so.FindProperty("zone").objectReferenceValue = upZone;
                so.FindProperty("tileAsset").objectReferenceValue = null;
                so.FindProperty("centerScroll").vector2Value = Vector2.zero;
                so.FindProperty("tab").intValue = 0;
                so.ApplyModifiedPropertiesWithoutUndo();
                window.SetGroupOpen("zone.basic", false);
                window.SetGroupOpen("zone.place", true);
                window.SetGroupOpen("zone.appear", true);
                window.SetGroupOpen("zone.related", true);
                window.SetGroupOpen("zone.inside", false);
            }
            catch (System.Exception e)
            {
                Stage2Line(false, "the zone settings could not be shown: " + e.GetType().Name + ": " + e.Message);
            }
            window.Focus();
            window.Repaint();
        }

        /// <summary>"던전 설정" 탭에서 "층"과 "등장 풀" 묶음을 편다.</summary>
        static void Show3DDungeon()
        {
            try
            {
                foreach (string key in new[] { "dungeon.main", "dungeon.branches", "dungeon.shape", "dungeon.limits" }) window.SetGroupOpen(key, false);
                window.SetGroupOpen("dungeon.levels", true);
                window.SetGroupOpen("dungeon.pools", true);
                var so = new SerializedObject(window);
                so.FindProperty("previewLevel").intValue = int.MinValue;
                so.FindProperty("centerScroll").vector2Value = Vector2.zero;
                so.FindProperty("tab").intValue = 2;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            catch (System.Exception e)
            {
                Stage2Line(false, "the dungeon settings could not be shown: " + e.GetType().Name + ": " + e.Message);
            }
            window.Focus();
            window.Repaint();
        }

        // ── 3단계 화면: 돌려 가며 보는 3D 미리보기. 마우스 이벤트를 창에 보내 돌리기, 옮기기, 확대, 선택을 흉내 낸다.
        //    결과는 Logs/DungeonGen/stage3check.txt

        static void Stage3Line(bool ok, string what) => File.AppendAllText("Logs/DungeonGen/stage3check.txt", (ok ? "OK    " : "FAIL  ") + what + "\n");

        static void SendDrag(Vector2 from, Vector2 delta, int button)
        {
            Send(EventType.MouseDown, from, button);
            var e = new Event { type = EventType.MouseDrag, mousePosition = from + delta, delta = delta, button = button };
            try { window.SendEvent(e); }
            catch (ExitGUIException) { }
            Send(EventType.MouseUp, from + delta, button);
        }

        static void Reset3DView(int level, int zone, bool zoneMap, float spread, float yaw, float pitch)
        {
            window.Preview3D = true;
            window.SetPreviewFilter(spread, level, zone, zoneMap);
            window.SetPreviewCamera(yaw, pitch);
            window.FitPreview();
            window.Focus();
            window.Repaint();
        }

        /// <summary>층이 있는 던전을 3D 지도로 띄운다 (처음의 비스듬한 방향).</summary>
        static void Begin3DView()
        {
            File.WriteAllText("Logs/DungeonGen/stage3check.txt", "");
            try
            {
                window.SelectDungeon(dungeon3D);
                var so = new SerializedObject(window);
                so.FindProperty("previewSideScroll").vector2Value = Vector2.zero;
                so.FindProperty("tab").intValue = 3;
                so.ApplyModifiedPropertiesWithoutUndo();
                Reset3DView(int.MinValue, -1, false, 0f, 35f, 36f);
            }
            catch (System.Exception e)
            {
                Stage3Line(false, "the 3D map could not be shown: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>누르기, 왼쪽 끌기(돌리기), 오른쪽 끌기(옮기기), 휠(확대), 두 번 누르기(가운데로)를 흉내 낸다.</summary>
        static void Mouse3DView()
        {
            try
            {
                Layout.LayoutResult r = window.PreviewResult;
                Vector2[] points = window.PreviewTilePointsInWindow;
                bool ready = window.Preview3D && r != null && r.tiles.Count > 0 && points.Length == r.tiles.Count;
                Stage3Line(ready, $"the preview tab shows the 3D map ({(r != null ? r.tiles.Count : 0)} tiles, yaw {window.PreviewYaw:0.#}, pitch {window.PreviewPitch:0.#})");
                if (!ready) return;
                Rect size = window.position;
                int inside = 0;
                foreach (Vector2 p in points) if (p.x > 0f && p.y > 0f && p.x < size.width && p.y < size.height) inside++;
                Stage3Line(inside == points.Length, $"every tile is drawn inside the window at fit zoom ({inside}/{points.Length})");
                Stage3Line(window.Preview3DShown == r.tiles.Count && window.Preview3DDimmed == 0 && window.Preview3DHidden == 0,
                    $"with no filter every tile is drawn fully ({window.Preview3DShown} shown, {window.Preview3DDimmed} dimmed, {window.Preview3DHidden} hidden)");

                int upper = stackedTile >= 0 && stackedTile < r.tiles.Count ? stackedTile : 0;
                Send(EventType.MouseDown, points[upper]);
                Send(EventType.MouseUp, points[upper]);
                Stage3Line(window.PreviewSelectedIndex == upper, $"clicking the top face of an upper tile selects it (clicked {upper}, selected {window.PreviewSelectedIndex})");

                float yaw = window.PreviewYaw, pitch = window.PreviewPitch;
                SendDrag(points[upper], new Vector2(40f, 10f), 0);
                Stage3Line(Mathf.Abs(Mathf.DeltaAngle(yaw, window.PreviewYaw) - 16f) < 0.5f && Mathf.Abs(window.PreviewPitch - pitch - 4f) < 0.5f && window.PreviewSelectedIndex == upper,
                    $"dragging with the left button turns the map and keeps the selection (yaw {yaw:0.#} to {window.PreviewYaw:0.#}, pitch {pitch:0.#} to {window.PreviewPitch:0.#}, selected {window.PreviewSelectedIndex})");

                Vector2 pan = window.PreviewPan;
                yaw = window.PreviewYaw;
                SendDrag(points[upper], new Vector2(-30f, 20f), 1);
                Vector2 moved = window.PreviewPan - pan;
                Stage3Line(Mathf.Abs(moved.x + 30f) < 0.5f && Mathf.Abs(moved.y - 20f) < 0.5f && Mathf.Approximately(yaw, window.PreviewYaw),
                    $"dragging with the right button moves the map without turning it (moved {moved.x:0.#}, {moved.y:0.#})");

                float zoom = window.PreviewZoom;
                var wheel = new Event { type = EventType.ScrollWheel, mousePosition = points[upper], delta = new Vector2(0f, -3f) };
                try { window.SendEvent(wheel); } catch (ExitGUIException) { }
                Stage3Line(window.PreviewZoom > zoom, $"the mouse wheel zooms the 3D map ({zoom:0.##} to {window.PreviewZoom:0.##})");

                // 그림은 처음 방향에서 찍는다. 고른 조각은 그대로 둔다
                Reset3DView(int.MinValue, -1, false, 0f, 35f, 36f);
            }
            catch (System.Exception e)
            {
                Stage3Line(false, "the mouse checks of the 3D map failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        static float gapBefore;
        static int lowerTile = -1;

        /// <summary>위층 조각과 그 아래 조각의 화면 간격을 재 두고, 층을 벌리고 위층만 고른다.</summary>
        static void Spread3DView()
        {
            try
            {
                Layout.LayoutResult r = window.PreviewResult;
                Vector2[] points = window.PreviewTilePointsInWindow;
                if (r == null || points.Length != r.tiles.Count || stackedTile < 0) { Stage3Line(false, "no stacked tile to measure the level spread with"); return; }
                Layout.PlacedTile upper = r.tiles[stackedTile];
                float cx = upper.cellX + upper.Width * 0.5f, cz = upper.cellZ + upper.Depth * 0.5f;
                lowerTile = r.tiles.FindIndex(o => o.level < upper.level && cx > o.cellX && cx < o.cellX + o.Width && cz > o.cellZ && cz < o.cellZ + o.Depth);
                gapBefore = lowerTile >= 0 ? points[lowerTile].y - points[stackedTile].y : 0f;
                window.SetPreviewFilter(1f, 1, -1, false);
                window.SelectPreviewTile(stackedTile);
            }
            catch (System.Exception e)
            {
                Stage3Line(false, "the level spread could not be set: " + e.GetType().Name + ": " + e.Message);
            }
            window.Focus();
            window.Repaint();
        }

        static void Spread3DCheck()
        {
            try
            {
                Layout.LayoutResult r = window.PreviewResult;
                Vector2[] points = window.PreviewTilePointsInWindow;
                bool ready = r != null && points.Length == r.tiles.Count && stackedTile >= 0 && lowerTile >= 0;
                float gap = ready ? points[lowerTile].y - points[stackedTile].y : 0f;
                Stage3Line(ready && gap > gapBefore + 4f, $"spreading the levels moves an upper tile away from the tile under it on screen ({gapBefore:0.#} px to {gap:0.#} px)");
                int upperCount = ready ? r.tiles.FindAll(t => t.level <= 1 && 1 <= t.TopLevel).Count : 0;
                Stage3Line(ready && window.Preview3DShown == upperCount && window.Preview3DDimmed == r.tiles.Count - upperCount && window.Preview3DDimmed > 0,
                    $"choosing one level dims the tiles of the other levels ({window.Preview3DShown} shown, {window.Preview3DDimmed} dimmed, {upperCount} tiles touch level 1)");
            }
            catch (System.Exception e)
            {
                Stage3Line(false, "the level spread could not be checked: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>위층 구역만 "구역 지도처럼" 본다.</summary>
        static void ZoneMap3DView()
        {
            try
            {
                Reset3DView(int.MinValue, dungeon3D.zones.IndexOf(upZone), true, 0f, 35f, 36f);
            }
            catch (System.Exception e)
            {
                Stage3Line(false, "the zone map view could not be set: " + e.GetType().Name + ": " + e.Message);
            }
        }

        static void ZoneMap3DCheck()
        {
            try
            {
                Layout.LayoutResult r = window.PreviewResult;
                int upId = dungeon3D.zones.IndexOf(upZone);
                int inZone = r != null ? r.CountZone(upId) : 0;
                Stage3Line(r != null && inZone > 0 && window.Preview3DShown == inZone && window.Preview3DHidden == r.tiles.Count - inZone,
                    $"the zone map view draws only the chosen zone ({window.Preview3DShown} shown, {window.Preview3DHidden} hidden, {inZone} tiles in the zone)");
                Stage3Line(Mathf.Approximately(window.PreviewPitch, 90f) && Mathf.Approximately(window.PreviewYaw, 0f),
                    $"the zone map view looks straight down with north up (yaw {window.PreviewYaw:0.#}, pitch {window.PreviewPitch:0.#})");
                // 그리지 않는 조각의 자리를 눌러도 그 조각이 선택되지 않는다
                Vector2[] points = window.PreviewTilePointsInWindow;
                int hidden = r != null ? r.tiles.FindIndex(t => t.zoneId != upId) : -1;
                // 지도 칸 안에 있는 자리만 누른다 (칸 밖이면 창의 다른 단추가 눌린다)
                if (r != null && points.Length == r.tiles.Count)
                    hidden = r.tiles.FindIndex(t => t.zoneId != upId && window.PreviewMapRectInWindow.Contains(points[t.index]));
                if (hidden >= 0 && points.Length == r.tiles.Count)
                {
                    Send(EventType.MouseDown, points[hidden]);
                    Send(EventType.MouseUp, points[hidden]);
                    Stage3Line(window.PreviewSelectedIndex != hidden, $"a tile that is not drawn cannot be selected (clicked {hidden}, selected {window.PreviewSelectedIndex})");
                }
                else Stage3Line(true, "no hidden tile lies inside the map area in the zone map view, so none was clicked");
                // 빈 자리를 누르면 선택이 풀린다. 그림에는 고른 조각이 보이게 다시 고른다
                if (stackedTile >= 0) window.SelectPreviewTile(stackedTile);
            }
            catch (System.Exception e)
            {
                Stage3Line(false, "the zone map view could not be checked: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>모든 구역을 위에서 똑바로 본다 (평면 지도와 같은 방향).</summary>
        static void Top3DView()
        {
            try
            {
                Reset3DView(int.MinValue, -1, false, 0f, 0f, 90f);
            }
            catch (System.Exception e)
            {
                Stage3Line(false, "the top view could not be set: " + e.GetType().Name + ": " + e.Message);
            }
        }

        static void Top3DCheck()
        {
            try
            {
                Layout.LayoutResult r = window.PreviewResult;
                Vector2[] points = window.PreviewTilePointsInWindow;
                bool ready = r != null && r.tiles.Count > 1 && points.Length == r.tiles.Count;
                // 위에서 보면 동쪽 조각이 오른쪽에, 북쪽 조각이 위쪽에 그려진다 (평면 지도와 같다)
                int agree = 0, pairs = 0;
                for (int i = 1; ready && i < r.tiles.Count; i++)
                {
                    Layout.PlacedTile a = r.tiles[0], b = r.tiles[i];
                    float dx = (b.cellX + b.Width * 0.5f) - (a.cellX + a.Width * 0.5f), dz = (b.cellZ + b.Depth * 0.5f) - (a.cellZ + a.Depth * 0.5f);
                    Vector2 d = points[i] - points[0];
                    if (Mathf.Abs(dx) > 0.01f) { pairs++; if (Mathf.Sign(dx) == Mathf.Sign(d.x)) agree++; }
                    if (Mathf.Abs(dz) > 0.01f) { pairs++; if (Mathf.Sign(dz) == -Mathf.Sign(d.y)) agree++; }
                }
                Stage3Line(ready && pairs > 0 && agree == pairs, $"the top view draws east to the right and north up, like the flat map ({agree}/{pairs} directions agree)");
                if (ready && stackedTile >= 0)
                {
                    Send(EventType.MouseDown, points[stackedTile]);
                    Send(EventType.MouseUp, points[stackedTile]);
                    Stage3Line(window.PreviewSelectedIndex == stackedTile, $"clicking where two tiles overlap in the top view selects the upper one (clicked {stackedTile}, selected {window.PreviewSelectedIndex})");

                    // 두 번 누르면 그 조각이 가운데로 오고, 그 조각을 중심으로 돈다
                    Send(EventType.MouseDown, points[stackedTile], 0, 2);
                    Send(EventType.MouseUp, points[stackedTile], 0, 2);
                    doubleClicked = stackedTile;
                }
            }
            catch (System.Exception e)
            {
                Stage3Line(false, "the top view could not be checked: " + e.GetType().Name + ": " + e.Message);
            }
        }

        static int doubleClicked = -1;

        /// <summary>조각이 많은 예시 던전을 3D 지도로 띄운다.</summary>
        static void Sample3DView()
        {
            try
            {
                // 앞에서 두 번 누른 조각이 돌리는 중심이 됐는지 본다 (다시 그려진 뒤라 값이 들어 있다)
                Layout.LayoutResult r = window.PreviewResult;
                if (doubleClicked >= 0 && r != null && doubleClicked < r.tiles.Count)
                {
                    Layout.PlacedTile t = r.tiles[doubleClicked];
                    Vector3 pivot = window.PreviewPivot;
                    bool centred = Mathf.Abs(pivot.x - (t.cellX + t.Width * 0.5f)) < 0.01f && Mathf.Abs(pivot.z - (t.cellZ + t.Depth * 0.5f)) < 0.01f;
                    Stage3Line(centred && window.PreviewSelectedIndex == doubleClicked && window.PreviewPan == Vector2.zero,
                        $"double clicking a tile makes it the centre the map turns around (tile {doubleClicked}, pivot {pivot.x:0.##}, {pivot.z:0.##})");
                }
                Reset3DView(int.MinValue, -1, false, 0f, 35f, 36f);
                ShowSample(3);
                window.FitPreview();
            }
            catch (System.Exception e)
            {
                Stage3Line(false, "the sample dungeon could not be shown in 3D: " + e.GetType().Name + ": " + e.Message);
            }
            window.Focus();
            window.Repaint();
        }

        static void Sample3DCheck()
        {
            try
            {
                Layout.LayoutResult r = window.PreviewResult;
                Vector2[] points = window.PreviewTilePointsInWindow;
                bool ready = window.Preview3D && r != null && r.tiles.Count > 0 && points.Length == r.tiles.Count;
                Rect size = window.position;
                int inside = 0;
                if (ready) foreach (Vector2 p in points) if (p.x > 0f && p.y > 0f && p.x < size.width && p.y < size.height) inside++;
                Stage3Line(ready && inside == points.Length, $"the sample dungeon fits the 3D map at fit zoom ({inside}/{points.Length} tiles inside the window)");
                int start = ready ? r.tiles.FindIndex(t => t.role == Layout.TileRole.Start) : -1;
                if (start >= 0)
                {
                    Send(EventType.MouseDown, points[start]);
                    Send(EventType.MouseUp, points[start]);
                    Stage3Line(window.PreviewSelectedIndex == start, $"clicking the start tile of the sample dungeon selects it (clicked {start}, selected {window.PreviewSelectedIndex})");
                    Send(EventType.MouseMove, points[start]);
                }
            }
            catch (System.Exception e)
            {
                Stage3Line(false, "the sample dungeon could not be checked in 3D: " + e.GetType().Name + ": " + e.Message);
            }
            window.Repaint();
        }


        // ── 바닥·천장 소켓: 떨어지는 중개 방(바닥에 출입 소켓)과 천장에 같은 소켓을 둔 입구 조각을 조각 그림에서 만든다.
        //    결과는 Logs/DungeonGen/verticalcheck.txt

        static SocketType hatchSocket;
        static DungeonTile dropRoom, dropEntry;
        const string HatchSocketName = "낙하구 (예시)";

        static void VerticalLine(bool ok, string what)
            => File.AppendAllText("Logs/DungeonGen/verticalcheck.txt", (ok ? "OK    " : "FAIL  ") + what + "\n");

        /// <summary>그 칸의 그 면(up 이 true 면 천장)에 놓인 바닥·천장 소켓이 몇 번째인지. 없으면 -1.</summary>
        static int VerticalIndex(DungeonTile tile, Vector2Int cell, bool up)
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            TileSocket[] sockets = tile.Sockets;
            for (int i = 0; i < sockets.Length; i++)
            {
                if (sockets[i].type == null || !TileFactory.IsVertical(tile, sockets[i])) continue;
                if (TileFactory.TryReadVertical(tile, sockets[i], s, out Vector2Int c, out bool u, out _) && c == cell && u == up) return i;
            }
            return -1;
        }

        static int EmptyVerticalSlot(Vector2Int cell, bool up)
        {
            for (int i = 0; i < window.EmptySlotPointsInWindow.Length; i++)
                if (window.TryGetEmptyVerticalSlot(i, out Vector2Int c, out bool u) && c == cell && u == up) return i;
            return -1;
        }

        static void ShowTile(ZoneDefinition zone, DungeonTile tile, int socket)
        {
            window.SelectDungeon(dungeon);
            var so = new SerializedObject(window);
            so.FindProperty("zone").objectReferenceValue = zone;
            so.FindProperty("tileAsset").objectReferenceValue = tile;
            so.FindProperty("tab").intValue = 0;
            so.ApplyModifiedPropertiesWithoutUndo();
            window.OnTileAdded(zone, tile);
            window.SelectSocket(tile, socket);
            window.ScrollRightPane(0f);
            window.Focus();
            window.Repaint();
        }

        /// <summary>마트 (예시) 구역에 구역 그룹의 바닥·천장 출입 소켓과 중개 방(벽 소켓만)을 만들고, 그 중개 방을 고른 모습으로 둔다.</summary>
        static void ShowVertical()
        {
            File.WriteAllText("Logs/DungeonGen/verticalcheck.txt", "");
            try
            {
                SocketType door = AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/Door.asset");
                hatchSocket = DungeonGenProject.CreateSocket(HatchSocketName, "DemoHatch", SocketKind.Entrance, 3f, 3f, new Color(1f, 0.45f, 0.2f, 0.45f), themeZone, false, SocketFace.FloorCeiling);
                var one = new Vector2Int(1, 1);
                dropRoom = TileFactory.Create(new TileCreateOptions
                {
                    zone = themeZone, kind = TileKind.Antechamber, footprint = one, displayName = "낙하 대기실",
                    description = "기본 구역에서 들어와 바닥의 구멍으로 마트에 떨어지는 작은 방 (화면 확인용 예시 설명)",
                    sockets = TileFactory.DefaultSlots(TileKind.Antechamber, one, door, null),
                });
                dropEntry = themeZone.tiles[0].tile;
                VerticalLine(hatchSocket != null && hatchSocket.IsVertical && dropRoom != null && dropEntry != null,
                    "a floor and ceiling entrance socket was made in the zone group, and an antechamber with wall sockets only");
                if (dropRoom != null) ShowTile(themeZone, dropRoom, -1);
            }
            catch (System.Exception e)
            {
                VerticalLine(false, "the floor and ceiling socket sample could not be made: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>조각 그림에서 칸 안의 빈 자리를 눌러 바닥 소켓을 더하고, Shift+클릭으로 천장으로 바꾸고, 되돌린 뒤 다시 더해 저장한다.</summary>
        static void VerticalClickCheck()
        {
            try
            {
                DungeonTile tile = dropRoom;
                string path = AssetDatabase.GetAssetPath(tile);
                int before = tile.Sockets.Length;
                int slot = EmptyVerticalSlot(Vector2Int.zero, false);
                int ceilingSlot = EmptyVerticalSlot(Vector2Int.zero, true);
                VerticalLine(slot >= 0 && ceilingSlot >= 0, $"the tile picture shows an empty floor place and an empty ceiling place in the cell ({window.EmptySlotPointsInWindow.Length} empty places)");
                if (slot < 0) return;
                Vector2 at = window.EmptySlotPointsInWindow[slot];

                Click(at, 0);
                DungeonTile shown = window.ShownTile;
                int floor = VerticalIndex(shown, Vector2Int.zero, false);
                VerticalLine(floor >= 0 && shown.Sockets[floor].type == hatchSocket && shown.Sockets.Length == before + 1 && window.HasUnsavedSocketEdits && tile.Sockets.Length == before,
                    $"left click on the empty floor place adds the floor socket to the draft, not to the file (sockets {shown.Sockets.Length}, in the file {tile.Sockets.Length})");

                // 선택된 소켓을 Shift+클릭하면 면이 바뀐다 (바닥에서 천장으로)
                var shiftDown = new Event { type = EventType.MouseDown, mousePosition = at, button = 0, clickCount = 1, modifiers = EventModifiers.Shift };
                try { window.SendEvent(shiftDown); } catch (ExitGUIException) { }
                var shiftUp = new Event { type = EventType.MouseUp, mousePosition = at, button = 0, clickCount = 1, modifiers = EventModifiers.Shift };
                try { window.SendEvent(shiftUp); } catch (ExitGUIException) { }
                shown = window.ShownTile;
                bool flipped = VerticalIndex(shown, Vector2Int.zero, true) >= 0 && VerticalIndex(shown, Vector2Int.zero, false) < 0 && shown.Sockets.Length == before + 1;
                VerticalLine(flipped, "shift click on the floor socket moves it to the ceiling of the same cell"
                    + (flipped ? "" : $"  (floor {VerticalIndex(shown, Vector2Int.zero, false)}, ceiling {VerticalIndex(shown, Vector2Int.zero, true)}, sockets {shown.Sockets.Length}) [{window.DraftDebug}]"));

                window.DiscardSocketEdits();
                shown = window.ShownTile;
                VerticalLine(!window.HasUnsavedSocketEdits && shown.Sockets.Length == before, "Revert discards the floor and ceiling socket that was not saved");

                Click(at, 0);
                bool saved = window.SaveSocketEdits();
                tile = AssetDatabase.LoadAssetAtPath<DungeonTile>(path);
                floor = VerticalIndex(tile, Vector2Int.zero, false);
                VerticalLine(saved && floor >= 0 && tile.Sockets[floor].name == "Socket_F0_0" && tile.Sockets.Length == before + 1,
                    $"the floor socket is written to the prefab file when Save is pressed ({(floor >= 0 ? tile.Sockets[floor].name : "none")})");

                // 그림에 담을 모습: 바닥에 구멍을 내고(벽 다시 만들기) 바닥 소켓을 선택해 둔다
                bool rebuilt = TileFactory.RebuildWalls(tile);
                tile = AssetDatabase.LoadAssetAtPath<DungeonTile>(path);
                dropRoom = tile;
                int floorPieces = 0;
                Transform geometry = tile.transform.Find(TileFactory.GeometryName);
                if (geometry != null)
                    foreach (Transform child in geometry)
                        if (child.name == "Floor") floorPieces++;
                List<TileIssue> issues = TileValidator.Validate(tile);
                VerticalLine(rebuilt && floorPieces == 4 && !issues.Exists(i => i.level != IssueLevel.Info),
                    $"rebuilding the walls cuts the hole in the floor and the antechamber passes the tile check (floor pieces {floorPieces}, issues {issues.FindAll(i => i.level != IssueLevel.Info).Count})");
                ShowTile(themeZone, tile, floor);
            }
            catch (System.Exception e)
            {
                VerticalLine(false, "the floor and ceiling click check stopped: " + e.GetType().Name + ": " + e.Message);
            }
            window.Repaint();
        }

        /// <summary>마트 입구(2 x 3칸)의 천장에 같은 소켓을 더해 선택한 모습으로 둔다. 다음 차례에 <see cref="VerticalDragCheck"/> 가 끌어 옮긴다.</summary>
        static void ShowVerticalCeiling()
        {
            try
            {
                string info = window.SocketInfoPlace ?? "";
                VerticalLine(info.Contains("바닥") && info.Contains("칸"), $"the selected floor socket's information shows its side and cell (\"{info}\")");
                string path = AssetDatabase.GetAssetPath(dropEntry);
                int added = TileFactory.AddVerticalSocket(dropEntry, hatchSocket, new Vector2Int(0, 1), true);
                dropEntry = AssetDatabase.LoadAssetAtPath<DungeonTile>(path);
                int ceiling = VerticalIndex(dropEntry, new Vector2Int(0, 1), true);
                VerticalLine(added >= 0 && ceiling >= 0, "a ceiling socket was added to the zone entrance tile");
                ShowTile(themeZone, dropEntry, ceiling);
            }
            catch (System.Exception e)
            {
                VerticalLine(false, "the ceiling socket sample could not be made: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>선택한 천장 소켓을 옆 칸으로 끌어 옮기고 저장한다. 구역 검사도 본다 (중개 방과 입구 조각이 같은 출입 소켓으로 이어지는지).</summary>
        static void VerticalDragCheck()
        {
            try
            {
                string path = AssetDatabase.GetAssetPath(dropEntry);
                var fromCell = new Vector2Int(0, 1);
                var toCell = new Vector2Int(1, 1);
                int index = VerticalIndex(window.ShownTile, fromCell, true);
                int target = EmptyVerticalSlot(toCell, true);
                bool ready = index >= 0 && index < window.SocketPointsInWindow.Length && target >= 0;
                VerticalLine(ready, "the tile picture shows the ceiling socket and the empty ceiling place of the next cell");
                if (ready)
                {
                    Vector2 from = window.SocketPointsInWindow[index], to = window.EmptySlotPointsInWindow[target];
                    Send(EventType.MouseDown, from);
                    Send(EventType.MouseDrag, Vector2.Lerp(from, to, 0.5f));
                    Send(EventType.MouseDrag, to);
                    Send(EventType.MouseUp, to);
                    DungeonTile shown = window.ShownTile;
                    bool movedInDraft = VerticalIndex(shown, toCell, true) >= 0 && VerticalIndex(shown, fromCell, true) < 0 && window.HasUnsavedSocketEdits;
                    VerticalLine(movedInDraft, "dragging the selected ceiling socket moves it to the ceiling of the next cell (unsaved)");
                    bool saved = window.SaveSocketEdits();
                    dropEntry = AssetDatabase.LoadAssetAtPath<DungeonTile>(path);
                    int moved = VerticalIndex(dropEntry, toCell, true);
                    VerticalLine(saved && moved >= 0 && dropEntry.Sockets[moved].name == "Socket_C1_1", $"the moved ceiling socket is saved with its new name ({(moved >= 0 ? dropEntry.Sockets[moved].name : "none")})");
                    TileFactory.RebuildWalls(dropEntry);
                    dropEntry = AssetDatabase.LoadAssetAtPath<DungeonTile>(path);
                    moved = VerticalIndex(dropEntry, toCell, true);
                    List<TileIssue> zoneIssues = TileValidator.ValidateZone(dungeon, themeZone);
                    bool matched = !zoneIssues.Exists(i => i.message.Contains("중개 방"));
                    VerticalLine(matched, "the zone check finds the entrance tile that matches the antechamber's floor socket"
                        + (matched ? "" : "  (" + zoneIssues.Find(i => i.message.Contains("중개 방")).message + ")"));
                    ShowTile(themeZone, dropEntry, moved);
                }
            }
            catch (System.Exception e)
            {
                VerticalLine(false, "the floor and ceiling drag check stopped: " + e.GetType().Name + ": " + e.Message);
            }
            window.Repaint();
        }

        /// <summary>소켓 탭에서 바닥·천장 소켓을 고른 모습을 보여 준다 (붙는 면, 구멍 한 변, 위에서 본 그림).</summary>
        static void ShowVerticalType()
        {
            try
            {
                string info = window.SocketInfoPlace ?? "";
                VerticalLine(info.Contains("천장"), $"the selected ceiling socket's information shows the ceiling (\"{info}\")");
                var so = new SerializedObject(window);
                so.FindProperty("zone").objectReferenceValue = themeZone;
                so.FindProperty("socket").objectReferenceValue = hatchSocket;
                so.FindProperty("tab").intValue = 1;
                so.ApplyModifiedPropertiesWithoutUndo();
                window.SetGroupOpen("sockettype.basic", true);
                VerticalLine(window.SelectedSocketName == HatchSocketName, $"the floor and ceiling socket is selected on the sockets tab ({window.SelectedSocketName})");
            }
            catch (System.Exception e)
            {
                VerticalLine(false, "the sockets tab could not show the floor and ceiling socket: " + e.GetType().Name + ": " + e.Message);
            }
            window.Focus();
            window.Repaint();
        }

        // ───────── 적용과 취소, 복층 그림 (PM 건의 2026-12-14). 결과는 Logs/DungeonGen/applycheck.txt ─────────

        static void ApplyLine(bool ok, string what)
            => File.AppendAllText("Logs/DungeonGen/applycheck.txt", (ok ? "OK    " : "FAIL  ") + what + "\n");

        static DungeonTile levelTile;
        static int upperSocket = -1;

        /// <summary>2층짜리 조각의 위층에 소켓을 하나 놓고 그 조각을 고른다. 그림은 바닥 층부터 보여야 한다.</summary>
        static void ShowLevels()
        {
            File.WriteAllText("Logs/DungeonGen/applycheck.txt", "");
            try
            {
                levelTile = baseZone.tiles[1].tile;
                bool two = TileFactory.LevelsOf(levelTile) >= 2 || TileFactory.SetLevels(levelTile, 2, out _);
                SocketType type = null;
                foreach (TileSocket so in levelTile.Sockets)
                    if (so.type != null && !so.type.IsVertical) { type = so.type; break; }
                int before = levelTile.Sockets.Length;
                upperSocket = type != null ? TileFactory.AddSocket(levelTile, type, TileEdge.North, 1) : -1;
                levelTile = baseZone.tiles[1].tile;
                ApplyLine(two && upperSocket >= 0 && levelTile.Sockets.Length == before + 1, $"a two level tile got a socket on its upper level (socket {upperSocket} of {levelTile.Sockets.Length})");
                ShowTile(baseZone, levelTile, -1);
            }
            catch (System.Exception e)
            {
                ApplyLine(false, "the two level tile could not be prepared: " + e.GetType().Name + ": " + e.Message);
            }
        }

        static bool OnPicture(int socket)
            => socket >= 0 && socket < window.SocketPointsInWindow.Length && window.SocketPointsInWindow[socket].x > -1000f;

        /// <summary>바닥 층을 볼 때는 위층 소켓이 그림에 없다. 그 뒤 위층 소켓을 골라 그림이 그 층으로 넘어가게 한다.</summary>
        static void LevelCheckLower()
        {
            if (levelTile == null || upperSocket < 0) return;
            int lower = 0;
            for (int i = 0; i < levelTile.Sockets.Length; i++)
                if (i != upperSocket && OnPicture(i)) lower++;
            ApplyLine(window.DiagramLevel == 0 && !OnPicture(upperSocket) && lower > 0,
                $"the picture starts on level 0 and leaves out the upper socket (level {window.DiagramLevel}, {lower} sockets drawn, upper drawn {OnPicture(upperSocket)})");
            window.SelectSocket(levelTile, upperSocket);
            window.Repaint();
        }

        static void LevelCheckUpper()
        {
            if (levelTile == null || upperSocket < 0) return;
            int lower = 0;
            for (int i = 0; i < levelTile.Sockets.Length; i++)
                if (i != upperSocket && OnPicture(i)) lower++;
            ApplyLine(window.DiagramLevel == 1 && OnPicture(upperSocket) && lower == 0,
                $"selecting the upper socket turns the picture to level 1 and shows only that level (level {window.DiagramLevel}, upper drawn {OnPicture(upperSocket)}, lower drawn {lower})");
        }

        /// <summary>조각의 값을 고치면 편집본에만 들어가고, 취소하면 돌아가고, 적용하면 프리팹에 적힌다. 끝에 적용 전 변경을 하나 남긴다 (그림용).</summary>
        static void TileValueCheck()
        {
            try
            {
                DungeonTile tile = levelTile;
                if (tile == null) return;
                float was = tile.chance, wasSelf = tile.repeatSelfWeight;
                bool set = window.SetShownTileValues("화면 확인", t => { t.chance = was + 2f; t.repeatSelfWeight = 3f; });
                DungeonTile shown = window.ShownTile;
                ApplyLine(set && window.HasUnsavedSocketEdits && shown != tile && Mathf.Approximately(shown.chance, was + 2f) && Mathf.Approximately(tile.chance, was),
                    $"a changed tile value waits in the draft and the prefab file keeps the old value (shown {shown.chance:0.##}, file {tile.chance:0.##})");
                window.CancelAll();
                ApplyLine(!window.HasUnsavedSocketEdits && Mathf.Approximately(window.ShownTile.chance, was), "cancel drops the changed tile value");
                window.SetShownTileValues("화면 확인", t => { t.chance = was + 2f; t.repeatSelfWeight = 3f; });
                bool applied = window.ApplyAll();
                tile = baseZone.tiles[1].tile;
                ApplyLine(applied && !window.HasUnsavedSocketEdits && Mathf.Approximately(tile.chance, was + 2f) && Mathf.Approximately(tile.repeatSelfWeight, 3f),
                    $"apply writes the changed tile values to the prefab (chance {tile.chance:0.##}, repeat weight {tile.repeatSelfWeight:0.##})");
                window.SetShownTileValues("화면 확인", t => { t.chance = was; t.repeatSelfWeight = wasSelf; });
                window.ApplyAll();
                // 그림에 담을 모습: 적용 전 변경이 하나 있는 조각
                levelTile = baseZone.tiles[1].tile;
                window.SetShownTileValues("화면 확인", t => t.repeatSelfWeight = 2f);
                window.SetGroupOpen("tile.basic", false);
                window.SetGroupOpen("tile.appear", false);
                window.SetGroupOpen("tile.place", true);
                window.ScrollRightPane(0f);
                window.Repaint();
            }
            catch (System.Exception e)
            {
                ApplyLine(false, "the tile value check stopped: " + e.GetType().Name + ": " + e.Message);
            }
        }

        static string dungeonFileBefore;
        static int dungeonLengthBefore;

        /// <summary>던전 설정을 고치면 메모리에만 있고 파일은 그대로다. 취소하면 돌아가고, 적용하면 파일에 적힌다. 끝에 적용 전 변경을 하나 남긴다 (그림용).</summary>
        static void ApplyCheck()
        {
            try
            {
                window.CancelAll();
                window.SelectDungeon(dungeon);
                string path = AssetDatabase.GetAssetPath(dungeon);
                AssetDatabase.SaveAssets();
                string before = File.ReadAllText(path);
                int was = dungeon.mainPathLengthMax;
                dungeonFileBefore = before;
                dungeonLengthBefore = was;

                window.BeginSettingsEdit();
                dungeon.mainPathLengthMax = was + 3;
                EditorUtility.SetDirty(dungeon);
                window.EndSettingsEdit();
                ApplyLine(window.HasPendingSettings && !EditorUtility.IsDirty(dungeon) && File.ReadAllText(path) == before,
                    $"a changed dungeon setting waits for apply and the file is untouched (pending {window.PendingCount})");
                AssetDatabase.SaveAssets();
                ApplyLine(File.ReadAllText(path) == before && dungeon.mainPathLengthMax == was + 3, "saving the project does not write the waiting change");
                window.CancelAll();
                ApplyLine(!window.HasPendingSettings && dungeon.mainPathLengthMax == was && File.ReadAllText(path) == before && !EditorUtility.IsDirty(dungeon),
                    $"cancel puts the setting back (now {dungeon.mainPathLengthMax}, was {was})");

                window.BeginSettingsEdit();
                dungeon.mainPathLengthMax = was + 3;
                EditorUtility.SetDirty(dungeon);
                window.EndSettingsEdit();
                bool applied = window.ApplyAll();
                string after = File.ReadAllText(path);
                ApplyLine(applied && !window.HasPendingSettings && after != before && after.Contains("mainPathLengthMax: " + (was + 3)),
                    "apply writes the setting to the file");
                window.BeginSettingsEdit();
                dungeon.mainPathLengthMax = was;
                EditorUtility.SetDirty(dungeon);
                window.EndSettingsEdit();
                window.ApplyAll();
                ApplyLine(File.ReadAllText(path) == before, "changing it back and applying gives the first file again");

                // 툴이 스스로 파일에 적은 변경(조각 추가 등)은 적용 전 변경으로 보지 않는다
                window.BeginSettingsEdit();
                dungeon.mainPathLengthMax = was + 1;
                EditorUtility.SetDirty(dungeon);
                AssetDatabase.SaveAssetIfDirty(dungeon);
                window.EndSettingsEdit();
                ApplyLine(!window.HasPendingSettings, "a change the tool already saved is not counted as waiting");
                dungeon.mainPathLengthMax = was;
                EditorUtility.SetDirty(dungeon);
                AssetDatabase.SaveAssetIfDirty(dungeon);

                // 그림에 담을 모습: 던전 설정에 적용 전 변경이 하나 있다
                window.BeginSettingsEdit();
                dungeon.mainPathLengthMax = was + 3;
                EditorUtility.SetDirty(dungeon);
                window.EndSettingsEdit();
                SetTab(2);
            }
            catch (System.Exception e)
            {
                ApplyLine(false, "the apply check stopped: " + e.GetType().Name + ": " + e.Message);
            }
        }

        static void ApplyCheckEnd()
        {
            try
            {
                if (dungeonFileBefore == null) return;
                window.CancelAll();
                ApplyLine(!window.HasPendingSettings && dungeon.mainPathLengthMax == dungeonLengthBefore
                    && File.ReadAllText(AssetDatabase.GetAssetPath(dungeon)) == dungeonFileBefore, "cancel after the picture leaves the dungeon as it was");
            }
            catch (System.Exception e)
            {
                ApplyLine(false, "the apply check stopped at the end: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // ───────── 글 칸에 앞서 적던 글이 따라오지 않는지 (PM 2026-12-14). 결과는 Logs/DungeonGen/focuscheck.txt ─────────
        //    "씬에 가져오기" 탭의 시드 칸을 눌러 글을 적고, 창의 구성을 바꿔(보이지 않는 것을 앞에 더 그려 번호를 민다)
        //    입력이 다른 칸으로 넘어가는지 본다. 지키기를 끈 채로 먼저 해 보아 고치기 전의 증상이 재현되는지도 적는다.

        static void FocusLine(bool ok, string what)
            => File.AppendAllText("Logs/DungeonGen/focuscheck.txt", (ok ? "OK    " : "FAIL  ") + what + "\n");

        static void FocusNote(string what)
            => File.AppendAllText("Logs/DungeonGen/focuscheck.txt", "NOTE  " + what + "\n");

        static void FocusShow()
        {
            File.WriteAllText("Logs/DungeonGen/focuscheck.txt", "");
            window.DebugExtraControls = 0;
            window.DebugGuardOff = false;
            SetTab(4);
            window.Focus();
        }

        static void Key(char character)
        {
            var e = new Event { type = EventType.KeyDown, character = character };
            try { window.SendEvent(e); }
            catch (ExitGUIException) { }
        }

        static void KeyCodeDown(KeyCode code)
        {
            var e = new Event { type = EventType.KeyDown, keyCode = code };
            try { window.SendEvent(e); }
            catch (ExitGUIException) { }
        }

        static void FocusCheck()
        {
            int seedBefore = window.DebugSeed;
            try
            {
                Vector2 at = window.DebugSeedAt;
                FocusNote($"seed field at {at.x:0}, {at.y:0} · seed {seedBefore}");
                if (at == Vector2.zero) { FocusLine(false, "the seed field was not drawn, so nothing was checked"); return; }

                // 1. 고치기 전: 지키기를 끄고, 글을 적던 중에 구성이 바뀌면 키보드가 밀린 번호에 남는다
                window.DebugGuardOff = true;
                Click(at, 0);
                int focused = window.DebugKeyboard;
                if (focused == 0)
                {
                    FocusNote("a sent click did not give the seed field the keyboard here (the window may be behind others), so typing could not be checked");
                    return;
                }
                FocusLine(true, "a click gives the seed field the keyboard (control " + focused + ")");
                Key('7');
                FocusLine(window.DebugEditing, "typing puts the field in edit mode");
                window.DebugExtraControls = 1;
                Send(EventType.MouseUp, at);
                FocusLine(window.DebugKeyboard == focused && window.DebugEditing,
                    "guard off: after the layout changes the keyboard stays on the old number, which is now another control (the reported symptom) · keyboard " + window.DebugKeyboard);

                // 2. 고친 뒤: 구성이 바뀌면 입력을 놓는다
                KeyCodeDown(KeyCode.Escape);
                window.DebugGuardOff = false;
                Send(EventType.MouseUp, at);
                Click(at, 0);
                focused = window.DebugKeyboard;
                Key('7');
                int drops = window.DebugFocusDrops;
                FocusLine(focused != 0 && window.DebugEditing && window.DebugFocusDrops == drops, "guard on: clicking and typing still works while the layout stays the same");
                window.DebugExtraControls = 2;
                Send(EventType.MouseUp, at);
                FocusLine(window.DebugKeyboard == 0 && !window.DebugEditing && window.DebugFocusDrops == drops + 1,
                    "guard on: after the layout changes the text input is dropped · keyboard " + window.DebugKeyboard + ", drops " + (window.DebugFocusDrops - drops));

                // 3. 평소대로 적기: 눌러서 42 를 적고 Enter
                Click(at, 0);
                drops = window.DebugFocusDrops;
                Key('4');
                Key('2');
                KeyCodeDown(KeyCode.Return);
                Key('\n');
                // 보낸 글자가 칸의 값까지 바꾸는지는 환경을 탄다 (PC 확인 2026-12-15: 클릭으로 키보드는 받지만 보낸 글자는 값에 들어가지 않았다).
                // 값이 그대로면 실패가 아니라 "여기서는 확인하지 못함"으로 적는다. 손으로 적어 보는 확인이 필요하다.
                if (window.DebugSeed == seedBefore) FocusNote("sent key presses did not change the seed here, so typing a value could not be checked · seed " + window.DebugSeed);
                else FocusLine(window.DebugSeed == 42 && window.DebugFocusDrops == drops, "guard on: typing 42 and Enter into the seed field sets the seed to 42 · seed " + window.DebugSeed);

                // 4. 구성이 그대로면 적는 동안 입력을 놓지 않는다
                Click(at, 0);
                drops = window.DebugFocusDrops;
                Key('5');
                Key('6');
                FocusLine(window.DebugKeyboard != 0 && window.DebugFocusDrops == drops, "guard on: typing itself does not drop the input");

                // 5. 적은 직후(키를 누르고 바로)에 구성이 바뀌어도 입력을 놓는다
                window.DebugExtraControls = 3;
                Key('7');
                FocusLine(window.DebugKeyboard == 0 && window.DebugFocusDrops == drops + 1, "guard on: a layout change right after a key press also drops the input · keyboard " + window.DebugKeyboard);
                KeyCodeDown(KeyCode.Escape);
            }
            catch (System.Exception e)
            {
                FocusLine(false, "the focus check stopped: " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                window.DebugExtraControls = 0;
                window.DebugGuardOff = false;
                var so = new SerializedObject(window);
                so.FindProperty("importSeed").intValue = seedBefore;
                so.ApplyModifiedPropertiesWithoutUndo();
                window.Repaint();
            }
        }

        static void Cleanup()
        {
            hatchSocket = null;
            dropRoom = null;
            dropEntry = null;
            string folder = DungeonGenProject.DungeonsFolder + "/" + TempCode;
            if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            string folder3D = DungeonGenProject.DungeonsFolder + "/" + TempCode3D;
            if (AssetDatabase.IsValidFolder(folder3D)) AssetDatabase.DeleteAsset(folder3D);
            dungeon3D = null;
            upZone = null;
            // 겸용 소켓의 예시는 공통 폴더에 만들었다. 쓰던 조각(위의 던전)이 지워진 뒤에 파일을 지운다
            foreach (string file in new[] { "Socket_" + DualSocketCode + ".prefab", "Socket_" + DualSocketCode + "_Mat.mat", "Blocker_" + DualSocketCode + ".prefab", DualSocketCode + ".asset" })
            {
                string path = DungeonGenProject.SocketsFolder + "/" + file;
                if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
            }
            dualSocket = null;
            if (sampleCreated)
            {
                // 찍으려고 만든 예시 던전은 지운다. 전부터 있던 예시 던전은 건드리지 않는다
                string sample = DungeonGenProject.LocalRoot + "/Dungeons/" + DungeonGenSample.Code;
                if (AssetDatabase.IsValidFolder(sample)) AssetDatabase.DeleteAsset(sample);
                sampleCreated = false;
            }
            AssetDatabase.SaveAssets();
        }
    }
}
