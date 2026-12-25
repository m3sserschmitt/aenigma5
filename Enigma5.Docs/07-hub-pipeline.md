# 7. The SignalR hub pipeline

**Abstract.** Clients and peer nodes talk to a node mainly through one SignalR hub. This chapter
describes how the hub is built: its class, its connection settings, and the chain of filters every
hub call passes through. It explains how a filter decides whether to run, how filters hand data to
the hub method, and how results and errors are returned. It then covers input validation, calls that
carry several onions at once (`RouteMessage2` and the deprecated `RouteMessage`), and calls the
server makes to clients. The chapter ends with a
checklist for adding a hub method. [`SIGNALR_API.md`](../SIGNALR_API.md) describes each hub method
from the caller's side; this chapter describes the machinery behind them.

## 7.1 The hub

The hub is the class `RoutingHub`, mapped to the path `/OnionRouting`. The class is split over three
files in `Enigma5.App/Hubs`:

- `RoutingHub.cs` declares the class and contains the first hub methods (`GenerateToken`,
  `Authenticate`, `GetLocalVertex`, `Pull`, `Cleanup`, `RouteMessage`, `Broadcast`,
  `TriggerBroadcast`) and the connection events;
- `RoutingHub2.cs` contains the methods of the second generation, `Pull2`, `Cleanup2` and
  `RouteMessage2`, which replace the deprecated `Pull`, `Cleanup` and `RouteMessage`;
- `RoutingHubHelpers.cs` contains the private helpers that both use.

The split only orders the code. The hub has one set of methods and no versions: a client calls
`Pull2` on the same hub and connection as `Authenticate`.

SignalR creates a new `RoutingHub` object for every hub method call. Besides the SignalR `Hub` base
class, `RoutingHub` implements four interfaces:

- `IEnigmaHub`, the list of hub methods;
- `IIdentityHub`, with the property `ClientAddress`: the address of the signed-in caller;
- `IOnionParsingHub`, with the properties `Next`, `Content` and `Uuid`: the result of removing one
  onion layer;
- `IOnionRoutingHub`, with the property `DestinationConnectionId`: the connection of the next stop,
  if it is connected.

Filters fill in these properties before the hub method runs (Section 7.3.4). Table 7.1 lists the hub
methods and the filters turned on for each of them. The columns stand for the marker attributes
`[Authenticated]` (sign-in), `[BlacklistAuthorization]` (blacklist), `[ValidateModel]` (validation),
and `[OnionParsing]` together with `[OnionRouting]` (onion).

**Table 7.1:** Hub methods and the filters turned on for each.

| Method | Sign-in | Blacklist | Validation | Onion |
|---|---|---|---|---|
| `GenerateToken` | | Yes | | |
| `Authenticate` | | Yes | Yes | |
| `GetLocalVertex` | | Yes | | |
| `Pull` (deprecated) | Yes | Yes | | |
| `Pull2` | Yes | Yes | Yes | |
| `Cleanup` (deprecated) | Yes | Yes | | |
| `Cleanup2` | Yes | Yes | Yes | |
| `RouteMessage` (deprecated) | Yes | Yes | Yes | Yes |
| `RouteMessage2` | Yes | Yes | Yes | Yes |
| `Broadcast` | Yes | Yes | Yes | |
| `TriggerBroadcast` | Yes | Yes | Yes | |

The hub also handles two connection events. `OnConnectedAsync` stores three details of the new
connection in `Context.Items`: the value of the `X-Impersonate-Service` header (Chapter 8), and the
local IP address and port the connection arrived on (Chapter 14). `OnDisconnectedAsync` ends the
connection's session (Chapter 8).

## 7.2 Connection settings

Table 7.2 lists the SignalR settings of the hub. The values set by the node are defined in
`Enigma5.App.Common/Constants.cs`.

**Table 7.2:** Hub connection settings.

| Setting | Value | Set by |
|---|---|---|
| Keep-alive interval | 20 s | Node |
| Client timeout | 90 s without a message from the client | Node |
| Handshake timeout | 15 s | Node |
| Stateful reconnect | Not allowed: a client that reconnects gets a new connection, which is not signed in | Framework default (not changed) |
| Maximum size of one incoming message | 364 544 bytes (356 KiB) | Node |
| Transports | WebSockets, Server-Sent Events, long polling | Framework default (not changed) |

The maximum message size applies to a whole hub call, including all its arguments. A larger message
makes SignalR close the connection with an error before any node code runs; the caller loses the
connection, and with it its session. The value is chosen so that a full batch fits: 20 onions
(`Constants.MessagesPageSize`) of the maximum size of 16 384 characters (`Constants.MaxOnionSize`)
take about 358 660 bytes in JSON when the onions are ciphertext (Listing 5.4a). A single onion that is too long is rejected by validation, with an error, before
it is processed (Table 7.4). Chapter 5 explains how the maximum onion size was chosen.

## 7.3 Filters

### 7.3.1 Order

Every hub call passes through six filters, registered in `StartupConfiguration.ConfigureServices`.
SignalR runs them in the order they were registered: the first one wraps all the others, and the last
one calls the hub method.

**Listing 7.1:** Order of the hub filters.

```text
call ─► LogFilter
          └► AuthenticatedFilter
               └► BlacklistAuthorizationFilter
                    └► ValidateModelFilter
                         └► OnionParsingFilter
                              └► OnionRoutingFilter
                                   └► hub method
```

The order has visible effects. A caller that is not signed in gets `Authentication required` even
for a method that is blocked on its endpoint, because the sign-in check runs first. And input is
validated only after the sign-in check (where it applies) and the blacklist check have passed.

### 7.3.2 When a filter runs

All filters except `LogFilter` derive from `BaseFilter<THub, TMarker>`. Such a filter does its work
only if three conditions hold:

1. the hub method has the marker attribute `TMarker`;
2. the hub implements the interface `THub`;
3. the arguments of the call pass the filter's own check.

If any condition is false, the filter is skipped and the call goes on to the next filter.
`ValidateModelFilter` is stricter: it handles every call of a method marked `[ValidateModel]`, and
refuses a call whose argument is missing, `null` or not a request object with `Invalid data provided
for method invocation.`. A method with this marker is therefore never run without a validated
request. The other filters can still be passed by a call that does not fit their check, so each of
them and the hub method must handle such calls safely.

### 7.3.3 What each filter does

**Table 7.3:** The hub filters.

| Filter | Marker | What it does | Result when it rejects a call |
|---|---|---|---|
| `LogFilter` | none (always runs) | Logs every call with its arguments, and after it success or the list of errors. Catches exceptions and `null` results. | `Internal error` |
| `AuthenticatedFilter` | `[Authenticated]` | Looks up the address signed in on this connection (Chapter 8) and stores it in `ClientAddress`. | `Authentication required` |
| `BlacklistAuthorizationFilter` | `[BlacklistAuthorization]` | Checks the method against `HubBlacklists` for the endpoint the connection arrived on (Chapter 14). | `Internal error` |
| `ValidateModelFilter` | `[ValidateModel]` | Calls `Validate()` on the single argument (Section 7.5). | The list of validation errors |
| `OnionParsingFilter` | `[OnionParsing]` | Checks the rules for relays, removes one layer from each payload and calls the rest of the chain once per payload (Section 7.6). | `RouteMessage`: `Could not parse onion.`, once, if any payload fails. `RouteMessage2`: a payload that fails is answered as not taken. A relay that breaks its rules gets the relay error of Section 7.6. |
| `OnionRoutingFilter` | `[OnionRouting]` | Looks up whether the next address is connected and, if so, stores its connection in `DestinationConnectionId`. | `Failed to route or store message.` if there is no next address |

### 7.3.4 Passing data to the hub method

A filter cannot change the arguments of a call, so it passes data to the hub method through the hub
object instead. The *adapter* classes in `Hubs/Adapters` do this. Each adapter takes the hub object,
checks that it implements the matching interface, and sets properties on it. For example,
`AuthenticatedFilter` runs `new IdentityHubAdapter(hub) { ClientAddress = address }`. Since SignalR
creates a new hub object for every call, these values belong to one call only. Within a call with
several onions, `OnionParsingFilter` runs the rest of the chain once per onion on the same hub
object, so the values are set again for each onion; `OnionRoutingFilter` sets
`DestinationConnectionId` to null when the next address of that onion is not connected.

## 7.4 Results and errors

Every hub method returns an `InvocationResultDto<T>`. Listing 7.2 shows its JSON form.

**Listing 7.2:** JSON form of a hub result.

```text
{
  "data":    <result value, or null>,
  "success": true | false,
  "errors":  [ { "message": "<text>", "properties": ["<name>", ...] | null }, ... ]
}
```

`SuccessResultDto<T>` sets `success` to `true` with no errors. `ErrorResultDto<T>` sets it to
`false`. The error texts are defined in `Hubs/InvocationErrors.cs` and
`Enigma5.App.Models/ValidationErrorsDto.cs`; [`SIGNALR_API.md`](../SIGNALR_API.md) lists which method
can return which text.

Two errors are equal if their messages are equal. When errors are collected, an error with a message
that is already in the list is not added again; instead, its property names are merged into the
existing entry. So "One or more required properties not provided." appears once, with the names of
all missing properties.

## 7.5 Input validation

Request objects that can be validated implement `IValidatable`. Their `Validate()` method returns the
list of errors. Table 7.4 lists the rules.

**Table 7.4:** Validation rules of hub request objects.

| Request object | Used by | Rules |
|---|---|---|
| `AuthenticationRequestDto` | `Authenticate` | `publicKey` is present and is a public key in the one accepted form (Chapter 5); `signature` is present and is base64. |
| `PullRequestDto` | `Pull2` | `infId` is `null` or not negative. |
| `CleanupRequestDto` | `Cleanup2` | `supId` is present and not negative. `uuids`, if given, has 1 to 20 items, every item is a GUID, and no two are the same in any letter case. |
| `RoutingRequestDto` | `RouteMessage` | `payloads` has 1 to 20 items; every item is at most 16 384 characters long and is base64. `uuid`, if given, is a GUID and comes with exactly one payload. |
| `RoutingRequest2Dto` | `RouteMessage2` | `messages` has 1 to 20 items, each with a `payload`; every payload is at most 16 384 characters long and is base64. Every `uuid` that is given is a GUID, and no two are the same in any letter case. |
| `VertexBroadcastRequestDto` | `Broadcast` | `publicKey` is present and is a PEM public key; `signedData` could be split into data and signature, and the data is a valid neighborhood (address present and valid, `neighbors` present and all valid). |
| `TriggerBroadcastRequestDto` | `TriggerBroadcast` | Every item of `newAddresses` is a valid address. |

`VertexBroadcastRequestDto` does part of its work while it is being read from JSON: setting
`signedData` splits it into data and signature and reads the neighborhood from the data. Validation
only checks the result. The signature itself is checked later, by the network graph (Chapter 10).

## 7.6 Calls with several onions

`RouteMessage2` and `RouteMessage` can each carry up to 20 onions. Before it processes any of them,
`OnionParsingFilter` checks whether the caller's address is one of the node's neighbors (Chapter
10), that is, another relay. A relay must give the `uuid` of every message it routes:

- in a `RouteMessage2` call, every message must have a `uuid`; otherwise the call is rejected with
  `Relays must give the uuid of every message.`;
- in a `RouteMessage` call, a relay must send exactly one payload, with its `uuid`; otherwise the
  call is rejected with `Relays must route one message per request, with its uuid.`.

The filter then handles the onions one by one:

1. It removes one layer from the onion (Chapter 5).
2. If that fails, the onion is not processed further (see below), and the filter goes on with the
   next one.
3. If it works, it sets `Next`, `Content` and `Uuid` on the hub object and calls the rest of the
   chain. `OnionRoutingFilter` and the hub method therefore run once *per onion*.

The two methods put the results together differently.

- **`RouteMessage2`** answers with one result per message, in the order of the request: its `uuid`
  and whether it was taken (Chapter 9). An onion that cannot be parsed is answered as not taken, and
  the other messages are still processed. If `OnionRoutingFilter` or the hub method refuses a
  message, the whole call fails with that error.
- **`RouteMessage`** collects the errors of each run and keeps the first successful result. After
  the last payload, it returns an error result if any payload produced an error, and the first
  successful result otherwise. So **a `RouteMessage` call can report failure even though some of its
  payloads were stored**, and a caller that sends several payloads cannot tell which ones were
  stored. A `uuid` is only allowed in a call with exactly one payload. This is one reason why
  `RouteMessage2` replaces it.

## 7.7 Calls from the server to clients

The hub also calls methods on connected clients: `RouteMessage` and `RouteMessage2` to deliver stored
messages (Chapter 9), and `Broadcast` to send graph updates to neighbor nodes (Chapter 10).
[`SIGNALR_API.md`](../SIGNALR_API.md) describes them from the client's side.

Stored messages are delivered by the delivery queue of each connection (Chapter 9, Section 9.5),
through the hub context (`IHubContext<RoutingHub>`), because the hub object of the call that stored
a message is gone by then.

- A client gets one message per `RouteMessage` call. The call is sent without waiting for an
  answer, so it counts as delivered even if the client never gets it; the message stays pending until
  the client confirms it.
- A neighbor node gets a page of up to 20 messages in one `RouteMessage2` call. The node waits for
  the answer, at most `MessageDeliveryTimeout` (90 seconds), and marks the messages the neighbor has
  taken as delivered.

`Broadcast` calls are made by `RoutingHub.SendAsync`. It starts the call on the thread pool and does
not wait for it, so the result is always reported as successful, even if the client never gets the
graph update.

## 7.8 Adding a hub method

A new hub method should be added in these steps:

1. Add the method to `IEnigmaHub` and implement it, returning an `InvocationResultDto<T>`. A new
   method goes into `RoutingHub.cs`; a method that replaces an existing one takes its name with the
   next number and goes into the file of that number, as `Pull2` and `RouteMessage2` did in
   `RoutingHub2.cs`. Shared
   code goes into `RoutingHubHelpers.cs`.
2. Add `[BlacklistAuthorization]`, so that operators can block it per endpoint.
3. Add `[Authenticated]` if only signed-in callers may use it. `ClientAddress` is then set.
4. If it takes an argument, make the argument class implement `IValidatable` and add
   `[ValidateModel]`. Use a single argument; filters only check calls with one argument.
5. Keep the hub method thin: send a MediatR command or query and turn its `CommandResult` into a hub
   result (Chapter 2).
6. Return errors with the texts in `InvocationErrors`, and document the method in
   [`SIGNALR_API.md`](../SIGNALR_API.md).

## 7.9 Summary

The hub `RoutingHub` at `/OnionRouting` is created anew for every call. Every call passes six filters
in a fixed order: logging, sign-in check, blacklist check, validation, onion parsing and onion
routing. A filter runs only if the hub method has its marker attribute and the call's arguments fit
the filter, and otherwise it is skipped. Filters pass their results to the hub method through
properties of the hub object. Every method returns a result object with data, a success flag and a
list of errors. A hub message may be at most 356 KiB, and one onion at most 16 384 base64
characters. A call with several onions runs the rest of the chain once per onion; `RouteMessage2`
answers for each message whether it was taken, while the deprecated `RouteMessage` reports failure
if any onion fails, even when others were stored. Relays must give the `uuid` of every message. The
server delivers stored messages from a queue per connection: pages of `RouteMessage2` calls to a
neighbor, whose answers it waits for, and single `RouteMessage` calls to a client, which it does not
wait for; graph broadcasts are not waited for either.
