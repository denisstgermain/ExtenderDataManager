using System;
using System.Collections.Generic;
using System.Linq;
using ExtenderDataManager.Models;

namespace ExtenderDataManager.Services
{
    public class ImportEngine
    {
        private readonly ExtenderRepository _repo;
        private readonly ValueConverter _converter;

        public ImportEngine(ExtenderRepository repo)
        {
            _repo = repo;
            _converter = new ValueConverter(repo);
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

                // Cellule(s) illisible(s) au parsing du fichier → erreur de ligne visible (jamais
                // de blanc silencieux). Traité avant le skip-snapshot pour ne pas masquer une ligne corrompue.
                if (!string.IsNullOrEmpty(row.ReadError))
                {
                    result.TotalRows++;
                    result.Errors.Add(new ImportError { RowNumber = row.RowNumber, Message = row.ReadError });
                    onProgress?.Invoke(rowNum, $"Ligne {row.RowNumber} : ERREUR — {row.ReadError}");
                    continue;
                }

                // Skip silencieux les rangs identiques au snapshot (no-op) —
                // ils ne comptent pas comme « lignes à importer » et ne polluent pas le log.
                var idForSkipCheck = TryGetRecordId(row, mapping, out _);
                if (idForSkipCheck.HasValue && SnapshotReader.IsRowUnchanged(row, snapshot, idForSkipCheck.Value))
                    continue;

                result.TotalRows++;

                try
                {
                    // Record_ID : vide → INSERT ; entier > 0 → UPDATE ; non vide mais invalide → erreur
                    // (sinon on créerait silencieusement un doublon au lieu de mettre à jour).
                    var existingId = TryGetRecordId(row, mapping, out var recordIdInvalid);
                    if (recordIdInvalid)
                    {
                        row.Values.TryGetValue(mapping.RecordIdColumn, out var ridRaw);
                        throw new ImportFieldException(mapping.RecordIdColumn, Schema.ColRecordId, ridRaw,
                            $"Extender_Record_ID « {ridRaw} » invalide : laisser la cellule VIDE pour un nouvel " +
                            "enregistrement, ou indiquer un entier positif existant pour une mise à jour.");
                    }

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

        // Record_ID : null si colonne absente / cellule vide (→ INSERT) ; entier > 0 (→ UPDATE) ;
        // invalid=true si la cellule est non vide mais n'est pas un entier positif (→ erreur de ligne).
        private static int? TryGetRecordId(ImportRow row, ImportMapping mapping, out bool invalid)
        {
            invalid = false;
            if (string.IsNullOrEmpty(mapping.RecordIdColumn)) return null;
            if (!row.Values.TryGetValue(mapping.RecordIdColumn, out var raw)) return null;
            if (string.IsNullOrWhiteSpace(raw)) return null;
            if (int.TryParse(raw.Trim(), out var id) && id > 0) return id;
            invalid = true;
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
                try { converted = _converter.Convert(field, raw); }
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
