namespace Revolbeat.Plum.Generated;

// The fixture keeps its implementation namespace; Plum always resolves this ABI adapter.
public static class PlumBootstrap
{
    public static int Connect(nint host, nint loader) =>
        global::Plum.NativeFixture.PlumBootstrap.Connect(host, loader);
}
