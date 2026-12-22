using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml;
using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Shared.UI.Services;

/// <summary>
/// Builds a small .xlsx file (one sheet) from a report, with no extra package. Text is written as plain strings, never as
/// formulas, so a name that starts with "=" is shown as text. Numbers are real numbers with a number format.
/// </summary>
internal static class ReportWorkbook
{
    // Style numbers in styles.xml (cellXfs): see Styles().
    private const int Normal = 0;
    private const int Bold = 1;
    private const int Money = 2;
    private const int MoneyBold = 3;
    private const int Count = 4;
    private const int CountBold = 5;
    private const int Percent = 6;
    private const int PercentBold = 7;

    public static byte[] Build(ReportDto report)
    {
        using var stream = new MemoryStream();

        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", ContentTypes());
            Add(zip, "_rels/.rels", RootRels());
            Add(zip, "xl/workbook.xml", Workbook());
            Add(zip, "xl/_rels/workbook.xml.rels", WorkbookRels());
            Add(zip, "xl/styles.xml", Styles(report.DecimalPlaces));
            Add(zip, "xl/worksheets/sheet1.xml", Sheet(report));
        }

        return stream.ToArray();
    }

    private static void Add(ZipArchive zip, string path, string xml)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = entry.Open();
        var bytes = new UTF8Encoding(false).GetBytes(xml);
        writer.Write(bytes, 0, bytes.Length);
    }

    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";

    private static string ContentTypes() => Header +
        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
        "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
        "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
        "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
        "</Types>";

    private static string RootRels() => Header +
        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
        "</Relationships>";

    private static string Workbook() => Header +
        "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
        "<sheets><sheet name=\"Report\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>";

    private static string WorkbookRels() => Header +
        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
        "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
        "</Relationships>";

    private static string Styles(int places)
    {
        var money = places <= 0 ? "#,##0" : "#,##0." + new string('0', places);

        return Header +
            "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<numFmts count=\"2\">" +
            $"<numFmt numFmtId=\"164\" formatCode=\"{money}\"/>" +
            "<numFmt numFmtId=\"165\" formatCode=\"0.0&quot;%&quot;\"/>" +
            "</numFmts>" +
            "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
            "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>" +
            "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"8\">" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"164\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"3\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"3\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"165\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"165\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\"/>" +
            "</cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
            "</styleSheet>";
    }

    private static string Sheet(ReportDto report)
    {
        var xml = new StringBuilder(Header);
        xml.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");

        xml.Append("<cols>");
        for (var c = 0; c < report.Columns.Count; c++)
        {
            var width = c == 0 ? 36 : 18;
            xml.Append(CultureInfo.InvariantCulture, $"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{width}\" customWidth=\"1\"/>");
        }

        xml.Append("</cols><sheetData>");

        var row = 1;
        TextRow(xml, row++, report.Title, Bold);
        TextRow(xml, row++, $"{report.Scope} | {report.From:dd MMM yyyy} to {report.To:dd MMM yyyy} | {report.Currency}", Normal);
        row++;

        // Header row.
        xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{row}\">");
        for (var c = 0; c < report.Columns.Count; c++)
        {
            TextCell(xml, c, row, report.Columns[c].Header, Bold);
        }

        xml.Append("</row>");
        row++;

        foreach (var data in report.Rows)
        {
            DataRow(xml, report, data, row++, bold: false);
        }

        if (report.Totals is { } totals)
        {
            DataRow(xml, report, totals, row++, bold: true);
        }

        row++;
        var check = report.Check;
        TextRow(xml, row++, check.Matches
            ? $"Checked: {check.Label} ({check.InvoiceValue.ToString("N" + Math.Max(0, report.DecimalPlaces), CultureInfo.InvariantCulture)})."
            : $"DIFFERENCE: {check.Label}. Report {check.ReportValue.ToString("N" + Math.Max(0, report.DecimalPlaces), CultureInfo.InvariantCulture)}, invoices {check.InvoiceValue.ToString("N" + Math.Max(0, report.DecimalPlaces), CultureInfo.InvariantCulture)}.", Normal);

        foreach (var note in report.Notes)
        {
            TextRow(xml, row++, note, Normal);
        }

        xml.Append("</sheetData></worksheet>");
        return xml.ToString();
    }

    private static void DataRow(StringBuilder xml, ReportDto report, ReportRowDto data, int row, bool bold)
    {
        xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{row}\">");

        for (var c = 0; c < data.Cells.Count && c < report.Columns.Count; c++)
        {
            var cell = data.Cells[c];

            if (cell.Number is { } number)
            {
                NumberCell(xml, c, row, number, StyleOf(report.Columns[c].Format, bold));
            }
            else if (!string.IsNullOrEmpty(cell.Text))
            {
                TextCell(xml, c, row, cell.Text, bold ? Bold : Normal);
            }
        }

        xml.Append("</row>");
    }

    private static int StyleOf(string format, bool bold) => format switch
    {
        "money" => bold ? MoneyBold : Money,
        "count" => bold ? CountBold : Count,
        "percent" => bold ? PercentBold : Percent,
        _ => bold ? Bold : Normal,
    };

    private static void TextRow(StringBuilder xml, int row, string text, int style)
    {
        xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{row}\">");
        TextCell(xml, 0, row, text, style);
        xml.Append("</row>");
    }

    private static void TextCell(StringBuilder xml, int column, int row, string text, int style) =>
        xml.Append(CultureInfo.InvariantCulture,
            $"<c r=\"{ColumnName(column)}{row}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(text)}</t></is></c>");

    private static void NumberCell(StringBuilder xml, int column, int row, decimal value, int style) =>
        xml.Append(CultureInfo.InvariantCulture,
            $"<c r=\"{ColumnName(column)}{row}\" s=\"{style}\"><v>{value.ToString(CultureInfo.InvariantCulture)}</v></c>");

    private static string ColumnName(int index)
    {
        var name = string.Empty;

        for (var n = index + 1; n > 0; n = (n - 1) / 26)
        {
            name = (char)('A' + (n - 1) % 26) + name;
        }

        return name;
    }

    /// <summary>Removes characters that are not allowed in XML and escapes the rest.</summary>
    private static string Escape(string text)
    {
        var clean = new StringBuilder(text.Length);

        foreach (var ch in text)
        {
            if (XmlConvert.IsXmlChar(ch) || char.IsSurrogate(ch))
            {
                clean.Append(ch);
            }
        }

        return SecurityElement.Escape(clean.ToString()) ?? string.Empty;
    }
}
