# Route Tracer

A friendly graphical traceroute. Type a website or IP address and see every hop between this PC and
the destination as it is found, with a plain-English summary. Part of Windows Utility Hub.
One small `.exe`, no installer, no administrator rights.

## How it works
Route Tracer sends small echo requests (pings) with a limited "time to live" (TTL), starting at 1.
Each router that drops one replies "TTL expired", which reveals its address. Raising the TTL one step
at a time walks the whole route. This uses `System.Net.NetworkInformation.Ping` with
`PingOptions(ttl, dontFragment: true)`, so no raw sockets and no administrator rights are needed.

| Setting | Value |
|---|---|
| Probes per hop | 3, sent together |
| Timeout per probe | 1000 ms |
| Maximum hops | 30 |
| Gives up after | 6 silent hops in a row |
| Host names | Reverse DNS in the background, 2 s limit per router |

## What you see
- A list of hops: number, address, host name, the three times, and a bar scaled to the average delay.
- A summary: reached (with hop count and time), route stops, destination unreachable, or hop limit.
- Silent hops explained ("Hops 4-5 do not answer, which is normal for some routers").
- The hop where the delay grows most (20 ms or more) in a different colour.
- **Copy results** puts the list and summary on the clipboard as plain text.

Input is cleaned up: `https://www.example.com/page?x=1` becomes `www.example.com`; ports, user names,
trailing dots and `[ipv6]` brackets are removed. Anything that is not a host name or IP address is refused.

## Privacy
The only traffic is the pings towards the address you enter, a DNS lookup for that name, and reverse DNS
lookups for the routers found. Nothing is stored or sent anywhere else. No telemetry.
Real traces show your router and your internet provider's equipment, and the copied text includes those
addresses, so check it before sharing.

## Code layout
| Folder | Purpose |
|---|---|
| `source/Core` | Input clean-up, hop collection, summary wording, biggest-jump detection, sample trace. No network code, fully unit tested with a fake prober. |
| `source/Net` | `PingProber` (ping with TTL) and reverse DNS. |
| `source/UI` | Window and the owner-drawn hop list. |

## Build and test
```powershell
cd source; dotnet build -c Release                  # bin\Release\net48\RouteTracer.exe
cd ..\tests; dotnet run -c Release                  # unit tests
dotnet run -c Release -- --live                     # also traces 127.0.0.1 and a public host (prints counts only)
```
Shared UI code: `shared` (imported through `Utility.props`).

## Screenshots
Website screenshots use made-up data, so they never show a real network:
`WUH_SAMPLE=1` (reaches the destination) or `WUH_SAMPLE=stalled` (route stops after hop 6).
The addresses are documentation ranges (`192.168.1.1`, `203.0.113.x`, `198.51.100.x`, `192.0.2.x`).
Sample mode runs a trace by itself. Without the variable the app always traces for real, and only
when you select Trace.

## Download and verify
- Download `RouteTracer.exe` and `SHA256.txt` from the [latest release](https://github.com/tt3214/RouteTracer/releases/latest).
- Check the file before running it: `(Get-FileHash .\RouteTracer.exe -Algorithm SHA256).Hash` must equal the value in `SHA256.txt`.
- Or build it yourself from this source with the .NET SDK: `dotnet build source -c Release`, and run the tests with `dotnet run -c Release --project tests`.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run.

## Repository layout
- `source/`: the app. `tests/`: dependency-free test runner. `docs/`: testing notes. `assets/`: icon and screenshots.
- `shared/`: the window, theme and button code that every NeatExe tool compiles into its exe (an identical copy is in each tool's repository).

## More free Windows tools
Part of **[NeatExe](https://neatexe.com)**, a collection of free, portable Windows tools. See the [full list of tools](https://github.com/tt3214/windows-utility-hub), each open source with checksummed releases.

Tool page with download and checksum: https://neatexe.com/tools/route-tracer

## Licence
[MIT](LICENSE).
