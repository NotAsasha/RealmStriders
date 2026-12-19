using System.Collections;
using UnityEngine;

public class SaveIndicator : MonoBehaviour
{
    [SerializeField] private Renderer indicatorRenderer;
    [SerializeField] private AudioSource sound;
    [SerializeField] private AudioClip successSound;
    [SerializeField] private AudioClip failSound;
    [SerializeField] private float blinkDuration = 1.5f;
    [SerializeField] private float blinkInterval = 0.12f;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private Coroutine blinkCoroutine;
    private MaterialPropertyBlock propertyBlock;
    private Color initialColor;
    private bool hasIndicator;

    private void OnEnable()
    {
        SaveGameButton.SaveCompleted += ShowResult;
    }

    private void OnDisable()
    {
        SaveGameButton.SaveCompleted -= ShowResult;
    }

    private void Awake()
    {
        if (indicatorRenderer == null || indicatorRenderer.sharedMaterial == null) return;

        initialColor = indicatorRenderer.sharedMaterial.color;
        propertyBlock = new MaterialPropertyBlock();
        hasIndicator = true;
    }

    public void ShowResult(bool succeeded)
    {
        if (!hasIndicator || indicatorRenderer == null || sound == null) return;

        if (blinkCoroutine != null)
        {
            StopCoroutine(blinkCoroutine);
        }

        blinkCoroutine = StartCoroutine(Blink(succeeded ? Color.green : Color.red));
        sound.PlayOneShot(succeeded ? successSound : failSound);
    }

    private IEnumerator Blink(Color color)
    {
        float elapsed = 0f;
        bool isColorShown = false;
        while (elapsed < blinkDuration)
        {
            isColorShown = !isColorShown;
            ApplyColor(isColorShown ? color : initialColor);
            yield return new WaitForSeconds(blinkInterval);
            elapsed += blinkInterval;
        }

        ApplyColor(initialColor);
        blinkCoroutine = null;
    }

    private void ApplyColor(Color color)
    {
        indicatorRenderer.GetPropertyBlock(propertyBlock);
        propertyBlock.SetColor(BaseColorId, color);
        propertyBlock.SetColor(ColorId, color);
        indicatorRenderer.SetPropertyBlock(propertyBlock);
    }
}
