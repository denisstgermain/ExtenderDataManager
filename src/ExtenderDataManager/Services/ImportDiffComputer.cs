using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ExtenderDataManager.Models;

namespace ExtenderDataManager.Services
{
    // Calcule les changements qui seraient appliqués à la BD si on lançait l'import,
    // sans rien écrire. Permet d'afficher une prévisualisation à l'utilisateur.
    public class ImportDiffComputer
    {
        private readonly ExtenderRepository _repo;
        private readonly Dictionary<int, Dictionary<string, int>> _listMapsByText = new Dictionary<int, Dictionary<string, int>>();
        private readonly Dictionary<int, Dictionary<int, string>> _listMapsById = new Dictionary<int, Dictionary<int, string>>();

        public ImportDiffComputer(ExtenderRepository repo)
        {
            _repo = repo;
        }

        public List<RecordChange> Compute(
            ExtenderResource resource,
            List<ExtenderField> fields,
            ImportMapping mapping,
            IFileReader reader,
            Snapshot snapshot = null)
        {
            var result = new List<RecordChange>();

            var dbByRecordId = _repo.GetRecords(resource, fields)
                                    .ToDictionary(r => r.RecordId, r => r);

            var seenInFile = new HashSet<int>();

            foreach (var row in reader.ReadRows())
            {
                var change = new RecordChange { RowNumber = row.RowNumber };
                try
                {
                    var fileHeaderValues = BuildHeaderValuesFromRow(row, mapping, resource);
                    change.KeyDisplay = BuildKeyDisplay(resource, fileHeaderValues);

                    int? recordId = TryGetRecordId(row, mapping);
                    if (recordId.HasValue) seenInFile.Add(recordId.Value);

                    if (recordId.HasValue && SnapshotReader.IsRowUnchanged(row, snapshot, recordId.Value))
                        continue;

                    if (recordId.HasValue && dbByRecordId.TryGetValue(recordId.Value, out var dbRec))
                    {
                        change.Kind = RecordChangeKind.Update;
                        change.RecordId = recordId.Value;
                        ComputeUpdateDeltas(change, dbRec, fileHeaderValues, row, mapping, resource, fields);
                        // Si l'utilisateur a remis exactement les mêmes valeurs que dans DB → 0 deltas → skip.
                        if (change.Deltas.Count == 0) continue;
                    }
                    else
                    {
                        change.Kind = RecordChangeKind.Insert;
                        change.RecordId = null;
                        ComputeInsertDeltas(change, fileHeaderValues, row, mapping, resource, fields);
                    }
                }
                catch (Exception ex)
                {
                    change.Kind = RecordChangeKind.Error;
                    change.ErrorMessage = ex.Message;
                }
                result.Add(change);
            }

            // Détecte les lignes présentes dans le snapshot mais absentes du fichier :
            // l'utilisateur les a supprimées. Par sécurité on NE supprime PAS de la BD,
            // on les signale comme IgnoredDeletion.
            if (snapshot != null)
            {
                foreach (var kv in snapshot.RowsByRecordId)
                {
                    if (seenInFile.Contains(kv.Key)) continue;
                    var change = new RecordChange
                    {
                        Kind = RecordChangeKind.IgnoredDeletion,
                        RowNumber = 0,
                        RecordId = kv.Key,
                        KeyDisplay = BuildKeyDisplayFromSnapshot(kv.Value, resource)
                    };
                    result.Add(change);
                }
            }

            return result;
        }

        private static string BuildKeyDisplayFromSnapshot(Dictionary<string, string> snapRow, ExtenderResource resource)
        {
            var parts = new List<string>();
            foreach (var slot in resource.HeaderSlots)
            {
                if (!snapRow.TryGetValue(slot.Prompt, out var v) || string.IsNullOrWhiteSpace(v)) continue;
                parts.Add($"{slot.Prompt}={v}");
            }
            return parts.Count == 0 ? "(sans clé)" : string.Join(" / ", parts);
        }

        private void ComputeUpdateDeltas(RecordChange change, ExtenderRecord dbRec,
            Dictionary<string, string> fileHeaderValues, ImportRow row, ImportMapping mapping,
            ExtenderResource resource, List<ExtenderField> fields)
        {
            // En-têtes (clés/PrimaryID/Description/SecondaryID)
            foreach (var slot in resource.HeaderSlots)
            {
                if (!mapping.HeaderColumns.ContainsKey(slot.SlotName)) continue;
                var newV = (fileHeaderValues.TryGetValue(slot.SlotName, out var fv) ? fv : "") ?? "";
                var oldV = (dbRec.HeaderValues.TryGetValue(slot.SlotName, out var dv) ? dv : "") ?? "";
                if (!string.Equals(newV.Trim(), oldV.Trim(), StringComparison.Ordinal))
                {
                    change.Deltas.Add(new FieldDelta
                    {
                        IsHeader = true,
                        Name = slot.Prompt,
                        OldValue = oldV,
                        NewValue = newV
                    });
                }
            }

            // Champs réguliers
            foreach (var f in fields)
            {
                if (!mapping.FieldColumns.TryGetValue(f.FieldId, out var col)) continue;
                if (!row.Values.TryGetValue(col, out var raw)) continue;
                if (string.IsNullOrWhiteSpace(raw)) continue;

                object converted;
                try { converted = ConvertValue(f, raw); }
                catch (Exception ex)
                {
                    change.Deltas.Add(new FieldDelta
                    {
                        IsHeader = false,
                        Name = f.FieldName,
                        OldValue = FormatDbValue(dbRec.FieldValues.TryGetValue(f.FieldId, out var ov) ? ov : null, f),
                        NewValue = "[ERR: " + ex.Message + "] " + raw
                    });
                    continue;
                }
                if (converted == null) continue;

                var oldFormatted = FormatDbValue(dbRec.FieldValues.TryGetValue(f.FieldId, out var dbVal) ? dbVal : null, f);
                var newFormatted = FormatConvertedValue(converted, f);

                if (!string.Equals(oldFormatted.Trim(), newFormatted.Trim(), StringComparison.Ordinal))
                {
                    change.Deltas.Add(new FieldDelta
                    {
                        IsHeader = false,
                        Name = f.FieldName,
                        OldValue = oldFormatted,
                        NewValue = newFormatted
                    });
                }
            }
        }

        private void ComputeInsertDeltas(RecordChange change,
            Dictionary<string, string> fileHeaderValues, ImportRow row, ImportMapping mapping,
            ExtenderResource resource, List<ExtenderField> fields)
        {
            foreach (var slot in resource.HeaderSlots)
            {
                if (!mapping.HeaderColumns.ContainsKey(slot.SlotName)) continue;
                var newV = (fileHeaderValues.TryGetValue(slot.SlotName, out var fv) ? fv : "") ?? "";
                if (string.IsNullOrWhiteSpace(newV)) continue;
                change.Deltas.Add(new FieldDelta
                {
                    IsHeader = true,
                    Name = slot.Prompt,
                    OldValue = "",
                    NewValue = newV
                });
            }

            foreach (var f in fields)
            {
                if (!mapping.FieldColumns.TryGetValue(f.FieldId, out var col)) continue;
                if (!row.Values.TryGetValue(col, out var raw)) continue;
                if (string.IsNullOrWhiteSpace(raw)) continue;

                object converted;
                try { converted = ConvertValue(f, raw); }
                catch (Exception ex)
                {
                    change.Deltas.Add(new FieldDelta
                    {
                        IsHeader = false,
                        Name = f.FieldName,
                        OldValue = "",
                        NewValue = "[ERR: " + ex.Message + "] " + raw
                    });
                    continue;
                }
                if (converted == null) continue;

                change.Deltas.Add(new FieldDelta
                {
                    IsHeader = false,
                    Name = f.FieldName,
                    OldValue = "",
                    NewValue = FormatConvertedValue(converted, f)
                });
            }
        }

        private static int? TryGetRecordId(ImportRow row, ImportMapping mapping)
        {
            if (string.IsNullOrEmpty(mapping.RecordIdColumn)) return null;
            if (!row.Values.TryGetValue(mapping.RecordIdColumn, out var raw)) return null;
            if (string.IsNullOrWhiteSpace(raw)) return null;
            if (int.TryParse(raw.Trim(), out var id) && id > 0) return id;
            return null;
        }

        private static Dictionary<string, string> BuildHeaderValuesFromRow(ImportRow row, ImportMapping mapping, ExtenderResource resource)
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

        private static string BuildKeyDisplay(ExtenderResource resource, Dictionary<string, string> headerValues)
        {
            var parts = new List<string>();
            foreach (var slot in resource.HeaderSlots)
            {
                if (!headerValues.TryGetValue(slot.SlotName, out var v) || string.IsNullOrWhiteSpace(v)) continue;
                parts.Add($"{slot.Prompt}={v}");
            }
            return parts.Count == 0 ? "(sans clé)" : string.Join(" / ", parts);
        }

        // Conversion d'une valeur du fichier vers un objet typé — duplique la logique de ImportEngine.
        // Réintégrer un jour, mais V1 c'est OK d'avoir 2 copies, c'est ~30 lignes.
        private object ConvertValue(ExtenderField field, string raw)
        {
            raw = raw.Trim();
            if (raw.Length == 0) return null;

            if (field.FieldType == ExtenderFieldType.List && field.ExtenderListId > 0)
            {
                var map = GetListMapByText(field.ExtenderListId);
                if (map.TryGetValue(raw, out var id)) return (decimal)id;
                if (int.TryParse(raw, out var asId) && map.Values.Contains(asId)) return (decimal)asId;
                throw new FormatException($"Valeur « {raw} » introuvable dans la liste #{field.ExtenderListId}");
            }

            switch (field.FieldType.GetValueTable())
            {
                case ExtenderValueTable.String: return raw;
                case ExtenderValueTable.Number:
                    if (field.FieldType == ExtenderFieldType.Checkbox)
                    {
                        var l = raw.ToLowerInvariant();
                        if (l == "1" || l == "true" || l == "vrai" || l == "oui" || l == "yes" || l == "x") return 1m;
                        return 0m;
                    }
                    if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) return d;
                    if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out d)) return d;
                    if (decimal.TryParse(raw.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out d)) return d;
                    throw new FormatException($"« {raw} » n'est pas un nombre");
                case ExtenderValueTable.Date:
                    if (DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var dt)) return dt.Date;
                    if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out dt)) return dt.Date;
                    throw new FormatException($"« {raw} » n'est pas une date");
                case ExtenderValueTable.Time:
                    if (TimeSpan.TryParse(raw, CultureInfo.InvariantCulture, out var ts)) return ts;
                    if (DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var dtv)) return dtv.TimeOfDay;
                    throw new FormatException($"« {raw} » n'est pas une heure");
                default: return null;
            }
        }

        // Formate une valeur lue depuis la BD pour affichage dans la grille de diff.
        private string FormatDbValue(object value, ExtenderField field)
        {
            if (value == null) return "";

            // List : résoudre l'ID vers le texte affiché.
            if (field.FieldType == ExtenderFieldType.List && field.ExtenderListId > 0
                && value is decimal listIdDec)
            {
                var map = GetListMapById(field.ExtenderListId);
                if (map.TryGetValue((int)listIdDec, out var t)) return t;
                return ((int)listIdDec).ToString();
            }

            if (field.FieldType == ExtenderFieldType.Checkbox && value is decimal cb)
                return ((int)cb).ToString();

            switch (field.FieldType.GetValueTable())
            {
                case ExtenderValueTable.Number:
                    if (value is decimal d) return d.ToString(CultureInfo.InvariantCulture);
                    return value.ToString();
                case ExtenderValueTable.Date:
                    if (value is DateTime dt) return dt.ToString("yyyy-MM-dd");
                    return value.ToString();
                case ExtenderValueTable.Time:
                    if (value is DateTime dtv) return dtv.TimeOfDay.ToString(@"hh\:mm\:ss");
                    if (value is TimeSpan ts) return ts.ToString(@"hh\:mm\:ss");
                    return value.ToString();
                default:
                    return value.ToString() ?? "";
            }
        }

        // Formate une valeur convertie depuis le fichier pour affichage symétrique au DB.
        private string FormatConvertedValue(object value, ExtenderField field)
        {
            // Symétrique au FormatDbValue. Pour List la valeur convertie est l'ID, on traduit en texte.
            return FormatDbValue(value, field);
        }

        private Dictionary<string, int> GetListMapByText(int listId)
        {
            if (_listMapsByText.TryGetValue(listId, out var cached)) return cached;
            var items = _repo.GetListItems(listId);
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in items)
            {
                if (!string.IsNullOrEmpty(v.DisplayValue)) map[v.DisplayValue] = v.ItemId;
                map[v.ItemId.ToString()] = v.ItemId;
            }
            _listMapsByText[listId] = map;
            return map;
        }

        private Dictionary<int, string> GetListMapById(int listId)
        {
            if (_listMapsById.TryGetValue(listId, out var cached)) return cached;
            var items = _repo.GetListItems(listId);
            var map = items.ToDictionary(i => i.ItemId, i => i.DisplayValue ?? "");
            _listMapsById[listId] = map;
            return map;
        }
    }
}
