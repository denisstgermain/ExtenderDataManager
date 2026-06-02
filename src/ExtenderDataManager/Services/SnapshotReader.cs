using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExtenderDataManager.Models;
using ClosedXML.Excel;

namespace ExtenderDataManager.Services
{
    // Lit la feuille hidden "_Snapshot" d'un .xlsx exporté par cet outil.
    // Permet de comparer file→snapshot lors de la ré-import pour ne traiter
    // QUE les lignes que l'utilisateur a réellement modifiées.
    public class Snapshot
    {
        public List<string> Headers { get; set; } = new List<string>();
        // Indexe les lignes par Extender_Record_ID (colonne 1).
        public Dictionary<int, Dictionary<string, string>> RowsByRecordId { get; }
            = new Dictionary<int, Dictionary<string, string>>();

        public bool IsEmpty => RowsByRecordId.Count == 0;
    }

    public static class SnapshotReader
    {
        public const string SheetName = "_Snapshot";

        // Renvoie null si le fichier n'a pas de feuille _Snapshot (ex: CSV, ou xlsx non issu de notre export).
        public static Snapshot Read(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) return null;

            using (var wb = new XLWorkbook(path))
            {
                var ws = wb.Worksheets.FirstOrDefault(w =>
                    string.Equals(w.Name, SheetName, StringComparison.OrdinalIgnoreCase));
                if (ws == null) return null;

                var snap = new Snapshot();

                // Headers
                var headerRow = ws.FirstRowUsed();
                if (headerRow == null) return snap;
                foreach (var cell in headerRow.CellsUsed())
                    snap.Headers.Add((cell.GetString() ?? "").Trim());

                if (snap.Headers.Count == 0) return snap;

                // Indexe par Record_ID (colonne 1)
                var range = ws.RangeUsed();
                if (range == null) return snap;

                bool first = true;
                foreach (var r in range.RowsUsed())
                {
                    if (first) { first = false; continue; }
                    int recordId = TryParseInt(ReadCell(r.Cell(1)));
                    if (recordId <= 0) continue;

                    var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < snap.Headers.Count; i++)
                    {
                        var h = snap.Headers[i];
                        if (string.IsNullOrEmpty(h)) continue;
                        dict[h] = ReadCell(r.Cell(i + 1));
                    }
                    snap.RowsByRecordId[recordId] = dict;
                }
                return snap;
            }
        }

        private static string ReadCell(IXLCell cell)
        {
            if (cell == null || cell.IsEmpty()) return "";
            if (cell.DataType == XLDataType.DateTime)
                return cell.GetDateTime().ToString("yyyy-MM-dd HH:mm:ss");
            if (cell.DataType == XLDataType.TimeSpan)
                return cell.GetTimeSpan().ToString();
            if (cell.DataType == XLDataType.Number)
                return cell.GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture);
            return (cell.GetString() ?? "").Trim();
        }

        private static int TryParseInt(string s)
        {
            return int.TryParse((s ?? "").Trim(), out var n) ? n : 0;
        }

        // Compare cellule à cellule la ligne du fichier vs la ligne du snapshot pour le même record_id.
        // Retourne true si rigoureusement identiques sur toutes les colonnes du snapshot.
        public static bool IsRowUnchanged(ImportRow fileRow, Snapshot snapshot, int recordId)
        {
            if (snapshot == null || !snapshot.RowsByRecordId.TryGetValue(recordId, out var snapRow))
                return false;
            foreach (var header in snapshot.Headers)
            {
                if (string.IsNullOrEmpty(header)) continue;
                var snapVal = (snapRow.TryGetValue(header, out var sv) ? sv : "") ?? "";
                var fileVal = (fileRow.Values.TryGetValue(header, out var fv) ? fv : "") ?? "";
                if (!string.Equals(snapVal.Trim(), fileVal.Trim(), StringComparison.Ordinal))
                    return false;
            }
            return true;
        }
    }
}
