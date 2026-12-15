using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using SoloScrum.Api.Services;
using SoloScrum.Domain.Utilization;

namespace SoloScrum.Api.Controllers;

public sealed partial class ExportController
{
    [HttpGet("utilization")]
    public async Task<IActionResult> UtilizationExport([FromQuery] string? month, [FromQuery] string? squad, [FromQuery] string? department)
    {
        await current.RequireViewAsync("utilization.view");
        var data = await services.GetRequiredService<UtilizationService>().LoadMonthAsync(month ?? "", squad);
        if (data is null) return BadRequest(new { error = "Choose a month." });
        return File(UtilizationWorkbook.Build(data, UtilizationController.Department(department)), $"utilization-{data.Month}");
    }
}

/// <summary>
/// The department's monthly utilization workbook, in the layout of ACT's "Utilization Report": a Setup sheet and a
/// Utilization_Breakdown sheet (employee details, then R&amp;D / Add-On / Support under each product, then Misc., then
/// utilized and un-utilized days, with a Total row). Totals are Excel formulas so the sheet can be edited.
/// </summary>
public static class UtilizationWorkbook
{
    private static readonly XLColor Orange = XLColor.FromHtml("#EA580C");
    private static readonly XLColor Light = XLColor.FromHtml("#FFEDD5");
    private static readonly XLColor Grey = XLColor.FromHtml("#F1F5F9");
    private static readonly XLColor Line = XLColor.FromHtml("#CBD5E1");

    private static void Border(IXLCell c)
    {
        c.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        c.Style.Border.OutsideBorderColor = Line;
    }

    /// <summary>"2026-11" → "Nov-26", as in the workbook's Setup sheet.</summary>
    public static string MonthLabel(string month)
    {
        var y = int.Parse(month[..4]);
        var m = int.Parse(month[5..7]);
        return $"{new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }[m - 1]}-{y.ToString()[2..]}";
    }

    public static byte[] Build(UtilizationMonth data, string department)
    {
        using var wb = new XLWorkbook();
        wb.Properties.Author = "Solo Scrum";

        // ---- Setup
        var setup = wb.AddWorksheet("Setup");
        var setupRows = new (string, object)[]
        {
            ("Department", department), ("Month", MonthLabel(data.Month)), ("Monthly Days", data.Info.MonthlyDays),
            ("No. Day offs", data.Info.DaysOff), ("No. Holidays", data.Info.Holidays), ("Working Days", data.Info.WorkingDays),
        };
        for (var i = 0; i < setupRows.Length; i++)
        {
            var (k, v) = setupRows[i];
            var a = setup.Cell(i + 1, 1);
            var b = setup.Cell(i + 1, 2);
            a.Value = k;
            b.Value = v is int n ? n : XLCellValue.FromObject(v);
            a.Style.Font.Bold = true;
            a.Style.Fill.BackgroundColor = Light;
            Border(a);
            Border(b);
        }
        // Working days follow the other cells, as in the workbook
        setup.Cell("B6").FormulaA1 = "B3-B4-B5";
        setup.Column(1).Width = 16;
        setup.Column(2).Width = 24;

        // ---- Utilization_Breakdown
        var ws = wb.AddWorksheet("Utilization_Breakdown");
        string[] fixedCols = ["Code", "Name", "Property", "Team", "Hiring Date"];
        var productStart = fixedCols.Length + 2;
        var groups = data.Products.Select((p, i) => (Id: (string?)p.Id, p.Name, Col: productStart + i * 4)).ToList();
        var miscCol = productStart + data.Products.Count * 4;
        var utilizedCol = miscCol + 4;
        var unutilizedCol = utilizedCol + 1;
        var lastCol = unutilizedCol;
        const int firstData = 3;
        var lastData = firstData + data.Members.Count - 1;
        var totalRow = lastData + 1;
        static string L(int c) => XLHelper.GetColumnLetterFromNumber(c);

        var headed = new List<IXLCell>();
        IXLCell H(int r, int c, string v) { var x = ws.Cell(r, c); x.Value = v; headed.Add(x); return x; }
        H(1, 1, "Employees Master Data");
        ws.Range(1, 1, 1, fixedCols.Length).Merge();
        for (var i = 0; i < fixedCols.Length; i++) H(2, i + 1, fixedCols[i]);
        foreach (var g in groups)
        {
            H(1, g.Col, g.Name);
            ws.Range(1, g.Col, 1, g.Col + 2).Merge();
            for (var i = 0; i < 3; i++) H(2, g.Col + i, UtilizationRules.WorkTypes[i].Label);
            headed.Add(ws.Cell(1, g.Col + 1)); headed.Add(ws.Cell(1, g.Col + 2));
        }
        H(1, miscCol, "Misc.");
        ws.Range(1, miscCol, 1, miscCol + 2).Merge();
        headed.Add(ws.Cell(1, miscCol + 1)); headed.Add(ws.Cell(1, miscCol + 2));
        for (var i = 0; i < 3; i++) H(2, miscCol + i, UtilizationRules.MiscKinds[i].Label);
        H(1, utilizedCol, "Total");
        ws.Range(1, utilizedCol, 1, unutilizedCol).Merge();
        headed.Add(ws.Cell(1, unutilizedCol));
        H(2, utilizedCol, "Utilized Days");
        H(2, unutilizedCol, "Un-Utilized Days");
        for (var c = 2; c <= fixedCols.Length; c++) headed.Add(ws.Cell(1, c));
        foreach (var cell in headed)
        {
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = Orange;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Alignment.WrapText = true;
            Border(cell);
        }
        ws.Row(2).Height = 30;

        var rowOf = data.Summary.Rows.ToDictionary(r => r.MemberId);
        var dayCols = groups.SelectMany(g => new[] { g.Col, g.Col + 1, g.Col + 2 }).Concat([miscCol, miscCol + 1, miscCol + 2]).ToList();
        for (var i = 0; i < data.Members.Count; i++)
        {
            var m = data.Members[i];
            var r = rowOf[m.Id];
            var n = firstData + i;
            if (m.EmployeeCode.Length > 0) ws.Cell(n, 1).Value = m.EmployeeCode;
            ws.Cell(n, 2).Value = m.Name;
            if (m.Company.Length > 0) ws.Cell(n, 3).Value = m.Company;
            if (m.Team.Length > 0) ws.Cell(n, 4).Value = m.Team;
            if (m.HiringDate is { } hd)
            {
                ws.Cell(n, 5).Value = hd;
                ws.Cell(n, 5).Style.NumberFormat.Format = "d-mmm-yyyy";
            }
            foreach (var g in groups)
                for (var j = 0; j < 3; j++)
                    if (r.Days.GetValueOrDefault(UtilizationRules.CellKey(g.Id, UtilizationRules.WorkTypes[j].Kind)) is var v && v != 0) ws.Cell(n, g.Col + j).Value = v;
            for (var j = 0; j < 3; j++)
                if (r.Days.GetValueOrDefault(UtilizationRules.CellKey(null, UtilizationRules.MiscKinds[j].Kind)) is var v && v != 0) ws.Cell(n, miscCol + j).Value = v;
            ws.Cell(n, utilizedCol).FormulaA1 = $"SUM({L(productStart)}{n}:{L(miscCol + 2)}{n})";
            ws.Cell(n, unutilizedCol).FormulaA1 = $"MAX(0,Setup!$B$6-{L(utilizedCol)}{n})";
            foreach (var c in dayCols.Append(utilizedCol).Append(unutilizedCol))
            {
                ws.Cell(n, c).Style.NumberFormat.Format = "0.##";
                Border(ws.Cell(n, c));
            }
            for (var c = 1; c <= fixedCols.Length; c++) Border(ws.Cell(n, c));
            if (i % 2 == 1) for (var c = 1; c <= lastCol; c++) ws.Cell(n, c).Style.Fill.BackgroundColor = Grey;
        }

        // Total row
        ws.Cell(totalRow, 1).Value = "Total";
        if (data.Members.Count > 0)
        {
            foreach (var c in dayCols.Append(utilizedCol).Append(unutilizedCol))
            {
                ws.Cell(totalRow, c).FormulaA1 = $"SUM({L(c)}{firstData}:{L(c)}{lastData})";
                ws.Cell(totalRow, c).Style.NumberFormat.Format = "0.##";
            }
        }
        for (var c = 1; c <= lastCol; c++)
        {
            var cell = ws.Cell(totalRow, c);
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = Light;
            Border(cell);
        }

        // Widths and frozen panes
        double[] widths = [10, 32, 18, 16, 13];
        for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        ws.Column(fixedCols.Length + 1).Width = 2;
        foreach (var g in groups)
        {
            for (var j = 0; j < 3; j++) ws.Column(g.Col + j).Width = 9;
            ws.Column(g.Col + 3).Width = 2;
        }
        for (var j = 0; j < 3; j++) ws.Column(miscCol + j).Width = 9;
        ws.Column(miscCol + 3).Width = 2;
        ws.Column(utilizedCol).Width = 11;
        ws.Column(unutilizedCol).Width = 12;
        ws.SheetView.Freeze(2, 2);

        using var ms = new MemoryStream();
        // Cached results next to the formulas, so viewers that do not recalculate still show the numbers.
        wb.SaveAs(ms, new SaveOptions { EvaluateFormulasBeforeSaving = true });
        return ms.ToArray();
    }
}
