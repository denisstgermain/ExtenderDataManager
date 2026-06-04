using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ExtenderDataManager.Models;

namespace ExtenderDataManager.Services
{
    // Conversion + validation d'une valeur de fichier vers un objet typé prêt pour la BD,
    // et formatage symétrique d'une valeur BD pour affichage.
    //
    // Partagé par ImportEngine (écriture réelle) ET ImportDiffComputer (aperçu) afin que
    // l'aperçu reflète EXACTEMENT ce qui sera écrit (mêmes normalisations : format, longueur,
    // arrondi, résolution des listes). Auparavant la logique était dupliquée et divergeait.
    public class ValueConverter
    {
        private readonly ExtenderRepository _repo;
        private readonly Dictionary<int, Dictionary<string, int>> _listMapsByText = new Dictionary<int, Dictionary<string, int>>();
        private readonly Dictionary<int, Dictionary<int, string>> _listMapsById = new Dictionary<int, Dictionary<int, string>>();

        public ValueConverter(ExtenderRepository repo)
        {
            _repo = repo;
        }

        // Convertit une valeur brute du fichier en objet typé (string/decimal/DateTime/TimeSpan).
        // Renvoie null si la cellule est vide. Lève FormatException si la valeur est invalide.
        public object Convert(ExtenderField field, string raw)
        {
            raw = (raw ?? "").Trim();
            if (raw.Length == 0) return null;

            // List : traduction texte → Extender_List_Item_ID.
            if (field.FieldType == ExtenderFieldType.List && field.ExtenderListId > 0)
            {
                var map = GetListMapByText(field.ExtenderListId);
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
                    if (DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var dt)) return dt.Date;
                    if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out dt)) return dt.Date;
                    if (DateTime.TryParseExact(raw, new[] { "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "dd/MM/yyyy", "MM/dd/yyyy" },
                            CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out dt)) return dt.Date;
                    throw new FormatException($"« {raw} » n'est pas une date valide");

                case ExtenderValueTable.Time:
                    if (TimeSpan.TryParse(raw, CultureInfo.InvariantCulture, out var ts)) return ts;
                    if (DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var dtv)) return dtv.TimeOfDay;
                    throw new FormatException($"« {raw} » n'est pas une heure valide");

                default:
                    return null;
            }
        }

        // ---- Validation enrichie : strings ----
        private static string ProcessStringValue(ExtenderField field, string raw)
        {
            switch ((StringFormat)field.StringFormat)
            {
                case StringFormat.Numeric:
                    if (!Regex.IsMatch(raw, @"^[0-9]*$"))
                        throw new FormatException($"« {raw} » ne respecte pas le format Numeric Only");
                    break;
                case StringFormat.Uppercase:
                    raw = raw.ToUpperInvariant();
                    break;
                case StringFormat.Alphanumeric:
                    if (!Regex.IsMatch(raw, @"^[A-Za-z0-9]*$"))
                        throw new FormatException($"« {raw} » ne respecte pas le format Alphanumeric Only");
                    break;
                case StringFormat.AlphanumericUpper:
                    raw = raw.ToUpperInvariant();
                    if (!Regex.IsMatch(raw, @"^[A-Z0-9]*$"))
                        throw new FormatException($"« {raw} » ne respecte pas le format Alphanumeric Uppercase");
                    break;
            }

            int limit = field.FieldType == ExtenderFieldType.ShortString && field.MaxCharacters > 0
                ? field.MaxCharacters
                : 255;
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

        // Formate une valeur lue depuis la BD pour affichage dans la grille d'aperçu.
        public string FormatDbValue(object value, ExtenderField field)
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

        // Symétrique à FormatDbValue : pour une List, la valeur convertie est l'ID, traduit en texte.
        public string FormatConvertedValue(object value, ExtenderField field) => FormatDbValue(value, field);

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
