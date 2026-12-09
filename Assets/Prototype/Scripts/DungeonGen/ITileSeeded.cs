namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 조각 안에서 무작위로 정하는 것(옷장 배치, 소품 놓기 등)이 구현하는 인터페이스.
    /// 생성기가 조각을 놓은 뒤 <see cref="DungeonTile.ApplySeed"/> 로 시드를 준다.
    ///
    /// 지킬 것: 받은 시드로 만든 System.Random 만 쓴다. UnityEngine.Random 이나 시간을 쓰지 않는다.
    /// 같은 시드를 받으면 항상 같은 결과를 내야 같은 시드가 같은 맵이 되고, 날이 지나도 배치가 유지된다.
    ///
    /// 예:
    /// <code>
    /// public class ClosetShuffle : MonoBehaviour, ITileSeeded
    /// {
    ///     public GameObject[] closets;
    ///     public void ApplySeed(int seed)
    ///     {
    ///         var random = new System.Random(seed);
    ///         foreach (GameObject closet in closets) closet.SetActive(random.Next(100) &lt; 60);
    ///     }
    /// }
    /// </code>
    /// 프리팹을 열어 DungeonTile 의 메뉴(점 세 개)에서 "시드 적용 시험"을 누르면 바로 돌려 볼 수 있다.
    /// </summary>
    public interface ITileSeeded
    {
        void ApplySeed(int seed);
    }
}
