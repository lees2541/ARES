using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 두 층을 오가는 받침(엘리베이터). 프로토타입용이다.
    /// 받침 위에 누가 올라서 잠깐 서 있으면 다른 층으로 간다. 받침이 없는 층에서 부르는 자리에 서 있으면 그 층으로 온다.
    /// 버튼이 아니라 "서 있기"로 움직이므로 플레이어와 민간인이 같은 방법으로 쓴다.
    ///
    /// PM 방향 (2026-11-26): 민간인이 엘리베이터를 스스로 작동할 수 있게 한다.
    /// 길찾기에서는 이 조각에 붙은 NavMeshLink 가 아래층과 위층을 잇는다. 민간인(NavMeshAgent)은 링크를 지날 때
    /// Call 로 받침을 부르고, 받침에 올라 Arrived 를 기다리면 된다. 받침 위의 CharacterController 와 NavMeshAgent 는 받침이 함께 옮긴다.
    /// 민간인 쪽의 링크 통과 코드는 아직 없다 (이 프로토타입에는 민간인이 없다).
    /// </summary>
    public class MapElevator : MonoBehaviour
    {
        [Tooltip("움직이는 받침. 이 스크립트가 붙은 오브젝트의 자식이어야 한다. 시작할 때의 높이가 아래층이다.")]
        public Transform platform;
        [Tooltip("위층까지의 높이(m).")]
        [Min(0.5f)] public float travel = 4f;
        [Tooltip("받침의 속력(m/s).")]
        [Min(0.1f)] public float speed = 1.4f;
        [Tooltip("받침 위에 이만큼(초) 서 있으면 움직인다.")]
        [Min(0f)] public float boardTime = 0.8f;
        [Tooltip("받침 위에 서 있는 것을 찾는 상자 (받침 기준 가운데와 크기).")]
        public Vector3 riderCenter = new Vector3(0f, 1.3f, 0f);
        public Vector3 riderSize = new Vector3(2.4f, 1.8f, 2.6f);
        [Tooltip("아래층과 위층에서 받침을 부르는 자리 (이 오브젝트 기준 가운데). 크기는 callSize.")]
        public Vector3 callBottom = new Vector3(0f, 1f, -2.2f);
        public Vector3 callTop = new Vector3(0f, 5f, 2.2f);
        public Vector3 callSize = new Vector3(2.4f, 1.8f, 1.2f);

        /// <summary>받침이 지금 있는(또는 가고 있는) 층. 0 = 아래, 1 = 위.</summary>
        public int Level { get; private set; }
        public bool Moving { get; private set; }
        /// <summary>받침이 층에 닿았을 때 (닿은 층).</summary>
        public event System.Action<int> Arrived;

        float bottomY, standing, calling;
        bool waitForEmpty;
        static readonly Collider[] buffer = new Collider[16];
        readonly List<Transform> riders = new List<Transform>();

        void Awake()
        {
            if (platform != null) bottomY = platform.localPosition.y;
        }

        /// <summary>받침을 이 층으로 부른다. 이미 그 층에 있거나 움직이는 중이면 아무 일도 없다.</summary>
        public void Call(int level)
        {
            if (Moving || platform == null || level == Level) return;
            Level = level;
            Moving = true;
        }

        void Update()
        {
            if (platform == null) return;
            if (Moving) { Step(); return; }

            FindRiders();
            if (riders.Count == 0) { waitForEmpty = false; standing = 0f; }
            else
            {
                // 막 도착했을 때는 내릴 틈을 준다. 계속 서 있으면 다시 간다
                standing += Time.deltaTime;
                if (standing >= (waitForEmpty ? boardTime + 3f : boardTime)) { Call(1 - Level); return; }
            }

            // 받침이 없는 층에서 기다리는 것이 있으면 그 층으로 간다
            var waitAt = transform.TransformPoint(Level == 0 ? callTop : callBottom);
            bool someone = riders.Count == 0 && CountBodies(waitAt, callSize) > 0;
            calling = someone ? calling + Time.deltaTime : 0f;
            if (calling >= boardTime) Call(1 - Level);
        }

        void Step()
        {
            float targetY = bottomY + (Level == 1 ? travel : 0f);
            var p = platform.localPosition;
            float newY = Mathf.MoveTowards(p.y, targetY, speed * Time.deltaTime);
            float delta = newY - p.y;
            FindRiders();
            platform.localPosition = new Vector3(p.x, newY, p.z);
            // 받침 위의 것들을 함께 옮긴다. CharacterController 는 움직이는 바닥을 따라가지 않기 때문이다
            for (int i = 0; i < riders.Count; i++)
            {
                var cc = riders[i].GetComponent<CharacterController>();
                if (cc != null) { cc.enabled = false; riders[i].position += Vector3.up * delta; cc.enabled = true; }
                else riders[i].position += Vector3.up * delta;
            }
            if (!Mathf.Approximately(newY, targetY)) return;
            Moving = false; standing = 0f; calling = 0f; waitForEmpty = true;
            Arrived?.Invoke(Level);
        }

        void FindRiders()
        {
            riders.Clear();
            int n = Physics.OverlapBoxNonAlloc(platform.TransformPoint(riderCenter), riderSize * 0.5f, buffer, platform.rotation, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var body = BodyOf(buffer[i]);
                if (body != null && !riders.Contains(body)) riders.Add(body);
            }
        }

        int CountBodies(Vector3 center, Vector3 size)
        {
            int n = Physics.OverlapBoxNonAlloc(center, size * 0.5f, buffer, transform.rotation, ~0, QueryTriggerInteraction.Ignore);
            int bodies = 0;
            for (int i = 0; i < n; i++) if (BodyOf(buffer[i]) != null) bodies++;
            return bodies;
        }

        /// <summary>움직이는 것(플레이어, 민간인, 엔티티)의 뿌리. 맵의 고정된 콜라이더면 null.</summary>
        static Transform BodyOf(Collider c)
        {
            var cc = c.GetComponentInParent<CharacterController>();
            if (cc != null) return cc.transform;
            var agent = c.GetComponentInParent<UnityEngine.AI.NavMeshAgent>();
            if (agent != null) return agent.transform;
            return null;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.6f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(callBottom, callSize);
            Gizmos.DrawWireCube(callTop, callSize);
            if (platform == null) return;
            Gizmos.matrix = platform.localToWorldMatrix;
            Gizmos.DrawWireCube(riderCenter, riderSize);
        }
    }
}
