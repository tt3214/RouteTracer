# Route Tracer: testing record

Only results that were actually observed are recorded here. Real hop addresses are never recorded.

## Environment
| | |
|---|---|
| OS | Windows 11 Home 26H2 (build 26300) |
| Hardware | Laptop on wired Ethernet |
| Date | 2026-12-20 |

## Automated tests
`cd tests; dotnet run -c Release -- --live`: 63 passed, 0 failed (60 unit tests, 3 live).
- Input clean-up: URLs, ports, user info, trailing dot, IPv4, IPv6 in brackets, internationalised names, and every kind of rejected input.
- Trace runner with a fake prober: destination reached early, silent middle hops, lost probes, all-silent tail, no answers at all, hop limit, router reports unreachable, probe errors, cancel before and during a trace.
- Summary wording: reached, stops, nothing answers, unreachable, hop limit, stopped, silent-hop ranges, biggest jump (including across silent hops and on hop 1), report text.
- Sample traces use documentation addresses only.
- Live: 127.0.0.1 reached in 1 hop; a public host returned a trace of 26 hops (21 answered), about 5 s; cancelling a live trace of an unroutable address ended it with outcome Cancelled in 1.9 s.

## Manual checks (release exe)
- [x] Entered the default host and pressed Trace on this PC: hops appeared while it ran, Stop was enabled, Trace was disabled, then the status showed "Reached ... in 26 hops, 57 ms" and Copy results became enabled.
- [x] Stop pressed during a live trace: the trace ended, the status said "Stopped after N hops", Trace was enabled again.
- [x] A pasted web address with a path and query string was reduced to the host name and traced.
- [x] Input with a space showed "A website name cannot contain spaces." and sent nothing.
- [x] Copy results put 34 lines on the clipboard: one row per hop plus the summary.
- [x] Both sample traces rendered in light and dark mode without clipped text (the hop list shows 12 rows without scrolling).
- [x] Windows Defender scan of the release exe found no threats.

## Not yet tested
- [ ] A network with no internet, or a name that does not exist (error text seen in code and unit tests only, not on screen).
- [ ] IPv6 destinations on a real IPv6 network.
- [ ] A corporate network with a firewall or proxy that blocks ICMP.
- [ ] A trace to a destination that ignores ping (the "route stops" summary on a real network).
- [ ] Screen reader use. The hop list is owner drawn and its rows were not seen by Windows UI Automation in the test, so it is probably not announced.
- [ ] Windows 10.
- [ ] High DPI (150 % and above).
