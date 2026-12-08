namespace DungeonProto.TileGen
{
    /// <summary>
    /// 조각 안에서 시드에 따라 달라지는 것. 생성기가 조각을 놓은 뒤 조각마다 난수를 넘겨 부른다.
    /// UnityEngine.Random 을 쓰지 않고 넘겨받은 난수만 써야 같은 시드가 같은 맵을 만든다.
    /// </summary>
    public interface ITileRandomized
    {
        void Randomize(System.Random rng);
    }
}
