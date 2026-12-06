using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace LM2Tracker.Server
{
    /// <summary>
    /// Cliente del TrackerBridge del mod (127.0.0.1:56790). Reconecta solo: el tracker puede
    /// abrirse antes o despues del juego, y el juego puede cerrarse en cualquier momento.
    /// </summary>
    public sealed class GameLink
    {
        public const int Port = 56790;
        public event Action<JObject> Message;
        public event Action<bool> ConnectionChanged;
        public bool Connected { get; private set; }

        public Task Run(CancellationToken ct) => Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var client = new TcpClient();
                    await client.ConnectAsync("127.0.0.1", Port, ct);
                    SetConnected(true);
                    using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
                    string line;
                    while ((line = await reader.ReadLineAsync(ct)) != null)
                    {
                        if (line.Length == 0) continue;
                        JObject msg;
                        try { msg = JObject.Parse(line); }
                        catch (Exception) { continue; }
                        Message?.Invoke(msg);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception) { /* juego cerrado o sin el mod: reintentar */ }
                SetConnected(false);
                try { await Task.Delay(2000, ct); } catch (OperationCanceledException) { break; }
            }
        }, ct);

        private void SetConnected(bool value)
        {
            if (Connected == value) return;
            Connected = value;
            ConnectionChanged?.Invoke(value);
        }
    }
}
