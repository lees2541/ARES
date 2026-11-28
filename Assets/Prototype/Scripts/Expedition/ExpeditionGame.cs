using System.Collections.Generic;
using DungeonProto.MapGen;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

namespace DungeonProto.Expedition
{
    /// <summary>
    /// 포탈 탈출 · 기지 · 지도 작성기 프로토타입의 진행을 맡는다. 맵 생성 프로토타입(MapBuilder)이 지은 맵 위에 얹는다.
    ///   · 맵에 포탈을 놓는다 (PortalPlan). 포탈은 맵 안의 정해진 자리로 보내고, 정해진 차례대로 다 타면 기지로 탈출한다.
    ///   · 맵 옆에 기지를 짓는다 (ExpeditionBase). 시작은 기지다. 던전에는 문으로 걸어 들어가고, 나올 때는 포탈의 차례를 맞춰야 한다.
    ///   · 걷는 플레이어에 손에 드는 것(ExpeditionPlayer)을, 자기에게 화면 표시(ExpeditionHud)와 웨이포인트(ExpeditionWaypoints)를 붙인다.
    /// 게임 상태는 ExpeditionState 한곳에 있고, 여기서는 입력과 씬의 일을 상태의 메서드로 옮긴다.
    /// MapBuilder 와 같은 씬에 두면 된다. 값은 ExpeditionSettings 에셋에 있다.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public class ExpeditionGame : MonoBehaviour
    {
        public ExpeditionSettings settings;
        [Tooltip("비워 두면 씬에서 찾는다.")]
        public MapBuilder builder;
        [Tooltip("비워 두면 씬에서 찾는다.")]
        public MapGenWalker walker;

        public ExpeditionState State { get; private set; }
        public MapFrame Frame { get; private set; }
        public ExpeditionBase Base { get; private set; }
        public ExpeditionPlayer Player { get; private set; }
        /// <summary>플레이어가 기지에 있는지. 기지에서는 기록되지 않고 웨이포인트도 보이지 않는다.</summary>
        public bool InBase { get; private set; }
        /// <summary>맵 좌표의 기준. 칸 좌표에 칸 크기를 곱한 것이 이 Transform 의 로컬 좌표다.</summary>
        public Transform MapRoot => builder.transform;
        public IReadOnlyList<ExpeditionPortal> Portals => portals;

        /// <summary>화면에 잠깐 띄우는 글과 화면 색 (ExpeditionHud 가 읽는다).</summary>
        public string ToastText { get; private set; }
        public float ToastUntil { get; private set; }
        public Color FlashColor { get; private set; }
        public float FlashStart { get; private set; }
        /// <summary>손에 든 것이나 상태가 바뀔 때마다 오른다. 화면 표시가 글을 다시 만들 때를 안다.</summary>
        public int Version { get; private set; }

        const string RootName = "__Expedition";
        readonly List<ExpeditionPortal> portals = new List<ExpeditionPortal>();
        Transform root;
        ExpeditionWaypoints waypoints;
        PortalSiteFinder sites;
        float cooldownUntil;

        void Start()
        {
            if (builder == null) builder = FindFirst<MapBuilder>();
            if (walker == null) walker = FindFirst<MapGenWalker>();
            if (builder == null || walker == null)
            {
                Debug.LogWarning("[Expedition] 씬에 MapBuilder 와 MapGenWalker 가 있어야 합니다.", this);
                enabled = false;
                return;
            }
            if (settings == null)
            {
                Debug.LogWarning("[Expedition] 설정(ExpeditionSettings)이 연결돼 있지 않아 기본값으로 진행합니다.", this);
                settings = ScriptableObject.CreateInstance<ExpeditionSettings>();
            }
            builder.Rebuilt += Prepare;
            if (builder.LastLayout != null) Prepare(builder.LastLayout);
        }

        void OnDestroy()
        {
            if (builder != null) builder.Rebuilt -= Prepare;
        }

        static T FindFirst<T>() where T : Object
        {
            var found = FindObjectsByType<T>(FindObjectsInactive.Exclude);
            return found.Length > 0 ? found[0] : null;
        }

        /// <summary>
        /// 지어진 맵에 맞춰 전부 새로 준비한다: 포탈, 기지, 상태. 기록한 지도와 핀은 사라진다 (맵이 바뀌었으므로).
        /// 플레이를 시작할 때, 그리고 플레이 중에 맵이 다시 만들어질 때(MapBuilder.Rebuilt) 불린다.
        /// </summary>
        public void Prepare(MapLayout layout)
        {
            if (layout == null || layout.modules.Count == 0) return;
            var old = transform.Find(RootName);
            if (old != null) { old.name = RootName + "_old"; ExpeditionVisuals.Remove(old.gameObject); }
            portals.Clear();

            Frame = new MapFrame(layout);
            // 맵을 짓고 NavMesh 를 구운 뒤라면, 걸어서 닿고 길을 막지 않는 자리만 고른다. NavMesh 가 없으면 (편집 모드) 가리지 않는다
            Physics.SyncTransforms();
            sites = new PortalSiteFinder(Frame, MapRoot, gameObject.scene.GetPhysicsScene(), settings, EntrancePosition(layout), walker != null ? walker.transform : null);
            if (!sites.Ready) sites = null;
            var plan = sites != null
                ? PortalPlan.Generate(layout, settings, sites.HasWallSite, sites.HasOpenSite, sites.CanStand)
                : PortalPlan.Generate(layout, settings);
            State = new ExpeditionState(layout, plan, settings);
            for (int i = 0; i < plan.notes.Count; i++) Debug.Log("[Expedition] 포탈 배치: " + plan.notes[i], this);

            root = new GameObject(RootName).transform;
            root.SetParent(transform, false);
            BuildPortals();

            Base = ExpeditionBase.Build(root, BaseOrigin(), this);
            State.BaseMapChanged += Base.Repaint;
            State.PinsChanged += Base.Repaint;
            State.BaseMapChanged += Touch;
            State.PinsChanged += Touch;
            State.RecorderChanged += Touch;
            State.PrintedChanged += Touch;

            Player = walker.GetComponent<ExpeditionPlayer>();
            if (Player == null) Player = walker.gameObject.AddComponent<ExpeditionPlayer>();
            Player.Bind(this);

            waypoints = GetComponent<ExpeditionWaypoints>();
            if (waypoints == null) waypoints = gameObject.AddComponent<ExpeditionWaypoints>();
            waypoints.Bind(this, root);

            var hud = GetComponent<ExpeditionHud>();
            if (hud == null) hud = gameObject.AddComponent<ExpeditionHud>();
            hud.game = this;

            GoToBase();
            Touch();
        }

        void Touch() => Version++;

        /// <summary>손에 든 것이 바뀌었다 (ExpeditionPlayer 가 알린다).</summary>
        public void NotifyHeldChanged() => Touch();

        // ───────────────────────────────── 짓기

        /// <summary>기지의 남서쪽 모서리가 올 자리. 맵의 서쪽 끝에서 baseGap 만큼 떨어뜨린다.</summary>
        Vector3 BaseOrigin()
        {
            float cs = Frame.cellSize;
            float x = Frame.minCell.x * cs - settings.baseGap - settings.baseSize.x;
            float z = (Frame.minCell.y + Frame.side * 0.5f) * cs - settings.baseSize.z * 0.5f;
            return MapRoot.TransformPoint(new Vector3(x, 0f, z));
        }

        void BuildPortals()
        {
            var plan = State.plan;
            var holder = new GameObject("Portals").transform;
            holder.SetParent(root, false);
            for (int i = 0; i < plan.portals.Count; i++)
            {
                var spot = plan.portals[i];
                var color = settings.distinctPortalColors ? Color.HSVToRGB((float)i / Mathf.Max(1, plan.portals.Count), 0.7f, 1f) : settings.portalColor;

                // 자리: 벽에 붙인 자리 → 넓게 트인 자리 → (NavMesh 가 없을 때) 칸의 가운데
                Vector3 position; float yaw;
                var site = sites != null ? sites.Wall(spot.cell) : default;
                if (!site.found && sites != null) site = sites.Open(spot.cell);
                if (site.found) { position = site.position; yaw = site.yaw; }
                else { position = Refine(MapRoot.TransformPoint(Frame.CellCenter(spot.cell))); yaw = PickYaw(position); }

                var portal = ExpeditionPortal.Create(holder, "Portal_" + i, position, yaw, settings.portalSize, color);
                portal.index = i;
                var arrive = sites != null ? sites.Stand(spot.destinationCell) : default;
                portal.destination = arrive.found ? arrive.position : Refine(MapRoot.TransformPoint(Frame.CellCenter(spot.destinationCell)));
                portal.destinationYaw = PickYaw(portal.destination);
                portals.Add(portal);
            }
        }

        /// <summary>던전 입구의 자리. 맵의 플레이어 시작 표식이고, 없으면 입구 조각의 첫 칸이다.</summary>
        Vector3 EntrancePosition(MapLayout layout)
        {
            var spawn = SpawnMarker.FindFirst(SpawnKind.PlayerSpawn);
            return spawn != null ? spawn.transform.position : MapRoot.TransformPoint(Frame.CellCenter(layout.modules[0].cells[0]));
        }

        /// <summary>칸의 가운데를 걸을 수 있는 가장 가까운 자리로 옮긴다 (가구가 가운데에 있을 수 있다). NavMesh 가 없으면 그대로 둔다.</summary>
        Vector3 Refine(Vector3 world)
        {
            return NavMesh.SamplePosition(world, out var hit, Frame.cellSize * 0.75f, NavMesh.AllAreas) ? hit.position : world;
        }

        /// <summary>문이 향할 방향(도). 앞뒤로 더 길게 트인 쪽을 지나가는 방향으로 삼는다.</summary>
        float PickYaw(Vector3 world)
        {
            var physics = gameObject.scene.GetPhysicsScene();
            var from = world + Vector3.up;
            float Free(Vector3 dir) => physics.Raycast(from, dir, out var hit, 12f, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : 12f;
            float alongZ = Free(MapRoot.forward) + Free(-MapRoot.forward);
            float alongX = Free(MapRoot.right) + Free(-MapRoot.right);
            return MapRoot.eulerAngles.y + (alongZ >= alongX ? 0f : 90f);
        }

        // ───────────────────────────────── 진행

        void Update()
        {
            if (State == null) return;
            if (settings.debugKeys) DebugKeys();
            if (Time.time < cooldownUntil) return;

            var feet = walker.transform.position;
            if (InBase)
            {
                if (Base != null && Base.DungeonDoor.Contains(feet)) EnterDungeon();
                return;
            }
            for (int i = 0; i < portals.Count; i++)
            {
                if (!portals[i].Contains(feet)) continue;
                TakePortal(portals[i]);
                break;
            }
        }

        /// <summary>포탈을 탄다. 차례가 다 맞았으면 기지로 탈출하고, 아니면 그 포탈이 보내는 자리로 간다.</summary>
        public PortalResult TakePortal(ExpeditionPortal portal)
        {
            var result = State.EnterPortal(portal.index);
            cooldownUntil = Time.time + settings.teleportCooldown;
            int length = State.plan.sequence.Length;
            if (result == PortalResult.Escaped)
            {
                GoToBase();
                Flash(Color.white);
                Toast("탈출했다. 기지로 돌아왔다. (" + State.Escapes + "번째 탈출)");
                Touch();
                return result;
            }

            walker.Teleport(portal.destination + Vector3.up * 0.1f, portal.destinationYaw);
            switch (settings.sequenceFeedback)
            {
                case SequenceFeedback.None:
                    Flash(settings.portalColor);
                    break;
                case SequenceFeedback.ResultOnly:
                    Flash(result == PortalResult.Correct ? new Color(0.3f, 1f, 0.5f) : new Color(1f, 0.25f, 0.2f));
                    Toast(result == PortalResult.Correct ? "차례가 맞았다." : "차례가 틀렸다. 처음부터 다시 타야 한다.");
                    break;
                default:
                    Flash(result == PortalResult.Correct ? new Color(0.3f, 1f, 0.5f) : new Color(1f, 0.25f, 0.2f));
                    if (result == PortalResult.Correct) Toast("차례가 맞았다. (" + State.Progress + " / " + length + ")");
                    else if (result == PortalResult.Restart) Toast("차례가 틀렸다. 이 포탈이 첫째라 여기서부터 다시 센다. (1 / " + length + ")");
                    else Toast("차례가 틀렸다. 처음부터 다시 타야 한다. (0 / " + length + ")");
                    break;
            }
            Touch();
            return result;
        }

        /// <summary>기지의 문으로 던전에 들어간다. 맵의 플레이어 시작 표식으로 간다.</summary>
        public void EnterDungeon()
        {
            var spawn = SpawnMarker.FindFirst(SpawnKind.PlayerSpawn);
            walker.Teleport(EntrancePosition(State.layout) + Vector3.up * 0.1f, spawn != null ? spawn.transform.eulerAngles.y : 0f);
            InBase = false;
            cooldownUntil = Time.time + settings.teleportCooldown;
            Flash(new Color(0.3f, 1f, 0.6f));
            Toast("던전에 들어왔다. 나가려면 포탈을 정해진 차례대로 타야 한다.");
            Touch();
        }

        public void GoToBase()
        {
            walker.Teleport(Base.SpawnPosition, Base.SpawnYaw);
            InBase = true;
            cooldownUntil = Time.time + settings.teleportCooldown;
            Touch();
        }

        // ───────────────────────────────── 기지에서 하는 일

        /// <summary>바라본 것을 쓴다 (E).</summary>
        public void Interact(InteractKind kind)
        {
            switch (kind)
            {
                case InteractKind.UploadStation:
                    if (settings.uploadNeedsRecorderInHand && Player.Held != HeldItem.Recorder) { Toast("지도 작성기를 손에 들고 와야 업데이트할 수 있다 (1)."); break; }
                    int carried = State.recorder.Count;
                    int added = State.UploadRecorder();
                    Toast("기지 지도를 업데이트했다. 작성기의 기록 " + carried + "칸 가운데 새로 밝혀진 칸 " + added + "개. 기지 지도는 이제 " + State.baseMap.Count + "칸이다.");
                    break;
                case InteractKind.Printer:
                    var printed = State.Print();
                    Toast("지도를 출력했다 (" + printed.number + "번째). 밝혀진 칸 " + printed.map.Count + "개, 핀 " + printed.pins.Count + "개. 2 를 눌러 든다.");
                    break;
                case InteractKind.MapBoard:
                    Toast("핀 도구(3)를 들고 밝혀진 곳을 마우스 왼쪽으로 찍으면 핀이 꽂힌다. 핀을 다시 찍으면 뽑힌다.");
                    break;
            }
        }

        /// <summary>벽 지도의 한 점(그림 좌표 0 ~ 1)에 핀을 꽂거나 뽑는다.</summary>
        public ExpeditionState.PinResult PinAt(Vector2 uv)
        {
            var result = State.TogglePin(Frame.UvToMap(uv));
            switch (result)
            {
                case ExpeditionState.PinResult.Added: Toast("핀을 꽂았다 (" + State.pins.Count + " / " + settings.maxPins + "). 출력한 지도에는 다시 출력해야 나온다."); break;
                case ExpeditionState.PinResult.Removed: Toast("핀을 뽑았다."); break;
                case ExpeditionState.PinResult.NotRevealed: Toast("아직 밝혀지지 않은 곳에는 핀을 꽂을 수 없다."); break;
                default: Toast("핀을 더 꽂을 수 없다 (" + settings.maxPins + "개까지)."); break;
            }
            return result;
        }

        public void ToggleRecorderPower()
        {
            State.SetRecorderPower(!State.RecorderOn);
            Toast(State.RecorderOn ? "지도 작성기를 켰다. 손에 들고 걸으면 기록된다." : "지도 작성기를 껐다.");
        }

        /// <summary>바라본 것을 쓸 때 무슨 일이 일어나는지 알려 주는 글.</summary>
        public string PromptFor(InteractKind kind)
        {
            switch (kind)
            {
                case InteractKind.UploadStation: return "E  지도 업데이트 (작성기의 기록 " + State.recorder.Count + "칸을 기지에 백업)";
                case InteractKind.Printer: return "E  지도 출력 (지금의 기지 지도 " + State.baseMap.Count + "칸, 핀 " + State.pins.Count + "개)";
                default: return Player != null && Player.Held == HeldItem.PinTool ? "마우스 왼쪽  핀 꽂기 · 뽑기" : "벽 지도 (핀 도구 3 을 들면 핀을 꽂을 수 있다)";
            }
        }

        public void Toast(string message)
        {
            ToastText = message;
            ToastUntil = Time.unscaledTime + 4f;
        }

        void Flash(Color color)
        {
            FlashColor = color;
            FlashStart = Time.unscaledTime;
        }

        // ───────────────────────────────── 시험용

        void DebugKeys()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (keyboard.f5Key.wasPressedThisFrame) { GoToBase(); Toast("시험용: 기지로 돌아왔다."); }
            else if (keyboard.f6Key.wasPressedThisFrame) DebugGoToNextPortal();
            else if (keyboard.f7Key.wasPressedThisFrame) Toast("시험용: 작성기에 맵 전체를 기록했다 (" + DebugRecordAll() + "칸 추가).");
        }

        /// <summary>시험용: 다음 차례의 포탈 앞으로 간다.</summary>
        public void DebugGoToNextPortal()
        {
            int next = State.NextPortal;
            if (next < 0 || next >= portals.Count) return;
            var p = portals[next].transform;
            walker.Teleport(p.position - p.forward * 1.3f + Vector3.up * 0.1f, p.eulerAngles.y);
            InBase = false;
            cooldownUntil = Time.time + 0.2f;
            Toast("시험용: 다음 차례의 포탈 앞으로 왔다.");
            Touch();
        }

        /// <summary>시험용: 작성기에 맵의 모든 칸을 기록한다. 더해진 칸의 수를 돌려준다.</summary>
        public int DebugRecordAll()
        {
            int added = 0;
            foreach (var cell in State.layout.occupancy.Keys) if (State.RecordCell(cell)) added++;
            State.NotifyRecorded();
            return added;
        }
    }
}
