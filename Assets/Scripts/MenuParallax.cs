using UnityEngine;
using UnityEngine.InputSystem;

public class MenuParallax : MonoBehaviour
{
    [Header("Settings")]
    public float movementIntensity = 0.5f;
    public float rotationIntensity = 1.0f;
    public float smoothing = 5.0f;

    private Vector3 initialPosition;
    private Quaternion initialRotation;

    private void Start()
    {
        initialPosition = transform.position;
        initialRotation = transform.rotation;
    }

    private void Update()
    {
        if (!float.IsFinite(transform.position.x) || !float.IsFinite(transform.position.y) || !float.IsFinite(transform.position.z) ||
            !float.IsFinite(transform.rotation.x) || !float.IsFinite(transform.rotation.y) || !float.IsFinite(transform.rotation.z) || !float.IsFinite(transform.rotation.w))
        {
            transform.position = initialPosition;
            transform.rotation = initialRotation;
        }

        if (Mouse.current == null || Screen.width <= 0 || Screen.height <= 0) return;

        // Get mouse position in normalized screen space (-1 to 1)
        Vector2 mousePos = Mouse.current.position.ReadValue();
        if (!float.IsFinite(mousePos.x) || !float.IsFinite(mousePos.y)) return;

        float x = Mathf.Clamp((mousePos.x / Screen.width) * 2f - 1f, -1f, 1f);
        float y = Mathf.Clamp((mousePos.y / Screen.height) * 2f - 1f, -1f, 1f);

        // Target position shift
        Vector3 targetPos = initialPosition + new Vector3(x * movementIntensity, y * movementIntensity, 0f);

        // Target rotation shift
        Quaternion targetRot = initialRotation * Quaternion.Euler(-y * rotationIntensity, x * rotationIntensity, 0f);

        if ((transform.position - targetPos).sqrMagnitude < 1e-7f && Quaternion.Angle(transform.rotation, targetRot) < 0.001f)
            return;

        // Smooth transition
        float t = Time.deltaTime * smoothing;
        transform.position = Vector3.Lerp(transform.position, targetPos, t);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, t);
    }
}
