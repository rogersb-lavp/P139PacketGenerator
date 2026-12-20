# P139 Blazor: sender and receiver over a direct cable

One app, run on both PCs. A dropdown at the top sets each PC to **Sender** or **Receiver**.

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
| `src/P139.Protocol` | The P139 encoder, decoder, ACK and movement simulator. No dependencies; use it from any .NET app. |
| `src/P139.Web` | The Blazor Server app. |
| `tests/P139.Tests` | 1,275 tests: the 630 generator vectors encoded and decoded, session hash values, checksum, rejection of bad packets, movement by heading. |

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
```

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
