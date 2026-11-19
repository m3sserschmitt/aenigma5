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

using Enigma5.App.Resources.Handlers;
using MediatR;

namespace Enigma5.App.Resources.Commands;

// Marks the pending messages of a destination as delivered, in one database call: all of them, or only those up to
// SupId and/or with one of the Uuids (an empty list matches none).
public class MarkMessagesAsDeliveredCommand(string? destination, long? supId, IReadOnlyCollection<string>? uuids = null): IRequest<CommandResult<int>>
{
    public string? Destination { get; private set; } = destination;

    public long? SupId { get; private set; } = supId;

    public IReadOnlyCollection<string>? Uuids { get; private set; } = uuids;
}
