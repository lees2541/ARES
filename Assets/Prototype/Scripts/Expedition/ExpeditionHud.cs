using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DungeonProto.Expedition
{
    /// <summary>
    /// 프로토타입의 화면 표시. 가운데 점, 왼쪽 위의 상태 글, 바라본 것의 안내, 잠깐 뜨는 글, 포탈을 탈 때의 화면 색.
    /// H 로 조작 안내를 열고 닫는다. 글은 상태가 바뀌었을 때만 다시 만든다 (ExpeditionGame.Version).
    /// </summary>
    public class ExpeditionHud : MonoBehaviour
    {
        public ExpeditionGame game;
        public bool showHelp = true;
        [Tooltip("포탈을 탈 때 화면 색이 사라지는 데 걸리는 시간(초).")]
        public float flashSeconds = 0.6f;

        readonly StringBuilder text = new StringBuilder(512);
        readonly GUIContent statusContent = new GUIContent();
        readonly GUIContent promptContent = new GUIContent();
        readonly GUIContent toastContent = new GUIContent();
        GUIStyle style, centered;
        int shownVersion = -1, promptVersion = -1;
        bool shownRecording;
        ExpeditionInteractable shownAim;
        float statusHeight;

        const float PanelWidth = 430f;

        void Awake()
        {
            useGUILayout = false;
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.hKey.wasPressedThisFrame) { showHelp = !showHelp; shownVersion = -1; }
        }

        /// <summary>왼쪽 위에 보이는 상태 글.</summary>
        public string BuildStatusText()
        {
            var state = game.State;
            var settings = game.settings;
            var player = game.Player;
            var sb = text;
            sb.Clear();
            sb.Append(game.InBase ? "<b>기지</b>" : "<b>던전</b>");
            if (settings.sequenceFeedback == SequenceFeedback.ResultAndProgress)
                sb.Append("   포탈 차례 ").Append(state.Progress).Append(" / ").Append(state.plan.sequence.Length);
            sb.Append("   탈출 ").Append(state.Escapes).Append("번\n");

            sb.Append("손: ");
            switch (player != null ? player.Held : HeldItem.None)
            {
                case HeldItem.Recorder: sb.Append("지도 작성기"); break;
                case HeldItem.PrintedMap: sb.Append("출력한 지도"); break;
                case HeldItem.PinTool: sb.Append("핀 도구"); break;
                default: sb.Append("빈손"); break;
            }
            sb.Append('\n');

            sb.Append("지도 작성기: ").Append(state.RecorderOn ? "켜짐" : "꺼짐");
            if (player != null && player.Recording) sb.Append(" · <color=#7dff9a>기록 중</color>");
            else if (state.RecorderOn) sb.Append(game.InBase ? " · 기지에서는 기록되지 않는다" : " · <color=#ffd24a>손에 들어야 기록된다</color>");
            sb.Append(" · 담긴 기록 ").Append(state.recorder.Count).Append("칸\n");

            sb.Append("기지 지도: ").Append(state.baseMap.Count).Append("칸, 핀 ").Append(state.pins.Count).Append("개\n");
            sb.Append("출력한 지도: ");
            if (state.Printed == null) sb.Append("없음");
            else sb.Append(state.Printed.number).Append("번째 (").Append(state.Printed.map.Count).Append("칸, 핀 ").Append(state.Printed.pins.Count).Append("개)");

            if (game.CheatSequence)
            {
                sb.Append("\n<color=#ff9a7a>차례 보기 (F8): 포탈 위의 숫자가 타는 차례다.");
                float distance = game.DistanceToNextPortal();
                if (!game.InBase && distance >= 0f)
                    sb.Append(" 다음은 ").Append(state.Progress + 1).Append("번째, ").Append(distance.ToString("0")).Append(" m 떨어져 있다.");
                sb.Append("</color>");
            }

            if (showHelp)
            {
                sb.Append("\n\n1 지도 작성기 · R 전원 · 2 출력한 지도 · 3 핀 도구\n");
                sb.Append("마우스 오른쪽 든 것을 올려 보기 · E 쓰기 · F 손전등\n");
                sb.Append("기지: 업데이트 기기와 출력기는 E, 벽 지도는 핀 도구를 들고 마우스 왼쪽");
                if (settings.debugKeys) sb.Append("\n<color=#ff9a7a>시험용: F5 기지로 · F6 다음 차례의 포탈 앞으로 · F7 맵 전체 기록 · F8 포탈 차례 보기</color>");
                sb.Append("\nH 안내 닫기");
            }
            else sb.Append("\nH 조작 안내");
            return sb.ToString();
        }

        void OnGUI()
        {
            if (game == null || game.State == null || Event.current.type != EventType.Repaint) return;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true, wordWrap = true, alignment = TextAnchor.UpperLeft };
                style.normal.textColor = Color.white;
                centered = new GUIStyle(style) { alignment = TextAnchor.MiddleCenter, fontSize = 15 };
            }
            var oldColor = GUI.color;
            var oldMatrix = GUI.matrix;

            // 포탈을 탈 때의 화면 색
            float flash = 1f - (Time.unscaledTime - game.FlashStart) / Mathf.Max(0.05f, flashSeconds);
            if (flash > 0f && game.FlashStart > 0f)
            {
                var c = game.FlashColor; c.a = flash * 0.75f;
                GUI.color = c;
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = oldColor;
            }

            float scale = Mathf.Max(1f, Screen.height / 900f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale, height = Screen.height / scale;

            // 가운데 점
            GUI.color = new Color(1f, 1f, 1f, 0.8f);
            GUI.DrawTexture(new Rect(width * 0.5f - 2f, height * 0.5f - 2f, 4f, 4f), Texture2D.whiteTexture);
            GUI.color = oldColor;

            // 상태 글 (오른쪽 위. 왼쪽 위는 맵 생성의 값 바꿔 걷기 패널이 쓴다)
            var player = game.Player;
            bool recording = player != null && player.Recording;
            if (shownVersion != game.Version || shownRecording != recording)
            {
                shownVersion = game.Version; shownRecording = recording;
                statusContent.text = BuildStatusText();
                statusHeight = style.CalcHeight(statusContent, PanelWidth - 20f);
            }
            var panel = new Rect(width - PanelWidth - 12f, 12f, PanelWidth, statusHeight + 16f);
            Backdrop(panel, oldColor);
            GUI.Label(new Rect(panel.x + 10f, panel.y + 8f, PanelWidth - 20f, statusHeight), statusContent, style);

            // 바라본 것의 안내
            var aim = player != null ? player.Aimed : null;
            if (aim != null)
            {
                if (aim != shownAim || promptVersion != game.Version) { promptContent.text = game.PromptFor(aim.kind); promptVersion = game.Version; }
                var rect = new Rect(width * 0.5f - 260f, height * 0.74f, 520f, 30f);   // 가운데를 가리지 않게 아래쪽에 둔다 (벽 지도를 찍을 때)
                Backdrop(rect, oldColor);
                GUI.Label(rect, promptContent, centered);
            }
            shownAim = aim;

            // 잠깐 뜨는 글
            if (Time.unscaledTime < game.ToastUntil && !string.IsNullOrEmpty(game.ToastText))
            {
                if (toastContent.text != game.ToastText) toastContent.text = game.ToastText;
                float h = centered.CalcHeight(toastContent, 660f);
                var rect = new Rect(width * 0.5f - 340f, height - 110f - h, 680f, h + 14f);
                Backdrop(rect, oldColor);
                GUI.Label(new Rect(rect.x + 10f, rect.y + 7f, 660f, h), toastContent, centered);
            }

            GUI.matrix = oldMatrix;
            GUI.color = oldColor;
        }

        static void Backdrop(Rect rect, Color restore)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.72f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = restore;
        }
    }
}
