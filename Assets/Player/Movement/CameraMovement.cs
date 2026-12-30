using Base.Bestiary;
using FileSystem.Scripts;
using Player.Equipment;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using UnityEngine.UIElements;
using System.Collections;

namespace Player.Movement
{
    [DefaultExecutionOrder(-100)]
    public class CameraMovement : NetworkBehaviour
    {
        [Header("Essential")]
        public Transform playerBody;
        public Transform ragdollHead;
        public LayerMask layerMask;
        [SerializeField] private Inventory inventory;

        [Header("Spectator References")]
        [SerializeField] private SpectatorController spectatorController;

        [Header("Audio")]
        [SerializeField] private AudioListener audioListener;
        public Transform AudioListenerTransform => audioListener != null ? audioListener.transform : null;

        [Header("Settings")]
        public float mouseSensitivity = 1f;
        public float hitDistance = 2.0f;
        public Vector3 startPosition;
        [SerializeField, Min(0.1f)] private float crouchCameraSpeed = 4f;
        [SerializeField, Min(0f)] private float crouchCameraForward = 0.4f;

        [Header("First-person visibility")]
        [SerializeField] private Renderer[] firstPersonHiddenRenderers = System.Array.Empty<Renderer>();
        private UnityEngine.Rendering.ShadowCastingMode[] originalShadowModes;

        private Vector3 GameplayPosition => startPosition + (movement != null
            ? new Vector3(0f, movement.CrouchCameraOffset, movement.IsCrouching ? crouchCameraForward : 0f)
            : Vector3.zero);

        [Header("Interaction")]
        public float moveDuration = 0.5f;

        private float xRotation;
        private Camera cachedCamera;
        private float baseFieldOfView = 60f;
        private Vector3 pendingLookPullTarget;
        private float pendingLookPullStrength;
        private float pendingFovReduction;
        private const float MaxLookPullDegreesPerSecond = 40f;
        private const float MaxFovReduction = 12f;
        private IInteractable interactable;
        private Collider lastAimCollider;
        private IInteractable lastAimInteractable;
        private PlayerMovement movement;
        private Human human;
        private Coroutine spectatorTransition;
        private bool inputHandlersRegistered;
        private bool spectatorTerminalCursor;

        public event System.Action OnInteractTriggered;
        public static CameraMovement Instance;

        /// <summary>
        /// Current camera vertical look pitch in degrees (-90 to +90). Negative is looking up, positive is looking down.
        /// </summary>
        public float CurrentPitch => xRotation;


        #region Unity Lifecycle


        public override void OnNetworkSpawn()
        {
            if (!IsOwner)
            {
                gameObject.SetActive(false);
                return;
            }

            SetupSingleton();

#if STEAMAUDIO_ENABLED
            // The owner camera appears after scene load, when Steam Audio searches for its listener.
            if (audioListener != null && SteamAudio.SteamAudioManager.Singleton != null)
                SteamAudio.SteamAudioManager.NotifyAudioListenerChangedTo(audioListener.transform);
#endif

            startPosition = transform.localPosition;
            movement = PlayerMovement.Instance;
            TryGetComponent(out cachedCamera);
            if (cachedCamera != null) baseFieldOfView = cachedCamera.fieldOfView;

            //terrible architecture, but hard to remake, TODO ?
            human = PlayerMovement.Instance.human;
            if (inventory == null) inventory = GetComponentInParent<Inventory>();
            CacheFirstPersonVisibility();
            SetFirstPersonVisibility(true);

            SettingsFile file = (SettingsFile)GameFileHandler.Instance.SearchForFileByName("Settings");
            mouseSensitivity = file.save.sensValue;

            SettingsFile.OnSettingsChanged += UpdateSensitivity;

            SetupInputHandlers();
            UpdateCursorState();
        }

        private void UpdateSensitivity()
        {
            SettingsFile file = (SettingsFile)GameFileHandler.Instance.SearchForFileByName("Settings");
            mouseSensitivity = file.save.sensValue;
        }

        public override void OnNetworkDespawn()
        {
            if (!IsOwner)
            {
                return;
            }

            SettingsFile.OnSettingsChanged -= UpdateSensitivity;
#if STEAMAUDIO_ENABLED
            if (SteamAudio.SteamAudioManager.Singleton != null)
                SteamAudio.SteamAudioManager.NotifyAudioListenerChangedTo(null);
#endif
            SetFirstPersonVisibility(false);
            ClearAimCache();
            CleanupInputHandlers();
            ItemOutlineRegistry.ClearAll();
            GrungeHorrorCameraFeature.ResetDeathDatamosh();
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;
        }

        public override void OnDestroy()
        {
            ClearAimCache();
            CleanupInputHandlers();
            SettingsFile.OnSettingsChanged -= UpdateSensitivity;
            if (Instance == this)
            {
                ItemOutlineRegistry.ClearAll();
                Instance = null;
                UnityEngine.Cursor.lockState = CursorLockMode.None;
                UnityEngine.Cursor.visible = true;
            }
            base.OnDestroy();
        }


        #endregion

        #region Initialization

        private void CacheFirstPersonVisibility()
        {
            originalShadowModes = new UnityEngine.Rendering.ShadowCastingMode[firstPersonHiddenRenderers.Length];
            for (int i = 0; i < firstPersonHiddenRenderers.Length; i++)
            {
                if (firstPersonHiddenRenderers[i] != null)
                    originalShadowModes[i] = firstPersonHiddenRenderers[i].shadowCastingMode;
            }
        }

        private void SetFirstPersonVisibility(bool firstPerson)
        {
            if (originalShadowModes == null) return;
            for (int i = 0; i < firstPersonHiddenRenderers.Length; i++)
            {
                if (firstPersonHiddenRenderers[i] == null) continue;
                // Keep the complete shadow and the rig used by the hands and held equipment.
                firstPersonHiddenRenderers[i].shadowCastingMode = firstPerson
                    ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly
                    : originalShadowModes[i];
            }
        }

        private void SetupSingleton()
        {
            if (Instance != null) Destroy(Instance);
            Instance = this;
        }

        private void SetupInputHandlers()
        {
            if (PlayerMovement.Instance == null || PlayerMovement.Instance.controls == null || human == null) return;
            PlayerMovement.Instance.controls.System.Pause.performed += OnPausePerformed;
            PlayerMovement.Instance.controls.Gameplay.Interact.performed += OnInteract;
            human.isDead.OnValueChanged += OnDeathStateChange;
            inputHandlersRegistered = true;
        }
        private void CleanupInputHandlers()
        {
            if (!inputHandlersRegistered) return;

            if (movement != null && movement.controls != null)
            {
                movement.controls.System.Pause.performed -= OnPausePerformed;
                movement.controls.Gameplay.Interact.performed -= OnInteract;
            }

            if (human != null) human.isDead.OnValueChanged -= OnDeathStateChange;
            inputHandlersRegistered = false;
        }

        #endregion

        #region Input Handling

        private void OnPausePerformed(InputAction.CallbackContext obj)
        {
            if (movement == null || !movement.IsSpawned || movement.isInInteraction) return;
            UpdateCursorState();
        }

        private void OnInteract(InputAction.CallbackContext obj)
        {
            if (movement == null || !movement.IsSpawned || human == null || human.isDead.Value) return;
            if (movement.isPaused) return;

            if (movement.isInInteraction)
            {
                StopInteraction();
                return;
            }

            StartInteraction();
        }

        private void OnDeathStateChange(bool old, bool isDead)
        {
            if (human.isDead.Value)
            {
                if (movement != null && movement.isInInteraction) StopInteraction();
                SetFirstPersonVisibility(true);
                SetSpectatorCursor(true);
                GrungeHorrorCameraFeature.TriggerDeathDatamosh(3.15f);

                if (!ragdollHead) return;
                transform.parent = ragdollHead;
                transform.localPosition = Vector3.zero;

                // НОВЕ: Запускаємо перехід у режим глядача через 3 секунди після падіння
                if (spectatorTransition != null) StopCoroutine(spectatorTransition);
                spectatorTransition = StartCoroutine(TransitionToSpectator(3.0f));
            }
            else
            {
                // Якщо гравця воскресили (наприклад, дефібрилятором)
                GrungeHorrorCameraFeature.ResetDeathDatamosh();
                if (spectatorTransition != null)
                {
                    StopCoroutine(spectatorTransition);
                    spectatorTransition = null;
                }
                if (spectatorController) spectatorController.StopSpectating();
                SetFirstPersonVisibility(true);
                this.enabled = true; // Вмикаємо назад FPS камеру
                UpdateCursorState();

                transform.parent = playerBody;
                transform.localPosition = GameplayPosition;
                transform.localEulerAngles = Vector3.zero;
            }
            transform.localScale = new Vector3(1f, 1f, 1f);
        }

        #endregion

        #region Private Helper Methods

        Coroutine cameraAnimation;

        private void ClearAimCache()
        {
            lastAimCollider = null;
            lastAimInteractable = null;
        }

        public bool TryGetAimInteractable(out IInteractable target)
        {
            target = null;
            if (movement == null || human == null || !movement.IsSpawned ||
                human.isDead.Value || movement.isPaused || movement.isInInteraction)
            {
                ClearAimCache();
                return false;
            }

            if (!Physics.Raycast(transform.position, transform.forward, out RaycastHit hit, hitDistance, layerMask))
            {
                ClearAimCache();
                return false;
            }

            if (hit.collider != lastAimCollider)
            {
                lastAimCollider = hit.collider;
                lastAimInteractable = hit.collider.GetComponentInParent<IInteractable>();
            }

            if (lastAimInteractable == null || (lastAimInteractable is Object unityObj && unityObj == null))
            {
                lastAimInteractable = null;
                return false;
            }

            if (!lastAimInteractable.CanInteract(inventory)) return false;

            target = lastAimInteractable;
            return true;
        }

        private void StartInteraction()
        {
            if (!TryGetAimInteractable(out IInteractable target)) return;

            interactable = target;
            interactable.Interact(gameObject);

            bool isSingleUse = interactable.IsSingleUse();
            if (isSingleUse) OnInteractTriggered?.Invoke();
            ToggleInteractionUI(!isSingleUse);

            if (isSingleUse) interactable = null;
            else
            {
                Transform cameraPoint = interactable.GetCameraPoint();
                if (cameraPoint == null)
                {
                    StopInteraction();
                    return;
                }

                cameraAnimation = StartCoroutine(MoveToInteractible(cameraPoint));
            }
        }

        private IEnumerator MoveToInteractible(Transform cameraPoint)
        {
            Vector3 startPos = transform.position;
            Quaternion startRot = transform.rotation;


            float elapsed = 0f;
            while (elapsed < moveDuration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.SmoothStep(0, 1, elapsed / moveDuration);

                transform.position = Vector3.Lerp(startPos, cameraPoint.position, t);
                transform.rotation = Quaternion.Slerp(startRot, cameraPoint.rotation, t);

                yield return null;
            }

            transform.position = cameraPoint.position;
            transform.rotation = cameraPoint.rotation;
            SetFirstPersonVisibility(false);
        }

        public void StopInteraction()
        {
            if (interactable == null)
            {
                ToggleInteractionUI(false);
                return;
            }

            interactable.StopInteraction();
            interactable = null;
            if (cameraAnimation != null) StopCoroutine(cameraAnimation);
            cameraAnimation = null;

            transform.localPosition = GameplayPosition;
            transform.localScale = new Vector3(1f, 1f, 1f);
            ToggleInteractionUI(false);
        }

        private void ToggleInteractionUI(bool isInteracting)
        {
            if (movement == null) return;
            movement.isInInteraction = isInteracting;
            if (!isInteracting) SetFirstPersonVisibility(true);
            movement.onInteractionStateChanged?.Invoke(isInteracting);
            if (isInteracting)
                movement.SwitchToInteractionControls();
            else
                movement.SwitchToGameplayControls();


            UpdateCursorState();
            if (human == null || !human.isDead.Value)
            {
                GetComponentInParent<Inventory>()?.ToggleUI(!isInteracting);
            }
        }

        public void UpdateCursorState()
        {
            if (movement == null) return;
            bool isSpectating = spectatorController != null && spectatorController.IsSpectating;
            bool unlockCursor = movement.isPaused || movement.isInInteraction ||
                (human != null && human.isDead.Value && (!isSpectating || spectatorTerminalCursor));
            UnityEngine.Cursor.lockState = unlockCursor ? CursorLockMode.None : CursorLockMode.Locked;
            UnityEngine.Cursor.visible = unlockCursor;
        }

        public void SetSpectatorCursor(bool isTerminalTarget)
        {
            if (!IsOwner) return;
            spectatorTerminalCursor = isTerminalTarget;
            UpdateCursorState();
        }

        private IEnumerator TransitionToSpectator(float delay)
        {
            yield return new WaitForSeconds(delay);
            spectatorTransition = null;

            if (!human.isDead.Value) yield break;

            // Вимикаємо керування головою від першої особи
            this.enabled = false;

            // Вмикаємо менеджер спостереження
            if (spectatorController != null)
            {
                SetFirstPersonVisibility(false);
                spectatorController.StartSpectating(this.transform);
            }
        }

        #endregion

        private Vector2 previousLook;

        void Update()
        {
            if (movement == null || human == null || movement.controls == null) return;
            if (movement.isPaused || movement.isInInteraction || human.isDead.Value || human.IsEffectActive(EffectType.Freeze)) { ClearLookPull(); RestoreCameraFov(); return; }
            transform.localPosition = Vector3.MoveTowards(transform.localPosition, GameplayPosition,
                crouchCameraSpeed * Time.deltaTime);

            // Checks if there is a Player Body attached
            if (!playerBody)
            {
                Debug.LogError("Player body not assigned to CameraMovement script!");
                return;
            }

            Vector2 lookInput = PlayerMovement.Instance.controls.Gameplay.Look.ReadValue<Vector2>();
            previousLook = Vector2.Lerp(previousLook, lookInput, 20f * Time.deltaTime);

            float mouseX = previousLook.x * mouseSensitivity;
            float mouseY = previousLook.y * mouseSensitivity;

            // Rotates the camera and a player body
            xRotation -= mouseY;
            xRotation = Mathf.Clamp(xRotation, -90f, 90f);
            transform.localRotation = Quaternion.Euler(xRotation, 0f, 0f);
            playerBody.Rotate(Vector3.up * mouseX);
            ApplyPendingLookPull();
        }

        private void LateUpdate()
        {
            if (!IsOwner || movement == null || human == null || !movement.IsSpawned) return;
            if (human.isDead.Value || movement.isInInteraction)
            {
                ItemOutlineRegistry.ClearAll();
                return;
            }

            ItemOutlineRegistry.UpdateProximity(transform.position);
            BestiaryEncounterDetector.TickLocalCamera(cachedCamera, playerBody != null ? playerBody : transform.root);
        }

        /// <summary>
        /// Gently pulls the local owner's gaze toward a world target for this frame (e.g. Grinder hypnosis).
        /// Capped below deliberate mouse movement so the player can always flick away.
        /// </summary>
        public void AddLookPull(Vector3 worldTarget, float strength, float fovReduction = 0f)
        {
            if (!IsOwner || movement == null || human == null || movement.isPaused || movement.isInInteraction ||
                human.isDead.Value || human.IsEffectActive(EffectType.Freeze))
            {
                return;
            }

            float clampedStrength = Mathf.Clamp01(strength);
            if (clampedStrength > pendingLookPullStrength)
            {
                pendingLookPullStrength = clampedStrength;
                pendingLookPullTarget = worldTarget;
            }

            pendingFovReduction = Mathf.Clamp(Mathf.Max(pendingFovReduction, fovReduction), 0f, MaxFovReduction);
        }

        private void ClearLookPull()
        {
            pendingLookPullStrength = 0f;
            pendingFovReduction = 0f;
        }

        private void RestoreCameraFov()
        {
            if (cachedCamera != null)
            {
                cachedCamera.fieldOfView = Mathf.Lerp(cachedCamera.fieldOfView, baseFieldOfView, 8f * Time.deltaTime);
            }
        }

        private void ApplyPendingLookPull()
        {
            if (pendingLookPullStrength > 0.001f)
            {
                Vector3 toTarget = pendingLookPullTarget - transform.position;
                if (toTarget.sqrMagnitude > 0.01f)
                {
                    float maxStep = MaxLookPullDegreesPerSecond * pendingLookPullStrength * Time.deltaTime;

                    Vector3 flatDir = new Vector3(toTarget.x, 0f, toTarget.z);
                    if (flatDir.sqrMagnitude > 0.001f)
                    {
                        float yawDelta = Vector3.SignedAngle(playerBody.forward, flatDir.normalized, Vector3.up);
                        playerBody.Rotate(Vector3.up * Mathf.Clamp(yawDelta, -maxStep, maxStep));
                    }

                    Vector3 localDir = playerBody.InverseTransformDirection(toTarget.normalized);
                    float horizontal = Mathf.Max(0.01f, Mathf.Sqrt(localDir.x * localDir.x + localDir.z * localDir.z));
                    float desiredPitch = Mathf.Clamp(-Mathf.Atan2(localDir.y, horizontal) * Mathf.Rad2Deg, -85f, 85f);
                    float pitchDelta = Mathf.Clamp(desiredPitch - xRotation, -maxStep, maxStep);
                    xRotation = Mathf.Clamp(xRotation + pitchDelta, -90f, 90f);
                    transform.localRotation = Quaternion.Euler(xRotation, 0f, 0f);
                }
            }

            if (cachedCamera != null)
            {
                float targetFov = baseFieldOfView - pendingFovReduction;
                cachedCamera.fieldOfView = Mathf.Lerp(cachedCamera.fieldOfView, targetFov, 7f * Time.deltaTime);
            }

            ClearLookPull();
        }
    }
}
