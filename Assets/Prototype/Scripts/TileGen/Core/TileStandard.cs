namespace DungeonProto.TileGen.Core
{
    /// <summary>
    /// 맵 조각의 공통 규격. 여러 사람이 만든 조각이 서로 붙으려면 이 값이 같아야 한다.
    /// 값은 프로토타입의 임시 값이다 (칸 4 m, 층 4 m 는 2026-11-26 에 PM 이 프로토타입용으로 받아들였다).
    /// 바꾸면 이미 만든 조각을 전부 다시 맞춰야 하므로 팀에서 정한 뒤에만 바꾼다.
    /// 설명은 Docs/02_시스템/프로토타입-조각-잇기-생성.md 의 "조각 규격"에 있다.
    /// </summary>
    public static class TileStandard
    {
        /// <summary>칸 한 변의 길이(m). 조각의 겉 크기는 이 값의 배수다.</summary>
        public const float CellSize = 4f;

        /// <summary>층 사이의 높이(m). 문 자리의 바닥은 이 값의 배수 높이에 온다.</summary>
        public const float LevelHeight = 4f;

        // 문 자리가 향하는 쪽. 조각을 위에서 봤을 때의 네 변이다.
        public const int North = 0; // +Z
        public const int East = 1;  // +X
        public const int South = 2; // -Z
        public const int West = 3;  // -X

        /// <summary>
        /// 문 자리의 위치. 원점은 조각의 (-X, -Z) 모서리 바닥이고, 문 자리는 칸 변의 가운데 바닥에 온다.
        /// cell 은 그 변을 따라 몇 번째 칸인지다 (North·South 는 X 방향, East·West 는 Z 방향으로 센다).
        /// </summary>
        public static Vec3 DoorwayPosition(int cellsX, int cellsZ, int side, int cell, int level)
        {
            float along = (cell + 0.5f) * CellSize;
            float y = level * LevelHeight;
            switch (side & 3)
            {
                case North: return new Vec3(along, y, cellsZ * CellSize);
                case East: return new Vec3(cellsX * CellSize, y, along);
                case South: return new Vec3(along, y, 0f);
                default: return new Vec3(0f, y, along);
            }
        }

        public static Vec3 BoundsMax(int cellsX, int levels, int cellsZ)
        {
            return new Vec3(cellsX * CellSize, levels * LevelHeight, cellsZ * CellSize);
        }
    }
}
