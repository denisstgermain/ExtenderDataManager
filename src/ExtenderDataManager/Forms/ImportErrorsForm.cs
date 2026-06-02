using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using ExtenderDataManager.Models;

namespace ExtenderDataManager.Forms
{
    public class ImportErrorsForm : Form
    {
        private DataGridView _grid;

        public ImportErrorsForm(IList<ImportError> errors)
        {
            BuildUi();
            Populate(errors ?? new List<ImportError>());
        }

        private void BuildUi()
        {
            Text = "Erreurs d'import";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(700, 400);
            ClientSize = new Size(900, 500);
            Font = new Font("Segoe UI", 9F);

            var top = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(8) };
            Controls.Add(top);

            var exportBtn = new Button { Text = "Exporter en CSV...", Left = 8, Top = 6, Width = 150, Height = 28 };
            exportBtn.Click += ExportCsv_Click;
            top.Controls.Add(exportBtn);

            var closeBtn = new Button { Text = "Fermer", Left = 168, Top = 6, Width = 90, Height = 28, DialogResult = DialogResult.OK };
            top.Controls.Add(closeBtn);
            AcceptButton = closeBtn;
            CancelButton = closeBtn;

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                MultiSelect = true,
                ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText,
                BackgroundColor = SystemColors.Window
            };
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "RowNumber",
                HeaderText = "Ligne",
                Width = 60,
                DataPropertyName = nameof(ImportError.RowNumber),
                SortMode = DataGridViewColumnSortMode.Automatic
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "FileColumn",
                HeaderText = "Colonne fichier",
                Width = 150,
                DataPropertyName = nameof(ImportError.FileColumn),
                SortMode = DataGridViewColumnSortMode.Automatic
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "FieldName",
                HeaderText = "Champ Extender",
                Width = 180,
                DataPropertyName = nameof(ImportError.FieldName),
                SortMode = DataGridViewColumnSortMode.Automatic
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Value",
                HeaderText = "Valeur",
                Width = 150,
                DataPropertyName = nameof(ImportError.Value),
                SortMode = DataGridViewColumnSortMode.Automatic
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Message",
                HeaderText = "Erreur",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                DataPropertyName = nameof(ImportError.Message),
                SortMode = DataGridViewColumnSortMode.Automatic
            });
            Controls.Add(_grid);
            _grid.BringToFront();
        }

        private void Populate(IList<ImportError> errors)
        {
            _grid.DataSource = new BindingSource(new List<ImportError>(errors), null) { AllowNew = false };
            Text = $"Erreurs d'import — {errors.Count} ligne(s) en erreur";
        }

        private void ExportCsv_Click(object sender, EventArgs e)
        {
            using (var dlg = new SaveFileDialog
            {
                Title = "Exporter les erreurs en CSV",
                Filter = "CSV (*.csv)|*.csv",
                FileName = $"import_errors_{DateTime.Now:yyyyMMdd_HHmm}.csv"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("Ligne;Colonne fichier;Champ Extender;Valeur;Erreur");
                    foreach (DataGridViewRow row in _grid.Rows)
                    {
                        if (row.IsNewRow) continue;
                        sb.Append(CsvField(row.Cells["RowNumber"].Value)).Append(';');
                        sb.Append(CsvField(row.Cells["FileColumn"].Value)).Append(';');
                        sb.Append(CsvField(row.Cells["FieldName"].Value)).Append(';');
                        sb.Append(CsvField(row.Cells["Value"].Value)).Append(';');
                        sb.AppendLine(CsvField(row.Cells["Message"].Value));
                    }
                    File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
                    MessageBox.Show(this, "Exporté.", "OK", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "Erreur", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string CsvField(object v)
        {
            if (v == null) return "";
            var s = v.ToString();
            if (s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }
}
