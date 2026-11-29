using Base;
using Player.Equipment;
using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Player.Movement
{
    public enum SpectatorTargetType { Player, Terminal }

    [Serializable]
    public class SpectatorTarget
    {
        public Transform Transform;
        public SpectatorTargetType Type;
        public string DisplayName;
    }

    public class SpectatorController : NetworkBehaviour
    {
        [Header("Settings")]
        [SerializeField] private float followSmoothness = 10f;
        [SerializeField] private float mouseSensitivity = 2f;
        [SerializeField] private float distanceFromPlayer = 3f;
        [SerializeField] private float cameraCollisionPadding = 0.15f;
        [SerializeField] private LayerMask cameraCollisionLayers = Physics.DefaultRaycastLayers;

        private Transform camTransform;
        private List<SpectatorTarget> targets = new List<SpectatorTarget>();
        private int currentIndex = 0;
        private bool isSpectating = false;

        public bool IsSpectating => isSpectating;
        private bool IsPaused => PlayerMovement.Instance != null && PlayerMovement.Instance.isPaused;

        // Для орбітальної камери навколо гравців
        private float orbitX, orbitY;

        public override void OnNetworkSpawn()
        {
            // Non-owners never run spectator logic for this player object.
            if (!IsOwner) enabled = false;
        }

        public void StartSpectating(Transform cameraTransform)
        {
            if (!IsOwner) return;

            camTransform = cameraTransform;
            // Keep the camera with its persistent player when an additive mission unloads.
            camTransform.SetParent(NetworkObject.transform, true);
            isSpectating = true;
            this.enabled = true;
            SetCursorForTarget(true);

            RebuildTargetList();
            SwitchTarget(0);
        }

        public void StopSpectating()
        {
            if (!IsOwner) return;

            isSpectating = false;
            this.enabled = false;
            if (CameraMovement.Instance != null)
            {
                CameraMovement.Instance.SetSpectatorCursor(false);
            }
        }

        private void RebuildTargetList()
        {
            targets.Clear();

            // 1. Збираємо живих гравців через чистий список Netcode
            foreach (var player in NetworkManager.SpawnManager.SpawnedObjectsList)
            {
                if (!player.IsPlayerObject || player.IsLocalPlayer) continue;
                if (player.TryGetComponent<Human>(out var human) && !human.isDead.Value)
                {
                    targets.Add(new SpectatorTarget
                    {
                        Transform = player.transform,
                        Type = SpectatorTargetType.Player,
                        DisplayName = $"Гравець: {player.OwnerClientId}"
                    });
                }
            }

            // 2. Збираємо всі термінали та камери через твій NetworkItemsHandler та IInteractable
            if (NetworkItemsHandler.Instance != null && NetworkItemsHandler.Instance.activeSaveables != null)
            {
                int terminalCounter = 1;
                foreach (var netObj in NetworkItemsHandler.Instance.activeSaveables)
                {
                    // Захист від "знищених", але ще не прибраних з пам'яті C++ об'єктів у HashSet
                    if (netObj == null) continue;

                    // Перевіряємо, чи реалізує об'єкт твій інтерфейс взаємодії
                    if (netObj.TryGetComponent<Terminal>(out var interactable))
                    {
                        Transform camPoint = interactable.GetCameraPoint();

                        // Якщо в об'єкта є точка для камери — додаємо її у список спостереження!
                        if (camPoint != null)
                        {
                            targets.Add(new SpectatorTarget
                            {
                                Transform = camPoint,
                                Type = SpectatorTargetType.Terminal,
                                DisplayName = $"Термінал / Камера #{terminalCounter++}"
                            });
                        }
                    }
                }

                if (targets.Count > 0)
                {
                    currentIndex = Mathf.Clamp(currentIndex, 0, targets.Count - 1);
                }
            }
        }

        private void Update()
        {
            if (!isSpectating || targets.Count == 0 || IsPaused || Keyboard.current == null) return;

            // Перемикання цілей клавішами A/D.
            if (Keyboard.current.dKey.wasPressedThisFrame)
            {
                NextTarget();
            }
            if (Keyboard.current.aKey.wasPressedThisFrame)
            {
                PrevTarget();
            }
        }

        private void LateUpdate()
        {
            if (!isSpectating || targets.Count == 0) return;

            var currentTarget = targets[currentIndex];

            // Якщо ціль зникла (гравець вийшов або меблі запакували в кубик)
            if (currentTarget.Transform == null)
            {
                RebuildTargetList();
                return;
            }

            if (currentTarget.Type == SpectatorTargetType.Terminal)
            {
                // Жорстка прив'язка до монітора термінала
                if (!IsPaused) SetCursorForTarget(true);
                camTransform.position = Vector3.Lerp(camTransform.position, currentTarget.Transform.position, Time.deltaTime * followSmoothness);
                camTransform.rotation = Quaternion.Slerp(camTransform.rotation, currentTarget.Transform.rotation, Time.deltaTime * followSmoothness);
            }
            else if (currentTarget.Type == SpectatorTargetType.Player)
            {
                // Орбітальна камера навколо живого гравця (3-я особа)
                if (!IsPaused)
                {
                    SetCursorForTarget(false);
                    if (Mouse.current != null)
                    {
                        Vector2 lookInput = Mouse.current.delta.ReadValue();
                        orbitX += lookInput.x * mouseSensitivity * 0.1f;
                        orbitY -= lookInput.y * mouseSensitivity * 0.1f;
                        orbitY = Mathf.Clamp(orbitY, -20f, 80f);
                    }
                }

                Quaternion rotation = Quaternion.Euler(orbitY, orbitX, 0);
                Vector3 targetPosition = currentTarget.Transform.position + Vector3.up * 1.5f; // Рівень плечей/голови
                Vector3 directionToCamera = rotation * Vector3.back;
                Vector3 position = targetPosition + directionToCamera * distanceFromPlayer;

                if (Physics.Raycast(
                    targetPosition,
                    directionToCamera,
                    out RaycastHit hit,
                    distanceFromPlayer,
                    cameraCollisionLayers,
                    QueryTriggerInteraction.Ignore))
                {
                    position = hit.point - directionToCamera * cameraCollisionPadding;
                }

                camTransform.rotation = Quaternion.Slerp(camTransform.rotation, rotation, Time.deltaTime * followSmoothness);
                Vector3 smoothedPosition = Vector3.Lerp(
                    camTransform.position,
                    position,
                    Time.deltaTime * followSmoothness);

                if (Physics.Raycast(
                    targetPosition,
                    smoothedPosition - targetPosition,
                    out hit,
                    Vector3.Distance(targetPosition, smoothedPosition),
                    cameraCollisionLayers,
                    QueryTriggerInteraction.Ignore))
                {
                    smoothedPosition = hit.point - (smoothedPosition - targetPosition).normalized * cameraCollisionPadding;
                }

                camTransform.position = smoothedPosition;
            }
        }

        private void SwitchTarget(int index)
        {
            if (targets.Count == 0) return;
            currentIndex = (index + targets.Count) % targets.Count;

            // TODO: Викликати UIManager.Instance.ShowSpectatorUI(targets[currentIndex].DisplayName);
            SetCursorForTarget(targets[currentIndex].Type == SpectatorTargetType.Terminal);
            Debug.Log($"Спостерігаємо за: {targets[currentIndex].DisplayName}");
            Debug.Log($"скіку: {targets.Count}");

        }

        private void SetCursorForTarget(bool isTerminalTarget)
        {
            if (CameraMovement.Instance != null)
            {
                CameraMovement.Instance.SetSpectatorCursor(isTerminalTarget);
            }
        }

        private void NextTarget() => SwitchTarget(currentIndex + 1);
        private void PrevTarget() => SwitchTarget(currentIndex - 1);
    }
}
