# Commitments for the sealed list

The keeper holds the sealed list and the salt. Each line is SHA-256 over the salt as hex text, one
newline, then the bytes of the sealed JSON file. The list and the salt are published with the final
result, so anyone can check that the list did not change.

| Date | Covers | Sealed projects | SHA-256 |
|---|---|---|---|
| 24 December 2026 | wave 1 | 75 | `14cc4a56d5d3b34253319d1bb1b0b6f760020b7e1b51c8b821a7a9fe52ae2e76` |
