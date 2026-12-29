using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.Controllers.Dialog;
using Kingmaker.DialogSystem.Blueprints;
using Kingmaker.Enums;
using Kingmaker.GameModes;
using Kingmaker.UI.MVVM._PCView.Dialog.Dialog;
using Kingmaker.UI.MVVM._VM.Dialog.Dialog;
using Kingmaker.UI.Models.Log.CombatLog_ThreadSystem;
using Kingmaker.UI.Models.Log.CombatLog_ThreadSystem.LogThreads.Dialog;
using Kingmaker.UI.Models.Log.CombatLog_ThreadSystem.LogThreads.LifeEvents;
using UnityEngine;
using Object = UnityEngine.Object;

namespace WrathStateExport
{
    // Liest die bereits angezeigten Texte. Bedingungen werden nie neu ausgewertet,
    // denn BlueprintAnswer.CanShow() würfelt Proben und speichert das Ergebnis.
    internal static partial class Dialog
    {
        // Gesprächsprotokoll aus dem Spiellog. Das Spiel speichert es nicht im Spielstand.
        public static object History(int limit)
        {
            U.RequireSave();
            var lines = LogThreadService.Instance.AllThreads
                .Where(t => t is DialogHistoryLogThread || t is DialogCueLogThread || t is DialogLogThread)
                .SelectMany(t => t.AllMessages)
                .OrderBy(m => m.Received)
                .Select(m => U.Clean(m.Message))
                .Where(s => s != null)
                .ToList();
            var skip = Math.Max(0, lines.Count - Math.Max(1, limit));
            return new Obj()
                .Set("note", lines.Count == 0 ? "Seit Spielstart noch kein Gespräch protokolliert" : null)
                .Set("older", skip > 0 ? (object)skip : null)
                .Set("lines", lines.Skip(skip).ToList());
        }

        // Nur Folgen, die direkt an der Antwort hängen. Aktionen werden weder ausgeführt noch aufgezählt
        // (Spoiler); Bedingungen werden nicht geprüft.
        private static Obj Answer(string raw, BlueprintAnswer bp, bool enabled)
        {
            var tooltip = U.Effects(raw, out var text);
            var result = new Obj().Set("text", text).Set("bp", bp?.name).Set("id", bp?.AssetGuidThreadSafe).Set("disabled", enabled ? null : (object)true);
            if (bp == null) return result.Set("effects", U.Unknown).Set("requirements", U.Unknown);

            var effects = new List<string>();
            if (tooltip != null) effects.Add(tooltip);
            else if (U.Safe(() => bp.OnSelect?.HasActions == true)) effects.Add("nicht ermittelbar (vom Spiel nicht angezeigt)");
            if (bp.AlignmentShift.Value > 0) effects.Add("Gesinnung verschiebt sich: " + German(bp.AlignmentShift.Direction.ToString()));
            result.Set("effects", effects.Count > 0 ? string.Join("\n", effects.ToArray()) : "keine direkte Folge an der Antwort");

            var requirements = new List<string>();
            if (bp.AlignmentRequirement != AlignmentComponent.None)
                requirements.Add("Gesinnung: " + German(bp.AlignmentRequirement.ToString()));
            if (bp.MythicRequirement != Mythic.None) requirements.Add("Mythischer Pfad: " + bp.MythicRequirement);
            if (U.Safe(() => bp.SelectConditions?.HasConditions == true))
                requirements.Add("weitere Bedingung, vom Spiel nicht angezeigt");
            return result.Set("requirements", requirements.Count > 0 ? string.Join("; ", requirements.ToArray()) : "keine");
        }

        private static string German(string alignment)
        {
            switch (alignment)
            {
                case "Good": return "Gut";
                case "Evil": return "Böse";
                case "Lawful": return "Rechtschaffen";
                case "Chaotic": return "Chaotisch";
                case "TrueNeutral": return "Neutral";
                default: return alignment;
            }
        }

        public static object Read()
        {
            U.RequireSave();
            var game = Game.Instance;
            var dc = game.DialogController;
            var mode = game.CurrentMode;
            if (dc?.Dialog == null || (mode != GameModeType.Dialog && !Object.FindObjectsOfType<DialogAnswerView>().Any()))
                return WithSaveInfo(new Obj().Set("active", false));

            var result = new Obj().Set("active", true)
                .Set("type", dc.Dialog.Type.ToString())
                .Set("bp", dc.Dialog.name)
                .Set("speaker", U.Text(() => dc.CurrentSpeakerName))
                .Set("id", dc.Dialog.AssetGuidThreadSafe)
                .Set("cue", dc.CurrentCue?.AssetGuidThreadSafe);

            var cues = new List<string>();
            if (U.Field(dc, "m_BookPageCues") is IEnumerable pages)
                foreach (CueShowData page in pages)
                    cues.Add(U.Text(() => page.Cue.DisplayText));
            if (cues.Count == 0 && dc.CurrentCue != null) cues.Add(U.Text(() => dc.CurrentCue.DisplayText));
            result.Set("text", string.Join("\n", cues.Where(c => c != null).ToArray()));

            var answers = Object.FindObjectsOfType<DialogAnswerView>()
                .Where(v => v.isActiveAndEnabled && v.AnswerText != null)
                .Select(v => new { view = v, vm = U.Field(v, "ViewModel") as AnswerVM })
                .Where(x => x.vm != null)
                .OrderBy(x => x.vm.Index)
                .Select(x => Answer(x.view.AnswerText.text, x.vm.Answer.Value, x.vm.Enable.Value))
                .ToList();
            // "Weiter"/"Ende" und Zwischenkapitel nutzen andere Ansichten.
            if (answers.Count == 0)
                answers = dc.Answers.Select(a => new Obj().Set("text", U.Text(() => a.DisplayText)).Set("bp", a.name)
                    .Set("id", a.AssetGuidThreadSafe)).ToList();
            return WithSaveInfo(result.Set("answers", answers));
        }
    }
}
