using System;
using System.Collections.Generic;
using System.Linq;
using ExtenderDataManager.Models;
using ClosedXML.Excel;

namespace ExtenderDataManager.Services
{
    public class ExportService
    {
        private readonly ExtenderRepository _repo;

        private readonly Dictionary<int, Dictionary<int, string>> _listCache
            = new Dictionary<int, Dictionary<int, string>>();

        public const string InstructionsSheetName = "Instructions";
        public const string SnapshotSheetName = "_Snapshot";
        public const string ListsSnapshotSheetName = "_ListsSnapshot";

        public ExportService(ExtenderRepository repo)
        {
            _repo = repo;
        }

        public int ExportToXlsx(ExtenderResource resource, List<ExtenderField> fields, string path)
        {
            var records = _repo.GetRecords(resource, fields);

            using (var wb = new XLWorkbook())
            {
                // 1) Feuille Instructions (1ère, active à l'ouverture)
                var instructions = wb.Worksheets.Add(InstructionsSheetName);
                WriteInstructionsSheet(instructions, resource);

                // 2) Feuille principale de données
                var ws = wb.Worksheets.Add(SanitizeSheetName(resource.Id));
                var listSheets = BuildListSheetNameMap(wb, fields);
                WriteHeaders(ws, resource, fields, listSheets);

                int rowIdx = 2;
                foreach (var rec in records)
                {
                    int col = 1;
                    ws.Cell(rowIdx, col++).Value = rec.RecordId;
                    foreach (var slot in resource.HeaderSlots)
                    {
                        var v = rec.HeaderValues.TryGetValue(slot.SlotName, out var hv) ? hv : "";
                        ws.Cell(rowIdx, col++).Value = v ?? "";
                    }
                    foreach (var f in fields)
                    {
                        if (rec.FieldValues.TryGetValue(f.FieldId, out var v) && v != null)
                            SetCellValue(ws.Cell(rowIdx, col), v, f);
                        col++;
                    }
                    rowIdx++;
                }

                ApplyHeaderColumnStyle(ws, resource, rowIdx - 1);
                WriteListReferenceSheets(wb, listSheets);

                // 3) Feuilles _Snapshot cachées : copie EXACTE des données et des listes
                //    avant édition. Permet à la ré-import de savoir précisément ce que l'utilisateur a touché.
                WriteSnapshotSheet(wb, ws);
                WriteListsSnapshot(wb);

                try { ws.Columns().AdjustToContents(); } catch { }
                instructions.SetTabActive();
                wb.SaveAs(path);
            }

            return records.Count;
        }

        public void ExportTemplateToXlsx(ExtenderResource resource, List<ExtenderField> fields, string path)
        {
            using (var wb = new XLWorkbook())
            {
                var instructions = wb.Worksheets.Add(InstructionsSheetName);
                WriteInstructionsSheet(instructions, resource);

                var ws = wb.Worksheets.Add(SanitizeSheetName(resource.Id));
                var listSheets = BuildListSheetNameMap(wb, fields);
                WriteHeaders(ws, resource, fields, listSheets);
                ApplyHeaderColumnStyle(ws, resource, 1);
                WriteListReferenceSheets(wb, listSheets);

                // Snapshots cachés (données + listes) — utilisés à la ré-import pour la validation
                // et la détection précise des modifications.
                WriteSnapshotSheet(wb, ws);
                WriteListsSnapshot(wb);

                try { ws.Columns().AdjustToContents(); } catch { }
                instructions.SetTabActive();
                wb.SaveAs(path);
            }
        }

        // ----------------------------------------------------------------
        // Instructions sheet
        // ----------------------------------------------------------------

        private void WriteInstructionsSheet(IXLWorksheet ws, ExtenderResource resource)
        {
            ws.Cell(1, 1).Value = "Instructions — Extender Data Manager";
            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(1, 1).Style.Font.FontSize = 16;
            ws.Range(1, 1, 1, 4).Merge();

            int r = 3;
            void H(string text)
            {
                ws.Cell(r, 1).Value = text;
                ws.Cell(r, 1).Style.Font.Bold = true;
                ws.Cell(r, 1).Style.Font.FontSize = 12;
                ws.Cell(r, 1).Style.Fill.BackgroundColor = XLColor.LightSteelBlue;
                ws.Range(r, 1, r, 4).Merge();
                r += 1;
            }
            void P(string text)
            {
                ws.Cell(r, 1).Value = text;
                ws.Range(r, 1, r, 4).Merge();
                ws.Cell(r, 1).Style.Alignment.WrapText = true;
                ws.Cell(r, 1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
                ws.Row(r).Height = Math.Max(18, text.Length / 6);
                r += 1;
            }
            void Spacer() { r += 1; }

            H("Avant de modifier ce fichier");
            P("Ce classeur permet de modifier les enregistrements de la ressource Extender ci-dessous et de les ré-importer. Lire ces consignes avant toute modification.");

            Spacer();
            H("Colonne Extender_Record_ID (en BLEU PÂLE)");
            P("Cette colonne identifie chaque enregistrement existant. NE PAS MODIFIER les valeurs présentes.");
            P("Pour ajouter un nouvel enregistrement, ajouter une ligne en bas du tableau et LAISSER la cellule Extender_Record_ID VIDE — un identifiant sera attribué automatiquement à l'importation.");

            Spacer();
            H("Colonnes des clés (en GRIS PÂLE)");
            string keyNames = resource.HeaderSlots.Count > 0
                ? string.Join(", ", resource.HeaderSlots.Select(s => "« " + s.Prompt + " »"))
                : "(aucune clé configurée)";
            P("Les colonnes-clés identifient l'enregistrement dans le système. Pour cette ressource : " + keyNames + ".");
            P("Pour les enregistrements existants, ne pas modifier ces colonnes — elles servent à retrouver l'enregistrement. Pour un nouvel enregistrement, ces colonnes doivent être remplies en respectant la configuration de la ressource (ex : numéro de compte, identifiant principal).");

            Spacer();
            H("Lignes supprimées");
            P("Une ligne supprimée du tableau n'entraîne PAS la suppression de l'enregistrement correspondant. Pour des raisons de sécurité, la suppression est simplement ignorée à l'importation. Pour retirer un enregistrement définitivement, utiliser l'interface d'origine.");

            Spacer();
            H("Structure du fichier");
            P("La structure des colonnes (nombre, noms, ordre) doit rester strictement identique à l'export d'origine. Si une colonne est renommée, ajoutée, supprimée, ou si l'ordre est modifié, le fichier sera REFUSÉ lors de l'importation.");

            Spacer();
            H("Feuille _Snapshot");
            P("Une feuille cachée nommée « _Snapshot » contient l'état d'origine au moment de l'export. Elle est utilisée pour détecter les modifications réelles. Ne pas la modifier ni la supprimer.");

            Spacer();
            H("Listes de valeurs");
            P("Pour les colonnes de type Liste, les valeurs valides sont listées dans des onglets dédiés (un onglet par liste). Une note sur l'en-tête de colonne indique l'onglet à consulter.");
            P("Modification d'un item existant : changer la cellule « Valeur » sur sa ligne. À l'importation, le changement sera détecté et une confirmation sera demandée avant de modifier la liste en BD.");
            P("Ajout d'un nouvel item : créer une ligne dans l'onglet de référence avec Extender_List_ID renseigné, Extender_List_Item_ID laissé vide (auto-assigné) et la nouvelle valeur dans « Valeur ».");
            P("Suppression d'un item : retirer une ligne d'une liste n'entraîne PAS la suppression dans la BD. Même règle de sécurité que pour les enregistrements principaux.");
            P("Une feuille cachée « _ListsSnapshot » conserve l'état initial des listes au moment de l'export. Lors de la ré-importation, seuls les items que vous avez réellement touchés (différents du snapshot) sont proposés en confirmation — les items inchangés sont ignorés silencieusement.");

            ws.Column(1).Width = 28;
            ws.Column(2).Width = 28;
            ws.Column(3).Width = 28;
            ws.Column(4).Width = 28;
        }

        // ----------------------------------------------------------------
        // Snapshot sheet (hidden, identique à la feuille principale)
        // ----------------------------------------------------------------

        private void WriteSnapshotSheet(XLWorkbook wb, IXLWorksheet mainSheet)
        {
            var snap = mainSheet.CopyTo(SnapshotSheetName);
            snap.Visibility = XLWorksheetVisibility.Hidden;
        }

        // Crée une feuille hidden consolidant toutes les listes de référence visibles
        // (en-tête Extender_List_ID / Extender_List_Item_ID / Valeur).
        // Sert à la ré-import pour détecter UNIQUEMENT les modifications faites par l'utilisateur.
        private void WriteListsSnapshot(XLWorkbook wb)
        {
            var snap = wb.Worksheets.Add(ListsSnapshotSheetName);
            snap.Visibility = XLWorksheetVisibility.Hidden;
            snap.Cell(1, 1).Value = "Extender_List_ID";
            snap.Cell(1, 2).Value = "Extender_List_Item_ID";
            snap.Cell(1, 3).Value = "Valeur";

            int outRow = 2;
            foreach (var ws in wb.Worksheets)
            {
                if (string.Equals(ws.Name, ListsSnapshotSheetName, StringComparison.OrdinalIgnoreCase)) continue;
                if (ws.Visibility != XLWorksheetVisibility.Visible) continue;
                var h1 = (ws.Cell(1, 1).GetString() ?? "").Trim();
                var h2 = (ws.Cell(1, 2).GetString() ?? "").Trim();
                var h3 = (ws.Cell(1, 3).GetString() ?? "").Trim();
                if (!string.Equals(h1, "Extender_List_ID", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(h2, "Extender_List_Item_ID", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(h3, "Valeur", StringComparison.OrdinalIgnoreCase)) continue;

                int last;
                try { last = ws.LastRowUsed()?.RowNumber() ?? 1; } catch { continue; }
                for (int r = 2; r <= last; r++)
                {
                    var lid = (ws.Cell(r, 1).GetString() ?? "").Trim();
                    var iid = (ws.Cell(r, 2).GetString() ?? "").Trim();
                    var val = (ws.Cell(r, 3).GetString() ?? "").Trim();
                    if (string.IsNullOrEmpty(lid) && string.IsNullOrEmpty(iid) && string.IsNullOrEmpty(val)) continue;
                    snap.Cell(outRow, 1).Value = lid;
                    snap.Cell(outRow, 2).Value = iid;
                    snap.Cell(outRow, 3).Value = val;
                    outRow++;
                }
            }
        }

        // ----------------------------------------------------------------
        // Méthodes partagées (inchangées hors coloration)
        // ----------------------------------------------------------------

        private Dictionary<int, string> BuildListSheetNameMap(XLWorkbook wb, List<ExtenderField> fields)
        {
            var result = new Dictionary<int, string>();
            var used = new HashSet<string>(wb.Worksheets.Select(w => w.Name), StringComparer.OrdinalIgnoreCase);

            var listIds = fields
                .Where(f => f.FieldType == ExtenderFieldType.List && f.ExtenderListId > 0)
                .Select(f => f.ExtenderListId)
                .Distinct();

            foreach (var listId in listIds)
            {
                var desc = SafeGetListDescription(listId);
                var name = SanitizeSheetName(string.IsNullOrWhiteSpace(desc) ? "Liste_" + listId : desc);
                if (used.Contains(name)) name = SanitizeSheetName(name + "_" + listId);
                result[listId] = name;
                used.Add(name);
            }
            return result;
        }

        private void WriteHeaders(IXLWorksheet ws, ExtenderResource resource, List<ExtenderField> fields,
            Dictionary<int, string> listSheetNames)
        {
            int col = 1;
            ws.Cell(1, col++).Value = "Extender_Record_ID";
            foreach (var slot in resource.HeaderSlots)
                ws.Cell(1, col++).Value = slot.Prompt;
            foreach (var f in fields)
            {
                var headerCell = ws.Cell(1, col);
                headerCell.Value = string.IsNullOrEmpty(f.FieldName) ? "Field_" + f.FieldId : f.FieldName;

                if (f.FieldType == ExtenderFieldType.List
                    && f.ExtenderListId > 0
                    && listSheetNames != null
                    && listSheetNames.TryGetValue(f.ExtenderListId, out var sheetName))
                {
                    headerCell.CreateComment()
                              .SetAuthor("Extender Data Manager")
                              .AddText($"Liste définie dans la feuille « {sheetName} ».");
                }
                col++;
            }
            ws.Row(1).Style.Font.Bold = true;
            ws.SheetView.FreezeRows(1);
        }

        // Couleurs différentes : Record_ID en bleu pâle, slots header en gris pâle.
        private void ApplyHeaderColumnStyle(IXLWorksheet ws, ExtenderResource resource, int lastRow)
        {
            int recIdCol = 1;
            int firstSlotCol = 2;
            int lastSlotCol = 1 + resource.HeaderSlots.Count;

            // Record_ID — bleu pâle
            var recIdRange = ws.Range(1, recIdCol, Math.Max(lastRow, 1), recIdCol);
            recIdRange.Style.Fill.BackgroundColor = XLColor.LightBlue;
            var recIdHeader = ws.Cell(1, recIdCol);
            recIdHeader.Style.Font.Italic = true;
            recIdHeader.Style.Font.Bold = true;

            // Slots header (clés / PrimaryId / Description / SecondaryId) — gris pâle
            for (int c = firstSlotCol; c <= lastSlotCol; c++)
            {
                var range = ws.Range(1, c, Math.Max(lastRow, 1), c);
                range.Style.Fill.BackgroundColor = XLColor.LightGray;
                var headerCell = ws.Cell(1, c);
                headerCell.Style.Font.Italic = true;
                headerCell.Style.Font.Bold = true;
            }
        }

        private void WriteListReferenceSheets(XLWorkbook wb, Dictionary<int, string> listSheetNames)
        {
            foreach (var kv in listSheetNames)
            {
                var ws = wb.Worksheets.Add(kv.Value);
                ws.Cell(1, 1).Value = "Extender_List_ID";
                ws.Cell(1, 2).Value = "Extender_List_Item_ID";
                ws.Cell(1, 3).Value = "Valeur";
                ws.Row(1).Style.Font.Bold = true;
                ws.SheetView.FreezeRows(1);
                ws.Column(1).Style.Fill.BackgroundColor = XLColor.LightGray;

                int row = 2;
                foreach (var item in _repo.GetListItems(kv.Key))
                {
                    ws.Cell(row, 1).Value = kv.Key;
                    ws.Cell(row, 2).Value = item.ItemId;
                    ws.Cell(row, 3).Value = item.DisplayValue ?? "";
                    row++;
                }
                try { ws.Columns().AdjustToContents(); } catch { }
            }
        }

        private string SafeGetListDescription(int listId)
        {
            try { return _repo.GetListDescription(listId); }
            catch { return null; }
        }

        private void SetCellValue(IXLCell cell, object value, ExtenderField field)
        {
            if (field.FieldType == ExtenderFieldType.List && field.ExtenderListId > 0
                && value is decimal listId)
            {
                var map = GetListMap(field.ExtenderListId);
                if (map.TryGetValue((int)listId, out var text))
                {
                    cell.Value = text;
                    return;
                }
                cell.Value = (double)listId;
                return;
            }

            if (field.FieldType == ExtenderFieldType.Checkbox && value is decimal cb)
            {
                cell.Value = (int)cb;
                cell.Style.NumberFormat.Format = "0";
                return;
            }

            switch (field.FieldType.GetValueTable())
            {
                case ExtenderValueTable.Number:
                    {
                        if (value is decimal d) { cell.Value = (double)d; cell.Style.NumberFormat.Format = "0.######"; }
                        else if (value is double db) cell.Value = db;
                        else cell.Value = value.ToString();
                        break;
                    }
                case ExtenderValueTable.Date:
                    {
                        if (value is DateTime dt)
                        {
                            cell.Value = dt;
                            cell.Style.DateFormat.Format = "yyyy-mm-dd";
                        }
                        else cell.Value = value.ToString();
                        break;
                    }
                case ExtenderValueTable.Time:
                    {
                        if (value is DateTime dtv) cell.Value = dtv.TimeOfDay.ToString(@"hh\:mm\:ss");
                        else if (value is TimeSpan ts) cell.Value = ts.ToString(@"hh\:mm\:ss");
                        else cell.Value = value.ToString();
                        break;
                    }
                default:
                    cell.Value = value?.ToString() ?? "";
                    break;
            }
        }

        private Dictionary<int, string> GetListMap(int listId)
        {
            if (_listCache.TryGetValue(listId, out var cached)) return cached;
            var items = _repo.GetListItems(listId);
            var map = items.ToDictionary(i => i.ItemId, i => i.DisplayValue ?? "");
            _listCache[listId] = map;
            return map;
        }

        private static string SanitizeSheetName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Export";
            var bad = new[] { '\\', '/', '?', '*', '[', ']', ':' };
            foreach (var c in bad) name = name.Replace(c, '_');
            if (name.Length > 31) name = name.Substring(0, 31);
            return name;
        }
    }
}
