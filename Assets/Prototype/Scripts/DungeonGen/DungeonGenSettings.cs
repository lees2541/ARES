using UnityEngine;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 던전 생성기의 규격. 모든 던전이 함께 쓴다. 이 에셋이 놓인 폴더가 생성기 데이터의 루트다
    /// (소켓, 던전, 구역, 조각이 이 폴더 아래에 자동으로 만들어진다).
    /// 값의 뜻과 정한 이유는 Docs/02_시스템/던전-생성기.md 의 "규격".
    /// </summary>
    public class DungeonGenSettings : ScriptableObject
    {
        [Header("규격")]
        [Tooltip("칸 한 변의 길이(m). 가장 작은 조각이 칸 하나다.")]
        public float cellSize = 8f;

        [Tooltip("층 높이(m). 소켓의 높이는 이 값의 배수에만 놓는다.")]
        public float levelHeight = 4f;

        [Tooltip("쓸 수 있는 겉 크기(칸). 특수 조각은 이 목록에 없어도 칸의 배수면 된다.")]
        public Vector2Int[] footprints =
        {
            new Vector2Int(1, 1), new Vector2Int(1, 2), new Vector2Int(2, 2), new Vector2Int(2, 3),
            new Vector2Int(2, 4), new Vector2Int(3, 3), new Vector2Int(3, 4), new Vector2Int(4, 4),
        };

        [Header("소켓")]
        [Tooltip("소켓 상자의 두께(m). 모든 소켓이 같다.")]
        public float socketThickness = 0.2f;

        [Tooltip("소켓 앞에 비워 두는 깊이(m).")]
        public float socketClearDepth = 2f;

        [Tooltip("소켓을 벽을 따라 옮길 때의 자리 단위(m). 맞닿는 두 조각의 소켓이 정확히 같은 자리에서 만나게 하려고 둔다. 칸 한 변을 짝수로 나누는 값이어야 한다 (아니면 가장 가까운 값으로 맞춰 쓴다).")]
        public float socketStep = 0.5f;

        [Header("조각을 생성할 때 만드는 기본 도형")]
        public float wallThickness = 0.2f;
        public float wallHeight = 4f;
        public float floorThickness = 0.2f;
        public Material floorMaterial;
        public Material wallMaterial;

        /// <summary>
        /// 칸 한 변을 소켓 자리 단위로 나눈 눈금 수. 항상 짝수다 (칸 변의 가운데가 눈금 위에 오게).
        /// 소켓은 테두리(벽) 위에서 이 눈금마다 놓을 수 있다.
        /// </summary>
        public int UnitsPerCell
        {
            get
            {
                float step = socketStep > 0.001f ? socketStep : cellSize * 0.5f;
                int n = Mathf.Max(1, Mathf.RoundToInt(cellSize / step));
                return (n & 1) != 0 ? n * 2 : n;
            }
        }

        /// <summary>
        /// 조각의 맨 윗면(층 수 × 층 높이)에서 툴이 만드는 천장 판의 윗면까지 내려간 거리(m).
        /// 위에 쌓이는 조각의 바닥 판이 그 사이에 온다. 천장 소켓의 막음은 이만큼 내려 놓아 천장 판의 구멍을 메운다.
        /// </summary>
        public float CeilingDrop => Mathf.Max(0f, levelHeight - Mathf.Min(wallHeight, levelHeight)) + floorThickness;

        /// <summary>실제로 쓰는 소켓 자리 단위(m). <see cref="socketStep"/> 을 칸에 맞게 다듬은 값이다.</summary>
        public float SocketUnit => cellSize / UnitsPerCell;

        /// <summary>겉 크기가 규격 목록에 있는지. 가로세로를 바꾼 것도 같은 크기로 본다.</summary>
        public bool IsStandardFootprint(Vector2Int cells)
        {
            if (footprints == null) return false;
            for (int i = 0; i < footprints.Length; i++)
            {
                Vector2Int f = footprints[i];
                if ((f.x == cells.x && f.y == cells.y) || (f.x == cells.y && f.y == cells.x)) return true;
            }
            return false;
        }
    }
}
