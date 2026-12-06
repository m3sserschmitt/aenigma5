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
using Enigma5.App.Resources.Handlers;
using MediatR;

namespace Enigma5.App.Resources.Queries;

// The oldest pending messages of a destination, after InfId (excluded) and, when given, up to SupId (included).
public class GetPendingMessagesByDestinationQuery(string destination, long? infId, int pageSize, long? supId = null)
: IRequest<CommandResult<List<PendingMessageDto>>>
{
    public string Destination { get; private set; } = destination;

    public long? InfId { get; private set; } = infId;

    public long? SupId { get; private set; } = supId;

    public int PageSize { get; private set; } = pageSize;
}
