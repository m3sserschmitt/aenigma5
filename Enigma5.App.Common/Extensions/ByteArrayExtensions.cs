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

using Enigma5.App.Common.Utils;

namespace Enigma5.App.Common.Extensions;

public static class ByteArrayExtensions
{
    // Runs use with a copy of the secret followed by a zero byte, as native code reads a passphrase. The copy is
    // pinned (SecretBuffers) and cleared after use, also when use throws.
    public static T WithZeroTerminatedCopy<T>(this byte[] secret, Func<byte[], T> use)
    {
        var terminated = SecretBuffers.ZeroTerminated(secret);
        try
        {
            return use(terminated);
        }
        finally
        {
            Array.Clear(terminated);
        }
    }
}
