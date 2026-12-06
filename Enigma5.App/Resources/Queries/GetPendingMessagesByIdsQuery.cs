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

// The messages of a destination with the given ids that are still pending, oldest first: what a connection's queue
// reads just before sending (ConnectionQueue). A message confirmed in the meantime is left out.
public class GetPendingMessagesByIdsQuery(string destination, IReadOnlyCollection<long> ids)
: IRequest<CommandResult<List<PendingMessageDto>>>
{
    public string Destination { get; private set; } = destination;

    public IReadOnlyCollection<long> Ids { get; private set; } = ids;
}
