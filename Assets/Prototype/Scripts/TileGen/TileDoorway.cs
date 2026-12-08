using UnityEngine;
using DungeonProto.TileGen.Core;

namespace DungeonProto.TileGen
{
    /// <summary>
    /// 문 자리. 조각이 다른 조각과 붙을 수 있는 자리다. 조각 프리팹 안의 빈 오브젝트에 붙인다.
    /// 위치는 조각의 바깥 면, 칸 변의 가운데, 바닥 높이에 두고, 파란 축(Z)이 조각의 바깥을 향하게 한다.
    /// 생성기가 이 문 자리를 썼는지에 따라 아래 두 목록의 오브젝트를 켜고 끈다.
    /// </summary>
    public class TileDoorway : MonoBehaviour
    {
        [Tooltip("이 문 자리의 규격. 같은 소켓끼리만 붙는다")]
        public DoorSocket socket;

        [Tooltip("Any: 들어올 때도 나갈 때도 쓴다. EntranceOnly: 이 조각에는 반드시 이 문 자리로 들어온다. ExitOnly: 주 경로가 반드시 이 문 자리로 나간다")]
        public DoorwayRole role = DoorwayRole.Any;

        [Tooltip("다른 조각과 이어졌을 때 켜는 것 (문틀, 문). 이어지지 않으면 끈다")]
        public GameObject[] usedObjects = new GameObject[0];

        [Tooltip("이어지지 않았을 때 켜는 것 (벽, 셔터, 선반). 비워 두면 생성기가 기본 벽으로 막는다")]
        public GameObject[] unusedObjects = new GameObject[0];

        /// <summary>생성기가 이 문 자리를 다른 조각과 이었는지.</summary>
        public bool Connected { get; private set; }

        /// <summary>이어진 상대 문 자리. 이어지지 않았으면 null.</summary>
        public TileDoorway ConnectedTo { get; private set; }

        /// <summary>조각 원점에서 본 위치.</summary>
        public Vector3 LocalPositionIn(Transform tileRoot)
        {
            return tileRoot.InverseTransformPoint(transform.position);
        }

        /// <summary>조각 원점에서 본 방향. 0:+Z, 1:+X, 2:-Z, 3:-X.</summary>
        public int DirectionIn(Transform tileRoot)
        {
            Vector3 f = tileRoot.InverseTransformDirection(transform.forward);
            if (Mathf.Abs(f.x) > Mathf.Abs(f.z)) return f.x > 0f ? 1 : 3;
            return f.z > 0f ? 0 : 2;
        }

        /// <summary>생성기가 부른다. 이어졌는지에 따라 오브젝트를 켜고 끈다.</summary>
        public void Apply(bool connected, TileDoorway other)
        {
            Connected = connected;
            ConnectedTo = connected ? other : null;
            SetActive(usedObjects, connected);
            SetActive(unusedObjects, !connected);
        }

        static void SetActive(GameObject[] objects, bool active)
        {
            if (objects == null) return;
            for (int i = 0; i < objects.Length; i++)
                if (objects[i] != null) objects[i].SetActive(active);
        }

        void OnDrawGizmos()
        {
            Vector2 size = socket != null ? socket.size : new Vector2(2f, 2.6f);
            Color color = socket != null ? socket.gizmoColor : Color.magenta; // 소켓이 비어 있으면 눈에 띄게
            if (role == DoorwayRole.EntranceOnly) color = Color.green;
            else if (role == DoorwayRole.ExitOnly) color = new Color(1f, 0.5f, 0f);

            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = color;
            Gizmos.DrawWireCube(new Vector3(0f, size.y * 0.5f, 0f), new Vector3(size.x, size.y, 0.05f));
            // 바깥쪽을 가리키는 화살표
            Gizmos.DrawLine(new Vector3(0f, 0.1f, 0f), new Vector3(0f, 0.1f, 1f));
            Gizmos.DrawLine(new Vector3(0f, 0.1f, 1f), new Vector3(0.25f, 0.1f, 0.7f));
            Gizmos.DrawLine(new Vector3(0f, 0.1f, 1f), new Vector3(-0.25f, 0.1f, 0.7f));
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
