using System;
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
    }
}
