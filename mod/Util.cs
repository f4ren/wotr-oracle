using Kingmaker.UI.Common;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Persistence;

namespace WrathStateExport
{
    // Kompaktes JSON-Objekt: leere Werte werden weggelassen.
    internal class Obj : Dictionary<string, object>
    {
        public Obj Set(string key, object value)
        {
            if (value == null) return this;
            if (value is string s && s.Length == 0) return this;
            if (value is ICollection c && c.Count == 0) return this;
            this[key] = value;
            return this;
        }
    }

    internal static class U
    {
        private static readonly Regex Tags = new Regex("<[^<>]*>");

        // Fehlende Übersetzungen liefert das Spiel als "[unknown key: …]".
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = Tags.Replace(s, "").Trim();
            return s.Length == 0 || s.StartsWith("[unknown key") ? null : s;
        }

        public static string Short(string s, int max)
        {
            s = Clean(s);
            return s == null || s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        // Einzelne Lesefehler (z. B. in Textvorlagen) dürfen nicht die ganze Antwort kippen.
        public static T Safe<T>(Func<T> f, T fallback = default)
        {
            try { return f(); }
            catch (Exception e) { Main.Mod.Logger.Log("Lesefehler: " + e.GetType().Name + " " + e.Message); return fallback; }
        }

        public static string Text(Func<string> f) => Clean(Safe(f));

        // Kreuzzugsoptionen tragen die Auswirkungen im Tooltip eines Glossarlinks "[Auswirkungen der Entscheidung]".
        private static readonly Regex Glossary = new Regex("<link=\"?Encyclopedia:([^\">]+)\"?>(.*?)</link>", RegexOptions.Singleline);

        public static Obj Choice(Func<string> f)
        {
            var raw = Safe(f);
            if (string.IsNullOrEmpty(raw)) return null;
            var effects = new List<string>();
            var text = Glossary.Replace(raw, m =>
            {
                var effect = Text(() => UIUtility.GetGlossaryEntry(m.Groups[1].Value)?.Description);
                if (effect != null) effects.Add(effect);
                // Der eingeklammerte Platzhalter entfällt, sonstige verlinkte Wörter bleiben im Satz.
                var label = Clean(m.Groups[2].Value) ?? "";
                return label.StartsWith("[") ? "" : label;
            });
            var clean = Clean(text);
            return clean == null ? null : new Obj().Set("text", clean).Set("effects", string.Join("\n", effects.ToArray()));
        }

        public static Obj Named(Func<string> name, SimpleBlueprint bp)
        {
            var display = Text(name);
            return new Obj().Set("name", display ?? bp?.name).Set("bp", bp?.name);
        }

        public static object Field(object target, string name)
        {
            for (var t = target?.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(target);
                var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (p != null) return p.GetValue(target);
            }
            return null;
        }

        public static void RequireSave()
        {
            if (LoadingProcess.Instance.IsLoadingInProcess) throw new ApiError(503, "Das Spiel lädt gerade");
            if (!SaveLoaded()) throw new ApiError(409, "Kein Spielstand geladen");
        }

        private static bool SaveLoaded()
        {
            try
            {
                var game = Game.Instance;
                return !game.RootUiContext.IsMainMenu && game.CurrentlyLoadedArea != null
                    && game.Player?.MainCharacter.Value != null;
            }
            // Im Hauptmenü gibt es je nach Zustand noch gar keinen Spielzustand.
            catch (NullReferenceException) { return false; }
        }
    }
}
