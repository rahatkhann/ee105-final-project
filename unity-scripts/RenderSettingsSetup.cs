// RenderSettingsSetup.cs
// Added to the GameManager object by GameManager at runtime (no Editor setup).
// Runs once at startup and sets up frame rate, anti-aliasing, shadows,
// post-processing, fog, ambient light and the sun so the whole game looks
// smoother and nicer.
// RoadBuilder also calls SetLevelGrading() so each level gets its own color mood.

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class RenderSettingsSetup : MonoBehaviour
{
    [Header("Frame rate")]
    // VSync follows the monitor refresh rate and gives the smoothest motion.
    // When VSync is on, Unity ignores targetFrameRate, so we leave it at -1 (default).
    public bool useVSync = true;
    public int fallbackFrameRate = 60;      // only used when VSync is turned off

    [Header("Anti-aliasing")]
    public bool setAntiAliasing = true;
    // NOTE: this changes the URP asset while playing. It is put back when the game stops.
    public int msaaSamples = 4;

    [Header("Shadows (URP asset, put back when the game stops)")]
    public bool setShadows = true;
    public float shadowDistance = 90f;    // shadows reach into the fog, so they fade out there instead of popping in
    public int shadowCascades = 2;        // 2 or more = sharper shadows near the car (only raised, never lowered)
    public float shadowFadeOut = 0.15f;   // the far end of the shadows fades out softly (0.15 = the last 15 percent)

    [Header("Post-processing (uses the Volume already in the scene)")]
    public bool setPostProcessing = true;
    public float bloomIntensity = 0.3f;
    public float bloomThreshold = 1.0f;
    public float vignetteIntensity = 0.2f;
    public float saturation = 10f;
    public float contrast = 8f;

    [Header("Sky, fog and ambient")]
    public bool setFog = true;
    public Color fogColor = new Color(0.70f, 0.84f, 0.96f);   // light horizon blue, so the far road melts into the sky
    public float fogStart = 40f;
    public float fogEnd = 110f;           // keep below about 129, where road pieces wrap to the front
    public bool matchBackgroundToFog = false;  // true = solid color instead of the sky (hides the clouds)
    public bool tintSkybox = false;            // true = tint a procedural sky toward the fog color
    public Color ambientSky = new Color(0.62f, 0.78f, 0.95f);
    public Color ambientEquator = new Color(0.78f, 0.80f, 0.80f);
    public Color ambientGround = new Color(0.40f, 0.42f, 0.38f);

    [Header("Sun")]
    public bool setSun = true;
    public Vector3 sunAngle = new Vector3(45f, -30f, 0f);
    public Color sunColor = new Color(1f, 0.96f, 0.88f);
    public float sunIntensity = 1.2f;
    public float shadowStrength = 0.6f;

    // The URP asset, and its values from before we changed them (put back in OnDestroy).
    private UniversalRenderPipelineAsset urp;
    private int savedMsaa = -1, savedCascades = -1;
    private float savedShadowDistance = -1f, savedBorder = -1f;

    // Volume parts we keep, so the level color grading can change them later.
    private ColorAdjustments colorAdjust;
    private WhiteBalance whiteBalance;
    private float baseWarmth, baseTint;   // the profile's own white balance (the level look is added on top)

    // The level color grading, set by RoadBuilder. Static, so the order scripts start in does not matter.
    private static RenderSettingsSetup active;
    private static float levelWarmth, levelTint, levelSaturation, levelContrast;

    // Enter Play Mode Options are on in this project (no domain reload), so static
    // fields keep their values from the last Play session. Clear them first.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        active = null;
        levelWarmth = levelTint = levelSaturation = levelContrast = 0f;
    }

    void Awake()
    {
        // Start clean (Enter Play Mode Options: fields can keep values from before).
        savedMsaa = savedCascades = -1;
        savedShadowDistance = savedBorder = -1f;
        colorAdjust = null;
        whiteBalance = null;
        baseWarmth = baseTint = 0f;
        active = this;
        urp = FindUrpAsset();
        SetupFrameRate();
        if (setAntiAliasing) SetupAntiAliasing();
        if (setShadows) SetupShadows();
        if (setFog) SetupFogAndAmbient();
    }

    void Start()
    {
        // These searches run once here and never in Update.
        if (setPostProcessing) SetupVolume();
        if (setSun) SetupSun();
    }

    void OnDestroy()
    {
        if (active == this) active = null;

        // Put the URP asset back the way it was, so playing in the Editor
        // does not change the project file.
        if (urp == null) return;
        if (savedMsaa >= 0) urp.msaaSampleCount = savedMsaa;
        if (savedShadowDistance >= 0f) urp.shadowDistance = savedShadowDistance;
        if (savedCascades >= 0) urp.shadowCascadeCount = savedCascades;
        if (savedBorder >= 0f) urp.cascadeBorder = savedBorder;
    }

    static UniversalRenderPipelineAsset FindUrpAsset()
    {
        RenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline;
        if (pipeline == null) pipeline = GraphicsSettings.defaultRenderPipeline;
        return pipeline as UniversalRenderPipelineAsset;
    }

    void SetupFrameRate()
    {
        if (useVSync)
        {
            QualitySettings.vSyncCount = 1;
            Application.targetFrameRate = -1;
        }
        else
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = fallbackFrameRate;
        }
    }

    void SetupAntiAliasing()
    {
        bool msaaOn = false;
        if (urp != null)
        {
            // Only raise it, never lower what the project already uses.
            if (urp.msaaSampleCount < msaaSamples)
            {
                savedMsaa = urp.msaaSampleCount;
                urp.msaaSampleCount = msaaSamples;
            }
            msaaOn = urp.msaaSampleCount > 1;
        }

        Camera cam = Camera.main;
        if (cam == null) return;
        UniversalAdditionalCameraData data = cam.GetComponent<UniversalAdditionalCameraData>();
        if (data == null) return;

        data.renderPostProcessing = true;     // it is OFF in the scene, so the Volume did nothing
        if (!msaaOn) data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;  // SMAA
    }

    // Longer shadows that fade out softly at the far end. With the default
    // shadow distance, shadows popped in about halfway down the road.
    void SetupShadows()
    {
        if (urp == null) return;
        // Only raise these, never lower what the project already uses.
        if (urp.shadowDistance < shadowDistance)
        {
            savedShadowDistance = urp.shadowDistance;
            urp.shadowDistance = shadowDistance;
        }
        int cascades = Mathf.Clamp(shadowCascades, 1, 4);
        if (urp.shadowCascadeCount < cascades)
        {
            savedCascades = urp.shadowCascadeCount;
            urp.shadowCascadeCount = cascades;
        }
        if (urp.cascadeBorder < shadowFadeOut)
        {
            savedBorder = urp.cascadeBorder;
            urp.cascadeBorder = shadowFadeOut;
        }
    }

    void SetupFogAndAmbient()
    {
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = fogColor;
        RenderSettings.fogStartDistance = fogStart;
        RenderSettings.fogEndDistance = fogEnd;

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = ambientSky;
        RenderSettings.ambientEquatorColor = ambientEquator;
        RenderSettings.ambientGroundColor = ambientGround;

        // Tint a procedural sky only if the scene has one (copy it, so the asset stays clean).
        Material sky = RenderSettings.skybox;
        if (tintSkybox && sky != null && sky.HasProperty("_SkyTint"))
        {
            Material copy = new Material(sky);
            copy.SetColor("_SkyTint", fogColor);
            RenderSettings.skybox = copy;
        }

        Camera cam = Camera.main;
        if (matchBackgroundToFog && cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = fogColor;
        }
    }

    void SetupVolume()
    {
        Volume volume = FindAnyObjectByType<Volume>();
        if (volume == null) return;

        // volume.profile is an instance copy, so the profile asset on disk is not changed.
        VolumeProfile profile = volume.profile;
        if (profile == null) return;

        Bloom bloom;
        if (!profile.TryGet(out bloom)) bloom = profile.Add<Bloom>(true);
        bloom.intensity.Override(bloomIntensity);
        bloom.threshold.Override(bloomThreshold);

        Vignette vignette;
        if (!profile.TryGet(out vignette)) vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(vignetteIntensity);
        vignette.smoothness.Override(0.4f);

        ColorAdjustments color;
        if (!profile.TryGet(out color)) color = profile.Add<ColorAdjustments>(true);
        colorAdjust = color;

        // White balance (warmer or cooler) for the level color grading.
        // If the profile already has one, keep its values and add the level look on top.
        WhiteBalance wb;
        if (profile.TryGet(out wb))
        {
            baseWarmth = wb.temperature.value;
            baseTint = wb.tint.value;
        }
        else
        {
            wb = profile.Add<WhiteBalance>(true);
        }
        whiteBalance = wb;

        ApplyGrading();   // saturation, contrast and white balance

        // Add soft tonemapping only if the profile has none (keep the team's own choice).
        Tonemapping tone;
        if (!profile.TryGet(out tone))
        {
            tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);
        }
    }

    // Called by RoadBuilder: the color mood of the current level. While the level
    // changes, RoadBuilder calls this every frame with values blending to the new level.
    //   warmth          = white balance temperature (+ warmer / - cooler)
    //   tint            = white balance tint (+ pinker / - greener)
    //   saturationBoost = added to the Saturation field above
    //   contrastBoost   = added to the Contrast field above
    public static void SetLevelGrading(float warmth, float tint, float saturationBoost, float contrastBoost)
    {
        levelWarmth = warmth;
        levelTint = tint;
        levelSaturation = saturationBoost;
        levelContrast = contrastBoost;
        if (active != null) active.ApplyGrading();
    }

    // The base look (the Inspector values) plus the current level's look.
    void ApplyGrading()
    {
        if (colorAdjust != null)
        {
            colorAdjust.saturation.Override(saturation + levelSaturation);
            colorAdjust.contrast.Override(contrast + levelContrast);
        }
        if (whiteBalance != null)
        {
            whiteBalance.temperature.Override(baseWarmth + levelWarmth);
            whiteBalance.tint.Override(baseTint + levelTint);
        }
    }

    void SetupSun()
    {
        Light sun = RenderSettings.sun;
        if (sun == null)
        {
            // The scene has one light, the Directional Light.
            Light found = FindAnyObjectByType<Light>();
            if (found != null && found.type == LightType.Directional) sun = found;
        }
        if (sun == null) return;

        sun.transform.rotation = Quaternion.Euler(sunAngle.x, sunAngle.y, sunAngle.z);
        sun.color = sunColor;
        sun.intensity = sunIntensity;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = shadowStrength;
    }
}
