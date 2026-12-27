using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Clippy.App.Platform.Windows;

[SupportedOSPlatform("windows")]
internal static partial class Win32
{
    public const uint WmClipboardUpdate = 0x031D, WmHotkey = 0x0312, WmApp = 0x8000, WmQuit = 0x0012;
    public const uint ModAlt = 1, ModControl = 2, ModShift = 4, ModWin = 8, ModNoRepeat = 0x4000;
    public const ushort VkShift = 0x10, VkControl = 0x11, VkAlt = 0x12, VkReturn = 0x0D, VkTab = 0x09, VkInsert = 0x2D, VkDelete = 0x2E, VkV = 0x56, VkLeftWin = 0x5B, VkRightWin = 0x5C;

    public delegate nint WindowProcedure(nint window, uint message, nint w, nint l);

    [StructLayout(LayoutKind.Sequential)]
    public struct WindowClass
    {
        public uint Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, MenuName, ClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y; }

    /// <summary>INPUT with its keyboard member. The union is as large as its largest member, MOUSEINPUT.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct KeyInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    [LibraryImport("user32", EntryPoint = "RegisterClassW", SetLastError = true)] public static partial ushort RegisterClass(in WindowClass c);
    [LibraryImport("user32", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWindowEx(uint exStyle, string className, string? name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32", EntryPoint = "DefWindowProcW")] public static partial nint DefWindowProc(nint window, uint message, nint w, nint l);
    [LibraryImport("user32", EntryPoint = "GetMessageW")] public static partial int GetMessage(out Message m, nint window, uint min, uint max);
    [LibraryImport("user32", EntryPoint = "DispatchMessageW")] public static partial nint DispatchMessage(in Message m);
    [LibraryImport("user32", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool PostMessage(nint window, uint message, nint w, nint l);
    [LibraryImport("user32")] public static partial void PostQuitMessage(int code);
    [LibraryImport("kernel32", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)] public static partial nint GetModuleHandle(string? name);

    [LibraryImport("user32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool OpenClipboard(nint owner);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool CloseClipboard();
    [LibraryImport("user32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool EmptyClipboard();
    [LibraryImport("user32")] public static partial nint GetClipboardData(uint format);
    [LibraryImport("user32", SetLastError = true)] public static partial nint SetClipboardData(uint format, nint memory);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsClipboardFormatAvailable(uint format);
    [LibraryImport("user32", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)] public static partial uint RegisterClipboardFormat(string name);
    [LibraryImport("user32")] public static partial nint GetClipboardOwner();
    [LibraryImport("user32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool AddClipboardFormatListener(nint window);

    [LibraryImport("kernel32", SetLastError = true)] public static partial nint GlobalAlloc(uint flags, nuint size);
    [LibraryImport("kernel32")] public static partial nint GlobalFree(nint memory);
    [LibraryImport("kernel32")] public static partial nint GlobalLock(nint memory);
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GlobalUnlock(nint memory);
    [LibraryImport("kernel32")] public static partial nuint GlobalSize(nint memory);

    [LibraryImport("user32")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32")] public static partial uint GetWindowThreadProcessId(nint window, out int process);
    [LibraryImport("user32", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)] public static partial int GetWindowText(nint window, [Out] char[] text, int size);
    [LibraryImport("user32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [LibraryImport("user32", SetLastError = true)] public static partial uint SendInput(uint count, [In] KeyInput[] inputs, int size);
    [LibraryImport("user32")] public static partial short GetAsyncKeyState(int key);

    [LibraryImport("kernel32")] private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int process);
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
    [LibraryImport("ntdll")] private static partial int NtQueryInformationProcess(nint process, int kind, nint buffer, int size, out int needed);

    /// <summary>Command line of a process, null if it may not be read.</summary>
    public static string? CommandLine(int process)
    {
        const uint queryLimitedInformation = 0x1000;
        const int commandLineInformation = 60, size = 66_000; // UNICODE_STRING is limited to 64 KiB
        var handle = OpenProcess(queryLimitedInformation, false, process);
        if (handle == 0) return null;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (NtQueryInformationProcess(handle, commandLineInformation, buffer, size, out _) != 0) return null;
            return Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, 8), (ushort)Marshal.ReadInt16(buffer) / 2);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            CloseHandle(handle);
        }
    }

    public static Win32Exception LastError(string what) => new(Marshal.GetLastPInvokeError(), what + ": " + Marshal.GetLastPInvokeErrorMessage());
}
