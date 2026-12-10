# Release 1.0.0

The Windows release was built from the 0.3.28 gameplay code with updated assembly and network version identifiers. All 206 networking and campaign checks passed. The installer was exercised against a clean staging directory using the pinned BepInEx archive. Both installed mod assemblies matched the release payload and reported version 1.0.0.0. The seven-file ZIP contains no GIFs, source files or promotional media.

# Validation for 0.3.28 experimental

The guest displays the host flamer geometry using the original game atlas. Paired captures cover the standard flamer at ranks 1 and 8 and the heavy flamer at rank 1. In a separate geometry check, the guest displayed 4,612 emitter samples across 460 received frames. Each sample retained the transmitted vertex count, triangle count and bounds. The two cameras can still produce different edge filtering and combat overlays.

Two Windows game processes then ran over local LAN on the same PC. The timing window included all eight standard flamer ranks and repeated heavy flamer bursts. At first fire the guest applied the flame 80 ms after the standard weapon fire call and 38 ms after the heavy weapon fire call. These timestamps measure application of the first visible geometry before display presentation. Host-to-guest differences for those two first frames were 25 ms and 12 ms. Across the firing window, the 99th percentile frame times were 16.1 ms for the host and 7.0 ms for the guest. The longest frames were 40.6 ms and 13.9 ms. No screenshots or simulation pauses were used during this timing run. Steam over the internet and performance on other hardware remain unverified.

# Validation for 0.3.26 experimental

In a two-process Windows LAN run, the guest received the host upgrade screen after revival, followed by its own choice and the battle HUD. After a party wipe the guest displayed the results HUD. The Steam transport now sends combat control before campaign traffic and skips obsolete world snapshots while the send queue is congested. Two-account Steam validation remains pending.

# Validation for 0.3.24 experimental

Two Windows game processes connected over LAN exercised weapon upgrades and enemy groups from Warhammer 40,000 and Age of Sigmar. For each recorded event the harness tagged the host frame and compared the guest capture against the same network tick. Weapon grants, inactive animations and failed spawns were recorded separately. Some stage-specific abilities and internal weapons could not be activated individually. The results do not establish complete visual parity.

The client rendered all three native warning shapes in the controlled test and both warnings in a captured attack by the Norn Emissary. The 40K test measured a positive change in the Shield of Faith damage counter at each of its eight levels and recorded the primary and flare projectiles of Emperor's Wrath. At the end of one Big Mek attack the client had all four tracked renderers, but an earlier sample was missing one. The guest now retries current-frame sprite assignments as soon as their art arrives. Content from expired frames is discarded.

Native shader-graph effects now retain their material, including the Citadel of Skulls mist. The previous build drew its 20-by-20 white carrier sprite across the guest camera. Boss intro camera and enemy hit flash handling were also changed. Texture-sheet particle fallbacks can read up to 128 particles per ordinary emitter while keeping the existing overall per-frame budget. In a paired Age of Sigmar sample the fallback rendered all 110 particles from one host emitter. Ratling Gun bullets continue to use their separate full-salvo path.

Matched frames covered 343 of 436 weapon and effect ranks, including 118 with activity, and 624 of 626 enemy entries, including 326 with observed attack events. The opening Nagash mist still covers less ground on the client in the first sample. One Mega Nobz sample showed a different sprite. The network and campaign test suite passed 198 checks. The versioned installers include production code only.

# Validation for 0.3.23 experimental

Reproduced missing Skaven Ratling Gun bullets on two Windows game processes connected over LAN. Three Ratling Guns attacked in Age of Sigmar. A single native emitter exceeded 500 particles while the 0.3.22 sprite fallback read just 48. The new capture follows the actual bullets in the visible lane independently of cosmetic particle quotas. In 1,371 dense received snapshots the count and aggregate IDs of rendered particle sprites matched the host snapshot in every case (maximum 1,441). Screenshots show occupied leftward and rightward lanes in both views. The cameras and screenshot times are independent. This exercise used local transport. The protocol suite passed 192 checks.

# Validation for 0.3.22 experimental

Two instrumented Windows game processes connected over LAN on the same PC. For the rescue regression, both human weapons were disabled. A recruited Sister Superior with Shield of Faith had stopped updating weapons. With recruitment fixed, the shield repeatedly took 0.7 HP from nearby targets and the native weapon statistics recorded 40.6 damage.

The catalog exercise covered 96 localized equipment and ability identifiers across both settings. It yielded usable paired captures for 79 entries. Twenty registered damage or had a live projectile when sampled. Several entries are abilities or require a specific character, input, or combat condition. A still frame or a successful equipment grant does not establish that the full attack animation played. The battle checks included Tyranids and Skaven. Remote Steam latency, all enemy attacks, every weapon evolution and pixel-for-pixel agreement throughout animations remain unverified.

Emperor’s Wrath was isolated on Gallowdark. Both screens showed the angel, ground cracks and fire with comparable proportions. The large opaque orange rectangles from the reported client image were absent in the sampled scene. The guest uses native visual-only particle templates when available and continues to render the sprite fallback for unmatched effects. The protocol suite passed 192 checks, including independent round-trip verification of particle state.

# Validation for 0.3.21 experimental

Measured two Windows processes over localhost with the same campaign, stage, guest selection, weapons and benchmark interval. The test equipped both players with Emperor's Wrath, a flamer, a boltgun and a frag grenade, suppressed XP choices and sampled host frame times for 35 seconds after 12 seconds of warm-up. Native spawns and frame timing were not deterministic.

| Host metric | 0.3.20 | 0.3.21 |
|---|---:|---:|
| Average FPS | 51.7 | 127.8 |
| 95th percentile frame time | 107.9 ms | 13.7 ms |
| Sampled frames | 1818 | 4475 |

Five-second telemetry samples with the guest present showed 24.4 and 38.0 world updates/sec sent, respectively. The guest received 21.0 and 35.8 updates/sec. After the guest left the new build the host measured 140.9 FPS. Equipment and scene instrumentation were excluded from release. Remote Steam latency and late-game four-player load were not measured.

# Validation for 0.3.20 experimental

Two instrumented Windows copies ran on one PC over LAN. Both players returned to combat after the battle report and host power-up screen. The guest saw the native Armory and could close the boss dialogue. The Nurgle test triggered the boss's death after the intro to exercise the native stage ending with the guest still connected.

With the same purchased campaign ranks, both heroes gained the same measured power, reload and projectile bonuses. Onslaught increased both movement speeds by 1. Frenzon applied one native berserk effect to each player. A newly created Emperor's Wrath healing pickup selected the living guest after the host died. The extended accumulation of red drops seen in the reported match was not reproduced.

A five-second sample with both heroes equipped with level-seven flamer and boltgun, Emperor's Wrath and a frag grenade measured 63 FPS on the host and 144 FPS on the guest. The guest received 23.6 world updates per second. This single-machine spot check provides no before/after or internet benchmark.

# Validation for 0.3.19 experimental

Two instrumented Windows copies connected over LAN on Gallowdark. Both players died, the host advanced the battle report, the guest selected Sister Superior again, and the second match reached active combat with moving enemies, weapons and HUD. An intermediate build reproduced host Mesh.Clear errors on successive snapshots after the scene transition. The final replay produced gameplay snapshots after the second selection. The fixture itself attempted to set invulnerability on a retired player during teardown. This fixture is excluded from release.

Guest commands exercised the shared native pause interface. The host reported MAP, STATS and OPTIONS. The objectives screen and equipment popup opened and closed. Synthetic commands used the same handlers as mouse and keyboard. Map zoom changed from 1 to 0.9 and back to 1. Leaving pause through the guest quit action disconnected only that peer, leaving the host in the lobby with 1/4 participants.

Camera comparisons alternated old and new interpolation in the same moving-guest LAN fight. In adjacent six-second windows with authoritative movement, the previous camera held position on 258 of 863 rendered samples, the new camera on 1 of 864. This measures camera motion rather than network latency. A controlled movement stall on the second stage restored the guest to a previously visited floor position. The precise obstruction from the user's screenshot was not independently reproduced.

# Validation for 0.3.18 experimental

Two Windows processes ran separate player views over loopback LAN. On the guest the native selection page displayed seven host roster cards, four available portraits with their starting weapon icons, three locks, the selected character description, stats and confirmation button. The currency total and prices were hidden. The guest selected Sister Superior and entered combat. The network tests exercise unavailable hero rejection, catalog order and stale round rejection.

Captured guest gameplay on both test stages. The guest received hit and kill events, showed host damage glyphs, and played the original Flamer clip. On the second map the Flamer fired repeatedly without the full-screen orange squares in the reported example. Enemy bars follow active native graphics. A marked Warrior on the first stage had no separate enemy canvas on the host. A positive visual match on the precise special enemy in the supplied image and a two-account internet run remain unverified.

# Validation for 0.3.17 experimental

Two Windows game processes connected over LAN on Imperial Bastion. Compared the host's animated DamageNumbers Atlas sprites with the guest view and exercised both the standard and explicitly coloured native damage-number paths. Guest captures showed the pixel glyphs and distinct tints. An automated round-trip check preserves all four independent vertex colours. The final guest screenshot shows the marked Warrior boss without an added health bar and both player health bars present.

Added Boltgun and Flamer to the guest's equipment in an instrumented fight. Confirmed engine playback of both original weapon clips on the guest. Motion probe alternated six-second windows in the same fight with and without the short camera continuation between snapshots. In two consecutive pairs, held camera frames while authoritative displacement was nonzero fell from 373/831 and 379/858 to 310/864 and 258/861. Internet latency and every weapon were not tested.

# Validation for 0.3.16 experimental

Two instrumented Windows processes connected by LAN on Imperial Bastion. Compared the host and guest views of the green cover. Captured a white struck enemy and red struck players on the guest. The guest drew damage numbers and received successive boss health fractions, including 0.921, 0.867 and 0.788. The sound probe confirmed local playing audio sources for the Imperial Bastion stage music, Chainsword, Shield of Faith, hit markers, Synapse and skull pickups. This checks engine playback, not physical speakers.

Before cover correction, a walking enemy crossed the native 0.16 by 1.96 shield at x=1.16. With correction, it stopped at x=0.99 despite continued movement input toward the target. On the horizontal shield, the probe enemy stopped at y=-6.06 on the near side of the 3.2 by 0.08 segment centred at y=-5.84. Host and guest captures showed the same shield panels. A revive at half health produced outward velocities in enemies within one world unit. In a sampled guest fight the client ran at 143.5 render FPS and received 28.2 world snapshots per second. Interpolation bridges short gaps for moving enemies. Remote Steam conditions and frame-by-frame parity for every death effect have not been verified.

# Validation for 0.3.15 experimental

Two instrumented Windows processes on LAN loopback, Gallowdark. Using the previous and current map replication paths, measured time from the first guest combat view until tiles covered at least 106 of 117 sample points in the central viewport. The previous path reached the threshold at 2.619 s and the new path at 2.119 s in one run each. This is a startup sample, not a bound for Steam connections.

Inspected guest captures of pause/map, a host weapon pickup, a guest NPC encounter, the host treasure opening and reward animation. Triggered a host level-up; the guest received its native cards. Compared a marked Tyranid Warrior boss on host and guest: the enemy and its green contour were visible, without an extra horizontal stripe above the guest sprite in the captured pair. Guest-only choice and pause captions were removed from the HUD. All 177 automated network checks passed.

# Validation for 0.3.14 experimental

Two Windows game processes connected over LAN loopback on Gallowdark. Both were instrumented test copies. The production plugin and bootstrap were compiled separately without the test controls.

* In sampled fights with about 100 dynamic sprites, host world snapshots increased from 16.6/s to 29.6/s. The guest received 26.8/s versus 16.6/s in the baseline. Its render loop was already around 140 FPS. These measurements cover local simulation and delivery on this machine. Steam relay conditions can differ.
* After the host confirmed the mission, the guest received four selectable host characters. The test invoked the guest card and confirm button. The first mission spawned Sister Superior with Shield of Faith. After the host ended the run and left the report, a fresh guest selection in the same LAN session spawned Malum in the second fight.
* In a controlled blocked-movement test, the floor recovery moved the Gallowdark guest 0.26 world units back along its own recent path. Reviving a downed guest synchronized its position and last-walkable coordinate with the rescuer's floor. The guest subsequently moved away with 50 HP. The original naturally occurring tile seam was not independently identified.
* All 177 automated network checks passed, including unavailable heroes, stale confirmations, connection generations and loopback campaign transfer.

# Validation for 0.3.13 experimental

Separate Windows game processes connected over LAN loopback on Imperial Bastion. Compiled the release without fixture code and ran 172 network checks.

* Restored pre-0.3.11 keyboard sampling and host-authoritative movement interpolation. Both peers need the new protocol.
* The host published its unlocks, the guest selected ID 5001 and the host spawned WS_40K_LUCA.
* A five-reward chest changed page 1 to 2 and back from guest navigation packets. Claim returned to combat with no HUD particles. The effects camera and its last render texture are both hidden when there are no emitters.
* Eight guest position changes beyond the host camera had 296–369 nearby tile renderers at sampling time. This does not measure every video frame or a remote Steam connection.
* A Tyranid warrior boss stayed on the approaching side of a horizontal 3.2-unit native wall collider. The test did not identify every decorative fence by artwork.
* Guest renderer used the native Wilson/S_WS_BaseSpriteShader on the boss and received animated world effects. Sprite-sheet particles, single-texture particles and textured line/trail effects have bounded replication. Individual weapons, shader-only meshes and stages were not exhaustively tested.
* Both heroes died, the guest saw Game Over and the mission report with stage stats, weapons and damage. Activating the guest's return action reopened the lobby while the host remained on the report.

# Validation for 0.3.12 experimental

Viewed the Russian lobby in a Windows game process in Steam setup mode and after creating a LAN host. Verified the transport indicator, LAN share address, copy control and host-only Start button were visible in the hosted session. The lobby retains the 0.3.11 wire protocol.

# Validation for 0.3.11 experimental

Two instrumented Windows copies in the same LAN loopback battle. Each build received 24 scheduled direction changes, 12 near the host and 12 at least nine world units away. The engine sampled those commands at its normal keyboard-input point. Recorded first rendered hero displacement of at least 0.015 units and first host simulation input, on a shared monotonic clock. The timings exclude keyboard hardware, display scanout and an internet connection.

| Median from scheduled input (ms) | 0.3.10 near | 0.3.11 near | 0.3.10 far | 0.3.11 far |
|---|---:|---:|---:|---:|
| Guest body motion | 175.8 | 7.1 | 157.6 | 8.2 |
| Host simulation receives direction | 71.6 | 60.5 | 68.6 | 53.3 |

Network suite: 166 checks passed, including remote body identity and movement speed round trip.

# Validation for 0.3.10 experimental

Two Windows game processes opened two guest-owned chests over LAN. Both returned to combat after acceptance. Screenshots captured during the second reward animation show bronze and silver coin sprites on both host and guest.

# Validation for 0.3.9 experimental

Two Windows game processes ran an instrumented battle over loopback LAN with a Russian host and an English guest. The guest displayed native UI artwork for discoveries. For the rescued character whose portrait atlas was unavailable, the UI used the game's rescue icon.

* Exercised NPC Next and Accept, host and guest item discoveries, chest acceptance, pause, two successive level-up owners, movement and waves with players separated by 25 game units. Both players took damage. The guest revived the downed host to 60 HP.
* After restarting the guest during a run, the host recorded the same guest hero (WS_40K_LUCA), Boltgun level 3 and Nuln Oil level 2 before and after reconnection.
* Checked four occupied combat slots with two full games and two protocol clients. This covers slot assignment and replication. Four independently rendered Steam clients and internet latency were outside this test.
* The protocol suite passed 165 checks.

Guest frame time during the first four seconds of each discovery, one matching LAN run per build. The 95th percentile was 6.96 ms in all six samples. Peak frame times in milliseconds:

| Guest window | 0.3.8 | 0.3.9 |
|---|---:|---:|
| Rescue NPC | 13.90 | 20.85 |
| Item found | 13.90 | 6.96 |
| Treasure | 27.80 | 13.90 |

These are frame timings during the windows. Input latency over Steam, time from pickup to the first visible frame, and all map-specific floor triggers still need separate measurements.

# Validation for 0.3.8 experimental

Two Windows processes ran Imperial Bastion over loopback LAN. The host used Russian and the guest used English. The test driver queued native discoveries for specific characters and used the guest HUD action and network path to confirm them. Tests used invulnerability and disabled XP. They cover discovery presentation and acceptance after pickup. Individual floor collisions on other stages still need separate testing.

* Guest rescue of Trooper Bartosz Kozlowski showed Next and Accept in sequence. Both actions reached the host from slot 1 and gameplay resumed.
* Both players could see weapon discoveries. The collector could confirm, the spectator had no active action. Both host and guest accepted a Boltgun in separate events and resumed combat.
* The guest accepted the Auspex relic. The host accepted an Abaddon Black paint pot while the guest watched. Both returned to combat after each event.
* At a separation of 25 world units, five samples of a reference run counted zero living enemies inside the guest camera. Five comparable samples after the correction counted 6, 8, 15, 12 and 14. A guest window inspection showed enemies approaching the character and the character firing.
* The guest saw the pause page, opened a guest-owned chest, accepted its reward and resumed combat.
* The game reported 13 supported language codes. Lobby captions and connection messages have entries for all 13. Live mixed-language validation used Russian and English.
* The network test suite passed 159 checks. The supplied startup excerpt contains no crash stack. WAN play with two Steam accounts and a full four-player run of this release remain unverified.
# Validation for 0.3.7 experimental

Two Windows game processes on one PC, connected over LAN in Imperial Bastion. Both chest ownership cases were exercised. The spectator received the open animation and reward screen. For the guest-owned chest, the host accepted the guest's open and claim packets and both copies returned to gameplay. The remote PC crash report contains startup lines only. Steam WAN crash reproduction is outstanding.

The guest received the native pause page with map and zoom controls. At a separation of 12 world units the guest cursor stayed on the viewport edge. A native enemy spawned one unit from the guest was found by renderer ID in successive guest frames outside the host camera. The tests used invulnerability and disabled XP to keep the scenarios running.

A live Ripper Swarm approached a native player-wall shape centered at X=1.16 with half-width 0.08. With cover collision enabled it stopped at X=0.99. With cover collision disabled a Ripper Swarm crossed the same wall and reached X=2.15. Other stages and every barricade variant have not been independently played through.

151 network and campaign checks passed. Test drivers are excluded from the release.

# Validation — 0.3.6 experimental, 2026-11-15

No 0.3.6 release ZIP yet. Installed Steam copy remains 0.3.4. Current source
compiles; test hosts may use COOP_TEST hooks solely for scenario preparation.

## Automated checks

131 protocol/codec/LAN/map-period checks pass: work/network-tests-0.3.6.txt.
Includes four simultaneous identities and their independent inputs/suggestions,
matching HP delivery, reconnect generations, bounded interleaved realtime
assembly under loss/jitter, control priority, damaged input rejection and save
transfer isolation. New world-area tests cover separated cameras, bounds-based
large effects, preserved hero anchors and deterministic 4096-sprite selection.
A randomized 12,000-object source fits the realtime packet limit after selection
and reassembles in reverse order. This is a transport stress test, not a live
12,000-enemy performance result.

## Live checks on one PC

- Setup: two real game copies; four-player scenarios also use headless LAN
  clients. This does not validate four physical machines or Steam accounts.
- Four-human native owner rotation0→1→2→3 and separate inventory awards.
- Personal actions: slot1 reroll5→4 and banish5→4; slot2 skip5→4; visual slot3
  reroll5→4 then Strength1. Other inventories/counters remained unchanged.
  Evidence: work/0.3.6-personal-*.txt and -actions-host.log.
- Native capacity4+4 for2 players,3+3 for3,2+2 for4, retaining native bonus
  fields. At full2+2 inventory, level-up offers stayed with owned equipment;
  slot1 chest Oil1→2 did not add another slot. work/0.3.6-capacity-*.
- Second run after all-dead/results/menu in the same processes reset capacity
  to4+4 for two remaining heroes. Joining third reduced all to3+3; leaving
  retained3+3 for that run. work/0.3.6-second-run-*, -three-player-slots.txt,
  -disconnect-retains-slots.txt.
- HUD blocked slot sprite no16 was a legacy asset. Replacing it with native
  Element_Lock on EACH inventory capture fixes repeated pink quads after item
  awards. Host and actual slot3 guest checked before and after acquisition.
- Recommendation portraits with number badges verified in both directions;
  rows1/2/3 centre above bottom card controls at offset105. Final placement
  checked on actual slot3 guest too. Only the owner can award the item.
- Host/guest bars remained under their respective models during sampled motion.
  SpriteTrail components and hidden ghost renderers suppressed; 8-second
  guest walk showed one moving guest and three stationary allies.
- Natural enemy contact damaged all four heroes, with matching replicated HP:
  host86→74→61→39.5; slot1 103.5→93→82.5→64.5;
  slot2 105→99→88.5→67.5; slot3 120→112.5→102→81.
  work/0.3.6-four-player-contact-*. UI protect commands do NOT count as damage.
- Native single/three/five-prize guest chests opened, animated and claimed;
  native particle textures, glow and decoration masks sampled. Guest weapon
  level changed while host remained unchanged. work/0.3.6-chests-*.
- Native evolution recipe Chainsword8 + Range5 generated EVOLUTION
  WS_40K_EVISCERATORCHAINSWORD. Guest clicked Open and Claim; only its weapon
  became Eviscerator1, host retained Chainsword1. Native recipe/max levels and
  treasure recipient were prepared by fixture. This does not test natural
  drop timing. work/0.3.6-evolution-{before-claim,after-claim}.txt, -host.log.
- Reward exit safety: level-up invoked native knockback reaction on6 nearby
  ordinary enemies with unchanged HP0.1→0.1. Timed protection750ms observed,
  then expired and natural contact damage resumed. Chest exit also invoked
  the hook; existing native timers can be extended. Fixture permanent
  protection contaminated chest timer duration, so exact expiry after chest
  remains unverified. Actual knockback displacement not instrumented yet.
  work/0.3.6-reward-safety-* and -evolution-host.log.
- Reconnect removed stale equipment-panel signal subscriptions; fresh guest
  joined with proper map/HUD and new inventory. work/0.3.6-reconnect-*.
- All-dead → native game over → recap → upgrades → menu clears revival markers.
- New per-guest world area ran with guest map/actors/HP intact. Local sample:
  host44FPS/22.8Hz, guest144FPS/22.8Hz/worldAge0ms, raw snapshot3087bytes.
  work/0.3.6-world-area-*-performance.txt. Mod timing and LAN only.
- Host body/E/ring visible on guest with new world selection; held-input fixture
  revived host to60/120 and world continued. work/0.3.6-world-area-before-screen-fix.log.

## Current follow-up

Moving the guest far away exposed native ShouldStopAtScreenEdge: despite
physical camera bounds disabled, the guest was pulled from host+12 to host+3.32.
A host-only prefix now disables this screen constraint ONLY for network human
heroes, preserving native walkable areas and stage HardBounds. Live: guest
stayed at21.08 while host remained9.08; a third LAN client using normal
CombatWire input then walked from25.30 to42.55 while host remained24.70.
Fixture teleports set up the first position; the third client's movement used
native hero input/physics. work/0.3.6-map-repeat-native-input-distance.txt.

Map audit found FOUR recycled maps, not a finite level. Their 2x2 pool follows
the host; it does not cover distant guests. The inactive-cache hypothesis was
rejected and reverted. Production now exports periodic copies of enabled,
active tile layers around each hero, using the native pool's world-space period.
Finite and two-map stages are not repeated. Old copied regions are deleted on
the ordered reliable channel and their cache entries retired.
Live: full floor/walls returned at guest x21.08, and stayed intact while host
moved9.08→24.70 across a native pool transition. No pink spawn/debug tiles.
Evidence: work/0.3.6-map-pool-audit.txt and work/0.3.6-map-repeat-*.
This verifies terrain rendering on Imperial Bastion, not all stage collision,
props and spawn behaviour at unlimited distance. Two-map stage independent
terrain and distant dynamic props still require implementation/validation.

Three-player local sample later fell to23FPS on the host despite guest144FPS
and current worldAge28ms. An additional optimization uses unsorted renderer
enumeration and checks remote viewport bounds before costly hierarchy/shader
queries; hot upgrade/chest discovery also skips unnecessary sorting.
LIVE clean production (no COOP_TEST): three players (host, visual guest, one
LAN probe), early-combat samples host55–71FPS, guest144FPS, world23–25Hz,
guest worldAge28–35ms. This differs from the earlier separated-position scene,
so it is not a controlled A/B speedup or a guarantee for long/dense battles.
Natural damage killed host and visual guest; third player stayed alive,
world continued and dead guest selected its own Nuln Oil on its next turn.
Host log confirms slot1 option2 accepted, guest inventory showed that item.
All three eventually died and guest returned to menu. Evidence:
work/0.3.6-clean-three-player-* and work/0.3.6-clean-host-dead-*.
A short sky key tap did not establish held keyboard
movement; use real held input or the network probe for that check.

Cached guest visual scene → new session as host was LIVE accepted in the same
process: new local campaign, native hero/menu, Imperial Bastion loaded, combat
continued with native HUD/enemies/weapon. No new peer attached in that role
test. work/0.3.6-cached-guest-to-host.log. This is not host migration.

Still pending: broad world
shader/text coverage; complete long run; physical E hold and real Steam
latency across two computers/accounts. Independent initial character selection
and restoring disconnected run inventory are not implemented. No live host
migration. Do not claim stable or that the user's internet delay is measured
fixed. Exact per-copy hashes and open/closed state are in RESUME-NOTES.md.

2026-11-17: LAN teardown and stale realtime generation races fixed; 133 network checks passed. Production build compiled. SHA256 5065C27E364437EB883278173EEB5D4FB507E151ADF76E6BBEB1CDD2FDB2D273. New binary not live validated or packaged.
2026-12-03. 134 automated checks passed including chosen hero and identity over loopback. Native guest character selection and reconnect equipment restoration compiled. Gameplay acceptance and real Steam latency remain pending.
LAN combat test, two Windows game processes, December 3
Guest lobby button selected 5001 (Luca). Diagnostic fixture granted levels and protected host to keep the run alive.
Before guest process exit:
scene=639319132313805984 host=WS_40K_MALUM guest=WS_40K_LUCA tick=346
weapon=WS_40K_BOLTGUN level=2
passive=WS_AURA level=2
Host observed disconnect and remained in Playing. Restarted same guest. After reconnect:
scene=639319132313805984 host=WS_40K_MALUM guest=WS_40K_LUCA tick=1486
weapon=WS_40K_BOLTGUN level=2
passive=WS_AURA level=2
Guest screen showed weapon and passive icons. Initial HUD capture logged duplicate panel registration. An extra marine model was visible after reconnect; origin unverified.
Dec 4, two local Windows game processes. After disconnect an old active Luca previously remained with tracked=False alongside the new slot 1. Final build deactivates the stale root and its Phaser bodies. Rejoin test retained Boltgun 2 and WS_AURA 2 in scene 639319143549387375, two active controllers only. Guest HUD visually included both items. Downed host at x9.08, living guest x21.08: 3-4 active bolts, HP120 to111 without forced damage. Sample guest 143.9 FPS, 23.6 Hz, 21ms world age. No matched before/after FPS or internet RTT test.

