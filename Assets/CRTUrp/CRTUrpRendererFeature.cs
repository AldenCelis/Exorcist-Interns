using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

// Draws the CRT look over the finished image of any camera that has a CRTUrpEffect on it.
// It runs after the normal post-processing (bloom, vignette), so the whole picture, including the HUD,
// ends up on the "monitor". Cameras without a CRTUrpEffect are left completely alone and pay nothing.
public class CRTUrpRendererFeature : ScriptableRendererFeature
{
    private CRTPass pass;

    public override void Create()
    {
        pass = new CRTPass { renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (renderingData.cameraData.cameraType != CameraType.Game) return;
        if (!CRTUrpEffect.TryGet(renderingData.cameraData.camera, out _)) return;
        pass.ConfigureInput(ScriptableRenderPassInput.Color);   // make sure the camera image is in a texture we can read
        renderer.EnqueuePass(pass);
    }

    private class CRTPass : ScriptableRenderPass
    {
        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            if (!CRTUrpEffect.TryGet(cameraData.camera, out var effect)) return;

            Material material = effect.Prepare();
            if (material == null) return;

            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;   // the screen itself can't be read back

            TextureHandle source = resources.activeColorTexture;
            TextureDesc desc = renderGraph.GetTextureDesc(source);
            desc.name = "_CRTColor";
            desc.clearBuffer = false;
            desc.depthBufferBits = 0;
            TextureHandle destination = renderGraph.CreateTexture(desc);

            renderGraph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, destination, material, 0), "CRT effect");
            resources.cameraColor = destination;
        }
    }
}
