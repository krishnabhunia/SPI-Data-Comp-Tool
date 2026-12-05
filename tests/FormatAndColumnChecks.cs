using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using OfficeOpenXml;

namespace SPI_Data_Comp_Tool
{
    /// <summary>
    /// Checks of #129 on synthetic files in a temporary folder: every Excel-type file is read, Compare workbooks
    /// lists the sheets of both files, and the output columns of both Export modes can be reordered, renamed and
    /// left out. No dialog is shown, no database is opened and no real preference is changed.
    /// </summary>
    internal static class FormatAndColumnChecks
    {
        internal static void Run(Action<string> passed)
        {
            string folder = Path.Combine(Path.GetTempPath(), "tallix-format-checks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                CheckFormats(folder, passed);
                CheckSkippedSheets(folder, passed);
                CheckSheetPickers(folder, passed);
                CheckOutputColumns(folder, passed);
                CheckColumnArrangement(passed);
            }
            finally
            {
                WorkbookFormats.RemoveConversions();
                try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }

        private static void Rejected(Action action, string message)
        {
            try { action(); }
            catch (ValidationFailure) { return; }
            throw new InvalidOperationException(message);
        }

        private static void Invalid(Action action, string message)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException(message);
        }

        private static T Find<T>(Control owner, string name) where T : Control
        {
            return owner.Controls.Find(name, true).OfType<T>().Single();
        }

        private static string[] Names(ListBox list)
        {
            return list.Items.Cast<object>().Select(item => Convert.ToString(item)).ToArray();
        }

        /// <summary>A workbook with one sheet per entry: the first row of each grid holds the headers.</summary>
        private static string Workbook(string path, params KeyValuePair<string, object[][]>[] sheets)
        {
            ExcelPackage.LicenseContext = LicenseContext.Commercial;
            using (var package = new ExcelPackage())
            {
                foreach (var sheet in sheets)
                {
                    ExcelWorksheet added = package.Workbook.Worksheets.Add(sheet.Key);
                    for (int r = 0; r < sheet.Value.Length; r++)
                        for (int c = 0; c < sheet.Value[r].Length; c++)
                            if (sheet.Value[r][c] != null) added.Cells[r + 1, c + 1].Value = sheet.Value[r][c];
                }
                package.SaveAs(new FileInfo(path));
            }
            return path;
        }

        private static KeyValuePair<string, object[][]> Sheet(string name, params object[][] rows)
        {
            return new KeyValuePair<string, object[][]>(name, rows);
        }

        private static object[] Row(params object[] cells) { return cells; }

        private static OpenFileDialogData Chosen(string path)
        {
            OpenFileDialogData file = OpenFileDialogData.FromSelection(path);
            Require(file.boolFileSelected && file.SimpleFileName_WithoutExt == Path.GetFileNameWithoutExtension(path), "A chosen file was not described.");
            return file;
        }

        // ------------------------------------------------------------------ any Excel-type file
        private static void CheckFormats(string folder, Action<string> passed)
        {
            foreach (string name in new[] { "a.xlsx", "a.XLSM", "a.xltx", "a.xltm", "a.xls", "a.xlsb", "a.csv", "a.tsv", "a.TXT" })
                Require(WorkbookFormats.IsSupported(name), name + " must be accepted by every workbook chooser.");
            foreach (string name in new[] { "a.pdf", "a.xlsx.bak", "a", string.Empty, null })
                Require(!WorkbookFormats.IsSupported(name), "An unsupported file name was accepted: " + name);
            Require(WorkbookFormats.KeepsFormatting("a.xlsx") && WorkbookFormats.KeepsFormatting("a.xltm")
                && !WorkbookFormats.KeepsFormatting("a.xls") && !WorkbookFormats.KeepsFormatting("a.csv"),
                "Only .xlsx-type files hold formatting that can be compared.");
            Require(WorkbookFormats.Extensions.All(extension => WorkbookFormats.OpenFilter.Contains("*" + extension)),
                "The Browse filter does not list every supported extension.");

            string csv = Path.Combine(folder, "list.csv");
            File.WriteAllText(csv, "Id,Name,Note\r\n001,\"Smith, J\",नाम\r\n002,Lee,\"two\r\nlines\"\r\n", new UTF8Encoding(false));
            using (DataSet tables = WorkbookFormats.ReadTables(csv))
            {
                Require(tables.Tables.Count == 1 && tables.Tables[0].TableName == "list", "A text file must give one table named after the file.");
                DataTable table = tables.Tables[0];
                Require(table.Rows.Count == 3 && table.Columns.Count == 3, "The comma-separated file was not split into 3 rows of 3 fields.");
                Require(Convert.ToString(table.Rows[1][0]) == "001" && Convert.ToString(table.Rows[1][1]) == "Smith, J"
                    && Convert.ToString(table.Rows[1][2]) == "नाम" && Convert.ToString(table.Rows[2][2]).Contains("lines"),
                    "Leading zeros, a quoted comma, UTF-8 text without a byte-order mark or a quoted line break was changed.");
            }
            Require(WorkbookFormats.SheetNames(csv).SequenceEqual(new[] { "list" }), "A text file has one sheet, named after the file.");

            string tsv = Path.Combine(folder, "tabs.tsv");
            File.WriteAllText(tsv, "Id\tName\r\n1\ta,b;c\r\n", new UTF8Encoding(true));
            using (DataSet tables = WorkbookFormats.ReadTables(tsv))
                Require(tables.Tables[0].Columns.Count == 2 && Convert.ToString(tables.Tables[0].Rows[1][1]) == "a,b;c",
                    "A .tsv must be split at tabs only.");

            string semicolons = Path.Combine(folder, "semi.txt");
            File.WriteAllText(semicolons, "Id;Name\r\n1;café\r\n2;x\r\n", Encoding.GetEncoding(1252));
            using (DataSet tables = WorkbookFormats.ReadTables(semicolons))
                Require(tables.Tables[0].Columns.Count == 2 && Convert.ToString(tables.Tables[0].Rows[1][1]) == "café",
                    "A semicolon-separated Windows-1252 file was not detected.");

            // the header-aware reader behind Compare workbooks > Values and the table lists
            using (DataSet loaded = new Common_Data().LoadExcelFromDataReader(csv))
            {
                DataTable table = loaded.Tables[0];
                Require(table.Columns.Count == 3 && table.Columns[0].ColumnName == "Id" && table.Columns[2].ColumnName == "Note" && table.Rows.Count == 2
                    && Convert.ToString(table.Rows[0]["Id"]) == "001", "The first line of a text file must be its column headers.");
            }

            // readers that understand .xlsx only get a converted copy; the file itself is never changed
            byte[] before = File.ReadAllBytes(csv);
            using (FileStream stream = WorkbookFormats.OpenRead(csv))
            using (var package = new ExcelPackage(stream))
            {
                ExcelWorksheet sheet = package.Workbook.Worksheets.First();
                Require(sheet.Name == "list" && sheet.Cells[2, 1].Text == "001" && sheet.Cells[2, 2].Text == "Smith, J",
                    "The .xlsx copy of a text file lost its sheet name or a value.");
            }
            Require(ExcelAuditReader.ListSheets(csv).SequenceEqual(new[] { "list" }), "Values and formatting could not list the sheet of a text file.");
            using (WorkbookExport opened = WorkbookExport.Open(csv))
            {
                SheetLayout layout = opened.Layout("list", 1);
                Require(layout.Columns.Select(column => column.Name).SequenceEqual(new[] { "Id", "Name", "Note" }) && layout.DataRows == 2,
                    "Export from a workbook did not read the columns of a text file.");
            }
            Require(before.SequenceEqual(File.ReadAllBytes(csv)), "Reading a text file changed it.");

            // a template keeps its formatting: only the content type of its main part differs from a workbook
            string workbook = Workbook(Path.Combine(folder, "plain.xlsx"), Sheet("Data", Row("Id", "Value"), Row("1", 12.5)));
            using (var package = new ExcelPackage(new FileInfo(workbook)))
            {
                package.Workbook.Worksheets.First().Cells[1, 1, 1, 2].Style.Font.Bold = true;
                package.Save();
            }
            string template = Path.Combine(folder, "form.xltx");
            File.Copy(workbook, template);
            using (var file = new FileStream(template, FileMode.Open, FileAccess.ReadWrite))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Update))
            {
                ZipArchiveEntry entry = zip.GetEntry("[Content_Types].xml");
                string types;
                using (var reader = new StreamReader(entry.Open())) types = reader.ReadToEnd();
                Require(types.Contains("spreadsheetml.sheet.main+xml"), "The synthetic workbook has no main content type.");
                entry.Delete();
                using (var writer = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
                    writer.Write(types.Replace("spreadsheetml.sheet.main+xml", "spreadsheetml.template.main+xml"));
            }
            using (FileStream stream = WorkbookFormats.OpenRead(template))
            using (var package = new ExcelPackage(stream))
            {
                ExcelWorksheet sheet = package.Workbook.Worksheets.First();
                Require(sheet.Name == "Data" && sheet.Cells[1, 1].Style.Font.Bold && Convert.ToDouble(sheet.Cells[2, 2].Value) == 12.5,
                    "A template must be read with its values and formatting.");
            }
            using (DataSet tables = WorkbookFormats.ReadTables(template))
                Require(tables.Tables.Count == 1 && tables.Tables[0].TableName == "Data" && tables.Tables[0].Rows.Count == 2, "A template's values were not read.");

            // refused inputs name the file and never surface a raw reader message
            Invalid(() => WorkbookFormats.ReadTables(Path.Combine(folder, "report.pdf")), "An unsupported extension was read.");
            string fake = Path.Combine(folder, "fake.xls");
            File.WriteAllText(fake, "this is not a workbook");
            Invalid(() => WorkbookFormats.ReadTables(fake), "A text file renamed to .xls was read as a workbook.");
            Invalid(() => { using (WorkbookFormats.OpenRead(fake)) { } }, "A text file renamed to .xls was converted.");
            string empty = Path.Combine(folder, "empty.csv");
            File.WriteAllBytes(empty, new byte[0]);
            Invalid(() => WorkbookFormats.ReadTables(empty), "An empty text file was read.");

            // Two folders: a table name finds its workbook whichever supported extension it has, .xlsx first
            File.Copy(csv, Path.Combine(folder, "TABLE1.csv"));
            Require(string.Equals(Path.GetExtension(Compare_Multiples_List_Tables_Forms.FolderWorkbook(folder, "TABLE1")), ".csv", StringComparison.OrdinalIgnoreCase),
                "Two folders did not find a .csv workbook by its table name.");
            File.Copy(workbook, Path.Combine(folder, "TABLE1.xlsx"));
            Require(string.Equals(Path.GetExtension(Compare_Multiples_List_Tables_Forms.FolderWorkbook(folder, "TABLE1")), ".xlsx", StringComparison.OrdinalIgnoreCase),
                "Two folders must prefer the .xlsx workbook of a table name.");
            Require(Compare_Multiples_List_Tables_Forms.FolderWorkbook(folder, "MISSING").EndsWith("MISSING.xlsx", StringComparison.Ordinal),
                "A missing workbook must be reported by its expected .xlsx name.");

            Require(WorkbookFormats.CsvLine(new[] { "a", "b,c", "d\"e", " pad ", string.Empty, null }) == "a,\"b,c\",\"d\"\"e\",\" pad \",,",
                "CSV fields are not quoted as RFC 4180 asks.");
            passed("Every Excel-type file is read: text files (comma, tab, semicolon; UTF-8 and Windows-1252), templates with their formatting, a converted copy for the .xlsx readers, clear refusals, and Two folders finds a workbook by any supported extension.");
        }

        private static void CheckSkippedSheets(string folder, Action<string> passed)
        {
            string path = Workbook(Path.Combine(folder, "mixed.xlsx"),
                Sheet("Good", Row("Id", "Value"), Row("1", "x")),
                Sheet("Notes", Row("free text"), Row(), Row(null, null, "under a blank header")),
                Sheet("Twice", Row("Id", "ID"), Row("1", "2")));
            var skipped = new List<string>();
            using (DataSet loaded = ReadExcel.LoadWorkbook(path, null, false, skipped))
            {
                Require(loaded.Tables.Count == 1 && loaded.Tables[0].TableName == "Good" && loaded.Tables[0].Rows.Count == 1,
                    "A usable sheet was lost because another sheet of the workbook cannot be used.");
                Require(skipped.Count == 2 && skipped[0].StartsWith("Notes:", StringComparison.Ordinal) && skipped[1].StartsWith("Twice:", StringComparison.Ordinal),
                    "Sheets that cannot be used must be named with their reason.");
            }
            // callers that do not offer a sheet choice still refuse the whole workbook
            Invalid(() => { using (ReadExcel.LoadExcelFromDataReader(path)) { } }, "The strict reader accepted a workbook with an unusable sheet.");
            string none = Workbook(Path.Combine(folder, "none.xlsx"), Sheet("Notes", Row("free text"), Row(), Row(null, null, "x")));
            Invalid(() => { using (ReadExcel.LoadWorkbook(none, null, false, new List<string>())) { } }, "A workbook without any usable sheet was accepted.");
            passed("A sheet with data under a blank header or a repeated header is left out and named; the other sheets stay usable.");
        }

        // ------------------------------------------------------------------ Compare workbooks > Values: sheet pickers
        private static void CheckSheetPickers(string folder, Action<string> passed)
        {
            string a = Workbook(Path.Combine(folder, "source.xlsx"),
                Sheet("Summary", Row("Region", "Total"), Row("North", 10)),
                Sheet("Trades", Row("Txn ID", "Amount", "Rate"), Row("T1", 100.5, 1.1), Row("T2", 200, 1.2)),
                Sheet("Trades Old", Row("Txn ID", "Amount", "Legacy"), Row("T0", 1, "y")),
                Sheet("Other", Row("Alpha", "Beta"), Row("1", "2")));
            string b = Workbook(Path.Combine(folder, "target.xlsx"),
                Sheet("Trades", Row("Txn ID", "Amount", "Rate"), Row("T1", 100.5, 1.1)),
                Sheet("SUMMARY", Row("Region", "Total"), Row("North", 11)));
            using (var form = new Excel_Excel_Comparison())
            {
                form.CreateControl();
                var sourceSheet = Find<ComboBox>(form, "cb_SourceSheet");
                var targetSheet = Find<ComboBox>(form, "cb_TargetSheet");
                var keys = Find<CheckedListBox>(form, "clb_reference_ID");
                var columns = Find<CheckedListBox>(form, "clb_firstExcel");
                Require(sourceSheet.DropDownStyle == ComboBoxStyle.DropDownList && sourceSheet.Items.Count == 0, "The sheet pickers must start empty and accept listed sheets only.");

                form.ShowSheets(Excel_Excel_Comparison.LoadAllSheets(a), Excel_Excel_Comparison.LoadAllSheets(b), Chosen(a), Chosen(b));
                Require(sourceSheet.Items.Cast<string>().SequenceEqual(new[] { "Summary", "Trades", "Trades Old", "Other" })
                    && targetSheet.Items.Cast<string>().SequenceEqual(new[] { "Trades", "SUMMARY" }), "Every sheet of both workbooks must be listed in workbook order.");
                Require((string)sourceSheet.SelectedItem == "Summary" && (string)targetSheet.SelectedItem == "SUMMARY",
                    "The first Source sheet and the Target sheet with the same name (capital letters ignored) must be chosen.");
                string restored;
                Require(form.ApplySheets(new List<string>(), new List<string>(), new List<string>(), out restored),
                    "The chosen sheets were not used: " + Find<Label>(form, "lbl_LoadStatus").Text);
                Require(Names(keys).SequenceEqual(new[] { "Region", "Total" }), "The key list must hold the columns of the chosen sheets, not of the first sheet of each file.");

                // another Source sheet: the Target sheet with that name follows and the lists show its columns
                sourceSheet.SelectedIndex = 1;
                Require((string)targetSheet.SelectedItem == "Trades" && Names(keys).SequenceEqual(new[] { "Txn ID", "Amount", "Rate" })
                    && Names(columns).SequenceEqual(new[] { "Txn ID", "Amount", "Rate" }), "Choosing a Source sheet did not load its columns and the same-name Target sheet.");
                keys.SetItemChecked(0, true);
                columns.SetItemChecked(1, true);

                // a sheet without a same-name partner keeps the Target sheet; ticks whose names still exist stay (R2)
                sourceSheet.SelectedIndex = 2;
                Require((string)targetSheet.SelectedItem == "Trades" && Names(keys).SequenceEqual(new[] { "Txn ID", "Amount" }),
                    "Only the column names both sheets share can be keys or compared.");
                Require(keys.GetItemChecked(0) && columns.GetItemChecked(1), "Ticked keys and columns that still exist must stay ticked after a sheet change.");
                Require(Names(Find<ListBox>(form, "lb_IgnoreTable1")).SequenceEqual(new[] { "Legacy" }) && Names(Find<ListBox>(form, "lb_IgnoreTable2")).SequenceEqual(new[] { "Rate" }),
                    "Columns that only one sheet has must be listed as ignored, every one of them.");

                // sheets that share no column name cannot be compared; the reason is shown and the later steps lock
                sourceSheet.SelectedIndex = 3;
                Require(Find<Label>(form, "lbl_LoadStatus").Text.Contains("no column name in common"), "Sheets without a shared column name were accepted.");
                Rejected(form.ValidateComparisonInput, "A comparison of sheets without a shared column name was allowed.");
                sourceSheet.SelectedIndex = 1;
                Require(Names(keys).SequenceEqual(new[] { "Txn ID", "Amount", "Rate" }) && !Find<Label>(form, "lbl_LoadStatus").Text.Contains("no column name"),
                    "Choosing usable sheets again did not unlock the comparison.");
            }
            passed("Compare workbooks > Values lists every sheet of both files, chooses the same-name Target sheet, loads the chosen sheets' columns, keeps ticks that still fit and refuses sheets with no shared column.");
        }

        // ------------------------------------------------------------------ Export > From a workbook: output columns
        private static void CheckOutputColumns(string folder, Action<string> passed)
        {
            string source = Workbook(Path.Combine(folder, "export.xlsx"),
                Sheet("Trades", Row("Txn ID", "Account", "Amount", "Rate"), Row("T1", "001", 100.5, 1.1), Row("T2", "002", 200, 1.2), Row("T3", "003", 300, 1.3)));
            using (var form = new CustomisedExcel())
            {
                form.CreateControl();
                WorkbookExport opened = WorkbookExport.Open(source);
                form.ShowWorkbook(opened, CustomisedExcel.FirstLayouts(opened));
                var ticks = Find<CheckedListBox>(form, "checkedListBox1");
                var output = Find<DataGridView>(form, "dgv_OutputColumns");
                var order = Find<ComboBox>(form, "cb_ColumnOrder");
                Require(output.Rows.Count == 0, "Nothing is listed under Output columns before a column is ticked.");
                ticks.SetItemChecked(2, true);    // Amount
                ticks.SetItemChecked(0, true);    // Txn ID
                ticks.SetItemChecked(1, true);    // Account
                Func<string> headers = () => string.Join("|", form.SelectedColumns().Select(column => column.Header));
                Func<string> listed = () => string.Join("|", output.Rows.Cast<DataGridViewRow>().Select(row => Convert.ToString(row.Cells[2].Value)));
                Require(headers() == "Txn ID|Account|Amount" && listed() == headers(), "Ticked columns start in the sheet's order under the sheet's headers.");

                // Move up / Move down change the position in the new file
                output.CurrentCell = output.Rows[2].Cells[2];
                form.MoveOutput(-1);
                form.MoveOutput(-1);
                Require(headers() == "Amount|Txn ID|Account" && listed() == headers() && (string)order.SelectedItem == "As arranged",
                    "Move up did not bring the selected column to the front: " + headers());
                Require(output.CurrentRow != null && output.CurrentRow.Index == 0, "The moved column must stay selected.");
                form.MoveOutput(-1);              // already first: nothing moves
                form.MoveOutput(1);
                Require(headers() == "Txn ID|Amount|Account", "Move down did not move the column one place later: " + headers());

                // typing in the last cell renames the header in the new file
                output.Rows[1].Cells[2].Value = "Amount (INR)";
                Require(headers() == "Txn ID|Amount (INR)|Account" && form.SelectedColumns()[1].Name == "Amount", "A typed header did not rename the column in the new file.");
                Require(((DataTable)Find<DataGridView>(form, "dgv_Preview").DataSource).Columns.Contains("Amount (INR)"), "The preview must show the renamed header.");
                output.Rows[2].Cells[2].Value = "txn id";
                Rejected(form.ValidateExportInput, "Two output columns with the same header were accepted.");
                Require(Find<Label>(form, "lbl_Summary").Text.Contains("Two columns have the header"), "The repeated header is not explained beside Create workbook.");
                output.Rows[2].Cells[2].Value = "   ";
                Require(headers() == "Txn ID|Amount (INR)|Account", "An emptied header must go back to the sheet's own.");
                form.ValidateExportInput();

                // unticking leaves a column out; the others keep their place and header
                ticks.SetItemChecked(0, false);
                Require(headers() == "Amount (INR)|Account" && listed() == headers(), "An unticked column must leave the new file.");

                // the new file holds the arranged columns: as a workbook and as comma-separated text
                ExportPlan plan = form.CurrentPlan();
                string workbook = Path.Combine(folder, "arranged.xlsx"), text = Path.Combine(folder, "arranged.csv");
                opened.Save(workbook, plan);
                using (var package = new ExcelPackage(new FileInfo(workbook)))
                {
                    ExcelWorksheet sheet = package.Workbook.Worksheets.First();
                    Require(sheet.Cells[1, 1].Text == "Amount (INR)" && sheet.Cells[1, 2].Text == "Account" && sheet.Cells[1, 3].Value == null
                        && Convert.ToDouble(sheet.Cells[2, 1].Value) == 100.5 && sheet.Cells[4, 2].Text == "003",
                        "The saved workbook does not hold the arranged columns under their new headers.");
                }
                opened.Save(text, plan);
                string[] lines = File.ReadAllLines(text);
                Require(lines.Length == 4 && lines[0] == "Amount (INR),Account" && lines[1] == "100.5,001" && lines[3] == "300,003",
                    "The saved .csv does not hold the arranged columns: " + string.Join(" / ", lines));
                Require(File.ReadAllBytes(text).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }), "A saved .csv starts with a UTF-8 byte-order mark so Excel reads every script.");
                using (DataSet again = WorkbookFormats.ReadTables(text))
                    Require(again.Tables[0].Rows.Count == 4 && Convert.ToString(again.Tables[0].Rows[1][1]) == "001", "The saved .csv cannot be read again.");
                Find<TextBox>(form, "txt_Output").Text = text;
                form.ValidateOutput();
                Find<TextBox>(form, "txt_Output").Text = Path.Combine(folder, "arranged.pdf");
                Rejected(() => form.ValidateOutput(), "An output that is neither .xlsx nor .csv was accepted.");

                // Reset: the sheet's order and headers again; the ticks stay
                form.ResetOutput();
                Require(headers() == "Account|Amount" && (string)order.SelectedItem == "As in the sheet", "Reset must restore the sheet's order and headers and keep the ticks.");

                // the narrowest workspace still shows the output tools
                form.ClientSize = new System.Drawing.Size(765, 700);
                form.PerformLayout();
                foreach (Control tool in new Control[] { Find<Button>(form, "btn_ResetOutput"), order })
                {
                    tool.Parent.PerformLayout();
                    Require(tool.Right <= tool.Parent.ClientSize.Width, tool.Name + " is cut off in the narrowest workspace.");
                }
            }
            passed("Export from a workbook arranges the output columns: Move up / Move down, typed headers, repeated headers refused, unticked columns left out, Reset, and the result saved as .xlsx or .csv.");
        }

        // ------------------------------------------------------------------ Export > From a database: Arrange columns
        private static void CheckColumnArrangement(Action<string> passed)
        {
            Func<DataTable> table = () =>
            {
                var created = new DataTable("dbo.Orders");
                foreach (string column in new[] { "Id", "Customer", "Amount", "Internal" }) created.Columns.Add(column, typeof(string));
                created.Rows.Add("1", "Asha", "10", "x");
                created.Rows.Add("2", "Ravi", "20", "y");
                return created;
            };
            IList<OutputColumn> own;
            using (DataTable schema = table()) own = ColumnArrangement.FromTable(schema);
            Require(own.Count == 4 && own.All(column => column.Keep && column.Header == column.Source) && ColumnArrangement.IsDefault(own, own),
                "A table starts with every column kept, in its own order, under its own name.");

            var arranged = new List<OutputColumn>
            {
                new OutputColumn("Amount", "Customer"),          // takes the name another column is leaving
                new OutputColumn("Customer", "Buyer"),
                new OutputColumn("Id"),
                new OutputColumn("Internal", null, false),
            };
            Require(!ColumnArrangement.IsDefault(arranged, own) && ColumnArrangement.Problem(arranged) == null, "A valid arrangement was refused.");
            using (DataTable data = table())
            {
                ColumnArrangement.Apply(data, arranged);
                Require(data.Columns.Cast<DataColumn>().Select(column => column.ColumnName).SequenceEqual(new[] { "Customer", "Buyer", "Id" }),
                    "The exported table does not have the arranged columns and headers.");
                Require(Convert.ToString(data.Rows[1]["Customer"]) == "20" && Convert.ToString(data.Rows[1]["Buyer"]) == "Ravi" && Convert.ToString(data.Rows[0]["Id"]) == "1",
                    "Arranging the columns moved values between columns.");
            }
            Require(ColumnArrangement.Problem(new List<OutputColumn> { new OutputColumn("Id", null, false) }) != null, "An arrangement that keeps no column was accepted.");
            Require(ColumnArrangement.Problem(new List<OutputColumn> { new OutputColumn("Id", "x"), new OutputColumn("Amount", "X") }) != null,
                "Two kept columns with the same header were accepted.");
            Require(ColumnArrangement.Problem(new List<OutputColumn> { new OutputColumn("Id", "x"), new OutputColumn("Amount", "X", false) }) == null,
                "A column that is left out must not block a header.");
            using (DataTable data = table())
            {
                Invalid(() => ColumnArrangement.Apply(data, new List<OutputColumn> { new OutputColumn("Gone") }), "An arrangement naming a column the table lost was applied.");
                Invalid(() => ColumnArrangement.Apply(data, new List<OutputColumn> { new OutputColumn("Id", "Amount") }),
                    "A header that another, unarranged column of the table already has was accepted.");
            }

            // the table gained and lost a column since it was arranged
            var now = new List<OutputColumn> { new OutputColumn("Id"), new OutputColumn("Amount"), new OutputColumn("Region") };
            IList<OutputColumn> merged = ColumnArrangement.Merge(arranged, now);
            Require(string.Join("|", merged.Select(column => column.Source + "=" + column.Header)) == "Amount=Customer|Id=Id|Region=Region",
                "An earlier arrangement must keep what still exists, drop what is gone and add new columns last.");

            using (var dialog = new ColumnArrangerDialog())
            {
                dialog.CreateControl();
                dialog.ShowColumns("dbo.Orders", own, own);
                var grid = Find<DataGridView>(dialog, "dgv_Arrange");
                var problem = Find<Label>(dialog, "lbl_ArrangeProblem");     // found now: OK closes the window
                Require(dialog.Text.Contains("dbo.Orders") && grid.Rows.Count == 4, "Arrange columns must list the columns of the clicked table.");
                grid.CurrentCell = grid.Rows[2].Cells[3];
                dialog.MoveRow(-1);
                dialog.MoveRow(-1);
                grid.Rows[3].Cells[1].Value = false;                 // Internal: left out
                grid.Rows[1].Cells[3].Value = "amount";              // Id renamed to the first column's header
                Require(!dialog.Accept() && problem.Text.Contains("header"), "OK accepted two kept columns with the same header.");
                grid.Rows[1].Cells[3].Value = "Order No";
                bool accepted = dialog.Accept();
                Require(accepted && dialog.DialogResult == DialogResult.OK, "OK refused a valid arrangement.");
                Require(string.Join("|", dialog.Result.Select(column => column.Source + "=" + column.Header + (column.Keep ? "" : " (out)")))
                    == "Amount=Amount|Id=Order No|Customer=Customer|Internal=Internal (out)", "The dialog did not return the arranged list.");
            }

            using (var form = new SQL_DB_To_Excel())
            {
                form.CreateControl();
                var note = Find<Label>(form, "lbl_Arranged");
                form.SetArrangement("db.dbo.Orders", arranged, own);
                Require(form.ArrangedTables == 1 && note.Text.Contains("db.dbo.Orders"), "An arranged table must be remembered and named in the window.");
                form.SetArrangement("db.dbo.Orders", own, own);
                Require(form.ArrangedTables == 0 && note.Text.StartsWith("Click a table", StringComparison.Ordinal), "An unchanged list must not be kept as an arrangement.");
            }
            passed("Export from a database arranges the columns of a table: order, headers and left-out columns reach the exported table; repeated headers, lost columns and name clashes are refused.");
        }
    }
}
