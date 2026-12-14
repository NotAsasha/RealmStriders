# Enemies

Enemy content lives under `Assets/Enemy/`. `Enemy`, `EntityDetector`, movement,
`EnemySounds` and `EnemySpawner` provide shared behaviour. Current specialized
areas are Casino, Grabar, Grinder, InvisiMan, LureMan, Runner, Shocker and Walker.

## Spawning

The server spawns the mission's pre-rolled danger list. `EnemySpawner` chooses
from Inspector-configured pools, samples a map position, moves the instance to
the mission scene and spawns its NetworkObject.

| Rating used for the mission card | Highest eligible spawn-pool tier |
| --- | --- |
| 1–3 | 2 (Tier 1: Grabar, Runner; Tier 2: Grinder, plus Walker on Field and Library) |
| 4–6 | 3 (adds LureMan, Shocker) |
| 7–9 | 4 (adds CasinoMonster) |
| 10+ | 5 (adds InvisiMan) |

`EnemySpawner` supports per-map spawn pools (`mapEnemyPools`) keyed by mission
scene name, falling back to `enemiesByDanger` for unlisted maps. `Walker` is
included in Tier 2 on `Field` and `Library` and excluded from `Casino`, where
low ceilings (4–5 m across much of the floorplan and 4 m doors) cannot clear
its ~5.5 m height.

WorldChooser offsets the team rating by −1, 0 and +1 for its three ordinary
cards, with a minimum card rating of 1. Each card spends a threat budget of
its rating + 2, capped by
`EnemySpawner.maximumThreatBudget` (code default 20) and by what fits in the
mission payload at the unlocked tiers. Each spawn-pool tier costs its index,
from 1 to 5. The generator chooses a feasible
enemy count, then spends the whole budget without exceeding the unlocked tier,
`EnemySpawner.maximumMissionEnemies` (code default 5) or the seven-target
payload limit. Results are shuffled. A budget of 20 can
produce four tier-5 targets or a five-target mixed group. Weak tiers remain eligible
at high ratings.

Ordinary mission cards average the rolled pool tiers. Capture difficulty comes
from each prefab's `dangerLevel`, which can differ from its pool tier. Grabar is
in pool 1 and has danger level 2. Hit points are a separate stat. The InvisiMan
prefab starts with 5 HP.

End bypasses budget rolls and uses `finalMissionEnemies`, explicitly configured
on the GameManager prefab: Grabar, Runner, LureMan, Shocker, CasinoMonster,
InvisiMan and Walker, once each. Its card derives seven targets and their difficulty from
that same roster. Positions remain random. Missing/duplicate roster entries or
an oversized roster are configuration errors; there is no random replacement.
All prefab references and spawn positions are prepared before spawning any
target, so a failed placement cannot silently produce a partial final encounter.

Placement excludes the configured portal area and positions below Y = −30.

## Capture and counterplay

See [Game Design](GAME_DESIGN.md#mission-success-and-failure) for success,
rating and cage recovery. GameManager counts capture events from registered
mission targets.

`LeafBlower.CalculateRequiredHoldTime` subtracts active weakness stacks from
the target's rounded danger level. Zero and one effective star both use
`baseCaptureTime`. Each additional star multiplies the hold time by
`starTimeMultiplier`.

- Sleeping or invincible entities cannot accumulate capture progress or enter
  the server capture sequence. Static in-base CasinoMonster and LureMan become
  capturable only after their wake-up sequence clears those effects.
- Capture progress is owned on `Entity` (`captureProgressNet`) so multiple
  `LeafBlower` beams combine progress on the same target with a cooperative
  synergy bonus (`+35%` per additional simultaneous capturer) and keep the
  tether alive if one player loses sight.
- Applying `Freeze` or a new weakness stack while an entity is actively
  tethered triggers an **Assist Surge** (`+18%` capture progress with a brief
  per-entity cooldown) and flashes the containment field.
- While tethered and unfrozen, enemies experience tether drag (stronger on
  weakened targets and multi-beam tethers) and trigger active **struggle
  bursts** at `35%` and `70%` progress: screaming, alerting nearby enemies and
  performing monster-specific resistance (e.g. `Runner` sharp lateral zig-zag,
  `Grabar` eye-lock lunge, `Grinder` 2.2-second hypnosis surge with widened cone
  and boosted pull, `Shocker` defensive charge when not wet, `LureMan`
  wide-radius distress lure, `CasinoMonster` aggressive scramble, `Walker`
  short-range voice/radio jam pulse and lunge toward the capturer). Freezing an
  enemy suppresses struggle bursts.
- The holder and their child colliders are excluded from target detection;
  dropping removes that exclusion.
- Losing all active tethers retains target progress for a 1-second grace
  period, then smoothly decays at 20% per second until re-tethered or empty.
- Capture and status visuals use dedicated URP shaders (`BeamEffect.shader`,
  `WaterStream.shader`, `ContainmentField.shader`, `EntityCaptureOverlay.shader`,
  registered in `GameplayShaderWarmupAuthoring.cs`): `LeafBlower` projects a
  chaotic, volumetric Ghostbusters-style plasma proton stream (coaxial core +
  outer plasma jacket + crackling electric wraps + wild outer stray filaments,
  evaluated post-IK at execution order `120`) that converges on walls/surfaces
  when free-firing and latches onto locked targets, paired with a minimalist
  housing progress bar and charge readout; `Taser` fires multi-branch jagged
  arcs (amplified on wet combos); `WaterGun` sprays a unified ballistic liquid
  stream with surface splash and mist; `EntityStatusVisuals` renders diegetic
  direct-on-model destabilization cracks and progressive horizontal phase-desync
  glitches (escalating across 1 / 2 / 3+ `weakStacks`, with rising spectral
  anomaly vapor, body fracture bursts, and flickering closure when expiring —
  zero overhead UI, preserving `Scanner`'s exclusive star-count readout), a
  direct-on-model hexagonal containment energy overlay shader strictly during
  active tethering, cold blue surface Freeze lightning arcs, and Water
  drips/foot ripples.

Flashbang holds 100 charge and spends 50 per use. It remains in the inventory
when empty and can be recharged. Its indicator is green at 100%, yellow at
50–99% and red below 50%. `effectRadius` defaults to 30 m and controls both the
flee effect and pulse size. `expandDuration` (0.5 s) and `fadeDuration` (0.25 s)
set the pulse timing and together determine the reuse delay. An enemy flees if
it has a valid escape route.

Equipment noise is server-owned: running LeafBlower and grounded Subwoofer
continuously lure, radio lures while voice is transmitted, and Flashbang/Taser
emit activation noise. Audible spatialization does not determine AI hearing.

`Enemy.Run(sourcePosition)` finds a reachable NavMesh destination away from the
source, preferring the farthest valid point and trying shorter distances in
confined spaces. Only complete paths using the agent's navigation type/areas
qualify; failure preserves movement. Fleeing takes priority over pursuit until
the escape path finishes. Flashbang supplies its pulse origin.

Runner treats every lure as a threat and uses that same escape path. Continuous
noise can update the destination. Its parameterless damage response uses a
visible/heard threat or retreats backwards. Tune `fleeDistance`,
`fleeDirectionSamples` and `navMeshSampleDistance` in the Inspector.

## Sounds

`EnemySounds` owns idle, angry, jumpscare and death vocal presentation. Idle
intervals apply while roaming; detection starts angry playback with chase
intervals. Vocals are suppressed when dead, asleep, frozen or capturing.
`Enemy.onBite` triggers the attack/jumpscare cue.

Keep vocals separate from footstep pitch/range changes. Assign vocal sources
explicitly, including separate music/vocals on LureMan. `EnemyAcoustics` binds
configured source pairs on spawn and clears them on despawn. Scene data and
source authoring are in [Steam Audio](STEAM_AUDIO.md).

## Shocker cage

`ShockerCageDischarge` selects a uniformly random living, spawned entity.
The code defaults are a 6 m radius and a 4–9 second interval. Players
(including the carrier) and monsters qualify while alive, vulnerable and
outside the capture sequence. Selection uses root distance and ignores line
of sight. The cage stays active when dropped, held or stored and needs no charge.

It applies Freeze and, on a wet target, refreshes weakness slot 3. Code
defaults are 2 seconds of Freeze and 6 seconds of weakness. A discharge leaves
HP unchanged. Set the radius and timings in the Inspector.
The server owns selection/effects, a transient RPC plays lightning/audio, and
Entity replicates Freeze/weakness. Despawn stops timers and presentation.

Shocker's role, counterplay and balance targets remain open. Host/client
playtesting must include a stored cage and mission-end despawn.

## Walker (Hush) and WalkerCage

`Walker` is a tall, blind, sound-hunting monster driven by procedural 4-leg
`ChainIKConstraint` locomotion. Its `EntityDetector` has zero vision range; it
tracks players strictly through noise (`×1.8` multiplier on `currentNoiseRadius`)
and ignores quiet crouch walking (`IsCrouching` below `walkNoiseRadius`), while
still hearing crouch-running, standing movement, voice and equipment lures
(`Subwoofer`, `LeafBlower`, `LureCage`, `WalkieTalkie`). `Lure` calls pull
Walker at `chaseSpeed` and turn its head bone toward the last heard position.
While actively tethered by `LeafBlower`, an unfrozen Walker tracks the live
capturer position continuously at `chaseSpeed` (subject to tether drag as
weaknesses stack) rather than lagging behind periodic lure ticks, while distant
external lures (`Subwoofer`, `LureCage`) can still divert it.

During `35%` and `70%` capture struggles, unfrozen `Walker` emits a 2.5-second
hush pulse (18 m radius) that temporarily jams nearby voice chat and
`WalkieTalkie` transmission/reception while lunging toward the capturer.

`WalkerCage` (`PrefabId = 38`) passively multiplies the active holder's
footstep noise radius by `0.5` while equipped in hand.

## Grinder and GrinderCage

`Grinder` is a Tier 2 (`dangerLevel = 2`) ambush monster available on all
ordinary maps (`Field`, `Library`, `Casino`). While no living player is within
18 m, it relocates slowly on its three tripod legs; whenever a living player
enters that radius, it roots in place, stops moving, and slowly rotates toward
the nearest living player (pausing rotation while frozen or blinded). Touching
an active Grinder is lethal.

When a player is inside Grinder's front cone (130° arc, 16 m range), has clear
line of sight, and gazes toward its dangling Eye, local hypnosis ramps up —
pulling the player toward Grinder via `PlayerMovement.AddExternalPull` and
gently tugging their gaze/FOV via `CameraMovement.AddLookPull` (capped so a
deliberate mouse flick can break free). Flanking outside the front cone,
breaking line of sight, wetting Grinder (`WaterGun`/`Sprinkler`), freezing it
(`Taser`), or blinding it with `Flashbang` (5 s) disables hypnosis and visibly
droops the eye stalk. During `35%` and `70%` capture struggles, an active
Grinder triggers a 2.2-second Hypnosis Surge (wider cone, stronger pull, faster
crank spin).

`GrinderCage` (`PrefabId = 39`) acts as a living monster compass: its miniature
Eye turns toward the nearest living enemy (up to 45 m) and its hand-crank spins
faster as that threat gets closer.

## Adding or changing a monster

Follow the [monster authoring checklist](CONTENT_PIPELINE.md#monsters).
Verify server-owned spawning and encounter resolution, counterplay, player
death, capture and mission-end cleanup with a host and client.
