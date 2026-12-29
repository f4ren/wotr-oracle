using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kingmaker;
using Kingmaker.Controllers;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.GameModes;
using Kingmaker.Interaction;
using Kingmaker.Items;
using Kingmaker.Items.Slots;
using Kingmaker.UI.UnitSettings;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.View.MapObjects;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrathStateExport
{
    // Schreibaktionen. Sie laufen nur mit dem Schalter AllowWrites, auf dem Hauptthread und benutzen
    // dieselben Spielmethoden wie die Oberfläche. Fehler werden nicht verschluckt.
    internal static partial class Readers
    {
        public static void CheckWritesAllowed()
        {
            if (!Main.Config.AllowWrites)
                throw new ApiError(403, "Schreibaktionen sind aus. In den Mod-Einstellungen (Unity Mod Manager) einschalten.");
            U.RequireSave();
            var game = Game.Instance;
            if (game.Player.IsInCombat) throw new ApiError(409, "Im Kampf nicht möglich.");
            var mode = game.CurrentMode;
            if (LevelUp.Window() != null) throw new ApiError(409, "Ein Stufenaufstiegsfenster ist offen.");
            if (mode != GameModeType.Default && mode != GameModeType.Pause && mode != GameModeType.FullScreenUi && mode != GameModeType.GlobalMap)
                throw new ApiError(409, "Gerade nicht möglich (Spielmodus " + mode + ", z. B. Dialog, Zwischensequenz oder Rast).");
            if (game.Vendor != null && game.Vendor.IsTrading) throw new ApiError(409, "Während des Handelns nicht möglich.");
        }

        public static void Log(string action, JObject parameters, object result)
        {
            try
            {
                File.AppendAllText(Path.Combine(Main.Mod.Path, "actions.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + action + " " + parameters.ToString(Formatting.None)
                    + " -> " + JsonConvert.SerializeObject(result, Formatting.None) + Environment.NewLine);
            }
            catch (Exception e) { Main.Mod.Logger.Error("actions.log: " + e.Message); }
        }

        // Nur Figuren, die das Inventarfenster gerade bearbeiten lässt: Gruppe und Begleiter, in Städten auch die Reserve.
        private static UnitEntityData Editable(string name)
        {
            var u = Find(Required(name, "character"));
            const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;
            if (!UnitName(u).Equals(name, ic) && !u.Blueprint.name.Equals(name, ic))
                throw new ApiError(409, "Bitte den vollen Namen angeben.", new List<string> { UnitName(u) });
            // Dieselbe Liste, die das Inventarfenster anbietet. In der Hauptstadt enthält Player.PartyAndPets nur
            // die Hauptfigur; die übrigen Begleiter stehen dort bei den zurückgebliebenen.
            var capital = Game.Instance.Player.CapitalPartyMode;
            if (!SelectionCharacterController.GetGroup(capital, false).Contains(u))
            {
                var status = Status(u.IsPet && u.Master != null ? u.Master : u);
                var reason = status == "reserve" ? "ist in der Reserve; die lässt sich nur in Drezen bearbeiten"
                    : status != null && status.StartsWith("nicht verfügbar") ? "ist " + status
                    : "steht im Inventarfenster gerade nicht zur Auswahl" + (status == null ? "" : " (Status: " + status + ")");
                throw new ApiError(409, UnitName(u) + " " + reason + ".");
            }
            if (u.IsInCombat) throw new ApiError(409, UnitName(u) + " ist im Kampf.");
            if (u.Descriptor.State.IsDead) throw new ApiError(409, UnitName(u) + " ist tot.");
            return u;
        }

        private static string Required(string value, string field) =>
            string.IsNullOrEmpty(value) ? throw new ApiError(400, "Feld fehlt: " + field) : value;

        private static List<KeyValuePair<string, ItemSlot>> Slots(UnitEntityData u)
        {
            var body = u.Body;
            var list = new List<KeyValuePair<string, ItemSlot>>();
            void Add(string id, ItemSlot slot) { if (slot != null) list.Add(new KeyValuePair<string, ItemSlot>(id, slot)); }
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
            return list;
        }

        private static string ItemName(ItemEntity item) => item == null ? "leer" : U.Text(() => item.Name) ?? "Unbekannter Gegenstand";

        private static Dictionary<string, string> Worn(UnitEntityData u) => Slots(u).ToDictionary(s => s.Key, s => ItemName(s.Value.MaybeItem));

        // Werte für den Vorher-Nachher-Vergleich.
        public static Dictionary<string, object> Snapshot(UnitEntityData u)
        {
            var s = u.Stats;
            var result = new Dictionary<string, object>
            {
                { "RK", s.AC.ModifiedValue }, { "RK Berührung", s.AC.Touch }, { "RK auf dem falschen Fuß", s.AC.FlatFooted },
                { "Zähigkeit", s.SaveFortitude.ModifiedValue }, { "Reflex", s.SaveReflex.ModifiedValue }, { "Wille", s.SaveWill.ModifiedValue },
                { "Initiative", s.Initiative.ModifiedValue }, { "Bewegungsrate", s.Speed.ModifiedValue }, { "max. TP", u.MaxHP }
            };
            foreach (var t in new[] { StatType.Strength, StatType.Dexterity, StatType.Constitution, StatType.Intelligence, StatType.Wisdom, StatType.Charisma })
                if (s.GetStat(t) is ModifiableValue value) result[StatName(t)] = value.ModifiedValue;
            if (Main.Config.AttackBonuses) result["Angriffe"] = JsonConvert.SerializeObject(Attacks(u));
            return result;
        }

        public static Obj Changes(Dictionary<string, object> before, Dictionary<string, object> after)
        {
            var result = new Obj();
            foreach (var key in before.Keys)
            {
                if (Equals(before[key], after[key])) continue;
                object Show(object v) => key == "Angriffe" ? (object)JArray.Parse((string)v) : v;
                result.Set(key, new Obj().Set("vorher", Show(before[key])).Set("nachher", Show(after[key])));
            }
            return result;
        }

        private static Obj SlotDiff(Dictionary<string, string> before, Dictionary<string, string> after)
        {
            var result = new Obj();
            foreach (var key in before.Keys)
                if (after.TryGetValue(key, out var now) && now != before[key])
                    result.Set(key, new Obj().Set("vorher", before[key]).Set("nachher", now));
            return result;
        }

        // Truhen sind im Spiel nur über die Truhe selbst erreichbar. Je nach Gebiet hängt eine andere Sammlung daran.
        private static List<ItemsCollection> ReachableStashes() => Game.Instance.State.MapObjects
            .Where(o => o.IsInGame && o.Get<KingdomLootPart>() != null)
            .Select(o => o.Get<InteractionLootPart>()?.Loot)
            .Where(l => l != null).Distinct().ToList();

        public static Obj Equip(JObject p)
        {
            var u = Editable((string)p["character"]);
            var name = Required((string)p["item"], "item");
            var slotId = (string)p["slot"];
            var player = Game.Instance.Player;
            const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;
            if (u.Inventory != player.Inventory) throw new ApiError(409, UnitName(u) + " benutzt nicht das Gruppeninventar.");

            bool Matches(ItemEntity i) => i.HoldingSlot == null && i.IsLootable
                && (i.UniqueId == name || ItemName(i).Equals(name, ic) || i.IsIdentified && i.Blueprint.name.Equals(name, ic));
            var found = player.Inventory.Items.Where(Matches).Select(i => new { item = i, chest = (ItemsCollection)null }).ToList();
            var chests = ReachableStashes();
            found.AddRange(chests.SelectMany(c => c.Items.Where(Matches).Select(i => new { item = i, chest = c })));
            if (found.Count == 0)
                throw new ApiError(404, !chests.Contains(player.SharedStash) && player.SharedStash.Items.Any(Matches)
                    ? "Liegt nur in der Truhe; die ist von hier aus nicht erreichbar."
                    : "Gegenstand nicht gefunden (voller Name oder bp; angelegte Gegenstände zählen nicht): " + name);

            // Gleiche Exemplare sind austauschbar, verschiedene Varianten mit gleichem Namen nicht.
            var kinds = found.GroupBy(x => new { x.item.Blueprint, x.item.IsIdentified, x.item.Charges, Ench = x.item.EnchantmentValue }).ToList();
            if (kinds.Count > 1)
                // Nur anzeigen, was das Spiel auch zeigt: bei Unidentifiziertem nur die Kennung.
                throw new ApiError(409, "Name nicht eindeutig, bitte die id als item angeben.", kinds.Select(k =>
                    ItemName(k.First().item) + " | id " + k.First().item.UniqueId
                    + (k.Key.IsIdentified ? " | " + k.Key.Blueprint.name
                        + (k.Key.Charges > 0 ? " | Ladungen " + k.Key.Charges : "")
                        + (k.Key.Ench > 0 ? " | Verzauberung " + k.Key.Ench : "") : "")).ToList());
            var source = found.FirstOrDefault(x => x.chest == null) ?? found[0];
            var item = source.item;

            var slots = Slots(u);
            List<KeyValuePair<string, ItemSlot>> fitting;
            if (slotId != null)
            {
                fitting = slots.Where(s => s.Key.Equals(slotId, StringComparison.OrdinalIgnoreCase)).ToList();
                if (fitting.Count == 0) throw new ApiError(400, "Unbekannter Platz: " + slotId, slots.Select(s => s.Key).ToList());
                fitting = fitting.Where(s => s.Value.CanInsertItem(item) && (!s.Value.HasItem || s.Value.CanRemoveItem())).ToList();
            }
            else
            {
                fitting = slots.Where(s => !s.Key.StartsWith("set") && s.Value.CanInsertItem(item)
                    && (!s.Value.HasItem || s.Value.CanRemoveItem())).ToList();
            }
            if (fitting.Count == 0) throw new ApiError(409, UnitName(u) + " kann das dort nicht anlegen: " + ItemName(item));
            if (fitting.Count > 1)
                throw new ApiError(409, "Mehrere Plätze möglich, bitte slot angeben.",
                    fitting.Select(s => s.Key + " (" + ItemName(s.Value.MaybeItem) + ")").ToList());
            var target = fitting[0];
            var label = ItemName(item);

            var worn = Worn(u);
            var stats = Snapshot(u);
            if (source.chest != null)
                item = source.chest.Transfer(item, 1, player.Inventory)
                    ?? throw new ApiError(409, "Das Spiel hat die Entnahme aus der Truhe abgelehnt: " + label);
            if (!target.Value.InsertItem(item))
            {
                var note = source.chest != null && player.Inventory.Transfer(item, 1, source.chest) == null
                    ? " Der Gegenstand liegt jetzt im Inventar." : "";
                throw new ApiError(409, "Das Spiel hat das Anlegen abgelehnt: " + label + "." + note);
            }
            return new Obj().Set("character", UnitName(u)).Set("equipped", label).Set("slot", target.Key)
                .Set("from", source.chest != null ? "Truhe" : "Inventar")
                .Set("replaced", worn[target.Key] == "leer" ? null : worn[target.Key])
                .Set("slotChanges", SlotDiff(worn, Worn(u)))
                .Set("statChanges", Changes(stats, Snapshot(u)));
        }

        public static Obj Unequip(JObject p)
        {
            var u = Editable((string)p["character"]);
            var slotId = Required((string)p["slot"], "slot");
            var slots = Slots(u);
            var slot = slots.FirstOrDefault(s => s.Key.Equals(slotId, StringComparison.OrdinalIgnoreCase));
            if (slot.Value == null) throw new ApiError(400, "Unbekannter Platz: " + slotId, slots.Select(s => s.Key).ToList());
            if (!slot.Value.HasItem) throw new ApiError(409, "Der Platz ist leer: " + slot.Key);
            if (!slot.Value.CanRemoveItem()) throw new ApiError(409, "Lässt sich nicht ablegen: " + ItemName(slot.Value.MaybeItem));
            var worn = Worn(u);
            var stats = Snapshot(u);
            if (!slot.Value.RemoveItem()) throw new ApiError(409, "Das Spiel hat das Ablegen abgelehnt.");
            return new Obj().Set("character", UnitName(u)).Set("removed", worn[slot.Key]).Set("slot", slot.Key).Set("to", "Inventar")
                .Set("slotChanges", SlotDiff(worn, Worn(u)))
                .Set("statChanges", Changes(stats, Snapshot(u)));
        }

        private static List<AbilityData> AutoCandidates(UnitEntityData u)
        {
            var list = u.Descriptor.Abilities.Enumerable.Where(a => !a.Hidden).Select(a => a.Data).ToList();
            foreach (var book in u.Spellbooks) list.AddRange(book.GetAllKnownSpells());
            return list.Where(a => a.IsSuitableForAutoUse).ToList();
        }

        public static Obj SetAutoAbility(JObject p)
        {
            var u = Editable((string)p["character"]);
            var name = (string)p["ability"];
            var previous = u.Brain.AutoUseAbility;
            string Show(AbilityData a) => a == null ? "keine" : U.Text(() => a.Name) ?? a.Blueprint.name;

            AbilityData chosen = null;
            if (!string.IsNullOrEmpty(name))
            {
                const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;
                var all = AutoCandidates(u);
                var hits = all.Where(a => Show(a).Equals(name, ic) || a.Blueprint.name.Equals(name, ic))
                    .GroupBy(a => new { a.Blueprint, Book = a.Spellbook?.Blueprint }).Select(g => g.First()).ToList();
                var wanted = (string)p["spellbook"];
                string Book(AbilityData a) => U.Text(() => a.Spellbook?.Blueprint.Name) ?? a.Spellbook?.Blueprint.name;
                if (!string.IsNullOrEmpty(wanted)) hits = hits.Where(a => wanted.Equals(Book(a) ?? "keins", ic)).ToList();
                if (hits.Count == 0)
                    throw new ApiError(404, "Keine Fähigkeit dieses Namens, die automatisch benutzt werden kann: " + name,
                        all.Select(Show).Distinct().ToList());
                if (hits.Count > 1)
                    throw new ApiError(409, "Name nicht eindeutig, bitte bp bzw. spellbook angeben.",
                        hits.Select(a => Show(a) + " | " + a.Blueprint.name + " | spellbook " + (Book(a) ?? "keins")).ToList());
                chosen = hits[0];
            }
            // Wie der Rechtsklick in der Aktionsleiste; ohne Namen wird die Automatik abgeschaltet.
            u.Brain.AutoUseAbility = chosen;
            object Detail(AbilityData a) => a == null ? (object)"keine" : new Obj().Set("name", Show(a)).Set("bp", a.Blueprint.name)
                .Set("spellbook", U.Text(() => a.Spellbook?.Blueprint.Name) ?? "keins");
            return new Obj().Set("character", UnitName(u)).Set("before", Detail(previous)).Set("now", Detail(u.Brain.AutoUseAbility));
        }

        public static Obj SetToggle(JObject p)
        {
            var u = Editable((string)p["character"]);
            var name = Required((string)p["ability"], "ability");
            if (p["on"]?.Type != JTokenType.Boolean) throw new ApiError(400, "Feld fehlt: on (true/false)");
            var on = (bool)p["on"];
            const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;
            var all = u.Descriptor.ActivatableAbilities.Enumerable.Where(a => !a.Blueprint.HiddenInUI).ToList();
            string Show(ActivatableAbility a) => U.Text(() => a.Name) ?? a.Blueprint.name;
            var hits = all.Where(a => Show(a).Equals(name, ic) || a.Blueprint.name.Equals(name, ic)).ToList();
            if (hits.Count == 0) throw new ApiError(404, "Schalter nicht gefunden: " + name, all.Select(Show).Distinct().ToList());
            if (hits.Count > 1)
                throw new ApiError(409, "Name nicht eindeutig, bitte bp angeben.", hits.Select(a => Show(a) + " / " + a.Blueprint.name).ToList());
            var toggle = hits[0];
            var states = all.ToDictionary(a => a, a => a.IsOn);
            var stats = Snapshot(u);
            if (toggle.IsOn != on)
            {
                if (on && toggle.Blueprint.IsTargeted) throw new ApiError(409, "Braucht eine Zielwahl im Spiel: " + Show(toggle));
                // Dieselbe Prüfung wie der Klick in der Aktionsleiste.
                var bar = new MechanicActionBarSlotActivableAbility { ActivatableAbility = toggle, Unit = u };
                if (!(bar.IsPossibleActive() || bar.IsPossibleDeactivate()))
                    throw new ApiError(409, "Das Spiel lässt das gerade nicht zu: " + Show(toggle));
                toggle.IsOn = on;
                if (toggle.IsOn != on) throw new ApiError(409, "Voraussetzungen nicht erfüllt: " + Show(toggle));
            }
            // Manche Schalter wirken erst mit einer Aktion oder im nächsten Spieltakt.
            var pending = (toggle.AppliedBuff != null) != toggle.IsOn;
            return new Obj().Set("character", UnitName(u)).Set("ability", Show(toggle)).Set("on", toggle.IsOn)
                .Set("effect", pending ? "wirkt erst später (Spiel fortsetzen), Werte dann mit get_character neu lesen" : "sofort wirksam")
                .Set("alsoChanged", states.Where(s => s.Key != toggle && s.Key.IsOn != s.Value)
                    .Select(s => new Obj().Set("name", Show(s.Key)).Set("on", s.Key.IsOn)).ToList())
                .Set("statChanges", Changes(stats, Snapshot(u)));
        }
    }
}
