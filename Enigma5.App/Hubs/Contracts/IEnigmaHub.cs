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

using Enigma5.App.Models;
using Enigma5.App.Models.HubInvocation;

namespace Enigma5.App.Hubs.Contracts;

public interface IEnigmaHub
{
    Task<InvocationResultDto<string>> GenerateToken();

    Task<InvocationResultDto<VertexDto>> GetLocalVertex();

    [Obsolete("Use Pull2 instead; Still here for compatibility with previous versions and will be removed in the future;")]
    Task<InvocationResultDto<List<PendingMessageDto>>> Pull();

    Task<InvocationResultDto<List<PendingMessageDto>>> Pull2(PullRequestDto request);

    [Obsolete("Use Cleanup2 instead; Still here for compatibility with previous versions and will be removed in the future;")]
    Task<InvocationResultDto<bool>> Cleanup();

    Task<InvocationResultDto<bool>> Cleanup2(CleanupRequestDto request);

    Task<InvocationResultDto<bool>> Authenticate(AuthenticationRequestDto request);

    Task<InvocationResultDto<bool>> Broadcast(VertexBroadcastRequestDto request);

    Task<InvocationResultDto<bool>> TriggerBroadcast(TriggerBroadcastRequestDto request);

    [Obsolete("Use RouteMessage2 instead; Still here for compatibility with previous versions and will be removed in the future;")]
    Task<InvocationResultDto<bool>> RouteMessage(RoutingRequestDto request);

    Task<InvocationResultDto<List<RoutingResultDto>>> RouteMessage2(RoutingRequest2Dto request);
}
