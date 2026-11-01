using System.Runtime.InteropServices;

namespace Revolbeat.Plum.Core.Bridge;

/// <summary>The version 1 endpoint descriptor. Only valid in little-endian 64-bit processes.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct PlumNativeEndpoint
{
    public const uint StructureSize = 32;
    public const ushort CurrentAbiMajor = 1;
    public const string BootstrapType = "Revolbeat.Plum.Generated.PlumBootstrap";
    public const string BootstrapMethod = "Connect";

    public uint Size;
    public ushort AbiMajor;
    public ushort AbiMinor;
    public ulong SessionId;
    public nuint Cookie;
    public nint Receive;

    public static PlumNativeEndpoint Empty =>
        new() { Size = StructureSize, AbiMajor = CurrentAbiMajor };

    public readonly bool IsValid =>
        Size == StructureSize
        && AbiMajor == CurrentAbiMajor
        && AbiMinor == 0
        && SessionId != 0
        && Cookie != 0
        && Receive != 0;

    public static void EnsureSupportedPlatform()
    {
        if (IntPtr.Size != 8 || !BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException(
                "Plum v1 requires a little-endian 64-bit process."
            );
    }
}

/// <summary>Concrete native delegate used by HostFXR to bind the fixed bootstrap method.</summary>
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate int PlumConnectCallback(nint host, nint loader);

public enum PlumNativeStatus
{
    Accepted = 0,
    Closed = 1,
    Busy = 2,
    InvalidFrame = 3,
    InternalFailure = 4,
}
