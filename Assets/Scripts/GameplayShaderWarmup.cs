using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Rendering
{
    internal static class GameplayShaderWarmup
    {
        // Retain the collection so its shaders survive scene unloads and UnloadUnusedAssets.
        private static ShaderVariantCollection variants;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            variants = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void WarmUpShaders()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return;

            variants = Resources.Load<ShaderVariantCollection>("GameplayShaderVariants");
            if (variants == null)
            {
                Debug.LogError("[GameplayShaderWarmup] Missing GameplayShaderVariants. Run Tools/Rendering/Rebuild Gameplay Shader Variants.");
                return;
            }

            // Unity 6000.7 D3D12 engine bug (UUM-162764): ShaderVariantCollection.WarmUp()
            // hits "d3d12: missing constants buffer entry." -> Access Violation in
            // ConstantBuffersD3D12::ResizeConstantBuffers (index 0xFFFF).
            // Retain the loaded ShaderVariantCollection reference so shaders stay included in
            // builds and survive UnloadUnusedAssets, and skip legacy WarmUp() on Direct3D12.
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12)
                return;

            if (!variants.isWarmedUp)
                variants.WarmUp();
        }
    }
}
