using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Revolbeat.Plum.Core.Bridge;

/// <summary>Explicit compatibility descriptor. A generator will supply the schema fingerprint in a later milestone.</summary>
public sealed record PlumProtocolManifest
{
    public string HostContractId { get; }
    public uint HostVersion { get; }
    public string ClientContractId { get; }
    public uint ClientVersion { get; }
    public string Fingerprint { get; }
    public string SerializerProfile { get; }
    public Architecture Architecture { get; }

    public PlumProtocolManifest(
        string hostContractId,
        uint hostVersion,
        string clientContractId,
        uint clientVersion,
        string fingerprint,
        string serializerProfile,
        Architecture? architecture = null
    )
    {
        ValidateText(hostContractId);
        ValidateText(clientContractId);
        ValidateText(serializerProfile);
        ArgumentOutOfRangeException.ThrowIfZero(hostVersion);
        ArgumentOutOfRangeException.ThrowIfZero(clientVersion);
        ArgumentNullException.ThrowIfNull(fingerprint);
        if (fingerprint.Length != 64 || !fingerprint.All(char.IsAsciiHexDigit))
            throw new ArgumentException(
                "A protocol fingerprint must be a SHA-256 hex digest.",
                nameof(fingerprint)
            );
        HostContractId = hostContractId;
        HostVersion = hostVersion;
        ClientContractId = clientContractId;
        ClientVersion = clientVersion;
        Fingerprint = fingerprint.ToUpperInvariant();
        SerializerProfile = serializerProfile;
        Architecture = architecture ?? RuntimeInformation.ProcessArchitecture;
        if (Architecture is not (Architecture.X64 or Architecture.Arm64))
            throw new ArgumentOutOfRangeException(nameof(architecture));
    }

    public static string HashSchema(ReadOnlySpan<byte> canonicalSchema) =>
        Convert.ToHexString(SHA256.HashData(canonicalSchema));

    public void EnsureCompatible(PlumProtocolManifest remote)
    {
        if (HostContractId != remote.HostContractId || HostVersion != remote.HostVersion)
            throw new PlumProtocolMismatchException("Host contract identity/version differs.");
        if (ClientContractId != remote.ClientContractId || ClientVersion != remote.ClientVersion)
            throw new PlumProtocolMismatchException("Client contract identity/version differs.");
        if (Fingerprint != remote.Fingerprint)
            throw new PlumProtocolMismatchException("Protocol schema fingerprint differs.");
        if (SerializerProfile != remote.SerializerProfile)
            throw new PlumProtocolMismatchException("Serializer profile differs.");
        if (Architecture != remote.Architecture)
            throw new PlumProtocolMismatchException("Process architecture differs.");
    }

    private static void ValidateText(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (text.Contains('\0') || new UTF8Encoding(false, true).GetByteCount(text) > 1024)
            throw new ArgumentException(
                "Manifest identifiers must be valid UTF-8, contain no nulls, and fit in 1024 bytes."
            );
    }
}
