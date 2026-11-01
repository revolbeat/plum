using System.Buffers.Binary;
using Revolbeat.Plum.Core.Bridge;

namespace Revolbeat.Plum.Core.Rpc;

/// <summary>Declaration-ordered, length-prefixed parameter/result segments. Tokens are never serialized.</summary>
public static class PlumPayload
{
    public static byte[] Pack(params byte[][] segments)
    {
        int length = 0;
        foreach (byte[] segment in segments) length = checked(length + sizeof(uint) + segment.Length);
        byte[] output = new byte[length];
        int offset = 0;
        foreach (byte[] segment in segments)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset), (uint)segment.Length);
            segment.CopyTo(output, offset + sizeof(uint));
            offset += sizeof(uint) + segment.Length;
        }
        return output;
    }
}

public ref struct PlumPayloadReader(ReadOnlySpan<byte> payload)
{
    private ReadOnlySpan<byte> _remaining = payload;

    public ReadOnlySpan<byte> Read()
    {
        if (_remaining.Length < sizeof(uint)) throw new PlumProtocolException("Missing payload segment length.");
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(_remaining);
        if (length > (uint)(_remaining.Length - sizeof(uint)))
            throw new PlumProtocolException("Truncated payload segment.");
        ReadOnlySpan<byte> segment = _remaining.Slice(sizeof(uint), (int)length);
        _remaining = _remaining[(sizeof(uint) + (int)length)..];
        return segment;
    }

    public void EnsureEnd()
    {
        if (!_remaining.IsEmpty) throw new PlumProtocolException("Unexpected trailing payload segments.");
    }
}
