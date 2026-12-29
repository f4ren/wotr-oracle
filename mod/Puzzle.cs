using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Kingmaker;
using Kingmaker.AreaLogic.Etudes;
using Kingmaker.Blueprints;
using Kingmaker.Designers.EventConditionActionSystem.Conditions;
using Kingmaker.Designers.EventConditionActionSystem.Evaluators;
using Kingmaker.ElementsSystem;
using Kingmaker.Designers.EventConditionActionSystem.Evaluators.Items;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.View.MapObjects;
using Newtonsoft.Json.Linq;

namespace WrathStateExport
{
    // Plattenrätsel. Jedes Feld ist ein Behälter in der Spielwelt. Ob eine Platte hineindarf, entscheidet
    // das Spiel; gelöst ist das Rätsel nur bei der hinterlegten Anordnung.
    internal static partial class Readers
    {
        private class Cell
        {
            public string Id, Partner, Required, Other;
            public int Row, Col;
            public MapObjectEntityData Data;
            public InteractionLootPart Part;
            public bool PlateCell;
            // Eigene Hälfte (1 oder 2) und das Nachbarfeld, dessen Symbol dazu gleich sein muss.
            public readonly List<KeyValuePair<int, string>> Rules = new List<KeyValuePair<int, string>>();
            public ItemEntity Item => Part.Loot?.Items.FirstOrDefault();
        }

        private static readonly Regex SlotName = new Regex(@"^Slot_(-?\d+)_(-?\d+)$");
        private static readonly Regex PlateName = new Regex(@"^Domino([A-Za-z]+?)(\d+)x(\d+)");

        // Lösungsprüfung je Farbe. Ihre Anordnung gibt es nur mit with_solution.
        private static readonly Dictionary<string, string> Checkers = new Dictionary<string, string>
        {
            { "Orange", "93386bb28305e764f91f81a506c866fc" },
            { "Cyan", "0eda58f3f35c4375b7bd1ad4c42838a1" },
            { "Green", "9b8e2bd53bdf4509832d120643b46f2e" },
            { "Red", "3ff62c12825a4d5497fe95932e803663" },
            { "Purple", "5edf4fa952634a7fa7bbf327cde8dace" }
        };

        private static BlueprintEtude Checker(string color) => color != null && Checkers.TryGetValue(color, out var guid)
            ? ResourcesLibrary.TryGetBlueprint(BlueprintGuid.Parse(guid)) as BlueprintEtude : null;

        private static string CellId(string name)
        {
            var m = SlotName.Match(name ?? "");
            return m.Success ? m.Groups[1].Value + "_" + m.Groups[2].Value : null;
        }

        private static void Walk(ConditionsChecker checker, Cell cell, ref string color)
        {
            foreach (var c in checker?.Conditions ?? new Condition[0])
            {
                if (c is OrAndLogic logic) Walk(logic.ConditionsChecker, cell, ref color);
                else if (c is ItemBlueprint wanted) cell.Required = wanted.Blueprint?.Get()?.name;
                else if (c is IsListContainsItem list)
                {
                    var bp = list.List?.Get();
                    if (bp != null && bp.name.EndsWith("PuzzleItems"))
                    {
                        cell.PlateCell = true;
                        color = bp.name.Substring(0, bp.name.Length - "PuzzleItems".Length);
                    }
                }
                else if (c is ItemsEnough enough) cell.Required = (U.Field(enough, "m_ItemToCheck") as BlueprintReferenceBase)?.GetBlueprint()?.name;
                else cell.Other = "unbekannte Bedingung " + c.GetType().Name;
            }
        }

        private static List<Cell> PuzzleCells(out string color)
        {
            var cells = new List<Cell>();
            color = null;
            foreach (var o in Game.Instance.State.MapObjects)
            {
                var name = U.Safe(() => o.View.name);
                var id = CellId(name);
                var part = o.Get<InteractionLootPart>();
                if (id == null || part?.Settings.ItemRestriction == null) continue;
                var m = SlotName.Match(name);
                var cell = new Cell { Id = id, Row = int.Parse(m.Groups[1].Value), Col = int.Parse(m.Groups[2].Value), Data = o, Part = part };
                Walk(part.Settings.ItemRestriction.Get()?.Conditions, cell, ref color);
                cells.Add(cell);
            }
            if (color != null && Topology.TryGetValue(color, out var table))
                foreach (var entry in table.Split(';'))
                {
                    var parts = entry.Split('=', ':');
                    var cell = cells.FirstOrDefault(c => c.Id == parts[0]);
                    if (cell == null) continue;
                    cell.Partner = parts[1];
                    cell.Rules.AddRange(parts[2].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(r => r.Split('>')).Select(r => new KeyValuePair<int, string>(int.Parse(r[0]), r[1])));
                }
            return cells.OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
        }

        // Aneinandergrenzende Felder, die dasselbe Symbol zeigen sollen, in beide Richtungen.
        private static Dictionary<string, SortedSet<string>> Adjacency(List<Cell> cells)
        {
            var result = new Dictionary<string, SortedSet<string>>();
            void Link(string a, string b)
            {
                if (!result.TryGetValue(a, out var set)) result[a] = set = new SortedSet<string>();
                set.Add(b);
            }
            foreach (var c in cells.Where(c => c.Partner != null))
                foreach (var rule in c.Rules)
                {
                    var own = rule.Key == 1 ? c.Id : c.Partner;
                    Link(own, rule.Value);
                    Link(rule.Value, own);
                }
            return result;
        }

        // Passt die Platte zu allem, was schon daneben liegt, wenn ihre erste Hälfte auf "cell" kommt?
        private static bool FitsNeighbours(Cell cell, string bp, Dictionary<string, SortedSet<string>> adjacency,
            Dictionary<string, string> shown)
        {
            var symbols = Symbols(bp);
            if (symbols == null) return false;
            bool Fits(string id, string symbol) => !adjacency.TryGetValue(id, out var others)
                || others.All(o => !shown.TryGetValue(o, out var there) || there == symbol);
            return Fits(cell.Id, symbols[0]) && Fits(cell.Partner, symbols[1]);
        }

        // Dieselbe Bedingung, mit der das Spiel die Lösung erkennt.
        private static object IsSolved(string color)
        {
            var checker = Checker(color);
            return checker == null ? U.Unknown : (object)checker.ActivationCondition.Check();
        }

        private static string Symbol(string color, string digit) => color.ToLowerInvariant() + "-" + digit;

        // Symbole auf dem Feld mit der Platte (erste Hälfte) und auf dem Partnerfeld (zweite Hälfte).
        private static string[] Symbols(string bp)
        {
            var m = PlateName.Match(bp ?? "");
            return m.Success ? new[] { Symbol(m.Groups[1].Value, m.Groups[2].Value), Symbol(m.Groups[1].Value, m.Groups[3].Value) } : null;
        }

        private static string PlateColor(string bp) => bp.StartsWith("Domino") ? Regex.Match(bp.Substring(6), "^[A-Z][a-z]+").Value : null;

        private class Stock
        {
            public ItemEntity Item;
            public ItemsCollection Source;
            public string Where;
        }

        private static List<Stock> Stocked(Func<string, bool> wanted)
        {
            var player = Game.Instance.Player;
            var chests = ReachableStashes();
            var sources = new List<KeyValuePair<ItemsCollection, string>> { new KeyValuePair<ItemsCollection, string>(player.Inventory, "Inventar") };
            sources.AddRange(chests.Select(c => new KeyValuePair<ItemsCollection, string>(c, "Truhe hier")));
            if (!chests.Contains(player.SharedStash))
                sources.Add(new KeyValuePair<ItemsCollection, string>(player.SharedStash, "Truhe (von hier nicht erreichbar)"));
            return sources.SelectMany(s => s.Key.Items
                    .Where(i => i.HoldingSlot == null && i.IsLootable && wanted(i.Blueprint.name))
                    .Select(i => new Stock { Item = i, Source = s.Key, Where = s.Value })).ToList();
        }

        public static object Puzzle(bool withSolution)
        {
            U.RequireSave();
            var cells = PuzzleCells(out var color);
            if (cells.Count == 0) return new Obj().Set("puzzle", "Kein Plattenrätsel in diesem Gebiet.");
            var byId = cells.ToDictionary(c => c.Id);
            var stock = color == null ? new List<Stock>() : Stocked(bp => PlateColor(bp) == color);
            var plateCells = cells.Where(c => c.PlateCell).ToList();
            var supported = color != null && Topology.ContainsKey(color);
            var owned = stock.Select(s => s.Item.Blueprint.name).Where(bp => Symbols(bp) != null).Distinct().ToList();
            var adjacency = Adjacency(plateCells);
            var shown = new Dictionary<string, string>();
            foreach (var c in plateCells.Where(c => c.Item != null && c.Partner != null))
            {
                var symbols = Symbols(c.Item.Blueprint.name);
                if (symbols == null) continue;
                shown[c.Id] = symbols[0];
                shown[c.Partner] = symbols[1];
            }

            var fields = cells.Select(c =>
            {
                var item = c.Item;
                Cell partner = c.Partner != null && byId.TryGetValue(c.Partner, out var x) ? x : null;
                var partnerItem = partner?.Item;
                var field = new Obj().Set("feld", c.Id).Set("uniqueId", c.Data.UniqueId).Set("row", c.Row).Set("col", c.Col)
                    .Set("typ", c.PlateCell ? "plattenfeld" : c.Required != null ? "sonderfeld (nur ein bestimmter Gegenstand)" : "unbekannt")
                    .Set("partner", c.PlateCell ? c.Partner ?? U.Unknown : null)
                    .Set("verlangt", c.Required)
                    .Set("verlangtVorhanden", c.Required == null || item != null ? null : (object)Where(c.Required))
                    .Set("hinweis", c.Other)
                    .Set("aktiv", c.Data.IsInGame ? null : (object)false);
                if (item != null)
                {
                    var symbols = Symbols(item.Blueprint.name);
                    field.Set("platte", item.Blueprint.name).Set("drehung", "erste Hälfte liegt hier, zweite auf " + (c.Partner ?? "?"))
                        .Set("zeigt", symbols?[0]);
                }
                else if (partnerItem != null) field.Set("belegtDurch", c.Partner).Set("zeigt", Symbols(partnerItem.Blueprint.name)?[1]);
                if (c.PlateCell && supported)
                    field.Set("erlaubt", "jede Platte der Farbe " + color)
                        .Set("grenztAn", adjacency.TryGetValue(c.Id, out var others) ? others.ToList() : null);
                // Nur sinnvoll, wenn schon etwas liegt: mit diesem Feld liegt die erste Hälfte hier.
                if (supported && c.PlateCell && c.Partner != null && item == null && partnerItem == null && shown.Count > 0)
                    field.With("passtZuNachbarn", owned.Where(bp => FitsNeighbours(c, bp, adjacency, shown)).ToList());
                return field;
            }).ToList();

            var plates = stock.GroupBy(s => new { s.Item.Blueprint, s.Where }).Select(g => new Obj()
                .Set("bp", g.Key.Blueprint.name).Set("name", U.Text(() => g.First().Item.Name))
                .Set("count", g.Sum(s => s.Item.Count)).Set("wo", g.Key.Where)
                .Set("symbole", Symbols(g.Key.Blueprint.name))
                .Set("form", Symbols(g.Key.Blueprint.name) != null ? "1x2 (zwei Felder)" : "Sonderteil")).ToList();

            var result = new Obj().Set("farbe", color ?? U.Unknown).Set("geloest", IsSolved(color));
            if (!supported)
                return result.Set("nichtUnterstuetzt", "Dieses Rätsel ist anders aufgebaut; Partner, Regeln und Platten sind nicht ermittelbar.")
                    .Set("fields", fields);
            if (plateCells.Count > 0)
                result.Set("raster", new Obj()
                    .Set("zeilen", new[] { plateCells.Min(c => c.Row), plateCells.Max(c => c.Row) })
                    .Set("spalten", new[] { plateCells.Min(c => c.Col), plateCells.Max(c => c.Col) }));
            // Ohne ausdrückliche Anforderung wird die Lösung weder gelesen noch ausgegeben.
            if (withSolution) result.Set("loesung", Solution(cells, color));
            return result
                .Set("drehungen", "0 = erste Hälfte auf dem genannten Feld, 180 = erste Hälfte auf dessen Partnerfeld")
                .Set("regel", "Eine Platte belegt ein Feld und dessen Partner. Beim Einlegen prüft das Spiel nur die Farbe, keine "
                    + "Nachbarn. Gelöst ist das Rätsel allein bei der hinterlegten Anordnung. Unter grenztAn stehen laut Spieldaten "
                    + "die Felder, die dasselbe Symbol zeigen sollen wie dieses (die Lösung erfüllt das).")
                .Set("fields", fields)
                .Set("plattenHinweis", owned.Count == 0 ? "Keine Platten dieser Farbe in Inventar oder Truhe (Schlüsselteile nicht mitgezählt)." : null)
                .With("platten", plates);
        }

        // Aus der Lösungsprüfung des Spiels: je Position die Platte und, auf welchem Feld ihre erste Hälfte liegt.
        private static object Solution(List<Cell> cells, string color)
        {
            var etude = Checker(color);
            if (etude == null) return U.Unknown;

            var byUnique = cells.ToDictionary(c => c.Data.UniqueId);
            var groups = new List<List<KeyValuePair<Cell, string>>>();
            var complete = true;
            KeyValuePair<Cell, string>? Requirement(Condition c)
            {
                if (c is ItemBlueprint item && !item.Not && item.Item is FirstItemFromLootEvaluator loot
                    && loot.LootObject != null && byUnique.TryGetValue(loot.LootObject.UniqueId, out var cell))
                    return new KeyValuePair<Cell, string>(cell, item.Blueprint?.Get()?.name);
                return null;
            }
            void Collect(ConditionsChecker checker)
            {
                var conditions = checker?.Conditions ?? new Condition[0];
                if (checker != null && checker.Operation == Operation.Or && conditions.Length > 1)
                {
                    if (conditions.All(c => c is IsLootEmpty)) return;
                    var options = conditions.Select(Requirement).ToList();
                    if (options.All(o => o != null)) groups.Add(options.Select(o => o.Value).ToList());
                    else complete = false;
                    return;
                }
                foreach (var c in conditions)
                {
                    if (c is OrAndLogic logic) Collect(logic.ConditionsChecker);
                    else if (Requirement(c) is KeyValuePair<Cell, string> single) groups.Add(new List<KeyValuePair<Cell, string>> { single });
                    else if (!(c is IsLootEmpty)) complete = false;
                }
            }
            Collect(etude.ActivationCondition);

            var entries = new List<Obj>();
            foreach (var group in groups)
            {
                var cell = group[0].Key;
                var partner = cell.Partner == null ? null : cells.First(c => c.Id == cell.Partner);
                // Feld-ID der Position ist das in der Reihenfolge erste der beiden Felder.
                var main = partner != null && cells.IndexOf(partner) < cells.IndexOf(cell) ? partner : cell;
                var samePair = group.All(g => g.Value == group[0].Value && (g.Key == cell || g.Key == partner));
                if (group.Count > 1 && !samePair) { complete = false; continue; }
                entries.Add(new Obj().Set("feld", main.Id).Set("platte", group[0].Value)
                    .Set("drehung", partner == null ? null : (object)(group.Count > 1 || cell == main ? 0 : 180))
                    .Set("drehungEgal", group.Count > 1 ? (object)true : null));
            }
            var result = new Obj().Set("felder", entries);
            if (!complete || entries.Count == 0) result.Set("hinweis", "Lösung nicht vollständig ermittelbar.");
            return result;
        }

        private static string Where(string bp)
        {
            var places = Stocked(x => x == bp).Select(s => s.Where).Distinct().ToList();
            return places.Count == 0 ? "nein (weder Inventar noch Truhe)" : string.Join(", ", places);
        }

        private static Cell FindCell(List<Cell> cells, string field)
        {
            var id = Required(field, "feld");
            id = CellId(id) ?? id;
            return cells.FirstOrDefault(c => c.Id == id)
                ?? throw new ApiError(404, "Feld nicht gefunden: " + field, cells.Select(c => c.Id).ToList());
        }

        private static Obj PairState(List<Cell> cells, Cell a, string color) => new Obj()
            .Set("felder", new[] { a.Id, a.Partner }.Select(id =>
            {
                var cell = cells.First(c => c.Id == id);
                return new Obj().Set("feld", id).Set("platte", cell.Item?.Blueprint.name)
                    .Set("symbole", cell.Item == null ? null : Symbols(cell.Item.Blueprint.name));
            }).ToList())
            .Set("geloest", IsSolved(color));

        private static Cell PlateTarget(List<Cell> cells, string color, string field)
        {
            var cell = FindCell(cells, field);
            if (!cell.PlateCell || cell.Partner == null)
                throw new ApiError(409, "Feld " + cell.Id + " ist kein gewöhnliches Plattenfeld. Sonderfelder lassen sich nicht "
                    + "wieder leeren und werden nur im Spiel selbst belegt.");
            if (Equals(IsSolved(color), true)) throw new ApiError(409, "Das Rätsel ist schon gelöst.");
            if (!cell.Data.IsInGame) throw new ApiError(409, "Feld " + cell.Id + " ist gerade nicht aktiv.");
            return cell;
        }

        // Die Plattenfelder rufen beim Schließen ihres Fensters "Update etudes" auf; das tun wir nach dem Umlegen auch.
        private static void UpdatePuzzle() => Game.Instance.Player.EtudesSystem.UpdateEtudes();

        public static Obj PlaceSlab(JObject p)
        {
            var cells = PuzzleCells(out var color);
            var cell = PlateTarget(cells, color, (string)p["feld"]);
            var turn = p["drehung"]?.Type == JTokenType.Integer ? (int)p["drehung"] : 0;
            if (turn != 0 && turn != 180) throw new ApiError(400, "drehung: 0 oder 180");
            if (turn == 180) cell = PlateTarget(cells, color, cell.Partner);
            var partner = cells.First(c => c.Id == cell.Partner);
            if (cell.Item != null || partner.Item != null)
                throw new ApiError(409, "Dort liegt schon eine Platte. Zuerst remove_slab(" + (cell.Item != null ? cell.Id : partner.Id) + ").");

            var name = Required((string)p["item"], "item");
            const StringComparison ic = StringComparison.CurrentCultureIgnoreCase;
            var found = Stocked(bp => PlateColor(bp) == color).Where(s => s.Item.Blueprint.name.Equals(name, ic) || s.Item.UniqueId == name
                || (U.Text(() => s.Item.Name) ?? "").Equals(name, ic)).ToList();
            if (found.Count == 0) throw new ApiError(404, "Platte nicht gefunden: " + name);
            if (found.Select(s => s.Item.Blueprint).Distinct().Count() > 1)
                throw new ApiError(409, "Name nicht eindeutig, bitte bp angeben.", found.Select(s => s.Item.Blueprint.name).Distinct().ToList());
            var source = found.FirstOrDefault(s => !s.Where.Contains("nicht erreichbar"))
                ?? throw new ApiError(409, "Die Platte liegt nur in der Truhe; die ist von hier aus nicht erreichbar.");
            if (!cell.Part.CanInsertItem(source.Item))
                throw new ApiError(409, "Das Spiel lässt " + source.Item.Blueprint.name + " auf Feld " + cell.Id
                    + " nicht zu (falsche Plattenart).");
            source.Source.Transfer(source.Item, 1, cell.Part.Loot);
            if (cell.Item?.Blueprint != source.Item.Blueprint && cell.Item == null)
                throw new ApiError(409, "Das Spiel hat die Platte nicht übernommen.");
            UpdatePuzzle();
            return new Obj().Set("placed", cell.Item.Blueprint.name).Set("from", source.Where).Set("state", PairState(cells, cell, color));
        }

        public static Obj RemoveSlab(JObject p)
        {
            var cells = PuzzleCells(out var color);
            var cell = PlateTarget(cells, color, (string)p["feld"]);
            if (cell.Item == null) cell = PlateTarget(cells, color, cell.Partner);
            var item = cell.Item ?? throw new ApiError(409, "Dort liegt keine Platte.");
            var name = item.Blueprint.name;
            cell.Part.Loot.Transfer(item, 1, Game.Instance.Player.Inventory);
            if (cell.Item != null) throw new ApiError(409, "Das Spiel hat die Platte nicht herausgegeben.");
            UpdatePuzzle();
            return new Obj().Set("removed", name).Set("to", "Inventar").Set("state", PairState(cells, cell, color));
        }
    }
}
