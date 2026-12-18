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
    /// 자체 점검용: 조각이 받은 연결 정보와 시드를 적어 둔다 (<see cref="ITileLinked"/>, <see cref="ITileSeeded"/>).
    /// 에셋에 저장하지 않고, 점검하는 동안 씬에 잠깐 있는 조각에만 붙인다.
    /// </summary>
    class DungeonGenLinkProbe : MonoBehaviour, ITileLinked, ITileSeeded
    {
        [System.NonSerialized] public List<TileSocket> got;
        [System.NonSerialized] public int linkCalls, seedCalls;
        [System.NonSerialized] public bool linksBeforeSeed, blockersAtSeed;
        [System.NonSerialized] public Vector3 positionAtLinks;
        [System.NonSerialized] public Quaternion rotationAtLinks;

        public void ApplyLinks(IReadOnlyList<TileSocket> linkedSockets)
        {
            linkCalls++;
            got = new List<TileSocket>(linkedSockets);
            positionAtLinks = transform.position;
            rotationAtLinks = transform.rotation;
        }

        public void ApplySeed(int seed)
        {
            seedCalls++;
            linksBeforeSeed = linkCalls == 1;
            foreach (TileSocket socket in GetComponent<DungeonTile>().Sockets)
                foreach (Transform child in socket.transform)
                    if (child.name.StartsWith("Blocker ")) blockersAtSeed = true;
        }
    }

    /// <summary>
    /// 관리 툴의 자체 점검. 임시 던전을 만들어 조각 생성, 검사, 기존 프리팹 등록, 소켓 변경, 소켓 옮기기와 벽 다시 만들기, 조각 삭제, 던전 삭제,
    /// 던전 생성과 씬에 놓기가 제대로 되는지 보고 임시로 만든 것을 지운다. 삭제를 시험하느라 임시 조각 하나와 임시 던전 폴더 하나가 휴지통에 남는다.
    /// 메뉴 Tools > Dungeon Prototype > Map Generator Self Check, 또는 창 없는 에디터에서
    /// <c>-executeMethod DungeonProto.DungeonGen.EditorTools.DungeonGenVerify.RunFromCommandLine</c>.
    /// 결과는 Console 과 Logs/DungeonGen/report.txt 에 남는다.
    /// </summary>
    public static class DungeonGenVerify
    {
        const string TempCode = "VerifyTemp";
        const string OffCenterCode = "VerifyTempOff";
        const string DeleteCode = "VerifyTempDel";
        /// <summary>받아 온 조각 점검이 만드는 던전.</summary>
        const string PullCode = "VerifyTempPull";
        const string TempSocketCode = "VerifySock";
        /// <summary>소켓 그룹 점검이 만드는 소켓. 점검 도중에 공통 폴더로 옮겨졌다가 돌아온다.</summary>
        const string GroupSocketCode = "VerifyGroup";
        /// <summary>겸용 소켓 점검이 만드는 공통 소켓.</summary>
        const string DualSocketCode = "VerifyDual";
        /// <summary>2단계(3D, 등장 풀, 속성) 점검이 만드는 던전과 겸용 소켓.</summary>
        const string Stage2Code = "VerifyTempS2";
        const string Stage2DualCode = "VerifyDual2";
        /// <summary>중개 방 점검이 만드는 던전.</summary>
        const string AnteCode = "VerifyTempAnte";
        /// <summary>바닥·천장 소켓 점검이 만드는 던전과 공통 바닥·천장 소켓.</summary>
        const string VertCode = "VerifyTempVert";
        const string HatchSocketCode = "VerifyHatch";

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

                // 배치 계산만 따로: 코드로 만든 시험 던전을 여러 시드로 돌린다 (에셋을 쓰지 않는다)
                var layoutWatch = System.Diagnostics.Stopwatch.StartNew();
                LayoutScenarios.Run((ok, what) => Check(ok, "배치 계산: " + what), text => report.AppendLine("        " + text.Trim()));
                report.AppendLine($"        배치 계산 점검에 걸린 시간 {layoutWatch.Elapsed.TotalSeconds:0.0}초");

                GeneratorTests(s, dungeon, baseZone, theme, special, door, wide, entrance, tempAssets);
                SurveyTests(s, dungeon);
                DescriptionTests(s, baseZone, door, entrance);
                FormatTests(s, baseZone, door, entrance);

                if (deadEnd != null) NegativeTests(deadEnd);
                RegisterTests(s, tempAssets, theme, baseZone, door);
                SocketChangeTest(baseZone);
                EditTests(s, baseZone, theme, door, entrance);
                OffCenterTests(s, door, entrance, tempAssets);
                SocketGroupTests(dungeon, baseZone, theme, door, entrance);
                DungeonDeleteTests(dungeon, theme, door, entrance, tempAssets);
                PulledTileTests(door, entrance);
                Stage2Tests(s, door, wide, entrance, tempAssets);
                AntechamberTests(s, door, wide, entrance, tempAssets);
                VerticalSocketTests(s, door, wide, tempAssets);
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

            SceneTests(dungeon, tempAssets, "", new[] { "VBase_", "VTheme_" });
            LinkTests(s, dungeon);
        }

        /// <summary>
        /// 연결 정보 전달: 조각마다 이웃과 이어진 소켓의 목록을 시드보다 먼저, 제자리에 놓인 뒤에 받는지 본다.
        /// 기록용 컴포넌트를 에셋에 저장하지 않으려고, 프리팹을 씬에 복사해 거기에 붙인 것을 조각 원본으로 쓴다.
        /// </summary>
        static void LinkTests(DungeonGenSettings s, DungeonDefinition dungeon)
        {
            DungeonLayoutSource source = DungeonLayoutSource.Build(dungeon, s);
            var holder = new GameObject("VerifyLinkTemplates") { hideFlags = HideFlags.HideAndDontSave };
            var roots = new List<GameObject>();
            try
            {
                for (int i = 0; i < source.tilePrefabs.Count; i++)
                {
                    GameObject copy = Object.Instantiate(source.tilePrefabs[i].gameObject, holder.transform);
                    copy.name = source.tilePrefabs[i].name;
                    copy.AddComponent<DungeonGenLinkProbe>();
                    source.tilePrefabs[i] = copy.GetComponent<DungeonTile>();
                }

                int tiles = 0, missing = 0, wrongOrder = 0, wrongList = 0, moved = 0, blockedGiven = 0, apart = 0;
                int links = 0, rotatedLinks = 0, frameless = 0, framelessGiven = 0, loops = 0;
                var seen = new Dictionary<int, HashSet<string>>(); // 조각 원본마다, 시드에 따라 받은 목록의 모양
                for (int seed = 1; seed <= 6; seed++)
                {
                    LayoutResult result = LayoutGenerator.Generate(source.spec, seed);
                    if (!result.Ok) continue;
                    GeneratedDungeon root = DungeonSceneBuilder.Build(dungeon, source, result, false);
                    root.gameObject.hideFlags = HideFlags.HideAndDontSave;
                    roots.Add(root.gameObject);

                    foreach (PlacedTile t in result.tiles)
                    {
                        tiles++;
                        Transform instance = root.transform.GetChild(t.index);
                        var probe = instance.GetComponent<DungeonGenLinkProbe>();
                        if (probe == null || probe.got == null) { missing++; continue; }
                        if (probe.linkCalls != 1 || probe.seedCalls != 1 || !probe.linksBeforeSeed || probe.blockersAtSeed) wrongOrder++;
                        if (Vector3.Distance(probe.positionAtLinks, instance.position) > 0.001f || Quaternion.Angle(probe.rotationAtLinks, instance.rotation) > 0.01f) moved++;

                        var expected = new List<TileSocket>();
                        var shape = new StringBuilder();
                        for (int k = 0; k < t.spec.sockets.Count; k++)
                        {
                            if (t.linkTile[k] < 0) continue;
                            TileSocket socket = SocketOf(root, result, t.index, k);
                            expected.Add(socket);
                            shape.Append(t.spec.sockets[k].sourceIndex).Append(',');
                            links++;
                            if (t.rotation != 0) rotatedLinks++;
                            if (!t.showsFrame[k])
                            {
                                frameless++;
                                if (probe.got.Contains(socket)) framelessGiven++;
                            }
                        }
                        bool same = expected.Count == probe.got.Count;
                        foreach (TileSocket socket in expected) same &= probe.got.Contains(socket);
                        if (!same) wrongList++;
                        foreach (TileSocket socket in probe.got)
                            if (HasChild(socket.transform, "Blocker ")) blockedGiven++;

                        if (!seen.TryGetValue(t.spec.id, out HashSet<string> shapes)) seen[t.spec.id] = shapes = new HashSet<string>();
                        shapes.Add(shape.ToString());
                    }

                    foreach (LayoutConnection c in result.connections)
                    {
                        if (c.loop) loops++;
                        TileSocket a = SocketOf(root, result, c.tileA, c.socketA), b = SocketOf(root, result, c.tileB, c.socketB);
                        var probeA = root.transform.GetChild(c.tileA).GetComponent<DungeonGenLinkProbe>();
                        var probeB = root.transform.GetChild(c.tileB).GetComponent<DungeonGenLinkProbe>();
                        bool given = probeA != null && probeA.got != null && probeA.got.Contains(a) && probeB != null && probeB.got != null && probeB.got.Contains(b);
                        if (!given || Vector3.Distance(a.transform.position, b.transform.position) > 0.01f || Vector3.Dot(a.transform.forward, b.transform.forward) > -0.99f) apart++;
                    }
                }

                int varied = 0;
                foreach (HashSet<string> shapes in seen.Values)
                    if (shapes.Count > 1) varied++;

                Check(tiles > 0 && missing == 0, $"연결 정보: 놓인 조각이 모두 이어진 소켓의 목록을 받는다 ({tiles}개" + (missing > 0 ? $", 못 받은 것 {missing}개)" : ")"));
                Check(wrongOrder == 0, "연결 정보: 목록을 한 번, 시드보다 먼저, 막음 벽이 놓이기 전에 받는다" + (wrongOrder > 0 ? $" (어긋난 조각 {wrongOrder}개)" : ""));
                Check(moved == 0, "연결 정보: 목록을 받을 때 조각은 이미 제자리에 놓이고 돌려져 있다" + (moved > 0 ? $" (어긋난 조각 {moved}개)" : ""));
                Check(wrongList == 0 && links > 0, $"연결 정보: 받은 목록이 배치의 연결과 같다 (이어진 소켓 {links}곳, 여러 곳이 이어진 조각 포함)" + (wrongList > 0 ? $" (다른 조각 {wrongList}개)" : ""));
                Check(blockedGiven == 0, "연결 정보: 막음 벽이 놓인 소켓은 목록에 없다" + (blockedGiven > 0 ? $" ({blockedGiven}곳)" : ""));
                Check(frameless > 0 && framelessGiven == frameless, $"연결 정보: 문틀이 이웃 쪽에만 생기는 연결도 목록에 있다 ({framelessGiven}/{frameless}곳)");
                Check(apart == 0 && rotatedLinks > 0, $"연결 정보: 조각을 돌려도 받은 소켓이 이웃의 소켓과 같은 자리에서 마주 본다 (돌려 놓인 조각의 연결 {rotatedLinks}곳, 고리 {loops}곳)" + (apart > 0 ? $" (어긋난 것 {apart}쌍)" : ""));
                Check(varied > 0, $"연결 정보: 같은 조각도 시드에 따라 받는 목록이 달라진다 (조각 {varied}종)");

                // 이어진 곳이 없으면 빈 목록을 받는다. ITileSeeded 만 구현한 것은 전과 같이 시드를 받는다
                var alone = source.tilePrefabs[0].GetComponent<DungeonGenLinkProbe>();
                source.tilePrefabs[0].ApplyLinks(new List<TileSocket>());
                source.tilePrefabs[0].ApplySeed(7);
                Check(alone.got != null && alone.got.Count == 0 && alone.seedCalls == 1, "연결 정보: 이어진 곳이 없으면 빈 목록을 받고, 시드는 전과 같이 받는다");
            }
            finally
            {
                foreach (GameObject root in roots) Object.DestroyImmediate(root);
                Object.DestroyImmediate(holder);
            }
        }

        // ───────── 2단계: 3D, 등장 풀, 속성 ─────────

        static TileSpec SpecOf(DungeonLayoutSource source, string tileName)
        {
            foreach (ZoneSpec zone in source.spec.zones)
                foreach (TileSpec tile in zone.tiles)
                    if (tile.name == tileName) return tile;
            return null;
        }

        static int CountTile(LayoutResult r, string tileName)
        {
            int n = 0;
            foreach (PlacedTile t in r.tiles)
                if (t.spec.name == tileName) n++;
            return n;
        }

        /// <summary>
        /// 2단계에서 더한 값이 에셋에서 배치 계산까지 가는지, 층이 다른 맵이 씬에서도 맞물리는지 본다.
        /// 규칙 자체는 <see cref="LayoutScenarios"/> 가 보고, 여기서는 관리 툴로 만든 조각과 설정 파일로 같은 결과가 나오는지 본다.
        /// 던전: 기본 구역(평면), 기본 구역보다 위에 놓이는 테마 구역, 등장 풀에 든 테마 구역 둘.
        /// </summary>
        // ───────── 중개 방 ─────────

        /// <summary>
        /// 중개 방: 기본 구역에 "구역 입구" 조각이 없는 던전을 만들어, 구역이 자기 중개 방으로 기본 구역에 붙는지 본다.
        /// 테마 구역의 중개 방은 구역 그룹의 출입 소켓으로 그 구역의 입구 조각과 이어진다.
        /// </summary>
        static void AntechamberTests(DungeonGenSettings s, SocketType door, SocketType wide, SocketType entrance, string tempAssets)
        {
            const string L = "중개 방: ";
            DungeonDefinition dungeon = DungeonGenProject.CreateDungeon("검사용 던전 (중개 방)", AnteCode);
            ZoneDefinition baseZone = DungeonGenProject.CreateZone(dungeon, "검사 중개 기본", "AnBase", ZoneType.Base, Color.gray);
            ZoneDefinition theme = DungeonGenProject.CreateZone(dungeon, "검사 중개 테마", "AnTheme", ZoneType.Theme, Color.cyan);
            ZoneDefinition special = DungeonGenProject.CreateZone(dungeon, "검사 중개 특수", "AnSpecial", ZoneType.Special, Color.yellow);
            if (dungeon == null || baseZone == null || theme == null || special == null)
            {
                Fail(L + "점검용 던전과 구역을 만들지 못했다");
                return;
            }
            SocketType threshold = DungeonGenProject.CreateSocket("검사 중개 출입", "AnThreshold", SocketKind.Entrance, 4f, 3.2f, new Color(1f, 0.6f, 0.2f, 0.4f), theme);
            Check(threshold != null && DungeonGenProject.SocketZone(threshold) == theme, L + "구역 그룹의 출입 소켓을 만든다");
            if (threshold == null) return;
            held.AddRange(new Object[] { dungeon, baseZone, theme, special, threshold });

            // 기본 구역: "구역 입구" 조각이 없다
            Make(baseZone, TileKind.Start, new Vector2Int(2, 2), door, entrance, false);
            Make(baseZone, TileKind.Room, new Vector2Int(1, 1), door, entrance, false);
            Make(baseZone, TileKind.Room, new Vector2Int(2, 2), door, entrance, false);
            Make(baseZone, TileKind.Corridor, new Vector2Int(1, 2), door, entrance, false);
            Make(baseZone, TileKind.Corridor, new Vector2Int(1, 1), door, entrance, false);
            Make(baseZone, TileKind.DeadEnd, new Vector2Int(1, 1), door, entrance, false);

            // 테마 구역: 중개 방(기본 구역 쪽은 공통 문 소켓, 구역 쪽은 구역 그룹의 출입 소켓)과 같은 출입 소켓을 가진 구역 입구
            DungeonTile room = Make(theme, TileKind.Antechamber, new Vector2Int(1, 1), door, threshold, false);
            ExpectClean(room, L + "중개 방 1x1 (테마 구역)");
            if (room == null) return;
            string roomName = room.name;
            Check(roomName == "AnTheme_Antechamber_1x1_01", L + "파일 이름이 자동으로 정해진다 (" + roomName + ")");
            DungeonTile entry = Make(theme, TileKind.ZoneEntrance, new Vector2Int(2, 3), wide, threshold, false);
            ExpectClean(entry, L + "구역 그룹의 출입 소켓을 쓴 구역 입구");
            Make(theme, TileKind.Room, new Vector2Int(2, 2), wide, entrance, false);
            Make(theme, TileKind.Corridor, new Vector2Int(1, 1), wide, entrance, false);
            Make(theme, TileKind.DeadEnd, new Vector2Int(1, 1), wide, entrance, false);
            theme.tileCountMin = 4;
            theme.tileCountMax = 6;
            // 특수 구역: 중개 방과 특수 조각이 공통 출입 소켓으로 이어진다
            ExpectClean(Make(special, TileKind.Antechamber, new Vector2Int(1, 1), door, entrance, false), L + "중개 방 1x1 (특수 구역)");
            Make(special, TileKind.Special, new Vector2Int(3, 5), door, entrance, true);
            special.edgeOnly = true;
            EditorUtility.SetDirty(theme);
            EditorUtility.SetDirty(special);
            AssetDatabase.SaveAssets();

            // 검사: 구역마다. 기본 구역은 "구역 입구" 조각이 없어도 경고하지 않는다 (다른 구역이 모두 중개 방을 가졌다)
            List<TileIssue> baseIssues = TileValidator.ValidateZone(dungeon, baseZone);
            Check(!baseIssues.Exists(i => i.message.Contains("구역 입구")), L + "다른 구역이 모두 중개 방을 가졌으면 기본 구역에 \"구역 입구\" 조각이 없어도 경고하지 않는다");
            ExpectNoProblems(TileValidator.ValidateZone(dungeon, theme), L + "테마 구역 검사");
            ExpectNoProblems(TileValidator.ValidateZone(dungeon, special), L + "특수 구역 검사 (특수 조각과 중개 방)");

            // 검사가 잡는 것: 한 칸이 아닌 중개 방, 기본 구역의 중개 방, 맞는 입구 조각이 없는 중개 방
            DungeonTile big = TileFactory.Create(new TileCreateOptions
            {
                zone = theme, kind = TileKind.Antechamber, footprint = new Vector2Int(2, 2), ceiling = false,
                sockets = TileFactory.DefaultSlots(TileKind.Antechamber, new Vector2Int(2, 2), door, threshold),
            });
            Check(big != null && TileValidator.Validate(big).Exists(i => i.level == IssueLevel.Error && i.message.Contains("1 x 1칸")), L + "한 칸이 아닌 중개 방은 오류다");
            if (big != null) DungeonGenProject.DeleteTile(big);
            DungeonTile inBase = Make(baseZone, TileKind.Antechamber, new Vector2Int(1, 1), door, entrance, false);
            Check(inBase != null && TileValidator.Validate(inBase).Exists(i => i.level == IssueLevel.Error && i.message.Contains("기본 구역")), L + "기본 구역에 둔 중개 방은 오류다");
            if (inBase != null) DungeonGenProject.DeleteTile(inBase);
            DungeonTile stray = Make(theme, TileKind.Antechamber, new Vector2Int(1, 1), wide, entrance, false);
            Check(stray != null && TileValidator.ValidateZone(dungeon, theme).FindAll(i => i.level == IssueLevel.Warning && i.message.Contains(stray.name)).Count == 2,
                L + "맞는 입구 조각도, 기본 구역의 같은 소켓도 없는 중개 방은 구역 검사가 둘 다 알린다");
            if (stray != null) DungeonGenProject.DeleteTile(stray);

            // 에셋의 값이 배치 계산으로 넘어가는지
            DungeonLayoutSource source = DungeonLayoutSource.Build(dungeon, s);
            Check(source.notes.Count == 0, L + "조각을 전부 읽는다" + (source.notes.Count > 0 ? " (" + source.notes[0] + ")" : ""));
            TileSpec roomSpec = SpecOf(source, roomName);
            Check(roomSpec != null && roomSpec.kind == LayoutTileKind.Antechamber && roomSpec.width == 1 && roomSpec.depth == 1
                  && roomSpec.sockets.FindAll(k => k.baseSide && !k.entrance).Count == 3 && roomSpec.sockets.FindAll(k => k.entrance && !k.baseSide).Count == 1,
                L + "중개 방의 연결 소켓 셋은 기본 구역 쪽으로, 출입 소켓 하나는 구역 쪽으로 계산에 넘어간다");

            int themeId = source.zones.IndexOf(theme), specialId = source.zones.IndexOf(special), baseId = source.zones.IndexOf(baseZone);
            int ok = 0, viaRoom = 0, goals = 0, oldWay = 0, sceneSeed = 0;
            string firstProblem = "";
            for (int seed = 1; seed <= 20; seed++)
            {
                LayoutResult r = LayoutGenerator.Generate(source.spec, seed);
                if (r.Ok) { ok++; if (sceneSeed == 0) sceneSeed = seed; }
                else if (firstProblem.Length == 0) firstProblem = $" (시드 {seed}: {(r.problems.Count > 0 ? r.problems[0] : "조각 없음")})";
                bool themed = false, goal = false;
                foreach (PlacedTile t in r.tiles)
                {
                    if (t.role == TileRole.BaseEntrance) oldWay++;
                    if (t.spec.kind != LayoutTileKind.Antechamber) continue;
                    bool toBase = false, toZone = false;
                    for (int k = 0; k < t.linkTile.Length; k++)
                    {
                        if (t.linkTile[k] < 0) continue;
                        PlacedTile other = r.tiles[t.linkTile[k]];
                        if (other.zoneId == baseId && t.spec.sockets[k].baseSide) toBase = true;
                        if (other.zoneId == t.zoneId && t.spec.sockets[k].entrance) toZone = true;
                        if (other.role == TileRole.Goal) goal = true;
                    }
                    if (t.zoneId == themeId && toBase && toZone) themed = true;
                }
                if (themed) viaRoom++;
                if (goal) goals++;
            }
            Check(ok == 20, L + $"시드 20개가 모두 규칙을 지킨 배치가 된다 ({ok}개)" + firstProblem);
            Check(viaRoom == 20, L + $"테마 구역이 자기 중개 방으로 기본 구역에 붙는다 ({viaRoom}/20)");
            Check(goals == 20, L + $"목표인 특수 구역도 자기 중개 방을 거쳐 붙는다 ({goals}/20)");
            Check(oldWay == 0, L + "기본 구역 쪽 \"구역 입구\" 조각은 하나도 놓이지 않는다");

            // 씬에 놓기: 중개 방의 소켓도 다른 소켓처럼 이어지거나 막힌다
            if (sceneSeed > 0)
                SceneTests(dungeon, tempAssets, "중개 방 씬: ", new[] { "AnBase_", "AnTheme_", "AnSpecial_" }, sceneSeed);
            DungeonGenProject.DeleteDungeon(dungeon);
        }

        // ───────── 바닥·천장 소켓 ─────────

        static int CountNamed(Transform parent, string name)
        {
            int n = 0;
            if (parent != null)
                foreach (Transform child in parent)
                    if (child.name == name) n++;
            return n;
        }

        /// <summary>이름이 name 인 판 가운데 조각 기준 (x, z) 자리를 덮는 것이 있는지. 구멍이 뚫렸는지 볼 때 쓴다.</summary>
        static bool SlabCovers(Transform geometry, string name, float x, float z)
        {
            if (geometry == null) return false;
            foreach (Transform child in geometry)
            {
                if (child.name != name) continue;
                Vector3 p = child.localPosition, half = child.localScale * 0.5f;
                if (Mathf.Abs(x - p.x) < half.x - 0.01f && Mathf.Abs(z - p.z) < half.z - 0.01f) return true;
            }
            return false;
        }

        static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 0.01f * 0.01f;

        /// <summary>벽 소켓만 가진 조각을 만든다 (출입 소켓은 넣지 않는다). 바닥·천장 소켓은 만든 뒤에 더한다.</summary>
        static DungeonTile MakePlain(ZoneDefinition zone, TileKind kind, Vector2Int footprint, SocketType connect, bool ceiling)
        {
            DungeonTile tile = TileFactory.Create(new TileCreateOptions
            {
                zone = zone, kind = kind, footprint = footprint, ceiling = ceiling,
                sockets = TileFactory.DefaultSlots(kind, footprint, connect, null),
            });
            if (tile == null) Fail($"조각을 만들지 못했다: {kind} {footprint.x}x{footprint.y}");
            return tile;
        }

        /// <summary>
        /// 바닥·천장 소켓: 관리 툴로 조각에 놓고 옮기는 것, 바닥과 천장의 판에 구멍을 내는 것, 검사, 그리고 실제 조각으로
        /// 떨어지는 구역(아래층)과 솟아오르는 구역(위층)이 만들어지고 씬에서 맞물리는지 본다.
        /// 배치 규칙 자체는 <see cref="LayoutScenarios"/> 가 본다.
        /// </summary>
        static void VerticalSocketTests(DungeonGenSettings s, SocketType door, SocketType wide, string tempAssets)
        {
            const string L = "바닥·천장 소켓(조각): ";
            DungeonDefinition dungeon = DungeonGenProject.CreateDungeon("검사용 던전 (바닥·천장)", VertCode);
            ZoneDefinition baseZone = DungeonGenProject.CreateZone(dungeon, "검사 위아래 기본", "VtBase", ZoneType.Base, Color.gray);
            ZoneDefinition down = DungeonGenProject.CreateZone(dungeon, "검사 위아래 아래", "VtDown", ZoneType.Theme, Color.cyan);
            ZoneDefinition up = DungeonGenProject.CreateZone(dungeon, "검사 위아래 위", "VtUp", ZoneType.Theme, Color.green);
            if (dungeon == null || baseZone == null || down == null || up == null)
            {
                Fail(L + "점검용 던전과 구역을 만들지 못했다");
                return;
            }
            float cell = s.cellSize, levelHeight = s.levelHeight;
            float hole = Mathf.Min(3f, cell - s.wallThickness * 2f);
            SocketType hatch = DungeonGenProject.CreateSocket("검사 해치", HatchSocketCode, SocketKind.Connect, hole, 9f, new Color(0.9f, 0.8f, 0.2f, 0.4f), null, false, SocketFace.FloorCeiling);
            SocketType drop = DungeonGenProject.CreateSocket("검사 낙하 출입", "VtDrop", SocketKind.Entrance, hole, hole, new Color(1f, 0.5f, 0.2f, 0.4f), down, false, SocketFace.FloorCeiling);
            SocketType rise = DungeonGenProject.CreateSocket("검사 상승 출입", "VtRise", SocketKind.Entrance, 2f, 2f, new Color(0.4f, 1f, 0.5f, 0.4f), up, false, SocketFace.FloorCeiling);
            Check(hatch != null && drop != null && rise != null, L + "공통과 구역 그룹에 바닥·천장 소켓을 만든다");
            if (hatch == null || drop == null || rise == null) return;
            held.AddRange(new Object[] { dungeon, baseZone, down, up, hatch, drop, rise });

            // 소켓 종류와 그 프리팹
            Check(hatch.IsVertical && drop.IsVertical && !door.IsVertical && Mathf.Approximately(hatch.height, hatch.width), L + "붙는 면이 바닥·천장으로 적히고, 높이는 구멍의 한 변과 같게 적힌다");
            Check(DungeonGenProject.SocketZone(hatch) == null && DungeonGenProject.SocketZone(drop) == down, L + "공통과 구역 그룹으로 나뉜다");
            Transform visual = hatch.socketPrefab != null ? hatch.socketPrefab.transform.Find(TileSocket.VisualName) : null;
            Check(visual != null && Mathf.Approximately(visual.localScale.x, hole) && Mathf.Approximately(visual.localScale.y, hole) && visual.localScale.z < 1f,
                L + "소켓 프리팹의 반투명 상자는 구멍 크기의 납작한 판이다");
            Transform plug = hatch.blockerPrefab != null ? hatch.blockerPrefab.transform.Find("Floor") : null;
            Check(plug != null && Mathf.Approximately(plug.localScale.x, hole) && Mathf.Approximately(plug.localScale.z, s.floorThickness) && plug.localPosition.z > 0f,
                L + "기본 막음은 구멍을 메우는 판이고 이름이 Floor 다 (구역 색이 함께 칠해진다)");
            ExpectNoProblems(TileValidator.ValidateSocket(hatch), L + "소켓 검사를 통과한다");
            Check(TileValidator.SocketAssetsUpToDate(hatch), L + "소켓 프리팹이 설정과 맞는 것으로 본다");
            float keptWidth = hatch.width;
            hatch.width = cell;
            Check(TileValidator.ValidateSocket(hatch).Exists(i => i.level == IssueLevel.Error && i.message.Contains("구멍")) && !TileFactory.VerticalFits(hatch, s),
                L + "칸에서 둘레 벽을 뺀 자리보다 큰 구멍은 오류다");
            hatch.width = keptWidth;

            // 조각에 놓기: 기본 구역의 방 2x2 (천장 있음)
            DungeonTile room = MakePlain(baseZone, TileKind.Room, new Vector2Int(2, 2), door, true);
            if (room == null) return;
            string roomPath = AssetDatabase.GetAssetPath(room), roomName = room.name;
            int wallSockets = room.Sockets.Length;
            int added = TileFactory.AddVerticalSocket(room, hatch, new Vector2Int(0, 0), false);
            room = Reload(room, roomPath);
            int f = IndexOf(room, "Socket_F0_0");
            Check(added >= 0 && f >= 0 && room.Sockets.Length == wallSockets + 1, L + "칸 (0, 0)의 바닥에 소켓을 더하면 이름이 Socket_F0_0 이다");
            if (f < 0) return;
            Transform ft = room.Sockets[f].transform;
            Check(Near(room.transform.InverseTransformPoint(ft.position), new Vector3(cell * 0.5f, 0f, cell * 0.5f)) && Vector3.Dot(ft.forward, Vector3.down) > 0.999f,
                L + "바닥 소켓은 칸의 가운데, 조각의 바닥 높이에서 아래를 본다");
            Check(TileFactory.AddVerticalSocket(room, hatch, new Vector2Int(0, 0), false) < 0, L + "같은 칸의 바닥에는 하나만 놓인다");
            Check(TileFactory.AddVerticalSocket(room, door, new Vector2Int(1, 0), false) < 0, L + "벽 소켓 종류는 바닥에 놓이지 않는다");
            Check(TileFactory.AddVerticalSocket(room, hatch, new Vector2Int(2, 0), false) < 0, L + "겉 크기 밖의 칸에는 놓이지 않는다");
            Check(TileFactory.AddSocket(room, hatch, TileEdge.South, 0) < 0, L + "바닥·천장 소켓 종류는 벽에 놓이지 않는다");
            room = Reload(room, roomPath);
            Check(room.Sockets.Length == wallSockets + 1, L + "거절된 뒤에 소켓 수가 그대로다");

            TileFactory.AddVerticalSocket(room, hatch, new Vector2Int(1, 1), true);
            room = Reload(room, roomPath);
            int c = IndexOf(room, "Socket_C1_1");
            Check(c >= 0, L + "칸 (1, 1)의 천장에 소켓을 더하면 이름이 Socket_C1_1 이다");
            if (c < 0) return;
            Transform ct = room.Sockets[c].transform;
            Check(Near(room.transform.InverseTransformPoint(ct.position), new Vector3(cell * 1.5f, levelHeight, cell * 1.5f)) && Vector3.Dot(ct.forward, Vector3.up) > 0.999f,
                L + "천장 소켓은 조각의 맨 위 높이(층 수 × 층 높이)에서 위를 본다");
            ExpectClean(room, L + "바닥과 천장에 소켓을 둔 기본 구역의 방");
            Check(TileFactory.TryReadVertical(room, room.Sockets[c], s, out Vector2Int readCell, out bool readUp, out int readPlane) && readCell == new Vector2Int(1, 1) && readUp && readPlane == 1,
                L + "놓인 자리를 다시 읽으면 칸과 면이 같다");

            Transform geometry = room.transform.Find(TileFactory.GeometryName);
            Check(CountNamed(geometry, "Floor") == 1 && CountNamed(geometry, TileFactory.CeilingName) == 1, L + "소켓을 놓기만 해서는 바닥과 천장의 판이 그대로다 (한 장씩)");

            // 층 수를 바꾸면 천장 소켓이 맨 위로 따라간다 (벽을 다시 만들면서 판에 구멍도 낸다)
            bool raised = TileFactory.SetLevels(room, 2, out string levelError);
            room = Reload(room, roomPath);
            c = IndexOf(room, "Socket_C1_1");
            Check(raised && c >= 0 && Mathf.Abs(room.transform.InverseTransformPoint(room.Sockets[c].transform.position).y - levelHeight * 2f) < 0.01f,
                L + "층 수를 2로 올리면 천장 소켓이 맨 위로 따라간다" + (raised ? "" : " (" + levelError + ")"));
            bool lowered = TileFactory.SetLevels(room, 1, out levelError);
            room = Reload(room, roomPath);
            c = IndexOf(room, "Socket_C1_1");
            Check(lowered && c >= 0 && Mathf.Abs(room.transform.InverseTransformPoint(room.Sockets[c].transform.position).y - levelHeight) < 0.01f,
                L + "층 수를 1로 내리면 천장 소켓도 내려온다" + (lowered ? "" : " (" + levelError + ")"));

            // 옮기기
            f = IndexOf(room, "Socket_F0_0");
            bool moved = TileFactory.MoveVerticalSocket(room, f, new Vector2Int(1, 0), false);
            room = Reload(room, roomPath);
            f = IndexOf(room, "Socket_F1_0");
            Check(moved && f >= 0 && Near(room.transform.InverseTransformPoint(room.Sockets[f].transform.position), new Vector3(cell * 1.5f, 0f, cell * 0.5f)),
                L + "바닥 소켓을 칸 (1, 0)으로 옮기면 자리와 이름이 따라 바뀐다");
            TileFactory.AddVerticalSocket(room, hatch, new Vector2Int(0, 1), false);
            room = Reload(room, roomPath);
            int extra = IndexOf(room, "Socket_F0_1");
            Check(extra >= 0 && !TileFactory.MoveVerticalSocket(room, extra, new Vector2Int(1, 0), false), L + "다른 바닥 소켓이 있는 칸으로는 옮겨지지 않는다");
            room = Reload(room, roomPath);
            extra = IndexOf(room, "Socket_F0_1");
            Check(extra >= 0 && TileFactory.MoveVerticalSocket(room, extra, new Vector2Int(1, 0), true), L + "같은 칸이라도 천장은 비어 있으면 옮겨진다 (바닥에서 천장으로)");
            room = Reload(room, roomPath);
            extra = IndexOf(room, "Socket_C1_0");
            Check(extra >= 0 && Vector3.Dot(room.Sockets[extra].transform.forward, Vector3.up) > 0.999f, L + "천장으로 옮긴 소켓은 위를 보고 이름이 Socket_C1_0 이 된다");
            if (extra >= 0) TileFactory.RemoveSocket(room, extra);
            room = Reload(room, roomPath);

            // 판에 구멍 내기: "벽 다시 만들기"
            geometry = room.transform.Find(TileFactory.GeometryName);
            Check(!SlabCovers(geometry, "Floor", cell * 0.5f, cell * 0.5f) && SlabCovers(geometry, "Floor", cell * 1.5f, cell * 0.5f),
                L + "소켓을 옮기기만 해서는 구멍이 옛 자리에 남는다 (층 수를 바꿀 때 벽과 함께 뚫린 것)");
            Check(TileFactory.RebuildWalls(room), L + "\"벽 다시 만들기\"가 된다");
            room = Reload(room, roomPath);
            geometry = room.transform.Find(TileFactory.GeometryName);
            Check(CountNamed(geometry, "Floor") == 6 && !SlabCovers(geometry, "Floor", cell * 1.5f, cell * 0.5f) && SlabCovers(geometry, "Floor", cell * 0.5f, cell * 0.5f),
                L + $"바닥의 판이 소켓 자리만 뚫린다 (판 {CountNamed(geometry, "Floor")}장)");
            Check(CountNamed(geometry, TileFactory.CeilingName) == 6 && !SlabCovers(geometry, TileFactory.CeilingName, cell * 1.5f, cell * 1.5f) && SlabCovers(geometry, TileFactory.CeilingName, cell * 0.5f, cell * 1.5f),
                L + $"천장의 판이 소켓 자리만 뚫린다 (판 {CountNamed(geometry, TileFactory.CeilingName)}장)");
            Check(SlabCovers(geometry, "Floor", cell * 1.5f + hole * 0.5f + 0.1f, cell * 0.5f) && !SlabCovers(geometry, "Floor", cell * 1.5f + hole * 0.5f - 0.1f, cell * 0.5f),
                L + "구멍의 크기가 소켓의 한 변과 같다");
            ExpectClean(room, L + "구멍을 낸 방");
            // 소켓을 지우고 다시 만들면 한 장으로 돌아온다
            c = IndexOf(room, "Socket_C1_1");
            TileFactory.RemoveSocket(room, c);
            room = Reload(room, roomPath);
            TileFactory.RebuildWalls(room);
            room = Reload(room, roomPath);
            geometry = room.transform.Find(TileFactory.GeometryName);
            Check(CountNamed(geometry, TileFactory.CeilingName) == 1 && CountNamed(geometry, "Floor") == 6, L + "천장 소켓을 지우고 벽을 다시 만들면 천장은 한 장으로 돌아오고 바닥의 구멍은 남는다");
            TileFactory.AddVerticalSocket(room, hatch, new Vector2Int(1, 1), true);
            room = Reload(room, roomPath);
            TileFactory.RebuildWalls(room);
            room = Reload(room, roomPath);

            // 검사가 잡는 것
            DungeonTile themeRoom = MakePlain(down, TileKind.Room, new Vector2Int(2, 2), wide, false);
            if (themeRoom == null) return;
            string themeRoomPath = AssetDatabase.GetAssetPath(themeRoom);
            TileFactory.AddVerticalSocket(themeRoom, hatch, new Vector2Int(0, 0), false);
            themeRoom = Reload(themeRoom, themeRoomPath);
            ExpectIssue(themeRoom, IssueLevel.Warning, "이어질 곳이 없습니다", L + "기본 구역이 아닌 구역의 방에 둔 바닥 연결 소켓은 이어질 곳이 없다고 알린다");
            int stray = IndexOf(themeRoom, "Socket_F0_0");
            TileFactory.EditTile(themeRoom, (t, undo) =>
            {
                t.Sockets[stray].transform.localRotation = Quaternion.identity; // 옆을 보게 눕힌다
                return true;
            });
            themeRoom = Reload(themeRoom, themeRoomPath);
            ExpectError(themeRoom, "똑바로", L + "아래나 위를 똑바로 보지 않는 바닥·천장 소켓은 오류다");
            int snapped = TileFactory.SnapSockets(themeRoom);
            themeRoom = Reload(themeRoom, themeRoomPath);
            Check(snapped > 0 && !TileValidator.Validate(themeRoom).Exists(i => i.level == IssueLevel.Error), L + "\"소켓 자리 맞추기\"가 바닥·천장 소켓을 다시 똑바로 놓는다");
            stray = IndexOf(themeRoom, "Socket_F0_0");
            if (stray >= 0) TileFactory.RemoveSocket(themeRoom, stray);
            themeRoom = Reload(themeRoom, themeRoomPath);
            ExpectClean(themeRoom, L + "바닥 소켓을 지운 방");

            // 겉 크기를 줄이면 밖에 남은 바닥·천장 소켓을 센다
            DungeonTile shrink = TileFactory.Create(new TileCreateOptions
            {
                zone = baseZone, kind = TileKind.Room, footprint = new Vector2Int(2, 2), ceiling = false,
                sockets = new List<SocketSlot> { new SocketSlot(TileEdge.South, 0, 0, door) },
            });
            if (shrink != null)
            {
                string shrinkPath = AssetDatabase.GetAssetPath(shrink);
                TileFactory.AddVerticalSocket(shrink, hatch, new Vector2Int(1, 1), false);
                shrink = Reload(shrink, shrinkPath);
                ResizeResult resized = TileFactory.SetFootprint(shrink, new Vector2Int(1, 1));
                shrink = Reload(shrink, AssetDatabase.GetAssetPath(shrink));
                Check(resized.changed && resized.strandedSockets == 1, L + $"겉 크기를 줄이면 밖에 남은 바닥 소켓을 센다 ({resized.strandedSockets}개)");
                if (shrink != null)
                {
                    ExpectError(shrink, "겉 크기 밖", L + "겉 크기 밖에 남은 바닥 소켓은 오류다");
                    DungeonGenProject.DeleteTile(shrink);
                }
            }

            // 던전의 조각들. 기본 구역: 위의 방(바닥과 천장에 해치)과 보통 조각들. "구역 입구" 조각은 없다
            Make(baseZone, TileKind.Start, new Vector2Int(2, 2), door, null, false);
            Make(baseZone, TileKind.Room, new Vector2Int(1, 1), door, null, false);
            Make(baseZone, TileKind.Room, new Vector2Int(2, 2), door, null, false);
            Make(baseZone, TileKind.Corridor, new Vector2Int(1, 2), door, null, false);
            Make(baseZone, TileKind.Corridor, new Vector2Int(1, 1), door, null, false);
            Make(baseZone, TileKind.DeadEnd, new Vector2Int(1, 1), door, null, false);

            // 아래 구역: 떨어지는 중개 방(옆의 문 소켓으로 기본 구역에, 바닥의 출입 소켓으로 구역에)과 천장에 출입 소켓을 둔 입구 조각
            DungeonTile dropRoom = MakePlain(down, TileKind.Antechamber, new Vector2Int(1, 1), door, false);
            DungeonTile dropEntry = MakePlain(down, TileKind.ZoneEntrance, new Vector2Int(2, 2), wide, true);
            if (dropRoom == null || dropEntry == null) return;
            string dropRoomPath = AssetDatabase.GetAssetPath(dropRoom), dropRoomName = dropRoom.name;
            string dropEntryPath = AssetDatabase.GetAssetPath(dropEntry), dropEntryName = dropEntry.name;
            TileFactory.AddVerticalSocket(dropRoom, drop, new Vector2Int(0, 0), false);
            dropRoom = Reload(dropRoom, dropRoomPath);
            TileFactory.RebuildWalls(dropRoom);
            dropRoom = Reload(dropRoom, dropRoomPath);
            TileFactory.AddVerticalSocket(dropEntry, drop, new Vector2Int(0, 0), true);
            dropEntry = Reload(dropEntry, dropEntryPath);
            TileFactory.RebuildWalls(dropEntry);
            dropEntry = Reload(dropEntry, dropEntryPath);
            ExpectClean(dropRoom, L + "떨어지는 중개 방 (바닥에 구역 그룹의 출입 소켓)");
            ExpectClean(dropEntry, L + "천장에 출입 소켓을 둔 구역 입구");
            Make(down, TileKind.Corridor, new Vector2Int(1, 1), wide, null, false);
            Make(down, TileKind.DeadEnd, new Vector2Int(1, 1), wide, null, false);
            down.tileCountMin = 4;
            down.tileCountMax = 6;

            // 위 구역: 솟아오르는 중개 방(천장의 출입 소켓)과 바닥에 출입 소켓을 둔 입구 조각
            DungeonTile riseRoom = MakePlain(up, TileKind.Antechamber, new Vector2Int(1, 1), door, true);
            DungeonTile riseEntry = MakePlain(up, TileKind.ZoneEntrance, new Vector2Int(2, 2), wide, false);
            if (riseRoom == null || riseEntry == null) return;
            string riseRoomPath = AssetDatabase.GetAssetPath(riseRoom), riseRoomName = riseRoom.name;
            string riseEntryPath = AssetDatabase.GetAssetPath(riseEntry), riseEntryName = riseEntry.name;
            TileFactory.AddVerticalSocket(riseRoom, rise, new Vector2Int(0, 0), true);
            riseRoom = Reload(riseRoom, riseRoomPath);
            TileFactory.RebuildWalls(riseRoom);
            riseRoom = Reload(riseRoom, riseRoomPath);
            TileFactory.AddVerticalSocket(riseEntry, rise, new Vector2Int(1, 1), false);
            riseEntry = Reload(riseEntry, riseEntryPath);
            TileFactory.RebuildWalls(riseEntry);
            riseEntry = Reload(riseEntry, riseEntryPath);
            ExpectClean(riseRoom, L + "솟아오르는 중개 방 (천장에 구역 그룹의 출입 소켓)");
            ExpectClean(riseEntry, L + "바닥에 출입 소켓을 둔 구역 입구");
            Make(up, TileKind.Room, new Vector2Int(2, 2), wide, null, false);
            Make(up, TileKind.Corridor, new Vector2Int(1, 1), wide, null, false);
            Make(up, TileKind.DeadEnd, new Vector2Int(1, 1), wide, null, false);
            up.tileCountMin = 4;
            up.tileCountMax = 6;
            dungeon.levelMin = -1;
            dungeon.levelMax = 1;
            EditorUtility.SetDirty(down);
            EditorUtility.SetDirty(up);
            EditorUtility.SetDirty(dungeon);
            AssetDatabase.SaveAssets();

            ExpectNoProblems(TileValidator.ValidateZone(dungeon, baseZone), L + "기본 구역 검사");
            ExpectNoProblems(TileValidator.ValidateZone(dungeon, down), L + "아래 구역 검사");
            ExpectNoProblems(TileValidator.ValidateZone(dungeon, up), L + "위 구역 검사");
            ExpectNoProblems(TileValidator.ValidateDungeon(dungeon), L + "던전 검사");

            // 에셋의 값이 배치 계산으로 넘어가는지
            DungeonLayoutSource source = DungeonLayoutSource.Build(dungeon, s);
            Check(source.notes.Count == 0, L + "조각을 전부 읽는다" + (source.notes.Count > 0 ? " (" + source.notes[0] + ")" : ""));
            Check(source.spec.useVerticalSockets, L + "던전 설정의 \"바닥·천장 소켓\"이 계산에 넘어간다 (기본으로 켜짐)");
            int units = source.UnitsPerCell;
            TileSpec dropSpec = SpecOf(source, dropRoomName), entrySpec = SpecOf(source, dropEntryName), riseSpec = SpecOf(source, riseRoomName), roomSpec = SpecOf(source, roomName);
            SocketSpec dropFloor = dropSpec != null ? dropSpec.sockets.Find(k => k.IsVertical) : null;
            Check(dropFloor != null && dropFloor.dy == -1 && dropFloor.level == 0 && dropFloor.entrance && !dropFloor.baseSide && !dropFloor.oneWay
                  && dropFloor.hx == units / 2 && dropFloor.hz == units / 2 && dropSpec.sockets.FindAll(k => k.baseSide && !k.IsVertical).Count == 3,
                L + "중개 방의 바닥 출입 소켓은 구역 쪽으로(아래를 보고, 면 0), 벽의 문 소켓 셋은 기본 구역 쪽으로 넘어간다");
            SocketSpec entryCeiling = entrySpec != null ? entrySpec.sockets.Find(k => k.IsVertical) : null;
            Check(entryCeiling != null && entryCeiling.dy == 1 && entryCeiling.level == 1 && entryCeiling.entrance && dropFloor != null && entryCeiling.typeId == dropFloor.typeId,
                L + "입구 조각의 천장 출입 소켓은 위를 보고 면 1로, 중개 방의 것과 같은 종류로 넘어간다");
            SocketSpec riseCeiling = riseSpec != null ? riseSpec.sockets.Find(k => k.IsVertical) : null;
            Check(riseCeiling != null && riseCeiling.dy == 1 && riseCeiling.level == 1 && riseCeiling.entrance, L + "솟아오르는 중개 방의 천장 출입 소켓이 넘어간다");
            Check(roomSpec != null && roomSpec.sockets.FindAll(k => k.IsVertical && !k.entrance).Count == 2
                  && roomSpec.sockets.Exists(k => k.IsVertical && k.dy == -1 && k.level == 0 && k.hx == units + units / 2 && k.hz == units / 2)
                  && roomSpec.sockets.Exists(k => k.IsVertical && k.dy == 1 && k.level == 1 && k.hx == units + units / 2 && k.hz == units + units / 2),
                L + "기본 구역 방의 해치 둘(바닥과 천장)이 칸의 가운데 눈금으로 넘어간다");

            // 여러 시드: 아래 구역은 아래층에, 위 구역은 위층에 놓이고 위아래 연결이 중개 방과 입구 조각 사이에 생긴다
            int downId = source.zones.IndexOf(down), upId = source.zones.IndexOf(up);
            int ok = 0, below = 0, above = 0, linked = 0, sceneSeed = 0;
            string firstProblem = "";
            for (int seed = 1; seed <= 20; seed++)
            {
                LayoutResult r = LayoutGenerator.Generate(source.spec, seed);
                if (!r.Ok)
                {
                    if (firstProblem.Length == 0) firstProblem = $" (시드 {seed}: {(r.problems.Count > 0 ? r.problems[0] : "조각 없음")})";
                    continue;
                }
                ok++;
                bool lower = false, upper = false, wrong = false;
                foreach (PlacedTile t in r.tiles)
                {
                    if (t.spec.kind == LayoutTileKind.Antechamber) { if (t.level != 0) wrong = true; continue; }
                    if (t.zoneId == downId) { if (t.level == -1) lower = true; else wrong = true; }
                    if (t.zoneId == upId) { if (t.level == 1) upper = true; else wrong = true; }
                }
                if (lower && !wrong) below++;
                if (upper && !wrong) above++;
                int vertical = 0, rooms = 0;
                foreach (LayoutConnection link in r.connections)
                    if (link.vertical && !link.oneWay && r.tiles[link.upperTile].level == r.tiles[link.upperTile == link.tileA ? link.tileB : link.tileA].level + 1) vertical++;
                foreach (PlacedTile t in r.tiles)
                    if (t.spec.kind == LayoutTileKind.Antechamber) rooms++;
                if (vertical == rooms && rooms >= 2) linked++;
                if (sceneSeed == 0 && lower && upper && !wrong && CountTile(r, roomName) > 0) sceneSeed = seed;
            }
            Check(ok == 20, L + $"시드 20개가 모두 규칙을 지킨 배치가 된다 ({ok}개)" + firstProblem);
            Check(below == ok && ok > 0, L + $"떨어지는 구역은 기본 구역의 아래층에 놓인다 ({below}/{ok})");
            Check(above == ok && ok > 0, L + $"솟아오르는 구역은 기본 구역의 위층에 놓인다 ({above}/{ok})");
            Check(linked == ok && ok > 0, L + $"중개 방마다 입구 조각과 위아래로 이어진다 ({linked}/{ok})");

            // 씬에 놓기: 위아래로 이어진 소켓도 같은 자리에서 마주 보고, 이어지지 않은 해치는 판으로 막힌다
            if (sceneSeed > 0)
            {
                float ceilingDrop = s.CeilingDrop + s.floorThickness;
                SceneTests(dungeon, tempAssets, "바닥·천장 소켓 씬: ", new[] { "VtBase_", "VtDown_", "VtUp_" }, sceneSeed, (root, result) =>
                {
                    int verticalLinks = 0, apartLevels = 0;
                    foreach (LayoutConnection link in result.connections)
                    {
                        if (!link.vertical) continue;
                        verticalLinks++;
                        Transform a = SocketOf(root, result, link.tileA, link.socketA).transform, b = SocketOf(root, result, link.tileB, link.socketB).transform;
                        if (Mathf.Abs(Mathf.Abs(Vector3.Dot(a.forward, Vector3.up)) - 1f) > 0.001f || Mathf.Abs(a.position.y - b.position.y) > 0.01f) apartLevels++;
                    }
                    Check(verticalLinks >= 2 && apartLevels == 0, "바닥·천장 소켓 씬: " + $"위아래로 이어진 소켓 {verticalLinks}쌍이 같은 높이에서 위아래를 본다");
                    int floorPlugs = 0, ceilingPlugs = 0, misplaced = 0, lowTiles = 0, highTiles = 0;
                    foreach (PlacedTile t in result.tiles)
                    {
                        float y = root.transform.GetChild(t.index).position.y;
                        if (Mathf.Abs(y + levelHeight) < 0.01f) lowTiles++;
                        if (Mathf.Abs(y - levelHeight) < 0.01f) highTiles++;
                        for (int k = 0; k < t.spec.sockets.Count; k++)
                        {
                            if (!t.spec.sockets[k].IsVertical || t.linkTile[k] >= 0) continue;
                            Transform socket = SocketOf(root, result, t.index, k).transform;
                            foreach (Transform child in socket)
                            {
                                if (!child.name.StartsWith("Blocker ")) continue;
                                bool ceiling = socket.forward.y > 0.5f;
                                if (ceiling) ceilingPlugs++; else floorPlugs++;
                                if (Mathf.Abs(child.localPosition.z + (ceiling ? ceilingDrop : 0f)) > 0.001f || child.Find("Floor") == null) misplaced++;
                            }
                        }
                    }
                    Check(lowTiles > 0 && highTiles > 0, "바닥·천장 소켓 씬: " + $"아래층({lowTiles}개)과 위층({highTiles}개)의 조각이 층 높이만큼 내려가고 올라가 놓인다");
                    Check(floorPlugs > 0 && ceilingPlugs > 0 && misplaced == 0,
                        "바닥·천장 소켓 씬: " + $"이어지지 않은 바닥 소켓 {floorPlugs}곳과 천장 소켓 {ceilingPlugs}곳이 판으로 막히고, 천장의 판은 천장 높이로 내려 놓인다");
                });
            }
            else Fail(L + "씬에 놓아 볼 시드를 찾지 못했다 (아래층과 위층이 모두 놓이고 해치를 둔 방이 나온 배치가 없다)");

            // 한 방향("내려가기만"): 검사가 알리고, 배치에는 돌아올 길이 없다는 문제가 적힌다
            dropRoom = Reload(dropRoom, dropRoomPath);
            int dropIndex = IndexOf(dropRoom, "Socket_F0_0");
            bool set = dropIndex >= 0 && TileFactory.SetSocketValues(dropRoom, dropIndex, "내려가기만", (t, socket) => socket.oneWay = true);
            dropRoom = Reload(dropRoom, dropRoomPath);
            Check(set && dropRoom.Sockets[dropIndex].oneWay, L + "소켓에 \"내려가기만\"을 켠다");
            Check(TileValidator.ValidateZone(dungeon, down).Exists(i => i.level == IssueLevel.Warning && i.message.Contains("내려가기만")),
                L + "중개 방이 모두 \"내려가기만\"으로만 이어지는 구역은 구역 검사가 알린다");
            source = DungeonLayoutSource.Build(dungeon, s);
            dropSpec = SpecOf(source, dropRoomName);
            Check(dropSpec != null && dropSpec.sockets.Exists(k => k.IsVertical && k.oneWay), L + "\"내려가기만\"이 계산에 넘어간다");
            int noWayBack = 0;
            for (int seed = 1; seed <= 5; seed++)
            {
                LayoutResult r = LayoutGenerator.Generate(source.spec, seed);
                if (!r.Ok && r.problems.Exists(t => t.Contains("돌아올 길"))) noWayBack++;
            }
            Check(noWayBack == 5, L + $"한 방향으로만 들어가는 구역이 있으면 돌아올 길이 없다고 알린다 ({noWayBack}/5)");

            // 던전 설정에서 끄면 위아래로 이어지지 않는다
            TileFactory.SetSocketValues(dropRoom, dropIndex, "내려가기만", (t, socket) => socket.oneWay = false);
            dungeon.useVerticalSockets = false;
            EditorUtility.SetDirty(dungeon);
            source = DungeonLayoutSource.Build(dungeon, s);
            LayoutResult flat = LayoutGenerator.Generate(source.spec, 1);
            Check(!source.spec.useVerticalSockets && !flat.connections.Exists(k => k.vertical), L + "던전 설정에서 \"바닥·천장 소켓\"을 끄면 위아래로 이어지지 않는다");
            Check(TileValidator.ValidateDungeon(dungeon).Exists(i => i.message.Contains("바닥·천장 소켓")), L + "끈 던전에 바닥·천장 소켓을 가진 조각이 있으면 던전 검사가 알린다");
            DungeonGenProject.DeleteDungeon(dungeon);
        }

        static void Stage2Tests(DungeonGenSettings s, SocketType door, SocketType wide, SocketType entrance, string tempAssets)
        {
            const string L = "3D와 속성: ";
            DungeonDefinition dungeon = DungeonGenProject.CreateDungeon("검사용 던전 (3D)", Stage2Code);
            ZoneDefinition baseZone = DungeonGenProject.CreateZone(dungeon, "검사 3D 기본", "S2Base", ZoneType.Base, Color.gray);
            ZoneDefinition up = DungeonGenProject.CreateZone(dungeon, "검사 3D 위층", "S2Up", ZoneType.Theme, Color.cyan);
            ZoneDefinition shopA = DungeonGenProject.CreateZone(dungeon, "검사 3D 풀 가", "S2ShopA", ZoneType.Theme, Color.green);
            ZoneDefinition shopB = DungeonGenProject.CreateZone(dungeon, "검사 3D 풀 나", "S2ShopB", ZoneType.Theme, Color.magenta);
            SocketType dualType = DungeonGenProject.CreateSocket("검사 겸용 소켓 2", Stage2DualCode, SocketKind.Connect, 2f, 2.6f, new Color(1f, 0.4f, 1f, 0.4f), null, true);
            if (dungeon == null || baseZone == null || up == null || shopA == null || shopB == null || dualType == null)
            {
                Fail(L + "점검용 던전, 구역, 겸용 소켓을 만들지 못했다");
                return;
            }
            held.AddRange(new Object[] { dungeon, baseZone, up, shopA, shopB, dualType });

            // 기본 구역: 한 층짜리 조각들
            DungeonTile start = Make(baseZone, TileKind.Start, new Vector2Int(2, 2), door, entrance, false);
            Make(baseZone, TileKind.Room, new Vector2Int(1, 1), door, entrance, false);
            DungeonTile room = Make(baseZone, TileKind.Room, new Vector2Int(2, 2), door, entrance, false);
            DungeonTile bigRoom = Make(baseZone, TileKind.Room, new Vector2Int(2, 3), door, entrance, false);
            DungeonTile corridor = Make(baseZone, TileKind.Corridor, new Vector2Int(1, 2), door, entrance, false);
            Make(baseZone, TileKind.Corridor, new Vector2Int(1, 1), door, entrance, false);
            Make(baseZone, TileKind.DeadEnd, new Vector2Int(1, 1), door, entrance, false);
            Make(baseZone, TileKind.ZoneEntrance, new Vector2Int(2, 2), door, entrance, false);
            Make(baseZone, TileKind.ZoneEntrance, new Vector2Int(1, 1), door, entrance, false);
            if (start == null || room == null || bigRoom == null || corridor == null) return;
            string startName = start.name, roomName = room.name, bigName = bigRoom.name, corridorName = corridor.name;
            string startPath = AssetDatabase.GetAssetPath(start), roomPath = AssetDatabase.GetAssetPath(room);
            string bigPath = AssetDatabase.GetAssetPath(bigRoom), corridorPath = AssetDatabase.GetAssetPath(corridor);

            // 위층 구역의 입구: 출입 소켓은 바닥 층에, 구역 안쪽으로 가는 소켓은 한 층 위에 둔다 (층을 바꾸는 구역 입구)
            List<SocketSlot> slots = TileFactory.DefaultSlots(TileKind.ZoneEntrance, new Vector2Int(2, 3), wide, entrance);
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].type == entrance) continue;
                SocketSlot slot = slots[i];
                slot.level = 1;
                slots[i] = slot;
            }
            DungeonTile upEntrance = TileFactory.Create(new TileCreateOptions { zone = up, kind = TileKind.ZoneEntrance, footprint = new Vector2Int(2, 3), sockets = slots, levels = 2 });
            Check(upEntrance != null && upEntrance.levels == 2, L + "출입 소켓은 바닥 층, 나머지 소켓은 한 층 위인 구역 입구를 만든다 (층 수 2)");
            if (upEntrance == null) return;
            string upEntranceName = upEntrance.name;
            ExpectNoErrors(TileValidator.Validate(upEntrance), L + "층을 바꾸는 구역 입구가 조각 검사에서 오류 없이 통과한다");
            Make(up, TileKind.Room, new Vector2Int(2, 2), wide, entrance, false);
            Make(up, TileKind.Corridor, new Vector2Int(1, 1), wide, entrance, false);
            Make(up, TileKind.DeadEnd, new Vector2Int(1, 1), wide, entrance, false);
            up.tileCountMin = 4;
            up.tileCountMax = 6;
            up.levelPlacement = ZoneLevelPlacement.AboveBase;
            foreach (ZoneDefinition shop in new[] { shopA, shopB })
            {
                Make(shop, TileKind.ZoneEntrance, new Vector2Int(2, 2), wide, entrance, false);
                Make(shop, TileKind.Room, new Vector2Int(2, 2), wide, entrance, false);
                Make(shop, TileKind.DeadEnd, new Vector2Int(1, 1), wide, entrance, false);
                shop.tileCountMin = 2;
                shop.tileCountMax = 3;
                EditorUtility.SetDirty(shop);
            }
            dungeon.levelMin = 0;
            dungeon.levelMax = 1;
            var pool = new ZonePool { name = "점검 풀", min = 1, max = 1 };
            pool.zones.Add(shopA);
            pool.zones.Add(shopB);
            dungeon.pools.Add(pool);
            EditorUtility.SetDirty(up);
            EditorUtility.SetDirty(dungeon);
            AssetDatabase.SaveAssets();

            ExpectNoErrors(TileValidator.ValidateZone(dungeon, up), L + "기본 구역보다 위에 놓는 구역이 구역 검사에서 오류 없이 통과한다");
            ExpectNoErrors(TileValidator.ValidateDungeon(dungeon), L + "층 범위와 등장 풀을 적은 던전이 던전 검사에서 오류 없이 통과한다");

            // 에셋의 값이 배치 계산으로 넘어가는지
            DungeonLayoutSource source = DungeonLayoutSource.Build(dungeon, s);
            DungeonSpec spec = source.spec;
            int baseId = source.zones.IndexOf(baseZone), upId = source.zones.IndexOf(up), aId = source.zones.IndexOf(shopA), bId = source.zones.IndexOf(shopB);
            Check(source.notes.Count == 0, L + "조각을 전부 지금 형식으로 읽는다" + (source.notes.Count > 0 ? " (" + source.notes[0] + ")" : ""));
            Check(spec.levelMin == 0 && spec.levelMax == 1 && spec.useBaseLevelChange && spec.useLevelChangingEntrances,
                L + "던전의 층 범위와 층을 바꾸는 방법 두 가지가 계산으로 넘어간다");
            Check(upId >= 0 && spec.zones[upId].levelPlacement == LayoutZoneLevels.AboveBase && spec.zones[upId].allowOverlap && spec.zones[upId].allowLevelChange
                && Mathf.Approximately((float)spec.zones[upId].appearChance, 1f), L + "구역의 층 배치, 겹침 허용, 등장 확률이 계산으로 넘어간다");
            Check(spec.pools.Count == 1 && spec.pools[0].zones.Count == 2 && spec.pools[0].zones.Contains(aId) && spec.pools[0].zones.Contains(bId)
                && spec.pools[0].min == 1 && spec.pools[0].max == 1, L + "등장 풀(구역 둘, 한 곳만)이 계산으로 넘어간다");
            TileSpec upSpec = SpecOf(source, upEntranceName);
            Check(upSpec != null && upSpec.levels == 2 && upSpec.sockets.Exists(k => k.entrance && k.level == 0) && upSpec.sockets.Exists(k => !k.entrance && k.level == 1),
                L + "구역 입구의 층 수와 소켓의 층이 계산으로 넘어간다");
            Check(spec.socketTypes.Exists(t => t.name == door.Label && t.minLinks == Mathf.Max(0, door.minLinks) && t.maxLinks == Mathf.Max(0, door.maxLinks)),
                L + "소켓마다 던전에서 이어지는 수의 최소와 최대가 계산으로 넘어간다");

            // 여러 시드: 위층 구역, 등장 풀, 깊이
            int ok = 0, upper = 0, stacked = 0, onlyA = 0, onlyB = 0, other = 0, absentBad = 0, depthBad = 0, baseBad = 0, sceneSeed = 0;
            string firstProblem = "";
            for (int seed = 1; seed <= 30; seed++)
            {
                LayoutResult r = LayoutGenerator.Generate(spec, seed);
                if (r.Ok) ok++;
                else if (firstProblem.Length == 0) firstProblem = $" (시드 {seed}: {(r.problems.Count > 0 ? r.problems[0] : "조각 없음")})";
                bool a = r.CountZone(aId) > 0, b = r.CountZone(bId) > 0;
                if (a && !b) onlyA++; else if (b && !a) onlyB++; else other++;
                if (r.absentZones.Count != 1 || r.absentZones[0] != (a ? bId : aId)) absentBad++;
                if (r.stackedCells > 0) stacked++;
                bool allUp = true, upSeen = false;
                foreach (PlacedTile t in r.tiles)
                {
                    if (t.zoneId == baseId && (t.level != 0 || t.zoneDepth != -1)) baseBad++;
                    if (t.zoneId != upId) continue;
                    upSeen = true;
                    if (t.spec.kind != LayoutTileKind.ZoneEntrance && t.level != 1) allUp = false;
                    if (t.zoneDepth < 0 || (t.spec.kind == LayoutTileKind.ZoneEntrance) != (t.zoneDepth == 0)) depthBad++;
                }
                if (allUp && upSeen) upper++;
            }
            Check(ok == 30, L + $"시드 30개가 모두 규칙을 지킨 배치가 된다 ({ok}개)" + firstProblem);
            Check(upper == 30 && baseBad == 0, L + $"위층 구역의 안쪽 조각은 모두 한 층 위에, 기본 구역은 시작 층에 놓인다 ({upper}/30)");
            Check(stacked > 0, L + $"위층 구역이 다른 구역 위로 겹쳐 놓이는 시드가 있다 ({stacked}/30)");
            Check(other == 0 && absentBad == 0 && onlyA > 0 && onlyB > 0, L + $"등장 풀의 두 구역 중 시드마다 한 곳만 나온다 (가 {onlyA}, 나 {onlyB}, 그 밖 {other})");
            Check(depthBad == 0, L + "테마 구역의 조각마다 깊이가 적힌다 (구역 입구 0, 안쪽은 1 이상, 기본 구역은 없음)");

            // 등장 확률이 0인 구역은 풀에서 뽑히지 않는다
            shopA.appearChance = 0f;
            int aShown = 0, bShown = 0;
            DungeonSpec weighted = DungeonLayoutSource.Build(dungeon, s).spec;
            for (int seed = 1; seed <= 10; seed++)
            {
                LayoutResult r = LayoutGenerator.Generate(weighted, seed);
                if (r.CountZone(aId) > 0) aShown++;
                if (r.CountZone(bId) > 0) bShown++;
            }
            shopA.appearChance = 1f;
            Check(aShown == 0 && bShown == 10, L + $"등장 확률이 0인 구역은 풀에서 뽑히지 않는다 (가 {aShown}, 나 {bShown})");

            // 여러 시드 통계
            LayoutSurvey survey = LayoutSurvey.Run(spec, 1, 20);
            Check(survey.zoneSeeds[aId] + survey.zoneSeeds[bId] == 20 && survey.zoneSeeds[upId] == 20 && survey.zoneTilesMin[upId] >= 4 && survey.zoneTilesMax[upId] >= survey.zoneTilesMin[upId]
                && survey.levelMin == 0 && survey.levelMax == 1 && survey.stackedSeeds > 0,
                L + $"여러 시드 통계: 구역별 등장 횟수와 조각 수, 층 범위, 겹친 시드 수를 센다 (위층 구역 조각 {survey.zoneTilesMin[upId]}~{survey.zoneTilesMax[upId]}개, 겹친 시드 {survey.stackedSeeds}개)");

            // 검사: 층 범위가 한 층이면 "기본 구역보다 위"를 쓸 수 없다. 구역 하나는 풀 하나에만
            dungeon.levelMax = 0;
            Check(TileValidator.ValidateZone(dungeon, up).Exists(i => i.level == IssueLevel.Error && i.message.Contains("층 범위")),
                L + "검사: 던전의 층 범위가 한 층인데 구역을 기본 구역보다 위에 두면 오류");
            dungeon.levelMax = 1;
            var second = new ZonePool { name = "점검 풀 2", min = 0, max = 1 };
            second.zones.Add(shopA);
            dungeon.pools.Add(second);
            Check(TileValidator.ValidateDungeon(dungeon).Exists(i => i.level == IssueLevel.Error && i.message.Contains("다른 풀")), L + "검사: 구역 하나를 풀 두 곳에 넣으면 오류");
            dungeon.pools.Remove(second);

            // 조각 속성: 최대 개수, 최소 개수
            bool valued = TileFactory.SetValues(Reload(null, bigPath), "점검", t => t.maxCount = 1)
                & TileFactory.SetValues(Reload(null, corridorPath), "점검", t => t.minCount = 3);
            // 소켓 속성: 시작 조각의 첫 소켓은 확률 0 (그 소켓에서는 길이 뻗지 않는다)
            valued &= TileFactory.SetSocketValues(Reload(null, startPath), 0, "점검", (t, so) => { so.overrideChance = true; so.chance = 0f; });
            // 방의 첫 소켓: 이어졌을 때 켤 것과 막혔을 때 켤 것
            valued &= TileFactory.EditTile(Reload(null, roomPath), (t, undo) =>
            {
                new GameObject("S2_Linked").transform.SetParent(t.transform, false);
                new GameObject("S2_Blocked").transform.SetParent(t.transform, false);
                return true;
            });
            valued &= TileFactory.SetSocketValues(Reload(null, roomPath), 0, "점검", (t, so) =>
            {
                so.showWhenLinked.Add(t.transform.Find("S2_Linked").gameObject);
                so.showWhenBlocked.Add(t.transform.Find("S2_Blocked").gameObject);
            });
            // 방의 둘째 소켓은 겸용 소켓으로
            valued &= TileFactory.ChangeSocketType(Reload(null, roomPath), 1, dualType);
            AssetDatabase.SaveAssets();
            Check(valued, L + "조각과 소켓의 속성을 관리 툴의 함수로 적는다");

            source = DungeonLayoutSource.Build(dungeon, s);
            spec = source.spec;
            TileSpec bigSpec = SpecOf(source, bigName), corridorSpec = SpecOf(source, corridorName), startSpec = SpecOf(source, startName), roomSpec = SpecOf(source, roomName);
            Check(bigSpec != null && bigSpec.maxCount == 1 && corridorSpec != null && corridorSpec.minCount == 3, L + "조각의 최소·최대 개수가 계산으로 넘어간다");
            SocketSpec closed = startSpec != null ? startSpec.sockets.Find(k => k.sourceIndex == 0) : null;
            Check(closed != null && closed.chance <= 0.0 && startSpec.sockets.Exists(k => k.sourceIndex != 0 && Mathf.Approximately((float)k.chance, door.defaultChance)),
                L + "소켓의 확률이 계산으로 넘어간다 (고친 소켓은 0, 나머지는 소켓의 기본 확률)");
            SocketSpec dualSpec = roomSpec != null ? roomSpec.sockets.Find(k => k.sourceIndex == 1) : null;
            Check(dualSpec != null && dualSpec.dual && dualSpec.entrance && dualSpec.IsConnect && roomSpec.sockets.Exists(k => k.sourceIndex == 0 && !k.dual && !k.entrance),
                L + "겸용 소켓이 연결과 출입구를 겸하는 소켓으로 계산에 넘어간다");

            ok = 0;
            firstProblem = "";
            int tooMany = 0, tooFew = 0, grew = 0;
            for (int seed = 1; seed <= 20; seed++)
            {
                LayoutResult r = LayoutGenerator.Generate(spec, seed);
                if (r.Ok) ok++;
                else if (firstProblem.Length == 0) firstProblem = $" (시드 {seed}: {(r.problems.Count > 0 ? r.problems[0] : "조각 없음")})";
                if (CountTile(r, bigName) > 1) tooMany++;
                if (CountTile(r, corridorName) < 3) tooFew++;
                // 씬에 놓아 볼 시드: 켜고 끄는 물체를 단 방이 놓이는 배치 (위층 구역은 모든 시드에 있다)
                if (sceneSeed == 0 && r.Ok && CountTile(r, roomName) > 0) sceneSeed = seed;
                foreach (LayoutConnection c in r.connections)
                {
                    if (c.loop) continue;
                    PlacedTile a = r.tiles[c.tileA], b = r.tiles[c.tileB];
                    if (a.role == TileRole.Start && a.spec.sockets[c.socketA].sourceIndex == 0) grew++;
                    if (b.role == TileRole.Start && b.spec.sockets[c.socketB].sourceIndex == 0) grew++;
                }
            }
            Check(ok == 20, L + $"속성을 적은 뒤에도 시드 20개가 모두 규칙을 지킨다 ({ok}개)" + firstProblem);
            Check(tooMany == 0 && tooFew == 0, L + "최대 개수 1인 조각은 한 번까지만, 최소 개수 3인 조각은 세 번 이상 놓인다");
            Check(grew == 0, L + "확률이 0인 소켓에서는 길이 뻗지 않는다");

            // 씬에 놓기: 층이 다른 조각의 높이, 이어졌을 때와 막혔을 때 켜는 물체
            if (sceneSeed == 0) sceneSeed = 1;
            float levelHeight = s.levelHeight;
            SceneTests(dungeon, tempAssets, "3D 씬: ", new[] { "S2Base_", "S2Up_", "S2ShopA_", "S2ShopB_" }, sceneSeed, (root, result) =>
            {
                int wrongHeight = 0, upperTiles = 0, toggleWrong = 0, linked = 0, blocked = 0;
                foreach (PlacedTile t in result.tiles)
                {
                    Transform instance = root.transform.GetChild(t.index);
                    if (Mathf.Abs(instance.localPosition.y - t.level * levelHeight) > 0.01f) wrongHeight++;
                    if (t.level > 0) upperTiles++;
                    if (t.spec.name != roomName) continue;
                    for (int k = 0; k < t.spec.sockets.Count; k++)
                    {
                        if (t.spec.sockets[k].sourceIndex != 0) continue;
                        bool isLinked = t.linkTile[k] >= 0;
                        Transform on = instance.Find("S2_Linked"), off = instance.Find("S2_Blocked");
                        if (on == null || off == null || on.gameObject.activeSelf != isLinked || off.gameObject.activeSelf == isLinked) toggleWrong++;
                        if (isLinked) linked++; else blocked++;
                    }
                }
                Check(wrongHeight == 0 && upperTiles > 0, $"3D 씬: 위층 조각이 층 높이({levelHeight:0.#} m)만큼 올라가 놓인다 (위층 조각 {upperTiles}개, 시드 {sceneSeed})");
                Check(toggleWrong == 0 && linked + blocked > 0,
                    $"3D 씬: 소켓이 이어지면 \"이어졌을 때 켤 것\"만, 막히면 \"막혔을 때 켤 것\"만 켜진다 (이어진 곳 {linked}, 막힌 곳 {blocked})");
            });
        }

        // ───────── 미리보기: 여러 시드 통계 ─────────

        static void SurveyTests(DungeonGenSettings s, DungeonDefinition dungeon)
        {
            DungeonLayoutSource source = DungeonLayoutSource.Build(dungeon, s);
            LayoutSurvey survey = LayoutSurvey.Run(source.spec, 1, 20);
            Check(survey.seedCount == 20 && survey.okCount == 20, $"여러 시드 통계: 시드 20개를 계산하고 모두 규칙을 지킨다 ({survey.okCount}/{survey.seedCount})");
            Check(survey.tileSeeds.Length == source.tilePrefabs.Count, $"여러 시드 통계: 조각마다 놓인 횟수를 센다 ({survey.tileSeeds.Length}개)");

            long placed = 0, direct = 0;
            foreach (int n in survey.tilePlacements) placed += n;
            int min = int.MaxValue, max = 0;
            for (int seed = 1; seed <= 20; seed++)
            {
                int count = LayoutGenerator.Generate(source.spec, seed).tiles.Count;
                direct += count;
                min = Mathf.Min(min, count);
                max = Mathf.Max(max, count);
            }
            Check(placed == direct && survey.tilesMin == min && survey.tilesMax == max,
                $"여러 시드 통계: 하나씩 계산한 것과 조각 수가 같다 (모두 {placed}개, {min} ~ {max})");

            int startId = source.tilePrefabs.FindIndex(t => t != null && t.kind == TileKind.Start);
            Check(startId >= 0 && survey.tileSeeds[startId] == 20, "여러 시드 통계: 시작 조각은 모든 시드에서 놓인다");

            LayoutSurvey stopped = LayoutSurvey.Run(source.spec, 1, 20, (done, total) => done < 3);
            Check(stopped.cancelled && stopped.seedCount == 3, "여러 시드 통계: 도중에 멈출 수 있다");

            // 미리보기의 주 경로 선: 이웃한 조각이 실제로 이어져 있고, 목표가 있는 경로는 목표에서 끝난다
            int paths = 0, broken = 0, missedGoal = 0;
            var onPath = new List<PlacedTile>();
            for (int seed = 1; seed <= 20; seed++)
            {
                LayoutResult result = LayoutGenerator.Generate(source.spec, seed);
                for (int p = 0; p < result.MainPathCount; p++)
                {
                    result.MainPathTiles(p, onPath);
                    if (onPath.Count == 0) continue;
                    paths++;
                    if (onPath[0].role != TileRole.Start) broken++;
                    for (int i = 1; i < onPath.Count; i++)
                        if (onPath[i - 1].SocketTo(onPath[i]) < 0) broken++;
                    bool hasGoal = result.tiles.Exists(t => t.role == TileRole.Goal && t.pathIndex == p);
                    if (hasGoal && onPath[onPath.Count - 1].role != TileRole.Goal) missedGoal++;
                }
            }
            Check(paths > 0 && broken == 0 && missedGoal == 0,
                $"미리보기의 주 경로 선: 시작에서 이어진 조각만 지나 목표까지 간다 (경로 {paths}개, 끊긴 곳 {broken}, 목표에 못 간 경로 {missedGoal})");
        }

        // ───────── 조각 설명 ─────────

        static void DescriptionTests(DungeonGenSettings s, ZoneDefinition zone, SocketType door, SocketType entrance)
        {
            var f = new Vector2Int(1, 2);
            DungeonTile tile = TileFactory.Create(new TileCreateOptions
            {
                zone = zone, kind = TileKind.Room, footprint = f, description = "  선반이 늘어선 방\r\n둘째 줄  ",
                sockets = TileFactory.DefaultSlots(TileKind.Room, f, door, entrance),
            });
            if (tile == null) { Fail("조각 설명: 조각을 만들지 못했다"); return; }
            held.Add(tile);
            string path = AssetDatabase.GetAssetPath(tile);
            Check(tile.description == "선반이 늘어선 방\n둘째 줄", "조각 설명: 만들 때 적은 설명이 다듬어져 저장된다 (앞뒤 빈칸, 줄바꿈)");

            Check(TileFactory.SetDescription(tile, "바꾼 설명"), "조각 설명: 설명을 바꾼다");
            DungeonTile saved = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<DungeonTile>();
            Check(saved != null && saved.description == "바꾼 설명", "조각 설명: 바꾼 설명이 프리팹 파일에 저장된다");
            Check(File.ReadAllText(path).Contains("description:"), "조각 설명: 프리팹 파일에 설명 칸이 있다");
            Check(!TileFactory.SetDescription(saved, "바꾼 설명"), "조각 설명: 같은 글이면 저장하지 않는다");

            TileFactory.SetDescription(saved, new string('가', TileFactory.DescriptionMaxLength + 50));
            saved = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<DungeonTile>();
            Check(saved.description.Length == TileFactory.DescriptionMaxLength, $"조각 설명: {TileFactory.DescriptionMaxLength}자를 넘으면 자른다");

            Check(TileFactory.SetDescription(saved, null), "조각 설명: 비울 수 있다");
            saved = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<DungeonTile>();
            Check(saved.description == "", "조각 설명: 비운 설명이 저장된다");
            Check(!TileValidator.Validate(saved).Exists(i => i.level == IssueLevel.Error), "조각 설명: 설명을 바꿔도 조각 검사는 그대로 통과한다");

            // 설명은 생성 결과를 바꾸지 않는다. 점검용 조각은 여기서 지운다 (뒤의 점검이 조각 수를 센다)
            Check(DungeonGenProject.DeleteTile(saved), "조각 설명: 점검용 조각을 지운다");
        }

        /// <summary>
        /// 조각 형식(2): 층 수, 겉 크기 바꾸기, 새 속성 값, 겸용 소켓, 옛 형식 갱신, 이름 바꾸기.
        /// 관리 창의 "선택한 조각", "선택한 소켓"이 부르는 것과 같은 함수를 쓴다. 만든 조각은 끝에서 지운다 (뒤의 점검이 조각 수를 센다).
        /// </summary>
        static void FormatTests(DungeonGenSettings s, ZoneDefinition zone, SocketType door, SocketType entrance)
        {
            // 만들기: 자주 쓰는 크기가 아닌 겉 크기와 층 수
            var f = new Vector2Int(3, 4);
            DungeonTile tile = TileFactory.Create(new TileCreateOptions
            {
                zone = zone, kind = TileKind.Room, footprint = f, levels = 2, ceiling = true,
                sockets = TileFactory.DefaultSlots(TileKind.Room, f, door, entrance),
            });
            if (tile == null) { Fail("조각 형식: 조각을 만들지 못했다"); return; }
            held.Add(tile);
            string path = AssetDatabase.GetAssetPath(tile);
            Check(tile.formatVersion == DungeonTile.CurrentFormat && !tile.IsOldFormat, $"조각 형식: 새로 만든 조각은 지금 형식이다 ({tile.formatVersion})");
            Check(tile.levels == 2 && tile.footprint == f, "조각 형식: 직접 적은 겉 크기(3x4)와 층 수 2로 만든다");
            ExpectClean(tile, "조각 형식: 방 3x4, 2층");
            bool measured = TileValidator.TryContentBounds(tile.transform, out Bounds b);
            Check(measured && Mathf.Abs(b.max.y - TileFactory.WallTop(s, 2)) < 0.01f && b.max.y <= 2 * s.levelHeight + 0.001f,
                $"층 수: 2층 조각의 벽은 두 층 높이다 ({b.max.y:0.##} m)");

            // 층 수 바꾸기
            bool raised = TileFactory.SetLevels(tile, 3, out string error);
            tile = Reload(tile, path);
            measured = TileValidator.TryContentBounds(tile.transform, out b);
            Check(raised && tile.levels == 3 && measured && Mathf.Abs(b.max.y - TileFactory.WallTop(s, 3)) < 0.01f, $"층 수: 3층으로 늘리면 벽이 새 높이에 맞춰진다 ({b.max.y:0.##} m)");
            Transform ceiling = tile.transform.Find(TileFactory.GeometryName + "/" + TileFactory.CeilingName);
            float wallTop = TileFactory.WallTop(s, 3);
            Check(ceiling != null && ceiling.localPosition.y < wallTop && ceiling.localPosition.y > wallTop - 1f, "층 수: 천장이 새 높이 바로 아래로 옮겨진다");
            ExpectNoErrors(TileValidator.Validate(tile), "층 수: 3층으로 바꾼 뒤 조각 검사");
            int top = TileFactory.AddSocket(tile, door, TileEdge.South, 2);
            tile = Reload(tile, path);
            Check(top >= 0 && TileFactory.TopSocketLevel(tile, s) == 2, "층 수: 3층 조각의 층 2에 소켓을 놓는다");
            Check(!TileFactory.SetLevels(tile, 2, out error) && error != null && error.Contains("소켓"), "층 수: 소켓이 놓인 층보다 작게는 줄이지 못하고 까닭을 알린다");
            tile = Reload(tile, path);
            Check(tile.levels == 3, "층 수: 줄이지 못하면 그대로 둔다");

            // 높이 검사: 층 수보다 높은 내용
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var inner = contents.GetComponent<DungeonTile>();
                inner.levels = 1;
                ExpectError(inner, "높습니다", "높이 검사: 내용이 층 수보다 높으면 오류");
                ExpectError(inner, "조각의 층 수는", "높이 검사: 소켓이 층 수 밖의 층에 있으면 오류");
                inner.levels = 3;
                Transform floor = contents.transform.Find(TileFactory.GeometryName + "/Floor");
                Vector3 at = floor.localPosition;
                floor.localPosition = at + Vector3.down * 1f;
                ExpectError(inner, "바닥 판 아래", "높이 검사: 내용이 바닥 판 아래로 내려가면 오류");
                floor.localPosition = at;
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }

            // 속성 값
            bool set = TileFactory.SetValues(tile, "점검", t =>
            {
                t.chance = 2.5f; t.minCount = 1; t.maxCount = 3; t.levelRule = TileLevelRule.TopOnly; t.needEmptyAbove = true;
                t.minDistanceFromStart = 2; t.noRepeatSelf = true; t.minOpenSockets = 2; t.maxOpenSockets = 5;
                t.tags = TileFactory.ParseTags(" 넓음, 어두움 ,넓음,, ");
            });
            tile = Reload(tile, path);
            Check(set && Mathf.Approximately(tile.chance, 2.5f) && tile.minCount == 1 && tile.maxCount == 3 && tile.levelRule == TileLevelRule.TopOnly
                && tile.needEmptyAbove && tile.minDistanceFromStart == 2 && tile.noRepeatSelf && tile.minOpenSockets == 2 && tile.maxOpenSockets == 5,
                "속성: 확률, 개수, 층 조건, 거리, 열리는 소켓 수가 프리팹 파일에 저장된다");
            Check(tile.tags.Count == 2 && tile.HasTag("넓음") && tile.HasTag("어두움"), $"속성: 이름표는 빈 것과 겹치는 것을 빼고 저장된다 ({string.Join(", ", tile.tags)})");
            Check(File.ReadAllText(path).Contains("chance: 2.5") && File.ReadAllText(path).Contains("formatVersion: " + DungeonTile.CurrentFormat), "속성: 프리팹 파일에 확률과 형식 번호가 적힌다");
            Check(!tile.OncePerDungeon, "속성: 최대 개수 3은 \"한 번만\"이 아니다");
            ExpectNoErrors(TileValidator.Validate(tile), "속성: 값을 채운 뒤 조각 검사");
            TileFactory.SetValues(tile, "점검", t => { t.minCount = 5; t.maxCount = 3; });
            tile = Reload(tile, path);
            ExpectError(tile, "최소 개수", "속성: 최소 개수가 최대 개수보다 크면 오류");
            TileFactory.SetValues(tile, "점검", t => { t.minCount = 0; t.maxCount = 1; t.minOpenSockets = 99; });
            tile = Reload(tile, path);
            Check(tile.OncePerDungeon, "속성: 최대 개수 1은 \"한 번만\"이다");
            ExpectError(tile, "열리는 소켓 수의 최소", "속성: 열리는 소켓 수의 최소가 소켓 수보다 크면 오류");
            TileFactory.SetValues(tile, "점검", t => { t.minOpenSockets = 0; t.maxOpenSockets = 0; t.maxCount = 0; });
            tile = Reload(tile, path);

            // 겸용 소켓과 소켓의 값. 역할(연결, 출입구, 겸용)은 소켓을 만들 때 소켓 유형에 정한다
            SocketType dualType = DungeonGenProject.CreateSocket("검사 겸용 소켓", DualSocketCode, SocketKind.Connect, 2f, 2.6f, new Color(1f, 0.4f, 1f, 0.4f), null, true);
            Check(dualType != null && dualType.kind == SocketKind.Connect && dualType.IsDual && dualType.IsConnect && dualType.IsEntrance,
                "겸용 소켓: 연결과 출입구를 모두 켠 소켓이 만들어진다");
            Check(dualType != null && File.ReadAllText(AssetDatabase.GetAssetPath(dualType)).Contains("alsoEntrance: 1"), "겸용 소켓: 소켓 파일에 겸용이 적힌다");
            Check(door.IsConnect && !door.IsEntrance && !door.IsDual && entrance.IsEntrance && !entrance.IsConnect && !entrance.IsDual,
                "겸용 소켓: 연결 소켓과 출입 소켓은 한 가지 역할만 한다");
            // 출입구로 쓰이는 소켓도 구역 그룹에 둘 수 있다 (중개 방과 그 구역의 입구 방 사이에 쓴다)
            SocketType zoneDual = DungeonGenProject.CreateSocket("검사 겸용 구역", DualSocketCode + "Zone", SocketKind.Connect, 2f, 2.6f, Color.magenta, zone, true);
            Check(zoneDual != null && zoneDual.IsDual && DungeonGenProject.SocketZone(zoneDual) == zone, "겸용 소켓: 구역 그룹으로도 만들 수 있다");
            Check(zoneDual != null && DungeonGenProject.DeleteSocket(zoneDual), "겸용 소켓: 구역 그룹의 겸용 소켓을 지운다");
            Check(DungeonGenProject.CanMoveSocket(dualType, zone, out _), "겸용 소켓: 쓰는 조각이 없으면 구역 그룹으로 옮길 수 있다");

            bool swapped = TileFactory.ChangeSocketType(tile, 0, dualType);
            bool valued = TileFactory.SetSocketValues(tile, 0, "점검", (t, so) =>
            {
                so.overrideChance = true; so.chance = 0.25f; so.required = true; so.use = SocketUse.NotOnMainPath;
                Transform target = t.transform.Find(TileFactory.GeometryName + "/Floor");
                if (target != null) so.showWhenLinked.Add(target.gameObject);
            });
            tile = Reload(tile, path);
            TileSocket first = tile.Sockets[0];
            Check(swapped && valued && first.type == dualType && first.IsDual && first.ActsAsConnect && first.ActsAsEntrance && first.EntranceType == dualType,
                "겸용 소켓: 조각에 놓으면 연결 소켓이면서 출입구로도 쓰인다");
            Check(Mathf.Approximately(first.Chance, 0.25f) && first.required && first.use == SocketUse.NotOnMainPath, "소켓 속성: 확률, 필수 연결, 쓰임 제한이 저장된다");
            Check(first.showWhenLinked.Count == 1 && TileFactory.PathInTile(tile, first.showWhenLinked[0].transform) == TileFactory.GeometryName + "/Floor",
                "소켓 속성: 이어졌을 때 켤 물체가 조각 안의 물체로 저장된다");
            Check(TileFactory.ToggleCandidates(tile).Contains(TileFactory.GeometryName + "/Floor"), "소켓 속성: 켤 물체의 후보에 조각 안의 물체가 나온다");
            ExpectNoErrors(TileValidator.Validate(tile), "겸용 소켓: 방 조각에 두어도 오류가 아니다");
            Check(!tile.Sockets[1].IsDual && !tile.Sockets[1].ActsAsEntrance && tile.Sockets[1].EntranceType == null
                && !tile.Sockets[1].overrideChance && Mathf.Approximately(tile.Sockets[1].Chance, door.defaultChance), "소켓 속성: 다른 소켓은 그대로다 (연결 소켓, 소켓의 기본 확률)");
            bool back = TileFactory.ChangeSocketType(tile, 0, door);
            tile = Reload(tile, path);
            Check(back && !tile.Sockets[0].IsDual && tile.Sockets[0].required && Mathf.Approximately(tile.Sockets[0].Chance, 0.25f),
                "겸용 소켓: 연결 소켓으로 바꾸면 겸용이 아니고, 소켓마다 정한 값은 남는다");
            Check(dualType != null && DungeonGenProject.DeleteSocket(dualType), "겸용 소켓: 쓰는 조각이 없으면 지워진다");

            // 소켓(유형)의 값 검사. 함께 쓰는 소켓 파일은 저장하지 않고 값만 잠깐 바꿔 본다
            int minLinks = door.minLinks, maxLinks = door.maxLinks;
            try
            {
                door.minLinks = 3; door.maxLinks = 1;
                Check(TileValidator.ValidateSocket(door).Exists(i => i.level == IssueLevel.Error && i.message.Contains("이어지는 수")), "소켓 속성: 던전에서 이어지는 수의 최소가 최대보다 크면 오류");
            }
            finally { door.minLinks = minLinks; door.maxLinks = maxLinks; }

            // 겉 크기 바꾸기
            var small = new Vector2Int(2, 2);
            DungeonTile sized = TileFactory.Create(new TileCreateOptions
            {
                zone = zone, kind = TileKind.Room, footprint = small, ceiling = true,
                sockets = TileFactory.DefaultSlots(TileKind.Room, small, door, entrance),
            });
            if (sized != null)
            {
                held.Add(sized);
                string sizedPath = AssetDatabase.GetAssetPath(sized);
                int socketCount = sized.Sockets.Length;
                ResizeResult grown = TileFactory.SetFootprint(sized, new Vector2Int(3, 2));
                sized = Reload(sized, sizedPath);
                Check(grown.changed && grown.rebuilt && grown.strandedSockets == 0 && grown.movedSockets >= 2 && sized.footprint == new Vector2Int(3, 2) && sized.Sockets.Length == socketCount,
                    $"겉 크기 바꾸기: 2x2를 3x2로 늘리면 동쪽 벽의 소켓이 새 벽으로 따라간다 (옮긴 소켓 {grown.movedSockets}개)");
                ExpectNoErrors(TileValidator.Validate(sized), "겉 크기 바꾸기: 늘린 뒤 조각 검사");
                measured = TileValidator.TryContentBounds(sized.transform, out b);
                Check(measured && Mathf.Abs(b.max.x - 3 * s.cellSize) < 0.01f && Mathf.Abs(b.min.x) < 0.01f, $"겉 크기 바꾸기: 툴이 만든 바닥과 벽이 새 크기에 맞춰진다 ({b.min.x:0.##} ~ {b.max.x:0.##} m)");
                ResizeResult shrunk = TileFactory.SetFootprint(sized, new Vector2Int(1, 2));
                sized = Reload(sized, sizedPath);
                Check(shrunk.changed && shrunk.strandedSockets == 2 && sized.Sockets.Length == socketCount,
                    $"겉 크기 바꾸기: 줄여서 들어가지 않는 소켓은 지우지 않고 수를 알린다 (남은 소켓 {shrunk.strandedSockets}개)");
                Check(TileValidator.Validate(sized).Exists(i => i.level == IssueLevel.Error), "겉 크기 바꾸기: 들어가지 않는 소켓은 조각 검사가 오류로 알린다");
                Check(!TileFactory.SetFootprint(sized, new Vector2Int(1, 2)).changed, "겉 크기 바꾸기: 같은 크기면 아무것도 하지 않는다");

                // 옛 형식으로 되돌려 놓고 갱신한다 (형식 번호가 없던 때의 조각: 형식 0, "한 번만")
                contents = PrefabUtility.LoadPrefabContents(sizedPath);
                try
                {
                    var inner = contents.GetComponent<DungeonTile>();
                    inner.formatVersion = 0;
                    inner.levels = 1;
                    inner.maxCount = 0;
                    inner.oncePerDungeon = true;
                    PrefabUtility.SaveAsPrefabAsset(contents, sizedPath);
                }
                finally { PrefabUtility.UnloadPrefabContents(contents); }
                sized = Reload(sized, sizedPath);
                Check(sized.IsOldFormat && sized.OncePerDungeon && TileFactory.CountOldFormat(zone) == 1, "옛 형식: 형식 번호가 없는 조각을 옛 형식으로 알아본다 (\"한 번만\"은 그대로 따른다)");
                ExpectIssue(sized, IssueLevel.Warning, "옛 형식", "옛 형식: 조각 검사가 경고로 알린다");
                Check(!TileFactory.SetValues(sized, "점검", t => t.chance = 3f) && !TileFactory.SetLevels(sized, 2, out error) && !TileFactory.SetFootprint(sized, new Vector2Int(2, 2)).changed,
                    "옛 형식: 갱신하기 전에는 새 속성, 층 수, 겉 크기를 고치지 않는다");
                List<string> notes = TileFactory.UpgradeZone(zone);
                sized = Reload(sized, sizedPath);
                Check(notes.Count == 1 && notes[0].StartsWith(sized.name) && !sized.IsOldFormat && sized.formatVersion == DungeonTile.CurrentFormat && TileFactory.CountOldFormat(zone) == 0,
                    "조각 형식 갱신: 구역의 옛 형식 조각을 지금 형식으로 옮긴다" + (notes.Count > 0 ? " (" + notes[0] + ")" : ""));
                Check(sized.maxCount == 1 && !sized.oncePerDungeon && sized.OncePerDungeon && sized.levels == 1, $"조각 형식 갱신: \"한 번만\"은 최대 개수 1로 옮기고 층 수를 재서 채운다 (층 수 {sized.levels})");
                Check(!TileFactory.UpgradeFormat(sized, out string again), "조각 형식 갱신: 이미 지금 형식이면 아무것도 하지 않는다");

                // 이름 바꾸기
                string guid = AssetDatabase.AssetPathToGUID(sizedPath);
                Check(!DungeonGenProject.CanRenameTile(sized, "한글 이름", out string why) && why.Contains("영문"), "이름 바꾸기: 파일 이름에는 영문, 숫자, 밑줄, 붙임표만 쓴다");
                Check(!DungeonGenProject.CanRenameTile(sized, sized.name, out why) && !DungeonGenProject.CanRenameTile(sized, "", out why), "이름 바꾸기: 같은 이름과 빈 이름은 받지 않는다");
                Check(!DungeonGenProject.CanRenameTile(sized, tile.name, out why) && why.Contains("이미"), "이름 바꾸기: 같은 폴더에 있는 이름은 받지 않는다");
                bool renamed = DungeonGenProject.RenameTile(sized, "VBase_Renamed_Room-01", out error);
                string renamedPath = AssetDatabase.GUIDToAssetPath(guid);
                sized = Reload(sized, renamedPath);
                Check(renamed && renamedPath.EndsWith("/VBase_Renamed_Room-01.prefab") && sized != null && sized.name == "VBase_Renamed_Room-01" && !File.Exists(sizedPath),
                    "이름 바꾸기: 프리팹 파일의 이름을 바꾼다" + (error != null ? " (" + error + ")" : ""));
                Check(sized != null && zone.FindEntry(sized) != null, "이름 바꾸기: 구역의 조각 목록은 그대로 그 조각을 가리킨다 (GUID 유지)");
                if (sized != null) Check(DungeonGenProject.DeleteTile(sized), "조각 형식: 점검용 조각을 지운다 (이름을 바꾼 것)");
            }

            Check(DungeonGenWindow.CountText(0, 0) == "–" && DungeonGenWindow.CountText(0, 3) == "0~3" && DungeonGenWindow.CountText(2, 0) == "2~" && DungeonGenWindow.CountText(1, 1) == "1",
                "조각 표: 개수 칸은 제한 없음, 최대만, 최소만, 같은 값을 짧게 적는다");
            tile = Reload(tile, path);
            Check(DungeonGenProject.DeleteTile(tile), "조각 형식: 점검용 조각을 지운다");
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
        static void SceneTests(DungeonDefinition dungeon, string tempAssets, string label, string[] tilePrefixes,
            int seed = 1, System.Action<GeneratedDungeon, LayoutResult> extra = null)
        {
            Scene previous = SceneManager.GetActiveScene();
            bool additive = !Application.isBatchMode;
            if (additive && string.IsNullOrEmpty(previous.path))
            {
                report.AppendLine("  건너뜀  " + label + "씬에 놓기 (지금 열린 씬이 저장되지 않은 새 씬이라 옆에 시험 씬을 열 수 없다. 씬을 저장한 뒤 다시 돌린다)");
                return;
            }
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, additive ? NewSceneMode.Additive : NewSceneMode.Single);
            try
            {
                DungeonGenProject.EnsureFolder(tempAssets);
                string scenePath = tempAssets + "/VerifyScene.unity";
                EditorSceneManager.SaveScene(scene, scenePath);

                GeneratedDungeon root = DungeonSceneImport.BuildInto(scene, dungeon, seed, true, out LayoutResult result, out string error);
                Check(root != null, label + "씬에 던전을 만든다" + (root == null ? " (" + error + ")" : ""));
                if (root == null) return;
                Check(root.gameObject.scene == scene && root.transform.childCount == result.tiles.Count, label + $"배치의 조각이 전부 고른 씬에 놓인다 ({result.tiles.Count}개)");

                int apart = 0;
                foreach (LayoutConnection c in result.connections)
                {
                    Transform a = SocketOf(root, result, c.tileA, c.socketA).transform, b = SocketOf(root, result, c.tileB, c.socketB).transform;
                    if (Vector3.Distance(a.position, b.position) > 0.01f || Vector3.Dot(a.forward, b.forward) > -0.99f) apart++;
                }
                Check(apart == 0, label + $"이어진 소켓 {result.connections.Count}쌍이 실제로 같은 자리에서 마주 본다" + (apart > 0 ? $" (어긋난 것 {apart}쌍)" : ""));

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
                Check(open == blocked && wronglyBlocked == 0, label + $"이어지지 않은 소켓 {open}곳에만 막음이 놓인다");
                Check(visible == 0, label + "소켓의 반투명 상자는 만든 맵에서 보이지 않는다");
                Check(!scene.isDirty, label + "던전을 만들어도 씬이 고친 것으로 표시되지 않는다");
                extra?.Invoke(root, result);

                // 다른 것을 고쳐 씬을 저장해도 만든 던전은 씬 파일에 들어가지 않아야 한다
                SceneManager.SetActiveScene(scene);
                new GameObject("VerifyKeep");
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                string text = File.ReadAllText(scenePath);
                bool leaked = false;
                foreach (string prefix in tilePrefixes) leaked |= text.Contains(prefix);
                Check(text.Contains("VerifyKeep") && !leaked, label + "씬을 저장해도 만든 던전은 씬 파일에 들어가지 않는다");
                Check(DungeonSceneImport.FindRoot(scene) != null, label + "씬을 저장한 뒤에도 만든 던전은 씬에 그대로 보인다");

                DungeonSceneImport.DestroyRoots(scene);
                Check(DungeonSceneImport.FindRoot(scene) == null, label + "지우면 씬에서 사라진다");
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
                // 툴이 만드는 기본 소켓 셋은 경고도 없어야 한다. 팀이 더한 소켓의 경고는 그 소켓의 내용이라 점검의 실패로 세지 않고 적어만 둔다
                List<TileIssue> found = TileValidator.ValidateSocket(socket);
                bool builtIn = DungeonGenProject.SocketZone(socket) == null
                    && (socket.name == "Door" || socket.name == "WidePassage" || socket.name == "ZoneEntrance");
                if (builtIn)
                    ExpectNoProblems(found, $"소켓 \"{socket.Label}\" 검사");
                else
                    ExpectNoErrors(found, $"소켓 \"{socket.Label}\" 검사 (팀이 더한 소켓: 오류만 본다)");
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

                // 벽을 따라간 자리는 자유다 (PM 2026-12-10). 눈금에서 벗어나거나 벽 끝을 넘을 때만 오류
                socket.transform.localPosition = pos + new Vector3(1f, 0f, 0f);
                Check(!TileValidator.Validate(tile).Exists(i => i.level == IssueLevel.Error), "소켓을 벽을 따라 1 m 옮겨도 오류가 아니다");
                ExpectIssue(tile, IssueLevel.Warning, "짝", "칸 변의 가운데가 아닌 소켓에 짝이 없으면 경고");
                socket.transform.localPosition = pos + new Vector3(0.3f, 0f, 0f);
                ExpectError(tile, "간격", "소켓이 눈금에서 벗어나면 오류");
                socket.transform.localPosition = pos + new Vector3(3.5f, 0f, 0f);
                ExpectError(tile, "벽 끝", "소켓이 벽 끝을 넘으면 오류");
                socket.transform.localPosition = pos + new Vector3(0f, 1f, 0f);
                ExpectError(tile, "배수", "소켓을 위로 1 m 올리면 오류");
                socket.transform.localPosition = pos + new Vector3(0f, 0f, 1f);
                ExpectError(tile, "테두리", "소켓을 안쪽으로 1 m 옮기면 오류");
                socket.transform.localPosition = pos;
                socket.transform.localRotation = rot * Quaternion.Euler(0f, 30f, 0f);
                ExpectError(tile, "똑바로", "소켓을 30도 돌리면 오류");

                // 어긋난 소켓을 "소켓 자리 맞추기"로 되돌린다
                socket.transform.localPosition = pos + new Vector3(0.2f, 0.4f, 0.3f);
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
                extra.transform.localPosition = pos + new Vector3(1f, 0f, 0f);
                extra.transform.localRotation = rot;
                ExpectError(tile, "겹칩", "같은 벽, 같은 층에서 소켓이 겹치면 오류");
                Object.DestroyImmediate(extra);

                tile.kind = TileKind.Start;
                ExpectError(tile, "플레이어 시작", "시작 조각에 플레이어 시작 표식이 없으면 오류");
                tile.kind = TileKind.DeadEnd;
                // 겉 크기는 칸 단위로 자유다 (PM 2026-12-11). 한 변의 상한만 본다
                tile.footprint = new Vector2Int(1, 3);
                Check(!TileValidator.Validate(tile).Exists(i => i.message.Contains("겉 크기는")), "자주 쓰는 크기가 아닌 겉 크기(1x3)도 오류가 아니다");
                tile.footprint = new Vector2Int(1, TileFactory.MaxFootprint + 1);
                ExpectError(tile, "칸을 넘을 수 없", $"겉 크기의 한 변이 {TileFactory.MaxFootprint}칸을 넘으면 오류");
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

        static DungeonTile Reload(DungeonTile tile, string path)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            return go != null ? go.GetComponent<DungeonTile>() : null;
        }

        static int IndexOf(DungeonTile tile, string socketName)
        {
            TileSocket[] sockets = tile.Sockets;
            for (int i = 0; i < sockets.Length; i++)
                if (sockets[i].name == socketName) return i;
            return -1;
        }

        static bool At(DungeonGenSettings s, DungeonTile tile, int index, TileEdge edge, float along, int level)
        {
            TileSocket[] sockets = tile.Sockets;
            if (index < 0 || index >= sockets.Length) return false;
            return TileFactory.TryReadPlace(tile, sockets[index], s.levelHeight, out TileEdge e, out float a, out int l)
                && e == edge && Mathf.Abs(a - along) < 0.001f && l == level;
        }

        /// <summary>만든 조각 고치기: 소켓 옮기기, 더하기, 벽 다시 만들기, 조각 삭제. 관리 창의 미리보기와 표가 부르는 것과 같은 함수를 쓴다.</summary>
        static void EditTests(DungeonGenSettings s, ZoneDefinition zone, ZoneDefinition otherZone, SocketType door, SocketType entrance)
        {
            DungeonTile room = Make(zone, TileKind.Room, new Vector2Int(1, 2), door, entrance, false);
            if (room == null) return;
            string path = AssetDatabase.GetAssetPath(room);
            int south = IndexOf(room, "Socket_S0"), north = IndexOf(room, "Socket_N0");
            int count = room.Sockets.Length;

            // 옮기기 (프리팹 에셋을 바로 고친다)
            bool moved = TileFactory.MoveSocket(room, south, TileEdge.South, 2.7f, 0);
            room = Reload(room, path);
            Check(moved && At(s, room, south, TileEdge.South, 2.5f, 0), "소켓 옮기기: 벽을 따라 옮기고 눈금에 맞춘다 (2.7 m 를 넣으면 2.5 m)");
            Check(!TileValidator.Validate(room).Exists(i => i.level == IssueLevel.Error), "소켓 옮기기: 옮긴 뒤 오류가 없다");
            ExpectIssue(room, IssueLevel.Warning, "콜라이더", "소켓 옮기기: 벽을 다시 만들기 전에는 소켓 앞이 막혔다고 알린다");
            ExpectIssue(room, IssueLevel.Warning, "짝", "소켓 옮기기: 맞은편에 같은 자리의 소켓이 없으면 짝이 없다고 알린다");

            TileFactory.MoveSocket(room, north, TileEdge.North, 2.5f, 0);
            room = Reload(room, path);
            Check(!TileValidator.Validate(room).Exists(i => i.message.Contains("짝")), "소켓 옮기기: 맞은편 벽의 같은 자리에 소켓이 있으면 짝이 된다");

            Check(!TileFactory.MoveSocket(room, south, TileEdge.East, 4f, 0), "소켓 옮기기: 다른 소켓과 겹치는 자리로는 옮기지 않는다");
            room = Reload(room, path);
            Check(At(s, room, south, TileEdge.South, 2.5f, 0), "소켓 옮기기: 옮기지 못하면 제자리에 둔다");

            TileFactory.MoveSocket(room, south, TileEdge.South, 0.1f, 0);
            room = Reload(room, path);
            Check(At(s, room, south, TileEdge.South, 1.5f, 0), "소켓 옮기기: 벽 끝에서 벽 두께만큼 띄운다 (0.1 m 를 넣으면 1.5 m)");
            TileFactory.MoveSocket(room, south, TileEdge.South, 2.5f, 0);
            room = Reload(room, path);

            // 다른 벽, 다른 층으로. 한 층짜리 조각에서는 위층에 놓지 못하고, 층 수를 늘린 뒤에 놓는다
            int west = IndexOf(room, "Socket_W1");
            Check(room.levels == 1 && !TileFactory.MoveSocket(room, west, TileEdge.West, 10.5f, 1) && TileFactory.AddSocket(room, door, TileEdge.South, 1) < 0,
                "층 수: 한 층짜리 조각에서는 소켓을 위층에 놓지 못한다");
            room = Reload(room, path);
            bool raised = TileFactory.SetLevels(room, 2, out string levelError);
            room = Reload(room, path);
            Check(raised && room.levels == 2, "층 수: 2층으로 늘린다" + (levelError != null ? " (" + levelError + ")" : ""));
            TileFactory.MoveSocket(room, west, TileEdge.West, 10.5f, 1);
            room = Reload(room, path);
            Check(At(s, room, west, TileEdge.West, 10.5f, 1) && room.Sockets[west].name == "Socket_W1_L1", "소켓 옮기기: 층을 바꾸면 높이와 이름이 따라 바뀐다 (" + room.Sockets[west].name + ")");

            // 더하기
            int added = TileFactory.AddSocket(room, door, TileEdge.South, 1);
            room = Reload(room, path);
            Check(added >= 0 && room.Sockets.Length == count + 1 && At(s, room, added, TileEdge.South, 4f, 1), "소켓 추가: 빈 자리 중 칸 변의 가운데에 놓는다 (남쪽, 한 층 위)");
            int crowded = TileFactory.AddSocket(room, door, TileEdge.North, 0);
            room = Reload(room, path);
            Check(crowded >= 0 && !TileValidator.Validate(room).Exists(i => i.message.Contains("겹칩")), "소켓 추가: 이미 소켓이 있는 벽에는 겹치지 않는 자리에 놓는다");

            // 벽 다시 만들기
            Check(TileFactory.CanRebuildWalls(room) && TileFactory.RebuildWalls(room), "벽 다시 만들기: 툴이 만든 둘레 벽을 다시 만든다");
            room = Reload(room, path);
            List<TileIssue> blocked = TileValidator.Validate(room).FindAll(i => i.level == IssueLevel.Error || i.message.Contains("콜라이더"));
            Check(blocked.Count == 0, "벽 다시 만들기: 옮기고 더한 소켓 앞이 모두 뚫린다");
            foreach (TileIssue i in blocked) report.AppendLine("        " + i.level + ": " + i.message);
            Transform geometry = room.transform.Find(TileFactory.GeometryName);
            int landings = 0;
            foreach (Transform child in geometry)
                if (child.name.StartsWith("Landing_")) landings++;
            Check(landings == 2, $"벽 다시 만들기: 위층 소켓 앞에 발판을 만든다 ({landings}곳)");
            Check(TileValidator.TryContentBounds(room.transform, out Bounds b) && b.min.x > -0.01f && b.min.z > -0.01f && b.max.x < 8.01f && b.max.z < 16.01f,
                "벽 다시 만들기: 벽이 겉 크기 안에 선다");
            Check(geometry.Find("Floor") != null, "벽 다시 만들기: 바닥은 그대로 둔다");

            SocketListTests(s, room, path, door);
            room = Reload(room, path);

            // 조각 삭제 (두 구역의 목록에 올라 있는 조각)
            TileFactory.AddToZone(otherZone, room);
            AssetDatabase.SaveAssets();
            int before = zone.tiles.Count, otherBefore = otherZone.tiles.Count;
            bool deleted = DungeonGenProject.DeleteTile(room);
            Check(deleted && AssetDatabase.LoadAssetAtPath<GameObject>(path) == null, "조각 삭제: 프리팹 파일이 휴지통으로 간다");
            Check(zone.tiles.Count == before - 1 && otherZone.tiles.Count == otherBefore - 1
                && !zone.tiles.Exists(e => e == null || e.tile == null) && !otherZone.tiles.Exists(e => e == null || e.tile == null),
                "조각 삭제: 올라 있던 모든 구역의 목록에서 빠지고 빈 줄이 남지 않는다");
        }

        static string Names(DungeonTile tile, int skip)
        {
            var sb = new StringBuilder();
            TileSocket[] sockets = tile.Sockets;
            for (int i = 0; i < sockets.Length; i++)
                if (i != skip) sb.Append(sockets[i].name).Append('|');
            return sb.ToString();
        }

        /// <summary>
        /// 만든 조각의 소켓을 그 자리에 더하고, 유형을 바꾸고, 지운다. 관리 창의 조각 그림이 부르는 것과 같은 함수를 쓴다.
        /// 방 1x2 (8 x 16 m)의 동쪽 벽에는 4 m 와 12 m 에 소켓이 있다. 그 사이 8 m 에서 해 본다.
        /// </summary>
        static void SocketListTests(DungeonGenSettings s, DungeonTile room, string path, SocketType door)
        {
            SocketType wide = FindSocket("WidePassage");
            int count = room.Sockets.Length;
            Check(TileFactory.CanEditSocketList(room), "소켓 고치기: 프리팹 에셋의 소켓은 더하고 지울 수 있다");

            int added = TileFactory.AddSocketAt(room, door, TileEdge.East, 8.2f, 0);
            room = Reload(room, path);
            Check(added >= 0 && room.Sockets.Length == count + 1 && At(s, room, added, TileEdge.East, 8f, 0) && room.Sockets[added].type == door,
                "소켓 고치기: 고른 자리에 소켓을 더하고 눈금에 맞춘다 (동쪽 8.2 m 를 넣으면 8 m)");
            if (added < 0) return;
            Check(TileFactory.AddSocketAt(room, door, TileEdge.East, 8f, 0) < 0 && Reload(room, path).Sockets.Length == count + 1,
                "소켓 고치기: 다른 소켓과 겹치는 자리에는 더하지 않는다");
            room = Reload(room, path);

            // 유형 바꾸기: 좁은 틈에서는 넓은 유형으로 못 바꾼다
            if (wide.width > door.width)
            {
                TileFactory.MoveSocket(room, added, TileEdge.East, 4f + door.width, 0);
                room = Reload(room, path);
                bool refused = !TileFactory.ChangeSocketType(room, added, wide);
                room = Reload(room, path);
                Check(refused && room.Sockets[added].type == door && At(s, room, added, TileEdge.East, 4f + door.width, 0),
                    "소켓 고치기: 넓은 유형으로 바꾸면 옆 소켓과 겹치는 자리에서는 바꾸지 않는다");
                TileFactory.MoveSocket(room, added, TileEdge.East, 8f, 0);
                room = Reload(room, path);
            }

            TileFactory.EditTile(room, (t, undo) => { t.Sockets[added].name = "Socket_Hand"; return true; });
            room = Reload(room, path);
            string others = Names(room, added);
            bool changed = TileFactory.ChangeSocketType(room, added, wide);
            room = Reload(room, path);
            TileSocket now = room.Sockets[added];
            Check(changed && room.Sockets.Length == count + 1 && now.type == wide && At(s, room, added, TileEdge.East, 8f, 0),
                "소켓 고치기: 유형을 바꾸면 같은 자리에 새 유형의 소켓이 놓인다 (문에서 넓은 통로)");
            Check(PrefabUtility.GetCorrespondingObjectFromSource(now.gameObject) == wide.socketPrefab,
                "소켓 고치기: 바꾼 소켓은 새 유형의 소켓 프리팹이다");
            Check(now.name == "Socket_Hand" && Names(room, added) == others, "소켓 고치기: 유형을 바꿔도 목록에서의 순서와 손으로 붙인 이름은 그대로다");
            Check(!TileFactory.ChangeSocketType(room, added, wide), "소켓 고치기: 같은 유형으로는 바꾸지 않는다");
            Check(!TileValidator.Validate(Reload(room, path)).Exists(i => i.level == IssueLevel.Error), "소켓 고치기: 더하고 바꾼 뒤 오류가 없다");
            room = Reload(room, path);

            bool removed = TileFactory.RemoveSocket(room, added);
            room = Reload(room, path);
            Check(removed && room.Sockets.Length == count && Names(room, -1) == others, "소켓 고치기: 소켓을 지우면 그 소켓만 없어진다");
            Check(!TileFactory.RemoveSocket(room, 99), "소켓 고치기: 없는 번호의 소켓은 지우지 않는다");
            room = Reload(room, path);

            // 씬에 놓은 조각(프리팹 인스턴스)에서는 소켓을 더하거나 지우지 않는다
            var placed = (GameObject)PrefabUtility.InstantiatePrefab(room.gameObject);
            try
            {
                placed.hideFlags = HideFlags.HideAndDontSave;
                var tile = placed.GetComponent<DungeonTile>();
                bool refused = !TileFactory.CanEditSocketList(tile) && TileFactory.AddSocketAt(tile, door, TileEdge.East, 8f, 0) < 0
                    && !TileFactory.RemoveSocket(tile, 0) && !TileFactory.ChangeSocketType(tile, 0, wide);
                Check(refused && tile.Sockets.Length == count, "소켓 고치기: 씬에 놓은 조각에서는 소켓을 더하거나 지우거나 바꾸지 않는다");
            }
            finally { Object.DestroyImmediate(placed); }

            DraftTests(s, Reload(room, path), path, door);
        }

        /// <summary>
        /// 편집본: 저장을 눌러야 파일에 적는 소켓 고치기. 관리 창의 조각 그림과 "저장", "되돌리기"가 쓰는 길이다 (PM 2026-12-12).
        /// 편집본을 고치는 동안 프리팹 파일이 그대로인지, 버리면 그대로 남는지, 저장하면 적히는지 본다.
        /// </summary>
        static void DraftTests(DungeonGenSettings s, DungeonTile room, string path, SocketType door)
        {
            int count = room.Sockets.Length;
            string fileBefore = File.ReadAllText(path);
            try
            {
                DungeonTile draft = TileFactory.BeginDraft(room);
                Check(draft != null && draft != room && TileFactory.IsDraft(draft) && !TileFactory.IsDraft(room) && draft.Sockets.Length == count,
                    "편집본: 조각 프리팹의 내용을 따로 열고, 소켓 수가 파일과 같다");
                if (draft == null) return;
                int added = TileFactory.AddSocketAt(draft, door, TileEdge.East, 8f, 0);
                Check(added >= 0 && draft.Sockets.Length == count + 1 && At(s, draft, added, TileEdge.East, 8f, 0), "편집본: 편집본에 소켓을 더한다");
                Check(Reload(room, path).Sockets.Length == count && File.ReadAllText(path) == fileBefore,
                    "편집본: 저장하기 전에는 프리팹 파일이 바뀌지 않는다");
                TileFactory.DropDraft();
                room = Reload(room, path);
                Check(TileFactory.DraftRoot == null && room.Sockets.Length == count && File.ReadAllText(path) == fileBefore,
                    "편집본: 버리면 프리팹 파일은 그대로다 (되돌리기)");

                draft = TileFactory.BeginDraft(room);
                added = draft != null ? TileFactory.AddSocketAt(draft, door, TileEdge.East, 8f, 0) : -1;
                bool moved = added >= 0 && TileFactory.MoveSocket(draft, added, TileEdge.East, 4f + door.width, 0);
                Check(moved && Reload(room, path).Sockets.Length == count && File.ReadAllText(path) == fileBefore,
                    "편집본: 더하고 옮기는 동안에도 프리팹 파일은 그대로다");
                bool saved = TileFactory.SaveDraft(Reload(room, path));
                room = Reload(room, path);
                Check(saved && TileFactory.DraftRoot == null && room.Sockets.Length == count + 1 && added >= 0 && At(s, room, added, TileEdge.East, 4f + door.width, 0),
                    "편집본: 저장하면 더하고 옮긴 소켓이 프리팹 파일에 적힌다");
                Check(added >= 0 && room.Sockets.Length > added && PrefabUtility.GetCorrespondingObjectFromSource(room.Sockets[added].gameObject) == door.socketPrefab,
                    "편집본: 저장한 소켓은 소켓 프리팹과 이어져 있다");
                Check(!TileValidator.Validate(room).Exists(i => i.level == IssueLevel.Error), "편집본: 저장한 뒤 오류가 없다");
                if (added >= 0 && room.Sockets.Length == count + 1) TileFactory.RemoveSocket(room, added);
            }
            finally { TileFactory.DropDraft(); }
        }

        /// <summary>
        /// 모든 소켓이 칸 변의 가운데에서 벗어난 조각들로 던전을 만든다. 옮긴 자리에서도 조각이 서로 만나고, 씬에서 소켓이 정확히 겹치는지 본다.
        /// 소켓을 모두 같은 쪽(-X, -Z)으로 1.5 m 옮기면 마주 보는 소켓끼리 같은 자리가 된다.
        /// </summary>
        static void OffCenterTests(DungeonGenSettings s, SocketType door, SocketType entrance, string tempAssets)
        {
            DungeonDefinition dungeon = DungeonGenProject.CreateDungeon("검사용 던전 (옮긴 소켓)", OffCenterCode);
            ZoneDefinition zone = DungeonGenProject.CreateZone(dungeon, "검사 옮긴 소켓", "VOff", ZoneType.Base, Color.gray);
            held.AddRange(new Object[] { dungeon, zone });
            var made = new List<string>();
            foreach (var spec in new[]
            {
                new KeyValuePair<TileKind, Vector2Int>(TileKind.Start, new Vector2Int(1, 1)),
                new KeyValuePair<TileKind, Vector2Int>(TileKind.Corridor, new Vector2Int(1, 1)),
                new KeyValuePair<TileKind, Vector2Int>(TileKind.Room, new Vector2Int(1, 2)),
                new KeyValuePair<TileKind, Vector2Int>(TileKind.Room, new Vector2Int(2, 2)),
                new KeyValuePair<TileKind, Vector2Int>(TileKind.DeadEnd, new Vector2Int(1, 1)),
            })
            {
                DungeonTile tile = Make(zone, spec.Key, spec.Value, door, entrance, false);
                if (tile == null) return;
                string path = AssetDatabase.GetAssetPath(tile);
                int n = tile.Sockets.Length;
                for (int i = 0; i < n; i++)
                {
                    tile = Reload(tile, path);
                    TileFactory.TryReadPlace(tile, tile.Sockets[i], s.levelHeight, out TileEdge edge, out float along, out int level);
                    TileFactory.MoveSocket(tile, i, edge, along - 1.5f, level);
                }
                TileFactory.RebuildWalls(Reload(tile, path));
                made.Add(path);
            }
            foreach (string path in made)
                ExpectClean(Reload(null, path), "옮긴 소켓 조각 " + System.IO.Path.GetFileNameWithoutExtension(path));

            DungeonLayoutSource source = DungeonLayoutSource.Build(dungeon, s);
            Check(source.notes.Count == 0, "옮긴 소켓: 생성기가 소켓을 전부 읽는다" + (source.notes.Count > 0 ? " (" + source.notes[0] + ")" : ""));
            int ok = 0, links = 0, fewest = int.MaxValue;
            string firstProblem = "";
            for (int seed = 1; seed <= 20; seed++)
            {
                LayoutResult r = LayoutGenerator.Generate(source.spec, seed);
                if (r.Ok) ok++;
                else if (firstProblem.Length == 0) firstProblem = $" (시드 {seed}: {(r.problems.Count > 0 ? r.problems[0] : "조각 없음")})";
                links += r.connections.Count;
                fewest = Mathf.Min(fewest, r.tiles.Count);
            }
            Check(ok == 20, $"옮긴 소켓: 시드 20개가 모두 규칙을 지킨 배치가 된다 ({ok}개)" + firstProblem);
            Check(fewest >= 4 && links > 0, $"옮긴 소켓: 조각이 옮긴 자리에서 서로 이어진다 (가장 적은 배치도 조각 {fewest}개, 이은 곳 모두 {links}곳)");
            SceneTests(dungeon, tempAssets, "옮긴 소켓: ", new[] { "VOff_" });
        }

        /// <summary>
        /// 던전 삭제. 관리 창의 "던전 삭제"가 부르는 것과 같은 함수를 쓴다.
        /// 지울 던전을 따로 만들고, 남을 던전(keep)의 구역이 그 던전의 조각과 구역을 쓰게 해 둔 뒤 지운다.
        /// </summary>
        /// <summary>
        /// 에디터가 켜진 채로 조각을 받아 온(pull) 상황을 흉내 낸다: 새 GUID 의 조각 프리팹과 그것을 가리키도록 바뀐 구역 설정이
        /// 에디터 밖에서 한꺼번에 들어온다. 그 뒤 조각 표에 빈 줄("(삭제된 조각)")이 남지 않는지 본다.
        /// </summary>
        static void PulledTileTests(SocketType door, SocketType entrance)
        {
            DungeonDefinition dungeon = DungeonGenProject.CreateDungeon("검사용 받은 던전", PullCode);
            ZoneDefinition zone = DungeonGenProject.CreateZone(dungeon, "받은 구역", "VPull", ZoneType.Base, Color.gray);
            DungeonTile tile = Make(zone, TileKind.Room, new Vector2Int(1, 1), door, entrance, false);
            if (tile == null) return;
            AssetDatabase.SaveAssets();

            string zonePath = AssetDatabase.GetAssetPath(zone), tilePath = AssetDatabase.GetAssetPath(tile);
            string oldGuid = AssetDatabase.AssetPathToGUID(tilePath), newGuid = System.Guid.NewGuid().ToString("N");
            string zoneText = File.ReadAllText(zonePath), metaText = File.ReadAllText(tilePath + ".meta");
            if (zone.tiles.Count != 1 || !zoneText.Contains(oldGuid) || !metaText.Contains(oldGuid))
            {
                Fail("받은 조각: 점검을 준비하지 못했다 (구역 설정이나 .meta 에 조각의 GUID 가 없다)");
                return;
            }
            string pulledPath = Path.GetDirectoryName(tilePath).Replace('\\', '/') + "/VPull_Pulled_Room_1x1.prefab";
            string pulledZoneText = zoneText.Replace(oldGuid, newGuid);

            bool auto = ZoneTileLinkRepair.Auto;
            ZoneTileLinkRepair.Auto = false;
            try
            {
                // 에디터 밖에서 들어오는 것처럼 파일로 쓴다: 새 프리팹(.meta 포함)과 그것을 가리키는 구역 설정
                File.WriteAllBytes(pulledPath, File.ReadAllBytes(tilePath));
                File.WriteAllText(pulledPath + ".meta", metaText.Replace(oldGuid, newGuid));
                File.WriteAllText(zonePath, pulledZoneText);
                AssetDatabase.Refresh();

                zone = AssetDatabase.LoadAssetAtPath<ZoneDefinition>(zonePath);
                bool emptyRow = zone != null && zone.tiles.Count == 1 && zone.tiles[0].tile == null;
                report.AppendLine("        받은 직후: " + (emptyRow
                    ? "조각 표에 빈 줄이 남았다 (\"(삭제된 조각)\"으로 뜨는 증상이 재현됐다)"
                    : "조각이 바로 읽혔다 (이 방법으로는 증상이 재현되지 않았다)"));

                int repaired = ZoneTileLinkRepair.RepairAll();
                zone = AssetDatabase.LoadAssetAtPath<ZoneDefinition>(zonePath);
                DungeonTile pulled = zone != null && zone.tiles.Count == 1 ? zone.tiles[0].tile : null;
                Check(pulled != null && AssetDatabase.GetAssetPath(pulled) == pulledPath,
                    "받은 조각: 받아 온 조각이 조각 표에 빈 줄 없이 뜬다");
                Check(emptyRow == (repaired > 0), "받은 조각: 빈 줄이 남았을 때만 구역 설정을 메모리에서 다시 읽힌다");
                Check(File.ReadAllText(zonePath) == pulledZoneText && zone != null && !EditorUtility.IsDirty(zone),
                    "받은 조각: 구역 설정 파일은 고치지 않고 저장할 것으로 표시하지도 않는다");

                // 정말 지워진 조각의 줄은 건드리지 않는다
                AssetDatabase.DeleteAsset(pulledPath);
                zone = AssetDatabase.LoadAssetAtPath<ZoneDefinition>(zonePath);
                int again = ZoneTileLinkRepair.RepairAll();
                zone = AssetDatabase.LoadAssetAtPath<ZoneDefinition>(zonePath);
                Check(again == 0 && zone != null && zone.tiles.Count == 1 && zone.tiles[0].tile == null && File.ReadAllText(zonePath) == pulledZoneText,
                    "받은 조각: 정말 지워진 조각의 줄은 그대로 둔다");
            }
            finally
            {
                ZoneTileLinkRepair.Auto = auto;
                // 빈 줄이 남은 던전이 뒤의 점검에 섞이지 않게 여기서 지운다
                string folder = DungeonGenProject.DungeonsFolder + "/" + PullCode;
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            }
        }

        static void DungeonDeleteTests(DungeonDefinition keep, ZoneDefinition keepZone, SocketType door, SocketType entrance, string tempAssets)
        {
            DungeonDefinition doomed = DungeonGenProject.CreateDungeon("검사용 지울 던전", DeleteCode);
            ZoneDefinition zoneA = DungeonGenProject.CreateZone(doomed, "지울 기본", "VDelBase", ZoneType.Base, Color.gray);
            ZoneDefinition zoneB = DungeonGenProject.CreateZone(doomed, "지울 테마", "VDelTheme", ZoneType.Theme, Color.cyan);
            DungeonTile a = Make(zoneA, TileKind.Room, new Vector2Int(1, 1), door, entrance, false);
            DungeonTile b = Make(zoneB, TileKind.Room, new Vector2Int(1, 2), door, entrance, false);
            if (a == null || b == null) return;
            string folder = DungeonGenProject.DungeonFolder(doomed), keepFolder = DungeonGenProject.DungeonFolder(keep);
            Check(DungeonGenProject.Zones(doomed).Count == 2 && DungeonGenProject.TileCountIn(doomed) == 2,
                "던전 삭제: 함께 지워질 구역과 조각을 센다 (구역 2개, 조각 2개)");

            TileFactory.AddToZone(keepZone, a);
            keepZone.relatedZones.Add(zoneB);
            EditorUtility.SetDirty(keepZone);
            AssetDatabase.SaveAssets();
            int tilesBefore = keepZone.tiles.Count, relatedBefore = keepZone.relatedZones.Count, keepZones = DungeonGenProject.Zones(keep).Count;

            // 씬에 만들어 둔 맵 (저장되지 않는 것). 지울 던전의 것만 사라져야 한다
            var doomedMap = new GameObject("VerifyGeneratedDoomed") { hideFlags = HideFlags.HideAndDontSave };
            doomedMap.AddComponent<GeneratedDungeon>().dungeon = doomed;
            var keepMap = new GameObject("VerifyGeneratedKeep") { hideFlags = HideFlags.HideAndDontSave };
            keepMap.AddComponent<GeneratedDungeon>().dungeon = keep;
            try
            {
                Check(DungeonGenProject.CanDeleteDungeon(doomed, out _), "던전 삭제: 던전 폴더 안에 있는 던전은 지울 수 있다");
                bool deleted = DungeonGenProject.DeleteDungeon(doomed);
                Check(deleted && !AssetDatabase.IsValidFolder(folder), "던전 삭제: 던전 폴더가 통째로 휴지통으로 간다");
                Check(!DungeonGenProject.Dungeons().Exists(d => d != null && d.codeName == DeleteCode), "던전 삭제: 던전 목록에서 빠진다");
                Check(keepZone.tiles.Count == tilesBefore - 1 && !keepZone.tiles.Exists(e => e == null || e.tile == null),
                    "던전 삭제: 다른 던전의 구역이 쓰던 조각이 목록에서 빠지고 빈 줄이 남지 않는다");
                Check(keepZone.relatedZones.Count == relatedBefore - 1 && !keepZone.relatedZones.Exists(z => z == null),
                    "던전 삭제: 다른 던전의 구역이 연관 구역으로 걸어 둔 것이 빠지고 빈 줄이 남지 않는다");
                Check(AssetDatabase.IsValidFolder(keepFolder) && DungeonGenProject.Zones(keep).Count == keepZones && DungeonGenProject.Dungeons().Contains(keep),
                    "던전 삭제: 다른 던전은 그대로 남는다");
                Check(doomedMap == null && keepMap != null, "던전 삭제: 씬에 만들어 둔 맵은 지운 던전의 것만 사라진다");
            }
            finally
            {
                if (doomedMap != null) Object.DestroyImmediate(doomedMap);
                if (keepMap != null) Object.DestroyImmediate(keepMap);
            }

            // 던전 폴더 밖에 놓인 던전 설정 파일은 그 폴더를 지우지 않는다
            DungeonGenProject.EnsureFolder(tempAssets);
            string loosePath = tempAssets + "/VerifyLooseDungeon.asset";
            var loose = ScriptableObject.CreateInstance<DungeonDefinition>();
            AssetDatabase.CreateAsset(loose, loosePath);
            bool refused = !DungeonGenProject.CanDeleteDungeon(loose, out string reason) && !string.IsNullOrEmpty(reason) && !DungeonGenProject.DeleteDungeon(loose);
            Check(refused && AssetDatabase.IsValidFolder(tempAssets) && AssetDatabase.LoadAssetAtPath<DungeonDefinition>(loosePath) != null,
                "던전 삭제: 던전 폴더 밖에 있는 던전 설정 파일은 지우지 않는다");
            AssetDatabase.DeleteAsset(loosePath);
        }

        /// <summary>
        /// 소켓 그룹: 공통 소켓은 모든 구역에서, 구역 그룹의 소켓은 그 구역에서만 고른다. 구역 그룹의 소켓은 그 구역 폴더의 Sockets 에 있다.
        /// </summary>
        static void SocketGroupTests(DungeonDefinition dungeon, ZoneDefinition baseZone, ZoneDefinition theme, SocketType door, SocketType entrance)
        {
            string common = DungeonGenProject.SocketsFolder, themeSockets = DungeonGenProject.ZoneSocketsFolder(theme);
            int commonBefore = DungeonGenProject.CommonSockets().Count;
            Check(themeSockets.EndsWith("/Dungeons/" + TempCode + "/Zones/VTheme/Sockets"), "소켓 그룹: 구역 그룹의 소켓 폴더가 구역 폴더 안에 정해진다");

            SocketType mine = DungeonGenProject.CreateSocket("검사 구역 소켓", GroupSocketCode, SocketKind.Connect, 2f, 2.6f, Color.magenta, theme);
            if (mine == null) { Fail("소켓 그룹: 구역 그룹의 소켓을 만들지 못했다"); return; }
            held.Add(mine);
            string path = AssetDatabase.GetAssetPath(mine);
            string guid = AssetDatabase.AssetPathToGUID(path);
            Check(path == themeSockets + "/" + GroupSocketCode + ".asset"
                  && mine.socketPrefab != null && AssetDatabase.GetAssetPath(mine.socketPrefab) == themeSockets + "/Socket_" + GroupSocketCode + ".prefab"
                  && mine.blockerPrefab != null && AssetDatabase.GetAssetPath(mine.blockerPrefab) == themeSockets + "/Blocker_" + GroupSocketCode + ".prefab",
                "소켓 그룹: 구역 그룹의 소켓과 그 프리팹은 그 구역 폴더의 Sockets 에 만들어진다");
            Check(DungeonGenProject.SocketZone(mine) == theme && DungeonGenProject.SocketGroupLabel(mine) == theme.Label
                  && DungeonGenProject.SocketZone(door) == null && DungeonGenProject.SocketGroupLabel(door) == "공통",
                "소켓 그룹: 소켓이 어느 그룹인지 안다 (구역 그룹, 공통)");

            List<SocketType> forTheme = DungeonGenProject.SocketsFor(theme), forBase = DungeonGenProject.SocketsFor(baseZone);
            Check(forTheme.Contains(mine) && forTheme.Contains(door) && forTheme.Contains(entrance), "소켓 그룹: 구역에서 고르는 목록에 공통 소켓과 그 구역 그룹의 소켓이 있다");
            Check(!forBase.Contains(mine) && forBase.Contains(door) && forBase.Contains(entrance), "소켓 그룹: 다른 구역에서 고르는 목록에는 그 소켓이 없다");
            Check(forTheme.IndexOf(door) < forTheme.IndexOf(mine) && forTheme.IndexOf(mine) == forTheme.Count - 1, "소켓 그룹: 목록에서 공통 소켓이 먼저, 구역 그룹의 소켓이 뒤에 온다");
            Check(DungeonGenProject.CommonSockets().Count == commonBefore && !DungeonGenProject.CommonSockets().Contains(mine) && DungeonGenProject.Sockets().Contains(mine),
                "소켓 그룹: 구역 그룹의 소켓은 공통 목록에 없고 전체 목록에는 있다");
            ExpectNoProblems(TileValidator.ValidateSocket(mine), "소켓 그룹: 구역 그룹의 소켓이 검사를 통과한다");

            // 출입 소켓도 구역 그룹으로 만들 수 있다 (그 구역의 중개 방과 입구 조각을 잇는다)
            SocketType zoneEntrance = DungeonGenProject.CreateSocket("검사 구역 출입", GroupSocketCode + "Ent", SocketKind.Entrance, 4f, 3.2f, Color.magenta, theme);
            Check(zoneEntrance != null && File.Exists(themeSockets + "/" + GroupSocketCode + "Ent.asset") && DungeonGenProject.SocketZone(zoneEntrance) == theme,
                "소켓 그룹: 출입 소켓도 구역 그룹으로 만들 수 있다");
            if (zoneEntrance != null)
            {
                ExpectNoProblems(TileValidator.ValidateSocket(zoneEntrance), "소켓 그룹: 구역 그룹의 출입 소켓이 검사를 통과한다");
                Check(DungeonGenProject.DeleteSocket(zoneEntrance) && !File.Exists(themeSockets + "/" + GroupSocketCode + "Ent.asset"), "소켓 그룹: 구역 그룹의 출입 소켓을 지운다");
            }
            Check(!DungeonGenProject.CanMoveSocket(entrance, theme, out string why) && why.Contains("다른 구역"), "소켓 그룹: 다른 구역의 조각이 쓰는 출입 소켓은 구역 그룹으로 옮길 수 없다");
            Check(!DungeonGenProject.CanMoveSocket(door, theme, out why) && why.Contains("다른 구역"), "소켓 그룹: 다른 구역의 조각이 쓰는 공통 소켓은 구역 그룹으로 옮길 수 없다");
            Check(!DungeonGenProject.CanMoveSocket(mine, theme, out why), "소켓 그룹: 이미 있는 그룹으로는 옮기지 않는다");

            // 그 구역의 조각은 통과하고, 다른 구역의 조각이 쓰면 경고가 난다
            DungeonTile themeRoom = Make(theme, TileKind.Room, new Vector2Int(1, 2), mine, entrance, false);
            DungeonTile baseRoom = Make(baseZone, TileKind.Room, new Vector2Int(1, 1), mine, entrance, false);
            if (themeRoom == null || baseRoom == null) return;
            string themePath = AssetDatabase.GetAssetPath(themeRoom.gameObject), basePath = AssetDatabase.GetAssetPath(baseRoom.gameObject);
            ExpectClean(themeRoom, "소켓 그룹: 구역 그룹의 소켓을 쓴 그 구역의 조각");
            List<TileIssue> foreign = TileValidator.Validate(baseRoom).FindAll(i => i.message.Contains("그룹의 소켓"));
            Check(foreign.Count == 1 && foreign[0].level == IssueLevel.Warning,
                $"소켓 그룹: 다른 구역 그룹의 소켓을 쓴 조각은 경고가 한 번 난다 ({foreign.Count}번, 소켓 {baseRoom.Sockets.Length}개)");

            // 공통으로 옮기기: 파일이 옮겨지고 GUID 는 그대로라서 조각이 깨지지 않는다
            bool toCommon = DungeonGenProject.MoveSocket(mine, null);
            Check(toCommon && AssetDatabase.GetAssetPath(mine) == common + "/" + GroupSocketCode + ".asset"
                  && AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(mine)) == guid
                  && AssetDatabase.GetAssetPath(mine.socketPrefab) == common + "/Socket_" + GroupSocketCode + ".prefab"
                  && AssetDatabase.GetAssetPath(mine.blockerPrefab) == common + "/Blocker_" + GroupSocketCode + ".prefab"
                  && File.Exists(common + "/Socket_" + GroupSocketCode + "_Mat.mat"),
                "소켓 그룹: 공통으로 옮기면 소켓의 파일 넷이 공통 폴더로 가고 GUID 는 그대로다");
            Check(DungeonGenProject.SocketZone(mine) == null && DungeonGenProject.SocketsFor(baseZone).Contains(mine), "소켓 그룹: 공통으로 옮긴 소켓은 모든 구역에서 고른다");
            Check(!AssetDatabase.IsValidFolder(themeSockets), "소켓 그룹: 비게 된 구역의 Sockets 폴더는 남기지 않는다");
            themeRoom = Reload(themeRoom, themePath);
            baseRoom = Reload(baseRoom, basePath);
            Check(themeRoom != null && themeRoom.Sockets.Length > 0 && themeRoom.Sockets[0].type == mine
                  && PrefabUtility.GetCorrespondingObjectFromSource(themeRoom.Sockets[0].gameObject) == mine.socketPrefab,
                "소켓 그룹: 옮긴 뒤에도 조각의 소켓이 그 소켓과 소켓 프리팹을 가리킨다");
            Check(!TileValidator.Validate(baseRoom).Exists(i => i.message.Contains("그룹의 소켓")), "소켓 그룹: 공통이 되면 다른 구역 조각의 경고가 없어진다");

            // 다시 구역 그룹으로: 다른 구역의 조각이 쓰는 동안은 안 되고, 그 조각을 지우면 된다
            Check(!DungeonGenProject.CanMoveSocket(mine, theme, out why) && why.Contains(baseRoom.name), "소켓 그룹: 다른 구역의 조각이 쓰는 동안은 구역 그룹으로 옮길 수 없고, 어느 조각인지 알려 준다");
            DungeonGenProject.DeleteTile(baseRoom);
            bool toZone = DungeonGenProject.MoveSocket(mine, theme);
            Check(toZone && DungeonGenProject.SocketZone(mine) == theme && AssetDatabase.GetAssetPath(mine) == path
                  && !File.Exists(common + "/" + GroupSocketCode + ".asset") && !File.Exists(common + "/Socket_" + GroupSocketCode + "_Mat.mat"),
                "소켓 그룹: 그 구역의 조각만 쓰면 구역 그룹으로 옮겨지고 공통 폴더에 남는 파일이 없다");
            ExpectClean(Reload(themeRoom, themePath), "소켓 그룹: 옮긴 뒤의 조각");

            // 구역 그룹에 있는 소켓을 출입이나 겸용으로 바꿔도 검사가 오류로 잡지 않는다 (저장하지 않는다)
            mine.kind = SocketKind.Entrance;
            Check(!TileValidator.ValidateSocket(mine).Exists(i => i.level == IssueLevel.Error), "소켓 그룹: 구역 그룹에 출입 소켓이 있어도 오류가 아니다");
            mine.kind = SocketKind.Connect;
            mine.alsoEntrance = true;
            Check(!TileValidator.ValidateSocket(mine).Exists(i => i.level == IssueLevel.Error), "소켓 그룹: 구역 그룹에 겸용 소켓이 있어도 오류가 아니다");
            mine.alsoEntrance = false;

            // 던전 전체 검사는 이 던전의 구역 그룹 소켓을 본다
            mine.blockerPrefab = null;
            Check(TileValidator.ValidateAll(dungeon).Exists(i => i.context == mine), "소켓 그룹: 던전 전체 검사가 그 던전의 구역 그룹 소켓도 검사한다");
            DungeonGenProject.RebuildSocketAssets(mine);

            // 치우기: 쓰는 조각이 있으면 지우지 않고, 조각을 지운 뒤에는 폴더까지 없어진다
            Check(!DungeonGenProject.DeleteSocket(mine) && File.Exists(path), "소켓 그룹: 쓰는 조각이 있는 소켓은 지우지 않는다");
            DungeonGenProject.DeleteTile(Reload(themeRoom, themePath));
            held.Remove(mine);
            Check(DungeonGenProject.DeleteSocket(mine) && !File.Exists(path) && !AssetDatabase.IsValidFolder(themeSockets),
                "소켓 그룹: 소켓을 지우면 파일과 비게 된 Sockets 폴더가 없어진다");
            Check(DungeonGenProject.CommonSockets().Count == commonBefore, "소켓 그룹: 점검 뒤 공통 소켓의 수가 처음과 같다");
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

        static void ExpectIssue(DungeonTile tile, IssueLevel level, string keyword, string what)
        {
            bool found = TileValidator.Validate(tile).Exists(i => i.level == level && i.message.Contains(keyword));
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
            foreach (string code in new[] { TempCode, OffCenterCode, DeleteCode, PullCode, Stage2Code, AnteCode, VertCode })
            {
                string dungeonFolder = DungeonGenProject.DungeonsFolder + "/" + code;
                if (AssetDatabase.IsValidFolder(dungeonFolder)) AssetDatabase.DeleteAsset(dungeonFolder);
            }
            if (AssetDatabase.IsValidFolder(tempAssets)) AssetDatabase.DeleteAsset(tempAssets);
            foreach (string socketCode in new[] { TempSocketCode, GroupSocketCode, DualSocketCode, Stage2DualCode, HatchSocketCode })
            {
                foreach (string file in new[] { "Socket_" + socketCode + ".prefab", "Socket_" + socketCode + "_Mat.mat", "Blocker_" + socketCode + ".prefab", socketCode + ".asset" })
                {
                    string path = DungeonGenProject.SocketsFolder + "/" + file;
                    if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
                }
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

// <layout-scenarios>
namespace DungeonProto.DungeonGen.EditorTools
{
    using System;
    using System.Linq;

    /// <summary>
    /// 배치 계산(<see cref="LayoutGenerator"/>)만 따로 돌려 보는 점검. 에셋 없이 코드로 만든 시험 던전을 여러 시드로 계산해,
    /// 2단계의 규칙(3D 겹침, 구역의 층 배치, 등장 풀, 조각·소켓·구역 속성, 깊이)이 지켜지는지 본다.
    /// Unity 가 없어도 돌릴 수 있게 UnityEngine 과 UnityEditor 를 쓰지 않는다. 결과는 넘겨받은 함수로 알린다.
    /// 생성 규칙을 고치면 여기에 그 규칙의 시험 던전을 더한다.
    /// </summary>
    static class LayoutScenarios
    {
        static Action<bool, string> check;
        static Action<string> note;

        /// <summary>모든 시험 던전을 돌린다. onCheck 는 항목마다 (통과했는지, 무엇을 봤는지)를, onNote 는 참고할 숫자를 받는다.</summary>
        public static void Run(Action<bool, string> onCheck, Action<string> onNote)
        {
            check = onCheck;
            note = onNote ?? (_ => { });
            var d = B.Basic(out _, out _, out _);
            var st = Report("평면 던전", d, 300);
            Check(st.ok == st.n, "평면 던전: 시드 300개가 모두 규칙을 지킨다");
            var again = LayoutGenerator.Generate(B.Basic(out _, out _, out _), 7);
            Check(Fingerprint(again) == Fingerprint(st.results[6]), "평면 던전: 같은 시드는 같은 배치");
            Extra();
        }

        static void Check(bool ok, string what) => check(ok, what);
        static void Note(string text) => note(text);

        /// <summary>시험 던전을 코드로 짓는 도우미. 소켓은 칸 변의 가운데에 둔다 (눈금 2개가 한 칸).</summary>
        static class B
        {
            public const int Door = 0, Wide = 1, Ent = 2, Dual = 3, Hatch = 4, EntV = 5;
            static int nextTile;
            public static void Reset() { nextTile = 0; }

            public static ZoneSpec Zone(DungeonSpec d, string name, LayoutZoneType type)
            {
                var z = new ZoneSpec { id = d.zones.Count, name = name, type = type };
                d.zones.Add(z);
                return z;
            }

            // 모든 칸 변의 가운데에 소켓 (눈금 2개가 한 칸)
            public static TileSpec Tile(ZoneSpec z, string name, LayoutTileKind kind, int w, int d, int type)
            {
                var t = new TileSpec { id = nextTile++, name = name, zoneId = z.id, kind = kind, width = w, depth = d };
                z.tiles.Add(t);
                if (kind == LayoutTileKind.DeadEnd) { Add(t, 1, 0, 0, -1, 0, type, false); return t; }
                for (int x = 0; x < w; x++) { Add(t, 2 * x + 1, 0, 0, -1, 0, type, false); Add(t, 2 * x + 1, 2 * d, 0, 1, 0, type, false); }
                for (int y = 0; y < d; y++) { Add(t, 0, 2 * y + 1, -1, 0, 0, type, false); Add(t, 2 * w, 2 * y + 1, 1, 0, 0, type, false); }
                return t;
            }

            public static SocketSpec Add(TileSpec t, int hx, int hz, int dx, int dz, int level, int type, bool entrance, bool dual = false)
            {
                var s = new SocketSpec { hx = hx, hz = hz, dx = dx, dz = dz, level = level, typeId = type, entrance = entrance, dual = dual, sourceIndex = t.sockets.Count };
                t.sockets.Add(s);
                return s;
            }

            // 바닥(dy -1)·천장(dy +1) 소켓: 칸 (cx, cz)의 가운데. level 은 그 면의 높이 (바닥은 층 번호, 천장은 층 번호 + 1)
            public static SocketSpec Vert(TileSpec t, int cx, int cz, int dy, int level, int type, bool entrance)
            {
                var s = new SocketSpec { hx = 2 * cx + 1, hz = 2 * cz + 1, dy = dy, level = level, typeId = type, entrance = entrance, sourceIndex = t.sockets.Count };
                t.sockets.Add(s);
                return s;
            }

            // 구역 입구: 북쪽 첫 칸에 출입 소켓, 나머지 변에 연결 소켓
            public static TileSpec Entrance(ZoneSpec z, string name, int w, int d, int type, int entLevel = 0, int conLevel = 0)
            {
                var t = new TileSpec { id = nextTile++, name = name, zoneId = z.id, kind = LayoutTileKind.ZoneEntrance, width = w, depth = d };
                z.tiles.Add(t);
                Add(t, 1, 2 * d, 0, 1, entLevel, Ent, true);
                for (int x = 0; x < w; x++) Add(t, 2 * x + 1, 0, 0, -1, conLevel, type, false);
                for (int y = 0; y < d; y++) { Add(t, 0, 2 * y + 1, -1, 0, conLevel, type, false); Add(t, 2 * w, 2 * y + 1, 1, 0, conLevel, type, false); }
                t.levels = Math.Max(entLevel, conLevel) + 1;
                return t;
            }

            public static TileSpec Special(ZoneSpec z, string name, int w, int d, int entLevel = 0)
            {
                var t = new TileSpec { id = nextTile++, name = name, zoneId = z.id, kind = LayoutTileKind.Special, width = w, depth = d };
                z.tiles.Add(t);
                Add(t, 1, 0, 0, -1, entLevel, Ent, true);
                t.levels = entLevel + 1;
                return t;
            }

            public static TileSpec LevelChange(ZoneSpec z, string name, int w, int d, int type)
            {
                var t = new TileSpec { id = nextTile++, name = name, zoneId = z.id, kind = LayoutTileKind.LevelChange, width = w, depth = d, levels = 2 };
                z.tiles.Add(t);
                Add(t, 1, 0, 0, -1, 0, type, false);
                Add(t, 1, 2 * d, 0, 1, 1, type, false);
                return t;
            }

            // 중개 방: 1x1칸. 남쪽에 기본 구역 쪽 소켓(연결 소켓), 북쪽에 구역 쪽 소켓(출입 소켓). sides 가 참이면 동·서쪽에도 기본 구역 쪽 소켓
            public static TileSpec Ante(ZoneSpec z, string name, int baseType, bool sides = false, int zoneLevel = 0)
            {
                var t = new TileSpec { id = nextTile++, name = name, zoneId = z.id, kind = LayoutTileKind.Antechamber, width = 1, depth = 1, levels = zoneLevel + 1 };
                z.tiles.Add(t);
                Add(t, 1, 0, 0, -1, 0, baseType, false).baseSide = true;
                Add(t, 1, 2, 0, 1, zoneLevel, Ent, true);
                if (sides)
                {
                    Add(t, 0, 1, -1, 0, 0, baseType, false).baseSide = true;
                    Add(t, 2, 1, 1, 0, 0, baseType, false).baseSide = true;
                }
                return t;
            }

            public static DungeonSpec Basic(out ZoneSpec baseZone, out ZoneSpec theme, out ZoneSpec special)
            {
                Reset();
                var d = new DungeonSpec { name = "기본" };
                baseZone = Zone(d, "기본", LayoutZoneType.Base);
                theme = Zone(d, "테마", LayoutZoneType.Theme);
                special = Zone(d, "특수", LayoutZoneType.Special);
                Tile(baseZone, "B_Start", LayoutTileKind.Start, 2, 2, Door);
                foreach (var f in new[] { (1, 1), (1, 2), (2, 2), (2, 3), (3, 3) }) Tile(baseZone, $"B_Room{f.Item1}x{f.Item2}", LayoutTileKind.Room, f.Item1, f.Item2, Door);
                Tile(baseZone, "B_Cor1x2", LayoutTileKind.Corridor, 1, 2, Door);
                Tile(baseZone, "B_Cor1x1", LayoutTileKind.Corridor, 1, 1, Door);
                Tile(baseZone, "B_Dead", LayoutTileKind.DeadEnd, 1, 1, Door);
                Entrance(baseZone, "B_Ent2x2", 2, 2, Door);
                Entrance(baseZone, "B_Ent1x1", 1, 1, Door);
                Entrance(theme, "T_Ent2x3", 2, 3, Wide);
                Tile(theme, "T_Room2x2", LayoutTileKind.Room, 2, 2, Wide);
                Tile(theme, "T_Cor1x1", LayoutTileKind.Corridor, 1, 1, Wide);
                Tile(theme, "T_Dead", LayoutTileKind.DeadEnd, 1, 1, Wide);
                theme.tileCountMin = 4; theme.tileCountMax = 6;
                Special(special, "S_3x5", 3, 5);
                special.edgeOnly = true;
                return d;
            }
        }

        class Stat
        {
            public int ok, n;
            public double tiles;
            public string firstProblem = "";
            public long ms;
            public List<LayoutResult> results = new List<LayoutResult>();
        }

        static string Fingerprint(LayoutResult r)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var t in r.tiles) sb.Append(t.spec.id).Append(':').Append(t.cellX).Append(',').Append(t.cellZ).Append(',').Append(t.level).Append(',').Append(t.rotation).Append(';');
            sb.Append('|').Append(r.connections.Count);
            return sb.ToString();
        }

        static Stat RunSeeds(DungeonSpec spec, int seeds, int first = 1)
        {
            var st = new Stat { n = seeds };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int seed = first; seed < first + seeds; seed++)
            {
                LayoutResult r = LayoutGenerator.Generate(spec, seed);
                st.results.Add(r);
                if (r.Ok) st.ok++;
                else if (st.firstProblem.Length == 0) st.firstProblem = $"시드 {seed}: " + (r.problems.Count > 0 ? r.problems[0] : "조각 없음");
                st.tiles += r.tiles.Count;
            }
            st.ms = sw.ElapsedMilliseconds;
            st.tiles /= seeds;
            return st;
        }

        static Stat Report(string name, DungeonSpec d, int seeds = Seeds)
        {
            var st = RunSeeds(d, seeds);
            Note($"{name}: 규칙을 지킨 시드 {st.ok}/{st.n}, 평균 조각 {st.tiles:0.0}개, {st.ms} ms" + (st.firstProblem.Length > 0 ? "  (" + st.firstProblem + ")" : ""));
            return st;
        }

        const int Seeds = 200;

        static IEnumerable<PlacedTile> AllTiles(Stat st) => st.results.Where(r => r.Ok).SelectMany(r => r.tiles);
        static TileSpec Find(DungeonSpec d, string name) => d.zones.SelectMany(z => z.tiles).First(t => t.name == name);
        static int CountOf(LayoutResult r, string name) => r.tiles.Count(t => t.spec.name == name);

        static void Extra()
        {
            LevelChangeTiles();
            ZoneAbove();
            ZoneBelow();
            ZoneSame();
            TopBottomEmpty();
            NoOverlapZone();
            Toggles();
            ZoneInnerLevels();
            Pools();
            TileCounts();
            TileDistanceAndRepeat();
            SocketProps();
            EntryOnlySockets();
            SocketTypeLinks();
            DualSockets();
            ZoneDistanceApartOrder();
            Depth();
            EdgePerLevel();
            TallTiles();
            Everything();
            AntechamberZones();
            VerticalSockets();
        }

        // ---- 2-1
        static void LevelChangeTiles()
        {
            var d = B.Basic(out var bz, out _, out _);
            d.levelMax = 1;
            B.LevelChange(bz, "B_Stairs", 1, 2, B.Door);
            var st = Report("층 이동 조각(0~1층)", d);
            Check(st.ok == st.n, "층 이동 조각: 모든 시드가 규칙을 지킨다");
            int upper = st.results.Count(r => r.tiles.Any(t => t.zoneId == bz.id && t.level == 1));
            Note($"   기본 구역이 1층까지 간 시드 {upper}/{st.n}, 위아래로 겹친 칸이 있는 시드 {st.results.Count(r => r.stackedCells > 0)}");
            Check(upper > st.n / 5, "층 이동 조각: 기본 구역이 위층으로 올라가는 시드가 있다");
            Check(st.results.All(r => r.minLevel >= 0 && r.maxLevel <= 2), "층 이동 조각: 층 범위 기록");
            var again = LayoutGenerator.Generate(d, 11);
            Check(Fingerprint(again) == Fingerprint(st.results[10]), "층 이동 조각: 같은 시드는 같은 배치");
        }

        static DungeonSpec AboveSpec(out ZoneSpec bz, out ZoneSpec theme)
        {
            var d = B.Basic(out bz, out theme, out _);
            d.levelMax = 1;
            theme.tiles.Clear();
            B.Entrance(theme, "T_EntUp", 2, 3, B.Wide, 0, 1);
            B.Tile(theme, "T_Room2x2", LayoutTileKind.Room, 2, 2, B.Wide);
            B.Tile(theme, "T_Cor1x1", LayoutTileKind.Corridor, 1, 1, B.Wide);
            B.Tile(theme, "T_Dead", LayoutTileKind.DeadEnd, 1, 1, B.Wide);
            theme.levelPlacement = LayoutZoneLevels.AboveBase;
            return d;
        }

        static void ZoneAbove()
        {
            var d = AboveSpec(out var bz, out var theme);
            var st = Report("구역이 기본 구역보다 위", d);
            Check(st.ok == st.n, "위층 구역: 모든 시드가 규칙을 지킨다");
            Check(AllTiles(st).Where(t => t.zoneId == theme.id && t.spec.kind != LayoutTileKind.ZoneEntrance).All(t => t.level == 1), "위층 구역: 안쪽 조각이 모두 1층");
            Check(AllTiles(st).Where(t => t.zoneId == bz.id).All(t => t.level == 0), "위층 구역: 기본 구역은 0층");
            int stacked = st.results.Count(r => r.stackedCells > 0);
            Note($"   구역이 기본 구역 위로 겹친 시드 {stacked}/{st.n}, 겹친 칸 평균 {st.results.Average(r => r.stackedCells):0.0}");
            Check(stacked > st.n / 4, "위층 구역: 다른 구역과 위아래로 겹치는 시드가 있다");
        }

        static void ZoneBelow()
        {
            var d = B.Basic(out var bz, out var theme, out _);
            d.levelMin = -1; d.levelMax = 0;
            theme.tiles.Clear();
            B.Entrance(theme, "T_EntDown", 2, 3, B.Wide, 1, 0);
            B.Tile(theme, "T_Room2x2", LayoutTileKind.Room, 2, 2, B.Wide);
            B.Tile(theme, "T_Dead", LayoutTileKind.DeadEnd, 1, 1, B.Wide);
            theme.levelPlacement = LayoutZoneLevels.BelowBase;
            var st = Report("구역이 기본 구역보다 아래", d);
            Check(st.ok == st.n, "아래층 구역: 모든 시드가 규칙을 지킨다");
            Check(AllTiles(st).Where(t => t.zoneId == theme.id).All(t => t.level == -1), "아래층 구역: 구역 조각이 모두 -1층");
            Check(st.results.All(r => r.minLevel == -1), "아래층 구역: 층 범위 기록");
        }

        static void ZoneSame()
        {
            var d = AboveSpec(out _, out var theme);
            B.Entrance(theme, "T_EntFlat", 2, 3, B.Wide);
            theme.levelPlacement = LayoutZoneLevels.SameAsBase;
            var st = Report("구역이 기본 구역과 같은 층", d);
            Check(st.ok == st.n, "같은 층 구역: 모든 시드가 규칙을 지킨다");
            Check(AllTiles(st).All(t => t.level == 0), "같은 층 구역: 모든 조각이 0층");
            Check(AllTiles(st).All(t => t.spec.name != "T_EntUp"), "같은 층 구역: 층을 바꾸는 입구를 쓰지 않는다");
        }

        static void TopBottomEmpty()
        {
            var d = AboveSpec(out var bz, out var theme);
            Find(d, "B_Room2x2").needEmptyAbove = true;
            Find(d, "B_Room3x3").levelRule = LayoutLevelRule.TopOnly;
            var st = Report("위가 비어야 하는 조각, 맨 위 조각", d);
            Check(st.ok == st.n, "위아래 조건: 모든 시드가 규칙을 지킨다");
            bool violated = false;
            foreach (var r in st.results)
                foreach (var t in r.tiles.Where(t => t.spec.name == "B_Room2x2" || t.spec.name == "B_Room3x3"))
                    foreach (var o in r.tiles.Where(o => o.zoneId != t.zoneId))
                        if (o.cellX < t.cellX + t.Width && o.cellX + o.Width > t.cellX && o.cellZ < t.cellZ + t.Depth && o.cellZ + o.Depth > t.cellZ) violated = true;
            Check(!violated, "위아래 조건: 그 조각의 위에 다른 구역이 놓이지 않았다 (따로 세어 봄)");

            // 맨 아래 구역: 아래에 아무것도 없어야 하므로, 위로 올라간 구역은 기본 구역 위에 겹치지 못한다
            d = AboveSpec(out bz, out theme);
            theme.levelPlacement = LayoutZoneLevels.Bottom;
            st = Report("맨 아래 구역", d);
            Check(st.ok == st.n, "맨 아래 구역: 모든 시드가 규칙을 지킨다");
            Check(st.results.All(r => !Stacked(r, theme.id, above: true)), "맨 아래 구역: 구역의 아래에 다른 구역이 없다");

            d = AboveSpec(out bz, out theme);
            bz.levelPlacement = LayoutZoneLevels.Top; // 기본 구역 위에는 아무것도 못 놓는다
            st = Report("맨 위 구역(기본 구역)", d);
            Check(st.ok == st.n, "맨 위 구역: 모든 시드가 규칙을 지킨다");
            foreach (var r in st.results.Where(r => r.stackedCells > 0).Take(2))
                foreach (var t in r.tiles)
                    foreach (var o in r.tiles.Where(o => o.index > t.index && o.cellX < t.cellX + t.Width && o.cellX + o.Width > t.cellX && o.cellZ < t.cellZ + t.Depth && o.cellZ + o.Depth > t.cellZ))
                        Note($"   겹침: {t.spec.name}(층 {t.level}~{t.TopLevel}, 구역 {t.zoneId}) / {o.spec.name}(층 {o.level}~{o.TopLevel}, 구역 {o.zoneId})");
            Check(st.results.All(r => !Stacked(r, bz.id, above: false)), "맨 위 구역: 기본 구역 위에 다른 구역이 없다");
        }

        /// <summary>zone 의 조각이 다른 구역의 조각과 같은 칸에 있고 (above 면 zone 쪽이 위).</summary>
        static bool Stacked(LayoutResult r, int zone, bool above)
        {
            foreach (var t in r.tiles.Where(t => t.zoneId == zone))
                foreach (var o in r.tiles.Where(o => o.zoneId != zone))
                    if (o.cellX < t.cellX + t.Width && o.cellX + o.Width > t.cellX && o.cellZ < t.cellZ + t.Depth && o.cellZ + o.Depth > t.cellZ)
                        if (!above || t.level > o.level) return true;
            return false;
        }

        static void NoOverlapZone()
        {
            var d = AboveSpec(out _, out var theme);
            theme.allowOverlap = false;
            var st = Report("다른 구역과 겹치지 않는 구역", d);
            Check(st.ok == st.n, "겹침 금지 구역: 모든 시드가 규칙을 지킨다");
            Check(st.results.All(r => !Stacked(r, theme.id, above: false)), "겹침 금지 구역: 그 구역은 어느 구역과도 겹치지 않는다");
        }

        static void Toggles()
        {
            var d = B.Basic(out var bz, out var theme, out _);
            d.levelMax = 1;
            B.LevelChange(bz, "B_Stairs", 1, 2, B.Door);
            B.Entrance(theme, "T_EntUp", 2, 3, B.Wide, 0, 1);
            d.useBaseLevelChange = false;
            var st = Report("기본 구역 층 이동 끔", d);
            Check(st.ok == st.n, "층 이동 끔: 모든 시드가 규칙을 지킨다");
            Check(AllTiles(st).All(t => t.spec.name != "B_Stairs"), "층 이동 끔: 기본 구역의 층 이동 조각이 놓이지 않는다");
            Check(AllTiles(st).Any(t => t.spec.name == "T_EntUp"), "층 이동 끔: 층을 바꾸는 구역 입구는 쓰인다");

            d.useBaseLevelChange = true; d.useLevelChangingEntrances = false;
            st = Report("층을 바꾸는 구역 입구 끔", d);
            Check(st.ok == st.n, "입구 끔: 모든 시드가 규칙을 지킨다");
            Check(AllTiles(st).All(t => t.spec.name != "T_EntUp"), "입구 끔: 층을 바꾸는 구역 입구가 놓이지 않는다");
            Check(AllTiles(st).Any(t => t.spec.name == "B_Stairs"), "입구 끔: 기본 구역의 층 이동 조각은 쓰인다");

            d.useBaseLevelChange = false;
            st = Report("둘 다 끔", d);
            Check(st.ok == st.n && AllTiles(st).All(t => t.level == 0), "둘 다 끔: 모든 조각이 0층");
        }

        static void ZoneInnerLevels()
        {
            var d = B.Basic(out _, out var theme, out _);
            d.levelMax = 1;
            B.LevelChange(theme, "T_Stairs", 1, 2, B.Wide);
            theme.tileCountMin = 6; theme.tileCountMax = 9;
            var st = Report("구역 안 층 변화 허용", d);
            Check(st.ok == st.n, "구역 안 층 변화: 모든 시드가 규칙을 지킨다");
            int multi = st.results.Count(r => r.tiles.Where(t => t.zoneId == theme.id).Select(t => t.level).Distinct().Count() > 1);
            Note($"   구역이 두 층에 걸친 시드 {multi}/{st.n}");
            Check(multi > 0, "구역 안 층 변화: 구역이 여러 층에 걸친 시드가 있다");
            theme.allowLevelChange = false;
            st = Report("구역 안 층 변화 끔", d);
            Check(st.ok == st.n, "구역 안 층 변화 끔: 모든 시드가 규칙을 지킨다");
            Check(st.results.All(r => r.tiles.Where(t => t.zoneId == theme.id).Select(t => t.level).Distinct().Count() == 1), "구역 안 층 변화 끔: 구역이 한 층에만 있다");
        }

        // ---- 2-3
        static ZoneSpec SmallTheme(DungeonSpec d, string name)
        {
            var z = B.Zone(d, name, LayoutZoneType.Theme);
            B.Entrance(z, name + "_Ent", 2, 2, B.Wide);
            B.Tile(z, name + "_Room", LayoutTileKind.Room, 2, 2, B.Wide);
            B.Tile(z, name + "_Dead", LayoutTileKind.DeadEnd, 1, 1, B.Wide);
            z.tileCountMin = 3; z.tileCountMax = 4;
            return z;
        }

        static void Pools()
        {
            var d = B.Basic(out _, out var theme, out _);
            var a = SmallTheme(d, "상점A"); var b = SmallTheme(d, "상점B"); var c = SmallTheme(d, "상점C");
            a.appearChance = 3; b.appearChance = 1; c.appearChance = 0;
            var pool = new PoolSpec { name = "상점", min = 1, max = 1 };
            pool.zones.AddRange(new[] { a.id, b.id, c.id });
            d.pools.Add(pool);
            var st = Report("등장 풀(셋 가운데 하나)", d, 400);
            Check(st.ok == st.n, "등장 풀: 모든 시드가 규칙을 지킨다");
            int na = st.results.Count(r => r.CountZone(a.id) > 0), nb = st.results.Count(r => r.CountZone(b.id) > 0), nc = st.results.Count(r => r.CountZone(c.id) > 0);
            Note($"   A {na}, B {nb}, C {nc} (확률 3 : 1 : 0)");
            Check(st.results.All(r => (r.CountZone(a.id) > 0 ? 1 : 0) + (r.CountZone(b.id) > 0 ? 1 : 0) + (r.CountZone(c.id) > 0 ? 1 : 0) == 1), "등장 풀: 시드마다 정확히 한 구역만 나온다");
            Check(nc == 0, "등장 풀: 확률 0인 구역은 나오지 않는다");
            Check(na > nb * 2 && nb > 40, "등장 풀: 등장 확률이 큰 구역이 더 자주 나온다");
            Check(st.results.All(r => r.CountZone(theme.id) > 0), "등장 풀: 풀에 넣지 않은 구역은 항상 나온다");
            Check(st.results.All(r => r.absentZones.Count == 2), "등장 풀: 나오지 않은 구역이 결과에 적힌다");

            c.appearChance = 1; pool.min = 2; pool.max = 3;
            st = Report("등장 풀(셋 가운데 둘에서 셋)", d);
            Check(st.ok == st.n, "등장 풀 2~3: 모든 시드가 규칙을 지킨다");
            var counts = st.results.Select(r => new[] { a, b, c }.Count(z => r.CountZone(z.id) > 0)).ToList();
            Note($"   2곳 {counts.Count(n => n == 2)}, 3곳 {counts.Count(n => n == 3)}");
            Check(counts.All(n => n == 2 || n == 3) && counts.Contains(2) && counts.Contains(3), "등장 풀 2~3: 두 곳이나 세 곳이 나온다");

            pool.min = 0; pool.max = 0;
            st = Report("등장 풀(0곳)", d, 50);
            Check(st.ok == st.n && st.results.All(r => r.absentZones.Count == 3), "등장 풀 0: 아무 구역도 나오지 않는다");
        }

        // ---- 2-4
        static void TileCounts()
        {
            var d = B.Basic(out _, out _, out _);
            Find(d, "B_Room2x3").maxCount = 2;
            Find(d, "B_Room3x3").minCount = 2;
            Find(d, "B_Room1x2").chance = 0;
            Find(d, "T_Room2x2").minCount = 3;
            var st = Report("조각 개수와 확률", d);
            Check(st.ok == st.n, "개수: 모든 시드가 규칙을 지킨다");
            Check(st.results.All(r => CountOf(r, "B_Room2x3") <= 2), "개수: 최대 2개인 조각이 2개까지만");
            Check(st.results.All(r => CountOf(r, "B_Room3x3") >= 2), "개수: 최소 2개인 조각이 2개 이상");
            Check(st.results.All(r => CountOf(r, "T_Room2x2") >= 3), "개수: 테마 구역의 최소 3개인 조각이 3개 이상");
            Check(st.results.All(r => CountOf(r, "B_Room1x2") == 0), "확률: 확률 0인 조각은 놓이지 않는다");

            d = B.Basic(out _, out _, out _);
            var plain = Report("확률 비교(기준)", d);
            double before = plain.results.Average(r => (double)CountOf(r, "B_Room2x2"));
            Find(d, "B_Room2x2").chance = 6;
            var boosted = Report("확률 비교(2x2 방 확률 6)", d);
            double after = boosted.results.Average(r => (double)CountOf(r, "B_Room2x2"));
            Note($"   2x2 방의 평균 개수 {before:0.00} → {after:0.00}");
            Check(boosted.ok == boosted.n && after > before * 1.8, "확률: 확률을 올린 조각이 더 자주 놓인다");
            Find(d, "B_Room2x2").chance = 1; Find(d, "B_Room2x2").oncePerDungeon = true;
            st = Report("한 번만", d);
            Check(st.ok == st.n && st.results.All(r => CountOf(r, "B_Room2x2") <= 1), "개수: \"한 번만\"은 최대 1개와 같다");
        }

        static void TileDistanceAndRepeat()
        {
            var d = B.Basic(out _, out _, out _);
            Find(d, "B_Room3x3").minDistance = 4;
            Find(d, "B_Room1x1").maxDistance = 3;
            var st = Report("시작에서의 거리", d);
            Check(st.ok == st.n, "거리: 모든 시드가 규칙을 지킨다");
            Check(AllTiles(st).Where(t => t.spec.name == "B_Room3x3").All(t => t.startDistance >= 4), "거리: 4번째부터 놓이는 조각");
            Check(AllTiles(st).Where(t => t.spec.name == "B_Room1x1").All(t => t.startDistance <= 3), "거리: 3번째까지만 놓이는 조각");
            Check(AllTiles(st).Any(t => t.spec.name == "B_Room3x3") && AllTiles(st).Any(t => t.spec.name == "B_Room1x1"), "거리: 두 조각 모두 놓이기는 한다");

            d = B.Basic(out _, out _, out _);
            Find(d, "B_Cor1x2").noRepeatSelf = true;
            var r22 = Find(d, "B_Room2x2"); var r33 = Find(d, "B_Room3x3"); var r23 = Find(d, "B_Room2x3");
            r22.tags.Add("넓음"); r33.tags.Add("넓음"); r23.tags.Add("넓음");
            r22.noRepeatTag = true; r33.noRepeatTag = true; r23.noRepeatTag = true;
            st = Report("연달아 놓이지 않음", d);
            Check(st.ok == st.n, "이웃 조건: 모든 시드가 규칙을 지킨다");
            bool selfRepeat = false, tagRepeat = false;
            foreach (var r in st.results)
                foreach (var c in r.connections)
                {
                    var a = r.tiles[c.tileA].spec; var b2 = r.tiles[c.tileB].spec;
                    if (a.name == "B_Cor1x2" && b2.name == "B_Cor1x2") selfRepeat = true;
                    if (a.tags.Contains("넓음") && b2.tags.Contains("넓음")) tagRepeat = true;
                }
            Check(!selfRepeat, "이웃 조건: 같은 조각이 연달아 놓이지 않는다");
            Check(!tagRepeat, "이웃 조건: 같은 이름표의 조각이 연달아 놓이지 않는다");

            // 연달아 배수: 같은 조각(같은 이름표)의 바로 뒤에 더 자주, 또는 덜 놓인다. 1이면 배치가 그대로다
            int SamePairs(Stat s, System.Func<TileSpec, TileSpec, bool> same)
            {
                int n = 0;
                foreach (var r in s.results)
                    foreach (var c in r.connections)
                        if (same(r.tiles[c.tileA].spec, r.tiles[c.tileB].spec)) n++;
                return n;
            }
            bool SameCorridor(TileSpec a, TileSpec b2) => a.name == "B_Cor1x2" && b2.name == "B_Cor1x2";
            bool BothWide(TileSpec a, TileSpec b2) => a.id != b2.id && a.tags.Contains("넓음") && b2.tags.Contains("넓음");
            Stat Wide(double self, double tag)
            {
                var dd = B.Basic(out _, out _, out _);
                Find(dd, "B_Cor1x2").repeatSelfWeight = self;
                foreach (string name in new[] { "B_Room2x2", "B_Room3x3", "B_Room2x3" })
                {
                    var room = Find(dd, name);
                    room.tags.Add("넓음");
                    room.repeatTagWeight = tag;
                }
                return Report($"연달아 배수 (같은 조각 {self}, 같은 이름표 {tag})", dd);
            }
            Stat plain = Wide(1, 1), more = Wide(6, 6), less = Wide(0.1, 0.1), never = Wide(0, 0);
            Check(plain.ok == plain.n && more.ok == more.n && less.ok == less.n && never.ok == never.n, "연달아 배수: 모든 시드가 규칙을 지킨다");
            bool unchanged = true;
            var untouched = Report("연달아 배수를 주지 않은 던전", TaggedBasic());
            for (int i = 0; i < plain.results.Count && i < untouched.results.Count; i++)
                if (Fingerprint(plain.results[i]) != Fingerprint(untouched.results[i])) unchanged = false;
            Check(unchanged, "연달아 배수: 배수가 1이면 같은 시드의 배치가 그대로다");
            int selfPlain = SamePairs(plain, SameCorridor), tagPlain = SamePairs(plain, BothWide);
            Note($"연달아 배수: 같은 통로가 이어진 수 {SamePairs(less, SameCorridor)} (0.1) / {selfPlain} (1) / {SamePairs(more, SameCorridor)} (6), 넓은 방끼리 이어진 수 {SamePairs(less, BothWide)} / {tagPlain} / {SamePairs(more, BothWide)}");
            Check(SamePairs(more, SameCorridor) > selfPlain && SamePairs(less, SameCorridor) < selfPlain, "연달아 배수: 같은 조각이 배수를 올리면 더 자주, 내리면 덜 이어진다");
            Check(SamePairs(more, BothWide) > tagPlain && SamePairs(less, BothWide) < tagPlain, "연달아 배수: 같은 이름표의 조각이 배수를 올리면 더 자주, 내리면 덜 이어진다");
        }

        static DungeonSpec TaggedBasic()
        {
            var d = B.Basic(out _, out _, out _);
            foreach (string name in new[] { "B_Room2x2", "B_Room3x3", "B_Room2x3" }) Find(d, name).tags.Add("넓음");
            return d;
        }

        // ---- 쓰임 "들어오기만"
        static void EntryOnlySockets()
        {
            DungeonSpec Make(double linkChance)
            {
                var d = B.Basic(out _, out _, out _);
                foreach (string name in new[] { "B_Room2x3", "B_Room1x2" })
                    foreach (var s in Find(d, name).sockets.Where(s => s.dx != 0)) s.use = LayoutSocketUse.EntryOnly;
                d.entryLinkChance = linkChance; d.entryLinkCells = 4;
                return d;
            }
            int Linked(Stat stat, out bool grewFrom, out bool onMain)
            {
                int linked = 0; grewFrom = false; onMain = false;
                foreach (var r in stat.results)
                    foreach (var c in r.connections)
                    {
                        var a = r.tiles[c.tileA]; var b = r.tiles[c.tileB];
                        bool ea = a.spec.sockets[c.socketA].use == LayoutSocketUse.EntryOnly, eb = b.spec.sockets[c.socketB].use == LayoutSocketUse.EntryOnly;
                        if (!ea && !eb) continue;
                        linked++;
                        if (c.loop) continue;
                        // 고리가 아닌 연결에서는 나중에 놓인 조각이 붙은 쪽이다. 먼저 놓인 조각의 "들어오기만" 소켓이면 거기서 뻗은 것이다
                        if ((ea && a.index < b.index) || (eb && b.index < a.index)) grewFrom = true;
                        bool main = (a.role == TileRole.Start || a.role == TileRole.MainPath) && (b.role == TileRole.Start || b.role == TileRole.MainPath);
                        if (main) onMain = true;
                    }
                return linked;
            }
            var off = Report("들어오기만(이어 주기 없음)", Make(0));
            var on = Report("들어오기만(이어 주기 1.0)", Make(1));
            Check(off.ok == off.n && on.ok == on.n, "들어오기만: 모든 시드가 규칙을 지킨다");
            int linkedOff = Linked(off, out bool grewOff, out bool mainOff), linkedOn = Linked(on, out bool grewOn, out bool mainOn);
            Check(!grewOff && !grewOn, "들어오기만: 그 소켓에서 새 조각이 뻗지 않았다");
            Check(!mainOff && !mainOn, "들어오기만: 주 경로를 잇는 데 쓰이지 않았다");
            Check(linkedOff > 0, "들어오기만: 붙는 자리나 고리로는 쓰인다");
            Check(linkedOn >= linkedOff, "들어오기만: 이어 주기를 켜면 이어진 수가 줄지 않는다");
            Note($"   들어오기만 소켓이 이어진 수: {linkedOff} (이어 주기 없음) / {linkedOn} (이어 주기 1.0)");
            // 이 쓰임을 쓰지 않는 던전은 이어 주기를 켜도 배치가 같다
            var plain = Report("들어오기만을 쓰지 않는 던전", B.Basic(out _, out _, out _));
            var plainOn = B.Basic(out _, out _, out _);
            plainOn.entryLinkChance = 1; plainOn.entryLinkCells = 4;
            var plainLinked = Report("들어오기만을 쓰지 않는 던전(이어 주기 1.0)", plainOn);
            bool same = plain.results.Count == plainLinked.results.Count;
            for (int i = 0; same && i < plain.results.Count; i++)
                if (Fingerprint(plain.results[i]) != Fingerprint(plainLinked.results[i])) same = false;
            Check(same, "들어오기만: 이 쓰임이 없는 던전은 이어 주기를 켜도 같은 시드의 배치가 그대로다");
        }

        // ---- 2-5
        static void SocketProps()
        {
            var d = B.Basic(out _, out _, out _);
            var room = Find(d, "B_Room2x2");
            room.sockets[0].required = true;          // 남쪽 첫 칸
            var r23 = Find(d, "B_Room2x3");
            r23.sockets[1].use = LayoutSocketUse.LoopOnly;
            var r12 = Find(d, "B_Room1x2");
            foreach (var s in r12.sockets.Where(s => s.dx != 0)) s.use = LayoutSocketUse.NotOnMainPath;
            var r33 = Find(d, "B_Room3x3");
            r33.minOpen = 3;
            var r11 = Find(d, "B_Room1x1");
            r11.maxOpen = 2;
            var st = Report("소켓 속성(필수, 쓰임, 열리는 수)", d);
            Check(st.ok == st.n, "소켓 속성: 모든 시드가 규칙을 지킨다");
            Check(AllTiles(st).Where(t => t.spec == room).All(t => t.linkTile[0] >= 0), "소켓 속성: 반드시 이어져야 하는 소켓이 이어졌다");
            Check(AllTiles(st).Any(t => t.spec == room), "소켓 속성: 그 조각이 놓이기는 한다");
            bool loopOnlyOk = true, any = false, mainOk = true;
            foreach (var r in st.results)
                foreach (var c in r.connections)
                {
                    var a = r.tiles[c.tileA]; var b = r.tiles[c.tileB];
                    if ((a.spec == r23 && c.socketA == 1) || (b.spec == r23 && c.socketB == 1)) { any = true; if (!c.loop) loopOnlyOk = false; }
                    bool main = (a.role == TileRole.Start || a.role == TileRole.MainPath) && (b.role == TileRole.Start || b.role == TileRole.MainPath) && !c.loop;
                    if (main && ((a.spec == r12 && a.spec.sockets[c.socketA].use == LayoutSocketUse.NotOnMainPath) || (b.spec == r12 && b.spec.sockets[c.socketB].use == LayoutSocketUse.NotOnMainPath))) mainOk = false;
                }
            Check(loopOnlyOk, "소켓 속성: 고리 전용 소켓은 고리로만 이어졌다");
            Note($"   고리 전용 소켓이 쓰인 적이 있는지: {any}");
            Check(mainOk, "소켓 속성: 주 경로에 쓰지 않는 소켓이 주 경로에 쓰이지 않았다");
            Check(AllTiles(st).Where(t => t.spec == r33).All(t => t.ConnectionCount >= 3), "소켓 속성: 열리는 소켓 최소 3");
            Check(AllTiles(st).Where(t => t.spec == r11).All(t => t.ConnectionCount <= 2), "소켓 속성: 열리는 소켓 최대 2");
            Check(AllTiles(st).Any(t => t.spec == r33) && AllTiles(st).Any(t => t.spec == r11), "소켓 속성: 두 조각 모두 놓이기는 한다");

            // 소켓 확률 0: 그 소켓에서는 뻗지 않는다 (맞은편에서 와서 붙는 것은 된다)
            d = B.Basic(out _, out _, out _);
            var start = Find(d, "B_Start");
            foreach (var s in start.sockets.Where(s => s.dz != 0)) s.chance = 0;
            st = Report("소켓 확률 0(시작 조각의 남북)", d);
            bool grew = false;
            foreach (var r in st.results)
                foreach (var c in r.connections)
                {
                    var a = r.tiles[c.tileA]; var b = r.tiles[c.tileB];
                    if (c.loop) continue;
                    if (a.role == TileRole.Start && a.spec.sockets[c.socketA].dz != 0) grew = true;
                    if (b.role == TileRole.Start && b.spec.sockets[c.socketB].dz != 0) grew = true;
                }
            Check(st.ok == st.n && !grew, "소켓 확률: 확률 0인 소켓에서는 길이 뻗지 않는다");
        }

        static void SocketTypeLinks()
        {
            var d = B.Basic(out _, out var theme, out _);
            theme.tileCountMin = 3; theme.tileCountMax = 9;
            d.socketTypes.Add(new SocketTypeSpec { id = B.Wide, name = "넓은 문", maxLinks = 5 });
            var st = Report("소켓 유형의 최대(넓은 문 5곳)", d);
            Check(st.ok == st.n, "소켓 유형 최대: 모든 시드가 규칙을 지킨다");
            int most = st.results.Max(r => r.connections.Count(c => r.tiles[c.tileA].spec.sockets[c.socketA].typeId == B.Wide));
            Note($"   넓은 문이 이어진 곳의 최대 {most}");
            Check(most <= 5, "소켓 유형 최대: 5곳을 넘지 않는다");

            d = B.Basic(out _, out theme, out _);
            var plain = Report("소켓 유형의 최소(기준)", d);
            double before = plain.results.Average(r => (double)r.connections.Count(c => r.tiles[c.tileA].spec.sockets[c.socketA].typeId == B.Door));
            d.socketTypes.Add(new SocketTypeSpec { id = B.Door, name = "문", minLinks = 45 });
            st = Report("소켓 유형의 최소(문 45곳)", d);
            int least = st.results.Min(r => r.connections.Count(c => r.tiles[c.tileA].spec.sockets[c.socketA].typeId == B.Door));
            Note($"   문이 이어진 곳: 기준 평균 {before:0.0}, 최소를 건 뒤 가장 적은 시드 {least}");
            Check(st.ok == st.n && least >= 45, "소켓 유형 최소: 45곳 이상 이어진다");
        }

        static void DualSockets()
        {
            var d = B.Basic(out var bz, out var theme, out _);
            // 기본 구역의 방: 북쪽에 겸용 소켓, 나머지는 문
            var hub = new TileSpec { id = 900, name = "B_Hub", zoneId = bz.id, kind = LayoutTileKind.Room, width = 2, depth = 2 };
            bz.tiles.Add(hub);
            B.Add(hub, 1, 4, 0, 1, 0, B.Dual, true, true);
            B.Add(hub, 3, 4, 0, 1, 0, B.Dual, true, true);
            B.Add(hub, 1, 0, 0, -1, 0, B.Door, false); B.Add(hub, 3, 0, 0, -1, 0, B.Door, false);
            B.Add(hub, 0, 1, -1, 0, 0, B.Door, false); B.Add(hub, 4, 1, 1, 0, 0, B.Door, false);
            hub.minCount = 1;
            // 테마 구역의 방: 겸용 소켓으로 바로 붙는다 (구역 입구 조각이 아님)
            var lobby = new TileSpec { id = 901, name = "T_Lobby", zoneId = theme.id, kind = LayoutTileKind.Room, width = 2, depth = 2 };
            theme.tiles.Add(lobby);
            B.Add(lobby, 1, 0, 0, -1, 0, B.Dual, true, true);
            B.Add(lobby, 1, 4, 0, 1, 0, B.Dual, true, true);
            B.Add(lobby, 0, 1, -1, 0, 0, B.Wide, false); B.Add(lobby, 4, 1, 1, 0, 0, B.Wide, false);
            B.Add(lobby, 0, 3, -1, 0, 0, B.Wide, false); B.Add(lobby, 4, 3, 1, 0, 0, B.Wide, false);
            var st = Report("겸용 소켓", d, 300);
            Check(st.ok == st.n, "겸용 소켓: 모든 시드가 규칙을 지킨다");
            int direct = 0, sameZone = 0;
            foreach (var r in st.results)
                foreach (var c in r.connections)
                {
                    var a = r.tiles[c.tileA]; var b = r.tiles[c.tileB];
                    if (a.spec.sockets[c.socketA].typeId != B.Dual) continue;
                    if (a.zoneId != b.zoneId) direct++; else sameZone++;
                }
            Note($"   겸용 소켓이 출입구로 쓰인 곳 {direct}, 같은 구역끼리 이은 곳 {sameZone}");
            Check(direct > 20, "겸용 소켓: 구역 입구 조각 없이 출입구로 쓰인다");
            Check(sameZone > 0, "겸용 소켓: 같은 구역의 조각끼리도 잇는다");
            Check(st.results.SelectMany(r => r.connections.Select(c => (r, c))).All(x => x.c.entrance == (x.r.tiles[x.c.tileA].zoneId != x.r.tiles[x.c.tileB].zoneId)), "겸용 소켓: 다른 구역과 이으면 출입구로 적힌다");

            // 출입구로 열리는 수: 허브는 반드시 한 곳이 출입구로 열리고, 두 곳은 안 된다
            hub.minEntranceLinks = 1; hub.maxEntranceLinks = 1; hub.maxCount = 1;
            st = Report("겸용 소켓(출입구로 열리는 수 1)", d, 300);
            Check(st.ok == st.n, "출입구 수: 모든 시드가 규칙을 지킨다");
            Check(AllTiles(st).Where(t => t.spec == hub).All(t => t.linkTile.Where((n, s) => n >= 0 && t.spec.sockets[s].typeId == B.Dual).Count() >= 1), "출입구 수: 허브가 놓이면 출입구가 열려 있다");
        }

        // ---- 2-6, 2-2
        static void ZoneDistanceApartOrder()
        {
            var d = B.Basic(out _, out var theme, out _);
            d.mainPathLengthMin = 7; d.mainPathLengthMax = 9;
            var a = SmallTheme(d, "가"); var b = SmallTheme(d, "나");
            theme.minDistance = 5;
            a.maxDistance = 3;
            b.apart.Add(a.id); b.minTilesApart = 5;
            var st = Report("구역의 거리와 떨어뜨리기", d);
            Check(st.ok == st.n, "구역 거리: 모든 시드가 규칙을 지킨다");
            Check(st.results.All(r => r.tiles.Where(t => t.zoneId == theme.id).Min(t => t.startDistance) >= 5), "구역 거리: 5번째부터 붙는 구역");
            Check(st.results.All(r => r.tiles.Where(t => t.zoneId == a.id).Min(t => t.startDistance) <= 3), "구역 거리: 3번째까지 붙는 구역");
            Check(st.results.All(r => Between(r, a.id, b.id) >= 5), "떨어뜨리기: 두 구역 사이에 조각이 5개 이상");

            // 큰 구역부터: 최소 조각 수가 큰 구역이 있어도 모두 붙는다. 최소에 못 미치면 문제로 적힌다
            d = B.Basic(out _, out theme, out _);
            theme.tileCountMin = 14; theme.tileCountMax = 18;
            a = SmallTheme(d, "가"); b = SmallTheme(d, "나");
            st = Report("큰 구역(최소 14개)과 작은 구역 둘", d);
            Check(st.ok == st.n, "큰 구역: 모든 시드가 규칙을 지킨다");
            Check(st.results.All(r => r.CountZone(theme.id) >= 14 && r.CountZone(a.id) >= 3 && r.CountZone(b.id) >= 3), "큰 구역: 구역마다 조각 수의 최소를 채운다");

            d = B.Basic(out _, out theme, out _);
            d.maxExtentCells = 6; d.maxAttempts = 4;
            theme.tileCountMin = 150; theme.tileCountMax = 150;
            st = Report("채울 수 없는 최소(좁은 맵에 150개)", d, 20);
            Check(st.ok == 0 && st.results.All(r => r.problems.Any(p => p.Contains("최소") || p.Contains("붙일 자리"))), "최소 미달: 채우지 못하면 문제로 적힌다");

            // 붙이는 순서
            d = B.Basic(out _, out theme, out _);
            a = SmallTheme(d, "가");
            a.attachOrder = 1; theme.attachOrder = 2;
            st = Report("붙이는 순서", d);
            Check(st.ok == st.n, "붙이는 순서: 모든 시드가 규칙을 지킨다");
            Check(st.results.All(r => r.tiles.First(t => t.zoneId == a.id).index < r.tiles.First(t => t.zoneId == theme.id).index), "붙이는 순서: 순서 1인 구역이 먼저 놓인다");
        }

        static int Between(LayoutResult r, int zoneA, int zoneB)
        {
            var dist = new int[r.tiles.Count];
            var queue = new List<int>();
            for (int i = 0; i < dist.Length; i++) { dist[i] = -1; if (r.tiles[i].zoneId == zoneA) { dist[i] = 0; queue.Add(i); } }
            int best = int.MaxValue;
            for (int h = 0; h < queue.Count; h++)
            {
                var t = r.tiles[queue[h]];
                if (t.zoneId == zoneB) best = Math.Min(best, dist[t.index] - 1);
                foreach (int n in t.linkTile) if (n >= 0 && dist[n] < 0) { dist[n] = dist[t.index] + 1; queue.Add(n); }
            }
            return best;
        }

        static void Depth()
        {
            var d = B.Basic(out var bz, out var theme, out _);
            theme.tileCountMin = 8; theme.tileCountMax = 12; theme.minEntrances = 1; theme.maxEntrances = 2;
            var st = Report("깊이", d);
            Check(st.ok == st.n, "깊이: 모든 시드가 규칙을 지킨다");
            bool ok = true; int deepest = 0, twoEntrances = 0;
            foreach (var r in st.results)
            {
                if (r.connections.Count(c => c.entrance && (r.tiles[c.tileA].zoneId == theme.id || r.tiles[c.tileB].zoneId == theme.id)) == 2) twoEntrances++;
                foreach (var t in r.tiles)
                {
                    if (t.zoneId == bz.id) { if (t.zoneDepth != -1) ok = false; continue; }
                    bool hasEntrance = t.linkTile.Any(n => n >= 0 && r.tiles[n].zoneId != t.zoneId);
                    if (hasEntrance != (t.zoneDepth == 0)) ok = false;
                    if (t.zoneDepth > 0 && !t.linkTile.Any(n => n >= 0 && r.tiles[n].zoneId == t.zoneId && r.tiles[n].zoneDepth == t.zoneDepth - 1)) ok = false;
                    if (t.linkTile.Any(n => n >= 0 && r.tiles[n].zoneId == t.zoneId && r.tiles[n].zoneDepth < t.zoneDepth - 1)) ok = false;
                    deepest = Math.Max(deepest, t.zoneDepth);
                }
            }
            Note($"   가장 깊은 조각 {deepest}, 출입구가 둘인 시드 {twoEntrances}");
            Check(ok, "깊이: 출입구가 있는 조각이 0, 한 조각 들어갈 때마다 1씩 늘고, 가장 가까운 출입구로 센다");
            Check(twoEntrances > 0, "깊이: 출입구가 둘인 구역으로도 확인했다");
        }

        static void EdgePerLevel()
        {
            var d = B.Basic(out var bz, out _, out var special);
            d.levelMax = 1;
            // 기본 구역 쪽 입구가 층을 바꾼다: 출입 소켓이 1층
            foreach (var t in bz.tiles.Where(t => t.kind == LayoutTileKind.ZoneEntrance).ToList()) bz.tiles.Remove(t);
            B.Entrance(bz, "B_EntUp", 2, 2, B.Door, 1, 0);
            B.Entrance(bz, "B_EntFlat", 1, 1, B.Door);
            special.levelPlacement = LayoutZoneLevels.AboveBase;
            var st = Report("가장자리 전용을 층마다", d);
            Check(st.ok == st.n, "층별 가장자리: 모든 시드가 규칙을 지킨다");
            Check(AllTiles(st).Where(t => t.zoneId == special.id).All(t => t.level == 1), "층별 가장자리: 목표가 1층에 놓였다");
            int behind = 0;
            foreach (var r in st.results)
            {
                var g = r.tiles.First(t => t.zoneId == special.id);
                foreach (var o in r.tiles.Where(o => o != g && o.TopLevel < g.level))
                {
                    bool inStrip = g.edgeDX != 0
                        ? o.cellZ < g.cellZ + g.Depth && o.cellZ + o.Depth > g.cellZ && (g.edgeDX > 0 ? o.cellX >= g.cellX + g.Width : o.cellX + o.Width <= g.cellX)
                        : o.cellX < g.cellX + g.Width && o.cellX + o.Width > g.cellX && (g.edgeDZ > 0 ? o.cellZ >= g.cellZ + g.Depth : o.cellZ + o.Depth <= g.cellZ);
                    if (inStrip) { behind++; break; }
                }
            }
            Note($"   목표의 뒤쪽 아래층에 다른 조각이 있는 시드 {behind}/{st.n}");
            Check(behind > 0, "층별 가장자리: 다른 층의 조각은 뒤쪽을 막지 않는다");
        }

        static void TallTiles()
        {
            var d = AboveSpec(out var bz, out var theme);
            Find(d, "B_Room3x3").levels = 2; // 두 층 높이의 방
            Find(d, "B_Room2x3").levels = 2;
            var st = Report("두 층 높이의 방", d);
            Check(st.ok == st.n, "높은 조각: 모든 시드가 규칙을 지킨다");
            bool overlap = false;
            foreach (var r in st.results)
                foreach (var t in r.tiles.Where(t => t.spec.levels == 2 && t.zoneId == bz.id))
                    foreach (var o in r.tiles.Where(o => o.zoneId == theme.id && o.level == 1))
                        if (o.cellX < t.cellX + t.Width && o.cellX + o.Width > t.cellX && o.cellZ < t.cellZ + t.Depth && o.cellZ + o.Depth > t.cellZ) overlap = true;
            Check(!overlap, "높은 조각: 두 층을 차지한 방 위(1층)에는 다른 구역이 놓이지 않는다");
        }

        static void Everything()
        {
            var d = B.Basic(out var bz, out var theme, out var special);
            d.levelMin = -1; d.levelMax = 2;
            B.LevelChange(bz, "B_Stairs", 1, 2, B.Door);
            B.Entrance(theme, "T_EntUp", 2, 3, B.Wide, 0, 1);
            B.LevelChange(theme, "T_Stairs", 1, 2, B.Wide);
            var a = SmallTheme(d, "가"); var b = SmallTheme(d, "나"); var c = SmallTheme(d, "다");
            B.Entrance(a, "가_EntDown", 2, 2, B.Wide, 1, 0);
            a.levelPlacement = LayoutZoneLevels.BelowBase;
            var pool = new PoolSpec { name = "풀", min = 1, max = 2 };
            pool.zones.AddRange(new[] { b.id, c.id });
            d.pools.Add(pool);
            Find(d, "B_Room3x3").maxCount = 2;
            Find(d, "B_Room2x2").minCount = 1;
            var st = Report("섞어서(-1~2층, 풀, 개수)", d, 300);
            Check(st.ok >= st.n * 99 / 100, "섞어서: 시드의 99% 이상이 규칙을 지킨다");
            Note($"   층 범위가 2층 이상인 시드 {st.results.Count(r => r.maxLevel - r.minLevel >= 1)}, 겹친 칸이 있는 시드 {st.results.Count(r => r.stackedCells > 0)}");
            var again = LayoutGenerator.Generate(d, 5);
            Check(Fingerprint(again) == Fingerprint(st.results[4]), "섞어서: 같은 시드는 같은 배치");
        }

        // ---- 중개 방: 기본 구역과 구역의 입구 조각 사이에 놓이는 그 구역의 작은 방
        static int BaseLinks(LayoutResult r, PlacedTile room)
        {
            int n = 0;
            for (int s = 0; s < room.linkTile.Length; s++)
                if (room.linkTile[s] >= 0 && r.tiles[room.linkTile[s]].zoneId != room.zoneId) n++;
            return n;
        }

        /// <summary>기본 구역의 "구역 입구" 조각을 모두 빼고, 테마 구역과 특수 구역에 중개 방을 준 던전.</summary>
        static DungeonSpec AnteSpec(out ZoneSpec bz, out ZoneSpec theme, out ZoneSpec special, bool sides)
        {
            var d = B.Basic(out bz, out theme, out special);
            foreach (var t in bz.tiles.Where(t => t.kind == LayoutTileKind.ZoneEntrance).ToList()) bz.tiles.Remove(t);
            B.Ante(theme, "T_Ante", B.Door, sides);
            B.Ante(special, "S_Ante", B.Door);
            return d;
        }

        static void AntechamberZones()
        {
            // 1. 기본 구역에 "구역 입구" 조각이 없어도 중개 방으로 붙는다
            var d = AnteSpec(out var bz, out var theme, out var special, true);
            var st = Report("중개 방(구역 입구 조각 없음)", d, 300);
            Check(st.ok >= st.n * 99 / 100, "중개 방: 시드의 99% 이상이 규칙을 지킨다");
            bool shape = true, depthOk = true, noBaseEntrance = true, goalOk = true;
            int oneSide = 0, moreSides = 0, branched = 0;
            foreach (var r in st.results.Where(r => r.Ok))
            {
                if (r.tiles.Any(t => t.role == TileRole.BaseEntrance)) noBaseEntrance = false;
                if (!r.tiles.Any(t => t.zoneId == theme.id && t.spec.kind != LayoutTileKind.Antechamber)) shape = false;
                foreach (var room in r.tiles.Where(t => t.spec.kind == LayoutTileKind.Antechamber))
                {
                    int toBase = 0, toZone = 0;
                    for (int s = 0; s < room.linkTile.Length; s++)
                    {
                        if (room.linkTile[s] < 0) continue;
                        var linked = r.tiles[room.linkTile[s]];
                        var socket = room.spec.sockets[s];
                        if (linked.zoneId == bz.id) { toBase++; if (!socket.baseSide) shape = false; }
                        else if (linked.zoneId == room.zoneId) { toZone++; if (!socket.entrance || linked.spec.kind == LayoutTileKind.Antechamber) shape = false; }
                        else shape = false;
                    }
                    if (toBase < 1 || toZone != 1) shape = false;
                    if (room.zoneDepth != 0) depthOk = false;
                    if (room.zoneId == theme.id)
                    {
                        if (toBase == 1) oneSide++; else moreSides++;
                        // 기본 구역의 가지가 중개 방에서 뻗었는지: 중개 방에 붙은 기본 구역 조각 가운데 시작에서 더 먼 것
                        for (int s = 0; s < room.linkTile.Length; s++)
                            if (room.linkTile[s] >= 0 && r.tiles[room.linkTile[s]].zoneId == bz.id && r.tiles[room.linkTile[s]].startDistance > room.startDistance) { branched++; break; }
                    }
                }
                foreach (var entry in r.tiles.Where(t => t.zoneId == theme.id && t.spec.kind == LayoutTileKind.ZoneEntrance))
                    if (entry.zoneDepth != 1) depthOk = false;
                var goal = r.tiles.FirstOrDefault(t => t.role == TileRole.Goal);
                if (goal == null || goal.zoneId != special.id || !goal.linkTile.Any(l => l >= 0 && r.tiles[l].role == TileRole.Antechamber)) goalOk = false;
            }
            Note($"   중개 방의 기본 구역 쪽이 한 곳 열린 시드 {oneSide}, 여러 곳 열린 시드 {moreSides}, 중개 방에서 기본 구역의 가지가 뻗은 시드 {branched}");
            Check(noBaseEntrance, "중개 방: 기본 구역 쪽 \"구역 입구\" 조각이 하나도 놓이지 않았다");
            Check(shape, "중개 방: 기본 구역 쪽 소켓은 기본 구역과, 구역 쪽 소켓은 그 구역의 입구 조각 하나와 이어졌다");
            Check(depthOk, "중개 방: 구역 안에서의 깊이가 중개 방 0, 그 뒤 입구 조각 1이다");
            Check(goalOk, "중개 방: 목표(특수 구역)도 자기 중개 방을 거쳐 붙었다");
            Check(oneSide > 0 && moreSides > 0, "중개 방: 기본 구역 쪽 소켓이 한 곳만 열릴 때도, 여러 곳 열릴 때도 있다");
            var again = LayoutGenerator.Generate(AnteSpec(out _, out _, out _, true), 9);
            Check(Fingerprint(again) == Fingerprint(st.results[8]), "중개 방: 같은 시드는 같은 배치");

            // 2. 중개 방의 "출입구로 열리는 수"의 최대와 최소
            d = AnteSpec(out bz, out theme, out special, true);
            Find(d, "T_Ante").maxEntranceLinks = 1;
            st = Report("중개 방(기본 구역 쪽 최대 1곳)", d);
            Check(st.ok >= st.n * 99 / 100 && st.results.Where(r => r.Ok).All(r => r.tiles.Where(t => t.spec.name == "T_Ante").All(t => BaseLinks(r, t) == 1)),
                "중개 방: 출입구로 열리는 수의 최대가 1이면 기본 구역 쪽이 한 곳만 열린다");
            d = AnteSpec(out bz, out theme, out special, true);
            Find(d, "T_Ante").minEntranceLinks = 2;
            st = Report("중개 방(기본 구역 쪽 최소 2곳)", d);
            Check(st.ok >= st.n * 95 / 100 && st.results.Where(r => r.Ok).All(r => r.tiles.Where(t => t.spec.name == "T_Ante").All(t => BaseLinks(r, t) >= 2)),
                "중개 방: 출입구로 열리는 수의 최소가 2이면 기본 구역 쪽이 두 곳 이상 열린다");

            // 3. 소켓의 확률이 0이면 그 소켓에서는 뻗지도 열리지도 않는다
            d = AnteSpec(out bz, out theme, out special, true);
            foreach (var socket in Find(d, "T_Ante").sockets.Where(k => k.baseSide && k.dx != 0)) socket.chance = 0.0;
            d.loopChance = 1.0;
            st = Report("중개 방(옆 소켓 확률 0)", d);
            bool sideOpen = false;
            foreach (var r in st.results.Where(r => r.Ok))
                foreach (var room in r.tiles.Where(t => t.spec.name == "T_Ante"))
                    for (int s = 0; s < room.linkTile.Length; s++)
                        if (room.linkTile[s] >= 0 && room.spec.sockets[s].chance <= 0.0) sideOpen = true;
            // 구역을 붙일 때도 확률 0인 소켓으로는 붙지 않는다 (남쪽 소켓으로만 붙는다)
            Check(st.ok >= st.n * 99 / 100 && !sideOpen, "중개 방: 확률이 0인 기본 구역 쪽 소켓은 열리지 않는다");

            // 4. 중개 방이 있는 구역과 없는 구역이 한 던전에 함께 있다
            d = B.Basic(out bz, out theme, out special);
            var other = SmallTheme(d, "가");
            B.Ante(other, "가_Ante", B.Door, true);
            st = Report("중개 방이 있는 구역과 없는 구역", d);
            bool mixed = true;
            foreach (var r in st.results.Where(r => r.Ok))
            {
                // 중개 방이 있는 구역은 중개 방으로만, 없는 구역은 기본 구역의 "구역 입구" 조각으로만 기본 구역과 이어진다
                foreach (var c in r.connections.Where(c => c.entrance))
                {
                    var a = r.tiles[c.tileA]; var b = r.tiles[c.tileB];
                    var zoneTile = a.zoneId == bz.id ? b : a;
                    var baseTile = a.zoneId == bz.id ? a : b;
                    if (zoneTile.zoneId == other.id ? zoneTile.spec.kind != LayoutTileKind.Antechamber : baseTile.spec.kind != LayoutTileKind.ZoneEntrance) mixed = false;
                }
                if (!r.tiles.Any(t => t.zoneId == other.id) || !r.tiles.Any(t => t.zoneId == theme.id)) mixed = false;
            }
            Check(st.ok >= st.n * 99 / 100 && mixed, "중개 방: 중개 방이 있는 구역은 중개 방으로, 없는 구역은 기본 구역의 \"구역 입구\" 조각으로 붙는다");

            // 5. 기본 구역에 "구역 입구" 조각이 없으면 중개 방이 없는 구역만 못 붙는다
            d = AnteSpec(out bz, out theme, out special, false);
            var plain = SmallTheme(d, "나");
            var one = LayoutGenerator.Generate(d, 3);
            Check(one.problems.Any(t => t.Contains("중개 방이 없는 구역") && t.Contains(plain.name)) && one.tiles.Any(t => t.zoneId == theme.id) && !one.tiles.Any(t => t.zoneId == plain.id),
                "중개 방: 기본 구역에 \"구역 입구\" 조각이 없으면 중개 방이 없는 구역만 붙지 못하고, 그렇다고 알린다");

            // 6. 출입구가 둘인 구역: 중개 방이 둘 놓인다
            d = AnteSpec(out bz, out theme, out special, false);
            theme.minEntrances = 2; theme.maxEntrances = 2;
            theme.tileCountMin = 6; theme.tileCountMax = 9;
            d.useBridges = true; d.maxBridgeCells = 3;
            st = Report("중개 방(출입구 둘)", d);
            int two = st.results.Count(r => r.Ok && r.tiles.Count(t => t.spec.name == "T_Ante") == 2);
            Note($"   중개 방이 둘 놓인 시드 {two}/{st.n}");
            Check(two > 0 && st.results.Where(r => r.Ok).All(r => r.tiles.Count(t => t.spec.name == "T_Ante") == 2), "중개 방: 출입구가 둘인 구역에는 중개 방이 둘 놓인다");

            // 7. 층을 바꾸는 중개 방: 구역 쪽 소켓이 1층에 있으면 구역이 기본 구역보다 위에 놓인다
            d = AnteSpec(out bz, out theme, out special, false);
            d.levelMax = 1;
            theme.tiles.Remove(Find(d, "T_Ante"));
            B.Ante(theme, "T_AnteUp", B.Door, false, 1);
            theme.levelPlacement = LayoutZoneLevels.AboveBase;
            st = Report("층을 바꾸는 중개 방", d);
            Check(st.ok >= st.n * 99 / 100 && AllTiles(st).Where(t => t.zoneId == theme.id && t.spec.kind != LayoutTileKind.Antechamber).All(t => t.level == 1),
                "중개 방: 구역 쪽 소켓이 위층에 있는 중개 방으로 구역이 기본 구역보다 위에 놓인다");
            d.useLevelChangingEntrances = false;
            one = LayoutGenerator.Generate(d, 4);
            Check(!one.tiles.Any(t => t.zoneId == theme.id), "중개 방: 층을 바꾸는 구역 입구를 끄면 층을 바꾸는 중개 방도 쓰지 않는다");
        }

        // ---- 바닥·천장 소켓: 위 조각의 바닥 소켓과 바로 아래 조각의 천장 소켓이 만난다

        /// <summary>
        /// 떨어지는 중개 방: 옆으로 기본 구역에 붙고(벽 소켓), 바닥의 출입 소켓으로 바로 아래의 입구 조각(천장의 출입 소켓)과 이어진다.
        /// 테마 구역은 기본 구역의 아래층(-1)에 놓인다.
        /// </summary>
        static DungeonSpec DropSpec(out ZoneSpec bz, out ZoneSpec theme, bool oneWay)
        {
            var d = AnteSpec(out bz, out theme, out _, false);
            d.levelMin = -1;
            theme.tiles.Remove(Find(d, "T_Ante"));
            var room = new TileSpec { id = 900, name = "T_AnteDrop", zoneId = theme.id, kind = LayoutTileKind.Antechamber };
            theme.tiles.Add(room);
            B.Add(room, 1, 0, 0, -1, 0, B.Door, false).baseSide = true;
            B.Add(room, 0, 1, -1, 0, 0, B.Door, false).baseSide = true;
            B.Add(room, 2, 1, 1, 0, 0, B.Door, false).baseSide = true;
            B.Vert(room, 0, 0, -1, 0, B.EntV, true).oneWay = oneWay;
            var entry = new TileSpec { id = 901, name = "T_EntCeil", zoneId = theme.id, kind = LayoutTileKind.ZoneEntrance, width = 2, depth = 2 };
            theme.tiles.Add(entry);
            B.Vert(entry, 0, 0, 1, 1, B.EntV, true);
            for (int x = 0; x < 2; x++) { B.Add(entry, 2 * x + 1, 0, 0, -1, 0, B.Wide, false); B.Add(entry, 2 * x + 1, 4, 0, 1, 0, B.Wide, false); }
            for (int y = 0; y < 2; y++) { B.Add(entry, 0, 2 * y + 1, -1, 0, 0, B.Wide, false); B.Add(entry, 4, 2 * y + 1, 1, 0, 0, B.Wide, false); }
            return d;
        }

        /// <summary>
        /// 솟아오르는 중개 방: 옆으로 기본 구역에 붙고, 천장의 출입 소켓으로 바로 위의 입구 조각(바닥의 출입 소켓)과 이어진다.
        /// 테마 구역은 기본 구역의 위층(+1)에 놓인다.
        /// </summary>
        static DungeonSpec RiseSpec(out ZoneSpec bz, out ZoneSpec theme)
        {
            var d = AnteSpec(out bz, out theme, out _, false);
            d.levelMax = 1;
            theme.tiles.Remove(Find(d, "T_Ante"));
            var room = new TileSpec { id = 940, name = "T_AnteRise", zoneId = theme.id, kind = LayoutTileKind.Antechamber };
            theme.tiles.Add(room);
            B.Add(room, 1, 0, 0, -1, 0, B.Door, false).baseSide = true;
            B.Add(room, 0, 1, -1, 0, 0, B.Door, false).baseSide = true;
            B.Add(room, 2, 1, 1, 0, 0, B.Door, false).baseSide = true;
            B.Vert(room, 0, 0, 1, 1, B.EntV, true);
            var entry = new TileSpec { id = 941, name = "T_EntFloor", zoneId = theme.id, kind = LayoutTileKind.ZoneEntrance, width = 2, depth = 2 };
            theme.tiles.Add(entry);
            B.Vert(entry, 1, 1, -1, 0, B.EntV, true);
            for (int x = 0; x < 2; x++) { B.Add(entry, 2 * x + 1, 0, 0, -1, 0, B.Wide, false); B.Add(entry, 2 * x + 1, 4, 0, 1, 0, B.Wide, false); }
            for (int y = 0; y < 2; y++) { B.Add(entry, 0, 2 * y + 1, -1, 0, 0, B.Wide, false); B.Add(entry, 4, 2 * y + 1, 1, 0, 0, B.Wide, false); }
            return d;
        }

        /// <summary>기본 구역 방의 바닥에 연결 소켓(해치)을 두고, 그 아래에 붙는 중개 방(천장의 기본 구역 쪽 소켓)을 구역에 준다.</summary>
        static TileSpec UnderAnte(DungeonSpec d, ZoneSpec zone, string name, int id)
        {
            var room = new TileSpec { id = id, name = name, zoneId = zone.id, kind = LayoutTileKind.Antechamber };
            zone.tiles.Add(room);
            B.Vert(room, 0, 0, 1, 1, B.Hatch, false).baseSide = true;
            B.Add(room, 1, 2, 0, 1, 0, B.Ent, true);
            return room;
        }

        static void AddHatches(DungeonSpec d)
        {
            foreach (var name in new[] { "B_Room2x2", "B_Room2x3", "B_Room3x3" }) B.Vert(Find(d, name), 0, 0, -1, 0, B.Hatch, false);
        }

        static bool Covers(PlacedTile t, PlacedTile cell) =>
            cell.cellX >= t.cellX && cell.cellX < t.cellX + t.Width && cell.cellZ >= t.cellZ && cell.cellZ < t.cellZ + t.Depth;

        static void VerticalSockets()
        {
            // 1. 떨어지는 중개 방: 구역이 기본 구역의 아래층에 놓이고, 입구 조각은 중개 방의 바로 아래에 있다
            var d = DropSpec(out var bz, out var theme, false);
            var st = Report("떨어지는 중개 방", d);
            bool below = true, under = true, record = true;
            foreach (var r in st.results.Where(r => r.Ok))
            {
                if (!r.tiles.Any(t => t.zoneId == theme.id && t.spec.kind != LayoutTileKind.Antechamber)) below = false;
                foreach (var t in r.tiles.Where(t => t.zoneId == theme.id))
                    if (t.level != (t.spec.kind == LayoutTileKind.Antechamber ? 0 : -1)) below = false;
                foreach (var c in r.connections.Where(c => c.vertical))
                {
                    var a = r.tiles[c.tileA]; var b = r.tiles[c.tileB];
                    var room = a.spec.kind == LayoutTileKind.Antechamber ? a : b;
                    var entry = room == a ? b : a;
                    if (room.spec.name != "T_AnteDrop" || entry.spec.name != "T_EntCeil" || !Covers(entry, room) || room.level != entry.level + 1) under = false;
                    if (c.upperTile != room.index || c.oneWay || c.entrance) record = false;
                }
                if (r.connections.Count(c => c.vertical) != r.tiles.Count(t => t.spec.name == "T_AnteDrop")) under = false;
            }
            Check(st.ok >= st.n * 99 / 100, "바닥·천장 소켓: 떨어지는 중개 방으로 시드의 99% 이상이 규칙을 지킨다");
            Check(below, "바닥·천장 소켓: 구역의 조각은 모두 기본 구역의 아래층에, 중개 방은 기본 구역의 층에 놓인다");
            Check(under, "바닥·천장 소켓: 입구 조각은 중개 방의 바로 아래 칸에서 위아래로 이어진다 (같은 구역이어도 중개 방과는 겹친다)");
            Check(record, "바닥·천장 소켓: 위아래 연결에 위 조각이 적히고, 한 방향이 아니다");
            Check(st.results.Where(r => r.Ok).All(r => r.tiles.Where(t => t.zoneId == theme.id).All(t => t.startDistance > 0)), "바닥·천장 소켓: 아래층의 조각도 시작에서의 거리가 세어진다");
            var again = LayoutGenerator.Generate(DropSpec(out _, out _, false), 7);
            Check(Fingerprint(again) == Fingerprint(st.results[6]), "바닥·천장 소켓: 같은 시드는 같은 배치");

            // 2. 한 방향(내려가기만)뿐인 구역: 돌아올 길이 없다고 알린다
            d = DropSpec(out bz, out theme, true);
            d.maxAttempts = 4;
            st = Report("한 방향으로만 들어가는 구역", d, 30);
            Check(st.ok == 0 && st.results.All(r => r.problems.Any(t => t.Contains("돌아올 길") && t.Contains(theme.name))),
                "바닥·천장 소켓: 한 방향 소켓으로만 들어가는 구역은 돌아올 길이 없다고 알린다");
            Check(st.results.All(r => r.tiles.Where(t => t.zoneId == theme.id && t.spec.kind != LayoutTileKind.Antechamber).All(t => t.startDistance > 0)),
                "바닥·천장 소켓: 한 방향으로 내려간 곳도 시작에서 닿는 것으로 센다");

            // 2-1. 돌아올 길이 되는 출입구(계단이 있는 중개 방)가 하나 더 있으면 규칙을 지킨다
            d = DropSpec(out bz, out theme, true);
            B.Entrance(theme, "T_Ent2x2", 2, 2, B.Wide);
            var stairs = new TileSpec { id = 902, name = "T_AnteStairs", zoneId = theme.id, kind = LayoutTileKind.Antechamber, levels = 2 };
            theme.tiles.Add(stairs);
            B.Add(stairs, 1, 0, 0, -1, 1, B.Door, false).baseSide = true; // 기본 구역 쪽 소켓은 위층에
            B.Add(stairs, 1, 2, 0, 1, 0, B.Ent, true);                    // 구역 쪽 소켓은 아래층에
            theme.minEntrances = 2; theme.maxEntrances = 2;
            theme.tileCountMin = 5; theme.tileCountMax = 8;
            d.useBridges = true; d.maxBridgeCells = 3;
            st = Report("한 방향 입구와 돌아올 계단", d);
            int dropped = st.results.Count(r => r.Ok && r.connections.Any(c => c.oneWay));
            Note($"   한 방향 입구가 쓰인 시드 {dropped}/{st.n}");
            Check(st.ok >= st.n * 90 / 100 && dropped > 0, "바닥·천장 소켓: 한 방향 입구가 있어도 돌아올 출입구가 있으면 규칙을 지킨다");

            // 3. 기본 구역 방의 바닥 소켓 아래에 붙는 중개 방: 구역이 기본 구역 아래에 놓인다
            d = B.Basic(out bz, out theme, out _);
            d.levelMin = -1;
            AddHatches(d);
            var ga = SmallTheme(d, "가");
            UnderAnte(d, ga, "가_AnteUnder", 910);
            st = Report("기본 구역 아래에 붙는 중개 방", d);
            bool placed = true, frame = true;
            foreach (var r in st.results.Where(r => r.Ok))
            {
                if (!r.tiles.Any(t => t.zoneId == ga.id) || r.tiles.Any(t => t.zoneId == ga.id && t.level != -1)) placed = false;
                foreach (var c in r.connections.Where(c => c.vertical))
                {
                    var a = r.tiles[c.tileA]; var b = r.tiles[c.tileB];
                    var room = a.zoneId == ga.id ? a : b;
                    var host = room == a ? b : a;
                    if (host.zoneId != bz.id || !c.entrance || c.upperTile != host.index || !Covers(host, room)) placed = false;
                    if (!room.showsFrame[room == a ? c.socketA : c.socketB]) frame = false;
                }
            }
            Check(st.ok >= st.n * 95 / 100 && placed, "바닥·천장 소켓: 기본 구역 방의 바닥 소켓 아래에 중개 방이 붙고 구역이 아래층에 놓인다");
            Check(frame, "바닥·천장 소켓: 위아래 출입구의 문틀은 구역 쪽이 켠다");

            // 4. 옆으로 붙는 중개 방과 아래로 붙는 중개 방을 함께 가진 구역들: 덜 붐비는 층으로 나뉜다
            d = B.Basic(out bz, out theme, out _);
            d.levelMin = -1;
            AddHatches(d);
            var zones = new List<ZoneSpec>();
            int nextId = 920;
            foreach (var name in new[] { "가", "나", "다" })
            {
                var z = SmallTheme(d, name);
                B.Ante(z, name + "_AnteSide", B.Door, true);
                UnderAnte(d, z, name + "_AnteUnder", nextId++);
                zones.Add(z);
            }
            st = Report("옆과 아래의 중개 방을 가진 구역 셋", d);
            int onBase = 0, onLower = 0, bothLevels = 0;
            foreach (var r in st.results.Where(r => r.Ok))
            {
                int up = 0, down = 0;
                foreach (var z in zones)
                {
                    var first = r.tiles.FirstOrDefault(t => t.zoneId == z.id && t.spec.kind != LayoutTileKind.Antechamber);
                    if (first == null) continue;
                    if (first.level == 0) up++; else down++;
                }
                onBase += up; onLower += down;
                if (up > 0 && down > 0) bothLevels++;
            }
            Note($"   기본 구역의 층에 놓인 구역 {onBase}, 아래층에 놓인 구역 {onLower}, 두 층에 나뉜 시드 {bothLevels}/{st.n}");
            Check(st.ok >= st.n * 95 / 100 && onBase > 0 && onLower > 0 && bothLevels >= st.n / 2, "바닥·천장 소켓: 구역이 기본 구역의 층과 아래층으로 나뉘어 놓인다");

            // 5. 던전 설정에서 바닥·천장 소켓을 끄면 위아래로 이어지지 않는다
            d = DropSpec(out bz, out theme, false);
            d.useVerticalSockets = false;
            var one = LayoutGenerator.Generate(d, 2);
            Check(!one.connections.Any(c => c.vertical) && !one.tiles.Any(t => t.zoneId == theme.id), "바닥·천장 소켓: 던전 설정에서 끄면 위아래로 이어지지 않는다");

            // 6. 같은 구역의 조각끼리는 위에서 보아 겹치지 않으므로(중개 방만 예외) 바닥·천장 소켓으로 이어지지 않는다
            d = B.Basic(out bz, out theme, out _);
            d.levelMin = -1;
            AddHatches(d);
            var cellar = new TileSpec { id = 930, name = "B_Cellar", zoneId = bz.id, kind = LayoutTileKind.Room, width = 2, depth = 2 };
            bz.tiles.Add(cellar);
            B.Vert(cellar, 0, 0, 1, 1, B.Hatch, false);
            B.Add(cellar, 1, 0, 0, -1, 0, B.Door, false);
            B.Add(cellar, 4, 1, 1, 0, 0, B.Door, false);
            st = Report("기본 구역의 지하 방", d);
            int cellars = st.results.Count(r => r.Ok && r.tiles.Any(t => t.spec.name == "B_Cellar" && t.level == -1));
            Note($"   지하 방이 놓인 시드 {cellars}/{st.n}");
            Check(st.ok >= st.n * 99 / 100 && cellars == 0 && !st.results.Any(r => r.connections.Any(c => c.vertical)),
                "바닥·천장 소켓: 같은 구역의 조각끼리는 위아래로 이어지지 않는다 (중개 방만 자기 구역과 겹친다)");

            // 7. 솟아오르는 중개 방: 구역이 기본 구역의 위층에 놓이고, 입구 조각은 중개 방의 바로 위에 있다
            d = RiseSpec(out bz, out theme);
            st = Report("솟아오르는 중개 방", d);
            bool above = true, over = true;
            foreach (var r in st.results.Where(r => r.Ok))
            {
                if (!r.tiles.Any(t => t.zoneId == theme.id && t.spec.kind != LayoutTileKind.Antechamber)) above = false;
                foreach (var t in r.tiles.Where(t => t.zoneId == theme.id))
                    if (t.level != (t.spec.kind == LayoutTileKind.Antechamber ? 0 : 1)) above = false;
                foreach (var c in r.connections.Where(c => c.vertical))
                {
                    var a = r.tiles[c.tileA]; var b = r.tiles[c.tileB];
                    var room = a.spec.kind == LayoutTileKind.Antechamber ? a : b;
                    var entry = room == a ? b : a;
                    if (room.spec.name != "T_AnteRise" || entry.spec.name != "T_EntFloor" || !Covers(entry, room)
                        || entry.level != room.level + 1 || c.upperTile != entry.index) over = false;
                }
                if (r.connections.Count(c => c.vertical) != r.tiles.Count(t => t.spec.name == "T_AnteRise")) over = false;
            }
            Check(st.ok >= st.n * 99 / 100, "바닥·천장 소켓: 솟아오르는 중개 방으로 시드의 99% 이상이 규칙을 지킨다");
            Check(above, "바닥·천장 소켓: 솟아오르는 중개 방의 구역은 모두 기본 구역의 위층에 놓인다");
            Check(over, "바닥·천장 소켓: 입구 조각은 중개 방의 바로 위 칸에서 위아래로 이어지고, 위 조각으로 적힌다");

            // 8. 떨어지는 구역과 솟아오르는 구역을 함께: 한 구역은 아래층에, 다른 구역은 위층에 놓인다
            d = DropSpec(out bz, out theme, false);
            d.levelMax = 1;
            var high = B.Zone(d, "위", LayoutZoneType.Theme);
            B.Tile(high, "위_Room", LayoutTileKind.Room, 2, 2, B.Wide);
            B.Tile(high, "위_Dead", LayoutTileKind.DeadEnd, 1, 1, B.Wide);
            high.tileCountMin = 3; high.tileCountMax = 4;
            var highRoom = new TileSpec { id = 950, name = "위_AnteRise", zoneId = high.id, kind = LayoutTileKind.Antechamber };
            high.tiles.Add(highRoom);
            B.Add(highRoom, 1, 0, 0, -1, 0, B.Door, false).baseSide = true;
            B.Add(highRoom, 0, 1, -1, 0, 0, B.Door, false).baseSide = true;
            B.Add(highRoom, 2, 1, 1, 0, 0, B.Door, false).baseSide = true;
            B.Vert(highRoom, 0, 0, 1, 1, B.EntV, true);
            var highEntry = new TileSpec { id = 951, name = "위_EntFloor", zoneId = high.id, kind = LayoutTileKind.ZoneEntrance, width = 2, depth = 2 };
            high.tiles.Add(highEntry);
            B.Vert(highEntry, 1, 1, -1, 0, B.EntV, true);
            for (int x = 0; x < 2; x++) { B.Add(highEntry, 2 * x + 1, 0, 0, -1, 0, B.Wide, false); B.Add(highEntry, 2 * x + 1, 4, 0, 1, 0, B.Wide, false); }
            for (int y = 0; y < 2; y++) { B.Add(highEntry, 0, 2 * y + 1, -1, 0, 0, B.Wide, false); B.Add(highEntry, 4, 2 * y + 1, 1, 0, 0, B.Wide, false); }
            st = Report("떨어지는 구역과 솟아오르는 구역", d);
            bool split = true;
            foreach (var r in st.results.Where(r => r.Ok))
            {
                if (!r.tiles.Any(t => t.zoneId == theme.id && t.level == -1) || !r.tiles.Any(t => t.zoneId == high.id && t.level == 1)) split = false;
                foreach (var t in r.tiles.Where(t => t.spec.kind != LayoutTileKind.Antechamber))
                    if ((t.zoneId == theme.id && t.level != -1) || (t.zoneId == high.id && t.level != 1)) split = false;
            }
            Check(st.ok >= st.n * 99 / 100 && split, "바닥·천장 소켓: 떨어지는 구역은 아래층에, 솟아오르는 구역은 위층에 함께 놓인다");
        }
    }
}
// </layout-scenarios>
