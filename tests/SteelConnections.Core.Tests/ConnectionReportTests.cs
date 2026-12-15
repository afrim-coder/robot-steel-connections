using System;
using System.IO;
using System.Linq;
using PdfSharp.Pdf.IO;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Reporting;
using Xunit;

namespace SteelConnections.Core.Tests;

public class ConnectionReportTests
{
    [Theory]
    [InlineData("Cap plate", 1, false)]
    [InlineData("Cap plate", 60, true)]   // many combinations, and a geometry that fails
    [InlineData("Column base plate", 1, false)]
    public void Writes_a_report(string type, int combinations, bool edited)
    {
        var joint = type == "Cap plate" ? ConnectionTypeTests.Node22(combinations) : ConnectionTypeTests.Node21();
        var c = ConnectionTypes.All.Single(t => t.Name == type).TryCreate(joint, out _)!;
        var design = c.Design(NationalAnnex.Netherlands);
        if (edited) design = c.Verify((CapPlateGeometry)design.Geometry with { G = 170, Stiffeners = null }, NationalAnnex.Netherlands);

        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"{type}-{combinations}.pdf");
        ConnectionReport.Save(path, design, new ReportInfo("Test project", @"C:\models\test.rtd", joint.Node, new DateTime(2026, 12, 15, 14, 0, 0),
            "40.0", "test", "tester", edited, edited ? new[] { "The results are out of date." } : Array.Empty<string>()));

        Assert.True(new FileInfo(path).Length > 20_000);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.InRange(pdf.PageCount, 4, 12);
    }
}
