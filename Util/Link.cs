using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using HarmonyLib;

namespace KyzanaaQoL.Util
{
    /// <summary>
    /// Reliable messages between copies of this mod, on top of the game's own transport. One extra packet id per direction;
    /// they are only sent to players that are known to run the mod. Large contents are compressed and cut into pieces.
    /// </summary>
    internal static class Link
    {
        public const int ToClient = 35801, ToHost = 35802;
        private const int PieceSize = 200 * 1024, MaxPieces = 64, MaxUnpacked = 32 * 1024 * 1024;

        private delegate void HostSend(int toClient, Packet packet);
        private delegate void ClientSendTcp(Packet packet);
        private static readonly HostSend hostSend = AccessTools.MethodDelegate<HostSend>(AccessTools.Method(typeof(ServerSend), "SendTCPData", new[] { typeof(int), typeof(Packet) }));
        private static readonly ClientSendTcp clientSend = AccessTools.MethodDelegate<ClientSendTcp>(AccessTools.Method(typeof(ClientSend), "SendTCPData", new[] { typeof(Packet) }));

        /// <summary>Message kind and content; on the host also the sender.</summary>
        public static readonly Dictionary<byte, Action<int, BinaryReader>> OnHost = new Dictionary<byte, Action<int, BinaryReader>>();
        public static readonly Dictionary<byte, Action<BinaryReader>> OnClient = new Dictionary<byte, Action<BinaryReader>>();

        private static readonly Dictionary<int, MemoryStream> open = new Dictionary<int, MemoryStream>();

        public static void Reset() { open.Clear(); }

        public static byte[] Pack(Action<BinaryWriter> write)
        {
            using (var stream = new MemoryStream())
            {
                using (var zip = new GZipStream(stream, CompressionMode.Compress, true))
                using (var writer = new BinaryWriter(zip)) write(writer);
                return stream.ToArray();
            }
        }

        public static BinaryReader Unpack(byte[] data)
        {
            var result = new MemoryStream();
            using (var zip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress))
            {
                var buffer = new byte[16384];
                int read;
                while ((read = zip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    result.Write(buffer, 0, read);
                    if (result.Length > MaxUnpacked) throw new InvalidDataException("message is too large");
                }
            }
            result.Position = 0;
            return new BinaryReader(result);
        }

        public static void SendToClient(int client, byte kind, byte[] data) { Send(ToClient, kind, data, p => hostSend(client, p)); }

        public static void SendToHost(byte kind, byte[] data) { Send(ToHost, kind, data, p => clientSend(p)); }

        private static void Send(int id, byte kind, byte[] data, Action<Packet> send)
        {
            int pieces = Math.Max(1, (data.Length + PieceSize - 1) / PieceSize);
            if (pieces > MaxPieces) throw new InvalidDataException("message is too large to send");
            for (int i = 0; i < pieces; i++)
            {
                int start = i * PieceSize, length = Math.Min(PieceSize, data.Length - start);
                var part = new byte[length];
                Buffer.BlockCopy(data, start, part, 0, length);
                using (var packet = new Packet(id))
                {
                    packet.Write(kind);
                    packet.Write(i);
                    packet.Write(pieces);
                    packet.Write(length);
                    packet.Write(part);
                    send(packet);
                }
            }
        }

        // The channel is reliable and ordered, so pieces only have to be appended.
        private static void Receive(int sender, Packet packet, bool atHost)
        {
            try
            {
                byte kind = packet.ReadByte();
                int index = packet.ReadInt(), pieces = packet.ReadInt(), length = packet.ReadInt();
                if (index < 0 || pieces < 1 || pieces > MaxPieces || index >= pieces || length < 0 || length > PieceSize || length > packet.UnreadLength()) throw new InvalidDataException("bad piece");
                byte[] part = length > 0 ? packet.ReadBytes(length) : new byte[0];
                int key = (sender + 1) * 256 + kind;
                MemoryStream stream;
                if (index == 0) open[key] = stream = new MemoryStream();
                else if (!open.TryGetValue(key, out stream)) return;
                stream.Write(part, 0, part.Length);
                if (index < pieces - 1) return;
                open.Remove(key);
                byte[] data = stream.ToArray();
                if (atHost)
                {
                    Action<int, BinaryReader> handler;
                    if (OnHost.TryGetValue(kind, out handler)) using (BinaryReader reader = Unpack(data)) handler(sender, reader);
                }
                else
                {
                    Action<BinaryReader> handler;
                    if (OnClient.TryGetValue(kind, out handler)) using (BinaryReader reader = Unpack(data)) handler(reader);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Message from " + (atHost ? "player " + sender : "the host") + " ignored: " + e);
            }
        }

        [HarmonyPatch(typeof(LocalClient), "InitializeClientData")]
        internal static class LinkClientPatch
        {
            private static void Postfix()
            {
                if (LocalClient.packetHandlers != null) LocalClient.packetHandlers[ToClient] = packet => { if (!Game.IsHost) Receive(-1, packet, false); };
            }
        }

        [HarmonyPatch(typeof(Server), "InitializeServerPackets")]
        internal static class LinkServerPatch
        {
            private static void Postfix()
            {
                if (Server.PacketHandlers != null) Server.PacketHandlers[ToHost] = (from, packet) => { if (Game.IsHost) Receive(from, packet, true); };
            }
        }
    }
}
