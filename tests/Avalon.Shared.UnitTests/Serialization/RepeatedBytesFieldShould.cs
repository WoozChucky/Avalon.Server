using Avalon.Network.Packets.Abstractions;
using ProtoBuf;
using Xunit;

namespace Avalon.Shared.UnitTests.Serialization;

/// <summary>
/// A bytes field that a payload repeats keeps its last value, as other protobuf implementations do. Appending every
/// occurrence instead costs time quadratic in how many there are, and the sender chooses that.
/// </summary>
public class RepeatedBytesFieldShould
{
    [Fact]
    public void Keep_The_Last_Payload_Of_A_Packet()
    {
        // Field 2 (Payload), length-delimited, twice: [1, 2], then [3].
        byte[] wire = [0x12, 0x02, 0x01, 0x02, 0x12, 0x01, 0x03];

        NetworkPacket packet = Serializer.Deserialize<NetworkPacket>(new ReadOnlyMemory<byte>(wire));

        Assert.Equal([3], packet.Payload);
    }
}
