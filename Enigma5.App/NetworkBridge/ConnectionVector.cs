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

using Enigma5.App.Common;
using Enigma5.App.Common.Extensions;
using Enigma5.App.Data;
using Enigma5.Security.Contracts;
using Microsoft.AspNetCore.SignalR.Client;
using System.Net;

namespace Enigma5.App.NetworkBridge;

public partial class ConnectionVector : IDisposable
{
    private bool _disposed;

    // Log messages written from more than one place.
    private const string InvokingMethodOnVector = $"Invoking {{{Constants.Serilog.ConnectionVectorMethodNameKey}}} on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.";

    private const string InvokingMethodForVector = $"Invoking {{{Constants.Serilog.ConnectionVectorMethodNameKey}}} for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.";

    private const string ExceptionInMethod = $"Exception encountered while invoking {{{Constants.Serilog.ConnectionVectorMethodNameKey}}} on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.";

    private const string ErrorInMethod = $"Error encountered while invoking {{{Constants.Serilog.ConnectionVectorMethodNameKey}}} on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.";

    private const string VectorNotStarted = $"Connection vector {{{Constants.Serilog.ConnectionVectorKey}}} was not properly started. Aborting...";

    private const string ExceptionInCall = $"Exception while invoking {{{Constants.Serilog.HubMethodNameKey}}} on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.";

    private readonly string _sourceHubHost;

    private readonly string _targetHubHost;

    private readonly HubConnection _source;

    private readonly HubConnection _target;

    // Free places for calls on each connection (Constants.BridgeMaxCallsPerConnection): those kept for the bridge's
    // own calls (Constants.BridgeReservedCallsPerConnection, ReservedCallAsync), and the rest for live forwards
    // (LiveCallAsync).
    private readonly SemaphoreSlim _sourceReservedSlots;

    private readonly SemaphoreSlim _targetReservedSlots;

    private readonly SemaphoreSlim _sourceLiveSlots;

    private readonly SemaphoreSlim _targetLiveSlots;

    private readonly NetworkGraphValidationPolicy _networkGraphValidationPolicy;

    private readonly ICertificateManager _certificateManager;

    private readonly ILogger _logger;

    public string? SourceAddress { get; private set; }

    public string? TargetAddress { get; private set; }

    public string? ImpersonateServiceAddress { get; }

    public bool IsReversed { get; }

    public bool SourceAuthenticated { get; private set; }

    public bool TargetAuthenticated { get; private set; }

    public bool Authenticated => Connected && SourceAuthenticated && TargetAuthenticated;

    public bool Connected => _source.State == HubConnectionState.Connected && _target.State == HubConnectionState.Connected;

    public event Func<Exception?, ConnectionVector, Task>? Closed;

    private ConnectionVector(
        string sourceUrl,
        string targetUrl,
        string? impersonateServiceAddress,
        NetworkGraphValidationPolicy networkGraphValidationPolicy,
        ICertificateManager certificateManager,
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        ILogger logger)
    {
        _source = CreateHubConnection(sourceUrl, loggerFactory, options =>
        {
            if (!string.IsNullOrWhiteSpace(impersonateServiceAddress))
            {
                options.Headers.Add(Constants.XImpersonateServiceHeaderKey, impersonateServiceAddress);
            }
        });
        _target = CreateHubConnection(targetUrl, loggerFactory, options =>
        {
            if (targetUrl.IsValidOnionUrl())
            {
                var socks5ProxyAddress = configuration.GetSocks5Proxy();
                if (string.IsNullOrWhiteSpace(socks5ProxyAddress))
                {
                    return;
                }
                // A new handler for every start: SignalR disposes the handler when a connection fails or stops,
                // and a disposed handler would make every later start of this vector fail.
                options.HttpMessageHandlerFactory = _ => new HttpClientHandler
                {
                    Proxy = new WebProxy(socks5ProxyAddress),
                    UseProxy = true
                };
                // A WebSocket through the same proxy, so that calls go back to back on one stream; long polling, with
                // one request per call, only if no WebSocket can be opened.
                options.WebSocketConfiguration = webSocket => webSocket.Proxy = new WebProxy(socks5ProxyAddress);
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets
                    | Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            }
        });
        _sourceReservedSlots = new SemaphoreSlim(Constants.BridgeReservedCallsPerConnection);
        _targetReservedSlots = new SemaphoreSlim(Constants.BridgeReservedCallsPerConnection);
        _sourceLiveSlots = new SemaphoreSlim(Constants.BridgeMaxCallsPerConnection - Constants.BridgeReservedCallsPerConnection);
        _targetLiveSlots = new SemaphoreSlim(Constants.BridgeMaxCallsPerConnection - Constants.BridgeReservedCallsPerConnection);
        _certificateManager = certificateManager;
        _networkGraphValidationPolicy = networkGraphValidationPolicy;

        var sourceUri = new Uri(sourceUrl);
        _sourceHubHost = $"{sourceUri.Host}:{sourceUri.Port}";
        var targetUri = new Uri(targetUrl);
        _targetHubHost = $"{targetUri.Host}:{targetUri.Port}";

        _source.Closed += OnSourceClosed;
        _target.Closed += OnTargetClosed;
        _source.Reconnected += OnReconnected;
        _target.Reconnected += OnReconnected;

        ImpersonateServiceAddress = impersonateServiceAddress;
        _logger = logger;
    }

    private ConnectionVector(ConnectionVector connectionVector, bool reversed)
    {
        _source = reversed ? connectionVector._target : connectionVector._source;
        _target = reversed ? connectionVector._source : connectionVector._target;
        _sourceReservedSlots = reversed ? connectionVector._targetReservedSlots : connectionVector._sourceReservedSlots;
        _targetReservedSlots = reversed ? connectionVector._sourceReservedSlots : connectionVector._targetReservedSlots;
        _sourceLiveSlots = reversed ? connectionVector._targetLiveSlots : connectionVector._sourceLiveSlots;
        _targetLiveSlots = reversed ? connectionVector._sourceLiveSlots : connectionVector._targetLiveSlots;
        _sourceHubHost = reversed ? connectionVector._targetHubHost : connectionVector._sourceHubHost;
        _targetHubHost = reversed ? connectionVector._sourceHubHost : connectionVector._targetHubHost;
        IsReversed = reversed;
        _certificateManager = connectionVector._certificateManager;
        ImpersonateServiceAddress = connectionVector.ImpersonateServiceAddress;
        _networkGraphValidationPolicy = connectionVector._networkGraphValidationPolicy;
        _logger = connectionVector._logger;
    }

    ~ConnectionVector()
    {
        Dispose(false);
    }

    private ConnectionVector Reversed() => new(this, true);

    public static bool operator ==(ConnectionVector? vector1, ConnectionVector? vector2)
    {
        if (ReferenceEquals(vector1, vector2))
        {
            return true;
        }

        if (vector1 is null || vector2 is null)
        {
            return false;
        }

        return vector1._sourceHubHost == vector2._sourceHubHost && vector1._targetHubHost == vector2._targetHubHost;
    }

    public static bool operator !=(ConnectionVector vector1, ConnectionVector vector2) => !(vector1 == vector2);

    public override int GetHashCode() => HashCode.Combine(_sourceHubHost, _targetHubHost);

    public override bool Equals(object? obj) => Equals(obj as ConnectionVector);

    public bool Equals(ConnectionVector? other) => this == other;

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {

            }
            _source.Closed -= OnSourceClosed;
            _target.Closed -= OnTargetClosed;
            _source.Reconnected -= OnReconnected;
            _target.Reconnected -= OnReconnected;
            _disposed = true;
        }
    }

    public override string ToString()
    => $"{_sourceHubHost} ({(string.IsNullOrWhiteSpace(SourceAddress) ? "unknown address" : SourceAddress)}) -> {_targetHubHost} ({(string.IsNullOrWhiteSpace(TargetAddress) ? "unknown address" : TargetAddress)})";
}
