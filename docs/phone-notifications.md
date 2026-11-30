# Phone notifications

OHM Bench can send its alerts to your phone. Every service is off until you set
it up, under Settings › Alerts › Phone notifications.

| Service | What you need | What is sent |
|---|---|---|
| **ntfy** | The ntfy app and a topic. Use ntfy.sh or your own server, and an access token if the topic is protected. | A JSON publish to the server's root: `topic`, `title`, `message`, `priority` (5 critical, 4 warning, 3 otherwise), `tags`. The token goes in `Authorization: Bearer`. |
| **Discord** | A channel webhook (channel settings › Integrations › Webhooks). | One embed: title, description, colour, time. `allowed_mentions` is empty, so a message can never ping anyone. |
| **Home Assistant, REST** | Its address, a notify service (for example `mobile_app_pixel_8`) and a long-lived access token. | `POST /api/services/notify/<service>` with `title`, `message` and `data.tag` (`data.priority: high` for critical alerts). |
| **Home Assistant, MQTT** | MQTT turned on under Integrations. | A **Notification** event entity (`event` platform, MQTT discovery) on the same broker. Its state topic `<prefix>/<node>/notification` gets `{"event_type": "warning" \| "critical" \| "recovered" \| "summary" \| "test", "title", "message", "time"}`. Use it in automations. |
| **Webhook** | Any address that takes a POST, and an optional bearer token. | `{"source": "OHM Bench", "version": 1, "kind", "level", "title", "message", "time", "rule"}`. |

## What goes out, and when

- **Alerts.** An alert goes out whenever it would raise a Windows notification (even if those are turned off), not again
  within the alert's own 15-minute wait. Choose per service: warnings and critical
  alerts, or critical only. Under "Which alerts" you can leave out any built-in
  rule, or your own rules. "When an alert clears" also sends recoveries (off by
  default). Pausing notifications pauses the phone too.
- **Summary.** Daily or weekly (Sundays) at 19:00. It covers alerts in the
  period, how many are still active, cooling health, energy, cost and the CO₂
  estimate, and the latest stability test. It goes out only within three hours of
  that time, so a PC that was off does not send yesterday's summary in the morning.
- **Send a test notification.** Sends to every service that is on, or to the one
  you just set up, and shows each service's answer.

## No flood

Per service: the same message goes out once every 30 minutes (getting worse,
warning to critical, always goes out). At most 5 messages go out in 10 minutes
and 40 a day. Anything held back is counted, and the next message says "3 more
alerts were held back". Sending happens on its own thread. The queue holds 32
messages, and the sensor thread never waits for the network.

## Privacy

- The text is the alert's title and message (the part and the reading, for
  example "GPU Core at 88 °C for 30 s"). It never contains your Windows user
  name. The computer's name is added only if you turn on "Include the computer's
  name". You can set a name of your own, such as "Studio PC", instead.
- Webhook addresses, the ntfy topic and every token are stored encrypted with
  Windows DPAPI for your account. They are never shown again in the settings, the
  log or the Trust page, which show only the host.
- The Trust and privacy page lists phone notifications under "What uses the
  network", with each service's host and the last result.
- Safe mode sends nothing.

## Network rules

- HTTPS only. Plain `http://` is allowed only for an address on your own network
  (a private, link-local or Tailscale address, localhost, a single-label name, or
  a `.local`, `.lan`, `.home.arpa` or `.internal` name), and the settings warn
  that it is not encrypted.
- Addresses with a user name or password in them are refused (use the token
  field), and so is anything that is not http or https.
- Requests time out after 10 seconds. At most 16 KB goes out and 1 KB of the
  answer is read. There are no cookies.
- Redirects are followed by hand, at most three, only when they keep the
  POST (307 and 308), only to the same host, and never from HTTPS to HTTP.
  A 301, 302 or 303 is reported ("moved the address") and the message is not
  sent again; enter the new address.
