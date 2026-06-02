using System;
using System.Collections.Generic;
using ExtenderDataManager.Models;

namespace ExtenderDataManager.Services
{
    // Vérifie que les colonnes du fichier importé correspondent EXACTEMENT à la structure
    // attendue pour la ressource (Record_ID + slots + champs). Refus si colonne renommée,
    // ajoutée, manquante, ou réordonnée.
    public static class ColumnStructureValidator
    {
        public static (bool Ok, string Error) Validate(
            ExtenderResource resource,
            List<ExtenderField> fields,
            List<string> actualHeaders)
        {
            var expected = BuildExpectedHeaders(resource, fields);

            if (actualHeaders == null || actualHeaders.Count == 0)
                return (false, "Le fichier ne contient aucune colonne reconnue.");

            // Trim trailing empties from both lists (Excel parfois lit des cellules vides comme columns).
            var actual = TrimTrailingEmpty(actualHeaders);

            if (actual.Count != expected.Count)
            {
                return (false,
                    $"Le fichier a {actual.Count} colonne(s), {expected.Count} attendue(s) pour « {resource.Id} ». " +
                    "Les colonnes ajoutées, supprimées ou réordonnées ne sont pas permises.");
            }

            for (int i = 0; i < expected.Count; i++)
            {
                var e = (expected[i] ?? "").Trim();
                var a = (actual[i] ?? "").Trim();
                if (!string.Equals(e, a, StringComparison.OrdinalIgnoreCase))
                {
                    return (false,
                        $"Colonne {i + 1} : attendue « {e} », trouvée « {a} ». " +
                        "Les colonnes renommées ou réordonnées ne sont pas permises.");
                }
            }

            return (true, null);
        }

        public static List<string> BuildExpectedHeaders(ExtenderResource resource, List<ExtenderField> fields)
        {
            var expected = new List<string> { "Extender_Record_ID" };
            foreach (var slot in resource.HeaderSlots)
                expected.Add(slot.Prompt ?? "");
            foreach (var f in fields)
                expected.Add(string.IsNullOrEmpty(f.FieldName) ? "Field_" + f.FieldId : f.FieldName);
            return expected;
        }

        private static List<string> TrimTrailingEmpty(List<string> headers)
        {
            var copy = new List<string>(headers);
            while (copy.Count > 0 && string.IsNullOrWhiteSpace(copy[copy.Count - 1]))
                copy.RemoveAt(copy.Count - 1);
            return copy;
        }
    }
}
