using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrathStateExport
{
    internal class ApiError : Exception
    {
        public readonly int Status;
        public readonly object Extra;
        public ApiError(int status, string message, object extra = null) : base(message) { Status = status; Extra = extra; }
    }

    // Spieldaten werden ausschließlich hier, auf dem Unity-Hauptthread, gelesen.
    internal static class MainThread
    {
        private class Job
        {
            public Func<object> Work;
            public object Result;
            public Exception Error;
            // 0 wartet, 1 läuft, 2 aufgegeben
            public int State;
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
        }

        private static readonly ConcurrentQueue<Job> Queue = new ConcurrentQueue<Job>();

        public static object Run(Func<object> work, int timeoutMs)
        {
            var job = new Job { Work = work };
            Queue.Enqueue(job);
            if (!job.Done.WaitOne(timeoutMs))
            {
                if (Interlocked.CompareExchange(ref job.State, 2, 0) == 1)
                    throw new ApiError(504, "Ergebnis unbekannt: Die Aktion lief bereits. Zustand prüfen, nicht blind wiederholen.");
                throw new ApiError(504, "Zeitüberschreitung: Das Spiel hat nicht geantwortet (lädt, hängt oder pausiert im Hintergrund)");
            }
            if (job.Error != null) throw job.Error;
            return job.Result;
        }

        public static void Pump()
        {
            while (Queue.TryDequeue(out var job))
            {
                if (Interlocked.CompareExchange(ref job.State, 1, 0) != 0) continue;
                try { job.Result = job.Work(); }
                catch (Exception e) { job.Error = e; }
                job.Done.Set();
            }
        }
    }

    internal class Server
    {
        private readonly HttpListener _listener = new HttpListener();
        public readonly int Port;

        public Server(int port)
        {
            Port = port;
            _listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            _listener.Start();
            new Thread(Accept) { IsBackground = true, Name = "WrathStateExport" }.Start();
        }

        public void Stop()
        {
            try { _listener.Close(); } catch { }
        }

        private void Accept()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = _listener.GetContext(); }
                catch { break; }
                ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
            }
        }

        private static void Handle(HttpListenerContext ctx)
        {
            int status = 200;
            object body;
            try
            {
                // Schutz vor DNS-Rebinding aus dem Browser.
                var host = (ctx.Request.UserHostName ?? "").Split(':')[0];
                if (host != "127.0.0.1" && host != "localhost") throw new ApiError(403, "Unzulässiger Host");
                var write = ctx.Request.Url.AbsolutePath.StartsWith("/action/");
                if (ctx.Request.HttpMethod != (write ? "POST" : "GET")) throw new ApiError(405, "Methode nicht erlaubt");

                var path = ctx.Request.RawUrl.Split('?')[0].Trim('/').Split('/');
                var route = path[0].ToLowerInvariant();
                var arg = path.Length > 1 ? Uri.UnescapeDataString(path[1]) : null;
                var arg2 = path.Length > 2 ? Uri.UnescapeDataString(path[2]) : null;
                if (write)
                {
                    body = Write(ctx.Request, arg);
                    Send(ctx, status, body);
                    return;
                }
                Func<object> work;
                switch (route)
                {
                    case "party": work = Readers.Party; break;
                    case "character": work = () => Readers.Character(arg); break;
                    case "inventory": work = Readers.Inventory; break;
                    case "stash": work = Readers.Stash; break;
                    case "journal":
                        var state = ctx.Request.QueryString["state"];
                        var brief = ctx.Request.QueryString["brief"] == "1";
                        work = () => Readers.Journal(arg, state, brief); break;
                    case "crusade": work = Crusade.Read; break;
                    case "decisions": work = Readers.Decisions; break;
                    case "puzzle":
                        var withSolution = ctx.Request.QueryString["with_solution"] == "1";
                        work = () => Readers.Puzzle(withSolution); break;
                    case "spells":
                        var compact = ctx.Request.QueryString["compact"] == "1";
                        work = () => Readers.Spells(arg, arg2, compact); break;
                    case "item": work = () => Readers.ItemByName(arg); break;
                    case "vendor": work = Readers.Vendor; break;
                    case "quests": work = Readers.Quests; break;
                    case "dialog": work = Dialog.Read; break;
                    case "dialoghistory":
                        var limit = int.TryParse(ctx.Request.QueryString["limit"], out var n) ? n : 50;
                        work = () => Dialog.History(limit); break;
                    case "levelup":
                        var search = ctx.Request.QueryString["suche"];
                        work = () => LevelUp.Read(search); break;
                    case "state": work = Readers.State; break;
                    default: throw new ApiError(404, "Unbekannter Endpunkt");
                }
                body = MainThread.Run(work, 10000);
            }
            catch (ApiError e)
            {
                status = e.Status;
                body = new Dictionary<string, object> { { "error", e.Message }, { "available", e.Extra } };
            }
            catch (Exception e)
            {
                status = 500;
                body = new Dictionary<string, object> { { "error", e.GetType().Name + ": " + e.Message } };
                Main.Mod.Logger.Error(e.ToString());
            }

            Send(ctx, status, body);
        }

        // Webseiten im Browser dürfen nichts auslösen: kein Origin-Header, nur JSON (erzwingt sonst eine Vorabfrage).
        private static object Write(HttpListenerRequest request, string action)
        {
            if (request.Headers["Origin"] != null) throw new ApiError(403, "Anfragen aus dem Browser sind nicht erlaubt");
            if (!(request.ContentType ?? "").StartsWith("application/json")) throw new ApiError(415, "Content-Type muss application/json sein");
            if (request.ContentLength64 < 0 || request.ContentLength64 > 4096) throw new ApiError(413, "Anfrage zu groß oder ohne Länge");
            JObject parameters;
            using (var reader = new StreamReader(request.InputStream, Encoding.UTF8))
            {
                try { parameters = JObject.Parse(reader.ReadToEnd()); }
                catch (JsonException) { throw new ApiError(400, "Ungültiges JSON"); }
            }
            Func<JObject, Obj> work;
            Action check = Readers.CheckWritesAllowed;
            switch (action)
            {
                case "equip": work = Readers.Equip; break;
                case "unequip": work = Readers.Unequip; break;
                case "auto": work = Readers.SetAutoAbility; break;
                case "toggle": work = Readers.SetToggle; break;
                case "levelup_select": work = LevelUp.Select; check = LevelUp.CheckAllowed; break;
                case "levelup_confirm": work = LevelUp.Confirm; check = LevelUp.CheckAllowed; break;
                case "prepare_spell": work = Readers.PrepareSpell; break;
                case "unprepare_spell": work = Readers.UnprepareSpell; break;
                case "place_slab": work = Readers.PlaceSlab; break;
                case "remove_slab": work = Readers.RemoveSlab; break;
                case "select_answer": work = Dialog.SelectAnswer; check = Dialog.CheckSaveAllowed; break;
                case "create_save": work = Dialog.CreateSave; check = Dialog.CheckSaveAllowed; break;
                default: throw new ApiError(404, "Unbekannte Aktion");
            }
            var done = MainThread.Run(() =>
            {
                try
                {
                    check();
                    var result = work(parameters);
                    Readers.Log(action, parameters, result);
                    return result;
                }
                catch (Exception e)
                {
                    Readers.Log(action, parameters, "abgelehnt: " + e.Message);
                    throw;
                }
            }, 10000);
            Func<object> reread = action == "levelup_select" ? () => LevelUp.Read(null)
                : action == "select_answer" ? (Func<object>)Dialog.Read : null;
            if (reread == null) return done;
            // Fenster und Dialog übernehmen eine Auswahl erst in den folgenden Bildern.
            Thread.Sleep(700);
            try
            {
                var now = MainThread.Run(reread, 10000);
                ((Obj)done)["now"] = now;
                if (action == "select_answer" && now is Obj dialog && dialog.TryGetValue("cue", out var cue)
                    && (string)cue == (string)parameters["expected_cue"])
                    ((Obj)done)["note"] = "Dialog steht an derselben Stelle: Auswahl nicht bestätigt, bitte im Spiel prüfen.";
            }
            catch (ApiError e) { ((Obj)done)["now"] = e.Message; }
            return done;
        }

        private static void Send(HttpListenerContext ctx, int status, object body)
        {
            try
            {
                var json = JsonConvert.SerializeObject(body, Formatting.None, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
                var bytes = Encoding.UTF8.GetBytes(json);
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                ctx.Response.Close();
            }
            catch (Exception e) { Main.Mod.Logger.Log("Antwort nicht gesendet: " + e.Message); }
        }
    }
}
