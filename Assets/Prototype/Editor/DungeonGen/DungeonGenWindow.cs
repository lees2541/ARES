using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>
    /// 맵 생성기 관리 창. 메뉴 Tools > Dungeon Prototype > Map Generator Manager.
    /// 구역과 조각, 소켓을 여기서 만들고 고치고 검사한다. 파일이 놓이는 폴더와 이름은 창이 정한다.
    /// "던전 설정" 탭에서 생성 설정을 고치고, "씬에 가져오기" 탭에서 고른 씬에 던전을 만들어 Play 로 걸어 본다.
    /// 지금 쓰는 것만 창에 둔다 (PM 2026-12-09). Play 없이 보는 미리보기(테스트 버튼)와 규모 조절은 아직 없어서 창에 두지 않았다.
    /// </summary>
    public class DungeonGenWindow : EditorWindow
    {
        static readonly string[] TabNames = { "구역과 조각", "소켓", "던전 설정", "씬에 가져오기" };
        static readonly ZoneType[] ZoneTypes = { ZoneType.Base, ZoneType.Theme, ZoneType.Special };
        static readonly Color SelectedColor = new Color(0.24f, 0.48f, 0.9f, 0.45f);

        [SerializeField] int tab;
        [SerializeField] DungeonDefinition dungeon;
        [SerializeField] ZoneDefinition zone;
        [SerializeField] DungeonTile tileAsset;
        [SerializeField] SocketType socket;
        [SerializeField] Vector2 leftScroll, centerScroll, rightScroll;
        [SerializeField] bool showNewZone, showNewSocket, showNewDungeon;
        [SerializeField] SceneAsset importScene;
        [SerializeField] int importSeed = 1;
        [SerializeField] bool importTint = true;
        string importMessage = "";
        bool importFailed;
        int addRelated;

        string newZoneName = "", newZoneCode = "";
        ZoneType newZoneType = ZoneType.Theme;
        Color newZoneColor = new Color(0.36f, 0.62f, 0.9f, 1f);

        string newSocketName = "", newSocketCode = "";
        SocketKind newSocketKind = SocketKind.Connect;
        float newSocketWidth = 2f, newSocketHeight = 2.6f;
        Color newSocketColor = new Color(0.95f, 0.75f, 0.3f, 0.4f);

        string newDungeonName = "", newDungeonCode = "";

        TileEdge addEdge;
        int addIndex, addLevel, addType;

        List<DungeonDefinition> dungeons = new List<DungeonDefinition>();
        List<ZoneDefinition> zones = new List<ZoneDefinition>();
        List<SocketType> sockets = new List<SocketType>();
        List<KeyValuePair<DungeonTile, int>> socketUsage = new List<KeyValuePair<DungeonTile, int>>();
        readonly Dictionary<DungeonTile, int> tileStatus = new Dictionary<DungeonTile, int>();
        List<TileIssue> issues = new List<TileIssue>();
        string issuesTitle = "";
        bool issuesRan;
        SerializedObject zoneSO, socketSO, dungeonSO;

        GUIStyle wrapMini, rowButton, paneTitle;
        Texture iconError, iconWarning, iconInfo, iconOk;

        [MenuItem("Tools/Dungeon Prototype/Map Generator Manager")]
        public static void Open()
        {
            var w = GetWindow<DungeonGenWindow>();
            w.titleContent = new GUIContent("맵 생성기 관리");
            w.minSize = new Vector2(900f, 520f);
            w.Show();
        }

        void OnEnable() => Reload();
        void OnFocus() => Reload();
        void OnProjectChange() { Reload(); Repaint(); }
        void OnSelectionChange() => Repaint();

        // ───────── 데이터 ─────────

        void Reload()
        {
            if (DungeonGenProject.Settings == null) return;
            dungeons = DungeonGenProject.Dungeons();
            if (dungeon == null || !dungeons.Contains(dungeon)) dungeon = dungeons.Count > 0 ? dungeons[0] : null;
            if (dungeon != null) DungeonGenProject.SyncZones(dungeon);
            zones = DungeonGenProject.Zones(dungeon);
            if (zone == null || !zones.Contains(zone)) zone = zones.Count > 0 ? zones[0] : null;
            sockets = DungeonGenProject.Sockets();
            if (socket == null || !sockets.Contains(socket)) socket = sockets.Count > 0 ? sockets[0] : null;
            socketUsage = socket != null ? DungeonGenProject.TilesUsing(socket) : new List<KeyValuePair<DungeonTile, int>>();
            RefreshTileStatus();
        }

        void RefreshTileStatus()
        {
            tileStatus.Clear();
            if (zone == null) return;
            foreach (ZoneTileEntry e in zone.tiles)
            {
                if (e == null || e.tile == null || tileStatus.ContainsKey(e.tile)) continue;
                IssueLevel? worst = TileValidator.Worst(TileValidator.Validate(e.tile));
                // 알림만 있는 조각은 통과로 보여 준다 (알림은 참고라서 표의 아이콘을 바꾸지 않는다)
                tileStatus[e.tile] = worst.HasValue && worst.Value != IssueLevel.Info ? (int)worst.Value : -1;
            }
        }

        /// <summary>조각 생성 창과 등록 창이 조각을 만든 뒤 부른다.</summary>
        public void OnTileAdded(ZoneDefinition inZone, DungeonTile tile)
        {
            zone = inZone;
            tileAsset = tile;
            tab = 0;
            Reload();
            ShowIssues(TileValidator.Validate(tile), tile.name);
            Repaint();
        }

        /// <summary>던전을 골라 "구역과 조각" 탭을 보여 준다.</summary>
        public void SelectDungeon(DungeonDefinition target)
        {
            dungeon = target;
            zone = null;
            tileAsset = null;
            tab = 0;
            issuesRan = false;
            Reload();
            Repaint();
        }

        void ShowIssues(List<TileIssue> list, string title)
        {
            issues = list;
            issuesTitle = title;
            issuesRan = true;
        }

        /// <summary>씬이나 프리팹 편집 화면에서 고른 것이 속한 조각. 없으면 null.</summary>
        static DungeonTile LiveTile()
        {
            GameObject go = Selection.activeGameObject;
            if (go == null || EditorUtility.IsPersistent(go)) return null;
            for (Transform t = go.transform; t != null; t = t.parent)
            {
                var tile = t.GetComponent<DungeonTile>();
                if (tile != null) return tile;
            }
            return null;
        }

        // ───────── 그리기 ─────────

        void EnsureStyles()
        {
            if (wrapMini != null) return;
            wrapMini = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
            rowButton = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft };
            paneTitle = new GUIStyle(EditorStyles.boldLabel);
            iconError = EditorGUIUtility.FindTexture("console.erroricon.sml");
            iconWarning = EditorGUIUtility.FindTexture("console.warnicon.sml");
            iconInfo = EditorGUIUtility.FindTexture("console.infoicon.sml");
            iconOk = EditorGUIUtility.FindTexture("TestPassed");
        }

        Texture IconFor(int level)
        {
            switch (level)
            {
                case (int)IssueLevel.Error: return iconError;
                case (int)IssueLevel.Warning: return iconWarning;
                case (int)IssueLevel.Info: return iconInfo;
                default: return iconOk;
            }
        }

        void OnGUI()
        {
            EnsureStyles();
            if (DungeonGenProject.Settings == null)
            {
                DrawFirstSetup();
                return;
            }

            DrawTopBar();
            if (dungeon == null)
            {
                EditorGUILayout.HelpBox("던전이 아직 없다. 아래에서 던전을 하나 만든다.", MessageType.Info);
                DrawNewDungeonForm();
                return;
            }

            int tabBefore = tab;
            tab = GUILayout.Toolbar(Mathf.Clamp(tab, 0, TabNames.Length - 1), TabNames, GUILayout.Height(24f));
            if (tab != tabBefore) issuesRan = false; // 다른 탭에서 본 검사 결과를 남겨 두지 않는다
            if (tab == 2) { DrawDungeonTab(); return; }
            if (tab == 3) { DrawImportTab(); return; }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (tab == 0) DrawZonesTab();
                else DrawSocketsTab();
                DrawRightPane();
            }
        }

        void DrawFirstSetup()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("맵 생성기 관리", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "이 프로젝트에 던전 생성기 데이터가 아직 없다.\n" +
                "\"처음 설정하기\"를 누르면 " + DungeonGenProject.DefaultRoot + " 아래에 규격 에셋과 기본 소켓 셋(문, 넓은 통로, 구역 입구)을 만든다.",
                MessageType.Info);
            if (GUILayout.Button("처음 설정하기", GUILayout.Width(160f), GUILayout.Height(28f)))
            {
                DungeonGenProject.EnsureSettings();
                Reload();
            }
        }

        void DrawTopBar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("던전", GUILayout.Width(30f));
                var names = new string[dungeons.Count];
                for (int i = 0; i < names.Length; i++) names[i] = dungeons[i].Label;
                int index = dungeons.IndexOf(dungeon);
                int picked = EditorGUILayout.Popup(index, names, EditorStyles.toolbarPopup, GUILayout.Width(170f));
                if (picked != index && picked >= 0)
                {
                    dungeon = dungeons[picked];
                    zone = null;
                    tileAsset = null;
                    Reload();
                }
                using (new EditorGUI.DisabledScope(dungeon == null))
                {
                    if (GUILayout.Button("전체 검사", EditorStyles.toolbarButton, GUILayout.Width(70f)))
                    {
                        Reload();
                        ShowIssues(TileValidator.ValidateAll(dungeon), "전체");
                    }
                }
                GUILayout.FlexibleSpace();
                showNewDungeon = GUILayout.Toggle(showNewDungeon, "새 던전", EditorStyles.toolbarButton, GUILayout.Width(60f));
            }
            if (showNewDungeon && dungeon != null)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    DrawNewDungeonForm();
            }
        }

        /// <summary>왼쪽 목록의 한 줄. 누르면 true.</summary>
        bool DrawListItem(string label, Color swatch, bool selected, string right = null)
        {
            Rect r = GUILayoutUtility.GetRect(GUIContent.none, EditorStyles.label, GUILayout.Height(22f), GUILayout.ExpandWidth(true));
            bool clicked = GUI.Button(r, GUIContent.none, GUIStyle.none);
            if (selected) EditorGUI.DrawRect(r, SelectedColor);
            swatch.a = 1f;
            EditorGUI.DrawRect(new Rect(r.x + 4f, r.y + 5f, 12f, 12f), swatch);
            GUI.Label(new Rect(r.x + 22f, r.y + 2f, r.width - 60f, 18f), label);
            if (right != null) GUI.Label(new Rect(r.xMax - 36f, r.y + 3f, 34f, 16f), right, EditorStyles.miniLabel);
            return clicked;
        }

        // ───────── 구역과 조각 탭 ─────────

        void DrawZonesTab()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(210f)))
            {
                leftScroll = EditorGUILayout.BeginScrollView(leftScroll);
                foreach (ZoneType type in ZoneTypes)
                {
                    GUILayout.Label(DungeonGenLabels.ZoneTypeName(type), EditorStyles.miniBoldLabel);
                    foreach (ZoneDefinition z in zones)
                    {
                        if (z.zoneType != type) continue;
                        if (DrawListItem(z.Label, z.color, z == zone, z.tiles.Count + "개"))
                        {
                            zone = z;
                            tileAsset = null;
                            RefreshTileStatus();
                            GUI.FocusControl(null);
                        }
                    }
                }
                EditorGUILayout.Space();
                showNewZone = EditorGUILayout.Foldout(showNewZone, "새 구역 만들기", true);
                if (showNewZone) DrawNewZoneForm();
                EditorGUILayout.EndScrollView();
            }

            using (new EditorGUILayout.VerticalScope())
            {
                centerScroll = EditorGUILayout.BeginScrollView(centerScroll);
                if (zone == null)
                    EditorGUILayout.HelpBox("구역이 아직 없다. 왼쪽의 \"새 구역 만들기\"로 만든다.", MessageType.Info);
                else
                {
                    DrawZoneSettings();
                    EditorGUILayout.Space();
                    DrawTileTable();
                }
                EditorGUILayout.EndScrollView();
            }
        }

        void DrawNewZoneForm()
        {
            newZoneName = EditorGUILayout.TextField("이름", newZoneName);
            newZoneCode = EditorGUILayout.TextField("영문 이름", newZoneCode);
            newZoneType = (ZoneType)EditorGUILayout.Popup("유형", (int)newZoneType, DungeonGenLabels.ZoneTypeNames);
            newZoneColor = EditorGUILayout.ColorField("색", newZoneColor);
            string code = DungeonGenProject.CodeName(newZoneCode, "");
            EditorGUILayout.LabelField(code.Length > 0
                ? "폴더: Zones/" + code + "/ (자동)"
                : "영문 이름은 폴더와 파일 이름이 된다 (예: Mart)", wrapMini);
            using (new EditorGUI.DisabledScope(code.Length == 0))
            {
                if (GUILayout.Button("구역 만들기"))
                {
                    zone = DungeonGenProject.CreateZone(dungeon, newZoneName, code, newZoneType, newZoneColor);
                    newZoneName = newZoneCode = "";
                    tileAsset = null;
                    Reload();
                    GUI.FocusControl(null);
                }
            }
        }

        void DrawZoneSettings()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(zone.Label, paneTitle);
                GUILayout.Label(DungeonGenProject.ZoneFolder(zone), EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("폴더 보기", EditorStyles.miniButton, GUILayout.Width(70f)))
                    EditorGUIUtility.PingObject(zone);
                if (GUILayout.Button("구역 삭제", EditorStyles.miniButton, GUILayout.Width(70f)))
                {
                    if (EditorUtility.DisplayDialog("구역 삭제",
                        $"구역 \"{zone.Label}\"과 그 폴더의 조각 {zone.tiles.Count}개를 휴지통으로 보낸다.", "삭제", "취소"))
                    {
                        DungeonGenProject.DeleteZone(dungeon, zone);
                        zone = null;
                        tileAsset = null;
                        Reload();
                        GUIUtility.ExitGUI();
                    }
                }
            }

            if (zoneSO == null || zoneSO.targetObject != zone) zoneSO = new SerializedObject(zone);
            zoneSO.Update();
            SerializedProperty type = zoneSO.FindProperty("zoneType");
            int typeBefore = type.enumValueIndex;

            EditorGUILayout.PropertyField(zoneSO.FindProperty("displayName"), new GUIContent("이름"));
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.TextField(new GUIContent("영문 이름", "폴더와 파일 이름에 쓴다. 만든 뒤에는 바꾸지 않는다"), zone.codeName);
            type.enumValueIndex = EditorGUILayout.Popup("유형", type.enumValueIndex, DungeonGenLabels.ZoneTypeNames);
            EditorGUILayout.PropertyField(zoneSO.FindProperty("color"), new GUIContent("색"));

            // 생성기가 읽는 설정
            var zoneType = (ZoneType)type.enumValueIndex;
            EditorGUILayout.Space();
            GUILayout.Label("놓이는 방식", EditorStyles.boldLabel);
            if (zoneType == ZoneType.Base)
                GUILayout.Label("기본 구역의 주 경로, 가지, 고리는 \"던전 설정\" 탭에서 정한다. 다른 구역은 모두 기본 구역의 \"구역 입구\" 조각에 붙는다.", wrapMini);
            else if (zoneType == ZoneType.Theme)
                MinMaxInt("출입구 수", zoneSO.FindProperty("minEntrances"), zoneSO.FindProperty("maxEntrances"), 1);
            else
                EditorGUILayout.PropertyField(zoneSO.FindProperty("edgeOnly"),
                    new GUIContent("가장자리 전용", "켜면 맵의 바깥 가장자리에만 놓이고 주 경로의 목표가 된다. 끄면 주 경로 옆에 붙는다"));
            bool changedType = zoneSO.ApplyModifiedProperties() && type.enumValueIndex != typeBefore;

            if (zoneType != ZoneType.Base) DrawRelatedZones();

            if (zoneType == ZoneType.Theme)
            {
                zoneSO.Update();
                EditorGUILayout.Space();
                GUILayout.Label("안쪽 생성 설정", EditorStyles.boldLabel);
                MinMaxInt("조각 수", zoneSO.FindProperty("tileCountMin"), zoneSO.FindProperty("tileCountMax"), 1);
                MinMaxInt("가지 수", zoneSO.FindProperty("branchCountMin"), zoneSO.FindProperty("branchCountMax"), 0);
                MinMaxInt("가지 깊이", zoneSO.FindProperty("branchDepthMin"), zoneSO.FindProperty("branchDepthMax"), 1);
                EditorGUILayout.PropertyField(zoneSO.FindProperty("straightness"), new GUIContent("곧게 뻗는 정도"));
                EditorGUILayout.PropertyField(zoneSO.FindProperty("loopChance"), new GUIContent("고리 확률", "구역 안에서 마주 보는 두 소켓을 이을 확률"));
                zoneSO.ApplyModifiedProperties();
            }
            if (changedType) Reload();
        }

        /// <summary>"최소 ~ 최대" 한 줄. 최소는 floor 아래로, 최대는 최소 아래로 내려가지 않는다.</summary>
        static void MinMaxInt(string label, SerializedProperty min, SerializedProperty max, int floor)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                min.intValue = Mathf.Max(floor, EditorGUILayout.IntField(min.intValue, GUILayout.Width(50f)));
                GUILayout.Label("~", GUILayout.Width(12f));
                max.intValue = Mathf.Max(min.intValue, EditorGUILayout.IntField(max.intValue, GUILayout.Width(50f)));
                GUILayout.FlexibleSpace();
            }
        }

        void DrawRelatedZones()
        {
            GUILayout.Label(new GUIContent("연관 구역", "근처에 생성되어야 하는 구역. 같은 주 경로에 연달아 붙인다"), EditorStyles.miniBoldLabel);
            int remove = -1;
            for (int i = 0; i < zone.relatedZones.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    ZoneDefinition other = zone.relatedZones[i];
                    GUILayout.Label(other != null ? other.Label : "(지워진 구역)", GUILayout.MinWidth(150f));
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("빼기", EditorStyles.miniButton, GUILayout.Width(50f))) remove = i;
                }
            }
            var candidates = zones.FindAll(z => z != zone && z.zoneType != ZoneType.Base && !zone.relatedZones.Contains(z));
            if (candidates.Count > 0)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var names = new string[candidates.Count];
                    for (int i = 0; i < names.Length; i++) names[i] = candidates[i].Label;
                    addRelated = EditorGUILayout.Popup(Mathf.Clamp(addRelated, 0, names.Length - 1), names, GUILayout.Width(200f));
                    if (GUILayout.Button("연관 구역으로 추가", EditorStyles.miniButton, GUILayout.Width(120f)))
                    {
                        Undo.RecordObject(zone, "연관 구역 추가");
                        zone.relatedZones.Add(candidates[addRelated]);
                        EditorUtility.SetDirty(zone);
                    }
                    GUILayout.FlexibleSpace();
                }
            }
            if (remove >= 0)
            {
                Undo.RecordObject(zone, "연관 구역 빼기");
                zone.relatedZones.RemoveAt(remove);
                EditorUtility.SetDirty(zone);
            }
            if (zone.relatedZones.Count > 0)
            {
                int limit = Mathf.Max(0, EditorGUILayout.IntField(new GUIContent("사이 조각 수 상한", "연관 구역과의 사이에 올 수 있는 조각 수"), zone.maxTilesBetweenRelated));
                if (limit != zone.maxTilesBetweenRelated)
                {
                    Undo.RecordObject(zone, "사이 조각 수 상한");
                    zone.maxTilesBetweenRelated = limit;
                    EditorUtility.SetDirty(zone);
                }
            }
        }

        void DrawTileTable()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label($"조각 ({zone.tiles.Count}개)", paneTitle);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("조각 생성…", GUILayout.Width(90f))) TileCreateWindow.Open(this, dungeon, zone);
                if (GUILayout.Button("기존 프리팹 등록…", GUILayout.Width(130f))) TileRegisterWindow.Open(this, dungeon, zone);
                if (GUILayout.Button("구역 검사", GUILayout.Width(80f))) ValidateZoneAndTiles();
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("", GUILayout.Width(20f));
                GUILayout.Label("이름", GUILayout.MinWidth(150f));
                GUILayout.Label("종류", GUILayout.Width(64f));
                GUILayout.Label("크기", GUILayout.Width(40f));
                GUILayout.Label("소켓", GUILayout.Width(34f));
                GUILayout.Label(new GUIContent("주 경로", "주 경로(테마 구역은 줄기)에서 뽑힐 무게. 0이면 놓지 않는다"), GUILayout.Width(46f));
                GUILayout.Label(new GUIContent("가지", "가지에서 뽑힐 무게. 0이면 놓지 않는다"), GUILayout.Width(46f));
                GUILayout.Label("", GUILayout.Width(104f));
            }

            int remove = -1;
            for (int i = 0; i < zone.tiles.Count; i++)
            {
                ZoneTileEntry e = zone.tiles[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (e == null || e.tile == null)
                    {
                        GUILayout.Label(iconError, GUILayout.Width(20f), GUILayout.Height(18f));
                        GUILayout.Label("(지워진 조각)", GUILayout.MinWidth(150f));
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button("빼기", EditorStyles.miniButton, GUILayout.Width(50f))) remove = i;
                        continue;
                    }
                    DungeonTile tile = e.tile;
                    if (!tileStatus.TryGetValue(tile, out int status)) status = -1;
                    GUILayout.Label(IconFor(status), GUILayout.Width(20f), GUILayout.Height(18f));

                    Rect nameRect = GUILayoutUtility.GetRect(GUIContent.none, rowButton, GUILayout.MinWidth(150f), GUILayout.Height(18f));
                    if (tile == tileAsset) EditorGUI.DrawRect(nameRect, SelectedColor);
                    string shown = string.IsNullOrEmpty(tile.displayName) ? tile.name : tile.displayName + "  (" + tile.name + ")";
                    if (GUI.Button(nameRect, shown, rowButton))
                    {
                        tileAsset = tile;
                        ShowIssues(TileValidator.Validate(tile), tile.name);
                        EditorGUIUtility.PingObject(tile.gameObject);
                    }
                    GUILayout.Label(DungeonGenLabels.Kind(tile.kind), GUILayout.Width(64f));
                    GUILayout.Label(tile.footprint.x + "x" + tile.footprint.y, GUILayout.Width(40f));
                    GUILayout.Label(tile.Sockets.Length.ToString(), GUILayout.Width(34f));
                    float mainWeight = Mathf.Max(0f, EditorGUILayout.FloatField(e.mainWeight, GUILayout.Width(46f)));
                    float branchWeight = Mathf.Max(0f, EditorGUILayout.FloatField(e.branchWeight, GUILayout.Width(46f)));
                    if (!Mathf.Approximately(mainWeight, e.mainWeight) || !Mathf.Approximately(branchWeight, e.branchWeight))
                    {
                        Undo.RecordObject(zone, "조각의 가중치");
                        e.mainWeight = mainWeight;
                        e.branchWeight = branchWeight;
                        EditorUtility.SetDirty(zone);
                    }

                    if (GUILayout.Button("열기", EditorStyles.miniButton, GUILayout.Width(50f)))
                    {
                        AssetDatabase.OpenAsset(tile.gameObject);
                        GUIUtility.ExitGUI();
                    }
                    if (GUILayout.Button(new GUIContent("빼기", "목록에서만 뺀다. 프리팹 파일은 남는다"), EditorStyles.miniButton, GUILayout.Width(50f)))
                        remove = i;
                }
            }
            if (remove >= 0)
            {
                Undo.RecordObject(zone, "조각을 목록에서 빼기");
                if (zone.tiles[remove] != null && zone.tiles[remove].tile == tileAsset) tileAsset = null;
                zone.tiles.RemoveAt(remove);
                EditorUtility.SetDirty(zone);
                RefreshTileStatus();
            }
            if (zone.tiles.Count == 0)
                EditorGUILayout.HelpBox("아직 조각이 없다. \"조각 생성…\"으로 새로 만들거나 \"기존 프리팹 등록…\"으로 만들어 둔 것을 올린다.", MessageType.Info);
        }

        void ValidateZoneAndTiles()
        {
            Reload();
            List<TileIssue> list = TileValidator.ValidateZone(dungeon, zone);
            foreach (ZoneTileEntry e in zone.tiles)
            {
                if (e == null || e.tile == null) continue;
                foreach (TileIssue issue in TileValidator.Validate(e.tile))
                    list.Add(new TileIssue(issue.level, e.tile.name + " · " + issue.message, issue.context));
            }
            ShowIssues(list, zone.Label);
        }

        // ───────── 소켓 탭 ─────────

        void DrawSocketsTab()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(210f)))
            {
                leftScroll = EditorGUILayout.BeginScrollView(leftScroll);
                GUILayout.Label("소켓", EditorStyles.miniBoldLabel);
                foreach (SocketType t in sockets)
                {
                    if (DrawListItem(t.Label, t.color, t == socket, t.kind == SocketKind.Entrance ? "출입" : "연결"))
                    {
                        socket = t;
                        socketUsage = DungeonGenProject.TilesUsing(socket);
                        GUI.FocusControl(null);
                    }
                }
                EditorGUILayout.Space();
                showNewSocket = EditorGUILayout.Foldout(showNewSocket, "새 소켓 만들기", true);
                if (showNewSocket) DrawNewSocketForm();
                EditorGUILayout.EndScrollView();
            }

            using (new EditorGUILayout.VerticalScope())
            {
                centerScroll = EditorGUILayout.BeginScrollView(centerScroll);
                if (socket == null)
                    EditorGUILayout.HelpBox("소켓이 아직 없다. 왼쪽의 \"새 소켓 만들기\"로 만든다.", MessageType.Info);
                else
                    DrawSocketSettings();
                EditorGUILayout.EndScrollView();
            }
        }

        void DrawNewSocketForm()
        {
            newSocketName = EditorGUILayout.TextField("이름", newSocketName);
            newSocketCode = EditorGUILayout.TextField("영문 이름", newSocketCode);
            newSocketKind = (SocketKind)EditorGUILayout.Popup("유형", (int)newSocketKind, DungeonGenLabels.SocketKindNames);
            newSocketWidth = Mathf.Max(0.1f, EditorGUILayout.FloatField("너비 (m)", newSocketWidth));
            newSocketHeight = Mathf.Max(0.1f, EditorGUILayout.FloatField("높이 (m)", newSocketHeight));
            newSocketColor = EditorGUILayout.ColorField("색", newSocketColor);
            string code = DungeonGenProject.CodeName(newSocketCode, "");
            EditorGUILayout.LabelField(code.Length > 0
                ? "파일: Sockets/Socket_" + code + ".prefab (자동)"
                : "영문 이름은 파일 이름이 된다 (예: Shutter)", wrapMini);
            using (new EditorGUI.DisabledScope(code.Length == 0))
            {
                if (GUILayout.Button("소켓 만들기"))
                {
                    socket = DungeonGenProject.CreateSocket(newSocketName, code, newSocketKind, newSocketWidth, newSocketHeight, newSocketColor);
                    newSocketName = newSocketCode = "";
                    Reload();
                    GUI.FocusControl(null);
                }
            }
        }

        void DrawSocketSettings()
        {
            GUILayout.Label(socket.Label, paneTitle);
            if (socketSO == null || socketSO.targetObject != socket) socketSO = new SerializedObject(socket);
            socketSO.Update();
            EditorGUILayout.PropertyField(socketSO.FindProperty("displayName"), new GUIContent("이름"));
            SerializedProperty kind = socketSO.FindProperty("kind");
            kind.enumValueIndex = EditorGUILayout.Popup("유형", kind.enumValueIndex, DungeonGenLabels.SocketKindNames);
            SerializedProperty width = socketSO.FindProperty("width"), height = socketSO.FindProperty("height");
            width.floatValue = Mathf.Max(0.1f, EditorGUILayout.FloatField("너비 (m)", width.floatValue));
            height.floatValue = Mathf.Max(0.1f, EditorGUILayout.FloatField("높이 (m)", height.floatValue));
            EditorGUILayout.PropertyField(socketSO.FindProperty("color"), new GUIContent("색"));
            EditorGUILayout.PropertyField(socketSO.FindProperty("connectedPrefab"), new GUIContent("이어졌을 때 켤 것", "문틀 같은 것. 두 조각 중 한쪽 것만 켠다. 비워 두면 아무것도 놓지 않는다"));
            EditorGUILayout.PropertyField(socketSO.FindProperty("blockerPrefab"), new GUIContent("이어지지 않을 때 놓을 것", "막는 벽 같은 것. 조각의 소켓마다 다른 것으로 바꿀 수 있다"));
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(socketSO.FindProperty("socketPrefab"), new GUIContent("소켓 프리팹 (툴이 만든다)"));
            socketSO.ApplyModifiedProperties();

            bool upToDate = TileValidator.SocketAssetsUpToDate(socket);
            if (!upToDate)
                EditorGUILayout.HelpBox("크기나 색을 바꾼 뒤 아직 적용하지 않았다. \"바꾼 내용 적용\"을 눌러야 조각에 놓인 소켓이 바뀐다.", MessageType.Warning);

            EditorGUILayout.Space();
            GUILayout.Label($"이 소켓을 쓰는 조각 {socketUsage.Count}개", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("바꾼 내용 적용", GUILayout.Width(120f))) ApplySocket();
                if (GUILayout.Button("소켓 프리팹 보기", GUILayout.Width(120f)) && socket.socketPrefab != null)
                    EditorGUIUtility.PingObject(socket.socketPrefab);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(socketUsage.Count > 0))
                {
                    if (GUILayout.Button(new GUIContent("삭제", "쓰는 조각이 있으면 지울 수 없다"), GUILayout.Width(60f)))
                    {
                        if (EditorUtility.DisplayDialog("소켓 삭제", $"소켓 \"{socket.Label}\"과 그 프리팹을 휴지통으로 보낸다.", "삭제", "취소"))
                        {
                            DungeonGenProject.DeleteSocket(socket);
                            socket = null;
                            Reload();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }
            foreach (KeyValuePair<DungeonTile, int> use in socketUsage)
            {
                if (use.Key == null) continue;
                if (GUILayout.Button($"{use.Key.name}  ({use.Value}곳)", EditorStyles.miniLabel))
                    EditorGUIUtility.PingObject(use.Key.gameObject);
            }

            EditorGUILayout.Space();
            GUILayout.Label("크기 (앞에서 본 모습, 사람 1.8 m 와 비교)", EditorStyles.boldLabel);
            DrawSocketFront();
        }

        void ApplySocket()
        {
            if (socketUsage.Count > 0 && !EditorUtility.DisplayDialog("바꾼 내용 적용",
                $"소켓 \"{socket.Label}\"을 쓰는 조각 {socketUsage.Count}개가 함께 바뀐다.\n" +
                "조각의 벽에 뚫어 둔 구멍은 따라 바뀌지 않는다. 적용한 뒤 검사 결과를 보고 벽을 고친다.", "적용", "취소"))
                return;
            DungeonGenProject.RebuildSocketAssets(socket);
            AssetDatabase.SaveAssets();
            Reload();
            List<TileIssue> list = TileValidator.ValidateSocket(socket);
            foreach (KeyValuePair<DungeonTile, int> use in socketUsage)
            {
                if (use.Key == null) continue;
                foreach (TileIssue issue in TileValidator.Validate(use.Key))
                    list.Add(new TileIssue(issue.level, use.Key.name + " · " + issue.message, issue.context));
            }
            ShowIssues(list, socket.Label + " 적용 뒤");
        }

        void DrawSocketFront()
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            float wallW = s.cellSize, wallH = Mathf.Max(s.wallHeight, socket.height);
            Rect area = GUILayoutUtility.GetRect(320f, 170f, GUILayout.ExpandWidth(false));
            float ppm = Mathf.Min((area.width - 20f) / wallW, (area.height - 20f) / wallH);
            float x0 = area.x + 10f, ground = area.yMax - 10f;
            EditorGUI.DrawRect(new Rect(x0, ground - wallH * ppm, wallW * ppm, wallH * ppm), new Color(0.3f, 0.31f, 0.33f, 1f));
            Color c = socket.color; c.a = 1f;
            float sw = Mathf.Min(socket.width, wallW) * ppm, sh = socket.height * ppm;
            EditorGUI.DrawRect(new Rect(x0 + wallW * ppm * 0.5f - sw * 0.5f, ground - sh, sw, sh), c);
            // 사람
            float px = x0 + wallW * ppm * 0.5f + sw * 0.5f + 0.5f * ppm;
            EditorGUI.DrawRect(new Rect(px, ground - 1.8f * ppm, 0.5f * ppm, 1.8f * ppm), new Color(0.9f, 0.9f, 0.9f, 1f));
            EditorGUI.DrawRect(new Rect(x0, ground, wallW * ppm, 2f), Color.black);
            GUILayout.Label($"회색은 칸 변 하나({wallW:0.#} m)의 벽, 색칠한 곳이 소켓({socket.width:0.##} x {socket.height:0.##} m), 흰 막대가 사람.", wrapMini);
        }

        // ───────── 던전 설정 탭 ─────────

        void DrawDungeonTab()
        {
            centerScroll = EditorGUILayout.BeginScrollView(centerScroll);
            using (new EditorGUILayout.VerticalScope(GUILayout.MaxWidth(560f)))
            {
                GUILayout.Label(dungeon.Label + " · 생성 설정", paneTitle);
                EditorGUILayout.HelpBox(
                    "던전 전체의 뼈대를 정한다. 숫자는 처음 넣어 둔 값이고, \"씬에 가져오기\"로 걸어 보며 맞춘다.\n" +
                    "구역마다의 설정(출입구 수, 가장자리 전용, 안쪽 조각 수)과 조각의 가중치는 \"구역과 조각\" 탭에 있다.", MessageType.Info);

                if (dungeonSO == null || dungeonSO.targetObject != dungeon) dungeonSO = new SerializedObject(dungeon);
                dungeonSO.Update();

                GUILayout.Label("주 경로", EditorStyles.boldLabel);
                EditorGUILayout.IntSlider(dungeonSO.FindProperty("mainPathCount"), 1, 4,
                    new GUIContent("주 경로의 수", "시작 조각에서 서로 다른 쪽으로 나간다. 둘이면 서로 반대 방향"));
                MinMaxInt("주 경로의 길이 (조각 수)", dungeonSO.FindProperty("mainPathLengthMin"), dungeonSO.FindProperty("mainPathLengthMax"), 1);

                EditorGUILayout.Space();
                GUILayout.Label("층", EditorStyles.boldLabel);
                MinMaxInt("층의 범위 (0이 시작 층)", dungeonSO.FindProperty("levelMin"), dungeonSO.FindProperty("levelMax"), -8);
                GUILayout.Label("둘이 같으면 한 층짜리 던전이고 층 이동 조각을 쓰지 않는다.", wrapMini);

                EditorGUILayout.Space();
                GUILayout.Label("기본 구역의 가지", EditorStyles.boldLabel);
                MinMaxInt("가지 수", dungeonSO.FindProperty("branchCountMin"), dungeonSO.FindProperty("branchCountMax"), 0);
                MinMaxInt("가지 깊이", dungeonSO.FindProperty("branchDepthMin"), dungeonSO.FindProperty("branchDepthMax"), 1);

                EditorGUILayout.Space();
                GUILayout.Label("길의 모양", EditorStyles.boldLabel);
                // PropertyField 로 그리면 필드의 [Header("길의 모양")] 이 함께 그려져 제목이 두 번 나온다. 그래서 슬라이더를 직접 그린다
                EditorGUILayout.Slider(dungeonSO.FindProperty("straightness"), 0f, 1f, new GUIContent("곧게 뻗는 정도", "1에 가까울수록 주 경로가 곧다"));
                EditorGUILayout.PropertyField(dungeonSO.FindProperty("loopChance"), new GUIContent("고리 확률", "마주 보는 두 소켓을 이을 확률. 높을수록 길이 여러 갈래가 된다"));
                SerializedProperty bridges = dungeonSO.FindProperty("useBridges");
                EditorGUILayout.PropertyField(bridges, new GUIContent("이음 통로", "한두 칸 차이로 이어지지 못한 두 소켓을 짧은 통로로 잇는다. 1x1칸에 네 변 모두 같은 소켓이 있는 통로 조각이 구역에 있어야 한다"));
                using (new EditorGUI.DisabledScope(!bridges.boolValue))
                {
                    SerializedProperty cells = dungeonSO.FindProperty("maxBridgeCells");
                    cells.intValue = Mathf.Clamp(EditorGUILayout.IntField("이음 통로의 최대 길이 (칸)", cells.intValue), 1, 6);
                }

                EditorGUILayout.Space();
                GUILayout.Label("크기 한계", EditorStyles.boldLabel);
                SerializedProperty extent = dungeonSO.FindProperty("maxExtentCells");
                extent.intValue = Mathf.Clamp(EditorGUILayout.IntField(new GUIContent("맵 크기 한계 (칸)", "시작 조각에서 이 칸 수보다 멀리 놓지 않는다"), extent.intValue), 4, 200);
                SerializedProperty attempts = dungeonSO.FindProperty("maxAttempts");
                attempts.intValue = Mathf.Clamp(EditorGUILayout.IntField(new GUIContent("다시 해 보는 횟수", "규칙을 다 지킨 배치가 나올 때까지 다시 계산하는 횟수"), attempts.intValue), 1, 200);

                dungeonSO.ApplyModifiedProperties();
            }
            EditorGUILayout.EndScrollView();
        }

        // ───────── 씬에 가져오기 탭 ─────────

        void DrawImportTab()
        {
            centerScroll = EditorGUILayout.BeginScrollView(centerScroll);
            using (new EditorGUILayout.VerticalScope(GUILayout.MaxWidth(640f)))
            {
                GUILayout.Label(dungeon.Label + " · 씬에 가져오기", paneTitle);
                EditorGUILayout.HelpBox(
                    "고른 씬에 이 던전을 실제 조각으로 만든다. 그 씬에서 Play 를 누르면 시작 지점에서 걸어 다닐 수 있다.\n" +
                    "만든 맵은 씬 파일에 저장되지 않는다 (그래서 누가 가져와도 Git 에 올라가지 않는다). " +
                    "씬을 다시 열면 같은 시드로 다시 만들어지고, 같은 시드는 누구의 PC 에서나 같은 맵이 된다.", MessageType.Info);

                using (new EditorGUILayout.HorizontalScope())
                {
                    importScene = (SceneAsset)EditorGUILayout.ObjectField("씬", importScene, typeof(SceneAsset), false);
                    if (GUILayout.Button("지금 열린 씬", GUILayout.Width(90f)))
                    {
                        string path = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
                        if (string.IsNullOrEmpty(path)) { importMessage = "지금 열린 씬은 아직 저장되지 않았다. 먼저 씬을 저장한다."; importFailed = true; }
                        else importScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    importSeed = EditorGUILayout.IntField(new GUIContent("시드", "같은 시드는 같은 맵이 된다. 본 맵을 다른 사람에게 보여 주려면 이 숫자를 알려 준다"), importSeed);
                    if (GUILayout.Button("새 시드", GUILayout.Width(90f)))
                    {
                        importSeed = new System.Random().Next(1, 1000000);
                        GUI.FocusControl(null);
                    }
                }
                importTint = EditorGUILayout.Toggle(new GUIContent("바닥을 구역 색으로", "툴이 만든 바닥판을 구역의 색으로 칠해 구역을 구분해 본다 (만든 맵에서만, 재질은 바꾸지 않는다)"), importTint);

                EditorGUILayout.Space();
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(importScene == null || EditorApplication.isPlayingOrWillChangePlaymode))
                    {
                        if (GUILayout.Button("가져오기", GUILayout.Width(140f), GUILayout.Height(28f)))
                        {
                            AssetDatabase.SaveAssets();
                            importFailed = !DungeonSceneImport.Import(importScene, dungeon, importSeed, importTint, out string error);
                            importMessage = importFailed ? error : "";
                            GUIUtility.ExitGUI();
                        }
                    }
                    using (new EditorGUI.DisabledScope(!DungeonSceneImport.HasImport || EditorApplication.isPlayingOrWillChangePlaymode))
                    {
                        if (GUILayout.Button(new GUIContent("지우기", "가져온 던전을 씬에서 지우고, 씬을 열 때 다시 만들지 않게 한다"), GUILayout.Width(90f), GUILayout.Height(28f)))
                        {
                            DungeonSceneImport.Clear();
                            importMessage = "";
                            importFailed = false;
                        }
                    }
                    GUILayout.FlexibleSpace();
                }
                if (!string.IsNullOrEmpty(importMessage))
                    EditorGUILayout.HelpBox(importMessage, importFailed ? MessageType.Error : MessageType.Info);

                EditorGUILayout.Space();
                DrawImportStatus();

                EditorGUILayout.Space();
                GUILayout.Label("걸어 보기", EditorStyles.boldLabel);
                GUILayout.Label("가져온 씬에서 Play 를 누른다. WASD 이동, 마우스로 둘러보기, Shift 달리기, Space 점프, F 손전등, Esc 마우스 풀기 (화면을 누르면 다시 잡는다).\n" +
                    "확인용 이동이다. 게임의 플레이어나 규칙은 들어 있지 않다.", wrapMini);

                EditorGUILayout.Space();
                GUILayout.Label("예시 던전", EditorStyles.boldLabel);
                DungeonDefinition sample = DungeonGenSample.Find();
                GUILayout.Label(sample != null
                    ? "예시 던전이 이 PC 에 있다. 위의 던전 목록에서 고를 수 있다."
                    : "조각이 아직 없는 던전은 가져올 것이 없다. 예시 던전을 만들면 그레이박스 조각으로 바로 걸어 볼 수 있다.\n" +
                      DungeonGenProject.LocalRoot + " 아래에 만들어져 Git 에 올라가지 않는다.", wrapMini);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (sample == null)
                    {
                        if (GUILayout.Button("예시 던전 만들기 (내 PC 전용)", GUILayout.Width(220f)))
                        {
                            DungeonDefinition made = DungeonGenSample.Create();
                            if (made != null)
                            {
                                dungeon = made;
                                zone = null;
                                tileAsset = null;
                                Reload();
                            }
                            GUIUtility.ExitGUI();
                        }
                    }
                    else if (dungeon != sample && GUILayout.Button("예시 던전 고르기", GUILayout.Width(140f)))
                    {
                        dungeon = sample;
                        zone = null;
                        tileAsset = null;
                        Reload();
                    }
                    GUILayout.FlexibleSpace();
                }
            }
            EditorGUILayout.EndScrollView();
        }

        void DrawImportStatus()
        {
            GUILayout.Label("지금 가져온 것", EditorStyles.boldLabel);
            if (!DungeonSceneImport.HasImport)
            {
                GUILayout.Label("없음", wrapMini);
                return;
            }
            DungeonDefinition imported = DungeonSceneImport.Dungeon;
            string scenePath = DungeonSceneImport.ScenePath;
            GUILayout.Label($"{(imported != null ? imported.Label : "(지워진 던전)")}, 시드 {DungeonSceneImport.Seed}, 씬 {(string.IsNullOrEmpty(scenePath) ? "(지워진 씬)" : scenePath)}", wrapMini);

            Layout.LayoutResult result = DungeonSceneImport.LastResult;
            DungeonLayoutSource source = DungeonSceneImport.LastSource;
            if (result == null || source == null || result.tiles.Count == 0) return;

            var perZone = new System.Text.StringBuilder();
            for (int z = 0; z < source.zones.Count; z++)
            {
                int count = result.CountZone(z);
                if (count == 0) continue;
                if (perZone.Length > 0) perZone.Append(", ");
                perZone.Append(source.zones[z].Label).Append(' ').Append(count);
            }
            int width = result.maxCellX - result.minCellX + 1, depth = result.maxCellZ - result.minCellZ + 1;
            GUILayout.Label($"조각 {result.tiles.Count}개 ({perZone}). 고리 {result.loopCount}곳, 이음 통로 {result.bridgeCount}곳. " +
                $"크기 {width} x {depth}칸 ({width * source.CellSize:0} x {depth * source.CellSize:0} m).", wrapMini);

            if (result.problems.Count > 0)
            {
                EditorGUILayout.HelpBox("규칙을 다 지키지 못한 배치다 (다시 해 본 것 중 가장 나은 것). 시드를 바꾸거나 조각과 설정을 고친다.", MessageType.Warning);
                for (int i = 0; i < result.problems.Count && i < 12; i++)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label(iconWarning, GUILayout.Width(18f), GUILayout.Height(16f));
                        GUILayout.Label(result.problems[i], wrapMini);
                    }
            }
            for (int i = 0; i < result.notes.Count + source.notes.Count && i < 12; i++)
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(iconInfo, GUILayout.Width(18f), GUILayout.Height(16f));
                    GUILayout.Label(i < result.notes.Count ? result.notes[i] : source.notes[i - result.notes.Count], wrapMini);
                }
        }

        // ───────── 새 던전 ─────────

        void DrawNewDungeonForm()
        {
            newDungeonName = EditorGUILayout.TextField("이름", newDungeonName);
            newDungeonCode = EditorGUILayout.TextField("영문 이름", newDungeonCode);
            string code = DungeonGenProject.CodeName(newDungeonCode, "");
            EditorGUILayout.LabelField(code.Length > 0
                ? "폴더: " + DungeonGenProject.DungeonsFolder + "/" + code + "/ (자동)"
                : "영문 이름은 폴더 이름이 된다 (예: Mall)", wrapMini);
            using (new EditorGUI.DisabledScope(code.Length == 0))
            {
                if (GUILayout.Button("던전 만들기", GUILayout.Width(120f)))
                {
                    dungeon = DungeonGenProject.CreateDungeon(newDungeonName, code);
                    newDungeonName = newDungeonCode = "";
                    showNewDungeon = false;
                    zone = null;
                    tileAsset = null;
                    Reload();
                    GUI.FocusControl(null);
                }
            }
        }

        // ───────── 오른쪽: 고른 조각과 검사 결과 ─────────

        void DrawRightPane()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(300f)))
            {
                rightScroll = EditorGUILayout.BeginScrollView(rightScroll);
                GUILayout.Label("고른 조각", paneTitle);

                DungeonTile live = LiveTile();
                // 표에서 고른 조각은 "구역과 조각" 탭에서만 보여 준다. 열려 있는 조각은 어느 탭에서나 보여 준다
                DungeonTile current = live != null ? live : (tab == 0 ? tileAsset : null);
                if (current == null)
                    GUILayout.Label("조각 표에서 조각을 누르거나, 씬이나 프리팹 편집 화면에서 조각을 고르면 위에서 본 모습이 여기에 나온다.", wrapMini);
                else
                {
                    GUILayout.Label(current.name + (live != null ? "  (열려 있는 조각)" : ""), EditorStyles.boldLabel);
                    DrawTileDiagram(current);
                    Vector2 size = current.SizeMeters;
                    GUILayout.Label($"{DungeonGenLabels.Kind(current.kind)}, {current.footprint.x}x{current.footprint.y}칸 ({size.x:0.#} x {size.y:0.#} m), 소켓 {current.Sockets.Length}개", wrapMini);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("검사")) ShowIssues(TileValidator.Validate(current), current.name);
                        if (live != null)
                        {
                            if (GUILayout.Button(new GUIContent("소켓 자리 맞추기", "소켓을 가장 가까운 올바른 자리(칸 변의 가운데, 층 높이)로 옮긴다")))
                            {
                                int moved = TileFactory.SnapSockets(live);
                                ShowIssues(TileValidator.Validate(live), live.name + (moved > 0 ? $" (소켓 {moved}개를 옮김)" : " (옮길 소켓 없음)"));
                            }
                        }
                        else if (GUILayout.Button("프리팹 열기"))
                        {
                            AssetDatabase.OpenAsset(current.gameObject);
                            GUIUtility.ExitGUI();
                        }
                    }
                    if (live != null) DrawAddSocket(live);
                }

                EditorGUILayout.Space();
                GUILayout.Label(issuesRan ? "검사 결과: " + issuesTitle : "검사 결과", paneTitle);
                if (!issuesRan)
                    GUILayout.Label("조각을 고르거나 \"전체 검사\"를 누르면 여기에 나온다.", wrapMini);
                else if (issues.Count == 0)
                    GUILayout.Label("문제 없음", EditorStyles.label);
                else
                {
                    int errors = 0, warnings = 0, infos = 0;
                    foreach (TileIssue i in issues)
                    {
                        if (i.level == IssueLevel.Error) errors++;
                        else if (i.level == IssueLevel.Warning) warnings++;
                        else infos++;
                    }
                    GUILayout.Label($"오류 {errors}, 경고 {warnings}, 알림 {infos}", EditorStyles.miniLabel);
                    foreach (TileIssue i in issues)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUILayout.Label(IconFor((int)i.level), GUILayout.Width(18f), GUILayout.Height(16f));
                            if (GUILayout.Button(i.message, wrapMini) && i.context != null)
                                EditorGUIUtility.PingObject(i.context);
                        }
                    }
                }
                EditorGUILayout.EndScrollView();
            }
        }

        void DrawAddSocket(DungeonTile live)
        {
            EditorGUILayout.Space();
            GUILayout.Label("소켓 추가 (열려 있는 조각에)", EditorStyles.miniBoldLabel);
            var usable = sockets.FindAll(t => t.socketPrefab != null);
            if (usable.Count == 0) return;
            var names = new string[usable.Count];
            for (int i = 0; i < names.Length; i++) names[i] = usable[i].Label;
            addType = EditorGUILayout.Popup("소켓", Mathf.Clamp(addType, 0, names.Length - 1), names);
            addEdge = (TileEdge)EditorGUILayout.Popup("변", (int)addEdge, DungeonGenLabels.EdgeNames);
            int cells = TileFactory.EdgeCells(addEdge, live.footprint);
            addIndex = Mathf.Clamp(EditorGUILayout.IntField($"몇 번째 칸 (0 ~ {cells - 1})", addIndex), 0, cells - 1);
            addLevel = Mathf.Max(0, EditorGUILayout.IntField("층 (0이 바닥)", addLevel));
            if (GUILayout.Button("추가"))
            {
                TileSocket added = TileFactory.AddSocket(live, new SocketSlot(addEdge, addIndex, addLevel, usable[addType]));
                if (added != null) Selection.activeGameObject = added.gameObject;
                ShowIssues(TileValidator.Validate(live), live.name);
            }
            GUILayout.Label("벽은 뚫어 주지 않는다. 그 자리의 벽은 직접 고친다. 소켓 프리팹을 끌어다 놓은 뒤 \"소켓 자리 맞추기\"를 눌러도 된다.", wrapMini);
        }

        /// <summary>조각을 위에서 본 모습: 칸, 소켓(색 막대), 플레이어 시작 표식.</summary>
        void DrawTileDiagram(DungeonTile tile)
        {
            Vector2 size = tile.SizeMeters;
            if (size.x <= 0f || size.y <= 0f) return;
            const float pad = 14f;
            Rect area = GUILayoutUtility.GetRect(270f, 200f, GUILayout.ExpandWidth(false));
            float ppm = Mathf.Min((area.width - pad * 2f) / size.x, (area.height - pad * 2f) / size.y);
            float w = size.x * ppm, d = size.y * ppm;
            float x0 = area.x + (area.width - w) * 0.5f, y0 = area.y + (area.height - d) * 0.5f;
            float cell = tile.CellSize * ppm;

            EditorGUI.DrawRect(new Rect(x0 - 1f, y0 - 1f, w + 2f, d + 2f), new Color(0f, 0f, 0f, 0.6f));
            Color fill = tile.zone != null ? Color.Lerp(tile.zone.color, new Color(0.3f, 0.3f, 0.3f, 1f), 0.55f) : new Color(0.4f, 0.42f, 0.45f, 1f);
            fill.a = 1f;
            for (int i = 0; i < tile.footprint.x; i++)
                for (int j = 0; j < tile.footprint.y; j++)
                    EditorGUI.DrawRect(new Rect(x0 + i * cell + 1f, y0 + j * cell + 1f, cell - 2f, cell - 2f), fill);

            foreach (SpawnMarker m in tile.GetComponentsInChildren<SpawnMarker>(true))
            {
                if (m.kind != SpawnKind.PlayerSpawn) continue;
                Vector3 p = tile.transform.InverseTransformPoint(m.transform.position);
                EditorGUI.DrawRect(new Rect(x0 + p.x * ppm - 3f, y0 + (size.y - p.z) * ppm - 3f, 6f, 6f), Color.cyan);
            }

            foreach (TileSocket s in tile.Sockets)
            {
                if (s.type == null) continue;
                Vector3 p = tile.transform.InverseTransformPoint(s.transform.position);
                Vector3 f = tile.transform.InverseTransformDirection(s.transform.forward);
                bool alongX = Mathf.Abs(f.z) > Mathf.Abs(f.x);
                float len = Mathf.Max(4f, s.type.width * ppm);
                float sx = x0 + p.x * ppm, sy = y0 + (size.y - p.z) * ppm;
                Color c = s.type.color; c.a = 1f;
                Rect r = alongX ? new Rect(sx - len * 0.5f, sy - 3f, len, 6f) : new Rect(sx - 3f, sy - len * 0.5f, 6f, len);
                EditorGUI.DrawRect(r, c);
                if (p.y > 0.5f) EditorGUI.DrawRect(new Rect(sx - 2f, sy - 2f, 4f, 4f), Color.white);
            }
            GUILayout.Label("위쪽이 북(+Z). 색 막대가 소켓, 흰 점은 위층 소켓, 하늘색 점은 플레이어 시작.", wrapMini);
        }
    }
}
