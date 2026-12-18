using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>화면에 쓰는 한글 이름.</summary>
    public static class DungeonGenLabels
    {
        public static readonly string[] KindNames = { "시작", "통로", "방", "막다른 방", "구역 입구", "특수", "층 이동", "중개 방" };
        public static readonly string[] ZoneTypeNames = { "기본 구역", "테마 구역", "특수 구역" };
        public static readonly string[] EdgeNames = { "남쪽 벽", "동쪽 벽", "북쪽 벽", "서쪽 벽" };
        public static readonly string[] AlignNames = { "가운데에 맞춤", "모서리에 맞춤", "원본 원점 유지" };
        public static readonly string[] LevelRuleNames = { "어디든", "맨 위층에만", "맨 아래층에만" };
        public static readonly string[] SocketUseNames = { "제한 없음", "주 경로에 쓰지 않음", "고리에만 씀", "들어오기만" };
        /// <summary>구역의 층 배치. 순서는 <see cref="ZoneLevelPlacement"/> 와 같다.</summary>
        public static readonly string[] ZoneLevelNames = { "어디든", "맨 위", "맨 아래", "기본 구역과 같은 층", "기본 구역보다 위", "기본 구역보다 아래" };
        /// <summary>기본 구역이 고를 수 있는 층 배치 (앞의 셋).</summary>
        public static readonly string[] BaseZoneLevelNames = { "어디든", "맨 위", "맨 아래" };
        public static string ZoneLevelName(ZoneLevelPlacement p) => ZoneLevelNames[Mathf.Clamp((int)p, 0, ZoneLevelNames.Length - 1)];
        /// <summary>층을 적는 말: 0은 "시작 층", 그 밖은 "+1층", "-1층".</summary>
        public static string LevelText(int level) => level == 0 ? "시작 층" : level.ToString("+0;-0") + "층";
        /// <summary>층의 범위를 적는 말. 한 층이면 그 층만.</summary>
        public static string LevelRange(int low, int high) => low == high ? LevelText(low) : $"{low.ToString("+0;-0;0")}~{high.ToString("+0;-0;0")}층";

        /// <summary>소켓의 역할을 한 낱말로: 연결, 출입, 겸용.</summary>
        public static string Role(SocketType t) => t == null ? "" : (t.IsDual ? "겸용" : (t.kind == SocketKind.Entrance ? "출입" : "연결"));

        /// <summary>소켓 이름에 역할을 붙인다. 연결 소켓은 이름만, 나머지는 "이름 (출입)", "이름 (겸용)".</summary>
        public static string WithRole(SocketType t) => t == null ? "" : (t.IsConnect && !t.IsDual ? t.Label : $"{t.Label} ({Role(t)})");

        /// <summary>고른 역할이 무엇이 되는지 한 줄로.</summary>
        public static string RoleNote(bool connect, bool entrance) =>
            connect && entrance ? "겸용 소켓 · 같은 구역끼리 잇고, 다른 구역의 출입구로도 쓰입니다"
            : entrance ? "출입 소켓 · 다른 구역과 잇습니다"
            : "연결 소켓 · 같은 구역끼리 잇습니다";

        static GUIStyle wrapMini;
        /// <summary>줄이 넘어가는 작은 글씨. 긴 경로를 잘리지 않게 보여 줄 때 쓴다.</summary>
        public static GUIStyle WrapMini
        {
            get
            {
                if (wrapMini == null) wrapMini = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
                return wrapMini;
            }
        }

        public static string Kind(TileKind kind) => KindNames[(int)kind];
        public static string ZoneTypeName(ZoneType type) => ZoneTypeNames[(int)type];
    }

    /// <summary>
    /// 겉 크기를 위에서 본 그림에 소켓 자리를 눌러 고르는 부분. 조각 생성 창과 기존 프리팹 등록 창이 함께 쓴다.
    /// 칸 변마다 소켓을 하나 둘 수 있다. 왼쪽 클릭은 다음 소켓(끝은 없음), 오른쪽 클릭은 이전 소켓, Shift+클릭은 층 바꾸기.
    /// </summary>
    public class SocketSlotEditor
    {
        public readonly List<SocketSlot> slots = new List<SocketSlot>();
        /// <summary>소켓을 놓을 수 있는 가장 높은 층 (0이 바닥). 조각의 층 수에서 1을 뺀 값이다.</summary>
        public int maxLevel = 3;
        static readonly TileEdge[] Edges = { TileEdge.South, TileEdge.East, TileEdge.North, TileEdge.West };
        static GUIStyle centered;

        public void Reset(TileKind kind, Vector2Int footprint, SocketType connect, SocketType entrance)
        {
            slots.Clear();
            slots.AddRange(TileFactory.DefaultSlots(kind, footprint, connect, entrance));
        }

        public void Clear() => slots.Clear();

        /// <summary>겉 크기가 바뀌어 없어진 자리를 뺀다.</summary>
        /// <summary>층 수를 줄였을 때 그보다 높은 층의 소켓을 가장 높은 층으로 내린다.</summary>
        public void ClampLevels()
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].level <= maxLevel) continue;
                SocketSlot s = slots[i];
                s.level = Mathf.Max(0, maxLevel);
                slots[i] = s;
            }
        }

        public void Trim(Vector2Int footprint)
        {
            slots.RemoveAll(s => s.index >= TileFactory.EdgeCells(s.edge, footprint));
        }

        int Find(TileEdge edge, int index)
        {
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].edge == edge && slots[i].index == index) return i;
            return -1;
        }

        public void Draw(Vector2Int footprint, List<SocketType> types)
        {
            if (centered == null)
                centered = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };

            const float pad = 26f;
            float cell = Mathf.Clamp(200f / Mathf.Max(footprint.x, footprint.y), 26f, 56f);
            float w = footprint.x * cell, d = footprint.y * cell;
            Rect area = GUILayoutUtility.GetRect(w + pad * 2f, d + pad * 2f, GUILayout.ExpandWidth(false));
            float x0 = area.x + pad, y0 = area.y + pad;

            EditorGUI.DrawRect(new Rect(x0 - 1f, y0 - 1f, w + 2f, d + 2f), new Color(0f, 0f, 0f, 0.55f));
            for (int i = 0; i < footprint.x; i++)
                for (int j = 0; j < footprint.y; j++)
                    EditorGUI.DrawRect(new Rect(x0 + i * cell + 1f, y0 + j * cell + 1f, cell - 2f, cell - 2f), new Color(0.42f, 0.44f, 0.47f, 1f));

            Event e = Event.current;
            foreach (TileEdge edge in Edges)
            {
                int n = TileFactory.EdgeCells(edge, footprint);
                for (int i = 0; i < n; i++)
                {
                    Rect r = SlotRect(edge, i, x0, y0, w, d, cell);
                    int at = Find(edge, i);
                    if (at >= 0 && slots[at].type != null)
                    {
                        Color c = slots[at].type.color; c.a = 1f;
                        EditorGUI.DrawRect(r, c);
                        if (slots[at].level > 0) GUI.Label(r, "L" + slots[at].level, centered);
                    }
                    else
                    {
                        EditorGUI.DrawRect(r, new Color(0.16f, 0.16f, 0.17f, 1f));
                    }

                    if (e.type == EventType.MouseDown && r.Contains(e.mousePosition))
                    {
                        if (e.button == 0 && e.shift) { if (at >= 0) CycleLevel(at); }
                        else if (e.button == 0) CycleType(edge, i, at, types, 1);
                        else if (e.button == 1) CycleType(edge, i, at, types, -1);
                        e.Use();
                        GUI.changed = true;
                    }
                }
            }
            EditorGUILayout.LabelField("클릭: 다음 소켓 · 우클릭: 이전 소켓 · Shift+클릭: 층 바꾸기", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("위쪽이 북(+Z)입니다.", EditorStyles.miniLabel);
        }

        static Rect SlotRect(TileEdge edge, int index, float x0, float y0, float w, float d, float cell)
        {
            const float thick = 16f, gap = 4f;
            float span = cell - 8f;
            switch (edge)
            {
                case TileEdge.South: return new Rect(x0 + (index + 0.5f) * cell - span * 0.5f, y0 + d + gap, span, thick);
                case TileEdge.North: return new Rect(x0 + (index + 0.5f) * cell - span * 0.5f, y0 - gap - thick, span, thick);
                case TileEdge.East: return new Rect(x0 + w + gap, y0 + d - (index + 0.5f) * cell - span * 0.5f, thick, span);
                default: return new Rect(x0 - gap - thick, y0 + d - (index + 0.5f) * cell - span * 0.5f, thick, span);
            }
        }

        /// <summary>
        /// 그 자리의 소켓을 다음(dir 1) 또는 이전(dir -1) 유형으로 바꾼다. 순서는 없음, 첫 유형, …, 마지막 유형이고 끝에서 다시 없음으로 돌아간다.
        /// </summary>
        void CycleType(TileEdge edge, int index, int at, List<SocketType> types, int dir)
        {
            if (types.Count == 0) return;
            int first = dir > 0 ? 0 : types.Count - 1;
            if (at < 0)
            {
                slots.Add(new SocketSlot(edge, index, 0, types[first]));
                return;
            }
            int current = types.IndexOf(slots[at].type);
            int next = current < 0 ? first : current + dir;
            if (next < 0 || next >= types.Count) slots.RemoveAt(at);
            else { SocketSlot s = slots[at]; s.type = types[next]; slots[at] = s; }
        }

        void CycleLevel(int at)
        {
            SocketSlot s = slots[at];
            s.level = (s.level + 1) % (Mathf.Max(0, maxLevel) + 1);
            slots[at] = s;
        }

        /// <summary>소켓 색의 뜻을 한 줄씩 보여 준다.</summary>
        public static void DrawLegend(List<SocketType> types)
        {
            foreach (SocketType t in types)
            {
                Rect r = EditorGUILayout.GetControlRect(false, 16f);
                Color c = t.color; c.a = 1f;
                EditorGUI.DrawRect(new Rect(r.x, r.y + 2f, 12f, 12f), c);
                GUI.Label(new Rect(r.x + 18f, r.y, r.width - 18f, r.height),
                    $"{t.Label}  ({t.width:0.##} x {t.height:0.##} m, {DungeonGenLabels.Role(t)})", EditorStyles.miniLabel);
            }
            Rect w = EditorGUILayout.GetControlRect(false, 16f);
            EditorGUI.DrawRect(new Rect(w.x, w.y + 2f, 12f, 12f), new Color(0.16f, 0.16f, 0.17f, 1f));
            GUI.Label(new Rect(w.x + 18f, w.y, w.width - 18f, w.height), "소켓 없음 (벽)", EditorStyles.miniLabel);
        }
    }

    /// <summary>"조각 생성" 창. 구역, 종류, 겉 크기, 소켓을 고르면 바닥판과 둘레 벽, 소켓이 놓인 조각 프리팹을 만든다.</summary>
    public class TileCreateWindow : EditorWindow
    {
        DungeonGenWindow owner;
        DungeonDefinition dungeon;
        List<ZoneDefinition> zones = new List<ZoneDefinition>();
        List<SocketType> sockets = new List<SocketType>();
        List<SocketType> connectTypes = new List<SocketType>();
        readonly List<Vector2Int> sizes = new List<Vector2Int>();
        string[] sizeNames = new string[0];

        int zoneIndex, sizeIndex, connectIndex;
        TileKind kind = TileKind.Room;
        Vector2Int custom = new Vector2Int(3, 5);
        /// <summary>겉 크기를 프리셋에서 고르지 않고 칸 수를 직접 넣는지.</summary>
        bool customSize;
        int levels = 1;
        bool ceiling;
        bool openAfter = true;
        string displayName = "";
        string description = "";
        Vector2 scroll;
        readonly SocketSlotEditor slotEditor = new SocketSlotEditor();

        public static void Open(DungeonGenWindow owner, DungeonDefinition dungeon, ZoneDefinition zone)
        {
            var w = CreateInstance<TileCreateWindow>();
            w.titleContent = new GUIContent("조각 생성");
            w.owner = owner;
            w.dungeon = dungeon;
            w.Load(zone);
            w.minSize = new Vector2(420f, 540f);
            w.ShowUtility();
        }

        void Load(ZoneDefinition zone)
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            zones = DungeonGenProject.Zones(dungeon);
            zoneIndex = Mathf.Max(0, zones.IndexOf(zone));
            LoadSockets(zone);

            sizes.Clear();
            foreach (Vector2Int f in s.footprints)
            {
                sizes.Add(f);
                if (f.x != f.y) sizes.Add(new Vector2Int(f.y, f.x));
            }
            // 마지막 줄은 "직접 입력": 프리셋에 없는 크기도 칸 단위로는 자유롭게 만든다
            sizeNames = new string[sizes.Count + 1];
            for (int i = 0; i < sizes.Count; i++)
                sizeNames[i] = $"{sizes[i].x} x {sizes[i].y} 칸  ({sizes[i].x * s.cellSize:0.#} x {sizes[i].y * s.cellSize:0.#} m)";
            sizeNames[sizes.Count] = "직접 입력…";

            if (zone != null && zone.zoneType == ZoneType.Special)
            {
                kind = TileKind.Special;
                customSize = true;
            }
            ResetSlots();
        }

        /// <summary>고른 구역에서 쓸 수 있는 소켓만 싣는다: 공통 소켓과 그 구역 그룹의 소켓.</summary>
        void LoadSockets(ZoneDefinition zone)
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            // 처음 소켓 배치는 벽 소켓으로만 한다. 바닥·천장 소켓은 만든 뒤 관리 창의 조각 그림에서 놓는다
            sockets = DungeonGenProject.SocketsFor(zone).FindAll(t => t != null && !t.IsVertical);
            sockets.RemoveAll(t => t.socketPrefab == null || t.width > s.cellSize);
            connectTypes = sockets.FindAll(t => t.kind == SocketKind.Connect);
            connectIndex = Mathf.Clamp(connectIndex, 0, Mathf.Max(0, connectTypes.Count - 1));
        }

        // 중개 방은 1 x 1칸으로 정해져 있다
        Vector2Int Footprint => kind == TileKind.Antechamber ? Vector2Int.one : customSize ? custom : sizes[Mathf.Clamp(sizeIndex, 0, sizes.Count - 1)];
        SocketType Connect => connectTypes.Count > 0 ? connectTypes[Mathf.Clamp(connectIndex, 0, connectTypes.Count - 1)] : null;
        // 이 구역 그룹의 출입 소켓이 있으면 그것을 먼저 쓴다 (중개 방과 입구 조각을 잇는 소켓)
        SocketType Entrance => sockets.Find(t => t.kind == SocketKind.Entrance && DungeonGenProject.SocketZone(t) != null) ?? sockets.Find(t => t.kind == SocketKind.Entrance);

        void ResetSlots() => slotEditor.Reset(kind, Footprint, Connect, Entrance);

        void OnGUI()
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            if (s == null || dungeon == null || zones.Count == 0)
            {
                EditorGUILayout.HelpBox("구역이 없습니다. 관리 창에서 구역을 먼저 만드세요.", MessageType.Info);
                return;
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            var zoneNames = new string[zones.Count];
            for (int i = 0; i < zones.Count; i++) zoneNames[i] = zones[i].Label;
            EditorGUI.BeginChangeCheck();
            zoneIndex = EditorGUILayout.Popup("구역", Mathf.Clamp(zoneIndex, 0, zones.Count - 1), zoneNames);
            ZoneDefinition zone = zones[zoneIndex];
            if (EditorGUI.EndChangeCheck())
            {
                // 구역마다 고를 수 있는 소켓이 다르다 (공통 + 그 구역 그룹)
                LoadSockets(zone);
                ResetSlots();
            }

            EditorGUI.BeginChangeCheck();
            kind = (TileKind)EditorGUILayout.Popup("종류", (int)kind, DungeonGenLabels.KindNames);
            bool fixedSize = kind == TileKind.Antechamber;
            if (fixedSize) EditorGUILayout.LabelField("겉 크기", $"1 x 1칸 ({s.cellSize:0.#} x {s.cellSize:0.#} m) · 중개 방은 한 칸입니다");
            int picked = fixedSize ? (customSize ? sizes.Count : Mathf.Clamp(sizeIndex, 0, sizes.Count - 1))
                : EditorGUILayout.Popup(new GUIContent("겉 크기", "자주 쓰는 크기에서 고르거나 \"직접 입력…\"으로 가로와 세로 칸 수를 넣습니다. 한 칸은 규격의 칸 한 변입니다."),
                customSize ? sizes.Count : Mathf.Clamp(sizeIndex, 0, sizes.Count - 1), sizeNames);
            if (picked >= sizes.Count)
            {
                if (!customSize) custom = sizes[Mathf.Clamp(sizeIndex, 0, sizes.Count - 1)]; // 고르던 크기에서 이어서 고친다
                customSize = true;
            }
            else
            {
                customSize = false;
                sizeIndex = picked;
            }
            if (customSize && !fixedSize)
            {
                custom = EditorGUILayout.Vector2IntField("가로 x 세로 (칸)", custom);
                custom = new Vector2Int(Mathf.Clamp(custom.x, 1, TileFactory.MaxFootprint), Mathf.Clamp(custom.y, 1, TileFactory.MaxFootprint));
                EditorGUILayout.LabelField(" ", $"{custom.x * s.cellSize:0.#} x {custom.y * s.cellSize:0.#} m", EditorStyles.miniLabel);
            }
            if (connectTypes.Count > 0)
            {
                var names = new string[connectTypes.Count];
                for (int i = 0; i < names.Length; i++) names[i] = connectTypes[i].Label;
                connectIndex = EditorGUILayout.Popup(new GUIContent("기본 소켓", fixedSize ? "중개 방에서는 기본 구역 쪽 소켓입니다. 기본 구역의 조각이 쓰는 연결 소켓을 고르세요." : "처음에 놓일 연결 소켓입니다."),
                    Mathf.Clamp(connectIndex, 0, names.Length - 1), names);
            }
            if (EditorGUI.EndChangeCheck())
            {
                ResetSlots();
                // 층 이동 조각의 기본 배치는 한 층 위에 소켓을 둔다
                foreach (SocketSlot slot in slotEditor.slots) levels = Mathf.Max(levels, slot.level + 1);
            }

            levels = Mathf.Clamp(EditorGUILayout.IntField(new GUIContent("층 수",
                $"조각이 차지하는 층 수입니다. 한 층은 {s.levelHeight:0.#} m이고, 벽과 천장이 이 높이로 만들어집니다. 소켓은 이 층 안에만 놓을 수 있습니다."), levels), 1, TileFactory.MaxLevels);
            EditorGUILayout.LabelField(" ", $"높이 {levels * s.levelHeight:0.#} m", EditorStyles.miniLabel);
            slotEditor.maxLevel = levels - 1;
            slotEditor.ClampLevels();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("소켓 배치", EditorStyles.boldLabel);
            slotEditor.Draw(Footprint, sockets);
            SocketSlotEditor.DrawLegend(sockets);
            if (GUILayout.Button("기본 배치로", GUILayout.Width(100f))) ResetSlots();

            if ((kind == TileKind.ZoneEntrance || kind == TileKind.Antechamber) && Entrance == null)
                EditorGUILayout.HelpBox("출입 소켓이 없습니다. 소켓 탭에서 출입 소켓을 먼저 만드세요.", MessageType.Error);
            if (kind == TileKind.Antechamber)
            {
                if (zone != null && zone.zoneType == ZoneType.Base)
                    EditorGUILayout.HelpBox("중개 방은 기본 구역에 둘 수 없습니다. 기본 구역과 이어 줄 구역을 고르세요.", MessageType.Error);
                else
                    EditorGUILayout.HelpBox("기본 구역과 이 구역의 입구 조각 사이에 놓이는 작은 방입니다.\n연결 소켓은 기본 구역 쪽, 출입 소켓은 구역 쪽입니다. 이 구역의 입구 조각에 같은 출입 소켓을 두세요.", MessageType.None);
            }
            if (kind == TileKind.LevelChange)
                EditorGUILayout.HelpBox("위층 소켓 앞에는 발판만 만들어집니다. 계단이나 경사는 직접 만드세요.", MessageType.None);

            EditorGUILayout.Space();
            ceiling = EditorGUILayout.Toggle("천장 만들기", ceiling);
            displayName = EditorGUILayout.TextField(new GUIContent("표시 이름", "창에 보이는 이름입니다. 한글로 써도 됩니다. 비워 두면 파일 이름이 보입니다."), displayName);
            description = EditorGUILayout.TextField(new GUIContent("설명", "이 조각이 어떤 곳인지 적는 짧은 글입니다. 비워 두어도 되고, 나중에 관리 창에서 고칠 수 있습니다."), description);
            EditorGUILayout.LabelField("파일 이름 (자동)", TileFactory.NextTileName(zone, kind, Footprint) + ".prefab");
            EditorGUILayout.LabelField("저장 위치: " + DungeonGenProject.TilesFolder(zone), DungeonGenLabels.WrapMini);
            openAfter = EditorGUILayout.Toggle("만든 뒤 프리팹 열기", openAfter);
            EditorGUILayout.HelpBox("평평한 바닥과 둘레 벽, 소켓이 만들어집니다. 소켓이 벽 위, 층 높이에만 있으면 바닥과 벽은 자유롭게 고치거나 지워도 됩니다.\n소켓은 만든 뒤 관리 창의 미리보기에서 끌어 옮길 수 있습니다.", MessageType.None);
            EditorGUILayout.EndScrollView();

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("취소", GUILayout.Width(80f))) { Close(); return; }
                using (new EditorGUI.DisabledScope(slotEditor.slots.Count == 0))
                {
                    if (GUILayout.Button("조각 생성", GUILayout.Width(100f)))
                    {
                        var o = new TileCreateOptions
                        {
                            zone = zone, kind = kind, footprint = Footprint, displayName = displayName, description = description, ceiling = ceiling,
                            levels = levels,
                            sockets = new List<SocketSlot>(slotEditor.slots),
                        };
                        DungeonTile tile = TileFactory.Create(o);
                        if (tile == null)
                        {
                            EditorUtility.DisplayDialog("조각을 만들지 못했습니다", "Console 창에서 원인을 확인하세요.", "확인");
                            return;
                        }
                        if (owner != null) owner.OnTileAdded(zone, tile);
                        if (openAfter) AssetDatabase.OpenAsset(tile.gameObject);
                        Close();
                        GUIUtility.ExitGUI();
                    }
                }
            }
            EditorGUILayout.Space();
        }
    }

    /// <summary>
    /// "기존 프리팹 등록" 창. 이미 만들어 둔 프리팹이나 모델을 조각으로 올린다.
    /// 원본은 옮기거나 바꾸지 않고, 원본을 담은 새 조각 프리팹을 구역의 Tiles 폴더에 만든다.
    /// </summary>
    public class TileRegisterWindow : EditorWindow
    {
        DungeonGenWindow owner;
        DungeonDefinition dungeon;
        List<ZoneDefinition> zones = new List<ZoneDefinition>();
        List<SocketType> sockets = new List<SocketType>();

        GameObject source;
        int zoneIndex;
        TileKind kind = TileKind.Room;
        Vector2Int footprint = new Vector2Int(1, 1);
        RegisterAlign align = RegisterAlign.Center;
        string displayName = "";
        string description = "";
        Vector2 scroll;
        readonly SocketSlotEditor slotEditor = new SocketSlotEditor();

        public static void Open(DungeonGenWindow owner, DungeonDefinition dungeon, ZoneDefinition zone)
        {
            var w = CreateInstance<TileRegisterWindow>();
            w.titleContent = new GUIContent("기존 프리팹 등록");
            w.owner = owner;
            w.dungeon = dungeon;
            w.zones = DungeonGenProject.Zones(dungeon);
            w.zoneIndex = Mathf.Max(0, w.zones.IndexOf(zone));
            w.LoadSockets(zone);
            if (zone != null && zone.zoneType == ZoneType.Special) w.kind = TileKind.Special;
            w.minSize = new Vector2(420f, 620f);
            w.ShowUtility();
        }

        /// <summary>고른 구역에서 쓸 수 있는 소켓만 싣는다: 공통 소켓과 그 구역 그룹의 소켓.</summary>
        void LoadSockets(ZoneDefinition zone)
        {
            // 처음 소켓 배치는 벽 소켓으로만 한다. 바닥·천장 소켓은 만든 뒤 관리 창의 조각 그림에서 놓는다
            sockets = DungeonGenProject.SocketsFor(zone).FindAll(t => t != null && !t.IsVertical);
            sockets.RemoveAll(t => t.socketPrefab == null);
        }

        void OnGUI()
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            if (s == null || dungeon == null || zones.Count == 0)
            {
                EditorGUILayout.HelpBox("구역이 없습니다. 관리 창에서 구역을 먼저 만드세요.", MessageType.Info);
                return;
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUI.BeginChangeCheck();
            source = (GameObject)EditorGUILayout.ObjectField("원본 프리팹", source, typeof(GameObject), true);
            if (EditorGUI.EndChangeCheck() && source != null)
            {
                footprint = TileFactory.SuggestFootprint(source, s.cellSize);
                slotEditor.Clear();
            }

            var zoneNames = new string[zones.Count];
            for (int i = 0; i < zones.Count; i++) zoneNames[i] = zones[i].Label;
            EditorGUI.BeginChangeCheck();
            zoneIndex = EditorGUILayout.Popup("구역", Mathf.Clamp(zoneIndex, 0, zones.Count - 1), zoneNames);
            ZoneDefinition zone = zones[zoneIndex];
            if (EditorGUI.EndChangeCheck())
            {
                // 구역마다 고를 수 있는 소켓이 다르다. 새 구역에서 못 쓰는 소켓은 배치에서 뺀다
                LoadSockets(zone);
                slotEditor.slots.RemoveAll(slot => !sockets.Contains(slot.type));
            }

            bool alreadyTile = source != null && source.GetComponent<DungeonTile>() != null && EditorUtility.IsPersistent(source);
            if (alreadyTile)
            {
                EditorGUILayout.HelpBox("이미 조각입니다. 새로 만들지 않고 이 구역의 조각 목록에만 올립니다.", MessageType.Info);
            }
            else
            {
                kind = (TileKind)EditorGUILayout.Popup("종류", (int)kind, DungeonGenLabels.KindNames);
                EditorGUI.BeginChangeCheck();
                footprint = EditorGUILayout.Vector2IntField("겉 크기 (칸)", footprint);
                footprint = new Vector2Int(Mathf.Clamp(footprint.x, 1, TileFactory.MaxFootprint), Mathf.Clamp(footprint.y, 1, TileFactory.MaxFootprint));
                if (EditorGUI.EndChangeCheck()) slotEditor.Trim(footprint);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(" ", $"{footprint.x * s.cellSize:0.#} x {footprint.y * s.cellSize:0.#} m", EditorStyles.miniLabel);
                    using (new EditorGUI.DisabledScope(source == null))
                        if (GUILayout.Button("원본 크기로", GUILayout.Width(100f)))
                        {
                            footprint = TileFactory.SuggestFootprint(source, s.cellSize);
                            slotEditor.Trim(footprint);
                        }
                }
                EditorGUILayout.LabelField(" ", "층 수는 원본의 높이와 소켓이 놓인 층에서 재서 넣습니다. 등록한 뒤 고칠 수 있습니다.", DungeonGenLabels.WrapMini);
                align = (RegisterAlign)EditorGUILayout.Popup("맞춤", (int)align, DungeonGenLabels.AlignNames);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("소켓 배치", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("문이나 통로가 있는 칸 변을 누르세요.", EditorStyles.miniLabel);
                slotEditor.Draw(footprint, sockets);
                SocketSlotEditor.DrawLegend(sockets);

                EditorGUILayout.Space();
                displayName = EditorGUILayout.TextField(new GUIContent("표시 이름", "창에 보이는 이름입니다. 한글로 써도 됩니다. 비워 두면 파일 이름이 보입니다."), displayName);
                description = EditorGUILayout.TextField(new GUIContent("설명", "이 조각이 어떤 곳인지 적는 짧은 글입니다. 비워 두어도 되고, 나중에 관리 창에서 고칠 수 있습니다."), description);
                EditorGUILayout.LabelField("파일 이름 (자동)", TileFactory.NextTileName(zone, kind, footprint) + ".prefab");
                EditorGUILayout.LabelField("저장 위치: " + DungeonGenProject.TilesFolder(zone), DungeonGenLabels.WrapMini);
                EditorGUILayout.HelpBox("원본은 그대로 두고, 원본을 담은 새 조각 프리팹을 만듭니다. 벽은 만들지 않습니다.\n등록한 뒤 관리 창의 미리보기에서 소켓을 끌어 원본의 문 자리에 맞추세요.", MessageType.None);
            }
            EditorGUILayout.EndScrollView();

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("취소", GUILayout.Width(80f))) { Close(); return; }
                using (new EditorGUI.DisabledScope(source == null))
                {
                    if (GUILayout.Button("등록", GUILayout.Width(100f)))
                    {
                        var o = new TileRegisterOptions
                        {
                            source = source, zone = zone, kind = kind, footprint = footprint, displayName = displayName, description = description, align = align,
                            sockets = new List<SocketSlot>(slotEditor.slots),
                        };
                        DungeonTile tile = TileFactory.RegisterExisting(o);
                        if (tile == null)
                        {
                            EditorUtility.DisplayDialog("등록하지 못했습니다", "Console 창에서 원인을 확인하세요.", "확인");
                            return;
                        }
                        if (owner != null) owner.OnTileAdded(zone, tile);
                        Close();
                        GUIUtility.ExitGUI();
                    }
                }
            }
            EditorGUILayout.Space();
        }
    }
}
