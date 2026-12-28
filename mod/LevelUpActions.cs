using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Prerequisites;
using Kingmaker.UI.MVVM._VM.CharGen;
using Kingmaker.UI.MVVM._VM.CharGen.Phases;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.AbilityScores;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.Class;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.FeatureSelector;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.Mythic;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.Skills;
using Kingmaker.UI.MVVM._VM.CharGen.Phases.Spells;
using Kingmaker.UnitLogic.Class.LevelUp;
using Newtonsoft.Json.Linq;

namespace WrathStateExport
{
    // Auswahl im offenen Level-Up-Fenster über dieselben Ansichtsmodelle wie ein Klick.
    internal static partial class LevelUp
    {
        private static bool Matches(string search, string name, string bp) =>
            search == null || (name?.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0)
            || (bp?.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);

        private static List<Obj> Prerequisites(BlueprintScriptableObject blueprint, FeatureSelectionState selection, LevelUpController controller) =>
            blueprint?.ComponentsArray.OfType<Prerequisite>().Where(p => !p.HideInUI).Select(p => U.Safe(() => new Obj()
                .Set("text", U.Clean(p.GetUIText(controller.Preview.Descriptor)))
                .Set("met", p.Check(selection, controller.Preview.Descriptor, controller.State))))
            .Where(x => x != null).ToList();

        public static void CheckAllowed()
        {
            if (!Main.Config.AllowWrites)
                throw new ApiError(403, "Schreibaktionen sind aus. In den Mod-Einstellungen (Unity Mod Manager) einschalten.");
            U.RequireSave();
            if (Game.Instance.Player.IsInCombat) throw new ApiError(409, "Im Kampf nicht möglich.");
        }

        private static void Open(out CharGenVM window, out LevelUpController controller)
        {
            window = Window();
            controller = window == null ? null : U.Field(window, "m_LevelUpController") as LevelUpController;
            if (controller == null) throw new ApiError(409, "Kein Level-Up-Fenster offen.");
            if (controller.FollowPlan)
                throw new ApiError(409, "Der automatische Stufenaufstieg ist aktiv. Bitte zuerst im Fenster abschalten.");
        }

        private class Candidate
        {
            public string Name, Bp;
            public bool Selectable;
            public Action Pick;
        }

        public static Obj Select(JObject p)
        {
            Open(out var window, out var controller);
            var option = (string)p["option"];
            var pageName = (string)p["page"];
            var remove = p["remove"]?.Type == JTokenType.Boolean && (bool)p["remove"];
            const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;

            if (!string.IsNullOrEmpty(pageName))
            {
                var pages = window.PhasesCollection.ToList();
                var target = int.TryParse(pageName, out var number)
                    ? pages.Skip(number - 1).Take(number > 0 ? 1 : 0).ToList()
                    : pages.Where(x => pageName.Equals(U.Clean(x.PhaseName.Value), ic)).ToList();
                if (target.Count != 1)
                    throw new ApiError(404, target.Count > 1 ? "Mehrere Seiten heißen so, bitte die Nummer angeben." : "Seite nicht gefunden: " + pageName,
                        pages.Select((x, i) => (i + 1) + " " + U.Clean(x.PhaseName.Value)).ToList());
                if (!target[0].IsAvailable.Value) throw new ApiError(409, "Diese Seite ist noch gesperrt: erst die vorherigen abschließen.");
                target[0].SetSelectedFromView(true);
                return new Obj().Set("page", pageName);
            }
            if (string.IsNullOrEmpty(option)) throw new ApiError(400, "Feld fehlt: option oder page");

            var candidates = Candidates(window.CurrentPhaseVM.Value, remove);
            var hits = candidates.Where(c => option.Equals(c.Name, ic) || option.Equals(c.Bp, ic)).ToList();
            if (hits.Count == 0) throw new ApiError(404, "Option auf der aktuellen Seite nicht gefunden: " + option);
            if (hits.Count > 1)
                throw new ApiError(409, "Name nicht eindeutig, bitte bp angeben.", hits.Select(c => c.Name + " | " + c.Bp).ToList());
            if (!hits[0].Selectable) throw new ApiError(409, "Nicht wählbar: " + hits[0].Name);
            hits[0].Pick();
            return new Obj().Set(remove ? "removed" : "selected", hits[0].Name);
        }

        private static List<Candidate> Candidates(CharGenPhaseBaseVM page, bool remove)
        {
            var list = new List<Candidate>();
            var removable = page is CharGenSkillsPhaseVM || page is CharGenAbilityScoresVM || page is CharGenSpellsPhaseVM;
            if (remove && !removable)
                throw new ApiError(409, "Zurücknehmen geht nur bei Fertigkeiten, Attributen und Zaubern; sonst eine andere Option wählen.");
            switch (page)
            {
                case CharGenFeatureSelectorPhaseVM features:
                    for (var s = features.FeatureSelectorStateVM; s != null; s = s.NestedList)
                    {
                        if (!(U.Field(s, "m_SelectionItemVMCollection") is IEnumerable<CharGenFeatureSelectorItemVM> items)) continue;
                        list.AddRange(items.Select(i => new Candidate
                        {
                            // Bei Auswahlen mit Zusatz (z. B. Waffenfokus -> Waffe) zählt der angezeigte Name.
                            Name = U.Clean(i.FeatureName), Bp = i.Feature.Feature?.name, Selectable = i.IsAvailable.Value,
                            Pick = () => { i.SetSelectedFromView(true); if (i.HasNesting) i.SetExpanded(true); }
                        }));
                    }
                    break;
                case CharGenClassPhaseVM classes:
                    var selected = classes.SelectedClassVM.Value;
                    foreach (var i in classes.ExtractNestedEntities().OfType<CharGenClassSelectorItemVM>())
                        list.Add(new Candidate
                        {
                            Name = U.Clean(i.DisplayName), Bp = i.Class.name, Selectable = i.IsAvailible && i.PrerequisitesDone,
                            Pick = () => { i.SetSelectedFromView(true); if (i.HasNesting) i.SetExpanded(true); }
                        });
                    // Archetypen der gewählten Klasse, sobald das Fenster sie aufgeklappt hat.
                    if (selected != null && classes.ClassSelector != null
                        && classes.ClassSelector.NestedEntityCollections.TryGetValue(selected, out var nested))
                        list.AddRange(nested.OfType<CharGenClassSelectorItemVM>().Where(a => a.Archetype != null).Select(a => new Candidate
                        {
                            Name = U.Text(() => a.Archetype.Name), Bp = a.Archetype.name, Selectable = a.IsAvailible,
                            Pick = () => a.SetSelectedFromView(true)
                        }));
                    break;
                case CharGenSkillsPhaseVM skills:
                    list.AddRange(skills.SkillAllocators.Select(a => new Candidate
                    {
                        Name = U.Clean(a.Name.Value), Selectable = remove ? a.CanRemove.Value : a.CanAdd.Value,
                        Pick = () => { if (remove) a.TryDecreaseValue(); else a.TryIncreaseValue(); }
                    }));
                    break;
                case CharGenAbilityScoresVM scores:
                    list.AddRange(scores.AbilityScoreAllocators.Select(a => new Candidate
                    {
                        Name = U.Clean(a.Name.Value), Selectable = remove ? a.CanRemove.Value : a.CanAdd.Value,
                        Pick = () => { if (remove) a.TryDecreaseValue(); else a.TryIncreaseValue(); }
                    }));
                    break;
                case CharGenSpellsPhaseVM spells:
                    var full = spells.SelectedSpellVMs.Count >= spells.AvailableSpellCount.Value;
                    foreach (var i in spells.SpellsSelector.Value?.EntitiesCollection ?? Enumerable.Empty<CharGenSpellSelectorItemVM>())
                        list.Add(new Candidate
                        {
                            Name = U.Clean(i.DisplayName), Bp = i.Spell?.name,
                            Selectable = remove ? i.IsSelected.Value : i.IsAvailable.Value && !i.IsSelected.Value && !full,
                            Pick = () => i.SetSelected(!remove)
                        });
                    break;
                case CharGenMythicPhaseVM mythic:
                    foreach (var i in mythic.MythicSelector.Value?.EntitiesCollection ?? Enumerable.Empty<CharGenMythicSelectorItemVM>())
                        list.Add(new Candidate
                        {
                            Name = U.Clean(i.DisplayName), Bp = i.Class?.name, Selectable = i.IsAvailibleToSelect,
                            Pick = () => i.SetSelectedFromView(true)
                        });
                    break;
                default:
                    throw new ApiError(409, "Diese Seite kann nicht ferngesteuert werden.");
            }
            return list;
        }

        public static Obj Confirm(JObject p)
        {
            Open(out var window, out var controller);
            var open = window.PhasesCollection.Where(x => !x.IsCompletedAndAvailible.Value).Select(x => U.Clean(x.PhaseName.Value)).ToList();
            if (open.Count > 0 || !controller.State.IsComplete())
                throw new ApiError(409, "Noch nicht alles gewählt.", open);
            var result = new Obj().Set("unit", U.Text(() => controller.Unit.CharacterName))
                .Set("characterLevel", controller.State.NextCharacterLevel)
                .Set("mythicLevel", controller.State.NextMythicLevel)
                .Set("chosen", Chosen(controller));
            window.Complete();
            return result.Set("confirmed", true);
        }
    }
}
