# Implementation Plan — Bug Fixes & Code Audit Improvements

This plan outlines the resolution of critical protocol, concurrency, and reliability issues identified during the code audit of the P2P VPN DHT project.

## User Review Required

> [!IMPORTANT]
> The current replay protection mechanism in `CipherSession` drops ALL out-of-order UDP packets. On real-world networks, UDP packet reordering is normal. Dropping these packets will result in massive virtual packet loss and break performance. We will replace this with a standard 64-packet sliding window replay protection.

> [!WARNING]
> Concurrently assigning virtual IP addresses in `IpPool` is currently not thread-safe. When multiple peers connect at the same time, they could be assigned duplicate virtual IPs, causing network conflicts. We will add a dedicated lock to ensure thread safety.

> [!WARNING]
> File sharing currently appends UDP chunks in their arrival order, causing file corruption if packets arrive out-of-order. Additionally, receiving the `Done` packet prematurely closes the transfer, discarding slower chunks. We will write chunks to their correct offset and finalize only when all expected chunks have arrived.

## Proposed Changes

---

### Cryptography Component

#### [MODIFY] [CipherSession.cs](file:///s:/Work/p2p-vpn-dht/P2pVpnDht/Crypto/CipherSession.cs)
- Implement a 64-packet sliding window replay protection using a `ulong` bitmask.
- Keep track of the highest successfully received sequence number `_recvSeq` and shift the bitmap accordingly for new packets.
- Allow out-of-order packets that fall within the sliding window, provided they have not been received yet.

---

### Virtual IP Allocation

#### [MODIFY] [IpPool.cs](file:///s:/Work/p2p-vpn-dht/P2pVpnDht/Tun/IpPool.cs)
- Introduce a private lock object `_poolLock` in `IpPool`.
- Synchronize all code paths in `AssignIp` that read/write `_nextHostByte` and modify `_assignedIps`.

---

### Features & Services

#### [MODIFY] [FileShareService.cs](file:///s:/Work/p2p-vpn-dht/P2pVpnDht/Features/FileShareService.cs)
- Update `IncomingTransfer` to track `ExpectedChunks`.
- In `HandleChunk`, open the `FileStream` and `Seek` to the exact offset: `(long)chunkIndex * Constants.FileChunkSize` before writing.
- In `HandleChunk` and `HandleDone`, check if `ExpectedChunks` is known and whether `ReceivedChunks >= ExpectedChunks`.
- Extract finalization to a separate helper method `FinalizeTransfer`, which moves the file to the shared directory and cleans up the transfer state.

#### [MODIFY] [ChatService.cs](file:///s:/Work/p2p-vpn-dht/P2pVpnDht/Features/ChatService.cs)
- Add bounds checks in `DeserializeMessage` to ensure that message format fields (length values) do not read beyond the input buffer length, avoiding potential out-of-bounds exceptions.

---

### Transport layer

#### [MODIFY] [UdpTransport.cs](file:///s:/Work/p2p-vpn-dht/P2pVpnDht/Transport/UdpTransport.cs)
- Remove `_recvBuf` renting and cleanup, since it is not used by `UdpClient.ReceiveAsync`.

---

### Tests

#### [MODIFY] [CoreTests.cs](file:///s:/Work/p2p-vpn-dht/tests/P2PVPN.Tests/CoreTests.cs)
- Add `Decrypt_AllowsOutOfOrder` test in `CipherSessionTests`.
- Add `Decrypt_RejectsReplayedWithinSlidingWindow` test in `CipherSessionTests`.
- Add `AssignIp_ThreadSafety` test in `IpPoolTests` to concurrently assign IP addresses and verify uniqueness.
- Add `FileSharing_OutOfOrderChunks` test to verify that file reconstruction is correct.

## Verification Plan

### Automated Tests
- Run `dotnet test` to verify that all existing and new unit and integration tests compile and pass.
