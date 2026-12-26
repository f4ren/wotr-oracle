using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.Controllers.Dialog;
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
    internal static class Dialog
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

        public static object Read()
        {
            U.RequireSave();
            var game = Game.Instance;
            var dc = game.DialogController;
            var mode = game.CurrentMode;
            if (dc?.Dialog == null || (mode != GameModeType.Dialog && !Object.FindObjectsOfType<DialogAnswerView>().Any()))
                return new Obj().Set("active", false);

            var result = new Obj().Set("active", true)
                .Set("type", dc.Dialog.Type.ToString())
                .Set("bp", dc.Dialog.name)
                .Set("speaker", U.Text(() => dc.CurrentSpeakerName));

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
                .Select(x => new Obj()
                    .Set("text", U.Clean(x.view.AnswerText.text))
                    .Set("bp", x.vm.Answer.Value?.name)
                    .Set("disabled", x.vm.Enable.Value ? null : (object)true))
                .ToList();
            // "Weiter"/"Ende" und Zwischenkapitel nutzen andere Ansichten.
            if (answers.Count == 0)
                answers = dc.Answers.Select(a => new Obj().Set("text", U.Text(() => a.DisplayText)).Set("bp", a.name)).ToList();
            return result.Set("answers", answers);
        }
    }
}
