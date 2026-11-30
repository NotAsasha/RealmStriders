using Player;
using Player.Movement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class Crosshair : MonoBehaviour
{
    [Header("Gameplay References")]
    [SerializeField] private CameraMovement cameraMovement;
    [SerializeField] private PlayerMovement playerMovement;
    [SerializeField] private Human human;
    [SerializeField] private SpectatorController spectatorController;

    [Header("Reticle Elements")]
    [SerializeField] private CanvasGroup canvasGroup;
    [SerializeField] private RectTransform coreDot;
    [SerializeField] private Image coreDotImage;
    [SerializeField] private RectTransform innerRing;
    [SerializeField] private Image innerRingImage;
    [SerializeField] private RectTransform outerRing;
    [SerializeField] private Image outerRingImage;

    [Header("Visibility & Transitions")]
    [SerializeField, Min(0.1f)] private float visibilityFadeSpeed = 10f;
    [SerializeField, Min(0.01f)] private float expandDuration = 0.16f;
    [SerializeField, Min(0.01f)] private float collapseDuration = 0.14f;

    [Header("Core Dot")]
    [SerializeField] private Color idleCoreColor = new Color(0.922f, 0.914f, 0.878f, 0.72f);
    [SerializeField] private Color interactCoreColor = new Color(1.0f, 0.945f, 0.76f, 1.0f);
    [SerializeField, Min(0.1f)] private float idleCoreScale = 1.0f;
    [SerializeField, Min(0.1f)] private float interactCoreScale = 1.32f;

    [Header("Inner Gimbal Ring")]
    [SerializeField] private Color innerRingColor = new Color(0.98f, 0.82f, 0.36f, 0.92f);
    [SerializeField, Min(0f)] private float innerIdleScale = 0.38f;
    [SerializeField, Min(0.1f)] private float innerHoverScale = 1.0f;
    [SerializeField] private float innerSpinSpeed = -38f;
    [SerializeField] private float innerEntryTwist = 45f;

    [Header("Outer Gimbal Ring")]
    [SerializeField] private Color outerRingColor = new Color(0.922f, 0.914f, 0.878f, 0.78f);
    [SerializeField, Min(0f)] private float outerIdleScale = 0.58f;
    [SerializeField, Min(0.1f)] private float outerHoverScale = 1.0f;
    [SerializeField] private float outerSpinSpeed = 24f;
    [SerializeField] private float outerEntryTwist = -30f;
    [SerializeField, Min(0f)] private float pulseAmplitude = 0.035f;
    [SerializeField, Min(0f)] private float pulseFrequency = 2.6f;

    [Header("Interact Confirm Pulse")]
    [SerializeField, Min(0.01f)] private float pulseDuration = 0.18f;
    [SerializeField, Min(0f)] private float interactPulseScale = 0.22f;

    private bool isGameplayScene;
    private bool isHoveringInteractable;
    private bool subscribedToInteract;
    private float visibility;
    private float interactBlend;
    private float interactPulseTimer;
    private float innerSpinAngle;
    private float outerSpinAngle;
    private float hoverPhase;
    private bool hasAppliedState;
    private float lastVisibility = -1f;
    private float lastInteractBlend = -1f;
    private float lastPulseNormalized = -1f;
    private float lastInnerAngle = -1f;
    private float lastOuterAngle = -1f;
    private float lastHoverPhase = -1f;

    private void Awake()
    {
        RefreshGameplayScene(SceneManager.GetActiveScene());
        SceneManager.activeSceneChanged += OnActiveSceneChanged;

        if (canvasGroup != null)
        {
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;
            canvasGroup.alpha = 0f;
        }

        visibility = 0f;
        interactBlend = 0f;
        hasAppliedState = false;
        lastVisibility = -1f;
        ApplyVisualState(0f, 0f, 0f, 0f, 0f, 0f);
    }

    private void OnEnable()
    {
        SubscribeInteract();
    }

    private void OnDisable()
    {
        UnsubscribeInteract();
    }

    private void OnDestroy()
    {
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        UnsubscribeInteract();
    }

    private void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;

        bool shouldShow = isGameplayScene &&
                          playerMovement != null &&
                          playerMovement.IsSpawned &&
                          playerMovement.IsOwner &&
                          !playerMovement.isPaused &&
                          !playerMovement.isInInteraction &&
                          (human == null || !human.isDead.Value) &&
                          (spectatorController == null || !spectatorController.IsSpectating);

        float targetVisibility = shouldShow ? 1f : 0f;
        visibility = Mathf.MoveTowards(visibility, targetVisibility, visibilityFadeSpeed * dt);

        if (!shouldShow && visibility <= 0.001f)
        {
            bool hadState = interactBlend > 0f || interactPulseTimer > 0f || isHoveringInteractable;
            visibility = 0f;
            interactBlend = 0f;
            interactPulseTimer = 0f;
            isHoveringInteractable = false;
            innerSpinAngle = 0f;
            outerSpinAngle = 0f;
            hoverPhase = 0f;

            if (hadState || (canvasGroup != null && canvasGroup.alpha > 0f))
            {
                ApplyVisualState(0f, 0f, 0f, 0f, 0f, 0f);
            }
            return;
        }

        bool canInteract = shouldShow && cameraMovement != null && cameraMovement.TryGetAimInteractable(out _);
        isHoveringInteractable = canInteract;

        float targetBlend = canInteract ? 1f : 0f;
        float duration = canInteract ? expandDuration : collapseDuration;
        interactBlend = Mathf.MoveTowards(interactBlend, targetBlend, dt / Mathf.Max(0.001f, duration));

        if (interactBlend > 0.001f)
        {
            innerSpinAngle = Mathf.Repeat(innerSpinAngle + innerSpinSpeed * dt, 360f);
            outerSpinAngle = Mathf.Repeat(outerSpinAngle + outerSpinSpeed * dt, 360f);
            hoverPhase += dt * pulseFrequency;
        }
        else
        {
            innerSpinAngle = 0f;
            outerSpinAngle = 0f;
            hoverPhase = 0f;
        }

        float pulseNormalized = 0f;
        if (interactPulseTimer > 0f)
        {
            interactPulseTimer = Mathf.Max(0f, interactPulseTimer - dt);
            float progress = 1f - (interactPulseTimer / Mathf.Max(0.001f, pulseDuration));
            pulseNormalized = Mathf.Sin(progress * Mathf.PI);
        }

        ApplyVisualState(visibility, interactBlend, pulseNormalized, innerSpinAngle, outerSpinAngle, hoverPhase);
    }

    public void ApplyVisualState(
        float currentVisibility,
        float currentInteractBlend,
        float pulseNormalized,
        float currentInnerAngle,
        float currentOuterAngle,
        float currentHoverPhase)
    {
        if (hasAppliedState &&
            Mathf.Abs(currentVisibility - lastVisibility) < 0.0001f &&
            Mathf.Abs(currentInteractBlend - lastInteractBlend) < 0.0001f &&
            Mathf.Abs(pulseNormalized - lastPulseNormalized) < 0.0001f &&
            Mathf.Abs(currentInnerAngle - lastInnerAngle) < 0.0001f &&
            Mathf.Abs(currentOuterAngle - lastOuterAngle) < 0.0001f &&
            Mathf.Abs(currentHoverPhase - lastHoverPhase) < 0.0001f)
        {
            return;
        }

        hasAppliedState = true;
        lastVisibility = currentVisibility;
        lastInteractBlend = currentInteractBlend;
        lastPulseNormalized = pulseNormalized;
        lastInnerAngle = currentInnerAngle;
        lastOuterAngle = currentOuterAngle;
        lastHoverPhase = currentHoverPhase;

        if (canvasGroup != null)
        {
            canvasGroup.alpha = currentVisibility;
        }

        float smooth = Mathf.SmoothStep(0f, 1f, currentInteractBlend);
        float overshoot = EvaluateOvershoot(currentInteractBlend);
        float breath = Mathf.Sin(currentHoverPhase) * pulseAmplitude * smooth;
        float coreBreath = Mathf.Sin(currentHoverPhase) * (pulseAmplitude * 1.4f) * smooth;
        float confirmKick = pulseNormalized * interactPulseScale;

        if (coreDot != null)
        {
            float scale = Mathf.Lerp(idleCoreScale, interactCoreScale, overshoot) + coreBreath + confirmKick;
            coreDot.localScale = new Vector3(scale, scale, 1f);
        }

        if (coreDotImage != null)
        {
            coreDotImage.color = Color.Lerp(idleCoreColor, interactCoreColor, smooth);
        }

        if (innerRing != null)
        {
            float scale = Mathf.LerpUnclamped(innerIdleScale, innerHoverScale, overshoot) + confirmKick * 0.85f;
            innerRing.localScale = new Vector3(scale, scale, 1f);
            float twist = Mathf.Lerp(innerEntryTwist, 0f, smooth);
            innerRing.localRotation = Quaternion.Euler(0f, 0f, currentInnerAngle + twist);
        }

        if (innerRingImage != null)
        {
            Color c = innerRingColor;
            c.a *= smooth;
            innerRingImage.color = c;
        }

        if (outerRing != null)
        {
            float scale = Mathf.LerpUnclamped(outerIdleScale, outerHoverScale, overshoot) + breath + confirmKick * 0.45f;
            outerRing.localScale = new Vector3(scale, scale, 1f);
            float twist = Mathf.Lerp(outerEntryTwist, 0f, smooth);
            outerRing.localRotation = Quaternion.Euler(0f, 0f, currentOuterAngle + twist);
        }

        if (outerRingImage != null)
        {
            Color c = outerRingColor;
            c.a *= smooth;
            outerRingImage.color = c;
        }
    }

    private static float EvaluateOvershoot(float t)
    {
        t = Mathf.Clamp01(t);
        const float c1 = 1.15f;
        const float c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    private void SubscribeInteract()
    {
        if (subscribedToInteract || cameraMovement == null) return;
        cameraMovement.OnInteractTriggered += HandleInteractTriggered;
        subscribedToInteract = true;
    }

    private void UnsubscribeInteract()
    {
        if (!subscribedToInteract) return;
        if (cameraMovement != null)
        {
            cameraMovement.OnInteractTriggered -= HandleInteractTriggered;
        }
        subscribedToInteract = false;
    }

    private void HandleInteractTriggered()
    {
        interactPulseTimer = pulseDuration;
    }

    private void OnActiveSceneChanged(Scene previous, Scene current)
    {
        RefreshGameplayScene(current);
    }

    private void RefreshGameplayScene(Scene scene)
    {
        string sceneName = scene.name;
        isGameplayScene = !string.IsNullOrEmpty(sceneName) && sceneName != "Menu" && sceneName != "SteamBoot";
    }

    [ContextMenu("Preview Idle")]
    private void PreviewIdle()
    {
        hasAppliedState = false;
        lastVisibility = -1f;
        ApplyVisualState(1f, 0f, 0f, 0f, 0f, 0f);
    }

    [ContextMenu("Preview Interactable")]
    private void PreviewInteractable()
    {
        hasAppliedState = false;
        lastVisibility = -1f;
        ApplyVisualState(1f, 1f, 0f, -18f, 12f, 0.5f);
    }
}
