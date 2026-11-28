# P2P VPN DHT — Engineering Roadmap

**Baseline review:** 2026-11-28  
**Development branch:** `dev`  
**Current stable branch:** `main`

## Implementation status — 2026-11-28

PR #4 completed the first protocol-correctness slice (63/63 xUnit tests). PR #5 completed the per-peer handshake lifecycle work (64/64 xUnit tests). Both changes passed Windows CI with a .NET 8 Release build and React/Vite production build.

### Completed in PR #4
- [x] Add a strict big-endian DHT node-list codec with exact-length validation and IPv4-mapped IPv6 support.
- [x] Sort Kademlia results by the actual XOR distance to the requested target and remove the shared mutable result buffer.
- [x] Frame DHT datagrams with the outer `0x01` discriminator and use a synchronized pending-request lifecycle.
- [x] Add strict PEX encoding/decoding, the outer `0x02` discriminator, bounded records, and NodeID/public-key consistency checks when a key is present.
- [x] Stop publishing loopback as a public endpoint; refresh PEX records when a peer changes endpoint or reveals a validated key.
- [x] Pass exact UDP datagram lengths to handlers.
- [x] Correct AES-GCM buffer sizing and update the 64-packet anti-replay window only after authentication succeeds.
- [x] Add a headless node mode for tests and await startup/background tasks during shutdown.
- [x] Add Windows CI for .NET build/tests and frontend production build; update actions to Node 24-compatible pinned revisions.

### Handshake lifecycle completed in PR #5
- [x] Track pending handshakes per endpoint with a random correlation ID; accept only the matching response.
- [x] Wait for the response with a bounded timeout rather than clearing state immediately after UDP send.
- [x] Select one initiator deterministically using NodeID ordering; reject competing initiations.
- [x] Bind session storage to the discovered DHT NodeID instead of hashing an ephemeral ECDH key as if it were peer identity.
- [x] Cancel pending handshake requests during node shutdown and dispose ephemeral ECDH state.
- [x] Add a three-node test that starts two handshakes concurrently from one initiator.

These changes repair request lifecycle and identity bookkeeping only. They do not authenticate the ephemeral ECDH exchange.

### Network partitioning implemented in PR #6
- [x] Derive a public 32-byte NetworkId from the exact configured network-name bytes.
- [x] Include NetworkId in DHT requests/responses and reject foreign-network packets before routing-table updates.
- [x] Include NetworkId in PEX announcements and reject foreign-network peer records before discovery callbacks.
- [x] Remove unreachable bootstrap placeholders when a foreign-network peer does not answer the scoped PING.
- [x] Add a real UDP-level DHT regression test and PEX codec/manager regression test for cross-network isolation.

NetworkId is a public partition identifier, not authentication. A participant who knows the name can still join or spoof messages. Stable virtual IP assignment and authenticated membership remain open.

### Remaining release blockers
- [ ] Replace the unauthenticated custom ECDH exchange with a reviewed authenticated handshake bound to stable node identity and network membership.
- [ ] Define deterministic, network-scoped virtual IP assignment and enforce source/destination membership before TUN injection.
- [x] Scope DHT/PEX discovery records by a deterministic NetworkId (PR #6).
- [ ] Authenticate network membership and bind DHT/PEX/handshakes to stable identities and network authorization.
- [ ] Replace the current non-compliant STUN and ad-hoc hole-punching code with a complete direct-connectivity candidate/check state machine. Do not add a relay data path.
- [ ] Add independent-client tests that assert remote TUN packet delivery and validate direct connectivity across distinct Internet/NAT topologies.
- [ ] Replace the default public HMAC invite key with high-entropy per-network secrets and authenticated identity binding.
- [ ] Add secure identity persistence/backup without storing private keys in plaintext JSON.

The successful local-network/bootstrap CI result does **not** prove public-Internet NAT traversal or production-ready peer authentication. Keep the release gate below unchanged.
 
## Product goal

Build a private, multi-peer virtual LAN in which peers discover one another through a distributed control plane and carry VPN traffic directly between endpoints over authenticated, encrypted connections.

The data plane is **direct-peer-only**: DHT/rendezvous nodes may exchange discovery metadata, but they must never forward VPN packets. The application must clearly report when a direct path cannot be established rather than presenting discovery or a sent handshake as a live VPN connection.

### A necessary network constraint

A fully direct design cannot guarantee connectivity between every pair of Internet endpoints. Some NAT/firewall combinations, especially address-and-port-dependent mappings and restrictive carrier-grade NATs, prevent UDP hole punching. A relay or a reachable public endpoint is then required for guaranteed connectivity. This project may deliberately omit relaying, but it must describe this as a direct-only connectivity trade-off, not as a problem that DHT can eliminate.

References:
- [RFC 8445 — ICE](https://www.rfc-editor.org/rfc/rfc8445.html)
- [RFC 8489 — STUN](https://www.rfc-editor.org/rfc/rfc8489.html)
- [RFC 8656 — TURN and hole-punching limitations](https://www.rfc-editor.org/rfc/rfc8656.html)
- [Noise Protocol Framework](https://noiseprotocol.org/noise.html)
- [BitTorrent BEP 5 — Mainline DHT](https://www.bittorrent.org/beps/bep_0005.html)

## Baseline review findings

This section preserves the initial static baseline. Resolved findings are marked below; the implementation status above is the current progress record. The latest automated Windows CI result is authoritative for the stated build and test outcome. No real-world public-Internet NAT test is claimed.

### P0 — Core correctness blockers

1. <del>**DHT wire-format mismatch** — the original serializer/parser disagreed on endianness and IPv4 representation.</del> **Resolved in PR #4:** a strict big-endian codec now validates exact lengths and uses IPv4-mapped IPv6 representation.
2. <del>**Incorrect Kademlia nearest-node ordering** — the old code applied XOR twice and sorted a shared mutable buffer.</del> **Resolved in PR #4:** results are sorted by the actual target XOR distance and returned as a stable snapshot.
3. <del>**PEX framing and endianness mismatch** — the original sender omitted the outer message discriminator and did not use a consistent byte order.</del> **Resolved in PR #4:** PEX now emits outer `0x02`, uses a strict big-endian codec, validates peer records, and refreshes changed endpoints.
4. <del>**Handshake lifecycle race** — the original code cleared one global pending-handshake slot immediately after UDP send and allowed simultaneous requests to overwrite one another.</del> **Resolved in PR #5:** pending state is now per endpoint, correlated with a random request ID, bounded by a timeout, cancelled during shutdown, and protected by a deterministic initiator rule.
5. **Virtual IP assignments are not shared** — `IpPool` starts from a random host byte and assigns addresses in local discovery order. Independent nodes do not derive the same peer-to-IP mapping, so a peer's advertised virtual address may not match the receiving node's routing table.
6. **Network membership is not enforced by discovery** — DHT/PEX records are not scoped or authenticated by a network identifier. `NetworkName` currently affects local subnet selection, but does not establish a secure membership boundary.

### P0 — Direct connectivity blockers

1. **STUN request type is wrong** — the code sends `0x0101`, which RFC 8489 defines as a Binding Success Response; a Binding Request is `0x0001`. The request also declares an attribute length despite not appending an attribute.
2. **XOR-MAPPED-ADDRESS port decoding is wrong** — RFC 8489 XORs the mapped port with the most significant 16 bits of the magic cookie; the current code uses the low 16 bits.
3. **Socket/mapping mismatch** — STUN and hole-punch traffic use a separate `UdpClient` from the VPN's `UdpTransport`. A mapping learned on one socket cannot safely be assumed to describe the other socket.
4. **Peer candidate exchange is incomplete** — the hole-punch call passes this node's external endpoint as the remote external candidate. The peer's public and local candidates are not exchanged as a complete candidate set, and there is no systematic connectivity-check state machine.

### P0 — Security blockers

1. **The class named `NoiseHandshake` is not a Noise protocol implementation.** It exchanges unauthenticated ephemeral P-256 public keys. It does not prove that the key belongs to the advertised NodeId, so encryption alone does not prevent man-in-the-middle attacks.
2. **Peer/network authorization is missing.** A successfully established encrypted session must not by itself grant membership or permission to inject arbitrary IP packets into a virtual network.
3. <del>**Replay-window state was updated before AEAD authentication succeeded** in `CipherSession.Decrypt`.</del> **Resolved in PR #4:** replay state is committed only after AES-GCM authentication succeeds.
4. **Invite-file authentication is forgeable by default.** The default HMAC key is a public application-name string, not a per-network secret. Invites need a high-entropy secret and authenticated peer identity.
5. **Identity persistence is intentionally disabled in JSON config.** This avoids writing a plaintext private key, but means identity continuity requires an explicit secure keystore or user-managed backup/import flow.

### Test and delivery gaps

- The test project targets `net8.0-windows`; the application uses WPF and Wintun, so the current solution is Windows-oriented. Headless construction avoids loading Wintun in protocol tests, but this does not change the supported application platform.
- <del>No `.github/workflows` CI workflow was found in the repository tree.</del> **Resolved in PR #3/#4:** Windows CI now restores/builds .NET, runs tests, and builds the React/Vite frontend.
- Several integration tests do not assert delivery to the second peer. For example, the chat test checks the sender's local history, and the VPN round-trip test does not assert that the receiver's TUN adapter received the decrypted packet.
- The previous audit report in `.gigacode_vsc/reports` marks the network/security stack as passing, but its conclusions are not supported by the current source paths described above. It should not be treated as release evidence.

## Target architecture

### 1. Identity and network membership
- Stable node identity derived from a long-lived signing key; store the private key in a platform secure store (Windows DPAPI/Credential Manager first), with explicit export/backup.
- Each private network has a random high-entropy network ID and membership secret. Do not use a human-readable network name as an authorization secret.
- Authenticate the peer's identity and network membership during a reviewed handshake. Prefer a maintained Noise implementation and a standard handshake pattern; do not extend the current custom handshake as if it were Noise.
- Bind protocol version, network ID, identities, session ID, and packet metadata into authenticated transcript/AAD.

### 2. Discovery and rendezvous (control plane only)
- Support several independent entry paths: LAN broadcast, QR/file invite, manually supplied peer endpoint, and an optional distributed DHT.
- Scope all network discovery records by a cryptographically derived network key; validate signatures, TTL, address family, and size limits.
- Treat bootstrap peers as replaceable rendezvous nodes, never as data relays. A DHT still needs an initial entry point; an invite, a known peer, or a seed list supplies that first contact.
- Evaluate BitTorrent Mainline DHT/BEP 5 as an optional shared rendezvous transport, not as a dependency for encrypted data traffic. Account for public-DHT privacy, abuse, and filtering.

### 3. Direct path establishment
- Use one UDP socket for the VPN transport and the reflexive mapping used for connectivity checks.
- Gather local, IPv6, server-reflexive (STUN), and peer-reflexive candidates.
- Exchange candidate sets and perform authenticated, timed connectivity checks with simultaneous UDP hole punching.
- Select and monitor a proven working path; detect mapping changes and reconnect.
- No TURN fallback is required by the product goal. When direct checks fail, show a clear `Direct path unavailable` diagnostic with actionable causes.

### 4. Data plane and addressing
- Keep the data plane peer-to-peer and encrypted end-to-end.
- Replace independent random /24 allocation with deterministic, network-scoped addressing. Prefer IPv6 ULA for the core overlay; add stable IPv4 allocation with collision detection if IPv4 compatibility is required.
- Separate `Discovered`, `Reachable`, `Authenticated`, and `TunnelReady` states. UI peer count must not conflate DHT records with usable VPN peers.
- Validate source/destination addresses and membership before writing decrypted packets to TUN.

## Delivery sequence

### Phase 0 — Make the current implementation observable
- Add Windows CI: restore, build, unit tests, integration tests, static analysis, and publish smoke test.
- Add a protocol-codec test suite with golden byte vectors and malformed-packet fuzz/property tests.
- Add deterministic two-node tests that assert remote receipt, not just local send counters.

### Phase 1 — Restore protocol correctness
- Fix and test DHT distance ordering, routing-table concurrency, wire encoding, endpoint parsing, and transaction correlation.
- Fix PEX framing, endian handling, peer-record validation, and network scoping.
- Replace the single pending-handshake field with per-peer handshake state and explicit timeouts/cancellation.
- Define deterministic virtual addressing and verify identical mappings independently on every peer.

### Phase 2 — Secure membership and sessions
- Adopt authenticated identities and a reviewed handshake.
- Fix replay-window mutation ordering; test forged tags, duplicate packets, reordering, sequence exhaustion, and rekey behavior.
- Redesign invite generation/verification around network secrets and identity fingerprints.
- Add adversarial tests for spoofed DHT/PEX records and cross-network access.

### Phase 3 — Real direct connectivity
- Implement RFC-compliant STUN parsing/transaction validation and candidate gathering on the transport socket.
- Implement candidate exchange and synchronized connectivity checks; add IPv4/IPv6, LAN, public-IP, port-forwarded, symmetric-NAT, and CGNAT test scenarios.
- Add connection diagnostics and quality metrics. Document direct-connect success rates rather than promising universal reachability.

### Phase 4 — Productization
- Keep the first supported release Windows-first, but separate platform-independent core logic from Wintun/UI adapters.
- Preserve a headless CLI for troubleshooting and automated tests.
- Make the UI reflect actual peer/tunnel states and expose copyable diagnostics.
- Consider Linux/macOS adapters only after the network core and protocol are stable.

## Release gate

A release must not be called a working VPN until two independently installed clients on different Internet connections can:
1. discover one another through a supported bootstrap path;
2. authenticate the intended peer and reject an impostor;
3. establish a proven direct path without relaying packets;
4. receive and route real bidirectional IP traffic over the virtual interfaces;
5. recover after endpoint changes, packet loss, and process restart without silently changing identity;
6. pass the automated protocol, security, and regression suites.

## Repository workflow

- Keep `main` release-ready and `dev` as the permanent integration branch.
- Use short-lived feature branches only when useful; merge completed work into `dev` after checks.
- Promote `dev` to `main` only after the release gate passes.
