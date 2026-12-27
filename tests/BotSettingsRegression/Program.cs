using System.Reflection;
using EFT;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using SAIN;
using SAIN.Plugin;
using SAIN.Preset;
using SAIN.Preset.Server;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.Preset;
using SAIN.Preset.Shared.BotSettings.SAINSettings;
using DrakiaXYZ.BigBrain.Brains;

partial class Program
{
    static int failed, passed;
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    static void Test(string name, Action body) { try { body(); passed++; Console.WriteLine("PASS " + name); } catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + (e.InnerException?.Message ?? e.Message)); } }
    static readonly JsonSerializerSettings JsonSettings = new() { Formatting = Formatting.Indented, Converters = { new StringEnumConverter() } };
    static SAINPresetBundle Fixture(string name = "zzap") { var b = new SAINPresetBundle { GlobalSettings = new(), Info = new() { Name = name, IsCustom = true } }; var g = new SAINSettingsGroupClass(Enum.GetValues<ESainBotDifficulty>()); foreach (var s in g.Settings.Values) s.Core.VisibleDistance = 225f; b.BotSettings[ESainWildSpawnType.pmcUSEC] = g; return b; }
    static void LoadFixture() { ServerPresetClient.ThrowOnSave = false; BotTypeDefinitions.BotTypes.Clear(); ServerPresetClient.Json.Clear(); ServerPresetClient.Json["zzap"] = JsonConvert.SerializeObject(Fixture(), JsonSettings); PresetSync.PullCustomPresets(); PresetHandler.LoadedPreset = new() { Info = new() { Name = "zzap", IsCustom = true } }; PresetHandler.LoadedPreset.MakeCurrent(); }
    static SAINPresetBundle SavedCustom() { var method = typeof(PresetSync).GetMethod("TryGetSavedCustomBundle"); Check(method != null, "saved-reference API missing"); object[] args = { "zzap", null }; Check((bool) method.Invoke(null, args), "saved reference missing"); return (SAINPresetBundle) args[1]; }
    static SAINSettingsGroupClass Group(SAINPresetBundle b) => b.BotSettings[ESainWildSpawnType.pmcUSEC];
    static void Role(WildSpawnType r, string brain, bool vanilla) { BotTypeDefinitions.BotTypes[r] = new() { WildSpawnType = r, Name = r.ToString(), BaseBrain = brain }; PresetHandler.LoadedPreset.BotSettings.SAINSettings[r] = new SAINSettingsGroupClass(Enum.GetValues<ESainBotDifficulty>()) { UseVanillaAI = vanilla }; }
    static BotOwner Bot(WildSpawnType role) { var b = new BotOwner(); b.Profile.Info.Settings.Role = role; b.GetPlayer.AIData.BotOwner = b; return b; }
    static int Main()
    {
        Test("saved custom reference is independent of live edits", () => { LoadFixture(); PresetSync.TryGetCustomBundle("zzap", out var live); Group(live).Settings[ESainBotDifficulty.normal].Core.VisibleDistance = 999; var saved = SavedCustom(); Check(Group(saved).Settings[ESainBotDifficulty.normal].Core.VisibleDistance == 225, "edited value used as reference"); Check(!ReferenceEquals(Group(saved), Group(live)), "source aliases edited group"); Check(ReferenceEquals(SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance, PresetHandler.LoadedPreset.GlobalSettings), "copy changed active globals"); });
        Test("F6 levels can be picked repeatedly on loaded zzap", () =>
        {
            LoadFixture();
            PresetSync.TryGetCustomBundle("zzap", out var live);
            var saved = SavedCustom();
            var original = Group(saved);
            var easy = Fixture("zzap easy");
            easy.GlobalSettings.Difficulty.VisibleDistCoef = 0.5f;
            var src = new LevelSources
            {
                Reference = original, Current = LevelGlobals.From(live),
                Easy = LevelGlobals.From(easy), Normal = LevelGlobals.From(saved), Hard = LevelGlobals.From(saved),
                EasyBot = Group(easy), NormalBot = original, HardBot = original,
            };
            var g = Group(live);
            Check(BotLevels.Compute(EBotLevel.Easy, g, src) != null, "valid level refused");
            BotLevels.Apply(EBotLevel.Easy, g, src);
            float first = g.Settings[ESainBotDifficulty.normal].Core.VisibleDistance;
            Check(Math.Abs(first - 112.5f) < 0.001f, "easy did not halve the independent 225 m reference");
            BotLevels.Apply(EBotLevel.Hard, g, src);
            Check(Math.Abs(g.Settings[ESainBotDifficulty.normal].Core.VisibleDistance - 225f) < 0.001f, "hard did not restore 225 m");
            BotLevels.Apply(EBotLevel.Easy, g, src);
            Check(Math.Abs(g.Settings[ESainBotDifficulty.normal].Core.VisibleDistance - first) < 0.001f, "level compounds");
        });
        Test("revert uses saved values while live preset is dirty", () => { LoadFixture(); PresetSync.TryGetCustomBundle("zzap", out var live); Group(live).Settings[ESainBotDifficulty.normal].Core.VisibleDistance = 999; var copy = BotLevels.Snapshot(Group(SavedCustom())); BotLevels.RestoreSaved(Group(live), copy); Check(Group(live).Settings[ESainBotDifficulty.normal].Core.VisibleDistance == 225, "unsaved value captured by revert"); });
        Test("saved reference refreshes after remote update", () => { LoadFixture(); _ = SavedCustom(); var updated = Fixture(); Group(updated).Settings[ESainBotDifficulty.normal].Core.VisibleDistance = 333; ServerPresetClient.Json["zzap"] = JsonConvert.SerializeObject(updated, JsonSettings); PresetSync.ApplyRemoteChange(new() { PresetName = "zzap" }); Check(Group(SavedCustom()).Settings[ESainBotDifficulty.normal].Core.VisibleDistance == 333, "old reference reused after update"); });
        Test("saved default reference survives edits to generated preset", () => { LoadFixture(); var fixture = Fixture("default"); fixture.Info.IsCustom = false; ServerPresetClient.DefaultsJson = JsonConvert.SerializeObject(new[] { fixture }, JsonSettings); PresetSync.RefreshServerDefaults(); Group(PresetSync.ServerDefaults()[0]).Settings[ESainBotDifficulty.normal].Core.VisibleDistance = 999; var method = typeof(PresetSync).GetMethod("SavedServerDefaults"); Check(method != null, "saved-default API missing"); var saved = (IEnumerable<SAINPresetBundle>) method.Invoke(null, null); Check(Group(saved.First()).Settings[ESainBotDifficulty.normal].Core.VisibleDistance == 225, "default aliases live values"); });
        Test("per-bot vanilla excludes PMC SAIN components", () => { LoadFixture(); Role(WildSpawnType.pmcUSEC, "PmcUsec", true); var b = Bot(WildSpawnType.pmcUSEC); Check(SAINEnableClass.IsBotExcluded(b), "PMC bypassed per-bot vanilla"); Check(SAINEnableClass.IsSAINDisabledForBot(b), "BotOwner path still enabled"); Check(SAINEnableClass.IsSAINDisabledForBot((IPlayer) b.GetPlayer), "IPlayer path still enabled"); });
        Test("per-bot vanilla excludes modded SAIN components", () => { LoadFixture(); var role = (WildSpawnType) 848421; Role(role, "PmcUsec", true); Check(SAINEnableClass.IsBotExcluded(Bot(role)), "modded bot still enabled"); });
        Test("global scav lock follows roles not a shared PMC brain", () => { LoadFixture(); Role(WildSpawnType.marksman, "PmcUsec", false); Role(WildSpawnType.pmcUSEC, "PmcUsec", false); var settings = PresetHandler.LoadedPreset.GlobalSettings.General.VanillaBots; settings.VanillaScavs = true; Check(BigBrainHandler.BrainAssignment.VanillaByGroupSetting(WildSpawnType.marksman, out _), "marksman missing group lock"); Check(!BigBrainHandler.BrainAssignment.VanillaByGroupSetting(WildSpawnType.pmcUSEC, out _), "PMC incorrectly locked as scav"); });
        Test("per-bot vanilla restores extraction after SAIN removal", () => { LoadFixture(); BotTypeDefinitions.BotTypes.Clear(); Role(WildSpawnType.pmcUSEC, "PmcUsec", true); var extract = PresetHandler.LoadedPreset.GlobalSettings.General.Extract; extract.SAIN_EXTRACT_TOGGLE = true; BrainManager.Disabled.Clear(); BigBrainHandler.BrainAssignment.ToggleVanillaLayersForPMCs(false); Check(BrainManager.Disabled.Contains(("Exfiltration", "PmcUsec", WildSpawnType.pmcUSEC)), "fixture did not remove extraction"); BigBrainHandler.BrainAssignment.ApplyPerBotVanilla(); Check(!BrainManager.Disabled.Contains(("Exfiltration", "PmcUsec", WildSpawnType.pmcUSEC)), "vanilla extraction remains removed"); Check(BrainManager.Disabled.Contains(("Solo", "PmcUsec", WildSpawnType.pmcUSEC)), "SAIN combat still attached"); Check(!BrainManager.Disabled.Contains(("Solo", "PmcUsec", WildSpawnType.pmcBEAR)), "unselected role affected"); });

        Test("a bot type on the game's AI leaves every other type's layer changes alone", () =>
        {
            LoadFixture();
            BrainManager.ExcludeLayersReadOnly.Clear(); BrainManager.Disabled.Clear();
            Role(WildSpawnType.pmcUSEC, "PmcUsec", true);
            Role(WildSpawnType.bossKilla, "Killa", true);
            BigBrainHandler.BrainAssignment.ToggleVanillaLayersForPMCs(false);
            BigBrainHandler.BrainAssignment.ToggleVanillaLayersForScavs(true);
            BigBrainHandler.BrainAssignment.ToggleVanillaLayersForNormalBosses(false);
            BigBrainHandler.BrainAssignment.ToggleVanillaLayersForNormalFollowers(false);
            var before = BrainManager.Disabled.ToHashSet();
            Check(before.Contains(("Bully Layer", "BossBully", WildSpawnType.bossBully)), "fixture did not take the boss layer off");
            for (int raid = 0; raid < 2; raid++) BigBrainHandler.BrainAssignment.ApplyPerBotVanilla();
            WildSpawnType[] vanilla = [WildSpawnType.pmcUSEC, WildSpawnType.bossKilla];
            var lost = before.Where(x => !vanilla.Contains(x.Role) && !BrainManager.Disabled.Contains(x)).ToList();
            Check(lost.Count == 0, lost.Count + " exclusions of other types lost, first " + lost.FirstOrDefault());
            var gained = BrainManager.Disabled.Where(x => !vanilla.Contains(x.Role) && !before.Contains(x)).ToList();
            Check(gained.Count == 0, gained.Count + " exclusions added to other types");
            Check(!BrainManager.Disabled.Contains(("Bully Layer", "BossBully", WildSpawnType.bossKilla)), "the game's AI type did not get its layers back");
            Check(BrainManager.Disabled.Contains(("Solo", "Killa", WildSpawnType.bossKilla)), "SAIN combat still attached");
        });
        Test("SAIN on one role of a brain keeps SAIN off the brain's other roles", () =>
        {
            LoadFixture();
            BrainManager.ExcludeLayersReadOnly.Clear(); BrainManager.Disabled.Clear();
            BigBrainHandler.BrainAssignment.ToggleVanillaLayersForScavs(true);
            BigBrainHandler.BrainAssignment.ToggleVanillaLayersForBrainsAndRoles(["Assault"], [WildSpawnType.exUsec], ["Pursuit"], false);
            Check(BrainManager.Disabled.Contains(("Solo", "Assault", WildSpawnType.assault)), "vanilla scavs got SAIN back");
            Check(!BrainManager.Disabled.Contains(("Solo", "Assault", WildSpawnType.exUsec)), "the chosen role has no SAIN");
            Check(BrainManager.Disabled.Contains(("Pursuit", "Assault", WildSpawnType.exUsec)), "the chosen role kept the game's layer");
        });

        Test("remote save matching unsaved edits still advances saved baseline", () => { LoadFixture(); _ = SavedCustom(); PresetSync.TryGetCustomBundle("zzap", out var live); Group(live).Settings[ESainBotDifficulty.normal].Core.VisibleDistance = 333; ServerPresetClient.Json["zzap"] = JsonConvert.SerializeObject(live, JsonSettings); PresetSync.ApplyRemoteChange(new() { PresetName = "zzap" }); Check(Group(SavedCustom()).Settings[ESainBotDifficulty.normal].Core.VisibleDistance == 333, "equal live values hid newly saved state"); });
        Test("failed save keeps previous saved baseline", () => { LoadFixture(); _ = SavedCustom(); var preset = PresetHandler.LoadedPreset; Role(WildSpawnType.pmcUSEC, "PmcUsec", false); preset.BotSettings.SAINSettings[WildSpawnType.pmcUSEC].Settings[ESainBotDifficulty.normal].Core.VisibleDistance = 999; ServerPresetClient.ThrowOnSave = true; var copyInfo=preset.Info.Clone(); copyInfo.Name="user copy"; Check(!PresetSync.PublishCustom(preset, copyInfo), "failed save reported success"); Check(Group(SavedCustom()).Settings[ESainBotDifficulty.normal].Core.VisibleDistance == 225, "failed save replaced saved reference"); });
        Test("remote deletion removes saved reference", () => { LoadFixture(); _ = SavedCustom(); PresetSync.ApplyRemoteChange(new() { PresetName = "zzap", Change = SAIN.Preset.Shared.Models.WS.EPresetSyncChange.Deleted }); object[] args = { "zzap", null }; Check(!(bool) typeof(PresetSync).GetMethod("TryGetSavedCustomBundle").Invoke(null, args), "deleted preset stayed available as reference"); });
        Test("vanilla global locks agree with exclusion across all role groups", () => { LoadFixture(); var settings = PresetHandler.LoadedPreset.GlobalSettings.General.VanillaBots; (string Flag, WildSpawnType Role)[] cases = { ("VanillaScavs", WildSpawnType.marksman), ("VanillaBosses", WildSpawnType.bossKilla), ("VanillaFollowers", WildSpawnType.followerBully), ("VanillaGoons", WildSpawnType.followerBirdEye), ("VanillaCultists", WildSpawnType.sectantPriest), ("VanillaRogues", WildSpawnType.exUsec), ("VanillaRaiders", WildSpawnType.pmcBot), ("VanillaBloodHounds", WildSpawnType.arenaFighterEvent), ("VanillaLabyrinthBots", WildSpawnType.bossTagillaAgro), ("VanillaSpecialBots", WildSpawnType.gifter) }; foreach (var c in cases) { foreach (var f in settings.GetType().GetFields().Where(f => f.FieldType == typeof(bool))) f.SetValue(settings, false); settings.GetType().GetField(c.Flag).SetValue(settings, true); Check(SAINEnableClass.ShallExludeByWildSpawnType(c.Role, Bot(c.Role)), c.Flag + " exclusion fixture"); Check(BigBrainHandler.BrainAssignment.VanillaByGroupSetting(c.Role, out _), c.Flag + " not locked"); Check(!BigBrainHandler.BrainAssignment.VanillaByGroupSetting(WildSpawnType.pmcUSEC, out _), c.Flag + " locked PMC"); Check(!BigBrainHandler.BrainAssignment.VanillaByGroupSetting((WildSpawnType) 848421, out _), c.Flag + " locked modded role sharing brain"); } });
        Test("SAIN enabled PMC remains enabled without per-bot override", () => { LoadFixture(); Role(WildSpawnType.pmcUSEC, "PmcUsec", false); Check(!SAINEnableClass.IsBotExcluded(Bot(WildSpawnType.pmcUSEC)), "unselected PMC disabled"); });
        SettingsPolicyTests();
        Test("per-bot map modifiers and ZZAP switches keep old presets unchanged", () =>
        {
            // A bot group saved before 7.4 (no MapModifiers, no Zzap) reads back as 1x everywhere and Global everywhere.
            var old = Fixture();
            string json = JsonConvert.SerializeObject(old, JsonSettings).Replace("\"MapModifiers\"", "\"MapModifiersRemoved\"").Replace("\"Zzap\"", "\"ZzapRemoved\"");
            var back = JsonConvert.DeserializeObject<SAINPresetBundle>(json, JsonSettings);
            var g = Group(back);
            Check(g.MapModifiers != null && g.MapModifiers.Count == 0, "old preset map modifiers");
            foreach (var s in g.Settings.Values) Check(s.Zzap != null && s.Zzap.DoorTactics == SAIN.Preset.Shared.BotSettings.SAINSettings.Categories.EZzapToggle.Global && s.Zzap.CloseCombat == SAIN.Preset.Shared.BotSettings.SAINSettings.Categories.EZzapToggle.Global, "old preset zzap switches");
            var hearing = BotMapModifiers.Fields.First(f => f.Field.Name == "HearingDistanceCoef");
            BotMapModifiers.Set(g, ELocation.Labs, hearing, 0.6f);
            Check(BotMapModifiers.Value(g, ELocation.Labs, hearing) == 0.6f && BotMapModifiers.Value(g, ELocation.Reserve, hearing) == 1f, "labs only");
            var again = JsonConvert.DeserializeObject<SAINPresetBundle>(JsonConvert.SerializeObject(back, JsonSettings), JsonSettings);
            Check(BotMapModifiers.Value(Group(again), ELocation.Labs, hearing) == 0.6f, "round trip");
            BotMapModifiers.Set(g, ELocation.Labs, hearing, 1f);
            Check(g.MapModifiers.Count == 0, "back to 1x drops the map");
            Check(SAIN.Preset.Shared.BotSettings.SAINSettings.Categories.SAINZzapBotSettings.Allows(SAIN.Preset.Shared.BotSettings.SAINSettings.Categories.EZzapToggle.Global, true), "global on");
            Check(!SAIN.Preset.Shared.BotSettings.SAINSettings.Categories.SAINZzapBotSettings.Allows(SAIN.Preset.Shared.BotSettings.SAINSettings.Categories.EZzapToggle.Off, true), "off wins");
            Check(SAIN.Preset.Shared.BotSettings.SAINSettings.Categories.SAINZzapBotSettings.Allows(SAIN.Preset.Shared.BotSettings.SAINSettings.Categories.EZzapToggle.On, false), "on wins");
            Check(BotAdvancedFields.Rows().Any(r => r.Category.Name == "Zzap"), "ZZAP rows in the advanced list");
        });
        Test("Settings menu: every global setting sits under exactly one heading and no heading is empty", () =>
        {
            var rows = SettingsFieldStatus.Rows(new SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass(), null).ToList();
            var lost = rows.Where(r => SettingsMenu.Find(r.Path) == null).Select(r => r.Path).ToList();
            Check(rows.Count > 500 && lost.Count == 0, "no heading: " + string.Join(", ", lost));
            var used = rows.Select(r => SettingsMenu.Find(r.Path).Id).ToHashSet();
            Check(SettingsMenu.Groups.All(g => used.Contains(g.Id)), "empty: " + string.Join(", ", SettingsMenu.Groups.Where(g => !used.Contains(g.Id)).Select(g => g.Id)));
            Check(SettingsMenu.Groups.Select(g => g.Id).Distinct().Count() == SettingsMenu.Groups.Length, "duplicate id");
            foreach (var g in SettingsMenu.Groups)
                foreach (string rule in g.Paths)
                    Check(rows.Any(r => SettingsMenu.Find(r.Path) == g && r.Path.StartsWith(rule.TrimEnd('*'), StringComparison.Ordinal)), g.Id + " rule matches nothing: " + rule);
            foreach (var page in rows.GroupBy(r => SettingsMenu.PageOf(r.Path))) Console.WriteLine($"  {page.Key}: " + string.Join(" ", page.GroupBy(r => SettingsMenu.Find(r.Path).Id).Select(x => x.Key + "=" + x.Count())));
        });
        Test("Settings tabs: every heading of a page with tabs sits under exactly one tab", () =>
        {
            foreach (string page in new[] { SettingsMenu.PageGlobal, SettingsMenu.PageTactics })
            {
                var listed = SettingsMenu.TopicsOn(page).SelectMany(SettingsMenu.InTopic).ToList();
                Check(listed.Count == listed.Distinct().Count(), page + ": a heading under two tabs");
                Check(listed.All(g => g.Page == page), page + ": a heading of another page");
                Check(!SettingsMenu.OnPage(page).Except(listed).Any(), page + " without a tab: " + string.Join(", ", SettingsMenu.OnPage(page).Except(listed).Select(g => g.Id)));
                foreach (var g in listed) Check(SettingsMenu.InTopic(SettingsMenu.TopicOf(page, g.Id)).Contains(g), g.Id + " tab");
            }
            Check(SettingsMenu.TopicOf(SettingsMenu.PageTactics, SettingsMenu.Overview)?.Id == SettingsMenu.Overview, "overview tab");
            Check(!SettingsMenu.TopicsOn(SettingsMenu.PageDeveloper).Any(), "developer page has tabs");
        });
        Test("Setting help: first sentence plus the rest, nothing lost", () =>
        {
            Check(SettingHelp.Split(null) == ("", "") && SettingHelp.Split("Short.") == ("Short.", ""), "short text");
            var (first, rest) = SettingHelp.Split("Default EFT Config. Affects how quickly this bot will notice their enemies. Small changes to this have dramatic effects.");
            Check(first == "Default EFT Config. Affects how quickly this bot will notice their enemies." && rest == "Small changes to this have dramatic effects.", "a short first sentence takes the next: " + first);
            (first, rest) = SettingHelp.Split("Uses a scale of 1.5 (e.g. 1.5 means half as much again. Read this) for all of the bots. The rest is here to read.");
            Check(first.EndsWith("all of the bots.", StringComparison.Ordinal) && rest == "The rest is here to read.", "brackets and decimals: " + first);
            int folded = 0;
            foreach (var pair in SAIN.Editor.KoreanSettingText.Map)
                foreach (string text in new[] { pair.Key, pair.Value })
                {
                    var (a, b) = SettingHelp.Split(text);
                    if (b.Length > 0) folded++;
                    Check(string.Concat((a + b).Where(c => !char.IsWhiteSpace(c))) == string.Concat(text.Where(c => !char.IsWhiteSpace(c))), "text lost: " + text);
                }
            Check(folded > 200, "nothing folds");
        });
        Test("Per-map page: several maps at once, for bot types and for every bot", () =>
        {
            var hearing = BotMapModifiers.Fields.First(f => f.Field.Name == "HearingDistanceCoef");
            var pick = new MapSelection();
            Check(pick.All && pick.Maps.Count == BotMapModifiers.Maps.Length, "starts with all maps");
            pick.Pick(ELocation.Labs, true);
            Check(pick.Maps.SequenceEqual(new[] { ELocation.Labs }), "Ctrl+click from all starts over");
            pick.Pick(ELocation.Customs, true);
            Check(pick.Maps.SequenceEqual(new[] { ELocation.Customs, ELocation.Labs }), "Ctrl+click adds, in button order");
            pick.Pick(ELocation.Customs, true); pick.Pick(ELocation.Labs, true);
            Check(pick.Maps.SequenceEqual(new[] { ELocation.Labs }), "never empty");
            pick.Pick(ELocation.Customs, true);

            var group = Group(Fixture());
            var bots = MapModifierSet.ForBots(new[] { group });
            bots.Set(pick.Maps, hearing, 0.6f);
            Check(BotMapModifiers.Value(group, ELocation.Labs, hearing) == 0.6f && BotMapModifiers.Value(group, ELocation.Customs, hearing) == 0.6f && BotMapModifiers.Value(group, ELocation.Woods, hearing) == 1f, "both maps");
            Check(bots.Value(pick.Maps, hearing, out bool mixed) == 0.6f && !mixed, "same on both");
            bots.Value(BotMapModifiers.Maps, hearing, out mixed);
            Check(mixed && bots.Changed(ELocation.Labs) && !bots.Changed(ELocation.Woods), "mixed over all maps");
            bots.Reset(pick.Maps);
            Check(group.MapModifiers.Count == 0, "reset drops the maps");

            var shipped = new SAIN.Preset.Shared.GlobalSettings.Categories.SAINLocationSettingsClass();
            hearing.Field.SetValue(shipped.LocationSettings[ELocation.Factory], 0.7f);
            var mine = JsonConvert.DeserializeObject<SAIN.Preset.Shared.GlobalSettings.Categories.SAINLocationSettingsClass>(JsonConvert.SerializeObject(shipped));
            var all = MapModifierSet.ForEveryBot(mine, shipped);
            Check(!BotMapModifiers.Maps.Any(all.Changed), "untouched preset shows changes");
            all.Set(BotMapModifiers.Maps, hearing, 0.5f);
            Check(BotMapModifiers.Maps.All(m => all.Changed(m, hearing) && hearing.Get(mine.LocationSettings[m]) == 0.5f), "every map");
            all.Reset(BotMapModifiers.Maps, hearing);
            Check(hearing.Get(mine.LocationSettings[ELocation.Factory]) == 0.7f && hearing.Get(mine.LocationSettings[ELocation.Woods]) == 1f && !BotMapModifiers.Maps.Any(all.Changed), "reset goes back to the preset's own value");
        });
        Test("Every setting that is not hidden is listed in the editors, in Korean too", () =>
        {
            var lost = new List<string>(); var english = new List<string>(); int count = 0;
            var listed = SettingsFieldStatus.Rows(new SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass(), null).Select(r => r.Path).ToHashSet();
            void Walk(object target, string path, int depth)
            {
                foreach (var f in target.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (f.IsInitOnly || f.GetCustomAttribute<SAIN.Preset.Shared.Attributes.HiddenAttribute>() != null) continue;
                    string name = f.GetCustomAttribute<SAIN.Preset.Shared.Attributes.NameAttribute>()?.Value ?? f.GetCustomAttribute<SAIN.Preset.Shared.Attributes.NameAndDescriptionAttribute>()?.Name ?? f.Name;
                    object v = f.GetValue(target); string key = path + f.Name;
                    if (f.FieldType.IsPrimitive || f.FieldType.IsEnum || v is string || v is System.Collections.IEnumerable) { if (f.FieldType != typeof(string)) { count++; if (!listed.Contains(key)) lost.Add(key); if (!SAIN.Editor.KoreanSettingText.Map.ContainsKey(name)) english.Add(key); } }
                    else if (v != null && f.FieldType.IsClass && depth < 6) Walk(v, key + ".", depth + 1);
                }
            }
            Walk(new SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass(), "", 0);
            var personality = new SAIN.Preset.Shared.Personalities.BasePersonality.PersonalitySettingsClass();
            listed = SettingsFieldStatus.Rows(personality, null).Select(r => r.Path).ToHashSet(); Walk(personality, "", 0);
            listed = BotAdvancedFields.List().Select(r => r.Category.Name + "." + r.Field.Name).ToHashSet();
            foreach (var category in typeof(SAINSettingsClass).GetFields().Where(c => c.FieldType.IsClass && c.FieldType != typeof(string)))
                foreach (var f in category.FieldType.GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.GetCustomAttribute<SAIN.Preset.Shared.Attributes.HiddenAttribute>() == null))
                { count++; if (!listed.Contains(category.Name + "." + f.Name)) lost.Add("bot " + category.Name + "." + f.Name); }
            Check(lost.Count == 0, lost.Count + " not listed: " + string.Join(" ", lost));
            Check(english.Count == 0, english.Count + " without Korean: " + string.Join(" ", english));
            Console.WriteLine("  settings listed: " + count);
        });
        Test("NEW marks this release only", () =>
        {
            Check(SettingsFieldStatus.IsNew(SAIN.Preset.Shared.SAINVersionInfo.ZzapRelease), "this release"); Check(!SettingsFieldStatus.IsNew("rebuild1") && !SettingsFieldStatus.IsNew("remake8"), "older releases");
        });
        Test("Every slider keeps its default: in range and on a step", () =>
        {
            // The third MinMax number is steps per 1.0 (10 = 0.1). A 0.5 there saved only even numbers, a 0.1 only tens.
            var bad = new List<string>(); int seen = 0;
            foreach (var type in typeof(SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass).Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null && !t.ContainsGenericParameters))
            {
                var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => (f.FieldType == typeof(float) || f.FieldType == typeof(int)) && f.GetCustomAttribute<SAIN.Preset.Shared.Attributes.GUIValuesAttribute>() != null).ToArray();
                if (fields.Length == 0) continue;
                var target = Activator.CreateInstance(type);
                foreach (var f in fields)
                {
                    var a = f.GetCustomAttribute<SAIN.Preset.Shared.Attributes.GUIValuesAttribute>(); float v = Convert.ToSingle(f.GetValue(target)); seen++;
                    if (a.Rounding < 1f || v < a.Min || v > a.Max || Math.Abs(a.Round(v) - v) > 0.0001f) bad.Add($"{type.Name}.{f.Name}={v} [{a.Min}..{a.Max} x{a.Rounding}]");
                }
            }
            Check(seen > 300 && bad.Count == 0, $"{bad.Count} of {seen}: " + string.Join(", ", bad));
        });
        Test("Every global setting has one place: tactics, global or developer", () =>
        {
            Check(SettingsMenu.PageOf("General.DoorTactics.Enabled") == SettingsMenu.PageTactics, "door");
            Check(SettingsMenu.PageOf("General.CloseCombat.DiamondStep") == SettingsMenu.PageTactics, "close combat");
            Check(SettingsMenu.PageOf("General.SimLab.Enabled") == SettingsMenu.PageDeveloper, "sim");
            Check(SettingsMenu.PageOf("General.Doors.CloseDoors") == SettingsMenu.PageGlobal, "vanilla doors stay");
            Check(SettingsMenu.PageOf("Aiming.X") == SettingsMenu.PageGlobal, "other categories stay");
            Check(SettingsMenu.PageOf("General.ContactAvoidance.Withdraw") == SettingsMenu.PageGlobal && SettingsMenu.PageOf("General.SquadCombat.SquadSiegeWatchMin") == SettingsMenu.PageGlobal
                && SettingsMenu.PageOf("General.CloseCombat.RepeatedPeekHold") == SettingsMenu.PageGlobal && SettingsMenu.PageOf("General.Senses.CalmFirstShot") == SettingsMenu.PageGlobal, "what came from COMET / SAIN is a global setting");
            Check(SettingsMenu.PageOf("General.DoorTactics.TestModeDoorMods") == SettingsMenu.PageDeveloper && SettingsMenu.PageOf("General.SquadCombat.DiagnosticLogs") == SettingsMenu.PageDeveloper && SettingsMenu.PageOf("General.Debug.GlobalDebugMode") == SettingsMenu.PageDeveloper, "tests and diagnostics are for developers");
            var g = new SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass();
            var lost = SettingsFieldStatus.Rows(g, null).Where(r => SettingsMenu.Find(r.Path) == null).Select(r => r.Path).ToList();
            Check(lost.Count == 0, "settings without a menu group: " + string.Join(", ", lost.Take(10)));
            Check(ZzapTactics.All.All(x => SettingsMenu.OnPage(ZzapTactics.PageOf(x)).Any()), "every switch is on a page");
            foreach (var t in ZzapTactics.All) { bool v = t.Get(g); t.Set(g, !v); Check(t.Get(g) == !v, "switch " + t.Id); t.Set(g, v); }
        });
        Test("Sound switches: defaults keep bots talking, the fix on, and each group has a heading", () =>
        {
            var g = new SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass();
            Check(g.Talk.ApplyTalkSettings && g.Talk.AllBotsTalk && g.Talk.AllBotsTaunt, "talk switches default on");
            Check(g.SquadTalk.NonPmcSquadCallouts && g.SquadTalk.SquadCalloutAmount == 100f, "squad defaults");
            foreach (string id in new[] { "talkfix", "allvoice", "taunts", "pmcsquad", "othersquad", "pain", "vanillavoice", "footsteps", "bait" })
            {
                Check(ZzapTactics.All.Any(t => t.Id == id && t.Group == ZzapTactics.GroupSound), "sound switch " + id);
            }
            int firstSound = System.Array.FindIndex(ZzapTactics.All, t => t.Group == ZzapTactics.GroupSound);
            Check(ZzapTactics.All.Skip(firstSound).SkipWhile(t => t.Group == ZzapTactics.GroupSound).All(t => t.Group != ZzapTactics.GroupSound), "sound switches stay together");
            Check(ZzapTactics.GroupName(ZzapTactics.GroupSound, true) != ZzapTactics.GroupName(ZzapTactics.GroupTactics, true), "two headings");
            var talkQuick = SettingsQuickFields.For(g.Talk).Select(f => f.Field.Name).ToList();
            Check(talkQuick.Take(3).SequenceEqual(new[] { "AllBotsTalk", "AllBotsTaunt", "ApplyTalkSettings" }), "talk page starts with the main switches");
            Check(!talkQuick.Any(n => n.StartsWith("Friendly")), "friendly response numbers are under Advanced");
            var squadQuick = SettingsQuickFields.For(g.SquadTalk).Select(f => f.Field.Name).ToList();
            Check(squadQuick.SequenceEqual(new[] { "NonPmcSquadCallouts", "SquadCalloutAmount" }), "squad page shows two plain rows, got " + string.Join(",", squadQuick));
        });
        Test("F6 keeps the type of every number it clamps (a whole number stopped the window from drawing)", () =>
        {
            var g = new SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass();
            object ammo = g.General.ContactAvoidance.WithdrawalAmmo;
            Check(SAIN.Helpers.MathHelpers.ClampObject(ammo, 1f, 30f) is int same && same == (int)ammo, "low ammo rounds stay a whole number");
            Check(SAIN.Helpers.MathHelpers.ClampObject(99, 1f, 30f) is int top && top == 30, "whole number clamped");
            Check(SAIN.Helpers.MathHelpers.ClampObject(99.5f, 1f, 30f) is float f && f == 30f, "float clamped");
            Check(SAIN.Helpers.MathHelpers.ClampObject(2.5f, 1f, 30f) is float g2 && g2 == 2.5f, "float kept");
        });
        Test("English preset names keep the stored key", () =>
        {
            Check(QuickSettings.DisplayName("zzap 쉬움", false) == "zzap Easy", "easy");
            Check(QuickSettings.DisplayName("zzap 보통 [Modified 2]", false) == "zzap Normal [Modified 2]", "modified copy");
            Check(QuickSettings.DisplayName("zzap TEST [시뮬 전용]", false) == "zzap TEST [sim only]", "test");
            Check(QuickSettings.DisplayName("zzap 쉬움", true) == "zzap 쉬움", "korean unchanged");
            Check(QuickSettings.DisplayName("내 프리셋", false) == "내 프리셋", "user name unchanged");
            string[] shipped = Directory.GetFiles(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../SAINServerMod/Presets")), "*.json"); Check(shipped.Length == 4, "four shipped presets"); foreach (string file in shipped)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
                string stored = doc.RootElement.GetProperty("Info").GetProperty("Description").GetString();
                string card = QuickSettings.FindZzap(Path.GetFileNameWithoutExtension(file)).En;
                Check(QuickSettings.DisplayDescription(stored, false) == card, "shipped description in English: " + Path.GetFileName(file));
                Check(QuickSettings.DisplayDescription("[Modified] [Modified] " + stored, false) == "[Modified] " + card, "copy description in English");
                Check(QuickSettings.DisplayDescription("[Modified] " + stored, true) == "[Modified] " + stored, "Korean description unchanged");
            }
            Check(QuickSettings.DisplayDescription("내가 쓴 설명", false) == "내가 쓴 설명", "player's own description unchanged");
            Check(QuickSettings.ZzapPresets.All(z => PresetSavePolicy.IsProtected(z.Name)), "bundled keys");
            Check(string.Join("|", QuickSettings.ReferenceOrder.Select(n => QuickSettings.ReferenceLabel(n, true))) == "쉬움|보통|zzap (어려움)|저장된 값", "reference order");
        });
        SelectionSlotTests();
        Console.WriteLine($"regression: {passed} passed, {failed} failed"); return failed == 0 ? 0 : 1;
    }
}
