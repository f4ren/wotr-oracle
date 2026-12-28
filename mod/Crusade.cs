using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.Armies;
using Kingmaker.Armies.State;
using Kingmaker.Armies.Blueprints;
using Kingmaker.Armies.TacticalCombat.LeaderSkills;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.Kingdom;
using Kingmaker.Kingdom.Blueprints;
using Kingmaker.Kingdom.Tasks;

namespace WrathStateExport
{
    // Kreuzzugsverwaltung. Gelesen werden nur gespeicherte Werte, nichts wird geplant, gewählt oder angestoßen.
    internal static class Crusade
    {
        private static Obj Resources(KingdomResourcesAmount r) =>
            new Obj().Set("finances", r.Finances).Set("materials", r.Materials).Set("favors", r.Favors);

        private static object Cost(Func<KingdomResourcesAmount> f) =>
            U.Safe(() => { var r = f(); return r.Any() ? (object)Resources(r) : null; });

        public static object Read()
        {
            U.RequireSave();
            var k = Game.Instance.Player.Kingdom;
            if (k == null) return new Obj().Set("founded", false);
            var today = k.CurrentDay;

            var result = new Obj().Set("founded", true)
                .Set("day", today)
                .Set("resources", Resources(k.Resources))
                .Set("incomePerTurn", U.Safe(() => Resources(k.ResourcesPerTurn)))
                .Set("morale", U.Safe(() => new Obj().Set("value", k.MoraleState.CurrentValue)
                    .Set("min", k.MoraleState.MinValue).Set("max", k.MoraleState.MaxValue)));

            // Die vier Ränge des Stabsrats.
            result.Set("council", k.Stats.Select(s => U.Safe(() => new Obj()
                .Set("area", s.Type.ToString()).Set("rank", s.Rank))).Where(x => x != null).ToList());

            result.Set("running", k.ActiveTasks.Where(t => t.IsInProgress).Select(t => U.Safe(() => new Obj()
                .Set("name", (t as KingdomTaskEvent) != null ? U.Text(() => ((KingdomTaskEvent)t).Event.FullName) : U.Text(() => t.Name))
                .Set("bp", (t as KingdomTaskEvent)?.Event.EventBlueprint.name)
                .Set("area", t.AssignedLeader?.Type.ToString())
                .Set("daysLeft", Math.Max(0, t.EndsOn - today)))).Where(x => x != null).ToList());

            result.Set("open", k.ActiveEvents.Where(e => !e.IsFinished && e.AssociatedTask?.IsInProgress != true)
                .Select(e => U.Safe(() => Open(e))).Where(x => x != null).ToList());

            result.Set("settlements", k.SettlementsManager.Settlements.Select(s => U.Safe(() => new Obj()
                .Set("name", U.Text(() => s.Name))
                .Set("level", s.Level.ToString())
                .Set("underSiege", s.UnderSiege ? (object)true : null)
                .Set("buildings", s.Buildings.Select(b => U.Named(() => b.Blueprint.Name, b.Blueprint)
                    .Set("building", b.IsFinished ? null : (object)true)).ToList()))).Where(x => x != null).ToList());

            var armies = new List<Obj>();
            var enemies = new List<Obj>();
            foreach (var mapState in Game.Instance.Player.AllGlobalMaps)
            {
                var map = new WorldMap(mapState);
                var alive = mapState.Armies.Where(a => !a.IsDestroy).ToList();
                // Feinde nur, soweit das Spiel sie aufgedeckt hat.
                var foes = alive.Where(a => a.Data.Faction == ArmyFaction.Demons && a.IsRevealed)
                    .ToList();
                for (int i = 0; i < foes.Count; i++)
                {
                    var foe = foes[i];
                    enemies.Add(U.Safe(() => Army(foe.Data).Set("id", "F" + (enemies.Count + 1))
                        .Set("position", map.Position(foe.Position))
                        .Set("garrison", foe.IsGarrison ? (object)true : null), new Obj()));
                }
                var first = enemies.Count - foes.Count;
                foreach (var own in alive.Where(a => a.Data.Faction == ArmyFaction.Crusaders))
                    armies.Add(U.Safe(() => Army(own.Data)
                        .Set("position", map.Position(own.Position))
                        .Set("movementPoints", (int)own.MovementPoints)
                        .Set("garrison", own.IsGarrison ? (object)true : null)
                        .Set("nearestEnemies", foes.Select((f, i) => new { id = "F" + (first + i + 1), cost = map.Cost(own.Position, f.Position) })
                            .Where(x => x.cost.HasValue).OrderBy(x => x.cost.Value).Take(5)
                            .Select(x => new Obj().Set("id", x.id).Set("cost", x.cost.Value)).ToList()), new Obj()));
            }
            result.Set("armies", armies);
            result.Set("visibleEnemies", enemies);
            result.Set("movementNote", armies.Count == 0 ? null :
                "cost und movementPoints in derselben Einheit; Wege nur über aufgedeckte, offene Strecken");

            result.Set("generals", Game.Instance.Player.ArmyLeadersManager.Leaders
                .Where(l => l.Faction == ArmyFaction.Crusaders)
                .Select(l => U.Safe(() => General(l))).Where(x => x != null).ToList());
            return result;
        }

        private static Obj Open(KingdomEvent e)
        {
            var bp = e.EventBlueprint;
            var result = new Obj()
                .Set("name", U.Text(() => e.FullName) ?? bp.name)
                .Set("bp", bp.name)
                .Set("kind", bp is BlueprintKingdomProject ? "Projekt" : "Ereignis")
                .Set("description", U.Safe(() => U.Short(bp.InitialDescription, 300)))
                .Set("since", e.StartedOn)
                .Set("cost", Cost(e.CalculateCost))
                .Set("durationDays", U.Safe(() => (object)e.CalculateResolutionTime()));
            if (bp is BlueprintCrusadeEvent crusade)
            {
                var choices = new List<Obj>();
                var hidden = 0;
                foreach (var solution in crusade.EventSolutions)
                {
                    var choice = U.Safe(() => Option(solution));
                    if (choice != null) choices.Add(choice); else hidden++;
                }
                result.Set("choices", choices).Set("hiddenChoices", hidden > 0 ? (object)hidden : null);
            }
            else
                result.Set("solvableBy", U.Safe(() => bp.Solutions.Entries.Where(s => s.CanBeSolved)
                    .Select(s => s.Leader.ToString()).ToList()));
            if (bp is BlueprintKingdomProject project)
                result.Set("effects", U.Text(() => project.MechanicalDescription));
            return result;
        }

        // Wie das Ereignisfenster: gesperrte Optionen nur, wenn das Spiel einen Platzhalter dafür zeigt.
        private static Obj Option(EventSolution solution)
        {
            bool? available = null;
            try { available = solution.IsAvail; }
            catch (Exception e) { Main.Mod.Logger.Log("Lesefehler: " + e.Message); }
            if (available == false)
            {
                if (solution.UnavailingBehaviour != UnavailingBehaviour.ShowPlaceholder) return null;
                return new Obj().Set("available", false)
                    .Set("requirements", U.Text(() => solution.UnavailingPlaceholder) ?? U.Unknown)
                    .Set("effects", U.Unknown);
            }
            var choice = U.Choice(() => solution.SolutionText);
            if (choice == null) return null;
            var conditions = (U.Field(solution, "m_AvailConditions") as ConditionsChecker)?.HasConditions;
            return choice.Set("available", available.HasValue ? (object)available.Value : U.Unknown)
                .Set("requirements", conditions == false ? "keine" : "nicht ermittelbar (Bedingung wird vom Spiel nicht angezeigt)");
        }

        private static Obj Army(ArmyData data) => new Obj()
            .Set("name", U.Text(() => data.ArmyName?.ArmyName))
            .Set("general", U.Text(() => data.Leader?.LocalizedName))
            .Set("squads", data.Squads.Select(s => U.Named(() => s.Unit.CharacterName, s.Unit).Set("count", s.Count)).ToList());

        private static Obj Skill(BlueprintLeaderSkill s) => U.Named(() => s.LocalizedName, s)
            .Set("description", U.Text(() => s.LocalizedDescription));

        // Aufstiegsangebot ohne das Fenster zu öffnen. GetGuaranteedSkillsForLevelup wird nicht
        // aufgerufen, weil es den Zusatzbonus auswürfelt.
        private static Obj LevelUpOffer(ArmyLeader l)
        {
            var next = l.Blueprint.LeaderProgression.GetLevel(l.Level + 1);
            var fixedSkill = (U.Field(next, "m_GuaranteedSkill") as BlueprintLeaderSkillReference)?.Get();
            var bonusPool = l.Skills
                .Select(s => s.GetComponent<LeaderExpBonus>()?.GetBonusSkills(l.Level + 1)?.Get())
                .Where(list => list != null)
                .SelectMany(list => list.SelectSkillsForLevelup(l)).Distinct().Select(Skill).ToList();
            return new Obj()
                .Set("newLevel", l.Level + 1)
                .Set("chooseOne", next.GetSkillsToChooseForLevelup(l)?.Select(Skill).ToList())
                .Set("automatic", fixedSkill == null ? null : Skill(fixedSkill))
                .Set("randomBonusOneOf", bonusPool);
        }

        private static Obj General(ArmyLeader l) => new Obj()
            .Set("name", U.Text(() => l.LocalizedName))
            .Set("level", l.Level)
            .Set("attack", l.Stats.AttackBonus.ModifiedValue)
            .Set("defense", l.Stats.DefenseBonus.ModifiedValue)
            .Set("spellStrength", l.Stats.SpellStrength.ModifiedValue)
            .Set("mana", l.Stats.CurrentMana)
            .Set("maxMana", l.Stats.MaxMana.ModifiedValue)
            .Set("leadsArmy", U.Text(() => l.Army?.ArmyName?.ArmyName))
            .Set("canLevelUp", l.IsHaveLevelup ? (object)true : null)
            .Set("levelUp", l.IsHaveLevelup ? U.Safe(() => LevelUpOffer(l)) : null)
            .Set("skills", l.Skills.Select(s => U.Named(() => s.LocalizedName, s)).ToList());
    }
}
