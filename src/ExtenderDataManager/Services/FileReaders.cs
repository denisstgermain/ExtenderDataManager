using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ExtenderDataManager.Models;
using ClosedXML.Excel;
using CsvHelper;
using CsvHelper.Configuration;

namespace ExtenderDataManager.Services
{
    public interface IFileReader
    {
        List<string> Headers { get; }
        IEnumerable<ImportRow> ReadRows();
    }

    public static class FileReaderFactory
    {
        public static IFileReader Open(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new FileNotFoundException("Fichier introuvable : " + path);

            var ext = Path.GetExtension(path).ToLowerInvariant();
            switch (ext)
            {
                case ".csv":
                case ".txt":
                    return new CsvFileReader(path);
                case ".xlsx":
                case ".xlsm":
                    return new XlsxFileReader(path);
                default:
                    throw new NotSupportedException("Format non supporté : " + ext);
            }
        }
    }

    public class CsvFileReader : IFileReader
    {
        private readonly string _path;
        public List<string> Headers { get; } = new List<string>();

        public CsvFileReader(string path)
        {
            _path = path;
            using (var reader = new StreamReader(path))
            using (var csv = new CsvReader(reader, BuildConfig()))
            {
                if (!csv.Read() || !csv.ReadHeader())
                    return;
                foreach (var h in csv.HeaderRecord) Headers.Add(h?.Trim() ?? "");
            }
        }

        public IEnumerable<ImportRow> ReadRows()
        {
            using (var reader = new StreamReader(_path))
            using (var csv = new CsvReader(reader, BuildConfig()))
            {
                csv.Read();
                csv.ReadHeader();
                int rowNum = 1;
                while (csv.Read())
                {
                    rowNum++;
                    var row = new ImportRow { RowNumber = rowNum };
                    foreach (var h in Headers)
                    {
                        if (string.IsNullOrEmpty(h)) continue;
                        try { row.Values[h] = csv.GetField(h)?.Trim() ?? ""; }
                        catch (Exception ex)
                        {
                            // Ne pas blanchir en silence : signaler la cellule illisible pour que
                            // le moteur d'import / l'aperçu remonte une erreur de ligne visible.
                            row.Values[h] = "";
                            row.ReadError = (string.IsNullOrEmpty(row.ReadError) ? "" : row.ReadError + " ; ")
                                + $"colonne « {h} » illisible : {ex.Message}";
                        }
                    }
                    yield return row;
                }
            }
        }

        private static CsvConfiguration BuildConfig()
        {
            return new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = true,
                DetectDelimiter = true,
                TrimOptions = TrimOptions.Trim,
                MissingFieldFound = null,
                BadDataFound = null
            };
        }
    }

    public class XlsxFileReader : IFileReader
    {
        private readonly string _path;
        public List<string> Headers { get; } = new List<string>();

        // Noms de feuilles à ignorer (gérées par l'app) — peu importe la casse.
        private static readonly string[] ReservedSheets = { ExportService.InstructionsSheetName, ExportService.SnapshotSheetName };

        public XlsxFileReader(string path)
        {
            _path = path;
            using (var wb = new XLWorkbook(path))
            {
                var ws = PickMainSheet(wb);
                if (ws == null) return;
                var headerRow = ws.FirstRowUsed();
                if (headerRow == null) return;
                foreach (var cell in headerRow.CellsUsed())
                {
                    Headers.Add((cell.GetString() ?? "").Trim());
                }
            }
        }

        // Trouve la première feuille visible qui n'est pas une feuille réservée.
        private static IXLWorksheet PickMainSheet(XLWorkbook wb)
        {
            foreach (var ws in wb.Worksheets)
            {
                if (ws.Visibility != XLWorksheetVisibility.Visible) continue;
                if (ReservedSheets.Any(rs => string.Equals(ws.Name, rs, StringComparison.OrdinalIgnoreCase))) continue;
                return ws;
            }
            return null;
        }

        public IEnumerable<ImportRow> ReadRows()
        {
            using (var wb = new XLWorkbook(_path))
            {
                var ws = PickMainSheet(wb);
                if (ws == null) yield break;
                var rows = ws.RangeUsed()?.RowsUsed();
                if (rows == null) yield break;

                bool first = true;
                int rowNum = 0;
                foreach (var r in rows)
                {
                    rowNum++;
                    if (first) { first = false; continue; }

                    var row = new ImportRow { RowNumber = rowNum };
                    for (int i = 0; i < Headers.Count; i++)
                    {
                        var header = Headers[i];
                        if (string.IsNullOrEmpty(header)) continue;
                        var cell = r.Cell(i + 1);
                        row.Values[header] = ReadCell(cell);
                    }
                    yield return row;
                }
            }
        }

        private static string ReadCell(IXLCell cell)
        {
            if (cell == null || cell.IsEmpty()) return "";

            // Préserver les dates/heures dans un format ISO stable que le moteur reparse ensuite.
            if (cell.DataType == XLDataType.DateTime)
            {
                var dt = cell.GetDateTime();
                return dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
            if (cell.DataType == XLDataType.TimeSpan)
            {
                return cell.GetTimeSpan().ToString();
            }
            if (cell.DataType == XLDataType.Number)
            {
                return cell.GetDouble().ToString(CultureInfo.InvariantCulture);
            }
            return cell.GetString()?.Trim() ?? "";
        }
    }
}
