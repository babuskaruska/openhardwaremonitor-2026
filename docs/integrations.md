# Web server and integrations

The web dashboard and JSON API, several PCs and your phone, Prometheus, MQTT and Home Assistant, the in-game overlay, CSV logging and settings keys.

[Back to the README](../README.md)

## Web server and JSON API

Settings → Web server → Run the web server starts a local web server with a
live dashboard at `http://localhost:8085/`, for a phone, tablet or second
screen. It shows rings for the main readings with a five-minute trend under
each, chips for any limit that is holding the hardware back, and every
sensor in collapsible cards with a filter. It refreshes every 1, 2 or 5
seconds and switches between °C and °F. The port can be changed under
Settings → Web server → Port and connection link.

| Endpoint | Description |
|---|---|
| `GET /api/v1/sensors` | Versioned JSON sensor tree, for Home Assistant, Grafana, Rainmeter and similar |
| `GET /data.json` | The 0.9.6 format, for existing integrations |
| `GET /api/v1/diagnostics` | The Export for AI snapshot as JSON |
| `GET /api/v1/diagnostics.md` | The same snapshot as Markdown |
| `GET /api/v1/cooling` | The cooling health report: verdicts, bands, findings and weekly trends (see [Cooling health](guide.md#cooling-health)) |
| `GET /api/v1/energy` | Power now with its parts, energy and cost per hour, day and month, prices and the cheapest hours (see [Energy and electricity cost](guide.md#energy-and-electricity-cost)) |
| `GET /api/v1/network-usage` | Network data usage: today, the billing cycle and 30 days per adapter, daily bytes and the data cap |
| `GET /metrics` | Prometheus metrics, when turned on (see [Integrations](#integrations)) |

Security defaults:
- The server listens on **localhost only**.
- **Remote access is opt-in** (Settings → Web server → Allow connections from
  other devices). Remote clients must present an access token (`?token=…`);
  the link containing the token is shown under Settings → Web server → Port
  and connection link. Listening on all interfaces requires running Open
  Hardware Monitor as administrator.
- The connection from other devices is **plain HTTP, not encrypted**: anyone
  who can watch the network traffic can read the readings and the token. Use
  it only on a network you trust. The phone's offline mode needs a secure
  connection and does not work over it.
- **New pairing code** (Settings → Integrations → Web server) replaces the
  token; everything paired with the old one loses access at once.
- JSON is generated with a real JSON writer, so sensor names cannot inject
  script. The dashboard is served with a strict Content Security Policy and
  only from a fixed list of embedded files.

## Several PCs and your phone

**PCs on your network** (⋯ › PCs on your network) shows every PC running OHM
Bench at home with its processor and graphics card temperatures, power,
cooling state, today's energy and alerts, refreshed every 5 seconds while the
page is open. A PC is added with its address and a pairing code from its
Settings › Integrations › **Pair a phone or PC**; nothing is shared until you
pair. Each PC must allow connections from other devices (Settings ›
Integrations › Web server). Announcing a PC and finding others on the network
are two separate switches, both off by default; the pairing code is never
announced. There is no HTTPS on the local web server, so pair only on a
network you trust.

**Your phone:** the same Pair dialog shows a **QR code**; open it with the
phone's camera and the web dashboard opens with its access code. It can be
installed as an app from the browser menu (Add to Home screen).

**Phone notifications** (Settings › Alerts › Phone notifications) send chosen
alerts through **ntfy**, **Discord**, **Home Assistant** (the companion app
through the REST API, or an event entity over MQTT) or a **webhook**, with a
note when a problem clears and an optional daily or weekly summary. Secrets
are stored encrypted for your Windows account, messages carry no user name
and the PC's name only if you allow it, and sending is rate limited. Details
in [docs/phone-notifications.md](phone-notifications.md).

## Integrations

Everything in this section is **off by default** and costs nothing while it is
off. When on, the sensor thread only copies a few values; all network work
happens on separate threads, so a slow or missing broker never delays sensor
updates or the window.

### Prometheus and Grafana

Settings → Web server → **Prometheus metrics** adds `GET /metrics` to the web
server (which must be running) in the Prometheus text format. The endpoint
follows the same rules as the API: this PC only by default, and the access
token from other devices.

- One gauge family per sensor type, in base units: `ohm_temperature_celsius`,
  `ohm_power_watts`, `ohm_voltage_volts`, `ohm_current_amperes`,
  `ohm_clock_hertz`, `ohm_frequency_hertz`, `ohm_fan_rpm`,
  `ohm_data_bytes` (data and memory), `ohm_throughput_bytes_per_second`,
  `ohm_timing_seconds`, `ohm_energy_joules`, `ohm_limit_active` (1 while a
  limit holds the hardware back) and others.
- **Loads, fan outputs, levels and humidity are ratios from 0 to 1**
  (`ohm_load_ratio`, `ohm_control_ratio`, `ohm_level_ratio`,
  `ohm_humidity_ratio`), as Prometheus conventions ask; multiply by 100 in
  Grafana for percent.
- Labels: `hardware` (name), `hardware_type` (`cpu`, `gpu_nvidia`, `hdd`, …),
  `sensor` (name, as renamed by you) and `id` (stable, e.g.
  `/intelcpu/0/temperature/0`). Sensors without a reading are left out.
- `ohm_sensor_info{id="…",source="…"} 1` says where each reading comes from
  (`measured`, `computed`, `estimated` or `calibrated`). It is a series of
  its own, so calibrating a sensor does not start a new reading series; join
  it when you need it:
  `ohm_power_watts * on(id) group_left(source) ohm_sensor_info`.
- `ohm_build_info{version="…"} 1` carries the version.

`prometheus.yml` for this PC:

```yaml
scrape_configs:
  - job_name: openhardwaremonitor
    scrape_interval: 10s
    static_configs:
      - targets: ["localhost:8085"]
```

From another machine (allow connections from other devices, and copy the
token from Settings → Web server → Port and connection link):

```yaml
scrape_configs:
  - job_name: openhardwaremonitor
    scrape_interval: 10s
    authorization:
      type: Bearer
      credentials: "<access token>"
    static_configs:
      - targets: ["gaming-pc.lan:8085"]
```

Grafana queries (Prometheus data source):

```promql
# CPU package temperature
ohm_temperature_celsius{hardware_type="cpu", sensor="CPU Package"}
# GPU load in percent
100 * ohm_load_ratio{hardware_type=~"gpu_.*", sensor="GPU Core"}
# Total power of CPU and GPU
sum(ohm_power_watts{sensor=~"CPU Package|GPU Power"})
# Hottest drive
max(ohm_temperature_celsius{hardware_type="hdd"})
```

### MQTT and Home Assistant

Settings → **MQTT and Home Assistant** publishes sensors to an MQTT broker,
such as the Mosquitto add-on of Home Assistant. Turn on **Publish to an MQTT
broker**, enter the broker's address and (optionally) a user name and
password, and the sensors appear in Home Assistant under Settings → Devices
through MQTT discovery: one device per processor, graphics card, drive, memory
and board, each sensor with the right device class and unit, so Home Assistant
graphs it, converts °C to °F and keeps long-term statistics.

- **Sensors**: by default the dashboard readings: processor and graphics
  temperatures, total load and power, every fan, memory load and use, drive
  temperatures and used space. Right-click any sensor under Sensors and choose
  **Publish to MQTT** to add or remove it; **Use defaults** goes back.
- **Topics**: each value is a plain number on
  `<prefix>/<computer>/<sensor>`, for example
  `openhardwaremonitor/gaming_pc/intelcpu_0_temperature_0`, so Node-RED and
  other MQTT tools can use it too. Discovery configs are retained under
  `homeassistant/sensor/<computer>/<sensor>/config`. The prefix, the computer
  ID (default: the computer's name) and the discovery prefix (empty turns
  discovery off) can be changed under Topics.
- **Availability**: `<prefix>/<computer>/availability` is `online` while
  publishing and `offline` when OHM Bench exits; the broker sets it
  to `offline` by itself (last will) if the computer crashes or loses the
  network. A sensor that stops updating shows as unavailable after a minute
  (or three intervals, whichever is longer).
- **Interval**: 5 s, 10 s (default), 30 s or 1 min. **Retain values** makes the
  broker keep the last value for clients that connect later.
- **TLS**: turn on Encrypt with TLS (port 8883). The broker's certificate is
  always validated: for a self-signed certificate, import its CA into the
  Windows certificate store (Trusted Root Certification Authorities).
- **Test connection** connects once and reports what went wrong (address,
  port, password, certificate). The Status line shows the live state;
  failures are retried with backoff from 2 s up to a minute.
- The password is stored encrypted with Windows DPAPI for your Windows account
  and is never written to the log.
- Sensors you stop publishing are removed from Home Assistant. Unchecking
  hardware under Settings → Sensors removes its sensors too.

No YAML is needed: the entities are created automatically. To use one in an
automation (the entity ID is the device name plus the sensor name):

```yaml
automation:
  - alias: GPU too hot
    trigger:
      - platform: numeric_state
        entity_id: sensor.nvidia_geforce_rtx_3070_gpu_core
        above: 85
    action:
      - service: notify.mobile_app_phone
        data:
          message: "GPU at {{ states('sensor.nvidia_geforce_rtx_3070_gpu_core') }} °C"
```

The MQTT client is built in (MQTT 3.1.1, QoS 0 for values and QoS 1 for
discovery and availability); no extra software is installed.

### In-game overlay (RivaTuner Statistics Server)

Settings → **In-game overlay** → Show sensors in games puts a compact overlay
on top of games:

```
CPU  62°C  35%  88W
GPU  71°C  98%  211W
```

It needs [RivaTuner Statistics Server](https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download/)
(RTSS, free, also installed with MSI Afterburner) running. Open Hardware
Monitor hands RTSS the text through its documented shared memory, the same
way HWiNFO and Afterburner do; RTSS draws it, and nothing is injected into
games by OHM Bench. It takes its own overlay slot, so it works
next to Afterburner's, and gives the slot back when you turn it off or exit.

- **Sensors**: by default the processor's and the first graphics card's
  temperature, load and power. Right-click any sensor and choose **Show in
  game** to change the list.
- **Layout**: a line per device, or everything on one line.
- Temperatures follow the °C/°F setting. The Status line says whether RTSS
  was found.

### CSV logging

Settings → Logging → **Log sensors to a file** writes a CSV file per day to the
log folder (`%LOCALAPPDATA%\OpenHardwareMonitor\Logs`), at an interval from 1 s
to 30 min.

- The first row holds sensor identifiers, the second the names with units, for
  example `CPU Package (°C)`; values are always in those units (Celsius,
  whatever the display setting). New files start with a UTF-8 byte order mark
  so Excel shows the units correctly.
- Every sensor is logged by default. Right-click a sensor and choose **Log to
  file** to log only the ones you choose; a changed selection continues in a
  numbered file of the same day (`…-2.csv`) so the columns always match.

### Settings keys

For scripted setups, these keys live in `OpenHardwareMonitor.config`:

| Key | Default | Meaning |
|---|---|---|
| `webServer.prometheus` | `false` | Serve `/metrics` |
| `mqtt.enabled` | `false` | Publish to MQTT |
| `mqtt.host`, `mqtt.port` | empty, 1883 (8883 with TLS) | Broker |
| `mqtt.tls` | `false` | TLS with certificate validation |
| `mqtt.username` | empty | Sign-in; empty connects anonymously |
| `mqtt.password` | empty | DPAPI-encrypted (`dpapi:…`); set it in the app |
| `mqtt.topicPrefix` | `openhardwaremonitor` | State and availability topics |
| `mqtt.nodeId` | the computer's name | Computer ID in topics and unique IDs |
| `mqtt.discoveryPrefix` | `homeassistant` | Empty turns discovery off |
| `mqtt.interval` | `10` | Seconds: 5, 10, 30 or 60 |
| `mqtt.retain` | `false` | Retain values |
| `mqtt.sensors` | empty | Sensor IDs, comma-separated; empty = defaults |
| `rtss.enabled` | `false` | In-game overlay |
| `rtss.layout` | `0` | 0 = a line per device, 1 = one line |
| `rtss.sensors` | empty | Sensor IDs; empty = defaults |
| `logSensors.sensors` | empty | Logged sensor IDs; empty = all |
| `energy.enabled` | `true` | Count energy and cost |
| `energy.priceMode` | `None` | `None`, `Fixed`, `DayNight` or `Spot` |
| `energy.price` | empty | Fixed price per kWh |
| `energy.dayPrice`, `energy.nightPrice` | empty | Day and night prices per kWh |
| `energy.nightStart`, `energy.nightEnd` | `22`, `7` | Night hours |
| `energy.weekendIsNight` | `false` | Weekends at the night price |
| `energy.spotArea` | from the region | Bidding area, for example `EE` |
| `energy.spotExtra` | `0` | Added to the exchange price per kWh (margin, network fee) |
| `energy.vatPercent` | the area's rate | VAT on the exchange price and extra |
| `energy.currency` | from the region | ISO code; exchange prices are always EUR |
| `energy.psuEfficiency` | `88` | Power supply efficiency, percent |
| `energy.restWatts` | `auto` | Watts for board, memory, drives and fans |
| `energy.monitorWatts` | `0` | Watts added for a monitor |
| `energy.calibration` | `1` | Factor from a wall meter reading |
