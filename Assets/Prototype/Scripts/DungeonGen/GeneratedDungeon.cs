using UnityEngine;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 생성기가 씬에 만든 던전의 가장 위 오브젝트에 붙는 표시. 어떤 던전을 어떤 시드로 만들었는지와 플레이어가 서는 자리를 적어 둔다.
    /// 씬 파일에는 저장되지 않는다 (같은 시드로 언제든 다시 만들 수 있다).
    /// </summary>
    public class GeneratedDungeon : MonoBehaviour
    {
        public DungeonDefinition dungeon;
        public int seed;
        public int tileCount;
        /// <summary>플레이어가 서는 자리 (시작 조각의 플레이어 시작 표식).</summary>
        public Vector3 startPosition;
        /// <summary>플레이어가 처음 보는 방향 (Y축 각도).</summary>
        public float startYaw;
    }
}
