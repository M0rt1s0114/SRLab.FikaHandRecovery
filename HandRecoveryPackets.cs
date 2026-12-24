using Fika.Core.Networking.LiteNetLib.Utils;

namespace SRLab.HandRecovery;

/// <summary>Client request for the host to clear observed-player state associated with the sender.</summary>
public struct HandRecoveryRequestPacket : INetSerializable
{
    public int RequestId;
    public int NetId;

    public readonly void Serialize(NetDataWriter writer)
    {
        writer.Put(RequestId);
        writer.Put(NetId);
    }

    public void Deserialize(NetDataReader reader)
    {
        RequestId = reader.GetInt();
        NetId = reader.GetInt();
    }
}

/// <summary>Host acknowledgement for a hand-recovery request.</summary>
public struct HandRecoveryResponsePacket : INetSerializable
{
    public int RequestId;
    public HandRecoveryStatus Status;
    public string Error;

    public readonly void Serialize(NetDataWriter writer)
    {
        writer.Put(RequestId);
        writer.Put((byte)Status);
        writer.Put(Error ?? string.Empty);
    }

    public void Deserialize(NetDataReader reader)
    {
        RequestId = reader.GetInt();
        Status = (HandRecoveryStatus)reader.GetByte();
        Error = reader.GetString();
    }
}
