using ExcelDataReader;
using OfficeOpenXml;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace SPI_Data_Comp_Tool
{
    /// <summary>What kind of file a workbook path names, by its extension.</summary>
    internal enum WorkbookKind
    {
        /// <summary>.xlsx or .xlsm: read as it is, with its formatting.</summary>
        OpenXml,
        /// <summary>.xltx or .xltm: an Excel template; read with its formatting.</summary>
        Template,
        /// <summary>.xls (Excel 97-2003) or .xlsb (binary): values only.</summary>
        Legacy,
        /// <summary>.csv, .tsv or .txt: one table of text values.</summary>
        Text,
        Unsupported,
    }

    /// <summary>
    /// Every Excel-type file the app opens (F1): .xlsx, .xlsm, .xltx, .xltm, .xls, .xlsb, .csv, .tsv and .txt.
    /// One place holds the extension list, the Browse filter and the two ways of reading:
    /// <see cref="ReadTables"/> gives the values of every sheet, and <see cref="OpenRead"/> gives a stream
    /// that the .xlsx readers (EPPlus, Open XML SDK) can open whatever the format of the file is.
    /// A file is only ever read; conversions are written to the temporary folder and removed when the app closes.
    /// </summary>
    internal static class WorkbookFormats
    {
        private static readonly string[] openXml = { ".xlsx", ".xlsm" };
        private static readonly string[] templates = { ".xltx", ".xltm" };
        private static readonly string[] legacy = { ".xls", ".xlsb" };
        private static readonly string[] text = { ".csv", ".tsv", ".txt" };

        /// <summary>Every extension a workbook chooser accepts, for <see cref="FormValidation.ReadableFile"/>.</summary>
        internal static readonly string[] Extensions = openXml.Concat(templates).Concat(legacy).Concat(text).ToArray();

        /// <summary>The extensions as words, for notes and messages.</summary>
        internal const string Names = ".xlsx, .xlsm, .xltx, .xltm, .xls, .xlsb, .csv, .tsv or .txt";

        /// <summary>The Browse filter of every workbook chooser.</summary>
        internal const string OpenFilter =
            "All supported files|*.xlsx;*.xlsm;*.xltx;*.xltm;*.xls;*.xlsb;*.csv;*.tsv;*.txt"
            + "|Excel workbooks (*.xlsx;*.xlsm;*.xltx;*.xltm)|*.xlsx;*.xlsm;*.xltx;*.xltm"
            + "|Excel 97-2003 and binary workbooks (*.xls;*.xlsb)|*.xls;*.xlsb"
            + "|Text files (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt";

        private static readonly object gate = new object();
        private static readonly Dictionary<string, string> converted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static string folder;

        internal static WorkbookKind Kind(string path)
        {
            string extension;
            try { extension = Path.GetExtension(path ?? string.Empty); }
            catch (ArgumentException) { return WorkbookKind.Unsupported; }
            if (Has(openXml, extension)) return WorkbookKind.OpenXml;
            if (Has(templates, extension)) return WorkbookKind.Template;
            if (Has(legacy, extension)) return WorkbookKind.Legacy;
            if (Has(text, extension)) return WorkbookKind.Text;
            return WorkbookKind.Unsupported;
        }

        private static bool Has(string[] list, string extension)
        {
            return list.Any(item => string.Equals(item, extension, StringComparison.OrdinalIgnoreCase));
        }

        internal static bool IsSupported(string path) { return Kind(path) != WorkbookKind.Unsupported; }

        /// <summary>Fonts, fills, borders and layout can be read from the file (an .xls, .xlsb or text file gives values only).</summary>
        internal static bool KeepsFormatting(string path)
        {
            WorkbookKind kind = Kind(path);
            return kind == WorkbookKind.OpenXml || kind == WorkbookKind.Template;
        }

        /// <summary>The format in words, shown after a file is read.</summary>
        internal static string Describe(string path)
        {
            string extension = (Path.GetExtension(path ?? string.Empty) ?? string.Empty).ToLowerInvariant();
            switch (Kind(path))
            {
                case WorkbookKind.OpenXml: return "Excel workbook (" + extension + ")";
                case WorkbookKind.Template: return "Excel template (" + extension + ")";
                case WorkbookKind.Legacy:
                    return (extension == ".xls" ? "Excel 97-2003 workbook (.xls)" : "Excel binary workbook (.xlsb)") + ", values only";
                case WorkbookKind.Text: return "Text file (" + extension + "), every value read as text";
                default: return "Unsupported file";
            }
        }

        /// <summary>Why the file cannot be opened, in the words every chooser uses.</summary>
        internal static string UnsupportedMessage(string path)
        {
            return Path.GetFileName(path ?? string.Empty) + ": choose an " + Names + " file.";
        }

        // ------------------------------------------------------------------ values of every sheet
        /// <summary>
        /// The values of every sheet, one table per sheet in workbook order, named after the sheet. Nothing is
        /// treated as a header: the first row of a table is the first row of the sheet. A text file gives one
        /// table named after the file; its separator (comma, semicolon, tab or pipe) and encoding (a byte-order
        /// mark, else UTF-8, else Windows-1252) are detected.
        /// </summary>
        internal static DataSet ReadTables(string path)
        {
            WorkbookKind kind = Kind(path);
            if (kind == WorkbookKind.Unsupported) throw new InvalidDataException(UnsupportedMessage(path));
            DataSet tables = null;
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length == 0) throw new InvalidDataException("The file " + Path.GetFileName(path) + " is empty.");
                    using (IExcelDataReader reader = CreateReader(stream, kind, path))
                        tables = reader.AsDataSet();
                }
                if (kind == WorkbookKind.Text && tables.Tables.Count > 0)
                    tables.Tables[0].TableName = TextSheetName(path);
                return tables;
            }
            catch (Exception ex) when (!(ex is IOException) && !(ex is UnauthorizedAccessException) && !(ex is InvalidDataException) && !(ex is OutOfMemoryException))
            {
                tables?.Dispose();
                throw new InvalidDataException("The file " + Path.GetFileName(path) + " could not be read as " + Article(kind)
                    + ". It may be password-protected or damaged, or its extension may not match its content.", ex);
            }
            catch
            {
                tables?.Dispose();
                throw;
            }
        }

        /// <summary>The sheet names in workbook order. A text file has one sheet, named after the file.</summary>
        internal static IList<string> SheetNames(string path)
        {
            WorkbookKind kind = Kind(path);
            if (kind == WorkbookKind.Unsupported) throw new InvalidDataException(UnsupportedMessage(path));
            if (kind == WorkbookKind.Text) return new[] { TextSheetName(path) };
            var names = new List<string>();
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (IExcelDataReader reader = CreateReader(stream, kind, path))
                {
                    do { names.Add(reader.Name); } while (reader.NextResult());
                }
            }
            catch (Exception ex) when (!(ex is IOException) && !(ex is UnauthorizedAccessException) && !(ex is OutOfMemoryException))
            {
                throw new InvalidDataException("The file " + Path.GetFileName(path) + " could not be read as " + Article(kind)
                    + ". It may be password-protected or damaged, or its extension may not match its content.", ex);
            }
            return names;
        }

        private static string Article(WorkbookKind kind)
        {
            return kind == WorkbookKind.Text ? "a text file" : "an Excel workbook";
        }

        private static IExcelDataReader CreateReader(Stream stream, WorkbookKind kind, string path)
        {
            var configuration = new ExcelReaderConfiguration { FallbackEncoding = Encoding.GetEncoding(1252) };
            if (kind != WorkbookKind.Text) return ExcelReaderFactory.CreateReader(stream, configuration);
            // a .tsv is tab-separated by definition; other text files are probed for the separator that fits
            configuration.AutodetectSeparators = string.Equals(Path.GetExtension(path), ".tsv", StringComparison.OrdinalIgnoreCase)
                ? new[] { '\t' } : new[] { ',', ';', '\t', '|' };
            return ExcelReaderFactory.CreateCsvReader(stream, configuration);
        }

        /// <summary>A text file's one sheet is named after the file, made safe for a worksheet name.</summary>
        internal static string TextSheetName(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path ?? string.Empty) ?? string.Empty;
            name = new string(name.Select(ch => "[]:*?/\\".IndexOf(ch) >= 0 || char.IsControl(ch) ? '_' : ch).ToArray()).Trim().Trim('\'');
            if (name.Length > 31) name = name.Substring(0, 31).TrimEnd('\'');
            return name.Length == 0 ? "Sheet1" : name;
        }

        /// <summary>
        /// The workbook <paramref name="name"/> (a file name without extension) in <paramref name="directory"/>,
        /// whichever supported extension it has: .xlsx first, then the others in the order of <see cref="Extensions"/>.
        /// Null when there is none.
        /// </summary>
        internal static string FindInFolder(string directory, string name)
        {
            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(name)) return null;
            foreach (string extension in Extensions)
            {
                string candidate = Path.Combine(directory, name + extension);
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        // ------------------------------------------------------------------ a stream the .xlsx readers can open
        /// <summary>
        /// Opens the workbook for a reader that understands .xlsx only. An .xlsx or .xlsm is opened as it is,
        /// with <paramref name="share"/>. Any other format is first converted to a temporary .xlsx (a template
        /// keeps its formatting; an .xls, .xlsb or text file gives its values) and that copy is opened.
        /// The conversion is kept until the file changes or the app closes, so reading the same file again is quick.
        /// </summary>
        internal static FileStream OpenRead(string path, FileShare share = FileShare.Read)
        {
            WorkbookKind kind = Kind(path);
            if (kind == WorkbookKind.Unsupported) throw new InvalidDataException(UnsupportedMessage(path));
            if (kind == WorkbookKind.OpenXml) return new FileStream(path, FileMode.Open, FileAccess.Read, share);
            return new FileStream(Converted(path, kind), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }

        private static string Converted(string path, WorkbookKind kind)
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new FileNotFoundException("The file " + info.Name + " no longer exists.", path);
            string key = info.FullName + "|" + info.Length.ToString(CultureInfo.InvariantCulture) + "|"
                + info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            lock (gate)
            {
                string known;
                if (converted.TryGetValue(key, out known) && File.Exists(known)) return known;
                if (folder == null)
                {
                    folder = Path.Combine(Path.GetTempPath(), "tallix-converted-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(folder);
                    AppDomain.CurrentDomain.ProcessExit += (sender, e) => RemoveConversions();
                }
                string target = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".xlsx");
                try
                {
                    if (kind == WorkbookKind.Template) TemplateToWorkbook(path, target);
                    else ValuesToWorkbook(path, target);
                }
                catch
                {
                    try { File.Delete(target); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    throw;
                }
                converted[key] = target;
                return target;
            }
        }

        /// <summary>Deletes the temporary conversions. Called when the app closes; safe to call at any time.</summary>
        internal static void RemoveConversions()
        {
            lock (gate)
            {
                converted.Clear();
                if (folder == null) return;
                try { Directory.Delete(folder, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                folder = null;
            }
        }

        /// <summary>
        /// A template differs from a workbook only in the content type of its main part, so a copy with that
        /// one type changed is a workbook with every value, formula and format of the template.
        /// </summary>
        private static void TemplateToWorkbook(string source, string target)
        {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                if (input.Length == 0) throw new InvalidDataException("The file " + Path.GetFileName(source) + " is empty.");
                input.CopyTo(output);
                output.Position = 0;
                try
                {
                    using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
                    {
                        ZipArchiveEntry entry = zip.GetEntry("[Content_Types].xml");
                        if (entry == null) throw new InvalidDataException("The file " + Path.GetFileName(source) + " is not an Excel template.");
                        string types;
                        using (var reader = new StreamReader(entry.Open(), Encoding.UTF8)) types = reader.ReadToEnd();
                        types = types
                            .Replace("application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml",
                                     "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")
                            .Replace("application/vnd.ms-excel.template.macroEnabled.main+xml",
                                     "application/vnd.ms-excel.sheet.macroEnabled.main+xml");
                        entry.Delete();
                        ZipArchiveEntry replaced = zip.CreateEntry("[Content_Types].xml", System.IO.Compression.CompressionLevel.Optimal);
                        using (var writer = new StreamWriter(replaced.Open(), new UTF8Encoding(false))) writer.Write(types);
                    }
                }
                catch (InvalidDataException ex) when (ex.InnerException == null && !ex.Message.StartsWith("The file ", StringComparison.Ordinal))
                {
                    throw new InvalidDataException("The file " + Path.GetFileName(source)
                        + " could not be read as an Excel template. It may be password-protected or damaged.", ex);
                }
            }
        }

        /// <summary>Writes the values of every sheet of an .xls, .xlsb or text file to a new .xlsx (dates stay dates).</summary>
        private static void ValuesToWorkbook(string source, string target)
        {
            ExcelPackage.LicenseContext = LicenseContext.Commercial;
            using (DataSet tables = ReadTables(source))
            using (var package = new ExcelPackage())
            {
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (DataTable table in tables.Tables)
                {
                    string name = string.IsNullOrWhiteSpace(table.TableName) ? "Sheet" : table.TableName;
                    if (name.Length > 31) name = name.Substring(0, 31);
                    string unique = name;
                    for (int copy = 2; !used.Add(unique); copy++)
                    {
                        string suffix = " (" + copy.ToString(CultureInfo.InvariantCulture) + ")";
                        unique = name.Substring(0, Math.Min(name.Length, 31 - suffix.Length)) + suffix;
                    }
                    ExcelWorksheet sheet = package.Workbook.Worksheets.Add(unique);
                    if (table.Rows.Count == 0 || table.Columns.Count == 0) continue;
                    sheet.Cells[1, 1].LoadFromDataTable(table, false);
                    for (int c = 0; c < table.Columns.Count; c++)
                        for (int r = 0; r < table.Rows.Count; r++)
                        {
                            object value = table.Rows[r][c];
                            if (value is DateTime)
                                sheet.Cells[r + 1, c + 1].Style.Numberformat.Format =
                                    ((DateTime)value).TimeOfDay == TimeSpan.Zero ? "yyyy-mm-dd" : "yyyy-mm-dd hh:mm:ss";
                            else if (value is TimeSpan)
                                sheet.Cells[r + 1, c + 1].Style.Numberformat.Format = "[h]:mm:ss";
                        }
                }
                if (package.Workbook.Worksheets.Count == 0) package.Workbook.Worksheets.Add("Sheet1");
                package.SaveAs(new FileInfo(target));
            }
        }

        // ------------------------------------------------------------------ text output
        /// <summary>One CSV field: quoted when it holds a comma, a quote, a line break or outer spaces (RFC 4180).</summary>
        internal static string CsvField(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            bool quote = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 || value[0] == ' ' || value[value.Length - 1] == ' ';
            return quote ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }

        /// <summary>One CSV line (without the line break).</summary>
        internal static string CsvLine(IEnumerable<string> fields)
        {
            return string.Join(",", fields.Select(CsvField));
        }
    }
}
