using System;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using UnityModManagerNet;

namespace WrathStateExport
{
    public class Config
    {
        public int Port = 8765;
        // Angriffsboni wie der Charakterbogen berechnen (löst reine Rechenregeln aus).
        public bool AttackBonuses = true;
        // Schreibaktionen (Ausrüstung, Automatik, Schalter). Standard: aus.
        public bool AllowWrites = false;
    }

    public static class Main
    {
        internal static UnityModManager.ModEntry Mod;
        internal static Config Config = new Config();
        private static Server _server;

        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            Mod = modEntry;
            LoadConfig();
            modEntry.OnToggle = (m, on) => { if (on) StartServer(); else StopServer(); return true; };
            modEntry.OnUpdate = (m, dt) => { Dialog.Expire(); MainThread.Pump(); };
            modEntry.OnUnload = m => { StopServer(); return true; };
            modEntry.OnGUI = m =>
            {
                GUILayout.Label(_server != null
                    ? "Läuft auf http://127.0.0.1:" + _server.Port + "/ (Port in config.json ändern)"
                    : "Server läuft nicht, siehe Log.");
                var allow = GUILayout.Toggle(Config.AllowWrites, "Schreibaktionen erlauben (Ausrüstung, Schalter, Level-Up, Dialog, Speichern)");
                if (allow != Config.AllowWrites)
                {
                    Config.AllowWrites = allow;
                    SaveConfig();
                }
            };
            StartServer();
            return true;
        }

        private static void LoadConfig()
        {
            var path = Path.Combine(Mod.Path, "config.json");
            try
            {
                if (File.Exists(path)) Config = JsonConvert.DeserializeObject<Config>(File.ReadAllText(path)) ?? new Config();
                else File.WriteAllText(path, JsonConvert.SerializeObject(Config, Formatting.Indented));
            }
            catch (Exception e) { Mod.Logger.Error("config.json: " + e.Message); }
        }

        private static void SaveConfig()
        {
            try { File.WriteAllText(Path.Combine(Mod.Path, "config.json"), JsonConvert.SerializeObject(Config, Formatting.Indented)); }
            catch (Exception e) { Mod.Logger.Error("config.json: " + e.Message); }
        }

        private static void StartServer()
        {
            if (_server != null) return;
            try
            {
                _server = new Server(Config.Port);
                Mod.Logger.Log("Lausche auf 127.0.0.1:" + Config.Port + ", runInBackground=" + Application.runInBackground);
            }
            catch (Exception e)
            {
                _server = null;
                Mod.Logger.Error("Server-Start fehlgeschlagen (Port " + Config.Port + " belegt?): " + e.Message);
            }
        }

        private static void StopServer()
        {
            _server?.Stop();
            _server = null;
        }
    }
}
