using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SPI_Data_Comp_Tool
{
    /// <summary>
    /// Export › From a workbook (route reports.excel). Four controlled steps:
    /// 1 Workbook (any Excel-type file, any sheet, header row), 2 Columns (Find, Select all, Clear, and the
    /// Output columns list: move a column up or down, rename its header, untick it to leave it out),
    /// 3 Rows (all rows, top N rows or top N %, with a preview of the first rows), 4 Save (a new .xlsx or .csv).
    /// The source workbook is read into memory once and is never changed. One sheet per run.
    /// </summary>
    public partial class CustomisedExcel : WorkspacePageForm
    {
        private const string OrderAsSheet = "As in the sheet";
        private const string OrderAsTicked = "In the order ticked";
        private const string OrderAsArranged = "As arranged";
        private const int HeaderCell = 2;                  // the editable "Header in the new file" cell of an Output columns row

        /// <summary>A sheet in the Sheet list, with what it holds below header row 1 (or the chosen header row).</summary>
        private sealed class SheetChoice
        {
            internal SheetLayout Layout;
            public override string ToString()
            {
                return Layout.Sheet + " - " + Layout.Columns.Count.ToString("N0", CultureInfo.CurrentCulture) + " columns, "
                    + Layout.DataRows.ToString("N0", CultureInfo.CurrentCulture) + " rows";
            }
        }

        /// <summary>What the background read hands back to the window.</summary>
        private sealed class LoadedWorkbook : IDisposable
        {
            internal WorkbookExport Workbook;
            internal IList<SheetLayout> Layouts;
            public void Dispose() { Workbook?.Dispose(); }
        }

        // ------------------------------------------------------------------ controls
        private readonly StepStrip step_Strip = new StepStrip { Name = "step_Strip", Dock = DockStyle.Top };
        private readonly Panel scroll = new Panel { Name = "pnl_ExportScroll", Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8, 4, 8, 4) };
        private readonly TableLayoutPanel page = new TableLayoutPanel { Name = "tlp_Export", Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };

        private readonly GroupBox gb_Workbook = Card("gb_Workbook", "1. Workbook");
        private readonly TextBox txt_Workbook = new TextBox { Name = "txt_Workbook", Dock = DockStyle.Fill, ReadOnly = true, AccessibleName = "Excel file" };
        private readonly Button btn_ReadExcel = ActionButton("btn_ReadExcel", "Browse...");
        private readonly ComboBox cb_Sheet = new ComboBox { Name = "cb_Sheet", Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Sheet" };
        private readonly NumericUpDown nud_HeaderRow = new NumericUpDown
        {
            Name = "nud_HeaderRow", Minimum = 1, Maximum = WorkbookExport.MaximumHeaderRow, Value = 1, Width = 70, AccessibleName = "Header row"
        };
        private readonly Label lbl_WorkbookNote = Note("Choose an Excel workbook or a text file (.xlsx, .xlsm, .xls, .xlsb, .csv and more). Every sheet is listed; the first one is chosen when the file is read.", "lbl_WorkbookNote");

        private readonly GroupBox gb_Columns = Card("gb_Columns", "2. Columns to keep");
        private readonly TextBox txt_FindColumn = new TextBox { Name = "txt_FindColumn", Width = 170, AccessibleName = "Find a column" };
        private readonly Button btn_SelectAllColumns = ActionButton("btn_SelectAllColumns", "Select all");
        private readonly Button btn_ClearColumns = ActionButton("btn_ClearColumns", "Clear");
        private readonly Label lbl_ColumnCount = new Label { Name = "lbl_ColumnCount", AutoSize = true, Margin = new Padding(10, 9, 10, 0), Text = "0 of 0 columns selected" };
        private readonly ComboBox cb_ColumnOrder = new ComboBox { Name = "cb_ColumnOrder", Width = 150, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Column order" };
        private readonly CheckedListBox checkedListBox1 = new CheckedListBox
        {
            Name = "checkedListBox1", Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, MultiColumn = false,
            AccessibleName = "Columns to keep"
        };
        // Output columns: the ticked columns as the new file will hold them. Move changes the position, the last cell renames.
        private readonly Button btn_MoveUp = ActionButton("btn_MoveUp", "Move up");
        private readonly Button btn_MoveDown = ActionButton("btn_MoveDown", "Move down");
        private readonly Button btn_ResetOutput = ActionButton("btn_ResetOutput", "Reset");
        private readonly DataGridView dgv_Output = new DataGridView
        {
            Name = "dgv_OutputColumns", Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, AllowUserToOrderColumns = false, RowHeadersVisible = false, MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2, AccessibleName = "Output columns: position and header of each column in the new file"
        };

        private readonly GroupBox gb_Rows = Card("gb_Rows", "3. Rows to keep");
        private readonly RadioButton rb_AllRows = new RadioButton { Name = "rb_AllRows", Text = "All rows", AutoSize = true, Checked = true, Margin = new Padding(3, 5, 3, 3) };
        private readonly RadioButton rb_TopRows = new RadioButton { Name = "rb_TopRows", Text = "Top", AutoSize = true, Margin = new Padding(3, 5, 3, 3) };
        private readonly TextBox txt_TopRows = new TextBox { Name = "txt_TopRows", Width = 90, Text = "100", AccessibleName = "Number of rows to keep" };
        private readonly Label lbl_TopRowsRange = new Label { Name = "lbl_TopRowsRange", AutoSize = true, Margin = new Padding(3, 7, 3, 0), Text = "rows" };
        private readonly RadioButton rb_TopPercent = new RadioButton { Name = "rb_TopPercent", Text = "Top", AutoSize = true, Margin = new Padding(3, 5, 3, 3) };
        private readonly TextBox txt_TopPercent = new TextBox { Name = "txt_TopPercent", Width = 60, Text = "10", AccessibleName = "Percentage of rows to keep" };
        private readonly Label lbl_PercentRange = new Label { Name = "lbl_PercentRange", AutoSize = true, Margin = new Padding(3, 7, 3, 0), Text = "% of rows (1 to 100)" };
        private readonly Label lbl_PercentRows = new Label { Name = "lbl_PercentRows", AutoSize = true, Margin = new Padding(12, 7, 3, 0) };
        private readonly Label lbl_RowsProblem = new Label { Name = "lbl_RowsProblem", AutoSize = true, Margin = new Padding(3, 4, 3, 0) };
        private readonly Label lbl_RowsNote = Note("Rows are taken from the top of the sheet, below the header row, in the order they appear. Empty rows at the end of the sheet are not counted.", "lbl_RowsNote");

        private readonly GroupBox gb_Preview = Card("gb_Preview", "Preview");
        private readonly DataGridView dgv_Preview = new DataGridView
        {
            Name = "dgv_Preview", Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells,
            SelectionMode = DataGridViewSelectionMode.CellSelect, AccessibleName = "Preview of the rows that will be saved"
        };

        private readonly GroupBox gb_Save = Card("gb_Save", "4. Save");
        private readonly TextBox txt_Output = new TextBox { Name = "txt_Output", Dock = DockStyle.Fill, AccessibleName = "New file" };
        private readonly Button btn_SaveAs = ActionButton("btn_SaveAs", "Save as...");
        private readonly TextBox txt_TargetSheet = new TextBox { Name = "txt_TargetSheet", Dock = DockStyle.Fill, AccessibleName = "Sheet name in the new file" };
        private readonly CheckBox chk_KeepFormatting = new CheckBox
        {
            Name = "chk_KeepFormatting", Checked = true, AutoSize = false, Dock = DockStyle.Fill,
            Text = "Keep the cell formatting (fonts, fills, borders, alignment, column widths). Number and date formats are always kept."
        };
        private readonly CheckBox chk_OpenWhenSaved = new CheckBox { Name = "chk_OpenWhenSaved", Checked = true, AutoSize = false, Dock = DockStyle.Fill, Text = "Open the file when it is saved" };
        private readonly Label lbl_SaveNote = Note("The source file is only read, never changed. Formulas are saved as their values. Save as .xlsx, or as .csv for plain text. An existing file is replaced only after you confirm.", "lbl_SaveNote");

        private readonly Button btn_Check = ActionButton("btn_Check", "Check inputs");
        private readonly Button btn_CreateExcel = ActionButton("btn_CreateExcel", "Create workbook");
        private readonly Label lbl_Summary = new Label { Name = "lbl_Summary", AutoSize = true, Margin = new Padding(10, 11, 3, 0), Text = "Nothing to save yet." };

        private readonly GroupBox gb_Result = Card("gb_Result", "Saved");
        private readonly Label lbl_ResultTitle = Note(string.Empty, "lbl_ResultTitle");
        private readonly Label lbl_ResultFrom = Note(string.Empty, "lbl_ResultFrom");
        private readonly Label lbl_ResultColumns = Note(string.Empty, "lbl_ResultColumns");
        private readonly Label lbl_ResultTo = Note(string.Empty, "lbl_ResultTo");
        private readonly Button btn_OpenFile = ActionButton("btn_OpenFile", "Open file");
        private readonly Button btn_OpenFolder = ActionButton("btn_OpenFolder", "Open folder");
        private readonly Button btn_ExportAnother = ActionButton("btn_ExportAnother", "Export another sheet");

        private readonly Label lbl_Status = Note("Status: ready. Nothing has been saved yet.", "lbl_Status", true);
        private readonly ToolTip tips = new ToolTip();

        // ------------------------------------------------------------------ state
        private readonly BackgroundWorker worker = new BackgroundWorker();
        private Action<object> afterWork;
        private StepFlow steps;   // controlled steps, see BuildSteps
        private WorkbookExport workbook;
        private SheetLayout layout;
        private readonly List<string> tickOrder = new List<string>();   // ticked column names, in the order ticked (or arranged with Move up / down)
        private readonly Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.Ordinal);   // renamed headers, by column name
        private bool fillingOutput;         // the Output columns list is being filled; its cell changes are not edits
        private bool keepOutputRows;        // a header was typed in the list: refresh everything except the list itself
        private bool suppressChanges;
        private bool outputChosen;          // the user typed or chose the output file; stop suggesting a name
        private bool sheetNameChosen;       // the user typed the sheet name; stop suggesting it
        private bool created;
        private string savedPath;
        private int resultRow;

        public CustomisedExcel()
        {
            InitializeComponent();
            BuildLayout();
            HookActions();
            BuildSteps();
            UiTheme.Apply(this, btn_CreateExcel);
            RefreshRows();
            ShowResult(false);
        }

        // ------------------------------------------------------------------ small control factories
        private static GroupBox Card(string name, string caption)
        {
            return new GroupBox { Name = name, Text = caption, Dock = DockStyle.Fill, Padding = new Padding(10, 6, 10, 6), Margin = new Padding(3, 3, 3, 6) };
        }

        private static Button ActionButton(string name, string caption)
        {
            return new Button { Name = name, Text = caption, AutoSize = true, MinimumSize = new Size(96, 30), Margin = new Padding(4), UseVisualStyleBackColor = true };
        }

        /// <summary>A label that fills its cell; text that does not fit ends in "...".</summary>
        private static Label Note(string text, string name, bool wrap = false)
        {
            return new Label
            {
                Name = name, Text = text, AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = !wrap, UseMnemonic = false,
                TextAlign = wrap ? ContentAlignment.TopLeft : ContentAlignment.MiddleLeft, Margin = new Padding(3, 0, 3, 0)
            };
        }

        private static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        }

        private static TableLayoutPanel Grid(int columns, int rows, int rowHeight)
        {
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, RowCount = rows, Margin = new Padding(0) };
            for (int r = 0; r < rows; r++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight));
            return grid;
        }

        private static FlowLayoutPanel Line(params Control[] controls)
        {
            var line = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0), AutoScroll = false };
            line.Controls.AddRange(controls);
            return line;
        }

        // ------------------------------------------------------------------ layout
        private void BuildLayout()
        {
            SuspendLayout();
            cb_ColumnOrder.Items.AddRange(new object[] { OrderAsSheet, OrderAsTicked, OrderAsArranged });
            cb_ColumnOrder.SelectedIndex = 0;
            dgv_Output.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "col_OutputNumber", HeaderText = "SrNo.", ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 52
            });
            dgv_Output.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "col_OutputSource", HeaderText = "Column in the sheet", ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable
            });
            dgv_Output.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "col_OutputHeader", HeaderText = "Header in the new file (type to rename)", SortMode = DataGridViewColumnSortMode.NotSortable
            });
            lbl_RowsProblem.ForeColor = UiTheme.Readable(Color.Red);

            // 1. Workbook
            TableLayoutPanel workbookGrid = Grid(5, 3, 34);
            workbookGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            workbookGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            workbookGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
            workbookGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            workbookGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            workbookGrid.Controls.Add(Caption("Excel file"), 0, 0);
            workbookGrid.Controls.Add(txt_Workbook, 1, 0);
            workbookGrid.SetColumnSpan(txt_Workbook, 3);
            workbookGrid.Controls.Add(btn_ReadExcel, 4, 0);
            workbookGrid.Controls.Add(Caption("Sheet"), 0, 1);
            workbookGrid.Controls.Add(cb_Sheet, 1, 1);
            workbookGrid.Controls.Add(Caption("Header row"), 2, 1);
            workbookGrid.Controls.Add(nud_HeaderRow, 3, 1);
            workbookGrid.Controls.Add(lbl_WorkbookNote, 0, 2);
            workbookGrid.SetColumnSpan(lbl_WorkbookNote, 5);
            gb_Workbook.Controls.Add(workbookGrid);

            // 2. Columns
            // two short tool lines, so nothing is cut off when the workspace is at its narrowest
            // left: tick the columns to keep; right: the Output columns list (position and header in the new file)
            var columnsGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Margin = new Padding(0) };
            columnsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            columnsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            columnsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            columnsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            columnsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var findLabel = new Label { Text = "Find", AutoSize = true, Margin = new Padding(3, 9, 3, 0) };
            var orderLabel = new Label { Text = "Column order", AutoSize = true, Margin = new Padding(3, 7, 3, 0) };
            txt_FindColumn.Margin = new Padding(3, 6, 6, 3);
            cb_ColumnOrder.Margin = new Padding(3, 3, 3, 3);
            FlowLayoutPanel findLine = Line(findLabel, txt_FindColumn, btn_SelectAllColumns, btn_ClearColumns, lbl_ColumnCount);
            columnsGrid.Controls.Add(findLine, 0, 0);
            columnsGrid.SetColumnSpan(findLine, 2);
            columnsGrid.Controls.Add(Line(orderLabel, cb_ColumnOrder), 0, 1);
            columnsGrid.Controls.Add(Line(btn_MoveUp, btn_MoveDown, btn_ResetOutput), 1, 1);
            checkedListBox1.Margin = new Padding(3, 3, 8, 3);
            columnsGrid.Controls.Add(checkedListBox1, 0, 2);
            columnsGrid.Controls.Add(dgv_Output, 1, 2);
            gb_Columns.Controls.Add(columnsGrid);

            // 3. Rows
            TableLayoutPanel rowsGrid = Grid(1, 5, 30);
            txt_TopRows.Margin = new Padding(3, 4, 3, 3);
            txt_TopPercent.Margin = new Padding(3, 4, 3, 3);
            rowsGrid.Controls.Add(Line(rb_AllRows), 0, 0);
            rowsGrid.Controls.Add(Line(rb_TopRows, txt_TopRows, lbl_TopRowsRange), 0, 1);
            rowsGrid.Controls.Add(Line(rb_TopPercent, txt_TopPercent, lbl_PercentRange, lbl_PercentRows), 0, 2);
            rowsGrid.Controls.Add(Line(lbl_RowsProblem), 0, 3);
            rowsGrid.Controls.Add(lbl_RowsNote, 0, 4);
            gb_Rows.Controls.Add(rowsGrid);

            gb_Preview.Controls.Add(dgv_Preview);

            // 4. Save
            TableLayoutPanel saveGrid = Grid(3, 5, 32);
            saveGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            saveGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            saveGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            saveGrid.Controls.Add(Caption("New file"), 0, 0);
            saveGrid.Controls.Add(txt_Output, 1, 0);
            saveGrid.Controls.Add(btn_SaveAs, 2, 0);
            saveGrid.Controls.Add(Caption("Sheet name in the new file"), 0, 1);
            saveGrid.Controls.Add(txt_TargetSheet, 1, 1);
            saveGrid.Controls.Add(chk_KeepFormatting, 0, 2);
            saveGrid.SetColumnSpan(chk_KeepFormatting, 3);
            saveGrid.Controls.Add(chk_OpenWhenSaved, 0, 3);
            saveGrid.SetColumnSpan(chk_OpenWhenSaved, 3);
            saveGrid.Controls.Add(lbl_SaveNote, 0, 4);
            saveGrid.SetColumnSpan(lbl_SaveNote, 3);
            gb_Save.Controls.Add(saveGrid);

            // Saved (E2)
            TableLayoutPanel resultGrid = Grid(1, 5, 26);
            lbl_ResultTitle.Font = new Font(Font, FontStyle.Bold);
            resultGrid.Controls.Add(lbl_ResultTitle, 0, 0);
            resultGrid.Controls.Add(lbl_ResultFrom, 0, 1);
            resultGrid.Controls.Add(lbl_ResultColumns, 0, 2);
            resultGrid.Controls.Add(lbl_ResultTo, 0, 3);
            resultGrid.RowStyles[4].Height = 40;
            resultGrid.Controls.Add(Line(btn_OpenFile, btn_OpenFolder, btn_ExportAnother), 0, 4);
            gb_Result.Controls.Add(resultGrid);

            var heights = new[] { 140, 360, 190, 200, 210, 46, 0, 52 };
            page.RowCount = heights.Length;
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in heights) page.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            page.Controls.Add(gb_Workbook, 0, 0);
            page.Controls.Add(gb_Columns, 0, 1);
            page.Controls.Add(gb_Rows, 0, 2);
            page.Controls.Add(gb_Preview, 0, 3);
            page.Controls.Add(gb_Save, 0, 4);
            page.Controls.Add(Line(btn_Check, btn_CreateExcel, lbl_Summary), 0, 5);
            resultRow = 6;
            page.Controls.Add(gb_Result, 0, resultRow);
            page.Controls.Add(lbl_Status, 0, 7);

            scroll.Controls.Add(page);
            Controls.Add(step_Strip);
            Controls.Add(scroll);
            scroll.BringToFront();   // the filling panel is laid out last, below the strip

            tips.SetToolTip(btn_SelectAllColumns, "Tick every column shown (Find narrows the list).");
            tips.SetToolTip(btn_ClearColumns, "Untick every column shown (Find narrows the list).");
            tips.SetToolTip(cb_ColumnOrder, "As in the sheet keeps the sheet's column order; In the order ticked uses the order you ticked them; Move up / Move down arrange them by hand.");
            tips.SetToolTip(btn_MoveUp, "Move the selected output column one place earlier in the new file.");
            tips.SetToolTip(btn_MoveDown, "Move the selected output column one place later in the new file.");
            tips.SetToolTip(btn_ResetOutput, "Back to the sheet's own column order and headers. Ticks are kept.");
            tips.SetToolTip(dgv_Output, "The columns of the new file, in this order. Type in the last cell to rename a header; untick a column on the left to leave it out.");
            tips.SetToolTip(nud_HeaderRow, "The row that holds the column names. Rows below it are data.");
            ResumeLayout(true);
        }

        private void HookActions()
        {
            worker.DoWork += (sender, e) => e.Result = ((Func<object>)e.Argument)();
            worker.RunWorkerCompleted += WorkCompleted;
            btn_ReadExcel.Click += (sender, e) => Guard(ChooseWorkbook);
            cb_Sheet.SelectedIndexChanged += (sender, e) => { if (!suppressChanges) Guard(ReloadLayout); };
            nud_HeaderRow.ValueChanged += (sender, e) => { if (!suppressChanges) Guard(ReloadLayout); };
            txt_FindColumn.TextChanged += (sender, e) => Guard(FillColumnList);
            btn_SelectAllColumns.Click += (sender, e) => Guard(() => TickShown(true));
            btn_ClearColumns.Click += (sender, e) => Guard(() => TickShown(false));
            cb_ColumnOrder.SelectedIndexChanged += (sender, e) => Guard(InputsChanged);
            btn_MoveUp.Click += (sender, e) => Guard(() => MoveOutput(-1));
            btn_MoveDown.Click += (sender, e) => Guard(() => MoveOutput(1));
            btn_ResetOutput.Click += (sender, e) => Guard(ResetOutput);
            dgv_Output.CellValueChanged += (sender, e) => Guard(() => OutputHeaderEdited(e.RowIndex, e.ColumnIndex));
            dgv_Output.SelectionChanged += (sender, e) => RefreshMoveButtons();
            checkedListBox1.ItemCheck += ColumnTicked;
            // each option sits in its own line panel, so WinForms does not group them: untick the others by hand
            RadioButton[] limits = { rb_AllRows, rb_TopRows, rb_TopPercent };
            foreach (RadioButton choice in limits)
                choice.CheckedChanged += (sender, e) =>
                {
                    var picked = (RadioButton)sender;
                    if (!picked.Checked) return;
                    foreach (RadioButton other in limits) if (!ReferenceEquals(other, picked)) other.Checked = false;
                    Guard(InputsChanged);
                };
            txt_TopRows.TextChanged += (sender, e) => Guard(() => ChooseLimit(rb_TopRows));
            txt_TopPercent.TextChanged += (sender, e) => Guard(() => ChooseLimit(rb_TopPercent));
            txt_Output.TextChanged += (sender, e) => { if (!suppressChanges) { outputChosen = true; Guard(InputsChanged); } };
            txt_TargetSheet.TextChanged += (sender, e) => { if (!suppressChanges) { sheetNameChosen = true; Guard(InputsChanged); } };
            chk_KeepFormatting.CheckedChanged += (sender, e) => Guard(InputsChanged);
            btn_SaveAs.Click += (sender, e) => Guard(ChooseOutput);
            btn_Check.Click += (sender, e) => Guard(CheckInputs);
            btn_CreateExcel.Click += btn_CreateExcel_Click;
            btn_OpenFile.Click += (sender, e) => Guard(() => OpenSaved(false));
            btn_OpenFolder.Click += (sender, e) => Guard(() => OpenSaved(true));
            btn_ExportAnother.Click += (sender, e) => Guard(ExportAnother);
        }

        /// <summary>Controlled steps: Workbook, Columns, Rows, Save. A step unlocks when the one before is done.</summary>
        private void BuildSteps()
        {
            steps = new StepFlow(this, step_Strip)
                .Add("Workbook", "Read the Excel workbook and choose the sheet", () => layout != null && layout.Columns.Count > 0 && layout.DataRows > 0,
                    btn_ReadExcel, cb_Sheet, nud_HeaderRow)
                .Add("Columns", "Tick the columns to keep; arrange and rename them under Output columns",
                    () => SelectedColumns().Count > 0 && WorkbookExport.HeaderProblem(SelectedColumns()) == null, gb_Columns)
                .Add("Rows", "Choose how many rows to keep", () => RowsProblem() == null, gb_Rows, gb_Preview)
                .Add("Save", "Choose where to save and create the workbook", () => created, gb_Save, btn_Check, btn_CreateExcel)
                .Workers(worker);
            steps.Refresh();
        }

        // ------------------------------------------------------------------ state the checks read
        internal SheetLayout CurrentLayout { get { return layout; } }

        internal bool IsWorking { get { return worker.IsBusy; } }

        /// <summary>The ticked columns in the chosen column order, each with the header it gets in the new file.</summary>
        internal IList<ExportColumn> SelectedColumns()
        {
            if (layout == null) return new List<ExportColumn>();
            var byName = layout.Columns.ToDictionary(c => c.Name, StringComparer.Ordinal);
            IEnumerable<ExportColumn> chosen;
            if (string.Equals(cb_ColumnOrder.SelectedItem as string, OrderAsSheet, StringComparison.Ordinal))
            {
                var ticked = new HashSet<string>(tickOrder, StringComparer.Ordinal);
                chosen = layout.Columns.Where(c => ticked.Contains(c.Name));
            }
            else chosen = tickOrder.Where(byName.ContainsKey).Select(name => byName[name]);   // as ticked, or as arranged
            return chosen.Select(column =>
            {
                string header;
                return headers.TryGetValue(column.Name, out header) ? column.Renamed(header) : column;
            }).ToList();
        }

        private RowLimit Limit
        {
            get { return rb_TopRows.Checked ? RowLimit.TopRows : rb_TopPercent.Checked ? RowLimit.TopPercent : RowLimit.AllRows; }
        }

        private TextBox LimitField
        {
            get { return Limit == RowLimit.TopPercent ? txt_TopPercent : txt_TopRows; }
        }

        private string RowsProblem()
        {
            if (layout == null) return "Read a workbook first.";
            return WorkbookExport.LimitProblem(Limit, LimitField.Text, layout.DataRows, layout.Sheet);
        }

        private int RowsToSave()
        {
            if (layout == null || RowsProblem() != null) return 0;
            int value;
            int.TryParse(LimitField.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out value);
            return WorkbookExport.RowsToKeep(Limit, value, layout.DataRows);
        }

        private string RowsWords()
        {
            switch (Limit)
            {
                case RowLimit.TopRows: return "top " + LimitField.Text.Trim() + " rows";
                case RowLimit.TopPercent: return "top " + LimitField.Text.Trim() + "%";
                default: return "all rows";
            }
        }

        internal ExportPlan CurrentPlan()
        {
            return new ExportPlan
            {
                Sheet = layout?.Sheet, HeaderRow = layout?.HeaderRow ?? 1, Columns = SelectedColumns(), Rows = RowsToSave(),
                TargetSheet = txt_TargetSheet.Text.Trim(), KeepFormatting = chk_KeepFormatting.Checked
            };
        }

        // ------------------------------------------------------------------ 1. workbook
        private void ChooseWorkbook()
        {
            if (!FormValidation.Check(this, () => FormValidation.IsBusy(worker, btn_ReadExcel), DisplayMessage)) return;
            string chosen;
            using (var dialog = new OpenFileDialog
            {
                Title = "Choose the workbook to export from",
                Filter = WorkbookFormats.OpenFilter,
                CheckFileExists = true,
                FileName = string.Empty,
            })
            {
                if (!string.IsNullOrEmpty(txt_Workbook.Text)) dialog.InitialDirectory = Path.GetDirectoryName(txt_Workbook.Text);
                if (dialog.ShowDialog(this) != DialogResult.OK) { DisplayMessage("No workbook was chosen."); return; }
                chosen = dialog.FileName;
            }
            string path = null;
            if (!FormValidation.Check(this, () => path = FormValidation.ReadableFile(chosen, btn_ReadExcel, "Workbook", WorkbookFormats.Extensions), DisplayMessage)) return;
            Run("Reading " + Path.GetFileName(path) + " ...", () =>
            {
                var loaded = new LoadedWorkbook { Workbook = WorkbookExport.Open(path) };
                try { loaded.Layouts = FirstLayouts(loaded.Workbook); }
                catch { loaded.Dispose(); throw; }
                return loaded;
            }, result =>
            {
                var loaded = (LoadedWorkbook)result;
                ShowWorkbook(loaded.Workbook, loaded.Layouts);
            });
        }

        /// <summary>What every sheet holds below header row 1, for the Sheet list.</summary>
        internal static IList<SheetLayout> FirstLayouts(WorkbookExport opened)
        {
            return opened.SheetNames.Select(name => opened.Layout(name, 1)).ToList();
        }

        /// <summary>Shows a workbook that has been read; the window owns it from now on.</summary>
        internal void ShowWorkbook(WorkbookExport opened, IList<SheetLayout> layouts)
        {
            if (opened == null) throw new ArgumentNullException(nameof(opened));
            ReleaseWorkbook();
            workbook = opened;
            suppressChanges = true;
            try
            {
                txt_Workbook.Text = opened.Path;
                cb_Sheet.Items.Clear();
                foreach (SheetLayout sheet in layouts) cb_Sheet.Items.Add(new SheetChoice { Layout = sheet });
                int first = Math.Max(0, layouts.ToList().FindIndex(l => l.DataRows > 0 && l.Columns.Count > 0));
                cb_Sheet.SelectedIndex = layouts.Count > 0 ? first : -1;
                nud_HeaderRow.Value = 1;
                outputChosen = false;
                sheetNameChosen = false;
            }
            finally { suppressChanges = false; }
            tickOrder.Clear();
            headers.Clear();
            ShowLayout(layouts.Count > 0 ? layouts[cb_Sheet.SelectedIndex] : null);
            lbl_WorkbookNote.Text = "Loaded: " + WorkbookFormats.Describe(opened.Path) + ", " + layouts.Count.ToString("N0", CultureInfo.CurrentCulture)
                + (layouts.Count == 1 ? " sheet." : " sheets.") + " Every sheet is listed; choose the one to export.";
            DisplayMessage("Read " + Path.GetFileName(opened.Path) + " - " + layouts.Count.ToString("N0", CultureInfo.CurrentCulture)
                + (layouts.Count == 1 ? " sheet." : " sheets."));
        }

        /// <summary>The sheet or the header row changed: read the sheet's columns again (in the background).</summary>
        private void ReloadLayout()
        {
            var choice = cb_Sheet.SelectedItem as SheetChoice;
            if (workbook == null || choice == null) return;
            if (!FormValidation.Check(this, () => FormValidation.IsBusy(worker, cb_Sheet), DisplayMessage)) return;
            WorkbookExport reading = workbook;
            string sheet = choice.Layout.Sheet;
            int header = (int)nud_HeaderRow.Value;
            Run("Reading the columns of " + sheet + " ...", () => reading.Layout(sheet, header), result =>
            {
                if (!ReferenceEquals(reading, workbook)) return;      // another workbook was read meanwhile
                var read = (SheetLayout)result;
                if (header == 1) choice.Layout = read;               // the list shows header-row-1 counts
                ShowLayout(read);
                DisplayMessage("Sheet " + read.Sheet + " - " + read.Columns.Count.ToString("N0", CultureInfo.CurrentCulture) + " columns, "
                    + read.DataRows.ToString("N0", CultureInfo.CurrentCulture) + " data rows below header row "
                    + read.HeaderRow.ToString(CultureInfo.CurrentCulture) + ".");
            });
        }

        /// <summary>Shows a sheet's columns. Ticked columns that still exist stay ticked (R2: keep choices that still fit).</summary>
        internal void ShowLayout(SheetLayout shown)
        {
            layout = shown;
            if (layout != null)
            {
                var names = new HashSet<string>(layout.Columns.Select(c => c.Name), StringComparer.Ordinal);
                tickOrder.RemoveAll(name => !names.Contains(name));
                foreach (string renamed in headers.Keys.Where(name => !names.Contains(name)).ToList()) headers.Remove(renamed);
            }
            else
            {
                tickOrder.Clear();
                headers.Clear();
            }
            if (!sheetNameChosen && layout != null) SetQuietly(txt_TargetSheet, SafeSheetName(layout.Sheet));
            FillColumnList();
            RefreshRows();
            InputsChanged();
        }

        private static string SafeSheetName(string name)
        {
            string safe = new string((name ?? string.Empty).Select(ch => "[]:*?/\\".IndexOf(ch) >= 0 || char.IsControl(ch) ? '_' : ch).ToArray()).Trim().Trim('\'');
            if (safe.Length > 31) safe = safe.Substring(0, 31).TrimEnd('\'');
            return safe.Length == 0 ? "Export" : safe;
        }

        // ------------------------------------------------------------------ 2. columns
        private void FillColumnList()
        {
            string find = txt_FindColumn.Text.Trim();
            var ticked = new HashSet<string>(tickOrder, StringComparer.Ordinal);
            suppressChanges = true;
            checkedListBox1.BeginUpdate();
            try
            {
                checkedListBox1.Items.Clear();
                if (layout != null)
                    foreach (ExportColumn column in layout.Columns)
                        if (find.Length == 0 || column.Name.IndexOf(find, StringComparison.CurrentCultureIgnoreCase) >= 0)
                            checkedListBox1.Items.Add(column, ticked.Contains(column.Name));
            }
            finally
            {
                checkedListBox1.EndUpdate();
                suppressChanges = false;
            }
            RefreshColumnCount();
        }

        private void ColumnTicked(object sender, ItemCheckEventArgs e)
        {
            if (suppressChanges) return;
            string name = Convert.ToString(checkedListBox1.Items[e.Index], CultureInfo.InvariantCulture);
            tickOrder.Remove(name);
            if (e.NewValue == CheckState.Checked) tickOrder.Add(name);
            Guard(InputsChanged);
        }

        private void TickShown(bool tick)
        {
            suppressChanges = true;
            try
            {
                for (int i = 0; i < checkedListBox1.Items.Count; i++)
                {
                    string name = Convert.ToString(checkedListBox1.Items[i], CultureInfo.InvariantCulture);
                    if (tick && !tickOrder.Contains(name)) tickOrder.Add(name);
                    if (!tick) tickOrder.Remove(name);
                    checkedListBox1.SetItemChecked(i, tick);
                }
            }
            finally { suppressChanges = false; }
            InputsChanged();
        }

        private void RefreshColumnCount()
        {
            int total = layout?.Columns.Count ?? 0;
            int shown = checkedListBox1.Items.Count;
            lbl_ColumnCount.Text = SelectedColumns().Count.ToString("N0", CultureInfo.CurrentCulture) + " of "
                + total.ToString("N0", CultureInfo.CurrentCulture) + " columns selected"
                + (shown < total ? " (" + shown.ToString("N0", CultureInfo.CurrentCulture) + " shown)" : string.Empty);
        }

        // ------------------------------------------------------------------ 2b. output columns (position and header in the new file)
        /// <summary>Lists the ticked columns as the new file will hold them. The selected column stays selected.</summary>
        private void FillOutputGrid()
        {
            // a header still being typed is taken first (its change refreshes everything except this list)
            if (dgv_Output.IsCurrentCellInEditMode) dgv_Output.EndEdit();
            IList<ExportColumn> columns = SelectedColumns();
            string selected = dgv_Output.CurrentRow?.Tag as string;
            fillingOutput = true;
            try
            {
                dgv_Output.Rows.Clear();
                for (int i = 0; i < columns.Count; i++)
                {
                    int row = dgv_Output.Rows.Add((i + 1).ToString(CultureInfo.CurrentCulture), columns[i].Name, columns[i].Header);
                    dgv_Output.Rows[row].Tag = columns[i].Name;
                }
            }
            finally { fillingOutput = false; }
            SelectOutput(selected);
            RefreshMoveButtons();
        }

        private void SelectOutput(string name)
        {
            if (name == null) return;
            foreach (DataGridViewRow row in dgv_Output.Rows)
                if (string.Equals(row.Tag as string, name, StringComparison.Ordinal))
                {
                    // which row is selected is a convenience: never let it stop an export
                    try { dgv_Output.CurrentCell = row.Cells[HeaderCell]; }
                    catch (InvalidOperationException) { }
                    return;
                }
        }

        private void RefreshMoveButtons()
        {
            int index = dgv_Output.CurrentRow?.Index ?? -1, count = dgv_Output.Rows.Count;
            btn_MoveUp.Enabled = index > 0;
            btn_MoveDown.Enabled = index >= 0 && index < count - 1;
            btn_ResetOutput.Enabled = headers.Count > 0 || !string.Equals(cb_ColumnOrder.SelectedItem as string, OrderAsSheet, StringComparison.Ordinal);
        }

        /// <summary>Moves the selected output column one place up (-1) or down (+1) in the new file.</summary>
        internal void MoveOutput(int step)
        {
            DataGridViewRow current = dgv_Output.CurrentRow;
            if (current == null)
            {
                DisplayMessage("Select a column in the Output columns list first.");
                return;
            }
            dgv_Output.EndEdit();
            List<string> order = SelectedColumns().Select(c => c.Name).ToList();
            int from = current.Index, to = from + step;
            if (from >= order.Count || to < 0 || to >= order.Count) return;
            string name = order[from];
            order.RemoveAt(from);
            order.Insert(to, name);
            tickOrder.Clear();
            tickOrder.AddRange(order);
            bool was = suppressChanges;
            suppressChanges = true;
            try { cb_ColumnOrder.SelectedItem = OrderAsArranged; }
            finally { suppressChanges = was; }
            InputsChanged();
            SelectOutput(name);
            RefreshMoveButtons();
        }

        /// <summary>Back to the sheet's own column order and headers; the ticks stay.</summary>
        internal void ResetOutput()
        {
            dgv_Output.CancelEdit();
            headers.Clear();
            bool was = suppressChanges;
            suppressChanges = true;
            try { cb_ColumnOrder.SelectedItem = OrderAsSheet; }
            finally { suppressChanges = was; }
            InputsChanged();
            DisplayMessage("The output columns are in the sheet's order with the sheet's headers again.");
        }

        /// <summary>A header was typed in the Output columns list. An emptied header goes back to the sheet's own.</summary>
        private void OutputHeaderEdited(int rowIndex, int columnIndex)
        {
            if (fillingOutput || rowIndex < 0 || columnIndex != HeaderCell) return;
            DataGridViewRow row = dgv_Output.Rows[rowIndex];
            string name = row.Tag as string;
            if (name == null) return;
            string typed = (Convert.ToString(row.Cells[HeaderCell].Value, CultureInfo.CurrentCulture) ?? string.Empty).Trim();
            if (typed.Length == 0 || string.Equals(typed, name, StringComparison.Ordinal)) headers.Remove(name);
            else headers[name] = typed;
            fillingOutput = true;
            try { row.Cells[HeaderCell].Value = typed.Length == 0 ? name : typed; }
            finally { fillingOutput = false; }
            keepOutputRows = true;        // the list already shows the new header: do not rebuild it while a cell is being left
            try { InputsChanged(); }
            finally { keepOutputRows = false; }
            RefreshMoveButtons();
        }

        // ------------------------------------------------------------------ 3. rows and preview
        private void ChooseLimit(RadioButton choice)
        {
            if (!suppressChanges && !choice.Checked) choice.Checked = true;   // typing a number chooses its option
            else InputsChanged();
        }

        private void RefreshRows()
        {
            int available = layout?.DataRows ?? 0;
            string count = available.ToString("N0", CultureInfo.CurrentCulture);
            rb_AllRows.Text = layout == null ? "All rows" : "All rows (" + count + ")";
            lbl_TopRowsRange.Text = layout == null ? "rows" : "rows (1 to " + count + ")";
            string problem = layout == null ? null : RowsProblem();
            lbl_RowsProblem.Text = problem ?? string.Empty;
            lbl_PercentRows.Text = Limit == RowLimit.TopPercent && problem == null && layout != null
                ? "= " + RowsToSave().ToString("N0", CultureInfo.CurrentCulture) + " rows (rounded up)" : string.Empty;
        }

        private void RefreshPreview()
        {
            var old = dgv_Preview.DataSource as DataTable;
            ExportPlan plan = CurrentPlan();
            if (workbook == null || layout == null || plan.Columns.Count == 0 || plan.Rows == 0)
            {
                dgv_Preview.DataSource = null;
                gb_Preview.Text = "Preview - " + (layout == null ? "read a workbook first"
                    : plan.Columns.Count == 0 ? "tick at least one column" : "choose a valid number of rows");
            }
            else
            {
                dgv_Preview.DataSource = workbook.Preview(plan);
                gb_Preview.Text = "Preview - first " + Math.Min(WorkbookExport.PreviewRows, plan.Rows).ToString(CultureInfo.CurrentCulture)
                    + " of the " + plan.Rows.ToString("N0", CultureInfo.CurrentCulture) + " rows that will be saved";
            }
            old?.Dispose();
        }

        // ------------------------------------------------------------------ 4. save
        private void ChooseOutput()
        {
            using (var dialog = new SaveFileDialog
            {
                Title = "Save the new workbook as",
                Filter = "Excel workbook (*.xlsx)|*.xlsx|CSV text, comma-separated (*.csv)|*.csv",
                DefaultExt = "xlsx",
                AddExtension = true,
                OverwritePrompt = false,        // Create asks before an existing file is replaced
                CheckFileExists = false,
            })
            {
                string current = txt_Output.Text.Trim();
                if (current.Length > 0)
                {
                    try
                    {
                        dialog.InitialDirectory = Path.GetDirectoryName(Path.GetFullPath(current));
                        dialog.FileName = Path.GetFileName(current);
                    }
                    catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { }
                }
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                txt_Output.Text = dialog.FileName;     // marks the output as chosen
            }
        }

        private string SuggestedOutput()
        {
            if (workbook == null || layout == null) return string.Empty;
            string folder = Path.GetDirectoryName(workbook.Path) ?? string.Empty;
            string name = Path.GetFileNameWithoutExtension(workbook.Path) + " - " + layout.Sheet + " - " + RowsWords();
            name = new string(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray()).Trim().TrimEnd('.');
            return Path.Combine(folder, name + ".xlsx");
        }

        /// <summary>The chosen sheet, columns and rows can be exported (does not look at the output file).</summary>
        internal void ValidateExportInput()
        {
            FormValidation.Require(workbook != null && layout != null, btn_ReadExcel, "Read a workbook first.");
            FormValidation.Require(layout.Columns.Count > 0, cb_Sheet, "The sheet " + layout.Sheet + " has no columns. Choose another sheet.");
            FormValidation.Require(layout.DataRows > 0, nud_HeaderRow, "The sheet " + layout.Sheet + " has no data rows below header row "
                + layout.HeaderRow.ToString(CultureInfo.CurrentCulture) + ". Choose another sheet or header row.");
            FormValidation.Require(SelectedColumns().Count > 0, checkedListBox1, "No column is ticked. Tick at least one column to keep.");
            string headerProblem = WorkbookExport.HeaderProblem(SelectedColumns());
            FormValidation.Require(headerProblem == null, dgv_Output, headerProblem);
            string problem = RowsProblem();
            FormValidation.Require(problem == null, LimitField, problem);
            FormValidation.WorksheetName(txt_TargetSheet.Text.Trim(), txt_TargetSheet);
        }

        /// <summary>The output file, checked: an .xlsx or .csv in an existing folder that is not the source workbook.</summary>
        internal string ValidateOutput()
        {
            FormValidation.Require(!string.IsNullOrWhiteSpace(txt_Output.Text), txt_Output, "Choose where to save the new workbook.");
            string output = FormValidation.OutputFile(txt_Output.Text.Trim(), txt_Output, "New file", ".xlsx", ".csv");
            FormValidation.DifferentFiles(output, workbook?.Path, txt_Output);
            return output;
        }

        private void CheckInputs()
        {
            if (!FormValidation.Check(this, () => { ValidateExportInput(); ValidateOutput(); }, DisplayMessage)) return;
            ExportPlan plan = CurrentPlan();
            DisplayMessage("Inputs are fine. Create workbook will save " + plan.Rows.ToString("N0", CultureInfo.CurrentCulture) + " rows × "
                + plan.Columns.Count.ToString(CultureInfo.CurrentCulture) + " columns.");
        }

        private void btn_CreateExcel_Click(object sender, EventArgs e)
        {
            try
            {
                string output = null;
                if (!FormValidation.Check(this, () =>
                {
                    FormValidation.IsBusy(worker, btn_CreateExcel);
                    ValidateExportInput();
                    output = ValidateOutput();
                }, DisplayMessage)) return;
                if (File.Exists(output) && !ConfirmReplace(output))
                {
                    DisplayMessage("Not saved. The existing file was kept.");
                    return;
                }
                ExportPlan plan = CurrentPlan();
                WorkbookExport source = workbook;
                var watch = Stopwatch.StartNew();
                Run("Saving " + plan.Rows.ToString("N0", CultureInfo.CurrentCulture) + " rows × " + plan.Columns.Count.ToString(CultureInfo.CurrentCulture)
                    + " columns to " + Path.GetFileName(output) + " ...", () =>
                {
                    FormValidation.WriteAtomically(output, temporary => source.Save(temporary, plan));
                    return output;
                }, result => Saved((string)result, plan, watch.Elapsed));
            }
            catch (Exception ex)
            {
                DisplayError(ex);
            }
        }

        private bool ConfirmReplace(string path)
        {
            return MessageBox.Show(this, "Replace the existing file?\r\n\r\n" + path + "\r\n\r\nThe source workbook is not changed.",
                "Confirm replacement", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        /// <summary>Shows what was saved (E2) and opens the file when asked.</summary>
        internal void Saved(string path, ExportPlan plan, TimeSpan elapsed)
        {
            savedPath = path;
            created = true;
            lbl_ResultTitle.Text = "Saved " + plan.Rows.ToString("N0", CultureInfo.CurrentCulture) + " rows × "
                + plan.Columns.Count.ToString(CultureInfo.CurrentCulture) + " columns";
            lbl_ResultFrom.Text = "From   " + Path.GetFileName(workbook?.Path) + " › " + plan.Sheet + " (" + RowsWords() + " of "
                + (layout?.DataRows ?? 0).ToString("N0", CultureInfo.CurrentCulture) + " rows, header row "
                + plan.HeaderRow.ToString(CultureInfo.CurrentCulture) + ")";
            lbl_ResultColumns.Text = "Columns   " + string.Join(", ", plan.Columns.Select(c =>
                string.Equals(c.Header, c.Name, StringComparison.Ordinal) ? c.Name : c.Name + " → " + c.Header));
            lbl_ResultTo.Text = WorkbookExport.IsCsv(path) ? "To   " + path + "   (comma-separated text)"
                : "To   " + path + " › " + plan.TargetSheet + (plan.KeepFormatting ? "   (formatting kept)" : "   (plain values)");
            foreach (Label line in new[] { lbl_ResultFrom, lbl_ResultColumns, lbl_ResultTo }) tips.SetToolTip(line, line.Text);
            ShowResult(true);
            steps.Refresh();
            DisplayMessage("File saved in " + elapsed.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture) + " s: " + path);
            if (chk_OpenWhenSaved.Checked) OpenSaved(false);
        }

        private void ShowResult(bool show)
        {
            gb_Result.Visible = show;
            page.RowStyles[resultRow].Height = show ? 170 : 0;
        }

        private void OpenSaved(bool folder)
        {
            if (string.IsNullOrEmpty(savedPath) || !File.Exists(savedPath))
            {
                DisplayMessage("The saved file is no longer there.");
                return;
            }
            if (SelfTest.IsRunning) return;      // build checks never start another program
            if (folder) Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + savedPath + "\"") { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo(savedPath) { UseShellExecute = true });
        }

        /// <summary>Keeps the workbook and starts again at the sheet choice (S1: one sheet per run).</summary>
        private void ExportAnother()
        {
            created = false;
            outputChosen = false;
            sheetNameChosen = false;
            ShowResult(false);
            if (layout != null) SetQuietly(txt_TargetSheet, SafeSheetName(layout.Sheet));
            InputsChanged();
            cb_Sheet.Focus();
            DisplayMessage("Choose the next sheet to export.");
        }

        // ------------------------------------------------------------------ shared
        /// <summary>Any input changed: the last save no longer matches, so refresh the counts, preview and suggestions.</summary>
        private void InputsChanged()
        {
            if (suppressChanges) return;
            if (created) { created = false; ShowResult(false); }
            if (!outputChosen) SetQuietly(txt_Output, SuggestedOutput());
            RefreshColumnCount();
            if (!keepOutputRows) FillOutputGrid();
            RefreshRows();
            RefreshPreview();
            ExportPlan plan = CurrentPlan();
            lbl_Summary.Text = WorkbookExport.HeaderProblem(plan.Columns)
                ?? (plan.Columns.Count > 0 && plan.Rows > 0
                    ? "Will save " + plan.Rows.ToString("N0", CultureInfo.CurrentCulture) + " rows × " + plan.Columns.Count.ToString(CultureInfo.CurrentCulture) + " columns"
                    : "Nothing to save yet.");
            steps?.Later();
        }

        private void SetQuietly(TextBox box, string text)
        {
            bool was = suppressChanges;
            suppressChanges = true;
            try { box.Text = text; }
            finally { suppressChanges = was; }
        }

        private void Run(string message, Func<object> job, Action<object> done)
        {
            afterWork = done;
            DisplayMessage(message);
            worker.RunWorkerAsync(job);
            steps.Refresh();      // every step control is disabled while the worker runs
        }

        private void WorkCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            Action<object> done = afterWork;
            afterWork = null;
            if (IsDisposed || Disposing)
            {
                (e.Error == null ? e.Result as IDisposable : null)?.Dispose();
                return;
            }
            if (e.Error != null) { DisplayError(e.Error); return; }
            try { done?.Invoke(e.Result); }
            catch (Exception ex) { DisplayError(ex); }
        }

        private void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex) { DisplayError(ex); }
        }

        private void ReleaseWorkbook()
        {
            var old = dgv_Preview.DataSource as DataTable;
            dgv_Preview.DataSource = null;
            old?.Dispose();
            workbook?.Dispose();
            workbook = null;
            layout = null;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!e.Cancel && worker.IsBusy && !CompletingWorkspaceClose)
            {
                e.Cancel = true;
                DisplayMessage("Wait until the workbook has been read or saved, then close the window.");
            }
        }

        private void DisplayMessage(string str_Msg)
        {
            try
            {
                lbl_Status.ForeColor = UiTheme.Readable(Color.Black);
                lbl_Status.Text = "Status: " + Common_Data.RedactConnectionCredentials(str_Msg);
            }
            catch (Exception ex)
            {
                DisplayError(ex);
            }
        }

        private void DisplayError(Exception ex)
        {
            try
            {
                lbl_Status.Text = "Status: " + Common_Data.RedactConnectionCredentials(ex.Message.ToString());
                lbl_Status.ForeColor = UiTheme.Readable(Color.Red);
            }
            catch (Exception ex1)
            {
                lbl_Status.Text = Common_Data.RedactConnectionCredentials(ex1.Message.ToString());
            }
        }
    }
}
