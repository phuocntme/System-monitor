using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using TaskbarMonitor.Core.Logic;

namespace TaskbarMonitor.Services;

internal sealed class AutoStartService
{
    public const string TaskName = "TaskbarMonitor";

    public bool IsEnabled()
    {
        try
        {
            (int exitCode, _) = RunSchtasks($"/Query /TN \"{TaskName}\"");
            return exitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public (bool Success, string? ErrorMessage) SetEnabled(bool enable)
    {
        if (!enable)
        {
            try
            {
                (int exitCode, string output) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
                if (exitCode == 0 || !IsEnabled())
                {
                    return (true, null);
                }

                return (false, string.IsNullOrWhiteSpace(output) ? "Failed to remove scheduled startup task." : output.Trim());
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return (false, "Unable to locate executable path.");
        }

        string? userSid = WindowsIdentity.GetCurrent().User?.Value;
        if (string.IsNullOrWhiteSpace(userSid))
        {
            return (false, "Unable to resolve current Windows user SID.");
        }

        string tempXmlPath = Path.Combine(Path.GetTempPath(), $"TaskbarMonitor_Task_{Guid.NewGuid():N}.xml");
        try
        {
            string xml = TaskSchedulerXmlBuilder.BuildLogonTaskXml(exePath, userSid);
            File.WriteAllText(tempXmlPath, xml, Encoding.Unicode);

            (int exitCode, string output) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXmlPath}\" /F");
            return exitCode == 0
                ? (true, null)
                : (false, string.IsNullOrWhiteSpace(output) ? $"schtasks exited with code {exitCode}." : output.Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            try
            {
                if (File.Exists(tempXmlPath))
                {
                    File.Delete(tempXmlPath);
                }
            }
            catch
            {
                // Ignore temp cleanup failures.
            }
        }
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = arguments,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using Process process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start schtasks.exe.");

        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(5000);

        string combined = string.IsNullOrWhiteSpace(stderr) ? stdout : $"{stdout}\n{stderr}";
        return (process.ExitCode, combined);
    }
}
