using System;
using System.Collections.Generic;
using System.Linq;
using ExtenderDataManager.Models;

namespace ExtenderDataManager.Services
{
    // Calcule les changements qui seraient appliqués à la BD si on lançait l'import,
    // sans rien écrire. Permet d'afficher une prévisualisation à l'utilisateur.
    public class ImportDiffComputer
    {
        private readonly ExtenderRepository _repo;
        private readonly ValueConverter _converter;

        public ImportDiffComputer(ExtenderRepository repo)
        {
            _repo = repo;
            _converter = new ValueConverter(repo);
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
                    // Cellule(s) illisible(s) au parsing du fichier → erreur de ligne visible.
                    if (!string.IsNullOrEmpty(row.ReadError))
                        throw new FormatException(row.ReadError);

                    var fileHeaderValues = BuildHeaderValuesFromRow(row, mapping, resource);
                    change.KeyDisplay = BuildKeyDisplay(resource, fileHeaderValues);

                    // Record_ID : vide → INSERT ; entier > 0 → UPDATE ; non vide invalide → erreur
                    // (même règle que ImportEngine pour que l'aperçu reflète l'import réel).
                    int? recordId = TryGetRecordId(row, mapping, out var recordIdInvalid);
                    if (recordIdInvalid)
                    {
                        row.Values.TryGetValue(mapping.RecordIdColumn, out var ridRaw);
                        throw new FormatException(
                            $"Extender_Record_ID « {ridRaw} » invalide : laisser la cellule VIDE pour un nouvel " +
                            "enregistrement, ou indiquer un entier positif existant pour une mise à jour.");
                    }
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
                try { converted = _converter.Convert(f, raw); }
                catch (Exception ex)
                {
                    change.Deltas.Add(new FieldDelta
                    {
                        IsHeader = false,
                        Name = f.FieldName,
                        OldValue = _converter.FormatDbValue(dbRec.FieldValues.TryGetValue(f.FieldId, out var ov) ? ov : null, f),
                        NewValue = "[ERR: " + ex.Message + "] " + raw
                    });
                    continue;
                }
                if (converted == null) continue;

                var oldFormatted = _converter.FormatDbValue(dbRec.FieldValues.TryGetValue(f.FieldId, out var dbVal) ? dbVal : null, f);
                var newFormatted = _converter.FormatConvertedValue(converted, f);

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
                try { converted = _converter.Convert(f, raw); }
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
                    NewValue = _converter.FormatConvertedValue(converted, f)
                });
            }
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
    }
}
