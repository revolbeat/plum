using System.Runtime.InteropServices;
using NUnit.Framework;
using Revolbeat.Plum.Core.Bridge;

namespace Plum.UnitTests;

[TestFixture]
public class FrameTests
{
    [Test]
    public void EndpointMatchesNativeLayout()
    {
        Assert.That(Marshal.SizeOf<PlumNativeEndpoint>(), Is.EqualTo(32));
        Assert.That(
            Marshal.OffsetOf<PlumNativeEndpoint>(nameof(PlumNativeEndpoint.Size)).ToInt32(),
            Is.Zero
        );
        Assert.That(
            Marshal.OffsetOf<PlumNativeEndpoint>(nameof(PlumNativeEndpoint.AbiMajor)).ToInt32(),
            Is.EqualTo(4)
        );
        Assert.That(
            Marshal.OffsetOf<PlumNativeEndpoint>(nameof(PlumNativeEndpoint.AbiMinor)).ToInt32(),
            Is.EqualTo(6)
        );
        Assert.That(
            Marshal.OffsetOf<PlumNativeEndpoint>(nameof(PlumNativeEndpoint.SessionId)).ToInt32(),
            Is.EqualTo(8)
        );
        Assert.That(
            Marshal.OffsetOf<PlumNativeEndpoint>(nameof(PlumNativeEndpoint.Cookie)).ToInt32(),
            Is.EqualTo(16)
        );
        Assert.That(
            Marshal.OffsetOf<PlumNativeEndpoint>(nameof(PlumNativeEndpoint.Receive)).ToInt32(),
            Is.EqualTo(24)
        );
    }

    [Test]
    public void EncodesKnownWireHeader()
    {
        var frame = new PlumFrame(PlumFrameKind.Request, 1, 2, 3, Payload: new byte[] { 1, 2 });
        byte[] encoded = frame.Encode(42);
        Assert.That(
            Convert.ToHexString(encoded),
            Is.EqualTo(
                "504C554D010003002A000000030000000100000000000000020000000000000000000000000000000102"
            )
        );
        var decoded = PlumFrame.Decode(encoded, 1, 42);
        Assert.That(decoded.Kind, Is.EqualTo(PlumFrameKind.Request));
        Assert.That(decoded.OperationId, Is.EqualTo(3));
        Assert.That(decoded.RequestId, Is.EqualTo(2));
        encoded[40] = 9;
        Assert.That(decoded.Payload.ToArray(), Is.EqualTo(new byte[] { 1, 2 }));
        Assert.Throws<PlumProtocolException>(() => frame.Encode(41));
    }

    [TestCase("Magic")]
    [TestCase("Version")]
    [TestCase("Kind")]
    [TestCase("Flags")]
    [TestCase("Length")]
    [TestCase("Operation")]
    [TestCase("Session")]
    [TestCase("Request")]
    [TestCase("Status")]
    [TestCase("Reserved")]
    [TestCase("Truncated")]
    public void RejectsMalformedHeader(string field)
    {
        byte[] bytes = new PlumFrame(PlumFrameKind.Request, 1, 2, 3).Encode(256);
        switch (field)
        {
            case "Magic":
                bytes[0] = 0;
                break;
            case "Version":
                bytes[4] = 2;
                break;
            case "Kind":
                bytes[6] = 99;
                break;
            case "Flags":
                bytes[7] = 1;
                break;
            case "Length":
                bytes[8]++;
                break;
            case "Operation":
                bytes[12] = 0;
                break;
            case "Session":
                bytes[16] = 2;
                break;
            case "Request":
                bytes[24] = 0;
                break;
            case "Status":
                bytes[32] = 1;
                break;
            case "Reserved":
                bytes[36] = 1;
                break;
            case "Truncated":
                bytes = bytes[..39];
                break;
        }
        Assert.Throws<PlumProtocolException>(() => PlumFrame.Decode(bytes, 1, 256));
    }

    [TestCase(PlumFrameKind.Cancel)]
    [TestCase(PlumFrameKind.Canceled)]
    [TestCase(PlumFrameKind.Close)]
    [TestCase(PlumFrameKind.CloseAck)]
    public void RejectsPayloadOnEmptyControlFrames(PlumFrameKind kind)
    {
        ulong request = kind is PlumFrameKind.Cancel or PlumFrameKind.Canceled ? 1ul : 0;
        Assert.Throws<PlumProtocolException>(() =>
            new PlumFrame(kind, 1, request, Payload: new byte[] { 1 }).Encode(256)
        );
    }
}
