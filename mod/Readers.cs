using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.AreaLogic.QuestSystem;
using Kingmaker.DialogSystem;
using Kingmaker.DialogSystem.Blueprints;
using Kingmaker.Enums;
using Kingmaker.Kingdom.Blueprints;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Items;
using Kingmaker.Blueprints.Classes;
using Kingmaker.Blueprints.Classes.Selection;
using Kingmaker.Blueprints.Items.Armors;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.Blueprints.Items.Weapons;
using Kingmaker.Blueprints.Root;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Items;
using Kingmaker.Items.Slots;
using Kingmaker.Settings;
using Kingmaker.UI.Common;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Parts;

namespace WrathStateExport
{
    internal static class Readers
    {
        private static string StatName(StatType t) => U.Text(() => LocalizedTexts.Instance.Stats.GetText(t)) ?? t.ToString();

        private static string UnitName(UnitEntityData u) => U.Text(() => u.CharacterName) ?? u.Blueprint.name;

        public static object State()
        {
            U.RequireSave();
            var game = Game.Instance;
            var p = game.Player;
            var d = SettingsRoot.Difficulty;
            return new Obj()
                .Set("area", U.Named(() => game.CurrentlyLoadedArea.AreaDisplayName, game.CurrentlyLoadedArea))
                .Set("chapter", p.Chapter)
                .Set("mode", game.CurrentMode.ToString())
                .Set("playTimeHours", Math.Round(p.RealTime.TotalHours, 1))
                .Set("gameDays", Math.Round(p.GameTime.TotalDays, 1))
                .Set("gold", p.Money)
                .Set("crusadeDay", p.Kingdom == null ? null : (object)p.Kingdom.CurrentDay)
                .Set("difficulty", new Obj()
                    .Set("preset", U.Safe(() => d.GameDifficulty.GetValue().ToString()))
                    .Set("enemy", U.Safe(() => d.EnemyDifficulty.GetValue().ToString()))
                    .Set("damageToParty", U.Safe(() => (object)d.DamageToParty.GetValue()))
                    .Set("statsAdjustments", U.Safe(() => d.StatsAdjustments.GetValue().ToString())));
        }

        private static List<Obj> Classes(UnitEntityData u) => u.Progression.Classes.Select(c =>
            U.Named(() => c.CharacterClass.Name, c.CharacterClass)
                .Set("level", c.Level)
                .Set("mythic", c.CharacterClass.IsMythic ? (object)true : null)
                .Set("archetypes", c.Archetypes.Select(a => U.Named(() => a.Name, a)).ToList())).ToList();

        private static Obj Summary(UnitEntityData u)
        {
            var s = u.Stats;
            return new Obj()
                .Set("name", UnitName(u))
                .Set("bp", u.Blueprint.name)
                .Set("main", u.IsMainCharacter ? (object)true : null)
                .Set("pet", u.IsPet ? (object)true : null)
                .Set("level", u.Progression.CharacterLevel)
                .Set("mythicRank", u.Progression.MythicLevel)
                .Set("classes", Classes(u))
                .Set("hp", new Obj().Set("cur", u.HPLeft).Set("max", u.MaxHP).Set("temp", u.TemporaryHP > 0 ? (object)u.TemporaryHP : null))
                .Set("ac", s.AC.ModifiedValue)
                .Set("saves", new[] { s.SaveFortitude.ModifiedValue, s.SaveReflex.ModifiedValue, s.SaveWill.ModifiedValue })
                .Set("bab", s.BaseAttackBonus.ModifiedValue)
                .Set("canLevelUp", U.Safe(() => u.Progression.CanLevelUpNormal) ? (object)true : null)
                .Set("canLevelUpMythic", U.Safe(() => u.Progression.CanLevelUpMythic) ? (object)true : null)
                .Set("dead", u.Descriptor.State.IsDead ? (object)true : null);
        }

        private static List<UnitEntityData> KnownUnits()
        {
            var p = Game.Instance.Player;
            return p.PartyAndPets.Concat(p.AllCharacters).Distinct().ToList();
        }

        private static string Status(UnitEntityData u)
        {
            var companion = u.Get<UnitPartCompanion>() ?? u.Master?.Get<UnitPartCompanion>();
            switch (companion?.State)
            {
                case CompanionState.InParty: return "aktiv";
                case CompanionState.InPartyDetached: return "in der Gruppe, gerade getrennt";
                case CompanionState.Remote: return "reserve";
                case CompanionState.ExCompanion: return "nicht verfügbar (hat die Gruppe verlassen)";
                case CompanionState.None: return "nicht verfügbar";
                default: return u.IsMainCharacter ? "aktiv" : null;
            }
        }

        public static object Party()
        {
            U.RequireSave();
            var active = Game.Instance.Player.PartyAndPets.ToList();
            return new Obj()
                .Set("party", active.Select(u => Summary(u).Set("status", Status(u))).ToList())
                .Set("others", KnownUnits().Except(active).Select(u => new Obj()
                    .Set("name", UnitName(u)).Set("bp", u.Blueprint.name).Set("level", u.Progression.CharacterLevel)
                    .Set("status", U.Safe(() => Status(u)))).ToList());
        }

        private static UnitEntityData Find(string name)
        {
            var units = KnownUnits();
            var names = units.Select(UnitName).ToList();
            if (string.IsNullOrEmpty(name)) throw new ApiError(400, "Name fehlt: /character/{name}", names);
            const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;
            var hits = units.Where(u => UnitName(u).Equals(name, ic) || u.Blueprint.name.Equals(name, ic)).ToList();
            if (hits.Count == 0) hits = units.Where(u => UnitName(u).IndexOf(name, ic) >= 0).ToList();
            if (hits.Count == 0) throw new ApiError(404, "Charakter nicht gefunden: " + name, names);
            var party = Game.Instance.Player.PartyAndPets;
            var inParty = hits.Where(party.Contains).ToList();
            if (inParty.Count == 1) return inParty[0];
            if (hits.Count == 1) return hits[0];
            throw new ApiError(409, "Name nicht eindeutig: " + name, hits.Select(u => UnitName(u) + " / " + u.Blueprint.name).ToList());
        }

        public static object Character(string name)
        {
            U.RequireSave();
            var u = Find(name);
            var s = u.Stats;
            var result = Summary(u);
            result.Set("race", U.Text(() => u.Progression.Race?.Name));
            result.Set("alignment", U.Safe(() => u.Alignment.ValueRaw.ToString()));

            var attributes = new[] { StatType.Strength, StatType.Dexterity, StatType.Constitution, StatType.Intelligence, StatType.Wisdom, StatType.Charisma };
            result.Set("attributes", attributes.Select(t => s.GetStat(t) as ModifiableValueAttributeStat).Where(a => a != null).Select(a => new Obj()
                .Set("name", StatName(a.Type)).Set("value", a.ModifiedValue).Set("base", a.BaseValue).Set("mod", a.Bonus)
                .Set("damage", a.Damage > 0 ? (object)a.Damage : null).Set("drain", a.Drain > 0 ? (object)a.Drain : null)).ToList());

            result.Set("skills", StatTypeHelper.Skills.Select(t => s.GetStat(t) as ModifiableValueSkill).Where(k => k != null).Select(k => new Obj()
                .Set("name", StatName(k.Type)).Set("ranks", k.BaseValue).Set("total", k.ModifiedValue)
                .Set("classSkill", k.ClassSkill ? (object)true : null)).ToList());

            result.Set("defense", new Obj().Set("ac", s.AC.ModifiedValue).Set("touch", s.AC.Touch).Set("flatFooted", s.AC.FlatFooted)
                .Set("fortitude", s.SaveFortitude.ModifiedValue).Set("reflex", s.SaveReflex.ModifiedValue).Set("will", s.SaveWill.ModifiedValue));
            result.Set("offense", new Obj().Set("bab", s.BaseAttackBonus.ModifiedValue).Set("initiative", s.Initiative.ModifiedValue)
                .Set("speed", s.Speed.ModifiedValue)
                .Set("attacks", Main.Config.AttackBonuses ? Attacks(u) : null));

            Features(u, result);
            result.Set("abilities", Abilities(u));
            result.Set("spellbooks", u.Spellbooks.Select(b => U.Safe(() => Spellbook(b))).Where(b => b != null).ToList());
            result.Set("buffs", u.Descriptor.Buffs.Enumerable.Where(b => !b.Hidden).Select(b => U.Named(() => b.Name, b.Blueprint)
                .Set("rank", b.Rank > 1 ? (object)b.Rank : null)
                .Set("secondsLeft", U.Safe(() => b.IsPermanent ? null : (object)(int)b.TimeLeft.TotalSeconds))).ToList());
            result.Set("equipment", Equipment(u));
            return result;
        }

        private static List<Obj> Attacks(UnitEntityData u)
        {
            var list = new List<Obj>();
            void Add(string hand, ItemEntityWeapon weapon, UIUtilityItem.AttackHandType type)
            {
                if (weapon == null) return;
                var a = U.Safe(() => UIUtilityItem.GetAttackParametersEntity(weapon, u.Descriptor, type));
                if (a == null || a.Attacks.Count == 0) return;
                list.Add(new Obj().Set("hand", hand).Set("weapon", U.Clean(a.Name)).Set("bonus", a.Attacks)
                    .Set("damage", U.Clean(a.Damage)?.Replace("\n", "").Replace("  ", " ")).Set("crit", U.Clean(a.CritChance + " " + a.CritDamage)));
            }
            Add("main", u.Body.PrimaryHand.MaybeWeapon, UIUtilityItem.AttackHandType.Primary);
            Add("off", u.Body.SecondaryHand.MaybeWeapon, UIUtilityItem.AttackHandType.Secondary);
            foreach (var limb in u.Body.AdditionalLimbs)
                if (limb.HasWeapon) Add("natural", limb.Weapon, UIUtilityItem.AttackHandType.Additional);
            return list;
        }

        private static void Features(UnitEntityData u, Obj result)
        {
            var groups = new Dictionary<string, List<Obj>>();
            foreach (var f in u.Progression.Features)
            {
                if (U.Safe(() => f.Hidden, false) || f.Blueprint.HideInUI) continue;
                if (f.Blueprint is BlueprintFeatureSelection) continue;
                var shown = U.Text(() => f.Name);
                if (shown == null || shown == f.Blueprint.name) continue;
                var g = f.Blueprint.Groups.Select(x => x.ToString()).ToList();
                string key;
                if (g.Contains("MythicAbility")) key = "mythicAbilities";
                else if (g.Contains("MythicFeat")) key = "mythicFeats";
                else if (g.Any(x => x.EndsWith("Feat"))) key = "feats";
                else if (f.IsMythic) key = "mythicAbilities";
                else if (f.SourceRace != null) key = "racialTraits";
                else key = "classFeatures";
                if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<Obj>();
                list.Add(U.Named(() => f.Name, f.Blueprint).Set("rank", f.Rank > 1 ? (object)f.Rank : null));
            }
            foreach (var kv in groups) result.Set(kv.Key, kv.Value);
        }

        private static List<Obj> Abilities(UnitEntityData u)
        {
            object Uses(Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility bp)
            {
                var res = bp.GetComponent<AbilityResourceLogic>()?.RequiredResource;
                return res == null ? null : (object)u.Resources.GetResourceAmount(res);
            }
            var list = u.Descriptor.Abilities.Enumerable.Where(a => !a.Hidden && a.SourceItem == null)
                .Select(a => U.Named(() => a.Name, a.Blueprint).Set("usesLeft", U.Safe(() => Uses(a.Blueprint)))).ToList();
            list.AddRange(u.Descriptor.ActivatableAbilities.Enumerable.Where(a => !a.Blueprint.HiddenInUI && a.SourceItem == null)
                .Select(a => U.Named(() => a.Name, a.Blueprint).Set("toggle", true).Set("on", a.IsOn ? (object)true : null)));
            return list;
        }

        private static Obj Spell(AbilityData a) => U.Named(() => a.Name, a.Blueprint)
            .Set("metamagic", a.MetamagicData != null && a.MetamagicData.NotEmpty ? a.MetamagicData.MetamagicMask.ToString() : null);

        private static Obj Spellbook(Kingmaker.UnitLogic.Spellbook b)
        {
            var bp = b.Blueprint;
            var levels = new List<Obj>();
            for (int l = 0; l <= b.MaxSpellLevel; l++)
            {
                var known = b.GetKnownSpells(l).Concat(b.GetSpecialSpells(l)).Concat(b.GetCustomSpells(l)).Select(Spell)
                    .GroupBy(x => x["name"] + "|" + (x.TryGetValue("metamagic", out var m) ? m : null)).Select(x => x.First()).ToList();
                var prepared = bp.MemorizeSpells && !bp.IsArcanist
                    ? b.GetMemorizedSpells(l).GroupBy(slot => slot.SpellShell.Name).Select(x => new Obj()
                        .Set("name", U.Clean(x.Key)).Set("bp", x.First().SpellShell.Blueprint.name)
                        .Set("count", x.Count()).Set("ready", x.Count(slot => slot.Available))).ToList()
                    : null;
                var level = new Obj().Set("level", l);
                if (l > 0)
                {
                    level.Set("perDay", b.GetSpellsPerDay(l));
                    if (bp.Spontaneous || bp.IsArcanist) level.Set("left", b.GetSpontaneousSlots(l));
                }
                levels.Add(level.Set("known", known).Set("prepared", prepared));
            }
            return U.Named(() => bp.DisplayName, bp)
                .Set("casterLevel", b.CasterLevel)
                .Set("type", bp.IsArcanist ? "arkanist" : bp.Spontaneous ? "spontan" : "vorbereitet")
                .Set("mythic", b.IsMythic ? (object)true : null)
                .Set("levels", levels);
        }

        private static object Equipment(UnitEntityData u)
        {
            var body = u.Body;
            var result = new Obj();
            void Add(string key, ItemSlot slot)
            {
                var item = slot?.MaybeItem;
                if (item != null) result.Set(key, Item(item, 1, full: true));
            }
            Add("mainHand", body.PrimaryHand);
            Add("offHand", body.SecondaryHand);
            Add("armor", body.Armor);
            Add("shirt", body.Shirt);
            Add("head", body.Head);
            Add("glasses", body.Glasses);
            Add("neck", body.Neck);
            Add("shoulders", body.Shoulders);
            Add("wrist", body.Wrist);
            Add("gloves", body.Gloves);
            Add("belt", body.Belt);
            Add("ring1", body.Ring1);
            Add("ring2", body.Ring2);
            Add("feet", body.Feet);
            for (int i = 0; i < body.QuickSlots.Length; i++) Add("quick" + (i + 1), body.QuickSlots[i]);
            var sets = body.HandsEquipmentSets;
            for (int i = 0; i < sets.Count; i++)
            {
                if (i == body.CurrentHandEquipmentSetIndex) continue;
                Add("set" + (i + 1) + "MainHand", sets[i].PrimaryHand);
                Add("set" + (i + 1) + "OffHand", sets[i].SecondaryHand);
            }
            return result;
        }

        private static Obj Item(ItemEntity item, int count, bool describe = true, bool full = false)
        {
            var bp = item.Blueprint;
            var result = new Obj()
                .Set("name", U.Text(() => item.Name) ?? (item.IsIdentified ? bp.name : "Unbekannter Gegenstand"))
                // Nicht identifizierte Gegenstände verraten nichts, was das Spiel nicht zeigt.
                .Set("bp", item.IsIdentified ? bp.name : null)
                .Set("type", U.Safe(() => bp.ItemType.ToString()))
                .Set("count", count > 1 ? (object)count : null)
                .Set("weight", Math.Round(bp.Weight, 2));
            if (!item.IsIdentified)
                return result.Set("unidentified", true).Set("description", full ? U.Text(() => item.Description) : null);

            result.Set("value", U.Safe(() => (object)item.Cost));
            result.Set("enchantments", U.Safe(() => item.VisibleEnchantments
                .Select(e => U.Text(() => e.Blueprint.Name)).Where(n => n != null).ToList()));
            if (item.IsSpendCharges) result.Set("charges", item.Charges);
            if (bp is BlueprintItemWeapon w)
            {
                result.Set("damage", U.Safe(() => w.BaseDamage.ToString()));
                result.Set("category", U.Safe(() => w.Category.ToString()));
            }
            if (bp is BlueprintItemArmor a)
                U.Safe(() => result.Set("armorBonus", a.ArmorBonus).Set("maxDex", a.HasDexterityBonusLimit ? (object)a.MaxDexterityBonus : null)
                    .Set("checkPenalty", a.ArmorChecksPenalty).Set("arcaneFailure", a.ArcaneSpellFailureChance)
                    .Set("armorType", a.ProficiencyGroup.ToString()));
            if (item is ItemEntityShield shield && shield.ArmorComponent != null)
            {
                var sa = shield.ArmorComponent.Blueprint;
                U.Safe(() => result.Set("armorBonus", sa.ArmorBonus).Set("checkPenalty", sa.ArmorChecksPenalty));
            }
            if (describe || full) result.Set("description", U.Safe(() =>
            {
                var text = item.Description;
                if (string.IsNullOrEmpty(text) && bp is BlueprintItemEquipmentUsable usable && usable.Ability != null)
                    text = usable.Ability.Description;
                return full ? U.Clean(text) : U.Short(text, 200);
            }));
            return result;
        }

        private static List<Obj> Grouped(IEnumerable<ItemEntity> source) => source
            .Where(i => i.HoldingSlot == null && i.IsLootable)
            .GroupBy(i => new { i.Blueprint, i.IsIdentified, i.Charges, Ench = i.EnchantmentValue })
            .Select(g => U.Safe(() => Item(g.First(), g.Sum(i => i.Count), IsGear(g.Key.Blueprint))))
            .Where(x => x != null)
            .OrderBy(x => x.TryGetValue("type", out var t) ? t as string : "").ToList();

        // Gemeinsame Truhe (z. B. in Drezen). Die Sondertruhen einzelner Story-Abschnitte bleiben außen vor.
        public static object Stash()
        {
            U.RequireSave();
            return new Obj().Set("items", Grouped(Game.Instance.Player.SharedStash));
        }

        public static object Inventory()
        {
            U.RequireSave();
            var p = Game.Instance.Player;
            var items = Grouped(p.Inventory.Items);
            var c = U.Safe(() => EncumbranceHelper.GetPartyCarryingCapacity());
            return new Obj()
                .Set("gold", p.Money)
                .Set("load", new Obj().Set("weight", Math.Round(c.CurrentWeight, 1)).Set("light", c.Light).Set("medium", c.Medium)
                    .Set("heavy", c.Heavy).Set("encumbrance", p.Encumbrance.ToString())
                    // In Städten wie Drezen wertet das Spiel die Traglast nicht.
                    .Set("ignoredHere", U.Safe(() => Game.Instance.LoadedAreaState.Settings.IgnorePartyEncumbrance) ? (object)true : null))
                .Set("items", items);
        }

        // Nur während der Händler offen ist. Preise berechnet dieselbe Funktion wie das Händlerfenster.
        public static object Vendor()
        {
            U.RequireSave();
            var v = Game.Instance.Vendor;
            if (v == null || !v.IsTrading) return new Obj().Set("open", false);
            List<Obj> Goods(IEnumerable<ItemEntity> items) => items
                .GroupBy(i => new { i.Blueprint, i.Charges, Ench = i.EnchantmentValue })
                .Select(g => U.Safe(() => Item(g.First(), g.Sum(i => i.Count), IsGear(g.Key.Blueprint))
                    .Set("price", v.GetItemBuyPrice(g.First()))))
                .Where(x => x != null)
                .OrderBy(x => x.TryGetValue("type", out var t) ? t as string : "").ToList();
            return new Obj().Set("open", true)
                .Set("vendor", UnitName(v.VendorUnit))
                .Set("bp", v.VendorUnit.Blueprint.name)
                .Set("gold", Game.Instance.Player.Money)
                .Set("items", Goods(v.StoreItems.Items))
                .Set("cartBuy", Goods(v.ItemsForBuy.Items))
                .Set("cartSell", v.ItemsForSell.Items.Select(i => U.Named(() => i.Name, i.Blueprint)
                    .Set("count", i.Count).Set("price", U.Safe(() => (object)v.GetItemSellPrice(i)))).ToList())
                .Set("dealBalance", v.DealPrice != 0 ? (object)v.DealPrice : null);
        }

        private static bool IsGear(BlueprintItem bp) =>
            bp is BlueprintItemEquipment && !(bp is BlueprintItemEquipmentUsable);

        // Kategorie wie im Tagebuch des Spiels: dessen Gruppen. Kapitelgruppen enthalten Haupt- und Nebenquests.
        private static string Category(Quest q) => U.Safe(() =>
        {
            var group = q.Blueprint.Group.ToString();
            string category;
            if (group == "CompanionQuests") category = "Gefährte";
            else if (group == "MythicQuests") category = "mythisch";
            else if (group == "KingdomQuests") category = "Kreuzzug";
            else if (group == "Errands") category = "Auftrag";
            else if (group.StartsWith("Chapter")) category = "Kapitel " + group.Substring(7).TrimStart('0');
            else category = group == "None" ? null : group;
            return q.Blueprint.Type == QuestType.Errand && category != "Auftrag" ? (category + " (Auftrag)").Trim() : category;
        });

        // Ziele ohne eigenen Titel zeigen im Spiel nur ihre Beschreibung.
        private static string Title(QuestObjective o) =>
            U.Text(() => o.Blueprint.Title) ?? U.Safe(() => U.Short(o.Blueprint.Description, 80));

        private static List<string> Locations(QuestObjective o) => U.Safe(() =>
            o.Blueprint.Locations.Select(l => U.Text(() => l.Get().Name))
                .Concat(o.Blueprint.Areas.Select(a => U.Text(() => a.AreaDisplayName)))
                .Where(n => n != null).Distinct().ToList());

        // Bereits getroffene Entscheidungen: nur Gewähltes, deshalb ohne Spoiler.
        public static object Decisions()
        {
            U.RequireSave();
            var player = Game.Instance.Player;
            var answers = player.Dialog.SelectedAnswers
                .Where(a => a.AlignmentShift.Value > 0 || a.MythicRequirement != Mythic.None || a.AlignmentRequirement != AlignmentComponent.None)
                .Select(a => new Obj()
                    .Set("text", U.Safe(() => U.Short(a.DisplayText, 200)))
                    .Set("bp", a.name)
                    .Set("alignment", a.AlignmentShift.Value > 0 ? a.AlignmentShift.Direction.ToString()
                        : a.AlignmentRequirement != AlignmentComponent.None ? a.AlignmentRequirement.ToString() : null)
                    .Set("mythic", a.MythicRequirement != Mythic.None ? a.MythicRequirement.ToString() : null))
                .Where(x => x.ContainsKey("text")).OrderBy(x => (string)x["bp"]).ToList();
            var crusade = player.Kingdom?.FinishedEvents.Concat(player.Kingdom.EventHistory).Distinct()
                .Select(h => U.Safe(() =>
                {
                    var bp = h.Event as BlueprintCrusadeEvent;
                    if (bp == null || h.SelectedSolutionIndex < 0 || h.SelectedSolutionIndex >= bp.EventSolutions.Length) return null;
                    return new Obj().Set("event", U.Text(() => bp.DisplayName))
                        .Set("choice", U.Choice(() => bp.EventSolutions[h.SelectedSolutionIndex].SolutionText))
                        .Set("day", h.TriggeredOn);
                }))
                .Where(x => x != null).ToList();
            return new Obj()
                .Set("note", "Nur gewählte Dialogantworten mit Gesinnungs- oder Mythos-Markierung, ungeordnet")
                .Set("dialogChoices", answers)
                .Set("crusadeChoices", crusade);
        }

        // Tagebuch: alle Quests wie im Spiel. Ohne Name kompakt, mit Name alle Texte ungekürzt.
        public static object Journal(string name, string state, bool brief)
        {
            U.RequireSave();
            const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;
            var all = Game.Instance.Player.QuestBook.Quests
                .Select(q => new
                {
                    q,
                    title = U.Text(() => q.Blueprint.Title) ?? q.Blueprint.name,
                    objectives = q.Objectives.Where(o => o.IsVisible && o.State != QuestObjectiveState.None)
                        .OrderBy(o => o.Order).ToList()
                })
                .Where(x => x.objectives.Count > 0).ToList();
            if (state == "open") all = all.Where(x => x.q.State == QuestState.Started).ToList();
            else if (state == "done") all = all.Where(x => x.q.State != QuestState.Started).ToList();
            else if (!string.IsNullOrEmpty(state)) throw new ApiError(400, "state muss open oder done sein");
            var full = !string.IsNullOrEmpty(name);
            if (full)
            {
                var hits = all.Where(x => x.title.Equals(name, ic) || x.q.Blueprint.name.Equals(name, ic)).ToList();
                if (hits.Count == 0) hits = all.Where(x => x.title.IndexOf(name, ic) >= 0).ToList();
                if (hits.Count == 0) throw new ApiError(404, "Quest nicht gefunden: " + name, all.Select(x => x.title).ToList());
                all = hits;
            }
            string Body(Func<string> f, int max) => brief ? null : U.Safe(() => full ? U.Clean(f()) : U.Short(f(), max));
            return new Obj().Set("quests", all.OrderBy(x => (int)x.q.State).Select(x => new Obj()
                .Set("name", x.title).Set("bp", x.q.Blueprint.name).Set("state", x.q.State.ToString())
                .Set("category", Category(x.q))
                .Set("description", Body(() => x.q.Blueprint.Description, 250))
                .Set("completion", x.q.State == QuestState.Completed ? Body(() => x.q.Blueprint.CompletionText, 250) : null)
                .Set("objectives", x.objectives.Select(o => new Obj()
                    .Set("name", Title(o))
                    .Set("bp", U.Text(() => o.Blueprint.Title) == null ? o.Blueprint.name : null)
                    .Set("state", o.State.ToString())
                    .Set("addendum", o.Blueprint.IsAddendum ? (object)true : null)
                    .Set("description", full || o.State == QuestObjectiveState.Started ? Body(() => o.Blueprint.Description, 250) : null)).ToList()))
                .ToList());
        }

        // Zauber eines Charakters samt Beschreibung aus dem Spiel, optional nur ein Grad.
        public static object Spells(string name, string level)
        {
            U.RequireSave();
            var u = Find(name);
            int only = -1;
            if (level != null && !int.TryParse(level, out only)) throw new ApiError(400, "Grad muss eine Zahl sein");
            var books = new List<Obj>();
            foreach (var b in u.Spellbooks)
            {
                var spells = new List<Obj>();
                for (int l = 0; l <= b.MaxSpellLevel; l++)
                {
                    if (only >= 0 && l != only) continue;
                    var known = b.GetKnownSpells(l).Concat(b.GetSpecialSpells(l)).Concat(b.GetCustomSpells(l))
                        .Concat(b.GetMemorizedSpells(l).Select(s => s.SpellShell))
                        .GroupBy(a => a.Blueprint).Select(g => g.First());
                    foreach (var a in known)
                    {
                        var bp = a.Blueprint;
                        spells.Add(U.Named(() => a.Name, bp).Set("level", l)
                            .Set("school", U.Safe(() => bp.School.ToString()))
                            .Set("range", U.Safe(() => bp.Range.ToString()))
                            .Set("duration", U.Text(() => bp.LocalizedDuration))
                            .Set("save", U.Text(() => bp.LocalizedSavingThrow))
                            .Set("spellResistance", bp.SpellResistance ? (object)true : null)
                            .Set("description", U.Text(() => bp.Description)));
                    }
                }
                books.Add(U.Named(() => b.Blueprint.DisplayName, b.Blueprint).Set("casterLevel", b.CasterLevel).Set("spells", spells));
            }
            return new Obj().Set("name", UnitName(u)).Set("spellbooks", books);
        }

        // Volle Beschreibung zu Gegenständen aus Inventar, Ausrüstung oder offenem Händlerfenster.
        public static object ItemByName(string name)
        {
            U.RequireSave();
            if (string.IsNullOrEmpty(name)) throw new ApiError(400, "Name fehlt: /item/{name}");
            const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;
            var game = Game.Instance;
            var sources = game.Player.Inventory.Items.Where(i => i.HoldingSlot == null && i.IsLootable)
                .Select(i => new { item = i, where = "Inventar" })
                .Concat(game.Player.SharedStash.Where(i => i.HoldingSlot == null && i.IsLootable)
                    .Select(i => new { item = i, where = "Truhe" }))
                .Concat(KnownUnits().SelectMany(u => u.Body.AllSlots.Where(s => s.HasItem && s.MaybeItem.IsLootable)
                    .Select(s => new { item = s.MaybeItem, where = UnitName(u) })));
            if (game.Vendor != null && game.Vendor.IsTrading)
                sources = sources.Concat(game.Vendor.StoreItems.Items.Select(i => new { item = i, where = "Händler" }));
            var all = sources.Select(x => new { x.item, x.where, name = U.Text(() => x.item.Name) ?? "" }).ToList();
            var hits = all.Where(x => x.name.Equals(name, ic) || x.item.IsIdentified && x.item.Blueprint.name.Equals(name, ic)).ToList();
            if (hits.Count == 0) hits = all.Where(x => x.name.IndexOf(name, ic) >= 0).ToList();
            if (hits.Count == 0) throw new ApiError(404, "Gegenstand nicht gefunden: " + name);
            var groups = hits.GroupBy(x => new { x.item.Blueprint, x.item.IsIdentified, Ench = x.item.EnchantmentValue }).ToList();
            return new Obj()
                .Set("items", groups.Take(10).Select(g => Item(g.First().item, g.Sum(x => x.item.Count), full: true)
                    .Set("where", g.Select(x => x.where).Distinct().ToList())).ToList())
                .Set("moreMatches", groups.Count > 10 ? (object)(groups.Count - 10) : null);
        }

        public static object Quests()
        {
            U.RequireSave();
            var quests = Game.Instance.Player.QuestBook.Quests
                .Where(q => q.State == QuestState.Started)
                .Select(q => new { q, objectives = q.Objectives.Where(o => o.IsVisible).ToList() })
                .Where(x => x.objectives.Count > 0)
                .Select(x => U.Named(() => x.q.Blueprint.Title, x.q.Blueprint)
                    .Set("category", Category(x.q))
                    .Set("description", U.Safe(() => U.Short(x.q.Blueprint.Description, 400)))
                    .Set("objectives", x.objectives.Where(o => o.State == QuestObjectiveState.Started).Select(o =>
                        new Obj().Set("name", Title(o)).Set("bp", o.Blueprint.name)
                            .Set("locations", Locations(o))
                            .Set("timed", o.Blueprint.AutoFailDays > 0 && !o.Blueprint.IsFakeFail ? (object)true : null)
                            .Set("description", U.Safe(() => U.Short(o.Blueprint.Description, 400)))
                            .Set("addendum", o.Blueprint.IsAddendum ? (object)true : null)
                            .Set("daysLeft", U.Safe(() => o.TimeToFail.HasValue && !o.Blueprint.IsFakeFail
                                ? (object)Math.Round(o.TimeToFail.Value.TotalDays, 1) : null))).ToList()))
                .ToList();
            return new Obj().Set("chapter", Game.Instance.Player.Chapter)
                .Set("gameDays", Math.Round(Game.Instance.Player.GameTime.TotalDays, 1))
                .Set("quests", quests);
        }
    }
}
