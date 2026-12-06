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
using Enigma5.App.Data;
using Enigma5.App.Models;
using Enigma5.App.Hubs.Contracts;
using Enigma5.App.Models.HubInvocation;

namespace Enigma5.App.NetworkBridge;

// Signing in on both sides: on the peer's hub as this node, and on this node's own hub as the peer (Enigma5.Docs, Chapter 11).
public partial class ConnectionVector
{
    // Signs in on the target first; the vector that is not reversed then signs in on its source through its
    // reversed copy. Any failure stops both connections.
    public async Task<bool> StartAuthenticationAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogDebug(InvokingMethodForVector, nameof(StartAuthenticationAsync), this);
        if (Authenticated)
        {
            // The peer's vertex is checked again at every run, as at sign-in: a peer that locked its key serves an
            // unsigned vertex. The vector is then stopped, so that this node no longer lists the peer as a neighbor
            // and the network map stops leading clients to a node that cannot decrypt (Enigma5.Docs, Chapter 11).
            if (!IsReversed && !await RequestTargetVertexAsync(cancellationToken))
            {
                _logger.LogError($"The vertex of the target is no longer valid on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}. Stopping it...", this);
                return await FailAsync(cancellationToken);
            }
            _logger.LogDebug($"Connection vector {{{Constants.Serilog.ConnectionVectorKey}}} already authenticated. Skipping...", this);
            return true;
        }

        if (!Connected)
        {
            _logger.LogError(VectorNotStarted, this);
            return await FailAsync(cancellationToken);
        }

        if (!IsReversed && TargetAuthenticated)
        {
            return await AuthenticateSourceAsync(cancellationToken);
        }

        try
        {
            if (!await RequestTargetVertexAsync(cancellationToken))
            {
                _logger.LogError($"Requesting target vertex failed for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}. Aborting...", this);
                return await FailAsync(cancellationToken);
            }

            var nonce = await ReservedCallAsync<InvocationResultDto<string>>(_target, nameof(IEnigmaHub.GenerateToken), cancellationToken);

            if (!nonce.Success || nonce.Data is null)
            {
                _logger.LogError($"Invalid nonce returned from target on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                return await FailAsync(cancellationToken);
            }

            var signature = await SignNonceAsync(nonce.Data);

            if (signature is null)
            {
                _logger.LogError($"Signing nonce failed for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                return await FailAsync(cancellationToken);
            }

            var authentication = await ReservedCallAsync<InvocationResultDto<bool>>(
                _target,
                nameof(IEnigmaHub.Authenticate),
                cancellationToken,
                new AuthenticationRequestDto(signature.PublicKey, signature.SignedData));
            TargetAuthenticated = authentication.Success && authentication.Data;

            if (!TargetAuthenticated)
            {
                _logger.LogError($"Authentication failed for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
                return await FailAsync(cancellationToken);
            }

            _logger.LogDebug($"Target authenticated for connection vector {{{Constants.Serilog.ConnectionVectorKey}}}", this);
            return IsReversed || await AuthenticateSourceAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ErrorInMethod, nameof(StartAuthenticationAsync), this);
            return await FailAsync(cancellationToken);
        }
    }

    // Signs in on the source as the peer: the reversed copy of the vector signs in on its target, which is this
    // vector's source.
    private async Task<bool> AuthenticateSourceAsync(CancellationToken cancellationToken)
    {
        var reversedVector = Reversed();
        SourceAuthenticated = await reversedVector.StartAuthenticationAsync(cancellationToken);
        SourceAddress = reversedVector.TargetAddress;

        return Authenticated || await FailAsync(cancellationToken);
    }

    // Stops both connections of the vector; always false, the result of a failed sign-in.
    private async Task<bool> FailAsync(CancellationToken cancellationToken)
    {
        await StopAsync(cancellationToken);
        return false;
    }

    private async Task<SignatureDto?> SignNonceAsync(string nonce)
    {
        try
        {
            _logger.LogDebug(InvokingMethodForVector, nameof(SignNonceAsync), this);

            var publicKey = await _certificateManager.GetPublicKeyAsync();
            if (string.IsNullOrWhiteSpace(publicKey))
            {
                _logger.LogError($"Public key not available while invoking {{{Constants.Serilog.ConnectionVectorMethodNameKey}}} on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", nameof(SignNonceAsync), this);
                return null;
            }

            // An invalid nonce throws a FormatException, which is logged below.
            var decodedNonce = Convert.FromBase64String(nonce);

            using var signer = await _certificateManager.CreateSignerAsync();
            var data = signer.Sign(decodedNonce);

            if (data == null)
            {
                _logger.LogError($"Data could not be signed while invoking {{{Constants.Serilog.ConnectionVectorMethodNameKey}}} on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", nameof(SignNonceAsync), this);
                return null;
            }

            return new(Convert.ToBase64String(data), publicKey);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error while invoking {{{Constants.Serilog.ConnectionVectorMethodNameKey}}} on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", nameof(SignNonceAsync), this);
            return null;
        }
    }

    private async Task<bool> RequestTargetVertexAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogDebug(InvokingMethodOnVector, nameof(RequestTargetVertexAsync), this);
            var response = await ReservedCallAsync<InvocationResultDto<Vertex>>(_target, nameof(IEnigmaHub.GetLocalVertex), cancellationToken);
            var vertex = response.Data;
            if (vertex == null || !response.Success)
            {
                _logger.LogError($"Invalid response encountered while requesting target vertex on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
                return false;
            }

            // With a configured peer address, the target must be that peer or this node itself (the target of a
            // reversed vector is this node's own hub).
            TargetAddress = vertex.Neighborhood?.Address;
            if (!string.IsNullOrWhiteSpace(ImpersonateServiceAddress)
                && TargetAddress != ImpersonateServiceAddress
                && TargetAddress != await _certificateManager.GetAddressAsync())
            {
                _logger.LogError($"Unexpected target address received on connection vector {{{Constants.Serilog.ConnectionVectorKey}}}.", this);
                return false;
            }

            return _networkGraphValidationPolicy.Validate(vertex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ErrorInMethod, nameof(RequestTargetVertexAsync), this);
            return false;
        }
    }
}
