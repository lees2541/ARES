using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 격자 규격. 맵 조각이 맞춰야 하는 칸 크기와 층 높이를 한곳에 둔다.
    /// 조각(MapModule)마다 이 에셋을 가리키고, 값이 바뀌면 조각 검사가 어긋난 조각을 알려 준다.
    /// 값은 프로토타입의 임시 값이다 (Docs/02_시스템/프로토타입-던전-생성.md "임시 값").
    /// </summary>
    [CreateAssetMenu(menuName = "Dungeon Prototype/Map Gen/Map Grid", fileName = "MapGrid")]
    public class MapGrid : ScriptableObject
    {
        public const float DefaultCellSize = 4f;
        public const float DefaultLevelHeight = 4f;

        [Tooltip("칸 한 변의 길이(m). 조각의 겉 크기는 이 값의 배수다.")]
        [Min(0.5f)] public float cellSize = DefaultCellSize;

        [Tooltip("층 사이의 높이(m). 위층 바닥의 윗면이 이 높이에 온다.")]
        [Min(0.5f)] public float levelHeight = DefaultLevelHeight;

        [Header("조각 검사")]
        [Tooltip("보이는 것과 콜라이더가 발자국 밖으로 나가도 봐주는 거리(m).")]
        [Min(0f)] public float overhangTolerance = 0.05f;

        [Tooltip("연결부와 개방 변 안쪽으로 이만큼은 비어 있어야 한다(m). 문 앞을 가구가 막지 않게 한다.")]
        [Min(0f)] public float clearDepth = 1f;

        [Tooltip("개방 변에서 비어 있어야 하는 높이(m).")]
        [Min(0.5f)] public float openClearHeight = 2f;

        [Tooltip("개방 변의 양 끝에서 이만큼은 물체가 있어도 된다(m). 옆 변의 벽이 모서리에서 끝나는 자리다.")]
        [Min(0f)] public float cornerAllowance = 0.3f;

        [Tooltip("바닥을 찾을 때 층 높이에서 위아래로 봐주는 거리(m).")]
        [Min(0.01f)] public float floorTolerance = 0.3f;
    }
}
