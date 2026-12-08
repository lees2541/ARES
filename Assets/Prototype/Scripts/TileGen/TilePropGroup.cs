using UnityEngine;

namespace DungeonProto.TileGen
{
    /// <summary>
    /// 놓아 둔 것 중 몇 개만 남긴다. 조각 프리팹 안에 후보를 전부 놓아 두고 이 목록에 넣으면,
    /// 생성기가 시드에 따라 정해진 수만 남기고 나머지를 끈다.
    /// </summary>
    public class TilePropGroup : MonoBehaviour, ITileRandomized
    {
        [Tooltip("후보 오브젝트. 조각 프리팹 안에 미리 놓아 둔다")]
        public GameObject[] objects = new GameObject[0];

        [Tooltip("남길 수 (최소, 최대)")]
        public Vector2Int keepCount = new Vector2Int(1, 1);

        public void Randomize(System.Random rng)
        {
            int n = objects.Length;
            if (n == 0) return;
            int lo = Mathf.Clamp(Mathf.Min(keepCount.x, keepCount.y), 0, n);
            int hi = Mathf.Clamp(Mathf.Max(keepCount.x, keepCount.y), 0, n);
            int keep = rng.Next(lo, hi + 1);

            // 차례를 섞은 뒤 앞의 keep 개만 켠다
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            for (int i = n - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int t = order[i]; order[i] = order[j]; order[j] = t;
            }
            for (int i = 0; i < n; i++)
                if (objects[order[i]] != null) objects[order[i]].SetActive(i < keep);
        }
    }
}
