/*
    Aenigma - Federated messaging system
    Copyright © 2023-2026 Romulus-Emanuel Ruja <romulus.ruja@aenigma.ro>

    This file is part of Aenigma project.

    Aenigma is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Aenigma is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with Aenigma.  If not, see <https://www.gnu.org/licenses/>.
*/

using System.Collections.Immutable;
using Enigma5.App.Common.Enums;

namespace Enigma5.App.Common;

public static class Constants
{
    public const int AuthTokenSize = 64;

    public static readonly TimeSpan DefaultVertexBroadcastMinimumPeriod = TimeSpan.FromMinutes(06);

    public static readonly TimeSpan DefaultVertexLifetime = TimeSpan.FromMinutes(30);

    // How far ahead of the node's clock the time of a received vertex may be (Enigma5.Docs, Chapter 10).
    public static readonly TimeSpan MaxVertexClockSkew = TimeSpan.FromMinutes(5);

    // How long a vertex that no other vertex lists is kept before a cleanup may remove it.
    public static readonly TimeSpan DefaultUnlistedVertexGracePeriod = TimeSpan.FromMinutes(6);

    public static readonly TimeSpan DefaultMessageRetentionPeriod = TimeSpan.FromDays(14);

    // As long as an unconfirmed message is kept: a relay may send a copy again for that long.
    public static readonly TimeSpan DefaultSentMessageRetentionPeriod = DefaultMessageRetentionPeriod;

    public static readonly TimeSpan DefaultSharedDataRetentionPeriod = TimeSpan.FromDays(14);

    public static readonly TimeSpan DefaultFilesRetentionPeriod = TimeSpan.FromDays(3);

    // Milliseconds.
    public const int DefaultDelayBetweenConnectionRetries = 3000;

    // Defaults of the settings, used when a setting is missing or its value cannot be read.
    // They are the same as the values in Enigma5.App/appsettings.json.
    public const DbProvider DefaultDbProvider = DbProvider.Sqlite;

    public const string DefaultDbConnectionString = "data source=aenigmaDb.sqlite";

    public const KeySource DefaultKeySource = KeySource.File;

    public const PassphraseSource DefaultPassphraseSource = PassphraseSource.Dashboard;

    public const PassphrasePersistence DefaultPassphrasePersistence = PassphrasePersistence.Persistent;

    public const string DefaultPrivateKeyPath = "private-key.pem";

    public const string DefaultPublicKeyPath = "public-key.pem";

    public const string DefaultWebContentDirectory = "./";

    public const string DefaultSocks5Proxy = "socks5://127.0.0.1:9050";

    public static readonly TimeSpan SignalRHandshakeTimeout = TimeSpan.FromSeconds(15);

    public static readonly TimeSpan SignalRClientTimeoutInterval = TimeSpan.FromSeconds(90);

    public static readonly TimeSpan SignalRServerTimeoutInterval = TimeSpan.FromSeconds(90);

    public static readonly TimeSpan SignalRKeepAliveInterval = TimeSpan.FromSeconds(20);

    // How long a node waits for a neighbor to answer a message it was given (Enigma5.Docs, Chapter 9), as long as a
    // connection may stay silent. A message without an answer stays pending for the network bridge.
    public static readonly TimeSpan MessageDeliveryTimeout = TimeSpan.FromSeconds(90);

    // How long one call of the network bridge may take, also starting and stopping a connection (Enigma5.Docs,
    // Chapter 11). A call that does not end in time fails, so a broken connection ends the bridge's run.
    public static readonly TimeSpan BridgeCallTimeout = TimeSpan.FromSeconds(90);

    // How many calls the network bridge may have in flight on one connection, the live forwards and the
    // synchronization together, so that a burst of messages cannot flood the connection (Enigma5.Docs, Chapter 11).
    public const int BridgeMaxCallsPerConnection = 20;

    // Of those, the places kept for the bridge's own calls (signing in, synchronization), so that live forwards
    // cannot hold up the synchronization that moves what they leave behind.
    public const int BridgeReservedCallsPerConnection = 4;

    // How many messages may wait to be sent to the connection of a client (ConnectionQueue). Nothing it sends is
    // confirmed, so a message that finds the queue full only waits for the client to pull it.
    public const int LiveDeliveryClientQueueSize = 200;

    // How many messages may wait to be sent to the connection of a neighbor (ConnectionQueue). The queue keeps only
    // the id of each message and reads the content just before sending, so it can hold a long backlog;
    // a message that finds it full stays pending for the bridge synchronization.
    public const int LiveDeliveryNeighborQueueSize = 100_000;

    // How many pages may be in flight at once to the connection of a neighbor (ConnectionQueue). Each page waits
    // about one Tor round trip for its answer, so more pages in flight move more messages; it stays well below the
    // bridge's places for live forwards (BridgeMaxCallsPerConnection - BridgeReservedCallsPerConnection).
    public const int LiveDeliveryWorkersPerConnection = 4;

    // Immutable, so that no code can change the delays of every connection.
    public static readonly ImmutableArray<TimeSpan> SignalRReconnectDelays =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(16),
    ];

    public const long DefaultSharedFileMaxSize = 64 * 1024 * 1024;

    public const long DefaultSharedDataMaxSize = 16 * 1024;

    public const int MessagesPageSize = 20;

    // Maximum length of one base64 onion accepted by RouteMessage. The largest message of the client,
    // on a path of 6 nodes with 4096-bit keys, is 12,888 characters (Enigma5.Docs, Chapter 5).
    public const int MaxOnionSize = 16 * 1024;

    // Largest incoming hub message. A full batch of MessagesPageSize onions of MaxOnionSize takes at most
    // 358,660 bytes in the worst case of JSON serialization (Enigma5.Docs, Chapter 5).
    public const long SignalRMaximumReceiveMessageSize = 356 * 1024;

    // RSA key sizes, in bits, that are accepted for a public key received from a caller. The largest is
    // the size MaxOnionSize is calculated for.
    public const int MinPublicKeySize = 2048;

    public const int MaxPublicKeySize = 4096;

    // Longest text of a public key in PEM form, in characters; a key of the largest size needs about 800.
    public const int MaxPublicKeyLength = 2048;


    public const string XImpersonateServiceHeaderKey = "X-Impersonate-Service";

    public const string HubConnectionLocalIpKey = "HubConnectionLocalIp";

    public const string HubConnectionLocalPortKey = "HubConnectionLocalPort";

    // Highest pending message id returned by Pull or Pull2 on a connection; limits what Cleanup confirms.
    public const string HubConnectionLastPulledMessageIdKey = "HubConnectionLastPulledMessageId";

    public const string OnionRoutingEndpoint = "OnionRouting";

    public const string OpenApiName = "Aenigma API";

    public const string OpenApiEndpoint = "/openapi/v1.json";

    public const string RootEndpoint = "/";

    public const string InfoEndpoint = "Info";

    public const string VerticesEndpoint = "Vertices";

    public const string ShareEndpoint = "Share";

    public const string VertexEndpoint = "Vertex";

    public const string LocalVertexEndpoint = "LocalVertex";

    public const string FileEndpoint = "File";

    public const string IncrementSharedDataAccessCountEndpoint = "IncrementSharedDataAccessCount";

    public const string IncrementFileAccessCountEndpoint = "IncrementFileAccessCount";

    public const string DashboardPageEndpoint = "Dashboard";

    public const string JobsDashboardEndpoint = "/Jobs";

    public const string MessagesCleanupRecurringJob = "messages-cleanup";

    public const string SharedDataCleanupRecurringJob = "shared-data-cleanup";

    public const string FilesCleanupRecurringJob = "files-cleanup";

    public const string GraphCleanupRecurringJob = "graph-cleanup";

    public const string InvokeNetworkBridgeRecurringJob = "invoke-network-bridge";

    public const string MessagesCleanupJobInterval = "*/5 * * * *";

    public const string SharedDataCleanupJobInterval = "*/5 * * * *";

    public const string FilesCleanupJobInterval = "*/5 * * * *";

    public const string GraphCleanupJobInterval = "*/5 * * * *";

    public const string InvokeNetworkBridgeJobInterval = "*/5 * * * *";

    public const string NativeLibsRelativePathTemplate = "runtimes/{0}/native/{1}";

    public const string Libaenigma = "libaenigma.so";

    public static class Serilog
    {
        public const string HubMethodNameKey = "HubMethodName";

        public const string HubMethodInvocationErrorsKey = "HubMethodInvocationErrors";

        public const string HubMethodArgumentsKey = "HubMethodArguments";

        public const string ConnectionVectorMethodNameKey = "ConnectionVectorMethodName";

        public const string HubConnectionsProxyMethodNameKey = "HubConnectionsProxyMethodName";

        public const string BridgeMethodNameKey = "BridgeMethodName";

        public const string ConnectionVectorKey = "ConnectionVector";

        public const string ConnectionIdKey = "ConnectionId";

        public const string DestinationConnectionIdKey = "DestinationConnectionId";

        public const string CommandKey = "Command";

        public const string CommandTypeKey = "CommandType";

        public const string CommandResultKey = "CommandResult";

        public const string AddressKey = "Address";

        public const string UuidKey = "Uuid";
    }
}
