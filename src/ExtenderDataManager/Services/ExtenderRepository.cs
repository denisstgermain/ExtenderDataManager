using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using ExtenderDataManager.Models;

namespace ExtenderDataManager.Services
{
    public class ColumnSchema
    {
        public string Name { get; set; }
        public string DataType { get; set; }
        public bool IsNullable { get; set; }
        public int? MaxLength { get; set; }
    }

    public class ExtenderRepository
    {
        private readonly string _connectionString;
        private readonly string _userId;
        private readonly Dictionary<string, List<ColumnSchema>> _columnsCache
            = new Dictionary<string, List<ColumnSchema>>(StringComparer.OrdinalIgnoreCase);

        // Info schéma des Forms — populé une seule fois, après la connexion.
        public FormSchemaInfo FormSchema { get; private set; }

        public ExtenderRepository(string connectionString, string userId = null)
        {
            _connectionString = connectionString;
            _userId = string.IsNullOrEmpty(userId) ? Environment.UserName : userId;
        }

        // Introspecte INFORMATION_SCHEMA pour retourner toutes les colonnes d'une table,
        // avec leur nullabilité et type. Cache par table.
        public List<ColumnSchema> GetTableColumns(string tableName)
        {
            if (_columnsCache.TryGetValue(tableName, out var cached)) return cached;

            var list = new List<ColumnSchema>();
            const string sql = @"
SELECT COLUMN_NAME, DATA_TYPE, IS_NULLABLE, CHARACTER_MAXIMUM_LENGTH
FROM INFORMATION_SCHEMA.COLUMNS
WHERE TABLE_NAME = @t
ORDER BY ORDINAL_POSITION";
            using (var cn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                cmd.Parameters.AddWithValue("@t", tableName);
                cn.Open();
                using (var rd = cmd.ExecuteReader())
                {
                    while (rd.Read())
                    {
                        list.Add(new ColumnSchema
                        {
                            Name = rd.GetString(0),
                            DataType = rd.GetString(1).ToLowerInvariant(),
                            IsNullable = string.Equals(rd.GetString(2), "YES", StringComparison.OrdinalIgnoreCase),
                            MaxLength = rd.IsDBNull(3) ? (int?)null : rd.GetInt32(3)
                        });
                    }
                }
            }
            _columnsCache[tableName] = list;
            return list;
        }

        // Renvoie une valeur par défaut sûre pour une colonne NOT NULL non explicitement alimentée.
        private static object DefaultForColumn(ColumnSchema c)
        {
            var t = c.DataType ?? "";
            if (t.Contains("char") || t.Contains("text")) return "";
            if (t == "datetime" || t == "datetime2" || t == "smalldatetime" || t == "date") return Schema.GpSentinelDate;
            if (t == "time") return TimeSpan.Zero;
            if (t == "bit") return 0;
            if (t == "uniqueidentifier") return Guid.Empty;
            if (t == "varbinary" || t == "binary" || t == "image") return new byte[0];
            // int, smallint, tinyint, bigint, decimal, numeric, money, smallmoney, real, float
            return 0m;
        }

        // Colonnes auto-gérées par SQL Server qu'on ne doit jamais inclure dans l'INSERT.
        private static bool IsAutoColumn(ColumnSchema c)
        {
            if (string.Equals(c.Name, "DEX_ROW_ID", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(c.Name, "DEX_ROW_TS", StringComparison.OrdinalIgnoreCase)) return true;
            if (c.DataType == "timestamp" || c.DataType == "rowversion") return true;
            return false;
        }

        public void TestConnection()
        {
            using (var cn = new SqlConnection(_connectionString))
            {
                cn.Open();
            }
        }

        // Vérifie que les tables Extender essentielles existent dans la BD connectée.
        // Renvoie la liste des tables MANQUANTES (vide si tout est OK).
        // Pre-flight check : empêche d'ouvrir MainForm sur une compagnie sans Extender.
        public List<string> CheckExtenderInstall()
        {
            var required = new[] { Schema.TableWindows, Schema.TableForms, Schema.TableFields, Schema.TableLists, Schema.TableListItems };
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var prms = required.Select((_, i) => "@t" + i).ToList();
            var sql = "SELECT TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME IN (" + string.Join(",", prms) + ")";
            using (var cn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                for (int i = 0; i < required.Length; i++) cmd.Parameters.AddWithValue(prms[i], required[i]);
                cn.Open();
                using (var rd = cmd.ExecuteReader())
                {
                    while (rd.Read()) found.Add(rd.GetString(0));
                }
            }
            return required.Where(t => !found.Contains(t)).ToList();
        }

        public void InitFormSchema()
        {
            FormSchema = new FormSchemaIntrospector(_connectionString).Introspect();
        }

        // ============================================================
        // WINDOWS
        // ============================================================

        public List<ExtenderResource> GetWindows()
        {
            var list = new List<ExtenderResource>();
            var sql = $@"
SELECT {Schema.ColWindowId} AS Id,
       {Schema.ColWindowName} AS Name,
       {Schema.ColWindowType} AS WindowType,
       Extender_Key_Fields_1 AS K1,
       Extender_Key_Fields_2 AS K2,
       Extender_Key_Fields_3 AS K3,
       Extender_Key_Fields_4 AS K4,
       Extender_Key_Fields_5 AS K5
FROM {Schema.TableWindows}
ORDER BY {Schema.ColWindowId}";

            using (var cn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                cn.Open();
                using (var rd = cmd.ExecuteReader())
                {
                    while (rd.Read())
                    {
                        var res = new ExtenderResource
                        {
                            Type = ResourceType.Window,
                            Id = (rd["Id"] ?? "").ToString().Trim(),
                            Name = (rd["Name"] ?? "").ToString().Trim()
                        };
                        for (int i = 0; i < 5; i++)
                        {
                            var keyName = (rd["K" + (i + 1)] ?? "").ToString().Trim();
                            if (string.IsNullOrWhiteSpace(keyName)) continue;
                            res.HeaderSlots.Add(new HeaderSlot
                            {
                                SlotName = Schema.SlotKey(i + 1),
                                Prompt = keyName,
                                StorageColumn = Schema.ColKeyValues[i],
                                Required = true
                            });
                        }
                        list.Add(res);
                    }
                }
            }
            return list;
        }

        // ============================================================
        // FORMS
        // ============================================================

        public List<ExtenderResource> GetForms()
        {
            if (FormSchema == null) InitFormSchema();

            var list = new List<ExtenderResource>();
            var sql = $@"
SELECT {Schema.ColFormId} AS Id,
       {Schema.ColFormName} AS Name,
       {Schema.ColFormIdPrompt} AS IdPrompt,
       {Schema.ColFormDescPrompt} AS DescPrompt,
       {Schema.ColFormSecondPrompt} AS SecondPrompt,
       {Schema.ColFormUseSecondaryKey} AS UseSecondary,
       {Schema.ColFormDescRequired} AS DescRequired
FROM {Schema.TableForms}
ORDER BY {Schema.ColFormId}";

            using (var cn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                cn.Open();
                using (var rd = cmd.ExecuteReader())
                {
                    while (rd.Read())
                    {
                        var res = new ExtenderResource
                        {
                            Type = ResourceType.Form,
                            Id = (rd["Id"] ?? "").ToString().Trim(),
                            Name = (rd["Name"] ?? "").ToString().Trim()
                        };

                        if (!string.IsNullOrEmpty(FormSchema.PrimaryIdColumn))
                        {
                            res.HeaderSlots.Add(new HeaderSlot
                            {
                                SlotName = Schema.SlotPrimaryId,
                                Prompt = NonEmpty(rd["IdPrompt"], "ID"),
                                StorageColumn = FormSchema.PrimaryIdColumn,
                                Required = true
                            });
                        }

                        if (!string.IsNullOrEmpty(FormSchema.DescriptionColumn))
                        {
                            res.HeaderSlots.Add(new HeaderSlot
                            {
                                SlotName = Schema.SlotDescription,
                                Prompt = NonEmpty(rd["DescPrompt"], "Description"),
                                StorageColumn = FormSchema.DescriptionColumn,
                                Required = rd["DescRequired"] != DBNull.Value && Convert.ToInt32(rd["DescRequired"]) != 0
                            });
                        }

                        var useSecondary = rd["UseSecondary"] != DBNull.Value && Convert.ToInt32(rd["UseSecondary"]) != 0;
                        if (useSecondary && !string.IsNullOrEmpty(FormSchema.SecondaryIdColumn))
                        {
                            res.HeaderSlots.Add(new HeaderSlot
                            {
                                SlotName = Schema.SlotSecondaryId,
                                Prompt = NonEmpty(rd["SecondPrompt"], "ID secondaire"),
                                StorageColumn = FormSchema.SecondaryIdColumn,
                                Required = false
                            });
                        }

                        // Colonne descriptive UD_Form_Field_Desc : round-trip (export + ré-import)
                        // mais jamais une clé (IsKey = false) — exclue de FindExistingByKeys.
                        if (!string.IsNullOrEmpty(FormSchema.UdFormFieldDescColumn))
                        {
                            res.HeaderSlots.Add(new HeaderSlot
                            {
                                SlotName = Schema.SlotUdFormFieldDesc,
                                Prompt = FormSchema.UdFormFieldDescColumn,
                                StorageColumn = FormSchema.UdFormFieldDescColumn,
                                Required = false,
                                IsKey = false
                            });
                        }

                        list.Add(res);
                    }
                }
            }
            return list;
        }

        private static string NonEmpty(object raw, string fallback)
        {
            var s = (raw ?? "").ToString().Trim();
            return string.IsNullOrEmpty(s) ? fallback : s;
        }

        // ============================================================
        // FIELDS
        // ============================================================

        public List<ExtenderField> GetFields(ExtenderResource resource)
        {
            var fieldIds = GetResourceFieldIds(resource);
            if (fieldIds.Count == 0) return new List<ExtenderField>();

            var list = new List<ExtenderField>();
            var parms = new List<string>();
            for (int i = 0; i < fieldIds.Count; i++) parms.Add("@f" + i);

            var sql = $@"
SELECT {Schema.ColFieldId} AS FieldId,
       {Schema.ColFieldName} AS FieldName,
       {Schema.ColFieldType} AS FieldType,
       {Schema.ColLookupNumber} AS LookupNumber,
       {Schema.ColExtenderListId} AS ExtenderListId,
       {Schema.ColRequired} AS Required,
       {Schema.ColMaxCharacters} AS MaxCharacters,
       {Schema.ColStringFormat} AS StringFormat,
       {Schema.ColDecPlcCur} AS DecPlcCur
FROM {Schema.TableFields}
WHERE {Schema.ColFieldId} IN ({string.Join(", ", parms)})
ORDER BY {Schema.ColFieldId}";

            using (var cn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                for (int i = 0; i < fieldIds.Count; i++)
                    cmd.Parameters.AddWithValue(parms[i], fieldIds[i]);
                cn.Open();
                using (var rd = cmd.ExecuteReader())
                {
                    while (rd.Read())
                    {
                        list.Add(new ExtenderField
                        {
                            ResourceId = resource.Id,
                            FieldId = Convert.ToInt32(rd["FieldId"]),
                            FieldName = (rd["FieldName"] ?? "").ToString().Trim(),
                            FieldType = ParseFieldType(rd["FieldType"]),
                            LookupNumber = rd["LookupNumber"] == DBNull.Value ? 0 : Convert.ToInt32(rd["LookupNumber"]),
                            ExtenderListId = rd["ExtenderListId"] == DBNull.Value ? 0 : Convert.ToInt32(rd["ExtenderListId"]),
                            Required = rd["Required"] != DBNull.Value && Convert.ToInt32(rd["Required"]) != 0,
                            MaxCharacters = rd["MaxCharacters"] == DBNull.Value ? 0 : Convert.ToInt32(rd["MaxCharacters"]),
                            StringFormat = rd["StringFormat"] == DBNull.Value ? 0 : Convert.ToInt32(rd["StringFormat"]),
                            DecimalPlaces = rd["DecPlcCur"] == DBNull.Value ? 0 : Convert.ToInt32(rd["DecPlcCur"])
                        });
                    }
                }
            }
            // Re-trier dans l'ordre où les Field_IDs apparaissent dans la setup
            // (col 1 puis col 2 pour les forms, ordre de slot pour les windows).
            var orderMap = new Dictionary<int, int>();
            for (int i = 0; i < fieldIds.Count; i++) orderMap[fieldIds[i]] = i;
            return list.OrderBy(f => orderMap.TryGetValue(f.FieldId, out var o) ? o : int.MaxValue).ToList();
        }

        private List<int> GetResourceFieldIds(ExtenderResource resource)
        {
            var tables = ResolveTables(resource.Type);

            var cols = new List<string>();
            int col1Count = resource.Type == ResourceType.Form && FormSchema != null && FormSchema.FieldIdsColumn1Count > 0
                ? FormSchema.FieldIdsColumn1Count
                : Schema.DefaultFieldSlotCount;
            for (int i = 1; i <= col1Count; i++) cols.Add("Extender_Field_IDs_" + i);

            // Forms ont une deuxième colonne de champs Extender_Field_IDs_2_N.
            if (resource.Type == ResourceType.Form)
            {
                int col2Count = FormSchema != null && FormSchema.FieldIdsColumn2Count > 0 ? FormSchema.FieldIdsColumn2Count : Schema.DefaultFieldSlotCount;
                for (int i = 1; i <= col2Count; i++) cols.Add("Extender_Field_IDs_2_" + i);
            }

            var sql = $"SELECT {string.Join(", ", cols)} FROM {tables.SetupTable} WHERE {tables.IdColumn} = @r";

            var ids = new List<int>();
            using (var cn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                cmd.Parameters.AddWithValue("@r", resource.Id);
                cn.Open();
                using (var rd = cmd.ExecuteReader())
                {
                    if (!rd.Read()) return ids;
                    for (int i = 0; i < cols.Count; i++)
                    {
                        if (rd.IsDBNull(i)) continue;
                        var v = Convert.ToInt32(rd.GetValue(i));
                        if (v > 0 && !ids.Contains(v)) ids.Add(v);
                    }
                }
            }
            return ids;
        }

        // Retourne la description d'une liste Extender (EXT20020). Null si introuvable.
        public string GetListDescription(int listId)
        {
            var sql = $"SELECT {Schema.ColListDescription} FROM {Schema.TableLists} WHERE {Schema.ColListId} = @id";
            using (var cn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                cmd.Parameters.AddWithValue("@id", listId);
                cn.Open();
                var v = cmd.ExecuteScalar();
                return v == null || v == DBNull.Value ? null : v.ToString().Trim();
            }
        }

        // INSERT un nouvel item dans EXT20021. Si itemId <= 0, le repository assigne MAX+1 par list.
        public int InsertListItem(int listId, int itemId, string value)
        {
            using (var cn = new SqlConnection(_connectionString))
            {
                cn.Open();
                using (var tx = cn.BeginTransaction(IsolationLevel.Serializable))
                {
                    int finalId = itemId;
                    if (finalId <= 0)
                    {
                        var sqlMax = $@"
SELECT ISNULL(MAX({Schema.ColListItemId}), 0) + 1
FROM {Schema.TableListItems} WITH (TABLOCKX, HOLDLOCK)
WHERE {Schema.ColListId} = @lid";
                        using (var cmd = new SqlCommand(sqlMax, cn, tx))
                        {
                            cmd.Parameters.AddWithValue("@lid", listId);
                            finalId = Convert.ToInt32(cmd.ExecuteScalar());
                        }
                    }

                    // Récupère la prochaine LNITMSEQ pour la liste.
                    int nextSeq;
                    using (var cmd = new SqlCommand(
                        $"SELECT ISNULL(MAX({Schema.ColListItemSequence}), 0) + {Schema.ListItemSequenceStep} FROM {Schema.TableListItems} WHERE {Schema.ColListId} = @lid",
                        cn, tx))
                    {
                        cmd.Parameters.AddWithValue("@lid", listId);
                        nextSeq = Convert.ToInt32(cmd.ExecuteScalar());
                    }

                    var listCols = new List<string> { Schema.ColListId, Schema.ColListItemId, Schema.ColListItemSequence, Schema.ColListItemValue };
                    var listParams = new Dictionary<string, object>
                    {
                        ["@lid"] = listId,
                        ["@iid"] = finalId,
                        ["@seq"] = nextSeq,
                        ["@val"] = value ?? ""
                    };
                    var listPrms = new List<string> { "@lid", "@iid", "@seq", "@val" };
                    var listHandled = new HashSet<string>(listCols, StringComparer.OrdinalIgnoreCase);
                    int listAutoIdx = 0;
                    foreach (var col in GetTableColumns(Schema.TableListItems))
                    {
                        if (col.IsNullable) continue;
                        if (IsAutoColumn(col)) continue;
                        if (listHandled.Contains(col.Name)) continue;
                        listCols.Add(col.Name);
                        var p = "@autoL" + (listAutoIdx++);
                        listPrms.Add(p);
                        listParams[p] = DefaultForColumn(col);
                    }
                    var sqlIns = $"INSERT INTO {Schema.TableListItems} ({string.Join(", ", listCols)}) VALUES ({string.Join(", ", listPrms)})";
                    using (var cmd = new SqlCommand(sqlIns, cn, tx))
                    {
                        foreach (var kv in listParams) cmd.Parameters.AddWithValue(kv.Key, kv.Value);
                        cmd.ExecuteNonQuery();
                    }
                    tx.Commit();
                    return finalId;
                }
            }
        }

        public void UpdateListItem(int listId, int itemId, string value)
        {
            var sql = $@"
UPDATE {Schema.TableListItems}
SET {Schema.ColListItemValue} = @val
WHERE {Schema.ColListId} = @lid AND {Schema.ColListItemId} = @iid";
            using (var cn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                cmd.Parameters.AddWithValue("@val", value ?? "");
                cmd.Parameters.AddWithValue("@lid", listId);
                cmd.Parameters.AddWithValue("@iid", itemId);
                cn.Open();
                var n = cmd.ExecuteNonQuery();
                if (n == 0)
                    throw new InvalidOperationException($"Aucun item #{itemId} dans la liste #{listId}");
            }
        }

        public List<ExtenderListItem> GetListItems(int listId)
        {
            var list = new List<ExtenderListItem>();
            var sql = $@"
SELECT {Schema.ColListItemId} AS ItemId,
       {Schema.ColListItemValue} AS DisplayValue
FROM {Schema.TableListItems}
WHERE {Schema.ColListId} = @listId
ORDER BY {Schema.ColListItemSequence}";

            using (var cn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                cmd.Parameters.AddWithValue("@listId", listId);
                cn.Open();
                using (var rd = cmd.ExecuteReader())
                {
                    while (rd.Read())
                    {
                        list.Add(new ExtenderListItem
                        {
                            ListId = listId,
                            ItemId = Convert.ToInt32(rd["ItemId"]),
                            DisplayValue = (rd["DisplayValue"] ?? "").ToString().Trim()
                        });
                    }
                }
            }
            return list;
        }

        // ============================================================
        // RECORDS (lecture)
        // ============================================================

        public List<ExtenderRecord> GetRecords(ExtenderResource resource, List<ExtenderField> fields)
        {
            var tables = ResolveTables(resource.Type);
            var records = new Dictionary<int, ExtenderRecord>();

            // En-têtes : SELECT Record_ID + chaque colonne de slot configuré.
            var headerCols = resource.HeaderSlots
                .Where(s => !string.IsNullOrEmpty(s.StorageColumn))
                .ToList();

            var sqlSelect = new List<string> { $"{Schema.ColRecordId} AS RecordId" };
            for (int i = 0; i < headerCols.Count; i++)
                sqlSelect.Add($"{headerCols[i].StorageColumn} AS H{i}");

            var sqlHead = $@"
SELECT {string.Join(", ", sqlSelect)}
FROM {tables.Records}
WHERE {tables.IdColumn} = @resourceId
ORDER BY {Schema.ColRecordId}";

            using (var cn = new SqlConnection(_connectionString))
            {
                cn.Open();
                using (var cmd = new SqlCommand(sqlHead, cn))
                {
                    cmd.Parameters.AddWithValue("@resourceId", resource.Id);
                    using (var rd = cmd.ExecuteReader())
                    {
                        while (rd.Read())
                        {
                            var rec = new ExtenderRecord
                            {
                                RecordId = Convert.ToInt32(rd["RecordId"])
                            };
                            for (int i = 0; i < headerCols.Count; i++)
                            {
                                var v = rd["H" + i];
                                rec.HeaderValues[headerCols[i].SlotName] = v == DBNull.Value ? "" : v.ToString();
                            }
                            records[rec.RecordId] = rec;
                        }
                    }
                }

                if (records.Count == 0) return new List<ExtenderRecord>();

                var fieldIds = fields.Select(f => f.FieldId).Distinct().ToList();
                if (fieldIds.Count == 0) return records.Values.OrderBy(r => r.RecordId).ToList();

                LoadValues(cn, resource, tables, records, fieldIds, tables.Strings, Schema.ColStringValue);
                LoadValues(cn, resource, tables, records, fieldIds, tables.Dates, Schema.ColDateValue);
                LoadValues(cn, resource, tables, records, fieldIds, tables.Numbers, Schema.ColNumberValue);
                LoadValues(cn, resource, tables, records, fieldIds, tables.Times, Schema.ColTimeValue);
            }

            return records.Values.OrderBy(r => r.RecordId).ToList();
        }

        private void LoadValues(SqlConnection cn, ExtenderResource resource, ResourceTables tables,
            Dictionary<int, ExtenderRecord> records, List<int> fieldIds, string table, string valueCol)
        {
            var fldParams = fieldIds.Select((_, i) => "@f" + i).ToList();

            var sql = $@"
SELECT v.{Schema.ColRecordId} AS RecordId,
       v.{Schema.ColFieldId} AS FieldId,
       v.{valueCol} AS Val
FROM {table} v
INNER JOIN {tables.Records} r ON r.{Schema.ColRecordId} = v.{Schema.ColRecordId}
WHERE r.{tables.IdColumn} = @resourceId
  AND v.{Schema.ColFieldId} IN ({string.Join(",", fldParams)})";

            using (var cmd = new SqlCommand(sql, cn))
            {
                cmd.Parameters.AddWithValue("@resourceId", resource.Id);
                int idx = 0;
                foreach (var fid in fieldIds) cmd.Parameters.AddWithValue(fldParams[idx++], fid);

                using (var rd = cmd.ExecuteReader())
                {
                    while (rd.Read())
                    {
                        var rid = Convert.ToInt32(rd["RecordId"]);
                        var fid = Convert.ToInt32(rd["FieldId"]);
                        var val = rd["Val"];
                        if (records.TryGetValue(rid, out var rec))
                            rec.FieldValues[fid] = val == DBNull.Value ? null : val;
                    }
                }
            }
        }

        // ============================================================
        // INSERT
        // ============================================================

        public int InsertRecord(ExtenderResource resource, Dictionary<string, string> headerValues,
            IEnumerable<(ExtenderField Field, object Value)> fieldValues)
        {
            var tables = ResolveTables(resource.Type);
            var hv = headerValues ?? new Dictionary<string, string>();

            using (var cn = new SqlConnection(_connectionString))
            {
                cn.Open();
                using (var tx = cn.BeginTransaction(IsolationLevel.Serializable))
                {
                    var existing = FindExistingByKeys(cn, tx, resource, tables, hv);
                    if (existing.HasValue)
                        throw new InvalidOperationException(
                            $"Un enregistrement existe déjà pour cette combinaison de clés (Extender_Record_ID = {existing.Value}). " +
                            "Pour le modifier, renseigne cet ID dans la colonne « Extender_Record_ID » de la ligne.");

                    var recordId = GetNextRecordId(cn, tx);
                    InsertHeader(cn, tx, resource, tables, recordId, hv);

                    foreach (var fv in fieldValues)
                    {
                        if (fv.Value == null) continue;
                        InsertValue(cn, tx, tables, recordId, fv.Field, fv.Value);
                    }

                    tx.Commit();
                    return recordId;
                }
            }
        }

        // Extender_Record_ID est globalement unique à travers EXT01100 ET EXT01200
        // (les tables de valeurs n'ont pas de colonne resource_id).
        // Cherche un record existant pour la combinaison de clés fournies (sans tenir compte
        // de l'Extender_Record_ID). Renvoie null s'il n'y en a pas.
        // - Windows : compare les 5 colonnes Extender_Key_Values_* (vides comprises)
        // - Forms : compare les colonnes des slots header configurés (Primary/Description/Secondary)
        private int? FindExistingByKeys(SqlConnection cn, SqlTransaction tx, ExtenderResource resource,
            ResourceTables tables, Dictionary<string, string> headerValues)
        {
            var conds = new List<string> { $"{tables.IdColumn} = @rid" };
            var prms = new Dictionary<string, object> { ["@rid"] = resource.Id };

            if (resource.Type == ResourceType.Window)
            {
                for (int i = 0; i < Schema.ColKeyValues.Length; i++)
                {
                    var slotName = Schema.SlotKey(i + 1);
                    var p = "@k" + (i + 1);
                    conds.Add($"{Schema.ColKeyValues[i]} = {p}");
                    prms[p] = headerValues.TryGetValue(slotName, out var v) ? (v ?? "") : "";
                }
            }
            else
            {
                int idx = 0;
                bool atLeastOne = false;
                foreach (var slot in resource.HeaderSlots)
                {
                    if (!slot.IsKey) continue; // slots descriptifs (UD_Form_Field_Desc) exclus de la recherche
                    if (string.IsNullOrEmpty(slot.StorageColumn)) continue;
                    var p = "@h" + (idx++);
                    conds.Add($"{slot.StorageColumn} = {p}");
                    prms[p] = headerValues.TryGetValue(slot.SlotName, out var v) ? (v ?? "") : "";
                    atLeastOne = true;
                }
                if (!atLeastOne) return null; // Aucune clé à comparer
            }

            var sql = $"SELECT TOP 1 {Schema.ColRecordId} FROM {tables.Records} WHERE {string.Join(" AND ", conds)}";
            using (var cmd = new SqlCommand(sql, cn, tx))
            {
                foreach (var kv in prms) cmd.Parameters.AddWithValue(kv.Key, kv.Value);
                var v = cmd.ExecuteScalar();
                if (v == null || v == DBNull.Value) return null;
                return Convert.ToInt32(v);
            }
        }

        private int GetNextRecordId(SqlConnection cn, SqlTransaction tx)
        {
            var sql = $@"
SELECT ISNULL(MAX(id), 0) + 1
FROM (
    SELECT MAX({Schema.ColRecordId}) AS id FROM {Schema.TableWindowRecords} WITH (TABLOCKX, HOLDLOCK)
    UNION ALL
    SELECT MAX({Schema.ColRecordId}) AS id FROM {Schema.TableFormRecords} WITH (TABLOCKX, HOLDLOCK)
) x";

            using (var cmd = new SqlCommand(sql, cn, tx))
            {
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        private void InsertHeader(SqlConnection cn, SqlTransaction tx, ExtenderResource resource,
            ResourceTables tables, int recordId, Dictionary<string, string> headerValues)
        {
            var cols = new List<string>
            {
                Schema.ColRecordId,
                tables.IdColumn,
                Schema.ColNoteIndex,
                Schema.ColModifiedDate,
                Schema.ColModifiedUser,
                Schema.ColCreatedDate,
                Schema.ColCreatedUser
            };
            var prms = new List<string>
            {
                "@recordId",
                "@resourceId",
                "@noteIndex",
                "@modDate",
                "@modUser",
                "@crDate",
                "@crUser"
            };
            var sqlParams = new Dictionary<string, object>
            {
                ["@recordId"] = recordId,
                ["@resourceId"] = resource.Id,
                ["@noteIndex"] = 0,
                ["@modDate"] = DateTime.Today,
                ["@modUser"] = TruncateUser(_userId),
                ["@crDate"] = DateTime.Today,
                ["@crUser"] = TruncateUser(_userId)
            };

            // Pour Windows : on remplit toujours les 5 colonnes Key_Values (vide si pas configuré).
            if (resource.Type == ResourceType.Window)
            {
                for (int i = 0; i < Schema.ColKeyValues.Length; i++)
                {
                    var slotName = Schema.SlotKey(i + 1);
                    cols.Add(Schema.ColKeyValues[i]);
                    var p = "@k" + (i + 1);
                    prms.Add(p);
                    sqlParams[p] = headerValues.TryGetValue(slotName, out var v) ? (v ?? "") : "";
                }
            }
            else
            {
                // Forms : insérer seulement les colonnes de slots configurés.
                int paramIdx = 0;
                foreach (var slot in resource.HeaderSlots)
                {
                    if (string.IsNullOrEmpty(slot.StorageColumn)) continue;
                    cols.Add(slot.StorageColumn);
                    var p = "@h" + (paramIdx++);
                    prms.Add(p);
                    sqlParams[p] = headerValues.TryGetValue(slot.SlotName, out var v) ? (v ?? "") : "";
                }
            }

            // Auto-fill : ajoute toutes les autres colonnes NOT NULL inconnues avec un défaut.
            // Évite les surprises type FUNCTAMT / UD_Form_Field_ID_* qui ne sont pas documentées
            // mais portent une contrainte NOT NULL sans valeur par défaut.
            var handled = new HashSet<string>(cols, StringComparer.OrdinalIgnoreCase);
            int autoIdx = 0;
            foreach (var col in GetTableColumns(tables.Records))
            {
                if (col.IsNullable) continue;
                if (IsAutoColumn(col)) continue;
                if (handled.Contains(col.Name)) continue;

                cols.Add(col.Name);
                var p = "@autoH" + (autoIdx++);
                prms.Add(p);
                sqlParams[p] = DefaultForColumn(col);
            }

            var sql = $"INSERT INTO {tables.Records} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", prms)})";

            using (var cmd = new SqlCommand(sql, cn, tx))
            {
                foreach (var kv in sqlParams) cmd.Parameters.AddWithValue(kv.Key, kv.Value);
                cmd.ExecuteNonQuery();
            }
        }

        private void InsertValue(SqlConnection cn, SqlTransaction tx, ResourceTables tables,
            int recordId, ExtenderField field, object value)
        {
            string table;
            string valueCol;
            object dbValue;

            switch (field.FieldType.GetValueTable())
            {
                case ExtenderValueTable.String:
                    table = tables.Strings;
                    valueCol = Schema.ColStringValue;
                    var s = value?.ToString() ?? "";
                    if (s.Length > 255) s = s.Substring(0, 255);
                    dbValue = s;
                    break;

                case ExtenderValueTable.Date:
                    table = tables.Dates;
                    valueCol = Schema.ColDateValue;
                    dbValue = value is DateTime dt ? (object)dt.Date : Schema.GpSentinelDate;
                    break;

                case ExtenderValueTable.Number:
                    table = tables.Numbers;
                    valueCol = Schema.ColNumberValue;
                    dbValue = value is decimal dec ? dec : Convert.ToDecimal(value);
                    break;

                case ExtenderValueTable.Time:
                    table = tables.Times;
                    valueCol = Schema.ColTimeValue;
                    var ts = value is TimeSpan span
                        ? Schema.GpSentinelDate.Add(span)
                        : value is DateTime dtv
                            ? Schema.GpSentinelDate.Add(new TimeSpan(dtv.Hour, dtv.Minute, dtv.Second))
                            : Schema.GpSentinelDate;
                    dbValue = ts;
                    break;

                default:
                    return;
            }

            var cols = new List<string> { Schema.ColRecordId, Schema.ColFieldId, valueCol };
            var sqlParams = new Dictionary<string, object>
            {
                ["@recordId"] = recordId,
                ["@fieldId"] = field.FieldId,
                ["@value"] = dbValue
            };
            var prms = new List<string> { "@recordId", "@fieldId", "@value" };

            // Auto-fill toutes les autres colonnes NOT NULL (ex: FUNCTAMT pour EXT01103/01203).
            var handled = new HashSet<string>(cols, StringComparer.OrdinalIgnoreCase);
            int autoIdx = 0;
            foreach (var col in GetTableColumns(table))
            {
                if (col.IsNullable) continue;
                if (IsAutoColumn(col)) continue;
                if (handled.Contains(col.Name)) continue;
                cols.Add(col.Name);
                var p = "@autoV" + (autoIdx++);
                prms.Add(p);
                sqlParams[p] = DefaultForColumn(col);
            }

            var sql = $"INSERT INTO {table} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", prms)})";

            using (var cmd = new SqlCommand(sql, cn, tx))
            {
                foreach (var kv in sqlParams) cmd.Parameters.AddWithValue(kv.Key, kv.Value);
                cmd.ExecuteNonQuery();
            }
        }

        // ============================================================
        // UPDATE
        // ============================================================

        public void UpdateRecord(ExtenderResource resource, int recordId, Dictionary<string, string> headerValues,
            IEnumerable<(ExtenderField Field, object Value)> fieldValues)
        {
            var tables = ResolveTables(resource.Type);

            using (var cn = new SqlConnection(_connectionString))
            {
                cn.Open();
                using (var tx = cn.BeginTransaction(IsolationLevel.Serializable))
                {
                    UpdateHeader(cn, tx, resource, tables, recordId, headerValues ?? new Dictionary<string, string>());
                    DeleteValues(cn, tx, tables, recordId);
                    foreach (var fv in fieldValues)
                    {
                        if (fv.Value == null) continue;
                        InsertValue(cn, tx, tables, recordId, fv.Field, fv.Value);
                    }
                    tx.Commit();
                }
            }
        }

        private void UpdateHeader(SqlConnection cn, SqlTransaction tx, ExtenderResource resource,
            ResourceTables tables, int recordId, Dictionary<string, string> headerValues)
        {
            var sets = new List<string>();
            var sqlParams = new Dictionary<string, object>
            {
                ["@modDate"] = DateTime.Today,
                ["@modUser"] = TruncateUser(_userId),
                ["@resourceId"] = resource.Id,
                ["@recordId"] = recordId
            };

            sets.Add($"{Schema.ColModifiedDate} = @modDate");
            sets.Add($"{Schema.ColModifiedUser} = @modUser");

            if (resource.Type == ResourceType.Window)
            {
                for (int i = 0; i < Schema.ColKeyValues.Length; i++)
                {
                    var slotName = Schema.SlotKey(i + 1);
                    var p = "@k" + (i + 1);
                    sets.Add($"{Schema.ColKeyValues[i]} = {p}");
                    sqlParams[p] = headerValues.TryGetValue(slotName, out var v) ? (v ?? "") : "";
                }
            }
            else
            {
                int idx = 0;
                foreach (var slot in resource.HeaderSlots)
                {
                    if (string.IsNullOrEmpty(slot.StorageColumn)) continue;
                    var p = "@h" + (idx++);
                    sets.Add($"{slot.StorageColumn} = {p}");
                    sqlParams[p] = headerValues.TryGetValue(slot.SlotName, out var v) ? (v ?? "") : "";
                }
            }

            var sql = $@"UPDATE {tables.Records}
SET {string.Join(", ", sets)}
WHERE {tables.IdColumn} = @resourceId AND {Schema.ColRecordId} = @recordId";

            using (var cmd = new SqlCommand(sql, cn, tx))
            {
                foreach (var kv in sqlParams) cmd.Parameters.AddWithValue(kv.Key, kv.Value);
                var affected = cmd.ExecuteNonQuery();
                if (affected == 0)
                    throw new InvalidOperationException($"Aucun enregistrement #{recordId} dans « {resource.Id} »");
            }
        }

        private void DeleteValues(SqlConnection cn, SqlTransaction tx, ResourceTables tables, int recordId)
        {
            foreach (var table in new[] { tables.Strings, tables.Dates, tables.Numbers, tables.Times })
            {
                using (var cmd = new SqlCommand($"DELETE FROM {table} WHERE {Schema.ColRecordId} = @rid", cn, tx))
                {
                    cmd.Parameters.AddWithValue("@rid", recordId);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        // ============================================================
        // Helpers
        // ============================================================

        private static ResourceTables ResolveTables(ResourceType type)
            => type == ResourceType.Form ? ResourceTables.Form : ResourceTables.Window;

        private static string TruncateUser(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length > 15 ? s.Substring(0, 15) : s;
        }

        private static ExtenderFieldType ParseFieldType(object raw)
        {
            if (raw == null || raw == DBNull.Value) return ExtenderFieldType.Unknown;
            if (int.TryParse(raw.ToString(), out var n) && Enum.IsDefined(typeof(ExtenderFieldType), n))
                return (ExtenderFieldType)n;
            return ExtenderFieldType.Unknown;
        }
    }
}
