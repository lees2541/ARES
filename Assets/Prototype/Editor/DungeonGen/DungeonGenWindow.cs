using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>
    /// 맵 생성기 관리 창. 메뉴 Tools > Dungeon Prototype > Map Generator Manager.
    /// 구역과 조각, 소켓을 여기서 만들고 고치고 검사한다. 파일이 놓이는 폴더와 이름은 창이 정한다.
    /// 던전을 실제로 만들어 보는 "테스트"와 미리보기는 생성기를 만든 뒤에 켜진다.
    /// </summary>
    public class DungeonGenWindow : EditorWindow
    {
        static readonly string[] TabNames = { "구역과 조각", "소켓", "던전 설정" };
        static readonly ZoneType[] ZoneTypes = { ZoneType.Base, ZoneType.Theme, ZoneType.Special };
        static readonly Color SelectedColor = new Color(0.24f, 0.48f, 0.9f, 0.45f);

        [SerializeField] int tab;
        [SerializeField] DungeonDefinition dungeon;
        [SerializeField] ZoneDefinition zone;
        [SerializeField] DungeonTile tileAsset;
        [SerializeField] SocketType socket;
        [SerializeField] Vector2 leftScroll, centerScroll, rightScroll;
        [SerializeField] bool showInner, showNewZone, showNewSocket, showNewDungeon;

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
            w.minSize = new Vector2(980f, 560f);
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

            tab = GUILayout.Toolbar(tab, TabNames, GUILayout.Height(24f));
            using (new EditorGUILayout.HorizontalScope())
            {
                switch (tab)
                {
                    case 0: DrawZonesTab(); break;
                    case 1: DrawSocketsTab(); break;
                    default: DrawDungeonTab(); break;
                }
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
                using (new EditorGUI.DisabledScope(true))
                {
                    GUILayout.Label("시드", GUILayout.Width(30f));
                    EditorGUILayout.IntField(0, EditorStyles.toolbarTextField, GUILayout.Width(80f));
                    GUILayout.Button(new GUIContent("테스트", "던전을 만들어 보는 기능은 생성기를 만든 뒤에 켜진다"), EditorStyles.toolbarButton, GUILayout.Width(60f));
                }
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
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 190f;
            SerializedProperty type = zoneSO.FindProperty("zoneType");
            int typeBefore = type.enumValueIndex;

            EditorGUILayout.PropertyField(zoneSO.FindProperty("displayName"), new GUIContent("이름"));
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.TextField(new GUIContent("영문 이름", "폴더와 파일 이름에 쓴다. 만든 뒤에는 바꾸지 않는다"), zone.codeName);
            type.enumValueIndex = EditorGUILayout.Popup("유형", type.enumValueIndex, DungeonGenLabels.ZoneTypeNames);
            EditorGUILayout.PropertyField(zoneSO.FindProperty("color"), new GUIContent("색"));
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel("출입구 수 (최소 ~ 최대)");
                SerializedProperty min = zoneSO.FindProperty("minEntrances"), max = zoneSO.FindProperty("maxEntrances");
                min.intValue = Mathf.Max(0, EditorGUILayout.IntField(min.intValue, GUILayout.Width(50f)));
                GUILayout.Label("~", GUILayout.Width(12f));
                max.intValue = Mathf.Max(0, EditorGUILayout.IntField(max.intValue, GUILayout.Width(50f)));
                GUILayout.FlexibleSpace();
            }
            EditorGUILayout.PropertyField(zoneSO.FindProperty("edgeOnly"), new GUIContent("가장자리 전용", "맵의 바깥 가장자리에만 놓이고 주 경로의 목표가 된다"));
            EditorGUILayout.PropertyField(zoneSO.FindProperty("relatedZones"), new GUIContent("연관 구역 (근처에 생성)"), true);
            EditorGUILayout.PropertyField(zoneSO.FindProperty("maxTilesBetweenRelated"), new GUIContent("연관 구역과의 조각 수 상한"));

            showInner = EditorGUILayout.Foldout(showInner, "안쪽 생성 설정 (생성기 단계에서 쓴다)", true);
            if (showInner)
            {
                EditorGUI.indentLevel++;
                DrawMinMax("조각 수", "tileCountMin", "tileCountMax");
                DrawMinMax("가지 수", "branchCountMin", "branchCountMax");
                DrawMinMax("가지 깊이", "branchDepthMin", "branchDepthMax");
                EditorGUILayout.PropertyField(zoneSO.FindProperty("straightness"), new GUIContent("직진 성향"));
                EditorGUILayout.PropertyField(zoneSO.FindProperty("loopChance"), new GUIContent("고리 확률"));
                EditorGUI.indentLevel--;
            }
            EditorGUIUtility.labelWidth = labelWidth;
            if (zoneSO.ApplyModifiedProperties() && type.enumValueIndex != typeBefore) Reload();
        }

        void DrawMinMax(string label, string minName, string maxName)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                SerializedProperty min = zoneSO.FindProperty(minName), max = zoneSO.FindProperty(maxName);
                int indent = EditorGUI.indentLevel;
                EditorGUI.indentLevel = 0;
                min.intValue = Mathf.Max(0, EditorGUILayout.IntField(min.intValue, GUILayout.Width(50f)));
                GUILayout.Label("~", GUILayout.Width(12f));
                max.intValue = Mathf.Max(min.intValue, EditorGUILayout.IntField(max.intValue, GUILayout.Width(50f)));
                EditorGUI.indentLevel = indent;
                GUILayout.FlexibleSpace();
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
                GUILayout.Label(new GUIContent("주 경로", "주 경로에서 뽑힐 무게. 0이면 주 경로에 놓지 않는다"), GUILayout.Width(56f));
                GUILayout.Label(new GUIContent("가지", "가지에서 뽑힐 무게. 0이면 가지에 놓지 않는다"), GUILayout.Width(56f));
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

                    EditorGUI.BeginChangeCheck();
                    float main = EditorGUILayout.FloatField(e.mainWeight, GUILayout.Width(56f));
                    float branch = EditorGUILayout.FloatField(e.branchWeight, GUILayout.Width(56f));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(zone, "가중치 바꾸기");
                        e.mainWeight = Mathf.Max(0f, main);
                        e.branchWeight = Mathf.Max(0f, branch);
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
            using (new EditorGUILayout.VerticalScope())
            {
                centerScroll = EditorGUILayout.BeginScrollView(centerScroll);
                GUILayout.Label(dungeon.Label, paneTitle);
                if (dungeonSO == null || dungeonSO.targetObject != dungeon) dungeonSO = new SerializedObject(dungeon);
                dungeonSO.Update();
                EditorGUILayout.PropertyField(dungeonSO.FindProperty("displayName"), new GUIContent("이름"));
                dungeonSO.ApplyModifiedProperties();
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.TextField("영문 이름", dungeon.codeName);
                    EditorGUILayout.TextField("폴더", DungeonGenProject.DungeonFolder(dungeon));
                }
                EditorGUILayout.HelpBox("주 경로의 수와 길이, 층의 범위, 가지, 규모, 구역 배치는 생성기를 만들 때 이 탭에 생긴다.", MessageType.Info);

                EditorGUILayout.Space();
                GUILayout.Label("구역", EditorStyles.boldLabel);
                foreach (ZoneDefinition z in zones)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(6f);
                        Rect r = GUILayoutUtility.GetRect(14f, 16f, GUILayout.Width(14f));
                        Color c = z.color; c.a = 1f;
                        EditorGUI.DrawRect(new Rect(r.x, r.y + 3f, 12f, 12f), c);
                        GUILayout.Label(z.Label, GUILayout.Width(160f));
                        GUILayout.Label(DungeonGenLabels.ZoneTypeName(z.zoneType), GUILayout.Width(80f));
                        GUILayout.Label($"조각 {z.tiles.Count}개", GUILayout.Width(70f));
                        GUILayout.Label($"출입구 {z.minEntrances}~{z.maxEntrances}", GUILayout.Width(80f));
                        GUILayout.Label(z.edgeOnly ? "가장자리 전용" : "", GUILayout.Width(90f));
                        GUILayout.FlexibleSpace();
                    }
                }

                EditorGUILayout.Space();
                GUILayout.Label("규격 (모든 던전이 함께 쓴다)", EditorStyles.boldLabel);
                DungeonGenSettings s = DungeonGenProject.Settings;
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.FloatField("칸 한 변 (m)", s.cellSize);
                    EditorGUILayout.FloatField("층 높이 (m)", s.levelHeight);
                    EditorGUILayout.TextField("데이터 루트", DungeonGenProject.Root);
                }
                if (GUILayout.Button("규격 에셋 보기", GUILayout.Width(120f))) EditorGUIUtility.PingObject(s);
                EditorGUILayout.LabelField("규격을 바꾸면 이미 만든 조각이 전부 맞지 않게 된다. 바꾸기 전에 PM과 상의한다.", wrapMini);

                EditorGUILayout.Space();
                showNewDungeon = EditorGUILayout.Foldout(showNewDungeon, "새 던전 만들기", true);
                if (showNewDungeon) DrawNewDungeonForm();
                EditorGUILayout.EndScrollView();
            }
        }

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
                    zone = null;
                    tileAsset = null;
                    Reload();
                    GUI.FocusControl(null);
                }
            }
        }

        // ───────── 오른쪽: 조각 미리보기와 검사 결과 ─────────

        void DrawRightPane()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(300f)))
            {
                rightScroll = EditorGUILayout.BeginScrollView(rightScroll);
                GUILayout.Label("미리보기", paneTitle);
                GUILayout.Label("던전 미리보기는 생성기를 만든 뒤에 여기에 나온다. 지금은 고른 조각을 위에서 본 모습을 보여 준다.", wrapMini);

                DungeonTile live = LiveTile();
                // 표에서 고른 조각은 "구역과 조각" 탭에서만 보여 준다. 열려 있는 조각은 어느 탭에서나 보여 준다
                DungeonTile current = live != null ? live : (tab == 0 ? tileAsset : null);
                if (current != null)
                {
                    EditorGUILayout.Space();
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
