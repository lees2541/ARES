using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DungeonProto.DungeonGen
{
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
