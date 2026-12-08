using UnityEngine;

namespace DungeonProto.TileGen
{
    /// <summary>
    /// 표시한 자리에 프리팹 하나를 뽑아 놓는다. 조각 프리팹 안의 빈 오브젝트에 붙이면,
    /// 생성기가 시드에 따라 후보 중 하나를 이 오브젝트의 자식으로 만든다 (아무것도 놓지 않을 수도 있다).
    /// </summary>
    public class TileRandomPrefab : MonoBehaviour, ITileRandomized
    {
        [Tooltip("후보 프리팹. 같은 확률로 하나를 뽑는다")]
        public GameObject[] prefabs = new GameObject[0];

        [Tooltip("아무것도 놓지 않을 확률")]
        [Range(0f, 1f)] public float emptyChance;

        [Tooltip("켜면 90도 단위로 무작위로 돌려 놓는다")]
        public bool randomQuarterTurn;

        [SerializeField, HideInInspector] GameObject spawned;

        public void Randomize(System.Random rng)
        {
            if (spawned != null)
            {
                if (Application.isPlaying) Destroy(spawned);
                else DestroyImmediate(spawned);
                spawned = null;
            }

            // 결과와 상관없이 난수를 같은 횟수만큼 뽑는다. 후보를 고쳐도 다른 자리의 결과가 흔들리지 않는다
            double emptyRoll = rng.NextDouble();
            int pick = rng.Next(int.MaxValue);
            int turn = rng.Next(4);

            if (prefabs.Length == 0 || emptyRoll < emptyChance) return;
            GameObject prefab = prefabs[pick % prefabs.Length];
            if (prefab == null) return;

            spawned = Instantiate(prefab, transform);
            spawned.name = prefab.name;
            spawned.transform.localPosition = Vector3.zero;
            spawned.transform.localRotation = randomQuarterTurn ? Quaternion.Euler(0f, 90f * turn, 0f) : Quaternion.identity;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.6f, 0.9f);
            Gizmos.DrawWireCube(transform.position + Vector3.up * 0.25f, new Vector3(0.5f, 0.5f, 0.5f));
        }
    }
}
