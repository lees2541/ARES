using UnityEngine;

namespace DungeonProto.Expedition
{
    /// <summary>
    /// 프로토타입의 겉모습을 상자와 단색 머티리얼로 만드는 도우미. 포탈, 기지, 손에 든 것이 함께 쓴다.
    /// 머티리얼은 플레이 중에 만들어 쓰고 에셋으로 저장하지 않는다.
    /// </summary>
    public static class ExpeditionVisuals
    {
        public const string OverlayShaderName = "DungeonProto/Overlay";

        /// <summary>스스로 빛나는 단색 (URP Lit). 문틀, 기기의 표시등.</summary>
        public static Material Emissive(Color color, float glow = 1.3f)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return null;
            var material = new Material(shader) { name = "Glow" };
            material.SetColor("_BaseColor", color * 0.4f);
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", color * glow);
            return material;
        }

        /// <summary>조명을 받지 않고 그림을 그대로 보여 주는 머티리얼 (URP Unlit). 지도 그림에 쓴다.</summary>
        public static Material Unlit(Texture texture, float brightness = 1f)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) return null;
            var material = new Material(shader) { name = "Unlit" };
            if (texture != null) material.SetTexture("_BaseMap", texture);
            material.SetColor("_BaseColor", new Color(brightness, brightness, brightness, 1f));
            return material;
        }

        /// <summary>반투명하고 조명·안개를 받지 않는 머티리얼. throughWalls 면 벽 너머로도 보인다.</summary>
        public static Material Overlay(Color color, bool throughWalls = false)
        {
            var shader = Shader.Find(OverlayShaderName);
            if (shader == null) return null;
            var material = new Material(shader) { name = "Overlay" };
            material.SetColor("_Color", color);
            SetThroughWalls(material, throughWalls);
            return material;
        }

        /// <summary>깊이 검사를 바꾼다. _ZTest 값이 없는 머티리얼이면 아무 일도 없다.</summary>
        public static void SetThroughWalls(Material material, bool throughWalls)
        {
            if (material == null || !material.HasProperty("_ZTest")) return;
            material.SetFloat("_ZTest", (float)(throughWalls ? UnityEngine.Rendering.CompareFunction.Always : UnityEngine.Rendering.CompareFunction.LessEqual));
            material.renderQueue = throughWalls ? 4000 : 3000;
        }

        public static GameObject Box(Transform parent, string name, Vector3 localCenter, Vector3 size, Material material, bool collider = true)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCenter;
            go.transform.localScale = size;
            if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());   // 방금 만든 것이라 바로 지운다
            return go;
        }

        /// <summary>앞면이 로컬 -Z 를 보는 판. 그림의 오른쪽이 로컬 +X, 위쪽이 로컬 +Y 다.</summary>
        public static GameObject Quad(Transform parent, string name, Vector3 localCenter, Vector2 size, Material material, bool collider = false)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCenter;
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            var renderer = go.GetComponent<Renderer>();
            if (material != null) renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());   // 방금 만든 것이라 바로 지운다
            return go;
        }

        public static Light PointLight(Transform parent, Vector3 localPosition, Color color, float range, float intensity)
        {
            var light = new GameObject("Light").AddComponent<Light>();
            light.transform.SetParent(parent, false);
            light.transform.localPosition = localPosition;
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
            return light;
        }

        /// <summary>플레이 중이든 아니든 오브젝트를 지운다.</summary>
        public static void Remove(Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) Object.Destroy(target); else Object.DestroyImmediate(target);
        }
    }
}
