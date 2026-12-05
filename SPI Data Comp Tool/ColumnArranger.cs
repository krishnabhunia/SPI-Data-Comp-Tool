using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SPI_Data_Comp_Tool
{
    /// <summary>One column of a table as the Excel file will hold it: kept or left out, and under which header.</summary>
    internal sealed class OutputColumn
    {
        internal OutputColumn(string source, string header = null, bool keep = true)
        {
            Source = source ?? string.Empty;
            Header = string.IsNullOrWhiteSpace(header) ? Source : header.Trim();
            Keep = keep;
        }

        /// <summary>The column's name in the table.</summary>
        internal string Source { get; }

        /// <summary>The header written to the Excel file (the table's own name unless it was renamed).</summary>
        internal string Header { get; }

        /// <summary>False leaves the column out of the Excel file.</summary>
        internal bool Keep { get; }
    }

    /// <summary>
    /// Output columns of Export › From a database: the order in the list is the order in the Excel file.
    /// No window code; <see cref="ColumnArrangerDialog"/> edits a list and the export applies it.
    /// </summary>
    internal static class ColumnArrangement
    {
        /// <summary>Every column of <paramref name="table"/>, kept, in table order, under its own name.</summary>
        internal static IList<OutputColumn> FromTable(DataTable table)
        {
            if (table == null) throw new ArgumentNullException(nameof(table));
            return table.Columns.Cast<DataColumn>().Select(column => new OutputColumn(column.ColumnName)).ToList();
        }

        /// <summary>
        /// An earlier arrangement brought up to date with the table's columns as they are now: columns that still
        /// exist keep their place, header and tick; columns that are gone are dropped; new columns are added last.
        /// </summary>
        internal static IList<OutputColumn> Merge(IList<OutputColumn> earlier, IList<OutputColumn> current)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));
            if (earlier == null) return current.ToList();
            var now = new HashSet<string>(current.Select(column => column.Source), StringComparer.Ordinal);
            var merged = earlier.Where(column => now.Contains(column.Source)).ToList();
            var known = new HashSet<string>(merged.Select(column => column.Source), StringComparer.Ordinal);
            merged.AddRange(current.Where(column => !known.Contains(column.Source)));
            return merged;
        }

        /// <summary>True when nothing was changed: every column kept, in this order, under its own name.</summary>
        internal static bool IsDefault(IList<OutputColumn> columns, IList<OutputColumn> tableOrder)
        {
            if (columns == null) return true;
            if (tableOrder == null || columns.Count != tableOrder.Count) return false;
            for (int i = 0; i < columns.Count; i++)
                if (!columns[i].Keep || !string.Equals(columns[i].Source, tableOrder[i].Source, StringComparison.Ordinal)
                    || !string.Equals(columns[i].Header, columns[i].Source, StringComparison.Ordinal)) return false;
            return true;
        }

        /// <summary>
        /// Why the arrangement cannot be used, or null when it can: at least one column is kept, and the kept
        /// columns have headers that differ from each other (capital letters ignored).
        /// </summary>
        internal static string Problem(IList<OutputColumn> columns)
        {
            if (columns == null || !columns.Any(column => column.Keep)) return "Keep at least one column.";
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (OutputColumn column in columns.Where(column => column.Keep))
            {
                if (string.IsNullOrWhiteSpace(column.Header)) return "The column " + column.Source + " has no header. Type one.";
                if (!seen.Add(column.Header)) return "Two kept columns have the header \"" + column.Header + "\". Give each column its own header.";
            }
            return null;
        }

        /// <summary>
        /// Arranges <paramref name="table"/> itself: unticked columns are removed, the others take the order of the
        /// list and its headers. A column added to the table after it was arranged stays, after the arranged ones.
        /// </summary>
        internal static void Apply(DataTable table, IList<OutputColumn> columns)
        {
            if (table == null) throw new ArgumentNullException(nameof(table));
            if (columns == null) return;
            string problem = Problem(columns);
            if (problem != null) throw new InvalidDataException(problem);
            foreach (OutputColumn column in columns)
                if (!table.Columns.Contains(column.Source) || !string.Equals(table.Columns[column.Source].ColumnName, column.Source, StringComparison.Ordinal))
                    throw new InvalidDataException("The table " + table.TableName + " no longer has the column " + column.Source
                        + ". Open Arrange columns for this table again.");
            foreach (OutputColumn column in columns.Where(column => !column.Keep)) table.Columns.Remove(column.Source);
            List<OutputColumn> kept = columns.Where(column => column.Keep).ToList();
            for (int i = 0; i < kept.Count; i++) table.Columns[kept[i].Source].SetOrdinal(i);
            // a header may be another column's old name, so rename through names that cannot clash
            var arranged = new HashSet<string>(kept.Select(column => column.Source), StringComparer.Ordinal);
            var taken = new HashSet<string>(table.Columns.Cast<DataColumn>().Where(c => !arranged.Contains(c.ColumnName)).Select(c => c.ColumnName),
                StringComparer.OrdinalIgnoreCase);
            foreach (OutputColumn column in kept)
                if (taken.Contains(column.Header))
                    throw new InvalidDataException("The table " + table.TableName + " already has a column called " + column.Header
                        + ". Open Arrange columns for this table again.");
            DataColumn[] targets = kept.Select(column => table.Columns[column.Source]).ToArray();
            foreach (DataColumn target in targets) target.ColumnName = "__tallix_" + Guid.NewGuid().ToString("N");
            for (int i = 0; i < targets.Length; i++)
            {
                targets[i].ColumnName = kept[i].Header;
                targets[i].Caption = kept[i].Header;
            }
        }
    }

    /// <summary>
    /// Arrange columns: a list of one table's columns. Untick a column to leave it out of the Excel file, move it
    /// up or down to change its position, type in the last cell to rename its header. OK is refused until at
    /// least one column is kept and the kept headers differ from each other.
    /// </summary>
    internal sealed class ColumnArrangerDialog : Form
    {
        private const int KeepCell = 1, SourceCell = 2, HeaderCell = 3;

        private readonly Label lbl_Note = new Label { Name = "lbl_ArrangeNote", Dock = DockStyle.Fill, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Button btn_Up = Tool("btn_ArrangeUp", "Move up");
        private readonly Button btn_Down = Tool("btn_ArrangeDown", "Move down");
        private readonly Button btn_All = Tool("btn_ArrangeAll", "Select all");
        private readonly Button btn_None = Tool("btn_ArrangeNone", "Clear");
        private readonly Button btn_Reset = Tool("btn_ArrangeReset", "Reset");
        private readonly DataGridView grid = new DataGridView
        {
            Name = "dgv_Arrange", Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            AllowUserToOrderColumns = false, RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
            AccessibleName = "Columns of the Excel file"
        };
        private readonly Label lbl_Problem = new Label { Name = "lbl_ArrangeProblem", Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Button btn_OK = Tool("btn_ArrangeOK", "OK");
        private readonly Button btn_Cancel = Tool("btn_ArrangeCancel", "Cancel");
        private IList<OutputColumn> tableOrder = new List<OutputColumn>();
        private bool filling;

        public ColumnArrangerDialog()
        {
            Name = "ColumnArrangerDialog";
            Text = "Arrange columns";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(640, 520);
            MinimumSize = new Size(520, 380);
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9F);

            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "col_ArrangeNumber", HeaderText = "SrNo.", ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 52
            });
            grid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                Name = "col_ArrangeKeep", HeaderText = "Keep", SortMode = DataGridViewColumnSortMode.NotSortable,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 52
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "col_ArrangeSource", HeaderText = "Column in the table", ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "col_ArrangeHeader", HeaderText = "Header in the Excel file (type to rename)", SortMode = DataGridViewColumnSortMode.NotSortable
            });

            var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            tools.Controls.AddRange(new Control[] { btn_Up, btn_Down, btn_All, btn_None, btn_Reset });
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0) };
            buttons.Controls.AddRange(new Control[] { btn_Cancel, btn_OK });
            var foot = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
            foot.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foot.Controls.Add(lbl_Problem, 0, 0);
            foot.Controls.Add(buttons, 1, 0);
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(10) };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            page.Controls.Add(lbl_Note, 0, 0);
            page.Controls.Add(tools, 0, 1);
            page.Controls.Add(grid, 0, 2);
            page.Controls.Add(foot, 0, 3);
            Controls.Add(page);

            btn_Up.Click += (sender, e) => MoveRow(-1);
            btn_Down.Click += (sender, e) => MoveRow(1);
            btn_All.Click += (sender, e) => KeepAll(true);
            btn_None.Click += (sender, e) => KeepAll(false);
            btn_Reset.Click += (sender, e) => Fill(tableOrder);
            btn_OK.Click += (sender, e) => Accept();
            btn_Cancel.Click += (sender, e) => { DialogResult = DialogResult.Cancel; Close(); };
            // a tick counts at once, without leaving the cell first
            grid.CurrentCellDirtyStateChanged += (sender, e) =>
            {
                if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged += (sender, e) => { if (!filling) ShowProblem(); };
            grid.SelectionChanged += (sender, e) => RefreshTools();
            CancelButton = btn_Cancel;
            lbl_Note.Text = "Untick a column to leave it out of the Excel file. Move up and Move down change its position. Type in the last cell to rename its header.";
            UiTheme.Apply(this, btn_OK);
            lbl_Problem.ForeColor = UiTheme.Readable(Color.Red);
            RefreshTools();
        }

        private static Button Tool(string name, string caption)
        {
            return new Button { Name = name, Text = caption, AutoSize = true, MinimumSize = new Size(92, 30), Margin = new Padding(0, 4, 8, 4), UseVisualStyleBackColor = true };
        }

        /// <summary>The arrangement when the window was closed with OK.</summary>
        internal IList<OutputColumn> Result { get; private set; }

        /// <summary>Shows the columns of <paramref name="table"/>. <paramref name="tableColumns"/> is the table's own order, which Reset goes back to.</summary>
        internal void ShowColumns(string table, IList<OutputColumn> columns, IList<OutputColumn> tableColumns)
        {
            Text = "Arrange columns - " + table;
            tableOrder = (tableColumns ?? columns ?? new List<OutputColumn>()).Select(column => new OutputColumn(column.Source)).ToList();
            Fill(columns ?? tableOrder);
        }

        private void Fill(IList<OutputColumn> columns)
        {
            filling = true;
            try
            {
                grid.Rows.Clear();
                foreach (OutputColumn column in columns)
                {
                    int row = grid.Rows.Add(string.Empty, column.Keep, column.Source, column.Header);
                    grid.Rows[row].Tag = column.Source;
                }
                Renumber();
            }
            finally { filling = false; }
            ShowProblem();
            RefreshTools();
        }

        private void Renumber()
        {
            for (int i = 0; i < grid.Rows.Count; i++) grid.Rows[i].Cells[0].Value = (i + 1).ToString(CultureInfo.CurrentCulture);
        }

        /// <summary>The list as it stands now, in its order.</summary>
        internal IList<OutputColumn> Current()
        {
            var columns = new List<OutputColumn>();
            foreach (DataGridViewRow row in grid.Rows)
                columns.Add(new OutputColumn(row.Tag as string, Convert.ToString(row.Cells[HeaderCell].Value, CultureInfo.CurrentCulture),
                    Convert.ToBoolean(row.Cells[KeepCell].Value ?? false, CultureInfo.InvariantCulture)));
            return columns;
        }

        /// <summary>Moves the selected column one place up (-1) or down (+1).</summary>
        internal void MoveRow(int step)
        {
            DataGridViewRow row = grid.CurrentRow;
            if (row == null) return;
            grid.EndEdit();
            int from = row.Index, to = from + step;
            if (to < 0 || to >= grid.Rows.Count) return;
            filling = true;
            try
            {
                grid.Rows.RemoveAt(from);
                grid.Rows.Insert(to, row);
                Renumber();
            }
            finally { filling = false; }
            try { grid.CurrentCell = grid.Rows[to].Cells[HeaderCell]; }
            catch (InvalidOperationException) { }
            RefreshTools();
        }

        private void KeepAll(bool keep)
        {
            grid.EndEdit();
            filling = true;
            try { foreach (DataGridViewRow row in grid.Rows) row.Cells[KeepCell].Value = keep; }
            finally { filling = false; }
            ShowProblem();
        }

        private void RefreshTools()
        {
            int index = grid.CurrentRow?.Index ?? -1;
            btn_Up.Enabled = index > 0;
            btn_Down.Enabled = index >= 0 && index < grid.Rows.Count - 1;
        }

        private string ShowProblem()
        {
            string problem = grid.Rows.Count == 0 ? null : ColumnArrangement.Problem(Current());
            lbl_Problem.Text = problem ?? string.Empty;
            return problem;
        }

        /// <summary>OK: takes the list when it can be used; otherwise the reason stays beside the buttons.</summary>
        internal bool Accept()
        {
            grid.EndEdit();
            if (ShowProblem() != null) return false;
            Result = Current();
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }
    }
}
