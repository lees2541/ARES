using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DungeonProto.DungeonGen
{
    /// <summary>소켓이 쓰일 수 있는 곳의 제한.</summary>
    public enum SocketUse
    {
        /// <summary>제한 없음.</summary>
        Any,
        /// <summary>주 경로를 잇는 데는 쓰지 않는다 (가지와 고리에만).</summary>
        NotOnMainPath,
        /// <summary>고리를 잇는 데만 쓴다.</summary>
        LoopOnly,
    }

    /// <summary>
    /// 조각에 놓인 소켓 하나. 조각이 다른 조각과 붙는 자리다.
    /// 이 오브젝트의 위치가 소켓 아래쪽 가운데이고, 앞쪽(파란 화살표, +Z)이 조각의 바깥이다.
    /// 자리의 규칙은 둘이다: 조각의 테두리(벽) 위에 있을 것, 높이가 층 높이의 배수일 것. 벽을 따라서는 어디에나 둘 수 있다
    /// (관리 창의 조각 미리보기에서 끌어 옮기면 자리 단위에 맞춰 붙는다).
    /// </summary>
    public class TileSocket : MonoBehaviour
    {
        /// <summary>반투명 상자를 그리는 자식 오브젝트의 이름. 실행 중에는 끈다.</summary>
        public const string VisualName = "Visual";

        public SocketType type;

        [Tooltip("이 소켓이 어디와도 이어지지 않았을 때 놓을 프리팹. 비워 두면 소켓 유형에 정한 것을 쓴다.")]
        public GameObject blockerOverride;

        [Header("역할")]
        [Tooltip("겸용 소켓: 같은 구역의 조각과 잇는 연결 소켓이면서, 다른 구역을 붙이는 출입구로도 쓰인다. 한 번에 한 가지로만 쓰인다.")]
        public bool alsoEntrance;

        [Tooltip("겸용 소켓이 출입구로 쓰일 때의 소켓 유형 (출입 소켓).")]
        public SocketType entranceType;

        [Header("등장")]
        [Tooltip("켜면 소켓 유형의 확률 대신 아래 값을 쓴다.")]
        public bool overrideChance;

        [Tooltip("이 소켓에서 가지나 고리가 뻗을 가능성의 무게. 1이 기본이다. 0이면 뻗지 않는다.")]
        public float chance = 1f;

        [Tooltip("반드시 이어져야 하는 소켓. 막히면 그 배치를 쓰지 않는다.")]
        public bool required;

        [Tooltip("이 소켓이 쓰일 수 있는 곳")]
        public SocketUse use = SocketUse.Any;

        [Header("상태에 따라 켤 것")]
        [Tooltip("이웃과 이어졌을 때 켜고, 막혔을 때 끄는 물체 (조각 안의 물체).")]
        public List<GameObject> showWhenLinked = new List<GameObject>();

        [Tooltip("막혔을 때 켜고, 이웃과 이어졌을 때 끄는 물체 (조각 안의 물체).")]
        public List<GameObject> showWhenBlocked = new List<GameObject>();

        /// <summary>같은 구역의 조각과 잇는 연결 소켓으로 쓰이는지.</summary>
        public bool ActsAsConnect => type != null && type.kind == SocketKind.Connect;

        /// <summary>다른 구역을 붙이는 출입구로 쓰이는지 (출입 소켓이거나 겸용 소켓).</summary>
        public bool ActsAsEntrance => type != null && (type.kind == SocketKind.Entrance || (alsoEntrance && entranceType != null));

        /// <summary>겸용 소켓인지: 연결 소켓이면서 출입구로도 쓰인다.</summary>
        public bool IsDual => type != null && type.kind == SocketKind.Connect && alsoEntrance && entranceType != null;

        /// <summary>출입구로 쓰일 때의 유형. 출입구로 쓰이지 않으면 null.</summary>
        public SocketType EntranceType
        {
            get
            {
                if (type == null) return null;
                if (type.kind == SocketKind.Entrance) return type;
                return alsoEntrance ? entranceType : null;
            }
        }

        /// <summary>이 소켓에서 가지나 고리가 뻗을 가능성의 무게: 따로 정했으면 그 값, 아니면 소켓 유형의 값.</summary>
        public float Chance => overrideChance ? Mathf.Max(0f, chance) : (type != null ? Mathf.Max(0f, type.defaultChance) : 1f);

        /// <summary>이어지지 않았을 때 놓을 프리팹.</summary>
        public GameObject Blocker => blockerOverride != null ? blockerOverride : (type != null ? type.blockerPrefab : null);

        void Awake()
        {
            // 반투명 상자는 편집할 때만 보인다
            if (!Application.isPlaying) return;
            Transform visual = transform.Find(VisualName);
            if (visual != null) visual.gameObject.SetActive(false);
        }

        void OnDrawGizmos()
        {
            Color c = type != null ? type.color : Color.magenta;
            c.a = 1f;
            Gizmos.color = c;
            Vector3 from = transform.position + Vector3.up * 0.1f;
            Vector3 to = from + transform.forward * 1.2f;
            Gizmos.DrawLine(from, to);
            Gizmos.DrawLine(to, to - transform.forward * 0.3f + transform.right * 0.2f);
            Gizmos.DrawLine(to, to - transform.forward * 0.3f - transform.right * 0.2f);
#if UNITY_EDITOR
            float h = type != null ? type.height : 2f;
            Handles.Label(transform.position + Vector3.up * (h + 0.3f), type != null ? type.Label : "소켓 유형 없음");
#endif
        }
    }
}
