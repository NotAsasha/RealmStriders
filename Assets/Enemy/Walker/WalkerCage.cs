using UnityEngine;

namespace Enemy.Walker
{
    /// <summary>
    /// Cage dropped by Walker (Hush). Passively dampens the holder's footstep noise radius while equipped.
    /// </summary>
    public class WalkerCage : EnemyCage
    {
        [Header("Cage of Silence")]
        [Tooltip("Multiplier applied to the holder's footstep noise radius while this cage is held.")]
        [SerializeField, Range(0.1f, 1f)] private float heldNoiseMultiplier = 0.5f;

        public override float FootstepNoiseMultiplier => heldNoiseMultiplier;
    }
}
