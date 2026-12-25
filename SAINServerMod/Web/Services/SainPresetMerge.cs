using System.Text.Json.Nodes;
using SAIN.Preset.Shared.Preset;
using SAINServerMod.Utils;

namespace SAINServerMod.Web.Services;

/// <summary>
/// The page and the game (F6) each save a whole preset. When the file changed after the page opened it, saving the page's copy as it is
/// would drop what was saved in between - so only the values edited on the page are put on top of the newer file.
/// </summary>
public static class SainPresetMerge
{
    /// <param name="opened">The preset as the page opened it.</param>
    /// <param name="edited">The page's working copy.</param>
    /// <param name="newer">What the file holds now.</param>
    public static SAINPresetBundle Merge(SAINPresetBundle opened, SAINPresetBundle edited, SAINPresetBundle newer)
    {
        var result = Tree(newer);
        Apply(Tree(opened), Tree(edited), result);
        return SAINJsonUtil.Deserialize<SAINPresetBundle>(result.ToJsonString())!;
    }

    private static JsonObject Tree(SAINPresetBundle bundle) => JsonNode.Parse(SAINJsonUtil.Serialize(bundle))!.AsObject();

    private static void Apply(JsonObject opened, JsonObject edited, JsonObject result)
    {
        foreach (string key in opened.Select(x => x.Key).Union(edited.Select(x => x.Key)).ToList())
        {
            JsonNode? before = opened[key];
            JsonNode? after = edited[key];
            if (JsonNode.DeepEquals(before, after) && opened.ContainsKey(key) == edited.ContainsKey(key))
            {
                continue;
            }
            // Lists have no stable key to match their items by: an edited list is taken whole.
            if (before is JsonObject a && after is JsonObject b && result[key] is JsonObject target)
            {
                Apply(a, b, target);
            }
            else if (edited.ContainsKey(key))
            {
                result[key] = after?.DeepClone();
            }
            else
            {
                result.Remove(key);
            }
        }
    }
}
