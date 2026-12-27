using System.Runtime.InteropServices;

namespace Codec.Host;

/// <summary>
/// How much of the computer the work may take. Work somebody waits for gets what it can use. All other work gets
/// what is left over: idle priority, efficiency mode and the last place at the disk, so neither a game nor the start
/// of Windows gets slower.
/// </summary>
internal sealed class Pace
{
    private const uint BelowNormal = 0x4000;
    private const uint Idle = 0x40;
    private const int PowerThrottling = 4;
    private const int IoPriority = 33;

    private readonly object _gate = new();
    private int _awaited;

    public void Begin(bool isAwaited)
    {
        lock (_gate)
        {
            if (isAwaited)
                _awaited++;
            Apply();
        }
    }

    public void End(bool isAwaited)
    {
        if (!isAwaited)
            return;
        lock (_gate)
        {
            _awaited--;
            Apply();
        }
    }

    private void Apply()
    {
        bool isQuiet = _awaited == 0;
        nint process = GetCurrentProcess();
        SetPriorityClass(process, isQuiet ? Idle : BelowNormal);
        var throttling = new Throttling { Version = 1, ControlMask = 1, StateMask = isQuiet ? 1u : 0u };
        SetProcessInformation(process, PowerThrottling, ref throttling, Marshal.SizeOf<Throttling>());
        int disk = isQuiet ? 0 : 2;
        NtSetInformationProcess(process, IoPriority, ref disk, sizeof(int));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Throttling
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool SetPriorityClass(nint process, uint priority);

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessInformation(nint process, int kind, ref Throttling value, int size);

    [DllImport("ntdll.dll")]
    private static extern int NtSetInformationProcess(nint process, int kind, ref int value, int size);
}
