// RoadBuilder.cs
// Builds a road by code and makes it look like the car is driving:
//   - a dark road with ground on both sides (ground has light/dark stripes)
//   - white dashed lane lines and darker asphalt patches that slide toward the camera
//   - curbs along the road edges
//   - things beside the road, which depend on the LEVEL picked in the menu:
//       Forest : trees, pines, bushes and rocks
//       City   : buildings with windows, columns and roof boxes, and street lamps on concrete
//       USC    : brick halls with stone columns, tile roofs and small towers, palm trees,
//                and lamp posts with cardinal and gold banners
//     (or your own models, if Side Prefabs is filled in)
//   - thin speed lines at high speed (only when Effects is on)
//
// The car never really moves forward. The lines and the roadside objects
// move backward at the game speed and jump back to the front when they
// pass the camera. That gives an endless road. Behind the start menu the
// road keeps rolling slowly (GameManager.ScrollSpeed).
//
// Each level also has its own fog, light, sun angle, sky tint and color mood.
// When the level changes in the menu, these blend smoothly to the new level.
//
// Add this to the "Game" object. Then untick "Build Ground" on GameManager.
//
// Far end note: new things appear at z = backZ + wrapLength (about 129 with the
// default numbers). Keep the fog end below that so the jump is never seen.
// New roadside things also grow up out of the ground there, inside the fog.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class RoadBuilder : MonoBehaviour
{
    [Header("Road")]
    public float laneWidth = 2f;          // keep the same as PlayerController.laneWidth
    public float roadLength = 120f;       // how far the road reaches ahead
    public float backZ = -15f;            // things behind this jump back to the front
    public Color roadColor = new Color(0.2f, 0.2f, 0.22f);
    public Color grassColor = new Color(0.25f, 0.55f, 0.25f);   // used by the Forest level

    [Header("Lane lines")]
    public float dashLength = 2f;
    public float dashSpacing = 6f;        // distance from one dash to the next

    [Header("Roadside")]
    public GameObject[] sidePrefabs;      // optional: trees, buildings, signs... (used on every level)
    public float sideSpacing = 12f;       // distance between roadside objects
    public float sideDistance = 6f;       // how far from the road center
    public float sidePrefabScale = 1f;

    [Header("Extras")]
    public bool buildCurbs = true;        // colored blocks along the road edges
    public bool buildGrassStripes = true; // light bands on the ground that sell speed
    public bool setLevelFog = true;       // each level gets its own fog, light, sun angle and color mood
    public bool tintSky = true;           // each level tints the sky a little (your sky stays; Forest is unchanged)
    public bool buildRoadPatches = true;  // darker and lighter asphalt patches roll by
    public bool speedLines = true;        // thin white streaks at high speed (only when Effects is on)
    public float riseDistance = 18f;      // new roadside things grow out of the ground over this distance
    public float atmosphereBlendTime = 0.8f;   // seconds to blend fog, light and sky to a new level

    // ---------------- level looks ----------------

    // Kinds of roadside things.
    const int Tree = 0, Bush = 1, Rock = 2, Pine = 3, Building = 4, Lamp = 5, Palm = 6, KindCount = 7;

    private class Theme
    {
        public Color road, ground, curb, curbStrip, fog, ambSky, ambEquator, ambGround, sun;
        public Color[] leaves;            // tree, bush and palm colors
        public Color[] buildings;         // building body colors
        public Color windows, trim;
        public float[] weights;           // chance of each kind (index = kind)
        public float buildingHeightMin, buildingHeightMax, buildingLengthMin, buildingLengthMax;
        public bool banners;              // cardinal and gold banners on the lamps

        public Vector3 sunAngle = new Vector3(45f, -30f, 0f);   // where the sun shines from (degrees)
        public Color skyTint = Color.white;                       // multiplies the sky's own tint (white = unchanged)
        public float warmth, tint, saturationBoost, contrastBoost; // color mood (see RenderSettingsSetup.SetLevelGrading)
        public Color lampGlow = new Color(1f, 0.9f, 0.65f);        // street lamp glow
        public float windowGlow;                                   // how much the dark windows glow (0 = not at all)
        public Color litWindow = new Color(1f, 0.85f, 0.55f);      // windows with the lights on
        public float litWindowChance;                              // chance that a row of windows is lit
        public bool columnsUseTrim;                                // columns: trim color (USC) or the building color (City)
        public Color roof = new Color(0.3f, 0.3f, 0.33f);
        public bool roofBoxes;                                     // City: small boxes on some roofs
        public bool towers;                                        // USC: a tile roof, and small towers on some halls
    }

    Theme MakeTheme(int level)
    {
        Theme t = new Theme();
        if (level == 1)          // City
        {
            t.road = new Color(0.17f, 0.17f, 0.19f);
            t.ground = new Color(0.47f, 0.47f, 0.5f);           // concrete sidewalk
            t.curb = new Color(0.95f, 0.78f, 0.15f);            // yellow
            t.curbStrip = new Color(0.3f, 0.3f, 0.32f);
            t.fog = new Color(0.68f, 0.72f, 0.80f);             // a little smoggy
            t.ambSky = new Color(0.55f, 0.62f, 0.75f);
            t.ambEquator = new Color(0.65f, 0.66f, 0.7f);
            t.ambGround = new Color(0.35f, 0.35f, 0.37f);
            t.sun = new Color(1f, 0.95f, 0.9f);
            t.leaves = new[] { new Color(0.2f, 0.45f, 0.22f), new Color(0.25f, 0.5f, 0.25f) };
            t.buildings = new[]
            {
                new Color(0.55f, 0.6f, 0.68f), new Color(0.78f, 0.74f, 0.66f), new Color(0.35f, 0.38f, 0.45f),
                new Color(0.62f, 0.45f, 0.38f), new Color(0.85f, 0.85f, 0.82f), new Color(0.28f, 0.42f, 0.55f)
            };
            t.windows = new Color(0.25f, 0.45f, 0.65f);
            t.trim = new Color(0.22f, 0.22f, 0.25f);
            t.weights = new[] { 0f, 0f, 0f, 0f, 0.72f, 0.28f, 0f };
            t.buildingHeightMin = 0.9f;  t.buildingHeightMax = 2.0f;
            t.buildingLengthMin = 1.4f;  t.buildingLengthMax = 2.3f;

            t.sunAngle = new Vector3(52f, -22f, 0f);            // high sun, short shadows
            t.skyTint = new Color(0.94f, 0.96f, 1.02f);         // a little grey-blue
            t.warmth = -8f; t.tint = 0f; t.saturationBoost = -6f; t.contrastBoost = 6f;   // cool and crisp
            t.lampGlow = new Color(1f, 0.92f, 0.7f);
            t.windowGlow = 0.18f;
            t.litWindow = new Color(1f, 0.86f, 0.55f);
            t.litWindowChance = 0.22f;
            t.columnsUseTrim = false;
            t.roof = new Color(0.3f, 0.3f, 0.33f);
            t.roofBoxes = true;
        }
        else if (level == 2)     // USC
        {
            t.road = new Color(0.22f, 0.21f, 0.22f);
            t.ground = new Color(0.32f, 0.6f, 0.27f);           // campus lawn
            t.curb = new Color(0.6f, 0.08f, 0.1f);              // cardinal
            t.curbStrip = new Color(1f, 0.78f, 0.2f);           // gold
            t.fog = new Color(0.95f, 0.85f, 0.7f);              // warm golden hour
            t.ambSky = new Color(0.85f, 0.75f, 0.65f);
            t.ambEquator = new Color(0.85f, 0.78f, 0.68f);
            t.ambGround = new Color(0.42f, 0.38f, 0.3f);
            t.sun = new Color(1f, 0.85f, 0.65f);
            t.leaves = new[] { new Color(0.25f, 0.5f, 0.2f), new Color(0.32f, 0.58f, 0.22f), new Color(0.2f, 0.42f, 0.18f) };
            t.buildings = new[]
            {
                new Color(0.62f, 0.26f, 0.2f), new Color(0.7f, 0.32f, 0.24f), new Color(0.56f, 0.22f, 0.18f)   // red brick
            };
            t.windows = new Color(0.16f, 0.14f, 0.16f);
            t.trim = new Color(0.93f, 0.86f, 0.7f);             // cream stone
            t.weights = new[] { 0.05f, 0.05f, 0f, 0f, 0.4f, 0.2f, 0.3f };
            t.buildingHeightMin = 0.55f; t.buildingHeightMax = 0.85f;
            t.buildingLengthMin = 1.5f;  t.buildingLengthMax = 2.4f;
            t.banners = true;

            t.sunAngle = new Vector3(28f, -48f, 0f);            // low golden-hour sun, long shadows
            t.skyTint = new Color(1.08f, 0.98f, 0.86f);         // a warmer sky
            t.warmth = 14f; t.tint = 3f; t.saturationBoost = 4f; t.contrastBoost = 2f;   // warm and golden
            t.lampGlow = new Color(1f, 0.85f, 0.55f);
            t.windowGlow = 0.1f;
            t.litWindow = new Color(1f, 0.8f, 0.5f);
            t.litWindowChance = 0.3f;
            t.columnsUseTrim = true;                            // cream stone columns on red brick
            t.roof = new Color(0.66f, 0.32f, 0.22f);            // terracotta tile
            t.towers = true;
        }
        else                     // Forest
        {
            t.road = roadColor;
            t.ground = new Color(grassColor.r * 0.8f, grassColor.g * 0.85f, grassColor.b * 0.8f);
            t.curb = new Color(0.82f, 0.15f, 0.15f);
            t.curbStrip = new Color(0.93f, 0.93f, 0.93f);
            t.fog = new Color(0.66f, 0.80f, 0.78f);             // misty green-blue
            t.ambSky = new Color(0.58f, 0.75f, 0.85f);
            t.ambEquator = new Color(0.62f, 0.72f, 0.62f);
            t.ambGround = new Color(0.3f, 0.36f, 0.26f);
            t.sun = new Color(1f, 0.96f, 0.88f);
            t.leaves = new[]
            {
                new Color(0.13f, 0.4f, 0.16f), new Color(0.18f, 0.5f, 0.2f),
                new Color(0.1f, 0.35f, 0.22f), new Color(0.32f, 0.58f, 0.2f)
            };
            t.buildings = new[] { Color.gray };
            t.windows = Color.gray;
            t.trim = Color.gray;
            t.weights = new[] { 0.42f, 0.15f, 0.1f, 0.33f, 0f, 0f, 0f };

            t.sunAngle = new Vector3(45f, -30f, 0f);
            t.skyTint = Color.white;                            // the sky stays exactly as it is
            t.warmth = -2f; t.tint = -4f; t.saturationBoost = 6f; t.contrastBoost = 0f;   // fresh, lush greens
        }
        return t;
    }

    // ---------------- roadside objects ----------------

    // One roadside object and its parts. Only the kinds this level uses are built,
    // and only one of them is switched on at a time (Reroll picks which).
    private class SideItem
    {
        public Transform root;
        public Transform[] groups = new Transform[KindCount];
        public Renderer leafLow, leafHigh, bushLow, bushHigh, buildingBody, palmLeaves;
        public Renderer[] windows;        // rows of windows (some get their lights on)
        public Renderer[] tinted;         // columns that use the building's color (City)
        public Renderer towerShaft;       // USC tower body (uses the building's color)
        public Transform tower;           // USC tower (scaled back so it stays square)
        public GameObject roofExtra;      // roof box (City) or tower (USC), on some buildings only
        public Vector3 fullScale = Vector3.one;   // its size after Reroll (it grows up to this)
        public bool grown;                // finished growing out of the ground
        public float side;                // -1 = left of the road, +1 = right
        public int mode = -1;
        public bool isPrefab;
    }

    // Flat pieces (dashes, curbs, stripes) slide backward during play.
    private Transform[] movers;
    private int moverCount;
    private SideItem[] sideItems;
    private Transform[] patches;          // road patches (they get a new look each time they wrap)
    private Renderer[] patchRenderers;
    private Transform[] streaks;          // speed lines
    private float streakAmount;           // 0 = hidden, 1 = full speed lines
    private bool streaksShown = true;
    const int StreakCount = 14;
    const float StreakFar = 34f, StreakNear = -7f;   // speed lines start at StreakFar and end at StreakNear (z)

    private float wrapLength;             // how far a thing jumps forward when it wraps
    private Transform roadRoot;           // all road pieces are kept under this object
    private Theme theme;
    private int builtLevel = -1;

    // Shared materials (made once per level, used by every piece). Every material made
    // for a level goes in a list, so they can all be removed when the level changes.
    private readonly List<Material> madeMaterials = new List<Material>();
    private Material roadMat, groundMat, groundLightMat, whiteMat, curbMat, curbStripMat, trunkMat, rockMat;
    private Material poleMat, lightMat, windowMat, windowLitMat, trimMat, roofMat, palmTrunkMat, cardinalMat, goldMat;
    private Material patchDarkMat, patchLightMat, streakMat;
    private Material[] leafMats, buildingMats;
    private Shader litShader;

    // Level atmosphere: fog, ambient light, sun, sky tint and color mood.
    private bool atmosphereDirty;         // true while there is something to set or blend
    private bool captureNext;             // start a blend from the values in use right now
    private bool firstAtmosphere = true;  // the first level is set at once, later ones blend
    private float blend = 1f;             // 0 -> 1 while blending to the new level
    private Color fogFrom, ambSkyFrom, ambEquatorFrom, ambGroundFrom, sunColorFrom;
    private Color skyTintFrom = Color.white, skyTintNow = Color.white;
    private Quaternion sunFrom = Quaternion.identity;
    private float warmthFrom, tintFrom, saturationFrom, contrastFrom;
    private float warmthNow, tintNow, saturationNow, contrastNow;
    private Light sunLight;
    private Material skyOriginal, skyCopy;    // our own copy of the sky, so the tint never changes the asset
    private string skyTintName;               // "_Tint" or "_SkyTint", whichever the sky shader has
    private Color skyBaseTint = Color.white;
    private bool skyChecked;

    void Awake()
    {
        // Start clean: with Enter Play Mode Options on, the scene is not reloaded,
        // so private fields could keep values from before.
        movers = null;
        moverCount = 0;
        sideItems = null;
        patches = null;
        patchRenderers = null;
        streaks = null;
        streakAmount = 0f;
        streaksShown = true;
        roadRoot = null;
        theme = null;
        builtLevel = -1;
        madeMaterials.Clear();
        atmosphereDirty = false;
        captureNext = false;
        firstAtmosphere = true;
        blend = 1f;
        skyTintFrom = skyTintNow = Color.white;
        sunFrom = Quaternion.identity;
        warmthFrom = tintFrom = saturationFrom = contrastFrom = 0f;
        warmthNow = tintNow = saturationNow = contrastNow = 0f;
        sunLight = null;
        skyOriginal = null;
        skyCopy = null;
        skyTintName = null;
        skyBaseTint = Color.white;
        skyChecked = false;
    }

    void OnEnable()  { GameManager.OnLevelChanged += Rebuild; }
    void OnDisable() { GameManager.OnLevelChanged -= Rebuild; }

    void Start()
    {
        int level = GameManager.Instance != null ? (int)GameManager.Instance.CurrentLevel : 0;
        Build(level);
    }

    void OnDestroy()
    {
        // Put the scene's own sky back, and remove the materials made by code.
        if (skyCopy != null)
        {
            if (RenderSettings.skybox == skyCopy) RenderSettings.skybox = skyOriginal;
            Destroy(skyCopy);
        }
        DestroyMadeMaterials();
    }

    // Called when a new level is picked in the menu: throw the old road away and build the new one.
    void Rebuild(int level)
    {
        if (level == builtLevel) return;
        if (roadRoot != null) Destroy(roadRoot.gameObject);
        DestroyMadeMaterials();
        Build(level);
    }

    void DestroyMadeMaterials()
    {
        for (int i = 0; i < madeMaterials.Count; i++)
        {
            if (madeMaterials[i] != null) Destroy(madeMaterials[i]);
        }
        madeMaterials.Clear();
    }

    void Build(int level)
    {
        builtLevel = level;
        theme = MakeTheme(level);
        roadRoot = new GameObject("Road").transform;
        moverCount = 0;

        // Use a length that is a whole number of dashes AND a whole number of
        // roadside objects, so nothing overlaps after wrapping around.
        wrapLength = Mathf.Ceil(roadLength / (dashSpacing * sideSpacing)) * dashSpacing * sideSpacing;

        BuildMaterials();

        int dashCount = Mathf.RoundToInt(wrapLength / dashSpacing);
        int sideCount = Mathf.RoundToInt(wrapLength / sideSpacing);
        int extra = Mathf.RoundToInt(wrapLength / 4f) * 2 + Mathf.RoundToInt(wrapLength / 16f) * 2 + 8;
        movers = new Transform[dashCount * 2 + extra];   // room for dashes, curbs and stripes
        sideItems = new SideItem[sideCount * 2];

        BuildFlatParts();
        BuildLaneLines(dashCount);
        if (buildCurbs) BuildCurbs();
        if (buildGrassStripes) BuildGrassStripes();
        if (buildRoadPatches) BuildRoadPatches();
        else patches = null;
        BuildRoadside(sideCount);
        BuildSpeedLines();

        atmosphereDirty = true;   // set in LateUpdate, after RenderSettingsSetup has run
        captureNext = true;
    }

    // ---------- Level atmosphere ----------

    // Fog, ambient light, sun color and angle, sky tint and color mood for this level.
    // The first level is set at once. When the level changes, everything blends over
    // atmosphereBlendTime seconds (the menu also dips to dark for a moment).
    void LateUpdate()
    {
        if (!atmosphereDirty || !setLevelFog) return;

        if (captureNext)
        {
            captureNext = false;
            FindSunAndSky();
            fogFrom = RenderSettings.fogColor;
            ambSkyFrom = RenderSettings.ambientSkyColor;
            ambEquatorFrom = RenderSettings.ambientEquatorColor;
            ambGroundFrom = RenderSettings.ambientGroundColor;
            if (sunLight != null)
            {
                sunColorFrom = sunLight.color;
                sunFrom = sunLight.transform.rotation;
            }
            skyTintFrom = skyTintNow;
            warmthFrom = warmthNow;
            tintFrom = tintNow;
            saturationFrom = saturationNow;
            contrastFrom = contrastNow;
            blend = (firstAtmosphere || atmosphereBlendTime <= 0f) ? 1f : 0f;
            firstAtmosphere = false;
        }
        else
        {
            float step = atmosphereBlendTime > 0f ? Mathf.Min(Time.unscaledDeltaTime, 0.1f) / atmosphereBlendTime : 1f;
            blend = Mathf.Min(1f, blend + step);
        }

        float p = blend * blend * (3f - 2f * blend);     // smooth start and end
        RenderSettings.fogColor = Color.Lerp(fogFrom, theme.fog, p);
        RenderSettings.ambientSkyColor = Color.Lerp(ambSkyFrom, theme.ambSky, p);
        RenderSettings.ambientEquatorColor = Color.Lerp(ambEquatorFrom, theme.ambEquator, p);
        RenderSettings.ambientGroundColor = Color.Lerp(ambGroundFrom, theme.ambGround, p);
        if (sunLight != null)
        {
            sunLight.color = Color.Lerp(sunColorFrom, theme.sun, p);
            sunLight.transform.rotation = Quaternion.Slerp(sunFrom, Quaternion.Euler(theme.sunAngle), p);
        }

        skyTintNow = Color.Lerp(skyTintFrom, theme.skyTint, p);
        if (skyCopy != null) skyCopy.SetColor(skyTintName, skyBaseTint * skyTintNow);

        warmthNow = Mathf.Lerp(warmthFrom, theme.warmth, p);
        tintNow = Mathf.Lerp(tintFrom, theme.tint, p);
        saturationNow = Mathf.Lerp(saturationFrom, theme.saturationBoost, p);
        contrastNow = Mathf.Lerp(contrastFrom, theme.contrastBoost, p);
        RenderSettingsSetup.SetLevelGrading(warmthNow, tintNow, saturationNow, contrastNow);

        if (blend >= 1f) atmosphereDirty = false;
    }

    void FindSunAndSky()
    {
        if (sunLight == null)
        {
            sunLight = RenderSettings.sun;
            if (sunLight == null)
            {
                Light found = FindAnyObjectByType<Light>();
                if (found != null && found.type == LightType.Directional) sunLight = found;
            }
        }

        if (skyChecked || !tintSky) return;
        skyChecked = true;
        // Work on our own copy of the sky material, so the tint never changes the asset.
        // Most sky shaders have "_Tint" (gray = no change); the procedural sky has "_SkyTint".
        Material sky = RenderSettings.skybox;
        if (sky == null) return;
        if (sky.HasProperty("_Tint")) skyTintName = "_Tint";
        else if (sky.HasProperty("_SkyTint")) skyTintName = "_SkyTint";
        else return;
        skyOriginal = sky;
        skyCopy = new Material(sky);
        skyBaseTint = skyCopy.GetColor(skyTintName);
        RenderSettings.skybox = skyCopy;
    }

    // ---------- Materials ----------

    void BuildMaterials()
    {
        litShader = Shader.Find("Universal Render Pipeline/Lit");
        if (litShader == null) litShader = Shader.Find("Universal Render Pipeline/Simple Lit");

        roadMat = MakeMaterial(theme.road, 0.25f);
        groundMat = MakeMaterial(theme.ground, 0.1f);
        groundLightMat = MakeMaterial(Scale(theme.ground, 1.1f), 0.1f);
        whiteMat = MakeMaterial(new Color(0.93f, 0.93f, 0.93f), 0.2f);
        curbMat = MakeMaterial(theme.curb, 0.2f);
        curbStripMat = MakeMaterial(theme.curbStrip, 0.2f);
        trunkMat = MakeMaterial(new Color(0.4f, 0.26f, 0.13f), 0.1f);
        palmTrunkMat = MakeMaterial(new Color(0.55f, 0.42f, 0.28f), 0.1f);
        rockMat = MakeMaterial(new Color(0.5f, 0.5f, 0.53f), 0.15f);
        poleMat = MakeMaterial(new Color(0.15f, 0.15f, 0.17f), 0.4f);
        trimMat = MakeMaterial(theme.trim, 0.2f);
        roofMat = MakeMaterial(theme.roof, 0.15f);
        cardinalMat = MakeMaterial(new Color(0.6f, 0.08f, 0.1f), 0.2f);
        goldMat = MakeMaterial(new Color(1f, 0.78f, 0.2f), 0.3f);

        // Glowing parts. Glow brighter than 1 also gets a little bloom.
        lightMat = MakeGlowMaterial(theme.lampGlow, 0.6f, Scale(theme.lampGlow, 1.8f));       // street lamp heads
        windowMat = theme.windowGlow > 0f
            ? MakeGlowMaterial(theme.windows, 0.7f, Scale(theme.windows, theme.windowGlow))   // glass with a soft glow
            : MakeMaterial(theme.windows, 0.7f);
        windowLitMat = MakeGlowMaterial(Scale(theme.litWindow, 0.7f), 0.3f, Scale(theme.litWindow, 0.55f));   // lights on

        // Road detail and speed lines.
        patchDarkMat = MakeMaterial(Scale(theme.road, 0.8f), 0.2f);
        patchLightMat = MakeMaterial(Scale(theme.road, 1.25f), 0.2f);
        streakMat = MakeUnlitMaterial(new Color(0.92f, 0.95f, 1f));

        leafMats = new Material[theme.leaves.Length];
        for (int i = 0; i < leafMats.Length; i++) leafMats[i] = MakeMaterial(theme.leaves[i], 0.1f);
        buildingMats = new Material[theme.buildings.Length];
        for (int i = 0; i < buildingMats.Length; i++) buildingMats[i] = MakeMaterial(theme.buildings[i], 0.2f);
    }

    // A color made brighter or darker (alpha stays 1).
    static Color Scale(Color c, float k) { return new Color(c.r * k, c.g * k, c.b * k, 1f); }

    // Returns null if the shader is missing (then boxes keep their default material).
    Material MakeMaterial(Color color, float smoothness)
    {
        if (litShader == null) return null;
        Material m = new Material(litShader);
        m.color = color;
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", 0f);
        madeMaterials.Add(m);
        return m;
    }

    // Same, plus a glow (URP emission).
    Material MakeGlowMaterial(Color color, float smoothness, Color glow)
    {
        Material m = MakeMaterial(color, smoothness);
        if (m == null) return null;
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", glow);
        return m;
    }

    // Unlit: always the same brightness, but still fades into the fog.
    // Falls back to a lit material if the Unlit shader is missing.
    Material MakeUnlitMaterial(Color color)
    {
        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) return MakeMaterial(color, 0f);
        Material m = new Material(unlit);
        m.color = color;
        m.SetColor("_BaseColor", color);
        madeMaterials.Add(m);
        return m;
    }

    // Flat things do not need to cast shadows (this saves a lot of shadow work).
    static void NoShadows(Transform t)
    {
        Renderer r = t.GetComponent<Renderer>();
        if (r != null) r.shadowCastingMode = ShadowCastingMode.Off;
    }

    // ---------- Building ----------

    void BuildFlatParts()
    {
        float roadWidth = laneWidth * 3f + 1f;
        float middleZ = backZ + wrapLength / 2f;

        NoShadows(MakeBox("Road", roadRoot, new Vector3(0f, -0.05f, middleZ), new Vector3(roadWidth, 0.1f, wrapLength), roadMat, theme.road));
        NoShadows(MakeBox("Ground", roadRoot, new Vector3(0f, -0.1f, middleZ), new Vector3(80f, 0.1f, wrapLength), groundMat, theme.ground));

        // solid white edge lines
        float edgeX = roadWidth / 2f - 0.15f;
        NoShadows(MakeBox("EdgeLeft",  roadRoot, new Vector3(-edgeX, 0.01f, middleZ), new Vector3(0.15f, 0.02f, wrapLength), whiteMat, Color.white));
        NoShadows(MakeBox("EdgeRight", roadRoot, new Vector3(edgeX, 0.01f, middleZ),  new Vector3(0.15f, 0.02f, wrapLength), whiteMat, Color.white));

        if (buildCurbs)
        {
            // curb strip under the colored blocks
            float curbX = roadWidth / 2f + 0.2f;
            NoShadows(MakeBox("CurbLeft",  roadRoot, new Vector3(-curbX, 0.05f, middleZ), new Vector3(0.4f, 0.1f, wrapLength), curbStripMat, theme.curbStrip));
            NoShadows(MakeBox("CurbRight", roadRoot, new Vector3(curbX, 0.05f, middleZ),  new Vector3(0.4f, 0.1f, wrapLength), curbStripMat, theme.curbStrip));
        }
    }

    void BuildLaneLines(int dashCount)
    {
        for (int i = 0; i < dashCount; i++)
        {
            float z = backZ + i * dashSpacing;
            // two dashed lines: between lanes 0-1 and between lanes 1-2
            Transform a = MakeBox("Dash", roadRoot, new Vector3(-laneWidth / 2f, 0.01f, z), new Vector3(0.15f, 0.02f, dashLength), whiteMat, Color.white);
            Transform b = MakeBox("Dash", roadRoot, new Vector3(laneWidth / 2f, 0.01f, z),  new Vector3(0.15f, 0.02f, dashLength), whiteMat, Color.white);
            NoShadows(a);
            NoShadows(b);
            AddMover(a);
            AddMover(b);
        }
    }

    // Colored blocks that slide along the curb strip.
    void BuildCurbs()
    {
        float roadWidth = laneWidth * 3f + 1f;
        float curbX = roadWidth / 2f + 0.2f;
        int count = Mathf.RoundToInt(wrapLength / 4f);
        if (count < 1) count = 1;
        float period = wrapLength / count;
        for (int i = 0; i < count; i++)
        {
            float z = backZ + i * period;
            Transform a = MakeBox("Curb", roadRoot, new Vector3(-curbX, 0.06f, z), new Vector3(0.42f, 0.12f, period / 2f), curbMat, theme.curb);
            Transform b = MakeBox("Curb", roadRoot, new Vector3(curbX, 0.06f, z),  new Vector3(0.42f, 0.12f, period / 2f), curbMat, theme.curb);
            NoShadows(a);
            NoShadows(b);
            AddMover(a);
            AddMover(b);
        }
    }

    // Lighter bands on the ground. They slide, so the ground does not look still.
    void BuildGrassStripes()
    {
        float roadWidth = laneWidth * 3f + 1f;
        float startX = roadWidth / 2f + 0.5f;
        float width = 36f;
        int count = Mathf.RoundToInt(wrapLength / 16f);
        if (count < 1) count = 1;
        float period = wrapLength / count;
        for (int i = 0; i < count; i++)
        {
            float z = backZ + i * period;
            Transform a = MakeBox("GroundBand", roadRoot, new Vector3(-(startX + width / 2f), -0.04f, z), new Vector3(width, 0.02f, period / 2f), groundLightMat, theme.ground);
            Transform b = MakeBox("GroundBand", roadRoot, new Vector3(startX + width / 2f, -0.04f, z),  new Vector3(width, 0.02f, period / 2f), groundLightMat, theme.ground);
            NoShadows(a);
            NoShadows(b);
            AddMover(a);
            AddMover(b);
        }
    }

    void AddMover(Transform t)
    {
        movers[moverCount] = t;
        moverCount++;
    }

    // Darker and lighter patches of asphalt in random lanes. Each time one
    // wraps back to the far end, it gets a new lane, size and shade.
    // They sit just above the road and just below the lane lines.
    void BuildRoadPatches()
    {
        int count = Mathf.Max(1, Mathf.RoundToInt(wrapLength / 11f));
        patches = new Transform[count];
        patchRenderers = new Renderer[count];
        float period = wrapLength / count;
        for (int i = 0; i < count; i++)
        {
            float z = backZ + i * period + Random.Range(0f, period * 0.5f);
            Transform t = MakeBox("Patch", roadRoot, new Vector3(0f, 0.006f, z), Vector3.one, patchDarkMat, theme.road);
            NoShadows(t);
            patches[i] = t;
            patchRenderers[i] = t.GetComponent<Renderer>();
            RerollPatch(i);
        }
    }

    void RerollPatch(int i)
    {
        Transform t = patches[i];
        int lane = Random.Range(0, 3);
        Vector3 p = t.position;
        p.x = (lane - 1) * laneWidth + Random.Range(-0.25f, 0.25f);
        t.position = p;
        t.localScale = new Vector3(Random.Range(0.7f, 1.4f), 0.008f, Random.Range(1.5f, 5f));
        if (patchDarkMat != null && patchLightMat != null)
        {
            patchRenderers[i].sharedMaterial = Random.Range(0, 3) == 0 ? patchLightMat : patchDarkMat;
        }
    }

    void BuildRoadside(int count)
    {
        for (int i = 0; i < count; i++)
        {
            float z = backZ + i * sideSpacing;
            sideItems[i * 2] = MakeSideItem(-1f, z);
            sideItems[i * 2 + 1] = MakeSideItem(1f, z + sideSpacing / 2f);
        }
    }

    SideItem MakeSideItem(float side, float z)
    {
        SideItem item = new SideItem();
        item.side = side;

        if (sidePrefabs != null && sidePrefabs.Length > 0)
        {
            GameObject thing = Instantiate(sidePrefabs[Random.Range(0, sidePrefabs.Length)], roadRoot);
            thing.transform.localScale = thing.transform.localScale * sidePrefabScale;
            item.root = thing.transform;
            item.fullScale = thing.transform.localScale;
            item.isPrefab = true;
        }
        else
        {
            BuildSimpleProp(item);
        }

        Reroll(item);
        Vector3 p = item.root.position;
        p.z = z;
        item.root.position = p;
        return item;
    }

    // A blocky prop made of cubes, holding every kind this level uses.
    void BuildSimpleProp(SideItem item)
    {
        GameObject rootObj = new GameObject("RoadsideProp");
        rootObj.transform.SetParent(roadRoot);
        Transform root = rootObj.transform;
        item.root = root;
        Color green = Color.green;

        if (theme.weights[Tree] > 0f)
        {
            // Tree: trunk plus two canopy blocks (the top one is turned 45 degrees).
            Transform g = item.groups[Tree] = NewGroup("Tree", root);
            MakeBox("Trunk", g, new Vector3(0f, 0.7f, 0f), new Vector3(0.4f, 1.4f, 0.4f), trunkMat, new Color(0.4f, 0.26f, 0.13f));
            Transform low = MakeBox("LeavesLow", g, new Vector3(0f, 2.0f, 0f), new Vector3(2.0f, 1.4f, 2.0f), leafMats[0], green);
            Transform high = MakeBox("LeavesHigh", g, new Vector3(0f, 3.0f, 0f), new Vector3(1.3f, 1.1f, 1.3f), leafMats[0], green);
            high.localRotation = Quaternion.Euler(0f, 45f, 0f);
            item.leafLow = low.GetComponent<Renderer>();
            item.leafHigh = high.GetComponent<Renderer>();
        }
        if (theme.weights[Bush] > 0f)
        {
            Transform g = item.groups[Bush] = NewGroup("Bush", root);
            Transform b1 = MakeBox("BushA", g, new Vector3(0f, 0.35f, 0f), new Vector3(1.3f, 0.7f, 1.2f), leafMats[0], green);
            Transform b2 = MakeBox("BushB", g, new Vector3(0.4f, 0.8f, 0.1f), new Vector3(0.8f, 0.5f, 0.8f), leafMats[0], green);
            item.bushLow = b1.GetComponent<Renderer>();
            item.bushHigh = b2.GetComponent<Renderer>();
        }
        if (theme.weights[Rock] > 0f)
        {
            Transform g = item.groups[Rock] = NewGroup("Rock", root);
            MakeBox("RockA", g, new Vector3(0f, 0.3f, 0f), new Vector3(1.1f, 0.6f, 0.9f), rockMat, Color.gray);
            MakeBox("RockB", g, new Vector3(0.2f, 0.7f, 0f), new Vector3(0.6f, 0.4f, 0.5f), rockMat, Color.gray);
        }
        if (theme.weights[Pine] > 0f)
        {
            // Pine: thin trunk and three stacked blocks getting smaller, turned back and forth.
            Transform g = item.groups[Pine] = NewGroup("Pine", root);
            MakeBox("Trunk", g, new Vector3(0f, 0.6f, 0f), new Vector3(0.35f, 1.2f, 0.35f), trunkMat, new Color(0.4f, 0.26f, 0.13f));
            Material dark = leafMats[Mathf.Min(2, leafMats.Length - 1)];
            MakeBox("Tier1", g, new Vector3(0f, 1.6f, 0f), new Vector3(1.9f, 1.0f, 1.9f), dark, green);
            MakeBox("Tier2", g, new Vector3(0f, 2.5f, 0f), new Vector3(1.35f, 0.9f, 1.35f), dark, green).localRotation = Quaternion.Euler(0f, 45f, 0f);
            MakeBox("Tier3", g, new Vector3(0f, 3.3f, 0f), new Vector3(0.8f, 0.8f, 0.8f), dark, green);
        }
        if (theme.weights[Building] > 0f) BuildBuilding(item, root);
        if (theme.weights[Lamp] > 0f)
        {
            // Street lamp. The arm points over the road, and the light glows.
            Transform g = item.groups[Lamp] = NewGroup("Lamp", root);
            float toRoad = -item.side;
            MakeBox("Pole", g, new Vector3(0f, 1.8f, 0f), new Vector3(0.15f, 3.6f, 0.15f), poleMat, Color.black);
            MakeBox("Arm", g, new Vector3(toRoad * 0.45f, 3.55f, 0f), new Vector3(0.9f, 0.1f, 0.12f), poleMat, Color.black);
            MakeBox("Light", g, new Vector3(toRoad * 0.85f, 3.45f, 0f), new Vector3(0.4f, 0.14f, 0.3f), lightMat, Color.yellow);
            if (theme.banners)
            {
                MakeBox("BannerA", g, new Vector3(toRoad * 0.3f, 2.6f, 0f), new Vector3(0.5f, 0.9f, 0.04f), cardinalMat, Color.red);
                MakeBox("BannerB", g, new Vector3(-toRoad * 0.3f, 2.6f, 0f), new Vector3(0.5f, 0.9f, 0.04f), goldMat, Color.yellow);
            }
        }
        if (theme.weights[Palm] > 0f)
        {
            // Palm: a tall, slightly leaning trunk and a crown of flat leaves.
            Transform g = item.groups[Palm] = NewGroup("Palm", root);
            for (int s = 0; s < 4; s++)
            {
                MakeBox("Trunk", g, new Vector3(s * 0.06f, 0.65f + s * 1.25f, 0f), new Vector3(0.32f - s * 0.03f, 1.3f, 0.32f - s * 0.03f), palmTrunkMat, new Color(0.55f, 0.42f, 0.28f));
            }
            Transform crown = NewGroup("Crown", g);
            crown.localPosition = new Vector3(0.2f, 5.2f, 0f);
            for (int l = 0; l < 4; l++)
            {
                Transform leaf = MakeBox("Leaf", crown, Vector3.zero, new Vector3(2.6f, 0.12f, 0.45f), leafMats[0], green);
                leaf.localRotation = Quaternion.Euler(0f, l * 45f, 0f);
                if (l == 0) item.palmLeaves = leaf.GetComponent<Renderer>();
            }
            MakeBox("Top", crown, new Vector3(0f, 0.1f, 0f), new Vector3(0.45f, 0.35f, 0.45f), leafMats[0], green);
        }
    }

    // Building: a body, rows of windows wrapped around it, thin columns that split
    // the rows into single windows, trim at the bottom and top, and a roof.
    // City buildings get a box on some roofs; USC halls get a tile roof and a small
    // tower on some of them. Made 4 x 8 x 4; Reroll stretches it taller or longer.
    void BuildBuilding(SideItem item, Transform root)
    {
        Transform g = item.groups[Building] = NewGroup("Building", root);
        Transform body = MakeBox("Body", g, new Vector3(0f, 4f, 0f), new Vector3(4f, 8f, 4f), buildingMats[0], Color.gray);
        item.buildingBody = body.GetComponent<Renderer>();

        item.windows = new Renderer[4];
        for (int row = 0; row < 4; row++)
        {
            Transform win = MakeBox("Windows", g, new Vector3(0f, 2f + row * 1.6f, 0f), new Vector3(4.06f, 0.65f, 4.06f), windowMat, theme.windows);
            item.windows[row] = win.GetComponent<Renderer>();
        }

        // Columns. Each one is a thin wall through the building that pokes out a
        // little on two opposite sides, so one box makes two columns.
        Material columnMat = theme.columnsUseTrim ? trimMat : buildingMats[0];
        Color columnColor = theme.columnsUseTrim ? theme.trim : Color.gray;
        item.tinted = new Renderer[theme.columnsUseTrim ? 0 : 8];
        int n = 0;
        for (int c = 0; c < 4; c++)
        {
            float k = -1.9f + c * (3.8f / 3f);         // -1.9, -0.63, 0.63, 1.9
            Transform a = MakeBox("Column", g, new Vector3(0f, 4.3f, k), new Vector3(4.1f, 7.2f, 0.16f), columnMat, columnColor);   // shows on the long sides
            Transform b = MakeBox("Column", g, new Vector3(k, 4.3f, 0f), new Vector3(0.16f, 7.2f, 4.1f), columnMat, columnColor);   // shows on the front and back
            if (!theme.columnsUseTrim)
            {
                item.tinted[n++] = a.GetComponent<Renderer>();
                item.tinted[n++] = b.GetComponent<Renderer>();
            }
        }

        MakeBox("BaseTrim", g, new Vector3(0f, 0.35f, 0f), new Vector3(4.12f, 0.7f, 4.12f), trimMat, theme.trim);
        MakeBox("RoofTrim", g, new Vector3(0f, 8.1f, 0f), new Vector3(4.25f, 0.3f, 4.25f), trimMat, theme.trim);
        MakeBox("Roof", g, new Vector3(0f, 8.4f, 0f), new Vector3(3.8f, 0.3f, 3.8f), roofMat, theme.roof);

        if (theme.roofBoxes)
        {
            // City: a small box on the roof (air conditioning or stairs).
            item.roofExtra = MakeBox("RoofBox", g, new Vector3(0.7f, 8.95f, -0.6f), new Vector3(1.3f, 0.8f, 1.1f), trimMat, theme.trim).gameObject;
        }
        if (theme.towers)
        {
            // USC: a second, smaller roof step (looks like a tile roof) ...
            MakeBox("RoofTop", g, new Vector3(0f, 8.7f, 0f), new Vector3(2.7f, 0.3f, 2.7f), roofMat, theme.roof);
            // ... and a small brick tower with a stone band and a tiled cap.
            Transform tower = NewGroup("Tower", g);
            tower.localPosition = new Vector3(0f, 8.55f, 0f);
            Transform shaft = MakeBox("Shaft", tower, new Vector3(0f, 1.2f, 0f), new Vector3(1.3f, 2.4f, 1.3f), buildingMats[0], Color.gray);
            MakeBox("Band", tower, new Vector3(0f, 2.5f, 0f), new Vector3(1.45f, 0.22f, 1.45f), trimMat, theme.trim);
            MakeBox("Cap", tower, new Vector3(0f, 2.95f, 0f), new Vector3(1.0f, 0.7f, 1.0f), roofMat, theme.roof).localRotation = Quaternion.Euler(0f, 45f, 0f);
            item.tower = tower;
            item.towerShaft = shaft.GetComponent<Renderer>();
            item.roofExtra = tower.gameObject;
        }
    }

    Transform NewGroup(string groupName, Transform parent)
    {
        GameObject g = new GameObject(groupName);
        g.transform.SetParent(parent, false);
        return g.transform;
    }

    int PickKind()
    {
        float total = 0f;
        int last = Tree;                       // the last kind this level really uses
        for (int k = 0; k < KindCount; k++)
        {
            total += theme.weights[k];
            if (theme.weights[k] > 0f) last = k;
        }
        float r = Random.Range(0f, total);     // can be exactly 'total' (the float version includes the end)
        for (int k = 0; k < KindCount; k++)
        {
            if (r < theme.weights[k]) return k;
            r -= theme.weights[k];
        }
        return last;                           // never a kind this level has no parts for
    }

    // Gives a roadside object a new random look and side position.
    // Called once at the start and again each time it jumps to the front.
    // It then grows up out of the ground (see UpdateRise).
    void Reroll(SideItem item)
    {
        item.grown = false;
        if (item.isPrefab)
        {
            Vector3 pp = item.root.position;
            pp.x = item.side * (sideDistance + Random.Range(0f, 3f));
            item.root.position = pp;
            item.root.localScale = item.fullScale;
            return;
        }

        int mode = PickKind();
        if (mode != item.mode)
        {
            item.mode = mode;
            for (int k = 0; k < KindCount; k++)
            {
                if (item.groups[k] != null) item.groups[k].gameObject.SetActive(k == mode);
            }
        }

        float roadEdge = laneWidth * 1.5f + 0.5f;
        float x;
        if (mode == Building)
        {
            // Square to the road, taller or longer each time.
            float h = Random.Range(theme.buildingHeightMin, theme.buildingHeightMax);
            float len = Random.Range(theme.buildingLengthMin, theme.buildingLengthMax);
            float wid = Random.Range(0.9f, 1.2f);
            item.fullScale = new Vector3(wid, h, len);
            item.root.rotation = Quaternion.identity;
            x = item.side * (roadEdge + 1.5f + 2f * wid + Random.Range(0f, 1.5f));
            RerollBuilding(item, wid, len);
        }
        else if (mode == Lamp)
        {
            item.fullScale = Vector3.one;
            item.root.rotation = Quaternion.identity;     // keep the arm over the road
            x = item.side * (roadEdge + 0.9f);
        }
        else
        {
            // Plants and rocks: new size and turn, so the pattern does not repeat.
            float w = Random.Range(0.8f, 1.25f);
            float h = Random.Range(0.8f, 1.3f);
            item.fullScale = new Vector3(w, h, w);
            item.root.rotation = Quaternion.Euler(0f, Random.Range(0f, 90f), 0f);
            x = item.side * (sideDistance + Random.Range(0f, 3f));
        }
        item.root.localScale = item.fullScale;

        Vector3 p = item.root.position;
        p.x = x;
        item.root.position = p;

        if (leafMats[0] == null) return;
        Material leafA = leafMats[Random.Range(0, leafMats.Length)];
        Material leafB = leafMats[Random.Range(0, leafMats.Length)];
        if (mode == Tree) { item.leafLow.sharedMaterial = leafA; item.leafHigh.sharedMaterial = leafB; }
        else if (mode == Bush) { item.bushLow.sharedMaterial = leafA; item.bushHigh.sharedMaterial = leafB; }
    }

    // New color, lit windows and roof extras for a building.
    void RerollBuilding(SideItem item, float wid, float len)
    {
        if (buildingMats[0] != null)
        {
            Material body = buildingMats[Random.Range(0, buildingMats.Length)];
            item.buildingBody.sharedMaterial = body;
            if (item.tinted != null)
            {
                for (int i = 0; i < item.tinted.Length; i++) item.tinted[i].sharedMaterial = body;
            }
            if (item.towerShaft != null) item.towerShaft.sharedMaterial = body;
        }
        // Some rows of windows have the lights on.
        if (windowMat != null && windowLitMat != null && item.windows != null)
        {
            for (int i = 0; i < item.windows.Length; i++)
            {
                item.windows[i].sharedMaterial = Random.Range(0f, 1f) < theme.litWindowChance ? windowLitMat : windowMat;
            }
        }
        // A roof box or a tower on some buildings only.
        if (item.roofExtra != null) item.roofExtra.SetActive(Random.Range(0f, 1f) < 0.45f);
        // The building is stretched, so scale the tower back to keep it square.
        if (item.tower != null) item.tower.localScale = new Vector3(1f / wid, 1f, 1f / len);
    }

    // New roadside things grow up out of the ground while they are still deep in
    // the fog at the far end, so they never pop in.
    void UpdateRise(SideItem item, float z)
    {
        float t = riseDistance > 0f ? Mathf.Clamp01((backZ + wrapLength - z) / riseDistance) : 1f;
        if (t >= 1f)
        {
            item.root.localScale = item.fullScale;
            item.grown = true;
            return;
        }
        float e = t * t * (3f - 2f * t);
        Vector3 s = item.fullScale;
        s.y *= Mathf.Max(0.02f, e);
        item.root.localScale = s;
    }

    // Makes a colored box with no collider (it is only for looks).
    // If the shared material could not be made, it falls back to a plain colored material.
    Transform MakeBox(string boxName, Transform parent, Vector3 position, Vector3 size, Material mat, Color color)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = boxName;
        box.transform.SetParent(parent, false);
        box.transform.localPosition = position;
        box.transform.localScale = size;
        Renderer r = box.GetComponent<Renderer>();
        if (mat != null) r.sharedMaterial = mat;
        else r.material.color = color;
        Destroy(box.GetComponent<Collider>());
        return box.transform;
    }

    // ---------- Speed lines ----------

    void BuildSpeedLines()
    {
        streaks = new Transform[StreakCount];
        for (int i = 0; i < StreakCount; i++)
        {
            Transform t = MakeBox("SpeedLine", roadRoot, Vector3.zero, new Vector3(0.04f, 0.04f, 3f), streakMat, Color.white);
            NoShadows(t);
            PlaceStreak(t, Random.Range(StreakNear, StreakFar));
            streaks[i] = t;
        }
        streakAmount = 0f;
        streaksShown = true;
        ShowStreaks(false);
    }

    // Beside the road, between the curb and the roadside things, at different heights.
    void PlaceStreak(Transform t, float z)
    {
        float side = Random.Range(0, 2) == 0 ? -1f : 1f;
        t.position = new Vector3(side * Random.Range(4.2f, 8.5f), Random.Range(0.6f, 4.6f), z);
    }

    void ShowStreaks(bool show)
    {
        if (streaksShown == show) return;
        streaksShown = show;
        for (int i = 0; i < streaks.Length; i++) streaks[i].gameObject.SetActive(show);
    }

    // Thin white streaks rushing past at the sides. They fade in from about a
    // third of the top speed, and only show while playing with Effects on.
    void UpdateSpeedLines(GameManager gm, float dt)
    {
        float want = 0f;
        if (speedLines && gm != null && gm.IsPlaying && GameManager.EffectsOn)
        {
            float f = Mathf.Clamp01((gm.SpeedFraction - 0.3f) / 0.7f);
            want = f * f * (3f - 2f * f);
        }
        streakAmount = Mathf.MoveTowards(streakAmount, want, dt * 1.5f);
        if (streakAmount <= 0.001f)
        {
            ShowStreaks(false);
            return;
        }
        ShowStreaks(true);

        float speed = gm != null ? gm.ScrollSpeed : 0f;
        float move = speed * 1.7f * dt;            // a bit faster than the road, like wind
        float thick = 0.045f * streakAmount;
        float length = 1.5f + 3.5f * streakAmount;
        for (int i = 0; i < streaks.Length; i++)
        {
            Transform t = streaks[i];
            Vector3 p = t.position;
            p.z -= move;
            if (p.z < StreakNear)
            {
                PlaceStreak(t, StreakFar);           // start again far ahead, at a new spot
                p = t.position;
            }
            else
            {
                t.position = p;
            }
            // Thin at the far end, so they never pop in.
            float fade = Mathf.Clamp01((StreakFar - p.z) / 8f);
            float s = Mathf.Max(0.001f, thick * fade);
            t.localScale = new Vector3(s, s, length);
        }
    }

    // ---------- Moving ----------

    void Update()
    {
        if (sideItems == null) return;
        GameManager gm = GameManager.Instance;
        float dt = Time.deltaTime;
        // While playing this is exactly the game speed (so the road matches the
        // obstacles). Behind the menu the road rolls slowly. Paused or crashed: 0.
        float speed = gm != null ? gm.ScrollSpeed : 0f;
        float move = speed * dt;

        if (move > 0f)
        {
            for (int i = 0; i < moverCount; i++)
            {
                Transform t = movers[i];
                Vector3 p = t.position;
                p.z -= move;
                if (p.z < backZ)
                {
                    p.z += wrapLength;        // jump back to the far end of the road
                }
                t.position = p;
            }

            if (patches != null)
            {
                for (int i = 0; i < patches.Length; i++)
                {
                    Transform t = patches[i];
                    Vector3 p = t.position;
                    p.z -= move;
                    bool wrapped = p.z < backZ;
                    if (wrapped) p.z += wrapLength;
                    t.position = p;
                    if (wrapped) RerollPatch(i);   // new lane, size and shade, far away in the fog
                }
            }
        }

        // Roadside things (always updated, so new ones can finish growing).
        for (int i = 0; i < sideItems.Length; i++)
        {
            SideItem item = sideItems[i];
            Vector3 p = item.root.position;
            p.z -= move;
            bool wrapped = p.z < backZ;
            if (wrapped)
            {
                p.z += wrapLength;
            }
            item.root.position = p;
            if (wrapped) Reroll(item);    // new look while it is far away and hidden by fog
            if (!item.grown) UpdateRise(item, p.z);
        }

        if (streaks != null) UpdateSpeedLines(gm, dt);
    }
}
