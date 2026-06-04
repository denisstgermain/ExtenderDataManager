using System;
using System.Collections.Generic;

namespace ExtenderDataManager.Services
{
    // Noms exacts confirmés depuis la doc officielle eOne "Extender Table Structures".
    public static class Schema
    {
        // ---- Tables Windows ----
        public const string TableWindows = "EXT20100";          // EXT_Extender_Windows
        public const string TableWindowRecords = "EXT01100";    // EXT_Window_Records
        public const string TableWindowStrings = "EXT01101";    // EXT_Window_Strings
        public const string TableWindowDates = "EXT01102";      // EXT_Window_Dates
        public const string TableWindowNumbers = "EXT01103";    // EXT_Window_Numbers
        public const string TableWindowTimes = "EXT01104";      // EXT_Window_Times

        // ---- Tables Forms ----
        public const string TableForms = "EXT20200";            // EXT_Extender_Forms
        public const string TableFormRecords = "EXT01200";      // EXT_Form_Records
        public const string TableFormStrings = "EXT01201";      // EXT_Form_Strings
        public const string TableFormDates = "EXT01202";        // EXT_Form_Dates
        public const string TableFormNumbers = "EXT01203";      // EXT_Form_Numbers
        public const string TableFormTimes = "EXT01204";        // EXT_Form_Times

        // ---- Tables communes ----
        public const string TableFields = "EXT20010";           // EXT_Field_Settings
        public const string TableLists = "EXT20020";            // EXT_Lists
        public const string TableListItems = "EXT20021";        // EXT_List_Items

        // ---- Colonnes communes (présentes dans toutes les tables Records et valeurs) ----
        public const string ColRecordId = "Extender_Record_ID";
        public const string ColFieldId = "Field_ID";

        // ---- Identifiants resource ----
        public const string ColWindowId = "Extender_Window_ID";
        public const string ColFormId = "Extender_Form_ID";

        // ---- EXT20100 (Windows) ----
        public const string ColWindowName = "Extender_Window_Name";
        public const string ColWindowType = "Extender_Window_Type"; // 1=Field Entry, 2=Note List, 3=Window Group

        // ---- EXT20200 (Forms) ----
        public const string ColFormName = "Extender_Form_Name";
        public const string ColFormIdPrompt = "Extender_Form_ID_Prompt";
        public const string ColFormDescPrompt = "Extender_Description_Pro";
        public const string ColFormSecondPrompt = "Extender_Second_Prompt";
        public const string ColFormUseSecondaryKey = "Use_Secondary_Key";
        public const string ColFormDescRequired = "Description_Field_Req";

        // ---- EXT01100 (Window Records) — colonnes de clés (5 slots, pluriel "Values") ----
        public static readonly string[] ColKeyValues =
        {
            "Extender_Key_Values_1",
            "Extender_Key_Values_2",
            "Extender_Key_Values_3",
            "Extender_Key_Values_4",
            "Extender_Key_Values_5"
        };

        // ---- Colonnes audit communes ----
        public const string ColNoteIndex = "NOTEINDX";
        public const string ColCreatedDate = "CREATDDT";
        public const string ColCreatedUser = "CRUSRID";
        public const string ColModifiedDate = "MODIFDT";
        public const string ColModifiedUser = "MDFUSRID";

        // ---- EXT01101/02/03/04 + EXT01201/02/03/04 (valeurs typées) ----
        public const string ColStringValue = "STRGA255";
        public const string ColDateValue = "DATE1";
        public const string ColNumberValue = "TOTAL";
        public const string ColFunctionalAmount = "FUNCTAMT";
        public const string ColTimeValue = "TIME1";

        // ---- EXT20010 (Field Settings) ----
        public const string ColFieldName = "FIELDNAM";
        public const string ColFieldType = "FIELDTYPE";
        public const string ColLookupNumber = "Lookup_Number";
        public const string ColRequired = "Required_Field";
        public const string ColExtenderListId = "Extender_List_ID";
        public const string ColMaxCharacters = "Max_Characters";    // taille max pour ShortString
        public const string ColStringFormat = "String_Format";       // 1=None, 2=Numeric, 3=Upper, 4=Alphanumeric, 5=Alphanumeric Upper
        public const string ColDecPlcCur = "DECPLCUR";               // nb décimales pour Currency/Number

        // ---- EXT20020 (Lists) ----
        public const string ColListId = "Extender_List_ID";
        public const string ColListDescription = "Extender_List_Desc";

        // ---- EXT20021 (List Items) ----
        public const string ColListItemId = "Extender_List_Item_ID";
        public const string ColListItemSequence = "LNITMSEQ";
        public const string ColListItemValue = "STRNG132";

        // ---- Noms internes de slots d'en-tête ----
        public const string SlotPrimaryId = "PrimaryId";
        public const string SlotDescription = "Description";
        public const string SlotSecondaryId = "SecondaryId";
        public const string SlotUdFormFieldDesc = "UdFormFieldDesc"; // colonne descriptive UD_Form_Field_Desc (round-trip, non-clé)
        public static string SlotKey(int n) => "Key" + n; // n=1..5

        // ---- EXT01200 : colonne descriptive optionnelle ----
        public const string ColUdFormFieldDesc = "UD_Form_Field_Desc";

        // ---- Conventions GP / eOne (valeurs auparavant codées en dur) ----
        public const int ListItemSequenceStep = 16384;   // marge d'insertion LNITMSEQ entre items de liste (convention GP)
        public const int DefaultFieldSlotCount = 15;      // nb de slots Extender_Field_IDs si l'introspection n'a rien trouvé
        public static readonly DateTime GpSentinelDate = new DateTime(1900, 1, 1); // date/heure sentinelle GP (datetime non null)
    }

    // Décrit le jeu de tables et la colonne d'ID pour une ressource Extender (Window ou Form).
    public class ResourceTables
    {
        public string Records;          // EXT01100 ou EXT01200
        public string Strings;          // EXT01101 ou EXT01201
        public string Dates;            // EXT01102 ou EXT01202
        public string Numbers;          // EXT01103 ou EXT01203
        public string Times;            // EXT01104 ou EXT01204
        public string SetupTable;       // EXT20100 ou EXT20200
        public string IdColumn;         // Extender_Window_ID ou Extender_Form_ID

        public static readonly ResourceTables Window = new ResourceTables
        {
            Records = Schema.TableWindowRecords,
            Strings = Schema.TableWindowStrings,
            Dates = Schema.TableWindowDates,
            Numbers = Schema.TableWindowNumbers,
            Times = Schema.TableWindowTimes,
            SetupTable = Schema.TableWindows,
            IdColumn = Schema.ColWindowId
        };

        public static readonly ResourceTables Form = new ResourceTables
        {
            Records = Schema.TableFormRecords,
            Strings = Schema.TableFormStrings,
            Dates = Schema.TableFormDates,
            Numbers = Schema.TableFormNumbers,
            Times = Schema.TableFormTimes,
            SetupTable = Schema.TableForms,
            IdColumn = Schema.ColFormId
        };
    }

    // Résultat de l'introspection de EXT01200 (colonnes header) + EXT20200 (nombre de slots field_ids).
    public class FormSchemaInfo
    {
        // Colonne de EXT01200 stockant le Primary ID. Null si non détectée.
        public string PrimaryIdColumn;
        // Colonne de EXT01200 stockant la Description. Null si non détectée.
        public string DescriptionColumn;
        // Colonne de EXT01200 stockant le Secondary ID. Null si non utilisé/non détecté.
        public string SecondaryIdColumn;
        // Colonne descriptive UD_Form_Field_Desc. Null si absente de cette install.
        public string UdFormFieldDescColumn;

        // Toutes les colonnes brutes détectées dans EXT01200 (pour debug / log).
        public List<string> AllColumns = new List<string>();

        // Nombre max de slots dans Extender_Field_IDs_{N} (colonne 1) — typiquement 15 pour windows et forms.
        public int FieldIdsColumn1Count;
        // Nombre max de slots dans Extender_Field_IDs_2_{N} (colonne 2 des forms) — 0 si la table n'en a pas.
        public int FieldIdsColumn2Count;

        public bool HasMinimumColumns => !string.IsNullOrEmpty(PrimaryIdColumn);
    }
}
