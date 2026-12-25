using System.Security.Cryptography;

namespace SAINServerMod.Web.Services;

/// <summary>
/// Links to the stylesheet and script with a version taken from the file itself, so an updated one is fetched instead of the browser's
/// cached copy. Hashing the file rather than the build also catches an update of that file alone.
/// </summary>
public static class SainAssets
{
    public static readonly string CssUrl = "/SAIN/css/sain.css?v=" + Version("css", "sain.css");
    public static readonly string UiScriptUrl = "/SAIN/js/sain-ui.js?v=" + Version("js", "sain-ui.js");

    private static string Version(params string[] file)
    {
        try
        {
            string folder = Path.GetDirectoryName(typeof(SainAssets).Assembly.Location) ?? string.Empty;
            byte[] content = File.ReadAllBytes(Path.Combine([folder, "wwwroot", .. file]));
            return Convert.ToHexString(SHA1.HashData(content))[..8].ToLowerInvariant();
        }
        catch
        {
            return typeof(SainAssets).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..8];
        }
    }
}
