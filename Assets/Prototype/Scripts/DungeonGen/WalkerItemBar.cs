using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 확인용 걷기의 아이템 하나 (PM 요청 2026-12-19: 아이템을 하나씩 시험해 볼 수 있게). 게임의 아이템이 아니다.
    /// 새 아이템은 이 클래스를 상속한 컴포넌트를 만들어 <see cref="DungeonWalker.Spawn"/> 에서 붙이면 슬롯에 순서대로 들어간다.
    /// </summary>
    public abstract class WalkerItem : MonoBehaviour
    {
        /// <summary>슬롯에 보이는 이름.</summary>
        public abstract string Label { get; }
        /// <summary>이 아이템이 골라져 있는지. <see cref="WalkerItemBar"/> 가 바꾼다.</summary>
        public bool Selected { get; private set; }
        /// <summary>참인 동안에는 마우스 휠이 슬롯을 바꾸지 않는다 (아이템이 휠을 쓰는 중).</summary>
        public virtual bool HoldsScroll => false;
        /// <summary>화면 아래에 보일 안내 (리치 텍스트).</summary>
        public virtual string Hint => "E: 쓰기";
        /// <summary>골라진 채로 E 를 눌렀을 때.</summary>
        public abstract void Use();
        /// <summary>슬롯과 상관없이 E 로 할 일이 있으면 하고 참을 돌려준다 (예: 놓인 사다리 타기). 참이면 Use 는 불리지 않는다.</summary>
        public virtual bool TryInteract() => false;
        protected virtual void OnSelected() { }
        protected virtual void OnDeselected() { }

        internal void SetSelected(bool on)
        {
            if (Selected == on) return;
            Selected = on;
            if (on) OnSelected(); else OnDeselected();
        }
    }

    /// <summary>
    /// 확인용 걷기의 아이템 슬롯. 숫자 키나 마우스 휠로 슬롯을 고르고 E 로 고른 아이템을 쓴다.
    /// 슬롯은 같은 오브젝트에 붙은 <see cref="WalkerItem"/> 들이 붙은 순서대로 채우고, 남는 칸은 비어 있다.
    /// </summary>
    [RequireComponent(typeof(DungeonWalker))]
    public class WalkerItemBar : MonoBehaviour
    {
        public int slotCount = 5;

        readonly List<WalkerItem> items = new List<WalkerItem>();
        KeyControl[] digitKeys;
        int selected;
        GUIStyle slotStyle, hintStyle;
        string[] slotLabels;

        WalkerItem Current => selected < items.Count ? items[selected] : null;

        void Start()
        {
            GetComponents(items);
            slotCount = Mathf.Clamp(Mathf.Max(slotCount, items.Count), 1, 9);
            slotLabels = new string[slotCount];
            for (int i = 0; i < slotCount; i++) slotLabels[i] = (i + 1) + "\n" + (i < items.Count ? items[i].Label : "-");
            Select(0);
        }

        void Select(int index)
        {
            index = ((index % slotCount) + slotCount) % slotCount;
            WalkerItem before = Current;
            selected = index;
            WalkerItem after = Current;
            if (before != null && before != after) before.SetSelected(false);
            if (after != null) after.SetSelected(true);
        }

        void Update()
        {
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (keyboard == null || slotLabels == null) return;
            if (digitKeys == null)
                digitKeys = new[] { keyboard.digit1Key, keyboard.digit2Key, keyboard.digit3Key, keyboard.digit4Key, keyboard.digit5Key, keyboard.digit6Key, keyboard.digit7Key, keyboard.digit8Key, keyboard.digit9Key };

            for (int i = 0; i < slotCount && i < digitKeys.Length; i++)
                if (digitKeys[i].wasPressedThisFrame && i != selected) { Select(i); break; }

            WalkerItem current = Current;
            if (mouse != null && (current == null || !current.HoldsScroll))
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (scroll > 0.01f) Select(selected - 1); else if (scroll < -0.01f) Select(selected + 1);
            }

            if (keyboard.eKey.wasPressedThisFrame)
            {
                bool handled = false;
                for (int i = 0; i < items.Count && !handled; i++) handled = items[i].TryInteract();
                if (!handled && Current != null) Current.Use();
            }
        }

        void OnGUI()
        {
            if (slotLabels == null) return;
            if (slotStyle == null)
            {
                slotStyle = new GUIStyle(GUI.skin.box) { fontSize = 13, alignment = TextAnchor.MiddleCenter, wordWrap = true };
                hintStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = true, alignment = TextAnchor.LowerCenter };
            }
            const float size = 64f, gap = 6f;
            float width = slotCount * size + (slotCount - 1) * gap;
            float x = (Screen.width - width) * 0.5f, y = Screen.height - size - 14f;
            for (int i = 0; i < slotCount; i++)
            {
                GUI.color = i == selected ? new Color(1f, 0.9f, 0.4f, 1f) : new Color(1f, 1f, 1f, 0.6f);
                GUI.Box(new Rect(x + i * (size + gap), y, size, size), slotLabels[i], slotStyle);
            }
            GUI.color = Color.white;
            WalkerItem current = Current;
            if (current != null)
            {
                var rect = new Rect(Screen.width * 0.5f - 420f, y - 58f, 840f, 52f);
                GUI.Box(new Rect(rect.x + 120f, rect.y, rect.width - 240f, rect.height), GUIContent.none);
                GUI.Label(rect, current.Hint, hintStyle);
            }
        }
    }
}
