using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using ExtenderDataManager.Models;

namespace ExtenderDataManager.Services
{
    // Introspecte les colonnes de EXT01200 et EXT20200 via INFORMATION_SCHEMA.COLUMNS.
    // La doc eOne ne liste pas explicitement les colonnes header (Primary ID, Description, etc.)
    // de EXT01200, et le nombre de slots de field_ids varie selon les versions GP.
    public class FormSchemaIntrospector
    {
        private readonly string _connectionString;

        public FormSchemaIntrospector(string connectionString)
        {
            _connectionString = connectionString;
        }

        public FormSchemaInfo Introspect()
        {
            var info = new FormSchemaInfo();
            info.AllColumns = GetColumns(Schema.TableFormRecords);

            // Exclure les colonnes connues qui ne sont PAS des slots header.
            var excludedByName = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                Schema.ColRecordId,
                Schema.ColFormId,
                Schema.ColNoteIndex,
                Schema.ColCreatedDate,
                Schema.ColCreatedUser,
                Schema.ColModifiedDate,
                Schema.ColModifiedUser,
                "DEX_ROW_ID",
                "DEX_ROW_TS"
            };

            var candidates = info.AllColumns.Where(c => !excludedByName.Contains(c)).ToList();

            // UD_Form_Field_Desc : colonne descriptive (match exact sur le nom). Détectée en
            // premier et retirée des candidats pour qu'elle ne soit jamais confondue avec un
            // slot Primary/Description/Secondary par les heuristiques ci-dessous.
            info.UdFormFieldDescColumn = candidates.FirstOrDefault(
                c => string.Equals(c, Schema.ColUdFormFieldDesc, StringComparison.OrdinalIgnoreCase));
            if (info.UdFormFieldDescColumn != null) candidates.Remove(info.UdFormFieldDescColumn);

            // Heuristiques de détection (case-insensitive) :
            // - Description : colonne contenant "Description" mais sans "_ID" / "ID" final
            // - Primary ID  : colonne contenant "ID" et "Form" ou commençant par "Extender_Form" (hors Form_ID), ou la première colonne ID restante
            // - Secondary ID : colonne contenant "Secondary"
            info.SecondaryIdColumn = candidates.FirstOrDefault(c => c.IndexOf("Secondary", StringComparison.OrdinalIgnoreCase) >= 0);
            if (info.SecondaryIdColumn != null) candidates.Remove(info.SecondaryIdColumn);

            info.PrimaryIdColumn =
                candidates.FirstOrDefault(c => c.IndexOf("Description_ID", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? candidates.FirstOrDefault(c => c.IndexOf("Form_ID_Value", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? candidates.FirstOrDefault(c => c.EndsWith("_ID", StringComparison.OrdinalIgnoreCase) || c.EndsWith("ID", StringComparison.OrdinalIgnoreCase));
            if (info.PrimaryIdColumn != null) candidates.Remove(info.PrimaryIdColumn);

            info.DescriptionColumn = candidates.FirstOrDefault(c => c.IndexOf("Description", StringComparison.OrdinalIgnoreCase) >= 0);
            if (info.DescriptionColumn != null) candidates.Remove(info.DescriptionColumn);

            // Compter les slots Extender_Field_IDs_N et Extender_Field_IDs_2_N de EXT20200.
            var setupCols = GetColumns(Schema.TableForms);
            info.FieldIdsColumn1Count = CountSlotColumns(setupCols, "Extender_Field_IDs_", excludeDoubleUnderscore: true);
            info.FieldIdsColumn2Count = CountSlotColumns(setupCols, "Extender_Field_IDs_2_", excludeDoubleUnderscore: false);

            return info;
        }

        private List<string> GetColumns(string tableName)
        {
            var result = new List<string>();
            var sql = "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @t ORDER BY ORDINAL_POSITION";
            using (var cn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(sql, cn))
            {
                cmd.Parameters.AddWithValue("@t", tableName);
                cn.Open();
                using (var rd = cmd.ExecuteReader())
                {
                    while (rd.Read()) result.Add(rd.GetString(0));
                }
            }
            return result;
        }

        // Compte les colonnes du type "<prefix>{N}" — Extender_Field_IDs_1, _2, ...
        // excludeDoubleUnderscore = true → ignore "Extender_Field_IDs_2_*" quand on cherche les "Extender_Field_IDs_*".
        private static int CountSlotColumns(IEnumerable<string> columns, string prefix, bool excludeDoubleUnderscore)
        {
            int max = 0;
            foreach (var col in columns)
            {
                if (!col.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                var suffix = col.Substring(prefix.Length);
                if (excludeDoubleUnderscore && suffix.Contains("_")) continue;
                if (int.TryParse(suffix, out var n) && n > max) max = n;
            }
            return max;
        }
    }
}
