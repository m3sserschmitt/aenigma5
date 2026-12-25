# 11. Federation: the network bridge

**Abstract.** Nodes exchange messages and graph updates through the *network bridge*, a component
that connects a node to the peers its operator has configured. This chapter describes how peers are
configured and how the bridge builds a pair of connections for each peer. It explains how the bridge
signs in on both sides and forwards calls between them, and the limits it puts on every call. It
then follows one run of the bridge step by step:
connecting, signing in, announcing the node's neighbors, and moving and confirming stored messages.
The chapter ends with how the bridge handles failures and how it reaches peers over Tor.

## 11.1 Peers

A *peer* is a node that this node connects to. Peers are stored in the `Peers` table of the
database with two values. `Host` is the base URL of the peer's public endpoint, for example
`http://….onion` or `https://node.example.com`. `Address` is the peer's address. The operator adds
and removes peers on the dashboard (Chapter 16). `AddPeerHandler` accepts a peer only if the address
is valid and not stored yet, and the host is an absolute URL.

Only one side needs to configure the other. When node A lists node B as a peer, A's bridge connects
to B and signs in. A then has a session on B, so B accepts A as a neighbor (Chapter 10).

All nodes of a network must run the same major version. Since 6.0.0, the bridge uses `Pull2`,
`RouteMessage2` and `Cleanup2` on both sides and has no fallback for a peer that lacks them
(Chapter 20).

## 11.2 Connection vectors

For each peer, the bridge creates a `ConnectionVector` (`NetworkBridge/ConnectionVector.cs` and its
partial files): a pair of SignalR client connections, shown in Table 11.1.

**Table 11.1:** The two connections of a connection vector for peer P.

| Connection | Goes to | Signs in as | Purpose |
|---|---|---|---|
| *Source* | This node's own hub, through the public endpoint (`Kestrel:EndPoints:Http`) | P's address, using the node's own key and the header `X-Impersonate-Service: <P's address>` (Chapter 8) | Receives everything this node sends to P |
| *Target* | P's hub, at P's `Host` | This node's own address | Receives everything P sends to this node |

The source connection holds a session for P's address on this node. So anything this node sends to
P, such as a page of messages or a graph broadcast, arrives on the source connection. In the same
way, the target connection holds a session for this node's address on P, so anything P sends to
this node arrives on the target connection.

Both connections use the hub settings of Chapter 7 on the client side. They reconnect automatically
after 2, 4, 8 and 16 seconds, send a keep-alive every 20 seconds, wait at most 90 seconds for a
message from the server, and wait at most 15 seconds for the handshake. They do not use stateful
reconnect, which the hub does not allow (Chapter 7). The SignalR client logs through the node's
logging, with its levels, so that a transport that fails or falls back shows in the node's log
(Chapter 18). Section 11.7 gives the transports.

## 11.3 Forwarding

The bridge connects the two connections of a vector to each other for two hub methods:

**Listing 11.1:** Forwarding between the two connections of a vector for peer P.

```text
this node calls RouteMessage2 or Broadcast on the source connection
    -> the bridge calls the same method on P's hub through the target connection
       (P sees a call from this node's address)
       for RouteMessage2: P's answer is returned to this node as the answer to its call

P calls RouteMessage2 or Broadcast on the target connection
    -> the bridge calls the same method on this node's hub,
       through the source connection
       (this node sees a call from P's address)
       for RouteMessage2: this node's answer is returned to P
```

So a message or graph update that this node sends to P is delivered to P's hub as if this node had
called P directly, and the other way around.

`RouteMessage2` is how a node's delivery queue gives a neighbor a page of up to 20 messages
(Chapter 9, Section 9.5). The node waits for the answer, which tells for each message whether P has
taken it, and marks the taken messages as delivered. If the forwarded call fails, the bridge answers
with the error `Failed to route or store message.`, and the messages of the page stay pending for the
synchronization (Section 11.4). `Broadcast` is forwarded and waited for, but has no answer to pass
back.

### 11.3.1 Time limits and places for calls

Every call the bridge makes on a connection, and every start or stop of a connection, has a time
limit of 90 seconds (`BridgeCallTimeout`). A call that does not end in time fails like any other
failed call. This matters most for a connection that breaks under load: a call could otherwise wait
for a reconnect that never completes, and the run, with every run queued behind it on the bridge's
runner (Section 11.6.2), would wait with it.

The bridge also limits the calls in flight on each connection to 20 (`BridgeMaxCallsPerConnection`).
Four of these places are kept for the bridge's own calls: signing in and the synchronization
(`BridgeReservedCallsPerConnection`). The other 16 are for forwarded calls. Forwarded calls therefore
cannot hold up the synchronization that moves what they left behind. A call that waits for a place
waits at most 90 seconds, and then has its full 90 seconds for the answer.

## 11.4 One run of the bridge

`Bridge.StartAsync` performs one complete run, on the bridge's runner thread (Chapter 3). Listing
11.2 shows its steps. Each step runs for all vectors, and every step runs even if an earlier one
failed for some vectors.

**Listing 11.2:** Steps of one run of the bridge.

```text
1. Load        read the peers from the database; create vectors for new peers,
               keep vectors that still exist, stop vectors of removed peers
2. Connect     open the target connection, then the source connection, of each vector
3. Sign in     for each vector:
                 a. read P's local vertex (GetLocalVertex) and check it
                    (Table 10.2); its address must be P's configured address
                    or this node's own address
                 b. sign in to P's hub with the node's key
                    (GenerateToken, Authenticate)
                 c. sign in to this node's own hub as P
                    (same exchange, with the header)
               for a vector that is already signed in, only step a, and stop
               the vector if P's vertex no longer passes the check
4. Announce    open a short connection to this node's control endpoint,
               sign in with the node's key, and call TriggerBroadcast
               with the addresses of all signed-in peers
5. Synchronize for each vector, in both directions at the same time:
                 pull the stored messages page by page (Pull2) from one side,
                 route each page to the other side in one call (RouteMessage2), and
                 confirm on the first side the messages the other side has taken
                 (Cleanup2, by their uuids)
```

Step 3a accepts this node's own address because a vector is also used the other way round, with
the two connections swapped; its target is then this node's own hub. The same rule also lets a
vector pass whose peer `Host` points back at this node.

Step 4 adds the peers as neighbors of this node, signs a new local vertex and sends it to the
neighbors. It runs on the control endpoint because the default configuration blocks
`TriggerBroadcast` on the public endpoint (Chapter 14). Connecting, signing in and calling have one
time limit of 90 seconds together, and the short connection is closed and disposed after every run.

Step 5 moves the messages that the delivery queues did not deliver: messages stored while a peer was
not connected, messages left out of a full queue, and messages of a page that failed or that the
peer refused (Chapter 9). On the source connection, `Pull2` returns only messages below the floor of
the delivery queue of that connection, so a message is normally not sent by both the queue and the
synchronization. Section 9.5.1 lists the cases in which it can be sent twice; the peer then
recognizes the repeat by its `uuid`.

Listing 11.3 shows one direction of step 5.

**Listing 11.3:** Synchronization of one direction, from connection `from` to connection `to`.

```text
after = null; refused = 0
repeat:
    page = Pull2({ infId: after }) on from          up to 20 messages
    if the call failed: stop, the direction failed
    if page is empty: stop
    answer = RouteMessage2(page, with every uuid) on to
    if the call failed: stop, the direction failed
    after = highest Id of the page
    taken = uuids of the page that the answer reports as taken
    if taken is not empty: Cleanup2({ supId: after, uuids: taken }) on from
        if the call failed: stop, the direction failed
    refused += size of page - number taken
if refused > 0: log "<refused> pending messages were refused …; they stay pending."
                the direction failed
```

A page is confirmed only by the `uuids` of the messages the other side has taken, and only up to its
highest `Id`. A message counts as taken only when the other node has stored it, or already had it, so
confirming never loses a message. A message the other side refused stays pending, and the
synchronization goes on with the next page; the next run tries the message again. If a call fails,
for example because the connection breaks, the pages moved before stay confirmed, and the next run
repeats at most the page that was in progress. Messages of that page that the other side had
already stored are recognized by their `uuid` (Chapter 9) and counted as taken.

The two directions of a vector are synchronized at the same time, so that a backlog in one direction
does not hold up the other.

## 11.5 When the bridge runs

A run starts:

- right after the key setup succeeds, at startup or on unlock (Chapter 4);
- every five minutes, as a repeating background job registered at every start of the node, also on
  a node that starts locked (Chapter 17);
- when the operator adds or removes a peer, or presses *Retry* on the dashboard;
- when the operator locks the key on the dashboard (Section 11.5.1);
- after a vector has closed (Section 11.6).

Runs started in the first three ways also refresh the list of configured peers shown on the
dashboard; a run after a lock on the dashboard and a retry after a closed vector do not.

### 11.5.1 Runs on a locked node

Every run begins with a check of the private key. The bridge asks `CertificateManager` to sign one
byte (`CanSignAsync`). This is a test of the key itself, so its answer cannot be out of date. The
node's own vertex would not do as a test: it stays signed in memory when the key is locked from
outside the process, for example by encrypting the key file with `aenigma-lock-key`.

If the key cannot sign, the run stops all vectors and ends. No vector is created, so none can fail
and be retried. When a vector is stopped, the peer loses the node's session and removes the node
from its neighbors (Chapter 10); the network map then no longer leads clients to a node that cannot
decrypt.

If the answer differs from what the node currently shows, the bridge also brings the node's state
into line. It logs a warning, has the local vertex generated again (unsigned if the key is gone,
signed if it is back), and sets the key state shown on the dashboard.

Locking on the dashboard starts a run for this purpose, so the connections close at once. After a
lock from outside, the same happens at the next scheduled run. The job runs also while the node is
locked, so that the node connects again by itself once the key can be used: after an unlock on the
dashboard at once, and after an unlock from outside (for example with `aenigma-unlock-key`) at the
next scheduled run. This also holds for a node that started locked.

This covers only the vectors the locked node created itself. A node that has connected *to* the
locked node, in one-sided peering, notices the lock itself: the locked node serves an unsigned
vertex, and step 3a, which every run repeats for a vector that is already signed in, refuses it.
That node stops its vector and logs "The vertex of the target is no longer valid", at its next run,
so at most five minutes after the locked node's vertex lost its signature. That happens at once for
a lock on the dashboard, and only at the locked node's next run for a lock from outside, as
described above; the connecting node therefore notices a lock from outside after up to about ten
minutes. It then removes the locked node from its neighbors and
broadcasts its new vertex with the run that follows (Section 11.6). Once no node lists the locked
node any more, the graph cleanup of every node removes its vertex (Chapter 10), and clients stop
choosing paths through it. Until it is unlocked, the connecting node tries again every few seconds
and fails at step 3a, as for a peer that changed its address (Section 11.6.1); after the unlock, it
connects again at its next attempt.


## 11.6 Failures and retries

If a vector cannot be connected, its target connection is treated as closed. If signing in fails,
for example because the peer's vertex does not match, the bridge stops the vector. When one of its
connections closes, the bridge removes the vector, waits `Network:DelayBetweenConnectionRetries`
milliseconds (3000 by default) and starts a new run, which creates the vector again.

A synchronization that fails leaves the vector as it is if both of its connections are still
connected, for example when a call on a slow link ran out of time. What is still pending is moved
by a later run. Only a vector that has lost a connection is stopped, so that the bridge replaces it.

A network break is covered by the automatic reconnect of the SignalR client. A reconnect gives the
hub on the other side a new connection, and a new connection is not signed in. The vector therefore
treats every reconnect that the client reports (its `Reconnected` event) like a closed connection: it
stops itself. The bridge then removes it and creates a new one after the usual delay, and the new
vector signs in on both sides again. Stopping the vector also ends the peer's session on the node's
own hub. The node removes the peer from its neighbors and signs its vertex, but does not send it.
About three seconds later, the new run broadcasts the node's vertex in step 4: with the peer in it
again if the new vector could sign in, and without it otherwise (Chapter 10).


### 11.6.1 A peer that changes its address

A peer gets a new address when its key is replaced. The peer must be restarted for this, so the
vector reconnects and is created again, as described above. The new vector asks the peer for its
vertex and finds an address that differs from the stored one. It refuses to sign in, logs
"Unexpected target address", and is stopped. The bridge keeps trying every few seconds and keeps
failing, until the operator corrects the stored peer (Chapter 16). A vector with the old address
is therefore never used against a peer with a new key.

The bridge keeps one vector for each host: vectors are compared by the host and port of their two
connections, not by the peer's address. If two stored peers have the same host, only one of them
gets a vector, and the code does not define which one. A host stands for one node, so two entries
for one host are always a mistake. Chapter 16 gives the order in which an operator must replace an
entry to avoid this.

### 11.6.2 Runs and removals share one queue

The bridge does its work on a single-thread runner (Chapter 3). A run and the removal of a closed
vector are both work items of that runner, done in the order in which they were asked for. Two
consequences follow, because starting a vector over Tor can take up to the time limit of its
connections (Section 11.7), and other runs are asked for in that time by the five-minute job or by
the dashboard.

- **A run that was asked for before a failure is done before the removal.** It finds the failed
  vector still in the set and starts it again.
- **A removal is asked for a certain vector, but vectors are compared by host.** A removal asked
  for an old vector could take a newer vector for the same peer out of the set.

Three rules keep these cases harmless.

**Table 11.2:** Rules for restarted and removed vectors.

| Rule | Reason |
|---|---|
| Every start of a target connection over Tor gets a new proxy handler. | SignalR disposes the handler when a connection fails or stops. With one handler for the life of the vector, a second start would fail at once with `ObjectDisposedException`, without trying the network. |
| A removal takes only the very object it was asked for. | A late removal cannot take the vector that has replaced a closed one. |
| A vector that is connected again when its removal is done is kept, and a vector that leaves the set is always stopped. | A vector restarted with success is not torn down, and no connection stays open without being in the set. |

The rules treat the effects. The cause is that a closed vector can be started again at all;
Chapter 20 lists the change that would remove it.

## 11.7 Transports and peers on Tor

The source connection always goes directly to the node's own endpoint, with SignalR's default choice
of transport.

If a peer's `Host` is a `.onion` URL, the target connection goes through the SOCKS5 proxy given by
the setting `Socks5Proxy`. By default, this is the local Tor service at `127.0.0.1:9050`; a missing
or empty value falls back to this default, so the proxy cannot be turned off. Such a connection
uses a WebSocket through the proxy, so that calls go back to back on one stream. Only if no
WebSocket can be opened does it fall back to long polling, with one HTTP request per call. Every
start of the connection gets a new proxy handler (Table 11.2). A target connection to a peer that is
not on Tor uses SignalR's default choice of transport, without a proxy.

Connecting over Tor is slow and uneven. A request to an onion service that cannot be reached fails
either within seconds or only at the bridge's time limit of 90 seconds, and the bridge can do
nothing else during that time (Section 11.6.2).

## 11.8 Summary

The network bridge connects a node to each configured peer with a connection vector. The vector has
a source connection to the node's own hub, signed in as the peer, and a target connection to the
peer's hub, signed in as the node. It forwards pages of messages and graph broadcasts between the
two, and passes the answer to a page back, so each node sees the other as a directly connected
caller and marks as delivered what the other has taken. Every call has a time limit of 90 seconds,
and at most 20 calls are in flight on a connection, 4 of them kept for the bridge's own calls. One
run connects and signs in on both sides, and adds the peers as neighbors. It then moves, in both
directions at once, the stored messages the delivery queues did not deliver, and confirms each page
by the `uuids` of the messages taken; a refused message stays pending. The bridge runs at unlock,
every five minutes, after peer changes and after a vector closes, and it reaches `.onion` peers
through Tor, with WebSockets and long polling as the fallback.
