using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using BepInEx;
using HarmonyLib;
using KyzanaaQoL.Util;
using Steamworks;
using Steamworks.Data;
using UnityEngine;
using Color = UnityEngine.Color;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Feature 9 - Rejoin. Muck closes the lobby when a game starts, so whoever loses the connection is out and all their
    /// items are gone. With the mod on both sides the player's machine tells the host once a second what the player owns.
    /// If the player drops out, the host keeps their seat, opens the lobby again, and on their return sends them the island
    /// as it is now and everything they had. Only players who were in this game are let in.
    /// </summary>
    internal class Rejoin : MonoBehaviour
    {
        private const byte State = 1;                       // player -> host: my belongings
        private const byte World = 1, Return = 2, Bye = 3;  // host -> player: the island, my belongings, the game is over
        private const int StartGamePacket = 13, KickPacket = 6;
        private const int MaxStateSize = 256 * 1024;
        private const float LoadLimit = 180f, SearchSeconds = 90f, LastGameHours = 6f;

        private sealed class Seat
        {
            public ulong Steam;
            public int Id;
            public byte[] Owned;        // as sent by the player, packed again
            public Player Player;       // the host's record: statistics, powerup counts, color
            public Vector3 Place;
            public bool Missing, Kicked;
        }

        private sealed class Joining
        {
            public Seat Seat;
            public float Since, NextStart;
        }

        public static Rejoin Instance { get; private set; }

        // host
        private static readonly Dictionary<ulong, Seat> seats = new Dictionary<ulong, Seat>();
        private static readonly Dictionary<ulong, Joining> joining = new Dictionary<ulong, Joining>();

        // player
        private static bool returning;          // my belongings are on the way: nothing is reported to the host until they are back
        private static byte[] reported;
        private static float nextReport;
        private static bool remembered;
        private static float keepUntil;         // see BeforeAscendant

        private static GameManager session;

        private void Awake()
        {
            Instance = this;
            Link.OnHost[State] = ReceiveState;
            Link.OnClient[World] = ReceiveWorld;
            Link.OnClient[Return] = ReceiveReturn;
            Link.OnClient[Bye] = reader => Forget();
            LoadLastGame();
        }

        private void Update()
        {
            if (GameManager.instance != session)
            {
                session = GameManager.instance;
                seats.Clear();
                joining.Clear();
                Link.Reset();
                returning = remembered = false;
                reported = null;
                nextReport = keepUntil = 0f;
            }
            if (!Game.InGame || !ModConfig.Rejoin.Value) return;
            if (Game.IsHost) WatchJoining();
            else if (QoLNet.HostKeepsSeats)
            {
                if (!remembered) Remember();
                if (Time.unscaledTime >= nextReport)
                {
                    nextReport = Time.unscaledTime + 1f;
                    Report();
                }
            }
        }

        // ---------------------------------------------------------------- player: reporting

        private static void Report()
        {
            if (returning || Game.IsHost || !QoLNet.HostKeepsSeats || !ModConfig.Rejoin.Value || !Belongings.Ready) return;
            try
            {
                byte[] now = Link.Pack(Belongings.Write);
                if (reported != null && Same(now, reported)) return;
                Link.SendToHost(State, now);
                reported = now;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Rejoin, report: " + e.Message); }
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // Leaving through the menu or closing the game: the last report is exact.
        [HarmonyPatch(typeof(ClientSend), "PlayerDisconnect")]
        internal static class RejoinLeavePatch
        {
            private static void Prefix() { if (Game.InGame) Report(); }
        }

        // ---------------------------------------------------------------- host: seats

        private static Player PlayerAt(int id)
        {
            Client client;
            return Server.clients != null && Server.clients.TryGetValue(id, out client) && client != null ? client.player : null;
        }

        private static void ReceiveState(int from, BinaryReader reader)
        {
            Player player = PlayerAt(from);
            if (player == null || joining.ContainsKey(player.steamId.Value) || reader.BaseStream.Length > MaxStateSize) return;
            byte[] raw = reader.ReadBytes((int)reader.BaseStream.Length);
            Seat seat;
            if (!seats.TryGetValue(player.steamId.Value, out seat)) seats[player.steamId.Value] = seat = new Seat { Steam = player.steamId.Value };
            seat.Id = from;
            seat.Player = player;
            seat.Owned = Link.Pack(w => w.Write(raw));
        }

        private static void Left(int id, bool kicked)
        {
            Player player = PlayerAt(id);
            if (!Game.IsHost || player == null || id == Game.MyId) return;
            joining.Remove(player.steamId.Value);
            Seat seat;
            if (!seats.TryGetValue(player.steamId.Value, out seat)) return;
            PlayerManager body;
            if (GameManager.players.TryGetValue(id, out body) && body != null) seat.Place = body.transform.position;
            seat.Missing = true;
            seat.Kicked = kicked;
            SetLobbyOpen();
            if (ModConfig.Rejoin.Value && MayReturn(seat) && GameManager.state == GameManager.GameState.Playing) Tell(player.username + " can come back to this game. Their items are kept.");
        }

        private static bool MayReturn(Seat seat) { return seat != null && seat.Owned != null && (!seat.Kicked || ModConfig.LetKickedPlayersReturn.Value); }

        private static void Tell(string message)
        {
            try { ServerSend.SendChatMessage(-1, "", "<color=#7FD4C1>" + message + "</color>"); }
            catch (Exception e) { Plugin.Log.LogWarning("Rejoin, chat: " + e.Message); }
        }

        [HarmonyPatch(typeof(ServerHandle), nameof(ServerHandle.DisconnectPlayer))]
        internal static class RejoinDisconnectPatch
        {
            private static void Prefix(int fromClient)
            {
                try { Left(fromClient, false); }
                catch (Exception e) { Plugin.Log.LogWarning("Rejoin, disconnect: " + e); }
            }
        }

        [HarmonyPatch(typeof(ServerHandle), nameof(ServerHandle.KickPlayer))]
        internal static class RejoinKickPatch
        {
            private static void Prefix(int client)
            {
                try { Left(client, true); }
                catch (Exception e) { Plugin.Log.LogWarning("Rejoin, kick: " + e); }
            }
        }

        /// <summary>The lobby is open only while a player of this game is missing.</summary>
        private static void SetLobbyOpen()
        {
            bool open = false;
            if (ModConfig.Rejoin.Value) foreach (Seat seat in seats.Values) if (seat.Missing && MayReturn(seat)) open = true;
            try { if (SteamClient.IsValid) SteamManager.Instance.currentLobby.SetJoinable(open); }
            catch (Exception e) { Plugin.Log.LogWarning("Rejoin, lobby: " + e.Message); }
        }

        /// <summary>
        /// Host: a member of the Steam lobby is gone. The game's own handler touches the lobby screen first, which does not
        /// exist during a game, so a player whose game crashed was never removed and stood around for the rest of the match.
        /// </summary>
        internal static void HostLeft(ulong steam)
        {
            try { SteamNetworking.CloseP2PSessionWithUser(steam); }
            catch (Exception e) { Plugin.Log.LogDebug("Rejoin, close: " + e.Message); }
            int id;
            if (!SteamLobby.steamIdToClientId.TryGetValue(steam, out id)) return;
            Player player = PlayerAt(id);
            gone = steam;
            try
            {
                if (player != null && player.steamId.Value == steam) ServerHandle.DisconnectPlayer(id);
            }
            finally
            {
                gone = 0;
                SteamLobby.steamIdToClientId.Remove(steam);
            }
        }

        // Steam keeps a message for somebody who is not there and delivers it once they are back. "You were disconnected"
        // then threw a player out again who had just returned, so nothing is sent to a player who is known to be gone.
        private static ulong gone;

        // The body of a player who left while still loading does not exist yet.
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.DisconnectPlayer))]
        internal static class RejoinNoBodyPatch
        {
            private static bool Prefix(int id) { return GameManager.players != null && GameManager.players.ContainsKey(id); }
        }

        // The same late message on the side of the player who comes back: it is about the time before.
        [HarmonyPatch(typeof(ClientHandle), nameof(ClientHandle.DisconnectPlayer))]
        internal static class RejoinLateMessagePatch
        {
            private static bool Prefix() { return !searching || GameManager.instance != null; }
        }

        /// <summary>Host: somebody entered the lobby while the game is running.</summary>
        internal static void HostJoined(ulong steam, string name)
        {
            Seat seat;
            seats.TryGetValue(steam, out seat);
            if (!ModConfig.Rejoin.Value || !MayReturn(seat) || GameManager.state != GameManager.GameState.Playing)
            {
                Plugin.Log.LogInfo(name + " is not a player of this game and was sent back.");
                Instance.StartCoroutine(SendBack(steam));
                return;
            }
            // Back before the host noticed that they were gone.
            Player old = PlayerAt(seat.Id);
            if (old != null && old.steamId.Value == steam) HostLeft(steam);

            int id = seat.Id;
            for (int i = 0; PlayerAt(id) != null; i++)
            {
                if (i >= SteamLobby.lobbySize) return;
                id = i;
            }
            var player = new Player(id, name, seat.Player.color, steam)
            {
                stats = seat.Player.stats,
                powerups = seat.Player.powerups,
                joined = true
            };
            player.PingPlayer();
            Server.clients[id] = new Client(id) { inLobby = true, player = player };
            SteamLobby.steamIdToClientId[steam] = id;
            seat.Id = id;
            seat.Player = player;
            seat.Missing = false;
            // The player's game needs a moment to finish entering the lobby before it accepts messages from this host.
            joining[steam] = new Joining { Seat = seat, Since = Time.unscaledTime, NextStart = Time.unscaledTime + 2f };
            SetLobbyOpen();
            Tell(name + " is coming back...");
        }

        // Their game listens to this host only once it has finished entering the lobby, so the message is repeated.
        private static IEnumerator SendBack(ulong steam)
        {
            GameManager match = GameManager.instance;
            for (int i = 0; i < 4; i++)
            {
                yield return new WaitForSecondsRealtime(1.5f);
                if (match == null || GameManager.instance != match || SteamLobby.steamIdToClientId.ContainsKey(steam)) yield break;
                using (var packet = new Packet(KickPacket)) ServerSend.SendTCPDataToSteamId(steam, packet);
            }
        }

        private static void WatchJoining()
        {
            if (joining.Count == 0) return;
            foreach (Joining entry in new List<Joining>(joining.Values))
            {
                float now = Time.unscaledTime;
                Player player = entry.Seat.Player;
                if (now - entry.Since > LoadLimit)
                {
                    ServerHandle.DisconnectPlayer(player.id);
                    continue;
                }
                player.PingPlayer();    // a loading game does not answer; the limit above counts instead
                if (player.loading || now < entry.NextStart) continue;
                entry.NextStart = now + 5f;
                ServerSend.StartGame(player.id, GameManager.gameSettings);
            }
        }

        // Until the returning player has the island, news about it would only cause errors on their side; the island they
        // get contains it all.
        [HarmonyPatch(typeof(SteamPacketManager), nameof(SteamPacketManager.SendPacket))]
        internal static class RejoinGatePatch
        {
            [HarmonyPriority(Priority.First)]
            private static bool Prefix(SteamId steamId, Packet p, SteamPacketManager.NetworkChannel channel)
            {
                if (gone != 0 && steamId.Value == gone) return false;
                if (joining.Count == 0 || channel != SteamPacketManager.NetworkChannel.ToClient || !joining.ContainsKey(steamId.Value)) return true;
                byte[] data = p.ToArray();
                return data.Length >= 8 && BitConverter.ToInt32(data, 4) == StartGamePacket;
            }
        }

        [HarmonyPatch(typeof(ServerHandle), nameof(ServerHandle.PlayerFinishedLoading))]
        internal static class RejoinLoadedPatch
        {
            private static bool Prefix(int fromClient)
            {
                Player player = PlayerAt(fromClient);
                Joining entry;
                if (player == null || !joining.TryGetValue(player.steamId.Value, out entry)) return true;
                joining.Remove(player.steamId.Value);
                try { Enter(entry.Seat); }
                catch (Exception e) { Plugin.Log.LogError("Rejoin failed: " + e); }
                return false;       // the game would send everybody back to the start
            }
        }

        private static void Enter(Seat seat)
        {
            Player player = seat.Player;
            player.ready = player.loading = true;
            Vector3 place = seat.Place != Vector3.zero ? seat.Place : PlayerMovement.Instance.transform.position;
            place += Vector3.up * 0.5f;

            foreach (Client client in Server.clients.Values)
            {
                if (client == null || client.player == null) continue;
                PlayerManager body;
                bool known = GameManager.players.TryGetValue(client.id, out body) && body != null;
                if (client.id == player.id) ServerSend.SpawnPlayer(player.id, player, place);
                else if (known) ServerSend.SpawnPlayer(player.id, client.player, body.transform.position);
            }
            Link.SendToClient(player.id, World, Link.Pack(w => WorldSync.Write(w, player.id)));
            byte[] owned;
            using (BinaryReader reader = Link.Unpack(seat.Owned)) owned = reader.ReadBytes((int)reader.BaseStream.Length);
            Link.SendToClient(player.id, Return, Link.Pack(w =>
            {
                w.Write(ModConfig.ThreeChoiceChests.Value);
                w.Write(owned);
            }));

            foreach (Client client in Server.clients.Values)
                if (client != null && client.player != null && client.id != player.id && client.id != Game.MyId && !joining.ContainsKey(client.player.steamId.Value))
                    ServerSend.SpawnPlayer(client.id, player, place);
            GameManager.instance.SpawnPlayer(player.id, player.username, player.color, place, 0f);

            // Whoever left while dead comes back alive, so nobody has to revive an empty grave.
            foreach (KeyValuePair<int, GraveInteract> grave in WorldSync.Graves(id => id == player.id))
            {
                ServerSend.Interact(grave.Key, Game.MyId);
                ResourceManager.Instance.RemoveInteractItem(grave.Key);
            }
            Tell(player.username + " is back.");
        }

        // The host closes the game: there is nothing to come back to.
        [HarmonyPatch(typeof(GameManager), "HostLeftGame")]
        internal static class RejoinHostLeavesPatch
        {
            private static void Prefix()
            {
                foreach (Seat seat in seats.Values)
                {
                    if (seat.Missing || PlayerAt(seat.Id) == null) continue;
                    try { Link.SendToClient(seat.Id, Bye, Link.Pack(w => w.Write(true))); }
                    catch (Exception e) { Plugin.Log.LogDebug("Rejoin, bye: " + e.Message); }
                }
            }
        }

        // ---------------------------------------------------------------- Steam lobby

        [HarmonyPatch(typeof(SteamManager), "OnLobbyMemberJoinedCallback")]
        internal static class RejoinLobbyJoinedPatch
        {
            private static bool Prefix(Friend friend)
            {
                if (GameManager.instance == null) return true;
                if (Game.IsHost && friend.Id.Value != SteamManager.Instance.PlayerSteamId.Value)
                {
                    try { HostJoined(friend.Id.Value, friend.Name); }
                    catch (Exception e) { Plugin.Log.LogError("Rejoin, joined: " + e); }
                }
                return false;   // the game's handler is made for the lobby screen, which does not exist now
            }
        }

        [HarmonyPatch(typeof(SteamManager), "OtherLobbyMemberLeft")]
        internal static class RejoinLobbyLeftPatch
        {
            private static bool Prefix(Friend friend)
            {
                if (GameManager.instance == null) return true;
                ulong steam = friend.Id.Value;
                try
                {
                    if (steam == SteamManager.Instance.PlayerSteamId.Value) return false;
                    if (Game.IsHost) HostLeft(steam);
                    else if (steam == LocalClient.instance.serverHost.Value)
                    {
                        Forget();
                        notice = "The host left the game.";
                        noticeUntil = Time.unscaledTime + 12f;
                        GameManager.instance.LeaveGame();
                    }
                }
                catch (Exception e) { Plugin.Log.LogError("Rejoin, left: " + e); }
                return false;
            }
        }

        // ---------------------------------------------------------------- player: coming back

        /// <summary>
        /// Muck Ascendant puts its own progress file back a few seconds after its player returns. After a crash that file can
        /// be half a minute old, so whatever the player holds at that moment stays; the rest of the file (what OP-Ups
        /// absorbed, ability timers) is used as it is.
        /// </summary>
        private void Start()
        {
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.seyidkilic.muckascendant")) return;
            // From the player's own file, and from the host's world save.
            foreach (string name in new[] { "ClientSaves:Restore", "PlayerState:ApplyLocal" })
            {
                try
                {
                    System.Reflection.MethodInfo restore = AccessTools.Method("MuckAscendant.Systems.Save." + name);
                    if (restore != null) Plugin.HarmonyInstance.Patch(restore, new HarmonyMethod(typeof(Rejoin), nameof(BeforeAscendant)), new HarmonyMethod(typeof(Rejoin), nameof(AfterAscendant)));
                    else Plugin.Log.LogWarning("Rejoin: " + name + " of Muck Ascendant was not found.");
                }
                catch (Exception e) { Plugin.Log.LogWarning("Rejoin, Muck Ascendant: " + e.Message); }
            }
        }

        private static void BeforeAscendant(out byte[] __state)
        {
            __state = null;
            if (Game.IsHost || Time.unscaledTime > keepUntil || !Belongings.Ready) return;
            try { __state = Link.Pack(Belongings.Write); }
            catch (Exception e) { Plugin.Log.LogWarning("Rejoin, keep: " + e.Message); }
        }

        private static void AfterAscendant(byte[] __state)
        {
            if (__state == null) return;
            try { using (BinaryReader reader = Link.Unpack(__state)) Belongings.Apply(reader); }
            catch (Exception e) { Plugin.Log.LogWarning("Rejoin, keep: " + e); }
        }

        [HarmonyPatch(typeof(ClientSend), "PlayerFinishedLoading")]
        internal static class RejoinGeneratedPatch
        {
            private static void Prefix()
            {
                try { WorldSync.NoteGeneration(); }
                catch (Exception e) { Plugin.Log.LogWarning("Rejoin, island: " + e.Message); }
            }
        }

        private static void ReceiveWorld(BinaryReader reader)
        {
            if (Game.IsHost || GameManager.instance == null) return;
            returning = true;
            Instance.StartCoroutine(WorldSync.Read(reader));
        }

        private static void ReceiveReturn(BinaryReader reader)
        {
            if (Game.IsHost || GameManager.instance == null) return;
            returning = true;
            bool choice = reader.ReadBoolean();
            byte[] owned = reader.ReadBytes((int)(reader.BaseStream.Length - reader.BaseStream.Position));
            Instance.StartCoroutine(TakeBack(owned, choice));
        }

        private static IEnumerator TakeBack(byte[] owned, bool choice)
        {
            GameManager match = GameManager.instance;
            float until = Time.unscaledTime + 15f;
            while (!(Game.InGame && Belongings.Ready) && Time.unscaledTime < until) yield return null;
            yield return null;
            if (match == null || GameManager.instance != match) yield break;
            string message;
            try
            {
                using (var reader = new BinaryReader(new MemoryStream(owned))) message = "Welcome back! You have everything you had: " + Belongings.Apply(reader) + ".";
                returning = false;
                keepUntil = Time.unscaledTime + 60f;
            }
            catch (Exception e)
            {
                // Nothing is reported from now on, so the host's copy stays as it is for another try.
                Plugin.Log.LogError("Rejoin, items: " + e);
                message = "Your items could not be restored. Leave and rejoin to try again.";
            }
            if (QoLNet.Instance != null) QoLNet.Instance.OnHostAnnounce(choice);
            QoLNet.HostKeepsSeats = true;
            if (ChatBox.Instance != null) ChatBox.Instance.AppendMessage(-1, "<color=#7FD4C1>" + message + "</color>", "");
        }

        // ---------------------------------------------------------------- player: the button in the menu

        private static ulong lastLobby;
        private static string lastHost = "";
        private static DateTime lastTime;
        private static string notice = "";
        private static float noticeUntil;
        private static bool searching;
        private static MenuUI menu;

        private static string LastGameFile { get { return Path.Combine(Paths.ConfigPath, Plugin.Guid + ".lastgame.txt"); } }

        private static void LoadLastGame()
        {
            try
            {
                if (!File.Exists(LastGameFile)) return;
                string[] lines = File.ReadAllLines(LastGameFile);
                if (lines.Length < 3 || !ulong.TryParse(lines[0], out lastLobby)) return;
                lastTime = new DateTime(long.Parse(lines[1]), DateTimeKind.Utc);
                lastHost = lines[2];
            }
            catch (Exception e)
            {
                lastLobby = 0;
                Plugin.Log.LogDebug("Rejoin, last game: " + e.Message);
            }
        }

        // Written to disk, so it is still there after a crash.
        private static void Remember()
        {
            remembered = true;
            try
            {
                lastLobby = SteamManager.Instance.currentLobby.Id.Value;
                PlayerManager host;
                lastHost = GameManager.players.TryGetValue(0, out host) && host != null ? host.username : "";
                lastTime = DateTime.UtcNow;
                if (lastLobby != 0) File.WriteAllLines(LastGameFile, new[] { lastLobby.ToString(), lastTime.Ticks.ToString(), lastHost.Replace("\n", " ") });
            }
            catch (Exception e) { Plugin.Log.LogWarning("Rejoin, remember: " + e.Message); }
        }

        private static void Forget()
        {
            lastLobby = 0;
            try { File.Delete(LastGameFile); }
            catch (Exception e) { Plugin.Log.LogDebug("Rejoin, forget: " + e.Message); }
        }

        private void OnGUI()
        {
            if (GameManager.instance != null || !ModConfig.Rejoin.Value) return;
            bool offer = lastLobby != 0 && (DateTime.UtcNow - lastTime).TotalHours < LastGameHours;
            bool note = Time.unscaledTime < noticeUntil;
            if (!offer && !searching && !note) return;
            if (menu == null) menu = FindObjectOfType<MenuUI>();
            if (menu == null || (!searching && !menu.mainUi.activeInHierarchy)) return;

            float scale = Mathf.Max(0.6f, Screen.height / 1080f);
            var button = new GUIStyle(GUI.skin.button) { fontSize = (int)(24 * scale), fontStyle = FontStyle.Bold };
            var label = new GUIStyle(GUI.skin.label) { fontSize = (int)(21 * scale), alignment = TextAnchor.MiddleCenter };
            float width = 560f * scale, x = (Screen.width - width) / 2f, y = Screen.height - 130f * scale;
            if (note || searching)
            {
                var line = new Rect(x - width / 2f, y - 48f * scale, width * 2f, 40f * scale);
                label.normal.textColor = Color.black;
                GUI.Label(new Rect(line.x + 2f, line.y + 2f, line.width, line.height), notice, label);
                label.normal.textColor = Color.white;
                GUI.Label(line, notice, label);
            }
            var place = new Rect(x, y, width, 58f * scale);
            if (searching)
            {
                if (GUI.Button(place, "Cancel", button)) searching = false;
            }
            else if (offer && GUI.Button(place, "Rejoin " + (lastHost.Length > 0 ? lastHost + "'s game" : "the last game"), button))
                StartCoroutine(Search());
        }

        private static void Say(string message)
        {
            notice = message;
            noticeUntil = Time.unscaledTime + 12f;
        }

        private static Task<RoomEnter> JoinLobby(Lobby lobby) { return lobby.Join(); }

        private static void LobbyJoined(Lobby lobby)
        {
            SteamManager steam = SteamManager.Instance;
            steam.currentLobby = lobby;
            steam.lobbyOwnerSteamId = lobby.Owner.Id;
            steam.LobbyPartnerDisconnected = false;
        }

        private static void AcceptHost()
        {
            try { SteamNetworking.AcceptP2PSessionWithUser(SteamManager.Instance.lobbyOwnerSteamId); }
            catch (Exception e) { Plugin.Log.LogDebug("Rejoin, accept: " + e.Message); }
        }

        private static bool Entering { get { return NetworkController.Instance.loading || GameManager.instance != null; } }

        // The host may need a while to notice that this player is gone, and opens the lobby only then. Until that happens
        // Steam can answer anything, even that there is no such lobby, so a single answer never ends the search.
        private IEnumerator Search()
        {
            searching = true;
            Say("Looking for the game...");
            float until = Time.unscaledTime + SearchSeconds;
            LocalClient.serverOwner = false;
            SteamManager.Instance.leaveLobby();
            bool onlyMissing = true;
            string end = null;
            while (searching && end == null && Time.unscaledTime < until)
            {
                var lobby = new Lobby(lastLobby);
                Task<RoomEnter> join;
                try { join = JoinLobby(lobby); }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("Rejoin, join: " + e.Message);
                    end = "Steam is not available.";
                    break;
                }
                float limit = Time.unscaledTime + 15f;
                while (!join.IsCompleted && Time.unscaledTime < limit) yield return null;
                RoomEnter result = !join.IsCompleted || join.IsFaulted || join.IsCanceled ? RoomEnter.Error : join.Result;
                if (result != RoomEnter.DoesntExist) onlyMissing = false;
                if (result == RoomEnter.Success)
                {
                    LobbyJoined(lobby);
                    Say("Joined. Waiting for the host...");
                    limit = Time.unscaledTime + 15f;
                    while (searching && !Entering && Time.unscaledTime < limit && SteamManager.Instance.currentLobby.Id.Value != 0)
                    {
                        AcceptHost();
                        yield return new WaitForSecondsRealtime(0.5f);
                    }
                    if (Entering)
                    {
                        searching = false;
                        yield break;
                    }
                    if (searching && SteamManager.Instance.currentLobby.Id.Value == 0) end = "The host did not let you in.";
                    // No answer: after a crash Steam may still have listed this player as a member, and the host was not
                    // told that they came back. Leaving and entering again tells it.
                    else SteamManager.Instance.leaveLobby();
                }
                if (end != null) break;
                if (searching) Say("Waiting for the host to open the game...");
                float next = Time.unscaledTime + 3f;
                while (searching && Time.unscaledTime < next) yield return null;
            }
            if (searching && end == null)
            {
                end = onlyMissing ? "That game is over." : "The game could not be reached.";
                if (onlyMissing) Forget();
            }
            Say(end ?? "Cancelled.");
            searching = false;
        }
    }
}
