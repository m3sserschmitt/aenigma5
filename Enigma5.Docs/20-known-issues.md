# 20. Known issues and technical debt

**Abstract.** This chapter collects the open problems, limitations and planned improvements that
the other chapters mention. Each entry states what the matter is, what it causes, and what could be
done about it, and points to the chapter with the details. The entries are grouped by kind: defects
in the code, limits of the protocol, limits in operation, and code that is no longer needed. The
chapter is a working list for contributors. Limits that belong to the design itself, such as the
missing protection against traffic analysis, are described in Chapter 19 and are not repeated here.

## 20.1 How to read this chapter

Every entry has an identifier, so that it can be named in discussions and commits. The letter
shows the group: `D` for defects, `P` for protocol limits, `O` for operation, `T` for technical
debt and `C` for work that must be done in the client. The entries describe the code at the time
of writing. An entry should be removed when the matter is settled, and its number is not used
again; this is why the numbers have gaps.

## 20.2 Defects

**Table 20.1:** Defects in the code.

| ID | Matter | Effect | Possible change | Chapter |
|---|---|---|---|---|
| D3 | A file and its record are stored and deleted in two steps. A failed write is undone, but two cases remain: the node stops between the steps of an upload, or a file cannot be deleted after its record was removed. | In the first case a record, perhaps with part of a file, stays until the cleanup job removes it. In the second case a file stays on disk without a record. | Let the cleanup job also delete files in the upload directory that have no record. | 13 |
| D12 | A closed connection vector can be started again by a run that was asked for before its removal. | Since 5.1.0 the effects are contained by three rules (Section 11.6.2), but runs and retries still come in pairs after such a case. | Let a run replace a vector whose connection has closed instead of starting it again. | 11 |
| D13 | A request to a peer's onion service that cannot be reached may end only at the bridge's time limit of 90 seconds, and the bridge does nothing else in that time. | After a break, a peer on Tor can stay disconnected for several minutes. | A shorter limit for the first request of a connection. | 11 |

## 20.3 Limits of the protocol

**Table 20.2:** Limits of the protocol and planned improvements.

| ID | Matter | Effect | Possible change | Chapter |
|---|---|---|---|---|
| P1 | The check for a `uuid` that is already stored looks at all messages, whatever their destination. | A caller that reuses a `uuid` of another message has its own message dropped, while the call reports success. | Limit the check to messages for the same destination. | 9 |
| P2 | The check works only while the earlier copy is stored. A confirmed message keeps its `uuid` for `SentMessageRetentionPeriod`, 14 days by default. | A copy that arrives later than that is stored again. The recipient must recognize it by its `uuid`. Delivery queues and the bridge confirm by `uuid` what the other node has taken, so after a lost answer they repeat at most the pages in flight (Chapters 9, 11). | Keep only the `uuid` of a confirmed message, not its destination and times. | 9 |
| P3 | A `RouteMessage` call with several payloads has no `uuid` values from the caller. | If a client repeats such a call after a lost answer, all its messages are stored twice. | Clients send several messages with `RouteMessage2`, with one `uuid` per message (C5). | 9 |
| P4 | A message keeps the same `uuid` on its whole path. | Nodes that work together can recognize the message (Chapter 19). | Use a new `uuid` for each hop, and keep the mapping only on the node. | 9, 19 |
| P5 | Calls from the node to a client always count as delivered. The node does not wait for an answer; it waits only for neighbor nodes (Chapter 9). | A message that is lost on the way stays pending and reaches the client with its next `Pull2`. | Accepted for now. | 7, 9 |
| P6 | Sign-in fails with one general error, whatever the reason, once the request is well formed. | Clients cannot tell a wrong signature from an expired challenge. This is intended, so that the answer gives nothing away. | None planned. | 8 |
| P7 | Any party that keeps a signed-in connection open and sends a vertex can become a neighbor of a node. | The map can list an entry that is not a real relay. | A rule that tells relays from clients, for example a list of accepted peers. | 10 |
| P8 | There is no limit on the number of messages stored for one address. | Storage can be filled by a caller, within the retention period. | A limit per destination. | 9, 19 |
| P9 | The size of an onion shows how many layers are left. | See Chapter 19. | Padding to a common size. | 5, 19 |
| P10 | Key wrapping and signatures use PKCS#1 v1.5 padding. | See Chapter 19. | OAEP and PSS, in a new version of the native library and of the protocol. | 5, 19 |
| P11 | The highest `Id` pulled on a connection is kept for the connection, not for the address it was pulled under, and signing in again does not reset it. `Id` values are shared by all addresses. | A connection that pulls as one address, signs in on the same connection as another address and confirms, confirms that address's messages up to the first address's highest `Id`, also those it never pulled; they lose their content at once. Only addresses whose keys the caller holds are affected, and only a client that changes its address on one connection does this. | Keep the value together with the address it was pulled under, and use it only for that address. | 9, 19 |
| P12 | Confirmation has only an upper bound, the highest `Id` pulled on the connection. Every pending message of the address up to it is confirmed, also one that was never returned on the connection. | A client that pulls with a larger `infId` than the last `Id` it received, and then confirms, loses the messages it skipped: they lose their content at once. Only the caller's own address is affected. | Confirm only the `Id` values actually returned on the connection, or a range with a lower bound. | 9, 19 |

## 20.4 Operation

**Table 20.3:** Limits in operation.

| ID | Matter | Effect | Possible change | Chapter |
|---|---|---|---|---|
| O1 | The dashboard has no sign-in. | It is protected only by who can reach the control endpoint. | A sign-in for the dashboard. | 14, 16 |
| O2 | Static files and HTTP methods that a rule does not list are never blocked by a blacklist. | Operators may expect a rule to cover more than it does. | Documented in Chapter 14. | 14 |
| O3 | A file given with `--config` overrides command-line arguments. | Surprising for operators who expect the usual order. | Documented in Chapters 4 and 15. | 15 |
| O4 | After a change of `Hostname` or `OnionService` while the node runs, the node's vertex keeps the old value until it is signed again. | Different places report different hostnames for a while. | Restart the node after such a change. | 15 |
| O5 | The node offers plain HTTP only and has no rate limits. | TLS and limits must be provided in front of the node. | Documented in Chapter 19. | 19 |
| O6 | The development configuration uses the `Debug` log limit. | The log holds routing data and the keys of callers. | Use the `Warning` limit outside development. | 18 |
| O7 | A dashboard page that was open during a restart of the node must be loaded again; the log gets one antiforgery error. | A page that seems to work but does not react. | Keep the keys that protect the page's form data across restarts. | 16 |
| O8 | A list in `/etc/aenigma/appsettings.json` is combined with the default list by position, not replaced. | An own `HttpBlacklists` list can replace a default rule at the same position without a message. | Documented in Appendix A; check the rules after such a change. | 14, A |
| O9 | If two nodes add each other as peers, each hub holds two connections for the same address and only one stays signed in. | One of the two vectors is closed and built again at every five-minute run, with error events; messages are still delivered. | Add a peer on one of the two nodes only. | 11 |
| O10 | A peer that stops without closing its connection is noticed only after the connection times out. A node with a connected peer also takes longer to stop. | The dashboard and the map are behind for that time. | Not examined yet. | 11, 16 |
| O11 | The upgrade to 5.1.0 finds the operator's own settings by comparing the old settings file with the defaults of the installed version. If the old version was removed (without purge) before 5.1.0 is installed, those defaults are gone. | The full old file is kept, with a warning. It pins every setting, among them the old log level, so later changes of the defaults do not reach the node. | Compare with the new defaults when the old ones are missing. Until then, reduce the file by hand to the settings that were changed. | A |
| O12 | `aenigma-tor-auth` leaves the private part of a client key in the `authorized_clients` folder of the onion service, next to the public part. | A copy of the client's secret stays on the node, where Tor does not need it. | Hand the private part to the operator and delete it from the node. | A |
| O14 | Nodes of 6.0.0 and nodes of earlier versions do not work together as peers. A 6.0.0 bridge calls `RouteMessage2`, and `Cleanup2` with `uuids`, and a 6.0.0 node gives its neighbors pages with `RouteMessage2`; earlier versions have no `RouteMessage2`, and they ignore the `uuids` of `Cleanup2`, so they would also confirm messages that were refused. | Messages between such peers are not moved, or a refused message is confirmed and lost. | Update all nodes of a network together. | 9, 11 |

## 20.5 Technical debt

**Table 20.4:** Code and dependencies that need attention.

| ID | Matter | Possible change | Chapter |
|---|---|---|---|
| T1 | The Azure key source (`AzureClient`, `AzureKeysReader`, `AzurePassphraseReader`, the settings `AzureVaultUrl` and `PassphrasePath`) is only partly implemented. | Planned to be removed. | 6 |
| T2 | Code of the node that only the tests use: `IEnvelopeSealer` with `Seal` and `Factory.CreateSealer`, the factories that take a key instead of a key file (`CreateSigner`, `CreateUnsealer`) and the envelope `Unseal`; `SignatureRequestDto`; `GetPrivateKeyAsync` and the blocking `ReadPrivateKey` and `ReadPublicKey` of the key reader; the views `Authenticated` and `Pending` of `SessionManager`, and the set of signed-in connections behind the first. | Kept on purpose, as long as the tests use them. | 5, 6, 8, 21 |
| T7 | Some parts have no automated test and are checked by hand: connections through Tor, the Debian package with its upgrade and its systemd unit, and the dashboard in a browser. The connection vectors of the bridge, the start-up code and the dashboard components are run only by the integration tests, whose nodes are separate processes, so a coverage report shows them as not covered. | Accepted for now; Section 21.4 lists the manual checks. | 21 |
| T6 | The hub methods `Pull`, `Cleanup` and `RouteMessage` are deprecated. | Remove them when all clients use `Pull2`, `Cleanup2` and `RouteMessage2`. The network bridge no longer uses them. | 7, 9 |

## 20.6 Work in the client

The Android app is the only client at present. Five points on its side follow from changes in
the node.

**Table 20.5:** Follow-up work in the client.

| ID | Matter | Chapter |
|---|---|---|
| C1 | Confirm messages with `Cleanup2` and the `Id` of the last message of a page, instead of `Cleanup`. | 9 |
| C2 | Accept hub messages of up to 364,544 bytes (356 KiB), the node's own limit: a `Pull2` or `Pull` response holds at most 20 messages and stays below it. | 9, 15 |
| C3 | Send no `uuid` with a call that has several payloads; such calls are rejected. | 9 |
| C4 | Send every public key as a single PEM block with the label `PUBLIC KEY`, for an RSA key of 2,048 to 4,096 bits, in standard encoding. Any other form is refused. | 5 |
| C5 | Send messages with `RouteMessage2`, with a `uuid` for every message, so that a call repeated after a lost answer does not store the messages twice (P3), and the answer tells which messages were taken. | 9 |

## 20.7 Summary

Three defects remain open: a file left over when the node stops during an upload or cannot delete
it, a closed connection vector that can be started again, and a long wait for a peer on Tor that
cannot be reached. In operation, a dashboard page must be loaded again after
a restart of the node, lists in the settings are combined by position, two nodes should not add
each other as peers, all nodes of a network must be updated to 6.0.0 together, and a settings file
from a version that was removed before the upgrade must be reduced by hand. The limits of the protocol concern the `uuid` of a
message, which is checked too broadly, kept too briefly and the same on the whole path, and the lack
of limits per address. The technical debt consists of the unfinished Azure key source, code of
the node that only the tests use, the deprecated `Pull`, `Cleanup` and `RouteMessage`, and the
parts that are still checked by hand.
