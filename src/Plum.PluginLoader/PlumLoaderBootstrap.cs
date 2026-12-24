using Revolbeat.Plum.Core.Bridge;

#pragma warning disable IDE0130
namespace Revolbeat.Plum.PluginLoader;

#pragma warning restore IDE0130

/// <summary>Shared implementation behind a loader's fixed Connect entry point.</summary>
public static class PlumLoaderBootstrap
{
    /// <summary>Validate borrowed descriptors and create a peer. Does not invoke application code or send a callback.</summary>
    public static unsafe int Connect(
        nint hostAddress,
        nint loaderAddress,
        PlumProtocolManifest manifest,
        out PlumNativePeer? peer,
        PlumBridgeLimits? limits = null,
        Task? activation = null
    )
    {
        peer = null;
        try
        {
            PlumNativeEndpoint.EnsureSupportedPlatform();
            if (hostAddress == 0 || loaderAddress == 0 || hostAddress == loaderAddress)
                return (int)PlumNativeStatus.InvalidFrame;
            var host = (PlumNativeEndpoint*)hostAddress;
            var loader = (PlumNativeEndpoint*)loaderAddress;
            if (
                host->Size != PlumNativeEndpoint.StructureSize
                || loader->Size != PlumNativeEndpoint.StructureSize
            )
                return (int)PlumNativeStatus.InvalidFrame;
            if (
                !host->IsValid
                || loader->AbiMajor != PlumNativeEndpoint.CurrentAbiMajor
                || loader->AbiMinor != 0
            )
                return (int)PlumNativeStatus.InvalidFrame;
            peer = PlumNativePeer.Accept(*host, manifest, limits, activation: activation);
            *loader = peer.Endpoint;
            return (int)PlumNativeStatus.Accepted;
        }
        catch (ArgumentException)
        {
            return (int)PlumNativeStatus.InvalidFrame;
        }
        catch (PlumProtocolException)
        {
            return (int)PlumNativeStatus.InvalidFrame;
        }
        catch (Exception)
        {
            return (int)PlumNativeStatus.InternalFailure;
        }
    }
}
