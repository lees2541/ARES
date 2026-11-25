using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 연결부 유형. 조각과 조각을 잇는 출입구의 규격(구멍 크기)을 정한다.
    /// 조각은 이 크기대로 구멍만 비워 두고, 문틀 같은 모양은 생성기가 짓는 단계에서 붙인다.
    /// </summary>
    [CreateAssetMenu(menuName = "Dungeon Prototype/Map Gen/Socket Type", fileName = "Socket_")]
    public class SocketType : ScriptableObject
    {
        [Tooltip("인스펙터와 씬 화면에 보이는 이름.")]
        public string label = "연결부";

        [Tooltip("구멍의 폭(m). 변의 가운데에 온다.")]
        [Min(0.5f)] public float width = 1.5f;

        [Tooltip("구멍의 높이(m). 바닥에서 시작한다.")]
        [Min(0.5f)] public float height = 2.3f;

        [Tooltip("씬 화면에서 이 유형을 그리는 색.")]
        public Color gizmoColor = new Color(0.2f, 0.7f, 1f);

        [Tooltip("같은 유형 말고도 이어질 수 있는 유형 (맞춤 표). 비워 두면 같은 유형끼리만 이어진다.")]
        public List<SocketType> alsoMatches = new List<SocketType>();

        /// <summary>두 유형이 이어질 수 있는지. 어느 한쪽의 맞춤 표에 있으면 된다.</summary>
        public bool Matches(SocketType other)
        {
            if (other == null) return false;
            if (other == this) return true;
            return alsoMatches.Contains(other) || other.alsoMatches.Contains(this);
        }
    }
}
