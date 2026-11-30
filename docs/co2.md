# The CO₂ estimate

The Energy page shows roughly how much CO₂ was emitted to make the electricity
your PC used. It appears as a tile, for example "CO₂ this month, estimate ≈ 4.2 kg,
like driving 17 km in a typical car". The same figures are in `/api/v1/energy`
(the `co2` object) and in Export for AI. Turn it off, or choose where the
numbers come from, under Settings › Energy › CO₂ estimate.

It is an **estimate**, and it is labelled as one everywhere:

- The energy is mostly estimated too. It comes from the processor's and graphics
  card's power sensors plus a model of the rest of the PC, unless a power supply
  with telemetry measures it, or you calibrated it with a wall meter.
- The grid's intensity is an average over a whole country (or over a whole hour
  of a country's grid). Your supplier's contract, a green tariff or solar panels
  on your roof are not taken into account.

## How it is worked out

For every recorded hour (Hardware/Energy hour rows), energy × the grid's
intensity for that hour. Days older than 400 days, which are kept as day rows,
use the yearly average. The sum is never stored. It is worked out each time the
report is built, so an hourly value that arrives later also corrects the past.

- **gCO₂e per hour of use** is this month's grams divided by the hours the PC
  was measured this month. `gramsPerHourNow` is the power drawn now × the
  intensity now.
- Periods: today, yesterday, the last 7 days, this month, last month, this year,
  all time, and grams per month.

## Where the intensity comes from

### Yearly average (default, no network)

A table built into the program (Hardware/Energy/Co2Factors.cs): the **life-cycle
carbon intensity of electricity generation, 2025**, in grams of CO₂-equivalent
per kWh, rounded to whole grams.

- Source: Ember, *Yearly Electricity Data* and *Yearly Electricity Data Europe*,
  as published by Our World in Data, "Carbon intensity of electricity generation"
  (https://ourworldindata.org/grapher/carbon-intensity-electricity), updated
  30 June 2026, licence CC BY 4.0.
- Ukraine (2022) and Iceland (2024) have no 2025 figure there, so their latest
  year is used, and the page says which year.
- A country not in the table uses the world average (458 g/kWh in 2025).
- The country is the one you choose. On Automatic it is the exchange price area's
  country when you pay the exchange price, otherwise Windows' region.

The rows used are kept as a test fixture
(tests/OpenHardwareMonitor.Tests/Fixtures/Co2/owid-carbon-intensity-electricity-latest.csv).
A test checks the table against it.

### Hourly (you turn it on, uses the network)

Energy-Charts (Fraunhofer ISE) publishes the measured CO₂-equivalent intensity of
the grid every quarter hour for most European countries, free and without a key:

```
GET https://api.energy-charts.info/co2eq?country=ee&start=2026-11-28T00:00Z&end=2026-11-29T00:00Z
{"unix_seconds":[…], "co2eq":[389.8, …], "co2eq_forecast":[…], "deprecated": false}
```

- The values are averaged per UTC hour. Missing values (`null`) are skipped, and
  the forecast is not used, so only measured hours count. Hours with no value use
  the yearly average.
- The data is per **country**, not per bidding zone. Sweden's four zones, for
  example, all use Sweden's values.
- Requests carry only the country and a time range. They go out at most once an
  hour, on the exchange price timer, from the start of yesterday (or the last
  known hour). After a failure the next try waits 2 minutes, then longer, up to
  an hour. Energy-Charts asks clients to stay under 2 requests a minute and to
  cache. The values are kept for 400 days in `energy-co2.json` in the data folder.
- `/co2eq` is not in Energy-Charts' OpenAPI description (checked 30 November
  2026), although it answers and reports `"deprecated": false`. If it goes away,
  the estimate falls back to the yearly average and says so.
- Energy-Charts data is licensed CC BY 4.0. Attribution: Energy-Charts.info.
- Energy-Charts' method is not identical to Ember's life-cycle figures. In hourly
  mode, measured hours and averaged hours are added together. The share of this
  month's energy that had an hourly value is reported (`hourlyShareThisMonth`).

The Trust and privacy page lists the hourly download, with its state, under
"What uses the network".

## The car comparison

A typical passenger vehicle emits about **400 g of CO₂ per mile**, which is
249 g/km (tailpipe CO₂, a petrol car at about 22.2 miles per gallon). Source:
US EPA, *Greenhouse Gas Emissions from a Typical Passenger Vehicle*
(EPA-420-F-23-014),
https://www.epa.gov/greenvehicles/greenhouse-gas-emissions-typical-passenger-vehicle,
page last updated 3 June 2026. It compares a life-cycle grid figure with a
tailpipe figure, so treat it as a sense of scale, not an equivalence.

## In the API

`GET /api/v1/energy` → `co2`:

| Field | Meaning |
|---|---|
| `estimate` | Always `true` |
| `unit` | `gCO2e` |
| `mode` | `average` or `hourly` |
| `country`, `averageGramsPerKWh`, `averageYear`, `averageSource` | The yearly basis |
| `hourlySource`, `hourlyShareThisMonth`, `hourlyUpdated`, `problem` | Hourly mode |
| `currentGramsPerKWh`, `currentIsHourly`, `gramsPerHourNow`, `gramsPerHourOfUse` | Rates |
| `periods.today` … `periods.allTime`, `monthProjection` | Grams |
| `carKmThisMonth`, `carGramsPerKm`, `carSource` | The comparison |
| `months` | Grams per month (full report only) |

`co2` is `null` when the estimate is turned off.
