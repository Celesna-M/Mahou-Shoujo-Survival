# Final Project Presentation — 4-Slide Outline (*StellaClash: Mahou-Shoujo Survival*)

Ready-to-paste slide deck copy + speaker cues tailored to the **Solo Developer — 3 Pillars** Final Project Expansion rubric.

---

## Slide 1 — Project Overview & Core Concept

**Title:** *StellaClash: Mahou-Shoujo Survival* — High-Speed 3D Anime Action Arena  
**Subtitle:** Built in Unity 6.5 (URP) · Solo Developer Project · PC (KB+M & Gamepad)

### Key Bullet Points
* **Genre & Perspective:** Third-person 3D anime hack-and-slash survival arena with ZZZ-inspired Lock-On combat, Active Defense (Guard, Perfect Parry, Perfect Dodge), and multi-stage progression.
* **Core Gameplay Loop:**
  * **Lobby / Hub (`The Lobby.unity`):** Select Magical Girl character (`HIKARI`, `HARU`), spend earned **Star Dust** & **Shattered Cores** on permanent upgrades.
  * **Stage Select (`StageMap.unity`):** Progress from Rank E → Rank S across liminal combat arenas (`The Action` Classroom, `Shibuya` 5-Way Crossing, and upcoming sectors).
  * **Combat & Survival:** Read **Gold (Parryable)** and **Crimson (Unblockable)** enemy telegraphs, chain combos & skills, break Boss Stagger bars, collect loot & liminal clues, and clear waves.
* **Visual & Technical Direction:** Stylized URP cel/VFX presentation, dual-layer dynamic BGM crossfading (Normal ↔ Boss), and a 5-lane Shibuya Crossing arena supporting Twilight → Boss Enraged Night lighting escalation.

### Speaker Note (15–20 sec)
> *"StellaClash is a third-person anime action arena built solo in Unity 6.5. Players switch between distinct Magical Girl archetypes, fight multi-lane waves and staggered bosses in liminal Tokyo arenas like Shibuya Crossing, and upgrade permanently between runs."*

---

## Slide 2 — Software Architecture & Design Patterns

**Title:** Modular SOLID Architecture (Zero-GC Unity 6.5)  
*(Embed the Mermaid Class Diagram from `ARCHITECTURE_DIAGRAM.md` on the right half of this slide)*

### Key Design Patterns Implemented
* **OOP Inheritance & Polymorphism:**
  * `EnemyController` → `BossEnemyController` (posture armor & Phase 2 Enrage) & `MinionEnemyController` (Burn vulnerability).
  * `ItemSO` → `BuffPotionSO` & `KeyItemSO` (polymorphic `ApplyEffect(GameObject user)`).
  * `MeleeArchetypeModule_SO` → `StrikerModule_SO`, `HeavyBruiserModule_SO`, `ParrySpecialistModule_SO`.
* **Decoupled Interfaces:**
  * `IDamageable` (zero-GC `DamageInfo` + `StatusEffectInfo` Slow/Burn), `IInteractable` (`LockedDoor`, `CheckpointShrine`, `LiminalCluePickup`), `IParryableAttacker`, `IShockwavePushable`.
* **State Pattern (FSM):**
  * Pre-allocated zero-GC `EnemyState` FSM (`Idle` → `Chase` → `OrbitWait` → `Attack` / `Patrol` / `Return`) coordinated with `EnemyAttackDirector` anti-gank tokens + `PlayerStateMachine`.
* **Data-Driven ScriptableObjects & Singletons:**
  * Shared stats/rosters/audio/VFX/items in SOs (`CharacterRoster_SO`, `ItemSO`, `AudioLibrary_SO`, `StageData_SO`); persistent `DontDestroyOnLoad` Singletons (`GameProgressionManager`, `AudioManager`, `CursorFocusService`, `PersistentPlayerCameraRig`, `UniversalVFXManager`).
* **Performance Discipline:** Object Pooling for VFX/SFX/Damage Popups, `Physics.*NonAlloc` sweeps, `Animator.StringToHash` / `Shader.PropertyToID`, and `MaterialPropertyBlock` (0 GC spikes in `Update`/`LateUpdate`).

---

## Slide 3 — Solo Developer Responsibilities (All 3 Pillars) & Git Workflow

**Title:** End-to-End Solo Ownership Across 3 Pillars + Clean Git Discipline

### 3-Pillar Ownership Breakdown
| Pillar | Systems Built & Verified |
| :--- | :--- |
| **Pillar 1: Combat & AI** | `PlayerMovement` (wall-safe `CapsuleCastNonAlloc` dash + `ArenaPlayableBounds` clamp), `MeleeComboExecutor` + 3 Archetype Modules, `PlayerDefenseController` (Guard / Perfect Parry / Perfect Dodge / 360° Anti-Gank Shockwave), `IDamageable` Slow/Burn Status Effects, `EnemyController` subclasses (`Boss` / `Minion`) + 6-state FSM + `EnemyAttackDirector`. |
| **Pillar 2: World & Data-Driven SO** | `ShibuyaArenaColliderSetup` (runtime FBX colliders + `NavMeshSurface.BuildNavMesh()` in `Awake()`), `StagePlayerSpawner` + `CharacterRoster_SO`, `ItemSO` (`BuffPotionSO`, `KeyItemSO`), `IInteractable` + `PlayerInteractor` + 4 World Gimmicks (`LockedDoor`, `CheckpointShrine`, `LiminalCluePickup`, `SpikeTrap`). |
| **Pillar 3: UI/UX, Audio & Save** | `BattleHUD` (pooled damage popups, Boss HP/Stagger bar, Pause/Settings menu with Master/BGM/SFX & Sensitivity sliders), `InventoryQuickBarUI` (`1/2/3` event-driven item use), `AudioManager` (dual BGM crossfade + pooled SFX), `VNManager` (dynamic 2D portrait dialogue), `GameProgressionManager` (debounced `PlayerPrefs` Save/Load). |

### Git & Asset Management Workflow
* **Unity-Safe `.gitignore` & Git LFS (`.gitattributes`):** Excludes `Library/`, `Temp/`, `Logs/`; tracks `.fbx`, `.wav`, `.png`, `.tga` cleanly via Git LFS.
* **Branching & Smart Commit Slicing:** Safety backup branch (`backup/pre-final-slice`) → feature-sliced commits with paired `.meta` files on `DEV` → pushed cleanly to `origin/DEV`.

---

## Slide 4 — Project Showcase & Technical Highlights

**Title:** Live Gameplay, Level Design Breakdown & Built-In Recording Director

### Showcase Highlights (Recorded Directly In-Engine)
1. **Shibuya Crossing 5-Lane Arena & Runtime NavMesh:**
   * 46×46m open center crossing (**Zone A**), 12-wall perimeter enclosure (**Zone B**), and 5 converging road funnel lanes (**NW, NE, E, S, W**) with runtime `NavMeshSurface` baking and floor-snapped `NavMeshAgent` enemies.
2. **Active Defense & Boss Escalation:**
   * Crisp Gold Parryable vs. Crimson Unblockable telegraphs, Hit-Stop impact freeze frames, 360° Anti-Gank Shockwave, and Phase 2 Boss Enrage lighting escalation (**Twilight → Full Night + Flickering Neon Emission**).
3. **Unified Showcase & Level Design Recording Director (`#if UNITY_EDITOR || DEVELOPMENT_BUILD`):**
   * Universal 2-Tab Dev-Only tool across all stages (`F9` Panel, `F1` Clean OBS HUD, `F2` Slow-Mo / Freeze Frame + `+1 FRAME`, `F3` FreeCam + FOV 45° Story Mode & 360° Auto-Orbit).
   * In-game `LineRenderer` Zone A / Zone B / 5-Lane visualizers, 5-Lane Funnel Spawner, 1-Click Micro-Flow Video Beats (Intro VN → Combat Wave → Boss Enraged → Clear Preview), and strict one-way non-gameplay isolation (zero `PlayerPrefs` writes, 100% stripped from Release builds).

### Suggested Live Demo / Video Clip Sequence (60–90 sec)
1. **0:00–0:15:** `Shibuya.unity` Top-Down Blueprint + Zone A/B/5-Lane Overlay (`Tab 2`).
2. **0:15–0:35:** Beat 1 Intro Clue → Beat 2 5-Lane Combat Wave + Character/Archetype Hot-Swap (`F1` Clean HUD).
3. **0:35–0:60:** Beat 3 Boss Enraged (Night + Neon Flicker) → Slow-Mo (`F2`) Perfect Parry (`F4`) & Perfect Dodge (`F5`) → 360° Orbit Freeze-Frame (`F3`).
4. **0:60–0:75:** Beat 4 Clear / Loot Preview + Lobby Upgrade & Pause Audio Sliders.
