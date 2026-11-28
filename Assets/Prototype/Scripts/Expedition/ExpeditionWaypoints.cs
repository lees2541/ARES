using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.Expedition
{
    /// <summary>
    /// 핀을 실제 시야의 웨이포인트로 보여 준다. 출력한 지도에 찍혀 있는 핀만 보인다 (출력한 뒤에 꽂은 핀은 다시 출력해야 나온다).
    /// 언제 보일지(WaypointMode)와 벽을 투과해 보일지(waypointsThroughWalls)는 설정에서 고른다. 플레이 중에 바꿔도 바로 따라간다.
    /// 모양은 설정의 웨이포인트 프리팹(Hovl Studio 의 Way points)을 쓰고, 없으면 빛나는 기둥으로 대신한다.
    /// 프리팹의 머티리얼은 복사해서 프로토타입의 Overlay 셰이더로 바꿔 끼운다. 그래야 깊이 검사를 끌 수 있고 안개에 묻히지 않는다.
    /// </summary>
    public class ExpeditionWaypoints : MonoBehaviour
    {
        ExpeditionGame game;
        Transform root;
        readonly List<Transform> markers = new List<Transform>();
        readonly List<Material> materials = new List<Material>();
        bool appliedThroughWalls;

        /// <summary>지금 보이고 있는 웨이포인트의 수.</summary>
        public int VisibleCount => root != null && root.gameObject.activeSelf ? markers.Count : 0;

        public void Bind(ExpeditionGame owner, Transform parent)
        {
            Clear();
            game = owner;
            root = new GameObject("Waypoints").transform;
            root.SetParent(parent, false);
            game.State.PrintedChanged += Rebuild;
            Rebuild();
        }

        void OnDestroy()
        {
            if (game != null && game.State != null) game.State.PrintedChanged -= Rebuild;
            Clear();
        }

        void Clear()
        {
            for (int i = 0; i < materials.Count; i++) ExpeditionVisuals.Remove(materials[i]);
            materials.Clear();
            markers.Clear();
            if (root != null) ExpeditionVisuals.Remove(root.gameObject);
            root = null;
        }

        /// <summary>출력한 지도의 핀대로 웨이포인트를 다시 만든다.</summary>
        public void Rebuild()
        {
            if (root == null) return;
            for (int i = 0; i < materials.Count; i++) ExpeditionVisuals.Remove(materials[i]);
            materials.Clear();
            for (int i = 0; i < markers.Count; i++) ExpeditionVisuals.Remove(markers[i].gameObject);
            markers.Clear();

            var printed = game.State.Printed;
            if (printed == null) return;
            var settings = game.settings;
            for (int i = 0; i < printed.pins.Count; i++)
            {
                var world = game.MapRoot.TransformPoint(printed.pins[i].position);
                var marker = settings.waypointPrefab != null ? FromPrefab(settings.waypointPrefab, world) : Pillar(world, settings.waypointColor);
                marker.name = "Waypoint_" + i;
                markers.Add(marker);
            }
            appliedThroughWalls = settings.waypointsThroughWalls;
            ApplyThroughWalls();
        }

        Transform FromPrefab(GameObject prefab, Vector3 world)
        {
            var go = Instantiate(prefab, world, Quaternion.identity, root);
            // 뿌리의 크기를 바꾸면 자식 입자까지 함께 커지게 한다
            foreach (var particles in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = particles.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }
            var overlay = Shader.Find(ExpeditionVisuals.OverlayShaderName);
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
            {
                // 복사본을 만들어 셰이더를 바꾼다. 원래 머티리얼 에셋은 건드리지 않는다
                var copies = renderer.sharedMaterials;
                for (int m = 0; m < copies.Length; m++)
                {
                    if (copies[m] == null) continue;
                    var copy = new Material(copies[m]);
                    if (overlay != null) copy.shader = overlay;
                    copies[m] = copy;
                    materials.Add(copy);
                }
                renderer.sharedMaterials = copies;
            }
            return go.transform;
        }

        Transform Pillar(Vector3 world, Color color)
        {
            var go = new GameObject("Pillar");
            go.transform.SetParent(root, false);
            go.transform.position = world;
            var material = ExpeditionVisuals.Overlay(new Color(color.r, color.g, color.b, 0.85f));
            materials.Add(material);
            ExpeditionVisuals.Box(go.transform, "Beam", new Vector3(0f, 1.5f, 0f), new Vector3(0.08f, 3f, 0.08f), material, false);
            var head = ExpeditionVisuals.Box(go.transform, "Head", new Vector3(0f, 3.2f, 0f), new Vector3(0.4f, 0.4f, 0.4f), material, false);
            head.transform.localRotation = Quaternion.Euler(45f, 45f, 0f);
            return go.transform;
        }

        void ApplyThroughWalls()
        {
            for (int i = 0; i < materials.Count; i++) ExpeditionVisuals.SetThroughWalls(materials[i], appliedThroughWalls);
        }

        void LateUpdate()
        {
            if (game == null || game.State == null || root == null) return;
            var settings = game.settings;

            bool show = false;
            if (game.State.Printed != null && !game.InBase)
            {
                if (settings.waypointMode == WaypointMode.WhileCarryingMap) show = true;
                else if (settings.waypointMode == WaypointMode.WhileHoldingMap) show = game.Player != null && game.Player.Held == HeldItem.PrintedMap;
            }
            if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
            if (!show) return;

            if (appliedThroughWalls != settings.waypointsThroughWalls)
            {
                appliedThroughWalls = settings.waypointsThroughWalls;
                ApplyThroughWalls();
            }

            // 멀리 있는 것은 거리에 맞춰 키운다
            var eye = game.Player != null ? game.Player.EyePosition : Vector3.zero;
            for (int i = 0; i < markers.Count; i++)
            {
                float scale = settings.waypointScale;
                if (settings.waypointGrowDistance > 0f)
                    scale *= Mathf.Max(1f, Vector3.Distance(eye, markers[i].position) / settings.waypointGrowDistance);
                if (!Mathf.Approximately(markers[i].localScale.x, scale)) markers[i].localScale = Vector3.one * scale;
            }
        }
    }
}
