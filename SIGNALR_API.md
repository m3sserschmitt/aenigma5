## Aenigma Real-Time API Reference (SignalR)

**Connection Endpoint:** `http://localhost:8080/OnionRouting`

This document describes the real-time hub interface exposed by Enigma5.App for sign-in,
message delivery, and network graph updates.

---

### Table of Contents

- [Connecting](#connecting)
- [Access Control](#access-control)
- [Session](#session)
- [Messages](#messages)
- [Network Graph](#network-graph)
- [Server-to-Client Messages](#server-to-client-messages)
- [Data Models](#data-models)

---

### Connecting

| | |
|---|---|
| Reconnect support | No stateful reconnect: a client that reconnects gets a new connection and must sign in again |
| Keep-alive interval | 20 seconds |
| Timeout | 90 seconds of silence from either side |
| Handshake timeout | 15 seconds |
| Reconnect backoff (used by the node's own bridge) | 2s → 4s → 8s → 16s |
| Maximum incoming message size | 364,544 bytes (356 KiB); a larger message makes the server close the connection with an error (sign in again on a new connection) |

---

### Access Control

The server can be reached on more than one network listener at once, and specific actions
can be disabled per listener via the `HubBlacklists` configuration section.

**Current configuration:**
```json
"HubBlacklists": [
  {
    "Endpoint": "http://127.0.0.1:8080",
    "Items": [
      {
        "Methods": [
          "TriggerBroadcast"
        ]
      }
    ]
  }
]
```

**How it's evaluated:**
- No `HubBlacklists` entries at all → every action is allowed on every listener.
- Each entry's `Endpoint` is matched against the listener a connection actually came in on.
An `Endpoint` of `0.0.0.0` or `[::]` matches any listener sharing that port, regardless of address.
- A connection on a listener with no matching entry is unrestricted.
- A connection on a listener with matching entries is blocked only from the specific
actions listed under the `Items[].Methods` of every matching entry (case-insensitive) —
everything else on that listener remains available.
- If the server can't determine which listener a connection came in on, the action is
refused as a safety fallback, independent of any entry actually matching.

**On rejection:** the response is the same `Internal error` message used for unrelated
failures — there's no distinct "blocked by a restriction" message.

**Current effect:** on `127.0.0.1:8080`, only `TriggerBroadcast` is blocked; every other
action remains callable there.

---

### Session

### `GenerateToken`

Issues a random one-time challenge tied to the connection, to be signed and returned via
`Authenticate`.

**Request Payload** — none

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns a base64-encoded challenge of 64 cryptographically random bytes |
| Failure | `Failed to generate authentication Nonce due to internal errors.` |
| Failure | `Internal error` |

**Notes:**
- Requesting a new challenge clears any sign-in progress the connection already had, and signs
  the connection out if it was signed in: from then on it receives no live deliveries until it
  signs in again.
- A challenge is single-use: every `Authenticate` call consumes it, whether it succeeds or
  fails. Request a new challenge before each sign-in attempt.

---

### `Authenticate`

Completes sign-in by verifying a signed challenge against a public key.

**Request Payload** — [`AuthenticationRequestDto`](#authenticationrequestdto)

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns `true` |
| Failure | `Invalid data provided for method invocation.` (missing or `null` request) |
| Failure | `Authentications Nonce signature could not be verified.` |
| Failure | `One or more required properties not provided.` |
| Failure | `One or more properties not in correct format.` |
| Failure | `Internal error` |

`Authentications Nonce signature could not be verified.` is returned for every rejected sign-in
of a well-formed request, whatever the reason, including when no challenge is pending (none was
requested, or it was already consumed by an earlier attempt). The other messages report a request
that is missing, incomplete or malformed.

**Notes:**
- On success, the connection remains signed in as that identity for as long as it stays open.
  The identity's address is the SHA-256 hash of the public key.
- If another connection later signs in with the same identity, messages are delivered to the
  most recent connection.
- The `X-Impersonate-Service` connection header is reserved for the node's own network bridge.
  It is honored only when the signing key is the node's own key, and is ignored otherwise.

---

### `GetLocalVertex`

Returns this server's own entry in the network graph.

**Request Payload** — none

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns a [`VertexDto`](#vertexdto) |
| Failure | `Internal error` |

---

### Messages

### `Pull` — Deprecated

> Use `Pull2` instead. Will be removed in a future version.

Retrieves up to 20 pending messages for the signed-in identity, ordered by `id`, the same page
size as `Pull2`. Requires sign-in. Messages beyond the first 20 stay pending and are returned by
later calls, once the earlier ones are confirmed with `Cleanup`.

**Request Payload** — none

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns an array of [`PendingMessageDto`](#pendingmessagedto) |
| Failure | `Internal error` |
| Failure | `Authentication required` |

---

### `Pull2`

Retrieves a page of up to 20 pending messages for the signed-in identity, ordered by `id`.
Requires sign-in.

To page through all pending messages, start with `infId` set to `null`, then pass the `id` of the
last message received until an empty page is returned. Pulling does not mark messages as
delivered; call [`Cleanup2`](#cleanup2) with the `id` of the last message received for that.

On the connection of a graph neighbor (another node's bridge), `Pull2` and `Pull` return only
messages older than any that the node still has queued or in flight for that connection, so that
a message is normally not sent twice. A message can still arrive twice in a few cases, for example
when a delivery is answered after the node stopped waiting for it; recognize repeats by `uuid`.

**Request Payload** — [`PullRequestDto`](#pullrequestdto)

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns an array of [`PendingMessageDto`](#pendingmessagedto) |
| Failure | `Invalid data provided for method invocation.` (missing or `null` request) |
| Failure | `One or more properties have invalid values.` (negative `infId`) |
| Failure | `Internal error` |
| Failure | `Authentication required` |

---

### `Cleanup` — Deprecated

> Use `Cleanup2` instead. Will be removed in a future version.

Marks the signed-in identity's pending messages as delivered, up to the highest message `id`
that `Pull` or `Pull2` has returned **on the same connection**. Messages with a higher `id`,
including messages that arrived after the last pull, stay pending. The limit is only an upper
bound: pending messages with a lower `id` are marked too, even those that were skipped by pulling
with a larger `infId`. If nothing has been pulled on this connection, nothing is marked. Requires
sign-in.

**Request Payload** — none

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns `true` |
| Failure | `Internal error` |
| Failure | `Authentication required` |

---

### `Cleanup2`

Marks the signed-in identity's pending messages with an `id` up to and including `supId` as
delivered. Pass the `id` of the last message received from `Pull2`. Requires sign-in.

With `uuids`, only the messages up to `supId` that have one of these `uuid` values are marked; the
others stay pending. The node's bridge uses this to confirm only the messages the other node has
taken.

`supId` is capped at the highest message `id` that `Pull` or `Pull2` has returned on the same
connection, so messages with a higher `id` are never marked, even if a larger `supId` is sent. The
cap is only an upper bound: without `uuids`, every pending message up to it is marked, also one that
was skipped by pulling with a larger `infId`. If nothing has been pulled on this connection,
nothing is marked.

**Request Payload** — [`CleanupRequestDto`](#cleanuprequestdto)

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns `true` |
| Failure | `Invalid data provided for method invocation.` (missing or `null` request) |
| Failure | `One or more required properties not provided.` (missing `supId`) |
| Failure | `One or more properties have invalid values.` (negative `supId`, or `uuids` empty or with more than 20 items) |
| Failure | `One or more properties not in correct format.` (a `uuid` that is not a GUID) |
| Failure | `The same uuid was given for more than one message.` |
| Failure | `Internal error` |
| Failure | `Authentication required` |

---

### `RouteMessage2`

Forwards up to 20 encrypted messages toward their destination, each with its own `uuid`, and
answers for each message whether it was taken. Requires sign-in. Use it instead of `RouteMessage`.

**Request Payload** — [`RoutingRequest2Dto`](#routingrequest2dto)

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns an array of [`RoutingResultDto`](#routingresultdto), one per message, in the order of the request |
| Failure | `Invalid data provided for method invocation.` |
| Failure | `One or more required properties not provided.` (no `messages`, or a message without `payload`) |
| Failure | `Too many payloads for one request.` |
| Failure | `One or more payloads exceed the maximum onion size.` |
| Failure | `One or more properties not in correct format.` (a payload that is not base64, or a `uuid` that is not a GUID) |
| Failure | `The same uuid was given for more than one message.` |
| Failure | `Relays must give the uuid of every message.` |
| Failure | `Failed to route or store message.` |
| Failure | `Authentication required` |

**Notes:**
- Each message is decrypted one layer and stored for its next address. A message counts as taken
  (`success: true`) when the node has stored it, or had already stored a message with the same
  `uuid`; so a call repeated after a lost answer stores nothing twice. A message whose onion cannot
  be decrypted is answered with `success: false`, and the others are still processed.
- A message without `uuid` gets a new one from the node, returned in its result. Give a `uuid` for
  every message if the call may be repeated.
- If the next address is connected, the message is also queued for delivery to it (see
  [Server-to-Client Messages](#server-to-client-messages)); otherwise it waits for `Pull2`.
- A caller whose address is a graph neighbor of the node (another relay) must give the `uuid` of
  every message.

---

### `RouteMessage` — Deprecated

> Use `RouteMessage2` instead. Will be removed in a future version.

Forwards one or more encrypted message payloads toward their destination. Requires sign-in.

**Request Payload** — [`RoutingRequestDto`](#routingrequestdto)

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns `true` |
| Failure | `Failed to route or store message.` |
| Failure | `Could not parse onion.` |
| Failure | `Invalid data provided for method invocation.` |
| Failure | `One or more required properties not provided.` |
| Failure | `Too many payloads for one request.` |
| Failure | `One or more payloads exceed the maximum onion size.` |
| Failure | `One or more properties not in correct format.` (includes a `uuid` that is not a GUID) |
| Failure | `A uuid can only be provided with a single payload.` |
| Failure | `Relays must route one message per request, with its uuid.` |
| Failure | `Authentication required` |

**Notes:**
- A single request can batch up to 20 payloads; each is decrypted one layer and routed
  independently — one failing doesn't stop the rest, but the call then reports failure, and the
  caller cannot tell which payloads were stored. If the next address is connected, the message is
  also queued for delivery to it; otherwise it's saved only, for later retrieval via `Pull2`.
- `uuid` tracks one message and lets nodes recognize a message they have already received. It may
  only be sent with exactly one payload and must be a GUID. With several payloads, `uuid` must be
  omitted; the node then assigns a new `uuid` to each message.
- Batches are for clients. A caller whose address is a graph neighbor of the node (another relay)
  must send exactly one payload per request, together with its `uuid`.

---

### Network Graph

### `Broadcast`

Accepts and forwards an adjacency update from a peer. Requires sign-in.

**Request Payload** — [`VertexBroadcastRequestDto`](#vertexbroadcastrequestdto)

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns `true` |
| Failure | `Invalid data provided for method invocation.` (missing or `null` request) |
| Failure | `Failed to handle vertex broadcast; it will not be forwarded to other nodes.` |
| Failure | `Vertex broadcast could not be received by some of the neighbors.` |
| Failure | `One or more required properties not provided.` |
| Failure | `One or more properties not in correct format.` |
| Failure | `One ore more properties format could not be verified due to insufficient/malformed information.` |
| Failure | `Authentication required` |

---

### `TriggerBroadcast`

Adds those of the given addresses that have a session on this node right now to its own neighbor
list (the others are left out without an error), re-signs the node's graph entry and
broadcasts it to its neighbors. Requires sign-in.

This method is meant for the node itself: its network bridge calls it through the control
endpoint (`HttpControl`, `127.0.0.1:8081` by default) after connecting to its peers. It is
blocked on the public endpoint (`127.0.0.1:8080`) by the default `HubBlacklists`
configuration, and clients should not call it.

**Request Payload** — [`TriggerBroadcastRequestDto`](#triggerbroadcastrequestdto)

**Responses**

| Outcome | Description |
|---|---|
| Success | Returns `true` |
| Failure | `Invalid data provided for method invocation.` (missing or `null` request) |
| Failure | `Broadcast will not be triggered because validation failures or no changes required to local neighborhood.` *(soft warning, not a hard error; returned when the node could not sign a new vertex, for example while it is locked, and not when nothing changed)* |
| Failure | `Failed to trigger broadcast or some neighbors were not able to receive.` |
| Failure | `One or more properties not in correct format.` |
| Failure | `Authentication required` |

---

### Server-to-Client Messages

The server also invokes methods on connected clients. A client registers handlers for them on
its hub connection (for example `connection.On<RoutingRequestDto>("RouteMessage", ...)`).

Stored messages are delivered from a queue per connection. A client gets them one per
`RouteMessage` call; another node's bridge gets them in pages with `RouteMessage2`. A message that
does not fit in the queue (200 messages for a client) stays pending for `Pull2`.

### `RouteMessage` (server → client)

Pushed to the connection signed in as a message's next-hop address, if that address is a client
and is connected, one message per call, without waiting for an answer.

**Payload** — [`RoutingRequestDto`](#routingrequestdto) with a single item in `payloads`: the
message content after this node removed its onion layer, base64-encoded. `uuid` is the
message's tracking reference.

**Note:** the message is also stored and remains available through [`Pull2`](#pull2) until the
recipient confirms it with [`Cleanup2`](#cleanup2). Use `uuid` to detect duplicates.

### `RouteMessage2` (server → node)

Sent to the connection of a graph neighbor (another node's bridge, which forwards it to that node):
a page of up to 20 stored messages for that neighbor, in one call. The server waits up to 90
seconds for the answer, and marks as delivered the messages the neighbor reports as taken; the
others stay pending.

**Payload** — [`RoutingRequest2Dto`](#routingrequest2dto); every message has its `uuid`.

**Expected answer** — the same as the answer of the hub method [`RouteMessage2`](#routemessage2).

### `Broadcast` (server → client)

Pushed to the connections of this node's graph neighbors when the node's view of the network
changes.

**Payload** — [`VertexBroadcastRequestDto`](#vertexbroadcastrequestdto)

**Note:** only graph neighbors receive this message. A node lists a party as a neighbor when that
party is signed in and has sent a valid vertex that lists the node, which a regular client never
does.

---

### Data Models

### Public keys

Every public key a caller sends (`AuthenticationRequestDto`, `VertexBroadcastRequestDto`, and the
HTTP API's shared data) must have this form; any other key is refused:

- a single PEM block with the label `PUBLIC KEY` (SubjectPublicKeyInfo), with nothing but white
  space around it, at most 2048 characters long; the PKCS#1 form `RSA PUBLIC KEY` is not accepted;
- holding one RSA key of 2048 to 4096 bits, with nothing after it, encoded exactly as a standard
  encoder writes it.

The address of the key is the SHA-256 hash of its DER content.

### `AuthenticationRequestDto`

| Property | Type | Description |
|---|---|---|
| `publicKey` | string | Caller's public key: one PEM block labelled `PUBLIC KEY`, holding an RSA key of 2048 to 4096 bits, at most 2048 characters (see [Public keys](#public-keys)) |
| `signature` | string | Base64 encoding of the decoded challenge bytes from `GenerateToken`, followed by their RSA SHA-256 signature made with the caller's private key |

---

### `CleanupRequestDto`

| Property | Type | Description |
|---|---|---|
| `supId` | integer | `id` of the last message received; messages with an `id` up to and including it are marked as delivered. Required; must not be negative |
| `uuids` | string[] or `null` | Optional. 1 to 20 GUIDs, without repetition in any letter case; only the messages with one of these `uuid` values are marked |

---

### `PullRequestDto`

| Property | Type | Description |
|---|---|---|
| `infId` | integer or `null` | `id` of the last message already received; only messages with a greater `id` are returned. Omit or `null` for the first page; must not be negative |

---

### `VertexBroadcastRequestDto`

| Property | Type | Description |
|---|---|---|
| `publicKey` | string | Public key of the broadcasting peer, in the form described in [Public keys](#public-keys) |
| `signedData` | string | Signed, base64-encoded adjacency data; decodes into a `NeighborhoodDto`-shaped object once verified against `publicKey` |

---

### `TriggerBroadcastRequestDto`

| Property | Type | Description |
|---|---|---|
| `newAddresses` | string[] | Addresses of newly connected peers |

---

### `RoutingRequestDto`

| Property | Type | Description |
|---|---|---|
| `payloads` | string[] | One or more base64-encoded, onion-encrypted message layers (max 20, each at most 16,384 characters) |
| `uuid` | string or `null` | Tracking reference of the message, in GUID format. Allowed only when `payloads` contains exactly one item; required for callers that are graph neighbors of the node |

---

### `RoutingRequest2Dto`

| Property | Type | Description |
|---|---|---|
| `messages` | [`RoutingMessageDto`](#routingmessagedto)[] | 1 to 20 messages; no two may have the same `uuid`, in any letter case |

---

### `RoutingMessageDto`

| Property | Type | Description |
|---|---|---|
| `payload` | string | A base64-encoded, onion-encrypted message layer, at most 16,384 characters |
| `uuid` | string or `null` | Tracking reference of the message, in GUID format; required for callers that are graph neighbors of the node |

---

### `RoutingResultDto`

| Property | Type | Description |
|---|---|---|
| `uuid` | string or `null` | The `uuid` of the message: the one given, or the one the node assigned |
| `success` | boolean | Whether the message was taken: stored by the node, or already stored with the same `uuid` |

---

### `VertexDto`

| Property | Type | Description |
|---|---|---|
| `publicKey` | string | Node's public key, in PEM format |
| `signedData` | string | Neighborhood serialized data, signed and base64-encoded |
| `neighborhood` | [`NeighborhoodDto`](#neighborhooddto) or `null` | Node neighborhood info |

---

### `NeighborhoodDto`

| Property | Type | Description |
|---|---|---|
| `address` | string | The node's own address |
| `hostname` | string | Base address for reaching this node directly, if configured |
| `onionService` | string | Onion-service address for reaching this node over Tor, if configured |
| `neighbors` | string[] | Addresses of this node's current connections |
| `lastUpdate` | datetime | When this entry was last refreshed |

---

### `PendingMessageDto`

| Property | Type | Description |
|---|---|---|
| `id` | integer | Numeric identifier for this message — this is the value to pass as `infId` when paging via `Pull2` |
| `uuid` | string or `null` | Tracking reference for the message, either given by the sender or assigned by the node |
| `destination` | string or `null` | Address the message is addressed to |
| `content` | string or `null` | The message's encrypted contents |
| `dateReceived` | datetime | When the server received/stored this message |
| `sent` | boolean | Whether the message has been confirmed. `Pull` and `Pull2` return only messages that are not confirmed yet, so it is always `false` there |

---
