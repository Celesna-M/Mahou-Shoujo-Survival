using UnityEngine;

/// <summary>
/// DataSystem: Central Character Roster & Spawning Registry (Single Source of Truth).
/// Place at Assets/_Project/Resources/DefaultCharacterRoster.asset so StagePlayerSpawner can
/// resolve ANY selected character (or Editor direct-play fallback) in ANY combat scene without
/// hardcoding players or prefabs into scene hierarchies.
/// </summary>
[CreateAssetMenu(fileName = "DefaultCharacterRoster", menuName = "StellaClash/Data/Character Roster", order = 2)]
public class CharacterRoster_SO : ScriptableObject
{
    public const string DefaultResourcePath = "DefaultCharacterRoster";

    [Header("1. Playable Character Roster (Ordered by Lobby Slot Index)")]
    [Tooltip("Slot 0 = HIKARI, Slot 1 = HARU, etc. Matches LobbyManager character card order.")]
    public CharacterData_SO[] characters;

    [Header("2. Universal Player Shell & Camera Rig Fallbacks")]
    [Tooltip("Base Player_Root shell prefab used when a CharacterData_SO.characterPrefab is a pure 3D visual model (no PlayerMovement/CharacterController).")]
    public GameObject defaultPlayerShellPrefab;

    [Tooltip("Persistent camera rig prefab (cM.prefab) auto-instantiated if entering a combat scene directly in Editor without MainMenu/Lobby.")]
    public GameObject persistentCameraRigPrefab;

    private static CharacterRoster_SO cachedDefaultRoster;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cachedDefaultRoster = null;
    }

    public static CharacterRoster_SO LoadDefault()
    {
        if (cachedDefaultRoster == null)
        {
            cachedDefaultRoster = Resources.Load<CharacterRoster_SO>(DefaultResourcePath);
        }
        return cachedDefaultRoster;
    }

    /// <summary>
    /// Resolves a CharacterData_SO by exact characterID first, then by slot index, then first valid entry.
    /// </summary>
    public CharacterData_SO ResolveCharacter(int slotIndex, string characterId = null)
    {
        if (characters == null || characters.Length == 0) return null;

        if (!string.IsNullOrWhiteSpace(characterId))
        {
            for (int i = 0; i < characters.Length; i++)
            {
                CharacterData_SO entry = characters[i];
                if (entry != null && string.Equals(entry.characterID, characterId, System.StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }
        }

        if (slotIndex >= 0 && slotIndex < characters.Length && characters[slotIndex] != null)
        {
            return characters[slotIndex];
        }

        for (int i = 0; i < characters.Length; i++)
        {
            if (characters[i] != null) return characters[i];
        }

        return null;
    }
}
