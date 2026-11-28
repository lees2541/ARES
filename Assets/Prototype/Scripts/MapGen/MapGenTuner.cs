using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 값 바꿔 걷기 (5단계). 플레이 중에 길 잃기를 다루는 값을 바꾸고 맵을 통째로 다시 만들어, 걸으면서 견주어 보게 한다.
    /// MapBuilder 가 Play 할 때 붙인다 (MapBuilder.tuningPanel). 설정 에셋은 고치지 않고, 복사한 것에 값을 입혀 생성기에 넘긴다.
    /// 조작은 글쇠만 쓴다. 마우스를 풀지 않고 걸으면서 바꿀 수 있다.
    ///   F1 (또는 `) 패널 열고 닫기 / ↑↓ 값 고르기 / ←→ 값 바꾸기 / Enter 그 값으로 다시 만들기 (같은 시드)
    ///   PageUp·PageDown 값 묶음 바꾸기 (바로 다시 만든다) / Backspace 설정대로
    ///   N 다음 시드, B 이전 시드 (값은 그대로)
    ///   1 별로, 2 보통, 3 좋음, L 여기서 길을 잃었다: 지금 맵의 값·시드·재어 본 값·서 있는 자리를 파일에 적는다.
    /// 안개 농도와 손전등 거리는 맵을 다시 만들지 않고 바로 바뀐다.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class MapGenTuner : MonoBehaviour
    {
        /// <summary>패널에서 고르는 값. 순서가 패널의 줄 순서다.</summary>
        public enum Knob { JoinChance, Detour, LinkLength, LoopLinks, Junction, UpperPath, Size, MinLoopRatio, Fog, Flashlight }
        const int KnobCount = 10;

        public MapBuilder builder;
        public MapGenWalker walker;
        [Tooltip("값 묶음. 비워 두면 기본 묶음(MapGenTuning.DefaultPresets)을 쓴다.")]
        public List<MapGenTuning> presets = new List<MapGenTuning>();
        public bool showPanel = true;

        [Header("시야 재기")]
        [Tooltip("이 거리(m)까지만 잰다.")]
        public float sightMaxDistance = 40f;
        [Tooltip("이 거리(m) 넘게 트인 방향을 '멀리 트인 방향'으로 센다.")]
        public float sightLongDistance = 16f;

        [Header("기록")]
        [Tooltip("1·2·3·L 로 적는 파일. 프로젝트 폴더 기준이다. Logs 폴더는 Git 에 올라가지 않는다.")]
        public string notesFile = "Logs/MapGenTuneNotes.tsv";

        const float PanelWidth = 470f;

        MapGenSettings source, work;
        readonly MapGenTuning current = new MapGenTuning();   // 패널에 보이는 값
        readonly MapGenTuning applied = new MapGenTuning();   // 지금 지어진 맵에 쓴 값
        bool edited, appliedEdited, pending;
        int presetIndex, seed, selected;
        float fog, flashlightRange;
        MapLayout layout;
        MapSight sight;

        readonly StringBuilder text = new StringBuilder(1024);
        readonly StringBuilder note = new StringBuilder(512);
        readonly GUIContent panelContent = new GUIContent();
        readonly GUIContent toastContent = new GUIContent();
        GUIStyle style;
        bool textDirty = true;
        float panelHeight, toastUntil;
        int heldDir;
        float nextRepeat;

        public MapLayout Layout => layout;
        public MapSight Sight => sight;
        public int Seed => seed;

        void Awake()
        {
            useGUILayout = false;   // 그리기만 한다. 배치 단계의 할당을 없앤다
        }

        void Start()
        {
            Setup();
        }

        void OnDestroy()
        {
            Release();
        }

        /// <summary>복사해 둔 설정을 지운다. 플레이를 끝내면 저절로 불린다.</summary>
        public void Release()
        {
            MapGenTuning.DestroyWork(work);
            work = null;
            source = null;
        }

        /// <summary>연결을 찾고, 설정을 복사하고, 지금 지어진 맵을 잰다. Start 에서 부른다.</summary>
        public void Setup()
        {
            if (builder == null) builder = GetComponent<MapBuilder>();
            if (walker == null)
            {
                var walkers = FindObjectsByType<MapGenWalker>(FindObjectsInactive.Exclude);
                if (walkers.Length > 0) walker = walkers[0];
            }
            if (builder == null || builder.settings == null) { enabled = false; return; }

            source = builder.settings;
            work = MapGenTuning.CreateWork(source);
            if (presets == null || presets.Count == 0) presets = MapGenTuning.DefaultPresets();
            presetIndex = 0;
            current.CopyFrom(presets[0]);
            applied.CopyFrom(current);
            current.Apply(source, work);
            fog = builder.fogDensity;
            flashlightRange = walker != null ? walker.flashlightRange : 28f;

            layout = builder.LastLayout;
            if (layout == null) { seed = source.seed; Regenerate(); return; }
            seed = layout.seed;
            MeasureSight();
            textDirty = true;
        }

        void Update()
        {
            var k = Keyboard.current;
            if (k == null || source == null) return;

            // F1 을 에디터나 다른 프로그램이 가로채는 경우에 쓰라고 ` (숫자 1 왼쪽) 도 받는다
            if (k.f1Key.wasPressedThisFrame || k.backquoteKey.wasPressedThisFrame) showPanel = !showPanel;
            if (k.nKey.wasPressedThisFrame) { seed++; Regenerate(); }
            else if (k.bKey.wasPressedThisFrame) { seed = Mathf.Max(1, seed - 1); Regenerate(); }

            if (k.digit1Key.wasPressedThisFrame) Note("별로");
            else if (k.digit2Key.wasPressedThisFrame) Note("보통");
            else if (k.digit3Key.wasPressedThisFrame) Note("좋음");
            else if (k.lKey.wasPressedThisFrame) Note("길을 잃었다");

            if (!showPanel) return;

            if (k.upArrowKey.wasPressedThisFrame) { selected = (selected + KnobCount - 1) % KnobCount; textDirty = true; }
            else if (k.downArrowKey.wasPressedThisFrame) { selected = (selected + 1) % KnobCount; textDirty = true; }

            int dir = HeldStep(k);
            if (dir != 0) Change((Knob)selected, dir);

            if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) Regenerate();
            else if (k.pageDownKey.wasPressedThisFrame) UsePreset(presetIndex + 1);
            else if (k.pageUpKey.wasPressedThisFrame) UsePreset(presetIndex - 1);
            else if (k.backspaceKey.wasPressedThisFrame) UsePreset(0);
        }

        /// <summary>왼쪽·오른쪽 글쇠. 누르고 있으면 조금 뒤부터 이어서 바뀐다.</summary>
        int HeldStep(Keyboard k)
        {
            int dir = (k.rightArrowKey.isPressed ? 1 : 0) - (k.leftArrowKey.isPressed ? 1 : 0);
            if (dir == 0) { heldDir = 0; return 0; }
            if (dir != heldDir) { heldDir = dir; nextRepeat = Time.unscaledTime + 0.4f; return dir; }
            if (Time.unscaledTime < nextRepeat) return 0;
            nextRepeat = Time.unscaledTime + 0.08f;
            return dir;
        }

        // ───────────────────────────────── 값 바꾸기

        /// <summary>값 묶음을 고르고 바로 다시 만든다. 번호는 돌아간다 (끝 다음이 처음).</summary>
        public void UsePreset(int index)
        {
            if (presets.Count == 0) return;
            presetIndex = ((index % presets.Count) + presets.Count) % presets.Count;
            current.CopyFrom(presets[presetIndex]);
            edited = false;
            Regenerate();
        }

        /// <summary>값 하나를 한 칸 올리거나 내린다 (dir 은 +1 또는 -1). 맵은 Regenerate 를 불러야 바뀐다. 안개와 손전등은 바로 바뀐다.</summary>
        public void Change(Knob knob, int dir)
        {
            switch (knob)
            {
                case Knob.LoopLinks: current.loopLinkScale = Step(current.loopLinkScale, dir, 0.25f, 0f, 3f); break;
                case Knob.JoinChance: current.joinChanceScale = Step(current.joinChanceScale, dir, 0.1f, 0f, 2f); break;
                case Knob.Detour: current.detourOffset = Mathf.Clamp(current.detourOffset + dir, -3, 8); break;
                case Knob.LinkLength: current.linkLengthOffset = Mathf.Clamp(current.linkLengthOffset + dir, -4, 12); break;
                case Knob.Junction: current.junctionWeightScale = Step(current.junctionWeightScale, dir, 0.25f, 0f, 4f); break;
                case Knob.UpperPath: current.upperPathScale = Step(current.upperPathScale, dir, 0.25f, 0f, 3f); break;
                case Knob.Size: current.sizeScale = Step(current.sizeScale, dir, 0.1f, 0.5f, 1.6f); break;
                case Knob.MinLoopRatio:
                    float now = current.minLoopRatio >= 0f ? current.minLoopRatio : source.minLoopModuleRatio;
                    current.minLoopRatio = Step(now, dir, 0.05f, 0f, 0.8f);
                    break;
                case Knob.Fog: fog = Step(fog, dir, 0.002f, 0f, 0.06f); ApplySight(); textDirty = true; return;
                case Knob.Flashlight: flashlightRange = Step(flashlightRange, dir, 2f, 8f, 60f); ApplySight(); textDirty = true; return;
            }
            edited = true;
            pending = true;
            current.Apply(source, work);   // 패널에 바뀐 뒤의 값을 보여 주려고 미리 적는다. 지어진 맵은 그대로다
            textDirty = true;
        }

        static float Step(float value, int dir, float step, float min, float max) =>
            Mathf.Clamp(Mathf.Round((value + dir * step) / step) * step, min, max);

        void ApplySight()
        {
            builder.fogDensity = fog;
            if (builder.darkAtmosphere && Application.isPlaying) RenderSettings.fogDensity = fog;
            if (walker != null)
            {
                walker.flashlightRange = flashlightRange;
                if (walker.flashlight != null) walker.flashlight.range = flashlightRange;
            }
        }

        /// <summary>패널의 값과 지금 시드로 맵을 다시 만들고, 플레이어를 시작 자리로 옮기고, 시야를 다시 잰다.</summary>
        public void Regenerate()
        {
            current.Apply(source, work);
            layout = builder.Rebuild(work, seed);
            applied.CopyFrom(current);
            appliedEdited = edited;
            pending = false;
            if (walker != null) walker.Respawn();
            MeasureSight();
            textDirty = true;
        }

        void MeasureSight()
        {
            Physics.SyncTransforms();
            sight = MapSightProbe.Measure(layout, builder.transform, gameObject.scene.GetPhysicsScene(), sightMaxDistance, sightLongDistance);
        }

        // ───────────────────────────────── 패널

        /// <summary>패널에 보일 글. 값이 바뀌었을 때만 다시 만든다.</summary>
        public string BuildPanelText()
        {
            var sb = text;
            sb.Clear();
            sb.Append("<b>값 바꿔 걷기</b>   F1 (또는 `) 닫기\n");
            sb.Append("묶음 ").Append(presetIndex + 1).Append(" / ").Append(presets.Count).Append(": ").Append(current.label);
            if (edited) sb.Append(" + 고친 값");
            sb.Append("   (PageUp · PageDown)\n");
            sb.Append("시드 ").Append(seed);
            if (layout != null) sb.Append(" (").Append(layout.attempt + 1).Append("번째 시도)");
            sb.Append("   N 다음 시드 · B 이전 시드\n\n");

            for (int i = 0; i < KnobCount; i++)
            {
                bool on = i == selected;
                sb.Append(on ? "<color=#ffd24a>▶ " : "   ");
                Describe((Knob)i, sb);
                sb.Append(on ? "</color>\n" : "\n");
            }
            sb.Append("\n↑↓ 고르기 · ←→ 바꾸기 · Enter 다시 만들기 · Backspace 설정대로\n");
            if (pending) sb.Append("<color=#7ad1ff>값을 바꿨다. Enter 를 눌러야 맵에 들어간다.</color>\n");

            if (layout != null)
            {
                var s = layout.stats;
                sb.Append("\n지금 맵: 조각 ").Append(s.modules).Append(", 칸 ").Append(s.cells)
                  .Append(", 고리 위의 조각 ").Append((s.LoopModuleRatio * 100f).ToString("0")).Append("%")
                  .Append(", 막다른 조각 ").Append(s.moduleDeadEnds)
                  .Append(", 갈림 ").Append(s.junctions)
                  .Append(", 고리 크기 ").Append(s.loopSize.ToString("0.0"))
                  .Append(", 고리 잇기 ").Append(s.loopLinks).Append("개 (목표 ").Append(s.loopLinkTarget).Append(")")
                  .Append(", 가장 깊은 곳 ").Append(s.deepest)
                  .Append(", 윗길 ").Append(s.upperCells).Append("칸")
                  .Append(", 관문 ").Append(s.gates).Append('\n');
                sb.Append("시야: 바닥 평균 ").Append(sight.groundAverage.ToString("0.0")).Append(" m (")
                  .Append(sightLongDistance.ToString("0")).Append(" m 넘게 트인 방향 ").Append((sight.groundLongShare * 100f).ToString("0")).Append("%)");
                if (sight.upperPoints > 0) sb.Append(", 윗길 위 평균 ").Append(sight.upperAverage.ToString("0.0")).Append(" m");
                sb.Append('\n');
                if (sight.zoneAverage != null && sight.zoneAverage.Length > 1)
                {
                    sb.Append("구역별 시야:");
                    for (int z = 0; z < sight.zoneAverage.Length && z < source.zones.Count; z++)
                        sb.Append(z > 0 ? " · " : " ").Append(source.zones[z] != null ? source.zones[z].label : "?").Append(' ').Append(sight.zoneAverage[z].ToString("0.0")).Append(" m");
                    sb.Append('\n');
                }
                for (int i = 0; i < layout.problems.Count; i++)
                    sb.Append("<color=#ff7a6a>검증에서 걸림: ").Append(layout.problems[i]).Append("</color>\n");
            }
            sb.Append("\n1 별로 · 2 보통 · 3 좋음 · L 여기서 길을 잃었다  →  ").Append(notesFile);
            return sb.ToString();
        }

        void Describe(Knob knob, StringBuilder sb)
        {
            var first = source.zones.Count > 0 ? source.zones[0] : null;
            var w = work.zones.Count > 0 ? work.zones[0] : null;
            string zone = first != null ? first.label : "";
            switch (knob)
            {
                case Knob.LoopLinks:
                    sb.Append("고리 잇기의 목표 수  ×").Append(current.loopLinkScale.ToString("0.00"));
                    if (w != null) sb.Append("   (").Append(zone).Append(' ').Append(w.loopLinks.x).Append(" ~ ").Append(w.loopLinks.y).Append("개. 줄일 때만 듣는다)");
                    break;
                case Knob.JoinChance:
                    sb.Append("마주 본 문을 이을 확률  ×").Append(current.joinChanceScale.ToString("0.0"));
                    if (w != null) sb.Append("   (").Append(zone).Append(' ').Append(w.loopChance.ToString("0.00")).Append(")");
                    break;
                case Knob.Detour:
                    sb.Append("고리의 최소 크기  ").Append(current.detourOffset.ToString("+0;-0;0"));
                    if (w != null) sb.Append("   (").Append(zone).Append(' ').Append(w.loopLinkMinDetour).Append("조각 넘게 돌아야 잇는다)");
                    break;
                case Knob.LinkLength:
                    sb.Append("잇는 길의 최대 길이  ").Append(current.linkLengthOffset.ToString("+0;-0;0"));
                    if (w != null) sb.Append("   (").Append(zone).Append(' ').Append(w.loopLinkMaxCells).Append("칸)");
                    break;
                case Knob.Junction:
                    sb.Append("갈림 조각의 가중치  ×").Append(current.junctionWeightScale.ToString("0.00"));
                    break;
                case Knob.UpperPath:
                    sb.Append("윗길 칸 수  ×").Append(current.upperPathScale.ToString("0.00"));
                    if (w != null) sb.Append("   (").Append(zone).Append(' ').Append(w.upperPathCells.x).Append(" ~ ").Append(w.upperPathCells.y).Append("칸)");
                    break;
                case Knob.Size:
                    sb.Append("구역의 넓이  ×").Append(current.sizeScale.ToString("0.0"));
                    if (w != null) sb.Append("   (").Append(zone).Append(' ').Append(w.cellBudget.x).Append(" ~ ").Append(w.cellBudget.y).Append("칸)");
                    break;
                case Knob.MinLoopRatio:
                    sb.Append("고리 위의 조각 최소 비율 (검증)  ").Append((work.minLoopModuleRatio * 100f).ToString("0")).Append("%");
                    break;
                case Knob.Fog:
                    sb.Append("안개 농도  ").Append(fog.ToString("0.000")).Append("   (바로 바뀐다)");
                    break;
                case Knob.Flashlight:
                    sb.Append("손전등 거리  ").Append(flashlightRange.ToString("0")).Append(" m   (바로 바뀐다)");
                    break;
            }
        }

        void OnGUI()
        {
            if (source == null || Event.current.type != EventType.Repaint) return;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true, wordWrap = true, alignment = TextAnchor.UpperLeft };
                style.normal.textColor = Color.white;
            }
            float scale = Mathf.Max(1f, Screen.height / 900f);
            var oldMatrix = GUI.matrix;
            var oldColor = GUI.color;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

            float y = 12f;
            if (showPanel)
            {
                if (textDirty)
                {
                    panelContent.text = BuildPanelText();
                    panelHeight = style.CalcHeight(panelContent, PanelWidth - 20f);
                    textDirty = false;
                }
                var rect = new Rect(12f, y, PanelWidth, panelHeight + 16f);
                GUI.color = new Color(0f, 0f, 0f, 0.74f);
                GUI.DrawTexture(rect, Texture2D.whiteTexture);
                GUI.color = oldColor;
                GUI.Label(new Rect(rect.x + 10f, rect.y + 8f, PanelWidth - 20f, panelHeight), panelContent, style);
                y = rect.yMax + 6f;
            }
            if (Time.unscaledTime < toastUntil)
            {
                float h = style.CalcHeight(toastContent, PanelWidth - 20f);
                var rect = new Rect(12f, y, PanelWidth, h + 12f);
                GUI.color = new Color(0f, 0f, 0f, 0.74f);
                GUI.DrawTexture(rect, Texture2D.whiteTexture);
                GUI.color = oldColor;
                GUI.Label(new Rect(rect.x + 10f, rect.y + 6f, PanelWidth - 20f, h), toastContent, style);
            }
            GUI.matrix = oldMatrix;
        }

        void Toast(string message)
        {
            toastContent.text = message;
            toastUntil = Time.unscaledTime + 3f;
        }

        // ───────────────────────────────── 기록

        const string Header =
            "때\t설정\t시드\t시도\t검증\t평가\t묶음\t고침\t고리 잇기 배율\t잇는 확률 배율\t고리 최소 크기 더함\t잇는 길 길이 더함\t갈림 가중치 배율\t윗길 배율\t넓이 배율\t고리 위의 조각 최소 비율\t안개 농도\t손전등 거리" +
            "\t조각\t칸\t고리 위의 조각(%)\t막다른 조각\t갈림\t고리 크기\t고리 잇기\t고리 잇기 목표\t가장 깊은 곳\t윗길 칸\t관문\t바닥 시야(m)\t멀리 트인 방향(%)\t윗길 위 시야(m)\t서 있던 구역\t서 있던 조각\t서 있던 칸";

        public string NotesPath =>
            Path.IsPathRooted(notesFile) ? notesFile : Path.GetFullPath(Path.Combine(Application.dataPath, "..", notesFile));

        /// <summary>
        /// 지금 지어진 맵에 대한 평가 한 줄을 파일에 덧붙인다. 그 맵을 만든 값, 시드, 재어 본 값, 플레이어가 서 있는 자리를 함께 적는다.
        /// 걸으면서 누른 것을 나중에 모아 "마음에 드는 값의 범위"를 정하는 데 쓴다.
        /// </summary>
        public void Note(string rating)
        {
            if (layout == null) return;
            var inv = CultureInfo.InvariantCulture;
            var s = layout.stats;
            var sb = note;
            sb.Clear();
            try
            {
                string path = NotesPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (!File.Exists(path)) sb.Append(Header).Append('\n');

                sb.Append(System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv)).Append('\t')
                  .Append(source.name).Append('\t').Append(layout.seed).Append('\t').Append(layout.attempt + 1).Append('\t')
                  .Append(layout.Valid ? "통과" : "걸림").Append('\t').Append(rating).Append('\t')
                  .Append(applied.label).Append('\t').Append(appliedEdited ? "고침" : "-").Append('\t')
                  .Append(applied.loopLinkScale.ToString("0.##", inv)).Append('\t')
                  .Append(applied.joinChanceScale.ToString("0.##", inv)).Append('\t')
                  .Append(applied.detourOffset.ToString(inv)).Append('\t')
                  .Append(applied.linkLengthOffset.ToString(inv)).Append('\t')
                  .Append(applied.junctionWeightScale.ToString("0.##", inv)).Append('\t')
                  .Append(applied.upperPathScale.ToString("0.##", inv)).Append('\t')
                  .Append(applied.sizeScale.ToString("0.##", inv)).Append('\t')
                  .Append(layout.settings.minLoopModuleRatio.ToString("0.##", inv)).Append('\t')
                  .Append(fog.ToString("0.###", inv)).Append('\t')
                  .Append(flashlightRange.ToString("0", inv)).Append('\t')
                  .Append(s.modules).Append('\t').Append(s.cells).Append('\t')
                  .Append((s.LoopModuleRatio * 100f).ToString("0", inv)).Append('\t')
                  .Append(s.moduleDeadEnds).Append('\t').Append(s.junctions).Append('\t')
                  .Append(s.loopSize.ToString("0.0", inv)).Append('\t')
                  .Append(s.loopLinks).Append('\t').Append(s.loopLinkTarget).Append('\t')
                  .Append(s.deepest).Append('\t').Append(s.upperCells).Append('\t').Append(s.gates).Append('\t')
                  .Append(sight.groundAverage.ToString("0.0", inv)).Append('\t')
                  .Append((sight.groundLongShare * 100f).ToString("0", inv)).Append('\t')
                  .Append(sight.upperAverage.ToString("0.0", inv)).Append('\t');
                AppendStandingPlace(sb);
                sb.Append('\n');
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
                Toast("적었다: " + rating + "  (시드 " + layout.seed + ", " + applied.label + (appliedEdited ? " + 고친 값" : "") + ")");
            }
            catch (IOException e) { Toast("적지 못했다: " + e.Message); }
            catch (System.UnauthorizedAccessException e) { Toast("적지 못했다: " + e.Message); }
        }

        /// <summary>플레이어가 서 있는 구역, 조각, 칸을 적는다.</summary>
        void AppendStandingPlace(StringBuilder sb)
        {
            if (walker == null) { sb.Append("\t\t"); return; }
            float cs = layout.settings.CellSize, lh = layout.settings.LevelHeight;
            var local = builder.transform.InverseTransformPoint(walker.transform.position);
            var cell = new Vector3Int(Mathf.FloorToInt(local.x / cs), Mathf.Max(0, Mathf.FloorToInt((local.y + 0.5f) / lh)), Mathf.FloorToInt(local.z / cs));
            if (!layout.occupancy.TryGetValue(cell, out int index))
            {
                cell.y = 0;
                if (!layout.occupancy.TryGetValue(cell, out index)) index = -1;
            }
            if (index < 0) { sb.Append("\t\t").Append(cell.x).Append(',').Append(cell.y).Append(',').Append(cell.z); return; }
            var module = layout.modules[index];
            var zones = layout.settings.zones;
            var zone = module.zoneIndex >= 0 && module.zoneIndex < zones.Count ? zones[module.zoneIndex] : null;
            sb.Append(zone != null ? zone.label : "").Append('\t')
              .Append(module.prefab != null ? module.prefab.name : "").Append('\t')
              .Append(cell.x).Append(',').Append(cell.y).Append(',').Append(cell.z);
        }
    }
}
