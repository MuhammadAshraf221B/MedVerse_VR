using UnityEngine;
using UnityEngine.InputSystem;

public class ModelDepthMover : MonoBehaviour
{
    [Header("Movement Settings")]
    [SerializeField] private float moveSpeed = 1.2f;
    [SerializeField] private float minDistance = 0.4f;
    [SerializeField] private float maxDistance = 4.0f;
    [SerializeField] private bool invertSideButtons = false;

    void Update()
    {
        if (Mouse.current == null) return;

        bool forwardPressed = Mouse.current.forwardButton.isPressed;
        bool backPressed = Mouse.current.backButton.isPressed;

        if (!forwardPressed && !backPressed) return;

        float direction = 0f;
        if (forwardPressed) direction += 1f; 
        if (backPressed) direction -= 1f;   

        if (invertSideButtons) direction = -direction;

        if (Mathf.Abs(direction) > 0.01f)
        {
            MoveModel(direction * moveSpeed * Time.deltaTime);
        }
    }

    private void MoveModel(float delta)
    {
        Camera cam = Camera.main;
        if (cam != null)
        {
            Vector3 forward = cam.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
            forward.Normalize();

            Vector3 targetPos = transform.position + forward * delta;
            Vector3 camFlatPos = new Vector3(cam.transform.position.x, targetPos.y, cam.transform.position.z);
            Vector3 offset = targetPos - camFlatPos;

            float currentDist = offset.magnitude;
            if (currentDist > 0.001f)
            {
                float clampedDist = Mathf.Clamp(currentDist, minDistance, maxDistance);
                transform.position = camFlatPos + offset.normalized * clampedDist;
            }
        }
        else
        {
            Vector3 pos = transform.position;
            pos.z = Mathf.Clamp(pos.z + delta, minDistance, maxDistance);
            transform.position = pos;
        }
    }
}