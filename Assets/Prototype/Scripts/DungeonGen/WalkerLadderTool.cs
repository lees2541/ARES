using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// Play 에서 사다리를 놓아 보는 확인용 아이템 (PM 요청 2026-12-19). 게임의 사다리 아이템이 아니다 (게임 규칙, 네트워크, 저장 없음).
    /// 아이템 슬롯(<see cref="WalkerItemBar"/>)에서 고른 뒤 E: 보는 곳에 반투명 사다리(미리보기)가 나온다.
    /// 미리보기에서 마우스 휠, 위·아래 화살표: 사다리 높이 조절 (0.5 m 씩, Shift 를 누르면 0.1 m 씩).
    /// 사다리 꼭대기 높이가 그 앞의 올라설 바닥과 맞으면 초록색이 되고, E 를 한 번 더 누르면(또는 왼쪽 버튼) 설치한다. 오른쪽 버튼이나 다른 슬롯을 고르면 그만둔다.
    /// 놓인 사다리 앞에서 W 로 붙어 오르고(W 위, S 아래, Space 뛰어내리기), 꼭대기에 닿으면 위 바닥으로 올라선다.
    /// 위에서는 사다리 꼭대기 가까이에서 E 를 누르면 사다리에 붙어 내려갈 수 있다 (어느 슬롯이든). Delete: 마지막에 놓은 사다리를 치운다.
    /// </summary>
    [RequireComponent(typeof(DungeonWalker))]
    public class WalkerLadderTool : WalkerItem
    {
        public float minHeight = 1f;
        public float maxHeight = 16f;
        public float aimDistance = 8f;
        [Tooltip("사다리 꼭대기와 올라설 바닥의 높이 차이가 이 값 안이면 설치할 수 있다 (m)")]
        public float fitTolerance = 0.45f;
        [Tooltip("사다리 꼭대기에서 이 거리 안의 앞쪽에서 올라설 바닥을 찾는다 (m)")]
        public float landingReach = 1.5f;
        public float climbSpeed = 3f;

        sealed class Ladder
        {
            public GameObject root;
            public Vector3 basePoint, forward, landing;
            public float height;
            public Vector3 Top => basePoint + Vector3.up * height;
            /// <summary>오르는 사람이 서는 자리(발)의 수평 위치.</summary>
            public Vector3 ClimbLine => basePoint - forward * 0.45f;
        }

        DungeonWalker walker;
        CharacterController controller;
        readonly List<Ladder> ladders = new List<Ladder>();
        Ladder climbing;

        bool previewing;
        float height = 4f;
        float builtHeight = -1f;
        GameObject ghost;
        Material ghostMaterial, ladderMaterial;
        readonly List<Renderer> ghostRenderers = new List<Renderer>();
        bool previewValid, previewOnGround;
        Vector3 previewBase, previewForward, previewLanding;
        string previewNote = "";
        // 물리 질의 버퍼 (매 프레임 할당하지 않는다)
        readonly RaycastHit[] hitBuffer = new RaycastHit[32];
        readonly Collider[] overlapBuffer = new Collider[8];

        public override string Label => "사다리";
        public override bool HoldsScroll => previewing;

        public override void Use()
        {
            if (climbing != null) return;
            if (!previewing) SetPreview(true);
            else if (previewValid) { Place(); SetPreview(false); }
        }

        protected override void OnDeselected() { if (previewing) SetPreview(false); }

        /// <summary>위에서: 놓인 사다리의 꼭대기 가까이에서 E 를 누르면 그 사다리를 탄다. 미리보기 중에는 하지 않는다.</summary>
        public override bool TryInteract()
        {
            if (previewing || climbing != null) return false;
            Vector3 feet = transform.position;
            for (int i = 0; i < ladders.Count; i++)
            {
                Ladder ladder = ladders[i];
                if (Mathf.Abs(feet.y - ladder.landing.y) < 0.8f
                    && Vector3.Distance(new Vector3(feet.x, 0f, feet.z), new Vector3(ladder.landing.x, 0f, ladder.landing.z)) < 1.8f)
                { Attach(ladder, ladder.Top.y - 1.0f); return true; }
            }
            return false;
        }

        public override string Hint
        {
            get
            {
                if (climbing != null) return "사다리: W 위, S 아래, Space 뛰어내리기";
                if (previewing)
                    return "사다리 " + height.ToString("0.0") + " m   " + (previewValid ? "<color=#66ff88>설치할 수 있습니다 (E)</color>" : "<color=#ff7766>" + previewNote + "</color>")
                        + "\n휠·화살표: 높이 (Shift 0.1 m)   오른쪽 버튼: 그만두기";
                return "E: 사다리 놓을 자리 보기" + (ladders.Count > 0 ? "   위에서 E: 사다리 타기   Delete: 마지막 사다리 치우기 (" + ladders.Count + ")" : "");
            }
        }

        void Awake()
        {
            walker = GetComponent<DungeonWalker>();
            controller = GetComponent<CharacterController>();
        }

        void OnDestroy()
        {
            if (ghost != null) Destroy(ghost);
            if (ghostMaterial != null) Destroy(ghostMaterial);
            if (ladderMaterial != null) Destroy(ladderMaterial);
            for (int i = 0; i < ladders.Count; i++)
                if (ladders[i].root != null) Destroy(ladders[i].root);
        }

        void Update()
        {
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (keyboard == null || walker == null || walker.Head == null) return;

            if (keyboard.deleteKey.wasPressedThisFrame && ladders.Count > 0) RemoveLast();

            if (previewing)
            {
                float step = keyboard.leftShiftKey.isPressed ? 0.1f : 0.5f;
                float change = 0f;
                if (mouse != null)
                {
                    float scroll = mouse.scroll.ReadValue().y;
                    if (scroll > 0.01f) change += step; else if (scroll < -0.01f) change -= step;
                }
                if (keyboard.upArrowKey.wasPressedThisFrame) change += step;
                if (keyboard.downArrowKey.wasPressedThisFrame) change -= step;
                if (change != 0f) height = Mathf.Clamp(Mathf.Round((height + change) * 10f) / 10f, minHeight, maxHeight);

                UpdatePreview();
                if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
                {
                    if (mouse.rightButton.wasPressedThisFrame) SetPreview(false);
                    else if (mouse.leftButton.wasPressedThisFrame && previewValid) { Place(); SetPreview(false); }
                }
            }

            UpdateClimb(keyboard);
        }

        // ---------------- 미리보기 ----------------

        void SetPreview(bool on)
        {
            previewing = on;
            if (!on) { if (ghost != null) ghost.SetActive(false); return; }
            if (ghost == null) { ghost = new GameObject("Ladder Preview (확인용)"); builtHeight = -1f; }
            ghost.SetActive(true);
        }

        void UpdatePreview()
        {
            Transform head = walker.Head;
            Vector3 flatForward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (flatForward.sqrMagnitude < 0.0001f) flatForward = transform.forward;
            flatForward.Normalize();

            previewOnGround = false; previewValid = false; previewNote = "";
            Vector3 probe; Vector3 forward = flatForward;
            if (Cast(head.position, head.forward, aimDistance, out RaycastHit hit))
            {
                if (hit.normal.y > 0.6f) { previewBase = hit.point; previewOnGround = true; probe = hit.point; }
                else
                {
                    Vector3 n = Vector3.ProjectOnPlane(hit.normal, Vector3.up);
                    if (Mathf.Abs(hit.normal.y) < 0.6f && n.sqrMagnitude > 0.01f) { forward = -n.normalized; probe = hit.point + n.normalized * 0.15f; }
                    else probe = hit.point - head.forward * 0.3f;
                    previewOnGround = DropToGround(probe, out previewBase);
                }
            }
            else
            {
                probe = head.position + head.forward * 3f;
                previewOnGround = DropToGround(probe, out previewBase);
            }
            previewForward = forward;
            if (!previewOnGround) { previewBase = probe; previewNote = "세울 바닥이 없습니다"; }
            else if (FindLanding(previewBase, forward, height, out previewLanding, out float gap)) previewValid = true;
            else previewNote = float.IsNaN(gap) ? "꼭대기 앞에 올라설 바닥이 없습니다" : "높이가 맞지 않습니다 (올라설 바닥까지 " + (gap > 0f ? "+" : "") + gap.ToString("0.0") + " m)";

            if (!Mathf.Approximately(builtHeight, height)) { BuildLadderMesh(ghost.transform, height, GhostMaterial(), ghostRenderers); builtHeight = height; }
            ghost.transform.SetPositionAndRotation(previewBase, Quaternion.LookRotation(forward, Vector3.up));
            GhostMaterial().color = previewValid ? new Color(0.2f, 1f, 0.4f, 0.45f) : new Color(1f, 0.25f, 0.2f, 0.4f);
        }

        bool DropToGround(Vector3 from, out Vector3 ground)
        {
            if (Cast(from + Vector3.up * 0.05f, Vector3.down, 40f, out RaycastHit hit) && hit.normal.y > 0.6f)
            { ground = hit.point; return true; }
            ground = from; return false;
        }

        /// <summary>
        /// 자기 몸(CharacterController)을 빼고 가장 가까운 충돌체를 찾는다.
        /// 눈이 몸의 캡슐 안에 있어서 그냥 쏘면 자기 몸에 닿고, 미리보기 밑이 눈높이에 생긴다 (2026-12-19 Play 확인에서 발견).
        /// </summary>
        bool Cast(Vector3 from, Vector3 direction, float distance, out RaycastHit nearest)
        {
            int count = Physics.RaycastNonAlloc(from, direction, hitBuffer, distance, ~0, QueryTriggerInteraction.Ignore);
            nearest = default;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                if (hitBuffer[i].collider == controller) continue;
                if (!found || hitBuffer[i].distance < nearest.distance) { nearest = hitBuffer[i]; found = true; }
            }
            return found;
        }

        /// <summary>캡슐 자리에 자기 몸 말고 다른 충돌체가 있는지.</summary>
        bool Blocked(Vector3 bottom, Vector3 top, float radius)
        {
            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, overlapBuffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (overlapBuffer[i] != controller) return true;
            return false;
        }

        /// <summary>
        /// 사다리 꼭대기 앞에서 올라설 바닥을 찾는다. 꼭대기와 높이가 맞는 바닥이 있으면 참.
        /// 없으면 gap 에 가장 가까운 바닥까지의 높이 차이(위가 +)를 준다. 바닥이 아예 없으면 NaN.
        /// </summary>
        bool FindLanding(Vector3 basePoint, Vector3 forward, float ladderHeight, out Vector3 landing, out float gap)
        {
            landing = Vector3.zero; gap = float.NaN;
            float topY = basePoint.y + ladderHeight;
            bool found = false; bool foundFree = false;
            float bestGap = float.MaxValue;
            for (float d = 0.1f; d <= landingReach + 0.001f; d += 0.05f)
            {
                // 높이가 맞는 바닥
                Vector3 from = new Vector3(basePoint.x, topY + 1.2f, basePoint.z) + forward * d;
                if (Cast(from, Vector3.down, 1.2f + fitTolerance + 0.05f, out RaycastHit hit)
                    && hit.normal.y > 0.6f && Mathf.Abs(hit.point.y - topY) <= fitTolerance && hit.point.y > basePoint.y + 0.5f)
                {
                    bool free = !Blocked(hit.point + Vector3.up * 0.45f, hit.point + Vector3.up * 1.4f, 0.33f);
                    if (!found || (free && !foundFree)) { landing = hit.point; found = true; foundFree = free; }
                    if (foundFree) break;
                }
                if (found) continue;
                // 안 맞을 때 알려 줄 높이 차이: 위에서 길게 내려 쏘아 처음 닿는 바닥
                Vector3 high = new Vector3(basePoint.x, basePoint.y + maxHeight + 2f, basePoint.z) + forward * d;
                int count = Physics.RaycastNonAlloc(high, Vector3.down, hitBuffer, maxHeight + 1.5f, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    if (hitBuffer[i].collider == controller || hitBuffer[i].normal.y <= 0.6f || hitBuffer[i].point.y < basePoint.y + 0.5f) continue;
                    float g = hitBuffer[i].point.y - topY;
                    if (Mathf.Abs(g) < Mathf.Abs(bestGap)) bestGap = g;
                }
            }
            if (!found && bestGap != float.MaxValue) gap = bestGap;
            return found;
        }

        // ---------------- 설치 ----------------

        void Place()
        {
            var ladder = new Ladder { basePoint = previewBase, forward = previewForward, height = height, landing = previewLanding };
            ladder.root = new GameObject("Ladder (확인용) " + height.ToString("0.0") + " m");
            ladder.root.transform.SetPositionAndRotation(previewBase, Quaternion.LookRotation(previewForward, Vector3.up));
            BuildLadderMesh(ladder.root.transform, height, LadderMaterial(), null);
            ladders.Add(ladder);
        }

        void RemoveLast()
        {
            Ladder last = ladders[ladders.Count - 1];
            ladders.RemoveAt(ladders.Count - 1);
            if (climbing == last) Detach();
            if (last.root != null) Destroy(last.root);
        }

        /// <summary>사다리 모양을 만든다: 세로대 둘과 0.3 m 마다 가로대. 충돌체는 없다 (오르내리기는 거리로 판단한다).</summary>
        static void BuildLadderMesh(Transform parent, float ladderHeight, Material material, List<Renderer> renderers)
        {
            for (int i = parent.childCount - 1; i >= 0; i--) Destroy(parent.GetChild(i).gameObject);
            if (renderers != null) renderers.Clear();
            for (int side = -1; side <= 1; side += 2)
                AddBar(parent, new Vector3(side * 0.22f, ladderHeight * 0.5f, 0f), new Vector3(0.05f, ladderHeight, 0.05f), material, renderers);
            for (float y = 0.3f; y < ladderHeight - 0.05f; y += 0.3f)
                AddBar(parent, new Vector3(0f, y, 0f), new Vector3(0.44f, 0.035f, 0.035f), material, renderers);
        }

        static void AddBar(Transform parent, Vector3 center, Vector3 size, Material material, List<Renderer> renderers)
        {
            GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            DestroyImmediate(bar.GetComponent<Collider>());
            bar.layer = 2; // Ignore Raycast
            bar.transform.SetParent(parent, false);
            bar.transform.localPosition = center;
            bar.transform.localScale = size;
            var renderer = bar.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (renderers != null) renderers.Add(renderer);
        }

        Material GhostMaterial()
        {
            if (ghostMaterial != null) return ghostMaterial;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader != null)
            {
                ghostMaterial = new Material(shader);
                ghostMaterial.SetFloat("_Surface", 1f);
                ghostMaterial.SetFloat("_Blend", 0f);
                ghostMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                ghostMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                ghostMaterial.SetFloat("_ZWrite", 0f);
                ghostMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                ghostMaterial.SetOverrideTag("RenderType", "Transparent");
                ghostMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            else ghostMaterial = new Material(Shader.Find("Sprites/Default"));
            return ghostMaterial;
        }

        Material LadderMaterial()
        {
            if (ladderMaterial != null) return ladderMaterial;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            ladderMaterial = new Material(shader) { color = new Color(0.95f, 0.75f, 0.15f, 1f) };
            return ladderMaterial;
        }

        // ---------------- 오르내리기 ----------------

        void UpdateClimb(Keyboard keyboard)
        {
            Vector3 feet = transform.position;
            if (climbing == null)
            {
                for (int i = 0; i < ladders.Count; i++)
                {
                    Ladder ladder = ladders[i];
                    // 아래에서: 사다리 앞에서 사다리 쪽으로 W
                    Vector3 flat = new Vector3(feet.x - ladder.basePoint.x, 0f, feet.z - ladder.basePoint.z);
                    bool inHeight = feet.y > ladder.basePoint.y - 0.3f && feet.y < ladder.Top.y - 0.3f;
                    if (inHeight && flat.magnitude < 0.9f && keyboard.wKey.isPressed && Vector3.Dot(transform.forward, ladder.forward) > 0.3f) { Attach(ladder, feet.y); return; }
                }
                return;
            }

            float input = 0f;
            if (keyboard.wKey.isPressed) input += 1f;
            if (keyboard.sKey.isPressed) input -= 1f;
            if (keyboard.spaceKey.wasPressedThisFrame) { Detach(); return; }

            float y = Mathf.Clamp(feet.y + input * climbSpeed * Time.deltaTime, climbing.basePoint.y + 0.02f, climbing.Top.y);
            Vector3 line = climbing.ClimbLine;
            Teleport(new Vector3(line.x, y, line.z));
            if (y >= climbing.Top.y - 0.02f && input > 0f)
            {
                Ladder done = climbing;
                Detach();
                Teleport(done.landing + Vector3.up * 0.05f);
            }
            else if (y <= climbing.basePoint.y + 0.03f && input < 0f) Detach();
        }

        void Attach(Ladder ladder, float feetY)
        {
            climbing = ladder;
            walker.movementSuspended = true;
            Vector3 line = ladder.ClimbLine;
            Teleport(new Vector3(line.x, Mathf.Clamp(feetY, ladder.basePoint.y + 0.02f, ladder.Top.y), line.z));
        }

        void Detach()
        {
            climbing = null;
            walker.movementSuspended = false;
        }

        void Teleport(Vector3 position)
        {
            controller.enabled = false;
            transform.position = position;
            controller.enabled = true;
        }
    }
}
