using HarmonyLib;
using UnityEngine;

namespace KyzanaaQoL.Util
{
    /// <summary>Null-safe helpers around Muck's static game/network state.</summary>
    internal static class Game
    {
        /// <summary>True on the host (server owner), including single player.</summary>
        public static bool IsHost => LocalClient.serverOwner;

        public static int MyId => LocalClient.instance != null ? LocalClient.instance.myId : -1;

        /// <summary>A world is loaded, the game is running and the local player exists.</summary>
        public static bool InGame =>
            GameManager.instance != null
            && GameManager.state == GameManager.GameState.Playing
            && PlayerMovement.Instance != null;

        public static bool ChatTyping => ChatBox.Instance != null && ChatBox.Instance.typing;

        public static Camera Cam
        {
            get
            {
                Camera main = Camera.main;
                if (main != null)
                {
                    return main;
                }
                return PlayerMovement.Instance != null && PlayerMovement.Instance.playerCam != null
                    ? PlayerMovement.Instance.playerCam.GetComponentInChildren<Camera>()
                    : null;
            }
        }

        public static bool TryGetPlayerPosition(int clientId, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (GameManager.players != null && GameManager.players.TryGetValue(clientId, out PlayerManager pm) && pm != null)
            {
                pos = pm.transform.position;
                return true;
            }
            return false;
        }
    }

    /// <summary>Reads packet fields without disturbing the handler that runs after a Harmony prefix.</summary>
    internal static class PacketPeek
    {
        private static readonly AccessTools.FieldRef<Packet, int> ReadPos = AccessTools.FieldRefAccess<Packet, int>("readPos");

        public static int Save(Packet p) => ReadPos(p);

        public static void Restore(Packet p, int pos) => ReadPos(p) = pos;
    }
}
