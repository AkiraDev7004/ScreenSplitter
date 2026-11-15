// ============================================================================
//  ScreenSplitter service - starts the compositor in the console session
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  When running as a service (SYSTEM, session 0) the compositor is started
//  with a duplicate of the SYSTEM token whose session id is set to the active
//  console session. This allows it to show its window on the user's screen and
//  to capture/compose the login screen, lock screen and UAC secure desktop.
//
//  All started processes are placed in a job object with KILL_ON_JOB_CLOSE:
//  if the service dies, the compositor dies too, the driver watchdog removes
//  the virtual monitors and Windows restores the real display.
// ============================================================================
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using ScreenSplitter.Core;

namespace ScreenSplitter.Service;

internal sealed class SessionProcess : IDisposable
{
    public SafeProcessHandle Handle { get; }
    public int ProcessId { get; }
    public uint SessionId { get; }

    private SessionProcess(SafeProcessHandle handle, int pid, uint session)
    {
        Handle = handle;
        ProcessId = pid;
        SessionId = session;
    }

    public bool HasExited => Native.WaitForSingleObject(Handle, 0) == 0;

    public int? ExitCode => Native.GetExitCodeProcess(Handle, out uint code) && code != 259 /* STILL_ACTIVE */ ? (int)code : null;

    /// <summary>Waits for exit; returns the exit code or null on timeout.</summary>
    public int? WaitForExit(TimeSpan timeout)
    {
        uint r = Native.WaitForSingleObject(Handle, (uint)Math.Min(timeout.TotalMilliseconds, uint.MaxValue - 1));
        return r == 0 ? ExitCode : null;
    }

    public void Kill()
    {
        if (!HasExited) Native.TerminateProcess(Handle, 0xDEAD);
    }

    public void Dispose() => Handle.Dispose();

    // ------------------------------------------------------------------ static
    private static readonly SafeJobHandle Job = CreateKillOnCloseJob();

    public static uint ActiveConsoleSession => Native.WTSGetActiveConsoleSessionId();

    /// <summary>True if this process runs as LocalSystem in session 0 (i.e. as a service).</summary>
    public static bool RunningAsSystemService =>
        Environment.UserName.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) || Process.GetCurrentProcess().SessionId == 0;

    /// <summary>Starts <paramref name="exe"/> in the active console session (as SYSTEM when we are a service).</summary>
    public static SessionProcess Start(string exe, string arguments)
    {
        string commandLine = $"\"{exe}\" {arguments}";
        uint session = ActiveConsoleSession;
        if (session == 0xFFFFFFFF) throw new InvalidOperationException("Keine aktive Konsolensitzung.");

        var si = new Native.STARTUPINFO { cb = Marshal.SizeOf<Native.STARTUPINFO>(), lpDesktop = @"winsta0\default" };
        Native.PROCESS_INFORMATION pi;
        const uint flags = Native.CREATE_UNICODE_ENVIRONMENT | Native.CREATE_NO_WINDOW | Native.CREATE_SUSPENDED;

        if (RunningAsSystemService)
        {
            if (!Native.OpenProcessToken(Native.GetCurrentProcess(),
                    Native.TOKEN_DUPLICATE | Native.TOKEN_QUERY | Native.TOKEN_ADJUST_SESSIONID | Native.TOKEN_ADJUST_DEFAULT | Native.TOKEN_ASSIGN_PRIMARY,
                    out var processToken))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenProcessToken");

            using (processToken)
            {
                if (!Native.DuplicateTokenEx(processToken, Native.MAXIMUM_ALLOWED, IntPtr.Zero, 2 /* SecurityImpersonation */, 1 /* TokenPrimary */, out var token))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "DuplicateTokenEx");
                using (token)
                {
                    if (!Native.SetTokenInformation(token, 12 /* TokenSessionId */, ref session, sizeof(uint)))
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "SetTokenInformation(TokenSessionId)");

                    Native.CreateEnvironmentBlock(out IntPtr env, token, false);
                    try
                    {
                        if (!Native.CreateProcessAsUserW(token, exe, commandLine, IntPtr.Zero, IntPtr.Zero, false, flags, env,
                                Path.GetDirectoryName(exe), ref si, out pi))
                            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcessAsUser");
                    }
                    finally
                    {
                        if (env != IntPtr.Zero) Native.DestroyEnvironmentBlock(env);
                    }
                }
            }
        }
        else
        {
            // Console/debug mode: start normally in our own session.
            if (!Native.CreateProcessW(exe, commandLine, IntPtr.Zero, IntPtr.Zero, false, flags,
                    IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out pi))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcess");
            session = (uint)Process.GetCurrentProcess().SessionId;
        }

        var handle = new SafeProcessHandle(pi.hProcess, ownsHandle: true);
        if (!Job.IsInvalid && !Native.AssignProcessToJobObject(Job, pi.hProcess))
            Log.Warn($"AssignProcessToJobObject failed: {Marshal.GetLastWin32Error()}");
        Native.ResumeThread(pi.hThread);
        Native.CloseHandle(pi.hThread);
        Log.Info($"Started {Path.GetFileName(exe)} {arguments} (PID {pi.dwProcessId}, session {session})");
        return new SessionProcess(handle, pi.dwProcessId, session);
    }

    /// <summary>Runs a short-lived helper process and returns its exit code (or null on timeout).</summary>
    public static int? Run(string exe, string arguments, TimeSpan timeout)
    {
        using var p = Start(exe, arguments);
        var code = p.WaitForExit(timeout);
        if (code == null)
        {
            Log.Warn($"{Path.GetFileName(exe)} {arguments} timed out - killing");
            p.Kill();
        }
        return code;
    }

    private static SafeJobHandle CreateKillOnCloseJob()
    {
        var job = Native.CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid) return job;
        var info = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        int size = Marshal.SizeOf<Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            Native.SetInformationJobObject(job, 9 /* ExtendedLimitInformation */, ptr, (uint)size);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
        return job;
    }

    internal sealed class SafeJobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeJobHandle() : base(true) { }
        protected override bool ReleaseHandle() => Native.CloseHandle(handle);
    }

    private static class Native
    {
        public const uint TOKEN_ASSIGN_PRIMARY = 0x1, TOKEN_DUPLICATE = 0x2, TOKEN_QUERY = 0x8,
            TOKEN_ADJUST_DEFAULT = 0x80, TOKEN_ADJUST_SESSIONID = 0x100, MAXIMUM_ALLOWED = 0x02000000;
        public const uint CREATE_SUSPENDED = 0x4, CREATE_UNICODE_ENVIRONMENT = 0x400, CREATE_NO_WINDOW = 0x08000000,
            CREATE_BREAKAWAY_FROM_JOB = 0x01000000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb;
            public string? lpReserved;
            public string? lpDesktop;
            public string? lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_INFORMATION
        {
            public IntPtr hProcess, hThread;
            public int dwProcessId, dwThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint WaitForSingleObject(SafeProcessHandle h, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] public static extern bool GetExitCodeProcess(SafeProcessHandle h, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] public static extern bool TerminateProcess(SafeProcessHandle h, uint code);
        [DllImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint ResumeThread(IntPtr h);

        [DllImport("advapi32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);

        [DllImport("advapi32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DuplicateTokenEx(SafeAccessTokenHandle existing, uint access, IntPtr attributes, int impersonationLevel, int tokenType, out SafeAccessTokenHandle newToken);

        [DllImport("advapi32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetTokenInformation(SafeAccessTokenHandle token, int infoClass, ref uint info, int length);

        [DllImport("userenv.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateEnvironmentBlock(out IntPtr env, SafeAccessTokenHandle token, bool inherit);

        [DllImport("userenv.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyEnvironmentBlock(IntPtr env);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateProcessAsUserW(SafeAccessTokenHandle token, string app, string cmd, IntPtr pa, IntPtr ta, bool inherit,
            uint flags, IntPtr env, string? cwd, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateProcessW(string app, string cmd, IntPtr pa, IntPtr ta, bool inherit,
            uint flags, IntPtr env, string? cwd, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeJobHandle CreateJobObjectW(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetInformationJobObject(SafeJobHandle job, int infoClass, IntPtr info, uint length);

        [DllImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AssignProcessToJobObject(SafeJobHandle job, IntPtr process);
    }
}
