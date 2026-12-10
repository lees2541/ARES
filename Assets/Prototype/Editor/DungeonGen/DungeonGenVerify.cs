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
        const string TempSocketCode = "VerifySock";
        /// <summary>소켓 그룹 점검이 만드는 소켓. 점검 도중에 공통 폴더로 옮겨졌다가 돌아온다.</summary>
        const string GroupSocketCode = "VerifyGroup";
        /// <summary>겸용 소켓 점검이 만드는 공통 소켓.</summary>
        const string DualSocketCode = "VerifyDual";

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
            Check(tile.OncePerDungeon, "속성: 최대 개수 1은 \"한 번만\"이다 (지금 생성기가 따르는 값)");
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
            Check(DungeonGenProject.CreateSocket("검사 겸용 구역", DualSocketCode + "Zone", SocketKind.Connect, 2f, 2.6f, Color.magenta, zone, true) == null,
                "겸용 소켓: 구역 그룹으로는 만들지 않는다");
            Check(!DungeonGenProject.CanMoveSocket(dualType, zone, out string dualWhy) && dualWhy.Contains("공통"), "겸용 소켓: 구역 그룹으로 옮길 수 없다");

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
        static void SceneTests(DungeonDefinition dungeon, string tempAssets, string label, string[] tilePrefixes)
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

                GeneratedDungeon root = DungeonSceneImport.BuildInto(scene, dungeon, 1, true, out LayoutResult result, out string error);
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

            SocketType refused = DungeonGenProject.CreateSocket("검사 구역 출입", GroupSocketCode + "Ent", SocketKind.Entrance, 4f, 3.2f, Color.magenta, theme);
            Check(refused == null && !File.Exists(themeSockets + "/" + GroupSocketCode + "Ent.asset"), "소켓 그룹: 출입 소켓은 구역 그룹으로 만들지 않는다");
            Check(!DungeonGenProject.CanMoveSocket(entrance, theme, out string why) && why.Contains("출입"), "소켓 그룹: 출입 소켓은 구역 그룹으로 옮길 수 없다");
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

            // 구역 그룹에 있는 소켓을 출입으로 바꾸면 검사가 잡는다 (저장하지 않는다)
            mine.kind = SocketKind.Entrance;
            Check(TileValidator.ValidateSocket(mine).Exists(i => i.level == IssueLevel.Error && i.message.Contains("공통")), "소켓 그룹: 구역 그룹에 출입 소켓이 있으면 오류가 난다");
            mine.kind = SocketKind.Connect;
            mine.alsoEntrance = true;
            Check(TileValidator.ValidateSocket(mine).Exists(i => i.level == IssueLevel.Error && i.message.Contains("겸용") && i.message.Contains("공통")), "소켓 그룹: 구역 그룹에 겸용 소켓이 있으면 오류가 난다");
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
            foreach (string code in new[] { TempCode, OffCenterCode, DeleteCode })
            {
                string dungeonFolder = DungeonGenProject.DungeonsFolder + "/" + code;
                if (AssetDatabase.IsValidFolder(dungeonFolder)) AssetDatabase.DeleteAsset(dungeonFolder);
            }
            if (AssetDatabase.IsValidFolder(tempAssets)) AssetDatabase.DeleteAsset(tempAssets);
            foreach (string socketCode in new[] { TempSocketCode, GroupSocketCode, DualSocketCode })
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
