using DungeonProto.MapGen;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DungeonProto.Expedition
{
    /// <summary>손에 든 것. 한 번에 하나만 든다.</summary>
    public enum HeldItem { None, Recorder, PrintedMap, PinTool }

    /// <summary>
    /// 플레이어가 손에 드는 것과 그것으로 하는 일. 걷는 플레이어(MapGenWalker)에 ExpeditionGame 이 붙인다.
    ///   1 지도 작성기 들기·넣기, R 작성기 전원 (들고 있을 때)
    ///   2 출력한 지도 들기·넣기, 3 핀 도구 들기·넣기
    ///   마우스 오른쪽을 누르고 있으면 든 것을 눈앞으로 올려 본다
    ///   E 바라본 것 쓰기 (업데이트 기기, 출력기), 마우스 왼쪽: 핀 도구를 들고 벽 지도를 찍으면 핀
    /// 작성기를 켜고 손에 든 채로 던전을 걸으면 주변의 보이는 칸이 작성기에 기록된다.
    /// 상태는 직접 바꾸지 않고 ExpeditionGame 과 ExpeditionState 의 메서드를 부른다.
    /// </summary>
    public class ExpeditionPlayer : MonoBehaviour
    {
        public HeldItem Held { get; private set; }
        /// <summary>지금 바라보고 있는, 쓸 수 있는 것. 없으면 null.</summary>
        public ExpeditionInteractable Aimed { get; private set; }

        [Tooltip("바라본 것을 쓸 수 있는 거리(m).")]
        public float reach = 3.2f;
        [Tooltip("바라본 것을 찾을 때 시선에서 이만큼(도) 벗어난 것까지 봐준다.")]
        public float aimAngle = 20f;
        [Tooltip("벽 지도에 핀을 찍을 수 있는 거리(m).")]
        public float pinReach = 7f;

        ExpeditionGame game;
        MapGenWalker walker;
        Transform eye;
        Transform hand;
        GameObject recorderView, mapView, pinView;
        Material recorderScreen, mapPaper, bodyMaterial;
        Texture2D recorderTexture, printedTexture;
        float nextRecord, nextScreen;
        bool screenDirty = true;
        float raise;

        static readonly Vector3 RestPosition = new Vector3(0.27f, -0.2f, 0.55f);
        static readonly Vector3 RaisedPosition = new Vector3(0f, -0.02f, 0.36f);
        const float MapSize = 0.22f;

        /// <summary>눈의 자리 (맵 기준 좌표가 아니라 월드 좌표).</summary>
        public Vector3 EyePosition => eye != null ? eye.position : transform.position + Vector3.up * 1.6f;

        /// <summary>게임과 잇고, 손에 드는 것의 모양을 만든다. 맵이 다시 만들어지면 다시 부른다.</summary>
        public void Bind(ExpeditionGame owner)
        {
            if (game != null) Unbind();
            game = owner;
            walker = GetComponent<MapGenWalker>();
            eye = walker != null && walker.cameraPivot != null ? walker.cameraPivot : transform;

            var settings = game.settings;
            hand = new GameObject("Hand").transform;
            hand.SetParent(eye, false);
            hand.localPosition = RestPosition;

            recorderTexture = MapPainter.CreateTexture(game.Frame, settings);
            printedTexture = MapPainter.CreateTexture(game.Frame, settings);
            recorderScreen = ExpeditionVisuals.Unlit(recorderTexture, settings.heldMapBrightness);
            mapPaper = ExpeditionVisuals.Unlit(printedTexture, settings.heldMapBrightness);

            // 지도 작성기: 납작한 몸통과 화면
            recorderView = new GameObject("Recorder");
            recorderView.transform.SetParent(hand, false);
            recorderView.transform.localRotation = Quaternion.Euler(-12f, 0f, 0f);
            bodyMaterial = ExpeditionVisuals.Unlit(null, 0.12f);   // 손전등에 하얗게 날아가지 않게 조명을 받지 않는 어두운 색
            ExpeditionVisuals.Box(recorderView.transform, "Body", new Vector3(0f, 0f, 0.012f), new Vector3(MapSize + 0.03f, MapSize + 0.07f, 0.02f), bodyMaterial, false);
            ExpeditionVisuals.Quad(recorderView.transform, "Screen", new Vector3(0f, 0.015f, 0f), new Vector2(MapSize, MapSize), recorderScreen);

            // 출력한 지도: 종이 한 장
            mapView = new GameObject("PrintedMap");
            mapView.transform.SetParent(hand, false);
            mapView.transform.localRotation = Quaternion.Euler(-12f, 0f, 0f);
            ExpeditionVisuals.Quad(mapView.transform, "Paper", Vector3.zero, new Vector2(MapSize, MapSize), mapPaper);

            // 핀 도구: 막대와 머리
            pinView = new GameObject("PinTool");
            pinView.transform.SetParent(hand, false);
            pinView.transform.localRotation = Quaternion.Euler(-60f, 0f, 0f);
            var pinMaterial = ExpeditionVisuals.Emissive(settings.mapPinColor);
            ExpeditionVisuals.Box(pinView.transform, "Stick", new Vector3(0f, 0f, 0f), new Vector3(0.012f, 0.16f, 0.012f), bodyMaterial, false);
            ExpeditionVisuals.Box(pinView.transform, "Head", new Vector3(0f, 0.09f, 0f), new Vector3(0.035f, 0.035f, 0.035f), pinMaterial, false);

            game.State.RecorderChanged += OnRecorderChanged;
            game.State.PrintedChanged += RepaintPrinted;
            Hold(HeldItem.None);
            RepaintRecorder();
            RepaintPrinted();
        }

        void Unbind()
        {
            if (game != null && game.State != null)
            {
                game.State.RecorderChanged -= OnRecorderChanged;
                game.State.PrintedChanged -= RepaintPrinted;
            }
            if (hand != null) ExpeditionVisuals.Remove(hand.gameObject);
            ExpeditionVisuals.Remove(recorderTexture);
            ExpeditionVisuals.Remove(printedTexture);
            ExpeditionVisuals.Remove(recorderScreen);
            ExpeditionVisuals.Remove(mapPaper);
            ExpeditionVisuals.Remove(bodyMaterial);
            game = null;
        }

        void OnDestroy() => Unbind();

        /// <summary>든 것을 바꾼다. 같은 것을 다시 고르면 넣는다. 출력한 지도가 없으면 들 수 없다.</summary>
        public void Hold(HeldItem item)
        {
            if (item == HeldItem.PrintedMap && game.State.Printed == null) { game.Toast("출력한 지도가 없다. 기지의 출력기에서 뽑는다."); item = Held == HeldItem.PrintedMap ? HeldItem.None : Held; }
            Held = item;
            recorderView.SetActive(Held == HeldItem.Recorder);
            mapView.SetActive(Held == HeldItem.PrintedMap);
            pinView.SetActive(Held == HeldItem.PinTool);
            screenDirty = true;
            game.NotifyHeldChanged();
        }

        void Update()
        {
            if (game == null || game.State == null) return;
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null) return;

            if (keyboard.digit1Key.wasPressedThisFrame) Hold(Held == HeldItem.Recorder ? HeldItem.None : HeldItem.Recorder);
            else if (keyboard.digit2Key.wasPressedThisFrame) Hold(Held == HeldItem.PrintedMap ? HeldItem.None : HeldItem.PrintedMap);
            else if (keyboard.digit3Key.wasPressedThisFrame) Hold(Held == HeldItem.PinTool ? HeldItem.None : HeldItem.PinTool);

            if (keyboard.rKey.wasPressedThisFrame)
            {
                if (Held == HeldItem.Recorder) game.ToggleRecorderPower();
                else game.Toast("지도 작성기를 손에 들어야 전원을 켜고 끌 수 있다 (1).");
            }

            // 든 것을 눈앞으로 올려 본다
            bool wantRaise = mouse != null && mouse.rightButton.isPressed && (Held == HeldItem.Recorder || Held == HeldItem.PrintedMap);
            raise = Mathf.MoveTowards(raise, wantRaise ? 1f : 0f, Time.deltaTime * 6f);
            hand.localPosition = Vector3.Lerp(RestPosition, RaisedPosition, raise);
            hand.localScale = Vector3.one * Mathf.Lerp(1f, 1.35f, raise);

            Aim();
            if (Aimed != null && keyboard.eKey.wasPressedThisFrame) game.Interact(Aimed.kind);
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && Held == HeldItem.PinTool) TryPin();

            if (Time.time >= nextRecord)
            {
                nextRecord = Time.time + game.settings.recordInterval;
                if (Recording) Record();
            }
            if (Held == HeldItem.Recorder && Time.time >= nextScreen && (screenDirty || (game.State.RecorderOn && game.settings.recorderShowsPlayer)))
            {
                nextScreen = Time.time + 0.25f;
                RepaintRecorder();
            }
        }

        /// <summary>지금 기록되고 있는지: 전원이 켜져 있고, 손에 들고 있고, 던전 안이다.</summary>
        public bool Recording => game != null && game.State.RecorderOn && Held == HeldItem.Recorder && !game.InBase;

        void Aim()
        {
            Aimed = null;
            if (Physics.Raycast(eye.position, eye.forward, out var hit, reach, ~0, QueryTriggerInteraction.Ignore))
                Aimed = hit.collider.GetComponentInParent<ExpeditionInteractable>();
            if (Aimed != null) return;
            // 정확히 겨누지 않아도 되게, 못 찾았으면 시선에서 조금 벗어난 것까지 본다 (낮은 기기를 내려다보지 않아도 잡힌다)
            float best = aimAngle;
            var all = ExpeditionInteractable.All;
            for (int i = 0; i < all.Count; i++)
            {
                var box = all[i].GetComponent<BoxCollider>();
                if (box == null) continue;
                var toCenter = box.bounds.center - eye.position;
                var nearest = box.ClosestPoint(eye.position + eye.forward * Mathf.Min(reach, toCenter.magnitude));
                var to = nearest - eye.position;
                if (to.magnitude > reach) continue;
                float angle = Vector3.Angle(eye.forward, to);
                if (angle <= best) { best = angle; Aimed = all[i]; }
            }
        }

        void TryPin()
        {
            if (!Physics.Raycast(eye.position, eye.forward, out var hit, pinReach, ~0, QueryTriggerInteraction.Ignore)) return;
            if (game.Base == null || hit.collider != game.Base.BoardCollider) return;
            game.PinAt(hit.textureCoord);
        }

        // ───────────────────────────────── 기록

        /// <summary>
        /// 주변의 칸을 작성기에 기록한다. 서 있는 칸은 늘 기록하고, 반경 안의 같은 층 칸은 눈에서 가려지지 않았을 때 기록한다.
        /// 한 번에 새로 기록된 칸의 수를 돌려준다.
        /// </summary>
        public int Record()
        {
            var frame = game.Frame;
            var state = game.State;
            var map = game.MapRoot;
            float cs = frame.cellSize, radius = game.settings.recordRadius;
            var eyeWorld = EyePosition;
            var feetLocal = map.InverseTransformPoint(transform.position);
            var own = frame.CellAt(feetLocal);
            int added = state.RecordCell(own) ? 1 : 0;
            int reachCells = Mathf.CeilToInt(radius / cs);
            var physics = gameObject.scene.GetPhysicsScene();
            for (int dz = -reachCells; dz <= reachCells; dz++)
            {
                for (int dx = -reachCells; dx <= reachCells; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    var cell = new Vector3Int(own.x + dx, own.y, own.z + dz);
                    if (state.recorder.Contains(cell) || !frame.layout.occupancy.ContainsKey(cell)) continue;
                    var center = frame.CellCenter(cell);
                    var flat = new Vector2(center.x - feetLocal.x, center.z - feetLocal.z);
                    if (flat.magnitude > radius) continue;
                    // 가구에 가려도 놓치지 않게 눈높이와 그보다 높은 곳을 한 번씩 본다
                    if (!Visible(physics, eyeWorld, map.TransformPoint(center + Vector3.up * 1.6f)) &&
                        !Visible(physics, eyeWorld, map.TransformPoint(center + Vector3.up * 2.5f))) continue;
                    if (state.RecordCell(cell)) added++;
                }
            }
            if (added > 0) state.NotifyRecorded();
            return added;
        }

        static bool Visible(PhysicsScene physics, Vector3 from, Vector3 to)
        {
            var delta = to - from;
            float distance = delta.magnitude;
            return distance < 0.01f || !physics.Raycast(from, delta / distance, distance, ~0, QueryTriggerInteraction.Ignore);
        }

        // ───────────────────────────────── 화면

        void OnRecorderChanged() => screenDirty = true;

        /// <summary>작성기의 화면을 다시 그린다. 전원이 꺼져 있으면 검게 둔다.</summary>
        public void RepaintRecorder()
        {
            screenDirty = false;
            var settings = game.settings;
            var state = game.State;
            bool on = state.RecorderOn;
            recorderScreen.SetColor("_BaseColor", on ? new Color(settings.heldMapBrightness, settings.heldMapBrightness, settings.heldMapBrightness, 1f) : new Color(0.02f, 0.02f, 0.02f, 1f));
            if (!on || !settings.recorderScreenShowsMap) return;
            var options = new MapPainter.Options
            {
                showPortals = settings.showPortalsOnMap,
                showPlayer = settings.recorderShowsPlayer && !game.InBase,
                playerPosition = game.MapRoot.InverseTransformPoint(transform.position),
                playerYaw = transform.eulerAngles.y - game.MapRoot.eulerAngles.y,
            };
            MapPainter.Paint(recorderTexture, game.Frame, settings, state.recorder, null, state.plan, options);
        }

        void RepaintPrinted()
        {
            var printed = game.State.Printed;
            if (printed == null) return;
            var options = new MapPainter.Options { showPortals = game.settings.showPortalsOnMap, paper = true };
            MapPainter.Paint(printedTexture, game.Frame, game.settings, printed.map, printed.pins, game.State.plan, options);
        }
    }
}
