using System.Collections.Generic;
using DungeonProto.DungeonGen.Layout;
using UnityEditor;
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    // 관리 창의 "미리보기" 탭: 씬에 조각을 놓지 않고 배치만 계산해 위에서 본 지도로 보여 준다 (PM 2026-12-10, 던전 생성 시뮬레이터).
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
            "시작", "주 경로", "구역 입구 (기본 구역 쪽)", "목표", "구역 입구", "구역 안쪽", "특수 구역", "가지", "막다른 방", "이음 통로",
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
        LayoutResult previewResult;
        DungeonLayoutSource previewSource;
        double previewMs;
        readonly List<PreviewDoor> previewDoors = new List<PreviewDoor>();
        readonly List<Vector3> previewPathPoints = new List<Vector3>();
        /// <summary>조각을 그리는 순서 (아래층부터). 위층 조각이 아래층 조각 위에 그려진다.</summary>
        int[] previewOrder = new int[0];
        /// <summary>조각마다, 위에서 볼 때 그 아래에 겹쳐 놓인 다른 조각의 수. 0이 아니면 조금 작게 그려 아래 조각이 보이게 한다.</summary>
        int[] previewUnder = new int[0];
        int previewHover = -1, previewSelected = -1;
        Vector2 previewMouse;

        LayoutSurvey survey;
        DungeonLayoutSource surveySource;
        double surveyMs;

        GUIStyle mapLabel, mapTip;

        /// <summary>미리보기 지도에서 놓인 조각의 가운데 (창 기준 좌표). 화면을 찍는 스크립트가 조각을 고를 때 쓴다.</summary>
        [System.NonSerialized] public Vector2[] PreviewTilePointsInWindow = new Vector2[0];

        /// <summary>지금 미리보기에 그려진 배치. 아직 계산하지 않았으면 null.</summary>
        public LayoutResult PreviewResult => previewResult;

        /// <summary>미리보기에서 선택한 조각의 번호 (배치의 조각 순서). 없으면 -1.</summary>
        public int PreviewSelectedIndex => previewSelected;

        /// <summary>미리보기 지도의 확대 배율. 1이면 화면에 맞춘 크기다.</summary>
        public float PreviewZoom => previewZoom;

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
            long stamp = PreviewStamp();
            if (previewResult != null && stamp == previewStamp) return;
            previewStamp = stamp;

            var watch = System.Diagnostics.Stopwatch.StartNew();
            previewSource = DungeonLayoutSource.Build(dungeon, DungeonGenProject.Settings);
            previewResult = LayoutGenerator.Generate(previewSource.spec, importSeed);
            previewMs = watch.Elapsed.TotalMilliseconds;
            previewHover = -1;
            previewSelected = -1;
            BuildPreviewShapes();
        }

        /// <summary>배치에서 지도에 그릴 문(이어진 소켓), 막힌 소켓, 주 경로의 선을 뽑아 둔다. 그릴 때마다 프리팹을 뒤지지 않게.</summary>
        void BuildPreviewShapes()
        {
            previewDoors.Clear();
            previewPathPoints.Clear();
            previewOrder = new int[0];
            previewUnder = new int[0];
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
                alongX = tile.socketDZ[s] != 0, widthCells = WidthOf(tile, s), level = tile.socketLevel[s],
            };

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
                for (int i = 1; i < onPath.Count; i++)
                {
                    int door = onPath[i - 1].SocketTo(onPath[i]);
                    if (door >= 0) previewPathPoints.Add(new Vector3(onPath[i - 1].socketX[door] / units, onPath[i - 1].socketZ[door] / units, 0f));
                    previewPathPoints.Add(CenterOf(onPath[i]));
                }
                previewPathPoints.Add(new Vector3(float.NaN, float.NaN, 0f));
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
                    Rect area = GUILayoutUtility.GetRect(200f, 200f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                    DrawPreviewMap(area, true);
                    GUILayout.Label("휠: 확대 · 끌기: 옮기기 · 조각 누르기: 선택 · 위쪽이 북(+Z)입니다.\n" +
                        "흰 테두리: 시작 · 노란 테두리: 목표 · 흰 선: 주 경로 · 흰 막대: 이어진 문 · 노란 막대: 고리 · 분홍 막대: 구역 출입구\n" +
                        "위아래로 겹친 자리는 위층 조각을 조금 작게 그립니다. \"층\"에서 한 층만 골라 볼 수 있습니다.", wrapMini);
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
                if (GUILayout.Button("새 시드", GUILayout.Width(60f)))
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
            previewNames = EditorGUILayout.ToggleLeft("조각 이름", previewNames);
            previewPath = EditorGUILayout.ToggleLeft("주 경로", previewPath);
            previewBlocked = EditorGUILayout.ToggleLeft(new GUIContent("막힌 소켓", "이어지지 않아 막음이 놓이는 소켓을 붉은 막대로 보여 줍니다."), previewBlocked);

            int low = r.minLevel, high = r.maxLevel;
            if (high > low)
            {
                var names = new string[high - low + 2];
                names[0] = "모든 층";
                for (int level = low; level <= high; level++) names[level - low + 1] = level == 0 ? "시작 층 (0)" : level.ToString("+0;-0") + "층";
                int index = previewLevel == AllLevels || previewLevel < low || previewLevel > high ? 0 : previewLevel - low + 1;
                index = EditorGUILayout.Popup(new GUIContent("층", "한 층만 봅니다. 여러 층을 차지하는 조각은 그 층들 모두에서 보입니다."), index, names);
                previewLevel = index == 0 ? AllLevels : low + index - 1;
            }
            else previewLevel = AllLevels;

            using (new EditorGUI.DisabledScope(Mathf.Approximately(previewZoom, 1f) && previewPan == Vector2.zero))
            {
                if (GUILayout.Button("화면에 맞추기", GUILayout.Width(110f)))
                {
                    previewZoom = 1f;
                    previewPan = Vector2.zero;
                }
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
                if (GUILayout.Button("프리팹 열기"))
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
                surveyCount = Mathf.Clamp(EditorGUILayout.IntField("시드 수", surveyCount), 10, 1000);
                if (GUILayout.Button("돌려 보기", GUILayout.Width(80f)))
                {
                    RunSurvey();
                    GUIUtility.ExitGUI();
                }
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
            if (mapLabel == null)
            {
                mapLabel = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip, wordWrap = false };
                mapLabel.normal.textColor = Color.white;
                mapTip = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true, richText = true, padding = new RectOffset(6, 6, 4, 4) };
                mapTip.normal.textColor = new Color(0.92f, 0.92f, 0.92f, 1f);
            }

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
            bool ShownTile(PlacedTile tile) => previewLevel == AllLevels || (tile.level <= previewLevel && previewLevel <= tile.TopLevel);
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
                    if (previewNames && RectOf(tile).width >= 56f)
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
                if (interactive && previewHover >= 0 && previewHover < r.tiles.Count && GUIUtility.hotControl == 0)
                {
                    PlacedTile tile = r.tiles[previewHover];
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
            }
            GUI.EndClip();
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

        static void Outline(Rect r, Color c, float t)
        {
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, t), c);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - t, r.width, t), c);
            EditorGUI.DrawRect(new Rect(r.x, r.y, t, r.height), c);
            EditorGUI.DrawRect(new Rect(r.xMax - t, r.y, t, r.height), c);
        }
    }
}
