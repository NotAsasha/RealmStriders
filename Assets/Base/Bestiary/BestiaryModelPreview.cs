using Player.Movement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Base.Bestiary
{
    /// <summary>
    /// Renders mesh-only enemy specimen prefabs into an offscreen RenderTexture inside an isolated
    /// preview scene, matching ShopItemPreview's lifecycle and performance gating.
    /// </summary>
    public sealed class BestiaryModelPreview : MonoBehaviour
    {
        private const float MaxPreviewDistanceSqr = 30f * 30f;
        private const int PreviewLayer = 31;
        private static int nextSceneId;

        [SerializeField] private Canvas terminalCanvas;
        [SerializeField, Min(1f)] private float degreesPerSecond = 20f;
        [SerializeField, Min(32)] private int textureWidth = 320;
        [SerializeField, Min(32)] private int textureHeight = 420;
        [SerializeField] private Color backgroundColor = new(0.043f, 0.047f, 0.055f, 1f);
        [SerializeField] private Color backdropPlateColor = new(0.075f, 0.086f, 0.105f, 1f);
        [SerializeField] private Material backdropMaterial;

        private Scene previewScene;
        private GameObject rig;
        private Transform pivot;
        private Camera previewCamera;
        private RenderTexture texture;
        private Texture2D generatedGridTexture;
        private Material generatedBackdropMaterial;
        private UnityEngine.UI.RawImage output;
        private GameObject model;
        private float elapsed;
        private bool isUserDragging;
        private float resumeAutoRotateTime;

        public bool IsShowing => output != null && model != null;

        public void Show(BestiaryEntryData entry, UnityEngine.UI.RawImage image)
        {
            if (entry == null || entry.previewPrefab == null || image == null)
            {
                Hide(output);
                return;
            }

            Hide(output);
            EnsureRig();
            EnsureRenderTexture();

            model = Instantiate(entry.previewPrefab, pivot, false);
            model.transform.localPosition = entry.previewOffset;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * Mathf.Max(0.1f, entry.previewScale);
            SetLayerRecursively(model.transform, PreviewLayer);

            pivot.localRotation = Quaternion.Euler(0f, entry.previewInitialYaw, 0f);
            if (previewCamera != null)
            {
                previewCamera.orthographicSize = Mathf.Max(0.3f, entry.previewOrthoSize);
            }

            output = image;
            output.texture = texture;
            output.color = new Color(1f, 1f, 1f, 0f);
            elapsed = 0f;
            isUserDragging = false;
            resumeAutoRotateTime = 0f;

            if (ShouldRenderPreview() && previewCamera != null)
            {
                previewCamera.Render();
            }
        }

        public void Hide(UnityEngine.UI.RawImage image)
        {
            if (image != null && image != output) return;
            if (output != null) output.texture = null;
            output = null;
            if (model != null)
            {
                model.SetActive(false);
                Destroy(model);
                model = null;
            }
            if (previewCamera != null) previewCamera.enabled = false;
            isUserDragging = false;
        }

        public void SetDragging(bool dragging)
        {
            isUserDragging = dragging;
            if (!dragging)
            {
                resumeAutoRotateTime = Time.unscaledTime + 1.4f;
            }
        }

        public void RotateManually(float deltaDegrees)
        {
            if (pivot == null) return;
            pivot.Rotate(Vector3.up, deltaDegrees, Space.Self);
            resumeAutoRotateTime = Time.unscaledTime + 1.4f;
        }

        public void RenderOnceImmediate()
        {
            if (previewCamera == null || output == null) return;
            EnsureRenderTexture();
            if (output.texture != texture) output.texture = texture;
            output.color = Color.white;
            previewCamera.Render();
        }

        private void EnsureRig()
        {
            if (rig != null && previewCamera != null && previewScene.IsValid() && previewScene.isLoaded)
            {
                EnsureRenderTexture();
                return;
            }

            if (rig != null)
            {
                Destroy(rig);
                rig = null;
            }

            previewScene = SceneManager.CreateScene("Bestiary preview " + (++nextSceneId));
            rig = new GameObject("Bestiary preview rig");
            SceneManager.MoveGameObjectToScene(rig, previewScene);
            rig.transform.position = new Vector3(0f, -10200f, 0f);

            pivot = new GameObject("SpecimenTurntable").transform;
            pivot.SetParent(rig.transform, false);

            CreateArchivalBackdrop();

            GameObject cameraObject = new("PreviewCamera", typeof(Camera));
            cameraObject.transform.SetParent(rig.transform, false);
            cameraObject.transform.localPosition = new Vector3(0f, 0.28f, -5.2f);
            cameraObject.transform.LookAt(pivot.position + Vector3.up * 0.04f);

            previewCamera = cameraObject.GetComponent<Camera>();
            previewCamera.enabled = false;
            previewCamera.scene = previewScene;
            previewCamera.cullingMask = 1 << PreviewLayer;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = backgroundColor;
            previewCamera.orthographic = true;
            previewCamera.orthographicSize = 1.45f;
            previewCamera.nearClipPlane = 0.1f;
            previewCamera.farClipPlane = 14f;
            previewCamera.depth = -101f;
            previewCamera.allowHDR = false;

            UniversalAdditionalCameraData data = cameraObject.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            data.volumeLayerMask = 0;

            EnsureRenderTexture();
            AddLight(new Vector3(32f, -34f, 0f), 1.85f, new Color(1.0f, 0.98f, 0.94f));
            AddLight(new Vector3(18f, 145f, 0f), 1.15f, new Color(0.76f, 0.86f, 1.0f));
            AddLight(new Vector3(-25f, 180f, 0f), 0.55f, new Color(0.95f, 0.92f, 0.85f));
        }

        private void CreateArchivalBackdrop()
        {
            // Subtle opaque backdrop plane behind the specimen gives depth + color for refractive shaders
            // (InvisiMan) and creates a recessed studio bay look.
            GameObject backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
            backdrop.name = "ArchivalBackdrop";
            backdrop.layer = PreviewLayer;
            Collider col = backdrop.GetComponent<Collider>();
            if (col != null) Destroy(col);

            backdrop.transform.SetParent(rig.transform, false);
            backdrop.transform.localPosition = new Vector3(0f, 0f, 3.2f);
            backdrop.transform.localRotation = Quaternion.identity;
            backdrop.transform.localScale = new Vector3(8f, 8f, 1f);

            MeshRenderer renderer = backdrop.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                if (backdropMaterial != null)
                {
                    renderer.sharedMaterial = backdropMaterial;
                }
                else
                {
                    Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
                    if (unlit != null)
                    {
                        generatedGridTexture = CreateArchivalGridTexture();
                        generatedBackdropMaterial = new Material(unlit) { color = Color.white };
                        generatedBackdropMaterial.SetTexture("_BaseMap", generatedGridTexture);
                        renderer.sharedMaterial = generatedBackdropMaterial;
                    }
                }
            }
        }

        private Texture2D CreateArchivalGridTexture()
        {
            const int size = 256;
            const int cell = 32;
            Texture2D tex = new(size, size, TextureFormat.RGBA32, false)
            {
                name = "BestiaryArchivalGrid",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };

            Color bg = backdropPlateColor;
            Color minorLine = new(bg.r + 0.036f, bg.g + 0.048f, bg.b + 0.062f, 1f);
            Color majorLine = new(bg.r + 0.075f, bg.g + 0.095f, bg.b + 0.118f, 1f);

            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                bool majorY = y == 0 || y == size / 2;
                bool minorY = (y % cell) == 0;
                for (int x = 0; x < size; x++)
                {
                    bool majorX = x == 0 || x == size / 2;
                    bool minorX = (x % cell) == 0;
                    Color c = (majorX || majorY) ? majorLine : ((minorX || minorY) ? minorLine : bg);
                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private void EnsureRenderTexture()
        {
            int width = Mathf.Max(32, textureWidth);
            int height = Mathf.Max(32, textureHeight);
            if (texture == null)
            {
                texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = "Bestiary specimen preview",
                    filterMode = FilterMode.Bilinear
                };
            }
            if (!texture.IsCreated())
            {
                texture.Create();
            }
            if (previewCamera != null && previewCamera.targetTexture != texture)
            {
                previewCamera.targetTexture = texture;
            }
        }

        private bool ShouldRenderPreview()
        {
            if (output == null || !output.isActiveAndEnabled) return false;
            if (terminalCanvas != null && terminalCanvas.worldCamera != null) return true;
            if (CameraMovement.Instance != null)
            {
                return (CameraMovement.Instance.transform.position - transform.position).sqrMagnitude <= MaxPreviewDistanceSqr;
            }
            return true;
        }

        private void AddLight(Vector3 rotation, float intensity, Color color)
        {
            GameObject source = new("PreviewLight", typeof(Light));
            source.transform.SetParent(rig.transform, false);
            source.transform.localRotation = Quaternion.Euler(rotation);

            Light light = source.GetComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            light.color = color;
            light.cullingMask = 1 << PreviewLayer;
            light.shadows = LightShadows.None;
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++)
            {
                SetLayerRecursively(root.GetChild(i), layer);
            }
        }

        private void LateUpdate()
        {
            if (previewCamera == null) return;

            bool visible = ShouldRenderPreview();
            if (visible)
            {
                EnsureRenderTexture();
                if (output.texture != texture) output.texture = texture;
            }

            previewCamera.enabled = visible;
            if (!visible) return;

            if (!isUserDragging && Time.unscaledTime >= resumeAutoRotateTime)
            {
                pivot.Rotate(Vector3.up, degreesPerSecond * Time.unscaledDeltaTime, Space.Self);
            }

            elapsed += Time.unscaledDeltaTime;
            output.color = new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, elapsed / 0.25f));
        }

        private void OnDisable() => Hide(output);

        private void OnDestroy()
        {
            if (previewCamera != null) previewCamera.targetTexture = null;
            if (texture != null)
            {
                texture.Release();
                Destroy(texture);
                texture = null;
            }
            if (generatedBackdropMaterial != null)
            {
                Destroy(generatedBackdropMaterial);
                generatedBackdropMaterial = null;
            }
            if (generatedGridTexture != null)
            {
                Destroy(generatedGridTexture);
                generatedGridTexture = null;
            }
            if (previewScene.IsValid() && previewScene.isLoaded)
            {
                SceneManager.UnloadSceneAsync(previewScene);
            }
        }
    }
}
