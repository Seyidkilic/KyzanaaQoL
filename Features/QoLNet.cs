using System;
using System.Collections.Generic;
using HarmonyLib;
using KyzanaaQoL.Util;
using UnityEngine;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Small control channel between KyzanaaQoL peers, carried inside Muck's own chat packets so no new
    /// packet ids are needed (a vanilla peer never receives an unknown packet).
    ///  - host -> all : "[KyzanaaQoL] ... #kq1:host:&lt;choice&gt;:[seats]:&lt;seconds to choose&gt;"  (vanilla players simply see one chat line)
    ///  - client -> host: "#kq1:hello:&lt;choice&gt;" and "#kq1:pick:&lt;objectId&gt;:&lt;index&gt;"
    /// Clients only send to a host that announced itself, so these lines never reach vanilla players.
    /// Modded peers swallow every "#kq1:" line instead of showing it.
    /// </summary>
    internal class QoLNet : MonoBehaviour
    {
        public const string Tag = "#kq1:";

        public static bool HostHasMod { get; private set; }
        public static bool HostChoiceEnabled { get; private set; }
        /// <summary>How long the host waits for a pick; 0 = not known.</summary>
        public static float HostChoiceSeconds { get; internal set; }

        /// <summary>The host keeps the belongings of players who drop out (since 1.1.0, if switched on there).</summary>
        public static bool HostKeepsSeats { get; internal set; }

        private static readonly Dictionary<int, bool> ModdedClients = new Dictionary<int, bool>();

        private GameManager session;
        private float sessionStart;
        private int announcesSent;
        private int hellosPending;
        private float nextHello;

        private static readonly float[] AnnounceTimes = { 3f, 8f, 16f };

        /// <summary>Host side: client runs the mod and wants to pick from 3 chest options.</summary>
        public static bool ClientWantsChoice(int clientId) => ModdedClients.TryGetValue(clientId, out bool c) && c;

        private void Update()
        {
            if (GameManager.instance != session)
            {
                session = GameManager.instance;
                sessionStart = Time.unscaledTime;
                announcesSent = 0;
                hellosPending = 0;
                HostHasMod = false;
                HostChoiceEnabled = false;
                HostChoiceSeconds = 0f;
                HostKeepsSeats = false;
                ModdedClients.Clear();
            }
            if (!Game.InGame)
            {
                return;
            }

            float age = Time.unscaledTime - sessionStart;
            if (Game.IsHost)
            {
                if (announcesSent < AnnounceTimes.Length && age >= AnnounceTimes[announcesSent])
                {
                    announcesSent++;
                    Announce();
                }
            }
            else if (hellosPending > 0 && Time.unscaledTime >= nextHello)
            {
                hellosPending--;
                nextHello = Time.unscaledTime + 2f;
                SendToHost($"hello:{(ModConfig.ThreeChoiceChests.Value ? 1 : 0)}");
            }
        }

        private static void Announce()
        {
            try
            {
                if (GameManager.players == null || GameManager.players.Count <= 1)
                {
                    return; // single player: nobody to tell
                }
                string user = GameManager.players.TryGetValue(Game.MyId, out PlayerManager me) && me != null ? me.username : "Host";
                int choice = ModConfig.ThreeChoiceChests.Value ? 1 : 0;
                string msg = $"<color=#7FD4C1>[KyzanaaQoL] host features active</color> <size=1>{Tag}host:{choice}:{(ModConfig.Rejoin.Value ? "seats" : "")}:{(int)ChestChoiceHost.Seconds}</size>";
                ServerSend.SendChatMessage(Game.MyId, user, msg);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"QoLNet announce: {e.Message}");
            }
        }

        public static void SendToHost(string body)
        {
            if (!HostHasMod || Game.IsHost)
            {
                return;
            }
            try
            {
                ClientSend.SendChatMessage(Tag + body);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"QoLNet send: {e.Message}");
            }
        }

        /// <summary>Client side: a host announcement arrived.</summary>
        internal void OnHostAnnounce(bool choiceEnabled)
        {
            bool first = !HostHasMod;
            HostHasMod = true;
            HostChoiceEnabled = choiceEnabled;
            // Every announcement is answered (chat is UDP), the first one twice.
            hellosPending = Mathf.Max(hellosPending, first ? 2 : 1);
            if (first)
            {
                nextHello = Time.unscaledTime;
            }
        }

        // Set here and not searched for: Unity's object search skips hidden objects such as the one this runs on.
        internal static QoLNet Instance { get; private set; }

        private void Awake() => Instance = this;

        /// <summary>Host side: handle a control line from a client.</summary>
        internal static void HandleFromClient(int fromClient, string body)
        {
            string[] parts = body.Split(':');
            if (parts.Length >= 2 && parts[0] == "hello")
            {
                ModdedClients[fromClient] = parts[1] == "1";
                Plugin.Log.LogInfo($"Client {fromClient} runs KyzanaaQoL (chest choices: {parts[1] == "1"}).");
            }
            else if (parts.Length >= 3 && parts[0] == "pick"
                && int.TryParse(parts[1], out int objectId) && int.TryParse(parts[2], out int index))
            {
                ModdedClients[fromClient] = true;
                ChestChoiceHost.Resolve(objectId, fromClient, index);
            }
        }

        /// <summary>Extracts the control body if the text carries our tag.</summary>
        internal static bool TryGetBody(string text, out string body)
        {
            body = null;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            int i = text.IndexOf(Tag, StringComparison.Ordinal);
            if (i < 0)
            {
                return false;
            }
            body = text.Substring(i + Tag.Length);
            int end = body.IndexOf('<');
            if (end >= 0)
            {
                body = body.Substring(0, end);
            }
            return true;
        }
    }

    /// <summary>Host: swallow control lines instead of relaying them as chat.</summary>
    [HarmonyPatch(typeof(ServerHandle), nameof(ServerHandle.ReceiveChatMessage))]
    internal static class QoLNetServerChatPatch
    {
        private static bool Prefix(int fromClient, Packet packet)
        {
            if (packet == null)
            {
                return true;
            }
            int start = PacketPeek.Save(packet);
            try
            {
                string msg = packet.ReadString();
                if (!QoLNet.TryGetBody(msg, out string body))
                {
                    return true;
                }
                if (Game.IsHost)
                {
                    QoLNet.HandleFromClient(fromClient, body);
                }
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"QoLNet server chat: {e.Message}");
                return true;
            }
            finally
            {
                PacketPeek.Restore(packet, start);
            }
        }
    }

    /// <summary>Client: read the host announcement and hide control lines.</summary>
    [HarmonyPatch(typeof(ClientHandle), nameof(ClientHandle.ReceiveChatMessage))]
    internal static class QoLNetClientChatPatch
    {
        private static bool Prefix(Packet packet)
        {
            if (packet == null)
            {
                return true;
            }
            int start = PacketPeek.Save(packet);
            try
            {
                packet.ReadInt();
                packet.ReadString();
                string msg = packet.ReadString();
                if (!QoLNet.TryGetBody(msg, out string body))
                {
                    return true;
                }
                string[] parts = body.Split(':');
                if (!Game.IsHost && parts.Length >= 2 && parts[0] == "host" && QoLNet.Instance != null)
                {
                    QoLNet.Instance.OnHostAnnounce(parts[1] == "1");
                    if (parts.Length >= 3 && parts[2] == "seats")
                    {
                        QoLNet.HostKeepsSeats = true;
                    }
                    if (parts.Length >= 4 && int.TryParse(parts[3], out int seconds))
                    {
                        QoLNet.HostChoiceSeconds = seconds;
                    }
                }
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"QoLNet client chat: {e.Message}");
                return true;
            }
            finally
            {
                PacketPeek.Restore(packet, start);
            }
        }
    }
}
