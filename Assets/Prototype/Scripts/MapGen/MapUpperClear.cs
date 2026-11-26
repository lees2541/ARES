using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 조각 안에서, 위층에 길(윗길)이 얹히면 치워야 하는 것들의 묶음에 붙인다.
    /// 예: 선반 덩어리의 둘째 단부터 위에 올린 짐과 그 콜라이더. 길이 얹히면 그 단이 길이 되기 때문이다.
    /// MapBuilder 가 지을 때, 이 칸의 바로 위 칸에 다른 조각이 놓였으면 이 오브젝트를 끈다.
    /// </summary>
    public class MapUpperClear : MonoBehaviour
    {
        [Tooltip("이 묶음이 속한 칸 (조각 좌표). 이 칸의 위 칸에 길이 얹히면 묶음을 끈다.")]
        public Vector3Int cell;
    }
}
