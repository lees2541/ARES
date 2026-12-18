using System.Collections.Generic;
using System.IO;
using UnityEditor;
#if UNITY_2021_2_OR_NEWER
using UnityEditor.SceneManagement;
#else
using UnityEditor.Experimental.SceneManagement;
#endif
using UnityEngine;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>
    /// 맵 생성기 관리 창. 메뉴 Tools > Dungeon Prototype > Map Generator Manager.
    /// 구역과 조각, 소켓을 여기서 만들고 고치고 검사하고 지운다. 파일이 놓이는 폴더와 이름은 창이 정한다.
    /// 오른쪽의 조각 미리보기에서 소켓을 끌어 벽을 따라 옮긴다 (손으로 옮기면 규격에서 벗어나기 쉬워서, PM 2026-12-10).
    /// 그림에서 소켓을 누르면 그 소켓의 정보가 나오고, 표에서 고른 조각의 소켓을 고친 것은 "저장"을 눌러야 프리팹에 적힌다 (PM 2026-12-12).
    /// 창의 글은 문서 말투가 아니라 UI 문구로 쓴다: 짧은 합니다체, 버튼은 하는 일, 확인 창의 제목은 물음 (PM 2026-12-10).
    /// "던전 설정" 탭에서 생성 설정을 고치고, "씬에 가져오기" 탭에서 고른 씬에 던전을 만들어 Play 로 걸어 본다.
    /// "미리보기" 탭은 씬에 놓지 않고 배치만 계산해 미니맵처럼 보여 준다 (그리는 코드는 DungeonGenWindowPreview.cs).
    /// 지금 쓰는 것만 창에 둔다 (PM 2026-12-09). 규모 조절은 아직 없어서 창에 두지 않았다.
    /// </summary>
    public partial class DungeonGenWindow : EditorWindow
    {
        const int TabZones = 0, TabSockets = 1, TabDungeon = 2, TabPreview = 3, TabImport = 4;
        static readonly string[] TabNames = { "구역과 조각", "소켓", "던전 설정", "미리보기", "씬에 가져오기" };
        static readonly GUIContent[] TabLabels =
        {
            new GUIContent("구역과 조각", "구역을 만들고, 구역의 조각을 만들고 고칩니다.\n왼쪽: 구역 · 가운데: 구역 설정과 조각 표 · 오른쪽: 고른 조각의 그림과 값"),
            new GUIContent("소켓", "조각끼리 이어지는 문의 종류(소켓)를 만들고 고칩니다. 공통 소켓과 구역 그룹의 소켓으로 나뉩니다."),
            new GUIContent("던전 설정", "던전 하나의 생성 규칙: 주 경로 길이, 가지, 층, 크기 제한, 등장 풀."),
            new GUIContent("미리보기", "지금 설정과 조각으로 던전을 만들어 지도로 봅니다. 시드를 바꿔 가며 여러 번 볼 수 있습니다."),
            new GUIContent("씬에 가져오기", "만든 던전을 씬에 놓고 Play 로 걸어 봅니다."),
        };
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
        int addRelated, addApart;
        readonly Dictionary<int, int> addPoolZone = new Dictionary<int, int>();

        string newZoneName = "", newZoneCode = "";
        ZoneType newZoneType = ZoneType.Theme;
        Color newZoneColor = new Color(0.36f, 0.62f, 0.9f, 1f);

        string newSocketName = "", newSocketCode = "";
        /// <summary>새 소켓의 역할. 둘 다 켜면 겸용 소켓이다.</summary>
        bool newSocketConnect = true, newSocketEntrance;
        bool newSocketVertical;
        float newSocketWidth = 2f, newSocketHeight = 2.6f;
        Color newSocketColor = new Color(0.95f, 0.75f, 0.3f, 0.4f);
        /// <summary>새 소켓을 넣을 그룹: 0 이 공통, 1 부터는 던전의 구역 순서.</summary>
        int newSocketGroup = -1;
        /// <summary>소켓 탭에서 다른 구역 그룹의 소켓도 보여 줄지. 끄면 공통과 고른 구역의 그룹만 보인다.</summary>
        [SerializeField] bool showAllSocketGroups;
        string socketMessage = "";

        string newDungeonName = "", newDungeonCode = "";

        TileEdge addEdge;
        int addLevel, addType;

        // 조각 미리보기: 선택한 소켓과 끌고 있는 소켓 (DungeonTile.Sockets 의 순서)
        static readonly int DiagramHash = "DungeonGenTileDiagram".GetHashCode();
        [SerializeField] int selectedSocket = -1;
        DungeonTile socketOwner;
        int dragSocket = -1, dragLevel;
        // 바닥·천장 소켓을 끌 때: 놓으려는 칸과 면(천장이면 true)
        bool dragVertical, dragUp;
        Vector2Int dragCell;
        int addVerticalType, addCellX = 1, addCellZ = 1, addFace;
        TileEdge dragEdge;
        float dragAlong;
        bool dragMoved, dragBlocked;
        /// <summary>누른 소켓이 이미 선택돼 있던 것인지. 끌지 않고 놓으면 다음 소켓으로 바꾼다.</summary>
        bool clickCycles;

        struct EmptySlot
        {
            public TileEdge edge;
            public float along;
            public Rect rect;
            // 바닥·천장 소켓의 빈 자리: 칸과 면(천장이면 up)
            public bool vertical, up;
            public Vector2Int cell;
        }

        static readonly string[] FaceNames = { "벽", "바닥·천장" };
        static readonly string[] VerticalSideNames = { "바닥", "천장" };

        /// <summary>조각 그림에서 소켓이 없는 칸 변의 가운데. 누르면 그 자리에 소켓이 생긴다.</summary>
        readonly List<EmptySlot> emptySlots = new List<EmptySlot>();
        string paneMessage = "";

        // 소켓 편집본: 표에서 고른 조각(프리팹 파일)의 소켓을 고치면 편집본에 먼저 반영하고, "저장"을 눌러야 파일에 적는다 (PM 2026-12-12).
        // 스크립트를 다시 읽어도 이어지도록 창과 함께 기억한다
        [SerializeField] DungeonTile draftOwner;
        [SerializeField] GameObject draftRoot;
        [SerializeField] bool draftDirty;
        [SerializeField] long draftStamp;
        /// <summary>화면 확인처럼 사람이 없는 실행에서 켠다. 저장하지 않은 소켓 변경을 두고 떠날 때 묻지 않고 버린다.</summary>
        [System.NonSerialized] public bool Unattended;
        /// <summary>조각 그림 아래에 지금 보이는 글 (끄는 동안에는 자리와 변 기준 비율). 화면 확인에서 읽는다.</summary>
        [System.NonSerialized] public string DiagramCaption = "";
        /// <summary>조각 그림 아래 "선택한 소켓" 정보 칸의 자리 줄. 선택한 소켓이 없으면 빈 글. 화면 확인에서 읽는다.</summary>
        [System.NonSerialized] public string SocketInfoPlace = "";
        GUIStyle dragLabel;
        static readonly Color UnsavedColor = new Color(1f, 0.72f, 0.3f);

        // 적용 전 변경 (PM 2026-12-14): 던전·구역·소켓 설정을 고친 것은 메모리에만 두고, 창 맨 위의 "적용"을 눌러야 파일에 적는다.
        // "취소"는 적용하기 전(마지막으로 적용한 모습)으로 되돌린다. 고치기 전의 모습을 글(JSON)로 적어 두었다가 취소할 때 다시 읽힌다.
        // 스크립트를 다시 읽어도 이어지도록 창과 함께 기억한다
        [SerializeField] List<UnityEngine.Object> pendingObjects = new List<UnityEngine.Object>();
        [SerializeField] List<string> pendingClean = new List<string>();
        /// <summary>지금 보이는 설정 파일의 고치기 전 모습. 입력이 들어올 때마다 새로 적는다 (적용 전 변경이 있는 것은 빼고).</summary>
        readonly Dictionary<UnityEngine.Object, string> watchedClean = new Dictionary<UnityEngine.Object, string>();
        /// <summary>오른쪽 칸의 탭: 0 조각, 1 소켓.</summary>
        [SerializeField] int rightTab;
        /// <summary>조각 그림에서 보는 층 (복층 조각). 0 이 맨 아래.</summary>
        [SerializeField] int diagramLevel;
        int levelSyncedSocket = -1;
        string diagramHelp = "";
        /// <summary>조각 표에서 방금 조각을 골랐는지. 씬에서 고른 조각보다 표에서 고른 조각을 먼저 보여 준다 (씬의 선택이 바뀌면 풀린다).</summary>
        [System.NonSerialized] bool tableChosen;
        [System.NonSerialized] int focusSignature;
        Texture iconApply, iconCancel, iconTrash, iconPlus, iconMinus, iconFolder, iconPrev, iconNext, iconHelp, iconOpen;

        // 속성 묶음: 사용자가 펴거나 접은 것만 적어 둔다 (나머지는 묶음마다 정한 처음 상태). 창과 함께 저장된다
        [SerializeField] List<string> openedGroups = new List<string>();
        [SerializeField] List<string> closedGroups = new List<string>();
        /// <summary>조각 표에서 찾는 말 (이름, 표시 이름, 종류, 이름표).</summary>
        [SerializeField] string tileSearch = "";
        GUIStyle foldTitle, foldSummary;
        static readonly Color ChangedDot = new Color(0.35f, 0.62f, 1f);
        // "선택한 조각"에서 적는 중인 값 (파일 이름, 겉 크기). 다른 조각을 고르면 그 조각의 값으로 다시 채운다
        // 스크립트를 다시 읽으면 아래 목록(resizeSizes)이 비므로, 그때 다시 채우도록 이 값도 남기지 않는다
        [System.NonSerialized] DungeonTile editOwner;
        string renameText = "";
        Vector2Int resizeTo;
        bool resizeCustom;
        readonly List<Vector2Int> resizeSizes = new List<Vector2Int>();
        string[] resizeNames = new string[0];

        // 조각 설명: 적는 동안에는 여기에 두고, 칸을 벗어나거나 다른 조각을 고르면 저장한다 (글자마다 프리팹을 저장하지 않게)
        const string DescriptionControl = "DungeonGenTileDescription";
        DungeonTile descriptionOwner;
        string descriptionText = "";
        bool descriptionDirty, descriptionCommit;
        Rect descriptionScreenRect;

        /// <summary>미리보기에 그린 소켓 막대의 가운데 (창 기준 좌표). 화면을 찍는 스크립트가 끌기를 흉내 낼 때 쓴다.</summary>
        [System.NonSerialized] public Vector2[] SocketPointsInWindow = new Vector2[0];
        /// <summary>조각 그림에서 소켓이 없는 자리(칸 변의 가운데)의 창 안 좌표. 화면 확인용 코드가 클릭을 흉내 낼 때 쓴다.</summary>
        [System.NonSerialized] public Vector2[] EmptySlotPointsInWindow = new Vector2[0];
        /// <summary>조각 표 첫 줄의 이름 칸의 창 안 좌표. 화면 확인용 코드가 더블클릭을 흉내 낼 때 쓴다.</summary>
        [System.NonSerialized] public Vector2 FirstTileNamePointInWindow;

        /// <summary>조각 그림의 i 번째 빈 자리가 어느 벽의 어디인지 (<see cref="EmptySlotPointsInWindow"/> 와 같은 순서).</summary>
        public bool TryGetEmptySlot(int i, out TileEdge edge, out float along)
        {
            edge = TileEdge.South;
            along = 0f;
            if (i < 0 || i >= emptySlots.Count) return false;
            edge = emptySlots[i].edge;
            along = emptySlots[i].along;
            return true;
        }

        /// <summary>조각 그림의 i 번째 빈 자리가 바닥·천장 소켓의 자리면 어느 칸의 어느 면(up 이 true 면 천장)인지.</summary>
        public bool TryGetEmptyVerticalSlot(int i, out Vector2Int cell, out bool up)
        {
            cell = Vector2Int.zero;
            up = false;
            if (i < 0 || i >= emptySlots.Count || !emptySlots[i].vertical) return false;
            cell = emptySlots[i].cell;
            up = emptySlots[i].up;
            return true;
        }

        List<DungeonDefinition> dungeons = new List<DungeonDefinition>();
        List<ZoneDefinition> zones = new List<ZoneDefinition>();
        List<SocketType> sockets = new List<SocketType>();
        /// <summary>소켓이 속한 구역 그룹. 공통 소켓은 null. Reload 에서 채운다.</summary>
        readonly Dictionary<SocketType, ZoneDefinition> socketGroups = new Dictionary<SocketType, ZoneDefinition>();
        List<KeyValuePair<DungeonTile, int>> socketUsage = new List<KeyValuePair<DungeonTile, int>>();
        readonly Dictionary<DungeonTile, int> tileStatus = new Dictionary<DungeonTile, int>();
        List<TileIssue> issues = new List<TileIssue>();
        string issuesTitle = "";
        // 스크립트를 다시 읽으면 검사 결과 목록(issues)은 비므로 "검사했다"는 표시도 남기지 않는다 (빈 목록이 "문제가 없습니다"로 보이지 않게)
        [System.NonSerialized] bool issuesRan;
        SerializedObject zoneSO, socketSO, dungeonSO;

        GUIStyle wrapMini, rowButton, paneTitle, wrapArea;
        Texture iconError, iconWarning, iconInfo, iconOk;

        [MenuItem("Tools/Dungeon Prototype/Map Generator Manager")]
        public static void Open()
        {
            var w = GetWindow<DungeonGenWindow>();
            w.titleContent = new GUIContent("맵 생성기 관리");
            w.minSize = new Vector2(900f, 520f);
            w.Show();
        }

        void OnEnable()
        {
            wantsMouseMove = true; // 던전 미리보기에서 마우스를 올린 조각을 알려 주려고
            // 스크립트를 다시 읽은 뒤: 남아 있는 소켓 편집본을 다시 잡는다
            if (draftRoot != null) TileFactory.AdoptDraft(draftRoot);
            RefreshUnsavedFlag();
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Reload();
        }

        void OnFocus() { ZoneTileLinkRepair.RepairNow(); Reload(); }
        void OnLostFocus() => CommitDescription();
        void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.update -= LeaveDraftOnUpdate;
        }
        /// <summary>창을 닫을 때. 저장할지는 Unity 가 닫기 전에 이미 물었다 (<see cref="SaveChanges"/>). 남은 편집본을 닫는다.</summary>
        void OnDestroy() => DropDraft();
        void OnProjectChange() { ZoneTileLinkRepair.RepairNow(); Reload(); Repaint(); }
        /// <summary>받은 조각을 다시 읽힌 뒤(<see cref="ZoneTileLinkRepair"/>) 목록과 검사 표시를 새로 읽는다.</summary>
        internal void ReloadAfterRepair() { Reload(); Repaint(); }
        void OnSelectionChange() { tableChosen = false; Repaint(); }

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
            socketGroups.Clear();
            foreach (SocketType t in sockets) socketGroups[t] = DungeonGenProject.SocketZone(t);
            if (socket == null || !sockets.Contains(socket)) socket = sockets.Count > 0 ? sockets[0] : null;
            socketUsage = socket != null ? DungeonGenProject.TilesUsing(socket) : new List<KeyValuePair<DungeonTile, int>>();
            RefreshTileStatus();
            watchedClean.Clear(); // 파일이 밖에서 바뀌었을 수 있다. 고치기 전 모습은 다음 입력 때 새로 적는다
            previewEpoch++; // 조각이나 설정 파일이 바뀌었을 수 있으니 던전 미리보기를 다시 계산하게 한다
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
            tableChosen = true;
            tab = 0;
            paneMessage = "";
            Reload();
            ShowIssues(TileValidator.Validate(tile), tile.name);
            Repaint();
        }

        /// <summary>표에서 조각을 고르고 그 조각의 소켓 하나를 선택한 상태로 만든다 (화면을 찍을 때 쓴다).</summary>
        public void SelectSocket(DungeonTile tile, int index)
        {
            tileAsset = tile;
            tableChosen = true;
            socketOwner = tile;
            selectedSocket = index;
            if (index >= 0) rightTab = 1;
            tab = 0;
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

        /// <summary>
        /// 오른쪽에 보여 줄 조각. 씬이나 프리팹 편집 화면에서 고른 조각이 먼저다.
        /// 표에서 고른 조각이 프리팹 편집 화면에 열려 있으면 열린 쪽을 쓴다 (파일을 따로 고쳐 열린 내용과 어긋나지 않게).
        /// </summary>
        DungeonTile CurrentTile(out bool live)
        {
            DungeonTile tile = tableChosen && tab == 0 && tileAsset != null ? null : LiveTile();
            live = tile != null;
            if (live) return tile;
            if (tab != 0 || tileAsset == null) return null;
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot != null && stage.assetPath == AssetDatabase.GetAssetPath(tileAsset))
            {
                var open = stage.prefabContentsRoot.GetComponent<DungeonTile>();
                if (open != null) { live = true; return open; }
            }
            return tileAsset;
        }

        // ───────── 소켓 편집본 ─────────

        DungeonTile DraftTile => draftRoot != null ? draftRoot.GetComponent<DungeonTile>() : null;

        /// <summary>저장하지 않은 소켓 변경이 있는지.</summary>
        public bool HasUnsavedSocketEdits => draftDirty && draftRoot != null;

        /// <summary>화면 확인이 실패했을 때 까닭을 적으려고 읽는다: 편집본의 주인, 고른 조각, 떠나기를 기다리는지, 오른쪽 칸의 알림.</summary>
        public string DraftDebug => $"draft of {(draftOwner != null ? draftOwner.name : "none")}, chosen {(tileAsset != null ? tileAsset.name : "none")}, dirty {draftDirty}, "
            + $"leave queued {leaveQueued}, description dirty {descriptionDirty}, selected socket {selectedSocket}, message \"{paneMessage}\"";

        /// <summary>오른쪽 칸이 보여 주는 조각: 저장하지 않은 소켓 변경이 있으면 그 편집본, 없으면 표에서 고른 조각 프리팹.</summary>
        public DungeonTile ShownTile => Shown(tileAsset, false);

        DungeonTile Shown(DungeonTile current, bool live)
        {
            if (live || current == null || current != draftOwner || draftRoot == null) return current;
            DungeonTile draft = DraftTile;
            return draft != null ? draft : current;
        }

        string UnsavedText() => $"\"{(draftOwner != null ? draftOwner.name : "")}\" 조각에 적용하지 않은 변경이 있습니다.";

        static long StampOf(DungeonTile asset)
        {
            string path = asset != null ? AssetDatabase.GetAssetPath(asset) : "";
            return string.IsNullOrEmpty(path) || !File.Exists(path) ? 0L : File.GetLastWriteTimeUtc(path).Ticks;
        }

        /// <summary>
        /// 소켓을 고칠 대상. 열어 둔 조각(씬, 프리팹 편집 화면)은 그대로 돌려주고, 프리팹 파일이면 편집본을 열어 돌려준다.
        /// 편집본을 고친 것은 "저장"을 눌러야 파일에 적힌다.
        /// </summary>
        DungeonTile ForEdit(DungeonTile tile)
        {
            if (tile == null || !EditorUtility.IsPersistent(tile)) return tile;
            if (draftOwner == tile && draftRoot != null && DraftTile != null) return DraftTile;
            CommitDescription(); // 적던 설명이 있으면 먼저 그 조각의 편집본에 넣는다
            if (draftOwner == tile && draftRoot != null && DraftTile != null) return DraftTile; // 방금 그 설명 때문에 열렸다
            // 다른 조각의 저장하지 않은 변경이 아직 남아 있으면(떠난 것을 묻기 전) 여기서 먼저 묻는다
            if (HasUnsavedSocketEdits) LeaveDraft(); else DropDraft();
            DungeonTile draft = TileFactory.BeginDraft(tile);
            if (draft == null) return tile;
            draftOwner = tile;
            draftRoot = TileFactory.DraftRoot;
            draftDirty = false;
            draftStamp = StampOf(tile);
            return draft;
        }

        /// <summary>편집본을 검사한 결과의 제목 끝에 붙는 말.</summary>
        const string DraftSuffix = " · 적용 전";

        void MarkDraftDirty()
        {
            draftDirty = true;
            RefreshUnsavedFlag();
        }

        void ForgetDraft()
        {
            draftRoot = null;
            draftOwner = null;
            draftDirty = false;
            draftStamp = 0L;
            RefreshUnsavedFlag();
        }

        void DropDraft()
        {
            if (draftRoot != null)
            {
                TileFactory.AdoptDraft(draftRoot);
                TileFactory.DropDraft();
            }
            ForgetDraft();
        }

        /// <summary>저장하지 않은 소켓 변경을 조각 프리팹에 적는다 ("저장" 버튼). 적었으면 true.</summary>
        public bool SaveSocketEdits()
        {
            if (draftRoot == null) { ForgetDraft(); return false; }
            DungeonTile owner = draftOwner;
            if (owner == null || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(owner)))
            {
                DropDraft();
                paneMessage = "조각 파일이 없어져 소켓 변경을 저장하지 못했습니다.";
                return false;
            }
            if (StampOf(owner) != draftStamp && !Unattended && !EditorUtility.DisplayDialog("바뀐 파일에 덮어쓸까요?",
                $"소켓을 고치는 동안 \"{owner.name}\" 프리팹 파일이 다른 곳에서 바뀌었습니다.\n저장하면 그 변경이 지금 보이는 내용으로 덮어써집니다.", "덮어쓰기", "취소"))
                return false;
            TileFactory.AdoptDraft(draftRoot);
            if (!TileFactory.SaveDraft(owner))
            {
                paneMessage = "소켓 변경을 저장하지 못했습니다.";
                return false;
            }
            ForgetDraft();
            paneMessage = "소켓 변경을 저장했습니다." + (TileFactory.CanRebuildWalls(owner) ? " 벽의 구멍은 \"벽 다시 만들기\"로 맞출 수 있습니다." : "");
            ShowIssues(TileValidator.Validate(owner), owner.name);
            RefreshTileStatus();
            previewEpoch++;
            Repaint();
            return true;
        }

        /// <summary>저장하지 않은 소켓 변경을 버린다 ("되돌리기" 버튼).</summary>
        public void DiscardSocketEdits()
        {
            bool had = HasUnsavedSocketEdits;
            DungeonTile owner = draftOwner;
            DropDraft();
            if (had)
            {
                paneMessage = "소켓 변경을 되돌렸습니다.";
                if (owner != null) ShowIssues(TileValidator.Validate(owner), owner.name);
            }
            Repaint();
        }

        /// <summary>창을 닫을 때 Unity 가 묻는 "저장"의 답.</summary>
        public override void SaveChanges()
        {
            if (ApplyAll()) base.SaveChanges();
        }

#if UNITY_6000_0_OR_NEWER
        /// <summary>창을 닫을 때 Unity 가 묻는 "저장 안 함"의 답. 편집본은 창이 닫힐 때(<see cref="OnDestroy"/>)도 닫히므로 여기서는 미리 닫아 둘 뿐이다.</summary>
        public override void DiscardChanges()
        {
            DropDraft();
            CancelPendingSettings();
            base.DiscardChanges();
        }
#endif

        /// <summary>편집본을 연 조각이 프리팹 편집 화면에 열려 있는지. 열려 있으면 오른쪽 칸은 열린 쪽을 고친다.</summary>
        static bool OpenInPrefabStage(DungeonTile asset)
        {
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null && asset != null && stage.assetPath == AssetDatabase.GetAssetPath(asset);
        }

        /// <summary>
        /// 그리기 전에 편집본을 살핀다. 바뀐 것이 없는 편집본은 닫고(다음에 고칠 때 파일에서 새로 연다),
        /// 저장하지 않은 변경을 둔 채 다른 조각으로 가거나 그 조각을 프리팹 편집 화면에 열었으면 저장할지 묻는다.
        /// </summary>
        void CheckDraft()
        {
            if (draftRoot == null)
            {
                if (draftDirty) paneMessage = "적용하지 않은 변경이 사라졌습니다. 편집본이 닫혔습니다.";
                if (draftDirty || draftOwner != null) ForgetDraft();
                return;
            }
            TileFactory.AdoptDraft(draftRoot);
            if (!draftDirty) { DropDraft(); return; }
            if (draftOwner == null)
            {
                DropDraft();
                paneMessage = "조각이 지워져 적용하지 않은 변경을 버렸습니다.";
                return;
            }
            if (tileAsset == draftOwner && !OpenInPrefabStage(draftOwner)) return;
            // 묻는 것은 창을 다 그린 뒤에 한다. 그리는 도중(Layout)에 묻고 빠져나가면 이어지는 Repaint 가 자리를 찾지 못해 GUI 오류가 난다
            if (leaveQueued) return;
            leaveQueued = true;
            // delayCall 은 에디터가 다른 창 뒤에 있으면 돌지 않을 때가 있다. update 는 뒤에 있어도 돈다
            EditorApplication.update += LeaveDraftOnUpdate;
        }

        void LeaveDraftOnUpdate()
        {
            EditorApplication.update -= LeaveDraftOnUpdate;
            LeaveDraftLater();
        }

        [System.NonSerialized] bool leaveQueued;

        void LeaveDraftLater()
        {
            leaveQueued = false;
            if (this == null) return; // 그 사이 창이 닫혔다 (닫을 때 편집본도 닫혔다)
            if (!HasUnsavedSocketEdits) return;
            if (draftOwner != null && tileAsset == draftOwner && !OpenInPrefabStage(draftOwner)) return; // 그 조각으로 돌아왔다
            LeaveDraft();
        }

        /// <summary>
        /// 저장하지 않은 소켓 변경을 두고 떠날 때: 저장할지 묻고 편집본을 닫는다.
        /// 다른 조각으로 갔으면 지금 보이는 검사 결과와 알림(새 조각의 것)을 그대로 두고,
        /// 같은 조각이 계속 보이면(Play 에 들어갈 때 등) 그 조각의 저장된 모습으로 검사 결과와 알림을 바꾼다.
        /// </summary>
        void LeaveDraft()
        {
            DungeonTile owner = draftOwner;
            bool stillShown = owner != null && tileAsset == owner;
            List<TileIssue> keptIssues = issues;
            string keptTitle = issuesTitle, keptMessage = paneMessage;
            bool keptRan = issuesRan;
            bool save = !Unattended && EditorUtility.DisplayDialog("변경을 적용할까요?",
                UnsavedText() + "\n적용하지 않으면 이 조각에서 고친 것이 사라집니다.", "적용", "버리기");
            bool saved = save && SaveSocketEdits();
            if (!saved) DropDraft();
            if (!stillShown)
            {
                issues = keptIssues;
                issuesTitle = keptTitle;
                // 보이던 것이 방금 닫은 편집본의 검사 결과였으면(고른 조각 없이 떠났을 때) 남기지 않는다
                issuesRan = keptRan && !(keptTitle ?? "").EndsWith(DraftSuffix);
                paneMessage = keptMessage;
            }
            else if (!saved)
            {
                paneMessage = "적용하지 않은 변경을 버렸습니다.";
                ShowIssues(TileValidator.Validate(owner), owner.name);
            }
            Repaint();
        }

        void OnPlayModeChanged(PlayModeStateChange change)
        {
            // Play 에 들어가면 편집본을 둔 임시 씬이 남는다는 보장이 없다. 들어가기 전에 정리한다
            if (change != PlayModeStateChange.ExitingEditMode || draftRoot == null) return;
            if (draftDirty) LeaveDraft(); else DropDraft();
        }

        // ───────── 그리기 ─────────

        void EnsureStyles()
        {
            if (wrapMini != null) return;
            wrapMini = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
            dragLabel = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter };
            dragLabel.normal.textColor = Color.white;
            rowButton = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, richText = true, clipping = TextClipping.Clip };
            wrapArea = new GUIStyle(EditorStyles.textArea) { wordWrap = true };
            paneTitle = new GUIStyle(EditorStyles.boldLabel);
            foldTitle = new GUIStyle(EditorStyles.foldout) { fontStyle = FontStyle.Bold };
            foldSummary = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip };
            iconError = EditorGUIUtility.FindTexture("console.erroricon.sml");
            iconWarning = EditorGUIUtility.FindTexture("console.warnicon.sml");
            iconInfo = EditorGUIUtility.FindTexture("console.infoicon.sml");
            iconOk = EditorGUIUtility.FindTexture("TestPassed");
            iconApply = FindIcon("SaveAs", "SaveActive");
            iconCancel = FindIcon("UndoHistory", "Refresh");
            iconTrash = FindIcon("TreeEditor.Trash");
            iconPlus = FindIcon("Toolbar Plus");
            iconMinus = FindIcon("Toolbar Minus");
            iconFolder = FindIcon("FolderOpened Icon", "Folder Icon");
            iconPrev = FindIcon("tab_prev", "back");
            iconNext = FindIcon("tab_next", "forward");
            iconHelp = FindIcon("_Help");
            iconOpen = FindIcon("editicon.sml");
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
            GuardBegin();
            try
            {
                DrawWindow();
                GuardEnd();
            }
            finally { Bold(false); } // 그리다가 빠져나가도(ExitGUI) 굵은 글씨가 다른 창에 남지 않게
        }

        // ───────── 글 칸에 앞서 적던 글이 따라오지 않게 (PM 2026-12-14) ─────────
        //
        // IMGUI 는 칸을 "몇 번째로 그린 것인지"로 구분하고, 글을 적던 칸도 그 번호로 기억한다.
        // 칸에 글을 적은 뒤 접기·펴기나 버튼으로 화면의 구성이 바뀌면 번호가 밀려서, 같은 번호에 온 다른 칸이
        // "적던 칸"이 되고 앞서 적던 글이 그 칸에 나타난다. 고른 것(탭, 조각 등)이 바뀔 때만 입력을 놓아서는
        // 접기·펴기, 목록에 줄 더하기 같은 변화를 막지 못했다. 그래서 창에 그린 것의 수가 바뀌면 입력을 놓는다.

        [System.NonSerialized] EventType guardEvent;
        [System.NonSerialized] int guardCount;
        [System.NonSerialized] bool guardPrimed;
        /// <summary>조각 찾기 칸의 이름. 적는 대로 아래 목록이 바뀌는 칸이라 구성이 바뀌어도 입력을 놓지 않는다.</summary>
        const string SearchFieldName = "DungeonGenWindow.TileSearch";
        static readonly int GuardHint = "DungeonGenWindow.TextFocusGuard".GetHashCode();

        /// <summary>확인용: 지키기를 끈다 (고치기 전의 동작을 재현한다).</summary>
        [System.NonSerialized] public bool DebugGuardOff;
        /// <summary>확인용: 창 맨 앞에 보이지 않는 것을 이만큼 더 그려 번호를 민다.</summary>
        [System.NonSerialized] public int DebugExtraControls;
        /// <summary>확인용: 마지막으로 그린 뒤 키보드를 가진 것의 번호 (0이면 없음).</summary>
        public int DebugKeyboard { get; private set; }
        /// <summary>확인용: 마지막으로 그린 뒤 글 칸이 입력 중이었는지.</summary>
        public bool DebugEditing { get; private set; }
        /// <summary>확인용: 구성이 바뀌어 입력을 놓은 횟수.</summary>
        public int DebugFocusDrops { get; private set; }
        /// <summary>확인용: "씬에 가져오기" 탭의 시드 칸 안의 한 점 (창 기준).</summary>
        public Vector2 DebugSeedAt { get; private set; }
        /// <summary>확인용: 시드 칸의 값.</summary>
        public int DebugSeed => importSeed;

        void GuardBegin()
        {
            guardEvent = Event.current.type;
            for (int i = 0; i < DebugExtraControls; i++) GUIUtility.GetControlID(FocusType.Passive);
        }

        void GuardEnd()
        {
            // 번호는 그린 순서대로 붙으므로, 맨 끝에서 받은 번호가 곧 이번에 그린 것의 수다
            int count = GUIUtility.GetControlID(GuardHint, FocusType.Passive);
            if (guardEvent == EventType.Layout)
            {
                // 찾기 칸은 적는 대로 그 아래 목록이 바뀐다. 칸의 번호는 그대로이므로 입력을 놓지 않는다.
                // (번호가 밀렸다면 그 번호는 더 이상 찾기 칸이 아니므로 이름이 맞지 않아 아래에서 놓인다)
                bool searching = GUI.GetNameOfFocusedControl() == SearchFieldName;
                if (guardPrimed && count != guardCount && GUIUtility.keyboardControl != 0 && !searching && !DebugGuardOff)
                {
                    DropTextFocus();
                    DebugFocusDrops++;
                    Repaint();
                }
                guardCount = count;
                guardPrimed = true;
            }
            DebugKeyboard = GUIUtility.keyboardControl;
            DebugEditing = EditorGUIUtility.editingTextField;
        }

        void DrawWindow()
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
                EditorGUILayout.HelpBox("던전이 없습니다. 아래에서 첫 던전을 만드세요.", MessageType.Info);
                DrawNewDungeonForm();
                return;
            }

            HandleDescriptionEvents();
            if (Event.current.type == EventType.Layout)
            {
                CheckDraft();
                CheckFocusSignature();
            }
            WatchSettings();
            EditorGUI.BeginChangeCheck();
            try { DrawTabs(); }
            finally
            {
                // 그리다가 빠져나가도(ExitGUI) 이번 입력으로 바뀐 설정을 놓치지 않는다
                if (EditorGUI.EndChangeCheck()) CollectPending();
            }
        }

        void DrawTabs()
        {
            int tabBefore = tab;
            tab = GUILayout.Toolbar(Mathf.Clamp(tab, 0, TabNames.Length - 1), TabLabels, GUILayout.Height(24f));
            if (tab != tabBefore)
            {
                issuesRan = false; // 다른 탭에서 본 검사 결과를 남겨 두지 않는다
                CommitDescription();
                GUI.FocusControl(null);
            }
            if (tab == TabDungeon) { DrawDungeonTab(); return; }
            if (tab == TabPreview) { DrawPreviewTab(); return; }
            if (tab == TabImport) { DrawImportTab(); return; }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (tab == TabZones) DrawZonesTab();
                else DrawSocketsTab();
                DrawRightPane();
            }
        }

        void DrawFirstSetup()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("맵 생성기 관리", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "던전 생성기 데이터가 없습니다.\n" +
                "\"처음 설정\"을 누르면 " + DungeonGenProject.DefaultRoot + "에 규격 에셋과 기본 소켓 3종(문, 넓은 통로, 구역 입구)이 만들어집니다.",
                MessageType.Info);
            if (GUILayout.Button(new GUIContent("처음 설정", "맵 생성기가 쓰는 규격 파일과 기본 소켓, 폴더를 만듭니다. 프로젝트에서 한 번만 하면 됩니다."), GUILayout.Width(160f), GUILayout.Height(28f)))
            {
                DungeonGenProject.EnsureSettings();
                Reload();
            }
        }

        /// <summary>Unity 에 들어 있는 아이콘을 이름으로 찾는다. 어두운 화면이면 그 화면용(d_)을 먼저 찾고, 없으면 null.</summary>
        static Texture FindIcon(params string[] names)
        {
            foreach (string name in names)
            {
                Texture found = EditorGUIUtility.isProSkin ? EditorGUIUtility.FindTexture("d_" + name) : null;
                if (found == null) found = EditorGUIUtility.FindTexture(name);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>아이콘 버튼의 내용. 아이콘을 찾지 못한 Unity 에서는 글자로 보여 준다. 설명은 마우스를 올리면 나온다.</summary>
        static GUIContent IconLabel(Texture icon, string fallback, string tip)
        {
            return icon != null ? new GUIContent(icon, tip) : new GUIContent(fallback, tip);
        }

        /// <summary>글 칸에 남아 있는 입력을 놓는다. 화면의 구성이 바뀔 때 부른다.
        /// IMGUI 는 칸을 순서로 구분해서, 구성이 바뀐 뒤 같은 순서에 온 다른 칸에 앞서 적던 글이 들어가는 일이 있다 (PM 2026-12-14).</summary>
        void DropTextFocus()
        {
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
        }

        /// <summary>고른 것(탭, 던전, 구역, 조각, 소켓)이 바뀌었으면 글 칸의 입력을 놓는다.</summary>
        void CheckFocusSignature()
        {
            int signature = 17;
            unchecked
            {
                signature = signature * 31 + tab;
                signature = signature * 31 + rightTab;
                signature = signature * 31 + (dungeon != null ? dungeon.GetHashCode() : 0);
                signature = signature * 31 + (zone != null ? zone.GetHashCode() : 0);
                signature = signature * 31 + (tileAsset != null ? tileAsset.GetHashCode() : 0);
                signature = signature * 31 + (socket != null ? socket.GetHashCode() : 0);
                signature = signature * 31 + selectedSocket;
            }
            if (signature == focusSignature) return;
            focusSignature = signature;
            DropTextFocus();
        }

        // ───────── 적용 전 변경 ─────────

        /// <summary>적용하지 않은 설정 변경(던전, 구역, 소켓)이 있는지.</summary>
        public bool HasPendingSettings => pendingObjects.Count > 0;

        /// <summary>적용하지 않은 변경이 있는 곳의 수: 설정 파일마다 하나, 조각의 편집본 하나.</summary>
        public int PendingCount => pendingObjects.Count + (HasUnsavedSocketEdits ? 1 : 0);

        void RefreshUnsavedFlag()
        {
            bool any = HasUnsavedSocketEdits || HasPendingSettings || descriptionDirty;
            // 창을 닫을 때 Unity 가 적용할지 묻게 한다. 사람이 없는 실행에서는 묻는 창이 뜨면 멈추므로 켜지 않는다
            hasUnsavedChanges = any && !Unattended;
            if (any) saveChangesMessage = PendingSummary() + "\n적용할까요?";
        }

        string PendingSummary()
        {
            var names = new List<string>();
            foreach (UnityEngine.Object o in pendingObjects)
            {
                if (o == null) continue;
                names.Add(o is DungeonDefinition d ? "던전 " + d.Label : o is ZoneDefinition z ? "구역 " + z.Label : o is SocketType t ? "소켓 " + t.Label : o.name);
            }
            if (HasUnsavedSocketEdits && draftOwner != null) names.Add("조각 " + draftOwner.name);
            return names.Count == 0 ? "적용하지 않은 변경이 없습니다." : "적용하지 않은 변경: " + string.Join(", ", names);
        }

        /// <summary>입력이 들어오면 그리기 전에, 지금 보이는 설정 파일의 모습을 적어 둔다. 그린 뒤에 달라졌으면 이 창에서 고친 것이다.</summary>
        void WatchSettings()
        {
            EventType type = Event.current.type;
            if (type == EventType.Layout || type == EventType.Repaint || type == EventType.MouseMove) return;
            BeginSettingsEdit();
        }

        /// <summary>설정을 고치기 직전에 부른다 (창은 입력마다 스스로 부른다. 화면 확인용 코드도 쓴다).</summary>
        public void BeginSettingsEdit()
        {
            watchedClean.Clear(); // 지금 보이는 것만 본다. 앞서 보던 파일의 낡은 모습이 남으면 밖에서 바뀐 것까지 적용 전 변경으로 센다
            Watch(dungeon);
            Watch(zone);
            Watch(socket);
            if (tileAsset != null) Watch(tileAsset.zone);
            pendingSeen.Clear();
            foreach (UnityEngine.Object o in pendingObjects)
                if (o != null) pendingSeen[o] = EditorJsonUtility.ToJson(o);
        }

        void Watch(UnityEngine.Object o)
        {
            if (o == null || pendingObjects.Contains(o)) return;
            watchedClean[o] = EditorJsonUtility.ToJson(o);
        }

        /// <summary>적용 전 변경이 있는 파일의, 이번 입력 전 모습. 입력 뒤에 달라졌는데 저장할 것이 없으면 툴이 파일에 적은 것이다.</summary>
        readonly Dictionary<UnityEngine.Object, string> pendingSeen = new Dictionary<UnityEngine.Object, string>();

        /// <summary>설정을 고친 직후에 부른다 (<see cref="BeginSettingsEdit"/> 와 짝). 바뀐 것을 "적용 전 변경"으로 적어 둔다.</summary>
        public void EndSettingsEdit() => CollectPending();

        /// <summary>조각 그림에서 보는 층 (0 이 바닥). 화면 확인용 코드가 읽는다.</summary>
        public int DiagramLevel => diagramLevel;

        /// <summary>
        /// 표에서 고른 조각의 값을 고친다. 고친 것은 편집본에 들어가고 "적용"해야 프리팹에 적힌다 (오른쪽 칸의 값 칸과 같은 길).
        /// </summary>
        public bool SetShownTileValues(string undoName, System.Action<DungeonTile> apply)
        {
            if (tileAsset == null) return false;
            DungeonTile target = ForEdit(Shown(tileAsset, false));
            bool done = TileFactory.SetValues(target, undoName, apply);
            AfterEdit(target, done ? "" : "값을 바꾸지 못했습니다.", false, done);
            return done;
        }

        /// <summary>이번 입력으로 설정이 바뀌었으면 "적용 전 변경"으로 적어 둔다. 고친 값은 메모리에만 있고 파일에는 "적용"할 때 적는다.</summary>
        void CollectPending()
        {
            bool changed = false;
            foreach (KeyValuePair<UnityEngine.Object, string> pair in new List<KeyValuePair<UnityEngine.Object, string>>(watchedClean))
            {
                UnityEngine.Object o = pair.Key;
                if (o == null || pendingObjects.Contains(o)) continue;
                if (EditorJsonUtility.ToJson(o) == pair.Value) continue;
                // 바뀌었는데 저장할 것이 남지 않았으면 툴이 이미 파일에 적은 것이다 (조각 추가, 구역 만들기 등). 적용 전 변경이 아니다
                if (!EditorUtility.IsDirty(o)) { watchedClean.Remove(o); continue; }
                pendingObjects.Add(o);
                pendingClean.Add(pair.Value);
                watchedClean.Remove(o);
                changed = true;
            }
            for (int i = pendingObjects.Count - 1; i >= 0; i--)
            {
                UnityEngine.Object o = pendingObjects[i];
                // 적용 전 변경이 있던 파일을 툴이 통째로 저장했으면(조각 추가 등) 그 변경도 함께 적혔다. 더는 적용 전이 아니다
                bool savedByTool = o != null && !EditorUtility.IsDirty(o)
                    && pendingSeen.TryGetValue(o, out string seen) && EditorJsonUtility.ToJson(o) != seen;
                // 고친 값을 손으로 되돌려 놓았으면 변경이 없는 것이다
                if (o == null || savedByTool || (i < pendingClean.Count && EditorJsonUtility.ToJson(o) == pendingClean[i]))
                {
                    pendingObjects.RemoveAt(i);
                    if (i < pendingClean.Count) pendingClean.RemoveAt(i);
                    changed = true;
                    continue;
                }
                // 프로젝트 저장(Ctrl+S)이나 다른 저장에 딸려 파일에 적히지 않게 한다. 적는 것은 "적용"뿐이다
                EditorUtility.ClearDirty(o);
            }
            if (changed)
            {
                RefreshUnsavedFlag();
                Repaint();
            }
        }

        /// <summary>적용하지 않은 변경을 모두 적용한다: 조각의 편집본을 프리팹에 적고, 설정 파일을 저장한다. 다 적용했으면 true.</summary>
        public bool ApplyAll()
        {
            DropTextFocus();
            CommitDescription();
            if (HasUnsavedSocketEdits && !SaveSocketEdits()) return false;
            return ApplyPendingSettings();
        }

        /// <summary>적용하지 않은 변경을 모두 버리고 적용하기 전으로 되돌린다.</summary>
        public void CancelAll()
        {
            DropTextFocus();
            descriptionDirty = false;
            if (draftRoot != null) DiscardSocketEdits();
            CancelPendingSettings();
        }

        /// <summary>적용하지 않은 설정 변경(던전, 구역, 소켓)을 파일에 적는다. 크기나 색이 바뀐 소켓은 소켓 프리팹도 다시 만든다.</summary>
        public bool ApplyPendingSettings()
        {
            if (pendingObjects.Count == 0) return true;
            var rebuild = new List<SocketType>();
            int tilesTouched = 0;
            foreach (UnityEngine.Object o in pendingObjects)
            {
                if (o is SocketType t && !TileValidator.SocketAssetsUpToDate(t))
                {
                    rebuild.Add(t);
                    tilesTouched += DungeonGenProject.TilesUsing(t).Count;
                }
            }
            if (tilesTouched > 0 && !Unattended && !EditorUtility.DisplayDialog("변경을 적용할까요?",
                $"크기나 색을 바꾼 소켓을 쓰는 조각 {tilesTouched}개가 함께 바뀝니다.\n" +
                "벽과 바닥에 뚫린 구멍은 바뀌지 않습니다. 적용한 뒤 조각마다 \"벽 다시 만들기\"로 맞추세요.", "적용", "취소"))
                return false;
            foreach (UnityEngine.Object o in pendingObjects)
            {
                if (o == null) continue;
                EditorUtility.SetDirty(o);
                AssetDatabase.SaveAssetIfDirty(o);
            }
            int applied = pendingObjects.Count;
            pendingObjects.Clear();
            pendingClean.Clear();
            foreach (SocketType t in rebuild) DungeonGenProject.RebuildSocketAssets(t);
            if (rebuild.Count > 0) AssetDatabase.SaveAssets();
            socketMessage = "";
            Reload();
            RefreshUnsavedFlag();
            applyMessage = $"변경 {applied}곳을 적용했습니다.";
            if (rebuild.Count > 0)
            {
                var list = new List<TileIssue>();
                foreach (SocketType t in rebuild)
                {
                    list.AddRange(TileValidator.ValidateSocket(t));
                    foreach (KeyValuePair<DungeonTile, int> use in DungeonGenProject.TilesUsing(t))
                    {
                        if (use.Key == null) continue;
                        foreach (TileIssue issue in TileValidator.Validate(use.Key))
                            list.Add(new TileIssue(issue.level, use.Key.name + " · " + issue.message, issue.context));
                    }
                }
                ShowIssues(list, "소켓 변경 적용 후");
            }
            Repaint();
            return true;
        }

        /// <summary>적용하지 않은 설정 변경을 버리고, 고치기 전에 적어 둔 모습으로 되돌린다.</summary>
        public void CancelPendingSettings()
        {
            if (pendingObjects.Count == 0) return;
            for (int i = 0; i < pendingObjects.Count && i < pendingClean.Count; i++)
            {
                UnityEngine.Object o = pendingObjects[i];
                if (o == null) continue;
                EditorJsonUtility.FromJsonOverwrite(pendingClean[i], o);
                EditorUtility.ClearDirty(o);
            }
            int cancelled = pendingObjects.Count;
            pendingObjects.Clear();
            pendingClean.Clear();
            dungeonSO = null;
            zoneSO = null;
            socketSO = null;
            socketMessage = "";
            Reload();
            RefreshUnsavedFlag();
            applyMessage = $"변경 {cancelled}곳을 취소했습니다.";
            Repaint();
        }

        string applyMessage = "";

        /// <summary>
        /// 창 맨 윗줄의 "적용"과 취소 (PM 2026-12-14). 어느 탭에서 고쳤든 여기서 한 번에 적용하거나 취소한다.
        /// 값을 적는 동안에는 파일도 미리보기도 바뀌지 않아서, 글자마다 다시 계산하느라 느려지지 않는다.
        /// </summary>
        void DrawApplyBar()
        {
            int count = PendingCount;
            using (new EditorGUI.DisabledScope(count == 0))
            {
                Color before = GUI.contentColor;
                if (count > 0) GUI.contentColor = UnsavedColor;
                var apply = new GUIContent(" 적용", iconApply, "고친 것을 파일에 저장합니다 (던전·구역·소켓 설정, 조각의 값과 소켓).\n적용하기 전에는 미리보기와 다른 사람이 받는 파일이 바뀌지 않습니다.");
                if (GUILayout.Button(apply, EditorStyles.toolbarButton, GUILayout.Width(58f)))
                {
                    ApplyAll();
                    GUIUtility.ExitGUI();
                }
                GUI.contentColor = before;
                if (GUILayout.Button(IconLabel(iconCancel, "취소", "취소: 적용하지 않은 변경을 모두 버리고 마지막으로 적용한 모습으로 되돌립니다."), EditorStyles.toolbarButton, GUILayout.Width(28f)))
                {
                    CancelAll();
                    GUIUtility.ExitGUI();
                }
            }
            if (count > 0)
            {
                Color before = GUI.contentColor;
                GUI.contentColor = UnsavedColor;
                GUILayout.Label(new GUIContent($"● 적용 전 {count}곳", PendingSummary()), EditorStyles.miniLabel);
                GUI.contentColor = before;
                applyMessage = "";
            }
            else if (!string.IsNullOrEmpty(applyMessage))
                GUILayout.Label(applyMessage, EditorStyles.miniLabel);
        }

        void DrawTopBar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(new GUIContent("던전", "지금 고치는 던전입니다. 옆의 목록에서 다른 던전을 고릅니다."), GUILayout.Width(30f));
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
                    if (GUILayout.Button(new GUIContent("전체 검사", "이 던전의 모든 구역과 조각, 소켓이 규칙에 맞는지 검사합니다. 결과는 \"구역과 조각\" 탭 오른쪽 아래의 \"검사 결과\"에 나옵니다."), EditorStyles.toolbarButton, GUILayout.Width(70f)))
                    {
                        Reload();
                        ShowIssues(TileValidator.ValidateAll(dungeon), "전체");
                    }
                }
                GUILayout.Space(8f);
                DrawApplyBar();
                GUILayout.FlexibleSpace();
                showNewDungeon = GUILayout.Toggle(showNewDungeon, new GUIContent("새 던전", "새 던전을 만드는 칸을 펴거나 접습니다."), EditorStyles.toolbarButton, GUILayout.Width(60f));
                using (new EditorGUI.DisabledScope(dungeon == null || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button(new GUIContent("던전 삭제", "선택한 던전의 폴더를 휴지통으로 보냅니다. 구역과 조각도 함께 삭제됩니다."),
                        EditorStyles.toolbarButton, GUILayout.Width(70f)))
                    {
                        DeleteDungeon(dungeon);
                        GUIUtility.ExitGUI();
                    }
                }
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
                showNewZone = EditorGUILayout.Foldout(showNewZone, new GUIContent("새 구역", "새 구역을 만드는 칸을 펴거나 접습니다."), true);
                if (showNewZone) DrawNewZoneForm();
                EditorGUILayout.EndScrollView();
            }

            using (new EditorGUILayout.VerticalScope())
            {
                centerScroll = EditorGUILayout.BeginScrollView(centerScroll);
                if (zone == null)
                    EditorGUILayout.HelpBox("구역이 없습니다. 왼쪽 \"새 구역\"에서 만드세요.", MessageType.Info);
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
            newZoneName = EditorGUILayout.TextField(new GUIContent("이름", "툴에 보이는 구역 이름입니다. 한글로 적어도 됩니다."), newZoneName);
            newZoneCode = EditorGUILayout.TextField(new GUIContent("영문 이름", "폴더와 파일 이름에 쓰는 이름입니다. 영문, 숫자만 씁니다 (예: Warehouse)."), newZoneCode);
            newZoneType = (ZoneType)EditorGUILayout.Popup(new GUIContent("유형", "기본 구역: 던전의 뼈대가 되는 구역.\n테마 구역: 기본 구역에 붙는 구역.\n특수 구역: 조각 하나짜리 구역."), (int)newZoneType, DungeonGenLabels.ZoneTypeNames);
            newZoneColor = EditorGUILayout.ColorField(new GUIContent("색", "목록, 조각 그림, 미리보기 지도에서 이 구역을 나타내는 색입니다."), newZoneColor);
            string code = DungeonGenProject.CodeName(newZoneCode, "");
            EditorGUILayout.LabelField(code.Length > 0
                ? "폴더: Zones/" + code + "/"
                : "영문 이름이 폴더와 파일 이름이 됩니다. 예: Mart", wrapMini);
            using (new EditorGUI.DisabledScope(code.Length == 0))
            {
                if (GUILayout.Button(new GUIContent("구역 만들기", "위에 적은 이름으로 구역의 폴더와 설정 파일을 만듭니다.")))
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
                if (GUILayout.Button(IconLabel(iconFolder, "폴더 보기", "폴더 보기: 이 구역의 폴더를 Project 창에서 찾아 줍니다."), EditorStyles.miniButton, GUILayout.Width(30f)))
                    EditorGUIUtility.PingObject(zone);
                if (GUILayout.Button(IconLabel(iconTrash, "구역 삭제", "구역 삭제: 이 구역과 폴더 안의 조각을 휴지통으로 보냅니다. 누르면 한 번 더 묻습니다."), EditorStyles.miniButton, GUILayout.Width(30f)))
                {
                    if (EditorUtility.DisplayDialog("구역을 삭제할까요?",
                        $"\"{zone.Label}\" 구역과 폴더 안의 조각 {zone.tiles.Count}개를 휴지통으로 보냅니다.", "삭제", "취소"))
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

            var zoneType = (ZoneType)type.enumValueIndex;
            if (Group("zone.basic", "기본", $"{DungeonGenLabels.ZoneTypeName(zoneType)} · 영문 이름 {zone.codeName}", false))
            {
                EditorGUILayout.PropertyField(zoneSO.FindProperty("displayName"), new GUIContent("이름"));
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.TextField(new GUIContent("영문 이름", "폴더와 파일 이름에 쓰입니다. 만든 뒤에는 바꿀 수 없습니다."), zone.codeName);
                type.enumValueIndex = EditorGUILayout.Popup(new GUIContent("유형", "기본 구역: 던전의 뼈대가 되는 구역.\n테마 구역: 기본 구역에 붙는 구역.\n특수 구역: 조각 하나짜리 구역."), type.enumValueIndex, DungeonGenLabels.ZoneTypeNames);
                EditorGUILayout.PropertyField(zoneSO.FindProperty("color"), new GUIContent("색"));
                EditorGUILayout.Space(2f);
            }

            // 생성기가 읽는 설정
            zoneType = (ZoneType)type.enumValueIndex;
            string placeSummary = zoneType == ZoneType.Base ? "던전 설정 탭에서 정함"
                : zoneType == ZoneType.Theme ? $"출입구 {zone.minEntrances}~{zone.maxEntrances}곳"
                : zone.edgeOnly ? "가장자리 전용" : "주 경로 옆";
            if (zone.levelPlacement != ZoneLevelPlacement.Any) placeSummary += " · " + DungeonGenLabels.ZoneLevelName(zone.levelPlacement);
            if (!zone.allowOverlap) placeSummary += " · 겹침 없음";
            if (zoneType == ZoneType.Theme && !zone.allowLevelChange) placeSummary += " · 한 층";
            if (zoneType != ZoneType.Base && (zone.minDistanceFromStart > 0 || zone.maxDistanceFromStart > 0))
                placeSummary += " · 시작에서 " + RangeText(zone.minDistanceFromStart, zone.maxDistanceFromStart, "번째", "");
            if (zoneType != ZoneType.Base && zone.attachOrder > 0) placeSummary += $" · 순서 {zone.attachOrder}";
            bool placeChanged = zone.levelPlacement != ZoneLevelPlacement.Any || !zone.allowOverlap || (zoneType == ZoneType.Theme && !zone.allowLevelChange)
                || (zoneType != ZoneType.Base && (zone.minDistanceFromStart > 0 || zone.maxDistanceFromStart > 0 || zone.attachOrder > 0));
            if (Group("zone.place", "배치", placeSummary, placeChanged, true))
            {
                if (zoneType == ZoneType.Base)
                    GUILayout.Label("주 경로, 가지, 고리는 \"던전 설정\" 탭에서 정합니다. 다른 구역은 기본 구역의 \"구역 입구\" 조각에 붙습니다.", wrapMini);
                else if (zoneType == ZoneType.Theme)
                    MinMaxInt("출입구 수", zoneSO.FindProperty("minEntrances"), zoneSO.FindProperty("maxEntrances"), 1);
                else
                    EditorGUILayout.PropertyField(zoneSO.FindProperty("edgeOnly"),
                        new GUIContent("가장자리 전용", "켜면 맵 바깥 가장자리에만 놓이고 주 경로의 목표가 됩니다. 끄면 주 경로 옆에 붙습니다. 가장자리는 층마다 따로 봅니다."));
                DrawZoneLevelFields(zoneType);
                EditorGUILayout.Space(2f);
            }

            if (zoneType != ZoneType.Base)
            {
                ZonePool pool = PoolOf(zone);
                string appearSummary = pool == null ? "항상 나옴" : $"등장 풀 \"{PoolName(pool)}\" · 확률 {zone.appearChance:0.##}";
                if (Group("zone.appear", "등장", appearSummary, pool != null || !Mathf.Approximately(zone.appearChance, 1f)))
                {
                    SerializedProperty appear = zoneSO.FindProperty("appearChance");
                    Bold(!Mathf.Approximately(zone.appearChance, 1f));
                    var appearRow = new FieldRow(new GUIContent("등장 확률", "등장 풀 안에서 이 구역이 뽑히는 무게입니다. 1이 기본이고 2면 두 배로 자주 뽑힙니다. 0이면 뽑히지 않습니다."));
                    appear.floatValue = Mathf.Max(0f, EditorGUI.FloatField(appearRow.Take(50f), appear.floatValue));
                    Bold(false);
                    GUI.Label(appearRow.Rest, "기본 1", EditorStyles.miniLabel);
                    GUILayout.Label(pool == null
                        ? "등장 풀에 넣지 않은 구역이라 항상 나옵니다. 풀은 \"던전 설정\" 탭의 \"등장 풀\"에서 만듭니다."
                        : $"등장 풀 \"{PoolName(pool)}\"의 구역 {pool.zones.Count}곳 가운데 {pool.min}~{pool.max}곳이 던전마다 뽑힙니다.", wrapMini);
                    EditorGUILayout.Space(2f);
                }
            }
            bool changedType = zoneSO.ApplyModifiedProperties() && type.enumValueIndex != typeBefore;

            if (zoneType != ZoneType.Base)
            {
                int related = zone.relatedZones.Count, apart = zone.apartZones != null ? zone.apartZones.Count : 0;
                string relatedSummary = related > 0 ? $"가까이 {related}곳 · 최대 간격 {zone.maxTilesBetweenRelated}조각" : "가까이 둘 구역 없음";
                if (apart > 0) relatedSummary += $" · 떨어뜨림 {apart}곳 · 최소 간격 {zone.minTilesApart}조각";
                if (Group("zone.related", "다른 구역과의 관계", relatedSummary, related > 0 || apart > 0))
                {
                    DrawRelatedZones();
                    EditorGUILayout.Space(4f);
                    DrawApartZones();
                    EditorGUILayout.Space(2f);
                }
            }

            if (zoneType == ZoneType.Theme)
            {
                zoneSO.Update();
                string insideSummary = $"조각 {zone.tileCountMin}~{zone.tileCountMax}개 · 가지 {zone.branchCountMin}~{zone.branchCountMax}개 · 고리 {zone.loopChance:0.##}";
                if (Group("zone.inside", "안쪽", insideSummary, false))
                {
                    MinMaxInt("조각 수", zoneSO.FindProperty("tileCountMin"), zoneSO.FindProperty("tileCountMax"), 1);
                    MinMaxInt("가지 수", zoneSO.FindProperty("branchCountMin"), zoneSO.FindProperty("branchCountMax"), 0);
                    MinMaxInt("가지 깊이", zoneSO.FindProperty("branchDepthMin"), zoneSO.FindProperty("branchDepthMax"), 1);
                    EditorGUILayout.PropertyField(zoneSO.FindProperty("straightness"), new GUIContent("곧게 뻗는 정도"));
                    EditorGUILayout.PropertyField(zoneSO.FindProperty("loopChance"), new GUIContent("고리 확률", "구역 안에서 마주 보는 두 소켓을 이을 확률입니다."));
                    EditorGUILayout.Space(2f);
                }
                zoneSO.ApplyModifiedProperties();
            }
            EditorGUILayout.Space(4f);
            if (changedType) Reload();
        }

        /// <summary>"최소 ~ 최대" 한 줄. 최소는 floor 아래로, 최대는 최소 아래로 내려가지 않는다.</summary>
        static void MinMaxInt(string label, SerializedProperty min, SerializedProperty max, int floor, string tip = "최소 ~ 최대. 다 적고 Enter 를 누르거나 칸을 벗어나면 받아들입니다.")
        {
            var row = new FieldRow(new GUIContent(label, tip));
            // 다 적은 뒤(Enter, 칸을 벗어남)에 받아들인다. 적는 도중에 최소·최대에 맞춰 고치면 두 자리 수를 적을 수 없다
            min.intValue = Mathf.Max(floor, EditorGUI.DelayedIntField(row.Take(50f), min.intValue));
            GUI.Label(row.Take(10f), "~", EditorStyles.label);
            max.intValue = Mathf.Max(min.intValue, EditorGUI.DelayedIntField(row.Take(50f), max.intValue));
        }

        /// <summary>구역의 층과 자리: 층 배치, 다른 구역과의 겹침, 구역 안의 층 변화, 시작에서의 거리, 붙이는 순서.</summary>
        void DrawZoneLevelFields(ZoneType zoneType)
        {
            SerializedProperty placement = zoneSO.FindProperty("levelPlacement");
            var placementLabel = new GUIContent("층 배치", "구역이 놓이는 층입니다. 기준은 구역이 붙는 자리의 기본 구역 층입니다.");
            Bold(placement.enumValueIndex != 0);
            if (zoneType == ZoneType.Base)
                placement.enumValueIndex = EditorGUILayout.Popup(placementLabel, Mathf.Clamp(placement.enumValueIndex, 0, 2), ToContents(DungeonGenLabels.BaseZoneLevelNames));
            else
                placement.enumValueIndex = EditorGUILayout.Popup(placementLabel, placement.enumValueIndex, ToContents(DungeonGenLabels.ZoneLevelNames));
            Bold(false);
            var chosen = (ZoneLevelPlacement)placement.enumValueIndex;
            if (chosen == ZoneLevelPlacement.AboveBase || chosen == ZoneLevelPlacement.BelowBase)
                GUILayout.Label("층을 바꾸는 구역 입구가 있어야 합니다: 출입 소켓과 안쪽 소켓이 다른 층에 있는 \"구역 입구\" 조각. 이 구역이나 기본 구역에 두세요.", wrapMini);
            else if (chosen == ZoneLevelPlacement.Top)
                GUILayout.Label("이 구역의 조각 위에는 다른 구역이 놓이지 않습니다.", wrapMini);
            else if (chosen == ZoneLevelPlacement.Bottom)
                GUILayout.Label("이 구역의 조각 아래에는 다른 구역이 놓이지 않습니다.", wrapMini);

            SerializedProperty overlap = zoneSO.FindProperty("allowOverlap");
            Bold(!overlap.boolValue);
            overlap.boolValue = EditorGUILayout.Toggle(
                new GUIContent("다른 구역과 겹침", "켜면 다른 구역이 이 구역의 위나 아래 층에 놓일 수 있습니다. 끄면 이 구역이 차지한 칸에는 어느 층에도 다른 구역이 놓이지 않습니다."), overlap.boolValue);
            Bold(false);
            if (zoneType == ZoneType.Theme)
            {
                SerializedProperty change = zoneSO.FindProperty("allowLevelChange");
                Bold(!change.boolValue);
                change.boolValue = EditorGUILayout.Toggle(
                    new GUIContent("구역 안의 층 변화", "켜면 구역 안에서 \"층 이동\" 조각으로 층이 바뀔 수 있습니다. 끄면 구역 입구를 뺀 조각이 모두 같은 층에 놓입니다."), change.boolValue);
                Bold(false);
            }
            if (zoneType == ZoneType.Base) return;

            Bold(zone.minDistanceFromStart > 0 || zone.maxDistanceFromStart > 0);
            MinMaxLimit(new GUIContent("시작에서의 거리", "시작 조각에서 이 구역의 첫 조각까지 거치는 조각 수의 최소와 최대입니다. 0은 제한 없음입니다."),
                zoneSO.FindProperty("minDistanceFromStart"), zoneSO.FindProperty("maxDistanceFromStart"), "번째 · 0 = 제한 없음");
            SerializedProperty order = zoneSO.FindProperty("attachOrder");
            Bold(order.intValue > 0);
            var orderRow = new FieldRow(new GUIContent("붙이는 순서", "0이면 자동입니다: 조각 수의 최소가 큰 구역부터 붙입니다. 1 이상이면 작은 수부터 먼저 붙입니다. 먼저 붙는 구역이 자리를 먼저 차지합니다."));
            order.intValue = Mathf.Max(0, EditorGUI.IntField(orderRow.Take(50f), order.intValue));
            GUI.Label(orderRow.Rest, order.intValue == 0 ? "자동 (큰 구역부터)" : "번째", EditorStyles.miniLabel);
            Bold(false);
        }

        static GUIContent[] ToContents(string[] names)
        {
            var contents = new GUIContent[names.Length];
            for (int i = 0; i < names.Length; i++) contents[i] = new GUIContent(names[i]);
            return contents;
        }

        /// <summary>구역이 들어 있는 등장 풀. 없으면 null (항상 나오는 구역).</summary>
        ZonePool PoolOf(ZoneDefinition z)
        {
            if (dungeon == null || dungeon.pools == null || z == null) return null;
            foreach (ZonePool pool in dungeon.pools)
                if (pool != null && pool.zones != null && pool.zones.Contains(z)) return pool;
            return null;
        }

        string PoolName(ZonePool pool) => string.IsNullOrEmpty(pool.name) ? $"풀 {dungeon.pools.IndexOf(pool) + 1}" : pool.name;

        /// <summary>떨어뜨릴 구역의 목록과 최소 간격.</summary>
        void DrawApartZones()
        {
            if (zone.apartZones == null) zone.apartZones = new List<ZoneDefinition>();
            GUILayout.Label(new GUIContent("떨어뜨릴 구역", "이 구역과 멀리 놓일 구역입니다. 두 구역 사이에 아래 수만큼의 조각이 있어야 합니다."), EditorStyles.miniBoldLabel);
            int remove = -1;
            for (int i = 0; i < zone.apartZones.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    ZoneDefinition other = zone.apartZones[i];
                    GUILayout.Label(other != null ? other.Label : "(삭제된 구역)", GUILayout.MinWidth(150f));
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(IconLabel(iconMinus, "빼기", "빼기: 이 줄을 목록에서 뺍니다. 파일은 지우지 않습니다."), EditorStyles.miniButton, GUILayout.Width(50f))) remove = i;
                }
            }
            var candidates = zones.FindAll(z => z != zone && z.zoneType != ZoneType.Base && !zone.apartZones.Contains(z) && !zone.relatedZones.Contains(z));
            if (candidates.Count > 0)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var names = new string[candidates.Count];
                    for (int i = 0; i < names.Length; i++) names[i] = candidates[i].Label;
                    addApart = EditorGUILayout.Popup(Mathf.Clamp(addApart, 0, names.Length - 1), names, GUILayout.Width(200f));
                    if (GUILayout.Button(IconLabel(iconPlus, "추가", "추가: 옆에서 고른 것을 목록에 넣습니다."), EditorStyles.miniButton, GUILayout.Width(50f)))
                    {
                        Undo.RecordObject(zone, "떨어뜨릴 구역 추가");
                        zone.apartZones.Add(candidates[addApart]);
                        EditorUtility.SetDirty(zone);
                    }
                    GUILayout.FlexibleSpace();
                }
            }
            if (remove >= 0)
            {
                Undo.RecordObject(zone, "떨어뜨릴 구역 빼기");
                zone.apartZones.RemoveAt(remove);
                EditorUtility.SetDirty(zone);
            }
            if (zone.apartZones.Count > 0)
            {
                int limit = Mathf.Max(0, EditorGUILayout.IntField(new GUIContent("최소 간격 (조각 수)", "떨어뜨릴 구역과의 사이에 있어야 하는 조각 수입니다."), zone.minTilesApart));
                if (limit != zone.minTilesApart)
                {
                    Undo.RecordObject(zone, "사이 조각 수 최소");
                    zone.minTilesApart = limit;
                    EditorUtility.SetDirty(zone);
                }
            }
        }

        void DrawRelatedZones()
        {
            GUILayout.Label(new GUIContent("가까이 둘 구역", "가까이 놓일 구역입니다. 같은 주 경로에 연달아 붙습니다. 등장 풀에서 뽑히지 않은 구역은 건너뜁니다."), EditorStyles.miniBoldLabel);
            int remove = -1;
            for (int i = 0; i < zone.relatedZones.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    ZoneDefinition other = zone.relatedZones[i];
                    GUILayout.Label(other != null ? other.Label : "(삭제된 구역)", GUILayout.MinWidth(150f));
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(IconLabel(iconMinus, "빼기", "빼기: 이 줄을 목록에서 뺍니다. 파일은 지우지 않습니다."), EditorStyles.miniButton, GUILayout.Width(50f))) remove = i;
                }
            }
            var candidates = zones.FindAll(z => z != zone && z.zoneType != ZoneType.Base && !zone.relatedZones.Contains(z) && (zone.apartZones == null || !zone.apartZones.Contains(z)));
            if (candidates.Count > 0)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var names = new string[candidates.Count];
                    for (int i = 0; i < names.Length; i++) names[i] = candidates[i].Label;
                    addRelated = EditorGUILayout.Popup(Mathf.Clamp(addRelated, 0, names.Length - 1), names, GUILayout.Width(200f));
                    if (GUILayout.Button(IconLabel(iconPlus, "추가", "추가: 옆에서 고른 것을 목록에 넣습니다."), EditorStyles.miniButton, GUILayout.Width(50f)))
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
                int limit = Mathf.Max(0, EditorGUILayout.IntField(new GUIContent("최대 간격 (조각 수)", "연관 구역 사이에 올 수 있는 조각 수입니다."), zone.maxTilesBetweenRelated));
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
            bool searching = !string.IsNullOrEmpty(tileSearch);
            int found = 0;
            if (searching)
                foreach (ZoneTileEntry listed in zone.tiles)
                    if (listed != null && listed.tile != null && MatchesSearch(listed.tile, tileSearch)) found++;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(searching ? $"조각 {found} / {zone.tiles.Count}개" : $"조각 {zone.tiles.Count}개", paneTitle);
                // 이름, 표시 이름, 종류, 이름표에서 찾는다
                GUI.SetNextControlName(SearchFieldName);
                tileSearch = GUILayout.TextField(tileSearch ?? "", EditorStyles.toolbarSearchField, GUILayout.Width(150f));
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent("조각 생성…", "바닥과 둘레 벽, 소켓이 있는 새 조각 프리팹을 만드는 창을 엽니다."), GUILayout.Width(90f))) TileCreateWindow.Open(this, dungeon, zone);
                if (GUILayout.Button(new GUIContent("기존 프리팹 등록…", "이미 만든 프리팹을 이 구역의 조각으로 올리는 창을 엽니다."), GUILayout.Width(130f))) TileRegisterWindow.Open(this, dungeon, zone);
                if (GUILayout.Button(new GUIContent("구역 검사", "이 구역의 설정과 모든 조각을 검사합니다. 결과는 오른쪽 아래의 \"검사 결과\"에 나옵니다."), GUILayout.Width(80f))) ValidateZoneAndTiles();
            }

            int oldCount = TileFactory.CountOldFormat(zone);
            if (oldCount > 0)
            {
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    GUILayout.Label(iconWarning, GUILayout.Width(18f), GUILayout.Height(18f));
                    GUILayout.Label($"옛 형식의 조각이 {oldCount}개 있습니다. 갱신하면 층 수, 확률, 개수 같은 속성을 고칠 수 있습니다.", wrapMini);
                    if (GUILayout.Button(new GUIContent("조각 형식 갱신", UpgradeTip), GUILayout.Width(110f)))
                    {
                        UpgradeZoneTiles();
                        GUIUtility.ExitGUI();
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("", GUILayout.Width(20f));
                GUILayout.Label(new GUIContent("이름", "조각의 표시 이름(없으면 파일 이름)입니다. 누르면 오른쪽에 그림과 값이 나오고, 더블클릭하면 프리팹이 열립니다.\n앞의 아이콘은 검사 결과입니다."), GUILayout.MinWidth(150f));
                GUILayout.Label(new GUIContent("종류", "생성기가 이 조각을 어디에 쓰는지입니다 (방, 복도, 시작, 구역 입구, 중개 방 등)."), GUILayout.Width(64f));
                GUILayout.Label(new GUIContent("크기", "겉 크기입니다: 가로 x 세로 칸 수."), GUILayout.Width(40f));
                GUILayout.Label(new GUIContent("소켓", "조각에 놓인 소켓의 수입니다."), GUILayout.Width(34f));
                GUILayout.Label(new GUIContent("층", "조각이 차지하는 층 수입니다."), GUILayout.Width(28f));
                GUILayout.Label(new GUIContent("확률", "뽑힐 가능성의 무게입니다. 1이 기본입니다. 주 경로·가지 배수는 조각을 고르면 오른쪽 \"등장\"에 있습니다."), GUILayout.Width(40f));
                GUILayout.Label(new GUIContent("개수", "던전 하나에 놓이는 개수의 최소~최대입니다. –는 제한 없음입니다."), GUILayout.Width(52f));
                GUILayout.Label("", GUILayout.Width(144f));
            }

            int remove = -1;
            for (int i = 0; i < zone.tiles.Count; i++)
            {
                ZoneTileEntry e = zone.tiles[i];
                if (searching && e != null && e.tile != null && !MatchesSearch(e.tile, tileSearch)) continue;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (e == null || e.tile == null)
                    {
                        GUILayout.Label(iconError, GUILayout.Width(20f), GUILayout.Height(18f));
                        GUILayout.Label("(삭제된 조각)", GUILayout.MinWidth(150f));
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button(IconLabel(iconMinus, "빼기", "빼기: 이 줄을 목록에서 뺍니다. 파일은 지우지 않습니다."), EditorStyles.miniButton, GUILayout.Width(50f))) remove = i;
                        continue;
                    }
                    DungeonTile tile = e.tile;
                    if (!tileStatus.TryGetValue(tile, out int status)) status = -1;
                    GUILayout.Label(IconFor(status), GUILayout.Width(20f), GUILayout.Height(18f));

                    Rect nameRect = GUILayoutUtility.GetRect(GUIContent.none, rowButton, GUILayout.MinWidth(150f), GUILayout.Height(18f));
                    if (tile == tileAsset) EditorGUI.DrawRect(nameRect, SelectedColor);
                    string shown = string.IsNullOrEmpty(tile.displayName) ? tile.name : tile.displayName + "  (" + tile.name + ")";
                    // 설명이 있으면 이름 뒤에 첫 줄을 흐리게 붙이고, 마우스를 올리면 전부 보여 준다
                    string note = FirstLine(tile.description);
                    var nameContent = new GUIContent(shown, string.IsNullOrEmpty(tile.description) ? "" : tile.description);
                    if (note.Length > 0)
                    {
                        // 칸을 넘으면 설명의 끝을 말줄임표로 줄인다 (그냥 두면 글자 중간에서 끊긴다). 다 줄여도 안 들어가면 이름만 둔다
                        string Composed(string text) => shown + "  <color=#9a9a9a>· " + text + "</color>";
                        nameContent.text = Composed(note);
                        if (Event.current.type == EventType.Repaint && rowButton.CalcSize(nameContent).x > nameRect.width)
                        {
                            string cut = note;
                            do
                            {
                                cut = cut.Substring(0, cut.Length - 1);
                                nameContent.text = cut.Length > 0 ? Composed(cut.TrimEnd() + "…") : shown;
                            }
                            while (cut.Length > 0 && rowButton.CalcSize(nameContent).x > nameRect.width);
                        }
                    }
                    // 이름을 더블클릭하면 "열기"와 같다. 첫 클릭은 아래 버튼이 받아 조각을 고른다
                    Event click = Event.current;
                    if (i == 0 && click.type == EventType.Repaint)
                        FirstTileNamePointInWindow = GUIUtility.GUIToScreenPoint(nameRect.center) - position.position;
                    if (click.type == EventType.MouseDown && click.button == 0 && click.clickCount == 2 && nameRect.Contains(click.mousePosition))
                    {
                        tileAsset = tile;
                        tableChosen = true;
                        click.Use();
                        AssetDatabase.OpenAsset(tile.gameObject);
                        GUIUtility.ExitGUI();
                    }
                    if (GUI.Button(nameRect, nameContent, rowButton))
                    {
                        // 씬에서 고른 조각이 있어도 방금 표에서 누른 조각을 보여 준다 (한 번 눌러서는 오른쪽이 바뀌지 않던 것, PM 2026-12-14)
                        tileAsset = tile;
                        tableChosen = true;
                        ShowIssues(TileValidator.Validate(tile), tile.name);
                        EditorGUIUtility.PingObject(tile.gameObject);
                        Repaint();
                    }
                    GUILayout.Label(DungeonGenLabels.Kind(tile.kind), GUILayout.Width(64f));
                    GUILayout.Label(tile.footprint.x + "x" + tile.footprint.y, GUILayout.Width(40f));
                    GUILayout.Label(tile.Sockets.Length.ToString(), GUILayout.Width(34f));
                    GUILayout.Label(TileFactory.LevelsOf(tile).ToString(), GUILayout.Width(28f));
                    GUILayout.Label(tile.chance.ToString("0.##"), GUILayout.Width(40f));
                    GUILayout.Label(CountText(MinCountOf(tile), MaxCountOf(tile)), GUILayout.Width(52f));

                    if (GUILayout.Button(IconLabel(iconOpen, "열기", "열기: 프리팹 편집 화면에서 엽니다. 이름을 더블클릭해도 열립니다."), EditorStyles.miniButton, GUILayout.Width(44f)))
                    {
                        AssetDatabase.OpenAsset(tile.gameObject);
                        GUIUtility.ExitGUI();
                    }
                    if (GUILayout.Button(IconLabel(iconMinus, "빼기", "빼기: 구역의 목록에서만 뺍니다. 프리팹 파일은 남습니다."), EditorStyles.miniButton, GUILayout.Width(44f)))
                        remove = i;
                    if (GUILayout.Button(IconLabel(iconTrash, "삭제", "삭제: 프리팹 파일을 휴지통으로 보내고 목록에서 뺍니다. 누르면 한 번 더 묻습니다."), EditorStyles.miniButton, GUILayout.Width(44f)))
                    {
                        DeleteTile(tile);
                        GUIUtility.ExitGUI();
                    }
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
            if (searching && found == 0 && zone.tiles.Count > 0)
                GUILayout.Label($"\"{tileSearch}\"에 맞는 조각이 없습니다. 이름, 표시 이름, 종류, 이름표에서 찾습니다.", wrapMini);
            if (zone.tiles.Count == 0)
                EditorGUILayout.HelpBox("조각이 없습니다. \"조각 생성…\"으로 새로 만들거나 \"기존 프리팹 등록…\"으로 만들어 둔 프리팹을 올리세요.", MessageType.Info);
        }

        /// <summary>확인을 받은 뒤 조각의 프리팹 파일을 휴지통으로 보내고 구역의 목록에서 뺀다.</summary>
        void DeleteTile(DungeonTile tile)
        {
            string name = tile.name, path = AssetDatabase.GetAssetPath(tile);
            if (!EditorUtility.DisplayDialog("조각을 삭제할까요?",
                $"{name}\n{path}\n\n프리팹 파일을 휴지통으로 보내고 구역의 조각 목록에서 뺍니다.\n" +
                "되돌리려면 휴지통에서 파일을 복원한 뒤 \"기존 프리팹 등록…\"으로 다시 올리세요.", "삭제", "취소"))
                return;
            if (tile == tileAsset) tileAsset = null;
            bool deleted = DungeonGenProject.DeleteTile(tile);
            issuesRan = false;
            paneMessage = "";
            Reload();
            if (!deleted)
                EditorUtility.DisplayDialog("조각을 삭제하지 못했습니다", $"{path}\n\nConsole 창에서 원인을 확인하세요.", "확인");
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

        /// <summary>소켓의 구역 그룹. 공통 소켓이면 null.</summary>
        ZoneDefinition GroupOf(SocketType t)
        {
            return t != null && socketGroups.TryGetValue(t, out ZoneDefinition g) ? g : null;
        }

        /// <summary>
        /// 소켓 탭의 목록에 보일 소켓: 공통 소켓과 고른 구역 그룹의 소켓. "다른 구역도 보기"를 켜면 이 던전의 모든 구역 그룹까지.
        /// 다른 던전의 구역 그룹은 보이지 않는다.
        /// </summary>
        List<SocketType> VisibleSockets()
        {
            return sockets.FindAll(t =>
            {
                ZoneDefinition g = GroupOf(t);
                return g == null || g == zone || (showAllSocketGroups && zones.Contains(g));
            });
        }

        /// <summary>고른 구역이 바뀌어 목록에서 보이지 않게 된 소켓을 선택에서 내리고, 지금 보이는 소켓을 돌려준다.</summary>
        List<SocketType> VisibleSocketsWithSelection()
        {
            List<SocketType> visible = VisibleSockets();
            if (socket != null && !visible.Contains(socket))
            {
                socket = visible.Count > 0 ? visible[0] : null;
                socketUsage = socket != null ? DungeonGenProject.TilesUsing(socket) : new List<KeyValuePair<DungeonTile, int>>();
                socketMessage = "";
            }
            return visible;
        }

        /// <summary>소켓 탭의 목록에 지금 보이는 소켓의 이름 (화면 확인에서 창이 실제로 거른 결과를 읽을 때 쓴다).</summary>
        public List<string> VisibleSocketNames()
        {
            Reload();
            return VisibleSocketsWithSelection().ConvertAll(t => t.Label);
        }

        /// <summary>소켓 탭에서 선택된 소켓의 이름. 없으면 빈 문자열.</summary>
        public string SelectedSocketName => socket != null ? socket.Label : "";

        /// <summary>그 조각의 소켓을 고칠 때 창이 고르게 하는 소켓의 이름 (화면 확인용).</summary>
        public List<string> UsableSocketNames(DungeonTile tile)
        {
            Reload();
            return UsableSockets(tile).ConvertAll(t => t.Label);
        }

        void DrawSocketsTab()
        {
            List<SocketType> visible = VisibleSocketsWithSelection();

            using (new EditorGUILayout.VerticalScope(GUILayout.Width(210f)))
            {
                leftScroll = EditorGUILayout.BeginScrollView(leftScroll);
                // 이름 칸의 너비를 줄인다. 기본값(150)이면 칸 하나의 최소 너비가 목록보다 넓어져,
                // 세로 스크롤 막대가 생길 때 가로 스크롤 막대도 함께 생긴다
                float listLabelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 70f;
                if (zones.Count > 0)
                {
                    var zoneNames = new string[zones.Count];
                    for (int i = 0; i < zones.Count; i++) zoneNames[i] = zones[i].Label;
                    EditorGUIUtility.labelWidth = 40f;
                    int at = Mathf.Max(0, zones.IndexOf(zone));
                    int picked = EditorGUILayout.Popup(new GUIContent("구역", "이 구역에서 쓰는 소켓만 보여 줍니다: 공통 소켓과 이 구역 그룹의 소켓."), at, zoneNames);
                    if (picked != at || zone != zones[picked])
                    {
                        zone = zones[picked];
                        tileAsset = null;
                        newSocketGroup = -1;
                        issuesRan = false;
                        RefreshTileStatus();
                        Repaint();
                        GUIUtility.ExitGUI();
                    }
                    showAllSocketGroups = EditorGUILayout.ToggleLeft(new GUIContent("다른 구역도 보기", "이 던전의 모든 구역 그룹을 함께 보여 줍니다."), showAllSocketGroups);
                    EditorGUIUtility.labelWidth = 70f;
                    EditorGUILayout.Space(2f);
                }

                DrawSocketGroup("공통", null, visible);
                if (zone != null) DrawSocketGroup(zone.Label, zone, visible);
                if (showAllSocketGroups)
                    foreach (ZoneDefinition z in zones)
                        if (z != zone) DrawSocketGroup(z.Label, z, visible);

                EditorGUILayout.Space();
                showNewSocket = EditorGUILayout.Foldout(showNewSocket, new GUIContent("새 소켓", "새 소켓을 만드는 칸을 펴거나 접습니다."), true);
                if (showNewSocket) DrawNewSocketForm();
                EditorGUIUtility.labelWidth = listLabelWidth;
                EditorGUILayout.EndScrollView();
            }

            using (new EditorGUILayout.VerticalScope())
            {
                centerScroll = EditorGUILayout.BeginScrollView(centerScroll);
                if (socket == null)
                    EditorGUILayout.HelpBox("소켓이 없습니다. 왼쪽 \"새 소켓\"에서 만드세요.", MessageType.Info);
                else
                    DrawSocketSettings();
                EditorGUILayout.EndScrollView();
            }
        }

        /// <summary>소켓 목록의 그룹 하나: 제목 줄과 그 그룹의 소켓들. group 이 null 이면 공통이다.</summary>
        void DrawSocketGroup(string title, ZoneDefinition group, List<SocketType> visible)
        {
            GUILayout.Label(title, EditorStyles.miniBoldLabel);
            int shown = 0;
            foreach (SocketType t in visible)
            {
                if (GroupOf(t) != group) continue;
                shown++;
                if (DrawListItem(t.Label, t.color, t == socket, DungeonGenLabels.Role(t)))
                {
                    socket = t;
                    socketUsage = DungeonGenProject.TilesUsing(socket);
                    socketMessage = "";
                    GUI.FocusControl(null);
                }
            }
            if (shown == 0) GUILayout.Label(group == null ? "공통 소켓이 없습니다." : "이 구역만 쓰는 소켓이 없습니다.", wrapMini);
            EditorGUILayout.Space(2f);
        }

        /// <summary>그룹을 고르는 목록: 0 이 공통, 그 뒤는 던전의 구역.</summary>
        string[] SocketGroupNames()
        {
            var names = new string[zones.Count + 1];
            names[0] = "공통";
            for (int i = 0; i < zones.Count; i++) names[i + 1] = zones[i].Label;
            return names;
        }

        /// <summary>
        /// 소켓의 역할을 고르는 줄: "연결"과 "출입구"를 따로 켜고 끈다. 둘 다 켜면 겸용 소켓이다.
        /// 둘 다 끌 수는 없어서, 하나 남은 것을 끄면 다른 쪽이 켜진다. 아래 줄에 고른 결과를 한 줄로 보여 준다.
        /// </summary>
        void DrawSocketRole(ref bool connect, ref bool entrance)
        {
            var row = new FieldRow(new GUIContent("역할",
                "연결: 같은 구역의 조각과 잇습니다. 출입구: 다른 구역을 붙입니다. 둘 다 켜면 겸용 소켓입니다. 연결 소켓이면서 출입구로도 쓰입니다 (한 번에 한 가지로만 쓰입니다)."));
            bool c = EditorGUI.ToggleLeft(row.Take(58f), "연결", connect);
            bool e = EditorGUI.ToggleLeft(row.Rest, new GUIContent("출입구", "다른 구역과 이어지는 소켓입니다. 연결과 함께 켜면 겸용입니다."), entrance);
            if (!c && !e)
            {
                if (connect && !entrance) e = true; else c = true;
            }
            connect = c;
            entrance = e;
            EditorGUILayout.LabelField(" ", DungeonGenLabels.RoleNote(connect, entrance), wrapMini);
        }

        void DrawNewSocketForm()
        {
            newSocketName = EditorGUILayout.TextField(new GUIContent("이름", "툴에 보이는 소켓 이름입니다. 한글로 적어도 됩니다."), newSocketName);
            newSocketCode = EditorGUILayout.TextField(new GUIContent("영문 이름", "파일 이름에 쓰는 이름입니다. 영문, 숫자만 씁니다 (예: WideDoor)."), newSocketCode);
            DrawSocketRole(ref newSocketConnect, ref newSocketEntrance);
            // 그룹: 처음에는 고른 구역. 출입구로 쓰이는 소켓(출입, 겸용)도 구역 그룹에 둘 수 있다 (그 구역의 중개 방과 입구 조각을 잇는다)
            if (newSocketGroup < 0 || newSocketGroup > zones.Count) newSocketGroup = zone != null ? zones.IndexOf(zone) + 1 : 0;
            bool entrance = newSocketEntrance;
            newSocketGroup = EditorGUILayout.Popup(new GUIContent("그룹",
                entrance ? "공통: 기본 구역의 \"구역 입구\" 조각과 함께 쓰는 출입 소켓입니다. 구역: 그 구역의 중개 방과 입구 조각을 잇는 출입 소켓입니다."
                         : "공통: 모든 구역에서 고릅니다. 구역: 그 구역의 조각에서만 고릅니다."), newSocketGroup, SocketGroupNames());
            ZoneDefinition group = newSocketGroup <= 0 ? null : zones[newSocketGroup - 1];
            newSocketVertical = EditorGUILayout.Popup(new GUIContent("붙는 면",
                "벽: 옆 조각과 만납니다. 바닥·천장: 칸의 가운데에서 바로 아래나 위의 조각과 만납니다. 만든 뒤에는 바꿀 수 없습니다."),
                newSocketVertical ? 1 : 0, FaceNames) == 1;
            if (newSocketVertical)
                newSocketWidth = Mathf.Max(0.1f, EditorGUILayout.FloatField(new GUIContent("구멍 한 변 (m)", "정사각형 구멍의 한 변입니다."), newSocketWidth));
            else
            {
                newSocketWidth = Mathf.Max(0.1f, EditorGUILayout.FloatField(new GUIContent("너비 (m)", "문(구멍)의 가로 길이입니다. 같은 소켓끼리만 만나므로 두 조각의 구멍이 꼭 맞습니다."), newSocketWidth));
                newSocketHeight = Mathf.Max(0.1f, EditorGUILayout.FloatField(new GUIContent("높이 (m)", "문(구멍)의 세로 길이입니다."), newSocketHeight));
            }
            newSocketColor = EditorGUILayout.ColorField(new GUIContent("색", "조각 그림과 씬에서 이 소켓을 나타내는 색입니다."), newSocketColor);
            string code = DungeonGenProject.CodeName(newSocketCode, "");
            EditorGUILayout.LabelField(code.Length > 0
                ? "파일: " + (group != null ? "Zones/" + group.codeName + "/" : "") + "Sockets/Socket_" + code + ".prefab"
                : "영문 이름이 파일 이름이 됩니다. 예: Shutter", wrapMini);
            using (new EditorGUI.DisabledScope(code.Length == 0))
            {
                if (GUILayout.Button(new GUIContent("소켓 만들기", "위에 적은 값으로 소켓과 소켓 프리팹을 만듭니다.")))
                {
                    SocketKind madeKind = newSocketConnect ? SocketKind.Connect : SocketKind.Entrance;
                    SocketType made = DungeonGenProject.CreateSocket(newSocketName, code, madeKind, newSocketWidth, newSocketHeight, newSocketColor, group, newSocketConnect && newSocketEntrance,
                        newSocketVertical ? SocketFace.FloorCeiling : SocketFace.Wall);
                    if (made != null)
                    {
                        socket = made;
                        // 만든 소켓이 목록에 보이도록 그 그룹의 구역을 고른다
                        if (group != null && group != zone && !showAllSocketGroups) { zone = group; tileAsset = null; }
                        newSocketName = newSocketCode = "";
                        socketMessage = "";
                    }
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
            SerializedProperty kind = socketSO.FindProperty("kind");
            ZoneDefinition group = GroupOf(socket);
            SerializedProperty also = socketSO.FindProperty("alsoEntrance");
            string basicSummary = DungeonGenLabels.Role(socket) + " 소켓"
                + (socket.IsVertical ? $" · 바닥·천장 · 한 변 {socket.width:0.##} m" : $" · {socket.width:0.##} x {socket.height:0.##} m")
                + $" · {(group != null ? group.Label : "공통")}";
            if (Group("sockettype.basic", "기본", basicSummary, false, true))
            {
                EditorGUILayout.PropertyField(socketSO.FindProperty("displayName"), new GUIContent("이름"));
                bool wasConnect = kind.enumValueIndex == (int)SocketKind.Connect;
                bool wasEntrance = !wasConnect || also.boolValue;
                bool isConnect = wasConnect, isEntrance = wasEntrance;
                DrawSocketRole(ref isConnect, ref isEntrance);
                if (isConnect != wasConnect || isEntrance != wasEntrance)
                {
                    kind.enumValueIndex = (int)(isConnect ? SocketKind.Connect : SocketKind.Entrance);
                    also.boolValue = isConnect && isEntrance;
                    socketMessage = "";
                }
                DrawSocketGroupField(group);
                EditorGUILayout.LabelField(new GUIContent("붙는 면", "소켓을 만들 때 정합니다. 바꾸려면 새 소켓을 만드세요."), new GUIContent(FaceNames[socket.IsVertical ? 1 : 0]));
                SerializedProperty width = socketSO.FindProperty("width"), height = socketSO.FindProperty("height");
                if (socket.IsVertical)
                {
                    width.floatValue = Mathf.Max(0.1f, EditorGUILayout.DelayedFloatField(new GUIContent("구멍 한 변 (m)", "정사각형 구멍의 한 변입니다."), width.floatValue));
                    height.floatValue = width.floatValue;
                }
                else
                {
                    width.floatValue = Mathf.Max(0.1f, EditorGUILayout.DelayedFloatField(new GUIContent("너비 (m)", "소켓(문이나 통로의 구멍)의 너비입니다."), width.floatValue));
                    height.floatValue = Mathf.Max(0.1f, EditorGUILayout.DelayedFloatField(new GUIContent("높이 (m)", "소켓(문이나 통로의 구멍)의 높이입니다. 층 높이보다 낮아야 합니다."), height.floatValue));
                }
                EditorGUILayout.PropertyField(socketSO.FindProperty("color"), new GUIContent("색"));
                EditorGUILayout.Space(2f);
            }

            string prefabSummary = $"연결됐을 때 {(socket.connectedPrefab != null ? socket.connectedPrefab.name : "없음")} · 막혔을 때 {(socket.blockerPrefab != null ? socket.blockerPrefab.name : "없음")}";
            if (Group("sockettype.prefabs", "프리팹", prefabSummary, false, true))
            {
                EditorGUILayout.PropertyField(socketSO.FindProperty("connectedPrefab"), new GUIContent("연결됐을 때 프리팹", "문틀처럼 이어진 자리에 놓을 프리팹입니다. 두 조각 중 한쪽 것만 켜집니다. 비워 두면 아무것도 놓지 않습니다."));
                EditorGUILayout.PropertyField(socketSO.FindProperty("blockerPrefab"), new GUIContent("막혔을 때 프리팹", "어디와도 이어지지 않은 소켓을 막을 프리팹입니다. 조각의 소켓마다 다른 것으로 바꿀 수 있습니다."));
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.PropertyField(socketSO.FindProperty("socketPrefab"), new GUIContent("소켓 프리팹 (자동)", "조각에 놓는 반투명 상자입니다. 툴이 만들고 관리합니다."));
                EditorGUILayout.Space(2f);
            }

            bool appearChanged = !Mathf.Approximately(socket.defaultChance, 1f) || socket.minLinks != 0 || socket.maxLinks != 0;
            string appearSummary = $"확률 {socket.defaultChance:0.##} · 이어지는 수 {RangeText(socket.minLinks, socket.maxLinks, "곳", "제한 없음")}";
            if (Group("sockettype.appear", "등장", appearSummary, appearChanged, true))
            {
                SerializedProperty chance = socketSO.FindProperty("defaultChance");
                Bold(!Mathf.Approximately(socket.defaultChance, 1f));
                chance.floatValue = Mathf.Max(0f, EditorGUILayout.DelayedFloatField(
                    new GUIContent("확률", "이 소켓에서 가지나 고리가 뻗을 가능성의 무게입니다. 1이 기본이고 0이면 뻗지 않습니다. 조각 안의 소켓마다 다른 값으로 바꿀 수 있습니다."), chance.floatValue));
                Bold(socket.minLinks != 0 || socket.maxLinks != 0);
                MinMaxLimit(new GUIContent("던전에서 이어지는 수", "던전 하나에서 이 소켓으로 이어지는 곳의 최소와 최대 수입니다. 0은 제한 없음입니다."),
                    socketSO.FindProperty("minLinks"), socketSO.FindProperty("maxLinks"), "곳 · 0 = 제한 없음");
                Bold(false);
                EditorGUILayout.Space(2f);
            }
            socketSO.ApplyModifiedProperties();

            bool upToDate = TileValidator.SocketAssetsUpToDate(socket);
            bool socketPending = pendingObjects.Contains(socket);
            if (!upToDate)
                EditorGUILayout.HelpBox(socketPending
                    ? "크기나 색을 바꿨습니다. 창 위의 \"적용\"을 누르면 이 소켓을 쓰는 조각에 반영됩니다."
                    : "소켓 프리팹이 지금 크기·색과 다릅니다. \"조각에 반영\"을 눌러 맞추세요.", MessageType.Warning);

            EditorGUILayout.Space();
            GUILayout.Label($"사용 중인 조각 {socketUsage.Count}개", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                // 적용 전 변경은 창 위의 "적용"이 함께 처리한다. 이 버튼은 밖에서 값이 바뀌어 프리팹이 어긋났을 때만 나온다
                if (!upToDate && !socketPending
                    && GUILayout.Button(new GUIContent("조각에 반영", "소켓 프리팹을 지금 크기와 색으로 다시 만듭니다. 이 소켓을 쓰는 조각이 함께 바뀝니다."), GUILayout.Width(120f)))
                    ApplySocket();
                if (GUILayout.Button(new GUIContent("프리팹 보기", "이 소켓의 프리팹을 Project 창에서 찾아 줍니다."), GUILayout.Width(120f)) && socket.socketPrefab != null)
                    EditorGUIUtility.PingObject(socket.socketPrefab);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(socketUsage.Count > 0))
                {
                    if (GUILayout.Button(IconLabel(iconTrash, "삭제", "삭제: 이 소켓과 소켓 프리팹을 휴지통으로 보냅니다. 사용 중인 소켓은 삭제할 수 없습니다."), GUILayout.Width(60f)))
                    {
                        if (EditorUtility.DisplayDialog("소켓을 삭제할까요?", $"\"{socket.Label}\" 소켓과 소켓 프리팹을 휴지통으로 보냅니다.", "삭제", "취소"))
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
            GUILayout.Label("크기 미리보기", EditorStyles.boldLabel);
            DrawSocketFront();
        }

        /// <summary>선택한 소켓의 그룹을 보여 주고 바꾼다. 바꾸면 소켓의 파일이 그 그룹의 폴더로 옮겨진다.</summary>
        void DrawSocketGroupField(ZoneDefinition group)
        {
            bool entrance = socket.IsEntrance;
            int at = group == null ? 0 : zones.IndexOf(group) + 1;
            if (at < 0 || (group != null && at == 0))
            {
                // 다른 던전의 구역 그룹 (보통은 목록에 보이지 않는다)
                EditorGUILayout.LabelField("그룹", group != null ? group.Label : "공통");
                return;
            }
            {
                int picked = EditorGUILayout.Popup(new GUIContent("그룹",
                    entrance ? "공통: 기본 구역의 \"구역 입구\" 조각과 함께 쓰는 출입 소켓입니다. 구역: 그 구역의 중개 방과 입구 조각을 잇는 출입 소켓입니다. 바꾸면 소켓 파일이 그 그룹의 폴더로 옮겨집니다."
                             : "공통: 모든 구역에서 고릅니다. 구역: 그 구역의 조각에서만 고릅니다. 바꾸면 소켓 파일이 그 그룹의 폴더로 옮겨집니다."), at, SocketGroupNames());
                if (picked != at)
                {
                    ZoneDefinition target = picked == 0 ? null : zones[picked - 1];
                    socketSO.ApplyModifiedProperties();
                    if (!DungeonGenProject.CanMoveSocket(socket, target, out string reason))
                        socketMessage = "그룹을 바꾸지 않았습니다. " + reason;
                    else if (DungeonGenProject.MoveSocket(socket, target))
                    {
                        socketMessage = "그룹을 바꿨습니다: " + (target != null ? target.Label : "공통") + ".";
                        if (target != null && target != zone && !showAllSocketGroups) { zone = target; tileAsset = null; }
                        Reload();
                    }
                    else
                        socketMessage = "그룹을 바꾸지 못했습니다. Console 창에서 원인을 확인하세요.";
                    GUIUtility.ExitGUI();
                }
            }
            if (!string.IsNullOrEmpty(socketMessage)) EditorGUILayout.LabelField(" ", socketMessage, wrapMini);
        }

        void ApplySocket()
        {
            if (socketUsage.Count > 0 && !EditorUtility.DisplayDialog("변경을 적용할까요?",
                $"\"{socket.Label}\" 소켓을 쓰는 조각 {socketUsage.Count}개가 함께 바뀝니다.\n" +
                "벽과 바닥에 뚫린 구멍은 바뀌지 않습니다. 적용한 뒤 조각마다 \"벽 다시 만들기\"로 맞추세요.", "적용", "취소"))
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
            ShowIssues(list, socket.Label + " 적용 후");
        }

        void DrawSocketFront()
        {
            DungeonGenSettings s = DungeonGenProject.Settings;
            if (socket.IsVertical)
            {
                // 바닥·천장 소켓은 위에서 본 모습: 칸 하나와 그 가운데의 구멍
                Rect top = GUILayoutUtility.GetRect(320f, 170f, GUILayout.ExpandWidth(false));
                float scale = (top.height - 20f) / s.cellSize;
                var cellRect = new Rect(top.x + 10f, top.y + 10f, s.cellSize * scale, s.cellSize * scale);
                EditorGUI.DrawRect(cellRect, new Color(0.3f, 0.31f, 0.33f, 1f));
                Color hole = socket.color; hole.a = 1f;
                float side = Mathf.Min(socket.width, s.cellSize) * scale;
                EditorGUI.DrawRect(new Rect(cellRect.center.x - side * 0.5f, cellRect.center.y - side * 0.5f, side, side), hole);
                // 사람 (위에서 본 어깨 너비)
                EditorGUI.DrawRect(new Rect(cellRect.center.x + side * 0.5f + 0.4f * scale, cellRect.center.y - 0.15f * scale, 0.5f * scale, 0.3f * scale), new Color(0.9f, 0.9f, 0.9f, 1f));
                GUILayout.Label($"위에서 본 모습 · 회색: 칸 하나 ({s.cellSize:0.#} m) · 색: 구멍 (한 변 {socket.width:0.##} m) · 흰 막대: 사람 (어깨 0.5 m)", wrapMini);
                return;
            }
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
            GUILayout.Label($"회색: 칸 한 변의 벽 ({wallW:0.#} m) · 색: 소켓 ({socket.width:0.##} x {socket.height:0.##} m) · 흰 막대: 사람 (1.8 m)", wrapMini);
        }

        // ───────── 던전 설정 탭 ─────────

        void DrawDungeonTab()
        {
            // 창이 넓으면 오른쪽에 던전 미리보기를 붙인다. 값을 바꾸면 바로 다시 그려진다
            bool withPreview = position.width >= 900f;
            if (withPreview) EditorGUILayout.BeginHorizontal();
            DrawDungeonSettings(withPreview ? 420f : 560f);
            if (withPreview)
            {
                DrawPreviewBeside();
                EditorGUILayout.EndHorizontal();
            }
        }

        void DrawDungeonSettings(float width)
        {
            centerScroll = EditorGUILayout.BeginScrollView(centerScroll, GUILayout.Width(width + 16f));
            using (new EditorGUILayout.VerticalScope(GUILayout.MaxWidth(width)))
            {
                GUILayout.Label(dungeon.Label + " · 생성 설정", paneTitle);
                EditorGUILayout.HelpBox(
                    "던전 전체의 뼈대를 정합니다. 값을 고친 뒤 창 위의 \"적용\"을 누르면 저장되고 미리보기가 바뀝니다.\n" +
                    "구역별 설정과 조각의 확률, 개수는 \"구역과 조각\" 탭에 있습니다.", MessageType.Info);

                if (dungeonSO == null || dungeonSO.targetObject != dungeon) dungeonSO = new SerializedObject(dungeon);
                dungeonSO.Update();

                if (Group("dungeon.main", "주 경로", $"{dungeon.mainPathCount}개 · 길이 {dungeon.mainPathLengthMin}~{dungeon.mainPathLengthMax}조각", false, true))
                {
                    EditorGUILayout.IntSlider(dungeonSO.FindProperty("mainPathCount"), 1, 4,
                        new GUIContent("주 경로 수", "시작 조각에서 서로 다른 방향으로 뻗습니다. 2개면 서로 반대 방향입니다."));
                    MinMaxInt("주 경로 길이 (조각 수)", dungeonSO.FindProperty("mainPathLengthMin"), dungeonSO.FindProperty("mainPathLengthMax"), 1);
                    EditorGUILayout.Space(2f);
                }

                bool oneLevel = dungeon.levelMin == dungeon.levelMax;
                string levelSummary = oneLevel ? "한 층" : $"층 {dungeon.levelMin}~{dungeon.levelMax}";
                if (!oneLevel)
                {
                    var ways = new List<string>();
                    if (dungeon.useBaseLevelChange) ways.Add("층 이동 조각");
                    if (dungeon.useLevelChangingEntrances) ways.Add("구역 입구");
                    if (dungeon.useVerticalSockets) ways.Add("바닥·천장 소켓");
                    levelSummary += ways.Count > 0 ? " · " + string.Join(", ", ways) : " · 층을 바꾸는 방법 없음";
                }
                if (Group("dungeon.levels", "층", levelSummary, !dungeon.useBaseLevelChange || !dungeon.useLevelChangingEntrances || !dungeon.useVerticalSockets, true))
                {
                    MinMaxInt("층 범위 (0 = 시작 층)", dungeonSO.FindProperty("levelMin"), dungeonSO.FindProperty("levelMax"), -8);
                    GUILayout.Label("조각의 바닥이 놓이는 층의 범위입니다. 최소와 최대가 같으면 한 층짜리 던전이 됩니다.", wrapMini);
                    using (new EditorGUI.DisabledScope(dungeonSO.FindProperty("levelMin").intValue == dungeonSO.FindProperty("levelMax").intValue))
                    {
                        SerializedProperty baseChange = dungeonSO.FindProperty("useBaseLevelChange");
                        Bold(!baseChange.boolValue);
                        baseChange.boolValue = EditorGUILayout.Toggle(
                            new GUIContent("기본 구역의 층 이동 조각", "기본 구역의 길이 \"층 이동\" 조각(계단 등)으로 층을 바꿉니다. 그 층에서 구역이 붙습니다."), baseChange.boolValue);
                        SerializedProperty entranceChange = dungeonSO.FindProperty("useLevelChangingEntrances");
                        Bold(!entranceChange.boolValue);
                        entranceChange.boolValue = EditorGUILayout.Toggle(
                            new GUIContent("층을 바꾸는 구역 입구", "출입 소켓과 안쪽 소켓이 다른 층에 있는 \"구역 입구\" 조각을 씁니다. 구역이 기본 구역의 위나 아래에 놓일 수 있습니다."), entranceChange.boolValue);
                        SerializedProperty verticalSockets = dungeonSO.FindProperty("useVerticalSockets");
                        Bold(!verticalSockets.boolValue);
                        verticalSockets.boolValue = EditorGUILayout.Toggle(
                            new GUIContent("바닥·천장 소켓", "바닥·천장 소켓으로 바로 위아래의 조각을 잇습니다. 중개 방에서 아래로 떨어지거나 위로 올라가는 구역 입구에 씁니다. 끄면 그 소켓은 모두 막힙니다."), verticalSockets.boolValue);
                        Bold(false);
                    }
                    GUILayout.Label("같은 구역의 조각은 위에서 보아 겹치지 않습니다 (중개 방은 예외). 다른 구역끼리는 층이 다르면 같은 칸에 놓일 수 있습니다.", wrapMini);
                    EditorGUILayout.Space(2f);
                }

                // 등장 풀은 목록을 직접 고친다. 그 전에 지금까지 바꾼 값을 적용하고, 끝난 뒤 다시 읽는다
                dungeonSO.ApplyModifiedProperties();
                int poolCount = dungeon.pools != null ? dungeon.pools.Count : 0;
                if (Group("dungeon.pools", "등장 풀", poolCount > 0 ? $"풀 {poolCount}개" : "없음 · 모든 구역이 항상 나옴", poolCount > 0, true))
                {
                    DrawPools();
                    EditorGUILayout.Space(2f);
                }
                dungeonSO.Update();

                string branchSummary = $"가지 {dungeon.branchCountMin}~{dungeon.branchCountMax}개 · 깊이 {dungeon.branchDepthMin}~{dungeon.branchDepthMax}";
                if (Group("dungeon.branches", "기본 구역 가지", branchSummary, false, true))
                {
                    MinMaxInt("가지 수", dungeonSO.FindProperty("branchCountMin"), dungeonSO.FindProperty("branchCountMax"), 0);
                    MinMaxInt("가지 깊이", dungeonSO.FindProperty("branchDepthMin"), dungeonSO.FindProperty("branchDepthMax"), 1);
                    EditorGUILayout.Space(2f);
                }

                string shapeSummary = $"곧게 {dungeon.straightness:0.##} · 고리 {dungeon.loopChance:0.##} · 이음 통로 {(dungeon.useBridges ? "씀" : "안 씀")}";
                if (Group("dungeon.shape", "길의 모양", shapeSummary, false, true))
                {
                    // PropertyField 로 그리면 필드의 [Header("길의 모양")] 이 함께 그려져 제목이 두 번 나온다. 그래서 슬라이더를 직접 그린다
                    EditorGUILayout.Slider(dungeonSO.FindProperty("straightness"), 0f, 1f, new GUIContent("곧게 뻗는 정도", "1에 가까울수록 주 경로가 곧게 뻗습니다."));
                    EditorGUILayout.PropertyField(dungeonSO.FindProperty("loopChance"), new GUIContent("고리 확률", "마주 보는 두 소켓을 이을 확률입니다. 높을수록 길이 여러 갈래가 됩니다."));
                    SerializedProperty bridges = dungeonSO.FindProperty("useBridges");
                    EditorGUILayout.PropertyField(bridges, new GUIContent("이음 통로", "한두 칸 차이로 이어지지 못한 두 소켓을 짧은 통로로 잇습니다. 네 변의 가운데에 같은 소켓이 있는 1x1 통로 조각이 필요합니다. 칸 변의 가운데에 있는 소켓끼리만 잇습니다."));
                    using (new EditorGUI.DisabledScope(!bridges.boolValue))
                    {
                        SerializedProperty cells = dungeonSO.FindProperty("maxBridgeCells");
                        cells.intValue = Mathf.Clamp(EditorGUILayout.DelayedIntField(new GUIContent("이음 통로 최대 길이 (칸)", "이음 통로 하나가 차지할 수 있는 칸 수입니다 (1~6)."), cells.intValue), 1, 6);
                        SerializedProperty entryChance = dungeonSO.FindProperty("entryLinkChance");
                        EditorGUILayout.Slider(entryChance, 0f, 1f, new GUIContent("\"들어오기만\" 소켓 이어 주기", "배치가 끝난 뒤, 아직 열리지 않은 \"들어오기만\" 소켓을 같은 층의 다른 열린 소켓까지 이음 통로로 이을 확률입니다 (소켓마다). 0이면 하지 않습니다."));
                        using (new EditorGUI.DisabledScope(entryChance.floatValue <= 0f))
                        {
                            SerializedProperty entryCells = dungeonSO.FindProperty("entryLinkCells");
                            entryCells.intValue = Mathf.Clamp(EditorGUILayout.DelayedIntField(new GUIContent("이어 주기 최대 길이 (칸)", "\"들어오기만\" 소켓을 이어 줄 때 깔 수 있는 이음 통로의 칸 수입니다 (1~8)."), entryCells.intValue), 1, 8);
                        }
                    }
                    EditorGUILayout.Space(2f);
                }

                if (Group("dungeon.limits", "한계", $"맵 크기 {dungeon.maxExtentCells}칸 · 재시도 {dungeon.maxAttempts}번", false, true))
                {
                    SerializedProperty extent = dungeonSO.FindProperty("maxExtentCells");
                    extent.intValue = Mathf.Clamp(EditorGUILayout.DelayedIntField(new GUIContent("맵 크기 (칸)", "시작 조각에서 이 칸 수보다 멀리 놓지 않습니다 (4~200). 다 적고 Enter 를 누르거나 칸을 벗어나면 받아들입니다."), extent.intValue), 4, 200);
                    SerializedProperty attempts = dungeonSO.FindProperty("maxAttempts");
                    attempts.intValue = Mathf.Clamp(EditorGUILayout.DelayedIntField(new GUIContent("재시도 횟수", "규칙을 모두 지킨 배치가 나올 때까지 다시 계산하는 횟수입니다."), attempts.intValue), 1, 200);
                    EditorGUILayout.Space(2f);
                }

                dungeonSO.ApplyModifiedProperties();
            }
            EditorGUILayout.EndScrollView();
        }

        /// <summary>등장 풀의 목록. 풀마다 이름, 등장 수, 구역 목록을 고친다.</summary>
        void DrawPools()
        {
            if (dungeon.pools == null) dungeon.pools = new List<ZonePool>();
            GUILayout.Label("구역 여럿을 묶고, 그 가운데 정한 수만큼만 던전에 나오게 합니다. 어느 구역이 뽑히는지는 구역의 \"등장 확률\"이 무게입니다. 풀에 넣지 않은 구역은 항상 나옵니다.", wrapMini);
            int removePool = -1;
            for (int p = 0; p < dungeon.pools.Count; p++)
            {
                ZonePool pool = dungeon.pools[p];
                if (pool == null) { removePool = p; continue; }
                if (pool.zones == null) pool.zones = new List<ZoneDefinition>();
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        string name = EditorGUILayout.DelayedTextField(new GUIContent("이름"), pool.name ?? "");
                        if (name != pool.name)
                        {
                            Undo.RecordObject(dungeon, "등장 풀 이름");
                            pool.name = name;
                            EditorUtility.SetDirty(dungeon);
                        }
                        if (GUILayout.Button(IconLabel(iconTrash, "풀 삭제", "풀 삭제: 이 등장 풀을 지웁니다. 구역과 조각은 지우지 않습니다."), EditorStyles.miniButton, GUILayout.Width(60f))) removePool = p;
                    }
                    int min = pool.min, max = pool.max;
                    if (MinMaxRow(new GUIContent("등장 수", "이 풀에서 던전에 나오는 구역 수의 최소와 최대입니다. 1 ~ 1이면 묶은 구역 가운데 하나가 반드시 나옵니다."),
                        ref min, ref max, $"곳 · 구역 {pool.zones.Count}곳 가운데"))
                    {
                        Undo.RecordObject(dungeon, "등장 수");
                        pool.min = min;
                        pool.max = Mathf.Max(min, max);
                        EditorUtility.SetDirty(dungeon);
                    }

                    int remove = -1;
                    for (int i = 0; i < pool.zones.Count; i++)
                    {
                        ZoneDefinition member = pool.zones[i];
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            Rect swatch = GUILayoutUtility.GetRect(12f, 12f, GUILayout.Width(12f));
                            swatch.y += 3f;
                            if (member != null) EditorGUI.DrawRect(swatch, new Color(member.color.r, member.color.g, member.color.b, 1f));
                            GUILayout.Label(member != null ? member.Label : "(삭제된 구역)", GUILayout.MinWidth(120f));
                            if (member != null) GUILayout.Label($"등장 확률 {member.appearChance:0.##}", EditorStyles.miniLabel, GUILayout.Width(90f));
                            GUILayout.FlexibleSpace();
                            if (GUILayout.Button(IconLabel(iconMinus, "빼기", "빼기: 이 줄을 목록에서 뺍니다. 파일은 지우지 않습니다."), EditorStyles.miniButton, GUILayout.Width(50f))) remove = i;
                        }
                    }
                    if (pool.zones.Count == 0) GUILayout.Label("구역이 없습니다. 아래에서 추가하세요.", wrapMini);

                    var candidates = zones.FindAll(z => z != null && z.zoneType != ZoneType.Base && PoolOf(z) == null);
                    if (candidates.Count > 0)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            var names = new string[candidates.Count];
                            for (int i = 0; i < names.Length; i++) names[i] = candidates[i].Label;
                            addPoolZone.TryGetValue(p, out int pick);
                            pick = EditorGUILayout.Popup(Mathf.Clamp(pick, 0, names.Length - 1), names, GUILayout.Width(200f));
                            addPoolZone[p] = pick;
                            if (GUILayout.Button(IconLabel(iconPlus, "추가", "추가: 옆에서 고른 것을 목록에 넣습니다."), EditorStyles.miniButton, GUILayout.Width(50f)))
                            {
                                Undo.RecordObject(dungeon, "등장 풀에 구역 추가");
                                pool.zones.Add(candidates[pick]);
                                EditorUtility.SetDirty(dungeon);
                            }
                            GUILayout.FlexibleSpace();
                        }
                    }
                    else if (pool.zones.Count > 0)
                        GUILayout.Label("더 넣을 구역이 없습니다. 구역 하나는 풀 하나에만 넣습니다.", wrapMini);
                    if (remove >= 0)
                    {
                        Undo.RecordObject(dungeon, "등장 풀에서 구역 빼기");
                        pool.zones.RemoveAt(remove);
                        EditorUtility.SetDirty(dungeon);
                    }
                }
            }
            if (removePool >= 0)
            {
                Undo.RecordObject(dungeon, "등장 풀 삭제");
                dungeon.pools.RemoveAt(removePool);
                addPoolZone.Clear();
                EditorUtility.SetDirty(dungeon);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("풀 추가", "등장 풀을 하나 더 만듭니다. 풀에 넣은 구역 가운데 몇 개만 던전에 나오게 할 수 있습니다."), GUILayout.Width(80f)))
                {
                    Undo.RecordObject(dungeon, "등장 풀 추가");
                    dungeon.pools.Add(new ZonePool { name = $"풀 {dungeon.pools.Count + 1}" });
                    EditorUtility.SetDirty(dungeon);
                }
                GUILayout.FlexibleSpace();
            }
        }

        // ───────── 씬에 가져오기 탭 ─────────

        void DrawImportTab()
        {
            centerScroll = EditorGUILayout.BeginScrollView(centerScroll);
            using (new EditorGUILayout.VerticalScope(GUILayout.MaxWidth(640f)))
            {
                GUILayout.Label(dungeon.Label + " · 씬에 가져오기", paneTitle);
                EditorGUILayout.HelpBox(
                    "선택한 씬에 이 던전을 만듭니다. 그 씬에서 Play를 누르면 시작 지점부터 걸어 볼 수 있습니다.\n" +
                    "만든 맵은 씬 파일에 저장되지 않아 Git에 올라가지 않습니다. 같은 시드는 어느 PC에서나 같은 맵이 됩니다.", MessageType.Info);

                using (new EditorGUILayout.HorizontalScope())
                {
                    importScene = (SceneAsset)EditorGUILayout.ObjectField(new GUIContent("씬", "던전을 놓을 씬입니다. 가져온 던전은 씬 파일에 저장되지 않습니다."), importScene, typeof(SceneAsset), false);
                    if (GUILayout.Button(new GUIContent("열린 씬 사용", "지금 열려 있는 씬을 고릅니다."), GUILayout.Width(90f)))
                    {
                        string path = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
                        if (string.IsNullOrEmpty(path)) { importMessage = "열린 씬이 저장되지 않았습니다. 씬을 먼저 저장하세요."; importFailed = true; }
                        else importScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    importSeed = EditorGUILayout.IntField(new GUIContent("시드", "같은 시드는 같은 맵이 됩니다. 맵을 공유하려면 이 숫자를 알려 주세요."), importSeed);
                    if (Event.current.type == EventType.Repaint)
                    {
                        Rect seedRect = GUILayoutUtility.GetLastRect();
                        DebugSeedAt = GUIUtility.GUIToScreenPoint(new Vector2(seedRect.xMax - 12f, seedRect.center.y)) - position.position;
                    }
                    if (GUILayout.Button(new GUIContent("새 시드", "시드를 무작위로 바꿉니다. 시드가 같으면 같은 던전이 나옵니다."), GUILayout.Width(90f)))
                    {
                        importSeed = new System.Random().Next(1, 1000000);
                        GUI.FocusControl(null);
                    }
                }
                importTint = EditorGUILayout.Toggle(new GUIContent("바닥을 구역 색으로", "툴이 만든 바닥판을 구역 색으로 칠해 구역을 구분합니다. 만든 맵에만 적용되고 재질은 바뀌지 않습니다."), importTint);

                EditorGUILayout.Space();
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(importScene == null || EditorApplication.isPlayingOrWillChangePlaymode || PendingCount > 0))
                    {
                        if (GUILayout.Button(new GUIContent("가져오기", "지금 시드로 던전을 만들어 씬에 놓습니다. 앞서 가져온 던전은 지우고 새로 놓습니다.\n적용하지 않은 변경이 있으면 먼저 적용하세요."), GUILayout.Width(140f), GUILayout.Height(28f)))
                        {
                            AssetDatabase.SaveAssets();
                            importFailed = !DungeonSceneImport.Import(importScene, dungeon, importSeed, importTint, out string error);
                            importMessage = importFailed ? error : "";
                            GUIUtility.ExitGUI();
                        }
                    }
                    using (new EditorGUI.DisabledScope(!DungeonSceneImport.HasImport || EditorApplication.isPlayingOrWillChangePlaymode))
                    {
                        if (GUILayout.Button(new GUIContent("지우기", "가져온 던전을 씬에서 지웁니다. 씬을 다시 열어도 만들어지지 않습니다."), GUILayout.Width(90f), GUILayout.Height(28f)))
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
                GUILayout.Label("가져온 씬에서 Play를 누르세요.\n" +
                    "WASD 이동 · 마우스 시점 · Shift 달리기 · Space 점프 · F 손전등 · Esc 마우스 풀기 (화면을 누르면 다시 잡힘)\n" +
                    "확인용 이동입니다. 게임의 플레이어와 규칙은 들어 있지 않습니다.", wrapMini);

                EditorGUILayout.Space();
                GUILayout.Label("예시 던전", EditorStyles.boldLabel);
                DungeonDefinition sample = DungeonGenSample.Find();
                GUILayout.Label(sample != null
                    ? "예시 던전이 이 PC에 있습니다. 위 던전 목록에서 고를 수 있습니다."
                    : "조각이 없는 던전은 가져올 수 없습니다. 예시 던전을 만들면 그레이박스 조각으로 바로 걸어 볼 수 있습니다.\n" +
                      DungeonGenProject.LocalRoot + "에 만들어지고 Git에는 올라가지 않습니다.", wrapMini);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (sample == null)
                    {
                        if (GUILayout.Button(new GUIContent("예시 던전 만들기 (내 PC 전용)", "툴을 살펴볼 수 있게 조각 몇 개가 든 예시 던전을 만듭니다. Git 에 올라가지 않는 폴더에 만듭니다."), GUILayout.Width(220f)))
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
                    else if (dungeon != sample && GUILayout.Button(new GUIContent("예시 던전 선택", "앞서 만든 예시 던전을 고릅니다."), GUILayout.Width(140f)))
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
            GUILayout.Label("가져온 던전", EditorStyles.boldLabel);
            if (!DungeonSceneImport.HasImport)
            {
                GUILayout.Label("없음", wrapMini);
                return;
            }
            DungeonDefinition imported = DungeonSceneImport.Dungeon;
            string scenePath = DungeonSceneImport.ScenePath;
            GUILayout.Label($"{(imported != null ? imported.Label : "(삭제된 던전)")} · 시드 {DungeonSceneImport.Seed} · {(string.IsNullOrEmpty(scenePath) ? "(삭제된 씬)" : scenePath)}", wrapMini);

            Layout.LayoutResult result = DungeonSceneImport.LastResult;
            DungeonLayoutSource source = DungeonSceneImport.LastSource;
            if (result == null || source == null || result.tiles.Count == 0) return;
            DrawLayoutSummary(result, source);
        }

        /// <summary>배치 하나의 요약: 조각 수(구역별), 고리, 이음 통로, 크기, 지키지 못한 규칙, 알림. 가져온 던전과 미리보기가 함께 쓴다.</summary>
        void DrawLayoutSummary(Layout.LayoutResult result, DungeonLayoutSource source)
        {
            var perZone = new System.Text.StringBuilder();
            for (int z = 0; z < source.zones.Count; z++)
            {
                int count = result.CountZone(z);
                if (count == 0) continue;
                if (perZone.Length > 0) perZone.Append(", ");
                perZone.Append(source.zones[z].Label).Append(' ').Append(count);
            }
            int width = result.maxCellX - result.minCellX + 1, depth = result.maxCellZ - result.minCellZ + 1;
            GUILayout.Label($"조각 {result.tiles.Count}개 ({perZone}) · 고리 {result.loopCount}곳 · 이음 통로 {result.bridgeCount}곳 · " +
                $"{width} x {depth}칸 ({width * source.CellSize:0} x {depth * source.CellSize:0} m)", wrapMini);
            if (result.maxLevel > result.minLevel || result.stackedCells > 0)
                GUILayout.Label($"층 {DungeonGenLabels.LevelRange(result.minLevel, result.maxLevel)} · 다른 구역과 위아래로 겹친 칸 {result.stackedCells}칸", wrapMini);

            if (result.problems.Count > 0)
            {
                EditorGUILayout.HelpBox("규칙을 모두 지킨 배치를 찾지 못해 가장 나은 배치를 보여 줍니다. 시드를 바꾸거나 조각과 설정을 고쳐 보세요.", MessageType.Warning);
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

        // ───────── 던전 삭제 ─────────

        /// <summary>확인을 받은 뒤 던전 폴더를 통째로 휴지통으로 보낸다. 지운 뒤에는 남은 던전 가운데 첫 번째를 고른다.</summary>
        void DeleteDungeon(DungeonDefinition target)
        {
            if (target == null) return;
            string label = target.Label, folder = DungeonGenProject.DungeonFolder(target);
            if (!DungeonGenProject.CanDeleteDungeon(target, out string reason))
            {
                EditorUtility.DisplayDialog("던전을 삭제할 수 없습니다", reason, "확인");
                return;
            }

            int zoneCount = DungeonGenProject.Zones(target).Count, tileCount = DungeonGenProject.TileCountIn(target);
            string message = $"\"{label}\" 던전\n{folder}\n\n" +
                $"폴더를 통째로 휴지통으로 보냅니다. 구역 {zoneCount}개와 조각 {tileCount}개가 함께 삭제됩니다.\n" +
                "되돌리려면 휴지통에서 폴더를 복원하세요.";
            if (DungeonSceneImport.HasImport && DungeonSceneImport.Dungeon == target)
                message += "\n\n씬에 가져온 이 던전의 맵도 지웁니다.";
            if (!DungeonGenProject.IsLocal(target))
                message += "\n\n삭제를 Git에 커밋하면 팀원의 프로젝트에서도 삭제됩니다.";
            if (!EditorUtility.DisplayDialog("던전을 삭제할까요?", message, "삭제", "취소")) return;

            // 지워질 조각에 적던 설명은 저장하지 않고 버린다
            descriptionDirty = false;
            descriptionOwner = null;
            bool deleted = DungeonGenProject.DeleteDungeon(target);
            if (deleted)
            {
                dungeon = null;
                zone = null;
                tileAsset = null;
                importMessage = "";
                importFailed = false;
            }
            issuesRan = false;
            paneMessage = "";
            Reload();
            Repaint();
            if (!deleted)
                EditorUtility.DisplayDialog("던전을 삭제하지 못했습니다", $"{folder}\n\nConsole 창에서 원인을 확인하세요.", "확인");
        }

        // ───────── 새 던전 ─────────

        void DrawNewDungeonForm()
        {
            newDungeonName = EditorGUILayout.TextField(new GUIContent("이름", "툴에 보이는 던전 이름입니다. 한글로 적어도 됩니다."), newDungeonName);
            newDungeonCode = EditorGUILayout.TextField(new GUIContent("영문 이름", "폴더와 파일 이름에 쓰는 이름입니다. 영문, 숫자만 씁니다 (예: Mall)."), newDungeonCode);
            string code = DungeonGenProject.CodeName(newDungeonCode, "");
            EditorGUILayout.LabelField(code.Length > 0
                ? "폴더: " + DungeonGenProject.DungeonsFolder + "/" + code + "/"
                : "영문 이름이 폴더 이름이 됩니다. 예: Mall", wrapMini);
            using (new EditorGUI.DisabledScope(code.Length == 0))
            {
                if (GUILayout.Button(new GUIContent("던전 만들기", "위에 적은 이름으로 던전의 폴더와 설정 파일을 만듭니다."), GUILayout.Width(120f)))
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

        // ───────── 오른쪽: 선택한 조각과 검사 결과 ─────────

        /// <summary>오른쪽 칸을 세로로 y 만큼 내린 자리에 둔다 (0 이 맨 위). 칸의 끝을 넘는 값은 끝으로 맞춰진다. 화면 확인에서 쓴다.</summary>
        public void ScrollRightPane(float y)
        {
            rightScroll = new Vector2(0f, Mathf.Max(0f, y));
            Repaint();
        }

        void DrawRightPane()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(330f)))
            {
                float labelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 110f;

                // 표에서 고른 조각은 "구역과 조각" 탭에서만 보여 준다. 열려 있는 조각은 어느 탭에서나 보여 준다
                DungeonTile current = CurrentTile(out bool live);
                if (current != descriptionOwner && descriptionDirty)
                {
                    // 적던 설명이 남은 채 다른 조각으로 넘어왔다. 먼저 그 조각에 넣고 다시 그린다
                    CommitDescription();
                    GUIUtility.ExitGUI();
                }
                if (current != socketOwner)
                {
                    socketOwner = current;
                    selectedSocket = -1;
                    dragSocket = -1;
                    diagramLevel = 0;
                    levelSyncedSocket = -1;
                    paneMessage = "";
                }

                // ── 위쪽은 고정: 이름, 그림, 탭. 아래 내용을 내려도 그림이 함께 보인다 (PM 2026-12-14)
                DungeonTile shown = null;
                bool unsaved = false;
                if (current == null)
                {
                    GUILayout.Label("선택한 조각", paneTitle);
                    GUILayout.Label("조각 표에서 조각을 누르거나, 씬이나 프리팹 편집 화면에서 조각을 선택하세요.", wrapMini);
                }
                else
                {
                    // 적용하지 않은 변경이 있으면 그 편집본을 보여 준다. 그림과 아래 칸은 편집본을 고친다
                    shown = Shown(current, live);
                    unsaved = shown != current && HasUnsavedSocketEdits;
                    DrawPaneHeader(current, live, unsaved);
                    DrawTileDiagram(shown, live);
                    int tabBefore = rightTab;
                    rightTab = GUILayout.Toolbar(Mathf.Clamp(rightTab, 0, 1), new[]
                    {
                        new GUIContent("조각", "조각의 값: 이름, 설명, 종류, 크기, 등장, 배치 조건, 이름표."),
                        new GUIContent($"소켓 {shown.Sockets.Length}개", "그림에서 누른 소켓의 정보와 값, 소켓 추가.\n그림에서 소켓을 누르면 이 탭이 열립니다."),
                    });
                    if (rightTab != tabBefore) DropTextFocus();
                }

                rightScroll = EditorGUILayout.BeginScrollView(rightScroll);
                if (current != null && rightTab == 0)
                {
                    Vector2 size = shown.SizeMeters;
                    DungeonGenSettings rules = shown.settings != null ? shown.settings : DungeonGenProject.Settings;
                    int levelCount = TileFactory.LevelsOf(shown, rules);
                    string height = rules != null ? $" · {levelCount}층 (높이 {levelCount * rules.levelHeight:0.#} m)" : "";
                    GUILayout.Label($"{DungeonGenLabels.Kind(shown.kind)} · {shown.footprint.x}x{shown.footprint.y}칸 ({size.x:0.#} x {size.y:0.#} m){height} · 소켓 {shown.Sockets.Length}개", wrapMini);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(new GUIContent("검사", "이 조각이 규칙에 맞는지 검사합니다. 결과는 아래 \"검사 결과\"에 나옵니다.\n적용하지 않은 변경이 있으면 그 모습으로 검사합니다.")))
                            ShowIssues(TileValidator.Validate(shown), current.name + (unsaved ? DraftSuffix : ""));
                        if (GUILayout.Button(new GUIContent("소켓 자리 맞추기", "어긋난 소켓을 가장 가까운 벽, 눈금, 층 높이에 맞춥니다.")))
                        {
                            DungeonTile target = ForEdit(shown);
                            int moved = TileFactory.SnapSockets(target);
                            AfterEdit(target, moved > 0 ? $"소켓 {moved}개를 맞췄습니다." : "맞출 소켓이 없습니다.", moved > 0, moved > 0);
                            GUIUtility.ExitGUI();
                        }
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool canRebuild = TileFactory.CanRebuildWalls(shown);
                        string tip = canRebuild
                            ? "툴이 만든 둘레 벽을 지금 소켓 자리에 맞춰 다시 만듭니다."
                            : shown.transform.Find(TileFactory.GeometryName + "/" + TileFactory.WallsName) == null
                                ? "툴이 만든 둘레 벽이 없는 조각입니다."
                                : "씬에 놓은 조각은 프리팹을 열어서 고치세요.";
                        using (new EditorGUI.DisabledScope(!canRebuild))
                        {
                            if (GUILayout.Button(new GUIContent("벽 다시 만들기", tip)))
                            {
                                RebuildWalls(shown);
                                GUIUtility.ExitGUI();
                            }
                        }
                        if (!live && GUILayout.Button(new GUIContent("프리팹 열기", "이 조각을 프리팹 편집 화면에서 엽니다. 지형과 장식은 거기서 만듭니다.\n조각 표에서 이름을 더블클릭해도 열립니다.")))
                        {
                            AssetDatabase.OpenAsset(current.gameObject);
                            GUIUtility.ExitGUI();
                        }
                    }
                    if (!string.IsNullOrEmpty(paneMessage)) GUILayout.Label(paneMessage, wrapMini);
                    DrawTileProperties(shown, current, live, unsaved);
                    SocketInfoPlace = SocketPlaceOf(shown);
                }
                else if (current != null)
                {
                    if (!string.IsNullOrEmpty(paneMessage)) GUILayout.Label(paneMessage, wrapMini);
                    if (selectedSocket < 0 || selectedSocket >= shown.Sockets.Length)
                        GUILayout.Label("그림에서 소켓(색 막대)을 누르면 그 소켓의 정보와 값이 여기에 나옵니다.", wrapMini);
                    DrawSocketInfo(shown);
                    DrawSelectedSocket(shown, live);
                    DrawAddSocket(shown);
                }

                EditorGUILayout.Space();
                GUILayout.Label(issuesRan ? "검사 결과 · " + issuesTitle : "검사 결과", paneTitle);
                if (!issuesRan)
                    GUILayout.Label("조각을 선택하거나 \"전체 검사\"를 누르면 결과가 나옵니다.", wrapMini);
                else if (issues.Count == 0)
                    GUILayout.Label("문제가 없습니다.", EditorStyles.label);
                else
                {
                    int errors = 0, warnings = 0, infos = 0;
                    foreach (TileIssue i in issues)
                    {
                        if (i.level == IssueLevel.Error) errors++;
                        else if (i.level == IssueLevel.Warning) warnings++;
                        else infos++;
                    }
                    GUILayout.Label($"오류 {errors} · 경고 {warnings} · 알림 {infos}", EditorStyles.miniLabel);
                    foreach (TileIssue i in issues)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUILayout.Label(IconFor((int)i.level), GUILayout.Width(18f), GUILayout.Height(16f));
                            if (GUILayout.Button(new GUIContent(i.message, i.context != null ? "누르면 문제가 있는 곳을 Project 창이나 Hierarchy 에서 찾아 줍니다." : ""), wrapMini) && i.context != null)
                                EditorGUIUtility.PingObject(i.context);
                        }
                    }
                }
                EditorGUILayout.EndScrollView();
                EditorGUIUtility.labelWidth = labelWidth;
            }
        }

        /// <summary>
        /// 오른쪽 칸의 맨 윗줄: 조각 이름, 그림 사용법(?), 이 조각의 적용과 취소.
        /// 표에서 고른 조각(프리팹 파일)을 고친 것(소켓, 값, 설명)은 편집본에 들어가고, 적용해야 프리팹에 적힌다.
        /// 프리팹 편집 화면이나 씬에서 연 조각은 Unity 의 저장을 따르므로 적용과 취소가 없다.
        /// </summary>
        void DrawPaneHeader(DungeonTile current, bool live, bool unsaved)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                // 이름이 길면 잘라 보인다. 이름의 너비만큼 칸이 넓어지면, "● 적용 전"이 붙는 순간 칸이 넓어져
                // 그림이 왼쪽으로 밀리고 방금 누른 자리가 그림에서 어긋난다 (2026-12-14 확인: 28 px)
                GUILayout.Label(new GUIContent(current.name + (live ? "  (편집 중)" : ""),
                    (live ? "프리팹 편집 화면이나 씬에서 열어 둔 조각입니다. 고친 것은 Unity 의 저장(Ctrl+S)을 따릅니다." : "조각 표에서 고른 조각입니다.") + "\n" + current.name),
                    EditorStyles.boldLabel, GUILayout.MinWidth(0f));
                GUILayout.FlexibleSpace();
                if (unsaved)
                {
                    Color before = GUI.contentColor;
                    GUI.contentColor = UnsavedColor;
                    GUILayout.Label(new GUIContent("● 적용 전", "이 조각에 적용하지 않은 변경이 있습니다. 적용해야 프리팹에 저장됩니다."), EditorStyles.miniBoldLabel);
                    GUI.contentColor = before;
                }
                GUILayout.Label(IconLabel(iconHelp, "?", diagramHelp), GUILayout.Width(20f), GUILayout.Height(18f));
                if (!live && EditorUtility.IsPersistent(current))
                {
                    using (new EditorGUI.DisabledScope(!unsaved))
                    {
                        if (GUILayout.Button(IconLabel(iconCancel, "취소", "취소: 이 조각에 적용하지 않은 변경을 버리고 마지막으로 적용한 모습으로 되돌립니다."), EditorStyles.miniButton, GUILayout.Width(26f)))
                        {
                            DiscardSocketEdits();
                            GUIUtility.ExitGUI();
                        }
                        if (GUILayout.Button(IconLabel(iconApply, "적용", "적용: 이 조각을 고친 것을 프리팹에 저장합니다.\n창 맨 위의 \"적용\"은 다른 설정까지 한 번에 적용합니다."), EditorStyles.miniButton, GUILayout.Width(26f)))
                        {
                            CommitDescription();
                            SaveSocketEdits();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }
        }

        // ───────── 속성 묶음 ─────────

        /// <summary>묶음이 펴져 있는지. 사용자가 펴거나 접은 적이 없으면 처음 상태(defaultOpen)다.</summary>
        public bool IsGroupOpen(string key, bool defaultOpen)
        {
            if (openedGroups.Contains(key)) return true;
            if (closedGroups.Contains(key)) return false;
            return defaultOpen;
        }

        /// <summary>묶음을 펴거나 접는다 (화면을 찍는 코드도 쓴다).</summary>
        public void SetGroupOpen(string key, bool open)
        {
            openedGroups.Remove(key);
            closedGroups.Remove(key);
            (open ? openedGroups : closedGroups).Add(key);
            // 묶음이 있는 탭을 보여 준다 (화면을 찍는 코드가 묶음을 펴면 그 묶음이 보이게)
            if (open && (key.StartsWith("socket.") || key == "tile.addsocket")) rightTab = 1;
            else if (open && key.StartsWith("tile.")) rightTab = 0;
            DropTextFocus();
        }

        /// <summary>
        /// 이름 뒤에 여러 칸을 한 줄로 놓을 때 쓴다. 칸이 시작하는 자리가 이름이 붙은 다른 칸(팝업, 글 칸)과 같아서 줄이 맞는다.
        /// </summary>
        struct FieldRow
        {
            Rect rest;

            public FieldRow(GUIContent label)
            {
                rest = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), label);
            }

            /// <summary>남은 자리의 왼쪽에서 width 만큼 떼어 준다.</summary>
            public Rect Take(float width, float gap = 4f)
            {
                var r = new Rect(rest.x, rest.y, Mathf.Min(width, rest.width), rest.height);
                rest.xMin = Mathf.Min(rest.xMax, r.xMax + gap);
                return r;
            }

            /// <summary>남은 자리 전부.</summary>
            public Rect Rest => rest;
        }

        /// <summary>
        /// 접고 펴는 속성 묶음의 머리줄. 펴져 있으면 true 를 돌려주고, 부르는 쪽이 그 아래에 내용을 그린다.
        /// 접혀 있으면 제목 오른쪽에 지금 값을 한 줄(summary)로 보여 주고, 기본값과 다른 값이 있으면(changed) 제목 옆에 파란 점을 찍는다.
        /// </summary>
        bool Group(string key, string title, string summary, bool changed, bool defaultOpen = false)
        {
            bool open = IsGroupOpen(key, defaultOpen);
            Rect row = GUILayoutUtility.GetRect(10f, 20f, GUILayout.ExpandWidth(true));
            bool repaint = Event.current.type == EventType.Repaint;
            if (repaint)
                EditorGUI.DrawRect(row, EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.055f) : new Color(0f, 0f, 0f, 0.07f));

            var titleContent = new GUIContent(title);
            float x = row.x + 4f + foldTitle.CalcSize(titleContent).x + 6f;
            bool now = EditorGUI.Foldout(new Rect(row.x + 4f, row.y + 1f, row.width - 8f, row.height - 2f), open, titleContent, true, foldTitle);
            if (changed)
            {
                if (repaint)
                {
                    Color before = Handles.color;
                    Handles.color = ChangedDot;
                    Handles.DrawSolidDisc(new Vector3(x + 3f, row.center.y, 0f), Vector3.forward, 3f);
                    Handles.color = before;
                }
                GUI.Label(new Rect(x - 2f, row.y, 10f, row.height), new GUIContent("", "기본값과 다른 값이 있습니다."));
                x += 12f;
            }
            float room = row.xMax - 6f - x;
            if (repaint && !now && !string.IsNullOrEmpty(summary) && room > 30f)
            {
                // 칸을 넘으면 끝을 말줄임표로 줄인다
                string text = summary;
                var content = new GUIContent(text);
                while (text.Length > 1 && foldSummary.CalcSize(content).x > room)
                {
                    text = text.Substring(0, text.Length - 1);
                    content.text = text.TrimEnd() + "…";
                }
                foldSummary.Draw(new Rect(x, row.y, room, row.height), content, false, false, false, false);
            }
            if (now != open) SetGroupOpen(key, now);
            return now;
        }

        /// <summary>
        /// 기본값과 다른 값의 이름을 굵게 보이게 한다. 칸을 그린 뒤에는 꼭 false 로 되돌린다.
        /// 에디터가 함께 쓰는 글씨 모양을 잠깐 바꾸는 것이라, 그리다가 중간에 빠져나가도 <see cref="OnGUI"/> 가 끝에서 되돌린다.
        /// </summary>
        static void Bold(bool on) => EditorStyles.label.fontStyle = on ? FontStyle.Bold : FontStyle.Normal;

        /// <summary>"최소 ~ 최대" 한 줄 (0 이상의 정수). 값이 바뀌면 true.</summary>
        static bool MinMaxRow(GUIContent label, ref int min, ref int max, string unit)
        {
            var row = new FieldRow(label);
            int a = Mathf.Max(0, EditorGUI.DelayedIntField(row.Take(40f), min));
            GUI.Label(row.Take(10f), "~", EditorStyles.label);
            int b = Mathf.Max(0, EditorGUI.DelayedIntField(row.Take(40f), max));
            if (!string.IsNullOrEmpty(unit)) GUI.Label(row.Rest, unit, EditorStyles.miniLabel);
            bool changed = a != min || b != max;
            min = a;
            max = b;
            return changed;
        }

        /// <summary>"최소 ~ 최대" 한 줄. 0은 제한 없음이라 최대를 최소에 맞춰 올리지 않는다 (어긋난 값은 검사가 알린다).</summary>
        static void MinMaxLimit(GUIContent label, SerializedProperty min, SerializedProperty max, string unit)
        {
            var row = new FieldRow(label);
            min.intValue = Mathf.Max(0, EditorGUI.DelayedIntField(row.Take(50f), min.intValue));
            GUI.Label(row.Take(10f), "~", EditorStyles.label);
            max.intValue = Mathf.Max(0, EditorGUI.DelayedIntField(row.Take(50f), max.intValue));
            if (!string.IsNullOrEmpty(unit)) GUI.Label(row.Rest, unit, EditorStyles.miniLabel);
        }

        /// <summary>최소·최대 개수를 짧게 적는다 (표의 칸). 제한이 없으면 "–".</summary>
        public static string CountText(int min, int max)
        {
            if (min <= 0 && max <= 0) return "–";
            if (max <= 0) return min + "~";
            return min == max ? min.ToString() : min + "~" + max;
        }

        /// <summary>최소·최대를 풀어서 적는다 (묶음의 한 줄 요약). 제한이 없으면 none 을 돌려준다.</summary>
        static string RangeText(int min, int max, string unit, string none)
        {
            if (min <= 0 && max <= 0) return none;
            if (max <= 0) return $"{min}{unit} 이상";
            if (min <= 0) return $"{max}{unit}까지";
            return min == max ? $"{min}{unit}" : $"{min}~{max}{unit}";
        }

        static int MinCountOf(DungeonTile t) => t.IsOldFormat ? 0 : t.minCount;
        static int MaxCountOf(DungeonTile t) => t.IsOldFormat ? (t.oncePerDungeon ? 1 : 0) : t.maxCount;

        /// <summary>찾는 말이 조각의 이름, 표시 이름, 종류, 이름표 가운데 어디에 들어 있는지 (대소문자 무시).</summary>
        static bool MatchesSearch(DungeonTile tile, string search)
        {
            if (string.IsNullOrEmpty(search)) return true;
            const System.StringComparison ignore = System.StringComparison.OrdinalIgnoreCase;
            if (tile.name.IndexOf(search, ignore) >= 0) return true;
            if (!string.IsNullOrEmpty(tile.displayName) && tile.displayName.IndexOf(search, ignore) >= 0) return true;
            if (DungeonGenLabels.Kind(tile.kind).IndexOf(search, ignore) >= 0) return true;
            if (tile.tags != null)
                foreach (string tag in tile.tags)
                    if (!string.IsNullOrEmpty(tag) && tag.IndexOf(search, ignore) >= 0) return true;
            return false;
        }

        // ───────── 선택한 조각의 속성 ─────────

        const string PlacedTileNote = "씬에 놓은 조각입니다. 속성은 프리팹을 열어 고치세요.";
        const string UpgradeTip = "층 수를 조각에서 재서 채우고, \"한 번만\"은 최대 개수 1로 옮깁니다. 지형은 바꾸지 않습니다.";

        /// <summary>열려 있는 조각(프리팹 편집 화면, 씬)의 원본 프리팹. 구역의 조각 목록은 원본을 가리킨다.</summary>
        static DungeonTile AssetOf(DungeonTile tile)
        {
            if (tile == null || EditorUtility.IsPersistent(tile)) return tile;
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot == tile.gameObject)
            {
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(stage.assetPath);
                return root != null ? root.GetComponent<DungeonTile>() : null;
            }
            return PrefabUtility.GetCorrespondingObjectFromSource(tile);
        }

        /// <summary>조각이 속한 구역의 조각 목록에서 그 조각의 줄 (주 경로·가지 배수가 있는 곳). 목록에 없으면 null.</summary>
        ZoneTileEntry EntryOf(DungeonTile tile)
        {
            if (tile == null || tile.zone == null) return null;
            // 편집본이면 그 편집본을 연 프리팹의 줄이다
            DungeonTile asset = draftRoot != null && tile.gameObject == draftRoot ? draftOwner : AssetOf(tile);
            return asset != null ? tile.zone.FindEntry(asset) : null;
        }

        /// <summary>조각의 값을 고치고 알림과 검사를 갱신한다. 그리던 화면은 버린다 (ExitGUI).</summary>
        void SetTile(DungeonTile tile, string undoName, System.Action<DungeonTile> apply, string message = "")
        {
            // 표에서 고른 조각이면 편집본을 고친다. "적용"을 눌러야 프리팹에 적힌다 (PM 2026-12-14)
            tile = ForEdit(tile);
            bool done = TileFactory.SetValues(tile, undoName, apply);
            AfterEdit(tile, done ? message : "값을 바꾸지 못했습니다.", false, done);
            DropTextFocus();
            GUIUtility.ExitGUI();
        }

        void TileToggle(DungeonTile tile, string label, string tip, bool value, bool normal, System.Action<DungeonTile, bool> set)
        {
            Bold(value != normal);
            bool picked = EditorGUILayout.Toggle(new GUIContent(label, tip), value);
            Bold(false);
            if (picked != value) SetTile(tile, label, t => set(t, picked));
        }

        /// <summary>
        /// 선택한 조각의 속성을 묶음으로 나누어 보여 준다: 기본, 등장, 배치 조건, 소켓 수 조건, 이름표, 고급.
        /// 옛 형식의 조각은 형식을 갱신한 뒤에 고칠 수 있고, 씬에 놓은 조각은 프리팹을 열어 고친다.
        /// </summary>
        /// <param name="tile">보여 주고 고칠 조각: 적용하지 않은 변경이 있으면 편집본, 없으면 프리팹이나 열어 둔 조각.</param>
        /// <param name="asset">표에서 고른 프리팹 (열어 둔 조각이면 그 조각). 파일 이름, 겉 크기, 층 수는 파일을 바로 고친다.</param>
        /// <param name="unsaved">적용하지 않은 변경이 있는지. 있으면 파일을 바로 고치는 것(파일 이름, 겉 크기, 층 수, 형식 갱신)을 잠근다.</param>
        void DrawTileProperties(DungeonTile tile, DungeonTile asset, bool live, bool unsaved)
        {
            DungeonGenSettings s = tile.settings != null ? tile.settings : DungeonGenProject.Settings;
            if (s == null) return;
            bool placed = live && PrefabUtility.IsPartOfPrefabInstance(tile);
            bool old = tile.IsOldFormat;
            if (editOwner != asset)
            {
                editOwner = asset;
                renameText = asset.name;
                resizeTo = tile.footprint;
                resizeCustom = !s.IsStandardFootprint(tile.footprint);
                resizeSizes.Clear();
                if (s.footprints != null)
                    foreach (Vector2Int f in s.footprints)
                    {
                        resizeSizes.Add(f);
                        if (f.x != f.y) resizeSizes.Add(new Vector2Int(f.y, f.x));
                    }
                resizeNames = new string[resizeSizes.Count + 1];
                for (int i = 0; i < resizeSizes.Count; i++) resizeNames[i] = $"{resizeSizes[i].x} x {resizeSizes[i].y} 칸";
                resizeNames[resizeSizes.Count] = "직접 입력…";
            }

            EditorGUILayout.Space();
            if (old)
            {
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    GUILayout.Label(iconWarning, GUILayout.Width(18f), GUILayout.Height(18f));
                    GUILayout.Label(placed
                        ? "옛 형식의 조각입니다. 프리팹을 열어 형식을 갱신하세요."
                        : "옛 형식의 조각입니다. 갱신하면 층 수, 확률, 개수 같은 속성을 고칠 수 있습니다.", wrapMini);
                    if (!placed && !unsaved && GUILayout.Button(new GUIContent("형식 갱신", UpgradeTip), GUILayout.Width(70f)))
                    {
                        bool done = TileFactory.UpgradeFormat(asset, out string note);
                        editOwner = null;
                        AfterEdit(asset, done ? "형식을 갱신했습니다: " + note + "." : "형식을 갱신하지 못했습니다.", false);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            else if (placed) GUILayout.Label(PlacedTileNote, wrapMini);

            bool locked = old || placed;
            int levels = TileFactory.LevelsOf(tile, s);
            ZoneTileEntry entry = EntryOf(tile);

            // 기본
            if (Group("tile.basic", "기본", $"{DungeonGenLabels.Kind(tile.kind)} · {tile.footprint.x}x{tile.footprint.y}칸 · {levels}층", levels != 1, true))
            {
                using (new EditorGUI.DisabledScope(locked))
                {
                    string shown = EditorGUILayout.DelayedTextField(
                        new GUIContent("표시 이름", "조각 표와 미리보기에 보이는 이름입니다. 한글로 적어도 됩니다. 비워 두면 파일 이름이 보입니다."), tile.displayName ?? "");
                    if (shown != (tile.displayName ?? "")) SetTile(tile, "조각의 표시 이름", t => t.displayName = shown, "표시 이름을 바꿨습니다.");
                }
                using (new EditorGUI.DisabledScope(unsaved)) DrawRename(asset, live);
                DrawDescription(tile, asset, live);
                using (new EditorGUI.DisabledScope(locked))
                {
                    int kind = EditorGUILayout.Popup(new GUIContent("종류", "생성기가 이 조각을 어디에 쓰는지입니다. 종류를 바꿔도 파일 이름은 그대로입니다."), (int)tile.kind, DungeonGenLabels.KindNames);
                    if (kind != (int)tile.kind) SetTile(tile, "조각의 종류", t => t.kind = (TileKind)kind, $"종류를 바꿨습니다: {DungeonGenLabels.KindNames[kind]}.");
                    using (new EditorGUI.DisabledScope(unsaved))
                    {
                        DrawResize(asset, s);
                        Bold(levels != 1);
                        var levelRow = new FieldRow(new GUIContent("층 수", $"조각이 차지하는 층 수입니다 (1~{TileFactory.MaxLevels}). 한 층은 {s.levelHeight:0.#} m입니다. 조각의 내용은 이 높이 안에 있어야 하고, 툴이 만든 벽과 천장은 이 높이에 맞춰집니다."));
                        int pickedLevels = EditorGUI.DelayedIntField(levelRow.Take(40f), levels);
                        Bold(false);
                        GUI.Label(levelRow.Rest, $"층 · 높이 {levels * s.levelHeight:0.#} m", EditorStyles.miniLabel);
                        if (pickedLevels != levels)
                        {
                            ApplyLevels(asset, pickedLevels, s);
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                if (unsaved) GUILayout.Label("파일 이름, 겉 크기, 층 수는 적용하거나 취소한 뒤에 바꿀 수 있습니다.", wrapMini);
                EditorGUILayout.Space(2f);
            }

            // 등장
            int minCount = MinCountOf(tile), maxCount = MaxCountOf(tile);
            bool weighted = entry != null && (!Mathf.Approximately(entry.mainWeight, 1f) || !Mathf.Approximately(entry.branchWeight, 1f));
            bool appearChanged = !Mathf.Approximately(tile.chance, 1f) || minCount != 0 || maxCount != 0 || weighted;
            if (Group("tile.appear", "등장", $"확률 {tile.chance:0.##} · 개수 {RangeText(minCount, maxCount, "개", "제한 없음")}", appearChanged, true))
            {
                using (new EditorGUI.DisabledScope(locked))
                {
                    Bold(!Mathf.Approximately(tile.chance, 1f));
                    var chanceRow = new FieldRow(new GUIContent("확률", "뽑힐 가능성의 무게입니다. 1이 기본이고, 2면 두 배로 자주 뽑힙니다. 0이면 놓이지 않습니다. 아래 배수와 곱해집니다."));
                    float chance = Mathf.Max(0f, EditorGUI.DelayedFloatField(chanceRow.Take(50f), tile.chance));
                    Bold(false);
                    GUI.Label(chanceRow.Rest, "기본 1", EditorStyles.miniLabel);
                    if (!Mathf.Approximately(chance, tile.chance)) SetTile(tile, "조각의 확률", t => t.chance = chance);
                }
                if (entry != null)
                {
                    Bold(weighted);
                    var weightRow = new FieldRow(new GUIContent("주 경로 / 가지 배수",
                        "주 경로(테마 구역은 줄기)와 가지에서 뽑힐 때의 배수입니다. 0이면 그 자리에는 놓이지 않습니다. 구역의 설정 파일에 저장됩니다."));
                    float main = Mathf.Max(0f, EditorGUI.DelayedFloatField(weightRow.Take(50f), entry.mainWeight));
                    float branch = Mathf.Max(0f, EditorGUI.DelayedFloatField(weightRow.Take(50f), entry.branchWeight));
                    Bold(false);
                    if (!Mathf.Approximately(main, entry.mainWeight) || !Mathf.Approximately(branch, entry.branchWeight))
                    {
                        Undo.RecordObject(tile.zone, "조각의 배수");
                        entry.mainWeight = main;
                        entry.branchWeight = branch;
                        EditorUtility.SetDirty(tile.zone);
                    }
                }
                else
                    GUILayout.Label("구역의 조각 목록에 없는 조각이라 주 경로·가지 배수가 없습니다.", wrapMini);
                using (new EditorGUI.DisabledScope(locked))
                {
                    Bold(minCount != 0 || maxCount != 0);
                    bool countChanged = MinMaxRow(new GUIContent("개수", "던전 하나에 놓이는 이 조각의 최소와 최대 개수입니다. 0은 제한 없음입니다. 최대 1이면 한 번만 놓입니다."), ref minCount, ref maxCount, "0 = 제한 없음");
                    Bold(false);
                    if (countChanged) SetTile(tile, "조각의 개수", t => { t.minCount = minCount; t.maxCount = maxCount; });
                }
                EditorGUILayout.Space(2f);
            }

            // 배치 조건
            bool placeChanged = !tile.allowRotation || tile.edgeOnly || tile.levelRule != TileLevelRule.Any || tile.needEmptyAbove || tile.needEmptyBelow
                || tile.minDistanceFromStart != 0 || tile.maxDistanceFromStart != 0 || tile.noRepeatSelf || tile.noRepeatTag
                || !Mathf.Approximately(tile.repeatSelfWeight, 1f) || !Mathf.Approximately(tile.repeatTagWeight, 1f);
            if (Group("tile.place", "배치 조건", PlaceSummary(tile), placeChanged))
            {
                using (new EditorGUI.DisabledScope(locked))
                {
                    TileToggle(tile, "회전 허용", "90도 단위로 돌려서 놓아도 되는지입니다.", tile.allowRotation, true, (t, v) => t.allowRotation = v);
                    TileToggle(tile, "가장자리 전용", "맵의 바깥 가장자리에만 놓습니다.", tile.edgeOnly, false, (t, v) => t.edgeOnly = v);
                    Bold(tile.levelRule != TileLevelRule.Any);
                    int rule = EditorGUILayout.Popup(new GUIContent("층 조건", "이 조각이 놓일 수 있는 층입니다. 맨 위층에만, 맨 아래층에만 놓이게 할 수 있습니다."), (int)tile.levelRule, DungeonGenLabels.LevelRuleNames);
                    Bold(false);
                    if (rule != (int)tile.levelRule) SetTile(tile, "조각의 층 조건", t => t.levelRule = (TileLevelRule)rule);
                    TileToggle(tile, "위가 비어야 함", "이 조각의 바로 위에는 다른 구역의 조각도 놓이지 않습니다 (천장이 뚫린 곳 등).", tile.needEmptyAbove, false, (t, v) => t.needEmptyAbove = v);
                    TileToggle(tile, "아래가 비어야 함", "이 조각의 바로 아래에는 다른 구역의 조각도 놓이지 않습니다.", tile.needEmptyBelow, false, (t, v) => t.needEmptyBelow = v);
                    int near = tile.minDistanceFromStart, far = tile.maxDistanceFromStart;
                    Bold(near != 0 || far != 0);
                    bool distanceChanged = MinMaxRow(new GUIContent("시작에서의 거리", "시작 조각에서 몇 조각 떨어진 곳에 놓일 수 있는지입니다 (조각 수). 0은 제한 없음입니다."), ref near, ref far, "0 = 제한 없음");
                    Bold(false);
                    if (distanceChanged) SetTile(tile, "시작에서의 거리", t => { t.minDistanceFromStart = near; t.maxDistanceFromStart = far; });
                    // 이름이 길어 체크 칸에 가려지므로 한 줄에 둘을 나란히 둔다
                    Bold(tile.noRepeatSelf || tile.noRepeatTag);
                    var repeatRow = new FieldRow(new GUIContent("연달아 금지", "바로 이어서 놓이지 않게 할 것을 고릅니다."));
                    Bold(false);
                    bool noSelf = EditorGUI.ToggleLeft(repeatRow.Take(76f),
                        new GUIContent("같은 조각", "같은 조각이 바로 이어서 놓이지 않습니다."), tile.noRepeatSelf);
                    bool noTag = EditorGUI.ToggleLeft(repeatRow.Rest,
                        new GUIContent("같은 이름표", "같은 이름표를 가진 조각이 바로 이어서 놓이지 않습니다."), tile.noRepeatTag);
                    if (noSelf != tile.noRepeatSelf) SetTile(tile, "같은 조각 연달아 금지", t => t.noRepeatSelf = noSelf);
                    if (noTag != tile.noRepeatTag) SetTile(tile, "같은 이름표 연달아 금지", t => t.noRepeatTag = noTag);
                    // 연달아 나올 가능성을 높이거나 낮춘다 (PM 건의 2026-12-14). 금지를 켠 쪽은 배수가 쓰이지 않는다
                    Bold(!Mathf.Approximately(tile.repeatSelfWeight, 1f) || !Mathf.Approximately(tile.repeatTagWeight, 1f));
                    var followRow = new FieldRow(new GUIContent("연달아 배수",
                        "바로 앞의 조각이 같은 조각이거나 같은 이름표를 가졌을 때, 이 조각이 뽑힐 무게에 곱하는 배수입니다.\n1이 기본입니다. 2면 두 배로 잘 이어지고, 0.5면 절반으로 줄고, 0이면 이어지지 않습니다.\n확률, 주 경로·가지 배수와 곱해집니다. \"연달아 금지\"를 켠 쪽은 배수와 상관없이 이어지지 않습니다."));
                    Bold(false);
                    GUI.Label(followRow.Take(50f), new GUIContent("같은 조각", "같은 조각의 바로 뒤에 놓일 때의 배수입니다."), EditorStyles.miniLabel);
                    float followSelf, followTag;
                    using (new EditorGUI.DisabledScope(tile.noRepeatSelf))
                        followSelf = Mathf.Max(0f, EditorGUI.DelayedFloatField(followRow.Take(34f), tile.repeatSelfWeight));
                    GUI.Label(followRow.Take(62f), new GUIContent("같은 이름표", "같은 이름표를 가진 조각의 바로 뒤에 놓일 때의 배수입니다."), EditorStyles.miniLabel);
                    using (new EditorGUI.DisabledScope(tile.noRepeatTag))
                        followTag = Mathf.Max(0f, EditorGUI.DelayedFloatField(followRow.Take(34f), tile.repeatTagWeight));
                    if (!Mathf.Approximately(followSelf, tile.repeatSelfWeight)) SetTile(tile, "같은 조각 연달아 배수", t => t.repeatSelfWeight = followSelf);
                    if (!Mathf.Approximately(followTag, tile.repeatTagWeight)) SetTile(tile, "같은 이름표 연달아 배수", t => t.repeatTagWeight = followTag);
                }
                EditorGUILayout.Space(2f);
            }

            // 소켓 수 조건
            int socketCount = tile.Sockets.Length;
            bool socketsChanged = tile.minOpenSockets != 0 || tile.maxOpenSockets != 0 || tile.minEntranceLinks != 0 || tile.maxEntranceLinks != 0;
            string socketSummary = socketsChanged
                ? $"열리는 수 {RangeText(tile.minOpenSockets, tile.maxOpenSockets, "", "제한 없음")} · 출입구 {RangeText(tile.minEntranceLinks, tile.maxEntranceLinks, "", "제한 없음")}"
                : "조건 없음";
            if (Group("tile.sockets", $"소켓 {socketCount}개", socketSummary, socketsChanged))
            {
                using (new EditorGUI.DisabledScope(locked))
                {
                    int openMin = tile.minOpenSockets, openMax = tile.maxOpenSockets;
                    Bold(openMin != 0 || openMax != 0);
                    bool openChanged = MinMaxRow(new GUIContent("열리는 수", "이 조각에서 이웃과 이어지는 소켓 수의 최소와 최대입니다. 0은 제한 없음입니다."), ref openMin, ref openMax, "0 = 제한 없음");
                    Bold(false);
                    if (openChanged) SetTile(tile, "열리는 소켓 수", t => { t.minOpenSockets = openMin; t.maxOpenSockets = openMax; });
                    int inMin = tile.minEntranceLinks, inMax = tile.maxEntranceLinks;
                    Bold(inMin != 0 || inMax != 0);
                    bool inChanged = MinMaxRow(new GUIContent("출입구로 열리는 수", "이 조각에서 출입구(다른 구역과 이어지는 곳)로 열리는 소켓 수의 최소와 최대입니다. 0은 제한 없음입니다."), ref inMin, ref inMax, "0 = 제한 없음");
                    Bold(false);
                    if (inChanged) SetTile(tile, "출입구로 열리는 수", t => { t.minEntranceLinks = inMin; t.maxEntranceLinks = inMax; });
                }
                GUILayout.Label("소켓 하나의 역할과 확률은 위 그림에서 소켓을 눌러 고칩니다.", wrapMini);
                EditorGUILayout.Space(2f);
            }

            // 이름표
            bool tagged = tile.tags != null && tile.tags.Count > 0;
            string tagText = tagged ? string.Join(", ", tile.tags) : "";
            if (Group("tile.tags", "이름표", tagged ? tagText : "없음", tagged))
            {
                using (new EditorGUI.DisabledScope(locked))
                {
                    string typed = EditorGUILayout.DelayedTextField(
                        new GUIContent("이름표", "자유롭게 붙이는 낱말입니다. 쉼표로 나눠 적습니다 (예: 넓음, 어두움). 조각 표의 찾기와 배치 조건에 쓰입니다."), tagText);
                    if (typed != tagText) SetTile(tile, "조각의 이름표", t => t.tags = TileFactory.ParseTags(typed));
                }
                EditorGUILayout.Space(2f);
            }

            // 고급
            if (Group("tile.advanced", "고급", $"형식 {tile.formatVersion}", false))
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.IntField(new GUIContent("조각 형식", $"조각에 저장된 값의 형식 번호입니다. 툴이 적습니다. 지금 형식은 {DungeonTile.CurrentFormat}입니다."), tile.formatVersion);
                EditorGUILayout.Space(2f);
            }
        }

        static string PlaceSummary(DungeonTile tile)
        {
            var parts = new List<string>();
            parts.Add(DungeonGenLabels.LevelRuleNames[(int)tile.levelRule]);
            parts.Add(tile.allowRotation ? "회전 허용" : "회전 안 함");
            if (tile.edgeOnly) parts.Add("가장자리 전용");
            if (tile.needEmptyAbove) parts.Add("위 비움");
            if (tile.needEmptyBelow) parts.Add("아래 비움");
            if (tile.minDistanceFromStart != 0 || tile.maxDistanceFromStart != 0)
                parts.Add("거리 " + RangeText(tile.minDistanceFromStart, tile.maxDistanceFromStart, "", ""));
            if (tile.noRepeatSelf || tile.noRepeatTag) parts.Add("연달아 금지");
            if (!Mathf.Approximately(tile.repeatSelfWeight, 1f) || !Mathf.Approximately(tile.repeatTagWeight, 1f)) parts.Add("연달아 배수");
            return string.Join(" · ", parts);
        }

        /// <summary>파일 이름을 바꾸는 줄. 조각 표에서 고른 프리팹만 바꾼다 (열어 둔 조각은 닫은 뒤에).</summary>
        void DrawRename(DungeonTile tile, bool live)
        {
            var label = new GUIContent("파일 이름",
                "프리팹 파일의 이름입니다. 영문, 숫자, 밑줄(_), 붙임표(-)만 씁니다. 바꿔도 구역의 조각 목록과 씬의 연결은 그대로입니다."
                + (live ? " 열어 둔 조각은 프리팹을 닫고 조각 표에서 고른 뒤 바꿉니다." : ""));
            if (live)
            {
                using (new EditorGUI.DisabledScope(true)) EditorGUILayout.TextField(label, tile.name);
                return;
            }
            renameText = EditorGUILayout.TextField(label, renameText ?? "");
            string typed = renameText.Trim();
            if (typed == tile.name) return;
            bool ok = DungeonGenProject.CanRenameTile(tile, typed, out string reason);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(ok ? $"지금 이름은 {tile.name}" : reason, wrapMini);
                if (GUILayout.Button(IconLabel(iconCancel, "되돌리기", "취소: 적던 이름을 버리고 지금 파일 이름으로 되돌립니다."), EditorStyles.miniButton, GUILayout.Width(26f)))
                {
                    renameText = tile.name;
                    GUI.FocusControl(null);
                }
                using (new EditorGUI.DisabledScope(!ok))
                {
                    if (GUILayout.Button(new GUIContent("바꾸기", "프리팹 파일의 이름을 바꿉니다. 파일을 바로 고칩니다."), EditorStyles.miniButton, GUILayout.Width(50f)))
                    {
                        string before = tile.name;
                        GUI.FocusControl(null);
                        if (DungeonGenProject.RenameTile(tile, typed, out string error))
                        {
                            renameText = tile.name;
                            Reload();
                            AfterEdit(tile, $"파일 이름을 바꿨습니다: {tile.name} (전에는 {before}).", false);
                        }
                        else
                            paneMessage = "파일 이름을 바꾸지 못했습니다: " + error;
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        /// <summary>겉 크기를 고르는 줄: 자주 쓰는 크기에서 고르거나 칸 수를 직접 적고, "적용"을 눌러야 조각이 바뀐다.</summary>
        void DrawResize(DungeonTile tile, DungeonGenSettings s)
        {
            var row = new FieldRow(new GUIContent("겉 크기",
                $"조각이 차지하는 칸 수입니다 (가로 x 세로, 한 칸 {s.cellSize:0.#} m). 자주 쓰는 크기에서 고르거나 1~{TileFactory.MaxFootprint}칸 사이로 직접 적습니다."));
            int at = resizeCustom ? resizeSizes.Count : resizeSizes.IndexOf(resizeTo);
            if (at < 0)
            {
                at = resizeSizes.Count;
                resizeCustom = true;
            }
            // 직접 입력일 때는 팝업 옆에 가로 x 세로 칸이 들어갈 자리(80)를 남긴다
            int picked = EditorGUI.Popup(row.Take(resizeCustom ? Mathf.Max(60f, row.Rest.width - 80f) : row.Rest.width), at, resizeNames);
            if (picked != at)
            {
                resizeCustom = picked >= resizeSizes.Count;
                if (!resizeCustom) resizeTo = resizeSizes[picked];
            }
            if (resizeCustom)
            {
                resizeTo.x = Mathf.Clamp(EditorGUI.IntField(row.Take(30f), resizeTo.x), 1, TileFactory.MaxFootprint);
                GUI.Label(row.Take(8f), "x", EditorStyles.label);
                resizeTo.y = Mathf.Clamp(EditorGUI.IntField(row.Take(30f), resizeTo.y), 1, TileFactory.MaxFootprint);
            }
            if (resizeTo == tile.footprint) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label($"{tile.footprint.x}x{tile.footprint.y}칸을 {resizeTo.x}x{resizeTo.y}칸으로", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(IconLabel(iconCancel, "되돌리기", "취소: 고른 크기를 버리고 지금 크기로 되돌립니다."), EditorStyles.miniButton, GUILayout.Width(26f)))
                {
                    editOwner = null;
                    GUI.FocusControl(null);
                }
                if (GUILayout.Button(new GUIContent("바꾸기", "조각의 겉 크기를 바꿉니다. 프리팹 파일을 바로 고칩니다. 누르면 한 번 더 묻습니다."), EditorStyles.miniButton, GUILayout.Width(50f)))
                {
                    GUI.FocusControl(null);
                    ApplyResize(tile);
                    GUIUtility.ExitGUI();
                }
            }
        }

        void ApplyResize(DungeonTile tile)
        {
            Vector2Int from = tile.footprint, to = resizeTo;
            bool toolWalls = tile.transform.Find(TileFactory.GeometryName + "/" + TileFactory.WallsName) != null;
            string text = $"겉 크기를 {from.x}x{from.y}칸에서 {to.x}x{to.y}칸으로 바꿉니다.\n" +
                "남서쪽 모서리는 그대로 두고 북쪽과 동쪽으로 늘이거나 줄입니다. 북쪽과 동쪽 벽의 소켓은 새 벽으로 옮깁니다.\n" +
                (toolWalls ? "툴이 만든 바닥, 천장, 둘레 벽은 새 크기로 다시 만듭니다. 그 벽을 직접 고쳤다면 고친 내용은 사라집니다.\n" : "") +
                "직접 만든 지형과 파일 이름은 바뀌지 않습니다.";
            if (!EditorUtility.DisplayDialog("겉 크기를 바꿀까요?", text, "바꾸기", "취소")) return;
            ResizeResult result = TileFactory.SetFootprint(tile, to);
            editOwner = null;
            if (!result.changed)
            {
                AfterEdit(tile, "겉 크기를 바꾸지 못했습니다.", false);
                return;
            }
            string message = $"겉 크기를 {to.x}x{to.y}칸으로 바꿨습니다.";
            if (result.movedSockets > 0) message += $" 소켓 {result.movedSockets}개를 새 벽으로 옮겼습니다.";
            if (result.strandedSockets > 0) message += $" 소켓 {result.strandedSockets}개는 새 테두리에 들어가지 않아 그대로 두었습니다. 옮기거나 지우세요.";
            AfterEdit(tile, message, false);
        }

        void ApplyLevels(DungeonTile tile, int levels, DungeonGenSettings s)
        {
            levels = Mathf.Clamp(levels, 1, TileFactory.MaxLevels);
            if (levels == TileFactory.LevelsOf(tile, s)) return;
            if (TileFactory.CanRebuildWalls(tile) && !EditorUtility.DisplayDialog("층 수를 바꿀까요?",
                $"이 조각을 {levels}층으로 바꿉니다 (높이 {levels * s.levelHeight:0.#} m).\n" +
                "툴이 만든 둘레 벽과 천장을 새 높이로 다시 만듭니다. 그 벽을 직접 고쳤다면 고친 내용은 사라집니다.", "바꾸기", "취소"))
                return;
            bool done = TileFactory.SetLevels(tile, levels, out string error);
            AfterEdit(tile, done ? $"{levels}층으로 바꿨습니다 (높이 {levels * s.levelHeight:0.#} m)." : error ?? "층 수를 바꾸지 못했습니다.", false);
        }

        /// <summary>구역의 옛 형식 조각을 모두 지금 형식으로 옮기고, 조각마다 무엇을 채웠는지 검사 결과 칸에 보여 준다.</summary>
        void UpgradeZoneTiles()
        {
            int count = TileFactory.CountOldFormat(zone);
            if (count == 0) return;
            if (!EditorUtility.DisplayDialog("조각 형식을 갱신할까요?",
                $"\"{zone.Label}\" 구역의 옛 형식 조각 {count}개를 지금 형식으로 옮깁니다.\n" +
                "층 수는 조각에서 재서 채우고, \"한 번만\"은 최대 개수 1로 옮깁니다. 지형은 바꾸지 않습니다.\n" +
                $"프리팹 파일 {count}개가 바뀝니다.", "갱신", "취소"))
                return;
            List<string> notes = TileFactory.UpgradeZone(zone);
            var list = new List<TileIssue>();
            foreach (string note in notes) list.Add(new TileIssue(IssueLevel.Info, note, null));
            editOwner = null;
            RefreshTileStatus();
            ShowIssues(list, $"조각 형식 갱신 {notes.Count}개");
        }

        // ───────── 선택한 소켓의 속성 ─────────

        /// <summary>선택한 소켓의 값을 고치고 알림과 검사를 갱신한다. 그리던 화면은 버린다 (ExitGUI).</summary>
        void SetSocket(DungeonTile tile, string undoName, System.Action<DungeonTile, TileSocket> apply, string message = "")
        {
            tile = ForEdit(tile);
            bool done = TileFactory.SetSocketValues(tile, selectedSocket, undoName, apply);
            AfterEdit(tile, done ? message : "조각이 품은 다른 프리팹 안의 소켓이라 여기서는 고칠 수 없습니다.", false, done);
            DropTextFocus();
            GUIUtility.ExitGUI();
        }

        /// <summary>선택한 소켓의 등장, 상태에 따라 켤 것. 자리와 유형은 <see cref="DrawSelectedSocket"/> 이 그린다. 역할은 소켓 유형이 정한다 (소켓 탭).</summary>
        void DrawSocketValues(DungeonTile tile, bool live, TileSocket socket, List<SocketType> usable)
        {
            bool placed = live && PrefabUtility.IsPartOfPrefabInstance(tile);

            // 등장
            bool appearChanged = socket.overrideChance || socket.required || socket.use != SocketUse.Any;
            string appearSummary = $"확률 {socket.Chance:0.##}" + (socket.overrideChance ? "" : " (소켓의 값)")
                + (socket.required ? " · 필수 연결" : "") + (socket.use != SocketUse.Any ? " · " + DungeonGenLabels.SocketUseNames[(int)socket.use] : "");
            if (Group("socket.appear", "등장", appearSummary, appearChanged))
            {
                using (new EditorGUI.DisabledScope(placed))
                {
                    Bold(socket.overrideChance);
                    var chanceRow = new FieldRow(new GUIContent("확률", "이 소켓에서 가지나 고리가 뻗을 가능성의 무게입니다. 1이 기본이고 0이면 뻗지 않습니다. 따로 정하지 않으면 소켓 탭에서 정한 값을 따릅니다."));
                    float chance;
                    using (new EditorGUI.DisabledScope(!socket.overrideChance))
                        chance = Mathf.Max(0f, EditorGUI.DelayedFloatField(chanceRow.Take(50f), socket.Chance));
                    Bold(false);
                    bool own = EditorGUI.ToggleLeft(chanceRow.Rest, new GUIContent("이 소켓만 따로", "끄면 소켓 탭에서 정한 확률을 따릅니다. 켜면 이 조각의 이 소켓에만 다른 확률을 줍니다."), socket.overrideChance);
                    if (own != socket.overrideChance)
                    {
                        float start = socket.Chance;
                        SetSocket(tile, "소켓의 확률", (t, so) => { so.overrideChance = own; so.chance = start; });
                    }
                    if (socket.overrideChance && !Mathf.Approximately(chance, socket.chance))
                        SetSocket(tile, "소켓의 확률", (t, so) => so.chance = chance);
                    Bold(socket.required);
                    bool required = EditorGUILayout.Toggle(new GUIContent("필수 연결", "반드시 이웃과 이어져야 하는 소켓입니다. 막히면 그 배치를 쓰지 않습니다."), socket.required);
                    Bold(false);
                    if (required != socket.required) SetSocket(tile, "필수 연결", (t, so) => so.required = required);
                    Bold(socket.use != SocketUse.Any);
                    int use = EditorGUILayout.Popup(new GUIContent("쓰임 제한", "이 소켓이 쓰일 수 있는 곳입니다.\n들어오기만: 이 소켓에서 새 조각을 뻗지 않습니다. 이 조각이 가지에 놓일 때 붙는 자리로 쓰이거나, 이미 놓인 소켓과 이어지기만 합니다. 바닥에서 올라갈 수 없는 자리(천장 점검 통로 등)에 씁니다."), (int)socket.use, DungeonGenLabels.SocketUseNames);
                    Bold(false);
                    if (use != (int)socket.use) SetSocket(tile, "소켓의 쓰임 제한", (t, so) => so.use = (SocketUse)use);
                }
                EditorGUILayout.Space(2f);
            }

            // 상태에 따라 켤 것
            int linked = socket.showWhenLinked != null ? socket.showWhenLinked.Count : 0;
            int blocked = socket.showWhenBlocked != null ? socket.showWhenBlocked.Count : 0;
            bool toggles = linked > 0 || blocked > 0 || socket.blockerOverride != null;
            string toggleSummary = toggles
                ? $"이어지면 {linked}개 · 막히면 {blocked}개" + (socket.blockerOverride != null ? " · 막음 프리팹 따로" : "")
                : "없음";
            if (Group("socket.toggles", "상태에 따라 켤 것", toggleSummary, toggles))
            {
                using (new EditorGUI.DisabledScope(placed))
                {
                    List<string> candidates = TileFactory.ToggleCandidates(tile);
                    DrawToggleList(tile, new GUIContent("이어졌을 때 켤 것", "이웃과 이어졌을 때 켜고, 막혔을 때 끄는 조각 안의 물체입니다."), socket.showWhenLinked, true, candidates);
                    DrawToggleList(tile, new GUIContent("막혔을 때 켤 것", "막혔을 때 켜고, 이웃과 이어졌을 때 끄는 조각 안의 물체입니다."), socket.showWhenBlocked, false, candidates);
                    Bold(socket.blockerOverride != null);
                    var blocker = (GameObject)EditorGUILayout.ObjectField(
                        new GUIContent("막음 프리팹", "이 소켓이 막혔을 때 놓을 프리팹입니다. 비워 두면 소켓 탭에서 정한 것을 씁니다."), socket.blockerOverride, typeof(GameObject), false);
                    Bold(false);
                    if (blocker != socket.blockerOverride) SetSocket(tile, "소켓의 막음 프리팹", (t, so) => so.blockerOverride = blocker);
                }
                EditorGUILayout.Space(2f);
            }
        }

        /// <summary>소켓의 상태에 따라 켤 물체의 목록 한 가지. 물체는 조각 안의 경로로 고른다 (프리팹 파일을 고칠 때도 같은 물체를 찾으려고).</summary>
        void DrawToggleList(DungeonTile tile, GUIContent title, List<GameObject> objects, bool whenLinked, List<string> candidates)
        {
            GUILayout.Label(title, EditorStyles.miniBoldLabel);
            var taken = new List<string>();
            if (objects != null)
            {
                foreach (GameObject go in objects)
                {
                    string path = go != null ? TileFactory.PathInTile(tile, go.transform) : null;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label(path ?? "(없어진 물체)", EditorStyles.miniLabel, GUILayout.MinWidth(120f));
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button(IconLabel(iconMinus, "빼기", "빼기: 이 줄을 목록에서 뺍니다."), EditorStyles.miniButton, GUILayout.Width(44f)))
                        {
                            SetSocket(tile, "켤 것 빼기", (t, so) =>
                            {
                                List<GameObject> list = whenLinked ? so.showWhenLinked : so.showWhenBlocked;
                                list.RemoveAll(g => g == null || TileFactory.PathInTile(t, g.transform) == path);
                            });
                        }
                    }
                    if (path != null) taken.Add(path);
                }
            }
            List<string> free = candidates.FindAll(c => !taken.Contains(c));
            if (free.Count == 0)
            {
                if (taken.Count == 0) GUILayout.Label("고를 물체가 없습니다. 조각 안에 물체를 먼저 만드세요.", wrapMini);
                return;
            }
            var names = new string[free.Count + 1];
            names[0] = "물체 추가…";
            for (int i = 0; i < free.Count; i++) names[i + 1] = free[i].Replace("/", " › ");
            int pick = EditorGUILayout.Popup(0, names);
            if (pick > 0)
            {
                string added = free[pick - 1];
                SetSocket(tile, "켤 것 추가", (t, so) =>
                {
                    Transform target = t.transform.Find(added);
                    if (target == null) return;
                    List<GameObject> list = whenLinked ? so.showWhenLinked : so.showWhenBlocked;
                    if (!list.Contains(target.gameObject)) list.Add(target.gameObject);
                });
            }
        }

        // ───────── 조각 설명 ─────────

        static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int cut = text.IndexOf('\n');
            return (cut >= 0 ? text.Substring(0, cut) : text).Trim();
        }

        /// <summary>
        /// 선택한 조각의 설명 칸. 적는 동안에는 저장하지 않고, 칸 밖을 누르거나 다른 조각, 다른 탭으로 가면 저장한다.
        /// 씬에 놓은 프리팹 조각에서는 고치지 못하게 한다 (그 조각 하나만 달라지는 것을 막으려고. 설명은 프리팹의 것이다).
        /// </summary>
        void DrawDescription(DungeonTile tile, DungeonTile owner, bool live)
        {
            // 누구의 설명인지는 프리팹(owner)으로 기억한다. 편집본은 고칠 때 열리고 닫혀서 기억해 둘 수 없다
            if (descriptionOwner != owner)
            {
                descriptionOwner = owner;
                descriptionText = tile.description ?? "";
                descriptionDirty = false;
            }
            else if (!descriptionDirty) descriptionText = tile.description ?? ""; // 밖에서 바뀐 것(취소 등)을 따라간다

            bool placed = live && PrefabUtility.IsPartOfPrefabInstance(tile);
            GUILayout.Label(new GUIContent("설명", "이 조각이 어떤 곳인지 적는 짧은 글입니다. 조각 표와 던전 미리보기에 보입니다. 생성 결과에는 영향이 없습니다.\n칸 밖을 누르면 조각에 들어가고, 적용해야 프리팹에 저장됩니다."), EditorStyles.miniBoldLabel);
            using (new EditorGUI.DisabledScope(placed))
            {
                GUI.SetNextControlName(DescriptionControl);
                EditorGUI.BeginChangeCheck();
                string typed = EditorGUILayout.TextArea(descriptionText, wrapArea, GUILayout.MinHeight(40f));
                if (EditorGUI.EndChangeCheck())
                {
                    descriptionText = typed.Length > TileFactory.DescriptionMaxLength ? typed.Substring(0, TileFactory.DescriptionMaxLength) : typed;
                    descriptionDirty = true;
                    RefreshUnsavedFlag();
                }
            }
            if (Event.current.type == EventType.Repaint)
                descriptionScreenRect = GUIUtility.GUIToScreenRect(GUILayoutUtility.GetLastRect());

            if (placed)
                GUILayout.Label("씬에 놓은 조각입니다. 설명은 프리팹을 열어 고치세요.", wrapMini);
            else if (descriptionDirty)
                GUILayout.Label($"적는 중 · {descriptionText.Length}/{TileFactory.DescriptionMaxLength}자", EditorStyles.miniLabel);
            else if (string.IsNullOrEmpty(descriptionText))
                GUILayout.Label("비어 있습니다. 예: 선반이 늘어선 창고 방, 2층 난간에서 아래가 보임", wrapMini);
        }

        /// <summary>
        /// 설명 칸 밖을 누르면 적던 글을 저장한다. IMGUI 는 빈 곳을 눌러도 글 칸의 포커스가 풀리지 않아서 직접 본다.
        /// 저장은 창을 그리기 전(Layout)에 한다. 그리는 도중에 프리팹을 저장하면 그리던 내용과 어긋난다.
        /// </summary>
        void HandleDescriptionEvents()
        {
            Event e = Event.current;
            if (descriptionDirty && e.type == EventType.MouseDown
                && !descriptionScreenRect.Contains(GUIUtility.GUIToScreenPoint(e.mousePosition)))
            {
                GUI.FocusControl(null);
                descriptionCommit = true;
            }
            if (descriptionCommit && e.type == EventType.Layout) CommitDescription();
        }

        /// <summary>
        /// 적던 설명을 조각에 넣는다. 표에서 고른 조각이면 편집본에 넣으므로 "적용"을 눌러야 프리팹에 적힌다.
        /// 바뀐 것이 없으면 아무 일도 하지 않는다.
        /// </summary>
        void CommitDescription()
        {
            descriptionCommit = false;
            if (!descriptionDirty) return;
            descriptionDirty = false;
            DungeonTile owner = descriptionOwner;
            if (owner == null) { RefreshUnsavedFlag(); return; }
            DungeonTile target = ForEdit(owner);
            bool draft = TileFactory.IsDraft(target);
            if (TileFactory.SetDescription(target, descriptionText))
            {
                if (draft) MarkDraftDirty();
                else paneMessage = "설명을 저장했습니다.";
            }
            descriptionText = target.description ?? "";
            RefreshUnsavedFlag();
            Repaint();
        }

        /// <summary>
        /// 조각을 고친 뒤: 한 줄 알림을 남기고 검사를 다시 한다. 고친 것이 소켓 편집본이면 저장할 변경이 생긴 것으로 적어 둔다
        /// (changed 가 false 면 바뀐 것이 없었다는 뜻이라 적지 않는다).
        /// </summary>
        void AfterEdit(DungeonTile tile, string message, bool socketsMoved, bool changed = true)
        {
            bool draft = TileFactory.IsDraft(tile);
            if (draft && changed) MarkDraftDirty();
            paneMessage = message;
            if (socketsMoved && TileFactory.CanRebuildWalls(tile)) paneMessage += " 벽의 구멍은 \"벽 다시 만들기\"로 맞출 수 있습니다.";
            ShowIssues(TileValidator.Validate(tile), tile.name + (draft ? DraftSuffix : ""));
            RefreshTileStatus();
            Repaint();
        }

        void RebuildWalls(DungeonTile tile)
        {
            if (!EditorUtility.DisplayDialog("벽을 다시 만들까요?",
                "툴이 만든 둘레 벽과 위층 소켓 앞 발판을 지우고, 지금 소켓 자리에 맞춰 다시 만듭니다.\n" +
                "그 벽을 직접 고쳤다면 고친 내용은 사라집니다. 바닥과 그 밖의 것은 그대로 둡니다.", "다시 만들기", "취소"))
                return;
            tile = ForEdit(tile);
            bool done = TileFactory.RebuildWalls(tile);
            AfterEdit(tile, done ? "벽을 다시 만들었습니다." : "벽을 다시 만들지 못했습니다.", false, done);
        }

        /// <summary>소켓 가운데가 그 벽(변)의 어디쯤인지: 서쪽(또는 남쪽) 끝이 0%, 반대쪽 끝이 100%.</summary>
        public static float RatioAlong(TileEdge edge, float along, Vector2 sizeMeters)
        {
            float length = TileFactory.EdgeLength(edge, sizeMeters);
            return length > 0.0001f ? along / length * 100f : 0f;
        }

        /// <summary>소켓의 자리를 글로: 벽, 벽의 한쪽 끝에서의 거리, 변 기준 비율, 층(바닥이 아니면).</summary>
        public static string PlaceText(TileEdge edge, float along, int level, Vector2 sizeMeters)
        {
            string from = TileFactory.AlongX(edge) ? "서쪽" : "남쪽";
            return $"{DungeonGenLabels.EdgeNames[(int)edge]} · {from} 끝에서 {along:0.##} m (변의 {RatioAlong(edge, along, sizeMeters):0.#}%)"
                + (level != 0 ? $" · 층 {level}" : "");
        }

        /// <summary>소켓의 자리를 숫자로 고치는 칸. 미리보기에서 소켓을 누르면 나온다.</summary>
        void DrawSelectedSocket(DungeonTile tile, bool live)
        {
            TileSocket[] sockets = tile.Sockets;
            DungeonGenSettings s = tile.settings != null ? tile.settings : DungeonGenProject.Settings;
            if (selectedSocket < 0 || selectedSocket >= sockets.Length || s == null) return;
            TileSocket socket = sockets[selectedSocket];

            EditorGUILayout.Space();
            bool editable = TileFactory.CanEditSocketList(tile);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("선택한 소켓", EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(!editable))
                {
                    if (GUILayout.Button(IconLabel(iconTrash, "삭제", editable ? "삭제: 이 소켓을 조각에서 지웁니다." : PlacedSocketNote), EditorStyles.miniButton, GUILayout.Width(26f)))
                    {
                        RemoveSelectedSocket(tile, live);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            GUILayout.Label(socket.name + (socket.type != null ? " · " + DungeonGenLabels.WithRole(socket.type) : ""), wrapMini);
            if (socket.type == null)
            {
                GUILayout.Label("소켓 유형이 비어 있어 옮길 수 없습니다.", wrapMini);
                return;
            }

            List<SocketType> usable = UsableSockets(tile);
            bool isVertical = TileFactory.IsVertical(tile, socket);
            // 벽 소켓은 벽 소켓으로, 바닥·천장 소켓은 바닥·천장 소켓으로만 바꾼다
            if (usable.Contains(socket.type)) usable = usable.FindAll(t => t.IsVertical == socket.type.IsVertical);
            int typeAt = usable.IndexOf(socket.type);
            if (typeAt < 0)
            {
                ZoneDefinition foreign = GroupOf(socket.type);
                if (foreign != null && foreign != tile.zone)
                    GUILayout.Label($"구역 \"{foreign.Label}\" 그룹의 소켓입니다. 이 구역에서는 공통 소켓과 이 구역 그룹의 소켓을 씁니다.", wrapMini);
            }
            if (editable && typeAt >= 0 && usable.Count > 1)
            {
                var typeNames = new string[usable.Count];
                for (int i = 0; i < typeNames.Length; i++) typeNames[i] = DungeonGenLabels.WithRole(usable[i]);
                int picked = EditorGUILayout.Popup(new GUIContent("소켓", "역할(연결, 출입, 겸용)은 소켓 탭에서 소켓을 만들 때 정합니다."), typeAt, typeNames);
                if (picked != typeAt)
                {
                    DungeonTile target = ForEdit(tile);
                    if (TileFactory.ChangeSocketType(target, selectedSocket, usable[picked]))
                        FinishSocketEdit(target, live, $"소켓을 바꿨습니다: {usable[picked].Label}.");
                    else
                        paneMessage = $"{usable[picked].Label}: 옆 소켓과 겹쳐 바꾸지 않았습니다.";
                    GUIUtility.ExitGUI();
                }
            }

            if (isVertical)
            {
                DrawSelectedVertical(tile, live, socket, s);
                DrawSocketValues(tile, live, socket, usable);
                return;
            }

            Vector2 size = tile.SizeMeters;
            bool onWall = TileFactory.TryReadPlace(tile, socket, s.levelHeight, out TileEdge edge, out float along, out int level);
            if (!onWall)
            {
                Vector3 p = tile.transform.InverseTransformPoint(socket.transform.position);
                edge = TileFactory.NearestEdge(p, size);
                along = TileFactory.AlongX(edge) ? p.x : p.z;
                GUILayout.Label("벽을 똑바로 보고 있지 않습니다. 아래 값을 고치거나 끌어서 벽에 붙이세요.", wrapMini);
            }

            if (Group("socket.place", "자리", PlaceText(edge, along, level, size), false, true))
            {
                EditorGUI.BeginChangeCheck();
                var newEdge = (TileEdge)EditorGUILayout.Popup(new GUIContent("벽", "소켓이 놓인 벽입니다. 그림의 위쪽이 북쪽입니다."), (int)edge, DungeonGenLabels.EdgeNames);
                float newAlong = EditorGUILayout.DelayedFloatField(
                    new GUIContent(TileFactory.AlongX(newEdge) ? "서쪽 끝에서 (m)" : "남쪽 끝에서 (m)", $"벽의 한쪽 끝에서 소켓 가운데까지의 거리입니다. {s.SocketUnit:0.##} m 간격으로 맞춰집니다."), along);
                int newLevel = Mathf.Max(0, EditorGUILayout.DelayedIntField(new GUIContent("층", "조각 안에서 몇 층째 높이인지입니다. 0이 바닥입니다."), level));
                bool changed = EditorGUI.EndChangeCheck();

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent("칸 가운데로", "가장 가까운 칸 변의 가운데로 옮깁니다. 가운데에 있는 소켓은 어느 조각과도 만납니다.")))
                    {
                        int cells = TileFactory.EdgeCells(newEdge, tile.footprint);
                        newAlong = (Mathf.Clamp(Mathf.FloorToInt(newAlong / s.cellSize), 0, cells - 1) + 0.5f) * s.cellSize;
                        changed = true;
                    }
                    if (live && GUILayout.Button(new GUIContent("씬에서 선택", "씬이나 프리팹 편집 화면에서 이 소켓을 선택합니다.")))
                        Selection.activeGameObject = socket.gameObject;
                }

                if (changed)
                {
                    DungeonTile target = ForEdit(tile);
                    if (TileFactory.MoveSocket(target, selectedSocket, newEdge, newAlong, newLevel))
                    {
                        TileSocket moved = target.Sockets[selectedSocket];
                        TileFactory.TryReadPlace(target, moved, s.levelHeight, out edge, out along, out level);
                        AfterEdit(target, $"소켓을 옮겼습니다: {PlaceText(edge, along, level, size)}.", true);
                    }
                    else
                        paneMessage = TileFactory.LevelInRange(tile, newLevel)
                            ? "그 자리에는 다른 소켓이 있어 옮기지 않았습니다."
                            : $"{tile.levels}층짜리 조각이라 소켓은 층 0~{tile.levels - 1}에 놓습니다. 더 위에 놓으려면 층 수를 늘리세요.";
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.Space(2f);
            }
            DrawSocketValues(tile, live, socket, usable);
        }

        /// <summary>바닥·천장 소켓의 자리를 글로: 면(바닥, 천장)과 칸. 칸은 서쪽과 남쪽에서 1부터 센다.</summary>
        public static string VerticalPlaceText(Vector2Int cell, bool up)
            => $"{VerticalSideNames[up ? 1 : 0]} · 칸 (서쪽에서 {cell.x + 1}, 남쪽에서 {cell.y + 1})";

        /// <summary>선택한 바닥·천장 소켓의 자리(면, 칸)와 "내려가기만"을 고치는 칸.</summary>
        void DrawSelectedVertical(DungeonTile tile, bool live, TileSocket socket, DungeonGenSettings s)
        {
            if (socket.type == null || !socket.type.IsVertical)
            {
                GUILayout.Label("벽 소켓이 위나 아래를 보고 있습니다. 지우고 벽에 다시 놓으세요.", wrapMini);
                return;
            }
            bool straight = TileFactory.TryReadVertical(tile, socket, s, out Vector2Int cell, out bool up, out _);
            if (!straight) GUILayout.Label("아래나 위를 똑바로 보고 있지 않습니다. \"소켓 자리 맞추기\"를 누르세요.", wrapMini);
            bool placed = live && PrefabUtility.IsPartOfPrefabInstance(tile);
            if (Group("socket.place", "자리", VerticalPlaceText(cell, up) + (socket.oneWay ? " · 내려가기만" : ""), socket.oneWay, true))
            {
                EditorGUI.BeginChangeCheck();
                bool newUp = EditorGUILayout.Popup(new GUIContent("면", "바닥: 아래 조각의 천장 소켓과 만납니다. 천장: 위 조각의 바닥 소켓과 만납니다."), up ? 1 : 0, VerticalSideNames) == 1;
                int newX = Mathf.Clamp(EditorGUILayout.DelayedIntField(new GUIContent("칸 (서쪽에서)", "서쪽 끝 칸이 1입니다."), cell.x + 1), 1, Mathf.Max(1, tile.footprint.x)) - 1;
                int newZ = Mathf.Clamp(EditorGUILayout.DelayedIntField(new GUIContent("칸 (남쪽에서)", "남쪽 끝 칸이 1입니다."), cell.y + 1), 1, Mathf.Max(1, tile.footprint.y)) - 1;
                if (EditorGUI.EndChangeCheck() && (newUp != up || newX != cell.x || newZ != cell.y))
                {
                    var to = new Vector2Int(newX, newZ);
                    DungeonTile target = ForEdit(tile);
                    if (TileFactory.MoveVerticalSocket(target, selectedSocket, to, newUp))
                        AfterEdit(target, $"소켓을 옮겼습니다: {VerticalPlaceText(to, newUp)}.", true);
                    else
                        paneMessage = "그 자리에는 다른 바닥·천장 소켓이 있어 옮기지 않았습니다.";
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUI.DisabledScope(placed))
                {
                    Bold(socket.oneWay);
                    bool oneWay = EditorGUILayout.Toggle(new GUIContent("내려가기만",
                        "켜면 위에서 아래로만 지나갑니다 (떨어지는 구멍). 끄면 오갈 수 있습니다 (사다리나 계단은 조각에 직접 만듭니다). 만나는 두 소켓 가운데 한쪽만 켜도 한 방향이 됩니다. " +
                        "한 방향으로만 들어가는 구역은 돌아올 길이 따로 있어야 던전이 만들어집니다."), socket.oneWay);
                    Bold(false);
                    if (oneWay != socket.oneWay) SetSocket(tile, "내려가기만", (t, so) => so.oneWay = oneWay);
                }
                if (live && GUILayout.Button(new GUIContent("씬에서 선택", "씬이나 프리팹 편집 화면에서 이 소켓을 선택합니다.")))
                    Selection.activeGameObject = socket.gameObject;
                EditorGUILayout.Space(2f);
            }
        }

        const string PlacedSocketNote = "씬에 놓은 조각입니다. 소켓을 추가하거나 지우려면 프리팹을 여세요.";

        /// <summary>조각에 놓을 수 있는 소켓 유형 (소켓 프리팹이 있는 것). 소켓 탭의 순서다.</summary>
        /// <summary>조각에서 고를 수 있는 소켓: 공통 소켓과 그 조각이 속한 구역 그룹의 소켓.</summary>
        List<SocketType> UsableSockets(DungeonTile tile)
        {
            ZoneDefinition tileZone = tile != null ? tile.zone : null;
            return sockets.FindAll(t =>
            {
                if (t == null || t.socketPrefab == null) return false;
                ZoneDefinition g = GroupOf(t);
                return g == null || g == tileZone;
            });
        }

        /// <summary>소켓을 더하거나 지우거나 바꾼 뒤: 씬의 선택을 맞추고 알림과 검사를 갱신한다.</summary>
        void FinishSocketEdit(DungeonTile tile, bool live, string message)
        {
            if (live)
            {
                TileSocket[] all = tile.Sockets;
                Selection.activeGameObject = selectedSocket >= 0 && selectedSocket < all.Length ? all[selectedSocket].gameObject : tile.gameObject;
            }
            if (selectedSocket >= 0) rightTab = 1;
            AfterEdit(tile, message, true);
        }

        void RemoveSelectedSocket(DungeonTile tile, bool live)
        {
            tile = ForEdit(tile);
            if (TileFactory.RemoveSocket(tile, selectedSocket))
            {
                selectedSocket = -1;
                FinishSocketEdit(tile, live, "소켓을 지웠습니다.");
            }
            else
                paneMessage = "조각이 품은 다른 프리팹 안의 소켓이라 지울 수 없습니다.";
        }

        /// <summary>
        /// index 번째 소켓을 다음(dir 1) 또는 이전(dir -1) 유형으로 바꾼다. 조각을 만들 때의 그림과 같은 순서다:
        /// 첫 유형, …, 마지막 유형, 그 다음은 없음(지움). 너비 때문에 옆 소켓과 겹치는 유형은 건너뛴다.
        /// </summary>
        void CycleSocket(DungeonTile tile, bool live, int index, int dir)
        {
            if (!TileFactory.CanEditSocketList(tile)) { paneMessage = PlacedSocketNote; return; }
            List<SocketType> usable = UsableSockets(tile);
            tile = ForEdit(tile);
            TileSocket[] all = tile.Sockets;
            if (index < 0 || index >= all.Length) return;
            bool vertical = TileFactory.IsVertical(tile, all[index]);
            usable = usable.FindAll(t => t.IsVertical == vertical);
            int n = usable.Count;
            int at = usable.IndexOf(all[index].type);
            int start = at < 0 ? n : at, p = start;
            string skipped = "";
            for (int step = 0; step <= n; step++)
            {
                p = (p + dir + n + 1) % (n + 1);
                if (p == start) break; // 한 바퀴 돌았다
                if (p == n)
                {
                    if (TileFactory.RemoveSocket(tile, index))
                    {
                        selectedSocket = -1;
                        FinishSocketEdit(tile, live, "소켓을 지웠습니다." + skipped);
                    }
                    else
                        paneMessage = "조각이 품은 다른 프리팹 안의 소켓이라 바꾸거나 지울 수 없습니다.";
                    return;
                }
                if (TileFactory.ChangeSocketType(tile, index, usable[p]))
                {
                    selectedSocket = index;
                    FinishSocketEdit(tile, live, $"소켓을 바꿨습니다: {usable[p].Label}." + skipped);
                    return;
                }
                skipped += (skipped.Length == 0 ? " 옆 소켓과 겹쳐 건너뜀: " : ", ") + usable[p].Label;
            }
            paneMessage = "이 자리에 들어가는 다른 소켓이 없습니다.";
        }

        /// <summary>빈 자리에 소켓을 더한다. dir 1 이면 첫 유형부터, -1 이면 마지막 유형부터 들어가는 것을 찾는다. 층은 그림에서 보고 있는 층이다.</summary>
        void AddSocketAtSlot(DungeonTile tile, bool live, TileEdge edge, float along, int dir)
        {
            List<SocketType> usable = UsableSockets(tile).FindAll(t => !t.IsVertical);
            if (usable.Count == 0) { paneMessage = "추가할 소켓이 없습니다. 소켓 탭에서 먼저 만드세요."; return; }
            tile = ForEdit(tile);
            string skipped = "";
            for (int k = 0; k < usable.Count; k++)
            {
                SocketType type = usable[dir > 0 ? k : usable.Count - 1 - k];
                int added = TileFactory.AddSocketAt(tile, type, edge, along, diagramLevel);
                if (added >= 0)
                {
                    selectedSocket = added;
                    FinishSocketEdit(tile, live, $"소켓을 추가했습니다: {type.Label}." + skipped);
                    return;
                }
                skipped += (skipped.Length == 0 ? " 옆 소켓과 겹쳐 건너뜀: " : ", ") + type.Label;
            }
            paneMessage = "이 자리에는 소켓이 들어가지 않습니다. 옆 소켓과 겹칩니다.";
        }

        /// <summary>빈 칸에 바닥·천장 소켓을 더한다. dir 1 이면 첫 유형부터, -1 이면 마지막 유형부터 들어가는 것을 찾는다.</summary>
        void AddVerticalAtSlot(DungeonTile tile, bool live, Vector2Int cell, bool up, int dir)
        {
            List<SocketType> usable = UsableSockets(tile).FindAll(t => t.IsVertical);
            if (usable.Count == 0) { paneMessage = "추가할 바닥·천장 소켓이 없습니다. 소켓 탭에서 붙는 면을 \"바닥·천장\"으로 만드세요."; return; }
            tile = ForEdit(tile);
            for (int k = 0; k < usable.Count; k++)
            {
                SocketType type = usable[dir > 0 ? k : usable.Count - 1 - k];
                int added = TileFactory.AddVerticalSocket(tile, type, cell, up);
                if (added < 0) continue;
                selectedSocket = added;
                FinishSocketEdit(tile, live, $"소켓을 추가했습니다: {type.Label} ({VerticalPlaceText(cell, up)}). \"벽 다시 만들기\"를 누르면 구멍이 뚫립니다.");
                return;
            }
            paneMessage = tile.IsOldFormat ? "옛 형식의 조각입니다. 먼저 조각 형식을 갱신하세요." : "이 칸에는 바닥·천장 소켓이 들어가지 않습니다. 구멍이 칸보다 크거나 이미 소켓이 있습니다.";
        }

        /// <summary>바닥·천장 소켓의 면을 바꾼다: 바닥이면 천장으로, 천장이면 바닥으로.</summary>
        void FlipVerticalSocket(DungeonTile tile, int index, DungeonGenSettings s)
        {
            tile = ForEdit(tile);
            TileSocket[] all = tile.Sockets;
            if (index < 0 || index >= all.Length || all[index].type == null || !all[index].type.IsVertical) return;
            TileFactory.TryReadVertical(tile, all[index], s, out Vector2Int cell, out bool up, out _);
            if (TileFactory.MoveVerticalSocket(tile, index, cell, !up))
                AfterEdit(tile, $"소켓의 면을 바꿨습니다: {VerticalPlaceText(cell, !up)}.", true);
            else
                paneMessage = $"같은 칸의 {VerticalSideNames[up ? 0 : 1]}에 다른 소켓이 있어 바꾸지 않았습니다.";
        }

        /// <summary>소켓을 한 층 위로 올린다. 조각의 맨 위층 다음은 바닥이다. 조각을 만들 때의 그림과 같다.</summary>
        void RaiseSocketLevel(DungeonTile tile, int index, DungeonGenSettings s)
        {
            tile = ForEdit(tile);
            TileSocket[] all = tile.Sockets;
            if (index < 0 || index >= all.Length || all[index].type == null) return;
            if (!TileFactory.TryReadPlace(tile, all[index], s.levelHeight, out TileEdge edge, out float along, out int level))
            {
                paneMessage = "벽을 똑바로 보고 있지 않은 소켓입니다. 먼저 끌어서 벽에 붙이세요.";
                return;
            }
            int count = tile.IsOldFormat ? 4 : Mathf.Max(1, tile.levels);
            if (count == 1)
            {
                paneMessage = "한 층짜리 조각입니다. 소켓을 위층에 놓으려면 층 수를 먼저 늘리세요.";
                return;
            }
            int raised = (Mathf.Max(0, level) + 1) % count;
            bool raisedNow = TileFactory.MoveSocket(tile, index, edge, along, raised);
            if (raisedNow)
            {
                diagramLevel = raised; // 옮긴 소켓이 있는 층을 보여 준다
                levelSyncedSocket = selectedSocket;
            }
            if (raisedNow)
                AfterEdit(tile, $"소켓의 층을 바꿨습니다: {PlaceText(edge, along, raised, tile.SizeMeters)}.", true);
            else
                paneMessage = $"층 {raised}의 같은 자리에 다른 소켓이 있어 바꾸지 않았습니다.";
        }

        void DrawAddSocket(DungeonTile tile)
        {
            EditorGUILayout.Space();
            if (!Group("tile.addsocket", "소켓 추가", "벽과 층을 골라 놓기", false)) return;
            List<SocketType> everything = UsableSockets(tile);
            List<SocketType> usable = everything.FindAll(t => !t.IsVertical);
            List<SocketType> vertical = everything.FindAll(t => t.IsVertical);
            if (vertical.Count > 0) DrawAddVertical(tile, vertical);
            if (usable.Count == 0)
            {
                if (vertical.Count == 0) GUILayout.Label("추가할 소켓이 없습니다. 소켓 탭에서 먼저 만드세요.", wrapMini);
                return;
            }
            var names = new string[usable.Count];
            for (int i = 0; i < names.Length; i++) names[i] = DungeonGenLabels.WithRole(usable[i]);
            addType = EditorGUILayout.Popup(new GUIContent("소켓", "놓을 소켓입니다. 공통 소켓과 이 구역 그룹의 소켓에서 고릅니다."), Mathf.Clamp(addType, 0, names.Length - 1), names);
            addEdge = (TileEdge)EditorGUILayout.Popup(new GUIContent("벽", "소켓을 놓을 벽입니다. 그림의 위쪽이 북쪽입니다."), (int)addEdge, DungeonGenLabels.EdgeNames);
            int topLevel = tile.IsOldFormat ? TileFactory.MaxLevels - 1 : Mathf.Max(0, tile.levels - 1);
            addLevel = Mathf.Clamp(EditorGUILayout.IntField(new GUIContent("층", $"조각 안에서 몇 층째 높이인지입니다. 0이 바닥입니다. 이 조각은 층 {topLevel}까지 놓을 수 있습니다."), addLevel), 0, topLevel);
            if (GUILayout.Button(new GUIContent("소켓 추가", "그 벽의 빈 자리 중 가운데에 가장 가까운 곳에 놓습니다. 놓은 뒤 끌어서 옮기세요.")))
            {
                DungeonTile target = ForEdit(tile);
                int added = TileFactory.AddSocket(target, usable[addType], addEdge, addLevel);
                if (added >= 0)
                {
                    selectedSocket = added;
                    AfterEdit(target, "소켓을 추가했습니다. 끌어서 자리를 잡으세요.", true);
                }
                else
                    paneMessage = "이 벽에는 빈 자리가 없습니다.";
                GUIUtility.ExitGUI();
            }
        }

        /// <summary>"소켓 추가" 묶음 안의 바닥·천장 소켓 줄: 소켓, 면, 칸을 골라 놓는다.</summary>
        void DrawAddVertical(DungeonTile tile, List<SocketType> vertical)
        {
            var names = new string[vertical.Count];
            for (int i = 0; i < names.Length; i++) names[i] = DungeonGenLabels.WithRole(vertical[i]);
            addVerticalType = EditorGUILayout.Popup(new GUIContent("바닥·천장 소켓", "칸의 가운데에서 바로 아래나 위의 조각과 만나는 소켓입니다."), Mathf.Clamp(addVerticalType, 0, names.Length - 1), names);
            addFace = EditorGUILayout.Popup(new GUIContent("면", "바닥: 아래 조각의 천장 소켓과 만납니다. 천장: 위 조각의 바닥 소켓과 만납니다."), Mathf.Clamp(addFace, 0, 1), VerticalSideNames);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(new GUIContent("칸", "서쪽에서 몇 번째, 남쪽에서 몇 번째 칸인지입니다. 1부터 셉니다."));
                addCellX = Mathf.Clamp(EditorGUILayout.IntField(addCellX, GUILayout.Width(40f)), 1, Mathf.Max(1, tile.footprint.x));
                addCellZ = Mathf.Clamp(EditorGUILayout.IntField(addCellZ, GUILayout.Width(40f)), 1, Mathf.Max(1, tile.footprint.y));
                GUILayout.Label("서쪽에서 · 남쪽에서", EditorStyles.miniLabel);
            }
            if (GUILayout.Button(new GUIContent("바닥·천장 소켓 추가", "그 칸의 가운데에 놓습니다. \"벽 다시 만들기\"를 누르면 바닥이나 천장에 구멍이 뚫립니다.")))
            {
                var cell = new Vector2Int(addCellX - 1, addCellZ - 1);
                bool up = addFace == 1;
                DungeonTile target = ForEdit(tile);
                int added = TileFactory.AddVerticalSocket(target, vertical[addVerticalType], cell, up);
                if (added >= 0)
                {
                    selectedSocket = added;
                    AfterEdit(target, $"소켓을 추가했습니다: {VerticalPlaceText(cell, up)}. \"벽 다시 만들기\"를 누르면 구멍이 뚫립니다.", true);
                }
                else
                    paneMessage = tile.IsOldFormat ? "옛 형식의 조각입니다. 먼저 조각 형식을 갱신하세요."
                        : "그 칸에는 놓을 수 없습니다. 이미 바닥·천장 소켓이 있거나 구멍이 칸보다 큽니다.";
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.Space(4f);
        }

        /// <summary>소켓이 조각의 몇 층에 있는지 (0 이 바닥). 바닥 소켓은 맨 아래층, 천장 소켓은 맨 위층으로 본다.</summary>
        static int SocketLevel(DungeonTile tile, TileSocket socket, DungeonGenSettings s, int levelCount)
        {
            if (s == null || socket == null) return 0;
            if (TileFactory.IsVertical(tile, socket))
            {
                TileFactory.TryReadVertical(tile, socket, s, out _, out bool up, out _);
                return up ? levelCount - 1 : 0;
            }
            Vector3 local = tile.transform.InverseTransformPoint(socket.transform.position);
            return Mathf.Clamp(Mathf.RoundToInt(local.y / Mathf.Max(0.01f, s.levelHeight)), 0, levelCount - 1);
        }

        /// <summary>조각 그림 옆의 층 넘기기: 위층, 지금 층, 아래층 (복층 조각에서만 나온다).</summary>
        void DrawLevelPager(int levelCount)
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(40f)))
            {
                GUILayout.FlexibleSpace();
                int picked = diagramLevel;
                using (new EditorGUI.DisabledScope(diagramLevel >= levelCount - 1))
                    if (GUILayout.Button(new GUIContent("▲", "위층의 소켓을 봅니다."), EditorStyles.miniButton)) picked = diagramLevel + 1;
                var center = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter };
                GUILayout.Label(new GUIContent($"층 {diagramLevel}", $"지금 보는 층입니다. 이 조각은 {levelCount}층짜리이고, 층 0이 바닥입니다 (층 0~{levelCount - 1}).\n빈 자리를 누르면 이 층에 소켓이 생깁니다."), center);
                using (new EditorGUI.DisabledScope(diagramLevel <= 0))
                    if (GUILayout.Button(new GUIContent("▼", "아래층의 소켓을 봅니다."), EditorStyles.miniButton)) picked = diagramLevel - 1;
                GUILayout.FlexibleSpace();
                if (picked != diagramLevel)
                {
                    diagramLevel = picked;
                    // 다른 층의 소켓을 선택한 채로 두지 않는다 (보이지 않는 소켓을 고치게 되므로)
                    selectedSocket = -1;
                    levelSyncedSocket = -1;
                    DropTextFocus();
                    Repaint();
                }
            }
        }

        /// <summary>
        /// 조각을 위에서 본 모습: 칸, 소켓(색 막대), 플레이어 시작 표식. 소켓을 누르면 선택되고, 끌면 벽을 따라 옮겨진다.
        /// 끄는 동안 자리는 눈금에 맞춰지고 벽 밖으로 나가지 않는다. 놓을 때 한 번에 조각에 반영한다.
        /// 조각을 만들 때의 그림처럼 여기서 소켓을 더하고 바꾸고 지운다: 빈 자리(칸 변의 가운데)를 누르면 소켓이 생기고,
        /// 선택한 소켓을 다시 누르면 다음 유형, 오른쪽 버튼으로 누르면 이전 유형이 되며, 끝을 넘으면 지워진다. Shift+클릭은 층 바꾸기.
        /// 처음 누를 때는 선택만 하고 그림 아래에 그 소켓의 정보가 나온다. 바꾸기와 끌기는 정보가 나온(선택한) 소켓에서만 된다 (PM 2026-12-12).
        /// 끄는 동안 그림과 아래 글에 자리와 변 기준 비율이 실시간으로 나온다.
        /// 표에서 고른 조각(프리팹 파일)이면 고친 것은 편집본에 들어가고 "저장"을 눌러야 파일에 적힌다 (<see cref="ForEdit"/>).
        /// </summary>
        void DrawTileDiagram(DungeonTile tile, bool live)
        {
            Vector2 size = tile.SizeMeters;
            if (size.x <= 0f || size.y <= 0f) return;
            DungeonGenSettings s = tile.settings != null ? tile.settings : DungeonGenProject.Settings;
            // 복층 조각은 한 층씩 본다 (PM 2026-12-14). 선택한 소켓이 바뀌면 그 소켓이 있는 층을 보여 준다
            int levelCount = s != null ? Mathf.Max(1, TileFactory.LevelsOf(tile, s)) : 1;
            diagramLevel = Mathf.Clamp(diagramLevel, 0, levelCount - 1);
            if (selectedSocket != levelSyncedSocket)
            {
                levelSyncedSocket = selectedSocket;
                TileSocket[] every = tile.Sockets;
                if (selectedSocket >= 0 && selectedSocket < every.Length && every[selectedSocket].type != null)
                    diagramLevel = SocketLevel(tile, every[selectedSocket], s, levelCount);
            }
            const float pad = 20f;
            Rect area;
            using (new EditorGUILayout.HorizontalScope())
            {
                area = GUILayoutUtility.GetRect(270f, 210f, GUILayout.ExpandWidth(false));
                if (levelCount > 1) DrawLevelPager(levelCount);
            }
            float ppm = Mathf.Min((area.width - pad * 2f) / size.x, (area.height - pad * 2f) / size.y);
            float w = size.x * ppm, d = size.y * ppm;
            float x0 = area.x + (area.width - w) * 0.5f, y0 = area.y + (area.height - d) * 0.5f;
            float cell = tile.CellSize * ppm;

            Rect Bar(float px, float pz, bool alongX, float width)
            {
                float len = Mathf.Max(6f, width * ppm);
                float sx = x0 + px * ppm, sy = y0 + (size.y - pz) * ppm;
                return alongX ? new Rect(sx - len * 0.5f, sy - 4f, len, 8f) : new Rect(sx - 4f, sy - len * 0.5f, 8f, len);
            }

            // 바닥·천장 소켓의 네모: 칸의 가운데에서 바닥 소켓은 왼쪽 아래로, 천장 소켓은 오른쪽 위로 조금 비켜 그린다 (한 칸에 둘 다 있을 수 있다)
            Rect CellMark(Vector2Int c, bool up)
            {
                float side = Mathf.Clamp(cell * 0.3f, 10f, 22f), shift = side * 0.45f;
                float cx = x0 + (c.x + 0.5f) * cell + (up ? shift : -shift);
                float cy = y0 + d - (c.y + 0.5f) * cell + (up ? -shift : shift);
                return new Rect(cx - side * 0.5f, cy - side * 0.5f, side, side);
            }

            TileSocket[] sockets = tile.Sockets;
            var bars = new Rect[sockets.Length];
            var local = new Vector3[sockets.Length];
            var vertical = new bool[sockets.Length];
            var markCells = new Vector2Int[sockets.Length];
            var ups = new bool[sockets.Length];
            for (int i = 0; i < sockets.Length; i++)
            {
                if (sockets[i].type == null) continue;
                local[i] = tile.transform.InverseTransformPoint(sockets[i].transform.position);
                Vector3 f = tile.transform.InverseTransformDirection(sockets[i].transform.forward);
                vertical[i] = s != null && TileFactory.IsVertical(tile, sockets[i]);
                if (vertical[i])
                {
                    TileFactory.TryReadVertical(tile, sockets[i], s, out markCells[i], out ups[i], out _);
                    bars[i] = CellMark(markCells[i], ups[i]);
                    continue;
                }
                bars[i] = Bar(local[i].x, local[i].z, Mathf.Abs(f.z) > Mathf.Abs(f.x), sockets[i].type.width);
            }
            // 지금 보는 층의 소켓만 그리고 누를 수 있다. 다른 층의 소켓은 그림 밖으로 치워 둔다
            var visible = new bool[sockets.Length];
            for (int i = 0; i < sockets.Length; i++)
            {
                visible[i] = sockets[i].type != null && (levelCount <= 1 || SocketLevel(tile, sockets[i], s, levelCount) == diagramLevel);
                if (!visible[i]) bars[i] = new Rect(-10000f, -10000f, 0f, 0f);
            }

            // 소켓이 없는 칸 변의 가운데. 씬에 놓은 조각에서는 소켓을 더하거나 지우지 않으므로 보여 주지 않는다
            bool editable = s != null && TileFactory.CanEditSocketList(tile);
            emptySlots.Clear();
            if (editable)
            {
                for (int edgeIndex = 0; edgeIndex < 4; edgeIndex++)
                {
                    var edge = (TileEdge)edgeIndex;
                    int cells = TileFactory.EdgeCells(edge, tile.footprint);
                    for (int i = 0; i < cells; i++)
                    {
                        float along = (i + 0.5f) * s.cellSize;
                        if (TileFactory.OverlapsOther(tile, -1, edge, along, diagramLevel, 0.2f)) continue;
                        Vector3 p = TileFactory.EdgePoint(edge, along, 0f, 0f, size);
                        emptySlots.Add(new EmptySlot { edge = edge, along = along, rect = new Rect(x0 + p.x * ppm - 4f, y0 + (size.y - p.z) * ppm - 4f, 8f, 8f) });
                    }
                }
                // 바닥·천장 소켓의 빈 자리: 이 조각에서 고를 수 있는 바닥·천장 소켓이 있을 때만 보여 준다 (벽 자리의 뒤에 둔다)
                if (!tile.IsOldFormat && UsableSockets(tile).Exists(t => t.IsVertical))
                {
                    for (int cx = 0; cx < tile.footprint.x; cx++)
                        for (int cz = 0; cz < tile.footprint.y; cz++)
                            for (int side = 0; side < 2; side++)
                            {
                                // 바닥 소켓은 맨 아래층, 천장 소켓은 맨 위층을 볼 때만 놓는다
                                if (side == 0 ? diagramLevel != 0 : diagramLevel != levelCount - 1) continue;
                                var c = new Vector2Int(cx, cz);
                                if (TileFactory.VerticalTaken(tile, -1, c, side == 1)) continue;
                                Vector2 center = CellMark(c, side == 1).center;
                                emptySlots.Add(new EmptySlot { vertical = true, cell = c, up = side == 1, rect = new Rect(center.x - 4f, center.y - 4f, 8f, 8f) });
                            }
                }
            }

            // 씬에서 소켓을 골랐으면 여기서도 그 소켓을 선택한 것으로 본다
            if (live && dragSocket < 0 && Selection.activeGameObject != null)
            {
                for (int i = 0; i < sockets.Length; i++)
                    if (Selection.activeGameObject.transform.IsChildOf(sockets[i].transform)) { selectedSocket = i; break; }
            }
            if (selectedSocket >= sockets.Length) selectedSocket = -1;

            // ── 누르기, 끌기, 놓기
            int id = GUIUtility.GetControlID(DiagramHash, FocusType.Passive, area);
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if ((e.button != 0 && e.button != 1) || !area.Contains(e.mousePosition)) break;
                    {
                        int hit = -1;
                        float best = float.MaxValue;
                        for (int i = 0; i < sockets.Length; i++)
                        {
                            if (!visible[i]) continue;
                            Rect grown = new Rect(bars[i].x - 5f, bars[i].y - 5f, bars[i].width + 10f, bars[i].height + 10f);
                            float distance = (bars[i].center - e.mousePosition).sqrMagnitude;
                            if (grown.Contains(e.mousePosition) && distance < best) { hit = i; best = distance; }
                        }
                        // 빈 자리도 함께 견준다: 작은 그림에서는 같은 칸의 바닥 네모와 천장 자리가 가까워서, 더 가까운 쪽을 누른 것으로 본다
                        int slot = -1;
                        for (int i = 0; i < emptySlots.Count; i++)
                        {
                            Rect r = emptySlots[i].rect;
                            Rect grown = new Rect(r.x - 4f, r.y - 4f, r.width + 8f, r.height + 8f);
                            float distance = (r.center - e.mousePosition).sqrMagnitude;
                            if (grown.Contains(e.mousePosition) && distance < best) { slot = i; best = distance; }
                        }
                        if (slot >= 0) hit = -1;
                        bool left = e.button == 0, shift = e.shift;
                        bool wasSelected = hit >= 0 && hit == selectedSocket;
                        selectedSocket = hit;
                        levelSyncedSocket = hit; // 보이는 층에서 눌렀으니 층을 옮기지 않는다
                        if (hit >= 0) rightTab = 1; // 누른 소켓의 정보가 있는 탭을 보여 준다
                        dragSocket = -1;
                        clickCycles = false;
                        if (live) Selection.activeGameObject = hit >= 0 ? sockets[hit].gameObject : tile.gameObject;
                        GUI.FocusControl(null);
                        e.Use();
                        Repaint();

                        if (hit >= 0 && s != null && left && shift)
                        {
                            if (vertical[hit]) FlipVerticalSocket(tile, hit, s);
                            else RaiseSocketLevel(tile, hit, s);
                            GUIUtility.ExitGUI();
                        }
                        else if (hit >= 0 && s != null && left && wasSelected)
                        {
                            // 정보가 나와 있던(선택한) 소켓만 끌거나 바꾼다. 끌지 않고 놓으면 다음 소켓으로 바꾼다.
                            // 선택하지 않은 소켓은 처음 누를 때 선택만 한다 (정보를 보려고 눌렀다가 바뀌거나 옮겨지지 않게)
                            dragSocket = hit;
                            dragMoved = dragBlocked = false;
                            clickCycles = true;
                            dragLevel = Mathf.RoundToInt(local[hit].y / s.levelHeight);
                            dragEdge = TileFactory.NearestEdge(local[hit], size);
                            dragAlong = TileFactory.AlongX(dragEdge) ? local[hit].x : local[hit].z;
                            dragVertical = vertical[hit];
                            dragCell = markCells[hit];
                            dragUp = ups[hit];
                            GUIUtility.hotControl = id;
                        }
                        else if (hit >= 0 && !left && wasSelected)
                        {
                            CycleSocket(tile, live, hit, -1);
                            GUIUtility.ExitGUI();
                        }
                        else if (slot >= 0)
                        {
                            if (emptySlots[slot].vertical) AddVerticalAtSlot(tile, live, emptySlots[slot].cell, emptySlots[slot].up, left ? 1 : -1);
                            else AddSocketAtSlot(tile, live, emptySlots[slot].edge, emptySlots[slot].along, left ? 1 : -1);
                            GUIUtility.ExitGUI();
                        }
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id || dragSocket < 0 || dragSocket >= sockets.Length) break;
                    {
                        TileSocket socket = sockets[dragSocket];
                        var point = new Vector3((e.mousePosition.x - x0) / ppm, 0f, size.y - (e.mousePosition.y - y0) / ppm);
                        if (dragVertical)
                        {
                            // 바닥·천장 소켓은 칸에서 칸으로 옮긴다 (면은 그대로)
                            var to = new Vector2Int(
                                Mathf.Clamp(Mathf.FloorToInt(point.x / s.cellSize), 0, tile.footprint.x - 1),
                                Mathf.Clamp(Mathf.FloorToInt(point.z / s.cellSize), 0, tile.footprint.y - 1));
                            dragCell = to;
                            dragMoved = to != markCells[dragSocket];
                            dragBlocked = dragMoved && TileFactory.VerticalTaken(tile, dragSocket, to, dragUp);
                            e.Use();
                            Repaint();
                            break;
                        }
                        TileEdge edge = TileFactory.NearestEdge(point, size);
                        float along = TileFactory.SnapAlong(TileFactory.AlongX(edge) ? point.x : point.z, socket.type.width,
                            TileFactory.EdgeLength(edge, size), s.SocketUnit, s.wallThickness);
                        bool onWall = TileFactory.TryReadPlace(tile, socket, s.levelHeight, out TileEdge fromEdge, out float fromAlong, out _);
                        dragEdge = edge;
                        dragAlong = along;
                        dragMoved = !onWall || edge != fromEdge || Mathf.Abs(along - fromAlong) > 0.001f;
                        dragBlocked = TileFactory.OverlapsOther(tile, dragSocket, edge, along, dragLevel, socket.type.width);
                    }
                    e.Use();
                    Repaint();
                    break;

                case EventType.KeyDown:
                    if (GUIUtility.hotControl == id && e.keyCode == KeyCode.Escape)
                    {
                        GUIUtility.hotControl = 0;
                        dragSocket = -1;
                        e.Use();
                        Repaint();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id) break;
                    GUIUtility.hotControl = 0;
                    e.Use();
                    int dropped = dragSocket;
                    dragSocket = -1;
                    Repaint();
                    if (dropped >= 0 && dragMoved)
                    {
                        if (dragBlocked) paneMessage = "다른 소켓과 겹치는 자리라 옮기지 않았습니다.";
                        else if (dragVertical)
                        {
                            DungeonTile target = ForEdit(tile);
                            if (TileFactory.MoveVerticalSocket(target, dropped, dragCell, dragUp))
                                AfterEdit(target, $"소켓을 옮겼습니다: {VerticalPlaceText(dragCell, dragUp)}.", true);
                            else paneMessage = "소켓을 옮기지 못했습니다.";
                        }
                        else
                        {
                            DungeonTile target = ForEdit(tile);
                            if (TileFactory.MoveSocket(target, dropped, dragEdge, dragAlong, dragLevel))
                                AfterEdit(target, $"소켓을 옮겼습니다: {PlaceText(dragEdge, dragAlong, dragLevel, size)}.", true);
                            else paneMessage = "소켓을 옮기지 못했습니다.";
                        }
                        GUIUtility.ExitGUI();
                    }
                    else if (dropped >= 0 && clickCycles)
                    {
                        clickCycles = false;
                        CycleSocket(tile, live, dropped, 1);
                        GUIUtility.ExitGUI();
                    }
                    break;
            }

            // ── 그리기
            if (e.type == EventType.Repaint)
            {
                if (SocketPointsInWindow.Length != bars.Length) SocketPointsInWindow = new Vector2[bars.Length];
                for (int i = 0; i < bars.Length; i++)
                    SocketPointsInWindow[i] = GUIUtility.GUIToScreenPoint(bars[i].center) - position.position;
                if (EmptySlotPointsInWindow.Length != emptySlots.Count) EmptySlotPointsInWindow = new Vector2[emptySlots.Count];
                for (int i = 0; i < emptySlots.Count; i++)
                    EmptySlotPointsInWindow[i] = GUIUtility.GUIToScreenPoint(emptySlots[i].rect.center) - position.position;
            }
            EditorGUI.DrawRect(new Rect(x0 - 1f, y0 - 1f, w + 2f, d + 2f), new Color(0f, 0f, 0f, 0.6f));
            Color fill = tile.zone != null ? Color.Lerp(tile.zone.color, new Color(0.3f, 0.3f, 0.3f, 1f), 0.55f) : new Color(0.4f, 0.42f, 0.45f, 1f);
            fill.a = 1f;
            for (int i = 0; i < tile.footprint.x; i++)
                for (int j = 0; j < tile.footprint.y; j++)
                    EditorGUI.DrawRect(new Rect(x0 + i * cell + 1f, y0 + j * cell + 1f, cell - 2f, cell - 2f), fill);

            // 칸 변의 가운데를 알려 주는 바깥 눈금
            var tick = new Color(0.75f, 0.75f, 0.75f, 0.9f);
            for (int i = 0; i < tile.footprint.x; i++)
            {
                float cx = x0 + (i + 0.5f) * cell - 1f;
                EditorGUI.DrawRect(new Rect(cx, y0 - 11f, 2f, 5f), tick);
                EditorGUI.DrawRect(new Rect(cx, y0 + d + 6f, 2f, 5f), tick);
            }
            for (int j = 0; j < tile.footprint.y; j++)
            {
                float cy = y0 + d - (j + 0.5f) * cell - 1f;
                EditorGUI.DrawRect(new Rect(x0 - 11f, cy, 5f, 2f), tick);
                EditorGUI.DrawRect(new Rect(x0 + w + 6f, cy, 5f, 2f), tick);
            }

            // 소켓이 없는 자리: 누르면 소켓이 생기는 흐린 네모. 천장 자리는 속이 빈 네모로 그린다
            for (int i = 0; i < emptySlots.Count; i++)
            {
                Rect r = emptySlots[i].rect;
                EditorGUI.DrawRect(r, new Color(0f, 0f, 0f, 0.55f));
                EditorGUI.DrawRect(new Rect(r.x + 1f, r.y + 1f, r.width - 2f, r.height - 2f), new Color(0.82f, 0.82f, 0.82f, 0.55f));
                if (emptySlots[i].vertical && emptySlots[i].up)
                    EditorGUI.DrawRect(new Rect(r.x + 3f, r.y + 3f, r.width - 6f, r.height - 6f), new Color(0f, 0f, 0f, 0.6f));
            }

            foreach (SpawnMarker m in tile.GetComponentsInChildren<SpawnMarker>(true))
            {
                if (m.kind != SpawnKind.PlayerSpawn) continue;
                Vector3 p = tile.transform.InverseTransformPoint(m.transform.position);
                EditorGUI.DrawRect(new Rect(x0 + p.x * ppm - 3f, y0 + (size.y - p.z) * ppm - 3f, 6f, 6f), Color.cyan);
            }

            bool dragging = dragSocket >= 0 && dragSocket < sockets.Length && dragMoved;
            for (int i = 0; i < sockets.Length; i++)
            {
                if (!visible[i]) continue;
                Color c = sockets[i].type.color;
                c.a = dragging && i == dragSocket ? 0.3f : 1f;
                Rect r = bars[i];
                if (i == selectedSocket && !(dragging && i == dragSocket))
                    EditorGUI.DrawRect(new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f), Color.white);
                EditorGUI.DrawRect(r, c);
                if (vertical[i])
                {
                    // 천장 소켓은 속이 빈 네모, 바닥 소켓은 채운 네모. "내려가기만"이면 가운데에 검은 점
                    if (ups[i]) EditorGUI.DrawRect(new Rect(r.x + 3f, r.y + 3f, r.width - 6f, r.height - 6f), fill);
                    if (sockets[i].oneWay) EditorGUI.DrawRect(new Rect(r.center.x - 2f, r.center.y - 2f, 4f, 4f), Color.black);
                    continue;
                }
                if (levelCount <= 1 && local[i].y > 0.5f) EditorGUI.DrawRect(new Rect(r.center.x - 2f, r.center.y - 2f, 4f, 4f), Color.white);
            }
            if (dragging && dragVertical)
            {
                Rect r = CellMark(dragCell, dragUp);
                Color c = dragBlocked ? new Color(0.95f, 0.25f, 0.2f, 1f) : sockets[dragSocket].type.color;
                c.a = 1f;
                EditorGUI.DrawRect(new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f), Color.white);
                EditorGUI.DrawRect(r, c);
                if (dragUp) EditorGUI.DrawRect(new Rect(r.x + 3f, r.y + 3f, r.width - 6f, r.height - 6f), fill);
            }
            else if (dragging)
            {
                Vector3 p = TileFactory.EdgePoint(dragEdge, dragAlong, 0f, 0f, size);
                Rect r = Bar(p.x, p.z, TileFactory.AlongX(dragEdge), sockets[dragSocket].type.width);
                Color c = dragBlocked ? new Color(0.95f, 0.25f, 0.2f, 1f) : sockets[dragSocket].type.color;
                c.a = 1f;
                EditorGUI.DrawRect(new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f), Color.white);
                EditorGUI.DrawRect(r, c);
            }

            // 누르고 있는 동안: 끌려는 자리와 변 기준 비율을 그림 안에 실시간으로 적는다 (아직 움직이지 않았으면 지금 자리)
            bool held = dragSocket >= 0 && dragSocket < sockets.Length && GUIUtility.hotControl == id;
            if (held && dragVertical) { /* 칸에서 칸으로 옮기므로 거리와 비율을 적지 않는다. 자리는 아래 글에 나온다 */ }
            else if (held && e.type == EventType.Repaint)
            {
                var text = new GUIContent($"{dragAlong:0.##} m · {RatioAlong(dragEdge, dragAlong, size):0.#}%");
                Vector2 textSize = dragLabel.CalcSize(text);
                Vector3 p = TileFactory.EdgePoint(dragEdge, dragAlong, 0f, 0f, size);
                var at = new Vector2(x0 + p.x * ppm, y0 + (size.y - p.z) * ppm);
                // 벽 안쪽으로 조금 들여 적는다 (막대와 마우스에 가리지 않게)
                Vector2 inward = dragEdge == TileEdge.North ? new Vector2(0f, 1f) : dragEdge == TileEdge.South ? new Vector2(0f, -1f)
                    : dragEdge == TileEdge.West ? new Vector2(1f, 0f) : new Vector2(-1f, 0f);
                Vector2 center = at + inward * (TileFactory.AlongX(dragEdge) ? 18f : textSize.x * 0.5f + 12f);
                var box = new Rect(center.x - textSize.x * 0.5f - 3f, center.y - textSize.y * 0.5f - 1f, textSize.x + 6f, textSize.y + 2f);
                box.x = Mathf.Clamp(box.x, area.x, Mathf.Max(area.x, area.xMax - box.width));
                box.y = Mathf.Clamp(box.y, area.y, Mathf.Max(area.y, area.yMax - box.height));
                EditorGUI.DrawRect(box, dragBlocked ? new Color(0.5f, 0.1f, 0.08f, 0.92f) : new Color(0f, 0f, 0f, 0.82f));
                GUI.Label(box, text, dragLabel);
            }

            // 사용법은 길어서 이름 줄의 "?"에 마우스를 올리면 나오게 하고, 그림 아래에는 한 줄만 둔다
            diagramHelp = (editable
                    ? "소켓(색 막대) 클릭: 선택하고 정보 보기\n빈 자리(흐린 네모) 클릭: 소켓 추가\n선택한 소켓 클릭: 다음 소켓 · 우클릭: 이전 소켓 · 끝을 넘으면 삭제\n선택한 소켓 끌기: 벽을 따라 옮기기 · Shift+클릭: 층 바꾸기\n"
                    : "소켓(색 막대) 클릭: 선택하고 정보 보기\n선택한 소켓 끌기: 벽을 따라 옮기기\n" + PlacedSocketNote + "\n")
                + "하늘색 점: 플레이어 시작 · 바깥 눈금: 칸 변의 가운데 · 위쪽이 북(+Z)"
                + (levelCount > 1 ? "\n여러 층짜리 조각은 한 층씩 보입니다. 그림 옆의 ▲ ▼ 로 층을 넘깁니다. 층 0이 바닥입니다." : "\n흰 점: 위층 소켓")
                + (System.Array.IndexOf(vertical, true) >= 0 || emptySlots.Exists(slot => slot.vertical)
                    ? "\n칸 안의 네모: 바닥·천장 소켓 (채운 네모 바닥, 빈 네모 천장, 검은 점 내려가기만) · Shift+클릭: 바닥과 천장 바꾸기" : "");
            string help = editable ? "클릭: 선택 · 빈 자리 클릭: 추가 · 선택한 소켓 끌기: 옮기기" : "클릭: 선택 · 선택한 소켓 끌기: 옮기기";
            string caption = held
                ? (dragVertical ? VerticalPlaceText(dragCell, dragUp) : PlaceText(dragEdge, dragAlong, dragLevel, size))
                    + (dragBlocked ? " · 다른 소켓과 겹칩니다" : "") + " · Esc: 취소"
                : help;
            DiagramCaption = caption;
            // 끄는 동안 글이 짧아져도 아래 칸이 올라오지 않게, 안내 글의 높이만큼 자리를 잡아 둔다
            GUILayout.Label(new GUIContent(caption, diagramHelp), wrapMini, GUILayout.MinHeight(wrapMini.CalcHeight(new GUIContent(help), 300f)));
        }

        /// <summary>선택한 소켓의 자리를 글로. 선택한 소켓이 없거나 똑바로 놓이지 않았으면 빈 글.</summary>
        string SocketPlaceOf(DungeonTile tile)
        {
            TileSocket[] all = tile.Sockets;
            DungeonGenSettings s = tile.settings != null ? tile.settings : DungeonGenProject.Settings;
            if (selectedSocket < 0 || selectedSocket >= all.Length || s == null || all[selectedSocket].type == null) return "";
            TileSocket socket = all[selectedSocket];
            if (TileFactory.IsVertical(tile, socket))
                return socket.type.IsVertical && TileFactory.TryReadVertical(tile, socket, s, out Vector2Int cell, out bool up, out _) ? VerticalPlaceText(cell, up) : "";
            return TileFactory.TryReadPlace(tile, socket, s.levelHeight, out TileEdge edge, out float along, out int level) ? PlaceText(edge, along, level, tile.SizeMeters) : "";
        }

        /// <summary>
        /// 그림에서 누른(선택한) 소켓의 정보: 앞에서 본 모습(너비와 높이), 소켓과 역할, 그룹, 자리와 변 기준 비율, 등장.
        /// 읽기만 하는 칸이다. 값은 아래 "선택한 소켓"에서 고친다.
        /// </summary>
        void DrawSocketInfo(DungeonTile tile)
        {
            SocketInfoPlace = "";
            TileSocket[] all = tile.Sockets;
            DungeonGenSettings s = tile.settings != null ? tile.settings : DungeonGenProject.Settings;
            if (selectedSocket < 0 || selectedSocket >= all.Length || s == null) return;
            TileSocket socket = all[selectedSocket];
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (socket.type == null)
                {
                    GUILayout.Label(socket.name + " · 소켓 유형이 비어 있습니다.", wrapMini);
                    return;
                }
                SocketType type = socket.type;
                using (new EditorGUILayout.HorizontalScope())
                {
                    Rect picture = GUILayoutUtility.GetRect(66f, 50f, GUILayout.Width(66f), GUILayout.Height(50f));
                    if (Event.current.type == EventType.Repaint) DrawSocketFront(picture, type, s);
                    using (new EditorGUILayout.VerticalScope())
                    {
                        GUILayout.Label(DungeonGenLabels.WithRole(type), EditorStyles.boldLabel);
                        ZoneDefinition group = GroupOf(type);
                        GUILayout.Label(group == null ? "공통 소켓" : $"구역 \"{group.Label}\" 그룹의 소켓", EditorStyles.miniLabel);
                        GUILayout.Label(type.IsVertical ? $"바닥·천장 소켓 · 구멍 한 변 {type.width:0.##} m" : $"너비 {type.width:0.##} m · 높이 {type.height:0.##} m", EditorStyles.miniLabel);
                    }
                }
                Vector2 size = tile.SizeMeters;
                if (TileFactory.IsVertical(tile, socket))
                {
                    if (type.IsVertical && TileFactory.TryReadVertical(tile, socket, s, out Vector2Int cell, out bool up, out _))
                    {
                        SocketInfoPlace = VerticalPlaceText(cell, up);
                        GUILayout.Label("자리  " + SocketInfoPlace, wrapMini);
                        GUILayout.Label((up ? "위 조각의 바닥 소켓과 만납니다" : "아래 조각의 천장 소켓과 만납니다")
                            + (socket.oneWay ? " · 내려가기만" : " · 오갈 수 있음"), wrapMini);
                    }
                    else
                        GUILayout.Label("자리  아래나 위를 똑바로 보고 있지 않습니다.", wrapMini);
                }
                else if (TileFactory.TryReadPlace(tile, socket, s.levelHeight, out TileEdge edge, out float along, out int level))
                {
                    SocketInfoPlace = PlaceText(edge, along, level, size);
                    GUILayout.Label("자리  " + SocketInfoPlace, wrapMini);
                    GUILayout.Label($"벽 길이 {TileFactory.EdgeLength(edge, size):0.##} m · 층 {level}" + (level == 0 ? " (바닥)" : ""), wrapMini);
                }
                else
                    GUILayout.Label("자리  벽을 똑바로 보고 있지 않습니다.", wrapMini);
                GUILayout.Label($"등장  확률 {socket.Chance:0.##}" + (socket.overrideChance ? "" : " (소켓의 값)")
                    + (socket.required ? " · 필수 연결" : "")
                    + (socket.use != SocketUse.Any ? " · " + DungeonGenLabels.SocketUseNames[(int)socket.use] : ""), wrapMini);
            }
        }

        /// <summary>소켓을 앞에서 본 모습: 벽 한 층(층 높이)에 난 구멍을 소켓의 색으로 그린다. 너비와 높이의 비율이 실제와 같다.</summary>
        static void DrawSocketFront(Rect area, SocketType type, DungeonGenSettings s)
        {
            if (type.IsVertical)
            {
                // 바닥·천장 소켓은 위에서 본 모습: 칸 하나와 그 가운데의 구멍
                float cellSide = Mathf.Min(area.width, area.height);
                var cellRect = new Rect(area.center.x - cellSide * 0.5f, area.center.y - cellSide * 0.5f, cellSide, cellSide);
                EditorGUI.DrawRect(cellRect, new Color(0.3f, 0.31f, 0.34f, 1f));
                Color hole = type.color;
                hole.a = 1f;
                float side = Mathf.Max(2f, Mathf.Min(type.width, s.cellSize) / Mathf.Max(0.1f, s.cellSize) * cellSide);
                EditorGUI.DrawRect(new Rect(cellRect.center.x - side * 0.5f, cellRect.center.y - side * 0.5f, side, side), hole);
                return;
            }
            float wallHeight = Mathf.Max(s.levelHeight, type.height, 0.1f);
            float wallWidth = Mathf.Max(type.width + 1.5f, wallHeight * area.width / area.height);
            float scale = Mathf.Min(area.width / wallWidth, area.height / wallHeight);
            float w = wallWidth * scale, h = wallHeight * scale;
            var wall = new Rect(area.center.x - w * 0.5f, area.yMax - h, w, h);
            EditorGUI.DrawRect(wall, new Color(0.3f, 0.31f, 0.34f, 1f));
            Color c = type.color;
            c.a = 1f;
            float holeWidth = Mathf.Max(2f, type.width * scale), holeHeight = Mathf.Max(2f, type.height * scale);
            EditorGUI.DrawRect(new Rect(wall.center.x - holeWidth * 0.5f, wall.yMax - holeHeight, holeWidth, holeHeight), c);
            EditorGUI.DrawRect(new Rect(wall.x, wall.yMax - 1f, wall.width, 1f), new Color(0.75f, 0.75f, 0.75f, 0.9f));
        }
    }
}
