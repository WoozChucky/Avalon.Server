using Avalon.Network.Packets.Abstractions;
using Avalon.Network.Packets.Serialization;
using ProtoBuf;

namespace Avalon.Network.Packets.Handshake;

[ProtoContract]
public class SHandshakePacket : Packet
{
    public static NetworkPacketType PacketType = NetworkPacketType.SMSG_SERVER_HANDSHAKE;
    public static NetworkProtocol Protocol = NetworkProtocol.Tcp;
    public static NetworkPacketFlags Flags = NetworkPacketFlags.Encrypted;

    [ProtoMember(1, OverwriteList = true)] public byte[] HandshakeData { get; set; }

    public static OutboundPacket Create(byte[] handshakeData, PacketEncoder encoder)
    {
        SHandshakePacket message = PacketEncoder.Scratch<SHandshakePacket>();
        message.HandshakeData = handshakeData;
        return encoder.Encode(message, PacketType, Flags, Protocol);
    }
}
