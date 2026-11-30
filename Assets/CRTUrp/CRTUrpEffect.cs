using System.Collections.Generic;
using BrewedInk.CRT;
using UnityEngine;
using UnityEngine.InputSystem;

// Put on a camera to give it the CRT look (URP version of the pack's CRTCameraBehaviour).
// It owns the settings and the material; CRTUrpRendererFeature draws it. The local player's camera is the
// only one that renders, so only the local player sees the effect. Press the toggle key (default C) to
// switch it off, which is also the quick fix on a slow device.
[RequireComponent(typeof(Camera))]
public class CRTUrpEffect : MonoBehaviour
{
    private static readonly Dictionary<Camera, CRTUrpEffect> Active = new Dictionary<Camera, CRTUrpEffect>();

    public static bool TryGet(Camera camera, out CRTUrpEffect effect)
    {
        return Active.TryGetValue(camera, out effect) && effect != null;
    }

    [Header("Look")]
    [Tooltip("One of the pack's presets (Assets/CRT-Free/CRTs), or your own made from Create > BrewedInk > CRT-DataConfig.")]
    [SerializeField] private CRTDataObject preset;
    [Tooltip("The URP CRT material (Assets/CRTUrp/CRTUrp.mat).")]
    [SerializeField] private Material baseMaterial;

    [Header("Control")]
    [SerializeField] private bool startOn = true;
    [SerializeField] private Key toggleKey = Key.C;
    [Tooltip("Turns off the faint mirrored glow at the screen edges (it can ghost the menu text).")]
    [SerializeField] private bool noEdgeGlow = false;

    private Camera cam;
    private Material runtime;
    private CRTData data;
    private bool on;

    public bool IsOn => on;
    public void SetPreset(CRTDataObject newPreset) { preset = newPreset; data = preset != null ? preset.data.Clone() : null; }

    private void OnEnable()
    {
        cam = GetComponent<Camera>();
        Active[cam] = this;
        on = startOn;
        if (baseMaterial != null) runtime = new Material(baseMaterial) { hideFlags = HideFlags.HideAndDontSave };
        if (preset != null) { data = preset.data.Clone(); if (noEdgeGlow) data.innerMonitorShine = 0f; }
    }

    private void OnDisable()
    {
        if (cam != null) Active.Remove(cam);
        if (runtime != null) Destroy(runtime);
        runtime = null;
    }

    private void Update()
    {
        // Every player's copy of this camera exists, but only the owner's camera is switched on.
        if (cam == null || !cam.enabled) return;
        var keyboard = Keyboard.current;
        if (keyboard != null && keyboard[toggleKey].wasPressedThisFrame && Cursor.lockState == CursorLockMode.Locked)
            on = !on;
    }

    // Called by the renderer feature every frame this camera renders. Returns null if there's nothing to draw.
    public Material Prepare()
    {
        if (!on || runtime == null || data == null) return null;

        runtime.SetFloat("_MaxColorsRed", data.maxColorChannels.red);
        runtime.SetFloat("_MaxColorsGreen", data.maxColorChannels.green);
        runtime.SetFloat("_MaxColorsBlue", data.maxColorChannels.blue);
        runtime.SetFloat("_Spread", data.dithering4);
        runtime.SetFloat("_Spread8", data.dithering8);
        runtime.SetFloat("_VigSize", data.vignette);
        runtime.SetFloat("_BorderOutterRound", data.monitorRoundness);
        runtime.SetFloat("_BorderInnerDarkerAmount", 1 - data.innerMonitorDarkness);
        runtime.SetFloat("_CrtGlowAmount", data.innerMonitorShine);
        runtime.SetFloat("_CrtReflectionRadius", data.innerMonitorShineRadius);
        runtime.SetFloat("_CrtReflectionCurve", data.innerMonitorShineCurve);
        runtime.SetFloat("_Curvature2", data.monitorCurve);
        runtime.SetFloat("_Curvature", data.innerCurve);
        runtime.SetFloat("_BorderZoom", data.zoom);
        runtime.SetFloat("_BorderInnerSizeX", data.monitorInnerSize.width);
        runtime.SetFloat("_BorderInnerSizeY", data.monitorInnerSize.height);
        runtime.SetFloat("_Desaturation", data.maxColorChannels.greyScale);
        runtime.SetFloat("_BorderOutterSizeX", data.monitorOutterSize.width);
        runtime.SetFloat("_BorderOutterSizeY", data.monitorOutterSize.height);
        runtime.SetVector("_ColorScans", new Vector4(data.colorScans.greenChannelMultiplier, data.colorScans.redBlueChannelMultiplier, data.colorScans.sizeMultiplier, 0f));
        if (data.monitorTexture != null) runtime.SetTexture("_BorderTex", data.monitorTexture);
        runtime.SetColor("_BorderTint", data.monitorColor);
        runtime.SetFloat("_Pixelation", data.pixelationAmount > 1 ? Mathf.Min(300, data.pixelationAmount) : 0f);
        return runtime;
    }
}
