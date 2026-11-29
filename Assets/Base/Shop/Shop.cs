using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Base.Shop
{
    public class Shop : ItemDeliveryTube
    {
        [SerializeField] private Vector3 spawnPosition;
        protected override Pose OutletPose => new(spawnPosition, Quaternion.identity);
        
        [SerializeField] List<ItemCard> cards;

        [Serializable]
        private sealed class QuickBuy
        {
            public ItemCard item;
            public UnityEngine.UI.Button button;
        }

        [SerializeField] private QuickBuy[] quickBuyButtons = Array.Empty<QuickBuy>();
        private GameManager gameManager;
        private Coroutine bindGameManagerRoutine;
        [SerializeField] private CategorySwitch categorySwitch;
        [SerializeField] private bool provideEmergencyLeafBlower = true;

        public static Shop Instance { get; private set; }
        public event Action<NetworkObject> PurchasedServer;

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
            }
        }

        public override void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (GameManager.Instance != null)
            {
                BindGameManager(GameManager.Instance);
            }
            else
            {
                BindGameManager(null);
                bindGameManagerRoutine = StartCoroutine(WaitForGameManagerAndBind());
            }
            if (IsServer)
            {
                StartCoroutine(DelayedInitialCheck());
            }
        }

        private System.Collections.IEnumerator DelayedInitialCheck()
        {
            // Allow save restoration in NetworkItemsHandler to complete before checking existing items
            yield return new WaitForSeconds(1.0f);
            EnsureFreeLeafBlowerServer();
        }

        public override void OnNetworkDespawn()
        {
            if (bindGameManagerRoutine != null)
            {
                StopCoroutine(bindGameManagerRoutine);
                bindGameManagerRoutine = null;
            }
            BindGameManager(null);
            base.OnNetworkDespawn();
        }

        private void BindGameManager(GameManager manager)
        {
            if (gameManager != null && gameManager != manager)
            {
                gameManager.teamMoney.OnValueChanged -= RefreshQuickBuyButtons;
                gameManager.teamRating.OnValueChanged -= RefreshQuickBuyButtons;
            }

            gameManager = manager;
            if (categorySwitch != null) categorySwitch.Bind(gameManager);
            if (gameManager != null)
            {
                gameManager.teamMoney.OnValueChanged -= RefreshQuickBuyButtons;
                gameManager.teamRating.OnValueChanged -= RefreshQuickBuyButtons;
                gameManager.teamMoney.OnValueChanged += RefreshQuickBuyButtons;
                gameManager.teamRating.OnValueChanged += RefreshQuickBuyButtons;
            }
            RefreshQuickBuyButtons(0, 0);
        }

        private System.Collections.IEnumerator WaitForGameManagerAndBind()
        {
            while (GameManager.Instance == null)
            {
                if (!IsSpawned)
                {
                    bindGameManagerRoutine = null;
                    yield break;
                }
                yield return null;
            }
            bindGameManagerRoutine = null;
            if (IsSpawned) BindGameManager(GameManager.Instance);
        }

        private void RefreshQuickBuyButtons(int previous, int current)
        {
            foreach (QuickBuy entry in quickBuyButtons)
                entry.button.interactable = IsSpawned && IsClient && gameManager != null &&
                    gameManager.teamMoney.Value >= entry.item.Price &&
                    gameManager.teamRating.Value >= entry.item.RequiredRating;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void BuyItemServerRpc(string name, int price)
        {
            if (!IsServer || GameManager.Instance == null) return;
            var card = cards.Find(c => c != null && c.itemName == name);
            if (card == null || card.itemPrefab == null || card.Price < 0 ||
                GameManager.Instance.teamRating.Value < card.RequiredRating ||
                GameManager.Instance.teamMoney.Value < card.Price) return;
            NetworkObject item = card.itemPrefab;

            NetworkObject purchased = DispenseServer(item);
            if (purchased == null) return;

            GameManager.Instance.teamMoney.Value -= card.Price;
            PurchasedServer?.Invoke(purchased);
            Debug.Log($"---Shop: Item bought: {item.name}");
        }

        /// <summary>
        /// Guarantees the team always has at least one standard-issue capture tool (LeafBlower).
        /// If none exist in the base or player inventories, one is spawned at the shop chute for free.
        /// </summary>
        public void EnsureFreeLeafBlowerServer()
        {
            if (!IsServer || !provideEmergencyLeafBlower) return;

            if (HasAnyLeafBlower())
            {
                Debug.Log("---Shop: Team already has a LeafBlower. No emergency spawn needed.");
                return;
            }

            SpawnFreeItem("LeafBlower");
        }

        public bool HasAnyLeafBlower()
        {
            if (NetworkItemsHandler.Instance != null && NetworkItemsHandler.Instance.activeSaveables != null)
            {
                foreach (var netObj in NetworkItemsHandler.Instance.activeSaveables)
                {
                    if (netObj != null && netObj.IsSpawned && netObj.GetComponent<Player.Equipment.LeafBlower.LeafBlower>() != null)
                    {
                        return true;
                    }
                }
            }

            var blowers = FindObjectsByType<Player.Equipment.LeafBlower.LeafBlower>(FindObjectsSortMode.None);
            foreach (var blower in blowers)
            {
                if (blower != null && blower.NetworkObject != null && blower.NetworkObject.IsSpawned)
                {
                    return true;
                }
            }

            return false;
        }

        public void SpawnFreeItem(string name)
        {
            if (!IsServer) return;

            var card = cards.Find(c => c != null && (c.itemName == name || (c.itemPrefab != null && c.itemPrefab.name.Contains(name))));
            if (card == null || card.itemPrefab == null)
            {
                Debug.LogWarning($"---Shop: Cannot find item prefab for {name} to spawn free item.");
                return;
            }

            if (DispenseServer(card.itemPrefab) != null)
                Debug.Log($"---Shop: Emergency free item spawned: {name}");
        }

    }
}
