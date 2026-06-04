using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExtenderDataManager.Models;
using ClosedXML.Excel;

namespace ExtenderDataManager.Services
{
    public enum ListChangeKind
    {
        New,        // Item absent en BD
        Modified    // Item présent en BD avec une valeur différente
    }

    public class ListItemChange
    {
        public int ListId { get; set; }
        public string ListDescription { get; set; }
        public int ItemId { get; set; }       // 0 = à assigner par le repo (MAX+1)
        public string NewValue { get; set; }
        public string OldValue { get; set; }  // null si New
        public ListChangeKind Kind { get; set; }
    }

    // Scanne un .xlsx pour détecter les modifications faites aux feuilles de référence
    // de listes Extender (structure : Extender_List_ID | Extender_List_Item_ID | Valeur).
    public class ListChangeScanner
    {
        private readonly ExtenderRepository _repo;

        public ListChangeScanner(ExtenderRepository repo)
        {
            _repo = repo;
        }

        public List<ListItemChange> Scan(string xlsxPath)
        {
            var changes = new List<ListItemChange>();
            if (string.IsNullOrEmpty(xlsxPath) || !File.Exists(xlsxPath)) return changes;
            if (!xlsxPath.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) return changes;

            using (var wb = new XLWorkbook(xlsxPath))
            {
                // Lit le snapshot caché des listes : permet d'ignorer les items que l'utilisateur n'a pas touchés.
                var snapshot = ReadListsSnapshot(wb);

                foreach (var ws in wb.Worksheets)
                {
                    if (string.Equals(ws.Name, ExportService.ListsSnapshotSheetName, StringComparison.OrdinalIgnoreCase)) continue;
                    var rows = ReadListSheet(ws);
                    if (rows.Count == 0) continue;

                    // Groupe par listId trouvé dans la première colonne.
                    foreach (var grp in rows.GroupBy(r => r.ListId))
                    {
                        var listId = grp.Key;
                        if (listId <= 0) continue;

                        var dbItems = SafeGetItems(listId);
                        var dbById = dbItems.ToDictionary(i => i.ItemId, i => i.DisplayValue ?? "");
                        var desc = SafeGetDesc(listId);

                        foreach (var r in grp)
                        {
                            // Si snapshot connaît cet item avec la même valeur → user n'a pas touché → skip.
                            if (snapshot != null && r.ItemId > 0
                                && snapshot.TryGetValue((listId, r.ItemId), out var origVal)
                                && string.Equals((origVal ?? "").Trim(), (r.Value ?? "").Trim(), StringComparison.Ordinal))
                                continue;

                            // Item sans ID → nouveau, MAX+1 sera assigné à l'insertion.
                            if (r.ItemId <= 0)
                            {
                                if (string.IsNullOrWhiteSpace(r.Value)) continue;
                                changes.Add(new ListItemChange
                                {
                                    ListId = listId,
                                    ListDescription = desc,
                                    ItemId = 0,
                                    NewValue = r.Value,
                                    OldValue = null,
                                    Kind = ListChangeKind.New
                                });
                                continue;
                            }

                            // Item avec ID — comparer au DB.
                            if (dbById.TryGetValue(r.ItemId, out var oldVal))
                            {
                                if (!string.Equals(oldVal ?? "", r.Value ?? "", StringComparison.Ordinal))
                                {
                                    changes.Add(new ListItemChange
                                    {
                                        ListId = listId,
                                        ListDescription = desc,
                                        ItemId = r.ItemId,
                                        NewValue = r.Value ?? "",
                                        OldValue = oldVal,
                                        Kind = ListChangeKind.Modified
                                    });
                                }
                            }
                            else
                            {
                                // ID donné mais absent du DB → nouveau avec cet ID explicite.
                                if (string.IsNullOrWhiteSpace(r.Value)) continue;
                                changes.Add(new ListItemChange
                                {
                                    ListId = listId,
                                    ListDescription = desc,
                                    ItemId = r.ItemId,
                                    NewValue = r.Value,
                                    OldValue = null,
                                    Kind = ListChangeKind.New
                                });
                            }
                        }
                    }
                }
            }
            return changes;
        }

        private struct ListRow
        {
            public int ListId;
            public int ItemId;
            public string Value;
        }

        // Lit la feuille hidden "_ListsSnapshot" si présente. Renvoie un mapping
        // (listId, itemId) → valeur d'origine pour distinguer modifs réelles vs no-op.
        private static Dictionary<(int listId, int itemId), string> ReadListsSnapshot(XLWorkbook wb)
        {
            var ws = wb.Worksheets.FirstOrDefault(w =>
                string.Equals(w.Name, ExportService.ListsSnapshotSheetName, StringComparison.OrdinalIgnoreCase));
            if (ws == null) return null;

            var h1 = (ws.Cell(1, 1).GetString() ?? "").Trim();
            if (!string.Equals(h1, "Extender_List_ID", StringComparison.OrdinalIgnoreCase)) return null;

            var dict = new Dictionary<(int, int), string>();
            int last;
            try { last = ws.LastRowUsed()?.RowNumber() ?? 1; } catch { return dict; }
            for (int r = 2; r <= last; r++)
            {
                int lid = TryParseInt(ws.Cell(r, 1).GetString());
                int iid = TryParseInt(ws.Cell(r, 2).GetString());
                if (lid <= 0 || iid <= 0) continue;
                var val = (ws.Cell(r, 3).GetString() ?? "").Trim();
                dict[(lid, iid)] = val;
            }
            return dict;
        }

        // Vérifie que la feuille a les en-têtes attendus puis lit les lignes.
        // Renvoie une liste vide si la feuille n'est pas une feuille de liste (silently).
        private List<ListRow> ReadListSheet(IXLWorksheet ws)
        {
            var result = new List<ListRow>();
            var headerRow = ws.Row(1);
            string h1 = (headerRow.Cell(1).GetString() ?? "").Trim();
            string h2 = (headerRow.Cell(2).GetString() ?? "").Trim();
            string h3 = (headerRow.Cell(3).GetString() ?? "").Trim();
            if (!string.Equals(h1, "Extender_List_ID", StringComparison.OrdinalIgnoreCase)) return result;
            if (!string.Equals(h2, "Extender_List_Item_ID", StringComparison.OrdinalIgnoreCase)) return result;
            if (!string.Equals(h3, "Valeur", StringComparison.OrdinalIgnoreCase)) return result;

            int lastRow;
            try { lastRow = ws.LastRowUsed()?.RowNumber() ?? 1; }
            catch { return result; }

            // Toutes les lignes d'une feuille de référence appartiennent à la MÊME liste —
            // on infère donc le primaryListId depuis la première ligne renseignée. Si l'utilisateur
            // ajoute une nouvelle ligne en oubliant de remplir Extender_List_ID (colonne grisée),
            // on récupère quand même son ajout.
            int primaryListId = 0;
            for (int r = 2; r <= lastRow; r++)
            {
                int lid = TryParseInt(ws.Cell(r, 1).GetString());
                if (lid > 0) { primaryListId = lid; break; }
            }

            for (int r = 2; r <= lastRow; r++)
            {
                var row = ws.Row(r);
                if (row == null) continue;
                int listId = TryParseInt(row.Cell(1).GetString());
                int itemId = TryParseInt(row.Cell(2).GetString());
                string value = (row.Cell(3).GetString() ?? "").Trim();

                if (listId <= 0 && itemId <= 0 && string.IsNullOrWhiteSpace(value)) continue; // ligne vide

                // Fallback : si listId vide mais la ligne a un contenu, hérite du listId de la feuille.
                if (listId <= 0) listId = primaryListId;
                if (listId <= 0) continue; // toujours pas de rattachement → vraiment ignorer

                result.Add(new ListRow { ListId = listId, ItemId = itemId, Value = value });
            }
            return result;
        }

        private static int TryParseInt(string s)
        {
            if (int.TryParse((s ?? "").Trim(), out var n)) return n;
            return 0;
        }

        private List<ExtenderListItem> SafeGetItems(int listId)
        {
            try { return _repo.GetListItems(listId); }
            catch { return new List<ExtenderListItem>(); }
        }

        private string SafeGetDesc(int listId)
        {
            try { return _repo.GetListDescription(listId) ?? ("Liste #" + listId); }
            catch { return "Liste #" + listId; }
        }
    }
}
