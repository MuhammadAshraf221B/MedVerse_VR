using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;

public class ScrollModelScaler : MonoBehaviour
{
    [Header("Zoom Settings")]
    [SerializeField] private float zoomStep = 0.15f;
    [SerializeField] private float minScale = 0.3f;
    [SerializeField] private float maxScale = 3.5f;

    [Header("Rotation Settings")]
    [SerializeField] private float rotationStep = 15f;

    [Header("Optional UI Feedback")]
    [SerializeField] private TextMeshProUGUI scrollModeText;

    private bool isRotateMode = false;

    void Start()
    {
        UpdateModeUI();
    }

    void Update()
    {
        if (Mouse.current == null) return;

        if (Mouse.current.middleButton.wasPressedThisFrame)
        {
            isRotateMode = !isRotateMode;
            UpdateModeUI();
        }

        float scrollY = Mouse.current.scroll.ReadValue().y;
        if (Mathf.Abs(scrollY) > 0.01f)
        {
            float direction = Mathf.Sign(scrollY);

            if (isRotateMode)
            {
                transform.Rotate(Vector3.up, direction * rotationStep, Space.World);
            }
            else
            {
                float currentScale = transform.localScale.x;
                float targetScale = Mathf.Clamp(currentScale + (direction * zoomStep), minScale, maxScale);
                transform.localScale = Vector3.one * targetScale;
            }
        }
    }

    private void UpdateModeUI()
    {
        if (scrollModeText != null)
        {
            scrollModeText.text = isRotateMode ? "Wheel: Rotate" : "Wheel: Zoom";
        }
    }
}