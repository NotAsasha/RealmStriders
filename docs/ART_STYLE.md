# Visual and Audio Style Guide

This guide defines the shared visual, camera, UI, lighting and audio aesthetic
of **Realm Striders** across all pocket dimensions and base spaces. Realm-specific
palettes and authoring rules live in their dedicated guides (such as
[Casino art](CASINO_ART.md) and [Studio](STUDIO.md)).

## Core aesthetic identity

Realm Striders blends **1990s archival found-footage horror** with **tactile
PS1/PS2-era stylization**:

- **Analog field-camera lens:** Players experience every realm through a worn
  consumer VHS/Hi8 camcorder — subtle NTSC color smear, horizontal luma ringing,
  Vidicon highlight halation, faint bottom-edge head-switching noise, gentle CRT
  vignette, shadow-biased CCD noise and stepped analog timing (`12 fps`).
- **Tactile painterly surface softening:** A light screen-space brush/tone pass
  (`PainterlyFullscreen.shader`) sits beneath the camera pass so geometric edges
  and low-poly silhouettes read as cohesive, eerie hand-crafted environments
  rather than raw sharp CG.
- **High-contrast readable darkness:** Every realm balances **bright, saturated
  pools of artificial light** (chandeliers, TV stage spotlights, neon, portal
  glow) against **genuinely dark corners and corridors** where monsters hide.
  Post-processing must preserve night readability (e.g., `Field`) rather than
  crushing dark scenes uniformly to black.
- **Threat-driven signal decay:** When monsters close in, or when a player dies,
  both image and sound degrade together — tracking tears, chromatic split,
  heartbeat sub-bass, muffled tunnel hearing, and temporal MPEG datamoshing.

## Global rendering pipeline

Main quality renderers live in `Assets/Settings/` (`URP-HighFidelity-Renderer`,
`URP-Balanced-Renderer`, `URP-Performant-Renderer`). All three use `ForwardPlus`
and share the same core feature set, scaling cost per tier:

| Pass / Renderer Feature | Render Event | Purpose | Tier scaling |
| --- | --- | --- | --- |
| `SSAO` | Built-in | Contact grounding in dark interiors | On in High Fidelity & Balanced; off in Performant |
| `VolumetricFogRenderFeature` (`SciFiFogRenderFeature`) | `BeforeRenderingPostProcessing` | Custom ray-marched atmospheric fog (`VolumetricFox.shader`, driven by `SciFiFogVolume`) | On in High Fidelity; **intentionally kept alongside `VolumetricFogRendererFeature` for visuals** |
| `VolumetricFogRendererFeature` (`com.cqf.urpvolumetricfog`) | Built-in | Volumetric light-scattering fog in supported realms | On in High Fidelity & Balanced; off in Performant; **intentionally kept alongside `SciFiFogRenderFeature` for visuals** |
| `ItemOutlineFeature` | `550` (`AfterRenderingPostProcessing` pre-composite) | Proximity white-cyan outline on lying `Item` pickups (Rendering Layer 8) | Active on all tiers; skips frames with no nearby items |
| `Painterly Fullscreen` | Post-processing | Subtle directional brush and tone simplification (`PainterlyFullscreen.shader`) | Active on all tiers |
| `PortalDistortionFeature` | Post-processing | Spatial portal distortion | Active on all tiers |
| `GrungeHorrorCameraFeature` | `600` (`AfterRenderingPostProcessing`) | Unified enemy censor mask + NTSC/VHS camera + proximity dread + death datamosh | High Fidelity: full + censor edge bleed (`maskResolutionScale = 0.5`); Balanced: full, no edge bleed; Performant: `liteMode = true` (0 ms bypass when calm and alive) |

Offscreen render-texture cameras (`PortalCamera`, `URP-Radar-Renderer` at
renderer index `1`) automatically skip `GrungeHorrorCameraFeature`,
`ItemOutlineFeature` and `SciFiFogRenderFeature`.

## Retro camera composite (`GrungeHorrorCamera`)

Implemented in [GrungeHorrorCameraFeature.cs](../Assets/Shaders/GrungeHorrorCameraFeature.cs)
and [GrungeHorrorCamera.shader](../Assets/Shaders/GrungeHorrorCamera.shader),
tuned on [GrungeHorrorCamera.mat](../Assets/Materials/GrungeHorrorCamera.mat):

### Analog signal layers (baseline)
- **NTSC YIQ chroma bleed & VCR luma ringing:** A shared 4-tap horizontal analog
  kernel smears YIQ chrominance rightward (`_ChromaBleedStrength = 0.58`,
  `_ChromaBleedPx = 2.6`) while adding subtle horizontal edge overshoot
  (`_LumaRinging = 0.14`) and faint line-phase crawl (`_LinePhaseCrawl = 0.012`).
- **Vidicon tube highlight halation:** Bright HDR lamps, neon and emissives
  bleed a warm optical halo (`_HalationStrength = 0.30`, `_HalationThreshold = 0.78`,
  `_HalationTint = (1.0, 0.48, 0.28)`).
- **VHS tape artifacts:** Faint head-switching jitter confined strictly to the
  bottom scanlines (`_HeadSwitchHeight = 0.009`, `_HeadSwitchStrength = 0.016`)
  and sporadic magnetic dropouts (`_DropoutStrength = 0.35`).
- **Edge-focused pixelation & PS1/PS2 Bayer 4×4 dithering:** Keeps the center of
  the screen sharp for tactical clarity (`_EdgeFocus = 0.72`, `_PixelBlend = 0.28`,
  `_BaseVirtualHeight = 720`, `_BaseColorLevels = 32`, `_DitherStrength = 0.38`)
  while softening peripheral lens curvature (`_Curvature = 0.018`).

### Brightness-preservation invariants
When tuning `GrungeHorrorCamera.mat`, preserve these rules so dark outdoor maps
(`Field`) and dark corridors remain playable without losing retro character:

- **Luminance-normalized split tint:** `_ShadowTint` / `_HighlightTint` are
  divided by their Rec.709 luminance in the shader so color chemistry never shifts
  overall brightness.
- **Shadow-protected contrast & zero black crush:** Keep `_ShadowCrush = 0` and
  `_Exposure ≈ 1.04`; contrast scales in via `smoothstep(0.02, 0.24, luma)` so
  deep shadows stay legible.
- **Luminance-neutral scanlines:** Scanlines modulate symmetrically
  (`1 ± scanStrength * 0.5`), keeping net frame brightness unchanged
  (`_ScanlineStrength = 0.14`, `_CenterScanlineRatio = 0.08`, `_BaseVignette = 0.12`).

### Streamer-friendly `Film Noise` toggle
Continuous high-frequency analog noise degrades H.264/AV1 video encoding bitrates
on streams and recordings. To support content creators without diluting the base
look:

- Shadow-biased CCD luma/chroma grain (`_GrainStrength = 0.024`,
  `_ChromaGrainStrength = 0.018`), tape dropouts and static crackle are gated by
  `_UserGrainEnabled` (`GrungeHorrorCameraFeature.FilmGrainEnabled`).
- Controlled via the **Film Noise** toggle in [Settings.prefab](../Assets/Player/UI/Settings.prefab)
  (`Graphics/DropDowns/FilmGrain`, persisted in `SettingsSave.filmGrain` in
  [SettingsFile.cs](../Assets/FileSystem/Scripts/SettingsFile.cs), defaulting to
  `true`).

### Enemy proximity dread & censorship
- **Proximity dread (`EnemyProximityRegistry`):** Evaluates nearest awake
  monster distance, view alignment and chase state (`dreadStartDistance = 18 m`,
  `dreadMaxDistance = 3.2 m`). Drives radial chromatic split (`_DreadChromaPx = 6.5`),
  horizontal VHS tracking tears (`_DreadTearStrength = 0.58`), voltage flicker,
  desaturation, crimson edge vignette and stepped 12 fps dread pulses. Works in
  tandem with [PlayerProximityCameraFX.cs](../Assets/Player/Movement/PlayerProximityCameraFX.cs)
  (micro-jitter, tunnel-vision FOV squeeze, URP danger volume).
- **Enemy censor mosaic (`EnemyCensorTarget` / `EnemyCensorMask.shader`):**
  Renders a half-resolution depth-occluded censor mask (`BeforeRenderingPostProcessing`,
  so depth testing matches pre-upscale depth 1:1 under DLSS/FSR/STP) and composites
  stepped mosaic blocks, chroma split and redacted blocks inline inside the same
  fullscreen pass. Completely skipped at `0 ms` when no awake target is inside
  the camera frustum.

### Temporal death datamoshing
- Triggered on local player death from [CameraMovement.cs](../Assets/Player/Movement/CameraMovement.cs#L240)
  via `GrungeHorrorCameraFeature.TriggerDeathDatamosh(3.15f)` and cleared on
  revive/despawn via `ResetDeathDatamosh()`.
- Lazily allocates a feedback `RTHandle` (`DeathDatamoshHistory`) **only while
  active** (`0 ms` and `0 VRAM` during normal gameplay).
- Drops the I-frame and smears coherent P-frame macroblock clusters downward
  with horizontal MPEG slice tears, localized YUV chroma faults and crimson-noir
  edge decay (`_DatamoshBlockPx = 22`, `_DatamoshDrift = 1.35`,
  `_DatamoshChromaCorrupt = 0.58`).

## Diegetic camcorder HUD and typography

Implemented in [RetroCamcorderHUD.cs](../Assets/Player/UI/RetroCamcorderHUD.cs)
inside `InGameGUI` on [Player.prefab](../Assets/Player/Player.prefab) (owner-only,
zero per-frame heap allocations):

- **Elements:** Subtle viewfinder corner brackets, pulsing `REC` indicator dot,
  archival 24 fps tape timecode (`00:MM:SS:FF` via `TMP_Text.SetText`), tape
  metadata (`SP   CH-03   OCT 1994`) and contextual status alerts
  (`LIVE // ON AIR`, `TRACKING ERR`, `NO SIGNAL // TAPE FAULT`).
- **Typography:** Uses **`VT323`** ([VT323-Regular SDF.asset](../Assets/Resources/RetroFonts/VT323-Regular%20SDF.asset),
  SIL OFL license in [VT323-OFL.txt](../Assets/Resources/RetroFonts/VT323-OFL.txt))
  with dark CRT underlay for authentic 1990s camcorder OSD legibility over bright
  highlights.
- **Dread reactivity:** At high threat or during `ON AIR` / death, brackets
  tremor at a stepped `12 fps` clock, timecode briefly corrupts digits, and the
  metadata label switches to `LP   ERR-##   --/--/--`.

## Lighting, atmospherics and scene authoring rules

Follow these conventions when building or polishing any realm:

1. **Contrast pools over flat fill:** Keep global ambient and fog restrained so
   unlit corners feel genuinely dark and tense; let practical fixtures
   (spotlights, wall sconces, TV screens, emergency signs, player flashlights)
   carve focal pools.
2. **Match emission to fixtures:** Every light source should have a visible
   housing and matching emissive bulb/lens. Use HDR emission intensities that
   trigger subtle Vidicon halation without blowing out nearby geometry.
3. **Volumetric light cones & floating dust:** Pair hero lamps with soft
   additive Fresnel cones (`VolumetricLightBeam.shader`) and subtle slow-drifting
   dust motes (`VolumetricDustMotes.shader`), referencing `BilliardLamp` in
   `Lobby` and `PF_Studio_StageSpotlight` / `PF_Studio_CorridorLamp` in `Studio`.
4. **Navigation isolation for visual FX (mandatory):** `NavMeshSurface` builds
   with `useGeometry = RenderMeshes` will treat volumetric cone meshes, glow
   halos, dust quads and floor decals as solid walls unless excluded. Place all
   purely visual FX meshes on the **`Ignore Raycast`** layer and attach
   **`NavMeshModifier` with `ignoreFromBuild = true`**.
5. **Zero-allocation runtime shader updates:** Drive animated lights, TV
   screens, tally bulbs and flickers through cached `MaterialPropertyBlock`
   instances instead of mutating `.material` at runtime.

## Retro horror audio style

Audio follows the same archival 1990s camcorder + tactile spatial realism rules
(see [Steam Audio](STEAM_AUDIO.md) for full acoustic setup):

### Master camcorder & horror DSP (`RetroHorrorAudioFX`)
Component [RetroHorrorAudioFX.cs](../Assets/Player/Audio/RetroHorrorAudioFX.cs)
sits on the local player's `AudioListener` (`Player/CameraManager/CameraBob/Camera`
in [Player.prefab](../Assets/Player/Player.prefab)) and processes audio in real
time via zero-GC `OnAudioFilterRead`:

- **Death Audio Datamoshing:** Synced 1:1 to `GrungeHorrorCameraFeature.CurrentDeathDatamosh`.
  Freezes and loops a short live ring-buffer slice (`36–105 ms`) with periodic
  re-latching, tape-stop downward pitch melt (`1.0x → 0.30x`), sample-rate
  decimation, bitcrushing, muffled `680 Hz` low-pass and faint tape crackle
  (respects `GrungeHorrorCameraFeature.FilmGrainEnabled`).
- **Enemy Proximity Dread Audio:** Synced to `EnemyProximityRegistry.EvaluateDread`.
  Blends a beating sub-bass drone (`47 Hz` + `50.3 Hz`), a muffled heartbeat
  thump synced to the visual pulse, and gentle tunnel-hearing low-pass
  (`3600 Hz`).
- **1990s Camcorder Mic Character:** Subtle warm soft-clip saturation above
  `0.72` amplitude so sudden screams, alarms and blasts clip gently like a
  vintage handheld microphone.

### Spatial 3D-first and multi-scene isolation rules
- **Keep diegetic world audio strictly 3D:** Prefer distributed 3D Steam Audio
  emitters (e.g., ceiling PA arrays, diegetic speakers, localized servo motors)
  over 2D broadcast loops. Always pair at most **one `AudioSource` per
  GameObject with `SteamAudioSource`**, import 3D clips with **`Force To Mono`**
  and **Vorbis** compression (`DecompressOnLoad` for short SFX,
  `CompressedInMemory` for long ambience/music loops).
- **Gate wide mission acoustics from `Lobby`:** Because mission scenes load
  additively above the underground `Lobby` base (`y = -47`), any large-radius
  `AudioReverbZone` or wide-range 3D speaker array in a mission must be gated by
  world bounds (see [StudioBoundsAudioGate.cs](../Assets/Scenes/Studio/Scripts/StudioBoundsAudioGate.cs))
  so mission reverb and speakers never bleed into the base.

## Shader warmup and Unity 6000.7 D3D12 constraint

- Register every new custom gameplay shader in
  [GameplayShaderWarmupAuthoring.cs](../Assets/Scripts/Editor/GameplayShaderWarmupAuthoring.cs)
  using the exact `PassType` matching its HLSL pass (`PassType.ScriptableRenderPipeline`
  when `Tags { "LightMode" = "UniversalForward" }` is present; `PassType.Normal`
  for untagged passes) and rebuild via **`Tools/Rendering/Rebuild Gameplay Shader Variants`**.
- [GameplayShaderWarmup.cs](../Assets/Scripts/GameplayShaderWarmup.cs) loads and
  retains [GameplayShaderVariants.shadervariants](../Assets/Resources/GameplayShaderVariants.shadervariants)
  and [GameplayGraphicsStates.graphicsstate](../Assets/Resources/GameplayGraphicsStates.graphicsstate)
  at `BeforeSceneLoad` (with `keepLoadedShadersAlive` enabled) so shaders
  survive scene unloads and build stripping. During `SteamBoot`,
  [SteamBoot.cs](../Assets/Steam/SteamBoot.cs) progressively warms DX12 PSOs
  via `GraphicsStateCollection.WarmUpProgressively` while skipping legacy
  `ShaderVariantCollection.WarmUp()` on `Direct3D12` to avoid the Unity
  `6000.7` engine crash (`UUM-162764` in
  `ConstantBuffersD3D12::ResizeConstantBuffers`).

## Realm style guides

Each realm adapts this shared camcorder horror grammar to a distinct palette
and architectural contrast:

- [Casino art](CASINO_ART.md) — warm 1990s Las Vegas velvet, brass and golden
  chandeliers vs. dim flickering service passages.
- [Studio](STUDIO.md) — cheerful pastel 1980s–1990s children's TV sets vs. a
  pitch-dark industrial soundstage, crimson `ON AIR` emergency lighting, living
  CRT broadcasts and motorized tracking cameras.
