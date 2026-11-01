using System.Runtime.InteropServices;
using NUnit.Framework;
using Revolbeat.Plum.Core.Bridge;

namespace Plum.UnitTests;

internal static class Manifests
{
    public static PlumProtocolManifest Create(
        string hostId = "test.host",
        uint hostVersion = 1,
        string clientId = "test.client",
        uint clientVersion = 1,
        string? fingerprint = null,
        string serializer = "Universe.MemoryPack/1.31.0;utf8",
        Architecture? architecture = null
    ) =>
        new(
            hostId,
            hostVersion,
            clientId,
            clientVersion,
            fingerprint ?? PlumProtocolManifest.HashSchema("test.schema/v1"u8),
            serializer,
            architecture
        );
}

[TestFixture]
public class ManifestTests
{
    [Test]
    public void FingerprintUsesSha256()
    {
        Assert.That(
            PlumProtocolManifest.HashSchema("abc"u8),
            Is.EqualTo("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")
        );
    }

    [TestCase("HostId")]
    [TestCase("HostVersion")]
    [TestCase("ClientId")]
    [TestCase("ClientVersion")]
    [TestCase("Schema")]
    [TestCase("Serializer")]
    [TestCase("Architecture")]
    public void RejectsDifferentManifestField(string field)
    {
        var local = Manifests.Create();
        var remote = field switch
        {
            "HostId" => Manifests.Create(hostId: "other.host"),
            "HostVersion" => Manifests.Create(hostVersion: 2),
            "ClientId" => Manifests.Create(clientId: "other.client"),
            "ClientVersion" => Manifests.Create(clientVersion: 2),
            "Schema" => Manifests.Create(fingerprint: new string('0', 64)),
            "Serializer" => Manifests.Create(serializer: "other/1;utf8"),
            _ => Manifests.Create(
                architecture: RuntimeInformation.ProcessArchitecture == Architecture.X64
                    ? Architecture.Arm64
                    : Architecture.X64
            ),
        };
        Assert.Throws<PlumProtocolMismatchException>(() => local.EnsureCompatible(remote));
    }

    [Test]
    public void EquivalentFingerprintCaseIsCompatible()
    {
        var local = Manifests.Create();
        Assert.DoesNotThrow(() =>
            local.EnsureCompatible(
                Manifests.Create(fingerprint: local.Fingerprint.ToLowerInvariant())
            )
        );
    }

    [Test]
    public void HandshakeRoundTripsUnicodeAndLimits()
    {
        var manifest = Manifests.Create(hostId: "host.音楽");
        var limits = new PlumBridgeLimits
        {
            MaxFrameBytes = 512,
            MaxQueuedBytes = 1024,
            MaxQueuedFrames = 3,
        };
        var (decoded, decodedLimits) = PlumHandshake.Decode(PlumHandshake.Encode(manifest, limits));
        Assert.That(decoded, Is.EqualTo(manifest));
        Assert.That(decodedLimits, Is.EqualTo(limits));
    }

    [Test]
    public void HandshakeMatchesFixedWireLayout()
    {
        var manifest = new PlumProtocolManifest(
            "h",
            1,
            "c",
            2,
            new string('0', 64),
            "raw",
            Architecture.X64
        );
        var limits = new PlumBridgeLimits
        {
            MaxFrameBytes = 256,
            MaxQueuedBytes = 512,
            MaxQueuedFrames = 3,
        };
        Assert.That(
            Convert.ToHexString(PlumHandshake.Encode(manifest, limits)),
            Is.EqualTo(
                "01000000010000000100000002000000000100000002000003000000"
                    + new string('0', 64)
                    + "0100680100630300726177"
            )
        );
    }

    [TestCase("Truncated")]
    [TestCase("Version")]
    [TestCase("Architecture")]
    [TestCase("Reserved")]
    [TestCase("FrameLimit")]
    [TestCase("StringLength")]
    [TestCase("InvalidUtf8")]
    [TestCase("Trailing")]
    public void RejectsInvalidHandshake(string change)
    {
        byte[] bytes = PlumHandshake.Encode(Manifests.Create(), new());
        switch (change)
        {
            case "Truncated":
                bytes = bytes[..^1];
                break;
            case "Version":
                bytes[0] = 2;
                break;
            case "Architecture":
                bytes[4] = 3;
                break;
            case "Reserved":
                bytes[6] = 1;
                break;
            case "FrameLimit":
                Array.Clear(bytes, 16, 4);
                break;
            case "StringLength":
                bytes[60] = 255;
                bytes[61] = 255;
                break;
            case "InvalidUtf8":
                bytes[62] = 255;
                break;
            case "Trailing":
                bytes = [.. bytes, 0];
                break;
        }
        Assert.Throws<PlumProtocolException>(() => PlumHandshake.Decode(bytes));
    }

    [TestCase("Empty")]
    [TestCase("NullCharacter")]
    [TestCase("Oversized")]
    [TestCase("MalformedUnicode")]
    public void RejectsInvalidManifestIdentifiers(string kind)
    {
        string value = kind switch
        {
            "Empty" => "",
            "NullCharacter" => "a\0b",
            "Oversized" => new string('a', 1025),
            _ => "\uD800",
        };
        Assert.Catch<ArgumentException>(() => Manifests.Create(hostId: value));
    }

    [Test]
    public void RejectsInvalidVersionAndFingerprint()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Manifests.Create(hostVersion: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Manifests.Create(clientVersion: 0));
        Assert.Throws<ArgumentException>(() => Manifests.Create(fingerprint: "abc"));
        Assert.Throws<ArgumentException>(() => Manifests.Create(fingerprint: new string('Z', 64)));
    }

    [TestCase(255, 1024, 1)]
    [TestCase(256, 255, 1)]
    [TestCase(256, 1024, 0)]
    [TestCase(256, 1024, 65537)]
    public void RejectsInvalidTransportLimits(int frame, int bytes, int count)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PlumBridgeLimits
            {
                MaxFrameBytes = frame,
                MaxQueuedBytes = bytes,
                MaxQueuedFrames = count,
            }.Validate()
        );
    }
}
