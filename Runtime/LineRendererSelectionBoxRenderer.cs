using UnityEngine;

namespace MUD.Modules.SelectionBox.Render.LineRendererBackend
{
    /// <summary>
    /// Thin <see cref="LineRenderer"/> adapter: renders the outline only (a LineRenderer cannot fill).
    /// Use the shader/URP backend for fill + outline in one draw. Supports solid/dashed/dotted stroke.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("MUD/SelectionBox/LineRenderer Selection Box Renderer")]
    public sealed class LineRendererSelectionBoxRenderer : MonoBehaviour, ISelectionBoxRenderer, IWorldRectCapable, IScreenOverlayCapable, ISpriteLayeredCapable, IStyleCapable, IDashAnimatedCapable
    {
        [SerializeField] private Camera targetCamera;
        [SerializeField] private float worldY = 0f;
        [SerializeField] private float screenDistance = 10f;
        [SerializeField] private LineRenderer line;
        [SerializeField] private UnityEngine.Shader lineShader; // defaults to Sprites/Default

        private const SelectionBoxFeature Features =
            SelectionBoxFeature.Screen | SelectionBoxFeature.WorldXZ |
            SelectionBoxFeature.Stroke | SelectionBoxFeature.DashedStroke |
            SelectionBoxFeature.AnimatedDash | SelectionBoxFeature.ScreenPixelStroke |
            SelectionBoxFeature.WorldUnitStroke | SelectionBoxFeature.Layering;

        private SelectionBoxSnapshot _snapshot;
        private bool _visible;
        private Texture2D _dashTex;
        private Texture2D _dotTex;
        private Texture2D _solidTex;
        private float _animOffset;
        private Camera _cachedMainCamera;
        private Material _material;

        public bool IsSupported => line != null;
        public bool IsVisible => _visible;
        public bool Supports(SelectionBoxFeature feature) => (Features & feature) == feature;

        private Camera Cam => targetCamera != null ? targetCamera : (_cachedMainCamera != null ? _cachedMainCamera : (_cachedMainCamera = Camera.main));

        private void Awake() { EnsureLine(); ApplyVisibility(); }

        private void Update()
        {
            if (!_visible || line == null) return;
            var style = _snapshot.Style;
            if (style.LineMode == SelectionBoxLineMode.Solid || !style.DashAnimated) return;
            float dt = style.DashTimeSource == DashTimeSource.UnscaledDeltaTime ? Time.unscaledDeltaTime
                     : style.DashTimeSource == DashTimeSource.Manual ? 0f : Time.deltaTime;
            _animOffset += dt * style.DashSpeed * (style.DashDirection == 0f ? 1f : Mathf.Sign(style.DashDirection));
            ApplyVisuals();
        }

        public void ConfigureWorld(Camera worldCamera, float worldY = 0f) { targetCamera = worldCamera; _cachedMainCamera = null; this.worldY = worldY; }
        public void ConfigureScreenOverlay(Canvas canvas)
        {
            if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay && canvas.worldCamera != null)
            { targetCamera = canvas.worldCamera; _cachedMainCamera = null; }
        }

        public void SetLayering(SelectionBoxLayering layering)
        {
            _snapshot.Layering = layering;
            if (line != null) { line.sortingLayerID = layering.Outline.SortingLayerId; line.sortingOrder = layering.Outline.SortingOrder; }
        }

        public void SetStyle(SelectionBoxStyle style) { _snapshot.Style = style; ApplyVisuals(); }

        public void SetDashAnimation(bool enabled, float speed, float direction, DashTimeSource timeSource)
        {
            var s = _snapshot.Style;
            s.DashAnimated = enabled; s.DashSpeed = speed;
            s.DashDirection = direction == 0f ? 1f : direction; s.DashTimeSource = timeSource;
            _snapshot.Style = s;
        }

        public void SetVisible(bool visible) { _visible = visible; ApplyVisibility(); }

        public void Apply(in SelectionBoxSnapshot snapshot)
        {
            _snapshot = snapshot;
            _visible = snapshot.IsVisible;
            EnsureLine();
            SetLayering(snapshot.Layering);
            ApplyVisibility();
            if (!_visible) return;
            ApplyRect();
            ApplyVisuals();
        }

        public void Dispose()
        {
            if (_dashTex != null) Destroy(_dashTex);
            if (_dotTex != null) Destroy(_dotTex);
            if (_solidTex != null) Destroy(_solidTex);
            if (_material != null) Destroy(_material);
            if (this != null) Destroy(gameObject);
        }

        private void EnsureLine()
        {
            if (line != null) return;
            var go = new GameObject("Outline");
            go.transform.SetParent(transform, false);
            line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.loop = true;
            line.positionCount = 4;
            line.alignment = LineAlignment.View;
            line.textureMode = LineTextureMode.Tile;
            line.numCornerVertices = 2;
            line.numCapVertices = 0;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.generateLightingData = false;
            var shader = lineShader != null ? lineShader : UnityEngine.Shader.Find("Sprites/Default");
            _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            line.sharedMaterial = _material;
            EnsureTextures();
        }

        private void EnsureTextures()
        {
            if (_solidTex == null)
            {
                _solidTex = new Texture2D(2, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                _solidTex.SetPixels(new[] { Color.white, Color.white }); _solidTex.Apply();
            }
            if (_dashTex == null)
            {
                _dashTex = new Texture2D(4, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                _dashTex.SetPixels(new[] { Color.white, Color.white, Color.clear, Color.clear }); _dashTex.Apply();
            }
            if (_dotTex == null)
            {
                _dotTex = new Texture2D(4, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                _dotTex.SetPixels(new[] { Color.white, Color.clear, Color.clear, Color.clear }); _dotTex.Apply();
            }
        }

        private void ApplyVisibility() { if (line != null) line.enabled = _visible; }

        private void ApplyRect()
        {
            var cam = Cam;
            if (cam == null || line == null) return;
            var rect = _snapshot.Rect.Rect;

            if (_snapshot.Rect.Space == SelectionBoxSpace.WorldXZ)
            {
                float z = worldY + _snapshot.Layering.Outline.ZOffset;
                SetLoop(
                    new Vector3(rect.xMin, z, rect.yMin),
                    new Vector3(rect.xMin, z, rect.yMax),
                    new Vector3(rect.xMax, z, rect.yMax),
                    new Vector3(rect.xMax, z, rect.yMin));
            }
            else
            {
                float dist = screenDistance;
                SetLoop(
                    cam.ScreenToWorldPoint(new Vector3(rect.xMin, rect.yMin, dist)),
                    cam.ScreenToWorldPoint(new Vector3(rect.xMin, rect.yMax, dist)),
                    cam.ScreenToWorldPoint(new Vector3(rect.xMax, rect.yMax, dist)),
                    cam.ScreenToWorldPoint(new Vector3(rect.xMax, rect.yMin, dist)));
            }
        }

        private void SetLoop(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            line.positionCount = 4;
            line.SetPosition(0, a); line.SetPosition(1, b); line.SetPosition(2, c); line.SetPosition(3, d);
        }

        private void ApplyVisuals()
        {
            if (line == null) return;
            EnsureTextures();
            var style = _snapshot.Style;
            float opacity = SelectionBoxRenderMath.ResolveOpacity(style);
            var c = SelectionBoxRenderMath.WithOpacity(style.StrokeColor, opacity);
            line.startColor = c; line.endColor = c;

            var cam = Cam;
            float ppu = 1f;
            if (cam != null)
            {
                Vector3 centerWorld = _snapshot.Rect.Space == SelectionBoxSpace.WorldXZ
                    ? new Vector3(_snapshot.Rect.Rect.center.x, worldY, _snapshot.Rect.Rect.center.y)
                    : cam.ScreenToWorldPoint(new Vector3(_snapshot.Rect.Rect.center.x, _snapshot.Rect.Rect.center.y, screenDistance));
                ppu = _snapshot.Rect.Space == SelectionBoxSpace.WorldXZ
                    ? SelectionBoxRenderMath.PixelsPerUnitOnXZ(cam, centerWorld)
                    : SelectionBoxRenderMath.PixelsPerUnitFacingCamera(cam, centerWorld, screenDistance);
            }

            float width = Mathf.Max(0.001f, style.StrokeWidth);
            if (style.StrokeSpace == StrokeSpace.ScreenPixels && ppu > SelectionBoxRenderMath.MinSize) width /= ppu;
            line.startWidth = width; line.endWidth = width;

            var mat = _material != null ? _material : line.material;

            if (!style.StrokeEnabled || style.LineMode == SelectionBoxLineMode.Solid)
            {
                mat.mainTexture = _solidTex; mat.mainTextureScale = Vector2.one; mat.mainTextureOffset = Vector2.zero;
                return;
            }

            var tex = style.LineMode == SelectionBoxLineMode.Dotted ? _dotTex : _dashTex;
            mat.mainTexture = tex;

            float dash = Mathf.Max(0.001f, style.DashLength);
            float gap = Mathf.Max(0.001f, style.GapLength);
            if (style.StrokeSpace == StrokeSpace.ScreenPixels && ppu > SelectionBoxRenderMath.MinSize) { dash /= ppu; gap /= ppu; }
            if (style.LineMode == SelectionBoxLineMode.Dotted) { dash = Mathf.Max(0.001f, width); gap = Mathf.Max(0.001f, width * 1.5f); }
            float scale = Mathf.Max(0.0001f, style.DashScale);
            float period = (dash + gap) * scale;
            mat.mainTextureScale = new Vector2(width / period, 1f); // tile mode: 1 tile == 1 line width

            float anim = _animOffset * scale;
            if (style.StrokeSpace == StrokeSpace.ScreenPixels && ppu > SelectionBoxRenderMath.MinSize) anim /= ppu;
            mat.mainTextureOffset = new Vector2(-anim / period, 0f);
        }
    }
}
