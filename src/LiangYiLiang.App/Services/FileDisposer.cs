using System;
using System.IO;
using System.Runtime.InteropServices;

namespace LiangYiLiang.App.Services;

public interface IFileDisposer
{
    void Recycle(string path);
}

/// <summary>Sends app-owned image files to the Windows Recycle Bin, with a delete fallback.</summary>
public sealed class ShellFileDisposer : IFileDisposer
{
    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;

    public void Recycle(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            var operation = new ShFileOperation
            {
                Func = FoDelete,
                From = path + "\0\0",
                Flags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi,
            };
            var result = SHFileOperationW(ref operation);
            if (result == 0 && !File.Exists(path))
            {
                return;
            }

            AppLog.Warn($"Recycle Bin returned {result} for an app-owned file; falling back to delete.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not move an app-owned file to the Recycle Bin.", ex);
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not delete an app-owned file.", ex);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOperation
    {
        public IntPtr Hwnd;
        public uint Func;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool AnyOperationsAborted;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperationW(ref ShFileOperation operation);
}
