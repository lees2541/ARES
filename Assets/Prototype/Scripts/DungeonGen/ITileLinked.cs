using System.Collections.Generic;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 이번 생성에서 이 조각의 어느 소켓이 실제로 이웃 조각과 이어졌는지 알아야 하는 것이 구현하는 인터페이스.
    /// 예: 열린 입구 앞을 비워 두고 옷장으로 미로를 만드는 배치 스크립트.
    ///
    /// 생성기는 조각을 제자리에 놓고 돌린 뒤 <see cref="DungeonTile.ApplyLinks"/> 로 목록을 주고,
    /// 바로 이어서 <see cref="DungeonTile.ApplySeed"/> 로 시드를 준다. 문틀과 막음 벽은 그 뒤에 놓인다.
    /// 그래서 목록을 받아 두었다가 <see cref="ITileSeeded.ApplySeed"/> 에서 배치하면 된다.
    ///
    /// 목록에 들어 있는 것: 이웃 조각의 소켓과 이어진 소켓 전부 (씬에 놓인 이 조각의 <see cref="TileSocket"/>).
    /// 고리와 이음 통로로 이어진 것도 들어 있고, 문틀이 이웃 쪽에만 생기는 연결도 들어 있다.
    /// 막음 벽이 놓이는 소켓은 들어 있지 않다. 이어진 곳이 없으면 빈 목록이다.
    /// 소켓의 위치와 방향은 Transform 에서 읽는다 (원점은 문 아래쪽 가운데, +Z 가 조각 바깥).
    ///
    /// 지킬 것: 목록을 바꾸지 않는다. 받은 목록은 그 조각만의 것이라 가지고 있어도 된다.
    /// 연결 정보가 필요 없는 조각은 구현하지 않아도 된다 (<see cref="ITileSeeded"/> 만 구현한 것은 그대로 동작한다).
    ///
    /// 예:
    /// <code>
    /// public class ClosetMaze : MonoBehaviour, ITileLinked, ITileSeeded
    /// {
    ///     IReadOnlyList&lt;TileSocket&gt; openings;
    ///
    ///     public void ApplyLinks(IReadOnlyList&lt;TileSocket&gt; linkedSockets) => openings = linkedSockets;
    ///
    ///     public void ApplySeed(int seed)
    ///     {
    ///         var random = new System.Random(seed);
    ///         // openings 의 소켓마다 transform.position 과 -transform.forward(조각 안쪽)로 입구 앞을 비우고,
    ///         // random 으로 옷장을 놓는다
    ///     }
    /// }
    /// </code>
    /// 프리팹을 열어 DungeonTile 의 메뉴(점 세 개)에서 "시드 적용 시험"을 누르면 바로 돌려 볼 수 있다.
    /// </summary>
    public interface ITileLinked
    {
        void ApplyLinks(IReadOnlyList<TileSocket> linkedSockets);
    }
}
