using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ExtenderDataManager.Services;

namespace ExtenderDataManager.Forms
{
    // Affiche les changements détectés dans les feuilles de référence des listes Extender
    // avant l'import. Bouton Appliquer = confirmer + retourner DialogResult.OK.
    public class ListChangesForm : Form
    {
        private DataGridView _grid;
        private Label _summary;

        public List<ListItemChange> Changes { get; }

        public ListChangesForm(List<ListItemChange> changes)
        {
            Changes = changes ?? new List<ListItemChange>();
            BuildUi();
            Populate();
        }

        private void BuildUi()
        {
            Text = "Modifications de listes détectées";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(750, 450);
            ClientSize = new Size(900, 520);
            Font = new Font("Segoe UI", 9F);

            var top = new Panel { Dock = DockStyle.Top, Height = 56, Padding = new Padding(12) };
            Controls.Add(top);

            _summary = new Label { Dock = DockStyle.Fill, AutoSize = false, Font = new Font(Font, FontStyle.Bold) };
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
                MultiSelect = false,
                BackgroundColor = SystemColors.Window
            };
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ListId", HeaderText = "ID Liste", Width = 70 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ListDesc", HeaderText = "Liste", Width = 200 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Kind", HeaderText = "Type", Width = 100 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ItemId", HeaderText = "ID Item", Width = 80 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "OldValue", HeaderText = "Valeur actuelle (BD)", Width = 200 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "NewValue",
                HeaderText = "Nouvelle valeur (fichier)",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill
            });
            Controls.Add(_grid);
            _grid.BringToFront();

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(12, 8, 12, 8) };
            Controls.Add(bottom);

            var apply = new Button { Text = "Appliquer et continuer", Left = 12, Top = 6, Width = 200, Height = 32, DialogResult = DialogResult.OK };
            apply.Font = new Font(Font, FontStyle.Bold);
            bottom.Controls.Add(apply);

            var cancel = new Button { Text = "Annuler l'import", Left = 218, Top = 6, Width = 150, Height = 32, DialogResult = DialogResult.Cancel };
            bottom.Controls.Add(cancel);

            AcceptButton = apply;
            CancelButton = cancel;
        }

        private void Populate()
        {
            int newCount = Changes.Count(c => c.Kind == ListChangeKind.New);
            int modCount = Changes.Count(c => c.Kind == ListChangeKind.Modified);
            _summary.Text = $"Détecté : {newCount} ajout(s), {modCount} modification(s).\nCes changements seront appliqués à EXT20021 avant l'import des données. Annuler l'import = aucun changement.";

            foreach (var c in Changes.OrderBy(x => x.ListId).ThenBy(x => x.Kind).ThenBy(x => x.ItemId))
            {
                int idx = _grid.Rows.Add(
                    c.ListId,
                    c.ListDescription ?? "",
                    c.Kind == ListChangeKind.New ? "AJOUT" : "MODIF",
                    c.ItemId > 0 ? c.ItemId.ToString() : "(auto)",
                    c.OldValue ?? "",
                    c.NewValue ?? "");
                if (c.Kind == ListChangeKind.New)
                    _grid.Rows[idx].DefaultCellStyle.BackColor = Color.FromArgb(220, 245, 220); // vert pâle
                else
                    _grid.Rows[idx].DefaultCellStyle.BackColor = Color.FromArgb(255, 245, 215); // jaune pâle
            }
        }
    }
}
