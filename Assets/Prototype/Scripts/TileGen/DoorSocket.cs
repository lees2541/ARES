using UnityEngine;

namespace DungeonProto.TileGen
{
    /// <summary>
    /// 소켓. 문 자리의 규격이다. 같은 소켓을 가진 문 자리끼리만 붙는다.
    /// 표준 소켓(문, 개방)은 모든 구역이 함께 쓰고, 구역 안에서만 쓰는 소켓은 담당자가 따로 만든다.
    /// </summary>
    [CreateAssetMenu(menuName = "Dungeon Prototype/Tile Gen/Door Socket", fileName = "Socket_New")]
    public class DoorSocket : ScriptableObject
    {
        [Tooltip("사람이 읽는 이름 (예: 문, 개방)")]
        public string label = "";

        [Tooltip("구멍의 폭과 높이(m). 조각을 만들 때 이 크기로 벽을 비운다")]
        public Vector2 size = new Vector2(2f, 2.6f);

        [Tooltip("씬 뷰에서 문 자리를 그리는 색")]
        public Color gizmoColor = new Color(0.2f, 0.9f, 1f);

        [Tooltip("이 소켓과 붙어도 되는 다른 소켓. 비워 두면 같은 소켓끼리만 붙는다")]
        public DoorSocket[] alsoMatches = new DoorSocket[0];
    }
}
