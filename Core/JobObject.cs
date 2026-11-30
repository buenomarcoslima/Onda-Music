using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Onda.Core;

/// <summary>Garante que yt-dlp/ffmpeg morram junto com o app, mesmo se ele travar.</summary>
public static class JobObject
{
    static IntPtr _job;
    static bool _init;

    [StructLayout(LayoutKind.Sequential)]
    struct BASIC
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IOC
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct EXTENDED
    {
        public BASIC Basic;
        public IOC Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateJobObject(IntPtr attrs, string? name);
    [DllImport("kernel32.dll")]
    static extern bool SetInformationJobObject(IntPtr job, int cls, IntPtr info, uint len);
    [DllImport("kernel32.dll")]
    static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    public static void Init()
    {
        if (_init || !OperatingSystem.IsWindows()) return;
        _init = true;
        try
        {
            _job = CreateJobObject(IntPtr.Zero, null);
            var info = new EXTENDED();
            info.Basic.LimitFlags = 0x2000; // KILL_ON_JOB_CLOSE
            int len = Marshal.SizeOf<EXTENDED>();
            var p = Marshal.AllocHGlobal(len);
            try
            {
                Marshal.StructureToPtr(info, p, false);
                SetInformationJobObject(_job, 9, p, (uint)len);
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        catch { _job = IntPtr.Zero; }
    }

    public static void Add(Process proc)
    {
        if (_job == IntPtr.Zero) return;
        try { AssignProcessToJobObject(_job, proc.Handle); } catch { }
    }
}
