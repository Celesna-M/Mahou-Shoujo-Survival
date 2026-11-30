# Architecture & Class Diagram — *StellaClash: Mahou-Shoujo Survival*

**Engine & Stack:** Unity 6.5 (`6000.5.9f1`) · URP `17.5.0` · Cinemachine `3.1.7` · New Input System `1.20.0` · AI Navigation `2.0.14`  
**Architecture Style:** SOLID · Zero-GC Hot Paths · Object Pooling · Data-Driven ScriptableObjects · Decoupled Interfaces & C# Events

---

## 1. Master Mermaid Class Diagram

```mermaid
classDiagram
    direction TB

    %% =====================================================================
    %% INTERFACES (DECOUPLED CONTRACTS)
    %% =====================================================================
    class IDamageable {
        <<interface>>
        +float CurrentHealth
        +float MaxHealth
        +bool IsDead
        +TakeDamage(float amount, Vector3 hitPoint)
        +ReceiveDamage(in DamageInfo info) DamageResult
        +ApplyStatusEffect(in StatusEffectInfo effect)
    }

    class IInteractable {
        <<interface>>
        +string InteractionPrompt
        +CanInteract(GameObject interactor) bool
        +Interact(GameObject interactor)
    }

    class IParryableAttacker {
        <<interface>>
        +OnParried(GameObject defender, float staggerDamage, float stunDuration)
    }

    class IShockwavePushable {
        <<interface>>
        +OnShockwaveHit(Vector3 epicentre, float pushDist, float interruptDur, float bossStagger)
    }

    class IMeleeArchetypeModule {
        <<interface>>
        +ModifyComboStep(int stepIndex, ref MeleeStepRuntimeParams p)
        +OnPerfectParry(...)
        +OnPerfectDodge(...)
    }

    class IPlayerState {
        <<interface>>
        +PlayerStateType StateType
        +OnEnter()
        +OnExit()
    }

    %% =====================================================================
    %% PILLAR 1: COMBAT, PLAYER & ENEMY AI (INHERITANCE + FSM)
    %% =====================================================================
    class EnemyController {
        #float maxHealth
        #float moveSpeed
        #bool isEliteOrBoss
        +NavMeshAgent Agent
        +EnemyState CurrentState
        +TakeDamage(float, Vector3)
        +ReceiveDamage(in DamageInfo) DamageResult
        +ApplyStatusEffect(in StatusEffectInfo)
        +SnapToNavMeshImmediate(float) bool
        #ComputeIncomingDamageMultiplier(in DamageInfo)* float
        #OnStatusEffectApplied(in StatusEffectInfo)*
        #OnEnterEnragedPhase()*
    }

    class BossEnemyController {
        -float unbrokenArmorMultiplier
        -float stunnedVulnerabilityMultiplier
        #ComputeIncomingDamageMultiplier(in DamageInfo) float
        #OnEnterEnragedPhase()
    }

    class MinionEnemyController {
        -float burningDamageAmplifier
        #ComputeIncomingDamageMultiplier(in DamageInfo) float
    }

    EnemyController <|-- BossEnemyController
    EnemyController <|-- MinionEnemyController
    IDamageable <|.. EnemyController
    IParryableAttacker <|.. EnemyController
    IShockwavePushable <|.. EnemyController

    class EnemyState {
        <<abstract>>
        #EnemyController enemy
        +Enter()*
        +Tick()*
        +Exit()*
    }
    class IdleState
    class ChaseState
    class OrbitWaitState
    class AttackState
    class ReturnState
    class PatrolState

    EnemyState <|-- IdleState
    EnemyState <|-- ChaseState
    EnemyState <|-- OrbitWaitState
    EnemyState <|-- AttackState
    EnemyState <|-- ReturnState
    EnemyState <|-- PatrolState
    EnemyController o-- EnemyState : FSM

    class PlayerHealth {
        +float CurrentHealth
        +float MaxHealth
        +bool IsDead
        +event OnHealthChanged
        +event OnCurrencyChanged
        +ReceiveDamage(in DamageInfo) DamageResult
        +ApplyStatusEffect(in StatusEffectInfo)
        +ApplyTemporarySpeedBuff(float, float)
    }
    class PlayerMovement {
        +bool IsDodging
        +bool IsInvincible
        +TryPerformDodge() bool
        +StartCombatDisplacement(Vector3, float, float)
        +WarpToPositionAndLookAt(Vector3, Vector3)
    }
    class PlayerCombat {
        +MeleeComboExecutor
        +CombatBeamExecutor
        +CombatAreaSkillExecutor
        +ResetSkillCooldown()
    }
    class PlayerDefenseController {
        +TryHandleIncomingHit(in DamageInfo) DamageResult
        +TriggerAntiGankShockwave()
    }
    class MeleeComboExecutor {
        +ApplyCharacterProfiles(MeleeCombatProfile_SO, MeleeArchetypeModule_SO, Color)
        +TryTriggerNextComboStep() bool
    }
    class PlayerStateMachine {
        +PlayerStateType CurrentState
        +TryTransitionTo(PlayerStateType) bool
    }
    class PlayerInputReader {
        +Vector2 MoveInput
        +event OnDodgePressed
        +event OnGuardStateChanged
    }
    class PlayerStamina {
        +HasEnoughStamina(float) bool
        +TryConsumeStamina(float) bool
        +RestoreFullStamina()
    }

    IDamageable <|.. PlayerHealth
    PlayerStateMachine ..> IPlayerState
    PlayerHealth --> PlayerDefenseController : routes hits
    PlayerHealth --> PlayerMovement : speed/status
    PlayerCombat --> MeleeComboExecutor
    MeleeComboExecutor --> IMeleeArchetypeModule

    %% =====================================================================
    %% PILLAR 2: DATA-DRIVEN SCRIPTABLEOBJECTS & WORLD GIMMICKS
    %% =====================================================================
    class ItemSO {
        <<abstract ScriptableObject>>
        -string itemID
        -string displayName
        -Sprite icon
        -int maxStack
        +ApplyEffect(GameObject user)* bool
    }
    class BuffPotionSO {
        -float healHealthPercent
        -bool restoreFullStamina
        -float speedBoostMultiplier
        +ApplyEffect(GameObject user) bool
    }
    class KeyItemSO {
        -string keyCodeId
        -string liminalClueText
        +ApplyEffect(GameObject user) bool
    }
    ItemSO <|-- BuffPotionSO
    ItemSO <|-- KeyItemSO

    class MeleeArchetypeModule_SO {
        <<abstract ScriptableObject>>
        +string moduleDisplayName
        +CreateRuntimeInstance()* IMeleeArchetypeModule
    }
    class StrikerModule_SO
    class HeavyBruiserModule_SO
    class ParrySpecialistModule_SO
    MeleeArchetypeModule_SO <|-- StrikerModule_SO
    MeleeArchetypeModule_SO <|-- HeavyBruiserModule_SO
    MeleeArchetypeModule_SO <|-- ParrySpecialistModule_SO

    class CharacterData_SO {
        <<ScriptableObject>>
        +string characterID
        +MeleeCombatProfile_SO meleeProfile
        +DefenseProfile_SO defenseProfile
        +MeleeArchetypeModule_SO meleeArchetypeModule
        +AnimVFXLibrary_SO vfxLibrary
    }
    class CharacterRoster_SO {
        <<ScriptableObject>>
        +CharacterData_SO[] characters
    }
    class StageData_SO {
        <<ScriptableObject>>
        +StageWaveInfo[] waves
        +DialogueData_SO preStageDialogue
        +DialogueData_SO postStageDialogue
    }
    class DialogueData_SO {
        <<ScriptableObject>>
        +List~DialogueLine~ lines
    }
    class AudioLibrary_SO {
        <<ScriptableObject>>
        +List~SceneBGMConfig~ sceneBgmConfigs
        +List~SFXCueEntry~ sfxCues
    }
    CharacterRoster_SO o-- CharacterData_SO
    CharacterData_SO --> MeleeArchetypeModule_SO

    class PlayerInteractor {
        +IInteractable CurrentInteractable
        +event OnInteractableFocusChanged
    }
    class LockedDoor {
        -string requiredKeyId
        +Interact(GameObject)
    }
    class CheckpointShrine {
        +Interact(GameObject)
    }
    class LiminalCluePickup {
        -ItemSO itemAsset
        +Interact(GameObject)
    }
    class SpikeTrap {
        -float trapDamage
        -StatusEffectType statusEffect
    }
    IInteractable <|.. LockedDoor
    IInteractable <|.. CheckpointShrine
    IInteractable <|.. LiminalCluePickup
    PlayerInteractor --> IInteractable
    LiminalCluePickup --> ItemSO
    SpikeTrap ..> IDamageable : damages + Slow/Burn

    class ShibuyaArenaColliderSetup {
        +ApplyArenaColliders()
        +EnsureAndBuildNavMesh()
    }
    class ArenaPlayableBounds {
        +static ArenaPlayableBounds ActiveBounds
        +ClampPositionXZ(Vector3, out bool) Vector3
    }
    class StagePlayerSpawner {
        +static GameObject CurrentPlayer
        +event OnPlayerSpawnedAndReady
        +SpawnSelectedPlayerForCurrentStage() GameObject
    }

    %% =====================================================================
    %% PILLAR 3: SINGLETONS, INVENTORY, UI/UX, AUDIO & SAVE SYSTEM
    %% =====================================================================
    class GameProgressionManager {
        <<Singleton DontDestroyOnLoad>>
        +static GameProgressionManager Instance
        +static bool IsSandboxModeActive
        +int StarDust
        +int ShatteredCore
        +SaveToPrefs()
        +LoadFromPrefs()
        +MarkCurrentStageCleared()
    }
    class AudioManager {
        <<Singleton DontDestroyOnLoad>>
        +static AudioManager Instance
        +PlaySFX(string key, Vector3 pos)
        +PlayUI(string key)
        +EnterBossMusic()
    }
    class CursorFocusService {
        <<Singleton DontDestroyOnLoad>>
        +static bool IsGameplayInputAllowed
        +static bool ShouldLockCursor
        +SetPauseState(bool)
        +SetFreeCamState(bool)
    }
    class PersistentPlayerCameraRig {
        <<Singleton DontDestroyOnLoad>>
        +static PersistentPlayerCameraRig Instance
        +BindToPlayer(Transform)
    }
    class UniversalVFXManager {
        <<Singleton ObjectPool>>
        +SpawnVFX(...)
        +SpawnProjectile(...)
    }
    class EnemyAttackDirector {
        <<Singleton>>
        +RequestAttackToken(EnemyController) bool
    }
    class BattleHUD {
        <<Scene Singleton>>
        +static BattleHUD Instance
        +ShowVictoryScreen()
        +SetHudVisibilityForRecording(bool)
    }
    class VNManager {
        <<Scene Singleton>>
        +static VNManager Instance
        +StartDialogue(DialogueData_SO, Action)
    }
    class PlayerInventory {
        +IReadOnlyList~InventorySlot~ Slots
        +event OnInventoryChanged
        +AddItem(ItemSO, int) bool
        +UseItem(int) bool
        +HasKeyCode(string) bool
    }
    class InventoryQuickBarUI {
        +BindToPlayer(GameObject)
        +TryUseSlot(int)
    }
    class ShowcaseSandboxController {
        <<Dev-Only Singleton Partial>>
        +static bool IsSandboxModeActive
        +ToggleZoneARingVisualizer()
        +SpawnAllFiveLanesSimultaneously()
        +SetBossEnragedLighting(bool)
    }

    PlayerInventory o-- ItemSO
    InventoryQuickBarUI --> PlayerInventory : observes OnInventoryChanged
    LockedDoor --> PlayerInventory : checks KeyItemSO
    CheckpointShrine --> GameProgressionManager : SaveToPrefs
    AudioManager --> AudioLibrary_SO
    StagePlayerSpawner --> CharacterRoster_SO
    StagePlayerSpawner --> PersistentPlayerCameraRig
    BattleHUD --> GameProgressionManager
    BattleHUD --> AudioManager
    ShowcaseSandboxController ..> GameProgressionManager : locks saves
    ShowcaseSandboxController ..> BattleHUD : preview + Clean HUD
    ShowcaseSandboxController ..> VNManager : Beat 1 clue preview
```

---

## 2. Rubric Pattern-to-Script Reference Matrix

| Design Pattern / Rubric Requirement | Primary Implementation Files |
| :--- | :--- |
| **OOP Inheritance & Polymorphism** | `EnemyController` → `BossEnemyController`, `MinionEnemyController` · `ItemSO` → `BuffPotionSO`, `KeyItemSO` · `MeleeArchetypeModule_SO` → `StrikerModule_SO`, `HeavyBruiserModule_SO`, `ParrySpecialistModule_SO` · `EnemyState` → 6 concrete states |
| **Encapsulation** | `[SerializeField] private` fields + read-only properties (`CurrentHealth`, `Slots`, `ItemID`, `ActiveBounds`) across all MonoBehaviours & SOs |
| **Interfaces** | `IDamageable` (damage + `StatusEffectInfo` Slow/Burn), `IInteractable`, `IParryableAttacker`, `IShockwavePushable`, `IMeleeArchetypeModule`, `IPlayerState` |
| **ScriptableObjects (Data-Driven)** | `ItemSO` (`BuffPotionSO`, `KeyItemSO`), `CharacterData_SO`, `CharacterRoster_SO`, `MeleeCombatProfile_SO`, `DefenseProfile_SO`, `MeleeArchetypeModule_SO`, `CombatSkillPattern_SO`, `StageData_SO`, `DialogueData_SO`, `AudioLibrary_SO`, `AnimVFXLibrary_SO` |
| **State Pattern (FSM)** | `EnemyStateMachine.cs` (`IdleState`, `ChaseState`, `OrbitWaitState`, `AttackState`, `ReturnState`, `PatrolState`) & `PlayerStateMachine.cs` |
| **Singleton Pattern** | `GameProgressionManager`, `AudioManager`, `CursorFocusService`, `PersistentPlayerCameraRig`, `UniversalVFXManager`, `EnemyAttackDirector`, `HitStopManager`, `BattleHUD`, `VNManager`, `ShowcaseSandboxController` |
| **Object Pooling & Zero-GC** | `UniversalVFXManager` / `PooledVFXInstance`, `AudioManager` / `PooledSFXSource`, `BattleHUD` floating text pool, `Physics.*NonAlloc` everywhere |
