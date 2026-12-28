using System.Net;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor.Services;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.Preset;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.Preset.Shared.Personalities.BasePersonality;
using SAINServerMod.Generation;
using SAINServerMod.Generators;
using SAINServerMod.Services;
using SAINServerMod.Utils;
using SAINServerMod.Web.Components;
using SAINServerMod.Web.Services;

// Isolated static component rendering. No HTTP listener, SPT startup or game API is used.
var services=new ServiceCollection();
services.AddLogging(); services.AddMudServices();
services.AddSingleton<IJSRuntime,JsStub>(); services.AddSingleton<NavigationManager,NavigationStub>();
services.AddSingleton(new PresetGenerationService(null!,null!,null!,null!,null!));
// Missing raid records exercise the editor's fallback; the boundary has no disk/API connection.
services.AddSingleton((ClientDataStorageService)RuntimeHelpers.GetUninitializedObject(typeof(ClientDataStorageService)));
await using var provider=services.BuildServiceProvider();
await using var renderer=new HtmlRenderer(provider,provider.GetRequiredService<ILoggerFactory>());
int count=0;
string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
string outDir=Path.GetFullPath(Path.Combine(root,"artifacts/mockup-match/render")); Directory.CreateDirectory(outDir);
SAINPresetBundle Read(string name)=>SAINJsonUtil.Deserialize<SAINPresetBundle>(File.ReadAllText(Path.Combine(root,"SAINServerMod/Presets",name+".json")))!;
async Task<string> Render<T>(string name,Dictionary<string,object?> args) where T:IComponent
{
    string html=await renderer.Dispatcher.InvokeAsync(async()=>
    {
        var component=await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(args));
        return component.ToHtmlString();
    });
    await File.WriteAllTextAsync(Path.Combine(outDir,name+".html"),html);
    return WebUtility.HtmlDecode(html);
}
void Check(bool condition,string message) { if(!condition) throw new InvalidOperationException(message); count++; Console.WriteLine("PASS "+message); }
var easy=Read("zzap 쉬움"); var normal=Read("zzap 보통"); var hard=Read("zzap");
IReadOnlyList<(string Name,SAINPresetBundle Bundle)> refs=new[]{("zzap 쉬움",easy),("zzap 보통",normal),("zzap",hard)};
foreach(var mode in new[]{"sain","perbot","global","fixed"})
{
    var bundle=Read("zzap 쉬움");
    var role=mode=="fixed"?ESainWildSpawnType.bossZryachiy:ESainWildSpawnType.assault;
    var group=bundle.BotSettings[role]; bundle.BotSettings=new(){{role,group}};
    group.UseVanillaAI=mode=="perbot"; bundle.GlobalSettings.General.VanillaBots.VanillaScavs=mode=="global";
    var html=await Render<BotSettingsEditor>("bot-"+mode,new(){{"Bundle",bundle},{"Original",Read("zzap 쉬움")},{"References",refs},{"Zzap",hard}});
    Check(html.Split("</aside>")[0].Split("class=\"sain-bot-item ").Length==2,mode+" opens the group of the chosen bot");
    Check(html.Contains("사용할 AI"),mode+" can open bot panel and AI controls");
    Check(html.Contains("Ctrl+클릭") && html.Contains("봇 고르기"),mode+" selection hints and chooser heading render");
    Check(html.Contains("쉬움</b><small>여유롭게"),mode+" difficulty name and mockup subtitle render");
    bool disabled=html.Contains("<fieldset disabled");
    Check(disabled==(mode!="sain"),mode+" effective SAIN edit lock");
    if(mode=="global") Check(html.Contains("바닐라 · 전역 우선"),"global priority explanation");
    if(mode=="fixed") Check(html.Contains("바닐라 · 고정"),"Zryachiy fixed vanilla explanation");
    // 2026-11-04: the personality pick moved to its own tab; the page opens on Quick and lists every tab.
    Check(html.Contains(">빠른 설정") && html.Contains(">성격") && html.Contains(">전술 (ZZAP)") && html.Contains(">맵별 보정") && html.Contains(">고급 · 숫자로 직접"),mode+" bot settings tabs render");
    Check(!html.Contains("생성할 때 균등 무작위"),mode+" personality pick is on its own tab");
}
// The settings pages (2026-12-26): one component, headings and names from SettingsMenu.
Task<string> Browse(string file,string page,string? group=null,string? search=null,bool developer=false)=>Render<SettingsBrowser>(file,new(){{"Target",easy.GlobalSettings},{"Baseline",hard.GlobalSettings},{"Page",page},{"Group",group},{"Search",search},{"ShowDeveloper",developer}});
int Rows(string html)=>html.Split("data-path=\"").Length-1;
foreach(var g in SettingsMenu.Groups)
{
    if(g.Id=="advmove") continue;
    var page=await Browse("menu-"+g.Page+"-"+g.Id,g.Page,g.Id);
    Check(page.Contains(g.Name(true))&&Rows(page)>0,g.Page+"/"+g.Id+" lists its settings");
}
var tacticsHtml=await Browse("menu-tactics",SettingsMenu.PageTactics);
Check(tacticsHtml.Contains("한눈에 켜고 끄기")&&tacticsHtml.Contains("QEQE 기울이기 사격")&&tacticsHtml.Contains("다이아몬드 스텝"),"tactics page starts with the plain switches");
var foundHtml=await Browse("find-ko",SettingsMenu.PageGlobal,search:"수류탄");
Check(Rows(foundHtml)>0,"settings search finds a Korean word");
Check(Rows(await Browse("find-none",SettingsMenu.PageGlobal,search:"없는낱말"))==0,"settings search says when nothing matches");
Check(!(await Browse("find-sim",SettingsMenu.PageGlobal,search:"시뮬")).Contains("page=developer")&&(await Browse("find-sim-dev",SettingsMenu.PageGlobal,search:"시뮬",developer:true)).Contains("page=developer"),"developer settings are found only with the developer menu on");
// Quick settings: what the page calls "zzap" has to be what the zzap file holds, and a value has to read back as written.
var zzapView=SainPresetEditService.View(Read("zzap"));
foreach(var q in QuickSettings.All.Where(q=>q.Kind==QuickKind.Number))
{
    float before=q.Get(zzapView);
    Check(Math.Abs(before-q.ZzapValue)<0.011f,$"quick {q.Id}: zzap is {before}, the page says {q.ZzapValue}");
    foreach(float target in new[]{q.Min,(q.Min+q.Max)/2f,q.Max})
    {
        q.Set(zzapView,target); float got=q.Get(zzapView);
        Check(Math.Abs(got-target)<=Math.Max(q.Step,0.011f),$"quick {q.Id}: wrote {target}, reads {got}");
    }
    q.Set(zzapView,before);
}
var botGroups=easy.BotSettings.Values.Take(2).ToList();
var botZzapHtml=await Render<BotZzapPanel>("bot-zzap",new(){{"Groups",botGroups},{"Global",easy.GlobalSettings}});
Check(botZzapHtml.Contains("전역 따름")&&botZzapHtml.Contains("근접전 zzap 행동 전체"),"per-bot ZZAP switches render");
var botMapsHtml=await Render<BotMapsPanel>("bot-maps",new(){{"Groups",botGroups},{"Global",easy.GlobalSettings}});
Check(botMapsHtml.Contains("연구소")&&botMapsHtml.Contains("청각 거리")&&botMapsHtml.Contains("모든 맵")&&!botMapsHtml.Contains("전역 이 맵"),"per-map panel renders");
var allMapsHtml=await Browse("menu-global-maps-all",SettingsMenu.PageGlobal,"maps");
Check(allMapsHtml.Split("aria-pressed=").Length-1==BotMapModifiers.Maps.Length+1&&Rows(allMapsHtml)==BotMapModifiers.Fields.Length,"global per-map page has every map and every value once");
foreach(string tabbed in new[]{SettingsMenu.PageGlobal,SettingsMenu.PageTactics})
{
    var html=await Browse("tabs-"+tabbed,tabbed);
    Check(SettingsMenu.TopicsOn(tabbed).All(t=>html.Contains(">"+t.Name(true)+"</a>")),tabbed+" page shows its tabs");
}
Check((await Browse("help-details",SettingsMenu.PageGlobal,"look")).Contains("<summary>자세히</summary>"),"long help is folded behind Details");
var guideHtml=await Render<BotSettingsGuide>("guide-ko",new());
Check(guideHtml.Contains("처음이라면 여기부터")&&guideHtml.Contains("닫기")&&guideHtml.Contains("3단계 안내"),"page-level guide includes first-use text, dismiss and help actions");
var personalityHtml=await Render<PersonalityEditor>("personality",new(){{"Bundle",easy},{"Original",normal}});
Check(personalityHtml.Contains("기본값으로")&&!personalityHtml.Contains("수치 −10%")&&!personalityHtml.Contains("수치 +10%"),"personality toolbar contains only the defaults action");
var gearHtml=await Render<GearStealthEditor>("gear",new(){{"Bundle",easy},{"Original",normal}});
Check(gearHtml.Contains("검색 결과 선택")&&gearHtml.Contains("소음 설정은 아닙니다"),"gear batch controls and correct visibility explanation render");
var quickReferences = new (string Name,object Target)[]{("zzap",hard.GlobalSettings.Difficulty),("zzap 쉬움",easy.GlobalSettings.Difficulty),("zzap 보통",normal.GlobalSettings.Difficulty)};
var quickHtml=await Render<QuickObjectEditor>("quick-reference",new(){{"Target",easy.GlobalSettings.Difficulty},{"Original",normal.GlobalSettings.Difficulty},{"Defaults",easy.GlobalSettings.Difficulty},{"References",quickReferences}});
Check(quickHtml.Contains("비교 기준")&&quickHtml.Contains("sain-diffslider")&&quickHtml.Contains("class=\"r\""),"quick rows render preset reference selector and reference tick");
Check(quickHtml.Contains("기본값으로")&&!quickHtml.Contains("수치 −10%")&&!quickHtml.Contains("수치 +10%"),"quick toolbar removes both percentage actions");
WebText.Korean=false;
var englishHtml=await Render<QuickObjectEditor>("quick-reference-en",new(){{"Target",easy.GlobalSettings.Difficulty},{"Original",normal.GlobalSettings.Difficulty},{"Defaults",easy.GlobalSettings.Difficulty},{"References",quickReferences}});
Check(englishHtml.Contains("Compare with")&&englishHtml.Contains("Defaults")&&!englishHtml.Contains("기본값으로"),"English quick toolbar and reference labels render in English");
WebText.Korean=true;
var protectedService=(PresetService)RuntimeHelpers.GetUninitializedObject(typeof(PresetService));
foreach(var card in QuickSettings.ZzapPresets)
{
    bool rejected=false;try{await protectedService.SaveCustomAsync(card.Name,"{}");}catch(InvalidOperationException){rejected=true;}
    Check(rejected,card.Name+" server low-level write protection");
}
// Exercise the real server generator, with an empty offline bot database and registered role metadata.
var generation=new PresetGenerationService(new SPTarkov.Server.Core.Models.Spt.Tables.BotTable {Types=new(),Base=null!,Core=null!},null!,null!,null!,null!);
var registered=(List<SAIN.Preset.Shared.BotSettings.BotTypeInfo>)typeof(PresetGenerationService).GetField("_registered",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(generation)!;
foreach(int id in new[]{848420,848421,848422,848423,848424,848426}) registered.Add(new("offline "+id,(ESainWildSpawnType)id,.5f));
var generated=generation.Generate(SAINDifficulty.hard,"offline defaults","");
foreach(int id in new[]{848420,848421,848422,848423,848424,848426})
{
    var expected=id==848424?new[]{EPersonality.GigaChad}:new[]{EPersonality.Chad,EPersonality.GigaChad};
    Check(generated.BotSettings[(ESainWildSpawnType)id].Settings.Values.All(v=>BotPersonalityPool.Candidates((ESainWildSpawnType)id,v.Mind).SequenceEqual(expected)),"real server defaults for Black Division role "+id);
}
// Every bot type the game knows has to be listed, or be on the fixed list of types SAIN leaves alone: a type that is in neither
// spawns with "does not exist in SAINSettings Dictionary" and fights on half a brain (SPT raid 2026-12-22, 14 types).
var listed=generation.AllBotTypes().ToDictionary(t=>t.WildSpawnType);
var noBots=new[]{ESainWildSpawnType.test,ESainWildSpawnType.bossTest,ESainWildSpawnType.followerTest,ESainWildSpawnType.spiritSpring,ESainWildSpawnType.spiritWinter,
    // Unlisted long before this check (season event types, they use the fallback settings).
    ESainWildSpawnType.arenaFighter,ESainWildSpawnType.sectactPriestEvent,ESainWildSpawnType.skier,ESainWildSpawnType.sectantPredvestnik,ESainWildSpawnType.sectantPrizrak,ESainWildSpawnType.sectantOni};
var unnamed=listed.Keys.Where(k=>Enum.IsDefined(k)&&!SAIN.Editor.BotNames.HasKorean(k.ToString())).ToList();
Check(unnamed.Count==0,"bot types without a Korean name: "+string.Join(", ",unnamed));
Check(SAIN.Editor.BotNames.Matches("bossScourgeEventLab","Scourge","스커지")&&SAIN.Editor.BotNames.Matches("bossScourgeEventLab","Scourge","scour")&&!SAIN.Editor.BotNames.Matches("bossKilla","Killa","스커지"),"bots are found by Korean and English name");
var lost=Enum.GetValues<ESainWildSpawnType>().Where(r=>!listed.ContainsKey(r)&&!DefaultBotTypes.StrictExclusionList.Contains(r)&&!noBots.Contains(r)).ToList();
Check(lost.Count==0,"bot types SAIN doesn't know: "+string.Join(", ",lost));
foreach(var type in listed.Values.Where(t=>t.FactionLayers!=null||t.CombatLayerPriority>0))
    Check(type.BrainsToApply is {Count:>0},type.Name+" has layer settings but no brain");
Check(listed.Values.Where(t=>t.FactionLayers is {Count:>0}).Select(t=>t.WildSpawnType).ToHashSet().SetEquals(listed.Keys.Where(RoleFactions.HasFactionLayers)),"the 'SAIN takes over' choice and the unit layer lists name different types");
foreach(var role in Enum.GetValues<ESainWildSpawnType>().Where(RoleFactions.IsFactionSoldier))
{
    Check(listed.TryGetValue(role,out var type)&&type.BrainsToApply is {Count:>0},role+" is a faction soldier without a brain entry");
    Check(generated.BotSettings[role].UseVanillaAI==RoleFactions.StartsOnGameAI(role),role+" starts on the wrong AI");
}
// SeasonBackport's bosses: never on SAIN, and only listed when that mod is installed.
var season=new[]{ESainWildSpawnType.bossPovadyr,ESainWildSpawnType.followerPovadyr,ESainWildSpawnType.followerPovadyrPhantom};
Check(season.All(r=>DefaultBotTypes.StrictExclusionList.Contains(r)&&DefaultBotTypes.ListedFixedVanilla.Contains(r))&&!season.Any(listed.ContainsKey),"season bosses stay off SAIN and are not listed without the mod");
SAINServerMod.Services.SeasonBackport.Installed=true;
Check(season.All(r=>generation.AllBotTypes().Count(t=>t.WildSpawnType==r)==1)&&!DefaultBotTypes.All().Any(t=>season.Contains(t.WildSpawnType)),"season bosses are listed once with the mod, and stay out of the personality lists");
SAINServerMod.Services.SeasonBackport.Installed=false;
// A string parameter written as Name="_field" passes the text "_field", not the value: the settings search and the
// "Compare with" bar were broken that way. Every component's string parameters are checked in the .razor sources.
var stringParameters=typeof(SettingsBrowser).Assembly.GetTypes().Where(t=>typeof(IComponent).IsAssignableFrom(t))
    .ToDictionary(t=>t.FullName!,t=>(t.Name,Names:t.GetProperties().Where(p=>p.PropertyType==typeof(string)&&p.IsDefined(typeof(ParameterAttribute),false)).Select(p=>p.Name).ToArray())).Values.Where(t=>t.Names.Length>0).ToArray();
var literals=new List<string>();
foreach(string file in Directory.GetFiles(Path.Combine(root,"SAINServerMod/Web"),"*.razor",SearchOption.AllDirectories))
{
    string source=File.ReadAllText(file);
    foreach(var (component,names) in stringParameters)
        foreach(System.Text.RegularExpressions.Match tag in System.Text.RegularExpressions.Regex.Matches(source,"<"+component+"\\b(?:[^\"<>]|\"[^\"]*\")*>"))
            foreach(string name in names)
                if(System.Text.RegularExpressions.Regex.IsMatch(tag.Value,"\\s"+name+"=\"_\\w+\"")) literals.Add(Path.GetFileName(file)+" "+component+"."+name);
}
Check(stringParameters.Length>=5&&literals.Count==0,"string parameters get values, not field names: "+string.Join(", ",literals));
// The page and the game each save a whole preset: a page save must not drop what the game saved after the page opened it.
{
    var opened=Read("zzap"); var page=Read("zzap"); var game=Read("zzap");
    var usec=ESainWildSpawnType.pmcUSEC; var difficulty=opened.BotSettings[usec].Settings.Keys.First(); var gear=opened.GearStealthValues.Keys.First();
    page.BotSettings[usec].Settings[difficulty].Aiming.AimForHeadChance=11f;
    page.GlobalSettings.General.Reposition.FakeReloadChance=12f;
    page.Info.Name="renamed on the page";
    game.BotSettings[usec].Settings[difficulty].Aiming.AimForHeadChance=22f;
    game.GlobalSettings.General.DoorTactics.DoorModRamMoveChance=44f;
    game.Personalities[EPersonality.GigaChad].Behavior.General.AggressionMultiplier=1.75f;
    game.GearStealthValues[gear][0].StealthValue=0.33f;
    var merged=SainPresetMerge.Merge(opened,page,game);
    Check(merged.BotSettings[usec].Settings[difficulty].Aiming.AimForHeadChance==11f,"merge: a value changed on both sides is the page's");
    Check(merged.GlobalSettings.General.Reposition.FakeReloadChance==12f&&merged.Info.Name=="renamed on the page","merge: the page's own changes stay");
    Check(merged.GlobalSettings.General.DoorTactics.DoorModRamMoveChance==44f&&merged.Personalities[EPersonality.GigaChad].Behavior.General.AggressionMultiplier==1.75f&&merged.GearStealthValues[gear][0].StealthValue==0.33f,"merge: what the game saved in between stays");
    Check(SAINJsonUtil.Serialize(SainPresetMerge.Merge(opened,Read("zzap"),game))==SAINJsonUtil.Serialize(game),"merge: with no edits on the page the newer file comes out unchanged");
    Check(SAINJsonUtil.Serialize(SainPresetMerge.Merge(opened,page,Read("zzap")))==SAINJsonUtil.Serialize(page),"merge: with nothing new in the file the page's copy comes out unchanged");
}

// Test switches sit in a hidden menu: a preset carrying one has to say so.
{
    foreach(var card in QuickSettings.ZzapPresets.Where(z=>z.Name!=QuickSettings.SimPreset)) Check(!TestSwitches.AnyOn(Read(card.Name).GlobalSettings),card.Name+" ships with every test switch off");
    var bundle=Read("zzap"); bundle.Info.Name="mine"; bundle.GlobalSettings.General.Reposition.TestMode=true;
    async Task<string> Notice(string name,SAINPresetBundle b)=>await Render<TestSwitchNotice>(name,new(){["Bundle"]=b});
    string on=await Notice("test-switch-on",bundle), sim=await Notice("test-switch-sim",Read(QuickSettings.SimPreset)), off=await Notice("test-switch-off",Read("zzap"));
    Check(on.Contains("테스트 모드: 항상 위치 변경")&&on.Contains("모두 끄기"),"a test switch left on shows its name and an off button");
    Check(sim.Contains("시뮬레이션 모드")&&!sim.Contains("모두 끄기"),"the sim preset says what it is and has no off button");
    Check(string.IsNullOrWhiteSpace(off),"no notice when every test switch is off");
    TestSwitches.TurnOff(bundle.GlobalSettings);
    Check(!TestSwitches.AnyOn(bundle.GlobalSettings)&&SAINJsonUtil.Serialize(bundle.GlobalSettings)==SAINJsonUtil.Serialize(Read("zzap").GlobalSettings),"turning the test switches off changes nothing else");
}
Console.WriteLine($"web smoke: {count} passed, 0 failed; static HTML: {outDir}");

sealed class JsStub:IJSRuntime
{
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier,object?[]? args)=>ValueTask.FromResult(default(TValue)!);
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier,CancellationToken cancellationToken,object?[]? args)=>ValueTask.FromResult(default(TValue)!);
}
sealed class NavigationStub:NavigationManager
{
    public NavigationStub(){Initialize("http://offline.invalid/","http://offline.invalid/SAIN/presets");}
    protected override void NavigateToCore(string uri,bool forceLoad)=>throw new InvalidOperationException("Navigation not allowed in static renderer");
}
