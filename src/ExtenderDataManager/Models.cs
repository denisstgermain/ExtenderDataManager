using System;
using System.Collections.Generic;
using System.Linq;

namespace ExtenderDataManager.Models
{
    // Types officiels Extender (FIELDTYPE dans EXT20010).
    public enum ExtenderFieldType
    {
        Unknown = 0,
        LongString = 1,
        ShortString = 2,
        Date = 3,
        Currency = 4,
        Number = 5,
        List = 6,
        Checkbox = 7,
        Lookup = 8,
        Percentage = 9,
        Quantity = 10,
        File = 11,
        Folder = 12,
        Calculated = 13,
        Time = 14,
        Account = 15,
        PhoneNumber = 16,
        Email = 17,
        LinkedLookup = 18,
        Label = 20
    }

    public enum ExtenderValueTable
    {
        None,
        String,
        Date,
        Number,
        Time
    }

    public enum ResourceType
    {
        Window = 1,
        Form = 2
    }

    // String_Format dans EXT20010 — contrôle la validation/normalisation des champs string.
    public enum StringFormat
    {
        None = 1,
        Numeric = 2,            // chiffres uniquement
        Uppercase = 3,          // forcé en majuscules
        Alphanumeric = 4,       // lettres + chiffres
        AlphanumericUpper = 5   // lettres + chiffres, forcé en majuscules
    }

    public static class ExtenderFieldTypeExtensions
    {
        public static ExtenderValueTable GetValueTable(this ExtenderFieldType t)
        {
            switch (t)
            {
                case ExtenderFieldType.LongString:
                case ExtenderFieldType.ShortString:
                case ExtenderFieldType.Lookup:
                case ExtenderFieldType.File:
                case ExtenderFieldType.Folder:
                case ExtenderFieldType.PhoneNumber:
                case ExtenderFieldType.Email:
                case ExtenderFieldType.LinkedLookup:
                case ExtenderFieldType.Account:
                    return ExtenderValueTable.String;

                case ExtenderFieldType.Date:
                    return ExtenderValueTable.Date;

                case ExtenderFieldType.Currency:
                case ExtenderFieldType.Number:
                case ExtenderFieldType.List:
                case ExtenderFieldType.Checkbox:
                case ExtenderFieldType.Percentage:
                case ExtenderFieldType.Quantity:
                    return ExtenderValueTable.Number;

                case ExtenderFieldType.Time:
                    return ExtenderValueTable.Time;

                default:
                    return ExtenderValueTable.None;
            }
        }
    }

    // Représente une "ligne d'en-tête" du mapping : pour Windows = un slot de clé (Key1..Key5),
    // pour Forms = Primary ID / Description / Secondary ID.
    public class HeaderSlot
    {
        // Nom interne stable utilisé comme clé de mapping : "Key1".."Key5"
        // pour Windows ; "PrimaryId" / "Description" / "SecondaryId" pour Forms.
        public string SlotName { get; set; }
        // Libellé affiché à l'utilisateur (nom du champ-clé ou prompt configuré).
        public string Prompt { get; set; }
        // Nom de la colonne SQL dans la table Records qui stocke ce slot.
        public string StorageColumn { get; set; }
        public bool Required { get; set; }
        // true = ce slot identifie l'enregistrement (entre dans FindExistingByKeys).
        // false = slot purement descriptif : exporté et ré-importé (round-trip) mais
        // jamais utilisé pour retrouver un record existant (ex : UD_Form_Field_Desc).
        public bool IsKey { get; set; } = true;
    }

    public class ExtenderResource
    {
        public ResourceType Type { get; set; }
        public string Id { get; set; }            // Extender_Window_ID ou Extender_Form_ID
        public string Name { get; set; }
        public List<HeaderSlot> HeaderSlots { get; set; } = new List<HeaderSlot>();

        public override string ToString() => string.IsNullOrEmpty(Name) ? Id : $"{Id} — {Name}";
    }

    public class ExtenderField
    {
        public string ResourceId { get; set; }
        public int FieldId { get; set; }
        public string FieldName { get; set; }
        public ExtenderFieldType FieldType { get; set; }
        public int LookupNumber { get; set; }
        public int ExtenderListId { get; set; }
        public bool Required { get; set; }

        // Contraintes lues depuis EXT20010 (V1.5 — validation enrichie).
        public int MaxCharacters { get; set; }      // ShortString : taille max ; 0 = pas de limite (utilise 255)
        public int StringFormat { get; set; }       // 1=None, 2=Numeric, 3=Upper, 4=Alphanumeric, 5=Alphanumeric Upper
        public int DecimalPlaces { get; set; }      // Currency/Number : nb décimales d'arrondi
    }

    public class ExtenderListItem
    {
        public int ListId { get; set; }
        public int ItemId { get; set; }
        public string DisplayValue { get; set; }
    }

    public class ImportMapping
    {
        // Mapping slot d'en-tête → colonne du fichier. Clé = HeaderSlot.SlotName.
        public Dictionary<string, string> HeaderColumns { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, string> FieldColumns { get; } = new Dictionary<int, string>();
        public string RecordIdColumn { get; set; }
    }

    public class ExtenderRecord
    {
        public int RecordId { get; set; }
        // Valeurs d'en-tête : clé = HeaderSlot.SlotName.
        public Dictionary<string, string> HeaderValues { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, object> FieldValues { get; set; } = new Dictionary<int, object>();
    }

    public enum RecordChangeKind
    {
        Insert,
        Update,
        Error,
        IgnoredDeletion   // record dans snapshot absent du fichier → l'utilisateur a supprimé la ligne. On NE supprime PAS de la BD.
    }

    public class FieldDelta
    {
        public bool IsHeader { get; set; }    // true = slot d'en-tête (clé/PrimaryID), false = champ régulier
        public string Name { get; set; }       // nom affiché
        public string OldValue { get; set; }   // null/vide pour INSERT
        public string NewValue { get; set; }
    }

    public class RecordChange
    {
        public RecordChangeKind Kind { get; set; }
        public int RowNumber { get; set; }     // ligne dans le fichier source
        public int? RecordId { get; set; }     // null si INSERT (ID auto-assigné), valeur si UPDATE
        public string KeyDisplay { get; set; }  // résumé des clés/IDs pour identifier la ligne
        public string ErrorMessage { get; set; }
        public List<FieldDelta> Deltas { get; } = new List<FieldDelta>();
        public int DeltaCount => Deltas.Count;
    }

    public class ImportRow
    {
        public int RowNumber { get; set; }
        public Dictionary<string, string> Values { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Non-null si une ou plusieurs cellules n'ont pas pu être lues (ex: champ CSV illisible).
        // Le moteur d'import / diff transforme ça en erreur de ligne visible au lieu de blanchir en silence.
        public string ReadError { get; set; }
    }

    public class ImportError
    {
        public int RowNumber { get; set; }
        public string FileColumn { get; set; }
        public string FieldName { get; set; }
        public string Value { get; set; }
        public string Message { get; set; }
    }

    public class ImportResult
    {
        public int TotalRows { get; set; }
        public int SuccessCount { get; set; }
        public List<ImportError> Errors { get; } = new List<ImportError>();
    }
}
