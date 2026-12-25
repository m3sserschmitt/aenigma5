# 9. Message routing and storage

**Abstract.** This chapter follows a message through one node. It describes how the hub methods
`RouteMessage2` and `RouteMessage` remove the node's layer, store the rest as a *pending message* and,
if the next stop is connected, hand it to that connection's delivery queue. It explains how the
tracking value `uuid` makes routing safe to repeat, and how the queue delivers messages to a neighbor
node and to a client. It then shows how a recipient collects its messages with `Pull2` and confirms
them with `Cleanup2`, and how stored messages are finally deleted. It ends with the delivery paths
for recipients who are offline, online, or behind a peer node.

## 9.1 Overview

A node never reads the content of a message. For each onion it receives, it does three things:

1. it removes its own layer, which reveals the next address and the rest of the onion (Chapter 5);
2. it stores the rest as a pending message for the next address;
3. if the next address has a session on the node, it hands the stored message to the delivery queue
   of that connection (Section 9.5).

The stored copy is kept until the recipient confirms it, or until it expires. The recipient is
either the next node on the path (through the network bridge, Chapter 11) or the final client.

## 9.2 Pending messages

Pending messages are stored in the `Messages` table of the database (Chapter 13). Table 9.1 lists
their fields.

**Table 9.1:** Fields of a pending message (`PendingMessage`).

| Field | Content |
|---|---|
| `Id` | Number assigned by the database, increasing with every new message. Used for paging, confirmation and the delivery queues. |
| `Destination` | Address of the next stop: a node or a client. |
| `Content` | The rest of the onion after this node's layer was removed, in base64. |
| `Uuid` | Tracking value of the message (Section 9.4). |
| `Sent` | `false` until the recipient confirms the message, then `true`. |
| `DateCreated`, `Timestamp` | When the message was stored (date, and Unix seconds used by the cleanup job). |
| `DateSent`, `SentTimestamp` | When the message was confirmed. |

## 9.3 Routing onions

Two hub methods take onions. `RouteMessage2` takes up to 20 messages, each with its own `uuid`, and
answers for each message whether it was taken. `RouteMessage` is the method of the first generation:
it takes up to 20 payloads with at most one `uuid` for all of them, and answers with one result for
the whole call. It is marked as obsolete; nodes use `RouteMessage2` among themselves, and clients
should use it too (Chapter 20).

Listing 9.1 shows what happens for one message. The steps before the hub method are done by the hub
filters (Chapter 7), once for each message of the call, in the order of the request.

**Listing 9.1:** Processing of one message `(p, uuid)` by `RouteMessage2`, sent by a signed-in
connection.

```text
1. OnionParsingFilter   next ‖ rest = UnsealOnionEx(p)
                        (on failure: this message is not taken; the others go on)
2. OnionRoutingFilter   dest = connection with a session for next, if any
3. RouteMessage2        stored = CreatePendingMessage(next, base64(rest), uuid)
4.                      if stored is new and dest exists:
                            hand stored.Id to the delivery queue of dest     (Section 9.5)
5.                      taken = stored has the expected uuid                (Section 9.4)
6. OnionParsingFilter   answer: one { uuid, success: taken } per message, in request order
```

The message is stored in every case, also when it is handed to a delivery queue in step 4. Step 4
only puts the message's `Id` in the queue; the call does not wait for the delivery. The stored copy
makes sure that the message is not lost if the delivery fails.

An onion that cannot be parsed fails only its own message: its answer has `success: false`, and the
other messages are routed. If a later filter or the hub method refuses the call, the whole call fails
with that error.

`RouteMessage` runs the same steps for each of its payloads. Its answer is a success if at least one
payload was routed and none failed; otherwise it is an error. An onion that cannot be parsed makes
the call fail with `Could not parse onion.`, and a payload that is not taken with
`Failed to route or store message.`

`CreatePendingMessageHandler` checks that `next` is a valid address and that the content is base64,
and then writes the message through the single database writer (Chapter 13). The writer also makes
the check of Section 9.4.3, in the same step in which it stores the message.

## 9.4 The tracking value uuid

Each pending message has a `uuid`, a GUID that tracks the message while it travels from relay to
relay and lets a node recognize a message it has already received.

### 9.4.1 How the uuid is set

- With `RouteMessage2`, each message that gives a `uuid` keeps it, in its lowercase form. A message
  without one gets a new random GUID.
- With `RouteMessage`, a call with exactly one payload and a `uuid` keeps that value. Otherwise, each
  message gets a new random GUID.

When the node passes a message on, it sends the same `uuid` along: in the pages its delivery queue
sends to a neighbor (Section 9.5), in the messages it sends to a client, and when the network bridge
moves stored messages (Chapter 11). A message therefore keeps the `uuid` it got at the first node, at
every later node.

### 9.4.2 Rules for callers

Table 9.2 lists the rules. Those for every caller are checked when the request is validated; the
rules for relays are checked by `OnionParsingFilter` (Chapter 7). A relay is a caller whose address
is a neighbor of the node.

**Table 9.2:** Rules for routing calls.

| Rule | Method | If broken |
|---|---|---|
| 1 to 20 messages, each with a payload. | `RouteMessage2` | `One or more required properties not provided.` or `Too many payloads for one request.` |
| 1 to 20 payloads. | `RouteMessage` | the same errors |
| A payload is base64 and at most 16,384 characters long (Chapter 5). | both | `One or more properties not in correct format.` or `One or more payloads exceed the maximum onion size.` |
| A `uuid` must be a GUID. | both | `One or more properties not in correct format.` |
| No two messages of a call have the same `uuid`, in any letter case. | `RouteMessage2` | `The same uuid was given for more than one message.` |
| A `uuid` may only be given with exactly one payload. | `RouteMessage` | `A uuid can only be provided with a single payload.` |
| A relay gives the `uuid` of every message. | `RouteMessage2` | `Relays must give the uuid of every message.` |
| A relay sends exactly one payload per call, with its `uuid`. | `RouteMessage` | `Relays must route one message per request, with its uuid.` |

So every relayed message keeps a `uuid` and stays traceable, and a relay may send up to 20 messages
in one `RouteMessage2` call. Clients may leave the `uuid` out; the node then gives each message a new
one. A client that may repeat a call after a lost answer should give a `uuid` for every message, so
that the repeated messages are recognized (Section 9.4.3).

### 9.4.3 Recognizing a message that was already received

When a `uuid` is given, the node first checks whether a message with that `uuid` already exists. The
check and the storing are one step, so calls that arrive at the same time cannot both store the
message. If it exists, the node does not store the message again and does not hand it to a delivery
queue again, but the message still counts as taken. This makes routing safe to repeat: a message that
reaches a node twice, for example once from a delivery queue and once from the bridge's
synchronization after a lost answer, is stored once.

The check has two limits, both listed in Chapter 20:

- It looks for the `uuid` among all stored messages, whatever their destination. If a caller gives
  a `uuid` that already belongs to another message on the node, its message is not stored, although
  it counts as taken. Callers must therefore use new random values.
- It only works while the earlier copy is still stored. A confirmed message keeps its row, without
  its content, for `SentMessageRetentionPeriod` (14 days by default, as long as an unconfirmed
  message may be kept and a relay may send a copy again). A copy that arrives later than that is
  stored again, and the final recipient recognizes the duplicate by its `uuid`.

## 9.5 Delivery to a connected recipient

The node delivers stored messages to connected recipients through one delivery queue per
connection (`ConnectionQueue`, managed by `MessageDispatcher`). Step 4 of Listing 9.1 puts the `Id`
of a newly stored message in the queue of the connection signed in as its next address.

The queue holds only `Id` values. Just before it sends, it reads the messages from the database, and
only those that are still pending and still have that destination. A message that was confirmed in
the meantime, for example by the bridge's synchronization, is not sent. One read takes up to 20
messages, the page size.

At every send, the queue asks the network graph whether the destination is a neighbor of the node.
The two kinds of recipients are served differently (Table 9.3).

**Table 9.3:** Delivery from a queue.

| | Neighbor node (its network bridge) | Client |
|---|---|---|
| Messages per call | Up to 20, in one `RouteMessage2` call | One per `RouteMessage` call |
| Calls in flight | Up to 4 pages at once | Sent one after the other, without waiting for an answer |
| Waits for an answer | Yes, up to `MessageDeliveryTimeout` (90 seconds) | No |
| After the answer | Each message the neighbor answered as taken is marked as delivered, by its `uuid` | The message stays pending until the client confirms it (Section 9.6) |
| Queue size | 100,000 messages | 200 messages |

A message the neighbor did not take, and every message of a page whose call failed or was not
answered in time, stays pending. The bridge's next synchronization moves it (Chapter 11). A message
that finds the queue full is left out and stays pending in the same way: a neighbor gets it from the
synchronization, a client by pulling. Until its first send, a queue counts as a client's, so a burst
of messages right after a neighbor connects may leave some of them to the synchronization.

### 9.5.1 The floor of a neighbor's queue

Messages for a neighbor are moved both by its delivery queue and by the bridge's synchronization,
which pulls them with `Pull2` on the same connection. So that a message is normally not sent by
both, the queue of a neighbor has a *floor*: the lowest `Id` that is queued or in a page in flight.
On that connection, `Pull2` and `Pull` return only messages with a lower `Id`. A message of a page
that failed or was refused is no longer queued or in flight, so it falls below the floor and the
synchronization takes it. The queue of a client has no floor.

The floor does not rule out every repeat:

- A queue learns that its connection belongs to a neighbor only at its first send. Until then it has
  no floor, so a `Pull2` on that connection also returns the messages already queued.
- While a peer is signed in but not yet a neighbor (between steps 3 and 4 of a bridge run, Chapter
  11), its queue sends `RouteMessage`, as to a client. The bridge does not handle that call, so these
  messages stay pending and the synchronization moves them.
- The queue waits 90 seconds for a neighbor's answer, but the bridge may take longer to forward a
  page (Section 11.3.1). A page answered later has already left the queue, so the synchronization
  sends its messages again.

In each case the peer recognizes a repeated message by its `uuid` and stores it only once
(Section 9.4).

## 9.6 Collecting and confirming messages

A recipient collects the messages stored for its address and then confirms them. The node marks
confirmed messages as delivered; it does not delete them at once (Section 9.7).

**Listing 9.2:** Collecting and confirming messages with `Pull2` and `Cleanup2`.

```text
after = null
repeat:
    page = Pull2({ infId: after })        up to 20 messages with Id > after, by Id
    if page is empty: stop
    process the messages; skip any uuid already seen
    Cleanup2({ supId: last Id of page })  marks messages with Id <= supId as delivered
    after = last Id of page
```

`Cleanup2` also takes an optional list `uuids`, of 1 to 20 GUIDs without repetition. With it, only
the messages up to `supId` that have one of these `uuids` are marked. The network bridge uses it to
confirm only the messages the other node has taken (Chapter 11).

Three rules protect messages that the recipient has not received:

- `Cleanup2` marks only messages up to the given `supId`. Messages stored after the page was read
  have higher `Id` values and stay pending.
- The node remembers, per connection, the highest `Id` that `Pull` or `Pull2` returned on that
  connection, and never confirms beyond it. A `supId` that is too high is reduced to that value.
  If nothing was pulled on the connection, nothing is confirmed. The value belongs to the
  connection, not to the address: signing in again does not reset it (Chapter 20, P11). It is
  only an upper bound: every pending message up to it is confirmed, also one that pulling skipped
  because the caller passed a larger `infId` (Chapter 20, P12).
- On the connection of a neighbor, `Pull2` and `Pull` stop below the floor of its delivery queue
  (Section 9.5.1).

The older methods are still available for older clients but are deprecated:

- `Pull` returns up to 20 messages at once, the page size of `Pull2`, always starting with the
  oldest pending message. Messages beyond the first 20 stay pending.
- `Cleanup` takes no `supId`. It confirms all messages up to the highest `Id` pulled on the same
  connection.

A message that a client's queue has sent is also returned by `Pull2` until it is confirmed. Clients
therefore receive some messages twice and recognize them by their `uuid`.

## 9.7 Deleting messages

A background job runs every five minutes (Chapter 17) and deletes:

- pending messages older than `MessageRetentionPeriod` (14 days by default), whether they were
  ever collected or not;
- delivered messages confirmed longer ago than `SentMessageRetentionPeriod` (14 days by default).

When a message is confirmed, its content is removed at once, in the same step. The row keeps its
destination, its `uuid` and its times, which is all the check of Section 9.4.3 needs.

There is no limit on the number or size of messages stored for one address, other than these
retention times and the size limit of one onion (Chapter 5).

## 9.8 Delivery paths

Table 9.4 shows how a message reaches its next stop in each situation.

**Table 9.4:** Delivery paths of a stored message.

| Next stop | How it gets the message |
|---|---|
| A client that is connected and signed in | From its delivery queue, one `RouteMessage` call per message; also by `Pull2` until it confirms the message |
| A client that is not connected | By `Pull2` when it next connects, within the retention period |
| A peer node that is connected through the network bridge | From its delivery queue, in pages of `RouteMessage2` calls on the bridge's connection, which the bridge forwards to the peer (Chapter 11); a taken message is marked as delivered |
| A peer node, for messages its queue did not deliver | By the bridge's synchronization, which pulls the stored messages below the floor, forwards them and confirms the taken ones with `Cleanup2` |
| An address that never connects | Nobody; the message is deleted when it expires |

## 9.9 Summary

For each onion it receives, a node removes its layer, stores the rest for the next address and, if
that address is connected, puts the message in the delivery queue of its connection. The `uuid` of a
message is kept along the path and makes repeated routing harmless, so a caller must use new values;
relays give the `uuid` of every message. A neighbor gets its messages in pages of `RouteMessage2`
calls and the node marks each message it takes as delivered; a client gets them one per call and
confirms them itself. What a queue does not deliver stays pending: the bridge's synchronization moves
it for a neighbor, below the floor of the queue so that nothing is sent twice, and a client pulls it.
Recipients collect messages in pages with `Pull2` and confirm them with `Cleanup2`, optionally by
`uuid`. The node never confirms more than a connection has actually pulled, so messages that arrive
in between are not lost. Confirmed messages lose their content at once and keep their `uuid` for 14
days by default, so that copies that arrive late are recognized; a background job deletes both kinds
when their period has passed.
