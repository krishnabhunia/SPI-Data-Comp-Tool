using OfficeOpenXml;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SPI_Data_Comp_Tool
{
    /// <summary>How many data rows an export keeps (R1).</summary>
    internal enum RowLimit
    {
        AllRows,
        TopRows,
        TopPercent,
    }

    /// <summary>
    /// One column of the chosen sheet: its column number in the sheet, its header text there and the header
    /// it gets in the new file (the same text unless the user renamed it under Output columns).
    /// </summary>
    internal sealed class ExportColumn
    {
        internal ExportColumn(int number, string name, string header = null)
        {
            Number = number;
            Name = name;
            Header = string.IsNullOrWhiteSpace(header) ? name : header.Trim();
        }

        internal int Number { get; }
        internal string Name { get; }

        /// <summary>The header written to the new file.</summary>
        internal string Header { get; }

        /// <summary>The same column with another header in the new file; a blank header means the sheet's own.</summary>
        internal ExportColumn Renamed(string header) { return new ExportColumn(Number, Name, header); }

        public override string ToString() { return Name; }
    }

    /// <summary>What a sheet holds below a chosen header row.</summary>
    internal sealed class SheetLayout
    {
        internal SheetLayout(string sheet, int headerRow, IList<ExportColumn> columns, int dataRows)
        {
            Sheet = sheet;
            HeaderRow = headerRow;
            Columns = new List<ExportColumn>(columns).AsReadOnly();
            DataRows = dataRows;
        }

        internal string Sheet { get; }
        internal int HeaderRow { get; }
        internal IList<ExportColumn> Columns { get; }

        /// <summary>Rows below the header row, up to the last row that holds a value. Empty rows at the end are not counted.</summary>
        internal int DataRows { get; }
    }

    /// <summary>Everything one export run needs (S1: one sheet per run).</summary>
    internal sealed class ExportPlan
    {
        internal string Sheet;
        internal int HeaderRow = 1;
        internal IList<ExportColumn> Columns = new List<ExportColumn>();
        internal int Rows;
        internal string TargetSheet = "Export";
        internal bool KeepFormatting = true;
    }

    /// <summary>
    /// Export › From a workbook: reads a workbook once into memory (the file itself is only read, never
    /// changed) and writes chosen columns and the top rows of one sheet to a new workbook.
    /// Not thread-safe: call it from one thread at a time (the window runs it on its background worker).
    /// </summary>
    internal sealed class WorkbookExport : IDisposable
    {
        internal const int PreviewRows = 5;
        internal const int MaximumHeaderRow = 1000;

        private readonly ExcelPackage package;

        private WorkbookExport(string path, ExcelPackage package)
        {
            Path = path;
            this.package = package;
        }

        internal string Path { get; }

        internal IList<string> SheetNames
        {
            get { return package.Workbook.Worksheets.Select(sheet => sheet.Name).ToList().AsReadOnly(); }
        }

        /// <summary>Opens a copy of the workbook in memory, so a file open in Excel can still be read and is never locked or changed.</summary>
        internal static WorkbookExport Open(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose a workbook.", nameof(path));
            ExcelPackage.LicenseContext = LicenseContext.Commercial;
            byte[] bytes;
            using (FileStream stream = WorkbookFormats.OpenRead(path, FileShare.ReadWrite | FileShare.Delete))   // any Excel-type file
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                bytes = copy.ToArray();
            }
            ExcelPackage package = null;
            try
            {
                package = new ExcelPackage(new MemoryStream(bytes, false));
                if (package.Workbook.Worksheets.Count == 0)
                    throw new InvalidDataException("The workbook has no worksheets.");
                var opened = new WorkbookExport(path, package);
                package = null;
                return opened;
            }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                throw new InvalidDataException("The file could not be read as an Excel workbook. "
                    + "It may be password-protected or damaged, or its extension may not match its content.", ex);
            }
            finally
            {
                package?.Dispose();
            }
        }

        private ExcelWorksheet Sheet(string name)
        {
            ExcelWorksheet sheet = package.Workbook.Worksheets.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.Ordinal));
            if (sheet == null) throw new InvalidDataException("The sheet \"" + name + "\" is no longer in the workbook. Read the workbook again.");
            return sheet;
        }

        /// <summary>Columns and data rows of <paramref name="sheetName"/> with headers in <paramref name="headerRow"/>.</summary>
        internal SheetLayout Layout(string sheetName, int headerRow)
        {
            if (headerRow < 1 || headerRow > MaximumHeaderRow) throw new ArgumentOutOfRangeException(nameof(headerRow));
            ExcelWorksheet sheet = Sheet(sheetName);
            int lastColumn = 0, lastRow = 0;
            foreach (ExcelRangeBase cell in UsedCells(sheet))
            {
                if (cell.End.Column > lastColumn) lastColumn = cell.End.Column;
                if (cell.Start.Row > lastRow) lastRow = cell.Start.Row;
            }
            var columns = new List<ExportColumn>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int number = 1; number <= lastColumn; number++)
            {
                string header = (sheet.Cells[headerRow, number].Text ?? string.Empty).Trim();
                bool hasData = header.Length > 0 || ColumnHasValues(sheet, number, headerRow + 1, lastRow);
                if (!hasData) continue;                                  // a fully empty column is not offered
                string name = header.Length > 0 ? header : "Column " + ColumnLetters(number);
                string unique = name;
                for (int copy = 2; !used.Add(unique); copy++) unique = name + " (" + copy.ToString(CultureInfo.InvariantCulture) + ")";
                columns.Add(new ExportColumn(number, unique));
            }
            return new SheetLayout(sheet.Name, headerRow, columns, Math.Max(0, lastRow - headerRow));
        }

        /// <summary>Cells that hold a value (formatting-only cells do not count as data).</summary>
        private static IEnumerable<ExcelRangeBase> UsedCells(ExcelWorksheet sheet)
        {
            if (sheet.Dimension == null) yield break;
            foreach (ExcelRangeBase cell in sheet.Cells[sheet.Dimension.Address])
                if (HasValue(cell.Value)) yield return cell;
        }

        private static bool ColumnHasValues(ExcelWorksheet sheet, int column, int fromRow, int toRow)
        {
            if (toRow < fromRow) return false;
            foreach (ExcelRangeBase cell in sheet.Cells[fromRow, column, toRow, column])
                if (HasValue(cell.Value)) return true;
            return false;
        }

        private static bool HasValue(object value)
        {
            if (value == null) return false;
            var text = value as string;
            return text == null || text.Trim().Length > 0;
        }

        internal static string ColumnLetters(int number)
        {
            string letters = string.Empty;
            for (int n = number; n > 0; n = (n - 1) / 26) letters = (char)('A' + (n - 1) % 26) + letters;
            return letters;
        }

        /// <summary>
        /// The number of rows an export keeps. <paramref name="value"/> must already be valid
        /// (see <see cref="LimitProblem"/>); a percentage is rounded up so at least one row is kept.
        /// </summary>
        internal static int RowsToKeep(RowLimit limit, int value, int available)
        {
            if (available < 0) throw new ArgumentOutOfRangeException(nameof(available));
            switch (limit)
            {
                case RowLimit.AllRows: return available;
                case RowLimit.TopRows: return Math.Min(Math.Max(value, 0), available);
                case RowLimit.TopPercent:
                    if (available == 0 || value <= 0) return 0;
                    return (int)Math.Min(available, Math.Ceiling(available * (decimal)Math.Min(value, 100) / 100m));
                default: throw new ArgumentOutOfRangeException(nameof(limit));
            }
        }

        /// <summary>Why the row limit cannot be used, or null when it can. Shown beside the field.</summary>
        internal static string LimitProblem(RowLimit limit, string text, int available, string sheet)
        {
            if (available <= 0) return (string.IsNullOrEmpty(sheet) ? "The sheet" : sheet) + " has no data rows below the header row.";
            if (limit == RowLimit.AllRows) return null;
            int value;
            bool whole = int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out value);
            if (limit == RowLimit.TopRows)
                return whole && value >= 1 && value <= available ? null
                    : (string.IsNullOrEmpty(sheet) ? "The sheet" : sheet) + " has " + available.ToString("N0", CultureInfo.CurrentCulture)
                      + " data rows. Enter a whole number from 1 to " + available.ToString("N0", CultureInfo.CurrentCulture) + ".";
            return whole && value >= 1 && value <= 100 ? null : "Enter a whole percentage from 1 to 100.";
        }

        /// <summary>The first rows that will be saved, as shown text, with a SrNo. column first (P1).</summary>
        internal DataTable Preview(ExportPlan plan, int rows = PreviewRows)
        {
            ExcelWorksheet sheet = Sheet(plan.Sheet);
            var table = new DataTable("Preview") { Locale = CultureInfo.CurrentCulture };
            table.Columns.Add("SrNo.", typeof(int));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "SrNo." };
            foreach (ExportColumn column in plan.Columns)
            {
                // a column may itself be called "SrNo." (identity reports are); DataTable names must be unique
                string name = column.Header;
                for (int copy = 2; !names.Add(name); copy++) name = column.Header + " (" + copy.ToString(CultureInfo.InvariantCulture) + ")";
                table.Columns.Add(name, typeof(string));
            }
            int count = Math.Min(Math.Max(rows, 0), plan.Rows);
            for (int r = 1; r <= count; r++)
            {
                DataRow row = table.NewRow();
                row[0] = r;
                for (int c = 0; c < plan.Columns.Count; c++)
                    row[c + 1] = sheet.Cells[plan.HeaderRow + r, plan.Columns[c].Number].Text ?? string.Empty;
                table.Rows.Add(row);
            }
            return table;
        }

        /// <summary>
        /// Writes the header row and the first <see cref="ExportPlan.Rows"/> rows of the chosen columns to a new
        /// workbook at <paramref name="path"/>. Formulas are saved as their last calculated values, because the
        /// cells they point at may not be exported. Number and date formats are always kept so values stay readable;
        /// <see cref="ExportPlan.KeepFormatting"/> also keeps fonts, fills, borders, alignment and column widths (F1).
        /// </summary>
        internal void Save(string path, ExportPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (plan.Columns == null || plan.Columns.Count == 0) throw new ArgumentException("Choose at least one column.", nameof(plan));
            ExcelWorksheet source = Sheet(plan.Sheet);
            string headerProblem = HeaderProblem(plan.Columns);
            if (headerProblem != null) throw new ArgumentException(headerProblem, nameof(plan));
            if (IsCsv(path))
            {
                SaveCsv(source, path, plan);
                return;
            }
            ExcelPackage.LicenseContext = LicenseContext.Commercial;
            using (var output = new ExcelPackage())
            {
                output.Workbook.Date1904 = source.Workbook.Date1904;   // date serials keep their meaning (1904 date system)
                ExcelWorksheet target = output.Workbook.Worksheets.Add(string.IsNullOrWhiteSpace(plan.TargetSheet) ? "Export" : plan.TargetSheet.Trim());
                int lastRow = plan.HeaderRow + plan.Rows;
                for (int c = 0; c < plan.Columns.Count; c++)
                {
                    int from = plan.Columns[c].Number, to = c + 1;
                    if (plan.KeepFormatting)
                    {
                        source.Cells[plan.HeaderRow, from, lastRow, from].Copy(target.Cells[1, to], ExcelRangeCopyOptionFlags.ExcludeFormulas);
                        double width = source.Column(from).Width;
                        if (width > 0) target.Column(to).Width = width;
                        target.Column(to).Hidden = false;
                    }
                    else
                    {
                        for (int r = plan.HeaderRow; r <= lastRow; r++)
                        {
                            ExcelRange cell = source.Cells[r, from];
                            ExcelRange into = target.Cells[r - plan.HeaderRow + 1, to];
                            into.Value = cell.Value;
                            string format = cell.Style.Numberformat.Format;
                            if (!string.IsNullOrEmpty(format) && !string.Equals(format, "General", StringComparison.OrdinalIgnoreCase))
                                into.Style.Numberformat.Format = format;
                        }
                    }
                    // the header text is the one shown under Output columns (the sheet's own unless it was renamed;
                    // a blank or repeated header of the sheet gets its column name)
                    target.Cells[1, to].Value = plan.Columns[c].Header;
                }
                if (!plan.KeepFormatting)
                {
                    target.Cells[1, 1, 1, plan.Columns.Count].Style.Font.Bold = true;
                    if (target.Dimension != null) target.Cells[target.Dimension.Address].AutoFitColumns(10, 60);
                }
                target.View.FreezePanes(2, 1);
                output.SaveAs(new FileInfo(path));
            }
        }

        /// <summary>True when the new file is a .csv (comma-separated text) and not a workbook.</summary>
        internal static bool IsCsv(string path)
        {
            return string.Equals(System.IO.Path.GetExtension(path ?? string.Empty), ".csv", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Why the headers of the new file cannot be used, or null when they can: every column needs a header
        /// and no two columns may share one (capital letters ignored), because the new file must be readable again.
        /// </summary>
        internal static string HeaderProblem(IEnumerable<ExportColumn> columns)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ExportColumn column in columns ?? Enumerable.Empty<ExportColumn>())
            {
                if (string.IsNullOrWhiteSpace(column.Header)) return "The column " + column.Name + " has no header in the new file. Type one.";
                if (!seen.Add(column.Header))
                    return "Two columns have the header \"" + column.Header + "\" in the new file. Give each column its own header.";
            }
            return null;
        }

        /// <summary>
        /// Writes the header and rows as comma-separated text (UTF-8 with a byte-order mark, so Excel reads
        /// every script). Each value is written as the sheet shows it; text has no fonts, fills or sheet name.
        /// </summary>
        private static void SaveCsv(ExcelWorksheet source, string path, ExportPlan plan)
        {
            using (var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(true)))
            {
                writer.NewLine = "\r\n";
                writer.WriteLine(WorkbookFormats.CsvLine(plan.Columns.Select(column => column.Header)));
                var fields = new string[plan.Columns.Count];
                for (int r = 1; r <= plan.Rows; r++)
                {
                    for (int c = 0; c < fields.Length; c++)
                        fields[c] = source.Cells[plan.HeaderRow + r, plan.Columns[c].Number].Text ?? string.Empty;
                    writer.WriteLine(WorkbookFormats.CsvLine(fields));
                }
            }
        }

        public void Dispose()
        {
            package.Dispose();
        }
    }
}
