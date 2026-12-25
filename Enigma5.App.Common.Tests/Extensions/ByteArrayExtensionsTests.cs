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

using Enigma5.App.Common.Extensions;

namespace Enigma5.App.Common.Tests.Extensions;

public class ByteArrayExtensionsTests
{
    [Fact]
    public void WithZeroTerminatedCopy_gives_the_bytes_followed_by_a_zero_byte_and_returns_the_result()
    {
        byte[] secret = [1, 2, 3];

        var seen = secret.WithZeroTerminatedCopy(copy => copy.ToArray());

        Assert.Equal(new byte[] { 1, 2, 3, 0 }, seen);
        Assert.Equal(new byte[] { 1, 2, 3 }, secret);
    }

    [Fact]
    public void WithZeroTerminatedCopy_clears_the_copy_after_use()
    {
        byte[]? copy = null;

        new byte[] { 1, 2, 3 }.WithZeroTerminatedCopy(terminated => copy = terminated);

        Assert.Equal(new byte[4], copy);
    }

    [Fact]
    public void WithZeroTerminatedCopy_clears_the_copy_also_when_use_throws()
    {
        byte[]? copy = null;

        Assert.Throws<InvalidOperationException>(() => new byte[] { 1, 2, 3 }.WithZeroTerminatedCopy<int>(terminated =>
        {
            copy = terminated;
            throw new InvalidOperationException();
        }));
        Assert.Equal(new byte[4], copy);
    }
}
