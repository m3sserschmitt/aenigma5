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

namespace Enigma5.App.Hubs.Contracts;

public interface IMessageDispatcher
{
    // Hands a stored message over for delivery to the connection signed in as its destination.
    void Dispatch(string connectionId, string destination, long id);

    // The lowest id queued or in flight to the connection of a neighbor, or null: the bridge synchronization of that
    // connection takes only older messages (Pull2), so that a message is not sent twice.
    long? GetFloor(string connectionId);

    // Ends live delivery to a connection that has gone; what was still waiting stays pending.
    void Close(string connectionId);
}
