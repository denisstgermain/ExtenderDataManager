# Extender Data Manager

Outil Windows d'import/export Excel pour les **fenêtres et formulaires eOne Extender** dans Dynamics GP. Permet le cycle complet *exporter → modifier dans Excel → ré-importer* avec validation, prévisualisation des changements, et garde-fous de sécurité.

---

## Fonctionnalités

- **Import** CSV / XLSX vers les tables Extender (`EXT01100` Windows, `EXT01200` Forms et leurs tables de valeurs)
- **Export** vers .xlsx avec une feuille principale + une feuille de référence par liste Extender + une feuille d'instructions
- **Modèle** : génère un .xlsx vide avec en-têtes pour créer de nouveaux enregistrements
- **Snapshot caché** dans chaque export : permet de détecter exactement ce que l'utilisateur a modifié à la ré-import (vs comparer à la BD)
- **Validation stricte** de la structure des colonnes au ré-import (refuse si colonnes renommées/réordonnées)
- **Validation des valeurs** selon la config `EXT20010` : `Max_Characters`, `String_Format` (Numeric/Upper/Alphanumeric), `DECPLCUR` (décimales), résolution des listes
- **Prévisualisation diff** master/détail avant écriture en BD (INSERT / UPDATE / IGNORÉ pour suppressions)
- **Détection des modifications de listes** Extender (`EXT20021`) avec confirmation utilisateur
- **Sécurité** : les lignes supprimées dans Excel ne sont **jamais** supprimées de GP (ignorées par sécurité)
- **Détection de doublon** : refuse un INSERT si un enregistrement avec les mêmes clés existe déjà
- **Auto-fill** des colonnes `NOT NULL` non documentées (ex: `FUNCTAMT`, `UD_Form_Field_ID_*`) via introspection `INFORMATION_SCHEMA`
- **Sélection de compagnie** via dropdown alimenté par `dynamics.dbo.SY01500` (INTERID → CMPNYNAM)
- **Mémorisation** du dernier serveur / utilisateur / compagnie dans `.env` (le mot de passe n'est jamais persisté)

---

## Prérequis

| Composant | Version / détail |
|---|---|
| **OS** | Windows 10 1903+ ou Windows 11 |
| **.NET Framework Runtime** | 4.8 (inclus par défaut sur Win 10 1903+ et Win 11) |
| **SQL Server** | toute version supportée par Dynamics GP |
| **Dynamics GP** | avec eOne Extender installé sur la (ou les) compagnies à manipuler |
| **Compte SQL** | droits requis : `CONNECT` sur `dynamics` et sur la(les) compagnie(s) ; `SELECT` sur `dynamics.dbo.SY01500` ; `SELECT/INSERT/UPDATE/DELETE` sur tables `EXT*` (le rôle `DYNGRP` couvre ces droits dans la plupart des installs GP) |

---

## Installation rapide (ZIP de déploiement)

1. Télécharger le ZIP de la [dernière release](https://github.com/denisstgermain/ExtenderDataManager/releases/latest) (ou `dist/ExtenderDataManager-0.1.2.zip`)
2. Dézipper dans un dossier en lecture/écriture (ex: `C:\Apps\ExtenderDataManager\`)
   > Éviter `C:\Program Files\` — le `.env` y serait en lecture seule, les préférences ne se sauveraient pas
3. Double-cliquer sur `ExtenderDataManager.exe`

### Premier lancement

1. Saisir **Serveur** SQL (ex: `monserveur\SQLEXPRESS` ou `monserveur,1433`)
2. Saisir **Utilisateur** SQL + **Mot de passe**
   > Cocher « Authentification Windows » pour utiliser l'AD à la place
3. Cliquer **Charger compagnies** — l'app interroge `dynamics.dbo.SY01500` et liste toutes les compagnies GP
4. Choisir la compagnie cible dans le dropdown
5. Cliquer **Se connecter** → la fenêtre principale s'ouvre
6. Au prochain lancement, les paramètres (sauf mot de passe) sont pré-remplis automatiquement

---

## Utilisation

### Cycle export → modifier → ré-importer

1. Sélectionner une **ressource Extender** dans le dropdown du haut (fenêtres et formulaires sont listés séparément)
2. Cliquer **Exporter...** → choisir le chemin de sauvegarde → Excel s'ouvre automatiquement
3. Modifier les valeurs dans la feuille principale **sans toucher aux colonnes grisées** (`Extender_Record_ID` en bleu pâle, clés/IDs en gris pâle)
4. Sauvegarder le .xlsx
5. Cliquer **Importer** → choisir le fichier → prévisualisation des changements → **Confirmer et importer**

### Création de nouveaux enregistrements

1. Cliquer **Modèle...** → un .xlsx vide est généré avec les bons en-têtes
2. Remplir les colonnes **clés** (obligatoires) et **champs** (optionnels)
3. **Laisser `Extender_Record_ID` vide** → l'app attribue un nouvel ID
4. Cliquer **Importer**

### Modification d'une liste Extender

Dans le .xlsx exporté, chaque champ de type *List* a une note sur son en-tête indiquant la feuille de référence. Dans cette feuille :
- **Modifier la cellule « Valeur »** d'une ligne existante → change le libellé en BD (avec confirmation)
- **Ajouter une nouvelle ligne** avec une valeur (laisser `Extender_List_Item_ID` vide) → crée un nouvel item dans la liste
- **Supprimer une ligne** → ignoré (jamais de DELETE pour des raisons de sécurité)

---

## Compilation depuis les sources

```powershell
git clone https://github.com/denisstgermain/ExtenderDataManager.git
cd ExtenderDataManager
dotnet build extender_data_manager.sln -c Release
```

Le binaire produit : `src\ExtenderDataManager\bin\Release\net48\ExtenderDataManager.exe`.

### Dépendances NuGet

- [ClosedXML](https://github.com/ClosedXML/ClosedXML) — lecture/écriture Excel
- [CsvHelper](https://joshclose.github.io/CsvHelper/) — lecture CSV

Le projet utilise `System.Data.SqlClient` (inclus dans .NET Framework).

---

## Architecture

```
src/ExtenderDataManager/
├── Forms/
│   ├── LoginForm.cs           Connexion + sélection compagnie via SY01500
│   ├── MainForm.cs            Fenêtre principale (dropdown ressource + grille mapping + log)
│   ├── HelpForm.cs            Page d'aide intégrée
│   ├── ImportPreviewForm.cs   Diff records (INSERT/UPDATE/IGNORÉ) avant écriture
│   ├── ListChangesForm.cs     Confirmation des modifs de listes Extender
│   └── ImportErrorsForm.cs    Grille des erreurs après import (CSV export)
├── Services/
│   ├── EnvConfig.cs           Lecture/écriture .env, connection strings
│   ├── Schema.cs              Constantes de noms de tables/colonnes Extender
│   ├── ExtenderRepository.cs  Repository SQL (CRUD sur EXT*)
│   ├── FormSchemaIntrospector.cs    Détection dynamique du schéma EXT01200
│   ├── ColumnStructureValidator.cs  Validation des en-têtes à l'import
│   ├── SnapshotReader.cs      Lit la feuille _Snapshot pour le diff
│   ├── ListChangeScanner.cs   Détecte les modifs aux feuilles de listes
│   ├── ImportDiffComputer.cs  Calcule le diff fichier → BD (snapshot-aware)
│   ├── ImportEngine.cs        Exécute les INSERT/UPDATE avec validations
│   ├── ExportService.cs       Génère les .xlsx avec instructions + snapshots
│   └── FileReaders.cs         Lecture CSV (CsvHelper) et XLSX (ClosedXML)
├── Models.cs                  POCO (ExtenderResource, RecordChange, etc.)
└── Program.cs                 Entry point (login → MainForm)
```

### Points de design notables

- **Introspection schéma** : `ExtenderRepository.GetTableColumns()` lit `INFORMATION_SCHEMA.COLUMNS` pour détecter les colonnes `NOT NULL` non documentées et les alimenter avec un défaut (gère le cas `FUNCTAMT` et `UD_Form_Field_ID_*`)
- **Forms vs Windows** : `ResolveTables(ResourceType)` route les opérations vers `EXT01100` ou `EXT01200` et leurs tables de valeurs respectives
- **Record_ID globalement unique** : `GetNextRecordId` prend `MAX(Extender_Record_ID) + 1` à travers `EXT01100 UNION ALL EXT01200` avec `TABLOCKX HOLDLOCK` (les tables de valeurs n'ont pas de colonne `Window_ID`/`Form_ID` donc les IDs ne peuvent pas se chevaucher)
- **Snapshot dual** : `_Snapshot` (données) + `_ListsSnapshot` (listes) cachés dans chaque export, comparés à la ré-import pour ne traiter que ce que l'utilisateur a réellement modifié

---

## Sécurité

- **Mot de passe** : jamais écrit dans `.env`, jamais loggé. Saisi à chaque démarrage.
- **Pas de suppression destructive** : une ligne supprimée dans Excel est **ignorée**, pas répercutée en BD. Pour supprimer un enregistrement Extender, utiliser l'interface Extender d'origine.
- **Validation structure** : la moindre modification de noms/ordre de colonnes refuse le fichier — empêche un import accidentel après altération du gabarit.
- **Détection doublon par clés** : un INSERT avec une combinaison de clés déjà présente est refusé avec un message clair.
- **Transactions sérialisables** : chaque INSERT/UPDATE est wrappé dans une transaction `Serializable` avec verrou exclusif sur la table records — évite les races sur l'ID.

---

## Statut

V0.1.2 — l'app est fonctionnellement complète pour le cycle import/export sur fenêtres et formulaires Extender standards. La validation/normalisation des valeurs (format, longueur, arrondi, résolution des listes) est désormais partagée entre l'aperçu et l'écriture réelle via `ValueConverter`, garantissant que l'aperçu reflète exactement ce qui sera écrit en BD. Les lignes de détail (`EXT01210-14`) ne sont pas supportées en V1.

---

## Licence

À définir (non spécifiée pour V0.1.0).
