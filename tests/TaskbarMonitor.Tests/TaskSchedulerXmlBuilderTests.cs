using System.Xml.Linq;
using TaskbarMonitor.Core.Logic;
using Xunit;

namespace TaskbarMonitor.Tests;

public sealed class TaskSchedulerXmlBuilderTests
{
    [Fact]
    public void BuildLogonTaskXml_GeneratesValidXmlWithHighestAvailableAndEscaping()
    {
        string exePath = @"C:\Program Files\Taskbar & Monitor\TaskbarMonitor.exe";
        string sid = "S-1-5-21-1000-2000-3000-1001";

        string xml = TaskSchedulerXmlBuilder.BuildLogonTaskXml(exePath, sid);
        XDocument doc = XDocument.Parse(xml);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        Assert.Equal("HighestAvailable", doc.Descendants(ns + "RunLevel").Single().Value);
        Assert.Equal("PT0S", doc.Descendants(ns + "ExecutionTimeLimit").Single().Value);
        Assert.Equal("false", doc.Descendants(ns + "DisallowStartIfOnBatteries").Single().Value);
        Assert.Equal("false", doc.Descendants(ns + "StopIfGoingOnBatteries").Single().Value);
        Assert.Equal(exePath, doc.Descendants(ns + "Command").Single().Value);
        Assert.Equal(@"C:\Program Files\Taskbar & Monitor", doc.Descendants(ns + "WorkingDirectory").Single().Value);
        Assert.Equal(sid, doc.Descendants(ns + "Principal").Single().Element(ns + "UserId")?.Value);
    }
}
