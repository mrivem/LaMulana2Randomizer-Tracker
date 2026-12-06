using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LaMulana2RandomizerShared;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace LM2Tracker.Server
{
    /// <summary>
    /// HTTP en localhost: UI (web/), datos estaticos (data/, maps/) y WebSocket /ws.
    ///   servidor -> cliente: {"t":"state",...} completo, {"t":"pos",...} liviano
    ///   cliente -> servidor: {"t":"toggle","id":"ShellHornChest"} | {"t":"reset"}
    /// </summary>
    public static class WebHost
    {
        public const int Port = 5690;

        public static async Task<int> Run(string repoDir, string randomizerDir, bool openBrowser = false, int exitWithPid = 0)
        {
            var session = new Session(randomizerDir, Path.Combine(repoDir, "data"), Path.Combine(repoDir, "data", "cache"));
            var link = new GameLink();
            link.Message += session.OnGameMessage;
            link.ConnectionChanged += session.OnConnection;

            var clients = new ConcurrentDictionary<Guid, Client>();
            session.Changed += kind =>
            {
                string payload = kind == "pos" ? session.PosJson() : session.StateJson();
                foreach (var c in clients.Values) c.Post(payload);
            };

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = repoDir, WebRootPath = Path.Combine(repoDir, "web") });
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.WebHost.UseUrls($"http://127.0.0.1:{Port}");
            var app = builder.Build();
            app.UseWebSockets();
            app.UseDefaultFiles();
            var noCache = new StaticFileOptions { OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache" };
            app.UseStaticFiles(noCache);
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(Path.Combine(repoDir, "data")), RequestPath = "/data",
                OnPrepareResponse = noCache.OnPrepareResponse,
            });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(Path.Combine(repoDir, "maps")), RequestPath = "/maps" });

            app.MapGet("/api/state", () => Results.Text(session.StateJson(), "application/json"));
            app.MapGet("/api/why/{id}", (string id) =>
                Enum.TryParse(id, out LocationID loc) && session.WhyJson(loc) is string json
                    ? Results.Text(json, "application/json") : Results.NotFound());
            app.Map("/ws", async (HttpContext ctx) =>
            {
                if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
                using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
                var client = new Client(ws);
                var id = Guid.NewGuid();
                clients[id] = client;
                client.Post(session.StateJson());
                try
                {
                    await foreach (string text in client.Receive(ctx.RequestAborted))
                    {
                        JObject msg;
                        try { msg = JObject.Parse(text); } catch (Exception) { continue; }
                        switch ((string)msg["t"])
                        {
                            case "toggle" when Enum.TryParse((string)msg["id"], out LocationID loc):
                                session.Toggle(loc);
                                break;
                            case "reset":
                                session.ResetProgress();
                                break;
                            case "retake":
                                // borra la captura cruda de esa celda: tools/maps/capture.py la vuelve a
                                // tomar la proxima vez que el jugador este ahi (el mapa armado la conserva hasta entonces)
                                int field = (int?)msg["field"] ?? -1, k = (int?)msg["k"] ?? -1, j = (int?)msg["j"] ?? -1;
                                if (field is >= 0 and < 100 && k is >= 0 and < 64 && j is >= 0 and < 64)
                                {
                                    string raw = Path.Combine(repoDir, "maps", "captures", $"field{field:00}", $"{k}_{j}.jpg");
                                    bool existed = File.Exists(raw);
                                    if (existed) File.Delete(raw);
                                    client.Post(new JObject { ["t"] = "retake", ["field"] = field, ["k"] = k, ["j"] = j, ["existed"] = existed }.ToString(Newtonsoft.Json.Formatting.None));
                                }
                                break;
                        }
                    }
                }
                finally
                {
                    clients.TryRemove(id, out _);
                    client.Dispose();
                }
            });

            var cts = new CancellationTokenSource();
            _ = link.Run(cts.Token);
            _ = session.WatchSeed(cts.Token);
            await app.StartAsync();
            Console.WriteLine($"LM2 Tracker running at http://localhost:{Port}  (game bridge: 127.0.0.1:{GameLink.Port}). Close this window to stop it.");
            if (openBrowser)
                OpenBrowser();
            if (exitWithPid > 0)
            {
                // lanzado por el boton "Open Tracker" del juego: se cierra solo cuando el juego se cierra
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var game = System.Diagnostics.Process.GetProcessById(exitWithPid);
                        await game.WaitForExitAsync();
                    }
                    catch (ArgumentException) { /* el proceso ya no existe */ }
                    Console.WriteLine("game closed, stopping the tracker");
                    app.Lifetime.StopApplication();
                });
            }
            await Microsoft.Extensions.Hosting.HostingAbstractionsHostExtensions.WaitForShutdownAsync(app);

            cts.Cancel();
            return 0;
        }

        public static void OpenBrowser() =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"http://localhost:{Port}/") { UseShellExecute = true });

        /// <summary>Hay algo escuchando en el puerto del tracker (otra instancia ya corriendo).</summary>
        public static bool AlreadyRunning()
        {
            try
            {
                using var c = new System.Net.Sockets.TcpClient();
                return c.ConnectAsync("127.0.0.1", Port).Wait(300) && c.Connected;
            }
            catch (Exception) { return false; }
        }

        /// <summary>WebSocket con cola de salida propia: un cliente lento no frena a los demas.</summary>
        private sealed class Client : IDisposable
        {
            private readonly WebSocket ws;
            private readonly System.Threading.Channels.Channel<string> outbox =
                System.Threading.Channels.Channel.CreateBounded<string>(new System.Threading.Channels.BoundedChannelOptions(64)
                { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest });
            private readonly Task pump;

            public Client(WebSocket ws)
            {
                this.ws = ws;
                pump = Task.Run(async () =>
                {
                    await foreach (string msg in outbox.Reader.ReadAllAsync())
                    {
                        if (ws.State != WebSocketState.Open) break;
                        try { await ws.SendAsync(Encoding.UTF8.GetBytes(msg), WebSocketMessageType.Text, true, CancellationToken.None); }
                        catch (Exception) { break; }
                    }
                });
            }

            public void Post(string msg) => outbox.Writer.TryWrite(msg);

            public async System.Collections.Generic.IAsyncEnumerable<string> Receive([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
            {
                var buf = new byte[8192];
                var sb = new StringBuilder();
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    WebSocketReceiveResult r;
                    try { r = await ws.ReceiveAsync(buf, ct); } catch (Exception) { yield break; }
                    if (r.MessageType == WebSocketMessageType.Close) yield break;
                    sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                    if (!r.EndOfMessage) continue;
                    yield return sb.ToString();
                    sb.Clear();
                }
            }

            public void Dispose() => outbox.Writer.TryComplete();
        }
    }
}
