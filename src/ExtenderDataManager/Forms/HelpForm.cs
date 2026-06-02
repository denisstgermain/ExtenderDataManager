using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace ExtenderDataManager.Forms
{
    public class HelpForm : Form
    {
        public HelpForm()
        {
            Text = "Aide — Extender Data Manager";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(700, 500);
            ClientSize = new Size(820, 620);
            Font = new Font("Segoe UI", 9F);

            var rtb = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = SystemColors.Window,
                BorderStyle = BorderStyle.None,
                DetectUrls = true
            };
            rtb.Rtf = BuildHelpRtf();
            Controls.Add(rtb);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8) };
            var closeBtn = new Button { Text = "Fermer", Width = 90, Height = 28, DialogResult = DialogResult.OK };
            closeBtn.Left = ClientSize.Width - closeBtn.Width - 16;
            closeBtn.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            bottom.Controls.Add(closeBtn);
            Controls.Add(bottom);
            AcceptButton = closeBtn;
            CancelButton = closeBtn;
        }

        private static string BuildHelpRtf()
        {
            // Construit un RTF minimal avec en-têtes en gras et taille fixe.
            // RTF font table : f0 = Segoe UI, f1 = Consolas (pour les exemples).
            var sb = new StringBuilder();
            sb.Append(@"{\rtf1\ansi\ansicpg1252\deff0\nouicompat\deflang1036");
            sb.Append(@"{\fonttbl{\f0\fnil\fcharset0 Segoe UI;}{\f1\fnil\fcharset0 Consolas;}}");
            sb.Append(@"{\colortbl ;\red0\green102\blue204;\red100\green100\blue100;}");
            sb.Append(@"\viewkind4\uc1\pard\sa120\f0\fs20 ");

            H1(sb, "Extender Data Manager");
            P(sb, "Outil pour importer et exporter des donn\\u233?es vers les fen\\u234?tres et formulaires Extender (eOne) dans Dynamics GP. Round-trip Excel : exporter, modifier, r\\u233?-importer.");

            H1(sb, "1. Connexion");
            P(sb, "Au lancement, la fen\\u234?tre de connexion utilise le serveur, la base de donn\\u233?es et le nom d''utilisateur du fichier .env situ\\u233? \\u224? c\\u244?t\\u233? de l''exe. Saisir le mot de passe et cliquer Se connecter.");
            P(sb, "Pour changer de base de donn\\u233?es ou de serveur, modifier les champs au login, ou \\u233?diter le fichier .env.");

            H1(sb, "2. Ressources Extender");
            P(sb, "Le dropdown du haut liste les fen\\u234?tres (\\u178?\\u178? Fen\\u234?tres \\u178?\\u178?) et les formulaires (\\u178?\\u178? Formulaires \\u178?\\u178?) lus depuis EXT20100 et EXT20200. Choisir une ressource charge automatiquement ses champs dans la grille.");

            H1(sb, "3. Importer");
            P(sb, "Cliquer le bouton Importer. Un s\\u233?lecteur s''ouvre : choisir un fichier .csv ou .xlsx.");
            Bullet(sb, "Le fichier doit avoir une ligne d''en-t\\u234?te avec les noms de colonnes.");
            Bullet(sb, "Les colonnes sont auto-mapp\\u233?es \\u224? la grille par nom (insensible \\u224? la casse, aux accents et aux espaces).");
            Bullet(sb, "Si la colonne Extender_Record_ID est pr\\u233?sente et non vide : UPDATE de l''enregistrement existant.");
            Bullet(sb, "Si elle est vide ou absente : INSERT (nouveau record).");
            P(sb, "Une confirmation s''affiche avec le mode (INSERT ou MIXTE) avant l''ex\\u233?cution. Les lignes en erreur sont rejet\\u233?es individuellement, les autres passent.");

            H1(sb, "4. Exporter");
            P(sb, "G\\u233?n\\u232?re un .xlsx avec tous les enregistrements de la ressource s\\u233?lectionn\\u233?e. Excel s''ouvre automatiquement \\u224? la fin.");
            Bullet(sb, "Colonnes Extender_Record_ID et clefs grisees : ne pas modifier.");
            Bullet(sb, "Une feuille par liste Extender est ajout\\u233?e comme r\\u233?f\\u233?rence (ID + valeur).");
            Bullet(sb, "Les colonnes List ont un commentaire sur l''en-t\\u234?te indiquant la feuille de r\\u233?f\\u233?rence \\u224? consulter.");

            H1(sb, "5. Mod\\u232?le");
            P(sb, "G\\u233?n\\u232?re un .xlsx vide (en-t\\u234?tes uniquement) pour cr\\u233?er de nouveaux records. Laisser la colonne Extender_Record_ID vide, remplir les autres, ré-importer.");

            H1(sb, "6. Validation");
            P(sb, "\\u192? l''import, chaque valeur est valid\\u233?e selon la configuration EXT20010 :");
            Bullet(sb, "Max_Characters : longueur max pour les Short String.");
            Bullet(sb, "String_Format : format Uppercase / Numeric Only / Alphanumeric / Alphanumeric Upper.");
            Bullet(sb, "DECPLCUR : nombre de d\\u233?cimales pour Currency/Number (arrondi).");
            Bullet(sb, "Lookups : la valeur texte est traduite vers son Extender_List_Item_ID.");

            H1(sb, "7. Erreurs");
            P(sb, "Si l''import g\\u233?n\\u232?re des erreurs, une fen\\u234?tre modale s''ouvre avec une grille (ligne, colonne fichier, champ Extender, valeur, message). Bouton Exporter en CSV pour sauvegarder la liste.");

            H1(sb, "8. Champs sp\\u233?ciaux");
            Bullet(sb, "Checkbox : accepte 1/0, true/false, oui/non, vrai/faux, x, vide.");
            Bullet(sb, "Date : formats yyyy-MM-dd, dd/MM/yyyy, MM/dd/yyyy.");
            Bullet(sb, "Time : HH:mm:ss.");
            Bullet(sb, "List : valeur texte qui correspond \\u224? un item de la liste \\u8212 voir l''onglet de r\\u233?f\\u233?rence dans l''.xlsx export\\u233?.");

            H1(sb, "9. Flux typique");
            P(sb, "Pour modifier des records existants :");
            sb.Append(@"\pard\sa60 ");
            sb.Append(@"\f0\fs20 1) Choisir la ressource\par");
            sb.Append(@"2) Cliquer Exporter, ouvrir le .xlsx, modifier les valeurs (sauf les colonnes gris\u233?es)\par");
            sb.Append(@"3) Sauvegarder le .xlsx\par");
            sb.Append(@"4) Cliquer Importer, choisir le .xlsx modifi\u233?, confirmer\par");
            sb.Append(@"\pard\sa120 ");
            P(sb, "Pour cr\\u233?er de nouveaux records : utiliser Mod\\u232?le au lieu d''Exporter, remplir, ré-importer.");

            sb.Append(@"}");
            return sb.ToString();
        }

        private static void H1(StringBuilder sb, string text)
        {
            sb.Append(@"\pard\sa180\sb240\b\fs28 ");
            sb.Append(EscapeRtf(text));
            sb.Append(@"\b0\fs20\par");
            sb.Append(@"\pard\sa120 ");
        }

        private static void P(StringBuilder sb, string text)
        {
            sb.Append(EscapeRtf(text));
            sb.Append(@"\par ");
        }

        private static void Bullet(StringBuilder sb, string text)
        {
            sb.Append(@"\bullet\tab ");
            sb.Append(EscapeRtf(text));
            sb.Append(@"\par ");
        }

        private static string EscapeRtf(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            // Les caractères de contrôle RTF { } \ doivent être escape.
            // Les caractères Unicode déjà inclus comme \u####? dans le texte source restent tels quels.
            var sb = new StringBuilder(s.Length);
            foreach (var c in s)
            {
                if (c == '\\' || c == '{' || c == '}') sb.Append('\\').Append(c);
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
