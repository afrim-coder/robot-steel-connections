using System;
using System.IO;
using PdfSharp.Pdf.IO;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Sections;
using SteelConnections.Reporting;
using Xunit;

namespace SteelConnections.Core.Tests;

public class CapPlateReportTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(60, true)]   // many combinations, and a geometry that fails
    public void Writes_a_report_for_node_22(int combinations, bool edited)
    {
        var members = new CapPlateMembers(new("HEA 200", 190, 200, 6.5, 10, 18), SteelGrade.S355, new RhsSection("SHS 100x100x12.5", 100, 100, 12.5), SteelGrade.S355);
        var forces = new CapPlateForces[combinations];
        for (int i = 0; i < combinations; i++)
            forces[i] = new($"{i + 2}: ULS 1.35 DL1", -488.43e3 * (1 - i * 0.01), 2.22e3, 0, 6.661e6, 4e3, 182.469e6, VBeam: 278.207e3);
        var design = CapPlateDesigner.Design(members, forces, NationalAnnex.Netherlands);
        if (edited) design = CapPlateDesigner.Verify(members, design.Geometry with { G = 170, Stiffeners = null }, forces, NationalAnnex.Netherlands);

        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"node22-{combinations}.pdf");
        CapPlateReport.Save(path, design, forces, new ReportInfo("Test project", @"C:\models\test.rtd", 22, "20, 21", 11, new DateTime(2026, 12, 15, 14, 0, 0),
            "40.0", "test", "tester", edited, edited ? new[] { "The results are out of date." } : Array.Empty<string>()));

        Assert.True(new FileInfo(path).Length > 20_000);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.InRange(pdf.PageCount, 4, 12);
    }
}
