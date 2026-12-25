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

using System.Text;

namespace Enigma5.App.Common.Utils;

// Buffers for secrets (passphrases), allocated pinned: the garbage collector never moves them, so clearing a buffer
// wipes the only copy instead of leaving an older one behind in freed memory. Callers clear them with Array.Clear.
public static class SecretBuffers
{
    public static byte[] Allocate(int length) => GC.AllocateArray<byte>(length, pinned: true);

    // The UTF-8 bytes of the characters.
    public static byte[] Utf8(char[] characters)
    {
        var bytes = Allocate(Encoding.UTF8.GetByteCount(characters));
        Encoding.UTF8.GetBytes(characters, 0, characters.Length, bytes, 0);
        return bytes;
    }

    // The bytes followed by a zero byte, as libaenigma reads a passphrase.
    public static byte[] ZeroTerminated(byte[] bytes)
    {
        var terminated = Allocate(bytes.Length + 1);
        bytes.CopyTo(terminated, 0);
        return terminated;
    }
}
