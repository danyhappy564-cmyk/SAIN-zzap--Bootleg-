using System.Reflection;
using SAIN.Preset.Server;
using SAIN.Plugin;
using SAIN.Preset.Shared;
using SAIN.Preset.Shared.Attributes;
using SAIN.Preset.Shared.Preset;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.BotSettings.SAINSettings;
using SAIN.Preset.Shared.BotSettings.SAINSettings.Categories;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;

partial class Program
{
    static Type SharedType(string name)
    {
        var t = typeof(BotLevels).Assembly.GetType("SAIN.Preset.Shared.Preset." + name);
        Check(t != null, name + " API missing");
        return t;
    }
    static object Call(string type, string method, params object[] args)
    {
        var m = SharedType(type).GetMethod(method);
        Check(m != null, method + " API missing");
        return m.Invoke(null, args);
    }
    static object Member(object owner, string name)
        => owner.GetType().GetProperty(name)?.GetValue(owner) ?? owner.GetType().GetField(name)?.GetValue(owner);
    static void Field(object owner, string name, object value)
    {
        var field = owner.GetType().GetField(name);
        Check(field != null, name + " field missing");
        field.SetValue(owner, value);
    }
    static List<EPersonality> Pool(ESainWildSpawnType role, SAINMindSettings mind)
        => ((IEnumerable<EPersonality>)Call("BotPersonalityPool", "Candidates", role, mind)).ToList();
    static double Contrast(int a, int b)
    {
        double Luminance(int rgb)
        {
            double Channel(int c) { double v = c / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
            return 0.2126 * Channel((rgb >> 16) & 255) + 0.7152 * Channel((rgb >> 8) & 255) + 0.0722 * Channel(rgb & 255);
        }
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
    /// <summary>Distance between two hues in degrees.</summary>
    static double Hue(int a, int b)
    {
        double Of(int rgb) => System.Drawing.Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255).GetHue();
        double d = Math.Abs(Of(a) - Of(b));
        return Math.Min(d, 360 - d);
    }
    static void SettingsPolicyTests()
    {
        Test("shipped easy normal and hard datasets retain their family badge through level roundtrips", () =>
        {
            string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
            SAINPresetBundle Read(string name)=>Newtonsoft.Json.JsonConvert.DeserializeObject<SAINPresetBundle>(File.ReadAllText(Path.Combine(root,"SAINServerMod/Presets",name+".json")));
            var easy=Read("zzap 쉬움"); var normal=Read("zzap 보통"); var hard=Read("zzap");
            int bots=0;
            foreach(var family in new[]{easy,normal,hard})
            foreach(var pair in family.BotSettings)
            {
                var live=BotLevels.Snapshot(pair.Value);
                var sources=new LevelSources {Reference=hard.BotSettings.GetValueOrDefault(pair.Key),BaselineBot=pair.Value,BaselineLevel=BotLevels.PresetLevel(family.Info.Name),
                    Current=LevelGlobals.From(family),Easy=LevelGlobals.From(easy),Normal=LevelGlobals.From(normal),Hard=LevelGlobals.From(hard),
                    EasyBot=easy.BotSettings.GetValueOrDefault(pair.Key),NormalBot=normal.BotSettings.GetValueOrDefault(pair.Key),HardBot=hard.BotSettings.GetValueOrDefault(pair.Key)};
                var badge=BotLevels.Badge(live,sources);
                Check(!badge.Custom&&!badge.Adjusted&&badge.Level==sources.BaselineLevel,family.Info.Name+" initial badge "+pair.Key);
                foreach(var level in new[]{EBotLevel.Easy,EBotLevel.Normal,EBotLevel.Hard,EBotLevel.Easy})
                {
                    BotLevels.Apply(level,live,sources);
                    badge=BotLevels.Badge(live,sources);
                    Check(!badge.Custom&&!badge.Adjusted&&badge.Level==level,family.Info.Name+" roundtrip "+pair.Key);
                }
                BotLevels.ResetToOriginal(live,sources);
                Check(!BotLevels.Badge(live,sources).Adjusted,family.Info.Name+" original reset "+pair.Key);
                bots++;
            }
            Check(bots>100,"dataset unexpectedly small");
            Console.WriteLine("DATASET "+bots+" bot/preset combinations checked");
        });
        Test("slot comparison and old single-choice edits include personality pools", () =>
        {
            var group=Group(Fixture());
            var knob=BotQuickSettings.All.Single(k=>k.Kind==BotKnobKind.Personality);
            BotPersonalityPool.Set(group,new[]{EPersonality.Chad,EPersonality.GigaChad});
            group.Settings[ESainBotDifficulty.easy].Mind.PersonalityPool=new(){EPersonality.Rat};
            Check(BotQuickSettings.DiffersBySlot(knob,group),"pool slot variation invisible");
            Check(!BotQuickSettings.AllSlotsSame(group),"pool slots falsely identical");
            Check(BotQuickSettings.IsChanged(knob,group,Group(Fixture())),"old personality changed indicator ignores pool");
            Check(BotQuickSettings.AnyChanged(group,Group(Fixture())),"old group changed indicator ignores pool");
            Check(BotQuickSettings.SlotValues(knob,group,true).Any(v=>v.Text.Contains("Rat")),"pool slot label missing");
            BotQuickSettings.ApplyPersonality(knob,group,null,EPersonality.Coward);
            Check(group.Settings.Values.All(v=>BotPersonalityPool.Candidates(group.WildSpawnType,v.Mind).SequenceEqual(new[]{EPersonality.Coward})),"old single-choice edit ignored behind pool");
        });
        Test("editor default reference keeps exact preset families and protects similarly named customs", () =>
        {
            foreach(string name in new[]{"zzap", "zzap 쉬움", "zzap 보통", "zzap TEST [시뮬 전용]"})
            {
                Check((string)Call("PresetEditorReference","BaseName",name)==name,"wrong base "+name);
                Check((string)Call("PresetEditorReference","BaseName",name+" [Modified 2]")==name,"wrong copy base "+name);
            }
            Check(Call("PresetEditorReference","BaseName","zzap 사용자꺼")==null,"unrelated custom assigned zzap defaults");
        });
        Test("quick defaults restore original values independently of saved changes and leave advanced values intact", () =>
        {
            var live=new SAIN.Preset.Shared.Personalities.BasePersonality.PersonalitySettingsClass();
            var original=new SAIN.Preset.Shared.Personalities.BasePersonality.PersonalitySettingsClass();
            original.Difficulty.AggressionCoef=1.5f;
            live.Difficulty.AggressionCoef=2.5f; live.Assignment.Enabled=false;
            live.Assignment.RandomlyAssignedChance=73;
            int count=(int)Call("PresetEditorReference","ResetQuick",live,original);
            Check(count==2,"wrong reset scope");
            Check(live.Difficulty.AggressionCoef==1.5f&&live.Assignment.Enabled,"defaults not restored");
            Check(live.Assignment.RandomlyAssignedChance==73,"hidden advanced field overwritten");
            Check(original.Difficulty.AggressionCoef==1.5f,"source mutated");
        });
        Test("client rejects direct writes to bundled original", () =>
        {
            LoadFixture(); var before=ServerPresetClient.Json["zzap"];
            Check(!PresetSync.PublishCustom(PresetHandler.LoadedPreset,PresetHandler.LoadedPreset.Info),"protected name accepted");
            Check(ServerPresetClient.Json["zzap"]==before,"original overwritten");
        });
        Test("personality knob detects and restores a multi-choice pool independently of level", () =>
        {
            var original=Group(Fixture()); original.WildSpawnType=(ESainWildSpawnType)848420;
            var live=BotLevels.Snapshot(original); live.WildSpawnType=original.WildSpawnType;
            BotPersonalityPool.Set(live,new[]{EPersonality.Rat,EPersonality.Chad});
            var src=new LevelSources { Reference=original, BaselineBot=original, BaselineLevel=EBotLevel.Easy };
            var knob=BotQuickSettings.All.Single(k=>k.Kind==BotKnobKind.Personality);
            Check(BotLevels.KnobChanged(knob,live,src),"pool change invisible");
            BotLevels.ResetKnobToBaseline(knob,live,src);
            Check(!BotLevels.KnobChanged(knob,live,src),"pool did not reset");
            Check(BotPersonalityPool.Candidates(live.WildSpawnType,BotLevels.NormalSlot(live).Mind).SequenceEqual(new[]{EPersonality.Chad,EPersonality.GigaChad}),"reset lost role default");
        });
        Test("quick controls preserve switches during numeric batches and reject invalid numbers", () =>
        {
            var p=new SAIN.Preset.Shared.Personalities.BasePersonality.PersonalitySettingsClass();
            var fields=SettingsQuickFields.For(p);
            Check(fields.Count>=8,"personality shortcuts missing");
            Check(fields.All(f=>!f.Field.IsDefined(typeof(HiddenAttribute),true)),"a shortcut points at a hidden setting: "+string.Join(", ",fields.Where(f=>f.Field.IsDefined(typeof(HiddenAttribute),true)).Select(f=>f.Key)));
            var enabled=fields.Single(f=>f.Key=="Assignment.Enabled");
            enabled.Set(0);
            var aggression=fields.Single(f=>f.Key=="Difficulty.AggressionCoef");
            aggression.Set(2); SettingsQuickFields.Scale(fields,1.1f);
            Check(Math.Abs(aggression.Value-2.2f)<.001f,"batch not applied");
            Check(enabled.Value==0,"numeric batch changed switch");
            aggression.Set(float.NaN); aggression.Set(float.PositiveInfinity);
            Check(Math.Abs(aggression.Value-2.2f)<.001f,"invalid numeric input applied");
            aggression.Set(999); Check(aggression.Value==10,"attribute bound ignored");
        });
        Test("global vanilla excludes an already registered boss", () =>
        {
            LoadFixture(); Role(EFT.WildSpawnType.bossKilla,"Killa",false);
            var bot=Bot(EFT.WildSpawnType.bossKilla);
            SAIN.Components.BotManagerComponent.Instance=new();
            SAIN.Components.BotManagerComponent.Instance.Bots[bot.ProfileId]=new();
            PresetHandler.LoadedPreset.GlobalSettings.General.VanillaBots.VanillaBosses=true;
            Check(SAIN.SAINEnableClass.IsBotExcluded(bot),"registered bot bypassed global vanilla");
            SAIN.Components.BotManagerComponent.Instance=null;
        });
        Test("personality pool JSON roundtrip preserves explicit automatic and multiple modes", () =>
        {
            foreach(var values in new[]{new List<EPersonality>(),new List<EPersonality>{EPersonality.Chad,EPersonality.GigaChad}})
            {
                var group=Group(Fixture()); BotPersonalityPool.Set(group,values);
                var copy=Newtonsoft.Json.JsonConvert.DeserializeObject<SAINSettingsGroupClass>(Newtonsoft.Json.JsonConvert.SerializeObject(group));
                Check(BotPersonalityPool.Candidates((ESainWildSpawnType)848420,BotLevels.NormalSlot(copy).Mind).SequenceEqual(values),"JSON changed pool mode");
            }
        });
        Test("editable bundle does not mutate a preset source or another working copy", () =>
        {
            LoadFixture(); PresetSync.TryGetCustomBundle("zzap", out var source);
            var m = typeof(PresetSync).GetMethod("CopyForEditing"); Check(m != null, "CopyForEditing API missing");
            var one = (SAINPresetBundle)m.Invoke(null, new object[] { source });
            var two = (SAINPresetBundle)m.Invoke(null, new object[] { source });
            Group(one).Settings[ESainBotDifficulty.normal].Core.VisibleDistance = 999;
            Check(Group(source).Settings[ESainBotDifficulty.normal].Core.VisibleDistance == 225, "source was edited");
            Check(Group(two).Settings[ESainBotDifficulty.normal].Core.VisibleDistance == 225, "other preset inherited edit");
            Check(ReferenceEquals(SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance, PresetHandler.LoadedPreset.GlobalSettings), "copy changed active globals");
        });
        Test("saved custom cache stays detached from later edits", () =>
        {
            LoadFixture(); var p = PresetHandler.LoadedPreset;
            Role(EFT.WildSpawnType.pmcUSEC, "PmcUsec", false);
            p.BotSettings.SAINSettings[EFT.WildSpawnType.pmcUSEC].Settings[ESainBotDifficulty.normal].Core.VisibleDistance = 225;
            p.Info.Name="zzap [Modified]";
            Check(PresetSync.PublishCustom(p,p.Info),"user copy save rejected");
            p.BotSettings.SAINSettings[EFT.WildSpawnType.pmcUSEC].Settings[ESainBotDifficulty.normal].Core.VisibleDistance = 999;
            PresetSync.TryGetCustomBundle("zzap [Modified]",out var stored);
            Check(Group(stored).Settings[ESainBotDifficulty.normal].Core.VisibleDistance == 225, "cache aliases editor after save");
        });
        Test("bundled preset saves choose a free Modified name", () =>
        {
            Func<string,bool> taken = n => n == "zzap 보통 [Modified]";
            var name = (string)Call("PresetSavePolicy", "NameForSave", "zzap 보통", "zzap 보통", taken);
            Check(name == "zzap 보통 [Modified 2]", "original or occupied copy name reused");
            Check((bool)Call("PresetSavePolicy", "IsProtected", "ZZAP"), "case variant bypassed protection");
            Check(!(bool)Call("PresetSavePolicy", "IsProtected", "zzap 보통 [Modified]"), "user copy treated as bundled original");
            name = (string)Call("PresetSavePolicy", "NameForSave", "zzap 보통 [Modified]", "zzap 보통 [Modified]", taken);
            Check(name == "zzap 보통 [Modified]", "second save cloned user copy again");
        });
        Test("game-added bot types aim at the head like tuned PMCs and only when filled in", () =>
        {
            string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
            Check(AddedBotTypes.All.Count == 16, "expected 16 types, got " + AddedBotTypes.All.Count);
            foreach (string shipped in new[]{"zzap", "zzap 쉬움", "zzap 보통", "zzap TEST [시뮬 전용]"})
            {
                string json = File.ReadAllText(Path.Combine(root, "SAINServerMod", "Presets", shipped + ".json"));
                var preset = Newtonsoft.Json.JsonConvert.DeserializeObject<SAINPresetBundle>(json);
                var stored = AddedBotTypes.All.Where(t => preset.BotSettings.ContainsKey(t)).ToList();
                Check(stored.Count == 0, shipped + " now stores its own values for " + string.Join(", ", stored));
            }
            SAINSettingsGroupClass Group(float chance)
            {
                var group = new SAINSettingsGroupClass(new[]{ESainBotDifficulty.easy, ESainBotDifficulty.normal, ESainBotDifficulty.hard, ESainBotDifficulty.impossible});
                foreach (var s in group.Settings.Values) { s.Aiming.AimForHead = true; s.Aiming.AimForHeadChance = chance; }
                return group;
            }
            foreach (var type in AddedBotTypes.All)
            {
                var group = Group(66f);
                AddedBotTypes.CapHeadAim(type, group);
                Check(group.Settings.Count == 4 && group.Settings.Values.All(s => s.Aiming.AimForHeadChance == 5f), type + " not capped");
            }
            var low = Group(1f);
            AddedBotTypes.CapHeadAim(ESainWildSpawnType.blackDivision, low);
            Check(low.Settings.Values.All(s => s.Aiming.AimForHeadChance == 1f), "a lower chance was raised");
            var other = Group(66f);
            AddedBotTypes.CapHeadAim(ESainWildSpawnType.marksman, other);
            Check(other.Settings.Values.All(s => s.Aiming.AimForHeadChance == 66f), "sniper scavs changed");
        });
        Test("colour themes: known ids, readable accents and harder/easier colours that stay apart from the accent", () =>
        {
            Check(UiTheme.Find(null).Id == "amber" && UiTheme.Find("nope").Id == "amber" && UiTheme.Find("Celadon").Id == "celadon", "theme lookup");
            Check(UiTheme.All.Select(t => t.Id).Distinct().Count() == UiTheme.All.Length, "two themes share an id");
            foreach (var theme in UiTheme.All)
            {
                foreach (int color in new[]{theme.Accent, theme.AccentLight, theme.Harder, theme.Easier})
                    Check(Contrast(color, UiTheme.Surface) >= 4.5, theme.Id + " " + UiTheme.Hex(color) + " too dark on a card");
                Check(Contrast(theme.Accent, UiTheme.OnAccent) >= 4.5, theme.Id + " button text");
                Check(Hue(theme.Accent, theme.Harder) >= 35 && Hue(theme.Accent, theme.Easier) >= 35 && Hue(theme.Harder, theme.Easier) >= 35, theme.Id + " colours too close");
            }
            Check(Contrast(UiTheme.Text, UiTheme.Surface) >= 7 && Contrast(UiTheme.Muted, UiTheme.Surface) >= 7 && Contrast(UiTheme.Dim, UiTheme.Surface) >= 4.5, "text contrast");
        });
        // A key written twice in the table compiles, but the table then throws the first time F6 draws in Korean (2026-12-26).
        Test("F6 Korean table opens and covers the text F6 asks for", () =>
        {
            var map = SAIN.Editor.KoreanUIText.Map;
            string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
            var literal = new System.Text.RegularExpressions.Regex("EditorText\\.UI\\(\\s*\"((?:[^\"\\\\]|\\\\.)*)\"(?!\\s*\\+)|\\b(?:Name|ToolTip) = \"((?:[^\"\\\\]|\\\\.)*)\"(?!\\s*\\+)");
            var missing = new List<string>();
            foreach (string file in Directory.GetFiles(Path.Combine(root, "SAIN", "Preset", "Editor"), "*.cs", SearchOption.AllDirectories))
                foreach (System.Text.RegularExpressions.Match m in literal.Matches(File.ReadAllText(file)))
                {
                    string text = System.Text.RegularExpressions.Regex.Unescape(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
                    if (text.Any(char.IsLetter) && !map.ContainsKey(text)) missing.Add(Path.GetFileName(file) + ": " + text);
                }
            Check(missing.Count == 0, "no Korean for: " + string.Join(" | ", missing.Distinct()));
        });
        Test("shipped originals are the four bundled presets and the retired low-spec preset is gone", () =>
        {
            string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
            foreach (string shipped in new[]{"zzap", "zzap 쉬움", "zzap 보통", "zzap TEST [시뮬 전용]"})
            {
                Check((bool)Call("PresetSavePolicy", "IsProtected", shipped), "original not protected "+shipped);
                Check(File.Exists(Path.Combine(root, "SAINServerMod", "Presets", shipped + ".json")), "bundled file missing "+shipped);
            }
            Check(!(bool)Call("PresetSavePolicy", "IsProtected", "zzap 저사양 [테스트]"), "retired low-spec preset still protected (its old file could not be removed)");
            Check(!File.Exists(Path.Combine(root, "SAINServerMod", "Presets", "zzap 저사양 [테스트].json")), "retired low-spec preset still shipped");
        });
        Test("zzap family level follows easy and normal including Modified copies", () =>
        {
            Check((EBotLevel)Call("BotLevels", "PresetLevel", "zzap 쉬움") == EBotLevel.Easy, "easy family missing");
            Check((EBotLevel)Call("BotLevels", "PresetLevel", "zzap 보통 [Modified 2]") == EBotLevel.Normal, "normal copy family missing");
            Check((EBotLevel)Call("BotLevels", "PresetLevel", "my own preset") == EBotLevel.None, "custom incorrectly labelled");
        });
        Test("untouched easy baseline is easy with no changed knob despite per-slot differences", () =>
        {
            var baseline = Group(Fixture("zzap 쉬움")); baseline.Settings[ESainBotDifficulty.easy].Core.VisibleDistance=150;
            baseline.Settings[ESainBotDifficulty.hard].Core.VisibleDistance=250;
            var group = BotLevels.Snapshot(baseline); var reference = Group(Fixture());
            var src = new LevelSources { Reference=reference, Current=LevelGlobals.From(Fixture()), Hard=LevelGlobals.From(Fixture()), HardBot=reference };
            Field(src,"BaselineBot",baseline); Field(src,"BaselineLevel",EBotLevel.Easy);
            Check(BotLevels.Badge(group,src)==(EBotLevel.Easy,false,false), "untouched easy labelled custom");
            var knob=BotQuickSettings.All.First(k=>k.Id=="sight");
            Check(!BotLevels.KnobChanged(knob,group,src), "untouched easy marked changed");
            group.Settings[ESainBotDifficulty.hard].Core.VisibleDistance=300;
            Check(BotLevels.Badge(group,src)==(EBotLevel.Easy,true,false), "adjusted easy lost its family");
            BotLevels.ResetKnobToBaseline(knob,group,src);
            Check(group.Settings[ESainBotDifficulty.hard].Core.VisibleDistance==250, "reset flattened easy slots");
        });
        Test("global vanilla overrides stored SAIN and preserves saved bot values", () =>
        {
            var settings = new VanillaBotSettings {VanillaScavs=true}; var group = Group(Fixture());
            var state=Call("BotAiPolicy","Resolve",ESainWildSpawnType.assault,settings,group,false);
            Check(Member(state,"Mode").ToString()=="GlobalVanilla", "global vanilla ignored");
            Check(!(bool)Member(state,"CanEditSain") && !(bool)Member(state,"CanChooseAI"), "locked bot editable");
            settings.VanillaScavs=false;
            state=Call("BotAiPolicy","Resolve",ESainWildSpawnType.assault,settings,group,false);
            Check(Member(state,"Mode").ToString()=="Sain", "global removal did not restore stored choice");
            Check(Group(Fixture()).DifficultyModifier==group.DifficultyModifier, "policy mutated stored setting");
        });
        Test("Zombie Tagilla runs SAIN like Tagilla and follows the boss toggle; ordinary zombies stay fixed", () =>
        {
            var sain=Call("BotAiPolicy","Resolve",ESainWildSpawnType.infectedTagilla,new VanillaBotSettings(),Group(Fixture()),false);
            Check(Member(sain,"Mode").ToString()=="Sain","zombie Tagilla should be on SAIN");
            var boss=Call("BotAiPolicy","Resolve",ESainWildSpawnType.infectedTagilla,new VanillaBotSettings{VanillaBosses=true},Group(Fixture()),false);
            Check(Member(boss,"Mode").ToString()=="GlobalVanilla","Vanilla Bosses should also cover the zombie Tagilla");
        });
        Test("Zryachiy guards and ordinary snipers stay vanilla even if stored choice says SAIN", () =>
        {
            foreach(var role in new[]{ESainWildSpawnType.bossZryachiy,ESainWildSpawnType.followerZryachiy,ESainWildSpawnType.peacefullZryachiyEvent,ESainWildSpawnType.ravangeZryachiyEvent,ESainWildSpawnType.marksman,ESainWildSpawnType.infectedAssault,ESainWildSpawnType.infectedPmc,ESainWildSpawnType.infectedCivil,ESainWildSpawnType.infectedLaborant})
            {
                var state=Call("BotAiPolicy","Resolve",role,new VanillaBotSettings(),Group(Fixture()),false);
                Check(Member(state,"Mode").ToString()=="AlwaysVanilla", role+" not protected");
                Check(!(bool)Member(state,"CanChooseAI"),role+" may be changed to SAIN");
                Check(BotAiPolicy.VanillaReason(role,true)!=null,role+" has no reason to show");
            }
        });
        Test("SeasonBackport's boss, guard and phantom are fixed on the game's AI and have Korean names", () =>
        {
            foreach(var (role,id) in new[]{(ESainWildSpawnType.bossPovadyr,86),(ESainWildSpawnType.followerPovadyr,87),(ESainWildSpawnType.followerPovadyrPhantom,88)})
            {
                Check((int)role==id,role+" has the wrong number");
                Check(BotAiPolicy.Resolve(role,new VanillaBotSettings(),Group(Fixture())).Mode==BotAiMode.AlwaysVanilla,role+" not protected");
                Check(BotAiPolicy.VanillaReason(role,true)!=null,role+" has no reason to show");
                Check(SAIN.Editor.BotNames.HasKorean(role.ToString()),role+" has no Korean name");
            }
        });
        Test("Smugglers are an ordinary SAIN type, not fixed vanilla", () =>
        {
            var state=Call("BotAiPolicy","Resolve",ESainWildSpawnType.arenaFighterEvent,new VanillaBotSettings(),Group(Fixture()),false);
            Check(Member(state,"Mode").ToString()=="Sain", "smuggler is not SAIN by default");
            Check((bool)Member(state,"CanEditSain"), "smuggler settings not editable");
        });
        Test("Black Division default pool is Chad and GigaChad while Wedge is GigaChad", () =>
        {
            foreach(var role in new[]{848420,848421,848422,848423,848426})
                Check(Pool((ESainWildSpawnType)role,new SAINMindSettings()).SequenceEqual(new[]{EPersonality.Chad,EPersonality.GigaChad}),"wrong default pool for "+role);
            Check(Pool((ESainWildSpawnType)848424,new SAINMindSettings()).SequenceEqual(new[]{EPersonality.GigaChad}),"Wedge must start GigaChad");
        });
        Test("the game's own factions are recognised by type id and share the modded factions' defaults", () =>
        {
            var want=new Dictionary<ERoleFaction,ESainWildSpawnType[]>
            {
                [ERoleFaction.BlackDivision]=new[]{ESainWildSpawnType.blackDivision,ESainWildSpawnType.pmcBotBlackDiv,ESainWildSpawnType.pmcBotBlackDivSeason,ESainWildSpawnType.bossWedge,ESainWildSpawnType.bossWedgeLab,ESainWildSpawnType.followerWedgeLab,(ESainWildSpawnType)848420,(ESainWildSpawnType)848426},
                [ERoleFaction.RUAF]=new[]{ESainWildSpawnType.vsRF,ESainWildSpawnType.vsRFSniper,ESainWildSpawnType.vsRFFight},
                [ERoleFaction.UNTAR]=new[]{ESainWildSpawnType.peacemaker},
                [ERoleFaction.Rogue]=new[]{ESainWildSpawnType.exUsec,ESainWildSpawnType.exUsecFree},
            };
            foreach(var role in Enum.GetValues<ESainWildSpawnType>().Concat(new[]{(ESainWildSpawnType)848420,(ESainWildSpawnType)848426}))
            {
                var expected=want.FirstOrDefault(p=>p.Value.Contains(role)).Key;
                Check(RoleFactions.Of(role)==expected,role+" is "+RoleFactions.Of(role)+", expected "+expected);
            }
            foreach(var role in new[]{ESainWildSpawnType.blackDivision,ESainWildSpawnType.pmcBotBlackDiv,ESainWildSpawnType.pmcBotBlackDivSeason,ESainWildSpawnType.followerWedgeLab})
                Check(Pool(role,new SAINMindSettings()).SequenceEqual(new[]{EPersonality.Chad,EPersonality.GigaChad}),"wrong default pool for "+role);
            foreach(var role in new[]{ESainWildSpawnType.bossWedge,ESainWildSpawnType.bossWedgeLab})
                Check(Pool(role,new SAINMindSettings()).SequenceEqual(new[]{EPersonality.GigaChad}),role+" must start GigaChad");
        });
        Test("every type fixed or started on the game's AI says why", () =>
        {
            foreach(var role in Enum.GetValues<ESainWildSpawnType>())
            {
                bool want=BotAiPolicy.AlwaysVanillaRoles.Contains(role)||RoleFactions.StartsOnGameAI(role);
                Check(BotAiPolicy.VanillaReason(role,true)!=null==want&&BotAiPolicy.VanillaReason(role,false)!=null==want,role+" reason");
            }
        });
        Test("new event and scenery types stay on the game's AI, the free rogue follows the rogue switch", () =>
        {
            foreach(var role in new[]{ESainWildSpawnType.infectedScreamer,ESainWildSpawnType.civilian,ESainWildSpawnType.sentry,ESainWildSpawnType.assaultTutorial})
                Check(BotAiPolicy.Resolve(role,new VanillaBotSettings(),Group(Fixture())).Mode==BotAiMode.AlwaysVanilla,role+" not protected");
            Check(BotAiPolicy.Resolve(ESainWildSpawnType.exUsecFree,new VanillaBotSettings{VanillaRogues=true},Group(Fixture())).Mode==BotAiMode.GlobalVanilla,"exUsecFree ignores the rogue switch");
            Check(BotAiPolicy.Resolve(ESainWildSpawnType.blackDivision,new VanillaBotSettings(),Group(Fixture())).Mode==BotAiMode.Sain,"Black Division is not SAIN");
        });
        Test("personality pool supports automatic single and sanitized multiple choices", () =>
        {
            var mind=new SAINMindSettings();
            Field(mind,"PersonalityPool",new List<EPersonality>());
            Check(Pool((ESainWildSpawnType)848420,mind).Count==0,"empty explicit pool must mean automatic");
            Field(mind,"PersonalityPool",new List<EPersonality>{EPersonality.Chad,EPersonality.Chad,EPersonality.None,(EPersonality)999,EPersonality.GigaChad});
            Check(Pool(ESainWildSpawnType.pmcUSEC,mind).SequenceEqual(new[]{EPersonality.Chad,EPersonality.GigaChad}),"pool not sanitized");
            Field(mind,"PersonalityPool",null); mind.PersonalityOverride=EPersonality.Rat;
            Check(Pool((ESainWildSpawnType)848420,mind).SequenceEqual(new[]{EPersonality.Rat}),"legacy user selection overwritten");
        });
        Test("personality pool selection skips disabled choices and falls back when none remain", () =>
        {
            var mind=new SAINMindSettings();Field(mind,"PersonalityPool",new List<EPersonality>{EPersonality.Chad,EPersonality.GigaChad});
            var method=SharedType("BotPersonalityPool").GetMethod("TryPick");Check(method!=null,"TryPick missing");
            for(int i=0;i<8;i++)
            {
                object[] args={ESainWildSpawnType.pmcUSEC,mind,(Func<EPersonality,bool>)(p=>p==EPersonality.Chad),i,EPersonality.None};
                Check((bool)method.Invoke(null,args) && (EPersonality)args[4]==EPersonality.Chad,"disabled candidate picked");
            }
            object[] none={ESainWildSpawnType.pmcUSEC,mind,(Func<EPersonality,bool>)(_=>false),0,EPersonality.None};
            Check(!(bool)method.Invoke(null,none),"all-disabled pool did not return to automatic assignment");
        });
        Test("personality pools are deep copied by snapshot restore and original reset", () =>
        {
            var group=Group(Fixture());var slot=group.Settings[ESainBotDifficulty.normal];
            Field(slot.Mind,"PersonalityPool",new List<EPersonality>{EPersonality.Chad,EPersonality.GigaChad});
            var saved=BotLevels.Snapshot(group);
            ((List<EPersonality>)Member(slot.Mind,"PersonalityPool")).Clear();
            Check(((List<EPersonality>)Member(saved.Settings[ESainBotDifficulty.normal].Mind,"PersonalityPool")).Count==2,"snapshot aliases pool");
            BotLevels.RestoreSaved(group,saved);
            Check(((List<EPersonality>)Member(slot.Mind,"PersonalityPool")).Count==2,"restore lost pool");
        });
    }
}
