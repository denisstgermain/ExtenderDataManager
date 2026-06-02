using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ExtenderDataManager.Services;

namespace ExtenderDataManager.Forms
{
    public class LoginForm : Form
    {
        private readonly EnvConfig _env;
        private TextBox _serverBox;
        private TextBox _userBox;
        private TextBox _passwordBox;
        private ComboBox _companyCombo;
        private CheckBox _winAuthBox;
        private Button _loadCompaniesButton;
        private Button _okButton;
        private Button _cancelButton;
        private Label _status;

        public string ConnectionString { get; private set; }

        private class CompanyItem
        {
            public string InterId { get; set; }
            public string Name { get; set; }
            public override string ToString() => string.IsNullOrEmpty(Name) ? InterId : $"{Name} ({InterId})";
        }

        public LoginForm(EnvConfig env)
        {
            _env = env ?? new EnvConfig();
            BuildUi();
            ApplyEnv();
        }

        private void BuildUi()
        {
            Text = "Connexion à Dynamics GP";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(460, 290);
            Font = new Font("Segoe UI", 9F);

            void AddLabel(string text, int y) => Controls.Add(new Label { Text = text, Left = 16, Top = y + 4, Width = 100 });

            AddLabel("Serveur :", 16);
            _serverBox = new TextBox { Left = 120, Top = 12, Width = 320 };
            Controls.Add(_serverBox);

            AddLabel("Utilisateur :", 48);
            _userBox = new TextBox { Left = 120, Top = 44, Width = 320 };
            Controls.Add(_userBox);

            AddLabel("Mot de passe :", 80);
            _passwordBox = new TextBox { Left = 120, Top = 76, Width = 320, UseSystemPasswordChar = true };
            Controls.Add(_passwordBox);

            _winAuthBox = new CheckBox
            {
                Text = "Authentification Windows",
                Left = 120,
                Top = 108,
                Width = 220
            };
            _winAuthBox.CheckedChanged += (s, e) =>
            {
                _userBox.Enabled = !_winAuthBox.Checked;
                _passwordBox.Enabled = !_winAuthBox.Checked;
            };
            Controls.Add(_winAuthBox);

            _loadCompaniesButton = new Button { Text = "Charger compagnies", Left = 16, Top = 140, Width = 140 };
            _loadCompaniesButton.Click += LoadCompaniesButton_Click;
            Controls.Add(_loadCompaniesButton);

            AddLabel("Compagnie :", 176);
            _companyCombo = new ComboBox
            {
                Left = 120,
                Top = 172,
                Width = 320,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            Controls.Add(_companyCombo);

            _okButton = new Button { Text = "Se connecter", Left = 240, Top = 210, Width = 110, DialogResult = DialogResult.None };
            _okButton.Click += OkButton_Click;
            Controls.Add(_okButton);

            _cancelButton = new Button { Text = "Annuler", Left = 360, Top = 210, Width = 80, DialogResult = DialogResult.Cancel };
            Controls.Add(_cancelButton);

            _status = new Label
            {
                Left = 16,
                Top = 250,
                Width = 430,
                Height = 30,
                ForeColor = Color.DarkSlateGray,
                AutoEllipsis = true
            };
            Controls.Add(_status);

            AcceptButton = _okButton;
            CancelButton = _cancelButton;
        }

        private void ApplyEnv()
        {
            _serverBox.Text = _env.Server ?? "";
            _userBox.Text = _env.User ?? "";
            _winAuthBox.Checked = _env.IsWindowsAuth;
            _userBox.Enabled = !_winAuthBox.Checked;
            _passwordBox.Enabled = !_winAuthBox.Checked;
            ActiveControl = _winAuthBox.Checked ? (Control)_loadCompaniesButton : _passwordBox;
        }

        private EnvConfig BuildEnvFromUi()
        {
            return new EnvConfig
            {
                Server = _serverBox.Text.Trim(),
                Database = (_companyCombo.SelectedItem as CompanyItem)?.InterId ?? "",
                User = _userBox.Text.Trim(),
                Auth = _winAuthBox.Checked ? "WINDOWS" : "SQL"
            };
        }

        // Connecte à la base 'dynamics' avec les credentials saisis et charge la liste des
        // compagnies (INTERID + CMPNYNAM) depuis SY01500 dans le dropdown.
        private void LoadCompaniesButton_Click(object sender, EventArgs e)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                _status.ForeColor = Color.DarkSlateGray;
                _status.Text = "Connexion à 'dynamics' et chargement des compagnies...";

                var env = BuildEnvFromUi();
                var cs = env.BuildConnectionString(_passwordBox.Text, "dynamics");

                var companies = LoadCompaniesFromDynamics(cs);

                _companyCombo.Items.Clear();
                foreach (var c in companies) _companyCombo.Items.Add(c);

                if (companies.Count == 0)
                {
                    _status.ForeColor = Color.DarkRed;
                    _status.Text = "Aucune compagnie trouvée dans dynamics.dbo.SY01500.";
                    return;
                }

                // Pré-sélection : compagnie utilisée la dernière fois (depuis _env.Database).
                var preselect = companies.FirstOrDefault(c => string.Equals(c.InterId, _env.Database, StringComparison.OrdinalIgnoreCase))
                                ?? companies[0];
                _companyCombo.SelectedItem = preselect;

                _status.ForeColor = Color.DarkGreen;
                _status.Text = $"{companies.Count} compagnie(s) chargée(s).";
            }
            catch (Exception ex)
            {
                _status.ForeColor = Color.DarkRed;
                _status.Text = "Échec : " + ex.Message;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private static List<CompanyItem> LoadCompaniesFromDynamics(string connectionString)
        {
            var list = new List<CompanyItem>();
            const string sql = "SELECT INTERID, CMPNYNAM FROM dynamics.dbo.SY01500 ORDER BY CMPNYNAM";
            using (var cn = new SqlConnection(connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                cn.Open();
                using (var rd = cmd.ExecuteReader())
                {
                    while (rd.Read())
                    {
                        var interid = (rd.IsDBNull(0) ? "" : rd.GetString(0)).Trim();
                        var name = (rd.IsDBNull(1) ? "" : rd.GetString(1)).Trim();
                        if (string.IsNullOrEmpty(interid)) continue;
                        list.Add(new CompanyItem { InterId = interid, Name = name });
                    }
                }
            }
            return list;
        }

        private void OkButton_Click(object sender, EventArgs e)
        {
            if (!(_companyCombo.SelectedItem is CompanyItem co))
            {
                _status.ForeColor = Color.DarkRed;
                _status.Text = "Charger la liste des compagnies puis en sélectionner une avant de se connecter.";
                return;
            }

            try
            {
                Cursor = Cursors.WaitCursor;
                var env = BuildEnvFromUi();
                var cs = env.BuildConnectionString(_passwordBox.Text);
                var repo = new ExtenderRepository(cs);
                repo.TestConnection();

                // Pre-flight : vérifier que les tables Extender existent dans la compagnie choisie.
                var missing = repo.CheckExtenderInstall();
                if (missing.Count > 0)
                {
                    _status.ForeColor = Color.DarkRed;
                    _status.Text = $"Extender ne semble pas installé dans « {co.InterId} ». Tables manquantes : {string.Join(", ", missing)}.";
                    return;
                }

                env.Save();
                ConnectionString = cs;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                _status.ForeColor = Color.DarkRed;
                _status.Text = "Échec : " + ex.Message;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }
    }
}
