using System;
using System.Data.SqlClient;
using System.IO;

namespace ExtenderDataManager.Services
{
    public class EnvConfig
    {
        public string Server { get; set; } = "";
        public string Database { get; set; } = "";
        public string User { get; set; } = "";
        public string Auth { get; set; } = "SQL";

        public bool IsWindowsAuth => string.Equals(Auth, "WINDOWS", StringComparison.OrdinalIgnoreCase);

        public static EnvConfig Load()
        {
            var cfg = new EnvConfig();
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".env");
            if (!File.Exists(path)) return cfg;

            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line.Substring(0, eq).Trim().ToUpperInvariant();
                var value = line.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "DB_SERVER": cfg.Server = value; break;
                    case "DB_NAME": cfg.Database = value; break;
                    case "DB_USER": cfg.User = value; break;
                    case "DB_AUTH": cfg.Auth = value; break;
                }
            }
            return cfg;
        }

        public string BuildConnectionString(string password)
        {
            return BuildConnectionString(password, Database);
        }

        // Construit une connection string avec un nom de BD override (sert à se connecter à
        // 'dynamics' pour lister les compagnies sans toucher au champ Database actuel).
        public string BuildConnectionString(string password, string databaseOverride)
        {
            var b = new SqlConnectionStringBuilder
            {
                DataSource = Server,
                InitialCatalog = string.IsNullOrEmpty(databaseOverride) ? Database : databaseOverride,
                ApplicationName = "ExtenderDataManager",
                ConnectTimeout = 15
            };
            if (IsWindowsAuth)
            {
                b.IntegratedSecurity = true;
            }
            else
            {
                b.UserID = User;
                b.Password = password ?? "";
            }
            return b.ConnectionString;
        }

        // Sauve les valeurs (sans mot de passe) dans .env pour les pré-remplir au prochain démarrage.
        public void Save()
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".env");
            var lines = new[]
            {
                "# Configuration de connexion SQL Server (BD Dynamics GP)",
                "# Les valeurs ci-dessous sont les derniers paramètres utilisés.",
                "# Le mot de passe est toujours demandé au runtime (jamais stocké).",
                "DB_SERVER=" + (Server ?? ""),
                "DB_USER=" + (User ?? ""),
                "DB_NAME=" + (Database ?? ""),
                "# Laisser DB_AUTH=SQL pour authentification SQL, ou DB_AUTH=WINDOWS pour Windows auth.",
                "DB_AUTH=" + (string.IsNullOrEmpty(Auth) ? "SQL" : Auth)
            };
            try { File.WriteAllLines(path, lines); }
            catch { /* read-only file system / permission denied → silencieux */ }
        }
    }
}
