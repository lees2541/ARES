using System.Collections.Generic;
using DungeonProto.DungeonGen.Layout;
using UnityEditor;
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    // 관리 창의 "미리보기" 탭: 씬에 조각을 놓지 않고 배치만 계산해 보여 준다 (PM 2026-12-10, 던전 생성 시뮬레이터).
    // 3단계(PM 2026-12-11)부터 탭의 지도는 마우스로 돌려 보는 3D 그림이다 (이 파일 끝의 "3D 지도"). 위에서 본 평면 지도는 "평면" 단추와 "던전 설정" 탭 옆에 남아 있다.
    // 배치 계산은 "씬에 가져오기"와 같은 코드(LayoutGenerator)를 쓰고 시드도 함께 쓰므로, 여기서 본 맵이 그대로 씬에 만들어진다.
    // 던전, 구역, 조각이 바뀌면 다시 계산한다. "던전 설정" 탭의 오른쪽에도 같은 지도를 붙인다.
    public partial class DungeonGenWindow
    {
        const int AllLevels = int.MinValue;
        const float MaxZoom = 12f;
        static readonly int PreviewMapHash = "DungeonGenPreviewMap".GetHashCode();
        static readonly Color MapBackground = new Color(0.13f, 0.14f, 0.16f, 1f);
        static readonly Color MapGrid = new Color(1f, 1f, 1f, 0.05f);
        static readonly Color StartColor = Color.white;
        static readonly Color GoalColor = new Color(1f, 0.82f, 0.2f, 1f);
        static readonly Color SelectColor = new Color(0.3f, 0.85f, 1f, 1f);
        static readonly Color DoorColor = new Color(0.96f, 0.96f, 0.96f, 1f);
        static readonly Color LoopColor = new Color(1f, 0.9f, 0.2f, 1f);
        static readonly Color EntranceColor = new Color(1f, 0.45f, 0.75f, 1f);
        static readonly Color BlockedColor = new Color(0.75f, 0.25f, 0.22f, 1f);
        static readonly string[] RoleNames =
        {
            "시작", "주 경로", "구역 입구 (기본 구역 쪽)", "목표", "구역 입구", "구역 안쪽", "특수 구역", "가지", "막다른 방", "이음 통로", "중개 방",
        };

        /// <summary>지도에 그리는 소켓 하나 (이어진 문이나 막힌 자리).</summary>
        struct PreviewDoor
        {
            /// <summary>맵 좌표(칸).</summary>
            public float x, z;
            /// <summary>문이 놓인 벽이 X 방향으로 뻗는지.</summary>
            public bool alongX;
            public float widthCells;
            public int level;
            public bool entrance, loop, blocked;
            /// <summary>바닥·천장 소켓인지. 칸의 가운데에 눕힌 네모로 그린다 (층은 소켓이 놓인 면).</summary>
            public bool vertical;
            /// <summary>이 소켓을 가진 조각의 번호 (배치의 조각 순서).</summary>
            public int tile;
        }

        [SerializeField] bool previewNames = true, previewPath = true, previewBlocked;
        [SerializeField] int previewLevel = AllLevels;
        [SerializeField] int surveyCount = 50;
        [SerializeField] Vector2 previewSideScroll;
        float previewZoom = 1f;
        Vector2 previewPan;
        float previewDragMoved;

        /// <summary>조각이나 설정 파일이 바뀌었을 수 있을 때 올린다 (Reload). 올라가면 미리보기를 다시 계산한다.</summary>
        int previewEpoch;
        long previewStamp = long.MinValue;
        /// <summary>지금 지도를 계산한 던전과 시드. 적용 전 변경이 있어도 이 둘이 바뀌면 다시 계산한다.</summary>
        [System.NonSerialized] DungeonDefinition previewDungeon;
        [System.NonSerialized] int previewSeed;
        LayoutResult previewResult;
        DungeonLayoutSource previewSource;
        double previewMs;
        readonly List<PreviewDoor> previewDoors = new List<PreviewDoor>();
        readonly List<Vector3> previewPathPoints = new List<Vector3>();
        /// <summary>previewPathPoints 와 같은 순서로, 그 점이 놓인 층 (3D 지도에서 높이를 정한다).</summary>
        readonly List<int> previewPathLevels = new List<int>();
        /// <summary>조각마다, 이어진 소켓 가운데 가장 낮은 층과 가장 높은 층. 둘이 다르면 층을 잇는 조각이다 (층 이동 조각, 층을 바꾸는 구역 입구).</summary>
        int[] previewLinkLow = new int[0], previewLinkHigh = new int[0];
        /// <summary>놓인 조각이 차지하는 가장 낮은 층과 가장 높은 층.</summary>
        int previewBottomLevel, previewTopLevel;
        /// <summary>조각을 그리는 순서 (아래층부터). 위층 조각이 아래층 조각 위에 그려진다.</summary>
        int[] previewOrder = new int[0];
        /// <summary>조각마다, 위에서 볼 때 그 아래에 겹쳐 놓인 다른 조각의 수. 0이 아니면 조금 작게 그려 아래 조각이 보이게 한다.</summary>
        int[] previewUnder = new int[0];
        int previewHover = -1, previewSelected = -1;
        Vector2 previewMouse;

        LayoutSurvey survey;
        DungeonLayoutSource surveySource;
        /// <summary>여러 시드로 돌려 본 던전. 던전을 바꾸면 앞 던전의 통계를 지운다.</summary>
        DungeonDefinition surveyDungeon;
        double surveyMs;

        GUIStyle mapLabel, mapTip;

        /// <summary>미리보기 지도에서 놓인 조각의 가운데 (창 기준 좌표). 화면을 찍는 스크립트가 조각을 고를 때 쓴다.</summary>
        [System.NonSerialized] public Vector2[] PreviewTilePointsInWindow = new Vector2[0];

        /// <summary>미리보기 탭의 지도 칸 (창 기준 좌표). 화면을 찍는 스크립트가 누를 자리가 지도 안인지 볼 때 쓴다.</summary>
        [System.NonSerialized] public Rect PreviewMapRectInWindow;

        /// <summary>지금 미리보기에 그려진 배치. 아직 계산하지 않았으면 null.</summary>
        public LayoutResult PreviewResult => previewResult;

        /// <summary>미리보기에서 선택한 조각의 번호 (배치의 조각 순서). 없으면 -1.</summary>
        public int PreviewSelectedIndex => previewSelected;

        /// <summary>미리보기 지도의 확대 배율. 1이면 화면에 맞춘 크기다.</summary>
        public float PreviewZoom => preview3D ? view3DZoom : previewZoom;

        /// <summary>미리보기에서 놓인 조각 하나를 선택한 상태로 만든다 (화면을 찍을 때 쓴다).</summary>
        public void SelectPreviewTile(int index)
        {
            previewSelected = index;
            Repaint();
        }

        // ───────── 계산 ─────────

        /// <summary>미리보기가 보여 줄 내용이 바뀌었는지 알아보는 값. 시드, 던전, 구역의 설정과 조각 목록이 바뀌면 달라진다.</summary>
        long PreviewStamp()
        {
            long h = 17;
            unchecked
            {
                h = h * 31 + previewEpoch;
                h = h * 31 + importSeed;
                if (dungeon == null) return h;
                h = h * 31 + dungeon.GetHashCode();
                h = h * 31 + EditorUtility.GetDirtyCount(dungeon);
                for (int z = 0; z < dungeon.zones.Count; z++)
                {
                    ZoneDefinition zoneAsset = dungeon.zones[z];
                    if (zoneAsset == null) continue;
                    h = h * 31 + EditorUtility.GetDirtyCount(zoneAsset);
                    h = h * 31 + zoneAsset.tiles.Count;
                }
            }
            return h;
        }

        /// <summary>
        /// 보여 줄 내용이 바뀌었으면 배치를 다시 계산한다. 창을 그리는 도중에 내용이 바뀌지 않게 Layout 때만 계산한다.
        /// </summary>
        void EnsurePreview()
        {
            if (previewResult != null && Event.current != null && Event.current.type != EventType.Layout) return;
            // 적용하지 않은 변경이 있는 동안에는 다시 계산하지 않는다. 값을 적을 때마다 맵을 새로 만들면 느려진다 (PM 2026-12-14)
            // 던전이나 시드를 바꿨으면 적용 전 변경이 있어도 새로 계산한다 (다른 던전의 지도가 남지 않게)
            if (previewResult != null && PendingCount > 0 && previewDungeon == dungeon && previewSeed == importSeed) return;
            long stamp = PreviewStamp();
            if (previewResult != null && stamp == previewStamp) return;
            previewStamp = stamp;
            previewDungeon = dungeon;
            previewSeed = importSeed;

            var watch = System.Diagnostics.Stopwatch.StartNew();
            previewSource = DungeonLayoutSource.Build(dungeon, DungeonGenProject.Settings);
            previewResult = LayoutGenerator.Generate(previewSource.spec, importSeed);
            previewMs = watch.Elapsed.TotalMilliseconds;
            previewHover = -1;
            previewSelected = -1;
            if (previewZone >= previewSource.zones.Count) previewZone = -1;
            view3DPivotSet = false;
            order3DStamp = long.MinValue;
            BuildPreviewShapes();
        }

        /// <summary>배치에서 지도에 그릴 문(이어진 소켓), 막힌 소켓, 주 경로의 선을 뽑아 둔다. 그릴 때마다 프리팹을 뒤지지 않게.</summary>
        void BuildPreviewShapes()
        {
            previewDoors.Clear();
            previewPathPoints.Clear();
            previewPathLevels.Clear();
            previewOrder = new int[0];
            previewUnder = new int[0];
            previewLinkLow = new int[0];
            previewLinkHigh = new int[0];
            previewBottomLevel = previewTopLevel = 0;
            LayoutResult r = previewResult;
            DungeonLayoutSource source = previewSource;
            if (r == null || source == null) return;

            // 그리는 순서는 아래층부터. 같은 층이면 놓인 순서
            int count = r.tiles.Count;
            previewOrder = new int[count];
            previewUnder = new int[count];
            for (int i = 0; i < count; i++) previewOrder[i] = i;
            System.Array.Sort(previewOrder, (a, b) => r.tiles[a].level != r.tiles[b].level ? r.tiles[a].level.CompareTo(r.tiles[b].level) : a.CompareTo(b));
            if (r.stackedCells > 0)
                for (int i = 0; i < count; i++)
                    for (int j = 0; j < count; j++)
                        if (i != j && r.tiles[j].level < r.tiles[i].level && SameCells(r.tiles[i], r.tiles[j])) previewUnder[i]++;
            float units = Mathf.Max(1, source.spec.unitsPerCell);
            float cell = Mathf.Max(0.01f, source.CellSize);

            // 조각 프리팹의 소켓은 한 번씩만 읽는다
            var socketsById = new Dictionary<int, TileSocket[]>();
            float WidthOf(PlacedTile tile, int s)
            {
                int id = tile.spec.id;
                if (!socketsById.TryGetValue(id, out TileSocket[] sockets))
                {
                    sockets = id >= 0 && id < source.tilePrefabs.Count && source.tilePrefabs[id] != null ? source.tilePrefabs[id].Sockets : new TileSocket[0];
                    socketsById[id] = sockets;
                }
                int at = tile.spec.sockets[s].sourceIndex;
                float meters = at >= 0 && at < sockets.Length && sockets[at] != null && sockets[at].type != null ? sockets[at].type.width : 2f;
                return Mathf.Clamp(meters / cell, 0.1f, 1f);
            }

            PreviewDoor At(PlacedTile tile, int s) => new PreviewDoor
            {
                x = tile.socketX[s] / units, z = tile.socketZ[s] / units,
                alongX = tile.socketDZ[s] != 0, widthCells = WidthOf(tile, s), level = tile.socketLevel[s], tile = tile.index,
                vertical = tile.spec.sockets[s].IsVertical,
            };

            // 층을 잇는 조각: 이어진 소켓의 층이 서로 다른 조각
            previewLinkLow = new int[count];
            previewLinkHigh = new int[count];
            previewBottomLevel = int.MaxValue;
            previewTopLevel = int.MinValue;
            for (int i = 0; i < count; i++)
            {
                PlacedTile tile = r.tiles[i];
                previewBottomLevel = Mathf.Min(previewBottomLevel, tile.level);
                previewTopLevel = Mathf.Max(previewTopLevel, tile.TopLevel);
                int low = int.MaxValue, high = int.MinValue;
                for (int s = 0; s < tile.spec.sockets.Count && s < tile.linkTile.Length; s++)
                {
                    if (tile.linkTile[s] < 0) continue;
                    low = Mathf.Min(low, tile.socketLevel[s]);
                    high = Mathf.Max(high, tile.socketLevel[s]);
                }
                previewLinkLow[i] = low;
                previewLinkHigh[i] = high;
            }
            if (count == 0) previewBottomLevel = previewTopLevel = 0;

            for (int c = 0; c < r.connections.Count; c++)
            {
                LayoutConnection link = r.connections[c];
                if (link.tileA < 0 || link.tileA >= r.tiles.Count) continue;
                PlacedTile tile = r.tiles[link.tileA];
                if (link.socketA < 0 || link.socketA >= tile.spec.sockets.Count) continue;
                PreviewDoor door = At(tile, link.socketA);
                door.entrance = link.entrance;
                door.loop = link.loop;
                previewDoors.Add(door);
            }
            for (int i = 0; i < r.tiles.Count; i++)
            {
                PlacedTile tile = r.tiles[i];
                for (int s = 0; s < tile.spec.sockets.Count && s < tile.linkTile.Length; s++)
                {
                    if (tile.linkTile[s] >= 0) continue;
                    PreviewDoor door = At(tile, s);
                    door.blocked = true;
                    door.entrance = tile.spec.sockets[s].entrance;
                    previewDoors.Add(door);
                }
            }

            // 주 경로: 시작 조각에서 주 경로 조각을 놓인 순서대로 잇고, 끝의 구역 입구와 목표(없으면 막다른 방)까지 간다.
            // 조각 가운데에서 이어진 문을 지나 다음 조각 가운데로 가므로 선이 다른 조각 위를 지나지 않는다. 경로마다 (NaN, NaN) 으로 끊는다
            var onPath = new List<PlacedTile>();
            int paths = r.MainPathCount;
            for (int p = 0; p < paths; p++)
            {
                r.MainPathTiles(p, onPath);
                if (onPath.Count < 2) continue;
                previewPathPoints.Add(CenterOf(onPath[0]));
                previewPathLevels.Add(onPath[0].level);
                for (int i = 1; i < onPath.Count; i++)
                {
                    int door = onPath[i - 1].SocketTo(onPath[i]);
                    if (door >= 0)
                    {
                        previewPathPoints.Add(new Vector3(onPath[i - 1].socketX[door] / units, onPath[i - 1].socketZ[door] / units, 0f));
                        previewPathLevels.Add(onPath[i - 1].socketLevel[door]);
                    }
                    previewPathPoints.Add(CenterOf(onPath[i]));
                    // 층을 잇는 조각의 가운데는 들어온 문의 층에 둔다 (선이 조각 안에서 꺾여 올라간다)
                    previewPathLevels.Add(door >= 0 && onPath[i].Levels > 1 ? onPath[i - 1].socketLevel[door] : onPath[i].level);
                }
                previewPathPoints.Add(new Vector3(float.NaN, float.NaN, 0f));
                previewPathLevels.Add(0);
            }
        }

        /// <summary>위에서 볼 때 두 조각이 같은 칸을 하나라도 차지하는지.</summary>
        static bool SameCells(PlacedTile a, PlacedTile b) =>
            a.cellX < b.cellX + b.Width && b.cellX < a.cellX + a.Width && a.cellZ < b.cellZ + b.Depth && b.cellZ < a.cellZ + a.Depth;

        static Vector3 CenterOf(PlacedTile tile) => new Vector3(tile.cellX + tile.Width * 0.5f, tile.cellZ + tile.Depth * 0.5f, 0f);

        DungeonTile PrefabOf(DungeonLayoutSource source, PlacedTile tile)
        {
            int id = tile.spec.id;
            return source != null && id >= 0 && id < source.tilePrefabs.Count ? source.tilePrefabs[id] : null;
        }

        // ───────── 미리보기 탭 ─────────

        void DrawPreviewTab()
        {
            EnsurePreview();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope())
                {
                    DrawPreviewToolbar();
                    Rect area = GUILayoutUtility.GetRect(200f, 200f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                    if (preview3D)
                    {
                        DrawPreview3D(area);
                        GUILayout.Label("왼쪽 끌기: 돌리기 · 오른쪽 끌기: 옮기기 · 휠: 확대 · 조각 누르기: 선택 · 두 번 누르기: 그 조각을 가운데로\n" +
                            "흰 테두리: 시작 · 노란 테두리: 목표 · 흰 선: 주 경로 · 흰 점선: 층을 잇는 길 · 세운 판: 이어진 문(흰색), 고리(노랑), 구역 출입구(분홍)\n" +
                            "층이나 구역을 고르면 나머지는 흐리게 보입니다. 겹친 구역은 \"층 벌리기\"로 떼어 볼 수 있습니다.", wrapMini);
                    }
                    else
                    {
                        DrawPreviewMap(area, true);
                        GUILayout.Label("휠: 확대 · 끌기: 옮기기 · 조각 누르기: 선택 · 위쪽이 북(+Z)입니다.\n" +
                            "흰 테두리: 시작 · 노란 테두리: 목표 · 흰 선: 주 경로 · 흰 막대: 이어진 문 · 노란 막대: 고리 · 분홍 막대: 구역 출입구\n" +
                            "위아래로 겹친 자리는 위층 조각을 조금 작게 그립니다. \"층\"에서 한 층만 골라 볼 수 있습니다.", wrapMini);
                    }
                }
                DrawPreviewSide();
            }
        }

        void DrawPreviewSide()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(320f)))
            {
                previewSideScroll = EditorGUILayout.BeginScrollView(previewSideScroll);
                float labelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 90f;

                GUILayout.Label(dungeon.Label + " · 미리보기", paneTitle);
                GUILayout.Label("씬에 놓지 않고 배치만 계산해 보여 줍니다. 조각이나 설정을 바꾸면 다시 계산합니다.", wrapMini);
                EditorGUILayout.Space();
                DrawSeedRow();

                LayoutResult r = previewResult;
                DungeonLayoutSource source = previewSource;
                EditorGUILayout.Space();
                GUILayout.Label("결과", EditorStyles.boldLabel);
                if (r == null || source == null || r.tiles.Count == 0)
                    DrawPreviewEmpty(r);
                else
                {
                    DrawLayoutSummary(r, source);
                    if (PendingCount > 0)
                        GUILayout.Label(new GUIContent("● 적용 전 변경은 지도에 아직 없습니다", "창 맨 위의 \"적용\"을 누르면 지도가 새 설정으로 다시 만들어집니다."), EditorStyles.miniLabel);
                    GUILayout.Label($"계산 {previewMs:0} ms" + (r.attempt > 0 ? $" · {r.attempt + 1}번째 시도에서 나온 배치" : ""), EditorStyles.miniLabel);
                    EditorGUILayout.Space();
                    DrawZoneLegend(r, source);
                    EditorGUILayout.Space();
                    DrawPreviewOptions(r);
                    EditorGUILayout.Space();
                    DrawPreviewSelection(r, source);
                }

                EditorGUILayout.Space();
                DrawSurvey();

                EditorGUILayout.Space();
                using (new EditorGUI.DisabledScope(r == null || r.tiles.Count == 0))
                {
                    if (GUILayout.Button(new GUIContent("이 시드로 씬에 가져오기…", "\"씬에 가져오기\" 탭으로 갑니다. 시드는 그대로입니다."), GUILayout.Height(24f)))
                    {
                        tab = TabImport;
                        GUI.FocusControl(null);
                    }
                }

                EditorGUIUtility.labelWidth = labelWidth;
                EditorGUILayout.EndScrollView();
            }
        }

        /// <summary>시드 칸. 시드는 "씬에 가져오기" 탭과 같은 값이다.</summary>
        void DrawSeedRow()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                importSeed = EditorGUILayout.IntField(new GUIContent("시드", "같은 시드는 같은 맵이 됩니다. \"씬에 가져오기\" 탭과 같은 값을 씁니다."), importSeed);
                if (GUILayout.Button(new GUIContent("◀", "앞 시드"), EditorStyles.miniButtonLeft, GUILayout.Width(24f))) { importSeed--; GUI.FocusControl(null); }
                if (GUILayout.Button(new GUIContent("▶", "다음 시드"), EditorStyles.miniButtonRight, GUILayout.Width(24f))) { importSeed++; GUI.FocusControl(null); }
                if (GUILayout.Button(new GUIContent("새 시드", "시드를 무작위로 바꿔 다른 던전을 봅니다. 시드가 같으면 같은 던전이 나옵니다."), GUILayout.Width(60f)))
                {
                    importSeed = new System.Random().Next(1, 1000000);
                    GUI.FocusControl(null);
                }
            }
        }

        void DrawPreviewEmpty(LayoutResult r)
        {
            EditorGUILayout.HelpBox("놓인 조각이 없습니다. \"구역과 조각\" 탭에서 조각을 만들거나, \"씬에 가져오기\" 탭에서 예시 던전을 만들어 보세요.", MessageType.Info);
            if (r == null) return;
            for (int i = 0; i < r.problems.Count && i < 8; i++)
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(iconWarning, GUILayout.Width(18f), GUILayout.Height(16f));
                    GUILayout.Label(r.problems[i], wrapMini);
                }
        }

        void DrawZoneLegend(LayoutResult r, DungeonLayoutSource source)
        {
            GUILayout.Label("구역", EditorStyles.boldLabel);
            bool levels = r.maxLevel > r.minLevel;
            for (int z = 0; z < source.zones.Count; z++)
            {
                int count = r.CountZone(z);
                string state;
                if (count > 0)
                {
                    state = $"  {count}개";
                    if (levels)
                    {
                        int low = int.MaxValue, high = int.MinValue;
                        for (int i = 0; i < r.tiles.Count; i++)
                        {
                            if (r.tiles[i].zoneId != z) continue;
                            low = Mathf.Min(low, r.tiles[i].level);
                            high = Mathf.Max(high, r.tiles[i].TopLevel);
                        }
                        state += " · " + DungeonGenLabels.LevelRange(low, high);
                    }
                }
                else state = r.absentZones.Contains(z) ? "  이번 시드에는 나오지 않음" : "  놓이지 않음";
                using (new EditorGUILayout.HorizontalScope())
                {
                    Rect swatch = GUILayoutUtility.GetRect(12f, 12f, GUILayout.Width(12f));
                    swatch.y += 3f;
                    Color c = source.zones[z].color;
                    c.a = count > 0 ? 1f : 0.3f;
                    EditorGUI.DrawRect(swatch, c);
                    using (new EditorGUI.DisabledScope(count == 0))
                        GUILayout.Label(new GUIContent(source.zones[z].Label + state,
                            count == 0 && r.absentZones.Contains(z) ? "등장 풀에서 뽑히지 않았습니다. 규칙을 어긴 것이 아닙니다." : ""), EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                }
            }
        }

        void DrawPreviewOptions(LayoutResult r)
        {
            GUILayout.Label("보기", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                previewNames = EditorGUILayout.ToggleLeft(new GUIContent("조각 이름", "지도의 조각마다 이름을 적습니다."), previewNames, GUILayout.Width(140f));
                previewPath = EditorGUILayout.ToggleLeft(new GUIContent("주 경로", "시작에서 끝까지 이어지는 주 경로를 선으로 그립니다."), previewPath);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                previewBlocked = EditorGUILayout.ToggleLeft(new GUIContent("막힌 소켓", "이어지지 않아 막음이 놓이는 소켓을 붉게 보여 줍니다."), previewBlocked, GUILayout.Width(140f));
                using (new EditorGUI.DisabledScope(!preview3D))
                    previewLinks = EditorGUILayout.ToggleLeft(new GUIContent("층을 잇는 길", "층 이동 조각, 층을 바꾸는 구역 입구, 바닥·천장 소켓으로 이어진 조각을 흰 점선으로 보여 줍니다."), previewLinks);
            }
            bool manyLevels = previewTopLevel > previewBottomLevel;
            using (new EditorGUI.DisabledScope(!preview3D || !manyLevels))
                previewSpread = EditorGUILayout.Slider(new GUIContent("층 벌리기", "층 사이를 벌려, 위아래로 겹친 구역을 떼어 봅니다."), manyLevels ? previewSpread : 0f, 0f, 1f);
            using (new EditorGUI.DisabledScope(!preview3D || previewZone < 0))
                previewZoneMap = EditorGUILayout.ToggleLeft(new GUIContent("구역 지도처럼 보기", "고른 구역만 위에서 봅니다. 구역 하나가 지도 한 장으로 읽히는지 볼 때 씁니다. 주 경로는 그리지 않습니다. 위의 \"구역\"에서 구역을 먼저 고르세요."), previewZoneMap);
        }

        /// <summary>지도 위의 한 줄: 3D와 평면, 층 고르기, 구역 고르기, 위에서 보기, 화면에 맞추기.</summary>
        void DrawPreviewToolbar()
        {
            LayoutResult r = previewResult;
            DungeonLayoutSource source = previewSource;
            using (new EditorGUILayout.HorizontalScope(GUILayout.Height(20f)))
            {
                bool to3D = GUILayout.Toggle(preview3D, new GUIContent("3D", "마우스로 돌려 보는 입체 그림입니다."), EditorStyles.miniButtonLeft, GUILayout.Width(40f));
                bool toFlat = GUILayout.Toggle(!preview3D, new GUIContent("평면", "위에서 본 지도입니다. 문과 고리가 막대로 보입니다."), EditorStyles.miniButtonRight, GUILayout.Width(44f));
                if (to3D && !preview3D) preview3D = true;
                else if (toFlat && preview3D) preview3D = false;
                if (r == null || source == null || r.tiles.Count == 0)
                {
                    GUILayout.FlexibleSpace();
                    return;
                }

                GUILayout.Space(10f);
                int low = previewBottomLevel, high = previewTopLevel;
                if (high > low)
                {
                    GUILayout.Label("층", EditorStyles.miniLabel, GUILayout.Width(16f));
                    if (previewLevel != AllLevels && (previewLevel < low || previewLevel > high)) previewLevel = AllLevels;
                    if (high - low < 7)
                    {
                        if (GUILayout.Toggle(previewLevel == AllLevels, "전체", EditorStyles.miniButtonLeft, GUILayout.Width(40f))) previewLevel = AllLevels;
                        for (int level = high; level >= low; level--)
                        {
                            var content = new GUIContent(level.ToString("+0;-0;0"), DungeonGenLabels.LevelText(level) + "만 봅니다. 여러 층을 차지하는 조각은 그 층들 모두에서 보입니다.");
                            bool on = GUILayout.Toggle(previewLevel == level, content, level == low ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid, GUILayout.Width(30f));
                            if (on && previewLevel != level) previewLevel = level;
                        }
                    }
                    else
                    {
                        var names = new string[high - low + 2];
                        names[0] = "전체";
                        for (int level = low; level <= high; level++) names[level - low + 1] = DungeonGenLabels.LevelText(level);
                        int index = previewLevel == AllLevels ? 0 : previewLevel - low + 1;
                        index = EditorGUILayout.Popup(index, names, GUILayout.Width(90f));
                        previewLevel = index == 0 ? AllLevels : low + index - 1;
                    }
                    GUILayout.Space(10f);
                }
                else previewLevel = AllLevels;

                GUILayout.Label("구역", EditorStyles.miniLabel, GUILayout.Width(26f));
                {
                    var names = new string[source.zones.Count + 1];
                    names[0] = "전체";
                    for (int z = 0; z < source.zones.Count; z++) names[z + 1] = source.zones[z].Label + (r.CountZone(z) == 0 ? " (없음)" : "");
                    int index = EditorGUILayout.Popup(Mathf.Clamp(previewZone + 1, 0, source.zones.Count), names, GUILayout.Width(150f));
                    previewZone = index - 1;
                    if (previewZone < 0) previewZoneMap = false;
                }

                GUILayout.FlexibleSpace();
                if (preview3D)
                {
                    bool top = IsTopView;
                    using (new EditorGUI.DisabledScope(ZoneMapActive))
                    {
                        if (GUILayout.Button(top ? new GUIContent("비스듬히 보기", "처음의 비스듬한 방향으로 돌아갑니다.") : new GUIContent("위에서 보기", "평면 지도와 같은 방향(위쪽이 북)으로 봅니다."),
                            EditorStyles.miniButtonLeft, GUILayout.Width(92f)))
                        {
                            previewYaw = top ? DefaultYaw : 0f;
                            previewPitch = top ? DefaultPitch : 90f;
                        }
                    }
                }
                if (GUILayout.Button(new GUIContent("화면에 맞추기", "확대와 옮긴 자리를 처음으로 되돌립니다."), preview3D ? EditorStyles.miniButtonRight : EditorStyles.miniButton, GUILayout.Width(92f)))
                    FitPreview();
            }
        }

        void DrawPreviewSelection(LayoutResult r, DungeonLayoutSource source)
        {
            GUILayout.Label("선택한 조각", EditorStyles.boldLabel);
            if (previewSelected < 0 || previewSelected >= r.tiles.Count)
            {
                GUILayout.Label("지도에서 조각을 누르세요.", wrapMini);
                return;
            }
            PlacedTile placed = r.tiles[previewSelected];
            DungeonTile prefab = PrefabOf(source, placed);
            GUILayout.Label(prefab != null ? prefab.Label + (prefab.Label != prefab.name ? "  (" + prefab.name + ")" : "") : placed.spec.name, EditorStyles.miniBoldLabel);
            GUILayout.Label(TileLine(placed, source), wrapMini);
            GUILayout.Label($"이어진 문 {placed.ConnectionCount}곳 · 소켓 {placed.spec.sockets.Count}개", wrapMini);
            if (r.stackedCells > 0)
            {
                int shown = 0;
                for (int i = 0; i < r.tiles.Count; i++)
                {
                    PlacedTile other = r.tiles[i];
                    if (i == previewSelected || !SameCells(placed, other)) continue;
                    if (shown == 0) GUILayout.Label("위아래에 놓인 조각 (누르면 선택)", EditorStyles.miniBoldLabel);
                    if (shown++ >= 6) { GUILayout.Label("… 더 있습니다", EditorStyles.miniLabel); break; }
                    DungeonTile otherPrefab = PrefabOf(source, other);
                    string zoneName = other.zoneId >= 0 && other.zoneId < source.zones.Count ? source.zones[other.zoneId].Label : "?";
                    string where = other.level > placed.level ? "위" : "아래";
                    if (GUILayout.Button($"{where} · {zoneName} · {(otherPrefab != null ? otherPrefab.Label : other.spec.name)} · {DungeonGenLabels.LevelRange(other.level, other.TopLevel)}", EditorStyles.miniLabel))
                    {
                        previewSelected = i;
                        if (previewLevel != AllLevels && (previewLevel < other.level || previewLevel > other.TopLevel)) previewLevel = AllLevels;
                        GUIUtility.ExitGUI();
                    }
                }
            }
            if (prefab != null)
                GUILayout.Label(string.IsNullOrEmpty(prefab.description) ? "설명이 없습니다. 조각 표에서 조각을 고르면 적을 수 있습니다." : prefab.description, wrapMini);
            using (new EditorGUI.DisabledScope(prefab == null))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("조각 표에서 보기", "\"구역과 조각\" 탭에서 이 조각을 선택합니다.")))
                {
                    ShowTileInTable(prefab);
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(new GUIContent("프리팹 열기", "지도에서 고른 조각을 프리팹 편집 화면에서 엽니다.")))
                {
                    AssetDatabase.OpenAsset(prefab.gameObject);
                    GUIUtility.ExitGUI();
                }
            }
        }

        string TileLine(PlacedTile placed, DungeonLayoutSource source)
        {
            string zoneName = placed.zoneId >= 0 && placed.zoneId < source.zones.Count ? source.zones[placed.zoneId].Label : "?";
            string role = (int)placed.role >= 0 && (int)placed.role < RoleNames.Length ? RoleNames[(int)placed.role] : placed.role.ToString();
            string kind = DungeonGenLabels.KindNames[Mathf.Clamp((int)placed.spec.kind, 0, DungeonGenLabels.KindNames.Length - 1)];
            string line = $"{zoneName} · {kind} · {placed.spec.width}x{placed.spec.depth}칸" + (role != kind ? " · " + role : "");
            LayoutResult r = previewResult;
            if (placed.level != 0 || placed.Levels > 1 || (r != null && r.maxLevel > r.minLevel))
                line += " · " + DungeonGenLabels.LevelRange(placed.level, placed.TopLevel);
            if (placed.startDistance > 0) line += $" · 시작에서 {placed.startDistance}조각";
            if (placed.zoneDepth >= 0) line += $" · 깊이 {placed.zoneDepth}";
            return line;
        }

        /// <summary>"구역과 조각" 탭으로 가서 그 조각을 표에서 선택한다.</summary>
        void ShowTileInTable(DungeonTile prefab)
        {
            if (prefab == null) return;
            if (prefab.zone != null && zones.Contains(prefab.zone)) zone = prefab.zone;
            else
            {
                // 조각에 적힌 구역이 이 던전의 것이 아니면 목록에서 찾는다
                for (int z = 0; z < zones.Count; z++)
                    if (zones[z] != null && zones[z].FindEntry(prefab) != null) { zone = zones[z]; break; }
            }
            tileAsset = prefab;
            tab = TabZones;
            paneMessage = "";
            RefreshTileStatus();
            ShowIssues(TileValidator.Validate(prefab), prefab.name);
            Repaint();
        }

        // ───────── 여러 시드 통계 ─────────

        void DrawSurvey()
        {
            GUILayout.Label("여러 시드로 돌려 보기", EditorStyles.boldLabel);
            GUILayout.Label("지금 시드부터 차례로 계산해, 대체로 어떻게 나오는지와 한 번도 놓이지 않는 조각을 알려 줍니다.", wrapMini);
            using (new EditorGUILayout.HorizontalScope())
            {
                surveyCount = Mathf.Clamp(EditorGUILayout.IntField(new GUIContent("시드 수", "서로 다른 시드로 몇 번 만들어 볼지입니다 (10~1000)."), surveyCount), 10, 1000);
                if (GUILayout.Button(new GUIContent("돌려 보기", "여러 시드로 던전을 만들어 성공률, 구역과 조각이 나온 횟수를 셉니다."), GUILayout.Width(80f)))
                {
                    RunSurvey();
                    GUIUtility.ExitGUI();
                }
            }
            if (survey != null && surveyDungeon != dungeon)
            {
                survey = null;
                surveySource = null;
            }
            if (survey == null || surveySource == null) return;

            LayoutSurvey s = survey;
            int last = unchecked(s.firstSeed + s.seedCount - 1);
            GUILayout.Label($"시드 {s.firstSeed} ~ {last} ({s.seedCount}개){(s.cancelled ? " · 도중에 멈춤" : "")} · 계산 {surveyMs / 1000.0:0.0}초", EditorStyles.miniLabel);
            GUILayout.Label($"규칙을 모두 지킨 배치 {s.okCount}/{s.seedCount}개", s.okCount == s.seedCount ? EditorStyles.miniLabel : EditorStyles.miniBoldLabel);
            if (s.emptyCount < s.seedCount)
            {
                GUILayout.Label($"조각 평균 {s.tilesAvg:0.#}개 ({s.tilesMin} ~ {s.tilesMax}) · 고리 평균 {s.loopsAvg:0.#}곳 ({s.loopsMin} ~ {s.loopsMax}) · 이음 통로 평균 {s.bridgesAvg:0.#}곳", wrapMini);
                GUILayout.Label($"크기 평균 {s.widthAvg:0.#} x {s.depthAvg:0.#}칸 · 가장 클 때 {s.widthMax} x {s.depthMax}칸", wrapMini);
            }

            if (s.emptyCount < s.seedCount && (s.levelMax > s.levelMin || s.stackedSeeds > 0))
                GUILayout.Label($"층 {DungeonGenLabels.LevelRange(s.levelMin, s.levelMax)} · 다른 구역과 위아래로 겹친 시드 {s.stackedSeeds}개", wrapMini);

            // 구역마다: 나온 시드 수와 조각 수의 범위. 등장 풀에 든 구역은 빠지는 시드가 있는 것이 정상이라 경고로 보이지 않는다
            GUILayout.Label(new GUIContent("구역별", "구역마다 나온 시드 수와 조각 수입니다. 조각 수에는 고리를 잇는 이음 통로와 막다른 방도 들어가므로 구역 설정의 최대보다 많을 수 있습니다."), EditorStyles.miniBoldLabel);
            for (int z = 0; z < surveySource.zones.Count && z < s.zoneSeeds.Length; z++)
            {
                ZoneDefinition zoneAsset = surveySource.zones[z];
                if (zoneAsset == null) continue;
                bool pooled = PoolOf(zoneAsset) != null;
                bool missing = s.zoneSeeds[z] < s.seedCount;
                string text;
                if (s.zoneSeeds[z] == 0) text = $"{zoneAsset.Label}: 한 번도 놓이지 않았습니다.";
                else
                {
                    string range = z < s.zoneTilesMin.Length
                        ? (s.zoneTilesMin[z] == s.zoneTilesMax[z] ? $"조각 {s.zoneTilesMin[z]}개" : $"조각 {s.zoneTilesMin[z]} ~ {s.zoneTilesMax[z]}개") : "";
                    text = missing
                        ? $"{zoneAsset.Label}: 시드 {s.seedCount}개 중 {s.zoneSeeds[z]}개에서 등장 · {range}" + (pooled ? " (등장 풀)" : "")
                        : $"{zoneAsset.Label}: {range}";
                }
                bool warn = s.zoneSeeds[z] == 0 || (missing && !pooled);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (warn) GUILayout.Label(iconWarning, GUILayout.Width(18f), GUILayout.Height(16f));
                    else GUILayout.Space(22f);
                    GUILayout.Label(text, wrapMini);
                }
            }

            // 한 번도 놓이지 않은 조각
            int unused = 0;
            for (int id = 0; id < s.tileSeeds.Length && id < surveySource.tilePrefabs.Count; id++)
                if (s.tileSeeds[id] == 0 && surveySource.tilePrefabs[id] != null) unused++;
            if (unused == 0)
                GUILayout.Label("모든 조각이 한 번 이상 놓였습니다.", EditorStyles.miniLabel);
            else
            {
                GUILayout.Label($"한 번도 놓이지 않은 조각 {unused}개 (누르면 조각 표에서 선택)", EditorStyles.miniBoldLabel);
                int shown = 0;
                for (int id = 0; id < s.tileSeeds.Length && id < surveySource.tilePrefabs.Count; id++)
                {
                    DungeonTile prefab = surveySource.tilePrefabs[id];
                    if (s.tileSeeds[id] != 0 || prefab == null) continue;
                    if (shown++ >= 20) { GUILayout.Label($"… 그 밖에 {unused - 20}개", EditorStyles.miniLabel); break; }
                    ZoneTileEntry entry = prefab.zone != null ? prefab.zone.FindEntry(prefab) : null;
                    bool zeroWeight = entry != null && entry.mainWeight <= 0f && entry.branchWeight <= 0f;
                    if (GUILayout.Button(prefab.Label + (prefab.Label != prefab.name ? "  (" + prefab.name + ")" : "") + (zeroWeight ? "  · 가중치 0" : ""), EditorStyles.miniLabel))
                    {
                        ShowTileInTable(prefab);
                        GUIUtility.ExitGUI();
                    }
                }
            }

            // 규칙을 지키지 못한 시드와 그때 나온 문제
            if (s.failedSeeds.Count > 0)
            {
                GUILayout.Label("규칙을 지키지 못한 시드 (누르면 그 시드를 봅니다)", EditorStyles.miniBoldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    for (int i = 0; i < s.failedSeeds.Count && i < 6; i++)
                        if (GUILayout.Button(s.failedSeeds[i].ToString(), EditorStyles.miniButton, GUILayout.MinWidth(40f)))
                        {
                            importSeed = s.failedSeeds[i];
                            GUI.FocusControl(null);
                        }
                    GUILayout.FlexibleSpace();
                }
                for (int i = 0; i < s.problems.Count && i < 5; i++)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label(iconWarning, GUILayout.Width(18f), GUILayout.Height(16f));
                        GUILayout.Label($"시드 {s.problems[i].Value}개: {s.problems[i].Key}", wrapMini);
                    }
            }
        }

        /// <summary>지금 시드부터 "시드 수"만큼 통계를 돌리고 결과를 돌려준다 (화면을 찍을 때 쓴다). "돌려 보기"를 누른 것과 같다.</summary>
        public LayoutSurvey RunPreviewSurvey()
        {
            RunSurvey();
            Repaint();
            return survey;
        }

        void RunSurvey()
        {
            AssetDatabase.SaveAssets();
            surveySource = DungeonLayoutSource.Build(dungeon, DungeonGenProject.Settings);
            surveyDungeon = dungeon;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                survey = LayoutSurvey.Run(surveySource.spec, importSeed, surveyCount, (done, total) =>
                    !EditorUtility.DisplayCancelableProgressBar("여러 시드로 돌려 보기", $"{done}/{total}", (float)done / total));
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            surveyMs = watch.Elapsed.TotalMilliseconds;
        }

        // ───────── "던전 설정" 탭 옆의 미리보기 ─────────

        void DrawPreviewBeside()
        {
            EnsurePreview();
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                float labelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 40f;
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("미리보기", paneTitle, GUILayout.Width(70f));
                    GUILayout.FlexibleSpace();
                    using (new EditorGUILayout.HorizontalScope(GUILayout.Width(250f)))
                        DrawSeedRow();
                }
                EditorGUIUtility.labelWidth = labelWidth;

                Rect area = GUILayoutUtility.GetRect(200f, 200f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                DrawPreviewMap(area, false);

                LayoutResult r = previewResult;
                if (r == null || r.tiles.Count == 0)
                    GUILayout.Label("놓인 조각이 없습니다. \"구역과 조각\" 탭에서 조각을 먼저 만드세요.", wrapMini);
                else
                {
                    int width = r.maxCellX - r.minCellX + 1, depth = r.maxCellZ - r.minCellZ + 1;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (r.problems.Count > 0) GUILayout.Label(iconWarning, GUILayout.Width(18f), GUILayout.Height(16f));
                        GUILayout.Label($"조각 {r.tiles.Count}개 · 고리 {r.loopCount}곳 · 이음 통로 {r.bridgeCount}곳 · {width} x {depth}칸" +
                            (r.problems.Count > 0 ? $" · 지키지 못한 규칙 {r.problems.Count}건" : ""), wrapMini);
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button(new GUIContent("자세히", "\"미리보기\" 탭에서 확대하고, 조각을 고르고, 여러 시드로 돌려 볼 수 있습니다."), EditorStyles.miniButton, GUILayout.Width(54f)))
                        {
                            tab = TabPreview;
                            GUI.FocusControl(null);
                        }
                    }
                }
            }
        }

        // ───────── 지도 ─────────

        /// <summary>
        /// 배치를 위에서 본 지도로 그린다. interactive 면 휠로 확대하고, 끌어서 옮기고, 조각을 눌러 고를 수 있다.
        /// 위쪽이 북(+Z)이다 (조각 미리보기와 같다).
        /// </summary>
        void DrawPreviewMap(Rect area, bool interactive)
        {
            EnsureMapStyles();

            Event e = Event.current;
            LayoutResult r = previewResult;
            DungeonLayoutSource source = previewSource;
            if (e.type == EventType.Repaint) EditorGUI.DrawRect(area, MapBackground);
            if (r == null || source == null || r.tiles.Count == 0 || area.width < 20f || area.height < 20f)
            {
                if (r != null && r.tiles.Count == 0) GUI.Label(area, "놓인 조각이 없습니다", mapLabel);
                return;
            }

            int cellsX = r.maxCellX - r.minCellX + 1, cellsZ = r.maxCellZ - r.minCellZ + 1;
            const float pad = 14f;
            float fit = Mathf.Max(1f, Mathf.Min((area.width - pad * 2f) / cellsX, (area.height - pad * 2f) / cellsZ));
            float zoom = interactive ? previewZoom : 1f;
            Vector2 pan = interactive ? previewPan : Vector2.zero;

            GUI.BeginClip(area);
            var local = new Rect(0f, 0f, area.width, area.height);
            float ppc = fit * zoom;
            float x0 = (local.width - cellsX * ppc) * 0.5f + pan.x;
            float y0 = (local.height - cellsZ * ppc) * 0.5f + pan.y;

            // 맵 좌표(칸)를 화면 좌표로. z 는 위쪽이 커지게 뒤집는다
            Vector2 ToScreen(float cx, float cz) => new Vector2(x0 + (cx - r.minCellX) * ppc, y0 + (r.maxCellZ + 1 - cz) * ppc);
            Rect RectOf(PlacedTile tile)
            {
                Vector2 topLeft = ToScreen(tile.cellX, tile.cellZ + tile.Depth);
                return new Rect(topLeft.x, topLeft.y, tile.Width * ppc, tile.Depth * ppc);
            }
            bool Shown(int level) => previewLevel == AllLevels || level == previewLevel;
            // 여러 층을 차지하는 조각은 그 층들 모두에서 보인다
            bool ShownTile(PlacedTile tile) => (previewLevel == AllLevels || (tile.level <= previewLevel && previewLevel <= tile.TopLevel))
                && (previewZone < 0 || tile.zoneId == previewZone);
            // 아래에 다른 조각이 있는 조각은 조금 작게 그려, 아래 조각의 가장자리가 보이게 한다 (모든 층을 볼 때만)
            float stackInset = Mathf.Clamp(ppc * 0.14f, 2f, 7f);
            Rect DrawRectOf(int index)
            {
                Rect rect = RectOf(r.tiles[index]);
                int under = previewLevel == AllLevels && index < previewUnder.Length ? Mathf.Min(previewUnder[index], 2) : 0;
                if (under == 0) return rect;
                float inset = Mathf.Min(stackInset * under, Mathf.Min(rect.width, rect.height) * 0.3f);
                return new Rect(rect.x + inset, rect.y + inset, rect.width - inset * 2f, rect.height - inset * 2f);
            }
            int TileAt(Vector2 point)
            {
                if (!local.Contains(point) || previewOrder.Length != r.tiles.Count) return -1;
                // 위에 그려진 조각부터 찾는다
                for (int k = previewOrder.Length - 1; k >= 0; k--)
                {
                    int i = previewOrder[k];
                    if (ShownTile(r.tiles[i]) && DrawRectOf(i).Contains(point)) return i;
                }
                return -1;
            }

            if (interactive)
            {
                int id = GUIUtility.GetControlID(PreviewMapHash, FocusType.Passive, local);
                switch (e.GetTypeForControl(id))
                {
                    case EventType.ScrollWheel:
                        if (!local.Contains(e.mousePosition)) break;
                        {
                            float next = Mathf.Clamp(previewZoom * (1f - e.delta.y * 0.06f), 1f, MaxZoom);
                            // 마우스 아래의 자리가 그대로 있게 옮긴다
                            Vector2 center = local.center + previewPan;
                            previewPan = e.mousePosition - (e.mousePosition - center) * (next / previewZoom) - local.center;
                            previewZoom = next;
                            if (Mathf.Approximately(previewZoom, 1f)) previewPan = Vector2.zero;
                            e.Use();
                            Repaint();
                        }
                        break;
                    case EventType.MouseDown:
                        if (!local.Contains(e.mousePosition)) break;
                        GUIUtility.hotControl = id;
                        previewDragMoved = 0f;
                        GUI.FocusControl(null);
                        e.Use();
                        break;
                    case EventType.MouseDrag:
                        if (GUIUtility.hotControl != id) break;
                        previewDragMoved += e.delta.magnitude;
                        if (previewDragMoved > 3f) previewPan += e.delta;
                        e.Use();
                        Repaint();
                        break;
                    case EventType.MouseUp:
                        if (GUIUtility.hotControl != id) break;
                        GUIUtility.hotControl = 0;
                        if (previewDragMoved <= 3f && e.button == 0) previewSelected = TileAt(e.mousePosition);
                        e.Use();
                        Repaint();
                        break;
                    case EventType.MouseMove:
                        {
                            int over = TileAt(e.mousePosition);
                            previewMouse = e.mousePosition;
                            if (over != previewHover || over >= 0)
                            {
                                previewHover = over;
                                Repaint();
                            }
                        }
                        break;
                }
            }

            if (e.type == EventType.Repaint)
            {
                // 칸 격자
                if (ppc >= 6f)
                {
                    for (int i = 0; i <= cellsX; i++) EditorGUI.DrawRect(new Rect(x0 + i * ppc, y0, 1f, cellsZ * ppc), MapGrid);
                    for (int j = 0; j <= cellsZ; j++) EditorGUI.DrawRect(new Rect(x0, y0 + j * ppc, cellsX * ppc, 1f), MapGrid);
                }

                bool report = interactive;
                if (report && PreviewTilePointsInWindow.Length != r.tiles.Count) PreviewTilePointsInWindow = new Vector2[r.tiles.Count];

                // 조각. 아래층부터 그려 위층 조각이 위에 오게 한다. 한 층만 볼 때는 다른 층의 조각을 먼저 흐리게 깐다
                for (int pass = 0; pass < 2; pass++)
                for (int k = 0; k < r.tiles.Count && previewOrder.Length == r.tiles.Count; k++)
                {
                    int i = previewOrder[k];
                    PlacedTile tile = r.tiles[i];
                    if (ShownTile(tile) != (pass == 1)) continue;
                    Rect rect = DrawRectOf(i);
                    if (report) PreviewTilePointsInWindow[i] = GUIUtility.GUIToScreenPoint(rect.center) - position.position;
                    if (rect.xMax < 0f || rect.yMax < 0f || rect.x > local.width || rect.y > local.height) continue;

                    Color fill = tile.zoneId >= 0 && tile.zoneId < source.zones.Count ? source.zones[tile.zoneId].color : Color.gray;
                    bool main = tile.role == TileRole.Start || tile.role == TileRole.MainPath || tile.role == TileRole.Goal;
                    if (tile.role == TileRole.Bridge) fill = Color.Lerp(fill, Color.white, 0.3f);
                    else if (previewPath && !main) fill = Color.Lerp(fill, MapBackground, 0.3f);
                    fill.a = pass == 1 ? 1f : 0.18f;
                    var inner = new Rect(rect.x + 1f, rect.y + 1f, Mathf.Max(1f, rect.width - 2f), Mathf.Max(1f, rect.height - 2f));
                    // 다른 조각 위에 놓인 조각은 어두운 테를 둘러 아래 조각과 구분한다
                    if (pass == 1 && previewLevel == AllLevels && i < previewUnder.Length && previewUnder[i] > 0)
                        EditorGUI.DrawRect(new Rect(inner.x - 2f, inner.y - 2f, inner.width + 4f, inner.height + 4f), new Color(0f, 0f, 0f, 0.55f));
                    EditorGUI.DrawRect(inner, fill);

                    if (pass == 0) continue;
                    if (i == previewSelected) Outline(inner, SelectColor, 3f);
                    else if (tile.role == TileRole.Start) Outline(inner, StartColor, 2f);
                    else if (tile.role == TileRole.Goal) Outline(inner, GoalColor, 2f);
                    else if (interactive && i == previewHover) Outline(inner, new Color(1f, 1f, 1f, 0.7f), 1f);
                }

                // 주 경로
                if (previewPath && previewPathPoints.Count > 1)
                {
                    Handles.color = new Color(1f, 1f, 1f, 0.75f);
                    var line = new List<Vector3>();
                    for (int i = 0; i < previewPathPoints.Count; i++)
                    {
                        Vector3 p = previewPathPoints[i];
                        if (float.IsNaN(p.x))
                        {
                            if (line.Count > 1) Handles.DrawAAPolyLine(2.5f, line.ToArray());
                            line.Clear();
                            continue;
                        }
                        Vector2 s = ToScreen(p.x, p.y);
                        line.Add(new Vector3(s.x, s.y, 0f));
                    }
                    if (line.Count > 1) Handles.DrawAAPolyLine(2.5f, line.ToArray());
                    Handles.color = Color.white;
                }

                // 문 (이어진 소켓)과 막힌 소켓
                float thick = Mathf.Clamp(ppc * 0.16f, 3f, 7f);
                for (int i = 0; i < previewDoors.Count; i++)
                {
                    PreviewDoor door = previewDoors[i];
                    if (door.blocked && !previewBlocked) continue;
                    if (!Shown(door.level)) continue;
                    Vector2 at = ToScreen(door.x, door.z);
                    float length = Mathf.Max(4f, door.widthCells * ppc);
                    float t = door.blocked ? Mathf.Max(2f, thick * 0.5f) : thick;
                    Rect bar = door.alongX ? new Rect(at.x - length * 0.5f, at.y - t * 0.5f, length, t) : new Rect(at.x - t * 0.5f, at.y - length * 0.5f, t, length);
                    // 바닥·천장 소켓은 칸의 가운데에 네모로 (막힌 것은 작게)
                    if (door.vertical)
                    {
                        float side = door.blocked ? Mathf.Max(4f, length * 0.4f) : Mathf.Max(6f, length * 0.7f);
                        bar = new Rect(at.x - side * 0.5f, at.y - side * 0.5f, side, side);
                    }
                    Color c = door.blocked ? BlockedColor : door.loop ? LoopColor : door.entrance ? EntranceColor : DoorColor;
                    if (!door.blocked) EditorGUI.DrawRect(new Rect(bar.x - 1f, bar.y - 1f, bar.width + 2f, bar.height + 2f), new Color(0f, 0f, 0f, 0.7f));
                    EditorGUI.DrawRect(bar, c);
                }

                // 이름
                for (int i = 0; i < r.tiles.Count; i++)
                {
                    PlacedTile tile = r.tiles[i];
                    if (!ShownTile(tile)) continue;
                    // 모든 층을 볼 때 위에 다른 조각이 덮인 조각의 이름은 적지 않는다 (글자가 겹친다)
                    if (previewLevel == AllLevels && r.stackedCells > 0 && CoveredInMap(r, i)) continue;
                    Rect rect = DrawRectOf(i);
                    if (rect.width < 30f || rect.height < 14f) continue;
                    string text = tile.role == TileRole.Start ? "시작" : tile.role == TileRole.Goal ? "목표" : "";
                    // 이름을 적을지는 들여 그리기 전의 너비로 정한다. 들인 너비로 보면 같은 조각인데 겹친 것만 이름이 빠진다
                    // 지도 위에 단추 줄이 생겨 지도가 조금 작아졌다. 전에 이름이 보이던 두 칸 너비 조각에서 이름이 빠지지 않게 기준을 조금 낮춘다
                    if (previewNames && RectOf(tile).width >= 52f)
                    {
                        DungeonTile prefab = PrefabOf(source, tile);
                        string name = FitMapName(prefab != null ? prefab.Label : tile.spec.name, rect.width - 6f);
                        text = text.Length > 0 && rect.height >= 28f ? text + "\n" + name : text.Length > 0 ? text : name;
                    }
                    if ((tile.level != 0 || tile.Levels > 1) && rect.height >= 28f) text += (text.Length > 0 ? "\n" : "") + DungeonGenLabels.LevelRange(tile.level, tile.TopLevel);
                    if (text.Length == 0) continue;
                    var labelRect = new Rect(rect.x + 3f, rect.y + 2f, rect.width - 6f, rect.height - 4f);
                    // 가운데가 덮이지 않았어도 글자가 위층 조각과 닿으면 두 이름이 겹쳐 읽힌다. 아래 조각의 이름을 뺀다
                    if (previewLevel == AllLevels && r.stackedCells > 0)
                    {
                        Rect textRect = MapTextRect(labelRect, text);
                        bool under = false;
                        for (int k = 0; k < r.tiles.Count && !under; k++)
                        {
                            PlacedTile other = r.tiles[k];
                            if (k == i || other.level <= tile.level || !ShownTile(other)) continue;
                            under = DrawRectOf(k).Overlaps(textRect);
                        }
                        if (under) continue;
                    }
                    Color before = GUI.contentColor;
                    GUI.contentColor = new Color(0f, 0f, 0f, 0.85f);
                    GUI.Label(new Rect(labelRect.x + 1f, labelRect.y + 1f, labelRect.width, labelRect.height), text, mapLabel);
                    GUI.contentColor = before;
                    GUI.Label(labelRect, text, mapLabel);
                }

                // 마우스를 올린 조각의 이름과 설명
                if (interactive && GUIUtility.hotControl == 0) DrawMapTip(local, previewHover);
            }
            GUI.EndClip();
        }

        void EnsureMapStyles()
        {
            if (mapLabel != null) return;
            mapLabel = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip, wordWrap = false };
            mapLabel.normal.textColor = Color.white;
            mapTip = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true, richText = true, padding = new RectOffset(6, 6, 4, 4) };
            mapTip.normal.textColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        }

        /// <summary>마우스를 올린 조각의 이름, 구역과 층, 설명을 마우스 옆의 상자로 보여 준다.</summary>
        void DrawMapTip(Rect local, int index)
        {
            LayoutResult r = previewResult;
            DungeonLayoutSource source = previewSource;
            if (r == null || source == null || index < 0 || index >= r.tiles.Count) return;
            PlacedTile tile = r.tiles[index];
            DungeonTile prefab = PrefabOf(source, tile);
            string title = prefab != null ? prefab.Label + (prefab.Label != prefab.name ? "  (" + prefab.name + ")" : "") : tile.spec.name;
            string body = "<b>" + title + "</b>\n" + TileLine(tile, source);
            if (prefab != null && !string.IsNullOrEmpty(prefab.description)) body += "\n" + prefab.description;
            var content = new GUIContent(body);
            float width = Mathf.Min(280f, local.width - 8f);
            float height = mapTip.CalcHeight(content, width);
            float tx = Mathf.Clamp(previewMouse.x + 16f, 4f, Mathf.Max(4f, local.width - width - 4f));
            float ty = previewMouse.y + 18f;
            if (ty + height > local.height - 4f) ty = Mathf.Max(4f, previewMouse.y - height - 8f);
            var box = new Rect(tx, ty, width, height);
            EditorGUI.DrawRect(new Rect(box.x - 1f, box.y - 1f, box.width + 2f, box.height + 2f), new Color(1f, 1f, 1f, 0.25f));
            EditorGUI.DrawRect(box, new Color(0.08f, 0.08f, 0.09f, 0.96f));
            GUI.Label(box, content, mapTip);
        }

        /// <summary>가운데에 맞춰 적는 이름이 실제로 차지하는 자리 (칸보다 짧은 이름은 칸의 가운데 일부만 쓴다).</summary>
        Rect MapTextRect(Rect labelRect, string text)
        {
            mapNameContent.text = text;
            Vector2 size = mapLabel.CalcSize(mapNameContent);
            float w = Mathf.Min(labelRect.width, size.x), h = Mathf.Min(labelRect.height, size.y);
            return new Rect(labelRect.center.x - w * 0.5f, labelRect.center.y - h * 0.5f, w, h);
        }

        /// <summary>미리보기의 확대와 옮긴 자리를 처음으로 되돌린다 ("화면에 맞추기"와 같다. 화면을 찍을 때 쓴다).</summary>
        public void FitPreview()
        {
            previewZoom = 1f;
            previewPan = Vector2.zero;
            view3DZoom = 1f;
            view3DPan = Vector2.zero;
            view3DPivotSet = false;
            Repaint();
        }

        /// <summary>위에서 볼 때 이 조각의 가운데가 더 위층의 다른 조각에 덮였는지.</summary>
        static bool CoveredInMap(LayoutResult r, int index)
        {
            PlacedTile tile = r.tiles[index];
            float cx = tile.cellX + tile.Width * 0.5f, cz = tile.cellZ + tile.Depth * 0.5f;
            for (int i = 0; i < r.tiles.Count; i++)
            {
                PlacedTile other = r.tiles[i];
                if (i == index || other.level <= tile.level) continue;
                if (cx > other.cellX && cx < other.cellX + other.Width && cz > other.cellZ && cz < other.cellZ + other.Depth) return true;
            }
            return false;
        }

        static readonly GUIContent mapNameContent = new GUIContent();
        readonly Dictionary<string, string> mapNameCache = new Dictionary<string, string>();

        /// <summary>
        /// 지도의 조각 칸에 들어가게 이름을 줄인다. 넘치면 앞의 구역 코드(첫 밑줄까지)를 떼고, 그래도 넘치면 끝을 말줄임표로 줄인다.
        /// 가운데 정렬로 그냥 자르면 긴 이름의 앞뒤가 다 잘려 읽을 수 없다.
        /// </summary>
        string FitMapName(string name, float width)
        {
            if (string.IsNullOrEmpty(name)) return "";
            // 칸 크기가 같은 조각이 많다. 같은 너비에서는 한 번만 잰다
            float rounded = Mathf.Round(width);
            if (mapNameCache.Count > 512) mapNameCache.Clear();
            string key = name + "|" + rounded.ToString("0");
            if (mapNameCache.TryGetValue(key, out string fitted)) return fitted;

            float Measure(string text)
            {
                mapNameContent.text = text;
                return mapLabel.CalcSize(mapNameContent).x;
            }
            fitted = name;
            if (Measure(fitted) > rounded)
            {
                int cut = fitted.IndexOf('_');
                if (cut > 0 && cut < fitted.Length - 1) fitted = fitted.Substring(cut + 1);
                if (Measure(fitted) > rounded)
                {
                    while (fitted.Length > 1 && Measure(fitted + "…") > rounded) fitted = fitted.Substring(0, fitted.Length - 1);
                    fitted += "…";
                }
            }
            mapNameCache[key] = fitted;
            return fitted;
        }

        // ───────── 3D 지도 ─────────
        // 조각을 겉 크기 x 층 수의 반투명 상자로 그린다. 에디터의 미리보기 렌더러를 쓰지 않고, 직접 계산한 직교 투영으로 창에 그린다.
        // 맵 좌표: x, z 는 칸, y 는 높이(칸 단위). 화면: 처음 방향(돌림 0, 기울기 90)이 평면 지도와 같다 (위쪽이 북)

        const float DefaultYaw = 35f, DefaultPitch = 36f;
        const float MinPitch = 8f, MinZoom3D = 0.4f;
        static readonly int Preview3DHash = "DungeonGenPreview3D".GetHashCode();
        static readonly Color Map3DBackground = new Color(0.07f, 0.08f, 0.1f, 1f);
        static readonly Vector3[] quad3D = new Vector3[4];
        static readonly Vector3[] loop3D = new Vector3[5];
        static readonly Vector3[] seg3D = new Vector3[2];
        static readonly Vector2[] cube3D = new Vector2[8];

        [SerializeField] bool preview3D = true;
        [SerializeField] float previewYaw = DefaultYaw, previewPitch = DefaultPitch;
        [SerializeField] float previewSpread;
        [SerializeField] bool previewLinks = true, previewZoneMap;
        [SerializeField] int previewZone = -1;
        float view3DZoom = 1f;
        Vector2 view3DPan;
        /// <summary>돌리는 중심 (맵 좌표). 처음에는 보이는 조각 전체의 가운데, 조각을 두 번 누르면 그 조각.</summary>
        Vector3 view3DPivot;
        bool view3DPivotSet;
        int view3DPivotTile = -1;
        int view3DButton;
        bool view3DSkipClick;

        // 이번에 그리는 투영 (DrawPreview3D 가 채운다)
        float v3Yaw, v3Pitch, v3CosY, v3SinY, v3CosP, v3SinP, v3LevelH, v3Gap, v3Ppc;
        Vector2 v3Origin;
        /// <summary>보이는 옆면: x 쪽은 0이면 서쪽 면, 1이면 동쪽 면. z 쪽은 0이면 남쪽 면, 1이면 북쪽 면.</summary>
        int v3FaceX, v3FaceZ;
        bool v3Sides;

        // 조각마다의 상자. 모서리 번호는 ix + iy*2 + iz*4 (iy 1이 윗면)
        long order3DStamp = long.MinValue;
        Vector3[] boxMin = new Vector3[0], boxMax = new Vector3[0];
        Vector2[] boxUnit = new Vector2[0], boxPoints = new Vector2[0];
        Rect[] boxUnitRects = new Rect[0], boxRects = new Rect[0];
        float[] boxDepth = new float[0];
        /// <summary>그리는 순서 (먼 조각부터).</summary>
        int[] order3D = new int[0];
        /// <summary>조각마다: 0 보임, 1 흐리게, 2 그리지 않음.</summary>
        byte[] state3D = new byte[0];
        int[] doorHead = new int[0], doorNext = new int[0];
        int[] sortIndegree = new int[0], sortHead = new int[0];
        bool[] sortDone = new bool[0];
        readonly List<int> sortEdgeTo = new List<int>(), sortEdgeNext = new List<int>();
        Vector3[] line3D = new Vector3[64];
        int shown3D, dimmed3D, hidden3D;

        /// <summary>위에서 똑바로 내려다보고 있는지 (평면 지도와 같은 방향).</summary>
        bool IsTopView => previewPitch >= 89.5f && Mathf.Abs(Mathf.DeltaAngle(previewYaw, 0f)) < 0.5f;

        /// <summary>고른 구역만 위에서 보는 "구역 지도처럼 보기"가 켜져 있는지.</summary>
        bool ZoneMapActive => preview3D && previewZoneMap && previewZone >= 0;

        /// <summary>미리보기 탭의 지도가 3D 그림인지 (거짓이면 평면 지도).</summary>
        public bool Preview3D
        {
            get => preview3D;
            set { preview3D = value; Repaint(); }
        }

        /// <summary>3D 지도를 돌린 각도 (도). 0이면 위쪽이 북이다.</summary>
        public float PreviewYaw => ZoneMapActive ? 0f : previewYaw;

        /// <summary>3D 지도를 내려다보는 기울기 (도). 90이면 똑바로 위에서 본다.</summary>
        public float PreviewPitch => ZoneMapActive ? 90f : previewPitch;

        /// <summary>미리보기 지도를 옮긴 거리 (화면 픽셀).</summary>
        public Vector2 PreviewPan => preview3D ? view3DPan : previewPan;

        /// <summary>3D 지도를 돌리는 중심 (칸 좌표, y 는 높이).</summary>
        public Vector3 PreviewPivot => view3DPivot;

        /// <summary>3D 지도에서 그대로 보이는 조각, 흐리게 보이는 조각, 그리지 않는 조각의 수 (마지막으로 그린 때).</summary>
        public int Preview3DShown => shown3D;
        public int Preview3DDimmed => dimmed3D;
        public int Preview3DHidden => hidden3D;

        /// <summary>3D 지도를 보는 방향을 정한다 (화면을 찍을 때 쓴다).</summary>
        public void SetPreviewCamera(float yaw, float pitch)
        {
            previewYaw = Mathf.Repeat(yaw + 180f, 360f) - 180f;
            previewPitch = Mathf.Clamp(pitch, MinPitch, 90f);
            Repaint();
        }

        /// <summary>층 벌리기 (0~1), 볼 층(AllLevels 는 int.MinValue), 볼 구역(-1 은 전체), 구역 지도처럼 보기를 정한다 (화면을 찍을 때 쓴다).</summary>
        public void SetPreviewFilter(float spread, int level, int zone, bool zoneMap)
        {
            previewSpread = Mathf.Clamp01(spread);
            previewLevel = level;
            previewZone = zone;
            previewZoneMap = zoneMap && zone >= 0;
            Repaint();
        }

        float LevelY(int level) => (level - previewBottomLevel) * v3LevelH * (1f + v3Gap);

        /// <summary>맵 좌표를 배율 1, 원점 0의 화면 좌표로 옮긴다. depth 는 클수록 멀다.</summary>
        Vector2 Unit3D(float x, float y, float z, out float depth)
        {
            float away = x * v3SinY + z * v3CosY;
            depth = away * v3CosP - y * v3SinP;
            return new Vector2(x * v3CosY - z * v3SinY, -(y * v3CosP + away * v3SinP));
        }

        Vector2 Screen3D(float x, float y, float z) => v3Origin + Unit3D(x, y, z, out _) * v3Ppc;

        byte TileState3D(PlacedTile tile)
        {
            bool inZone = previewZone < 0 || tile.zoneId == previewZone;
            if (!inZone && ZoneMapActive) return 2;
            bool inLevel = previewLevel == AllLevels || (tile.level <= previewLevel && previewLevel <= tile.TopLevel);
            return (byte)(inZone && inLevel ? 0 : 1);
        }

        static float Cross2(Vector2 a, Vector2 b, Vector2 p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

        static bool InQuad(Vector2 p, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float s1 = Cross2(a, b, p), s2 = Cross2(b, c, p), s3 = Cross2(c, d, p), s4 = Cross2(d, a, p);
            return (s1 >= 0f && s2 >= 0f && s3 >= 0f && s4 >= 0f) || (s1 <= 0f && s2 <= 0f && s3 <= 0f && s4 <= 0f);
        }

        /// <summary>화면의 한 점이 조각 상자의 보이는 면(윗면, 옆면 둘) 안에 있는지.</summary>
        bool InBox3D(int tile, Vector2 p)
        {
            int b = tile * 8;
            if (InQuad(p, boxPoints[b + 2], boxPoints[b + 3], boxPoints[b + 7], boxPoints[b + 6])) return true;
            if (!v3Sides) return false;
            int fx = v3FaceX, fz = v3FaceZ * 4;
            return InQuad(p, boxPoints[b + fx], boxPoints[b + fx + 4], boxPoints[b + fx + 6], boxPoints[b + fx + 2])
                || InQuad(p, boxPoints[b + fz], boxPoints[b + fz + 1], boxPoints[b + fz + 3], boxPoints[b + fz + 2]);
        }

        Vector2 TopCenter3D(int tile)
        {
            int b = tile * 8;
            return (boxPoints[b + 2] + boxPoints[b + 7]) * 0.5f;
        }

        /// <summary>
        /// 조각 상자의 모서리를 투영하고, 먼 조각부터 그리는 순서를 정한다. 보는 방향이나 배치가 바뀐 때만 다시 계산한다.
        /// 두 상자는 서로 겹치지 않으므로, 둘을 가르는 축을 찾으면 어느 쪽이 뒤인지 알 수 있다. 화면에서 겹치는 쌍만 따져 순서를 세운다.
        /// </summary>
        void Ensure3DOrder(LayoutResult r)
        {
            int count = r.tiles.Count;
            long stamp;
            unchecked
            {
                stamp = previewStamp * 31 + count;
                stamp = stamp * 31 + Mathf.RoundToInt(v3Yaw * 100f);
                stamp = stamp * 31 + Mathf.RoundToInt(v3Pitch * 100f);
                stamp = stamp * 31 + Mathf.RoundToInt(v3Gap * 1000f);
                stamp = stamp * 31 + Mathf.RoundToInt(v3LevelH * 1000f);
            }
            if (stamp == order3DStamp && order3D.Length == count) return;
            order3DStamp = stamp;
            if (order3D.Length != count)
            {
                boxMin = new Vector3[count];
                boxMax = new Vector3[count];
                boxUnit = new Vector2[count * 8];
                boxPoints = new Vector2[count * 8];
                boxUnitRects = new Rect[count];
                boxRects = new Rect[count];
                boxDepth = new float[count];
                order3D = new int[count];
                state3D = new byte[count];
                doorHead = new int[count];
                sortIndegree = new int[count];
                sortHead = new int[count];
                sortDone = new bool[count];
            }

            const float inset = 0.03f;
            for (int i = 0; i < count; i++)
            {
                PlacedTile tile = r.tiles[i];
                var min = new Vector3(tile.cellX + inset, LevelY(tile.level), tile.cellZ + inset);
                var max = new Vector3(tile.cellX + tile.Width - inset, LevelY(tile.TopLevel) + v3LevelH * 0.9f, tile.cellZ + tile.Depth - inset);
                boxMin[i] = min;
                boxMax[i] = max;
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                for (int c = 0; c < 8; c++)
                {
                    Vector2 u = Unit3D((c & 1) != 0 ? max.x : min.x, (c & 2) != 0 ? max.y : min.y, (c & 4) != 0 ? max.z : min.z, out _);
                    boxUnit[i * 8 + c] = u;
                    x0 = Mathf.Min(x0, u.x); y0 = Mathf.Min(y0, u.y); x1 = Mathf.Max(x1, u.x); y1 = Mathf.Max(y1, u.y);
                }
                boxUnitRects[i] = Rect.MinMaxRect(x0, y0, x1, y1);
                Unit3D((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f, (min.z + max.z) * 0.5f, out boxDepth[i]);
                sortIndegree[i] = 0;
                sortHead[i] = -1;
                sortDone[i] = false;
                doorHead[i] = -1;
            }

            // 뒤에 있는 조각에서 앞에 있는 조각으로 가는 화살표를 세운다
            sortEdgeTo.Clear();
            sortEdgeNext.Clear();
            float gx = v3SinY * v3CosP, gz = v3CosY * v3CosP;
            for (int i = 0; i < count; i++)
                for (int j = i + 1; j < count; j++)
                {
                    if (!boxUnitRects[i].Overlaps(boxUnitRects[j])) continue;
                    // behind: 1이면 i 가 뒤, -1이면 j 가 뒤. 높이로 갈리면 아래가 뒤다 (위에서 내려다보므로)
                    int behind = 0;
                    if (boxMax[i].y <= boxMin[j].y) behind = 1;
                    else if (boxMax[j].y <= boxMin[i].y) behind = -1;
                    else if (Mathf.Abs(gx) > 1e-4f && boxMax[i].x <= boxMin[j].x) behind = gx > 0f ? -1 : 1;
                    else if (Mathf.Abs(gx) > 1e-4f && boxMax[j].x <= boxMin[i].x) behind = gx > 0f ? 1 : -1;
                    else if (Mathf.Abs(gz) > 1e-4f && boxMax[i].z <= boxMin[j].z) behind = gz > 0f ? -1 : 1;
                    else if (Mathf.Abs(gz) > 1e-4f && boxMax[j].z <= boxMin[i].z) behind = gz > 0f ? 1 : -1;
                    if (behind == 0) continue;
                    int from = behind > 0 ? i : j, to = behind > 0 ? j : i;
                    sortEdgeTo.Add(to);
                    sortEdgeNext.Add(sortHead[from]);
                    sortHead[from] = sortEdgeTo.Count - 1;
                    sortIndegree[to]++;
                }

            // 뒤에 아무것도 남지 않은 조각 가운데 가장 먼 것부터 그린다. 서로 물려 풀리지 않으면 남은 것 가운데 가장 먼 것을 그린다
            for (int k = 0; k < count; k++)
            {
                int pick = -1, loose = -1;
                for (int i = 0; i < count; i++)
                {
                    if (sortDone[i]) continue;
                    if (loose < 0 || boxDepth[i] > boxDepth[loose]) loose = i;
                    if (sortIndegree[i] == 0 && (pick < 0 || boxDepth[i] > boxDepth[pick])) pick = i;
                }
                if (pick < 0) pick = loose;
                order3D[k] = pick;
                sortDone[pick] = true;
                for (int edge = sortHead[pick]; edge >= 0; edge = sortEdgeNext[edge]) sortIndegree[sortEdgeTo[edge]]--;
            }

            // 문은 그 소켓을 가진 조각을 그린 바로 뒤에 그린다
            if (doorNext.Length != previewDoors.Count) doorNext = new int[previewDoors.Count];
            for (int d = previewDoors.Count - 1; d >= 0; d--)
            {
                int owner = previewDoors[d].tile;
                if (owner < 0 || owner >= count) { doorNext[d] = -1; continue; }
                doorNext[d] = doorHead[owner];
                doorHead[owner] = d;
            }
        }

        static void Face3D(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
        {
            quad3D[0] = a; quad3D[1] = b; quad3D[2] = c; quad3D[3] = d;
            Handles.color = color;
            Handles.DrawAAConvexPolygon(quad3D);
        }

        static void Loop3D(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color, float width)
        {
            loop3D[0] = a; loop3D[1] = b; loop3D[2] = c; loop3D[3] = d; loop3D[4] = a;
            Handles.color = color;
            Handles.DrawAAPolyLine(width, 5, loop3D);
        }

        static void Line3D(Vector2 a, Vector2 b, Color color, float width)
        {
            seg3D[0] = a; seg3D[1] = b;
            Handles.color = color;
            Handles.DrawAAPolyLine(width, 2, seg3D);
        }

        /// <summary>점선. Handles.DrawDottedLine 은 창 안에서 점이 너무 잘아 실선처럼 보여서 토막을 직접 그린다.</summary>
        static void Dashed3D(Vector2 a, Vector2 b, Color color, float width, float dash, float gap)
        {
            float length = (b - a).magnitude;
            if (length < 0.5f) return;
            Vector2 dir = (b - a) / length;
            for (float at = 0f; at < length; at += dash + gap)
                Line3D(a + dir * at, a + dir * Mathf.Min(length, at + dash), color, width);
        }

        /// <summary>화면의 네모(글자가 차지할 자리)가 조각 상자의 보이는 면과 닿는지. 네모의 모서리, 변의 가운데, 한가운데를 본다.</summary>
        bool BoxTouches3D(int tile, Rect rect)
        {
            if (!boxRects[tile].Overlaps(rect)) return false;
            for (int ix = 0; ix <= 2; ix++)
                for (int iy = 0; iy <= 2; iy++)
                    if (InBox3D(tile, new Vector2(rect.x + rect.width * 0.5f * ix, rect.y + rect.height * 0.5f * iy))) return true;
            return rect.Contains(TopCenter3D(tile));
        }

        void DrawPreview3D(Rect area)
        {
            EnsureMapStyles();

            Event e = Event.current;
            LayoutResult r = previewResult;
            DungeonLayoutSource source = previewSource;
            if (e.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(area, Map3DBackground);
                PreviewMapRectInWindow = new Rect(GUIUtility.GUIToScreenPoint(area.position) - position.position, area.size);
            }
            if (r == null || source == null || r.tiles.Count == 0 || area.width < 20f || area.height < 20f)
            {
                if (r != null && r.tiles.Count == 0) GUI.Label(area, "놓인 조각이 없습니다", mapLabel);
                return;
            }

            int count = r.tiles.Count;
            bool zoneMap = ZoneMapActive;

            // 그릴 조각이 차지하는 자리 (구역 지도처럼 볼 때는 그 구역만)
            int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue, lowLevel = int.MaxValue, highLevel = int.MinValue;
            for (int i = 0; i < count; i++)
            {
                PlacedTile tile = r.tiles[i];
                if (TileState3D(tile) == 2) continue;
                minX = Mathf.Min(minX, tile.cellX); maxX = Mathf.Max(maxX, tile.cellX + tile.Width);
                minZ = Mathf.Min(minZ, tile.cellZ); maxZ = Mathf.Max(maxZ, tile.cellZ + tile.Depth);
                lowLevel = Mathf.Min(lowLevel, tile.level); highLevel = Mathf.Max(highLevel, tile.TopLevel);
            }
            if (minX > maxX)
            {
                GUI.Label(area, "이 구역은 이번 맵에 나오지 않았습니다", mapLabel);
                return;
            }

            // 보는 방향
            v3Yaw = zoneMap ? 0f : previewYaw;
            v3Pitch = zoneMap ? 90f : Mathf.Clamp(previewPitch, MinPitch, 90f);
            v3LevelH = source.LevelHeight / Mathf.Max(0.01f, source.CellSize);
            v3Gap = zoneMap || previewTopLevel <= previewBottomLevel ? 0f : Mathf.Clamp01(previewSpread) * 2.5f;
            v3CosY = Mathf.Cos(v3Yaw * Mathf.Deg2Rad); v3SinY = Mathf.Sin(v3Yaw * Mathf.Deg2Rad);
            v3CosP = Mathf.Cos(v3Pitch * Mathf.Deg2Rad); v3SinP = Mathf.Sin(v3Pitch * Mathf.Deg2Rad);
            if (v3Pitch >= 89.99f) { v3CosP = 0f; v3SinP = 1f; }
            v3Sides = v3CosP > 0.02f;
            v3FaceX = v3SinY * v3CosP < 0f ? 1 : 0;
            v3FaceZ = v3CosY * v3CosP < 0f ? 1 : 0;

            float yLow = LevelY(lowLevel), yHigh = LevelY(highLevel) + v3LevelH;
            float ex = (maxX - minX) * 0.5f, ez = (maxZ - minZ) * 0.5f, ey = (yHigh - yLow) * 0.5f;
            if (view3DPivotSet && view3DPivotTile >= 0 && view3DPivotTile < count && TileState3D(r.tiles[view3DPivotTile]) != 2)
            {
                PlacedTile at = r.tiles[view3DPivotTile];
                view3DPivot = new Vector3(at.cellX + at.Width * 0.5f, (LevelY(at.level) + LevelY(at.TopLevel) + v3LevelH) * 0.5f, at.cellZ + at.Depth * 0.5f);
            }
            else
            {
                view3DPivotSet = false;
                view3DPivot = new Vector3(minX + ex, yLow + ey, minZ + ez);
            }

            // 화면에 맞는 배율. 돌려도 크기가 출렁이지 않게 가로는 대각선 길이로 맞추고, 위에서 똑바로 볼 때는 평면 지도처럼 꽉 채운다
            const float pad = 24f;
            float w = Mathf.Max(10f, area.width - pad * 2f), h = Mathf.Max(10f, area.height - pad * 2f);
            float radius = Mathf.Max(0.5f, Mathf.Sqrt(ex * ex + ez * ez));
            float loose = Mathf.Min(w / (2f * radius), h / (2f * (radius * v3SinP + ey * v3CosP)));
            float tight = Mathf.Min(w / Mathf.Max(1f, 2f * ex), h / Mathf.Max(1f, 2f * ez));
            float flat = Mathf.Clamp01((v3Pitch - 75f) / 15f) * Mathf.Clamp01(1f - Mathf.Abs(Mathf.DeltaAngle(v3Yaw, 0f)) / 15f);
            float fit = Mathf.Max(1f, Mathf.Lerp(loose, tight, flat));
            v3Ppc = fit * view3DZoom;

            GUI.BeginClip(area);
            var local = new Rect(0f, 0f, area.width, area.height);
            v3Origin = Vector2.zero;
            v3Origin = local.center + view3DPan - Unit3D(view3DPivot.x, view3DPivot.y, view3DPivot.z, out _) * v3Ppc;

            Ensure3DOrder(r);
            shown3D = dimmed3D = hidden3D = 0;
            for (int i = 0; i < count; i++)
            {
                byte state = TileState3D(r.tiles[i]);
                state3D[i] = state;
                if (state == 0) shown3D++;
                else if (state == 1) dimmed3D++;
                else hidden3D++;
                for (int c = 0; c < 8; c++) boxPoints[i * 8 + c] = v3Origin + boxUnit[i * 8 + c] * v3Ppc;
                Rect unit = boxUnitRects[i];
                boxRects[i] = new Rect(v3Origin.x + unit.x * v3Ppc, v3Origin.y + unit.y * v3Ppc, unit.width * v3Ppc, unit.height * v3Ppc);
            }

            // 앞에 그려진 조각부터 찾는다. 그대로 보이는 조각이 흐린 조각보다 먼저다
            int TileAt(Vector2 point)
            {
                if (!local.Contains(point)) return -1;
                for (int wanted = 0; wanted < 2; wanted++)
                    for (int k = count - 1; k >= 0; k--)
                    {
                        int i = order3D[k];
                        if (state3D[i] == wanted && boxRects[i].Contains(point) && InBox3D(i, point)) return i;
                    }
                return -1;
            }

            int id = GUIUtility.GetControlID(Preview3DHash, FocusType.Passive, local);
            switch (e.GetTypeForControl(id))
            {
                case EventType.ScrollWheel:
                    if (!local.Contains(e.mousePosition)) break;
                    {
                        float next = Mathf.Clamp(view3DZoom * (1f - e.delta.y * 0.06f), MinZoom3D, MaxZoom);
                        // 마우스 아래의 자리가 그대로 있게 옮긴다
                        Vector2 center = local.center + view3DPan;
                        view3DPan = e.mousePosition - (e.mousePosition - center) * (next / view3DZoom) - local.center;
                        view3DZoom = next;
                        e.Use();
                        Repaint();
                    }
                    break;
                case EventType.MouseDown:
                    if (!local.Contains(e.mousePosition)) break;
                    GUIUtility.hotControl = id;
                    previewDragMoved = 0f;
                    view3DButton = e.button;
                    view3DSkipClick = false;
                    GUI.FocusControl(null);
                    if (e.button == 0 && e.clickCount == 2)
                    {
                        // 두 번 누른 조각을 가운데로 가져오고, 그 조각을 중심으로 돌린다
                        int at = TileAt(e.mousePosition);
                        if (at >= 0)
                        {
                            view3DPivotTile = at;
                            view3DPivotSet = true;
                            view3DPan = Vector2.zero;
                            previewSelected = at;
                            view3DSkipClick = true;
                        }
                    }
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) break;
                    previewDragMoved += e.delta.magnitude;
                    if (previewDragMoved > 3f)
                    {
                        // 왼쪽 단추는 돌리기, 오른쪽과 가운데 단추는 옮기기. 구역 지도처럼 볼 때는 방향이 고정이라 왼쪽도 옮긴다
                        if (view3DButton == 0 && !zoneMap)
                        {
                            previewYaw = Mathf.Repeat(previewYaw + e.delta.x * 0.4f + 180f, 360f) - 180f;
                            previewPitch = Mathf.Clamp(previewPitch + e.delta.y * 0.4f, MinPitch, 90f);
                        }
                        else view3DPan += e.delta;
                    }
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id) break;
                    GUIUtility.hotControl = 0;
                    if (previewDragMoved <= 3f && e.button == 0 && !view3DSkipClick) previewSelected = TileAt(e.mousePosition);
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseMove:
                    {
                        int over = TileAt(e.mousePosition);
                        previewMouse = e.mousePosition;
                        if (over != previewHover || over >= 0)
                        {
                            previewHover = over;
                            Repaint();
                        }
                    }
                    break;
            }

            if (e.type == EventType.Repaint)
            {
                Color handlesBefore = Handles.color;
                float guideY = LevelY(lowLevel);

                // 바닥의 칸 격자 (가장 낮은 층)
                if (v3Ppc >= 6f)
                {
                    var gridColor = new Color(1f, 1f, 1f, 0.05f);
                    for (int x = minX; x <= maxX; x++) Line3D(Screen3D(x, guideY, minZ), Screen3D(x, guideY, maxZ), gridColor, 1f);
                    for (int z = minZ; z <= maxZ; z++) Line3D(Screen3D(minX, guideY, z), Screen3D(maxX, guideY, z), gridColor, 1f);
                }

                // 층마다의 테두리와 층 이름. 위에서 똑바로 보면 겹치므로 비스듬히 볼 때만
                if (highLevel > lowLevel && v3CosP > 0.2f)
                {
                    for (int level = lowLevel; level <= highLevel; level++)
                    {
                        float y = LevelY(level);
                        Vector2 a = Screen3D(minX, y, minZ), b = Screen3D(maxX, y, minZ), c = Screen3D(maxX, y, maxZ), d = Screen3D(minX, y, maxZ);
                        bool picked = previewLevel == level;
                        Loop3D(a, b, c, d, new Color(1f, 1f, 1f, picked ? 0.55f : 0.3f), picked ? 1.5f : 1f);
                        Vector2 left = a;
                        if (b.x < left.x) left = b;
                        if (c.x < left.x) left = c;
                        if (d.x < left.x) left = d;
                        var labelAt = new Rect(Mathf.Max(2f, left.x - 46f), left.y - 8f, 42f, 16f);
                        Color before = GUI.contentColor;
                        GUI.contentColor = new Color(1f, 1f, 1f, picked ? 1f : 0.6f);
                        GUI.Label(labelAt, DungeonGenLabels.LevelText(level), mapLabel);
                        GUI.contentColor = before;
                    }
                }

                if (PreviewTilePointsInWindow.Length != count) PreviewTilePointsInWindow = new Vector2[count];
                float doorHeight = v3LevelH * 0.6f;

                // 조각 상자. 먼 것부터 그려 가까운 것이 위에 오게 한다
                for (int k = 0; k < count; k++)
                {
                    int i = order3D[k];
                    PlacedTile tile = r.tiles[i];
                    PreviewTilePointsInWindow[i] = GUIUtility.GUIToScreenPoint(TopCenter3D(i)) - position.position;
                    int state = state3D[i];
                    if (state == 2) continue;
                    Rect rect = boxRects[i];
                    if (rect.xMax < 0f || rect.yMax < 0f || rect.x > local.width || rect.y > local.height) continue;

                    Color fill = tile.zoneId >= 0 && tile.zoneId < source.zones.Count ? source.zones[tile.zoneId].color : Color.gray;
                    bool main = tile.role == TileRole.Start || tile.role == TileRole.MainPath || tile.role == TileRole.Goal;
                    if (tile.role == TileRole.Bridge) fill = Color.Lerp(fill, Color.white, 0.3f);
                    else if (previewPath && !main) fill = Color.Lerp(fill, Map3DBackground, 0.3f);
                    float alpha = state == 0 ? 1f : 0.14f;
                    int b = i * 8, fx = v3FaceX, fz = v3FaceZ * 4;

                    if (v3Sides)
                    {
                        Face3D(boxPoints[b + fx], boxPoints[b + fx + 4], boxPoints[b + fx + 6], boxPoints[b + fx + 2],
                            new Color(fill.r * 0.5f, fill.g * 0.5f, fill.b * 0.5f, 0.6f * alpha));
                        Face3D(boxPoints[b + fz], boxPoints[b + fz + 1], boxPoints[b + fz + 3], boxPoints[b + fz + 2],
                            new Color(fill.r * 0.7f, fill.g * 0.7f, fill.b * 0.7f, 0.6f * alpha));
                    }
                    Face3D(boxPoints[b + 2], boxPoints[b + 3], boxPoints[b + 7], boxPoints[b + 6], new Color(fill.r, fill.g, fill.b, 0.72f * alpha));

                    // 테두리. 선택, 시작, 목표는 굵게
                    Color edge = Color.Lerp(fill, Color.white, 0.55f);
                    edge.a = 0.9f * alpha;
                    float edgeWidth = 1.5f;
                    if (state == 0)
                    {
                        if (i == previewSelected) { edge = SelectColor; edgeWidth = 3.5f; }
                        else if (tile.role == TileRole.Start) { edge = StartColor; edgeWidth = 2.5f; }
                        else if (tile.role == TileRole.Goal) { edge = GoalColor; edgeWidth = 2.5f; }
                        else if (i == previewHover) { edge = Color.white; edgeWidth = 2f; }
                    }
                    if (v3Sides)
                    {
                        Loop3D(boxPoints[b + fx], boxPoints[b + fx + 4], boxPoints[b + fx + 6], boxPoints[b + fx + 2], edge, edgeWidth);
                        Loop3D(boxPoints[b + fz], boxPoints[b + fz + 1], boxPoints[b + fz + 3], boxPoints[b + fz + 2], edge, edgeWidth);
                    }
                    Loop3D(boxPoints[b + 2], boxPoints[b + 3], boxPoints[b + 7], boxPoints[b + 6], edge, edgeWidth);

                    // 문과 막힌 소켓
                    for (int d = doorHead[i]; d >= 0; d = doorNext[d])
                    {
                        PreviewDoor door = previewDoors[d];
                        if (door.blocked && !previewBlocked) continue;
                        bool faint = state != 0 || (previewLevel != AllLevels && door.level != previewLevel);
                        Color c = door.blocked ? BlockedColor : door.loop ? LoopColor : door.entrance ? EntranceColor : DoorColor;
                        c.a = faint ? 0.18f : 0.95f;
                        float half = door.widthCells * 0.5f, y = LevelY(door.level);
                        float ax = door.alongX ? half : 0f, az = door.alongX ? 0f : half;
                        if (door.vertical)
                        {
                            // 바닥·천장 소켓: 소켓이 놓인 면에 눕힌 네모 (막힌 것은 작게)
                            float q = door.blocked ? half * 0.5f : half;
                            Vector2 v0 = Screen3D(door.x - q, y, door.z - q), v1 = Screen3D(door.x + q, y, door.z - q);
                            Vector2 v2 = Screen3D(door.x + q, y, door.z + q), v3 = Screen3D(door.x - q, y, door.z + q);
                            Face3D(v0, v1, v2, v3, new Color(c.r, c.g, c.b, c.a * 0.85f));
                            if (!faint) Loop3D(v0, v1, v2, v3, new Color(0f, 0f, 0f, 0.65f), 1f);
                            continue;
                        }
                        Vector2 p0 = Screen3D(door.x - ax, y, door.z - az), p1 = Screen3D(door.x + ax, y, door.z + az);
                        if (v3CosP < 0.15f)
                        {
                            // 위에서 보면 세운 판이 선으로 보인다. 평면 지도처럼 굵은 막대로 그린다
                            if (!faint) Line3D(p0, p1, new Color(0f, 0f, 0f, 0.7f), door.blocked ? 4f : 7f);
                            Line3D(p0, p1, c, door.blocked ? 2.5f : 5f);
                            continue;
                        }
                        float top = y + (door.blocked ? doorHeight * 0.5f : doorHeight);
                        Vector2 p2 = Screen3D(door.x + ax, top, door.z + az), p3 = Screen3D(door.x - ax, top, door.z - az);
                        Face3D(p0, p1, p2, p3, new Color(c.r, c.g, c.b, c.a * 0.85f));
                        if (!faint) Loop3D(p0, p1, p2, p3, new Color(0f, 0f, 0f, 0.65f), 1f);
                    }
                }

                // 주 경로. 구역 지도처럼 볼 때는 그리지 않는다 (그 구역의 지도에는 없는 선이다)
                if (previewPath && !zoneMap && previewPathPoints.Count > 1 && previewPathLevels.Count == previewPathPoints.Count)
                {
                    Handles.color = new Color(1f, 1f, 1f, 0.8f);
                    if (line3D.Length < previewPathPoints.Count) line3D = new Vector3[previewPathPoints.Count * 2];
                    int n = 0;
                    for (int i = 0; i < previewPathPoints.Count; i++)
                    {
                        Vector3 p = previewPathPoints[i];
                        if (float.IsNaN(p.x))
                        {
                            if (n > 1) Handles.DrawAAPolyLine(2.5f, n, line3D);
                            n = 0;
                            continue;
                        }
                        line3D[n++] = Screen3D(p.x, LevelY(previewPathLevels[i]) + v3LevelH * 0.1f, p.y);
                    }
                    if (n > 1) Handles.DrawAAPolyLine(2.5f, n, line3D);
                }

                // 층을 잇는 길: 이어진 소켓의 층이 서로 다른 조각에 흰 점선을 세운다
                if (previewLinks && previewLinkLow.Length == count && previewLinkHigh.Length == count)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (state3D[i] == 2 || previewLinkLow[i] >= previewLinkHigh[i]) continue;
                        PlacedTile tile = r.tiles[i];
                        // 보는 쪽에 가까운 모서리 안쪽에 세운다. 그 자리의 세로선은 화면에서 옆면 위에 놓여, 윗면에 적는 조각 이름과 겹치지 않는다
                        float cx = v3FaceX == 1 ? tile.cellX + tile.Width - 0.28f : tile.cellX + 0.28f;
                        float cz = v3FaceZ == 1 ? tile.cellZ + tile.Depth - 0.28f : tile.cellZ + 0.28f;
                        Vector2 low = Screen3D(cx, LevelY(previewLinkLow[i]) + v3LevelH * 0.1f, cz);
                        Vector2 high = Screen3D(cx, LevelY(previewLinkHigh[i]) + v3LevelH * 0.1f, cz);
                        var linkColor = new Color(1f, 1f, 1f, state3D[i] == 0 ? 0.95f : 0.3f);
                        Handles.color = linkColor;
                        if ((high - low).sqrMagnitude > 16f)
                        {
                            Dashed3D(low, high, linkColor, 2f, 3f, 3f);
                            Handles.color = linkColor;
                            Handles.DrawSolidDisc(low, Vector3.forward, 3f);
                            Handles.DrawSolidDisc(high, Vector3.forward, 3f);
                        }
                        else
                        {
                            // 위에서 보면 점선이 한 점이 된다. 고리로 표시한다
                            Handles.DrawSolidDisc(low, Vector3.forward, 2.5f);
                            Handles.DrawWireDisc(low, Vector3.forward, 6f);
                        }
                    }
                }
                Handles.color = handlesBefore;

                // 이름. 윗면의 가운데에 적고, 더 가까운 조각에 가려진 자리에는 적지 않는다
                for (int k = 0; k < count; k++)
                {
                    int i = order3D[k];
                    if (state3D[i] != 0) continue;
                    PlacedTile tile = r.tiles[i];
                    int b = i * 8;
                    float x0 = Mathf.Min(Mathf.Min(boxPoints[b + 2].x, boxPoints[b + 3].x), Mathf.Min(boxPoints[b + 7].x, boxPoints[b + 6].x));
                    float x1 = Mathf.Max(Mathf.Max(boxPoints[b + 2].x, boxPoints[b + 3].x), Mathf.Max(boxPoints[b + 7].x, boxPoints[b + 6].x));
                    float y0 = Mathf.Min(Mathf.Min(boxPoints[b + 2].y, boxPoints[b + 3].y), Mathf.Min(boxPoints[b + 7].y, boxPoints[b + 6].y));
                    float y1 = Mathf.Max(Mathf.Max(boxPoints[b + 2].y, boxPoints[b + 3].y), Mathf.Max(boxPoints[b + 7].y, boxPoints[b + 6].y));
                    // 비스듬히 보면 윗면이 마름모라 글자가 들어갈 자리가 좁다
                    float roomX = (x1 - x0) * (v3Sides ? 0.72f : 1f) - 6f, roomY = (y1 - y0) * (v3Sides ? 0.8f : 1f) - 4f;
                    if (roomX < 26f || roomY < 12f) continue;
                    Vector2 center = TopCenter3D(i);
                    if (center.x < 0f || center.y < 0f || center.x > local.width || center.y > local.height) continue;

                    string text = tile.role == TileRole.Start ? "시작" : tile.role == TileRole.Goal ? "목표" : "";
                    if (previewNames && roomX >= 44f)
                    {
                        DungeonTile prefab = PrefabOf(source, tile);
                        string name = FitMapName(prefab != null ? prefab.Label : tile.spec.name, roomX);
                        text = text.Length > 0 && roomY >= 26f ? text + "\n" + name : text.Length > 0 ? text : name;
                    }
                    if (text.Length == 0) continue;
                    var labelRect = new Rect(center.x - roomX * 0.5f, center.y - roomY * 0.5f, roomX, roomY);
                    // 글자가 더 높이 올라온 가까운 조각에 닿으면 적지 않는다. 적으면 그 조각의 이름처럼 읽힌다 (아래층 조각의 이름이 위층 조각 위에 뜬다).
                    // 높이가 같은 이웃은 윗면을 가리지 못하므로 따지지 않는다 (따지면 가려지지 않은 이름까지 빠진다)
                    Rect textRect = MapTextRect(labelRect, text);
                    textRect = new Rect(textRect.x - 2f, textRect.y - 1f, textRect.width + 4f, textRect.height + 2f);
                    bool covered = false;
                    for (int kk = k + 1; kk < count && !covered; kk++)
                    {
                        int j = order3D[kk];
                        covered = state3D[j] == 0 && boxMax[j].y > boxMax[i].y + 0.01f && BoxTouches3D(j, textRect);
                    }
                    if (covered) continue;
                    Color before = GUI.contentColor;
                    GUI.contentColor = new Color(0f, 0f, 0f, 0.85f);
                    GUI.Label(new Rect(labelRect.x + 1f, labelRect.y + 1f, labelRect.width, labelRect.height), text, mapLabel);
                    GUI.contentColor = before;
                    GUI.Label(labelRect, text, mapLabel);
                }

                DrawViewCube(local);
                if (zoneMap && previewZone < source.zones.Count)
                    GUI.Label(new Rect(8f, 6f, local.width - 80f, 16f), "구역 지도: " + source.zones[previewZone].Label, EditorStyles.whiteMiniLabel);

                // 마우스를 올린 조각의 이름과 설명
                if (GUIUtility.hotControl == 0) DrawMapTip(local, previewHover);
            }
            GUI.EndClip();
        }

        /// <summary>오른쪽 위의 작은 방향 상자. 지금 어느 쪽에서 보고 있는지 알려 준다 (위, 동·서, 남·북).</summary>
        void DrawViewCube(Rect local)
        {
            const float size = 15f;
            var at = new Vector2(local.width - 40f, 40f);
            for (int c = 0; c < 8; c++)
                cube3D[c] = at + Unit3D((c & 1) != 0 ? 1f : -1f, (c & 2) != 0 ? 1f : -1f, (c & 4) != 0 ? 1f : -1f, out _) * size;
            Color before = Handles.color;
            int fx = v3FaceX, fz = v3FaceZ * 4;
            var edge = new Color(1f, 1f, 1f, 0.55f);
            if (v3Sides)
            {
                Face3D(cube3D[fx], cube3D[fx + 4], cube3D[fx + 6], cube3D[fx + 2], new Color(0.3f, 0.33f, 0.38f, 0.95f));
                Face3D(cube3D[fz], cube3D[fz + 1], cube3D[fz + 3], cube3D[fz + 2], new Color(0.38f, 0.42f, 0.48f, 0.95f));
                Loop3D(cube3D[fx], cube3D[fx + 4], cube3D[fx + 6], cube3D[fx + 2], edge, 1f);
                Loop3D(cube3D[fz], cube3D[fz + 1], cube3D[fz + 3], cube3D[fz + 2], edge, 1f);
            }
            Face3D(cube3D[2], cube3D[3], cube3D[7], cube3D[6], new Color(0.5f, 0.55f, 0.62f, 0.95f));
            Loop3D(cube3D[2], cube3D[3], cube3D[7], cube3D[6], edge, 1f);
            Handles.color = before;

            Vector2 topAt = (cube3D[2] + cube3D[7]) * 0.5f;
            if (v3Sides)
            {
                if (v3SinP > 0.35f) GUI.Label(new Rect(topAt.x - 12f, topAt.y - 8f, 24f, 16f), "위", mapLabel);
                if (v3CosP > 0.35f)
                {
                    Vector2 xAt = (cube3D[fx] + cube3D[fx + 6]) * 0.5f, zAt = (cube3D[fz] + cube3D[fz + 3]) * 0.5f;
                    GUI.Label(new Rect(xAt.x - 12f, xAt.y - 8f, 24f, 16f), fx == 1 ? "동" : "서", mapLabel);
                    GUI.Label(new Rect(zAt.x - 12f, zAt.y - 8f, 24f, 16f), v3FaceZ == 1 ? "북" : "남", mapLabel);
                }
            }
            else
            {
                // 위에서 똑바로 보면 옆면이 없다. 위쪽이 어느 방향인지 적는다
                GUI.Label(new Rect(topAt.x - 12f, topAt.y - 8f, 24f, 16f), "위", mapLabel);
                float turn = Mathf.Repeat(v3Yaw + 45f, 360f);
                string up = turn < 90f ? "북" : turn < 180f ? "동" : turn < 270f ? "남" : "서";
                GUI.Label(new Rect(at.x - 12f, at.y - size * 1.5f - 16f, 24f, 16f), up, mapLabel);
            }
        }

        static void Outline(Rect r, Color c, float t)
        {
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, t), c);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - t, r.width, t), c);
            EditorGUI.DrawRect(new Rect(r.x, r.y, t, r.height), c);
            EditorGUI.DrawRect(new Rect(r.xMax - t, r.y, t, r.height), c);
        }
    }
}
