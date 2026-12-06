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

namespace Enigma5.App.Models.Tests;

public class CleanupRequestDtoTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(long.MaxValue)]
    public void Validate_accepts_an_id_that_is_not_negative(long supId)
    {
        Assert.Empty(new CleanupRequestDto(supId).Validate());
    }

    [Fact]
    public void Validate_refuses_a_missing_id()
    {
        Assertions.SingleError(new CleanupRequestDto().Validate(), ValidationErrorsDto.NULL_REQUIRED_PROPERTIES, nameof(CleanupRequestDto.SupId));
    }

    [Fact]
    public void Validate_refuses_a_negative_id()
    {
        Assertions.SingleError(new CleanupRequestDto(-1).Validate(), ValidationErrorsDto.INVALID_VALUE_FOR_PROPERTY, nameof(CleanupRequestDto.SupId));
    }

    [Fact]
    public void Validate_accepts_a_page_of_distinct_uuids()
    {
        var uuids = Enumerable.Range(0, Common.Constants.MessagesPageSize).Select(_ => (string?)Guid.NewGuid().ToString()).ToList();

        Assert.Empty(new CleanupRequestDto(1, uuids).Validate());
    }

    [Fact]
    public void Validate_refuses_an_empty_list_of_uuids()
    {
        Assertions.SingleError(new CleanupRequestDto(1, []).Validate(), ValidationErrorsDto.INVALID_VALUE_FOR_PROPERTY, nameof(CleanupRequestDto.Uuids));
    }

    [Fact]
    public void Validate_refuses_more_uuids_than_a_page()
    {
        var uuids = Enumerable.Range(0, Common.Constants.MessagesPageSize + 1).Select(_ => (string?)Guid.NewGuid().ToString()).ToList();

        Assertions.SingleError(new CleanupRequestDto(1, uuids).Validate(), ValidationErrorsDto.INVALID_VALUE_FOR_PROPERTY, nameof(CleanupRequestDto.Uuids));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-uuid")]
    public void Validate_refuses_a_uuid_that_is_missing_or_not_valid(string? uuid)
    {
        Assertions.SingleError(new CleanupRequestDto(1, [Guid.NewGuid().ToString(), uuid]).Validate(), ValidationErrorsDto.PROPERTIES_NOT_IN_CORRECT_FORMAT, nameof(CleanupRequestDto.Uuids));
    }

    [Fact]
    public void Validate_refuses_the_same_uuid_twice_in_other_letter_cases()
    {
        var uuid = Guid.NewGuid().ToString();

        Assertions.SingleError(new CleanupRequestDto(1, [uuid.ToLowerInvariant(), uuid.ToUpperInvariant()]).Validate(), ValidationErrorsDto.DUPLICATE_UUIDS, nameof(CleanupRequestDto.Uuids));
    }
}
