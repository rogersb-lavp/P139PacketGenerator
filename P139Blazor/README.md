# P139 Blazor: soak tests, packet builder and cloud dashboard

One app, run on both PCs, with three pages:

- **Soak test** (the home page): the P139 Telemetry UI test harness, moved over from WinForms. PC1 runs a test, PC2
  answers it. See [Soak test](#soak-test) below.
- **Packet builder**: build and send any single P139 packet, or a moving burst, and watch PC2 receive and ACK it.
- **Runs**: every finished test, with its tallies and frames. The same app in the cloud collects the runs from the PCs.

## Packet builder

A dropdown at the top sets each PC to **Sender** or **Receiver**.

- **Receiver** stands by on UDP port 13900 the whole time, even with no browser open. Every packet is decoded and checked
  (length, checksum, version, type); bad ones are listed with the reason. Valid packets are drawn on a track per session
  (no internet or map tiles needed), counted per session, and answered with an ACK when they carry `ACK_REQUIRED`
  (or every packet, if you tick that box).
- **Sender** builds any P139 packet (all 21 types, every field and flag), shows the exact 25 bytes before sending,
  and sends once, in a burst at a set interval, or moving: the position advances along the heading at the set speed
  between sends. Each sent packet shows whether its ACK came back, and how fast.

Packets are byte-for-byte the same as P139PacketGenerator's encoder: the tests check all 630 of its test vectors.

## Layout

| Folder | What |
|---|---|
| `src/P139.Protocol` | The P139 encoder, decoder, ACK, movement simulator, and the soak test engine (channel emulator, dedup, UDP link). No dependencies. |
| `src/P139.Web` | The Blazor Server app. |
| `tests/P139.Tests` | 1,296 tests: the 630 generator vectors encoded and decoded, session hash, checksum, rejection of bad packets, movement; and the soak test: dedup, drop and duplicate bursts, a 10,000-packet noisy soak, and a real UDP run. |

## 1. Cable and addresses (once per PC)

A straight Ethernet cable between the two PCs is enough; modern network adapters handle the crossover themselves.
With no router there is no DHCP, so give each PC a fixed address.

Windows 10/11: **Settings, Network & Internet, Ethernet, IP assignment, Edit, Manual, IPv4 on**:

| | PC 1 | PC 2 |
|---|---|---|
| IP address | 192.168.50.1 | 192.168.50.2 |
| Subnet mask (prefix length 24) | 255.255.255.0 | 255.255.255.0 |
| Gateway, DNS | leave empty | leave empty |

Or, in an **administrator** Command Prompt (the adapter is usually called `Ethernet`; `netsh interface show interface` lists them):

```
netsh interface ipv4 set address name="Ethernet" static 192.168.50.1 255.255.255.0
```

(Use `192.168.50.2` on PC 2.)

## 2. Firewall (once per PC)

Windows blocks incoming UDP by default. In an **administrator** Command Prompt on both PCs:

```
netsh advfirewall firewall add rule name="P139 UDP 13900" dir=in action=allow protocol=UDP localport=13900
netsh advfirewall firewall add rule name="P139 soak UDP 13901" dir=in action=allow protocol=UDP localport=13901
```

13900 is the packet builder's port; 13901 is the soak test's.

The rule covers every network profile, including the "Unidentified network" a direct cable shows up as.
Windows may also ask the first time the app runs; choose **Allow**.

## 3. Run it

**Either** with the .NET 10 SDK installed, from this folder:

```
dotnet run --project src/P139.Web
```

**Or** build a stand-alone copy once (no .NET needed on the lab PCs) and copy the `publish` folder to each PC:

```
dotnet publish src/P139.Web -c Release -r win-x64 --self-contained -o publish
```

then run `publish\P139.Web.exe` on each PC.

Open **http://localhost:5000** in a browser on each PC.

- PC 2: choose **Receiver**. The status reads "Standing by on UDP 13900, waiting for packets".
- PC 1: choose **Sender**, set **Send to address** to `192.168.50.2`, and press **Send once**.
  The packet appears on PC 2 within milliseconds, and PC 1 shows "✓" with the ACK time.

Each PC's own addresses are listed at the top of the page, which helps check the cable and settings.

## Settings

`src/P139.Web/appsettings.json` (or `publish\appsettings.json`) holds the starting values; everything can also be
changed on the page.

```json
"Urls": "http://localhost:5000",
"P139": { "Mode": "Receiver", "LocalPort": 13900, "TargetHost": "192.168.50.2", "TargetPort": 13900, "AckEverything": false }
```

`Urls` stays on `localhost`, so the page is only reachable from the PC itself; the packets travel over UDP, not the web page.

## Trying it on one PC

Run two copies with different ports and point the sender at the receiver:

```
set Urls=http://localhost:5101& set P139__Mode=Receiver& set P139__LocalPort=13900& dotnet run --project src/P139.Web
set Urls=http://localhost:5102& set P139__Mode=Sender& set P139__LocalPort=13901& set P139__TargetHost=127.0.0.1& dotnet run --project src/P139.Web
```

(Each line in its own Command Prompt.)

## Tests

```
dotnet test
```

## Not yet folded in

This was built from the GitHub version of P139PacketGenerator (commit 5ed5d4a). The newer single app with the
Sender/Receiver dropdown is still to be rescued from the old PC; anything it does that this app does not will be added then.

## Soak test

The WinForms P139 Telemetry UI's test, in the browser, on the same window layout: Machine Role, Ethernet Network,
Channel Emulator, the Reset / Start Listener / Start Transmitter / Stop Test buttons, Packet Count, Data Traffic with
the status light, Save Log As and Clear Screen. The settings the WinForms window had fixed (simulated link, the share
of corrupted and duplicated packets, the dedup match, the seed) are under **Tools, Options**. Tallies and the frame
list are under **Details** below the window.

1. **PC2**: pick **This is PC2**, set Deduplication, Cache Window and Max Cache Entries, and press **Start Listener**.
   PC2 answers on UDP 13901, page open or not.
2. **PC1**: pick **This is PC1**, check **PC 2 IP** (192.168.50.2), press **Connect** to check PC2 answers, set the
   emulator and **Packet Count**, and press **Start Transmitter**.

For each frame PC1 builds the test packet, adds the emulator's noise, and either drops it (a drop burst) or sends it
(sometimes as 2–3 identical copies). PC2 runs active dedup, then the reference decoder's checks (length, CRC-8, version),
and sends back `PASS`, `FAIL` or `DUP` with the bytes it got and its own count. PC1 compares those bytes with what it
sent and with what it meant to send, so one log line per frame carries both sides:

| Tile | Meaning |
|---|---|
| Passed | PC2 accepted the frame |
| CRC caught | a damaged frame PC2 rejected, as it should |
| Silent corruption | a damaged frame that still passed CRC-8 (expect about 1 in 256 damaged frames) |
| Payload mismatch | a passed frame whose decoded fields differ from what was meant to be sent |
| Lost | PC2 did not answer within 1.5 s (cable, firewall, or PC2 not in answer mode) |
| Dropped / Reacquisitions | the emulator's drop bursts, and the first frame after each one |
| Duplicate bursts / Dedup suppressed | copies sent, and copies PC2's dedup recognised |

**Download full log** gives every frame in the WinForms log's format. Logs are kept in the `logs` folder next to the app.
The **seed** is in the log: enter it again to repeat a run exactly.

**Simulated (no hardware)** runs the same test against a receiver inside the app: no cable, no PC2. It can also make
up RSSI and SNR figures, marked as simulated, to show how a LoRa run will look.

### Dedup key

PC2 can match repeats two ways:

- **Session + time + CRC-8**, as in the delivered harness. Two *different* packets can share this key: the session
  ID is hashed to 16 bits and the CRC is 8 bits, so in the same second they can both match. The test
  `Composite_key_can_mistake_two_different_packets_for_one` shows such a pair (packets 717 and 1353 of a 2,000-packet
  run), which the delivered key drops as a duplicate.
- **All 25 bytes**. Duplicate-burst copies are byte-identical, so this never mistakes one packet for another.

### LoRa

The answer line already carries optional `rssi=` and `snr=` fields, and the page shows RSSI and SNR columns and an
average whenever they are present. A LoRa link only has to fill them in.

## Cloud dashboard (Azure)

A server in the cloud can't reach the cable or a radio on the bench, so the work is split:

- **Nodes** (the PCs) run the tests, as above.
- **Dashboard** (the same app, in the cloud) shows every run the nodes send it, live while it runs, and can run
  simulated tests for a demo. It opens no UDP ports.

### Put the dashboard on Azure App Service

1. Create a Web App: runtime **.NET 10**, Linux or Windows.
2. **Configuration**, **General settings**: **Web sockets On** and **ARR affinity On** (Blazor Server needs both).
3. **Configuration**, **Application settings**:

   | Name | Value |
   |---|---|
   | `P139__Role` | `Dashboard` |
   | `P139__DashboardKey` | a long random string; the PCs send it with each run |
   | `P139__DataFolder` | `/home/data` on Linux (`D:\home\data` on Windows), so runs survive restarts |
   | `Urls` | `http://+:8080` on Linux, so the app listens where App Service expects (not needed on Windows) |

4. Publish from Visual Studio (**Publish**, **Azure**, **App Service**) or from this folder:

   ```
   dotnet publish src/P139.Web -c Release -o publish
   az webapp deploy --resource-group <group> --name <app> --src-path publish --type zip
   ```

   (zip the `publish` folder first if your `az` version needs a zip.)

### Point the PCs at it

In `appsettings.json` on PC1 (or as environment variables `P139__DashboardUrl`, `P139__DashboardKey`):

```json
"DashboardUrl": "https://<app>.azurewebsites.net",
"DashboardKey": "<the same random string>",
"NodeName": "Bench PC1"
```

PC1 then sends each run to the dashboard every second while it runs, and once more when it ends. If the dashboard
can't be reached the test carries on; the page shows why it couldn't send.
