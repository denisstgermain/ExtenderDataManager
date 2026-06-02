using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ExtenderDataManager.Models;

namespace ExtenderDataManager.Services
{
    public class ImportEngine
    {
        private readonly ExtenderRepository _repo;
        private readonly Dictionary<int, Dictionary<string, int>> _listCache
            = new Dictionary<int, Dictionary<string, int>>();

        public ImportEngine(ExtenderRepository repo)
        {
            _repo = repo;
        }

        public ImportResult Run(
            ExtenderResource resource,
            List<ExtenderField> fields,
            ImportMapping mapping,
            IFileReader reader,
            Action<int, string> onProgress = null,
            Snapshot snapshot = null)
        {
            var result = new ImportResult();
            int rowNum = 0;

            foreach (var row in reader.ReadRows())
            {
                rowNum++;

                // Skip silencieux les rangs identiques au snapshot (no-op) —
                // ils ne comptent pas comme « lignes à importer » et ne polluent pas le log.
                var idForSkipCheck = TryGetRecordId(row, mapping);
                if (idForSkipCheck.HasValue && SnapshotReader.IsRowUnchanged(row, snapshot, idForSkipCheck.Value))
                    continue;

                result.TotalRows++;

                try
                {
                    var headerValues = BuildHeaderValues(row, mapping, resource);
                    var values = BuildValues(row, mapping, fields);

                    var missing = fields
                        .Where(f => f.Required && !values.Any(v => v.Field.FieldId == f.FieldId))
                        .ToList();
                    if (missing.Count > 0)
                    {
                        throw new ImportFieldException(null, missing[0].FieldName, null,
                            "Champ(s) requis manquant(s) : " + string.Join(", ", missing.Select(m => m.FieldName)));
                    }

                    var existingId = TryGetRecordId(row, mapping);
                    if (existingId.HasValue)
                    {
                        _repo.UpdateRecord(resource, existingId.Value, headerValues, values);
                        onProgress?.Invoke(rowNum, $"Ligne {row.RowNumber} : UPDATE #{existingId.Value}");
                    }
                    else
                    {
                        var newId = _repo.InsertRecord(resource, headerValues, values);
                        onProgress?.Invoke(rowNum, $"Ligne {row.RowNumber} : INSERT #{newId}");
                    }
                    result.SuccessCount++;
                }
                catch (ImportFieldException fex)
                {
                    var err = new ImportError
                    {
                        RowNumber = row.RowNumber,
                        FileColumn = fex.FileColumn,
                        FieldName = fex.FieldName,
                        Value = fex.RawValue,
                        Message = fex.Message
                    };
                    result.Errors.Add(err);
                    onProgress?.Invoke(rowNum, $"Ligne {row.RowNumber} : ERREUR — {fex.Message}");
                }
                catch (Exception ex)
                {
                    result.Errors.Add(new ImportError
                    {
                        RowNumber = row.RowNumber,
                        Message = ex.Message
                    });
                    onProgress?.Invoke(rowNum, $"Ligne {row.RowNumber} : ERREUR — {ex.Message}");
                }
            }

            return result;
        }

        private static int? TryGetRecordId(ImportRow row, ImportMapping mapping)
        {
            if (string.IsNullOrEmpty(mapping.RecordIdColumn)) return null;
            if (!row.Values.TryGetValue(mapping.RecordIdColumn, out var raw)) return null;
            if (string.IsNullOrWhiteSpace(raw)) return null;
            if (int.TryParse(raw.Trim(), out var id) && id > 0) return id;
            return null;
        }

        private static Dictionary<string, string> BuildHeaderValues(ImportRow row, ImportMapping mapping, ExtenderResource resource)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var slot in resource.HeaderSlots)
            {
                if (!mapping.HeaderColumns.TryGetValue(slot.SlotName, out var col) || string.IsNullOrEmpty(col))
                {
                    result[slot.SlotName] = "";
                    continue;
                }
                result[slot.SlotName] = row.Values.TryGetValue(col, out var v) ? (v ?? "") : "";
            }
            return result;
        }

        private List<(ExtenderField Field, object Value)> BuildValues(
            ImportRow row, ImportMapping mapping, List<ExtenderField> fields)
        {
            var result = new List<(ExtenderField, object)>();

            foreach (var field in fields)
            {
                if (!mapping.FieldColumns.TryGetValue(field.FieldId, out var col)) continue;
                if (string.IsNullOrEmpty(col)) continue;
                if (!row.Values.TryGetValue(col, out var raw) || string.IsNullOrWhiteSpace(raw)) continue;

                object converted;
                try { converted = ConvertValue(field, raw); }
                catch (ImportFieldException fex)
                {
                    // Compléter le contexte si l'exception n'a pas encore le file column.
                    throw new ImportFieldException(
                        fex.FileColumn ?? col,
                        fex.FieldName ?? field.FieldName,
                        fex.RawValue ?? raw,
                        $"Colonne « {col} » → champ « {field.FieldName} » : {fex.Message}");
                }
                catch (Exception ex)
                {
                    throw new ImportFieldException(col, field.FieldName, raw,
                        $"Colonne « {col} » → champ « {field.FieldName} » : {ex.Message}");
                }
                if (converted != null) result.Add((field, converted));
            }

            return result;
        }

        private object ConvertValue(ExtenderField field, string raw)
        {
            raw = raw.Trim();
            if (raw.Length == 0) return null;

            // List : traduction texte → Extender_List_Item_ID.
            if (field.FieldType == ExtenderFieldType.List && field.ExtenderListId > 0)
            {
                var map = GetListMap(field.ExtenderListId);
                if (map.TryGetValue(raw, out var id)) return (decimal)id;
                if (int.TryParse(raw, out var asId) && map.Values.Contains(asId)) return (decimal)asId;
                throw new FormatException(
                    $"Valeur « {raw} » introuvable dans la liste Extender #{field.ExtenderListId}");
            }

            switch (field.FieldType.GetValueTable())
            {
                case ExtenderValueTable.String:
                    return ProcessStringValue(field, raw);

                case ExtenderValueTable.Number:
                    return ProcessNumberValue(field, raw);

                case ExtenderValueTable.Date:
                    {
                        if (DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var dt)) return dt.Date;
                        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out dt)) return dt.Date;
                        if (DateTime.TryParseExact(raw, new[] { "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "dd/MM/yyyy", "MM/dd/yyyy" },
                                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out dt)) return dt.Date;
                        throw new FormatException($"« {raw} » n'est pas une date valide");
                    }

                case ExtenderValueTable.Time:
                    {
                        if (TimeSpan.TryParse(raw, CultureInfo.InvariantCulture, out var ts)) return ts;
                        if (DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var dt))
                            return dt.TimeOfDay;
                        throw new FormatException($"« {raw} » n'est pas une heure valide");
                    }

                default:
                    return null;
            }
        }

        // ---- Validation enrichie : strings ----
        private static string ProcessStringValue(ExtenderField field, string raw)
        {
            // 1) String_Format (Numeric/Uppercase/Alphanumeric/etc.)
            switch (field.StringFormat)
            {
                case 2: // Numeric Only
                    if (!Regex.IsMatch(raw, @"^[0-9]*$"))
                        throw new FormatException($"« {raw} » ne respecte pas le format Numeric Only");
                    break;
                case 3: // Uppercase Only
                    raw = raw.ToUpperInvariant();
                    break;
                case 4: // Alphanumeric Only
                    if (!Regex.IsMatch(raw, @"^[A-Za-z0-9]*$"))
                        throw new FormatException($"« {raw} » ne respecte pas le format Alphanumeric Only");
                    break;
                case 5: // Alphanumeric Uppercase Only
                    raw = raw.ToUpperInvariant();
                    if (!Regex.IsMatch(raw, @"^[A-Z0-9]*$"))
                        throw new FormatException($"« {raw} » ne respecte pas le format Alphanumeric Uppercase");
                    break;
            }

            // 2) Longueur max
            int limit;
            if (field.FieldType == ExtenderFieldType.ShortString && field.MaxCharacters > 0)
                limit = field.MaxCharacters;
            else
                limit = 255;

            if (raw.Length > limit)
                throw new FormatException($"longueur {raw.Length} > max {limit}");

            return raw;
        }

        // ---- Validation enrichie : nombres (Currency, Number, Percentage, Quantity, Checkbox) ----
        private static object ProcessNumberValue(ExtenderField field, string raw)
        {
            if (field.FieldType == ExtenderFieldType.Checkbox)
                return ParseCheckbox(raw);

            decimal d;
            if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out d)
                && !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out d)
                && !decimal.TryParse(raw.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out d))
            {
                throw new FormatException($"« {raw} » n'est pas un nombre valide");
            }

            // Arrondi selon DECPLCUR si configuré.
            if (field.DecimalPlaces > 0 && field.DecimalPlaces < 28)
                d = Math.Round(d, field.DecimalPlaces, MidpointRounding.AwayFromZero);

            return d;
        }

        private static decimal ParseCheckbox(string raw)
        {
            switch (raw.Trim().ToLowerInvariant())
            {
                case "1": case "true": case "vrai": case "oui": case "yes": case "x": return 1m;
                case "0": case "false": case "faux": case "non": case "no": case "": return 0m;
                default:
                    if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) return d != 0 ? 1m : 0m;
                    throw new FormatException($"« {raw} » n'est pas une valeur booléenne valide");
            }
        }

        private Dictionary<string, int> GetListMap(int listId)
        {
            if (_listCache.TryGetValue(listId, out var cached)) return cached;

            var items = _repo.GetListItems(listId);
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in items)
            {
                if (!string.IsNullOrEmpty(v.DisplayValue))
                    map[v.DisplayValue] = v.ItemId;
                map[v.ItemId.ToString()] = v.ItemId;
            }
            _listCache[listId] = map;
            return map;
        }
    }

    // Exception interne portant le contexte (FileColumn / FieldName / RawValue) pour alimenter
    // la grille d'erreurs (#8).
    public class ImportFieldException : Exception
    {
        public string FileColumn { get; }
        public string FieldName { get; }
        public string RawValue { get; }

        public ImportFieldException(string fileColumn, string fieldName, string rawValue, string message) : base(message)
        {
            FileColumn = fileColumn;
            FieldName = fieldName;
            RawValue = rawValue;
        }
    }
}
