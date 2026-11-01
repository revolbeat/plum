using System.Buffers.Binary;

namespace Revolbeat.Plum.Core.Bridge;

public enum PlumFrameKind : byte
{
    Hello = 1,
    HelloAck = 2,
    Request = 3,
    Response = 4,
    Fault = 5,
    Cancel = 6,
    Canceled = 7,
    Close = 8,
    CloseAck = 9,
}

/// <summary>An owned message. Sending copies the payload before crossing the native boundary.</summary>
public sealed record PlumFrame(
    PlumFrameKind Kind,
    ulong SessionId,
    ulong RequestId = 0,
    uint OperationId = 0,
    int Status = 0,
    ReadOnlyMemory<byte> Payload = default
)
{
    public const int HeaderSize = 40;
    public const int HandshakeMaxBytes = 64 * 1024;
    public bool IsControl =>
        Kind
            is PlumFrameKind.Hello
                or PlumFrameKind.HelloAck
                or PlumFrameKind.Close
                or PlumFrameKind.CloseAck;

    public byte[] Encode(int maxBytes)
    {
        int length = checked(HeaderSize + Payload.Length);
        if (length > maxBytes)
            throw new PlumProtocolException("Frame exceeds the byte limit.");
        ValidateFields(Kind, SessionId, RequestId, OperationId, Status, Payload.Length);
        byte[] bytes = new byte[length];
        "PLUM"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 1);
        bytes[6] = (byte)Kind;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), (uint)length);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), OperationId);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(16), SessionId);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(24), RequestId);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(32), Status);
        Payload.Span.CopyTo(bytes.AsSpan(HeaderSize));
        return bytes;
    }

    public static PlumFrame Decode(ReadOnlySpan<byte> bytes, ulong sessionId, int maxBytes)
    {
        ValidateHeader(bytes, sessionId, maxBytes);
        return new(
            (PlumFrameKind)bytes[6],
            sessionId,
            BinaryPrimitives.ReadUInt64LittleEndian(bytes[24..]),
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]),
            BinaryPrimitives.ReadInt32LittleEndian(bytes[32..]),
            bytes[HeaderSize..].ToArray()
        );
    }

    internal static void ValidateHeader(ReadOnlySpan<byte> bytes, ulong sessionId, int maxBytes)
    {
        if (
            bytes.Length < HeaderSize
            || bytes.Length > maxBytes
            || !bytes[..4].SequenceEqual("PLUM"u8)
            || BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]) != 1
            || bytes[7] != 0
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != bytes.Length
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[36..]) != 0
            || BinaryPrimitives.ReadUInt64LittleEndian(bytes[16..]) != sessionId
        )
            throw new PlumProtocolException("Invalid Plum frame header.");
        ValidateFields(
            (PlumFrameKind)bytes[6],
            sessionId,
            BinaryPrimitives.ReadUInt64LittleEndian(bytes[24..]),
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]),
            BinaryPrimitives.ReadInt32LittleEndian(bytes[32..]),
            bytes.Length - HeaderSize
        );
    }

    private static void ValidateFields(
        PlumFrameKind kind,
        ulong session,
        ulong request,
        uint operation,
        int status,
        int payloadLength
    )
    {
        if (kind < PlumFrameKind.Hello || kind > PlumFrameKind.CloseAck || session == 0)
            throw new PlumProtocolException("Invalid frame kind or session.");
        bool call = kind is >= PlumFrameKind.Request and <= PlumFrameKind.Canceled;
        if (call != (request != 0) || (kind == PlumFrameKind.Request) != (operation != 0))
            throw new PlumProtocolException("Invalid request or operation ID for frame kind.");
        if (
            (kind == PlumFrameKind.Fault && status == 0)
            || (kind != PlumFrameKind.Fault && kind != PlumFrameKind.HelloAck && status != 0)
            || (kind == PlumFrameKind.HelloAck && status is not (0 or 1))
        )
            throw new PlumProtocolException("Invalid frame status.");
        if (
            kind
                is PlumFrameKind.Cancel
                    or PlumFrameKind.Canceled
                    or PlumFrameKind.Close
                    or PlumFrameKind.CloseAck
            && payloadLength != 0
        )
            throw new PlumProtocolException("This control frame cannot contain a payload.");
    }
}
