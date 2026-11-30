# Translations

OHM Bench is written in English, and English is the default. It also comes in
**Eesti** (Estonian), **Polski** (Polish) and **Deutsch** (German). The
language is chosen under Settings › General › Language and applies the next
time OHM Bench starts. Numbers and dates follow the language: `1,5 W` and
`30. nov 2026` in Estonian, for example.

## Adding a language

1. Copy `Resources/Lang/en-template.json` to `Resources/Lang/xx.json`, where
   `xx` is the language code (`fr`, `pt-BR`, ...).
2. Fill in the header: `language` (the code), `name` (in English),
   `nativeName` (as the language list shows it, such as "Français"),
   `culture` (for numbers and dates, such as `fr-FR`), `plural` (the plural
   rule, see below) and `translators` (your name or handle, if you like).
3. Translate the values under `strings`. Each key is the English text. Leave a
   value empty, or leave the entry out, and the English text shows.
4. Run the check and fix anything it reports:
   `python tools/i18n/i18n.py check xx`
5. Build, choose the language in Settings, restart, and look at the pages.
   Then open a pull request.

The application finds every `Resources/Lang/*.json` by itself. No code change
is needed.

### What to keep in mind

- Placeholders such as `{0}`, `{1:0.0}` or `{0:N0}` must stay, the same ones
  as in English. Their order may change. The check refuses anything else,
  and the application leaves such an entry out.
- Some texts are joined to others: one that ends in a space, or starts with
  `, `, is half a sentence.
- Labels, buttons and column headers are short in English on purpose. Look
  for the shortest natural wording. Long translations wrap, or end in "…"
  with the full text in a tooltip, but that is a last resort.
- Keep product names (OHM Bench, PawnIO, OpenRGB, Windows...), unit symbols
  (°C, W, kWh, MHz) and file-dialog filter patterns (`|*.csv`) as they are.
- A key such as `load|Light` has a context before the `|`, because one English
  word needs two translations (a light load, a light theme). Translate only
  the part after the `|`.
- `short|Export for AI` is the shorter label a narrow window uses.
- Keep a glossary (see below), so the same word always gets the same
  translation.

### Plural forms

Texts that depend on a number are objects with one form for each plural
category of the language. The key is the English plural:

```json
"{0} fans": { "one": "{0} wentylator", "few": "{0} wentylatory", "many": "{0} wentylatorów" }
```

| `plural` | Categories | Languages |
|---|---|---|
| `en` | one (1), other | English, Estonian, German, Dutch, Swedish, Italian, Spanish |
| `fr` | one (0 and 1), other | French, Portuguese (Brazil) |
| `pl` | one (1), few (2–4, 22–24, ... but not 12–14), many | Polish |
| `ru` | one (1, 21, 31, ... but not 11), few, many | Russian, Ukrainian, Belarusian |
| `cs` | one (1), few (2–4), other | Czech, Slovak |
| `ja` | other | Japanese, Chinese, Korean, Vietnamese |

A form may leave out `{0}` when the language says it in words ("one fan").

## The tools

`tools/i18n/i18n.py` needs only Python 3, with no packages and no Roslyn.

| Command | What it does |
|---|---|
| `template` | Writes `Resources/Lang/en-template.json` with every key and its English text, in source order. |
| `check [xx ...] [-v]` | For each catalog: how much is translated, plus missing, unused and broken entries (placeholders, repeated keys, missing plural forms). `-v` lists them. Exits with 1 when an entry is broken. |
| `coverage [-v]` | How much interface text goes through `Tr`, and per file (`-v`) the literals that look like interface text but do not. |
| `untranslated FILE` | Those literals in one file, with line numbers. |
| `merge xx PART.json` | Adds translated entries from a part file to `xx.json`, keeping the template's order. |

Run `template` and `check` after changing interface text. On 30 November 2026,
`coverage` showed 4863 keys and 100 % of the interface text going through
`Tr`. Two literals the heuristic flags are machine output.

## For developers

The calls are imported everywhere with a global `using static`
(`OpenHardwareMonitor.Localization.Localizer`):

```csharp
Tr("Fans")                                     // a fixed text
TrF("Version {0} is installed.", version)      // with values, never concatenation
TrN(count, "{0} fan", "{0} fans")              // depends on a number
TrC("load", "Light")                           // one English word, two meanings
```

- Pass literals. `Tr(variable)` is only for a text that is kept in English
  where it is written, because it is also an id, saved or compared. Add such
  texts to `tools/i18n/display-keys.txt` so they are still extracted.
- The settings API translates its own texts: `AddCategory`, `AddSection`,
  `AddToggle`, `AddChoice` (options too), `AddButton`, `AddInfo`,
  `AddEditor`, `KeywordsForLastRow`, `BadgeForLastRow`, `ResetSummary`,
  `Keywords`, and `ModernDialog.AddButton`. Pass English literals, and use
  `TrF` for anything built from values. Search keywords stay findable in
  English too.
- Never translate machine output: settings keys, the HTTP API, logs, MQTT and
  Prometheus ids, CSV and JSON exports, Export for AI, diagnostic bundles and
  file names. Code that writes them runs under
  `Translations.Scope(Catalog.English)`, which also gives invariant numbers.
- Tick paths: `Tr`, `TrC` and `TrNFormat` only look up and never allocate.
  `TrF` parses a format once and allocates only its result. Code that runs
  on every sensor tick keeps the built text and rebuilds it only when it
  changes, as before.
- `const` texts cannot call `Tr`. Make them `static string X => Tr("...")`,
  not a `static readonly` field.
- Reports and certificates carry their language. A stability certificate page
  says `<html lang="et">` and is checked in that language. Its checksum covers
  only the certificate's data, never the labels. The health report keeps its
  language in the JSON too (`language`, absent for English).
- The web dashboard asks `/i18n.json` for the strings it uses, in the app's
  language, and uses `t()`, `tf()` and `tn()` from `view.js`. The page's
  static texts carry `data-i18n` attributes.
- `tools/i18n/not-ui.txt` lists literals the coverage report should not count
  (ids, hardware names, maintainer text).

## Glossaries

### Eesti (sina style, plain and friendly, as in Estonian Windows)

| English | Eesti |
|---|---|
| Overview / Sensors / Fans | Ülevaade / Andurid / Ventilaatorid |
| Health / Energy / Test | Tervis / Energia / Test |
| Lighting / Settings | Valgustus / Seaded |
| fan, sensor | ventilaator, andur |
| throttling, throttled | aeglustamine, aeglustatud |
| load; idle, light, medium, heavy | koormus; jõude, kerge, keskmine, raske |
| estimated, calibrated | hinnanguline, kalibreeritud |
| power draw; power supply | voolutarve; toiteplokk |
| processor, graphics card, motherboard | protsessor, videokaart, emaplaat |
| drive, memory, cooling | ketas, mälu, jahutus |
| alert, notification | hoiatus, teavitus |
| widget, sensor panel | vidin, andurite paneel |
| report, health report | aruanne, tervisearuanne |
| stability test, benchmark | stabiilsustest, jõudlustest |
| checksum, certificate | kontrollsumma, sertifikaat |
| Game lab, frame rate | Mängulabor, kaadrisagedus |
| wall meter, duty | pistikumõõtur, täitetegur |
| notification area | teavitusala |
| Export for AI | Ekspordi tehisarule |
| Restart to apply | Rakendub taaskäivitusel |

### Polski (formal, impersonal UI style as in Polish Windows)

| English | Polski |
|---|---|
| Overview / Sensors / Fans | Przegląd / Czujniki / Wentylatory |
| Health / Energy / Test | Kondycja / Energia / Test |
| Lighting / Settings | Podświetlenie / Ustawienia |
| fan, sensor | wentylator, czujnik |
| throttling, throttled | dławienie (throttling), dławiony |
| load; idle, light, medium, heavy | obciążenie; bezczynność, lekkie, średnie, duże |
| estimated, calibrated | szacowany, skalibrowany |
| power draw; power supply | pobór mocy; zasilacz |
| processor, graphics card, motherboard | procesor, karta graficzna, płyta główna |
| drive, memory, cooling | dysk, pamięć, chłodzenie |
| alert, notification | alert, powiadomienie |
| widget, sensor panel | widżet, panel czujników |
| report, health report | raport, raport kondycji |
| stability test, benchmark | test stabilności, test wydajności |
| checksum, certificate | suma kontrolna, certyfikat |
| Game lab, frame rate | Laboratorium gier, liczba klatek (FPS) |
| wall meter | watomierz |
| notification area | obszar powiadomień |
| Export for AI | Eksport dla AI |
| Restart to apply | Wymaga ponownego uruchomienia |

### Deutsch (formal "Sie", as in German Windows)

| English | Deutsch |
|---|---|
| Overview / Sensors / Fans | Übersicht / Sensoren / Lüfter |
| Health / Energy / Test | Zustand / Energie / Test |
| Lighting / Settings | Beleuchtung / Einstellungen |
| fan, sensor | Lüfter, Sensor |
| throttling, throttled | Drosselung, gedrosselt |
| load; idle, light, medium, heavy | Auslastung (Last); Leerlauf, gering, mittel, hoch |
| estimated, calibrated | geschätzt, kalibriert |
| power draw; power supply | Leistungsaufnahme; Netzteil |
| processor, graphics card, motherboard | Prozessor, Grafikkarte, Mainboard |
| drive, memory, cooling | Laufwerk, Arbeitsspeicher, Kühlung |
| alert, notification | Warnung, Benachrichtigung |
| widget, sensor panel | Widget, Sensor-Panel |
| report, health report | Bericht, Zustandsbericht |
| stability test, benchmark | Stabilitätstest, Benchmark |
| checksum, certificate | Prüfsumme, Zertifikat |
| Game lab, frame rate | Spielelabor, Bildrate |
| wall meter, duty | Strommessgerät, Ansteuerung |
| notification area | Infobereich |
| Export for AI | Export für KI |
| Restart to apply | Neustart erforderlich |
| Ctrl, Shift | Strg, Umschalt |
