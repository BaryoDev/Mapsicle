# Commitments for the sealed list

The keeper holds the sealed list and the salt. Each line is SHA-256 over the salt as hex text, one
newline, then the bytes of the sealed JSON file. The list and the salt are published with the final
result, so anyone can check that the list did not change.

| Date | Covers | Sealed projects | SHA-256 |
|---|---|---|---|
| 24 December 2026 | wave 1 | 75 | `14cc4a56d5d3b34253319d1bb1b0b6f760020b7e1b51c8b821a7a9fe52ae2e76` |
| 24 December 2026 | full list, wave 1 included | 873 | `ad5cfb7105461bb641a60cd163c93254bbd1cc13cbe4eb5613b0421198df6f67` |

## The frame

2,620 projects: 1,747 open and 873 sealed. 10,321 repositories were checked and 7,701 rejected, each
counted once at the first rule item it failed: no AutoMapper version from 9.0.0 to below 15.0.0 that
could be resolved 2,099, no test project 5,457, only old test targets 34, AutoMapper itself or an
extension 3, 300 MB or more 64, more than two per owner 44.

An `MSTest.Sdk` project with no explicit `Microsoft.NET.Test.Sdk` reference was not recognised as a
test project. Windows-only targets such as `net7.0-windows` are in the frame and will mostly be not
usable on Linux.
