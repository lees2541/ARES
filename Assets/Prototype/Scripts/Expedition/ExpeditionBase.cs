using UnityEngine;

namespace DungeonProto.Expedition
{
    /// <summary>
    /// 기지. 상자로 지은 방 하나다. 벽에 큰 지도가 걸려 있고, 지도 업데이트 기기, 지도 출력기, 던전으로 들어가는 문이 있다.
    /// 플레이를 시작할 때 ExpeditionGame 이 맵 옆에 짓는다. 원점은 방의 남서쪽 모서리(바닥 높이)다.
    /// 벽 지도는 기지에 백업된 지도(ExpeditionState.baseMap)와 핀을 보여 주고, 상태가 바뀌면 다시 그린다.
    /// </summary>
    public class ExpeditionBase : MonoBehaviour
    {
        /// <summary>기지에서 깨어나는 자리와 바라볼 방향(도).</summary>
        public Vector3 SpawnPosition => transform.TransformPoint(spawnLocal);
        public float SpawnYaw => transform.eulerAngles.y;
        /// <summary>던전으로 들어가는 문. 걸어 들어가면 던전 입구로 간다.</summary>
        public ExpeditionPortal DungeonDoor { get; private set; }
        public Collider BoardCollider { get; private set; }
        public Texture2D BoardTexture { get; private set; }

        Vector3 spawnLocal;
        ExpeditionGame game;
        static Material signMaterial;

        /// <summary>기지를 짓는다. worldOrigin 은 방의 남서쪽 모서리가 올 자리다.</summary>
        public static ExpeditionBase Build(Transform parent, Vector3 worldOrigin, ExpeditionGame game)
        {
            var settings = game.settings;
            var go = new GameObject("Base");
            go.transform.SetParent(parent, false);
            go.transform.position = worldOrigin;
            var room = go.AddComponent<ExpeditionBase>();
            room.game = game;

            float w = settings.baseSize.x, h = settings.baseSize.y, d = settings.baseSize.z;
            const float t = 0.2f;
            var floor = settings.baseFloorMaterial; var wall = settings.baseWallMaterial; var device = settings.baseDeviceMaterial;
            var shell = new GameObject("Shell").transform;
            shell.SetParent(go.transform, false);
            ExpeditionVisuals.Box(shell, "Floor", new Vector3(w * 0.5f, -t * 0.5f, d * 0.5f), new Vector3(w + t * 2f, t, d + t * 2f), floor);
            ExpeditionVisuals.Box(shell, "Ceiling", new Vector3(w * 0.5f, h + t * 0.5f, d * 0.5f), new Vector3(w + t * 2f, t, d + t * 2f), wall, false);
            ExpeditionVisuals.Box(shell, "WallSouth", new Vector3(w * 0.5f, h * 0.5f, -t * 0.5f), new Vector3(w + t * 2f, h, t), wall);
            ExpeditionVisuals.Box(shell, "WallNorth", new Vector3(w * 0.5f, h * 0.5f, d + t * 0.5f), new Vector3(w + t * 2f, h, t), wall);
            ExpeditionVisuals.Box(shell, "WallWest", new Vector3(-t * 0.5f, h * 0.5f, d * 0.5f), new Vector3(t, h, d), wall);
            ExpeditionVisuals.Box(shell, "WallEast", new Vector3(w + t * 0.5f, h * 0.5f, d * 0.5f), new Vector3(t, h, d), wall);
            var lightColor = new Color(1f, 0.95f, 0.85f);
            ExpeditionVisuals.PointLight(go.transform, new Vector3(w * 0.3f, h - 0.4f, d * 0.5f), lightColor, settings.baseLightRange, settings.baseLightIntensity);
            ExpeditionVisuals.PointLight(go.transform, new Vector3(w * 0.7f, h - 0.4f, d * 0.5f), lightColor, settings.baseLightRange, settings.baseLightIntensity);

            // 벽 지도: 북쪽 벽 가운데. 그림의 위쪽이 맵의 북쪽이다
            float size = Mathf.Min(settings.boardSize, Mathf.Min(w - 4f, h - 0.3f));
            float boardY = Mathf.Max(size * 0.5f + 0.15f, h * 0.5f);
            room.BoardTexture = MapPainter.CreateTexture(game.Frame, settings);
            ExpeditionVisuals.Quad(go.transform, "BoardBack", new Vector3(w * 0.5f, boardY, d - 0.01f), new Vector2(size + 0.16f, size + 0.16f), ExpeditionVisuals.Unlit(null, 0.02f));
            var board = ExpeditionVisuals.Quad(go.transform, "MapBoard", new Vector3(w * 0.5f, boardY, d - 0.03f), new Vector2(size, size), ExpeditionVisuals.Unlit(room.BoardTexture), true);
            board.AddComponent<ExpeditionInteractable>().kind = InteractKind.MapBoard;
            room.BoardCollider = board.GetComponent<Collider>();

            // 지도 업데이트 기기 (벽 지도의 오른쪽), 지도 출력기 (왼쪽)
            float sideX = size * 0.5f + 1.1f;
            var upload = ExpeditionVisuals.Box(go.transform, "UploadStation", new Vector3(w * 0.5f + sideX, 0.8f, d - 0.4f), new Vector3(0.9f, 1.6f, 0.6f), device);
            upload.AddComponent<ExpeditionInteractable>().kind = InteractKind.UploadStation;
            Lamp(upload.transform, new Color(0.3f, 0.9f, 1f));
            Sign(go.transform, "지도 업데이트", new Vector3(w * 0.5f + sideX, 2.05f, d - 0.03f), 0f);

            var printer = ExpeditionVisuals.Box(go.transform, "Printer", new Vector3(w * 0.5f - sideX, 0.65f, d - 0.4f), new Vector3(0.9f, 1.3f, 0.6f), device);
            printer.AddComponent<ExpeditionInteractable>().kind = InteractKind.Printer;
            Lamp(printer.transform, new Color(1f, 0.85f, 0.4f));
            Sign(go.transform, "지도 출력", new Vector3(w * 0.5f - sideX, 1.8f, d - 0.03f), 0f);

            // 던전으로 들어가는 문: 동쪽 벽. 걸어 들어가면 된다
            room.DungeonDoor = ExpeditionPortal.Create(go.transform, "DungeonDoor", go.transform.TransformPoint(new Vector3(w - 0.45f, 0f, d * 0.5f)), 90f, settings.portalSize, new Color(0.3f, 1f, 0.6f));
            Sign(go.transform, "던전 입구", new Vector3(w - 0.03f, settings.portalSize.y + 0.55f, d * 0.5f), 90f);

            room.spawnLocal = new Vector3(w * 0.5f, 0.1f, d * 0.3f);
            room.Repaint();
            return room;
        }

        /// <summary>벽 지도를 다시 그린다. 기지 지도나 핀이 바뀌면 부른다.</summary>
        public void Repaint()
        {
            var state = game.State;
            var options = new MapPainter.Options { showPortals = game.settings.showPortalsOnMap };
            MapPainter.Paint(BoardTexture, game.Frame, game.settings, state.baseMap, state.pins, state.plan, options);
        }

        void OnDestroy()
        {
            ExpeditionVisuals.Remove(BoardTexture);
        }

        /// <summary>기기 앞면 위쪽의 작은 표시등.</summary>
        static void Lamp(Transform device, Color color)
        {
            // 기기의 크기가 localScale 에 들어 있으므로 비율로 놓는다. 앞면은 남쪽(-Z)이다
            ExpeditionVisuals.Box(device, "Lamp", new Vector3(0f, 0.32f, -0.51f), new Vector3(0.7f, 0.18f, 0.04f), ExpeditionVisuals.Emissive(color, 2f), false);
        }

        /// <summary>벽에 붙이는 글. yaw 가 0 이면 남쪽에서 읽는다.</summary>
        static void Sign(Transform parent, string text, Vector3 localPosition, float yaw)
        {
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) return;
            var go = new GameObject("Sign_" + text);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var mesh = go.AddComponent<TextMesh>();
            mesh.font = font;
            mesh.text = text;
            mesh.fontSize = 64;
            mesh.characterSize = 0.035f;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.alignment = TextAlignment.Center;
            mesh.color = new Color(0.9f, 0.95f, 1f);
            // 글꼴의 기본 셰이더는 깊이 검사를 하지 않아 손에 든 지도 너머로 비친다. 깊이 검사를 하는 셰이더로 바꾼다
            var shader = Shader.Find("DungeonProto/Text");
            if (shader == null) { go.GetComponent<MeshRenderer>().sharedMaterial = font.material; return; }
            if (signMaterial == null) signMaterial = new Material(shader) { name = "Sign", mainTexture = font.material.mainTexture };
            go.GetComponent<MeshRenderer>().sharedMaterial = signMaterial;
        }
    }
}
