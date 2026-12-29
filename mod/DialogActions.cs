using System;
using System.Linq;
using Kingmaker;
using Kingmaker.Blueprints.Root;
using Kingmaker.DialogSystem.Blueprints;
using Kingmaker.EntitySystem.Persistence;
using Kingmaker.GameModes;
using Kingmaker.Settings;
using Kingmaker.UI.MVVM._PCView.Dialog.Dialog;
using Kingmaker.UI.MVVM._VM.Dialog.Dialog;
using Newtonsoft.Json.Linq;
using Object = UnityEngine.Object;

namespace WrathStateExport
{
    internal static partial class Dialog
    {
        // Das Spiel erlaubt im Dialog kein Speichern. Deshalb muss vorher ein frischer Stand vorhanden sein.
        private const int MaxSaveAgeMinutes = 15;

        private static void CheckSwitchAndSave()
        {
            if (!Main.Config.AllowWrites)
                throw new ApiError(403, "Schreibaktionen sind aus. In den Mod-Einstellungen (Unity Mod Manager) einschalten.");
            U.RequireSave();
            if (Game.Instance.Player.IsInCombat) throw new ApiError(409, "Im Kampf nicht möglich.");
            if ((bool)SettingsRoot.Difficulty.OnlyOneSave)
                throw new ApiError(409, "Im Einzelspielstand-Modus gibt es kein Zurück, deshalb gesperrt.");
        }

        private static TimeSpan Age(SaveInfo save) => Game.Instance.Player.RealTime - save.GameTotalTime;

        // Neuester Stand dieses Durchlaufs, der nicht "in der Zukunft" liegt.
        private static SaveInfo LastSave()
        {
            var manager = Game.Instance.SaveManager;
            manager.UpdateSaveListIfNeeded();
            var gameId = Game.Instance.Player.GameId;
            SaveInfo best = null;
            foreach (var save in manager)
                if (save.GameId == gameId && save.IsActuallySaved && Age(save) >= TimeSpan.Zero && (best == null || Age(save) < Age(best)))
                    best = save;
            return best;
        }

        private static bool Recent(SaveInfo save) => save != null && Age(save) <= TimeSpan.FromMinutes(MaxSaveAgeMinutes);

        private static Obj Describe(SaveInfo save) => new Obj().Set("name", save.Name).Set("playMinutesAgo", (int)Age(save).TotalMinutes);

        // Gilt für das laufende Gespräch, nachdem beim ersten select_answer ein frischer Stand vorlag.
        private static SaveInfo _approved;
        private static BlueprintDialog _approvedDialog;
        private static Player _approvedPlayer;

        // Jedes Bild: endet das Gespräch oder wird ein Stand geladen, verfällt die Freigabe.
        public static void Expire()
        {
            if (_approved == null) return;
            var game = Game.Instance;
            if (game?.Player == _approvedPlayer && game.DialogController?.Dialog == _approvedDialog) return;
            _approved = null;
            _approvedDialog = null;
            _approvedPlayer = null;
        }

        // Für get_dialog: warnen können, bevor ein Gespräch beginnt.
        private static Obj WithSaveInfo(Obj result)
        {
            Expire();
            if (_approved != null) return result.Set("restorePoint", Describe(_approved));
            var save = U.Safe(LastSave);
            return result.Set("lastSave", save == null ? (object)"keiner" : Describe(save).Set("recentEnough", Recent(save)));
        }

        public static Obj CreateSave(JObject p)
        {
            var game = Game.Instance;
            if (!game.SaveManager.IsSaveAllowed(SaveInfo.SaveType.Manual))
                throw new ApiError(409, "Das Spiel erlaubt gerade kein Speichern (z. B. Dialog, Kampf, Rast oder Zwischensequenz).");
            game.SaveManager.UpdateSaveListIfNeeded();
            var save = game.SaveManager.CreateNewSave("Claude " + DateTime.Now.ToString("yyyy-MM-dd HH-mm"));
            game.SaveGame(save);
            return new Obj().Set("save", save.Name).Set("state", "wird gespeichert");
        }

        public static void CheckSaveAllowed() => CheckSwitchAndSave();

        public static Obj SelectAnswer(JObject p)
        {
            var wanted = (string)p["answer_bp"];
            var expected = (string)p["expected_dialog_bp"];
            var expectedCue = (string)p["expected_cue"];
            if (string.IsNullOrEmpty(wanted) || string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(expectedCue))
                throw new ApiError(400, "Felder fehlen: answer_bp, expected_dialog_bp und expected_cue");

            var game = Game.Instance;
            var dc = game.DialogController;
            if (dc?.Dialog == null || game.CurrentMode != GameModeType.Dialog) throw new ApiError(409, "Es läuft kein Dialog.");
            if (dc.CurrentCue == null) throw new ApiError(409, "Gerade ist keine Antwort möglich.");
            if (dc.Dialog.name != expected && dc.Dialog.AssetGuidThreadSafe != expected) throw new ApiError(409, "Der Dialog hat sich geändert. Bitte neu lesen.");
            if (dc.CurrentCue.AssetGuidThreadSafe != expectedCue)
                throw new ApiError(409, "Der Dialog ist inzwischen weitergegangen. Bitte neu lesen.");

            // Nach Spielzeit, nicht Uhrzeit: nach dem Laden eines älteren Stands zählt ein späterer nicht.
            // Nur beim ersten Mal je Gespräch; danach zählt derselbe Wiederherstellungspunkt weiter.
            Expire();
            var save = _approved ?? LastSave();
            if (_approved == null && !Recent(save))
                throw new ApiError(409, "Kein Spielstand aus den letzten " + MaxSaveAgeMinutes + " Spielminuten. Im Dialog kann nicht "
                    + "gespeichert werden: Gespräch beenden oder letzten Stand laden, speichern (create_save) und neu beginnen.");

            bool Is(BlueprintAnswer a) => a != null && (a.name == wanted || a.AssetGuidThreadSafe == wanted);
            var shown = Object.FindObjectsOfType<DialogAnswerView>()
                .Where(v => v.isActiveAndEnabled && v.AnswerText != null)
                .Select(v => new { view = v, vm = U.Field(v, "ViewModel") as AnswerVM })
                .Where(x => x.vm != null).ToList();
            var hits = shown.Where(x => Is(x.vm.Answer.Value)).ToList();
            if (hits.Count > 1)
                throw new ApiError(409, "Mehrere Antworten passen, bitte die id angeben.",
                    hits.Select(x => U.Clean(x.view.AnswerText.text) + " | " + x.vm.Answer.Value.AssetGuidThreadSafe).ToList());

            var expectedDialog = dc.Dialog;
            string text;
            if (hits.Count == 1)
            {
                var answer = hits[0].vm.Answer.Value;
                if (!hits[0].vm.Enable.Value) throw new ApiError(409, "Diese Antwort ist nicht wählbar.");
                if (answer.CharacterSelection.SelectionType == Kingmaker.DialogSystem.CharacterSelection.Type.Manual)
                    throw new ApiError(409, "Hier muss im Spiel ein Charakter gewählt werden.");
                U.Effects(hits[0].view.AnswerText.text, out text);
                // Dasselbe wie ein Klick auf die Antwort.
                hits[0].vm.OnChooseAnswer();
            }
            else
            {
                // "Weiter" und "Ende" haben keine Antwortansicht.
                var system = shown.Count == 0 ? dc.Answers.FirstOrDefault(a => Is(a) && a.IsSystem()) : null;
                if (system == null) throw new ApiError(409, "Diese Antwort steht nicht (mehr) zur Auswahl. Bitte neu lesen.");
                text = U.Text(() => system.DisplayText);
                dc.SelectAnswer(system);
            }
            _approved = save;
            _approvedDialog = expectedDialog;
            _approvedPlayer = game.Player;
            return new Obj().Set("selected", text).Set("restorePoint", Describe(save));
        }
    }
}
