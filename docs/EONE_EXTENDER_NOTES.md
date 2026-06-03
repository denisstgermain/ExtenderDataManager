# Notes techniques eOne Extender

Document interne — pièges et conventions découverts en debug qui ne sont pas dans la doc officielle eOne (`Extender_2013_Tables_Structures.pdf`). À garder à jour si on trouve d'autres anomalies.

---

## Tables principales

| Table | Rôle |
|---|---|
| `EXT20100` | Définition des **Windows** Extender (`Extender_Window_ID`, `Extender_Window_Name`, `Extender_Key_Fields_1..5`, `Extender_Field_IDs_1..15`) |
| `EXT20200` | Définition des **Forms** Extender (`Extender_Form_ID`, `Extender_Form_Name`, `Extender_Form_ID_Prompt`, `Extender_Description_Pro`, `Use_Secondary_Key`, `Extender_Field_IDs_1..15` + `Extender_Field_IDs_2_1..2_15`) |
| `EXT20010` | Définition de **chaque champ** (`FIELDNAM`, `FIELDTYPE`, `Lookup_Number`, `Extender_List_ID`, `Required_Field`, `Max_Characters`, `String_Format`, `DECPLCUR`) |
| `EXT20020` / `EXT20021` | Définitions de listes (`Extender_List_ID`, `Extender_List_Desc`) et items (`Extender_List_Item_ID`, `STRNG132`, `LNITMSEQ`) |
| `EXT01100` / `EXT01200` | Records (header) — Windows / Forms — `Extender_Record_ID`, `Extender_Window_ID`/`Extender_Form_ID`, `Extender_Key_Values_1..5`, audit cols |
| `EXT01101` / `EXT01201` | Valeurs strings (`Extender_Record_ID`, `Field_ID`, `STRGA255`) |
| `EXT01102` / `EXT01202` | Valeurs dates (`DATE1`) |
| `EXT01103` / `EXT01203` | Valeurs numériques (`TOTAL`, **`FUNCTAMT` NOT NULL — piège**) |
| `EXT01104` / `EXT01204` | Valeurs heures (`TIME1`) |
| `dynamics.dbo.SY01500` | Liste des compagnies GP : `INTERID` (nom BD) + `CMPNYNAM` (nom affiché) |

---

## Mapping FieldType (EXT20010.FIELDTYPE) → table de valeurs

```
1  LongString    → EXT01101/201 (STRGA255)
2  ShortString   → EXT01101/201 (STRGA255, longueur limitée par Max_Characters)
3  Date          → EXT01102/202 (DATE1)
4  Currency      → EXT01103/203 (TOTAL + FUNCTAMT)
5  Number        → EXT01103/203 (TOTAL + FUNCTAMT, DECPLCUR pour décimales)
6  List          → EXT01103/203 (stocke l'Extender_List_Item_ID en TOTAL)
7  Checkbox      → EXT01103/203 (0 ou 1)
8  Lookup        → EXT01101/201 (réfère à un master GP via Lookup_Number)
9  Percentage    → EXT01103/203
10 Quantity      → EXT01103/203
11 File          → EXT01101/201
12 Folder        → EXT01101/201
13 Calculated    → pas stocké directement (calculé)
14 Time          → EXT01104/204 (TIME1)
15 Account       → EXT01101/201
16 PhoneNumber   → EXT01101/201
17 Email         → EXT01101/201
18 LinkedLookup  → EXT01101/201
20 Label         → pas de valeur (affichage seulement)
```

Centralisé dans `src/ExtenderDataManager/Models.cs` (enum `ExtenderFieldType`) + `ExtenderFieldTypeExtensions.GetValueTable()`.

---

## Pièges non documentés (découverts en debug)

### 1. `FUNCTAMT NOT NULL` sur EXT01103/EXT01203

La doc dit « not currently used » mais la colonne est `NOT NULL` sans valeur par défaut. Tout INSERT qui ignore cette colonne échoue avec :

```
Cannot insert the value NULL into column 'FUNCTAMT'
```

**Solution** : insérer explicitement `FUNCTAMT = 0`. Le projet gère ça via auto-fill générique (cf. point 6).

### 2. Colonnes `UD_Form_Field_ID_*` sur EXT01200

Non documentées du tout dans le PDF eOne. `NOT NULL`. Probablement liées au système de champs personnalisés du form (User Defined). Toute insertion qui les ignore plante avec :

```
Cannot insert the value NULL into column 'UD_Form_Field_ID_2'
```

**Solution** : pareil que FUNCTAMT — auto-fill avec 0/"" pour toute colonne `NOT NULL` non explicitement alimentée.

### 3. `Extender_Record_ID` est GLOBALEMENT unique

Sur `EXT01100` **et** `EXT01200` réunis. Les tables de valeurs `EXT01101-04` / `EXT01201-04` n'ont **pas** de colonne `Window_ID` / `Form_ID` — seulement `Extender_Record_ID`. Donc deux records avec le même ID dans EXT01100 et EXT01200 verraient leurs valeurs **mélangées**.

**Solution** : `GetNextRecordId()` fait `SELECT MAX(id) + 1` à travers `EXT01100 UNION ALL EXT01200` avec `TABLOCKX HOLDLOCK` sur les deux tables. Voir `ExtenderRepository.GetNextRecordId`.

### 4. Clés au pluriel dans EXT01100

`Extender_Key_Values_1..5` — pas singulier `Value`. Documenté correctement dans le PDF mais facile à se tromper en codant (le prompt EXT20100 dit `Extender_Key_Fields_1..5`).

### 5. Limite `STRGA255` (255 caractères)

Toute valeur string plus longue doit être **tronquée** avant INSERT, sinon `String or binary data would be truncated`. Le projet tronque automatiquement dans `ExtenderRepository.InsertValue`.

### 6. Times stockés comme datetime avec date sentinelle `1900-01-01`

La colonne `TIME1` est de type `datetime`, pas `time`. Pour insérer `14:30:00`, écrire `1900-01-01 14:30:00`. Le projet le fait via `new DateTime(1900, 1, 1).Add(timeSpan)`.

### 7. EXT20010 contient les champs de TOUTES les ressources

Pas filtrés par window/form au niveau du schéma. Il faut filtrer par les `Extender_Field_IDs_1..15` (+ `Extender_Field_IDs_2_1..2_15` pour les Forms) lus depuis EXT20100/EXT20200, sinon on récupère tous les champs du système.

Voir `ExtenderRepository.GetResourceFieldIds`.

### 8. LNITMSEQ pour les nouveaux items de liste

Quand on insère un nouvel item dans EXT20021, il faut calculer `LNITMSEQ = MAX existing + 16384` (convention GP pour les sequences avec marge d'insertion entre items).

Voir `ExtenderRepository.InsertListItem`.

### 9. EXT01200 schema variable selon les installs

Le PDF eOne 2013 ne documente que `Extender_Record_ID`, `Extender_Form_ID`, `NOTEINDX`, `MODIFDT`, `MDFUSRID`, `CREATDDT`, `CRUSRID`. Mais l'install réelle peut avoir des colonnes supplémentaires (`Extender_Description`, `Extender_Description_ID`, `UD_Form_Field_ID_*`, etc.).

**Solution** : `FormSchemaIntrospector` interroge `INFORMATION_SCHEMA.COLUMNS` au démarrage pour détecter les colonnes Primary ID / Description / Secondary ID par heuristique sur le nom. Voir `FormSchemaIntrospector.cs`.

### 10. `UD_Form_Field_Desc` — colonne descriptive round-trip, jamais une clé

Certaines installs EXT01200 ont une colonne `UD_Form_Field_Desc` (`NOT NULL`, non documentée). Avant, l'auto-fill (cf. point 2) la remplissait silencieusement avec `""` : elle n'apparaissait ni à l'export ni à la ré-import, et sa valeur réelle était perdue.

**Solution** : `FormSchemaIntrospector` la détecte (match exact sur le nom, retirée des candidats avant les heuristiques Primary/Description/Secondary pour éviter toute confusion). `GetForms` l'expose alors comme slot d'en-tête supplémentaire :
- **round-trip** : exportée comme colonne Excel, éditable, ré-écrite telle quelle à l'import (INSERT **et** UPDATE), comme tout slot header.
- **jamais une clé** : marquée `IsKey = false`. `FindExistingByKeys` ignore les slots non-clés, donc deux records identiques sur leurs clés mais différents sur cette description ne sont pas dédupliqués dessus.

Le flag `HeaderSlot.IsKey` (défaut `true`) généralise ce cas : tout futur slot purement descriptif peut être ajouté sans polluer la recherche de doublons. Si la colonne est absente d'une install, `UdFormFieldDescColumn` reste `null` et aucun slot n'est ajouté (aucune régression). Voir `Schema.SlotUdFormFieldDesc`, `FormSchemaInfo.UdFormFieldDescColumn`, et le bloc slot dans `ExtenderRepository.GetForms`.

---

## Stratégie d'auto-fill (robustesse aux schémas variables)

`ExtenderRepository.GetTableColumns(tableName)` interroge `INFORMATION_SCHEMA.COLUMNS` une fois par table (cache mémoire) et renvoie toutes les colonnes avec leur nullabilité.

Avant chaque INSERT (header ou valeur), on liste les colonnes qu'on alimente explicitement. Pour toute autre colonne `NOT NULL` non gérée :
- `DEX_ROW_ID` et `DEX_ROW_TS` / `rowversion` → ignorés (auto-gérés par SQL Server)
- Tous les autres → ajoutés à l'INSERT avec une valeur par défaut selon le type :
  - String/text → `""`
  - Date/datetime → `1900-01-01`
  - Numeric → `0`
  - Bit → `0`
  - GUID → `Guid.Empty`
  - Binary → `byte[]` vide

Ça rend l'app robuste aux variantes de schéma entre installs GP (versions eOne, customizations).

Voir `ExtenderRepository.DefaultForColumn` et les blocs auto-fill dans `InsertHeader` / `InsertValue` / `InsertListItem`.

---

## Permissions SQL requises

Pour qu'un compte SQL puisse utiliser l'app :

- `CONNECT` sur `dynamics` et sur la(les) compagnie(s) à manipuler
- `SELECT` sur `dynamics.dbo.SY01500` (liste des compagnies)
- `SELECT/INSERT/UPDATE/DELETE` sur les tables `EXT*` de la compagnie
- `SELECT` sur `INFORMATION_SCHEMA.COLUMNS` et `INFORMATION_SCHEMA.TABLES` (accessible par défaut à tout user)

Le rôle GP `DYNGRP` couvre habituellement tout ça.

---

## Référence

Doc officielle eOne : [Extender 2013 Tables Structures](https://www.eonesolutions.com/eOne_Solutions/media/Website-Downloads/eXtender/Documentation/Manuals%20and%20Release%20Info/Extender_2013_Tables_Structures.pdf?ext=.pdf)
