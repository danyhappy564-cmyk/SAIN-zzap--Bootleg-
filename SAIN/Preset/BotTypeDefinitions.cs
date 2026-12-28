using System;
using System.Collections.Generic;
using EFT;
using Newtonsoft.Json;
using SAIN.Extensions;
using SAIN.Preset.Server;
using SAIN.Preset.Shared.BotSettings;

namespace SAIN.Preset;

public sealed class BotType
{
    public string Name;
    public string Description;
    public string Section;
    public WildSpawnType WildSpawnType;
    public List<string> BrainsToApply;
    public List<string> LayersToRemove;
    public string BaseBrain;
    public int CombatLayerPriority;
    public List<string> FactionLayers;

    private string _shownKo, _shownEn;

    // SAIN's own name for the type: the game's enum has none for types another mod adds (86 to 88 would show as numbers).
    public string TypeName => ((SAIN.Preset.Shared.Enums.ESainWildSpawnType)(int)WildSpawnType).ToString();

    /// <summary>The name to put on screen (Korean or English). Name stays the English key.</summary>
    public string Shown => SAIN.Editor.EditorText.Korean
        ? _shownKo ??= SAIN.Editor.BotNames.Show(TypeName, Name, true)
        : _shownEn ??= SAIN.Editor.BotNames.Show(TypeName, Name, false);
}

public class BotTypeDefinitions
{
    public static Dictionary<WildSpawnType, BotType> BotTypes { get; private set; } = [];
    public static List<BotType> BotTypesList { get; private set; }
    public static List<string> BotTypesNames { get; private set; } = [];

    // zzap (2026-10-23): bot types other mods registered through the server interop (Black Division, RUAF, UNTAR...).
    // Only those carry brain info - the same test ApplyModdedBotLayers uses.
    private static readonly HashSet<WildSpawnType> _moddedTypes = [];

    public static bool IsModded(WildSpawnType type) => _moddedTypes.Contains(type);

    static BotTypeDefinitions()
    {
        BotTypesList = ImportBotTypes();

        for (int i = 0; i < BotTypesList.Count; i++)
        {
            BotType botType = BotTypesList[i];
            WildSpawnType wildSpawn = botType.WildSpawnType;

            if (BotTypes.ContainsKey(wildSpawn))
            {
                continue;
            }

            BotTypesNames.Add(botType.Name);
            BotTypes.Add(wildSpawn, botType);

            if ((botType.BrainsToApply != null && botType.BrainsToApply.Count > 0) || !string.IsNullOrEmpty(botType.BaseBrain))
            {
                _moddedTypes.Add(wildSpawn);
            }
        }
    }

    public static List<BotType> ImportBotTypes()
    {
        try
        {
            string json = ServerDataClient.GetBotTypes();

            if (!string.IsNullOrEmpty(json))
            {
                var shared = JsonConvert.DeserializeObject<List<BotTypeInfo>>(json);
                if (shared != null && shared.Count > 0)
                {
                    return ToBotTypes(shared);
                }
            }

            Logger.LogError("[SAIN] Server returned no bot-type registry; SAIN cannot run without the server mod!");
        }
        catch (Exception ex)
        {
            Logger.LogError($"[SAIN] Failed to import bot types from server: {ex.Message}");
        }

        return [];
    }

    private static List<BotType> ToBotTypes(List<BotTypeInfo> shared)
    {
        var list = new List<BotType>(shared.Count);

        foreach (BotTypeInfo info in shared)
        {
            list.Add(
                new BotType
                {
                    Name = info.Name,
                    Description = info.Description,
                    Section = info.Section,
                    WildSpawnType = info.WildSpawnType.ToEft(),
                    BrainsToApply = info.BrainsToApply,
                    LayersToRemove = info.LayersToRemove,
                    BaseBrain = info.BaseBrain,
                    CombatLayerPriority = info.CombatLayerPriority,
                    FactionLayers = info.FactionLayers,
                }
            );
        }

        return list;
    }
}
