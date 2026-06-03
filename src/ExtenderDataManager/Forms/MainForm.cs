using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ExtenderDataManager.Models;
using ExtenderDataManager.Services;

namespace ExtenderDataManager.Forms
{
    public class MainForm : Form
    {
        private readonly string _connectionString;
        private readonly ExtenderRepository _repo;

        private ComboBox _resourceCombo;
        private DataGridView _fieldsGrid;
        private Button _importButton;
        private Button _exportButton;
        private Button _templateButton;
        private Button _refreshButton;
        private Button _helpButton;
        private ProgressBar _progress;
        private TextBox _log;
        private Label _connectionLabel;

        private List<ExtenderField> _currentFields = new List<ExtenderField>();
        private IFileReader _currentReader;
        private int _lastValidResourceIndex = -1;
        private bool _comboSelectionGuard;

        public MainForm(string connectionString)
        {
            _connectionString = connectionString;
            _repo = new ExtenderRepository(connectionString);
            BuildUi();
            Shown += (s, e) => LoadResources();
        }

        // Sentinel item used as a non-selectable header in the resource dropdown.
        private class SeparatorItem
        {
            public string Title { get; }
            public SeparatorItem(string title) { Title = title; }
            public override string ToString() => Title;
        }

        private void BuildUi()
        {
            Text = "Extender Data Manager";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(900, 640);
            ClientSize = new Size(960, 720);
            Font = new Font("Segoe UI", 9F);

            // ---- Top : resource + actions ----
            var topPanel = new Panel { Dock = DockStyle.Top, Height = 56, Padding = new Padding(12) };
            Controls.Add(topPanel);

            topPanel.Controls.Add(new Label { Text = "Ressource Extender :", Left = 12, Top = 16, Width = 130 });
            _resourceCombo = new ComboBox
            {
                Left = 145,
                Top = 12,
                Width = 500,
                DropDownStyle = ComboBoxStyle.DropDownList,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 20
            };
            _resourceCombo.DrawItem += ResourceCombo_DrawItem;
            _resourceCombo.SelectedIndexChanged += ResourceCombo_Changed;
            topPanel.Controls.Add(_resourceCombo);

            _refreshButton = new Button { Text = "Rafraîchir", Left = 655, Top = 11, Width = 90 };
            _refreshButton.Click += (s, e) => LoadResources();
            topPanel.Controls.Add(_refreshButton);

            _helpButton = new Button { Text = "Aide ?", Left = 755, Top = 11, Width = 80 };
            _helpButton.Click += (s, e) => { using (var f = new HelpForm()) f.ShowDialog(this); };
            topPanel.Controls.Add(_helpButton);

            // ---- Middle : grille unique (en-têtes + champs) ----
            var fieldsGroup = new GroupBox
            {
                Text = "Mapping (en-têtes + champs Extender)",
                Dock = DockStyle.Fill,
                Padding = new Padding(8)
            };
            Controls.Add(fieldsGroup);
            fieldsGroup.BringToFront();

            _fieldsGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BackgroundColor = SystemColors.Window
            };
            _fieldsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "FieldId",
                HeaderText = "Id",
                Width = 60,
                ReadOnly = true
            });
            _fieldsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "FieldName",
                HeaderText = "Champ / Clé",
                Width = 220,
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill
            });
            _fieldsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "FieldType",
                HeaderText = "Type",
                Width = 110,
                ReadOnly = true
            });
            _fieldsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Required",
                HeaderText = "Req.",
                Width = 50,
                ReadOnly = true
            });
            _fieldsGrid.Columns.Add(new DataGridViewComboBoxColumn
            {
                Name = "Column",
                HeaderText = "Colonne fichier",
                Width = 220,
                DropDownWidth = 250,
                FlatStyle = FlatStyle.Flat
            });
            _fieldsGrid.DataError += (s, e) => { e.ThrowException = false; };
            fieldsGroup.Controls.Add(_fieldsGrid);

            // ---- Bottom : actions + log ----
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 260, Padding = new Padding(12) };
            Controls.Add(bottom);
            bottom.BringToFront();

            _importButton = new Button
            {
                Text = "Importer",
                Left = 12,
                Top = 12,
                Width = 140,
                Height = 32,
                Font = new Font(Font, FontStyle.Bold)
            };
            _importButton.Click += ImportButton_Click;
            bottom.Controls.Add(_importButton);

            _exportButton = new Button
            {
                Text = "Exporter...",
                Left = 158,
                Top = 12,
                Width = 110,
                Height = 32
            };
            _exportButton.Click += ExportButton_Click;
            bottom.Controls.Add(_exportButton);

            _templateButton = new Button
            {
                Text = "Modèle...",
                Left = 274,
                Top = 12,
                Width = 110,
                Height = 32
            };
            _templateButton.Click += TemplateButton_Click;
            bottom.Controls.Add(_templateButton);

            _progress = new ProgressBar
            {
                Left = 396,
                Top = 16,
                Width = 534,
                Height = 24,
                Style = ProgressBarStyle.Continuous
            };
            bottom.Controls.Add(_progress);

            _connectionLabel = new Label
            {
                Left = 12,
                Top = 48,
                Width = 920,
                Height = 18,
                AutoEllipsis = true,
                ForeColor = System.Drawing.Color.DarkSlateBlue,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
                Text = BuildConnectionText()
            };
            bottom.Controls.Add(_connectionLabel);

            _log = new TextBox
            {
                Left = 12,
                Top = 70,
                Width = 920,
                Height = 176,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom,
                Font = new Font("Consolas", 9F)
            };
            bottom.Controls.Add(_log);
        }

        // ---- Owner-draw ComboBox : titre de groupe en gras / gris, ressources normales ----
        private void ResourceCombo_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var item = _resourceCombo.Items[e.Index];
            var isSeparator = item is SeparatorItem;

            if (isSeparator)
            {
                e.Graphics.FillRectangle(SystemBrushes.ControlLight, e.Bounds);
                using (var font = new Font(e.Font, FontStyle.Bold))
                using (var brush = new SolidBrush(SystemColors.GrayText))
                {
                    e.Graphics.DrawString(item.ToString(), font, brush, e.Bounds.X + 2, e.Bounds.Y + 2);
                }
            }
            else
            {
                e.DrawBackground();
                using (var brush = new SolidBrush(e.ForeColor))
                {
                    e.Graphics.DrawString(item.ToString(), e.Font, brush, e.Bounds.X + 2, e.Bounds.Y + 2);
                }
                e.DrawFocusRectangle();
            }
        }

        // ---- Loading ----

        private void LoadResources()
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                _resourceCombo.Items.Clear();
                _lastValidResourceIndex = -1;

                // Introspection EXT01200 / EXT20200 — populer FormSchema.
                try
                {
                    _repo.InitFormSchema();
                    var fs = _repo.FormSchema;
                    if (fs != null && fs.AllColumns.Count > 0)
                    {
                        AppendLog($"Schéma EXT01200 détecté ({fs.AllColumns.Count} colonnes). PrimaryId={fs.PrimaryIdColumn ?? "?"}, Description={fs.DescriptionColumn ?? "?"}, Secondary={fs.SecondaryIdColumn ?? "(none)"}, UD_Form_Field_Desc={fs.UdFormFieldDescColumn ?? "(none)"}");
                    }
                }
                catch (Exception ex)
                {
                    AppendLog("Introspection EXT01200 échouée : " + ex.Message);
                }

                var windows = SafeLoad(() => _repo.GetWindows(), "fenêtres");
                var forms = SafeLoad(() => _repo.GetForms(), "formulaires");

                if (windows.Count > 0)
                {
                    _resourceCombo.Items.Add(new SeparatorItem("── Fenêtres ──"));
                    foreach (var w in windows.OrderBy(r => r.Id)) _resourceCombo.Items.Add(w);
                }
                if (forms.Count > 0)
                {
                    _resourceCombo.Items.Add(new SeparatorItem("── Formulaires ──"));
                    foreach (var f in forms.OrderBy(r => r.Id)) _resourceCombo.Items.Add(f);
                }

                // Sélectionner la première ressource non-séparateur.
                for (int i = 0; i < _resourceCombo.Items.Count; i++)
                {
                    if (!(_resourceCombo.Items[i] is SeparatorItem))
                    {
                        _resourceCombo.SelectedIndex = i;
                        break;
                    }
                }

                AppendLog($"{windows.Count} fenêtre(s) + {forms.Count} formulaire(s) chargé(s).");
            }
            catch (Exception ex)
            {
                AppendLog("Erreur chargement ressources : " + ex.Message);
                MessageBox.Show(this, ex.Message, "Erreur", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private List<ExtenderResource> SafeLoad(Func<List<ExtenderResource>> fn, string label)
        {
            try { return fn() ?? new List<ExtenderResource>(); }
            catch (Exception ex)
            {
                AppendLog($"Chargement {label} échoué : {ex.Message}");
                return new List<ExtenderResource>();
            }
        }

        private void ResourceCombo_Changed(object sender, EventArgs e)
        {
            if (_comboSelectionGuard) return;

            // Si l'utilisateur a cliqué sur un séparateur, revenir à la dernière sélection valide.
            if (_resourceCombo.SelectedItem is SeparatorItem)
            {
                _comboSelectionGuard = true;
                try
                {
                    if (_lastValidResourceIndex >= 0 && _lastValidResourceIndex < _resourceCombo.Items.Count)
                        _resourceCombo.SelectedIndex = _lastValidResourceIndex;
                    else
                        _resourceCombo.SelectedIndex = -1;
                }
                finally { _comboSelectionGuard = false; }
                return;
            }

            if (!(_resourceCombo.SelectedItem is ExtenderResource r)) return;
            _lastValidResourceIndex = _resourceCombo.SelectedIndex;

            try
            {
                Cursor = Cursors.WaitCursor;
                _currentFields = _repo.GetFields(r);
                PopulateFieldsGrid();
                var kind = r.Type == ResourceType.Form ? "Formulaire" : "Fenêtre";
                AppendLog($"{kind} « {r.Id} » : {r.HeaderSlots.Count} slot(s) d'en-tête + {_currentFields.Count} champ(s).");
            }
            catch (Exception ex)
            {
                AppendLog("Erreur chargement champs : " + ex.Message);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void PopulateFieldsGrid()
        {
            _fieldsGrid.Rows.Clear();
            var headers = _currentReader?.Headers ?? new List<string>();
            var headerItems = new List<string> { "" };
            headerItems.AddRange(headers);

            var col = (DataGridViewComboBoxColumn)_fieldsGrid.Columns["Column"];
            col.Items.Clear();
            foreach (var h in headerItems) col.Items.Add(h);

            var resource = _resourceCombo.SelectedItem as ExtenderResource;
            if (resource != null)
            {
                foreach (var slot in resource.HeaderSlots)
                {
                    string idLabel = slot.SlotName.StartsWith("Key", StringComparison.OrdinalIgnoreCase)
                        ? "K" + slot.SlotName.Substring(3)
                        : slot.SlotName.Substring(0, Math.Min(3, slot.SlotName.Length));

                    int idx = _fieldsGrid.Rows.Add(
                        idLabel,
                        slot.Prompt,
                        resource.Type == ResourceType.Form ? "En-tête" : "Clé",
                        slot.Required ? "Oui" : "",
                        AutoMatch(slot.Prompt, headers));
                    var row = _fieldsGrid.Rows[idx];
                    row.Tag = slot.SlotName; // string slot name
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 248, 220);
                }
            }

            foreach (var f in _currentFields)
            {
                var typeText = f.FieldType.ToString();
                if (f.FieldType == ExtenderFieldType.List && f.ExtenderListId > 0)
                    typeText += $" (List #{f.ExtenderListId})";
                else if (f.LookupNumber > 0)
                    typeText += $" (Lookup #{f.LookupNumber})";

                _fieldsGrid.Rows.Add(
                    f.FieldId,
                    f.FieldName,
                    typeText,
                    f.Required ? "Oui" : "",
                    AutoMatch(f.FieldName, headers));
            }

            // #7 : cacher la colonne « Colonne fichier » tant qu'aucun fichier n'est chargé.
            _fieldsGrid.Columns["Column"].Visible = (_currentReader != null);
        }

        private static string AutoMatch(string fieldName, List<string> headers)
        {
            if (string.IsNullOrEmpty(fieldName)) return "";
            // Match strict (case-insensitive, après trim)
            foreach (var h in headers)
            {
                if (string.Equals(h?.Trim(), fieldName.Trim(), StringComparison.OrdinalIgnoreCase))
                    return h;
            }
            // Fallback normalisé : ignore espaces, underscores, tirets, accents — pour qu'un
            // fichier généré par notre template (mêmes noms) se mappe même si Excel a
            // introduit une variation typographique mineure.
            var fnNorm = Normalize(fieldName);
            foreach (var h in headers)
            {
                if (string.Equals(Normalize(h), fnNorm, StringComparison.OrdinalIgnoreCase))
                    return h;
            }
            return "";
        }

        private static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var chars = new System.Text.StringBuilder(s.Length);
            foreach (var c in s.Normalize(System.Text.NormalizationForm.FormD))
            {
                var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(c)) chars.Append(char.ToUpperInvariant(c));
            }
            return chars.ToString();
        }

        // ---- Import ----

        private ImportMapping BuildMapping()
        {
            var m = new ImportMapping();
            foreach (DataGridViewRow row in _fieldsGrid.Rows)
            {
                if (row.IsNewRow) continue;
                var col = row.Cells["Column"].Value?.ToString();
                if (string.IsNullOrEmpty(col)) continue;

                if (row.Tag is string slotName)
                {
                    m.HeaderColumns[slotName] = col;
                }
                else if (int.TryParse(row.Cells["FieldId"].Value?.ToString(), out var fieldId))
                {
                    m.FieldColumns[fieldId] = col;
                }
            }
            if (_currentReader != null)
            {
                var idCol = _currentReader.Headers.FirstOrDefault(h =>
                    string.Equals(h?.Trim(), "Extender_Record_ID", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(idCol)) m.RecordIdColumn = idCol;
            }
            return m;
        }

        private async void ImportButton_Click(object sender, EventArgs e)
        {
            if (!(_resourceCombo.SelectedItem is ExtenderResource r))
            {
                MessageBox.Show(this, "Sélectionne une ressource Extender.", "Manque", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 1) Choisir le fichier à importer
            string path;
            using (var dlg = new OpenFileDialog
            {
                Title = "Choisir le fichier à importer",
                Filter = "Fichiers supportés (*.csv;*.xlsx)|*.csv;*.xlsx|CSV (*.csv)|*.csv|Excel (*.xlsx)|*.xlsx"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                path = dlg.FileName;
            }

            // 2) Charger le fichier et populer la grille pour visualiser l'auto-mapping
            try
            {
                Cursor = Cursors.WaitCursor;
                _currentReader = FileReaderFactory.Open(path);
                AppendLog($"Fichier chargé : {Path.GetFileName(path)} — {_currentReader.Headers.Count} colonne(s).");
                PopulateFieldsGrid();
                LogAutoMappingResult();
            }
            catch (Exception ex)
            {
                AppendLog("Erreur ouverture fichier : " + ex.Message);
                MessageBox.Show(this, ex.Message, "Erreur", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            var resource = r;
            var fields = _currentFields;
            var reader = _currentReader;

            // 2a) Validation stricte de la structure des colonnes.
            var validation = ColumnStructureValidator.Validate(resource, fields, _currentReader.Headers);
            if (!validation.Ok)
            {
                AppendLog("--- Fichier REFUSÉ : " + validation.Error);
                MessageBox.Show(this,
                    "Le fichier est refusé :\n\n" + validation.Error + "\n\nRégénère un export ou un modèle pour repartir d'une structure valide.",
                    "Structure invalide", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // 2b) Lecture du snapshot (présent uniquement dans les .xlsx exportés par cet outil).
            Snapshot snapshot = null;
            try { snapshot = SnapshotReader.Read(path); }
            catch (Exception ex) { AppendLog("Lecture _Snapshot échouée : " + ex.Message); }
            if (snapshot != null)
                AppendLog($"_Snapshot lu : {snapshot.RowsByRecordId.Count} ligne(s) de référence.");

            // 2c) Scanner les feuilles de référence des listes pour ajouts/modifications
            if (!ApplyListChangesIfAny(path)) return;

            var mapping = BuildMapping();

            // 3) Calcul de la prévisualisation des changements (snapshot-aware)
            List<RecordChange> changes;
            try
            {
                Cursor = Cursors.WaitCursor;
                var diff = new ImportDiffComputer(_repo);
                changes = diff.Compute(resource, fields, mapping, reader, snapshot);
            }
            catch (Exception ex)
            {
                AppendLog("Erreur calcul du diff : " + ex.Message);
                MessageBox.Show(this, ex.Message, "Erreur", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            if (changes.Count == 0)
            {
                MessageBox.Show(this, "Aucune ligne à importer dans le fichier.", "Info",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var preview = new ImportPreviewForm(changes))
            {
                if (preview.ShowDialog(this) != DialogResult.OK)
                {
                    AppendLog("--- Import annulé par l'utilisateur (prévisualisation) ---");
                    return;
                }
            }

            SetBusy(true);
            _progress.Style = ProgressBarStyle.Marquee;
            AppendLog("--- Démarrage import ---");

            try
            {
                var snap = snapshot;
                var result = await Task.Run(() =>
                {
                    var engine = new ImportEngine(_repo);
                    return engine.Run(resource, fields, mapping, reader, (n, msg) =>
                    {
                        BeginInvoke((Action)(() => AppendLog(msg)));
                    }, snap);
                });

                _progress.Style = ProgressBarStyle.Continuous;
                _progress.Maximum = Math.Max(1, result.TotalRows);
                _progress.Value = result.SuccessCount;
                AppendLog($"--- Terminé : {result.SuccessCount}/{result.TotalRows} succès, {result.Errors.Count} erreur(s). ---");

                if (result.Errors.Count > 0)
                {
                    using (var errForm = new ImportErrorsForm(result.Errors))
                    {
                        errForm.ShowDialog(this);
                    }
                }
            }
            catch (Exception ex)
            {
                AppendLog("Erreur fatale : " + ex.Message);
            }
            finally
            {
                _progress.Style = ProgressBarStyle.Continuous;
                SetBusy(false);
            }
        }

        private async void ExportButton_Click(object sender, EventArgs e)
        {
            if (!(_resourceCombo.SelectedItem is ExtenderResource r))
            {
                MessageBox.Show(this, "Sélectionne une ressource Extender.", "Manque", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_currentFields == null || _currentFields.Count == 0)
            {
                MessageBox.Show(this, "Aucun champ chargé pour cette ressource.", "Manque", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string path;
            using (var dlg = new SaveFileDialog
            {
                Title = "Exporter vers Excel",
                Filter = "Excel (*.xlsx)|*.xlsx",
                FileName = $"{r.Id}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                path = dlg.FileName;
            }

            var resource = r;
            var fields = _currentFields;

            SetBusy(true);
            _progress.Style = ProgressBarStyle.Marquee;
            AppendLog($"--- Export → {Path.GetFileName(path)} ---");

            try
            {
                var count = await Task.Run(() =>
                {
                    var svc = new ExportService(_repo);
                    return svc.ExportToXlsx(resource, fields, path);
                });
                _progress.Style = ProgressBarStyle.Continuous;
                AppendLog($"--- Export terminé : {count} enregistrement(s). ---");
                OpenFileWithDefaultApp(path);
            }
            catch (Exception ex)
            {
                AppendLog("Erreur export : " + ex.Message);
                MessageBox.Show(this, ex.Message, "Erreur", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _progress.Style = ProgressBarStyle.Continuous;
                SetBusy(false);
            }
        }

        private async void TemplateButton_Click(object sender, EventArgs e)
        {
            if (!(_resourceCombo.SelectedItem is ExtenderResource r))
            {
                MessageBox.Show(this, "Sélectionne une ressource Extender.", "Manque", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_currentFields == null || _currentFields.Count == 0)
            {
                MessageBox.Show(this, "Aucun champ chargé pour cette ressource.", "Manque", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string path;
            using (var dlg = new SaveFileDialog
            {
                Title = "Générer un modèle d'import",
                Filter = "Excel (*.xlsx)|*.xlsx",
                FileName = $"{r.Id}_modele_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                path = dlg.FileName;
            }

            var resource = r;
            var fields = _currentFields;

            SetBusy(true);
            _progress.Style = ProgressBarStyle.Marquee;
            AppendLog($"--- Modèle → {Path.GetFileName(path)} ---");

            try
            {
                await Task.Run(() =>
                {
                    var svc = new ExportService(_repo);
                    svc.ExportTemplateToXlsx(resource, fields, path);
                });
                _progress.Style = ProgressBarStyle.Continuous;
                AppendLog("--- Modèle généré. ---");
                OpenFileWithDefaultApp(path);
            }
            catch (Exception ex)
            {
                AppendLog("Erreur génération modèle : " + ex.Message);
                MessageBox.Show(this, ex.Message, "Erreur", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _progress.Style = ProgressBarStyle.Continuous;
                SetBusy(false);
            }
        }

        // Scanne le .xlsx pour détecter des changements aux feuilles de référence des listes Extender,
        // affiche le dialogue si nécessaire, applique les ajouts/modifications dans EXT20021.
        // Retourne false si l'utilisateur annule l'import à cette étape, true sinon.
        private bool ApplyListChangesIfAny(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                return true;

            List<ListItemChange> changes;
            try
            {
                Cursor = Cursors.WaitCursor;
                var scanner = new ListChangeScanner(_repo);
                changes = scanner.Scan(path);
            }
            catch (Exception ex)
            {
                AppendLog("Erreur scan des feuilles de listes : " + ex.Message);
                return true; // on continue l'import même si le scan échoue
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            if (changes.Count == 0) return true;

            using (var dlg = new ListChangesForm(changes))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    AppendLog("--- Import annulé par l'utilisateur (changements de listes) ---");
                    return false;
                }
            }

            // Appliquer les changements dans EXT20021.
            int applied = 0, failed = 0;
            foreach (var c in changes)
            {
                try
                {
                    if (c.Kind == ListChangeKind.New)
                    {
                        var newId = _repo.InsertListItem(c.ListId, c.ItemId, c.NewValue ?? "");
                        AppendLog($"  Liste #{c.ListId} : AJOUT item #{newId} « {c.NewValue} »");
                    }
                    else
                    {
                        _repo.UpdateListItem(c.ListId, c.ItemId, c.NewValue ?? "");
                        AppendLog($"  Liste #{c.ListId} : MODIF item #{c.ItemId} « {c.OldValue} » → « {c.NewValue} »");
                    }
                    applied++;
                }
                catch (Exception ex)
                {
                    failed++;
                    AppendLog($"  Liste #{c.ListId} : ERREUR item #{c.ItemId} — {ex.Message}");
                }
            }
            AppendLog($"--- Listes : {applied} appliqué(s), {failed} échec(s) ---");
            return true;
        }

        // Log combien de lignes de la grille ont été auto-mappées à une colonne du fichier.
        // Détecte aussi la colonne Extender_Record_ID (mode UPDATE).
        private void LogAutoMappingResult()
        {
            int matched = 0, total = 0, unmapped = 0;
            var unmappedNames = new List<string>();
            foreach (DataGridViewRow row in _fieldsGrid.Rows)
            {
                if (row.IsNewRow) continue;
                total++;
                var col = row.Cells["Column"].Value?.ToString();
                if (!string.IsNullOrEmpty(col)) matched++;
                else
                {
                    unmapped++;
                    unmappedNames.Add(row.Cells["FieldName"].Value?.ToString() ?? "?");
                }
            }
            AppendLog($"Auto-mapping : {matched}/{total} lignes mappées automatiquement.");
            if (unmapped > 0 && unmapped <= 10)
                AppendLog("  Non mappés : " + string.Join(", ", unmappedNames));

            // Détection colonne Record_ID (mode UPDATE)
            if (_currentReader != null)
            {
                var idCol = _currentReader.Headers.FirstOrDefault(h =>
                    string.Equals(h?.Trim(), "Extender_Record_ID", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(idCol))
                    AppendLog($"  Colonne « {idCol} » détectée → mode MIXTE (UPDATE possible).");
            }
        }

        // #1 : Ouvre le fichier avec l'application par défaut (Excel pour .xlsx).
        private void OpenFileWithDefaultApp(string path)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppendLog("Impossible d'ouvrir le fichier : " + ex.Message);
            }
        }

        private void SetBusy(bool busy)
        {
            _importButton.Enabled = !busy;
            _exportButton.Enabled = !busy;
            _templateButton.Enabled = !busy;
            _resourceCombo.Enabled = !busy;
            _refreshButton.Enabled = !busy;
        }

        private void AppendLog(string msg)
        {
            _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}");
        }

        private string BuildConnectionText()
        {
            try
            {
                var b = new System.Data.SqlClient.SqlConnectionStringBuilder(_connectionString);
                var auth = b.IntegratedSecurity ? "Windows auth" : ("utilisateur : " + b.UserID);
                return $"Connecté : serveur {b.DataSource}  /  base de données {b.InitialCatalog}  /  {auth}";
            }
            catch
            {
                return "Connecté.";
            }
        }
    }
}
