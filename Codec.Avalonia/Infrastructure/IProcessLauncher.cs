using System.Diagnostics;

namespace Codec.Infrastructure;

public interface IProcessLauncher
{
    void Start(ProcessStartInfo startInfo);

    bool IsRunning(string processName);
}

public sealed class SystemProcessLauncher : IProcessLauncher
{
    public void Start(ProcessStartInfo startInfo) => Process.Start(startInfo);

    public bool IsRunning(string processName) => Process.GetProcessesByName(processName).Length > 0;
}
