using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UI.Common;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Newtonsoft.Json.Linq;

namespace WrathStateExport
{
    // Zauberbücher lesen und vorbereitete Zauber verwalten. Geschrieben wird nur über Memorize und
    // ForgetMemorized, also wie im Zauberbuchfenster: nichts lernen, keine Plätze, keine Rast.
    internal static partial class Readers
    {
        private const string SpecialSlot = "Schule/Domäne/Bonus";

        private static string Mode(Spellbook b) => b.Blueprint.IsArcanist ? "arkanist (vorbereitend mit spontanen Plätzen)"
            : b.Blueprint.Spontaneous ? "spontan" : "vorbereitend";

        private static string Mask(AbilityData a) => a.MetamagicData != null && a.MetamagicData.NotEmpty
            ? a.MetamagicData.MetamagicMask.ToString() : null;

        private static string Meta(AbilityData a) => Mask(a) == null ? null
            : U.Text(() => UIUtilityTexts.GetMetamagicList(a.MetamagicData.MetamagicMask)) ?? Mask(a);

        // Eindeutige Angabe für prepare_spell: bp, bei Metamagie bp#Maske.
        private static string SpellId(AbilityData a) => a.Blueprint.name + "#" + (Mask(a) ?? "Normal");

        private static string SpellName(AbilityData a) => U.Text(() => a.Name) ?? a.Blueprint.name;

        // Alles, was auf diesem Grad im Zauberbuch steht, einschließlich Metamagie-Zaubern.
        private static List<AbilityData> Available(Spellbook b, int level) => b.GetKnownSpells(level)
            .Concat(b.GetSpecialSpells(level)).Concat(b.GetCustomSpells(level))
            .GroupBy(SpellId).Select(g => g.First()).ToList();

        private static Obj SlotCount(IEnumerable<SpellSlot> slots)
        {
            var list = slots.ToList();
            if (list.Count == 0) return null;
            var used = list.Count(s => s.SpellShell != null);
            return new Obj().Set("total", list.Count).Set("used", used).Set("free", list.Count - used);
        }

        private static Obj LevelState(Spellbook b, int level)
        {
            var result = new Obj().Set("level", level);
            if (level > 0) result.Set("perDay", b.GetSpellsPerDay(level));
            if (level > 0 && (b.Blueprint.Spontaneous || b.Blueprint.IsArcanist)) result.Set("castsLeft", b.GetSpontaneousSlots(level));
            if (!b.Blueprint.MemorizeSpells || level == 0) return result;

            var slots = b.GetMemorizedSpellSlots(level).ToList();
            result.Set("slots", SlotCount(slots.Where(s => s.Type == SpellSlotType.Common)));
            var special = slots.Where(s => s.Type != SpellSlotType.Common).ToList();
            if (special.Count > 0)
                // Das Spiel führt Schul-, Domänen- und andere Listen in einem gemeinsamen Sonderplatz-Topf.
                result.Set("specialSlots", SlotCount(special).Set("kind", SpecialSlot)
                    .Set("sources", b.SpecialLists.Where(x => !x.IsMythic && level <= x.MaxLevel).Select(x => x.name).ToList())
                    .Set("allowed", b.GetSpecialSpells(level).Select(a => new Obj().Set("name", SpellName(a)).Set("spell", SpellId(a))).ToList()));
            // Zauber aus Oppositionsschulen belegen zwei Plätze und zählen hier einmal.
            result.Set("prepared", slots.Where(s => s.SpellShell != null && s.IsMainSlot)
                .GroupBy(s => new { Id = SpellId(s.SpellShell), Special = s.Type != SpellSlotType.Common })
                .Select(g => new Obj().Set("name", SpellName(g.First().SpellShell)).Set("spell", g.Key.Id)
                    .Set("metamagic", Meta(g.First().SpellShell))
                    .Set("count", g.Count()).Set("ready", g.Count(s => s.Available))
                    .Set("slot", g.Key.Special ? SpecialSlot : null)
                    .Set("slotsEach", g.First().IsDouble ? (object)g.First().BusySlotsCount : null)).ToList());
            return result;
        }

        public static object Spells(string name, string level, bool compact)
        {
            U.RequireSave();
            var u = Find(name);
            int only = -1;
            if (level != null && !int.TryParse(level, out only)) throw new ApiError(400, "Grad muss eine Zahl sein");
            var books = new List<Obj>();
            foreach (var b in u.Spellbooks)
            {
                var levels = new List<Obj>();
                for (int l = 0; l <= b.MaxSpellLevel; l++)
                {
                    if (only >= 0 && l != only) continue;
                    var spells = Available(b, l).Select(a =>
                    {
                        var bp = a.Blueprint;
                        var spell = new Obj().Set("name", SpellName(a)).Set("spell", SpellId(a)).Set("metamagic", Meta(a));
                        if (compact) return spell;
                        return spell.Set("school", U.Safe(() => bp.School.ToString()))
                            .Set("range", U.Safe(() => bp.Range.ToString()))
                            .Set("duration", U.Text(() => bp.LocalizedDuration))
                            .Set("save", U.Text(() => bp.LocalizedSavingThrow))
                            .Set("spellResistance", bp.SpellResistance ? (object)true : null)
                            .Set("description", U.Text(() => bp.Description));
                    }).ToList();
                    levels.Add(LevelState(b, l).Set("spells", spells));
                }
                books.Add(U.Named(() => b.Blueprint.DisplayName, b.Blueprint).Set("mode", Mode(b))
                    .Set("casterLevel", b.CasterLevel).Set("levels", levels));
            }
            return new Obj().Set("name", UnitName(u)).Set("spellbooks", books);
        }

        private class SpellRequest
        {
            public UnitEntityData Unit;
            public Spellbook Book;
            public int Level, Count;
            public string Spell;
        }

        private static SpellRequest Parse(JObject p)
        {
            var u = Editable((string)p["character"]);
            var bookName = Required((string)p["spellbook"], "spellbook");
            var spell = Required((string)p["spell"], "spell");
            if (p["level"]?.Type != JTokenType.Integer) throw new ApiError(400, "Feld fehlt: level (Grad)");
            var level = (int)p["level"];
            var count = p["count"]?.Type == JTokenType.Integer ? (int)p["count"] : 1;
            if (count < 1 || count > 30) throw new ApiError(400, "count muss zwischen 1 und 30 liegen");

            const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;
            var books = u.Spellbooks.ToList();
            string BookName(Spellbook b) => U.Text(() => b.Blueprint.DisplayName) ?? b.Blueprint.name;
            var hits = books.Where(b => BookName(b).Equals(bookName, ic) || b.Blueprint.name.Equals(bookName, ic)).ToList();
            if (hits.Count != 1)
                throw new ApiError(hits.Count == 0 ? 404 : 409, hits.Count == 0 ? "Zauberbuch nicht gefunden: " + bookName
                    : "Zauberbuch nicht eindeutig, bitte bp angeben.", books.Select(b => BookName(b) + " | " + b.Blueprint.name).ToList());
            var book = hits[0];
            if (!book.Blueprint.MemorizeSpells)
                throw new ApiError(409, BookName(book) + " ist spontan: dort wird nichts vorbereitet.");
            if (level == 0) throw new ApiError(409, "Zaubertricks (Grad 0) belegen keine Plätze und werden hier nicht verwaltet.");
            if (level < 1 || level > book.MaxSpellLevel)
                throw new ApiError(400, "Grad " + level + " gibt es nicht (1 bis " + book.MaxSpellLevel + ").");
            return new SpellRequest { Unit = u, Book = book, Level = level, Count = count, Spell = spell };
        }

        private static AbilityData Choose(IEnumerable<AbilityData> pool, string wanted, string notFound)
        {
            const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;
            var all = pool.GroupBy(SpellId).Select(g => g.First()).ToList();
            var hits = all.Where(a => SpellId(a).Equals(wanted, ic)).ToList();
            if (hits.Count == 0) hits = all.Where(a => a.Blueprint.name.Equals(wanted, ic) || SpellName(a).Equals(wanted, ic)).ToList();
            if (hits.Count == 0) throw new ApiError(404, notFound + ": " + wanted, all.Select(a => SpellName(a) + " | " + SpellId(a)).ToList());
            if (hits.Count > 1)
                throw new ApiError(409, "Nicht eindeutig (Varianten/Metamagie), bitte die spell-Kennung angeben.",
                    hits.Select(a => SpellName(a) + " | " + SpellId(a)).ToList());
            return hits[0];
        }

        private static Obj Head(SpellRequest r, AbilityData spell, string key) => new Obj().Set("character", UnitName(r.Unit))
            .Set(key, SpellName(spell)).Set("metamagic", Meta(spell)).Set("count", r.Count);

        private static Obj Prepared(SpellRequest r, AbilityData spell)
        {
            var matching = r.Book.GetMemorizedSpellSlots(r.Level).Where(s => s.SpellShell != null && SpellId(s.SpellShell) == SpellId(spell)).ToList();
            var waiting = matching.Count(s => s.IsMainSlot && !s.Available);
            return Head(r, spell, "prepared")
                .Set("rest", waiting > 0 ? "Rast nötig: " + waiting + "x erst danach einsetzbar" : "keine Rast nötig")
                .Set("levelState", LevelState(r.Book, r.Level));
        }

        public static Obj PrepareSpell(JObject p)
        {
            var r = Parse(p);
            var spell = Choose(Available(r.Book, r.Level), r.Spell, "Auf Grad " + r.Level + " nicht im Zauberbuch");
            if (r.Book.GetSpellLevel(spell) != r.Level)
                throw new ApiError(409, SpellName(spell) + " gehört auf Grad " + r.Book.GetSpellLevel(spell) + ", nicht " + r.Level + ".");
            var before = r.Book.GetMemorizedSpellSlots(r.Level).Where(s => s.SpellShell != null).ToList();
            for (int i = 0; i < r.Count; i++)
            {
                if (r.Book.Memorize(spell)) continue;
                var reason = Why(r, spell);
                // Ganz oder gar nicht: das in diesem Aufruf Vorbereitete wieder entfernen.
                foreach (var slot in r.Book.GetMemorizedSpellSlots(r.Level).Where(s => s.SpellShell != null && !before.Contains(s)).ToList())
                    if (slot.SpellShell != null) r.Book.ForgetMemorized(slot);
                throw new ApiError(409, SpellName(spell) + " nicht vorbereitet (" + i + " von " + r.Count + " wären möglich): " + reason);
            }
            return Prepared(r, spell);
        }

        private static string Why(SpellRequest r, AbilityData spell)
        {
            if (r.Book.Blueprint.IsArcanist && r.Book.GetMemorizedSpells(r.Level).Any(s => s.SpellShell.Blueprint == spell.Blueprint))
                return "Ein Arkanist bereitet jeden Zauber nur einmal vor.";
            var free = r.Book.GetMemorizedSpellSlots(r.Level).Where(s => s.SpellShell == null).ToList();
            if (free.Count == 0) return "Kein freier Platz auf Grad " + r.Level + ". Zuerst mit unprepare_spell Platz schaffen.";
            if (r.Book.CalcSlotsCost(spell.Blueprint) > 1) return "Zauber einer Oppositionsschule braucht zwei freie normale Plätze.";
            if (free.All(s => s.Type != SpellSlotType.Common)) return "Frei ist nur noch ein Sonderplatz, dort ist dieser Zauber nicht erlaubt.";
            return "Das Spiel lässt diesen Zauber in keinem freien Platz zu.";
        }

        public static Obj UnprepareSpell(JObject p)
        {
            var r = Parse(p);
            var kind = (string)p["slot"];
            if (kind != null && kind != "normal" && kind != "sonder") throw new ApiError(400, "slot: \"normal\" oder \"sonder\"");
            List<SpellSlot> Prepared() => r.Book.GetMemorizedSpellSlots(r.Level).Where(s => s.SpellShell != null && s.IsMainSlot).ToList();
            var spell = Choose(Prepared().Select(s => s.SpellShell), r.Spell, "Auf Grad " + r.Level + " nicht vorbereitet");
            var id = SpellId(spell);
            // Zuerst normale Plätze (dort passt am meisten hinein), darin zuerst nicht einsatzbereite Exemplare.
            var matching = Prepared().Where(s => SpellId(s.SpellShell) == id
                    && (kind == null || (s.Type == SpellSlotType.Common) == (kind == "normal")))
                .OrderBy(s => s.Type == SpellSlotType.Common ? 0 : 1).ThenBy(s => s.Available).ToList();
            if (matching.Count < r.Count)
                throw new ApiError(409, "Nur " + matching.Count + "x vorbereitet" + (kind == null ? "" : " im Platz \"" + kind + "\"")
                    + ", verlangt " + r.Count + ": " + SpellName(spell));
            var freed = matching.Take(r.Count)
                .Select(s => new Obj().Set("slot", s.Type == SpellSlotType.Common ? "normal" : SpecialSlot).Set("wasReady", s.Available)).ToList();
            foreach (var slot in matching.Take(r.Count)) r.Book.ForgetMemorized(slot);
            return Head(r, spell, "removed")
                .Set("freed", freed)
                .Set("rest", "Ein anderer Zauber im freien Platz ist erst nach einer Rast einsatzbereit. "
                    + "Derselbe Zauber zurück ist wieder so bereit wie vorher.")
                .Set("levelState", LevelState(r.Book, r.Level));
        }
    }
}
