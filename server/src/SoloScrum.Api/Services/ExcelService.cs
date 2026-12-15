using ClosedXML.Excel;
using SoloScrum.Domain.Common;

namespace SoloScrum.Api.Services;

/// <summary>One column of an exported table.</summary>
public sealed record Col(string Key, string Label, bool Numeric = false);

/// <summary>One sheet: a title, optional note above the header, columns and rows (values by column key).</summary>
public sealed record Sheet(string Title, IReadOnlyList<Col> Columns, IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, string? Note = null);

/// <summary>Excel workbooks like the previous version's: orange header, frozen header row, filter, widths from content.</summary>
public static class Excel
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static string SheetName(string title, HashSet<string> used)
    {
        var bad = new[] { '\\', '/', '?', '*', '[', ']', ':' };
        var cleaned = new string(title.Select(c => bad.Contains(c) ? ' ' : c).ToArray());
        var b = cleaned.Length > 28 ? cleaned[..28] : cleaned;
        b = b.Trim();
        if (b.Length == 0) b = "Sheet";
        var name = b;
        for (var i = 2; used.Contains(name.ToLowerInvariant()); i++) name = $"{(b.Length > 26 ? b[..26] : b)} {i}";
        used.Add(name.ToLowerInvariant());
        return name;
    }

    public static byte[] Build(IEnumerable<Sheet> sheets)
    {
        using var wb = new XLWorkbook();
        wb.Author = "Solo Scrum";
        var used = new HashSet<string>();
        foreach (var s in sheets)
        {
            var ws = wb.Worksheets.Add(SheetName(s.Title, used));
            var headerRow = 1;
            var cols = Math.Max(1, s.Columns.Count);
            if (s.Note != null)
            {
                ws.Cell(1, 1).Value = s.Note;
                ws.Range(1, 1, 1, cols).Merge();
                ws.Row(1).Style.Font.Italic = true;
                ws.Row(1).Style.Font.FontColor = XLColor.FromArgb(0x64, 0x74, 0x8B);
                ws.Row(1).Style.Alignment.WrapText = true;
                ws.Row(1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
                ws.Row(1).Height = Math.Min(120, 15 * Math.Ceiling(s.Note.Length / 110.0));
                headerRow = 2;
            }
            for (var i = 0; i < s.Columns.Count; i++)
            {
                var c = ws.Cell(headerRow, i + 1);
                c.Value = s.Columns[i].Label;
                c.Style.Font.Bold = true;
                c.Style.Font.FontColor = XLColor.White;
                c.Style.Fill.BackgroundColor = XLColor.FromArgb(0xEA, 0x58, 0x0C);
                c.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                c.Style.Alignment.WrapText = true;
            }
            var r = headerRow;
            foreach (var row in s.Rows)
            {
                r++;
                for (var i = 0; i < s.Columns.Count; i++)
                {
                    var col = s.Columns[i];
                    var cell = ws.Cell(r, i + 1);
                    SetValue(cell, row.TryGetValue(col.Key, out var v) ? v : null);
                    if (col.Numeric) cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                }
            }
            for (var i = 0; i < s.Columns.Count; i++)
            {
                var col = s.Columns[i];
                var longest = Math.Max(col.Label.Length, s.Rows.Take(300).Select(x => (x.TryGetValue(col.Key, out var v) ? Text(v) : "").Length).DefaultIfEmpty(0).Max());
                ws.Column(i + 1).Width = Math.Min(60, Math.Max(10, longest + 2));
            }
            ws.SheetView.FreezeRows(headerRow);
            if (s.Rows.Count > 0 && s.Columns.Count > 0) ws.Range(headerRow, 1, r, s.Columns.Count).SetAutoFilter();
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public static void SetValue(IXLCell cell, object? v)
    {
        switch (v)
        {
            case null: break;
            case string s: cell.Value = s; break;
            case bool b: cell.Value = b ? "Yes" : "No"; break;
            case int i: cell.Value = i; break;
            case long l: cell.Value = l; break;
            case double d: cell.Value = d; break;
            case decimal m: cell.Value = m; break;
            case DateTime dt: cell.Value = dt; cell.Style.DateFormat.Format = dt.TimeOfDay == TimeSpan.Zero ? "yyyy-mm-dd" : "yyyy-mm-dd hh:mm"; break;
            default: cell.Value = v.ToString(); break;
        }
    }

    private static string Text(object? v) => v switch
    {
        null => "",
        DateTime d => Dates.ToIso(d),
        _ => v.ToString() ?? "",
    };

    /// <summary>Plain text of a cell: numbers as written (6, 1.5), dates as YYYY-MM-DD, formulas by their last result.</summary>
    public static string CellText(IXLCell cell)
    {
        var v = cell.CachedValue;
        if (v.IsBlank) return "";
        if (v.IsNumber) return v.GetNumber().ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        if (v.IsDateTime) return Dates.ToIso(v.GetDateTime());
        if (v.IsBoolean) return v.GetBoolean() ? "TRUE" : "FALSE";
        if (v.IsTimeSpan) return v.GetTimeSpan().ToString();
        if (v.IsError) return "";
        return v.GetText();
    }

    /// <summary>The first sheet as headings (row 1) and non-empty rows keyed by heading. Throws when the file is not a workbook.</summary>
    public static (List<string> Headers, List<IReadOnlyDictionary<string, string>> Rows) ReadFirstSheet(Stream data)
    {
        using var wb = new XLWorkbook(data);
        var ws = wb.Worksheets.FirstOrDefault();
        if (ws is null) return ([], []);
        var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
        var headers = new List<string>();
        for (var c = 1; c <= lastCol; c++) headers.Add(CellText(ws.Cell(1, c)).Trim());
        var rows = new List<IReadOnlyDictionary<string, string>>();
        for (var r = 2; r <= lastRow; r++)
        {
            var rec = new Dictionary<string, string>();
            var any = false;
            for (var c = 1; c <= lastCol; c++)
            {
                var v = CellText(ws.Cell(r, c)).Trim();
                var h = headers[c - 1];
                if (h.Length > 0) rec[h] = v;
                if (v.Length > 0) any = true;
            }
            if (any) rows.Add(rec);
        }
        return (headers, rows);
    }

    private const int GridMaxRows = 3000;
    private const int GridMaxCols = 120;

    /// <summary>Cell text for grids, as the previous version read it: numbers like JavaScript, dates as yyyy-mm-dd, errors as "#REF!".</summary>
    public static string GridText(IXLCell cell)
    {
        var v = cell.CachedValue;
        if (v.IsBlank) return "";
        if (v.IsNumber) return Num.JsString(v.GetNumber());
        if (v.IsDateTime) return Dates.ToIso(v.GetDateTime());
        if (v.IsBoolean) return v.GetBoolean() ? "true" : "false";
        if (v.IsError) return v.GetError() switch
        {
            XLError.CellReference => "#REF!", XLError.DivisionByZero => "#DIV/0!", XLError.IncompatibleValue => "#VALUE!", XLError.NameNotRecognized => "#NAME?",
            XLError.NoValueAvailable => "#N/A", XLError.NumberInvalid => "#NUM!", XLError.NullValue => "#NULL!", _ => "#ERROR!",
        };
        if (v.IsTimeSpan) return v.GetTimeSpan().ToString();
        return v.GetText();
    }

    /// <summary>Every worksheet as a grid of text (at most 3000 rows and 120 columns each). Throws when the file is not a workbook.</summary>
    public static List<(string Sheet, string[][] Grid)> ReadGrids(Stream data)
    {
        using var wb = new XLWorkbook(data);
        var result = new List<(string, string[][])>();
        foreach (var ws in wb.Worksheets)
        {
            var lastRow = Math.Min(ws.LastRowUsed()?.RowNumber() ?? 0, GridMaxRows);
            var grid = new string[lastRow][];
            for (var r = 1; r <= lastRow; r++)
            {
                var row = ws.Row(r);
                var lastCol = Math.Min(row.LastCellUsed()?.Address.ColumnNumber ?? 0, GridMaxCols);
                var cells = new string[lastCol];
                for (var c = 1; c <= lastCol; c++) cells[c - 1] = GridText(row.Cell(c));
                grid[r - 1] = cells;
            }
            result.Add((ws.Name, grid));
        }
        return result;
    }

    /// <summary>"solo-scrum-{name}-{today}.xlsx", as the previous version named downloads.</summary>
    public static string FileName(string name) => $"solo-scrum-{name}-{Dates.ToIso(Dates.TodayUtc())}.xlsx";
}
