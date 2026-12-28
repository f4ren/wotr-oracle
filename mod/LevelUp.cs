using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.Blueprints.Root;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UI.MVVM._VM.CharGen;
using Kingmaker.UI.MVVM._VM.CharGen.Phases;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.AbilityScores;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.Class;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.FeatureSelector;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.Mythic;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.Skills;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.Spells;
using Kingmaker.UnitLogic.Class.LevelUp;

namespace WrathStateExport
{
    // Liest nur, was das Level-Up-Fenster bereits aufgebaut hat.
    internal static partial class LevelUp
    {
        internal static CharGenVM Window()
        {
            var ui = Game.Instance.RootUiContext;
            return new[]
                {
                    ui.InGameVM?.StaticPartVM?.CharGenContextVM,
                    ui.GlobalMapVM?.CharGenContextVM,
                    ui.MainMenuVM?.CharGenContextVM
                }
                .Select(c => c?.CharGenVM.Value).FirstOrDefault(v => v != null);
        }

        public static object Read(string search)
        {
            // Die Charaktererstellung im Hauptmenü ist auch ohne Spielstand lesbar.
            var window = Window();
            if (window == null)
            {
                U.RequireSave();
                return new Obj().Set("open", false);
            }
            var controller = U.Field(window, "m_LevelUpController") as LevelUpController;
            if (controller == null) return new Obj().Set("open", false);
            var state = controller.State;
            var page = window.CurrentPhaseVM.Value;

            return new Obj().Set("open", true)
                .Set("unit", U.Text(() => controller.Unit.CharacterName))
                .Set("mode", state.Mode.ToString())
                .Set("characterLevel", state.NextCharacterLevel)
                .Set("mythicLevel", state.NextMythicLevel)
                .Set("pages", window.PhasesCollection.Select((p, index) => new Obj()
                    .Set("nr", index + 1)
                    .Set("name", U.Text(() => p.PhaseName.Value))
                    .Set("done", p.IsCompleted.Value)
                    .Set("active", p == page ? (object)true : null)).ToList())
                .Set("page", page == null ? null : Page(page, controller, search))
                .Set("chosen", Chosen(controller));
        }

        private static Obj Page(CharGenPhaseBaseVM page, LevelUpController controller, string search)
        {
            var state = controller.State;
            var result = new Obj().Set("name", U.Text(() => page.PhaseName.Value)).Set("kind", page.GetType().Name);
            switch (page)
            {
                case CharGenFeatureSelectorPhaseVM features:
                    // Verschachtelte Auswahl (z. B. Waffenfokus -> Waffe): tiefste Ebene ist die aktuelle.
                    var levels = new List<Obj>();
                    for (var s = features.FeatureSelectorStateVM; s != null; s = s.NestedList)
                    {
                        if (!(U.Field(s, "m_SelectionItemVMCollection") is IEnumerable<CharGenFeatureSelectorItemVM> items)) continue;
                        var list = items.Where(i => Matches(search, U.Clean(i.FeatureName), i.Feature.Feature?.name)).ToList();
                        var selection = s.SelectionState;
                        // Kurzfassung bei langen Listen; mit ?suche= kommen die vollen Texte.
                        var length = search != null ? 2000 : list.Count > 25 ? 100 : 300;
                        levels.Add(new Obj()
                            .Set("selected", U.Clean(s.SelectedItemVM.Value?.FeatureName))
                            .Set("options", list.Select(i => new Obj()
                                .Set("name", U.Clean(i.FeatureName))
                                .Set("bp", i.Feature.Feature?.name)
                                .Set("param", i.Feature.Param == null ? null : U.Clean(i.Feature.Name))
                                .Set("selectable", i.IsAvailable.Value)
                                .Set("prerequisites", Prerequisites(i.Feature.Feature, selection, controller))
                                .Set("description", U.Safe(() => U.Short(i.FeatureDescription, length)))).ToList()));
                    }
                    result.Set("selection", levels);
                    break;
                case CharGenClassPhaseVM classes:
                    result.Set("options", classes.ExtractNestedEntities().OfType<CharGenClassSelectorItemVM>().Select(i => new Obj()
                        .Set("name", U.Clean(i.DisplayName))
                        .Set("bp", i.Class.name)
                        .Set("level", i.Level)
                        .Set("selectable", i.IsAvailible && i.PrerequisitesDone)
                        .Set("prerequisites", Prerequisites(i.Class, null, controller))
                        .Set("description", U.Safe(() => U.Short(i.Class.Description, 300)))).ToList());
                    var selected = classes.SelectedClassVM.Value;
                    if (selected != null)
                        result.Set("archetypesOfSelectedClass", selected.Class.Archetypes
                            .Where(a => !a.HiddenInUI)
                            .Select(a => U.Named(() => a.Name, a).Set("description", U.Safe(() => U.Short(a.Description, 200)))).ToList());
                    break;
                case CharGenSkillsPhaseVM skills:
                    result.Set("pointsLeft", state.SkillPointsRemaining)
                        .Set("options", skills.SkillAllocators.Select(a => new Obj()
                            .Set("name", U.Clean(a.Name.Value))
                            .Set("ranks", a.Stat.Value?.BaseValue)
                            .Set("total", a.Stat.Value?.ModifiedValue)
                            .Set("classSkill", a.IsClassSkill.Value ? (object)true : null)
                            .Set("canAdd", a.CanAdd.Value).Set("canRemove", a.CanRemove.Value)).ToList());
                    break;
                case CharGenAbilityScoresVM scores:
                    result.Set("pointsLeft", state.StatsDistribution.Available ? (object)state.StatsDistribution.Points : state.AttributePoints)
                        .Set("options", scores.AbilityScoreAllocators.Select(a => new Obj()
                            .Set("name", U.Clean(a.Name.Value))
                            .Set("value", a.Stat.Value?.ModifiedValue)
                            .Set("canAdd", a.CanAdd.Value).Set("canRemove", a.CanRemove.Value)).ToList());
                    break;
                case CharGenSpellsPhaseVM spells:
                    var spellItems = spells.SpellsSelector.Value?.EntitiesCollection;
                    result.Set("toChoose", spells.AvailableSpellCount.Value)
                        .Set("options", spellItems?.Where(i => Matches(search, U.Clean(i.DisplayName), i.Spell?.name)).Select(i => new Obj()
                            .Set("name", U.Clean(i.DisplayName)).Set("bp", i.Spell?.name).Set("level", i.Level)
                            .Set("school", U.Clean(i.SchoolName))
                            .Set("selectable", i.IsAvailable.Value)
                            .Set("description", U.Safe(() => U.Short(i.Spell.Description, search != null ? 2000 : 150)))
                            .Set("selected", i.IsSelected.Value ? (object)true : null)
                            .Set("known", i.HasInSpellbook ? (object)true : null)).ToList());
                    break;
                case CharGenMythicPhaseVM mythic:
                    result.Set("options", mythic.MythicSelector.Value?.EntitiesCollection.Select(i => new Obj()
                        .Set("name", U.Clean(i.DisplayName)).Set("bp", i.Class?.name)
                        .Set("selectable", i.IsAvailibleToSelect)
                        .Set("description", U.Safe(() => U.Short(i.Class.Description, 300)))
                        .Set("selected", i.IsSelected.Value ? (object)true : null)).ToList());
                    break;
                default:
                    result.Set("note", "Für diese Seite werden keine Optionen ausgelesen");
                    break;
            }
            return result;
        }

        private static Obj Chosen(LevelUpController controller)
        {
            var state = controller.State;
            var cls = state.SelectedClass;
            var progression = controller.Preview?.Progression;
            return new Obj()
                .Set("class", cls == null ? null : U.Named(() => cls.Name, cls))
                .Set("archetypes", cls == null ? null : progression?.GetClassData(cls)?.Archetypes
                    .Select(a => U.Named(() => a.Name, a)).ToList())
                .Set("selections", state.Selections.Where(s => s.SelectedItem != null).Select(s => new Obj()
                    .Set("from", U.Text(() => (s.Selection as Kingmaker.Blueprints.Classes.BlueprintFeatureBase)?.Name))
                    .Set("name", U.Text(() => s.SelectedItem.Name))
                    .Set("bp", s.SelectedItem.Feature?.name)).ToList())
                .Set("spells", state.SpellSelections.SelectMany(d =>
                        d.LevelCount.Where(l => l != null).SelectMany(l => l.SpellSelections)
                            .Concat(d.ExtraSelected ?? new Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility[0]))
                    .Where(x => x != null).Select(x => U.Named(() => x.Name, x)).ToList())
                .Set("skillPointsLeft", state.SkillPointsRemaining);
        }
    }
}
