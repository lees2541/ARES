using System.Collections.Generic;

namespace DungeonProto.DungeonGen.Layout
{
    /// <summary>
    /// 배치 계산이 쓰는 난수. 시드가 같으면 어느 컴퓨터, 어느 실행 환경에서도 같은 수열이 나온다.
    /// System.Random 이나 UnityEngine.Random 을 쓰지 않는 까닭은, 같은 시드가 항상 같은 맵을 만들어야 하기 때문이다
    /// (지형 유지, 멀티플레이에서 모두가 같은 맵).
    /// </summary>
    public sealed class LayoutRandom
    {
        ulong state;

        public LayoutRandom(int seed)
        {
            state = unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL + 0xD1B54A32D192ED03UL);
            NextRaw(); NextRaw();
        }

        /// <summary>시드와 번호를 섞어 새 시드를 만든다 (시도 번호, 조각 번호처럼 갈래를 나눌 때).</summary>
        public static int Mix(int seed, int salt)
        {
            unchecked
            {
                ulong z = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL + (ulong)(uint)salt * 0xBF58476D1CE4E5B9UL + 0x94D049BB133111EBUL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                z ^= z >> 31;
                return (int)(uint)(z & 0x7FFFFFFF);
            }
        }

        ulong NextRaw()
        {
            unchecked
            {
                // SplitMix64
                state += 0x9E3779B97F4A7C15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        /// <summary>0 이상 max 미만의 정수. max 가 1 이하면 0.</summary>
        public int Next(int max)
        {
            if (max <= 1) return 0;
            return (int)((NextRaw() >> 11) % (ulong)max);
        }

        /// <summary>min 이상 max 이하의 정수 (양 끝 포함).</summary>
        public int Range(int min, int max)
        {
            if (max <= min) return min;
            return min + Next(max - min + 1);
        }

        /// <summary>0 이상 1 미만.</summary>
        public double Unit()
        {
            return (NextRaw() >> 11) * (1.0 / 9007199254740992.0);
        }

        public bool Chance(double probability)
        {
            if (probability <= 0.0) return false;
            if (probability >= 1.0) return true;
            return Unit() < probability;
        }

        public void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Next(i + 1);
                T tmp = list[i]; list[i] = list[j]; list[j] = tmp;
            }
        }

        /// <summary>
        /// 무게에 따라 순서를 정한다 (무게가 큰 것이 앞에 올 확률이 높다). 무게가 0 이하인 것은 뺀다.
        /// </summary>
        public List<T> WeightedOrder<T>(IList<T> items, IList<double> weights)
        {
            var pool = new List<int>(items.Count);
            double total = 0.0;
            for (int i = 0; i < items.Count; i++)
            {
                if (weights[i] > 0.0) { pool.Add(i); total += weights[i]; }
            }
            var result = new List<T>(pool.Count);
            while (pool.Count > 0)
            {
                double pick = Unit() * total;
                int chosen = pool.Count - 1;
                double acc = 0.0;
                for (int k = 0; k < pool.Count; k++)
                {
                    acc += weights[pool[k]];
                    if (pick < acc) { chosen = k; break; }
                }
                int index = pool[chosen];
                result.Add(items[index]);
                total -= weights[index];
                pool.RemoveAt(chosen);
            }
            return result;
        }
    }
}
