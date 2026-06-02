using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ExtenderDataManager.Models;

namespace ExtenderDataManager.Forms
{
    // Prévisualisation à plat : une ligne = un changement (un delta de champ, ou un statut
    // Ignored/Error pour les records sans deltas). Record_ID et clés sont visibles sur chaque
    // ligne pour qu'on puisse parcourir la liste sans cliquer. Scroll horizontal automatique.
    public class ImportPreviewForm : Form
    {
        private DataGridView _grid;
        private Label _summary;
        private List<RecordChange> _changes;

        public ImportPreviewForm(List<RecordChange> changes)
        {
            _changes = changes ?? new List<RecordChange>();
            BuildUi();
            Populate();
        }

        private void BuildUi()
        {
            Text = "Prévisualisation de l'import";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(900, 500);
            ClientSize = new Size(1280, 700);
            Font = new Font("Segoe UI", 9F);

            var top = new Panel { Dock = DockStyle.Top, Height = 60, Padding = new Padding(12) };
            Controls.Add(top);
            _summary = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = new Font(Font, FontStyle.Bold)
            };
            top.Controls.Add(_summary);

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = true,
                ScrollBars = ScrollBars.Both,
                BackgroundColor = SystemColors.Window,
                ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText
            };
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Row", HeaderText = "Ligne", Width = 60 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Action", HeaderText = "Action", Width = 80 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RecordId", HeaderText = "Record_ID", Width = 90 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Keys",
                HeaderText = "Clés / Identifiants",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                MinimumWidth = 180
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Type", HeaderText = "Type", Width = 80 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Field",
                HeaderText = "Champ",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                MinimumWidth = 150
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Old",
                HeaderText = "Valeur actuelle",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                MinimumWidth = 200
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "New",
                HeaderText = "Nouvelle valeur",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                MinimumWidth = 200
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Note",
                HeaderText = "Note",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                MinimumWidth = 200
            });
            Controls.Add(_grid);
            _grid.BringToFront();

            // Bottom buttons
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(12, 8, 12, 8) };
            Controls.Add(bottom);

            var confirm = new Button
            {
                Text = "Confirmer et importer",
                Left = 12,
                Top = 6,
                Width = 200,
                Height = 32,
                Font = new Font(Font, FontStyle.Bold),
                DialogResult = DialogResult.OK
            };
            bottom.Controls.Add(confirm);

            var cancel = new Button
            {
                Text = "Annuler",
                Left = 218,
                Top = 6,
                Width = 100,
                Height = 32,
                DialogResult = DialogResult.Cancel
            };
            bottom.Controls.Add(cancel);

            AcceptButton = confirm;
            CancelButton = cancel;
        }

        private void Populate()
        {
            int inserts = _changes.Count(c => c.Kind == RecordChangeKind.Insert);
            int updates = _changes.Count(c => c.Kind == RecordChangeKind.Update);
            int errors = _changes.Count(c => c.Kind == RecordChangeKind.Error);
            int ignored = _changes.Count(c => c.Kind == RecordChangeKind.IgnoredDeletion);
            _summary.Text = $"À appliquer : {inserts} INSERT, {updates} UPDATE, {errors} erreur(s).  " +
                            $"Lignes supprimées dans Excel et IGNORÉES (pas de DELETE en BD) : {ignored}.\n" +
                            "Une ligne = un changement. Confirmer = exécuter les INSERT/UPDATE ; Annuler = aucun écrit en BD.";

            foreach (var c in _changes)
            {
                string action;
                Color color;
                switch (c.Kind)
                {
                    case RecordChangeKind.Insert:           action = "INSERT"; color = Color.FromArgb(220, 245, 220); break;
                    case RecordChangeKind.Update:           action = "UPDATE"; color = Color.FromArgb(255, 245, 215); break;
                    case RecordChangeKind.IgnoredDeletion:  action = "IGNORÉ"; color = Color.FromArgb(225, 225, 225); break;
                    default:                                action = "ERREUR"; color = Color.FromArgb(255, 220, 220); break;
                }
                string rowDisp = c.RowNumber > 0 ? c.RowNumber.ToString() : "—";
                string recDisp = c.RecordId.HasValue ? c.RecordId.Value.ToString() : "(auto)";
                string keys = c.KeyDisplay ?? "";

                if (c.Deltas.Count == 0)
                {
                    string note = c.Kind == RecordChangeKind.IgnoredDeletion
                        ? "Ligne supprimée dans Excel — pas de DELETE en BD"
                        : (c.ErrorMessage ?? "");
                    int idx = _grid.Rows.Add(rowDisp, action, recDisp, keys, "—", "—", "—", "—", note);
                    _grid.Rows[idx].DefaultCellStyle.BackColor = color;
                }
                else
                {
                    foreach (var d in c.Deltas)
                    {
                        int idx = _grid.Rows.Add(
                            rowDisp,
                            action,
                            recDisp,
                            keys,
                            d.IsHeader ? "En-tête" : "Champ",
                            d.Name ?? "",
                            d.OldValue ?? "",
                            d.NewValue ?? "",
                            "");
                        _grid.Rows[idx].DefaultCellStyle.BackColor = color;
                    }
                }
            }
        }
    }
}
