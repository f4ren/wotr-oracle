using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints.Root;
using Kingmaker.Globalmap.Blueprints;
using Kingmaker.Globalmap.State;

namespace WrathStateExport
{
    // Lage auf der Weltkarte. Liest nur vorhandene Zustände: GetPointState/GetEdgeState/PathManager
    // würden fehlende Objekte anlegen und werden deshalb nicht benutzt.
    internal class WorldMap
    {
        private readonly GlobalMapState _map;
        private readonly Dictionary<BlueprintGlobalMapPoint, string> _labels = new Dictionary<BlueprintGlobalMapPoint, string>();
        private readonly Dictionary<BlueprintGlobalMapPoint, List<KeyValuePair<BlueprintGlobalMapPoint, float>>> _graph =
            new Dictionary<BlueprintGlobalMapPoint, List<KeyValuePair<BlueprintGlobalMapPoint, float>>>();
        private static int PerMile => Math.Max(1, (int)BlueprintRoot.Instance.GlobalMap.ArmyMovementPointsPerMileCost);

        public WorldMap(GlobalMapState map)
        {
            _map = map;
            // Nur Wege, die auf der Karte aufgedeckt und offen sind.
            foreach (var edge in map.Edges.Where(e => e.Value.Revealed && !U.Safe(() => e.Key.IsLocked)))
            {
                var bp = edge.Key;
                Link(bp.Point1, bp.Point2, bp.Length);
                Link(bp.Point2, bp.Point1, bp.Length);
            }
        }

        private void Link(BlueprintGlobalMapPoint from, BlueprintGlobalMapPoint to, float length)
        {
            if (!_graph.TryGetValue(from, out var list)) _graph[from] = list = new List<KeyValuePair<BlueprintGlobalMapPoint, float>>();
            list.Add(new KeyValuePair<BlueprintGlobalMapPoint, float>(to, length));
        }

        // Unentdeckte oder namenlose Orte bekommen nur eine Nummer, damit nichts verraten wird.
        private string Label(BlueprintGlobalMapPoint point)
        {
            if (_labels.TryGetValue(point, out var label)) return label;
            if (_map.Points.TryGetValue(point, out var state) && state.IsRevealed) label = U.Text(() => state.Name);
            return _labels[point] = label ?? "Wegpunkt " + (_labels.Count + 1);
        }

        public object Position(GlobalMapPosition p)
        {
            if (p?.Location != null) return new Obj().Set("at", Label(p.Location));
            if (p?.Edge == null) return null;
            return new Obj().Set("from", Label(p.Edge.Point1)).Set("to", Label(p.Edge.Point2))
                .Set("percent", (int)Math.Round(p.EdgePosition * 100));
        }

        // Kosten in Bewegungspunkten über aufgedeckte Wege, null wenn keiner bekannt ist.
        public int? Cost(GlobalMapPosition a, GlobalMapPosition b)
        {
            if (a == null || b == null) return null;
            var best = float.MaxValue;
            if (a.Location != null && a.Location == b.Location) best = 0;
            if (a.Edge != null && a.Edge == b.Edge) best = Math.Abs(a.EdgePosition - b.EdgePosition) * a.Edge.Length;

            var distance = new Dictionary<BlueprintGlobalMapPoint, float>();
            foreach (var start in Ends(a)) distance[start.Key] = start.Value;
            var open = new HashSet<BlueprintGlobalMapPoint>(distance.Keys);
            while (open.Count > 0)
            {
                var current = open.OrderBy(x => distance[x]).First();
                open.Remove(current);
                if (!_graph.TryGetValue(current, out var next)) continue;
                foreach (var n in next)
                {
                    var d = distance[current] + n.Value;
                    if (distance.TryGetValue(n.Key, out var old) && old <= d) continue;
                    distance[n.Key] = d;
                    open.Add(n.Key);
                }
            }
            foreach (var end in Ends(b))
                if (distance.TryGetValue(end.Key, out var d)) best = Math.Min(best, d + end.Value);
            return best == float.MaxValue ? (int?)null : (int)Math.Ceiling(best / PerMile);
        }

        private static IEnumerable<KeyValuePair<BlueprintGlobalMapPoint, float>> Ends(GlobalMapPosition p)
        {
            if (p.Location != null) yield return new KeyValuePair<BlueprintGlobalMapPoint, float>(p.Location, 0);
            else if (p.Edge != null)
            {
                yield return new KeyValuePair<BlueprintGlobalMapPoint, float>(p.Edge.Point1, p.EdgePosition * p.Edge.Length);
                yield return new KeyValuePair<BlueprintGlobalMapPoint, float>(p.Edge.Point2, (1 - p.EdgePosition) * p.Edge.Length);
            }
        }
    }
}
