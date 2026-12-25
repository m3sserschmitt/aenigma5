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
using Enigma5.App.Common.Utils;

namespace Enigma5.App.Common.Tests.Utils;

public class SecretBuffersTests
{
    [Theory]
    [InlineData("")]
    [InlineData("12345678")]
    [InlineData("pässwörd ✓ ключ")]
    public void Utf8_gives_the_utf8_bytes_of_the_characters(string text)
    {
        Assert.Equal(Encoding.UTF8.GetBytes(text), SecretBuffers.Utf8([.. text]));
    }

    [Fact]
    public void ZeroTerminated_gives_the_bytes_followed_by_one_zero_byte()
    {
        Assert.Equal(new byte[] { 1, 2, 3, 0 }, SecretBuffers.ZeroTerminated([1, 2, 3]));
    }

    [Fact]
    public void Allocate_gives_a_cleared_buffer_of_the_given_length()
    {
        Assert.Equal(new byte[16], SecretBuffers.Allocate(16));
    }
}
