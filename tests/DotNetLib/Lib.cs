using System.Runtime.InteropServices;

namespace DotNetLib;

public static class Lib
{
    private static int s_callCount = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct LibArgs
    {
        public nint Message;
        public int Number;
    }

    public static int Hello(nint arg, int argLength)
    {
        if (argLength < Marshal.SizeOf<LibArgs>())
        {
            return 1;
        }

        LibArgs libArgs = Marshal.PtrToStructure<LibArgs>(arg);
        Console.WriteLine($"Hello, world! from {nameof(Lib)} [count: {s_callCount++}]");
        PrintLibArgs(libArgs);
        return 0;
    }

    public static int NeverStop(nint arg, int argLength)
    {
        Console.WriteLine("Never Stop");
        return 0;
    }

    public delegate void CustomEntryPointDelegate(LibArgs libArgs);

    public static void CustomEntryPoint(LibArgs libArgs)
    {
        Console.WriteLine($"Hello, world! from {nameof(CustomEntryPoint)} in {nameof(Lib)}");
        PrintLibArgs(libArgs);
    }

    [UnmanagedCallersOnly]
    public static void CustomEntryPointUnmanagedCallersOnly(LibArgs libArgs)
    {
        Console.WriteLine(
            $"Hello, world! from {nameof(CustomEntryPointUnmanagedCallersOnly)} in {nameof(Lib)}"
        );
        PrintLibArgs(libArgs);
    }

    private static void PrintLibArgs(LibArgs libArgs)
    {
        string? message = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? Marshal.PtrToStringUni(libArgs.Message)
            : Marshal.PtrToStringUTF8(libArgs.Message);

        Console.WriteLine($"-- message: {message}");
        Console.WriteLine($"-- number: {libArgs.Number}");
    }
}
