using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using OfficeOpenXml;

namespace SPI_Data_Comp_Tool
{
    /// <summary>Synthetic action-boundary checks; never opens dialogs, executes SQL or changes real preferences.</summary>
    internal static class ExcelFormValidationChecks
    {
        internal static void Run(Action<string> passed)
        {
            CheckExcelComparison(passed);
            CheckMultipleReference(passed);
            CheckMultipleReferenceCounts(passed);
            CheckUtilities(passed);
            CheckWorkbookReader(passed);
        }

        private static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }

        private static void Rejected(Action action)
        {
            try { action(); }
            catch (ValidationFailure) { return; }
            throw new InvalidOperationException("Invalid Excel/workflow input was accepted.");
        }

        private static T Find<T>(Control owner, string name) where T : Control
        {
            return owner.Controls.Find(name, true).OfType<T>().Single();
        }

        private static void Set(object owner, string name, object value)
        {
            owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, value);
        }

        private static T Get<T>(object owner, string name)
        {
            return (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
        }

        private static DataTable Example(string name)
        {
            var table = new DataTable(name);
            table.Columns.Add("ID", typeof(string));
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("1", "Original");
            return table;
        }

        private static void CheckExcelComparison(Action<string> passed)
        {
            using (var form = new Excel_Excel_Comparison())
            using (var data = new DataSet())
            {
                Rejected(form.ValidateComparisonInput);
                data.Tables.Add(Example("Source"));
                data.Tables.Add(Example("Target"));
                Set(form, "ds", data);
                Set(form, "boolSelectedBothFile", true);
                var keys = Find<CheckedListBox>(form, "clb_reference_ID");
                var compared = Find<CheckedListBox>(form, "clb_firstExcel");
                keys.Items.Add("ID", true);
                compared.Items.Add("Value", true);
                Find<CheckBox>(form, "cb_IncludeRule").Checked = false;
                form.ValidateComparisonInput();
                data.Tables[1].Rows.Add("1", "Duplicate");
                Rejected(form.ValidateComparisonInput);
                Find<CheckBox>(form, "cb_Primary_Key").Checked = false;
                form.ValidateComparisonInput(); // Duplicates remain supported outside explicit Primary-key mode.
                Find<CheckBox>(form, "cb_Primary_Key").Checked = true;
                data.Tables[1].Rows.RemoveAt(1);
                data.Tables[1].Rows[0]["ID"] = DBNull.Value;
                Rejected(form.ValidateComparisonInput);
                data.Tables[1].Rows[0]["ID"] = "1";
                Set(form, "boolValidate", true);
                compared.SetItemChecked(0, false);
                Require(!Get<bool>(form, "boolValidate"), "Changing a checked comparison column retained prior validation.");
                Rejected(form.ValidateComparisonInput);
                compared.SetItemChecked(0, true);
                keys.Items.Add("Missing", true);
                Rejected(form.ValidateComparisonInput);
                keys.Items.Remove("Missing");
                form.ValidateComparisonInput();
            }
            using (var table = new DataTable())
            {
                table.Columns.Add("A]B\\C", typeof(string));
                table.Rows.Add("O'Brien");
                table.Rows.Add(DBNull.Value);
                Require(table.Select(Excel_Excel_Comparison.FilterPredicate("A]B\\C", "O'Brien")).Length == 1,
                    "Reference filter did not preserve escaped identifier/value text.");
                Require(table.Select(Excel_Excel_Comparison.FilterPredicate("A]B\\C", DBNull.Value)).Length == 1,
                    "Null reference filters did not use IS NULL.");
            }
            passed("Excel comparison revalidates loaded keys/columns, rejects invalid explicit primary keys and invalidates stale selections; escaped/null filters remain usable.");
        }

        private static void CheckMultipleReference(Action<string> passed)
        {
            using (var source = new DataSet())
            using (var target = new DataSet())
            using (var form = new ViewForMultiReference())
            {
                Rejected(form.ValidateMapping);
                source.Tables.Add(Example("Source"));
                target.Tables.Add(Example("Target"));
                Set(form, "dsSource", source);
                Set(form, "dsTarget", target);
                var sourceKeys = Find<ListBox>(form, "lb_Source_ID");
                var targetKeys = Find<ListBox>(form, "lb_Target_ID");
                var sourceColumns = Find<ListBox>(form, "lb_Source_Col");
                var targetColumns = Find<ListBox>(form, "lb_Target_Col");
                sourceKeys.Items.Add("ID");
                targetKeys.Items.Add("ID");
                sourceColumns.Items.Add("Value");
                targetColumns.Items.Add("Value");
                form.ValidateMapping();
                targetColumns.Items.Clear();
                Rejected(form.ValidateMapping);
                targetColumns.Items.Add("ID");
                Rejected(form.ValidateMapping);
                targetColumns.Items.Clear();
                targetColumns.Items.Add("Missing");
                Rejected(form.ValidateMapping);
            }
            passed("Multiple-reference mapping rejects empty, unequal, overlapping and missing column mappings before replacing prepared data.");
        }

        private static void CheckMultipleReferenceCounts(Action<string> passed)
        {
            using (var source = new DataSet())
            using (var target = new DataSet())
            {
                source.Tables.Add(Example("Source"));
                target.Tables.Add(Example("UnselectedTargetSheet"));
                DataTable selected = target.Tables.Add("SelectedTargetSheet");
                selected.Columns.Add("ID", typeof(string));
                selected.Columns.Add("Value", typeof(string));
                selected.Columns.Add("Extra", typeof(string));
                selected.Rows.Add("1", "One", "A");
                selected.Rows.Add("2", "Two", "B");
                selected.Rows.Add("3", "Three", "C");

                using (var form = new ViewForMultiReference(source, target))
                {
                    Require(Find<Label>(form, "lbl_Source").Text == "Rows : 1 and Columns : 2",
                        "Advanced mapping did not display the loaded source dimensions.");
                    Require(Find<Label>(form, "lbl_Target").Text == "Rows : 3 and Columns : 3",
                        "Advanced mapping displayed dimensions from the unselected target worksheet.");
                    Require(Find<CheckedListBox>(form, "clb_Target").Items.Contains("Extra"),
                        "Target mapping columns did not come from the selected worksheet.");
                    selected.Rows.Clear();
                    Require(Get<DataSet>(form, "dsTarget").Tables[0].Rows.Count == 3,
                        "Advanced mapping no longer retained its independent target snapshot.");
                }
            }
            passed("Advanced mapping displays counts and columns from its selected target worksheet, preserving its independent snapshot.");
        }

        private static void CheckUtilities(Action<string> passed)
        {
            string folder = Path.Combine(Path.GetTempPath(), "spi-workbook-export-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string source = Path.Combine(folder, "source.xlsx");
            try
            {
                ExcelPackage.LicenseContext = LicenseContext.Commercial;
                using (var package = new ExcelPackage())
                {
                    var notes = package.Workbook.Worksheets.Add("Notes");
                    notes.Cells[1, 1].Value = "Only a note";
                    var sheet = package.Workbook.Worksheets.Add("Trades");
                    sheet.Cells[1, 1].Value = "Report title";
                    string[] headers = { "Id", "Date", "", "Amount", "Id", "Total" };
                    for (int c = 0; c < headers.Length; c++) sheet.Cells[2, c + 1].Value = headers[c];
                    for (int r = 3; r <= 22; r++)
                    {
                        sheet.Cells[r, 1].Value = "T" + r;
                        sheet.Cells[r, 2].Value = new DateTime(2026, 11, r);
                        sheet.Cells[r, 2].Style.Numberformat.Format = "dd-mmm-yyyy";
                        sheet.Cells[r, 3].Value = r;
                        sheet.Cells[r, 4].Value = r * 100.25;
                        sheet.Cells[r, 5].Value = "x";
                        sheet.Cells[r, 6].Formula = "D" + r + "*2";
                    }
                    sheet.Cells[3, 4].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                    sheet.Cells[3, 4].Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.Yellow);
                    sheet.Column(4).Width = 33;
                    sheet.Cells[30, 1, 35, 4].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;   // formatting only
                    sheet.Cells[30, 1, 35, 4].Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.Red);
                    sheet.Calculate();
                    package.SaveAs(new FileInfo(source));
                }
                byte[] before = File.ReadAllBytes(source);

                // row limits (R1)
                Require(WorkbookExport.RowsToKeep(RowLimit.TopPercent, 10, 21050) == 2105, "10% of 21,050 rows must be 2,105.");
                Require(WorkbookExport.RowsToKeep(RowLimit.TopPercent, 1, 10) == 1, "A percentage must round up to at least one row.");
                Require(WorkbookExport.RowsToKeep(RowLimit.TopPercent, 15, 10) == 2, "15% of 10 rows must round up to 2.");
                Require(WorkbookExport.RowsToKeep(RowLimit.AllRows, 0, 10) == 10 && WorkbookExport.RowsToKeep(RowLimit.TopRows, 3, 10) == 3,
                    "All rows and top N rows must keep the expected rows.");
                Require(WorkbookExport.LimitProblem(RowLimit.TopRows, "0", 10, "Trades") != null
                    && WorkbookExport.LimitProblem(RowLimit.TopRows, "11", 10, "Trades") != null
                    && WorkbookExport.LimitProblem(RowLimit.TopRows, "2.5", 10, "Trades") != null
                    && WorkbookExport.LimitProblem(RowLimit.TopPercent, "101", 10, "Trades") != null
                    && WorkbookExport.LimitProblem(RowLimit.TopRows, "10", 10, "Trades") == null
                    && WorkbookExport.LimitProblem(RowLimit.TopPercent, "100", 10, "Trades") == null,
                    "Row limits outside 1 to the row count (or 1 to 100%) must be refused.");

                using (var opened = WorkbookExport.Open(source))
                {
                    Require(opened.SheetNames.SequenceEqual(new[] { "Notes", "Trades" }), "Every sheet must be listed, in workbook order.");
                    SheetLayout layout = opened.Layout("Trades", 2);
                    Require(layout.DataRows == 20, "Empty, formatted rows at the end must not be counted as data rows.");
                    Require(layout.Columns.Select(c => c.Name).SequenceEqual(new[] { "Id", "Date", "Column C", "Amount", "Id (2)", "Total" }),
                        "Blank and repeated headers must get unique names.");
                    var plan = new ExportPlan
                    {
                        Sheet = "Trades", HeaderRow = 2, Rows = WorkbookExport.RowsToKeep(RowLimit.TopPercent, 25, layout.DataRows),
                        Columns = new[] { layout.Columns[3], layout.Columns[0], layout.Columns[1], layout.Columns[5] }, TargetSheet = "Top quarter"
                    };
                    DataTable preview = opened.Preview(plan);
                    Require(preview.Rows.Count == 5 && preview.Columns[0].ColumnName == "SrNo." && Convert.ToString(preview.Rows[0][2]) == "T3"
                        && Convert.ToString(preview.Rows[0][3]) == "03-Nov-2026", "The preview must show the first rows as they will be saved.");
                    var numbered = new ExportPlan { Sheet = "Trades", HeaderRow = 2, Rows = 2, Columns = new[] { new ExportColumn(1, "SrNo."), layout.Columns[1] } };
                    DataTable renamed = opened.Preview(numbered);
                    Require(renamed.Columns.Count == 3 && renamed.Columns[1].ColumnName == "SrNo. (2)" && renamed.Rows.Count == 2,
                        "A source column called SrNo. must not clash with the preview's own SrNo. column.");
                    string kept = Path.Combine(folder, "kept.xlsx"), plain = Path.Combine(folder, "plain.xlsx");
                    opened.Save(kept, plan);
                    plan.KeepFormatting = false;
                    opened.Save(plain, plan);
                    foreach (string output in new[] { kept, plain })
                        using (var check = new ExcelPackage(new FileInfo(output)))
                        {
                            var sheet = check.Workbook.Worksheets.Single();
                            Require(sheet.Name == "Top quarter" && sheet.Dimension.End.Row == 6 && sheet.Dimension.End.Column == 4,
                                "The new workbook must hold the header and the 5 rows (25% of 20) of the 4 chosen columns.");
                            Require(sheet.Cells[1, 1].Text == "Amount" && sheet.Cells[1, 2].Text == "Id" && sheet.Cells[2, 2].Text == "T3"
                                && sheet.Cells[2, 3].Text == "03-Nov-2026", "Columns must be saved in the chosen order with readable dates.");
                            Require(string.IsNullOrEmpty(sheet.Cells[2, 4].Formula) && Convert.ToDouble(sheet.Cells[2, 4].Value) == 601.5,
                                "Formulas must be saved as their calculated values.");
                            bool filled = sheet.Cells[2, 1].Style.Fill.BackgroundColor.Rgb == "FFFFFF00";
                            Require(filled == (output == kept), "Keep formatting must copy fills only when it is ticked.");
                            if (output == kept) Require(Math.Abs(sheet.Column(1).Width - 33) < 0.01, "Keep formatting must copy column widths.");
                        }
                }
                Require(File.ReadAllBytes(source).SequenceEqual(before), "The source workbook must never be changed.");

                // a workbook in the 1904 date system keeps its dates
                string old1904 = Path.Combine(folder, "dates1904.xlsx"), out1904 = Path.Combine(folder, "dates1904-out.xlsx");
                using (var package = new ExcelPackage())
                {
                    package.Workbook.Date1904 = true;
                    var sheet = package.Workbook.Worksheets.Add("Dates");
                    sheet.Cells[1, 1].Value = "When";
                    sheet.Cells[2, 1].Value = (new DateTime(2026, 12, 3) - new DateTime(1904, 1, 1)).TotalDays;   // a 1904-system serial
                    sheet.Cells[2, 1].Style.Numberformat.Format = "dd-mmm-yyyy";
                    package.SaveAs(new FileInfo(old1904));
                }
                using (var opened = WorkbookExport.Open(old1904))
                {
                    SheetLayout dates = opened.Layout("Dates", 1);
                    foreach (bool keep in new[] { true, false })
                    {
                        opened.Save(out1904, new ExportPlan { Sheet = "Dates", Rows = 1, Columns = dates.Columns, TargetSheet = "Dates", KeepFormatting = keep });
                        using (var check = new ExcelPackage(new FileInfo(out1904)))
                            Require(check.Workbook.Date1904 && Convert.ToDouble(check.Workbook.Worksheets[0].Cells[2, 1].Value)
                                    == (new DateTime(2026, 12, 3) - new DateTime(1904, 1, 1)).TotalDays,
                                "Dates from a 1904 date-system workbook must not move when exported.");
                    }
                }

                using (var customised = new CustomisedExcel())
                {
                    Rejected(customised.ValidateExportInput);
                    WorkbookExport opened = WorkbookExport.Open(source);
                    customised.ShowWorkbook(opened, CustomisedExcel.FirstLayouts(opened));
                    Require(customised.CurrentLayout != null && customised.CurrentLayout.Sheet == "Trades",
                        "The first sheet that holds data must be chosen when a workbook is read.");
                    Rejected(customised.ValidateExportInput);                       // no column ticked
                    var columns = Find<CheckedListBox>(customised, "checkedListBox1");
                    columns.SetItemChecked(0, true);
                    customised.ValidateExportInput();
                    Find<RadioButton>(customised, "rb_TopRows").Checked = true;
                    Find<RadioButton>(customised, "rb_TopPercent").Checked = true;
                    Require(!Find<RadioButton>(customised, "rb_TopRows").Checked && !Find<RadioButton>(customised, "rb_AllRows").Checked,
                        "Only one row-limit option may be chosen at a time.");
                    Find<TextBox>(customised, "txt_TopPercent").Text = "0";
                    Rejected(customised.ValidateExportInput);
                    Find<TextBox>(customised, "txt_TopPercent").Text = "50";
                    customised.ValidateExportInput();
                    Require(customised.CurrentPlan().Rows == 11, "50% of the 21 data rows below header row 1 must round up to 11 rows.");
                    Find<TextBox>(customised, "txt_TargetSheet").Text = "bad:name";
                    Rejected(customised.ValidateExportInput);
                    Find<TextBox>(customised, "txt_TargetSheet").Text = "Good";
                    Find<TextBox>(customised, "txt_Output").Text = source;
                    Rejected(() => customised.ValidateOutput());                     // never overwrite the source
                    Find<TextBox>(customised, "txt_Output").Text = Path.Combine(folder, "out.xlsx");
                    customised.ValidateOutput();
                    // the narrowest workspace (1,000 px window minus the 235 px rail) still shows every column tool
                    customised.ClientSize = new System.Drawing.Size(765, 700);
                    customised.PerformLayout();
                    foreach (Control tool in new Control[] { Find<ComboBox>(customised, "cb_ColumnOrder"), Find<Label>(customised, "lbl_ColumnCount") })
                    {
                        tool.Parent.PerformLayout();
                        Require(tool.Right <= tool.Parent.ClientSize.Width, tool.Name + " is cut off in the narrowest workspace.");
                    }
                    Find<TextBox>(customised, "txt_FindColumn").Text = "zzz";
                    Require(columns.Items.Count == 0 && customised.SelectedColumns().Count == 1, "Find must narrow the list without losing ticks.");
                }
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            passed("Export from a workbook lists every sheet, counts data rows, keeps top N / top N % rows, previews them, saves values with or without formatting and never changes the source.");
        }

        private static void CheckWorkbookReader(Action<string> passed)
        {
            string folder = Path.Combine(Path.GetTempPath(), "spi-workbook-validation-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "input.xlsx");
            try
            {
                using (var package = new ExcelPackage())
                {
                    var sheet = package.Workbook.Worksheets.Add("Input");
                    sheet.Cells[1, 1].Value = "Column1";
                    sheet.Cells[1, 2].Value = " Id ";
                    sheet.Cells[1, 4].Value = "Label";
                    sheet.Cells[2, 1].Value = "001";
                    sheet.Cells[2, 2].Value = 1;
                    sheet.Cells[2, 4].Value = "नाम";
                    package.SaveAs(new FileInfo(path));
                }
                byte[] original = File.ReadAllBytes(path);
                using (DataSet loaded = ReadExcel.LoadExcelFromDataReader(path))
                {
                    Require(loaded.Tables.Count == 1 && loaded.Tables[0].Columns.Count == 3 && loaded.Tables[0].Rows.Count == 1,
                        "The workbook reader did not ignore only the unused spacer column.");
                    Require(loaded.Tables[0].Columns.Contains("COLUMN1") && loaded.Tables[0].Columns.Contains("ID"),
                        "Header normalization collided with the reader's generated column names.");
                    Require((string)loaded.Tables[0].Rows[0]["COLUMN1"] == "001" && (string)loaded.Tables[0].Rows[0]["LABEL"] == "नाम",
                        "Workbook validation changed leading zeros or Unicode data.");
                }
                Require(original.SequenceEqual(File.ReadAllBytes(path)), "Reading a workbook modified the input.");
                using (DataSet preserved = new Common_Data().LoadExcelFromDataReader(path))
                {
                    Require(preserved.Tables[0].Columns[0].ColumnName == "Column1"
                        && preserved.Tables[0].Columns[1].ColumnName == " Id ",
                        "The case-preserving reader changed existing header spelling or whitespace.");
                }
                using (var package = new ExcelPackage(new FileInfo(path)))
                {
                    package.Workbook.Worksheets[0].Cells[1, 4].Value = " id ";
                    package.Save();
                }
                ExpectInvalidWorkbook(path);
                using (var package = new ExcelPackage(new FileInfo(path)))
                {
                    package.Workbook.Worksheets[0].Cells[1, 4].Value = null;
                    package.Save();
                }
                ExpectInvalidWorkbook(path); // Nonempty data under a blank header must not disappear.
                File.WriteAllBytes(path, new byte[0]);
                ExpectInvalidWorkbook(path);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
                Directory.Delete(folder);
            }
            passed("Real synthetic workbook imports preserve Unicode/leading zeros, handle generated-name collisions and blank spacers, reject duplicate/missing headers and empty files, and never modify inputs.");
        }

        private static void ExpectInvalidWorkbook(string path)
        {
            bool rejected = false;
            try { using (ReadExcel.LoadExcelFromDataReader(path)) { } }
            catch (InvalidDataException) { rejected = true; }
            Require(rejected, "An invalid synthetic workbook was accepted.");
            rejected = false;
            try { using (new Common_Data().LoadExcelFromDataReader(path)) { } }
            catch (InvalidDataException) { rejected = true; }
            Require(rejected, "The case-preserving reader accepted an invalid synthetic workbook.");
        }
    }
}
