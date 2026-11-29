using System.Collections.Generic;
using UnityEngine;
using Player.Equipment;
using Unity.Netcode;
using Enemy;

namespace Player.Equipment.Subwoofer
{
    public class Subwoofer : Item
    {
        [SerializeField] float effectRadius = 5f;
        [SerializeField] LayerMask entityLayer;
        [SerializeField] AudioSource audioS;
        [SerializeField] SoundProducer soundProducer;

        [SerializeField] GameObject effectBubble;
        [SerializeField] Renderer indicator;

        private float checkTimer = 0f;
        private const float CheckInterval = 0.5f;
        private Collider[] hitColliders = new Collider[10];
        private readonly HashSet<Entity> affectedEntitiesInTick = new();

        public NetworkVariable<bool> isOn = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            isOn.OnValueChanged += TurnOnEffects;
            TurnOnEffects(false, isOn.Value);
        }
        public override void OnNetworkDespawn()
        {
            isOn.OnValueChanged -= TurnOnEffects;
            base.OnNetworkDespawn();
        }

        private void TurnOnEffects(bool _, bool newV)
        {
            effectBubble.SetActive(newV);

            if (isOn.Value) // turn on
            {
                indicator.material.color = Color.green;
                audioS.Play();
            }
            else // turn off
            {
                indicator.material.color = Color.red;
                audioS.Pause();
            }
        }

        override protected void ExecuteItemAction(GameObject player)
        {
            SwitchStateServerRpc();
        }

        public override bool CanBeRemotelyActivated => CanAcceptRemoteActivation;

        public override bool TryRemoteActivateServer()
        {
            if (!IsServer || !CanAcceptRemoteActivation) return false;
            isOn.Value = !isOn.Value;
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SwitchStateServerRpc(RpcParams rpc = default)
        {
            if (!TryGetUsableHolderServer(rpc.Receive.SenderClientId, out _)) return;
            isOn.Value = !isOn.Value;
        }

        public override void TurnOffServer()
        {
            if (IsServer && isOn.Value)
            {
                isOn.Value = false;
            }
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned) return;

            bool auraActive = isOn.Value && (!isCurrentlyHeld || IsEquipped);
            if (auraActive) soundProducer?.StartContinuousNoise();
            else soundProducer?.StopContinuousNoise();

            if (!auraActive) return;

            checkTimer += Time.deltaTime;
            if (checkTimer >= CheckInterval)
            {
                checkTimer = 0f;
                CheckAuraEffects();
            }
        }

        private void CheckAuraEffects()
        {
            int numColliders = Physics.OverlapSphereNonAlloc(
                transform.position,
                effectRadius,
                hitColliders,
                entityLayer,
                QueryTriggerInteraction.Collide
            );

            affectedEntitiesInTick.Clear();

            for (int i = 0; i < numColliders; i++)
            {
                var col = hitColliders[i];
                hitColliders[i] = null;
                if (col == null) continue;

                var enemy = col.GetComponentInParent<Entity>();
                if (enemy == null || !enemy.IsSpawned || enemy.isDead.Value || !affectedEntitiesInTick.Add(enemy)) continue;

                // Slot 0: Subwoofer owns this weakness layer.
                enemy.ApplyWeakStack(1, 2f, slot: 0);
            }
        }

        private void OnDrawGizmosSelected()
        {
            Color transparentColor = Color.blueViolet;
            transparentColor.a = 0.15f;
            Gizmos.color = transparentColor;

            Gizmos.DrawSphere(transform.position, effectRadius);

            Color wireColor = Color.blueViolet;
            wireColor.a = 0.7f;
            Gizmos.color = wireColor;
            Gizmos.DrawWireSphere(transform.position, effectRadius);
        }
    }
}
