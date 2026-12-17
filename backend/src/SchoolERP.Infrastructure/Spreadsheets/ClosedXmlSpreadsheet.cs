using ClosedXML.Excel;
using SchoolERP.Application.People;

namespace SchoolERP.Infrastructure.Spreadsheets;

public sealed class ClosedXmlSpreadsheet : ISpreadsheet
{
    public IReadOnlyList<(int Row, Dictionary<string, string> Cells)> Read(Stream xlsx, int maxRows)
    {
        using var wb = new XLWorkbook(xlsx);
        var ws = wb.Worksheets.First();
        var used = ws.RangeUsed();
        if (used is null) return [];

        var headerRow = used.FirstRow();
        var headers = headerRow.Cells().Select(c => (Col: c.Address.ColumnNumber, Name: c.GetString().Trim().TrimEnd('*').Trim()))
            .Where(h => h.Name != "").ToList();

        var result = new List<(int, Dictionary<string, string>)>();
        foreach (var row in used.RowsUsed().Skip(1))
        {
            var cells = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (col, name) in headers)
            {
                var cell = row.WorksheetRow().Cell(col);
                cells[name] = cell.DataType switch
                {
                    XLDataType.DateTime => cell.GetDateTime().ToString("yyyy-MM-dd"),
                    XLDataType.Number => cell.GetDouble() % 1 == 0 ? ((long)cell.GetDouble()).ToString() : cell.GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture),
                    _ => cell.GetString()
                };
            }
            if (cells.Values.All(string.IsNullOrWhiteSpace)) continue;
            result.Add((row.WorksheetRow().RowNumber(), cells));
            if (result.Count >= maxRows) break;
        }
        return result;
    }

    public byte[] Write(IReadOnlyList<Sheet> sheets)
    {
        using var wb = new XLWorkbook();
        foreach (var sheet in sheets)
        {
            var ws = wb.Worksheets.Add(sheet.Name);
            for (var i = 0; i < sheet.Headers.Count; i++)
            {
                var h = ws.Cell(1, i + 1);
                h.Value = sheet.Headers[i];
                h.Style.Font.Bold = true;
                h.Style.Fill.BackgroundColor = XLColor.FromHtml("#DBEAFE");
            }
            for (var r = 0; r < sheet.Rows.Count; r++)
                for (var c = 0; c < sheet.Rows[r].Count; c++)
                {
                    var cell = ws.Cell(r + 2, c + 1);
                    switch (sheet.Rows[r][c])
                    {
                        case null: break;
                        case DateOnly d: cell.Value = d.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "dd-mm-yyyy"; break;
                        case int n: cell.Value = n; break;
                        case long n: cell.Value = n; break;
                        case decimal n: cell.Value = n; break;
                        // Text stays text: mobile numbers and admission numbers must not become numbers or formulas.
                        case var v: cell.SetValue(Sanitize(v.ToString() ?? "")); break;
                    }
                }
            ws.SheetView.FreezeRows(1);
            ws.Columns().AdjustToContents(1, Math.Min(sheet.Rows.Count + 1, 200));
            if (sheet.Notes is { Count: > 0 })
            {
                var notes = wb.Worksheets.Add($"{sheet.Name} - help");
                for (var i = 0; i < sheet.Notes.Count; i++) notes.Cell(i + 1, 1).Value = sheet.Notes[i];
                notes.Column(1).Width = 120;
            }
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Prevents CSV/Excel formula injection when exported data is opened elsewhere.</summary>
    private static string Sanitize(string v) => v.Length > 0 && v[0] is '=' or '+' or '-' or '@' && !v.All(ch => char.IsDigit(ch) || ch is '+' or '-') ? "'" + v : v;
}
