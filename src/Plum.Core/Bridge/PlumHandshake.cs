using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Revolbeat.Plum.Core.Bridge;

/// <summary>Fixed bootstrap encoding independent of the application serializer.</summary>
public static class PlumHandshake
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static byte[] Encode(PlumProtocolManifest manifest, PlumBridgeLimits limits)
    {
        limits.Validate();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Utf8, leaveOpen: true);
        writer.Write(1u); // Handshake schema version.
        writer.Write((ushort)(manifest.Architecture == Architecture.X64 ? 1 : 2));
        writer.Write((ushort)0);
        writer.Write(manifest.HostVersion);
        writer.Write(manifest.ClientVersion);
        writer.Write(limits.MaxFrameBytes);
        writer.Write(limits.MaxQueuedBytes);
        writer.Write(limits.MaxQueuedFrames);
        writer.Write(Convert.FromHexString(manifest.Fingerprint));
        WriteText(writer, manifest.HostContractId);
        WriteText(writer, manifest.ClientContractId);
        WriteText(writer, manifest.SerializerProfile);
        return stream.ToArray();
    }

    public static (PlumProtocolManifest Manifest, PlumBridgeLimits Limits) Decode(
        ReadOnlySpan<byte> bytes
    )
    {
        try
        {
            if (
                bytes.Length < 66
                || bytes.Length > PlumFrame.HandshakeMaxBytes - PlumFrame.HeaderSize
                || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 1
                || BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]) != 0
            )
                throw new PlumProtocolException("Invalid handshake header.");
            Architecture architecture = BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]) switch
            {
                1 => Architecture.X64,
                2 => Architecture.Arm64,
                _ => throw new PlumProtocolException("Unknown handshake architecture."),
            };
            var limits = new PlumBridgeLimits
            {
                MaxFrameBytes = BinaryPrimitives.ReadInt32LittleEndian(bytes[16..]),
                MaxQueuedBytes = BinaryPrimitives.ReadInt32LittleEndian(bytes[20..]),
                MaxQueuedFrames = BinaryPrimitives.ReadInt32LittleEndian(bytes[24..]),
            };
            limits.Validate();
            uint hostVersion = BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]);
            uint clientVersion = BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]);
            string fingerprint = Convert.ToHexString(bytes.Slice(28, 32));
            var remaining = bytes[60..];
            string hostId = ReadText(ref remaining);
            string clientId = ReadText(ref remaining);
            string serializer = ReadText(ref remaining);
            return !remaining.IsEmpty
                ? throw new PlumProtocolException("Trailing handshake bytes.")
                : ((PlumProtocolManifest Manifest, PlumBridgeLimits Limits))
                    (
                        new(
                            hostId,
                            hostVersion,
                            clientId,
                            clientVersion,
                            fingerprint,
                            serializer,
                            architecture
                        ),
                        limits
                    );
        }
        catch (ArgumentException error)
        {
            throw new PlumProtocolException($"Invalid handshake: {error.Message}");
        }
    }

    private static void WriteText(BinaryWriter writer, string text)
    {
        byte[] bytes = Utf8.GetBytes(text);
        writer.Write(checked((ushort)bytes.Length));
        writer.Write(bytes);
    }

    private static string ReadText(ref ReadOnlySpan<byte> remaining)
    {
        if (remaining.Length < 2)
            throw new PlumProtocolException("Truncated handshake string length.");
        int length = BinaryPrimitives.ReadUInt16LittleEndian(remaining);
        if (length > 1024 || remaining.Length - 2 < length)
            throw new PlumProtocolException("Invalid handshake string length.");
        string value = Utf8.GetString(remaining.Slice(2, length));
        remaining = remaining[(2 + length)..];
        return value;
    }
}
