// Services/UserManagement/UserBulkExcel.cs
// User Setup - Excel bulk entry: builds the .xlsx template and reads an uploaded .xlsx back.
// Plain OpenXML (System.IO.Compression + XLinq), no NuGet package: the project's EPPlus 8 needs a licence
// choice first (see DispatchReportCsv.cs), and the template only needs text cells + drop-down lists.
//
// Template:  sheet "Users"        - header row + 1000 empty rows; every column is Text format (a mobile number keeps
//                                   its leading 0, a numeric staff id is not turned into 1.2E+5);
//                                   Role / Business Center / Company / Department / Designation have drop-downs.
//            sheet "Lists"        - the valid values (the same lists the User Setup form shows to this user).
//            sheet "Instructions" - how to fill the file.
// Reader:    first sheet named "Users" (else the first sheet); the columns are found by their header text, so a
//            moved column still works. Shared strings, inline strings, numbers and formulas (cached value) are read.
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace AlphaCare.Services
{
    public static class UserBulkExcel
    {
        public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        // column key -> header text (the * marks a required column, as on the form)
        public static readonly (string Key, string Header, double Width)[] Columns =
        {
            ("staffid",     "Staff ID *",        14),
            ("name",        "Name *",            30),
            ("mobile",      "Mobile",            16),
            ("email",       "Email",             30),
            ("role",        "Role *",            24),
            ("center",      "Business Center *", 30),
            ("company",     "Company *",         30),
            ("department",  "Department *",      30),
            ("designation", "Designation *",     30),
        };

        public const int TemplateRows = 1000;

        // =========================================================================================================
        // TEMPLATE
        // =========================================================================================================
        public static byte[] BuildTemplate(List<string> roles, List<string> centers, List<string> companies,
                                           List<string> departments, List<string> designations)
        {
            var lists = new[] { roles, centers, companies, departments, designations };
            string[] listHeaders = { "Role", "Business Center", "Company", "Department", "Designation" };

            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                Add(zip, "[Content_Types].xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                    "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                    "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                    "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                    "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                    "<Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                    "<Override PartName=\"/xl/worksheets/sheet3.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                    "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
                    "</Types>");

                Add(zip, "_rels/.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                    "</Relationships>");

                Add(zip, "xl/workbook.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                    "<sheets>" +
                    "<sheet name=\"Users\" sheetId=\"1\" r:id=\"rId1\"/>" +
                    "<sheet name=\"Lists\" sheetId=\"2\" r:id=\"rId2\"/>" +
                    "<sheet name=\"Instructions\" sheetId=\"3\" r:id=\"rId3\"/>" +
                    "</sheets></workbook>");

                Add(zip, "xl/_rels/workbook.xml.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                    "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet2.xml\"/>" +
                    "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet3.xml\"/>" +
                    "<Relationship Id=\"rId4\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
                    "</Relationships>");

                // styles: 0 default, 1 header (bold white on blue), 2 text (@), 3 bold
                Add(zip, "xl/styles.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                    "<fonts count=\"3\">" +
                    "<font><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" +
                    "<font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" +
                    "<font><b/><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" +
                    "</fonts>" +
                    "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
                    "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF1F4E79\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
                    "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
                    "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                    "<cellXfs count=\"4\">" +
                    "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                    "<xf numFmtId=\"49\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\"/>" +
                    "<xf numFmtId=\"49\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
                    "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
                    "</cellXfs>" +
                    "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
                    "</styleSheet>");

                Add(zip, "xl/worksheets/sheet1.xml", UsersSheet(lists));
                Add(zip, "xl/worksheets/sheet2.xml", ListsSheet(listHeaders, lists));
                Add(zip, "xl/worksheets/sheet3.xml", InstructionsSheet());
            }
            return ms.ToArray();
        }

        private static string UsersSheet(List<string>[] lists)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            sb.Append("<sheetViews><sheetView tabSelected=\"1\" workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
            sb.Append("<cols>");
            for (int c = 0; c < Columns.Length; c++)
                sb.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{Columns[c].Width.ToString(CultureInfo.InvariantCulture)}\" style=\"2\" customWidth=\"1\"/>");
            sb.Append("</cols><sheetData><row r=\"1\">");
            for (int c = 0; c < Columns.Length; c++)
                sb.Append(Cell(Col(c) + "1", Columns[c].Header, 1));
            sb.Append("</row></sheetData>");

            // drop-downs (warning style: a value not in the list is still allowed, the upload then reports it)
            var dv = new StringBuilder();
            int count = 0;
            for (int i = 0; i < lists.Length; i++)
            {
                if (lists[i].Count == 0) continue;
                string target = Col(4 + i);                  // E..I
                string source = Col(i);                      // Lists!A..E
                dv.Append($"<dataValidation type=\"list\" errorStyle=\"warning\" allowBlank=\"1\" showErrorMessage=\"1\" " +
                          $"errorTitle=\"Not in the list\" error=\"Choose a value from the list (sheet Lists).\" sqref=\"{target}2:{target}{TemplateRows + 1}\">" +
                          $"<formula1>Lists!${source}$2:${source}${lists[i].Count + 1}</formula1></dataValidation>");
                count++;
            }
            if (count > 0) sb.Append($"<dataValidations count=\"{count}\">").Append(dv).Append("</dataValidations>");
            sb.Append("</worksheet>");
            return sb.ToString();
        }

        private static string ListsSheet(string[] headers, List<string>[] lists)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><cols>");
            for (int c = 0; c < headers.Length; c++) sb.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"36\" customWidth=\"1\"/>");
            sb.Append("</cols><sheetData><row r=\"1\">");
            for (int c = 0; c < headers.Length; c++) sb.Append(Cell(Col(c) + "1", headers[c], 1));
            sb.Append("</row>");
            int max = lists.Max(l => l.Count);
            for (int r = 0; r < max; r++)
            {
                sb.Append($"<row r=\"{r + 2}\">");
                for (int c = 0; c < lists.Length; c++)
                    if (r < lists[c].Count) sb.Append(Cell(Col(c) + (r + 2), lists[c][r], 0));
                sb.Append("</row>");
            }
            sb.Append("</sheetData></worksheet>");
            return sb.ToString();
        }

        private static string InstructionsSheet()
        {
            string[] lines =
            {
                "User Setup - Bulk Entry",
                "",
                "1. Fill one user per row in the sheet \"Users\". Do not change the header row.",
                "2. Required: Staff ID, Name, Role, Business Center, Company, Department, Designation.",
                "3. The data is saved exactly as written in the file (Mobile and Email are optional).",
                "4. Role, Business Center, Company, Department and Designation: choose from the drop-down (the valid values are in the sheet \"Lists\").",
                "5. Duplicates are skipped: a Staff ID that already exists in the database, or appears again in the file, is not saved - only new users are saved.",
                "6. The new user logs in with the Staff ID as username and password (same as a single User Setup entry).",
                "7. At most 500 users per file. Save as Excel Workbook (.xlsx).",
                "8. Rows with errors are not saved and are listed with the reason. Tick \"Check only\" on upload to validate the file without saving.",
            };
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><cols><col min=\"1\" max=\"1\" width=\"120\" customWidth=\"1\"/></cols><sheetData>");
            for (int i = 0; i < lines.Length; i++)
            {
                sb.Append($"<row r=\"{i + 1}\">");
                if (lines[i].Length > 0) sb.Append(Cell("A" + (i + 1), lines[i], i == 0 ? 3 : 0));
                sb.Append("</row>");
            }
            sb.Append("</sheetData></worksheet>");
            return sb.ToString();
        }

        private static string Cell(string reference, string text, int style) =>
            $"<c r=\"{reference}\" t=\"inlineStr\"{(style > 0 ? $" s=\"{style}\"" : "")}><is><t xml:space=\"preserve\">{Xml(text)}</t></is></c>";

        // XML 1.0 forbids most control characters - drop them, escape the rest
        private static string Xml(string? text)
        {
            var clean = new StringBuilder();
            foreach (char ch in text ?? "")
                if (ch == '\t' || ch == '\n' || ch == '\r' || ch >= 0x20) clean.Append(ch);
            return SecurityElement.Escape(clean.ToString()) ?? "";
        }

        private static string Col(int index)
        {
            string s = "";
            for (int n = index + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
            return s;
        }

        private static void Add(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            w.Write(content);
        }

        // =========================================================================================================
        // READER
        // =========================================================================================================
        public class SheetRow
        {
            public int RowNumber { get; set; }                                  // Excel row number (header = 1)
            public Dictionary<string, string> Values { get; } = new();          // column key -> trimmed text
            public string Get(string key) => Values.TryGetValue(key, out var v) ? v : "";
            public bool IsEmpty => Values.Values.All(string.IsNullOrWhiteSpace);
        }

        public class ReadResult
        {
            public List<SheetRow> Rows { get; } = new();
            public List<string> MissingColumns { get; } = new();
        }

        private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace PR = "http://schemas.openxmlformats.org/package/2006/relationships";

        // throws InvalidDataException when the stream is not an .xlsx workbook
        public static ReadResult Read(Stream stream, int maxRows)
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);

            var workbook = Load(zip, "xl/workbook.xml") ?? throw new InvalidDataException("xl/workbook.xml missing");
            var sheets = workbook.Root!.Element(S + "sheets")?.Elements(S + "sheet").ToList() ?? new();
            if (sheets.Count == 0) throw new InvalidDataException("no sheet");
            var sheet = sheets.FirstOrDefault(s => string.Equals((string?)s.Attribute("name"), "Users", StringComparison.OrdinalIgnoreCase)) ?? sheets[0];
            string relId = (string?)sheet.Attribute(R + "id") ?? "";

            var rels = Load(zip, "xl/_rels/workbook.xml.rels");
            string target = rels?.Root?.Elements(PR + "Relationship")
                                .FirstOrDefault(x => (string?)x.Attribute("Id") == relId)?.Attribute("Target")?.Value
                            ?? "worksheets/sheet1.xml";
            string sheetPath = target.StartsWith("/") ? target.TrimStart('/') : "xl/" + target;

            var shared = new List<string>();
            var sst = Load(zip, "xl/sharedStrings.xml");
            if (sst != null)
                foreach (var si in sst.Root!.Elements(S + "si"))
                    shared.Add(TextOf(si));

            var ws = Load(zip, sheetPath) ?? throw new InvalidDataException("sheet part missing");
            var rowsXml = ws.Root!.Element(S + "sheetData")?.Elements(S + "row") ?? Enumerable.Empty<XElement>();

            var result = new ReadResult();
            Dictionary<int, string>? map = null;                  // column index -> key
            int lastRow = 0;

            foreach (var row in rowsXml)
            {
                int rowNo = int.TryParse((string?)row.Attribute("r"), out int rn) ? rn : lastRow + 1;
                lastRow = rowNo;

                var cells = new Dictionary<int, string>();
                int lastCol = -1;
                foreach (var c in row.Elements(S + "c"))
                {
                    int col = ColumnIndex((string?)c.Attribute("r")) ?? lastCol + 1;
                    lastCol = col;
                    cells[col] = CellText(c, shared).Trim();
                }

                if (map == null)
                {
                    if (cells.Values.All(string.IsNullOrWhiteSpace)) continue;    // blank lines above the header
                    map = new Dictionary<int, string>();
                    foreach (var kv in cells)
                    {
                        string h = Norm(kv.Value);
                        var match = Columns.FirstOrDefault(x => Norm(x.Header) == h || Norm(x.Key) == h);
                        if (match.Key != null && !map.ContainsValue(match.Key)) map[kv.Key] = match.Key;
                    }
                    foreach (var col in Columns)
                        if (!map.ContainsValue(col.Key)) result.MissingColumns.Add(col.Header.TrimEnd(' ', '*'));
                    if (result.MissingColumns.Count > 0) return result;
                    continue;
                }

                var sr = new SheetRow { RowNumber = rowNo };
                foreach (var kv in map) sr.Values[kv.Value] = cells.TryGetValue(kv.Key, out var v) ? v : "";
                if (sr.IsEmpty) continue;
                result.Rows.Add(sr);
                if (result.Rows.Count > maxRows) break;           // the caller reports "too many rows"
            }

            if (map == null) foreach (var col in Columns) result.MissingColumns.Add(col.Header.TrimEnd(' ', '*'));
            return result;
        }

        private static XDocument? Load(ZipArchive zip, string path)
        {
            var entry = zip.GetEntry(path) ?? zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase));
            if (entry == null) return null;
            using var s = entry.Open();
            return XDocument.Load(s);
        }

        // "Staff ID *" -> "staffid", "Business Center" -> "businesscenter"; key "center" also matches
        private static string Norm(string? text)
        {
            string n = new string((text ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            return n == "businesscenter" ? "center" : n;
        }

        private static int? ColumnIndex(string? reference)
        {
            if (string.IsNullOrEmpty(reference)) return null;
            int n = 0, i = 0;
            for (; i < reference.Length && char.IsLetter(reference[i]); i++) n = n * 26 + (char.ToUpperInvariant(reference[i]) - 'A' + 1);
            return i == 0 ? null : n - 1;
        }

        private static string TextOf(XElement e) =>
            string.Concat(e.Descendants(S + "t").Where(t => t.Parent?.Name != S + "rPh").Select(t => t.Value));

        private static string CellText(XElement c, List<string> shared)
        {
            string type = (string?)c.Attribute("t") ?? "n";
            if (type == "inlineStr") return TextOf(c.Element(S + "is") ?? c);
            string v = c.Element(S + "v")?.Value ?? "";
            switch (type)
            {
                case "s":
                    return int.TryParse(v, out int idx) && idx >= 0 && idx < shared.Count ? shared[idx] : "";
                case "str":
                case "e":
                    return v;
                case "b":
                    return v == "1" ? "TRUE" : v == "0" ? "FALSE" : v;
                default:
                    // a number typed into a General cell: 1712345678 / 1.712345678E+9 -> "1712345678"
                    if (v.Length > 0 && decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal d))
                        return d.ToString("0.##########", CultureInfo.InvariantCulture);
                    return v;
            }
        }
    }
}
