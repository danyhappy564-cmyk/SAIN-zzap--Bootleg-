using SAINServerMod.Services;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Spt.Mod;

namespace SAINServerMod.OnLoad;

[Injectable(TypePriority = OnLoadOrder.Preload + 5)]
public sealed class PreSptLoad(ConfigService configService, IReadOnlyList<SptMod> mods) : IOnLoad
{
    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        SeasonBackport.Detect(mods);
        await configService.LoadAsync();
    }
}
