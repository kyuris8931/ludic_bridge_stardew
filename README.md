# Ludic Bridge — Stardew Valley

A two-way local HTTP bridge mod for **Stardew Valley (SMAPI 4.0+)** that connects real-life actions and habits directly into your game.

Instead of paying with real money for microtransactions, you earn in-game **Play Tickets**, gold, items, energy, or time rewinds through real-life effort — via **Ludic App**, **Tasker (Android)**, **iOS Shortcuts**, or any custom HTTP client on your local network.

---

## Features

- **Play Tickets (Day Passes):** Locks `New`, `Load`, and `Co-op` on the Title Screen when you have `0` tickets remaining. Each in-game day consumes `1` Play Ticket.
- **Dimensional Bag:** Adds a bag icon next to your Inventory screen. Drag and drop items onto it to send them to your paired external device (costs stamina based on item value, and automatically reverts the item if the network request fails).
- **Time Rewind:** Rewind in-game time via HTTP command (1x per day cooldown; halved in Skull Cavern; cannot go past 6:00 AM).
- **Two-Way Local HTTP API + Auto-Pairing:** Runs a lightweight local HTTP server on port `8080`. The first non-localhost request automatically pairs your device's IP address for outgoing game events.

---

## Installation (Players)

1. Install [SMAPI](https://smapi.io/) (v4.0.0 or later) for Stardew Valley.
2. Download the latest `.zip` file from the [**Releases**](https://github.com/kyuris8931/ludic_bridge_stardew/releases) page.
3. Extract the folder inside the `.zip` into your `Stardew Valley/Mods` directory.
4. Launch the game via SMAPI.

> **Windows Network Note:** The mod listens on `http://+:8080/` so devices on your local Wi-Fi can connect. If Windows blocks the listener or refuses external connections, allow port `8080` through Windows Firewall or reserve the URL once in an elevated Command Prompt:
> ```cmd
> netsh http add urlacl url=http://+:8080/ user=Everyone
> ```

---

## Connecting External Devices

Because the bridge uses standard local HTTP requests, it works with:
- **Ludic App** (Android)
- **Tasker** (Android — using *HTTP Request* & *HTTP Server Event*)
- **iOS Shortcuts**, **Home Assistant**, `curl`, or any custom script on the same Wi-Fi network

### Auto-Pairing

Send any request from your external device (not `localhost`) to `http://<PC_LOCAL_IP>:8080/?action=ping`. The mod automatically saves your device's IP as the webhook target (default port `8080`). You can override the target port by passing `&target_port=8081` (or header `X-Ludic-Port`).

---

## HTTP API Reference

### Incoming Commands (`GET http://<PC_IP>:8080/?action=...`)

| Action | Parameters | Description |
| :--- | :--- | :--- |
| `ping` | *(none)* | Health check; returns currently paired target URL. |
| `add_play_ticket` | `amount` (int, > 0) | Adds Play Tickets (works on Title Screen and in-game). |
| `modify_money` | `amount` (int, +/-) | Adds or deducts player Gold. |
| `give_item` | `id` (default `(O)395`), `qty` (default `1`) | Grants an item from the Dimensional Bag. |
| `store_active_item` | `qty` (default `1`) | Stores currently held item into the Dimensional Bag (costs stamina). |
| `get_player_status` | *(none)* | Returns JSON with player `name`, `money`, `stamina`, `health`, and `maxHealth`. |
| `rewind_time` | `power` (int, default `1`) | Rewinds in-game time by `power * 10` minutes (1x/day). |
| `add_stamina` | `amount` (int, default `50`) | Restores player stamina (clamped to max). |
| `heal` | `amount` (int, default `30`) | Restores player health (clamped to max). |

**Example:**
```bash
curl "http://192.168.1.10:8080/?action=add_play_ticket&amount=2"
```

### Outgoing Events (`POST http://<PAIRED_DEVICE_IP>:<PORT>/`)

The mod sends JSON payloads in the format `{ "event": "<EventName>", "data": { ... } }`:

- **`StoreItemFromInventory`** — Triggered when dropping an item onto the Dimensional Bag icon (`id`, `name`, `qty`).
- **`PurchaseRequest`** — Triggered when pressing `X` in-game (`money`, `price_paid`).
- **`DayEnding`** — Triggered at the end of an in-game day (`money`, `stamina`).

---

## Building from Source & Contributing

Contributions, bug reports, and Pull Requests are very welcome!

### Prerequisites
- [.NET 6.0 SDK](https://dotnet.microsoft.com/download/dotnet/6.0)
- Stardew Valley with SMAPI installed (automatically detected by `Pathoschild.Stardew.ModBuildConfig`)

### Setup
```bash
git clone https://github.com/kyuris8931/ludic_bridge_stardew.git
cd ludic_bridge_stardew
dotnet build
```

### Project Structure
```text
LudicBridgeStardew/
├── ModEntry.cs                  # SMAPI entry point & event wiring
├── manifest.json                # SMAPI mod metadata
├── Models/
│   └── GlobalModData.cs         # Persisted tickets & pairing info
├── Services/
│   ├── ExternalDeviceClient.cs  # Auto-pairing & outgoing HTTP webhooks
│   └── LocalHttpServer.cs       # Incoming HTTP listener & action router
└── UI/
    ├── DimensionalBagOverlay.cs # Inventory Dimensional Bag icon & drag-drop
    └── TitleScreenOverlay.cs    # Title Screen Play Ticket lock UI
```

---

## About Ludic Project

This mod is part of **Ludic Project** — an open experiment exploring how real-life habits and self-improvement can feel more playful by bridging real-world progress into video games.

## License

Released under the [MIT License](LICENSE).
