using Revolbeat.Plum.Core.Bridge;

namespace Plum.NativeSmoke;

// Shared source compiled separately into the two runtimes. No implementation assembly reference.
internal static class SmokeProtocol
{
    public static PlumProtocolManifest Manifest =>
        new(
            "plum.smoke.host",
            1,
            "plum.smoke.loader",
            1,
            PlumProtocolManifest.HashSchema(
                "plum.smoke/v1;client:1=echo(bytes),3=runtime();host:2=notice(bytes)"u8
            ),
            "raw-bytes/v1"
        );
}
