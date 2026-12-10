using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.DungeonGen
{
    /// <summary>조각의 종류. 생성기가 종류마다 다르게 다룬다.</summary>
    public enum TileKind
    {
        /// <summary>시작: 입장 지점. 주 경로가 여기서 나간다.</summary>
        Start,
        /// <summary>통로: 가지 끝에 남으면 잘라 낸다.</summary>
        Corridor,
        /// <summary>방: 일반 조각.</summary>
        Room,
        /// <summary>막다른 방: 소켓이 하나이고 가지의 끝에 온다.</summary>
        DeadEnd,
        /// <summary>구역 입구: 출입 소켓을 가진 조각. 테마 구역 쪽과 기본 구역 쪽에 각각 있다.</summary>
        ZoneEntrance,
        /// <summary>특수: 조각 하나가 구역 전체.</summary>
        Special,
        /// <summary>층 이동: 아래층 소켓과 위층 소켓을 함께 가진 조각.</summary>
        LevelChange,
    }

    /// <summary>
    /// 맵 조각 하나. 조각 프리팹의 가장 위 오브젝트에 붙는다.
    /// 원점은 겉 크기의 한쪽 모서리이고, 겉 크기는 +X(가로)와 +Z(세로)로 뻗는다.
    /// 조각은 관리 툴의 "조각 생성"이나 "기존 프리팹 등록"으로 만든다 (Docs/02_시스템/던전-생성기.md).
    /// </summary>
    public class DungeonTile : MonoBehaviour
    {
        [Tooltip("규격. 툴이 넣는다.")]
        public DungeonGenSettings settings;

        [Tooltip("이 조각이 속한 구역")]
        public ZoneDefinition zone;

        [Tooltip("화면에 보이는 이름")]
        public string displayName;

        [Tooltip("이 조각이 어떤 곳인지 적는 짧은 설명. 관리 창의 조각 표와 던전 미리보기에 보인다. 생성 결과에는 영향이 없다.")]
        [TextArea(2, 4)]
        public string description;

        public TileKind kind = TileKind.Room;

        [Tooltip("겉 크기(칸). x는 가로(+X), y는 세로(+Z).")]
        public Vector2Int footprint = new Vector2Int(1, 1);

        [Tooltip("90도 단위로 돌려서 놓아도 되는지")]
        public bool allowRotation = true;

        [Tooltip("던전에 한 번만 놓는다")]
        public bool oncePerDungeon;

        [Tooltip("맵의 바깥 가장자리에만 놓는다")]
        public bool edgeOnly;

        public string Label => string.IsNullOrEmpty(displayName) ? name : displayName;

        public float CellSize => settings != null ? settings.cellSize : 8f;

        /// <summary>겉 크기(m). x는 가로, y는 세로.</summary>
        public Vector2 SizeMeters => new Vector2(footprint.x * CellSize, footprint.y * CellSize);

        /// <summary>이 조각의 소켓 전부 (꺼진 것 포함).</summary>
        public TileSocket[] Sockets => GetComponentsInChildren<TileSocket>(true);

        static readonly List<ITileSeeded> seededBuffer = new List<ITileSeeded>();

        /// <summary>
        /// 조각 안의 무작위 요소(<see cref="ITileSeeded"/>)에 시드를 나눠 준다. 생성기가 조각을 놓은 뒤 한 번 부른다.
        /// 같은 시드를 주면 항상 같은 결과가 나와야 한다.
        /// </summary>
        public void ApplySeed(int seed)
        {
            seededBuffer.Clear();
            GetComponentsInChildren(true, seededBuffer);
            for (int i = 0; i < seededBuffer.Count; i++)
            {
                // 요소마다 다른 값을 주되, 계층 순서가 같으면 항상 같은 값이 되게 한다
                int child = unchecked(seed * 486187739 + (i + 1) * 16777619);
                seededBuffer[i].ApplySeed(child);
            }
            seededBuffer.Clear();
        }

        static readonly List<ITileLinked> linkedBuffer = new List<ITileLinked>();

        /// <summary>
        /// 이번 생성에서 이웃 조각과 이어진 소켓의 목록을 조각 안의 <see cref="ITileLinked"/> 에게 알린다.
        /// 생성기가 조각을 제자리에 놓은 뒤, 시드를 주기(<see cref="ApplySeed"/>) 바로 전에 한 번 부른다.
        /// </summary>
        public void ApplyLinks(IReadOnlyList<TileSocket> linkedSockets)
        {
            linkedBuffer.Clear();
            GetComponentsInChildren(true, linkedBuffer);
            for (int i = 0; i < linkedBuffer.Count; i++) linkedBuffer[i].ApplyLinks(linkedSockets);
            linkedBuffer.Clear();
        }

        [ContextMenu("시드 적용 시험 (새 시드)")]
        void ApplyTestSeed() => ApplyTest(false);

        [ContextMenu("시드 적용 시험 (새 시드, 소켓이 모두 이어진 것으로)")]
        void ApplyTestSeedLinked() => ApplyTest(true);

        /// <summary>생성기가 하는 순서대로 돌려 본다: 이어진 소켓의 목록을 주고, 시드를 준다.</summary>
        void ApplyTest(bool allLinked)
        {
            var linked = new List<TileSocket>();
            if (allLinked)
                foreach (TileSocket socket in Sockets)
                    if (socket.gameObject.activeInHierarchy) linked.Add(socket);
            int seed = new System.Random().Next();
            ApplyLinks(linked);
            ApplySeed(seed);
            Debug.Log($"{name}: 이어진 소켓 {linked.Count}개, 시드 {seed} 를 적용했다. 같은 시드를 다시 주면 같은 결과가 나와야 한다.", this);
        }

        void OnDrawGizmos()
        {
            // 겉 크기의 테두리와 칸의 경계
            Vector2 size = SizeMeters;
            float cell = CellSize;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = zone != null ? zone.color : new Color(1f, 1f, 1f, 0.9f);
            Vector3 a = new Vector3(0f, 0f, 0f), b = new Vector3(size.x, 0f, 0f);
            Vector3 c = new Vector3(size.x, 0f, size.y), d = new Vector3(0f, 0f, size.y);
            Gizmos.DrawLine(a, b); Gizmos.DrawLine(b, c); Gizmos.DrawLine(c, d); Gizmos.DrawLine(d, a);
            Color faint = Gizmos.color; faint.a = 0.35f; Gizmos.color = faint;
            for (int i = 1; i < footprint.x; i++)
                Gizmos.DrawLine(new Vector3(i * cell, 0f, 0f), new Vector3(i * cell, 0f, size.y));
            for (int j = 1; j < footprint.y; j++)
                Gizmos.DrawLine(new Vector3(0f, 0f, j * cell), new Vector3(size.x, 0f, j * cell));
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
