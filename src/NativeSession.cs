using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MitmDesk {
    // All calls occur on the UI thread. The console is private to this launch.
    // A real hidden console avoids stdout buffering in frozen versions of mitmweb.
    internal sealed class NativeSession : IDisposable {
        private IntPtr job, process;
        private uint pid;
        private SafeFileHandle output;
        private bool attached, canSignal;

        public bool Running {
            get { return process != IntPtr.Zero && WaitForSingleObject(process, 0) == 258; }
        }

        public void Start(string exe, string directory, bool insecure, LaunchPorts ports, string[] scripts) {
            if (job != IntPtr.Zero) throw new InvalidOperationException();
            if (!Path.IsPathRooted(exe) || !File.Exists(exe)) throw new FileNotFoundException("找不到 mitmweb.exe。");
            // Associate the suspended launcher before it can spawn Python or other children.
            job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) throw new Win32Exception();
            var limits = new JobLimits();
            limits.Basic.Flags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf(typeof(JobLimits))))
                throw new Win32Exception();

            var startup = new Startup();
            startup.Size = (uint)Marshal.SizeOf(typeof(Startup));
            startup.Flags = 1; // STARTF_USESHOWWINDOW
            startup.Show = 0;  // SW_HIDE
            ProcInfo info;
            var cmd = new StringBuilder("\"" + exe + "\" " + SessionInfo.Arguments(insecure, ports, scripts));
            if (cmd.Length >= 32767) throw new InvalidDataException("脚本路径总长度超出 Windows 限制，请减少脚本或缩短路径。");
            const uint createSuspended = 0x4, createNewConsole = 0x10;
            if (!CreateProcess(exe, cmd, IntPtr.Zero, IntPtr.Zero, false,
                    createSuspended | createNewConsole, IntPtr.Zero, directory, ref startup, out info))
                throw new Win32Exception();

            process = info.Process;
            pid = info.Pid;
            try {
                if (!AssignProcessToJobObject(job, process) || ResumeThread(info.Thread) == uint.MaxValue) {
                    int error = Marshal.GetLastWin32Error();
                    TerminateProcess(process, 1);
                    throw new Win32Exception(error);
                }
            } finally { CloseHandle(info.Thread); }
        }

        private void TryAttach() {
            if (!attached && Running && AttachConsole(pid)) {
                attached = true;
                // Only this GUI process ignores Ctrl+C. The child already has its own console.
                canSignal = SetConsoleCtrlHandler(IntPtr.Zero, true);
            }
        }

        public string Screen() {
            TryAttach();
            if (!attached) return "";
            if (output == null || output.IsInvalid) {
                if (output != null) output.Dispose();
                output = CreateFile("CONOUT$", 0x80000000u, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (output.IsInvalid) return "";
            }
            BufferInfo bi;
            if (!GetConsoleScreenBufferInfo(output, out bi) || bi.Size.X < 1) return "";
            int width = bi.Size.X;
            // Keep early messages even when an emulator connects during startup.
            int count = Math.Min(128 * 1024, width * Math.Min(bi.Cursor.Y + 1, (int)bi.Size.Y));
            if (count < 1) return "";
            var text = new char[count];
            uint received;
            if (!ReadConsoleOutputCharacterW(output, text, (uint)count, new Coord(), out received))
                return "";
            return new string(text, 0, (int)received).Replace('\0', ' ');
        }

        public void Stop() {
            if (process == IntPtr.Zero) return;
            TryAttach();
            // Never send an event to an inherited terminal or another session.
            if (attached && canSignal && Running) GenerateConsoleCtrlEvent(0, 0);
        }

        public bool IsEmpty {
            get {
                if (job == IntPtr.Zero) return true;
                Accounting stats;
                if (QueryInformationJobObject(job, 1, out stats, (uint)Marshal.SizeOf(typeof(Accounting)), IntPtr.Zero))
                    return stats.Active == 0;
                return !Running;
            }
        }

        public void Dispose() {
            if (output != null) { output.Dispose(); output = null; }
            if (attached) { FreeConsole(); attached = false; }
            if (job != IntPtr.Zero) { CloseHandle(job); job = IntPtr.Zero; }
            if (process != IntPtr.Zero) { CloseHandle(process); process = IntPtr.Zero; }
        }

        [StructLayout(LayoutKind.Sequential)] internal struct Coord { public short X,Y; }
        [StructLayout(LayoutKind.Sequential)] internal struct BufferInfo {
            public Coord Size,Cursor;
            public ushort Attributes;
            public short Left,Top,Right,Bottom;
            public Coord Max;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct Startup {
            public uint Size;
            public IntPtr Reserved,Desktop,Title;
            public uint X,Y,XSize,YSize,XChars,YChars,Fill,Flags;
            public ushort Show,ReservedCount;
            public IntPtr ReservedBytes,In,Out,Err;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct ProcInfo {
            public IntPtr Process,Thread;
            public uint Pid,Tid;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct BasicLimits {
            public long UserTime,JobTime;
            public uint Flags;
            public UIntPtr MinSet,MaxSet;
            public uint ActiveLimit;
            public UIntPtr Affinity;
            public uint Priority,Scheduling;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct JobLimits {
            public BasicLimits Basic;
            public ulong Reads,Writes,Other,BytesRead,BytesWritten,BytesOther;
            public UIntPtr ProcessLimit,JobLimit,PeakProcess,PeakJob;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct Accounting {
            public long User,Kernel,LastUser,LastKernel;
            public uint Faults,Total,Active,Terminated;
        }
        [DllImport(K)] static extern bool QueryInformationJobObject(IntPtr job, int type,
            out Accounting stats, uint size, IntPtr returned);
        const string K = "kernel32.dll";
        [DllImport(K, CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport(K, SetLastError=true)]
        static extern bool SetInformationJobObject(IntPtr h, int type, ref JobLimits limits, uint size);
        [DllImport(K, SetLastError=true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
        [DllImport(K, CharSet=CharSet.Unicode, SetLastError=true)]
        static extern bool CreateProcess(string exe, StringBuilder command, IntPtr procAttr, IntPtr threadAttr,
            bool inherit, uint flags, IntPtr env, string cwd, ref Startup startup, out ProcInfo result);
        [DllImport(K, SetLastError=true)] static extern uint ResumeThread(IntPtr thread);
        [DllImport(K)] static extern bool TerminateProcess(IntPtr proc, uint code);
        [DllImport(K)] static extern bool CloseHandle(IntPtr h);
        [DllImport(K)] static extern uint WaitForSingleObject(IntPtr h, uint timeout);
        [DllImport(K, SetLastError=true)] static extern bool AttachConsole(uint pid);
        [DllImport(K)] static extern bool FreeConsole();
        [DllImport(K)] static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
        [DllImport(K)] static extern bool GenerateConsoleCtrlEvent(uint evt, uint group);
        [DllImport(K, CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
                                               uint mode, uint attrs, IntPtr template);
        [DllImport(K)] static extern bool GetConsoleScreenBufferInfo(SafeFileHandle h, out BufferInfo bi);
        [DllImport(K, CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern bool ReadConsoleOutputCharacterW(SafeFileHandle h, [Out] char[] data, uint count, Coord start, out uint read);
    }
}
