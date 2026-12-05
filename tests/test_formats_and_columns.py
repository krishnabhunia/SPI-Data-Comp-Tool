"""Source contracts of #129: any Excel-type file, sheet pickers in the value compare, output columns in Export, the Tallix name."""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "SPI Data Comp Tool"


def code(name: str) -> str:
    return (APP / name).read_text(encoding="utf-8-sig")


class AnyExcelTypeFile(unittest.TestCase):
    EXTENSIONS = (".xlsx", ".xlsm", ".xltx", ".xltm", ".xls", ".xlsb", ".csv", ".tsv", ".txt")

    def test_one_place_lists_the_formats(self) -> None:
        formats = code("WorkbookFormats.cs")
        for extension in self.EXTENSIONS:
            with self.subTest(extension=extension):
                self.assertIn(f'"{extension}"', formats)
                self.assertIn(f"*{extension}", formats.split("internal const string OpenFilter", 1)[1].split(";\n\n", 1)[0])

    def test_no_workbook_chooser_is_limited_to_xlsx(self) -> None:
        # a chooser that names its own extensions would silently refuse the other formats again
        for name in ("Excel_Excel_Comparison.cs", "ExcelSheetAuditForm.cs", "WorkbookIdentityForm.cs", "CustomisedExcel.cs",
                     "Compare_Multiples_Forms.cs"):
            with self.subTest(file=name):
                source = code(name)
                self.assertNotRegex(source, r'ReadableFile\([^;]*"\.xlsx"')
                self.assertNotIn('"Excel workbooks (*.xlsx;*.xlsm)|*.xlsx;*.xlsm"', source)
                self.assertIn("WorkbookFormats.", source)

    def test_xlsx_readers_open_every_format_read_only(self) -> None:
        for name in ("ExcelAuditReader.cs", "WorkbookIdentityReader.cs", "WorkbookExport.cs"):
            with self.subTest(file=name):
                self.assertIn("WorkbookFormats.OpenRead(path", code(name))
        formats = code("WorkbookFormats.cs")
        self.assertNotIn("File.Delete(path", formats)          # only its own temporary copies are removed
        self.assertIn("RemoveConversions", formats)

    def test_the_reader_package_reads_binary_workbooks(self) -> None:
        packages = code("packages.config")
        version = re.search(r'id="ExcelDataReader" version="(\d+)\.(\d+)', packages)
        self.assertIsNotNone(version)
        self.assertGreaterEqual((int(version.group(1)), int(version.group(2))), (3, 7))   # .xlsb needs 3.7 or later
        project = code("SPI Data Comp Tool.csproj")
        self.assertIn(f"ExcelDataReader.{version.group(1)}.{version.group(2)}", project)


class SheetPickers(unittest.TestCase):
    def test_value_compare_lists_the_sheets_of_both_files(self) -> None:
        layout = (ROOT / "tools/layouts/Excel_Excel_Comparison.py").read_text(encoding="utf-8")
        designer = code("Excel_Excel_Comparison.Designer.cs")
        for picker in ("cb_SourceSheet", "cb_TargetSheet"):
            with self.subTest(picker=picker):
                self.assertIn(f'C("{picker}", new="ComboBox"', layout)
                self.assertIn(f"this.{picker}.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;", designer)
        source = code("Excel_Excel_Comparison.cs")
        self.assertNotIn("loaded.Tables[0].Copy()", source)     # the first sheet is no longer taken silently
        self.assertIn("ReadExcel.LoadWorkbook(path, null, false, skipped)", source)
        self.assertRegex(source, r"(?s)\"Load both files\".*?cb_SourceSheet, cb_TargetSheet\)")


class OutputColumns(unittest.TestCase):
    def test_both_export_modes_arrange_their_columns(self) -> None:
        workbook = code("CustomisedExcel.cs")
        for required in ("dgv_OutputColumns", "btn_MoveUp", "btn_MoveDown", "btn_ResetOutput", "WorkbookExport.HeaderProblem("):
            self.assertIn(required, workbook)
        database = code("SQL_DB_To_Excel.cs")
        self.assertIn("ColumnArrangement.Apply(table, arrangement)", database)
        self.assertIn("exportArrangements = new Dictionary<string, IList<OutputColumn>>(arrangements", database)   # the worker gets a copy
        self.assertIn('C("btn_ArrangeColumns", new="Button"', (ROOT / "tools/layouts/SQL_DB_To_Excel.py").read_text(encoding="utf-8"))

    def test_checks_are_built_and_run(self) -> None:
        project = code("SPI Data Comp Tool.csproj")
        for name in ("WorkbookFormats.cs", "ColumnArranger.cs", r"..\tests\FormatAndColumnChecks.cs"):
            self.assertIn(f'<Compile Include="{name}"', project)
        self.assertIn("FormatAndColumnChecks.Run(passed);", (ROOT / "tests/UiWorkflowChecks.cs").read_text(encoding="utf-8-sig"))


class TallixName(unittest.TestCase):
    def test_windows_and_installers_say_tallix(self) -> None:
        self.assertIn('this.Text = "Tallix";', code("MainForm.Designer.cs"))
        self.assertIn('this.lbl_Title.Text = "Tallix";', code("MainForm.Designer.cs"))
        info = code("Properties/AssemblyInfo.cs")
        self.assertIn('[assembly: AssemblyTitle("Tallix")]', info)
        self.assertIn('[assembly: AssemblyProduct("Tallix")]', info)
        self.assertIn('#define AppName "Tallix"', (ROOT / "windows/installer/SPI_Data_Comp_Tool.iss").read_text(encoding="utf-8"))
        self.assertIn('<Package Name="Tallix"', (ROOT / "windows/msi/SPI_Data_Comp_Tool.wxs").read_text(encoding="utf-8"))
        self.assertIn("<DisplayName>Tallix</DisplayName>", (ROOT / "windows/msix/AppxManifest.xml").read_text(encoding="utf-8"))

    def test_installed_copies_keep_updating_and_keep_their_settings(self) -> None:
        # the names installed copies look for must not change with the display name
        feed = code("UpdateFeedClient.cs")
        self.assertIn('"SPI_Data_Comp_Tool_" + version', feed)
        self.assertIn('"krishnabhunia/SPI-Data-Comp-Tool"', feed)
        installer = (ROOT / "windows/installer/SPI_Data_Comp_Tool.iss").read_text(encoding="utf-8")
        self.assertIn("AppId={{DF6AFF7A-0A5A-4F1E-BF54-F5301F101D26}", installer)
        self.assertIn('#define ExeName "SPI Data Comp Tool.exe"', installer)
        self.assertIn("OutputBaseFilename=SPI_Data_Comp_Tool_{#AppVersion}", installer)
        self.assertIn('Type: files; Name: "{autoprograms}\\{#OldAppName}.lnk"', installer)   # the old-name shortcut is replaced
        for name, folder in (("UiTheme.cs", '"SPI Data Comparison Tool", "theme.txt"'),
                             ("ProfileStore.cs", '"SPI Data Comparison Tool", "profile-path.txt"'),
                             ("Logs.cs", '"SPI Data Comparison Tool", "Logs"')):
            with self.subTest(file=name):
                self.assertIn(folder, code(name))


if __name__ == "__main__":
    unittest.main()
