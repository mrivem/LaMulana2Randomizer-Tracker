using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using L2Base;
using LaMulana2RandomizerShared;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LM2RandomiserMod
{
    /// <summary>
    /// Canal extendido para lm2-tracker (127.0.0.1:56790). No reemplaza al ItemTracker original
    /// (56789): conviven, asi el LM2ItemTracker de upstream sigue funcionando.
    ///
    /// Protocolo: una linea JSON por mensaje, solo servidor -> cliente.
    ///   {"t":"hello","v":1,"mod":"2.2.4"}
    ///   {"t":"menu"}                                   fuera de partida (titulo, carga)
    ///   {"t":"pos","scene":3,"field":3,"vx":2,"vy":4,"fx":0.41,"fy":0.77}
    ///   {"t":"items","ids":[1,17,61,...]}              snapshot COMPLETO de ItemIDs del rando obtenidos
    ///   {"t":"shop","scene":1,"field":1,"vx":2,"vy":3} se abrio una tienda en esa celda
    ///
    /// Items: un ItemID cuenta como obtenido si su flag (ItemDB.ItemSheet, ItemFlag) es > 0, que es
    /// exactamente lo que setea L2Rando.CreateGetFlags al darlo. El relleno de tienda (pesas,
    /// municion) no tiene flag y nunca aparece: los slots de tienda se marcan con el aviso "shop".
    /// </summary>
    public class TrackerBridge : MonoBehaviour
    {
        public const int Port = 56790;
        private const float PosInterval = 0.25f;
        private const float ItemsInterval = 1.0f;

        public static TrackerBridge instance;

        private L2System sys;
        private TcpListener listener;
        private readonly List<TcpClient> clients = new List<TcpClient>();
        private readonly Queue<TcpClient> pendingHello = new Queue<TcpClient>();
        private readonly List<KeyValuePair<ItemID, ItemInfo>> watched = new List<KeyValuePair<ItemID, ItemInfo>>();

        // "Open Tracker": boton en la pantalla de titulo + F6 en cualquier momento
        public const int TrackerWebPort = 5690;
        private const KeyCode OpenKey = KeyCode.F6; // F7/F9/F10 DevUI, F8 vasijas, F11 overlay del rando
        private string trackerStatus;
        private float trackerStatusUntil, launchedAt = -100f;
        private GUIStyle statusStyle;

        private float nextPos, nextItems;
        private string lastPos, lastItems;
        private bool inMenu = true;

        public void Initialise(L2System system)
        {
            sys = system;
            instance = this;
            foreach (ItemID id in Enum.GetValues(typeof(ItemID)))
            {
                ItemInfo info = ItemDB.GetItemInfo(id);
                if (info != null && info.ItemSheet >= 0 && info.ItemFlag >= 0)
                    watched.Add(new KeyValuePair<ItemID, ItemInfo>(id, info));
            }
            try
            {
                listener = new TcpListener(IPAddress.Loopback, Port);
                listener.Start();
                listener.BeginAcceptTcpClient(OnAccept, null);
            }
            catch (Exception)
            {
                listener = null; // puerto ocupado: el juego sigue, solo no hay tracker extendido
            }
        }

        private void OnAccept(IAsyncResult ar)
        {
            try
            {
                TcpClient c = listener.EndAcceptTcpClient(ar);
                c.NoDelay = true;
                lock (pendingHello) pendingHello.Enqueue(c);
                listener.BeginAcceptTcpClient(OnAccept, null);
            }
            catch (Exception) { }
        }

        public void Update()
        {
            if (Input.GetKeyDown(OpenKey))
                OpenTracker();

            // clientes nuevos: se integran en el hilo principal y reciben el estado completo
            lock (pendingHello)
            {
                while (pendingHello.Count > 0)
                {
                    TcpClient c = pendingHello.Dequeue();
                    clients.Add(c);
                    SendTo(c, "{\"t\":\"hello\",\"v\":1,\"mod\":\"" + LaMulana2RandomizerShared.Version.version + "\"}");
                    lastPos = null;
                    lastItems = null;
                }
            }
            if (clients.Count == 0)
                return;

            float now = Time.unscaledTime;
            if (now >= nextPos)
            {
                nextPos = now + PosInterval;
                string pos = BuildPos("pos");
                if (pos == null)
                {
                    if (!inMenu) { inMenu = true; Broadcast("{\"t\":\"menu\"}"); }
                }
                else
                {
                    inMenu = false;
                    if (pos != lastPos) { lastPos = pos; Broadcast(pos); }
                }
            }
            if (now >= nextItems && !inMenu)
            {
                nextItems = now + ItemsInterval;
                string items = BuildItems();
                if (items != lastItems) { lastItems = items; Broadcast(items); }
            }
        }

        /// <summary>Lo llama patched_ShopScript.itemCallBack al armar la lista de una tienda.</summary>
        public void OnGUI()
        {
            bool onTitle = SceneManager.GetActiveScene().name == "title";
            if (onTitle && GUI.Button(new Rect(8, 72, 190, 26), "Open Tracker  [F6]"))
                OpenTracker();
            if (trackerStatus != null && Time.unscaledTime < trackerStatusUntil)
            {
                if (statusStyle == null)
                {
                    statusStyle = new GUIStyle(GUI.skin.label);
                    statusStyle.normal.textColor = Color.white;
                    statusStyle.fontStyle = FontStyle.Bold;
                }
                GUI.Label(new Rect(8, onTitle ? 100 : 8, 900, 24), trackerStatus, statusStyle);
            }
        }

        private void ShowStatus(string text)
        {
            trackerStatus = text;
            trackerStatusUntil = Time.unscaledTime + 6f;
        }

        /// <summary>
        /// Si el tracker ya corre, abre el navegador; si no, lo lanza oculto (se cierra solo al cerrar el
        /// juego, por --exit-with) y el propio tracker abre el navegador cuando esta listo.
        /// </summary>
        private void OpenTracker()
        {
            try
            {
                if (TrackerRunning())
                {
                    Application.OpenURL("http://localhost:" + TrackerWebPort + "/");
                    ShowStatus("Tracker opened in your browser.");
                    return;
                }
                if (Time.unscaledTime - launchedAt < 20f)
                {
                    ShowStatus("The tracker is starting, your browser will open in a moment...");
                    return;
                }
                string game = Path.GetDirectoryName(Application.dataPath);
                string exe = Path.Combine(Path.Combine(Path.Combine(game, "LaMulana2Randomizer"), "Tracker"), "LM2Tracker.exe");
                if (!File.Exists(exe))
                {
                    ShowStatus("Tracker not found: " + exe);
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo(exe, "serve --open --exit-with " + Process.GetCurrentProcess().Id);
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
                launchedAt = Time.unscaledTime;
                ShowStatus("Starting the tracker, your browser will open in a moment...");
            }
            catch (Exception e)
            {
                ShowStatus("Could not open the tracker: " + e.Message);
            }
        }

        private static bool TrackerRunning()
        {
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(IPAddress.Loopback, TrackerWebPort, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(300) && c.Connected;
                    if (ok) c.EndConnect(ar);
                    return ok;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void NotifyShopOpened()
        {
            if (instance == null || instance.clients.Count == 0)
                return;
            string msg = instance.BuildPos("shop");
            if (msg != null)
                instance.Broadcast(msg);
        }

        private string BuildPos(string type)
        {
            try
            {
                if (sys == null || sys.getPlayer() == null)
                    return null;
                L2SystemCore core = sys.getL2SystemCore();
                if (core == null || core.ScrollSystem == null || core.ScrollSystem.roomSetter == null)
                    return null;
                BGScrollSystem bg = core.ScrollSystem;
                Vector3 p = sys.getPlayer().gameObject.transform.position;
                ViewProperty view = bg.roomSetter.getCurrentView(p.x, p.y);
                if (view == null)
                    return null;
                float w = bg.HorizontalPx / (float)Math.Max(1, bg.UnitPx);
                float h = bg.VirticalPx / (float)Math.Max(1, bg.UnitPx);
                float fx = Mathf.Clamp01((p.x - view.ViewLeft) / w);
                float fy = Mathf.Clamp01(1f - (p.y - view.ViewBottom) / h);
                StringBuilder sb = new StringBuilder(96);
                sb.Append("{\"t\":\"").Append(type).Append("\",\"scene\":").Append(core.SceaneNo)
                  .Append(",\"field\":").Append(bg.roomSetter.fieldId)
                  .Append(",\"vx\":").Append(view.ViewX).Append(",\"vy\":").Append(view.ViewY);
                if (type == "pos")
                    sb.Append(",\"fx\":").Append(Round2(fx)).Append(",\"fy\":").Append(Round2(fy));
                sb.Append('}');
                return sb.ToString();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string Round2(float v)
        {
            return (Mathf.Round(v * 100f) / 100f).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private string BuildItems()
        {
            StringBuilder sb = new StringBuilder(1024);
            sb.Append("{\"t\":\"items\",\"ids\":[");
            bool first = true;
            for (int i = 0; i < watched.Count; i++)
            {
                short data = 0;
                ItemInfo info = watched[i].Value;
                if (sys.getFlag(info.ItemSheet, info.ItemFlag, ref data) && data > 0)
                {
                    if (!first) sb.Append(',');
                    sb.Append((int)watched[i].Key);
                    first = false;
                }
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private void Broadcast(string line)
        {
            for (int i = clients.Count - 1; i >= 0; i--)
            {
                if (!SendTo(clients[i], line))
                {
                    try { clients[i].Close(); } catch (Exception) { }
                    clients.RemoveAt(i);
                }
            }
        }

        private static bool SendTo(TcpClient c, string line)
        {
            try
            {
                if (!c.Connected)
                    return false;
                byte[] data = Encoding.UTF8.GetBytes(line + "\n");
                c.GetStream().Write(data, 0, data.Length);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public void OnDestroy()
        {
            try { if (listener != null) listener.Stop(); } catch (Exception) { }
            foreach (TcpClient c in clients)
                try { c.Close(); } catch (Exception) { }
        }
    }
}
