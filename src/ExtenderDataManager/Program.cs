using System;
using System.IO;
using System.Windows.Forms;
using ExtenderDataManager.Forms;
using ExtenderDataManager.Services;

namespace ExtenderDataManager
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Handler global pour les exceptions WinForms (UI thread).
            Application.ThreadException += (s, e) => ShowFatalError(e.Exception);
            // Handler global pour les exceptions hors UI thread.
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowFatalError(e.ExceptionObject as Exception);

            // Pre-flight : warning si le dossier n'est pas writable (.env ne pourra pas sauvegarder les prefs).
            CheckEnvWritable();

            var env = EnvConfig.Load();

            using (var login = new LoginForm(env))
            {
                if (login.ShowDialog() != DialogResult.OK) return;

                using (var main = new MainForm(login.ConnectionString))
                {
                    Application.Run(main);
                }
            }
        }

        private static void CheckEnvWritable()
        {
            try
            {
                var dir = AppDomain.CurrentDomain.BaseDirectory;
                var testFile = Path.Combine(dir, ".envwritetest_" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(testFile, "");
                File.Delete(testFile);
            }
            catch
            {
                MessageBox.Show(
                    "Le dossier de l'application est en lecture seule.\n\n" +
                    "Tes préférences (serveur, utilisateur, compagnie) ne seront pas sauvegardées entre les sessions.\n\n" +
                    "Recommandation : installer l'app dans un dossier où tu as les droits d'écriture (ex: C:\\Apps\\ExtenderDataManager\\). " +
                    "Évite C:\\Program Files\\.",
                    "Avertissement — dossier en lecture seule",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static void ShowFatalError(Exception ex)
        {
            var msg = ex?.ToString() ?? "Erreur inconnue (exception null).";
            try
            {
                MessageBox.Show(
                    "Une erreur inattendue est survenue. L'application va se fermer.\n\n" +
                    "Détails techniques :\n" + msg,
                    "Erreur — Extender Data Manager",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch
            {
                // Si MessageBox lui-même échoue (rare), on ne peut rien faire de plus.
            }
        }
    }
}
