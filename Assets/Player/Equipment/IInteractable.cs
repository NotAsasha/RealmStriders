using UnityEngine;

namespace Player.Equipment
{
    public interface IInteractable
    {
        
        bool IsSingleUse() => false;
        Transform GetCameraPoint() => null;
        bool IsTaken() => false;
        bool CanInteract(Inventory inventory) => !IsTaken();
        void Interact(GameObject interactor);
        void StopInteraction();
    }
}
