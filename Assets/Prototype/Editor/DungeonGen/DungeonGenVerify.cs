using System.Collections.Generic;
using System.IO;
using System.Text;
using DungeonProto.DungeonGen.Layout;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>
    /// 관리 툴의 자체 점검. 임시 던전을 만들어 조각 생성, 검사, 기존 프리팹 등록, 소켓 변경, 던전 생성과 씬에 놓기가 제대로 되는지 보고 임시로 만든 것을 지운다.
    /// 메뉴 Tools > Dungeon Prototype > Map Generator Self Check, 또는 창 없는 에디터에서
    /// <c>-executeMethod DungeonProto.DungeonGen.EditorTools.DungeonGenVerify.RunFromCommandLine</c>.
    /// 결과는 Console 과 Logs/DungeonGen/report.txt 에 남는다.
    /// </summary>
    public static class DungeonGenVerify
    {
        const string TempCode = "VerifyTemp";
        const string TempSocketCode = "VerifySock";

        static StringBuilder report;
        static int failures;
        // 창 없는 에디터에서 시험 씬을 새로 열면(NewSceneMode.Single) Unity 가 쓰지 않는 에셋을 내린다.
        // 지역 변수만 가리키는 에셋도 내려가므로(그 뒤로는 null 로 보인다), 점검이 끝날 때까지 쓰는 에셋을 여기에 잡아 둔다.
        static readonly List<Object> held = new List<Object>();

        public static void RunFromCommandLine()
        {
            bool ok = false;
            try { ok = Run(); }
            catch (System.Exception e) { Debug.LogException(e); }
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        [MenuItem("Tools/Dungeon Prototype/Map Generator Self Check")]
        static void RunFromMenu() => Run();

        public static bool Run()
        {
            report = new StringBuilder();
            failures = 0;
            string tempAssets = null;
            try
            {
                DungeonGenSettings s = DungeonGenProject.EnsureSettings();
                tempAssets = DungeonGenProject.Root + "/_VerifyTemp";
                Cleanup(tempAssets);

                CheckSockets(s);
                SocketType door = FindSocket("Door"), wide = FindSocket("WidePassage"), entrance = FindSocket("ZoneEntrance");
                if (door == null || wide == null || entrance == null)
                {
                    Fail("기본 소켓 셋(Door, WidePassage, ZoneEntrance)을 찾지 못했다");
                    return Finish();
                }

                DungeonDefinition dungeon = DungeonGenProject.CreateDungeon("검사용 던전", TempCode);
                ZoneDefinition baseZone = DungeonGenProject.CreateZone(dungeon, "검사 기본", "VBase", ZoneType.Base, Color.gray);
                ZoneDefinition theme = DungeonGenProject.CreateZone(dungeon, "검사 테마", "VTheme", ZoneType.Theme, Color.cyan);
                ZoneDefinition special = DungeonGenProject.CreateZone(dungeon, "검사 특수", "VSpecial", ZoneType.Special, Color.yellow);
                held.AddRange(new Object[] { s, door, wide, entrance, dungeon, baseZone, theme, special });
                Check(dungeon.zones.Count == 3, "던전의 구역 목록이 폴더와 맞는다 (3개)");
                Check(DungeonGenProject.TilesFolder(theme).EndsWith("/Dungeons/" + TempCode + "/Zones/VTheme/Tiles"), "구역의 조각 폴더가 자동으로 정해진다");

                // 모든 겉 크기
                foreach (Vector2Int f in s.footprints)
                {
                    DungeonTile room = Make(baseZone, TileKind.Room, f, door, entrance, false);
                    ExpectClean(room, $"방 {f.x}x{f.y}");
                    if (room != null) Check(room.Sockets.Length == 2 * (f.x + f.y), $"방 {f.x}x{f.y}: 모든 칸 변에 소켓 ({room.Sockets.Length}개)");
                    if (f.x != f.y) ExpectClean(Make(baseZone, TileKind.Room, new Vector2Int(f.y, f.x), door, entrance, false), $"방 {f.y}x{f.x}");
                }

                // 모든 종류
                DungeonTile start = Make(baseZone, TileKind.Start, new Vector2Int(2, 2), door, entrance, false);
                ExpectClean(start, "시작 2x2");
                ExpectClean(Make(baseZone, TileKind.Corridor, new Vector2Int(1, 2), door, entrance, false), "통로 1x2");
                DungeonTile deadEnd = Make(baseZone, TileKind.DeadEnd, new Vector2Int(1, 1), door, entrance, false);
                ExpectClean(deadEnd, "막다른 방 1x1");
                ExpectClean(Make(baseZone, TileKind.ZoneEntrance, new Vector2Int(2, 2), door, entrance, false), "구역 입구 2x2 (기본 구역)");
                ExpectClean(Make(theme, TileKind.ZoneEntrance, new Vector2Int(2, 3), wide, entrance, false), "구역 입구 2x3 (테마 구역)");
                ExpectClean(Make(special, TileKind.Special, new Vector2Int(3, 5), door, entrance, true), "특수 3x5 (규격에 없는 크기)");
                ExpectClean(Make(baseZone, TileKind.LevelChange, new Vector2Int(2, 2), door, entrance, true), "층 이동 2x2");
                ExpectClean(Make(baseZone, TileKind.Room, new Vector2Int(2, 2), wide, entrance, true), "방 2x2 (넓은 통로)");
                if (start != null) Check(start.name == "VBase_Start_2x2_01", "파일 이름이 자동으로 정해진다 (" + start.name + ")");

                ExpectNoProblems(TileValidator.ValidateZone(dungeon, baseZone), "기본 구역 검사");
                ExpectNoProblems(TileValidator.ValidateZone(dungeon, theme), "테마 구역 검사");
                ExpectNoProblems(TileValidator.ValidateZone(dungeon, special), "특수 구역 검사");
                ExpectNoProblems(TileValidator.ValidateDungeon(dungeon), "던전 검사");

                // 씬에 놓은 조각도 에셋과 같은 결과가 나와야 한다 (소켓이 조각 프리팹을 거쳐 소켓 프리팹으로 이어진다)
                if (start != null)
                {
                    UnityEngine.SceneManagement.Scene scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
                    try
                    {
                        var placed = (GameObject)PrefabUtility.InstantiatePrefab(start.gameObject, scene);
                        ExpectNoProblems(TileValidator.Validate(placed.GetComponent<DungeonTile>()), "씬에 놓은 조각도 검사를 통과한다");
                    }
                    finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
                }

                GeneratorTests(s, dungeon, baseZone, theme, special, door, wide, entrance, tempAssets);

                if (deadEnd != null) NegativeTests(deadEnd);
                RegisterTests(s, tempAssets, theme, baseZone, door);
                SocketChangeTest(baseZone);
            }
            catch (System.Exception e)
            {
                Fail("예외: " + e);
            }
            finally
            {
                held.Clear();
                if (tempAssets != null) Cleanup(tempAssets);
            }
            return Finish();
        }

        static SocketType FindSocket(string code)
        {
            return AssetDatabase.LoadAssetAtPath<SocketType>(DungeonGenProject.SocketsFolder + "/" + code + ".asset");
        }

        static DungeonTile Make(ZoneDefinition zone, TileKind kind, Vector2Int footprint, SocketType connect, SocketType entrance, bool ceiling)
        {
            DungeonTile tile = TileFactory.Create(new TileCreateOptions
            {
                zone = zone, kind = kind, footprint = footprint, ceiling = ceiling,
                sockets = TileFactory.DefaultSlots(kind, footprint, connect, entrance),
            });
            if (tile == null) Fail($"조각을 만들지 못했다: {kind} {footprint.x}x{footprint.y}");
            return tile;
        }

        // ───────── 던전 생성과 씬에 놓기 ─────────

        static void GeneratorTests(DungeonGenSettings s, DungeonDefinition dungeon, ZoneDefinition baseZone, ZoneDefinition theme, ZoneDefinition special,
            SocketType door, SocketType wide, SocketType entrance, string tempAssets)
        {
            // 생성에 더 필요한 조각: 이음 통로로 쓸 1x1 통로, 기본 구역의 작은 구역 입구, 테마 구역 안쪽 조각
            Make(baseZone, TileKind.Corridor, new Vector2Int(1, 1), door, entrance, false);
            Make(baseZone, TileKind.ZoneEntrance, new Vector2Int(1, 1), door, entrance, false);
            Make(theme, TileKind.Room, new Vector2Int(2, 2), wide, entrance, false);
            Make(theme, TileKind.Corridor, new Vector2Int(1, 1), wide, entrance, false);
            Make(theme, TileKind.DeadEnd, new Vector2Int(1, 1), wide, entrance, false);
            theme.tileCountMin = 4;
            theme.tileCountMax = 6;
            special.edgeOnly = true; // 주 경로 하나의 목표가 된다
            EditorUtility.SetDirty(theme);
            EditorUtility.SetDirty(special);

            DungeonLayoutSource source = DungeonLayoutSource.Build(dungeon, s);
            Check(source.notes.Count == 0, "조각의 소켓을 전부 규격대로 읽는다" + (source.notes.Count > 0 ? " (" + source.notes[0] + ")" : ""));
            int read = 0, onPrefabs = 0;
            foreach (ZoneSpec zone in source.spec.zones)
                foreach (TileSpec tile in zone.tiles) read += tile.sockets.Count;
            foreach (DungeonTile prefab in source.tilePrefabs) onPrefabs += prefab.Sockets.Length;
            Check(read == onPrefabs && read > 0, $"읽은 소켓 수가 프리팹의 소켓 수와 같다 ({read}개)");

            int ok = 0, goals = 0, themes = 0;
            string firstProblem = "";
            LayoutResult first = null;
            for (int seed = 1; seed <= 20; seed++)
            {
                LayoutResult r = LayoutGenerator.Generate(source.spec, seed);
                if (seed == 1) first = r;
                if (r.Ok) ok++;
                else if (firstProblem.Length == 0) firstProblem = $" (시드 {seed}: {(r.problems.Count > 0 ? r.problems[0] : "조각 없음")})";
                bool goal = false, themed = false;
                foreach (PlacedTile t in r.tiles)
                {
                    if (t.role == TileRole.Goal) goal = true;
                    if (t.role == TileRole.ZoneEntrance) themed = true;
                }
                if (goal) goals++;
                if (themed) themes++;
            }
            Check(ok == 20, $"시드 20개가 모두 규칙을 지킨 배치가 된다 ({ok}개)" + firstProblem);
            Check(goals == 20, $"가장자리 전용 특수 구역이 주 경로의 목표로 놓인다 ({goals}/20)");
            Check(themes == 20, $"테마 구역이 기본 구역의 구역 입구에 붙는다 ({themes}/20)");
            LayoutResult again = LayoutGenerator.Generate(DungeonLayoutSource.Build(dungeon, s).spec, 1);
            Check(first != null && Fingerprint(first) == Fingerprint(again), "같은 시드는 같은 배치가 된다");

            SceneTests(dungeon, tempAssets);
        }

        static string Fingerprint(LayoutResult r)
        {
            var sb = new StringBuilder();
            foreach (PlacedTile t in r.tiles)
                sb.Append(t.spec.id).Append(',').Append(t.cellX).Append(',').Append(t.cellZ).Append(',').Append(t.rotation).Append(',').Append(t.level).Append(';');
            foreach (LayoutConnection c in r.connections)
                sb.Append(c.tileA).Append('-').Append(c.socketA).Append('-').Append(c.tileB).Append('-').Append(c.socketB).Append(';');
            return sb.ToString();
        }

        static TileSocket SocketOf(GeneratedDungeon root, LayoutResult result, int tile, int socket)
        {
            var instance = root.transform.GetChild(tile).GetComponent<DungeonTile>();
            return instance.Sockets[result.tiles[tile].spec.sockets[socket].sourceIndex];
        }

        static bool HasChild(Transform parent, string prefix)
        {
            foreach (Transform child in parent)
                if (child.name.StartsWith(prefix)) return true;
            return false;
        }

        /// <summary>실제 씬에 놓아 본다: 조각의 자리와 회전, 막음, 그리고 씬 파일에 저장되지 않는지.</summary>
        static void SceneTests(DungeonDefinition dungeon, string tempAssets)
        {
            Scene previous = SceneManager.GetActiveScene();
            bool additive = !Application.isBatchMode;
            if (additive && string.IsNullOrEmpty(previous.path))
            {
                report.AppendLine("  건너뜀  씬에 놓기 (지금 열린 씬이 저장되지 않은 새 씬이라 옆에 시험 씬을 열 수 없다. 씬을 저장한 뒤 다시 돌린다)");
                return;
            }
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, additive ? NewSceneMode.Additive : NewSceneMode.Single);
            try
            {
                DungeonGenProject.EnsureFolder(tempAssets);
                string scenePath = tempAssets + "/VerifyScene.unity";
                EditorSceneManager.SaveScene(scene, scenePath);

                GeneratedDungeon root = DungeonSceneImport.BuildInto(scene, dungeon, 1, true, out LayoutResult result, out string error);
                Check(root != null, "씬에 던전을 만든다" + (root == null ? " (" + error + ")" : ""));
                if (root == null) return;
                Check(root.gameObject.scene == scene && root.transform.childCount == result.tiles.Count, $"배치의 조각이 전부 고른 씬에 놓인다 ({result.tiles.Count}개)");

                int apart = 0;
                foreach (LayoutConnection c in result.connections)
                {
                    Transform a = SocketOf(root, result, c.tileA, c.socketA).transform, b = SocketOf(root, result, c.tileB, c.socketB).transform;
                    if (Vector3.Distance(a.position, b.position) > 0.01f || Vector3.Dot(a.forward, b.forward) > -0.99f) apart++;
                }
                Check(apart == 0, $"이어진 소켓 {result.connections.Count}쌍이 실제로 같은 자리에서 마주 본다" + (apart > 0 ? $" (어긋난 것 {apart}쌍)" : ""));

                int open = 0, blocked = 0, wronglyBlocked = 0, visible = 0;
                foreach (PlacedTile t in result.tiles)
                {
                    for (int k = 0; k < t.spec.sockets.Count; k++)
                    {
                        Transform socket = SocketOf(root, result, t.index, k).transform;
                        bool hasBlocker = HasChild(socket, "Blocker ");
                        if (t.linkTile[k] < 0) { open++; if (hasBlocker) blocked++; }
                        else if (hasBlocker) wronglyBlocked++;
                        Transform visual = socket.Find(TileSocket.VisualName);
                        if (visual != null && visual.gameObject.activeSelf) visible++;
                    }
                }
                Check(open == blocked && wronglyBlocked == 0, $"이어지지 않은 소켓 {open}곳에만 막음이 놓인다");
                Check(visible == 0, "소켓의 반투명 상자는 만든 맵에서 보이지 않는다");
                Check(!scene.isDirty, "던전을 만들어도 씬이 고친 것으로 표시되지 않는다");

                // 다른 것을 고쳐 씬을 저장해도 만든 던전은 씬 파일에 들어가지 않아야 한다
                SceneManager.SetActiveScene(scene);
                new GameObject("VerifyKeep");
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                string text = File.ReadAllText(scenePath);
                Check(text.Contains("VerifyKeep") && !text.Contains("VBase_") && !text.Contains("VTheme_"), "씬을 저장해도 만든 던전은 씬 파일에 들어가지 않는다");
                Check(DungeonSceneImport.FindRoot(scene) != null, "씬을 저장한 뒤에도 만든 던전은 씬에 그대로 보인다");

                DungeonSceneImport.DestroyRoots(scene);
                Check(DungeonSceneImport.FindRoot(scene) == null, "지우면 씬에서 사라진다");
            }
            finally
            {
                if (additive)
                {
                    if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                    EditorSceneManager.CloseScene(scene, true);
                }
                else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        static void CheckSockets(DungeonGenSettings s)
        {
            List<SocketType> sockets = DungeonGenProject.Sockets();
            Check(sockets.Count >= 3, $"소켓이 셋 이상 있다 ({sockets.Count}개)");
            foreach (SocketType socket in sockets)
            {
                Check(socket.socketPrefab != null && socket.socketPrefab.GetComponent<TileSocket>() != null, $"소켓 \"{socket.Label}\": 소켓 프리팹이 있다");
                Check(socket.blockerPrefab != null, $"소켓 \"{socket.Label}\": 이어지지 않을 때 놓을 프리팹이 있다");
                ExpectNoProblems(TileValidator.ValidateSocket(socket), $"소켓 \"{socket.Label}\" 검사");
            }
        }

        /// <summary>일부러 규칙을 어긴 뒤 검사가 잡아내는지 본다. 저장하지 않는다.</summary>
        static void NegativeTests(DungeonTile asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var tile = contents.GetComponent<DungeonTile>();
                TileSocket socket = tile.Sockets[0];
                Vector3 pos = socket.transform.localPosition;
                Quaternion rot = socket.transform.localRotation;

                socket.transform.localPosition = pos + new Vector3(1f, 0f, 0f);
                ExpectError(tile, "가운데", "소켓을 옆으로 1 m 옮기면 오류");
                socket.transform.localPosition = pos + new Vector3(0f, 1f, 0f);
                ExpectError(tile, "배수", "소켓을 위로 1 m 올리면 오류");
                socket.transform.localPosition = pos + new Vector3(0f, 0f, 1f);
                ExpectError(tile, "테두리", "소켓을 안쪽으로 1 m 옮기면 오류");
                socket.transform.localPosition = pos;
                socket.transform.localRotation = rot * Quaternion.Euler(0f, 30f, 0f);
                ExpectError(tile, "똑바로", "소켓을 30도 돌리면 오류");

                // 어긋난 소켓을 "소켓 자리 맞추기"로 되돌린다
                socket.transform.localPosition = pos + new Vector3(0.7f, 0.4f, 0.3f);
                int moved = TileFactory.SnapSockets(tile);
                Check(moved == 1 && (socket.transform.localPosition - pos).magnitude < 0.001f && Quaternion.Angle(socket.transform.localRotation, rot) < 0.01f,
                    "소켓 자리 맞추기가 어긋난 소켓을 제자리로 옮긴다");

                Transform floor = contents.transform.Find(TileFactory.GeometryName + "/Floor");
                Vector3 scale = floor.localScale;
                floor.localScale = scale * 1.5f;
                ExpectError(tile, "겉 크기 밖", "바닥이 겉 크기를 넘으면 오류");
                floor.localScale = scale;

                var extra = (GameObject)PrefabUtility.InstantiatePrefab(socket.type.socketPrefab, socket.transform.parent);
                extra.transform.localPosition = new Vector3(tile.SizeMeters.x * 0.5f, 0f, tile.SizeMeters.y);
                extra.transform.localRotation = Quaternion.identity;
                ExpectError(tile, "하나여야", "막다른 방에 소켓이 둘이면 오류");
                Object.DestroyImmediate(extra);

                tile.kind = TileKind.Start;
                ExpectError(tile, "플레이어 시작", "시작 조각에 플레이어 시작 표식이 없으면 오류");
                tile.kind = TileKind.DeadEnd;
                tile.footprint = new Vector2Int(1, 3);
                ExpectError(tile, "규격에 없다", "규격에 없는 겉 크기면 오류");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        static void RegisterTests(DungeonGenSettings s, string tempAssets, ZoneDefinition theme, ZoneDefinition baseZone, SocketType door)
        {
            // 원점이 가운데가 아닌, 10 x 3 x 12 m 짜리 기존 프리팹
            DungeonGenProject.EnsureFolder(tempAssets);
            var sourceRoot = new GameObject("VerifySource");
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.SetParent(sourceRoot.transform, false);
            cube.transform.localPosition = new Vector3(3f, 1.5f, -2f);
            cube.transform.localScale = new Vector3(10f, 3f, 12f);
            GameObject source = PrefabUtility.SaveAsPrefabAsset(sourceRoot, tempAssets + "/VerifySource.prefab");
            Object.DestroyImmediate(sourceRoot);

            Vector2Int suggested = TileFactory.SuggestFootprint(source, s.cellSize);
            Check(suggested == new Vector2Int(2, 2), $"기존 프리팹의 크기에서 겉 크기를 고른다 ({suggested.x}x{suggested.y})");

            DungeonTile registered = TileFactory.RegisterExisting(new TileRegisterOptions
            {
                source = source, zone = theme, kind = TileKind.Room, footprint = suggested, align = RegisterAlign.Center,
                sockets = new List<SocketSlot> { new SocketSlot(TileEdge.South, 0, 0, door), new SocketSlot(TileEdge.North, 1, 0, door) },
            });
            Check(registered != null, "기존 프리팹을 조각으로 등록한다");
            if (registered != null)
            {
                ExpectNoErrors(TileValidator.Validate(registered), "등록한 조각 검사 (오류 없음)");
                Check(theme.FindEntry(registered) != null, "등록한 조각이 구역의 목록에 올라간다");
                Transform inner = registered.transform.Find(TileFactory.GeometryName + "/VerifySource");
                Check(inner != null && PrefabUtility.GetCorrespondingObjectFromSource(inner.gameObject) == source, "원본 프리팹이 그대로 안에 들어 있다 (원본을 고치면 조각도 바뀐다)");
                Check(AssetDatabase.LoadAssetAtPath<GameObject>(tempAssets + "/VerifySource.prefab") == source, "원본 프리팹은 옮겨지지 않았다");
                if (TileValidator.TryContentBounds(registered.transform, out Bounds b))
                    Check(Mathf.Abs(b.center.x - 8f) < 0.01f && Mathf.Abs(b.center.z - 8f) < 0.01f, "원본이 겉 크기의 가운데에 놓인다");
            }

            // 이미 조각인 것은 목록에만 올린다
            if (baseZone.tiles.Count > 0 && baseZone.tiles[0].tile != null)
            {
                DungeonTile existing = baseZone.tiles[0].tile;
                string before = AssetDatabase.GetAssetPath(existing);
                DungeonTile again = TileFactory.RegisterExisting(new TileRegisterOptions { source = existing.gameObject, zone = theme });
                Check(again != null && AssetDatabase.GetAssetPath(again) == before && theme.FindEntry(again) != null && again.zone == theme,
                    "이미 조각인 프리팹은 옮기지 않고 구역의 목록에만 올린다");
            }
        }

        static void SocketChangeTest(ZoneDefinition zone)
        {
            SocketType temp = DungeonGenProject.CreateSocket("검사 소켓", TempSocketCode, SocketKind.Connect, 2f, 2.6f, new Color(1f, 0f, 1f, 0.4f));
            DungeonTile tile = Make(zone, TileKind.Room, new Vector2Int(1, 1), temp, null, false);
            if (tile == null) return;
            ExpectClean(tile, "새 소켓으로 만든 방 1x1");
            Check(DungeonGenProject.TilesUsing(temp).Count == 1, "소켓을 쓰는 조각 수를 센다");
            Check(!DungeonGenProject.DeleteSocket(temp), "쓰는 조각이 있는 소켓은 지우지 않는다");

            temp.width = 3f;
            EditorUtility.SetDirty(temp);
            Check(!TileValidator.SocketAssetsUpToDate(temp), "소켓 설정을 바꾸면 \"적용하지 않음\"으로 잡힌다");
            DungeonGenProject.RebuildSocketAssets(temp);
            AssetDatabase.SaveAssets();
            Check(TileValidator.SocketAssetsUpToDate(temp), "\"바꾼 내용 적용\" 뒤에는 맞는 것으로 나온다");

            var reloaded = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(tile)).GetComponent<DungeonTile>();
            bool all = reloaded.Sockets.Length == 4;
            foreach (TileSocket socket in reloaded.Sockets)
            {
                Transform visual = socket.transform.Find(TileSocket.VisualName);
                if (visual == null || Mathf.Abs(visual.localScale.x - 3f) > 0.001f) all = false;
            }
            Check(all, "소켓의 너비를 바꾸면 조각에 놓인 소켓도 함께 바뀐다 (2 m 에서 3 m)");
        }

        // ───────── 기록 ─────────

        static void ExpectClean(DungeonTile tile, string what)
        {
            if (tile == null) return;
            ExpectNoProblems(TileValidator.Validate(tile), what + ": 만든 그대로 검사를 통과한다");
        }

        static void ExpectNoProblems(List<TileIssue> issues, string what)
        {
            var bad = issues.FindAll(i => i.level != IssueLevel.Info);
            Check(bad.Count == 0, what);
            foreach (TileIssue i in bad) report.AppendLine("        " + i.level + ": " + i.message);
        }

        static void ExpectNoErrors(List<TileIssue> issues, string what)
        {
            var bad = issues.FindAll(i => i.level == IssueLevel.Error);
            Check(bad.Count == 0, what);
            foreach (TileIssue i in issues) report.AppendLine("        " + i.level + ": " + i.message);
        }

        static void ExpectError(DungeonTile tile, string keyword, string what)
        {
            bool found = TileValidator.Validate(tile).Exists(i => i.level == IssueLevel.Error && i.message.Contains(keyword));
            Check(found, what);
        }

        static void Check(bool ok, string what)
        {
            report.AppendLine((ok ? "  OK    " : "  FAIL  ") + what);
            if (!ok) failures++;
        }

        static void Fail(string what) => Check(false, what);

        static void Cleanup(string tempAssets)
        {
            string dungeonFolder = DungeonGenProject.DungeonsFolder + "/" + TempCode;
            if (AssetDatabase.IsValidFolder(dungeonFolder)) AssetDatabase.DeleteAsset(dungeonFolder);
            if (AssetDatabase.IsValidFolder(tempAssets)) AssetDatabase.DeleteAsset(tempAssets);
            foreach (string file in new[] { "Socket_" + TempSocketCode + ".prefab", "Socket_" + TempSocketCode + "_Mat.mat", "Blocker_" + TempSocketCode + ".prefab", TempSocketCode + ".asset" })
            {
                string path = DungeonGenProject.SocketsFolder + "/" + file;
                if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
            }
            AssetDatabase.SaveAssets();
        }

        static bool Finish()
        {
            string head = failures == 0 ? "던전 생성기 관리 툴 자체 점검: 전부 통과" : $"던전 생성기 관리 툴 자체 점검: 실패 {failures}건";
            string text = head + "\n" + report;
            Directory.CreateDirectory("Logs/DungeonGen");
            File.WriteAllText("Logs/DungeonGen/report.txt", text, Encoding.UTF8);
            if (failures == 0) Debug.Log(text); else Debug.LogError(text);
            return failures == 0;
        }
    }

    /// <summary>
    /// 첫 던전(복합 쇼핑몰)의 던전과 구역 설정 파일을 만든다. 한 번만 쓴다. 이미 있는 것은 건드리지 않는다.
    /// 구역의 유형과 출입구 수는 처음 넣어 두는 값이고 관리 창에서 고친다.
    /// </summary>
    public static class DungeonGenBootstrap
    {
        public static void CreateMallDataFromCommandLine()
        {
            bool ok = false;
            try { CreateMallData(); ok = true; }
            catch (System.Exception e) { Debug.LogException(e); }
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        public static void CreateMallData()
        {
            DungeonGenProject.EnsureSettings();
            DungeonDefinition mall = DungeonGenProject.CreateDungeon("복합 쇼핑몰", "Mall");
            Zone(mall, "창고·화물 구역", "Warehouse", ZoneType.Base, new Color(0.55f, 0.6f, 0.66f), 1, 1);
            Zone(mall, "마트 구역", "Mart", ZoneType.Theme, new Color(0.95f, 0.6f, 0.25f), 2, 2);
            Zone(mall, "옷장 전시장", "Closet", ZoneType.Theme, new Color(0.62f, 0.45f, 0.85f), 1, 1);
            Zone(mall, "조립 시설", "Assembly", ZoneType.Theme, new Color(0.3f, 0.7f, 0.75f), 1, 1);
            Zone(mall, "가구 존", "Furniture", ZoneType.Theme, new Color(0.5f, 0.75f, 0.4f), 1, 1);
            Zone(mall, "말 없는 협동 구역", "Silent", ZoneType.Theme, new Color(0.85f, 0.4f, 0.5f), 1, 1);
            Zone(mall, "카페테리아", "Cafeteria", ZoneType.Special, new Color(0.95f, 0.8f, 0.3f), 1, 1);
            AssetDatabase.SaveAssets();
            Debug.Log("복합 쇼핑몰 던전과 구역 " + mall.zones.Count + "개를 준비했다: " + DungeonGenProject.DungeonFolder(mall));
        }

        static void Zone(DungeonDefinition dungeon, string displayName, string code, ZoneType type, Color color, int minEntrances, int maxEntrances)
        {
            string path = DungeonGenProject.DungeonFolder(dungeon) + "/Zones/" + code + "/" + code + ".asset";
            if (AssetDatabase.LoadAssetAtPath<ZoneDefinition>(path) != null) return;
            ZoneDefinition zone = DungeonGenProject.CreateZone(dungeon, displayName, code, type, color);
            zone.minEntrances = minEntrances;
            zone.maxEntrances = maxEntrances;
            EditorUtility.SetDirty(zone);
        }
    }
}
